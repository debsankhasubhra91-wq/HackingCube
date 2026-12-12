using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using desktop_csharp.Core;

namespace desktop_csharp.Services
{
    /// <summary>
    /// Advanced 8-test parallel honeypot/deception detector.
    /// Architecture: Pre-scan behavioral analysis to flag deception environments.
    /// Total hard budget = 8 seconds max. Uses isolated 3-second-per-request client.
    /// 
    /// Tests:
    ///   T1: PhantomPath        — Non-existent path must return 404
    ///   T2: ResponseConsistency — Multiple random URLs must return different bodies
    ///   T3: EchoChamber        — Safe UUID token must NOT trigger fake vuln indicators
    ///   T4: SqlControlProbe    — Random safe string must NOT cause SQL error (honeypot fabricates errors)
    ///   T5: HeaderFingerprint  — Known honeypot server signatures in headers
    ///   T6: MethodUniformity   — PUT/DELETE/PATCH should NOT all return 200
    ///   T7: TimingVariance     — Tar pits are slow; scripted fakes are unnaturally uniform
    ///   T8: DnsConsistency     — Target IP should not be loopback/private range (local honeypot box)
    /// </summary>
    public class HoneypotDetector : IDisposable
    {
        private readonly EthicalHttpClient _mainClient;
        private readonly HttpClient _probeClient;
        private readonly Action<string, string, string>? _log;

        // Known honeypot framework server tokens
        private static readonly string[] HoneypotSignatures = new[]
        {
            "glastopf", "honeypot", "artillery", "opencanary", "kippo", "cowrie",
            "dionaea", "honeytrap", "nodepot", "snare", "tanner", "heralding",
            "thinkst", "canarytoken", "canarytokens", "honeyd", "glutton",
            "wordpot", "elastichoney", "isc-sans-honeypot", "deception"
        };

        // Unique canary string — totally benign, should NEVER trigger any vulnerability pattern
        private static readonly string CanaryToken = $"HKCUBE_{Guid.NewGuid():N}_SAFE";

        public HoneypotDetectionResult? LastResult { get; private set; }

        public HoneypotDetector(EthicalHttpClient mainClient, Action<string, string, string>? log = null)
        {
            _mainClient = mainClient;
            _log = log;

            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                MaxConnectionsPerServer = 30,
                ConnectTimeout = TimeSpan.FromSeconds(2),
                PooledConnectionLifetime = TimeSpan.FromSeconds(30),
                SslOptions = new System.Net.Security.SslClientAuthenticationOptions
                {
                    RemoteCertificateValidationCallback = delegate { return true; }
                }
            };
            _probeClient = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
            _probeClient.DefaultRequestHeaders.TryAddWithoutValidation(
                "User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/125.0 Safari/537.36");
        }

