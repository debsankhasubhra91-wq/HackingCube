using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using desktop_csharp.Core;

namespace desktop_csharp.Services
{
    /// <summary>
    /// Hunts for hidden/sensitive files on a web server using:
    /// 1) HTML/robots.txt/sitemap crawl-based link extraction
    /// 2) High-value known specific paths
    /// 3) Wordlist attack (scaled by scan profile)
    /// Progress is reported live via the onProgress callback.
    /// </summary>
    public class HiddenFileScanner
    {
        private readonly EthicalHttpClient _httpClient;
        private readonly Action<string, string, string>? _log;
        private readonly Action<int, int, string>? _onProgress; // (completed, total, message)
        private int _findingIdCounter = 5000;

        // ─────────────────────────────────────────────────────────────
        // EXTENSION TABLE: risk classification per file type
        // ─────────────────────────────────────────────────────────────
        private static readonly (string ext, SeverityLevel sev, string cwe, string reason)[] Extensions =
        {
            (".sql",    SeverityLevel.Critical, "CWE-312", "SQL dump may contain all user data and credentials"),
            (".db",     SeverityLevel.Critical, "CWE-312", "Database file directly accessible on web server"),
            (".sqlite", SeverityLevel.Critical, "CWE-312", "SQLite database directly accessible"),
            (".mdb",    SeverityLevel.Critical, "CWE-312", "MS Access database directly accessible"),
            (".dump",   SeverityLevel.Critical, "CWE-312", "Database dump exposed publicly"),
            (".env",    SeverityLevel.Critical, "CWE-312", "Environment file may contain API keys and secrets"),
            (".key",    SeverityLevel.Critical, "CWE-312", "Private key file exposed publicly"),
            (".pem",    SeverityLevel.Critical, "CWE-312", "PEM certificate/key file exposed"),
            (".p12",    SeverityLevel.Critical, "CWE-312", "PKCS#12 cert/key file exposed"),
            (".pfx",    SeverityLevel.Critical, "CWE-312", "PFX certificate store exposed"),
            (".bak",    SeverityLevel.Critical, "CWE-530", "Backup file may contain source code or config secrets"),
            (".backup", SeverityLevel.High,     "CWE-530", "Backup file may contain sensitive data"),
            (".old",    SeverityLevel.High,     "CWE-530", "Old file version may expose prior configuration"),
            (".orig",   SeverityLevel.High,     "CWE-530", "Original file copy may expose configuration"),
            (".zip",    SeverityLevel.High,     "CWE-538", "ZIP archive may contain full application source"),
            (".tar.gz", SeverityLevel.High,     "CWE-538", "Compressed archive may contain sensitive data"),
            (".tgz",    SeverityLevel.High,     "CWE-538", "Compressed archive may contain sensitive data"),
            (".tar",    SeverityLevel.High,     "CWE-538", "TAR archive may contain application files"),
            (".rar",    SeverityLevel.High,     "CWE-538", "RAR archive may contain application files"),
            (".7z",     SeverityLevel.High,     "CWE-538", "7-Zip archive may contain sensitive data"),
            (".gz",     SeverityLevel.High,     "CWE-538", "GZIP file may contain database or log data"),
            (".war",    SeverityLevel.High,     "CWE-538", "Java WAR deployment file exposed"),
            (".jar",    SeverityLevel.High,     "CWE-538", "Java JAR file may contain compiled source"),
            (".log",    SeverityLevel.High,     "CWE-532", "Log file may contain credentials or stack traces"),
            (".pdf",    SeverityLevel.Medium,   "CWE-200", "PDF document may contain sensitive business data"),
            (".doc",    SeverityLevel.Medium,   "CWE-200", "Word document exposed publicly"),
            (".docx",   SeverityLevel.Medium,   "CWE-200", "Word document exposed publicly"),
            (".xls",    SeverityLevel.Medium,   "CWE-200", "Excel spreadsheet may contain sensitive data"),
            (".xlsx",   SeverityLevel.Medium,   "CWE-200", "Excel spreadsheet may contain sensitive data"),
            (".csv",    SeverityLevel.Medium,   "CWE-200", "CSV export may contain user or financial data"),
            (".yaml",   SeverityLevel.Medium,   "CWE-200", "YAML config file may contain secrets"),
            (".yml",    SeverityLevel.Medium,   "CWE-200", "YAML config file may contain secrets"),
            (".ini",    SeverityLevel.Medium,   "CWE-200", "INI config file may contain credentials"),
            (".conf",   SeverityLevel.Medium,   "CWE-200", "Config file may contain infrastructure secrets"),
            (".config", SeverityLevel.Medium,   "CWE-200", "Config file may contain database credentials"),
            (".xml",    SeverityLevel.Low,      "CWE-200", "XML file exposed — check for configuration data"),
            (".json",   SeverityLevel.Low,      "CWE-200", "JSON file exposed — review for API keys or config"),
            (".txt",    SeverityLevel.Low,      "CWE-200", "Text file exposed — review for sensitive content"),
        };

