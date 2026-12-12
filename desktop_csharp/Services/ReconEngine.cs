using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using desktop_csharp.Core;

namespace desktop_csharp.Services
{
    public class ReconEngine : IReconModule
    {
        private readonly EthicalHttpClient _httpClient;
        private readonly Action<string, string, string>? _log;
        private static readonly Regex HrefPattern = new(
            @"href=[""']([^""'#\s]{2,300})[""']",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex FormActionPattern = new(
            @"<form[^>]+action=[""']([^""'#\s]{2,300})[""']",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ScriptSrcPattern = new(
            @"<script[^>]+src=[""']([^""'#\s]{2,300})[""']",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public ReconEngine(EthicalHttpClient httpClient, Action<string, string, string>? log = null)
        {
            _httpClient = httpClient;
            _log = log;
        }

        public async Task<List<string>> CrawlAsync(ScanTarget target, ScanConfiguration config, CancellationToken ct)
        {
            var visited = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<string>();
            queue.Enqueue(target.BaseUrl);
            visited[target.BaseUrl] = true;

            // Seed from robots.txt and sitemap.xml
            try
            {
                var robotsSeeds = await FetchSeedUrlsFromRobotsAndSitemapAsync(target, ct);
                int newCount = 0;
                foreach (var seed in robotsSeeds)
                {
                    if (!visited.ContainsKey(seed))
                    {
                        queue.Enqueue(seed);
                        visited[seed] = true;
                        newCount++;
                    }
                }
                if (newCount > 0)
                    _log?.Invoke("INFO:", $" robots.txt/sitemap seeded {newCount} additional URL(s).", "#00ccff");
            }
            catch { /* seeding is non-fatal */ }

            int depth = 0;
            int maxDepth = config.DeepScan ? target.MaxCrawlDepth : Math.Min(target.MaxCrawlDepth, 3);

            while (queue.Count > 0 && visited.Count < target.MaxPages && depth < maxDepth)
            {
                ct.ThrowIfCancellationRequested();
                int levelSize = queue.Count;

                for (int i = 0; i < levelSize && queue.Count > 0 && visited.Count < target.MaxPages; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var current = queue.Dequeue();

                    try
                    {
                        var resp = await _httpClient.GetAsync(current, ct);
                        if (resp == null) continue;

                        var html = await resp.Content.ReadAsStringAsync(ct);
                        var baseUri = new Uri(current);

                        // Extract href, form action, and script src URLs
                        var allPatterns = new[] { HrefPattern, FormActionPattern, ScriptSrcPattern };
                        foreach (var pattern in allPatterns)
                        {
                            foreach (Match m in pattern.Matches(html))
                            {
                                string href = m.Groups[1].Value.Trim();
                                if (Uri.TryCreate(baseUri, href, out var absUri))
                                {
                                    string absUrl = absUri.ToString().Split('#')[0];
                                    if (target.IsInScope(absUrl) && visited.TryAdd(absUrl, true))
                                        queue.Enqueue(absUrl);
                                }
                            }
                        }
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (Exception ex) { _log?.Invoke("WARNING:", $" Crawl error on {current}: {ex.Message}", "#ffcc00"); }
                }
                depth++;
            }

            return visited.Keys.ToList();
        }

        private async Task<List<string>> FetchSeedUrlsFromRobotsAndSitemapAsync(
            ScanTarget target, CancellationToken ct)
        {
            var seeds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sitemapUrls = new List<string>();
            string baseUrl = target.BaseUrl.TrimEnd('/');

            // Step 1: Parse robots.txt
            try
            {
                var robotsResp = await _httpClient.GetAsync(baseUrl + "/robots.txt", ct);
                if (robotsResp != null)
                {
                    string robotsText = await robotsResp.Content.ReadAsStringAsync(ct);
                    foreach (var line in robotsText.Split('\n'))
                    {
                        string trimmed = line.Trim();
                        if (trimmed.StartsWith("#") || string.IsNullOrEmpty(trimmed)) continue;

                        if (trimmed.StartsWith("Disallow:", StringComparison.OrdinalIgnoreCase) ||
                            trimmed.StartsWith("Allow:", StringComparison.OrdinalIgnoreCase))
                        {
                            int colonIdx = trimmed.IndexOf(':');
                            if (colonIdx < 0) continue;
                            string path = trimmed.Substring(colonIdx + 1).Trim();
                            if (string.IsNullOrEmpty(path) || path == "/" || path.Contains('*')) continue;
                            string fullUrl = baseUrl + (path.StartsWith("/") ? path : "/" + path);
                            if (fullUrl.Length <= 500) seeds.Add(fullUrl);
                        }
                        else if (trimmed.StartsWith("Sitemap:", StringComparison.OrdinalIgnoreCase))
                        {
                            string sitemapUrl = trimmed.Substring(8).Trim();
                            if (Uri.TryCreate(sitemapUrl, UriKind.Absolute, out _))
                                sitemapUrls.Add(sitemapUrl);
                        }
                    }
                }
            }
            catch { /* robots.txt is optional */ }

            // Always try /sitemap.xml as default
            if (!sitemapUrls.Contains(baseUrl + "/sitemap.xml", StringComparer.OrdinalIgnoreCase))
                sitemapUrls.Insert(0, baseUrl + "/sitemap.xml");

            // Step 2: Parse each sitemap (max 2 levels deep)
            var locPattern = new System.Text.RegularExpressions.Regex(
                @"<loc>\s*([^<]+?)\s*</loc>",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var sitemapPattern = new System.Text.RegularExpressions.Regex(
                @"<sitemap>",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            var processedSitemaps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sitemapQueue = new Queue<string>(sitemapUrls);

            while (sitemapQueue.Count > 0 && processedSitemaps.Count < 5)
            {
                string sitemapUrl = sitemapQueue.Dequeue();
                if (processedSitemaps.Contains(sitemapUrl)) continue;
                processedSitemaps.Add(sitemapUrl);

                try
                {
                    ct.ThrowIfCancellationRequested();
                    var sResp = await _httpClient.GetAsync(sitemapUrl, ct);
                    if (sResp == null) continue;
                    string xml = await sResp.Content.ReadAsStringAsync(ct);

                    bool isSitemapIndex = sitemapPattern.IsMatch(xml);

                    foreach (System.Text.RegularExpressions.Match m in locPattern.Matches(xml))
                    {
                        string loc = m.Groups[1].Value.Trim();
                        if (!Uri.TryCreate(loc, UriKind.Absolute, out var locUri)) continue;

                        if (isSitemapIndex)
                        {
                            // It's a sitemap index — queue the nested sitemap
                            if (processedSitemaps.Count < 5) sitemapQueue.Enqueue(loc);
                        }
                        else
                        {
                            // It's a regular sitemap — check if in-scope
                            bool inScope = target.InScopeDomains.Any(d =>
                                locUri.Host.Equals(d, StringComparison.OrdinalIgnoreCase) ||
                                locUri.Host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));
                            if (inScope && loc.Length <= 500)
                                seeds.Add(loc);
                        }
                    }
                }
                catch { /* sitemap errors are non-fatal */ }
            }

            return seeds.Take(200).ToList();
        }

        public async Task<TechStack> FingerprintTechAsync(ScanTarget target, ScanConfiguration config, CancellationToken ct)
        {
            var tech = new TechStack();
            try
            {
                var resp = await _httpClient.GetAsync(target.BaseUrl, ct);
                if (resp == null) return tech;

                if (resp.Headers.TryGetValues("Server", out var svr))
                    tech.WebServer = string.Join(", ", svr);
                if (resp.Headers.TryGetValues("X-Powered-By", out var xpb))
                    tech.BackendFramework = string.Join(", ", xpb);

                var html = await resp.Content.ReadAsStringAsync(ct);
                if (html.Contains("wp-content") || html.Contains("wp-includes"))
                    tech.Cms = "WordPress";
                else if (html.Contains("Joomla") || html.Contains("/components/com_"))
                    tech.Cms = "Joomla";
                else if (html.Contains("Drupal") || html.Contains("/sites/default/"))
                    tech.Cms = "Drupal";

                if (html.Contains("react") || html.Contains("__REACT"))
                    tech.JsFrameworks.Add("React");
                if (html.Contains("angular") || html.Contains("ng-app"))
                    tech.JsFrameworks.Add("Angular");
                if (html.Contains("vue") || html.Contains("__vue"))
                    tech.JsFrameworks.Add("Vue.js");
                if (html.Contains("jquery") || html.Contains("jQuery"))
                    tech.JsFrameworks.Add("jQuery");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { _log?.Invoke("WARNING:", $" Fingerprinting error: {ex.Message}", "#ffcc00"); }

            tech.WebServer ??= "Unknown";
            tech.BackendFramework ??= "Unknown";
            return tech;
        }

        public async Task<List<int>> ScanPortsAsync(ScanTarget target, ScanConfiguration config, CancellationToken ct)
        {
            var openPorts = new ConcurrentBag<int>();
            var commonPorts = new[] { 80, 443, 8080, 8443, 3000, 5000, 8000, 9000, 22, 21, 25, 3306, 5432 };
            using var sem = new SemaphoreSlim(10, 10);

            var tasks = commonPorts.Select(port => Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    var host = target.Domain.IsNullOrEmpty() ? new Uri(target.BaseUrl).Host : target.Domain;
                    using var tcp = new System.Net.Sockets.TcpClient();
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeoutCts.CancelAfter(1000);
                    await tcp.ConnectAsync(host, port, timeoutCts.Token);
                    if (tcp.Connected)
                        openPorts.Add(port);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch { /* closed/timed-out port */ }
                finally { sem.Release(); }
            }, ct));

            await Task.WhenAll(tasks);
            return openPorts.OrderBy(p => p).ToList();
        }

        public async Task<List<string>> FindSubdomainsAsync(ScanTarget target, ScanConfiguration config, CancellationToken ct)
        {
            var found = new ConcurrentBag<string>();
            IEnumerable<string> prefixes = new[] { "www", "api", "admin", "mail", "dev", "staging", "test", "beta", "app", "portal", "secure", "vpn", "ftp", "smtp", "cdn" };
            
            var domain = target.Domain.IsNullOrEmpty() ? new Uri(target.BaseUrl).Host : target.Domain;

            int conc = Math.Max(1, GlobalConfig.MaxConcurrentRequests);
            using var sem = new SemaphoreSlim(conc, conc);
            var takeoverSignatures = new[] { "there isn't a github pages site here", "nosuchbucket", "no such app", "herokucdn.com/error-pages/no-such-app.html", "project not found" };

            var tasks = prefixes.Select(prefix => Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                string sub = $"{prefix}.{domain}";
                try
                {
                    var entry = await System.Net.Dns.GetHostEntryAsync(sub, ct);
                    if (entry.AddressList.Length > 0)
                    {
                        found.Add(sub);
                        
                        // Check for Subdomain Takeover
                        try
                        {
                            using var resp = await _httpClient.GetAsync($"http://{sub}", ct);
                            if (resp != null && (int)resp.StatusCode == 404)
                            {
                                string body = (await resp.Content.ReadAsStringAsync(ct)).ToLower();
                                foreach (var sig in takeoverSignatures.Where(sig => body.Contains(sig)))
                                {
                                    _log?.Invoke("CRITICAL:", $" Potential subdomain takeover on {sub} — matched: {sig}", "#ff3366");
                                }
                            }
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                        catch (Exception ex) { _log?.Invoke("WARNING:", $" Subdomain takeover check error on {sub}: {ex.Message}", "#ffcc00"); }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch { /* Nonexistent subdomain DNS miss is normal */ }
                finally { sem.Release(); }
            }, ct));

            await Task.WhenAll(tasks);
            return found.OrderBy(s => s).ToList();
        }
    }

    internal static class StringExtensions
    {
        internal static bool IsNullOrEmpty(this string? s) => string.IsNullOrEmpty(s);
    }
}