        // ─────────────────────────────────────────────────────────────────────────
        // MAIN ANALYSIS ENTRY POINT
        // ─────────────────────────────────────────────────────────────────────────
        public async Task<HoneypotDetectionResult> AnalyzeAsync(ScanTarget target, CancellationToken ct)
        {
            _log?.Invoke("HONEYPOT:", " Running 8-test parallel deception analysis...", "#ff9900");

            var result = new HoneypotDetectionResult { TargetUrl = target.BaseUrl };

            // Hard time limit: 8 seconds for all 8 tests
            using var hpCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            hpCts.CancelAfter(TimeSpan.FromSeconds(8));
            var hpToken = hpCts.Token;

            // Fetch baseline (1 request, shared by multiple tests)
            HttpResponseMessage? baseline = null;
            string baselineBody = string.Empty;
            try
            {
                baseline = await _probeClient.GetAsync(target.BaseUrl, hpToken);
                baselineBody = await baseline.Content.ReadAsStringAsync(hpToken);
            }
            catch { /* Unreachable target — handled below */ }

            if (baseline == null)
            {
                result.IsHoneypot = false;
                result.SuspicionScore = 0;
                result.ConfidencePenalty = 1.0;
                result.Verdict = "Cannot reach target — skipping deception analysis.";
                LastResult = result;
                return result;
            }

            var baseUri = new Uri(target.BaseUrl);

            // ── Fire all 8 tests in TRUE PARALLEL ────────────────────────────────
            var t1 = TestPhantomPathAsync(baseUri, baselineBody, hpToken);
            var t2 = TestResponseConsistencyAsync(baseUri, baselineBody, hpToken);
            var t3 = TestEchoChamberAsync(baseUri, hpToken);
            var t4 = TestSqlControlProbeAsync(baseUri, hpToken);
            var t5 = TestHeaderFingerprintAsync(baseline, baselineBody, hpToken);
            var t6 = TestMethodUniformityAsync(baseUri, hpToken);
            var t7 = TestTimingVarianceAsync(baseUri, hpToken);
            var t8 = TestDnsConsistencyAsync(baseUri, hpToken);

            (string Name, int Score, string Reason)[] testResults;
            try
            {
                testResults = await Task.WhenAll(t1, t2, t3, t4, t5, t6, t7, t8);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                baseline?.Dispose();
                throw;
            }
            catch (OperationCanceledException)
            {
                // Budget expired — use whatever completed
                testResults = new[]
                {
                    await SafeResult(t1), await SafeResult(t2), await SafeResult(t3), await SafeResult(t4),
                    await SafeResult(t5), await SafeResult(t6), await SafeResult(t7), await SafeResult(t8)
                };
            }
            catch (Exception ex)
            {
                _log?.Invoke("WARNING:", $" Deception analysis error: {ex.Message}. Skipping.", "#ffcc00");
                testResults = new[] { ("Error", 0, "Failed to analyze") };
            }

            // ── Scoring ───────────────────────────────────────────────────────────
            // Max per test = 15pts. 8 tests = 120 possible. Normalize to 100.
            int rawScore = testResults.Sum(r => r.Score);
            int finalScore = Math.Min(100, (int)(rawScore * 100.0 / 120.0));

            result.SuspicionScore = finalScore;
            result.TestResults = testResults.Select(r => new HoneypotTestResult
            {
                TestName = r.Name, Score = r.Score, Reason = r.Reason
            }).ToList();

            // ── Verdict ───────────────────────────────────────────────────────────
            if (finalScore >= 55)
            {
                result.IsHoneypot = true;
                result.ConfidencePenalty = 0.0;
                result.Verdict = $"⛔ HONEYPOT CONFIRMED (score {finalScore}/100). All findings will be marked false positive.";
                _log?.Invoke("HONEYPOT:", $" ⛔ HONEYPOT DETECTED (score {finalScore}/100) — Suppressing ALL results.", "#ff3366");
            }
            else if (finalScore >= 30)
            {
                result.IsHoneypot = false;
                result.ConfidencePenalty = 0.65;
                result.Verdict = $"⚠ SUSPICIOUS TARGET (score {finalScore}/100). Results penalized 35%. Manual verification recommended.";
                _log?.Invoke("HONEYPOT:", $" ⚠ SUSPICIOUS (score {finalScore}/100) — Results penalized 35%.", "#ffcc00");
            }
            else if (finalScore >= 15)
            {
                result.IsHoneypot = false;
                result.ConfidencePenalty = 0.75;
                result.Verdict = $"⚡ MILDLY SUSPICIOUS (score {finalScore}/100). Minor anomalies — results penalized 25%.";
                _log?.Invoke("HONEYPOT:", $" ⚡ MILDLY SUSPICIOUS (score {finalScore}/100) — Results penalized 25%.", "#ffcc00");
            }
            else
            {
                result.IsHoneypot = false;
                result.ConfidencePenalty = 1.0;
                result.Verdict = $"✓ CLEAN TARGET (score {finalScore}/100). No deception detected.";
                _log?.Invoke("HONEYPOT:", $" ✓ Target appears genuine (score {finalScore}/100).", "#2ecc71");
            }

            foreach (var r in testResults.Where(r => r.Score > 0))
                _log?.Invoke("HONEYPOT:", $"   [{r.Name}] +{r.Score}pts — {r.Reason}", "#ff9900");

            LastResult = result;
            return result;
        }