        // ─────────────────────────────────────────────────────────────
        // WORDLISTS (TARGETED — not combinatorial by default)
        // ─────────────────────────────────────────────────────────────

        // Curated high-value paths that are actually found in the wild
        private static readonly string[] HighValuePaths =
        {
            // Environment / secrets
            "/.env", "/.env.bak", "/.env.old", "/.env.backup", "/.env.save", "/.env.local",
            "/.env.production", "/.env.staging", "/.env.example",
            // Git / version control
            "/.git/config", "/.git/HEAD", "/.gitignore",
            // Keys
            "/id_rsa", "/id_dsa", "/private.key", "/server.key", "/server.pem",
            "/ssl.key", "/ssl.pem", "/cert.pem", "/certificate.pem",
            // SQL dumps
            "/backup.sql", "/database.sql", "/db.sql", "/dump.sql", "/data.sql",
            "/export.sql", "/users.sql", "/schema.sql",
            // Archives
            "/backup.zip", "/backup.tar.gz", "/backup.rar", "/backup.7z",
            "/site.zip", "/site.tar.gz", "/www.zip", "/html.zip", "/web.zip",
            "/db.zip", "/database.zip", "/files.zip",
            // Log files
            "/error.log", "/error_log", "/access.log", "/access_log",
            "/php_errors.log", "/debug.log", "/app.log", "/application.log",
            "/system.log", "/server.log",
            // Laravel / PHP
            "/storage/logs/laravel.log", "/storage/logs/",
            // WordPress
            "/wp-content/debug.log", "/wp-config.php.bak", "/wp-config.php.old",
            // Config
            "/config.json", "/config.yaml", "/config.yml", "/config.xml",
            "/settings.json", "/settings.yaml",
            "/application.properties", "/application.yml",
            "/docker-compose.yml", "/Dockerfile",
            // Common exports
            "/users.csv", "/customers.csv", "/emails.csv", "/members.csv",
            "/accounts.csv", "/orders.csv", "/passwords.txt",
            // DB backups in subdirs
            "/backup/database.sql", "/backup/backup.sql", "/backup/db.sql",
            "/backups/database.sql", "/backups/backup.zip",
            "/backup/site.zip", "/backup/files.zip",
            // PDFs in common locations
            "/documents/", "/reports/", "/files/", "/downloads/",
        };

        // Extended wordlist used only for FullScan / Deep Scan
        private static readonly string[] ExtendedBaseNames =
        {
            "backup", "database", "db", "dump", "export", "data",
            "users", "accounts", "customers", "members", "passwords",
            "config", "settings", "credentials", "secrets", "private",
            "site", "web", "www", "app", "files", "archive",
            "2023", "2024", "2025", "v1", "v2", "latest", "prod",
        };

        private static readonly string[] ExtendedExtensions =
        {
            ".sql", ".zip", ".tar.gz", ".rar", ".7z", ".bak", ".env",
            ".log", ".db", ".sqlite", ".csv", ".pdf", ".key", ".pem",
        };

        private static readonly string[] ExtendedDirs =
        {
            "", "/backup", "/backups", "/bak", "/old",
            "/files", "/uploads", "/data", "/export", "/logs",
        };

