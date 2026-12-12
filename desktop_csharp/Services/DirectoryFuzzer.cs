using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using desktop_csharp.Core;

namespace desktop_csharp.Services
{
    public class DirectoryFuzzer : IDirectoryFuzzer
    {
        private readonly EthicalHttpClient _httpClient;
        private readonly Action<string, string, string>? _log;
        private int _findingIdCounter;

        private static readonly string[] Paths = new[]
        {
            "/.git/config", "/.git/HEAD", "/.git/index", "/.git/logs/HEAD",
            "/.svn/entries", "/.hg/hgrc", "/.env", "/.env.local", "/.env.production",
            "/.env.staging", "/.env.backup", "/.env.bak", "/config.php", "/config.json",
            "/config.yaml", "/config.yml", "/configuration.php", "/settings.php",
            "/settings.json", "/database.php", "/database.yml", "/wp-config.php",
            "/web.config", "/application.properties", "/application.yml",
            "/secrets.json", "/credentials.json", "/private.key", "/id_rsa",
            "/backup.sql", "/database.sql", "/dump.sql", "/backup.tar.gz",
            "/backup.zip", "/site.zip", "/admin", "/admin/", "/admin/login",
            "/admin/dashboard", "/administrator", "/administrator/", "/wp-admin",
            "/wp-admin/", "/wp-login.php", "/cpanel", "/manage", "/manager",
            "/webadmin", "/portal", "/backend", "/dashboard", "/superadmin",
            "/wp-json/wp/v2/users", "/wp-content/debug.log", "/xmlrpc.php",
            "/api", "/api/v1", "/api/v2", "/api/v3", "/api/v1/users",
            "/api/v1/admin", "/api/v1/config", "/api/v1/health", "/api/login",
            "/api/auth", "/api/token", "/api/admin", "/api/internal",
            "/graphql", "/graphiql", "/swagger-ui.html", "/swagger-ui",
            "/swagger.json", "/openapi.json", "/v2/api-docs", "/v3/api-docs",
            "/api-docs", "/debug", "/phpinfo.php", "/info.php", "/test.php",
            "/server-status", "/server-info", "/actuator", "/actuator/health",
            "/actuator/env", "/actuator/beans", "/actuator/mappings",
            "/actuator/heapdump", "/metrics", "/health", "/healthz",
            "/phpmyadmin", "/phpmyadmin/", "/pma", "/adminer", "/adminer.php",
            "/.travis.yml", "/.circleci/config.yml", "/.gitlab-ci.yml",
            "/Dockerfile", "/docker-compose.yml", "/.htaccess", "/.htpasswd",
            "/.aws/credentials", "/.aws/config", "/storage/logs/laravel.log",
            "/composer.json", "/composer.lock", "/package.json", "/package-lock.json",
            "/requirements.txt", "/Gemfile", "/robots.txt", "/sitemap.xml",
            "/.well-known/security.txt", "/.well-known/openid-configuration",
            "/crossdomain.xml", "/login", "/signin", "/register", "/signup",
            "/private", "/secret", "/secrets", "/internal", "/hidden",
            "/logs", "/log", "/uploads", "/upload", "/files", "/download",
            "/nagios", "/jenkins", "/jenkins/", "/sonarqube", "/grafana",
            "/prometheus", "/kibana", "/elasticsearch", "/consul", "/vault",
            "/portainer", "/traefik",
        };

        public DirectoryFuzzer(EthicalHttpClient httpClient, Action<string, string, string>? log = null)
        {
            _httpClient = httpClient;
            _log = log;
        }

