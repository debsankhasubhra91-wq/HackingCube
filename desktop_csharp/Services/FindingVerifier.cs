using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using desktop_csharp.Core;

namespace desktop_csharp.Services
{
    /// <summary>
    /// Finding Verifier — Eliminates false positives at the individual finding level.
    ///
    /// ARCHITECTURE: After every vulnerability is detected by VulnEngine, this service
    /// sends a "control probe" with a provably safe/nonsensical payload to the same endpoint.
    /// If the server responds the same way to the SAFE payload as to the ATTACK payload,
    /// the server is lying (honeypot behavior) and the finding is a false positive.
    ///
    /// VERIFICATION LOGIC PER VULNERABILITY TYPE:
    ///   - SQL Injection  : Control probe = safe alphanumeric string. Real SQLi: error only on injection.
    ///                      Honeypot: error on BOTH payloads → fake.
    ///   - XSS            : Control probe = harmless alphanumeric. Real XSS: only attack payload reflects.
    ///                      Honeypot: reflects anything as XSS → fake.
    ///   - LFI            : Control probe = random nonsense path. Real LFI: only traversal sequences work.
    ///                      Honeypot: reports /etc/passwd for any input → fake.
    ///   - Command Inject : Control probe = safe string. Real CMDi: uid=/gid= only for shell metachar payloads.
    ///   - 500 Errors     : Baseline check — if the endpoint always returns 500 (error for everything) → ignore.
    ///   - Open Redirect  : Verify the redirect actually points to the evil domain.
    ///   - Generic        : Cross-compare confidence using harmless variation.
    ///
    /// The verifier runs in parallel for all findings. Budget = 10 seconds max.
    /// </summary>
    public class FindingVerifier : IDisposable
    {
        private readonly HttpClient _verifyClient;
        private readonly Action<string, string, string>? _log;

        // Safe control tokens — must NEVER trigger any real vulnerability
        private static readonly string SafeControlToken = $"HKCUBEsafe{Guid.NewGuid():N}";
        private static readonly string SafePathToken    = $"hkcube_safe_{Guid.NewGuid():N}";