        // HTML/CSS/JS link extraction regex
        private static readonly Regex HrefFileRegex = new Regex(
            @"(?:href|src|action|data-src|content|url)\s*[=:]\s*['""]([^'""#?]+\.(pdf|zip|rar|tar\.gz|tgz|7z|gz|bak|sql|doc|docx|xls|xlsx|csv|ppt|pptx|log|db|sqlite|mdb|key|pem|p12|pfx|env|backup|old|conf|config|ini|yaml|yml|txt|xml|json))['""]",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex SitemapUrlRegex = new Regex(
            @"<loc>\s*(https?://[^<]+)\s*</loc>",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RobotsPathRegex = new Regex(
            @"^(?:Disallow|Allow)\s*:\s*(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);

        // ─────────────────────────────────────────────────────────────

        public HiddenFileScanner(
            EthicalHttpClient httpClient,
            Action<string, string, string>? log = null,
            Action<int, int, string>? onProgress = null)
        {
            _httpClient = httpClient;
            _log = log;
            _onProgress = onProgress;
        }

        public async Task<List<VulnerabilityReport>> ScanAsync(
            ScanTarget target, ScanConfiguration config, CancellationToken ct)
        {
            var findings = new ConcurrentBag<VulnerabilityReport>();
            var probedUrls = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            var baseUri = new Uri(target.BaseUrl);

            // ── Step 1: Crawl-based extraction (robots.txt + sitemap + homepage) ──
            _log?.Invoke("SCANNING:", " [HiddenFile] Phase 1/3: Crawling robots.txt, sitemap, and page links...", "#00ccff");
            var crawledUrls = await ExtractLinksFromCrawlAsync(target, baseUri, ct);
            int crawledCount = 0;
            foreach (var url in crawledUrls)
            {
                ct.ThrowIfCancellationRequested();
                if (!probedUrls.TryAdd(url, true)) continue;
                var finding = await ProbeFileUrlAsync(url, target, ct);
                if (finding != null)
                {
                    findings.Add(finding);
                    _log?.Invoke("FOUND:", $" {finding.Title}", "#ffcc00");
                }
                crawledCount++;
            }

            // ── Step 2: Targeted high-value paths ──
            _log?.Invoke("SCANNING:", $" [HiddenFile] Phase 2/3: Probing {HighValuePaths.Length} high-value paths...", "#00ccff");
            var allCandidates = new List<string>(HighValuePaths);

            // Add extended wordlist only for FullScan or DeepScan
            bool isDeepOrFull = config.DeepScan || config.Profile == ScanProfile.FullScan;
            if (isDeepOrFull)
            {
                _log?.Invoke("SCANNING:", " [HiddenFile] Deep/Full scan: adding extended wordlist...", "#00ccff");
                var extended = BuildExtendedWordlist();
                allCandidates.AddRange(extended);
            }

            int total = allCandidates.Count;
            int completed = 0;
            using var sem = new SemaphoreSlim(20, 20); // 20 concurrent (balanced)

            var tasks = allCandidates.Select(path => Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    ct.ThrowIfCancellationRequested();
                    string url;
                    try { url = new Uri(baseUri, path).ToString(); }
                    catch { return; }

                    if (!probedUrls.TryAdd(url, true)) return;
                    if (!target.IsInScope(url)) return;

                    var finding = await ProbeFileUrlAsync(url, target, ct);
                    if (finding != null)
                    {
                        findings.Add(finding);
                        _log?.Invoke("FOUND:", $" {finding.Title}", finding.Severity >= SeverityLevel.High ? "#ff9900" : "#ffcc00");
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch { }
                finally
                {
                    sem.Release();
                    int done = Interlocked.Increment(ref completed);
                    // Report progress every 10 probes
                    if (done % 10 == 0 || done == total)
                        _onProgress?.Invoke(done, total, $"Hidden file scan: {done}/{total} paths checked, {findings.Count} found");
                }
            }, ct)).ToList();

            await Task.WhenAll(tasks);

            _log?.Invoke("INFO:", $" [HiddenFile] Complete: {findings.Count} file(s) found across {probedUrls.Count} URLs probed.", "#00ccff");
            return findings.ToList();
        }

        // Extended wordlist for deep scans — ~4,000 combos (manageable)
        private static IEnumerable<string> BuildExtendedWordlist()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in ExtendedDirs)
            {
                foreach (var name in ExtendedBaseNames)
                {
                    foreach (var ext in ExtendedExtensions)
                    {
                        string path = (string.IsNullOrEmpty(dir) ? "/" : dir + "/") + name + ext;
                        if (seen.Add(path)) yield return path;
                    }
                }
            }
        }