        public async Task<List<VulnerabilityReport>> FuzzAsync(
            ScanTarget target, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new ConcurrentBag<VulnerabilityReport>();
            int maxConc = Math.Max(1, GlobalConfig.MaxConcurrentRequests);
            using var sem = new SemaphoreSlim(maxConc, maxConc);
            var baseUri = new Uri(target.BaseUrl);

            // Probe nonexistent path once to detect soft-404 / SPA catch-all behavior
            int soft404Length = -1;
            try
            {
                string probeUrl = new Uri(baseUri, "/__hkcube_nonexistent_404_check_" + Guid.NewGuid().ToString("N")[..8]).ToString();
                using var probeResp = await _httpClient.GetAsync(probeUrl, ct);
                if (probeResp != null && (int)probeResp.StatusCode == 200)
                {
                    string probeBody = await probeResp.Content.ReadAsStringAsync(ct);
                    soft404Length = probeBody.Length;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }

            // Load custom wordlist if configured
            var allPaths = new List<string>(Paths);

            if (!string.IsNullOrWhiteSpace(config.CustomWordlistPath) &&
                System.IO.File.Exists(config.CustomWordlistPath))
            {
                try
                {
                    var customPaths = System.IO.File.ReadAllLines(config.CustomWordlistPath)
                        .Select(l => l.Trim())
                        .Where(l => !string.IsNullOrEmpty(l) && !l.StartsWith("#"))
                        .Select(l => l.StartsWith("/") ? l : "/" + l)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    int newPathCount = customPaths.Except(allPaths, StringComparer.OrdinalIgnoreCase).Count();
                    allPaths.AddRange(customPaths.Except(allPaths, StringComparer.OrdinalIgnoreCase));
                    _log?.Invoke("INFO:", $" Custom wordlist loaded: {customPaths.Count} paths ({newPathCount} new).", "#00ccff");
                }
                catch (Exception ex)
                {
                    _log?.Invoke("WARNING:", $" Could not load custom wordlist: {ex.Message}", "#ffcc00");
                }
            }

            var tasks = allPaths.Select(path => Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    string url;
                    try { url = new Uri(baseUri, path).ToString(); }
                    catch { return; }

                    if (!target.IsInScope(url)) return;
                    await ProbePathAsync(url, path, baseUri, soft404Length, target, ct, findings);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log?.Invoke("WARNING:", $" Fuzzing error on {path}: {ex.Message}", "#ffcc00"); }
                finally { sem.Release(); }
            }, ct));