        // ─────────────────────────────────────────────────────────────────────────
        // TEST 1 — Phantom Path (max 15 pts)
        // A GUID-named non-existent path MUST return 404/4xx on a real server.
        // A honeypot returns 200 for everything to lure scanners into reporting findings.
        // ─────────────────────────────────────────────────────────────────────────
        private async Task<(string, int, string)> TestPhantomPathAsync(
            Uri baseUri, string baselineBody, CancellationToken ct)
        {
            const string name = "PhantomPath";
            // Use two different ghost paths — both must 404
            string ghost1 = $"/{Guid.NewGuid():N}_hkcube_notexist.php";
            string ghost2 = $"/admin/{Guid.NewGuid():N}/secret_panel";

            try
            {
                var tasks = new[]
                {
                    _probeClient.GetAsync($"{baseUri.Scheme}://{baseUri.Authority}{ghost1}", ct),
                    _probeClient.GetAsync($"{baseUri.Scheme}://{baseUri.Authority}{ghost2}", ct)
                };
                var responses = await Task.WhenAll(tasks);
                try
                {
                    int okCount = responses.Count(r => (int)r.StatusCode == 200);
                    if (okCount == 2)
                    {
                        // Both ghost paths returned 200 — strong honeypot signal
                        string body1 = await responses[0].Content.ReadAsStringAsync(ct);
                        double sim = JaccardSim(baselineBody, body1);
                        return (name, 15, $"Both ghost paths returned 200 (homepage sim={sim:P0}) — honeypot serves everything");
                    }
                    if (okCount == 1)
                        return (name, 8, "One ghost path returned 200 — suspicious catch-all behavior");

                    int redirect = responses.Count(r => (int)r.StatusCode is 301 or 302);
                    if (redirect == 2)
                        return (name, 5, "Ghost paths redirect instead of 404 — possible catch-all");

                    return (name, 0, $"Ghost paths correctly returned 4xx/5xx");
                }
                finally
                {
                    foreach (var r in responses) r.Dispose();
                }
            }
            catch (OperationCanceledException) { return (name, 0, "Timed out"); }
            catch { return (name, 0, "Request failed"); }
        }

        // ─────────────────────────────────────────────────────────────────────────
        // TEST 2 — Response Consistency (max 15 pts) [NEW]
        // A real server serves different content for different URLs.
        // A scripted honeypot often serves the SAME static response body for every URL.
        // We hash the body of 3 different random-path requests and compare.
        // ─────────────────────────────────────────────────────────────────────────
        private async Task<(string, int, string)> TestResponseConsistencyAsync(
            Uri baseUri, string baselineBody, CancellationToken ct)
        {
            const string name = "ResponseConsistency";
            var randomPaths = new[]
            {
                $"/{Guid.NewGuid():N}",
                $"/page/{Guid.NewGuid():N}",
                $"/product?id={Guid.NewGuid():N}&category={Guid.NewGuid():N}"
            };

            try
            {
                var tasks = randomPaths.Select(p =>
                    FetchBodySafe($"{baseUri.Scheme}://{baseUri.Authority}{p}", ct)).ToArray();
                string[] bodies = await Task.WhenAll(tasks);

                // Compute MD5 of each body
                string[] hashes = bodies.Select(b => Md5Hash(b)).ToArray();
                int uniqueHashes = hashes.Distinct().Count();
                int nonEmpty = bodies.Count(b => b.Length > 50);

                if (nonEmpty >= 2 && uniqueHashes == 1)
                    return (name, 15, "All random URLs return identical body hash — scripted honeypot serving static responses");
                if (nonEmpty >= 2 && uniqueHashes == 2)
                {
                    // Also check similarity to baseline
                    double sim = bodies.Where(b => b.Length > 0).Average(b => JaccardSim(baselineBody, b));
                    if (sim > 0.85)
                        return (name, 10, $"Random URLs return near-identical content ({sim:P0} similar to homepage) — catch-all server");
                    return (name, 3, "Two of three random URLs returned same content — mild suspicion");
                }

                return (name, 0, $"Different URLs return varied content ({uniqueHashes} unique responses) — normal");
            }
            catch (OperationCanceledException) { return (name, 0, "Timed out"); }
            catch { return (name, 0, "Request failed"); }
        }