        private async Task<List<string>> ExtractLinksFromCrawlAsync(
            ScanTarget target, Uri baseUri, CancellationToken ct)
        {
            var urls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // robots.txt
            try
            {
                string robotsUrl = new Uri(baseUri, "/robots.txt").ToString();
                var resp = await _httpClient.GetAsync(robotsUrl, ct);
                if (resp?.IsSuccessStatusCode == true)
                {
                    string body = await resp.Content.ReadAsStringAsync(ct);
                    foreach (Match m in RobotsPathRegex.Matches(body))
                    {
                        string path = m.Groups[1].Value.Trim();
                        if (path != "/" && !path.Contains("*") && !path.Contains("?"))
                            try { urls.Add(new Uri(baseUri, path).ToString()); } catch { }
                    }
                    // Sitemap: directives inside robots.txt
                    foreach (Match m in Regex.Matches(body, @"^Sitemap:\s*(.+)$",
                        RegexOptions.IgnoreCase | RegexOptions.Multiline))
                        await ParseSitemapAsync(m.Groups[1].Value.Trim(), urls, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }

            // sitemap.xml
            await ParseSitemapAsync(new Uri(baseUri, "/sitemap.xml").ToString(), urls, ct);

            // homepage HTML scan
            try
            {
                var resp = await _httpClient.GetAsync(target.BaseUrl, ct);
                if (resp?.IsSuccessStatusCode == true)
                {
                    string html = await resp.Content.ReadAsStringAsync(ct);
                    foreach (Match m in HrefFileRegex.Matches(html))
                        try
                        {
                            string abs = new Uri(baseUri, m.Groups[1].Value).ToString();
                            if (target.IsInScope(abs)) urls.Add(abs);
                        }
                        catch { }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }

            return urls.ToList();
        }

        private async Task ParseSitemapAsync(string url, HashSet<string> urls, CancellationToken ct)
        {
            try
            {
                var resp = await _httpClient.GetAsync(url, ct);
                if (resp?.IsSuccessStatusCode != true) return;
                string xml = await resp.Content.ReadAsStringAsync(ct);
                foreach (Match m in SitemapUrlRegex.Matches(xml))
                    urls.Add(m.Groups[1].Value.Trim());
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
        }

        private async Task<VulnerabilityReport?> ProbeFileUrlAsync(
            string url, ScanTarget target, CancellationToken ct)
        {
            HttpResponseMessage? headResp = null;
            HttpResponseMessage? getResp = null;
            try
            {
                if (!target.IsInScope(url)) return null;

                headResp = await _httpClient.HeadAsync(url, ct);
                if (headResp == null) return null;

                HttpResponseMessage activeResp = headResp;
                int status = (int)activeResp.StatusCode;
                if (status == 405)
                {
                    getResp = await _httpClient.GetAsync(url, ct);
                    if (getResp == null) return null;
                    activeResp = getResp;
                    status = (int)activeResp.StatusCode;
                }

                if (status != 200 && status != 206) return null;

                long fileSize = activeResp.Content?.Headers?.ContentLength ?? -1;
                string contentType = activeResp.Content?.Headers?.ContentType?.MediaType ?? "";
                string path = new Uri(url).AbsolutePath.ToLowerInvariant();

                var extMatch = FindMatchingExtension(path);

                // Ignore SPA / HTML catch-all error pages masquerading as binary/archive/backup files
                if (extMatch != null && contentType.Contains("text/html", StringComparison.OrdinalIgnoreCase) &&
                    !path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) &&
                    !path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                if (extMatch == null)
                {
                    if (IsInterestingContentType(contentType))
                        return BuildFinding(url, path, SeverityLevel.Medium, "CWE-200",
                            $"Unexpected file accessible ({contentType})",
                            $"File at {url} is publicly accessible", fileSize);
                    return null;
                }

                var (_, sev, cwe, reason) = extMatch.Value;

                // Upgrade to Critical for large binary/data files
                if (fileSize > 1_000_000 && (path.EndsWith(".sql") || path.EndsWith(".zip")
                    || path.EndsWith(".tar.gz") || path.EndsWith(".rar") || path.EndsWith(".db")))
                    sev = SeverityLevel.Critical;

                return BuildFinding(url, path, sev, cwe, reason,
                    $"HTTP 200 — File directly accessible at {url}" +
                    (fileSize > 0 ? $" (size: {FormatBytes(fileSize)})" : ""), fileSize);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { return null; }
            finally
            {
                headResp?.Dispose();
                getResp?.Dispose();
            }
        }

        private (string ext, SeverityLevel sev, string cwe, string reason)? FindMatchingExtension(string path)
        {
            foreach (var entry in Extensions.OrderByDescending(e => e.ext.Length))
                if (path.EndsWith(entry.ext, StringComparison.OrdinalIgnoreCase))
                    return entry;
            return null;
        }

        private static bool IsInterestingContentType(string ct) =>
            !string.IsNullOrEmpty(ct) && (
                ct.Contains("application/pdf") || ct.Contains("application/zip") ||
                ct.Contains("application/x-rar") || ct.Contains("application/sql") ||
                ct.Contains("application/vnd.ms-excel") || ct.Contains("application/msword") ||
                ct.Contains("application/vnd.openxmlformats") || ct.Contains("application/octet-stream"));

        private VulnerabilityReport BuildFinding(string url, string path, SeverityLevel sev,
            string cwe, string reason, string evidence, long fileSize)
        {
            string ext = path.Contains(".") ? path.Substring(path.LastIndexOf('.')) : "";
            string sizeStr = fileSize > 0 ? $" ({FormatBytes(fileSize)})" : "";
            return new VulnerabilityReport
            {
                Id = Interlocked.Increment(ref _findingIdCounter),
                Severity = sev,
                Category = VulnCategory.SensitiveDataExposure,
                Title = $"Hidden File Exposed: {path}{sizeStr}",
                Description = reason + $"\n\nURL: {url}" +
                              (fileSize > 0 ? $"\nFile Size: {FormatBytes(fileSize)}" : "") +
                              "\n\nThis file is publicly downloadable by anyone on the internet.",
                AffectedPath = url,
                HttpMethod = "HEAD/GET",
                Evidence = evidence,
                Remediation = GetRemediation(ext),
                CvssScore = sev switch
                {
                    SeverityLevel.Critical => 9.8,
                    SeverityLevel.High     => 7.5,
                    SeverityLevel.Medium   => 5.3,
                    _                      => 3.7
                },
                CweId = cwe,
                Confidence = 1.0
            };
        }

        private static string GetRemediation(string ext) => ext.ToLower() switch
        {
            ".sql" or ".db" or ".sqlite" or ".mdb" or ".dump" =>
                "IMMEDIATE ACTION: Move database files outside the web root. Rotate all credentials. Review if a data breach has occurred.",
            ".zip" or ".tar" or ".tar.gz" or ".tgz" or ".rar" or ".7z" or ".gz" =>
                "Remove archive files from the web root. These likely contain full source code or database dumps. Treat as a potential breach.",
            ".bak" or ".backup" or ".old" or ".orig" =>
                "Remove backup copies from the web root. Configure server to deny .bak, .old, .orig extensions.",
            ".key" or ".pem" or ".p12" or ".pfx" =>
                "CRITICAL: Revoke and reissue this certificate/key immediately — it is now compromised. Move all key material off the web server.",
            ".env" =>
                "IMMEDIATE: Delete the .env file from web root. Rotate ALL credentials and API keys it contained. Block via nginx/Apache rules.",
            ".log" =>
                "Remove log files from public access. Configure log rotation to an off-root directory. Review logs for leaked session tokens or credentials.",
            _ => "Restrict access to this file via server configuration. Require authentication or move outside the web root."
        };

        private static string FormatBytes(long b) =>
            b < 1024 ? $"{b} B" :
            b < 1048576 ? $"{b / 1024.0:F1} KB" :
            $"{b / 1048576.0:F1} MB";
    }
}