            await Task.WhenAll(tasks);
            return findings.ToList();
        }

        private async Task ProbePathAsync(
            string url, string path, Uri baseUri, int soft404Length, ScanTarget target, CancellationToken ct, ConcurrentBag<VulnerabilityReport> findings)
        {
            // Try HEAD first, fall back to GET on 405
            using HttpResponseMessage? headResp = await _httpClient.HeadAsync(url, ct);
            if (headResp == null) return;

            HttpResponseMessage? getResp = null;
            try
            {
                int status = (int)headResp.StatusCode;
                if (status == 405)
                {
                    getResp = await _httpClient.GetAsync(url, ct);
                    if (getResp == null) return;
                    status = (int)getResp.StatusCode;
                }

                // Soft-404 check on 200 OK
                if (status == 200 && soft404Length >= 0)
                {
                    if (getResp == null)
                    {
                        getResp = await _httpClient.GetAsync(url, ct);
                        if (getResp == null) return;
                        status = (int)getResp.StatusCode;
                    }
                    if (status == 200)
                    {
                        string body = await getResp.Content.ReadAsStringAsync(ct);
                        int tolerance = Math.Max(80, (int)(soft404Length * 0.15));
                        if (Math.Abs(body.Length - soft404Length) <= tolerance)
                            return;
                    }
                }

                SeverityLevel severity;
                string title;
                string desc;
                string cwe;

                if (status == 200)
                {
                    string pathLower = path.ToLower();
                    if (IsCredentialPath(pathLower))
                    {
                        severity = SeverityLevel.Critical;
                        title = $"Sensitive File Exposed: {path}";
                        desc = $"Critical file accessible: {url}. May contain credentials, keys, or configuration secrets.";
                        cwe = "CWE-312";
                    }
                    else if (IsAdminPath(pathLower))
                    {
                        severity = SeverityLevel.High;
                        title = $"Admin Panel Discovered: {path}";
                        desc = $"Administrative interface found at {url}.";
                        cwe = "CWE-284";
                    }
                    else if (IsDebugPath(pathLower))
                    {
                        severity = SeverityLevel.Medium;
                        title = $"Debug/Info Page Found: {path}";
                        desc = $"Debug or API documentation page accessible at {url}.";
                        cwe = "CWE-200";
                    }
                    else
                    {
                        severity = SeverityLevel.Low;
                        title = $"Accessible Path: {path}";
                        desc = $"Path {url} returned HTTP 200.";
                        cwe = "CWE-200";
                    }
                }
                else if (status == 401) { severity = SeverityLevel.Medium; title = $"Unauthorized - Auth Bypass Target: {path}"; desc = $"Path {url} requires authentication."; cwe = "CWE-284"; }
                else if (status == 403)
                {
                    severity = SeverityLevel.Low; title = $"Forbidden Resource: {path}"; desc = $"Path {url} exists but is access-restricted."; cwe = "CWE-200";

                    // Verify plain GET also returns 403 before running bypass headers
                    bool getIs403 = getResp != null;
                    if (!getIs403)
                    {
                        using var confirmGet = await _httpClient.GetAsync(url, ct);
                        getIs403 = confirmGet != null && (int)confirmGet.StatusCode == 403;
                    }

                    if (getIs403)
                    {
                        string rootUrl = new Uri(baseUri, "/").ToString();
                        var bypassAttempts = new[]
                        {
                            ("X-Original-URL", path, rootUrl),
                            ("X-Rewrite-URL", path, rootUrl),
                            ("X-Custom-IP-Authorization", "127.0.0.1", url),
                            ("X-Forwarded-For", "127.0.0.1", url),
                        };

                        foreach (var (headerName, headerVal, targetReqUrl) in bypassAttempts)
                        {
                            ct.ThrowIfCancellationRequested();
                            try
                            {
                                using var bypassReq = new HttpRequestMessage(HttpMethod.Get, targetReqUrl);
                                bypassReq.Headers.TryAddWithoutValidation(headerName, headerVal);
                                bypassReq.Headers.TryAddWithoutValidation("User-Agent", "HackingCube/5.0 Security Scanner");
                                using var bypassResp = await _httpClient.SendRawAsync(bypassReq, ct);
                                if (bypassResp != null && (int)bypassResp.StatusCode == 200)
                                {
                                    if (soft404Length >= 0)
                                    {
                                        string bBody = await bypassResp.Content.ReadAsStringAsync(ct);
                                        int tol = Math.Max(80, (int)(soft404Length * 0.15));
                                        if (Math.Abs(bBody.Length - soft404Length) <= tol) continue;
                                    }
                                    findings.Add(new VulnerabilityReport
                                    {
                                        Id = Interlocked.Increment(ref _findingIdCounter),
                                        Severity = SeverityLevel.High,
                                        Category = VulnCategory.BrokenAccessControl,
                                        Title = $"403 Access Control Bypass via {headerName}",
                                        Description = $"The path '{path}' returned 403 Forbidden normally, but was accessible when the request included the '{headerName}' header. This indicates improper server-side access control relying on client-supplied headers.",
                                        AffectedPath = url,
                                        HttpMethod = "GET",
                                        VulnerableParameter = headerName,
                                        Evidence = $"Normal GET -> 403. GET {targetReqUrl} with '{headerName}: {headerVal}' -> 200 OK.",
                                        Remediation = "Implement access control at the application layer. Never trust client-supplied routing headers like X-Original-URL for access decisions.",
                                        CvssScore = 8.1, CweId = "CWE-284", Confidence = 0.9
                                    });
                                    _log?.Invoke("HIGH:", $" 403 bypass via {headerName} on {path}", "#ff9900");
                                    break;
                                }
                            }
                            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                            catch { }
                        }
                    }
                }
                else return;

                findings.Add(new VulnerabilityReport
                {
                    Id = Interlocked.Increment(ref _findingIdCounter),
                    Severity = severity, Category = VulnCategory.SecurityMisconfiguration,
                    Title = title, Description = desc, AffectedPath = url,
                    HttpMethod = "HEAD/GET",
                    Evidence = $"HTTP {status} from {url}",
                    Remediation = GetRemediation(path.ToLower(), status),
                    CvssScore = severity == SeverityLevel.Critical ? 9.1 : severity == SeverityLevel.High ? 7.5 : severity == SeverityLevel.Medium ? 5.3 : 3.7,
                    CweId = cwe, Confidence = 1.0
                });
            }
            finally
            {
                getResp?.Dispose();
            }
        }

        private static bool IsCredentialPath(string p) =>
            p.Contains(".git") || p.Contains(".env") || p.Contains(".htpasswd") ||
            p.Contains("backup") || p.Contains(".sql") || p.Contains("credential") ||
            p.Contains("config.php") || p.Contains("wp-config") || p.Contains("private.key") ||
            p.Contains("id_rsa") || p.Contains("secrets") || p.Contains(".aws");

        private static bool IsAdminPath(string p) =>
            p.Contains("admin") || p.Contains("phpmyadmin") || p.Contains("adminer") ||
            p.Contains("console") || p.Contains("manager") || p.Contains("cpanel") ||
            p.Contains("dashboard") || p.Contains("portal") || p.Contains("backend");

        private static bool IsDebugPath(string p) =>
            p.Contains("swagger") || p.Contains("api-docs") || p.Contains("openapi") ||
            p.Contains("graphql") || p.Contains("debug") || p.Contains("phpinfo") ||
            p.Contains("actuator") || p.Contains("server-status") || p.Contains("metrics");

        private static string GetRemediation(string path, int status)
        {
            if (IsCredentialPath(path))
                return "Move sensitive files outside the web root. Restrict access with server configuration. Add to .gitignore.";
            if (IsAdminPath(path))
                return "Restrict admin panels to trusted IP ranges. Enforce MFA. Use non-default paths.";
            if (status == 401)
                return "Ensure authentication is enforced. Verify no auth bypass is possible.";
            return "Review if this resource should be publicly accessible. Add authentication if needed.";
        }
    }
}