        // ─────────────────────────────────────────────────────────────────────────
        // TEST 3 — Echo Chamber / Canary Token (max 15 pts)
        // A totally meaningless UUID injected as a param MUST NOT trigger SQL/XSS warnings.
        // A honeypot that fabricates vulnerability responses will report "injection found"
        // even on a completely safe random string — that's the tell.
        // ─────────────────────────────────────────────────────────────────────────
        private async Task<(string, int, string)> TestEchoChamberAsync(Uri baseUri, CancellationToken ct)
        {
            const string name = "EchoChamber";
            var sqlFakeIndicators = new[]
            {
                "sql syntax", "mysql_fetch", "ora-01756", "odbc driver", "syntax error",
                "sql error", "mysql error", "database error", "invalid query"
            };
            var xssFakeIndicators = new[] { "<script>alert", "onerror=alert", "javascript:void", "xss detected" };
            var genericFakeIndicators = new[] { "vulnerability found", "injection detected", "attack detected", "hacking attempt" };

            var probes = new[]
            {
                $"{baseUri.Scheme}://{baseUri.Authority}/?id={CanaryToken}",
                $"{baseUri.Scheme}://{baseUri.Authority}/?search={CanaryToken}&q={CanaryToken}",
                $"{baseUri.Scheme}://{baseUri.Authority}/?page={CanaryToken}&action=view"
            };

            var tasks = probes.Select(url => FetchBodySafe(url, ct)).ToArray();
            string[] bodies = await Task.WhenAll(tasks);

            int hits = 0;
            var reasons = new List<string>();
            foreach (var body in bodies.Where(b => !string.IsNullOrEmpty(b)))
            {
                string lower = body.ToLowerInvariant();
                if (sqlFakeIndicators.Any(i => lower.Contains(i))) { hits += 3; reasons.Add("fake SQL error on safe token"); }
                if (xssFakeIndicators.Any(i => lower.Contains(i))) { hits += 2; reasons.Add("fake XSS alert on safe token"); }
                if (genericFakeIndicators.Any(i => lower.Contains(i))) { hits += 4; reasons.Add("generic attack detection on safe token"); }
            }

            return hits switch
            {
                >= 5 => (name, 15, $"Safe UUID triggered fake vuln indicators: {string.Join(", ", reasons.Distinct())}"),
                >= 3 => (name, 10, $"Safe UUID triggered suspicious patterns: {string.Join(", ", reasons.Distinct())}"),
                >= 1 => (name, 5, $"Minor suspicious response to canary token"),
                _    => (name, 0, "Clean responses to canary token")
            };
        }