        public FindingVerifier(int timeoutMs = 6000, Action<string, string, string>? log = null)
        {
            _log = log;
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                MaxConnectionsPerServer = 20,
                ConnectTimeout = TimeSpan.FromSeconds(2),
                SslOptions = new System.Net.Security.SslClientAuthenticationOptions
                {
                    RemoteCertificateValidationCallback = delegate { return true; }
                }
            };
            _verifyClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromMilliseconds(Math.Min(timeoutMs, 8000))
            };
            _verifyClient.DefaultRequestHeaders.TryAddWithoutValidation(
                "User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");
            foreach (var kvp in GlobalConfig.GetParsedHeaders())
                _verifyClient.DefaultRequestHeaders.TryAddWithoutValidation(kvp.Key, kvp.Value);
            if (!string.IsNullOrWhiteSpace(GlobalConfig.GlobalCookies))
                _verifyClient.DefaultRequestHeaders.TryAddWithoutValidation("Cookie", GlobalConfig.GlobalCookies.Trim());
        }

        /// <summary>
        /// Verifies a list of findings in parallel. Returns the same list with:
        /// - Confirmed findings: Status = Open, Confidence raised/kept
        /// - Unverified findings: Confidence halved, note added to Evidence
        /// - False positives: Status = FalsePositive, Confidence = 0, Evidence updated
        /// Budget: 10 seconds for all findings combined.
        /// </summary>
        public async Task<List<VulnerabilityReport>> VerifyFindingsAsync(
            List<VulnerabilityReport> findings, CancellationToken ct)
        {
            if (findings.Count == 0) return findings;

            _log?.Invoke("VERIFY:", $" Cross-validating {findings.Count} finding(s) with control probes...", "#00e5ff");

            using var verifyCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            verifyCts.CancelAfter(TimeSpan.FromSeconds(10));
            var verifyToken = verifyCts.Token;

            // Run all verifications in parallel (max 8 concurrent)
            using var sem = new System.Threading.SemaphoreSlim(8, 8);
            var tasks = findings.Select(f => Task.Run(async () =>
            {
                await sem.WaitAsync(verifyToken);
                try { await VerifySingleFindingAsync(f, verifyToken); }
                catch (OperationCanceledException) { /* Budget expired */ }
                catch { /* Never crash on verification error */ }
                finally { sem.Release(); }
            }, verifyToken));

            try { await Task.WhenAll(tasks); }
            catch { /* Some verifications may fail — that's ok */ }

            int confirmed = findings.Count(f => f.Status == FindingStatus.Open && f.Confidence >= 0.75);
            int falsePos  = findings.Count(f => f.Status == FindingStatus.FalsePositive);
            _log?.Invoke("VERIFY:", $" Verification complete — {confirmed} confirmed, {falsePos} false positive(s) removed.", "#2ecc71");

            return findings;
        }

        /// <summary>
        /// Verifies a single finding using the appropriate control probe strategy.
        /// </summary>
        private async Task VerifySingleFindingAsync(VulnerabilityReport finding, CancellationToken ct)
        {
            // Skip findings that are already marked false positive (e.g. by honeypot detector)
            if (finding.Status == FindingStatus.FalsePositive) return;

            // Skip findings without an affected path (can't verify without a target URL)
            if (string.IsNullOrEmpty(finding.AffectedPath)) return;

            switch (finding.Category)
            {
                case VulnCategory.SqlInjection:
                    await VerifySqlInjectionAsync(finding, ct);
                    break;
                case VulnCategory.CrossSiteScripting:
                    await VerifyXssAsync(finding, ct);
                    break;
                case VulnCategory.LocalFileInclusion:
                    await VerifyLfiAsync(finding, ct);
                    break;
                case VulnCategory.Unknown:
                    if (finding.Title.Contains("Command", StringComparison.OrdinalIgnoreCase) ||
                        finding.Title.Contains("CMDi", StringComparison.OrdinalIgnoreCase))
                        await VerifyCommandInjectionAsync(finding, ct);
                    else
                        await VerifyGenericAsync(finding, ct);
                    break;
                case VulnCategory.OpenRedirect:
                    await VerifyOpenRedirectAsync(finding, ct);
                    break;
                default:
                    // For other categories (CORS, headers, etc.) — perform generic endpoint consistency check
                    await VerifyGenericAsync(finding, ct);
                    break;
            }
        }

        // ─────────────────────────────────────────────────────────────────────────
        // SQL Injection Verifier
        // Logic: Send a safe alphanumeric string to the same parameter.
        // Real SQLi: Error appears ONLY with injection chars (', --, UNION, etc.)
        // Fake SQLi: Error appears with EVERY value including safe strings → false positive.
        // ─────────────────────────────────────────────────────────────────────────
        private async Task VerifySqlInjectionAsync(VulnerabilityReport finding, CancellationToken ct)
        {
            string controlUrl = InjectControlToken(finding.AffectedPath, finding.VulnerableParameter, SafeControlToken);
            if (controlUrl == finding.AffectedPath) return; // Couldn't build control URL

            string controlBody = await FetchBodySafe(controlUrl, ct);
            if (string.IsNullOrEmpty(controlBody)) return;

            string lower = controlBody.ToLowerInvariant();
            var sqlErrors = new[]
            {
                "sql syntax", "mysql_fetch", "ora-", "sqlite_error", "syntax error",
                "unclosed quotation", "invalid input syntax", "warning: mysql",
                "odbc", "microsoft ole db", "sql error", "database error"
            };

            bool controlTriggersError = sqlErrors.Any(e => lower.Contains(e));
            if (controlTriggersError)
            {
                MarkFalsePositive(finding,
                    $"[FALSE POSITIVE — CONTROL PROBE: Safe token '{SafeControlToken}' also triggered SQL error indicators. " +
                    $"Server reports SQL errors for ALL inputs → honeypot or misconfigured error page. Original: {finding.Evidence}]");
                _log?.Invoke("VERIFY:", $" ✗ SQL false positive: {finding.Title} (control probe triggered same error)", "#ff3366");
            }
            else
            {
                // Genuine — only the attack payload triggers the error
                finding.Confidence = Math.Min(1.0, finding.Confidence + 0.05);
                finding.Evidence = "[✓ VERIFIED — Control probe clean; attack payload uniquely triggers error] " + finding.Evidence;
                _log?.Invoke("VERIFY:", $" ✓ SQL confirmed: {finding.Title}", "#2ecc71");
            }
        }

        // ─────────────────────────────────────────────────────────────────────────
        // XSS Verifier
        // Logic: Send a safe alphanumeric string to the same parameter.
        // Real XSS: Only the attack payload (<script>, <svg>, onerror=) is reflected raw.
        // Fake XSS: Server reports "XSS detected" or reflects anything → false positive.
        // ─────────────────────────────────────────────────────────────────────────
        private async Task VerifyXssAsync(VulnerabilityReport finding, CancellationToken ct)
        {
            string controlUrl = InjectControlToken(finding.AffectedPath, finding.VulnerableParameter, SafeControlToken);
            if (controlUrl == finding.AffectedPath) return;

            string controlBody = await FetchBodySafe(controlUrl, ct);
            if (string.IsNullOrEmpty(controlBody)) return;

            string lower = controlBody.ToLowerInvariant();
            var fakeXssIndicators = new[]
            {
                "xss detected", "cross-site scripting detected", "xss attack", "script injection detected",
                "javascript:void", "onerror=alert", "<script>alert"
            };

            // The control token itself should NOT appear as a reflection of an XSS payload
            bool controlTriggersFakeXss = fakeXssIndicators.Any(i => lower.Contains(i));
            // Also: if control body contains the SafeControlToken (reflected) and it looks like XSS reporting
            bool controlReflectedAsAttack = lower.Contains(SafeControlToken.ToLowerInvariant())
                && (lower.Contains("attack") || lower.Contains("detected") || lower.Contains("blocked"));

            if (controlTriggersFakeXss || controlReflectedAsAttack)
            {
                MarkFalsePositive(finding,
                    $"[FALSE POSITIVE — CONTROL PROBE: Safe token triggered XSS-like response from server. " +
                    $"Server reports XSS for safe strings → honeypot or overly-aggressive WAF. Original: {finding.Evidence}]");
                _log?.Invoke("VERIFY:", $" ✗ XSS false positive: {finding.Title}", "#ff3366");
            }
            else
            {
                finding.Confidence = Math.Min(1.0, finding.Confidence + 0.05);
                finding.Evidence = "[✓ VERIFIED — Control probe clean] " + finding.Evidence;
                _log?.Invoke("VERIFY:", $" ✓ XSS confirmed: {finding.Title}", "#2ecc71");
            }
        }

        // ─────────────────────────────────────────────────────────────────────────
        // LFI Verifier
        // Logic: Send a completely fake path that doesn't exist on any OS.
        // Real LFI: Only actual traversal sequences like ../../../etc/passwd work.
        // Fake LFI: Server shows /etc/passwd content for ANY path input → fake.
        // ─────────────────────────────────────────────────────────────────────────
        private async Task VerifyLfiAsync(VulnerabilityReport finding, CancellationToken ct)
        {
            string controlUrl = InjectControlToken(finding.AffectedPath, finding.VulnerableParameter,
                $"/hkcube/nonexistent/fakepath/{SafePathToken}.txt");
            if (controlUrl == finding.AffectedPath) return;

            string controlBody = await FetchBodySafe(controlUrl, ct);
            if (string.IsNullOrEmpty(controlBody)) return;

            string lower = controlBody.ToLowerInvariant();
            // Indicators of fabricated /etc/passwd content
            var lfiIndicators = new[]
            {
                "root:x:0:0", "root:!:0:0", "[boot loader]", "[operating systems]",
                "etc/shadow", "/bin/bash", "/bin/sh"
            };

            if (lfiIndicators.Any(i => lower.Contains(i)))
            {
                MarkFalsePositive(finding,
                    $"[FALSE POSITIVE — CONTROL PROBE: Fake path '{SafePathToken}' returned LFI indicators. " +
                    $"Server returns /etc/passwd content for ALL paths → honeypot. Original: {finding.Evidence}]");
                _log?.Invoke("VERIFY:", $" ✗ LFI false positive: {finding.Title}", "#ff3366");
            }
            else
            {
                finding.Confidence = Math.Min(1.0, finding.Confidence + 0.05);
                finding.Evidence = "[✓ VERIFIED — Control path clean] " + finding.Evidence;
            }
        }

        // ─────────────────────────────────────────────────────────────────────────
        // Command Injection Verifier
        // Logic: Send a safe harmless value. Real CMDi only works with shell metacharacters.
        // Fake CMDi: Reports "uid=0(root)" for safe strings → honeypot.
        // ─────────────────────────────────────────────────────────────────────────
        private async Task VerifyCommandInjectionAsync(VulnerabilityReport finding, CancellationToken ct)
        {
            string controlUrl = InjectControlToken(finding.AffectedPath, finding.VulnerableParameter, SafeControlToken);
            if (controlUrl == finding.AffectedPath) return;

            string controlBody = await FetchBodySafe(controlUrl, ct);
            if (string.IsNullOrEmpty(controlBody)) return;

            string lower = controlBody.ToLowerInvariant();
            var cmdIndicators = new[] { "uid=", "gid=", "root:x:0:0", "/bin/bash", "root:!:0:0" };

            if (cmdIndicators.Any(i => lower.Contains(i)))
            {
                MarkFalsePositive(finding,
                    $"[FALSE POSITIVE — CONTROL PROBE: Safe token triggered command output indicators. " +
                    $"Server reports shell output for all inputs → honeypot. Original: {finding.Evidence}]");
                _log?.Invoke("VERIFY:", $" ✗ CMDi false positive: {finding.Title}", "#ff3366");
            }
            else
            {
                finding.Confidence = Math.Min(1.0, finding.Confidence + 0.05);
                finding.Evidence = "[✓ VERIFIED — Control probe clean] " + finding.Evidence;
            }
        }

        // ─────────────────────────────────────────────────────────────────────────
        // Open Redirect Verifier
        // Logic: Re-probe the URL and verify the redirect Location header actually
        // points to the evil domain. Some honeypots report redirect without actually doing it.
        // ─────────────────────────────────────────────────────────────────────────
        private async Task VerifyOpenRedirectAsync(VulnerabilityReport finding, CancellationToken ct)
        {
            try
            {
                using var resp = await _verifyClient.GetAsync(finding.AffectedPath, ct);
                bool hasRedirect = resp.StatusCode == System.Net.HttpStatusCode.MovedPermanently
                    || resp.StatusCode == System.Net.HttpStatusCode.Found
                    || resp.StatusCode == System.Net.HttpStatusCode.TemporaryRedirect
                    || resp.StatusCode == System.Net.HttpStatusCode.PermanentRedirect;

                if (!hasRedirect)
                {
                    // Not actually redirecting — downgrade confidence
                    finding.Confidence = Math.Round(finding.Confidence * 0.4, 3);
                    finding.Evidence = "[⚠ UNVERIFIED — Re-probe did not produce redirect. Possible false positive.] " + finding.Evidence;
                    if (finding.Confidence < 0.5) finding.Status = FindingStatus.FalsePositive;
                }
                else
                {
                    string location = resp.Headers.Location?.ToString() ?? "";
                    if (location.Contains("evil-hkcube-test.com", StringComparison.OrdinalIgnoreCase))
                    {
                        finding.Confidence = Math.Min(1.0, finding.Confidence + 0.1);
                        finding.Evidence = "[✓ VERIFIED — Redirect confirmed to evil domain] " + finding.Evidence;
                        _log?.Invoke("VERIFY:", $" ✓ Open Redirect confirmed: {finding.AffectedPath}", "#2ecc71");
                    }
                    else
                    {
                        // Redirect exists but not to our probe domain — reduce confidence
                        finding.Confidence = Math.Round(finding.Confidence * 0.6, 3);
                        finding.Evidence = $"[⚠ PARTIAL — Redirects to '{location}' not our probe domain] " + finding.Evidence;
                    }
                }
            }
            catch { /* Network error during re-verification — keep original confidence */ }
        }

        // ─────────────────────────────────────────────────────────────────────────
        // Generic Verifier
        // For findings without a specific verifier (CORS, headers, misc).
        // Performs a basic endpoint reachability check: if the endpoint is completely
        // unreachable, the finding cannot be trusted.
        // ─────────────────────────────────────────────────────────────────────────
        private async Task VerifyGenericAsync(VulnerabilityReport finding, CancellationToken ct)
        {
            // For header/config-based findings, just confirm the endpoint responds
            try
            {
                using var resp = await _verifyClient.GetAsync(finding.AffectedPath, ct);
                if (resp == null || (int)resp.StatusCode >= 500)
                {
                    // Endpoint errors on all requests — can't trust finding
                    finding.Confidence = Math.Round(finding.Confidence * 0.6, 3);
                    finding.Evidence = "[⚠ UNVERIFIED — Endpoint returns server errors for all probes] " + finding.Evidence;
                }
                // Otherwise, finding stands as-is
            }
            catch { /* If we can't reach it, don't penalize — might just be timeout */ }
        }

        // ─────────────────────────────────────────────────────────────────────────
        // Helpers
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Injects a control token into the specified parameter of a URL's query string.
        /// If paramName is empty or not found, tries the first available parameter.
        /// </summary>
        private static string InjectControlToken(string url, string paramName, string token)
        {
            try
            {
                var uri = new Uri(url);
                string query = uri.Query.TrimStart('?');
                if (string.IsNullOrEmpty(query)) return url;

                // Parse and replace param value with control token
                var parts = query.Split('&');
                bool replaced = false;
                for (int i = 0; i < parts.Length; i++)
                {
                    int eq = parts[i].IndexOf('=');
                    if (eq < 0) continue;
                    string key = Uri.UnescapeDataString(parts[i][..eq]);
                    bool isTarget = string.IsNullOrEmpty(paramName)
                        ? i == 0
                        : key.Equals(paramName, StringComparison.OrdinalIgnoreCase);
                    if (isTarget)
                    {
                        parts[i] = Uri.EscapeDataString(key) + "=" + Uri.EscapeDataString(token);
                        replaced = true;
                        break;
                    }
                }

                if (!replaced) return url;
                string newQuery = string.Join("&", parts);
                return $"{uri.Scheme}://{uri.Authority}{uri.AbsolutePath}?{newQuery}";
            }
            catch { return url; }
        }

        private static void MarkFalsePositive(VulnerabilityReport finding, string reason)
        {
            finding.Status     = FindingStatus.FalsePositive;
            finding.Confidence = 0.0;
            finding.Evidence   = reason;
        }

        private async Task<string> FetchBodySafe(string url, CancellationToken ct)
        {
            try
            {
                using var resp = await _verifyClient.GetAsync(url, ct);
                return await resp.Content.ReadAsStringAsync(ct);
            }
            catch { return string.Empty; }
        }

        public void Dispose() => _verifyClient?.Dispose();
    }
}