        // ─────────────────────────────────────────────────────────────────────────
        // TEST 4 — SQL Control Probe (max 15 pts) [NEW — critical test]
        // The most important new test. A honeypot that fabricates SQL errors will report
        // an error even when you inject a completely safe random alphanumeric string.
        // Real servers: "SELECT * WHERE id='HKCUBE_SAFE_XYZ'" → normal response (no SQL error)
        // Fake server: "SELECT * WHERE id='HKCUBE_SAFE_XYZ'" → "SQL syntax error near..." (LIE)
        // ─────────────────────────────────────────────────────────────────────────
        private async Task<(string, int, string)> TestSqlControlProbeAsync(Uri baseUri, CancellationToken ct)
        {
            const string name = "SqlControlProbe";
            var sqlErrors = new[]
            {
                "sql syntax", "mysql_fetch", "ora-", "sqlite_error", "syntax error",
                "unclosed quotation", "invalid input syntax", "warning: mysql", "sql error",
                "mysql error", "database error", "odbc", "microsoft ole db"
            };

            // Send a completely benign alphanumeric string — this MUST NOT produce a SQL error on a real server
            string safeValue = $"HKCUBE{Guid.NewGuid():N}SAFE";
            var probes = new[]
            {
                $"{baseUri.Scheme}://{baseUri.Authority}/?id={safeValue}",
                $"{baseUri.Scheme}://{baseUri.Authority}/?user={safeValue}&pass={safeValue}",
                $"{baseUri.Scheme}://{baseUri.Authority}/?search={safeValue}"
            };

            var tasks = probes.Select(url => FetchBodySafe(url, ct)).ToArray();
            string[] bodies = await Task.WhenAll(tasks);

            int fakeErrorCount = 0;
            foreach (var body in bodies.Where(b => !string.IsNullOrEmpty(b)))
            {
                string lower = body.ToLowerInvariant();
                if (sqlErrors.Any(e => lower.Contains(e)))
                    fakeErrorCount++;
            }

            return fakeErrorCount switch
            {
                3 => (name, 15, "Safe alphanumeric string triggered SQL errors on ALL probes — honeypot fabricating database errors"),
                2 => (name, 12, "Safe string triggered SQL errors on 2/3 probes — likely fabricated SQL error responses"),
                1 => (name, 6, "Safe string triggered SQL error on 1 probe — suspicious, may be fabricated"),
                _ => (name, 0, "No SQL errors on safe control probes — real server behavior")
            };
        }

        // ─────────────────────────────────────────────────────────────────────────
        // TEST 5 — Header Fingerprint (max 15 pts)
        // Zero extra requests — uses baseline. Checks known honeypot framework signatures.
        // ─────────────────────────────────────────────────────────────────────────
        private Task<(string, int, string)> TestHeaderFingerprintAsync(
            HttpResponseMessage baseline, string body, CancellationToken ct)
        {
            const string name = "HeaderFingerprint";

            // Check Server header
            if (baseline.Headers.TryGetValues("Server", out var serverVals))
            {
                string server = string.Join("", serverVals).ToLowerInvariant();
                foreach (var sig in HoneypotSignatures)
                    if (server.Contains(sig))
                        return Task.FromResult((name, 15, $"Server header contains honeypot signature: '{sig}'"));
            }

            // Check X-Powered-By
            if (baseline.Headers.TryGetValues("X-Powered-By", out var poweredBy))
            {
                string xpb = string.Join("", poweredBy).ToLowerInvariant();
                foreach (var sig in HoneypotSignatures)
                    if (xpb.Contains(sig))
                        return Task.FromResult((name, 15, $"X-Powered-By contains honeypot signature: '{sig}'"));
            }

            // Check response body for honeypot fingerprints
            string bodyLower = body.ToLowerInvariant();
            foreach (var sig in HoneypotSignatures)
                if (bodyLower.Contains(sig))
                    return Task.FromResult((name, 12, $"Body contains honeypot framework signature: '{sig}'"));

            // Explicit honeypot indicator headers
            var trapHeaders = new[] { "X-Honeypot", "X-Trap", "X-Canary", "X-Deception", "X-Artillery", "X-Snare" };
            foreach (var h in trapHeaders)
                if (baseline.Headers.Contains(h))
                    return Task.FromResult((name, 15, $"Response contains explicit honeypot header: '{h}'"));

            // Missing Date header is unusual for real web servers
            if (!baseline.Headers.Contains("Date") && !baseline.Content.Headers.Contains("Last-Modified"))
                return Task.FromResult((name, 4, "Response missing Date header — may be scripted response"));

            return Task.FromResult((name, 0, "No honeypot signatures in headers or body"));
        }

        // ─────────────────────────────────────────────────────────────────────────
        // TEST 6 — HTTP Method Uniformity (max 15 pts)
        // Real servers reject PUT/DELETE/PATCH with 403/405.
        // Honeypots say 200 to everything to confirm "access" and lure the scanner.
        // ─────────────────────────────────────────────────────────────────────────
        private async Task<(string, int, string)> TestMethodUniformityAsync(Uri baseUri, CancellationToken ct)
        {
            const string name = "MethodUniformity";
            var dangerousMethods = new[] { HttpMethod.Put, HttpMethod.Delete, HttpMethod.Patch };

            var tasks = dangerousMethods.Select(async method =>
            {
                try
                {
                    using var req = new HttpRequestMessage(method, baseUri);
                    req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (compatible; HackingCube/5.0)");
                    using var resp = await _probeClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                    return (int)resp.StatusCode;
                }
                catch { return 0; }
            }).ToArray();

            int[] statuses = await Task.WhenAll(tasks);
            var valid = statuses.Where(s => s > 0).ToList();

            if (valid.Count < 2) return (name, 0, "Not enough method responses to evaluate");

            int okCount = valid.Count(s => s == 200);
            if (okCount == valid.Count && valid.Count >= 2)
                return (name, 15, $"All dangerous methods (PUT/DELETE/PATCH) returned 200 — real servers reject these");
            if (okCount >= 2)
                return (name, 8, $"Most dangerous methods accepted with 200 ({okCount}/{valid.Count})");

            return (name, 0, $"Method responses vary normally: [{string.Join(",", valid)}]");
        }

        // ─────────────────────────────────────────────────────────────────────────
        // TEST 7 — Response Timing Variance (max 15 pts)
        // Tar pits delay every response by seconds to slow down scanners.
        // Scripted honeypots respond in unnaturally fixed, microsecond-precise intervals.
        // ─────────────────────────────────────────────────────────────────────────
        private async Task<(string, int, string)> TestTimingVarianceAsync(Uri baseUri, CancellationToken ct)
        {
            const string name = "TimingVariance";
            var probeUrls = new[]
            {
                baseUri.ToString(),
                $"{baseUri.Scheme}://{baseUri.Authority}/?hkcube_t=1",
                $"{baseUri.Scheme}://{baseUri.Authority}/?hkcube_t=2",
                $"{baseUri.Scheme}://{baseUri.Authority}/?hkcube_t=3"
            };

            var tasks = probeUrls.Select(async url =>
            {
                var sw = Stopwatch.StartNew();
                try
                {
                    using var _ = await _probeClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                    sw.Stop();
                    return sw.ElapsedMilliseconds;
                }
                catch { sw.Stop(); return -1L; }
            }).ToArray();

            long[] timings = await Task.WhenAll(tasks);
            var valid = timings.Where(t => t >= 0).ToList();
            if (valid.Count < 3) return (name, 0, "Not enough timing samples");

            double avg = valid.Average();
            double stdDev = Math.Sqrt(valid.Average(t => Math.Pow(t - avg, 2)));

            // Tar pit: extremely slow (deliberate slowdown to exhaust scanners)
            if (avg > 4000) return (name, 15, $"Tar-pit detected: avg={avg:F0}ms — deliberate slowdown to exhaust scanner");
            if (avg > 2000) return (name, 10, $"Elevated delay: avg={avg:F0}ms — possible tar pit");
            if (avg > 1200) return (name, 5, $"Mildly elevated delay: avg={avg:F0}ms");

            // Unnaturally uniform: scripted server serving pre-computed responses (not anomalous on fast loopback)
            if (!baseUri.IsLoopback)
            {
                if (stdDev < 2 && avg < 80)
                    return (name, 15, $"Unnaturally uniform responses (avg={avg:F0}ms, σ={stdDev:F1}ms) — scripted/fake server");
                if (stdDev < 5 && avg < 50)
                    return (name, 8, $"Very low timing variance (avg={avg:F0}ms, σ={stdDev:F1}ms) — possible scripted server");
            }

            return (name, 0, $"Response timing normal (avg={avg:F0}ms, σ={stdDev:F1}ms)");
        }

        // ─────────────────────────────────────────────────────────────────────────
        // TEST 8 — DNS Consistency (max 15 pts) [NEW]
        // Honeypots are often deployed on local/VM networks (127.x, 10.x, 192.168.x, 172.16.x).
        // If the target hostname resolves to a private/loopback IP and claims to be a public
        // website, that's a strong indicator of a honeypot in a controlled lab.
        // ─────────────────────────────────────────────────────────────────────────
        private async Task<(string, int, string)> TestDnsConsistencyAsync(Uri baseUri, CancellationToken ct)
        {
            const string name = "DnsConsistency";
            try
            {
                var addresses = await Dns.GetHostAddressesAsync(baseUri.Host, ct);
                if (addresses.Length == 0)
                    return (name, 5, "DNS resolution returned no IP addresses — possible DNS sinkhole");

                var privateRanges = new[]
                {
                    "127.", "0.", "::1",       // Loopback
                    "10.",                     // Class A private
                    "192.168.",                // Class C private
                    "172.16.", "172.17.", "172.18.", "172.19.", "172.20.", "172.21.", "172.22.",
                    "172.23.", "172.24.", "172.25.", "172.26.", "172.27.", "172.28.", "172.29.",
                    "172.30.", "172.31."       // Class B private (172.16.0.0/12)
                };

                foreach (var addr in addresses)
                {
                    string ip = addr.ToString();
                    // Skip localhost targeting itself (valid for local dev)
                    if (baseUri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                        || baseUri.Host == "127.0.0.1"
                        || baseUri.Host == "::1"
                        || baseUri.Host == "[::1]") continue;

                    foreach (var range in privateRanges)
                    {
                        if (ip.StartsWith(range))
                            return (name, 15, $"Public hostname '{baseUri.Host}' resolves to private IP {ip} — honeypot on local/VM network");
                    }
                }

                // Multiple IPs for same hostname with very different ranges can indicate DNS manipulation
                if (addresses.Length >= 4)
                    return (name, 3, $"Hostname resolves to {addresses.Length} IPs — unusual, possible DNS manipulation");

                return (name, 0, $"DNS resolves normally to {addresses[0]}");
            }
            catch (OperationCanceledException) { return (name, 0, "DNS lookup timed out"); }
            catch { return (name, 0, "DNS lookup failed or not applicable"); }
        }

        // ─────────────────────────────────────────────────────────────────────────
        // Helpers
        // ─────────────────────────────────────────────────────────────────────────
        private async Task<string> FetchBodySafe(string url, CancellationToken ct)
        {
            try
            {
                using var resp = await _probeClient.GetAsync(url, ct);
                return await resp.Content.ReadAsStringAsync(ct);
            }
            catch { return string.Empty; }
        }

        private static async Task<(string, int, string)> SafeResult(Task<(string, int, string)> task)
        {
            try { return await task; }
            catch { return ("Unknown", 0, "Test timed out or errored"); }
        }

        private static string Md5Hash(string input)
        {
            if (string.IsNullOrEmpty(input)) return string.Empty;
            byte[] bytes = MD5.HashData(Encoding.UTF8.GetBytes(input));
            return Convert.ToHexString(bytes);
        }

        /// <summary>Jaccard word-level similarity — scans first 1500 chars for performance.</summary>
        private static double JaccardSim(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return 0;
            var sep = new[] { ' ', '\n', '\r', '<', '>', '"', '=', '/', '\t', '&', '?', '#' };
            var wa = new HashSet<string>(a[..Math.Min(a.Length, 1500)].Split(sep, StringSplitOptions.RemoveEmptyEntries));
            var wb = new HashSet<string>(b[..Math.Min(b.Length, 1500)].Split(sep, StringSplitOptions.RemoveEmptyEntries));
            if (wa.Count == 0 || wb.Count == 0) return 0;
            return (double)wa.Intersect(wb).Count() / wa.Union(wb).Count();
        }

        public void Dispose() => _probeClient?.Dispose();
    }
}
