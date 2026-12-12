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
    public class JsEndpointExtractor : IJsEndpointExtractor
    {
        private readonly EthicalHttpClient _httpClient;
        private readonly Action<string, string, string>? _log;
        private static readonly Regex JsUrlPattern = new(
            @"[""`](\/[a-zA-Z0-9_\-\/\.\?\=\&\%\#\+\:@]{2,100})[""`]",
            RegexOptions.Compiled | RegexOptions.Multiline);
        private static readonly Regex JsFilePattern = new(
            @"src=[""']([^""']+\.js(?:\?[^""']*)?)[""']",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public JsEndpointExtractor(EthicalHttpClient httpClient, Action<string, string, string>? log = null)
        {
            _httpClient = httpClient;
            _log = log;
        }

        public async Task<List<string>> ExtractEndpointsAsync(
            ScanTarget target, List<string> knownUrls, CancellationToken ct)
        {
            var discovered = new ConcurrentBag<string>();
            var jsUrls = new List<string>();

            // Find JS files from known URLs
            foreach (var url in knownUrls.Take(50))
            {
                if (url.EndsWith(".js", StringComparison.OrdinalIgnoreCase) ||
                    url.Contains(".js?", StringComparison.OrdinalIgnoreCase))
                    jsUrls.Add(url);
            }

            // Also fetch the base page HTML and find script tags
            try
            {
                using var resp = await _httpClient.GetAsync(target.BaseUrl, ct);
                if (resp != null)
                {
                    var html = await resp.Content.ReadAsStringAsync(ct);
                    var baseUri = new Uri(target.BaseUrl);
                    foreach (Match m in JsFilePattern.Matches(html))
                    {
                        string src = m.Groups[1].Value;
                        if (Uri.TryCreate(baseUri, src, out var absUri) && target.IsInScope(absUri.ToString()))
                            jsUrls.Add(absUri.ToString());
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { _log?.Invoke("WARNING:", $" Error fetching base JS files: {ex.Message}", "#ffcc00"); }

            // Scan each JS file
            using var sem = new SemaphoreSlim(5, 5);
            var tasks = jsUrls.Distinct(StringComparer.OrdinalIgnoreCase).Take(20).Select(jsUrl => Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    using var jsResp = await _httpClient.GetAsync(jsUrl, ct);
                    if (jsResp == null) return;
                    var content = await jsResp.Content.ReadAsStringAsync(ct);
                    var baseUri = new Uri(target.BaseUrl);
                    foreach (Match m in JsUrlPattern.Matches(content))
                    {
                        string path = m.Groups[1].Value;
                        if (Uri.TryCreate(baseUri, path, out var absUri) && target.IsInScope(absUri.ToString()))
                            discovered.Add(absUri.ToString());
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log?.Invoke("WARNING:", $" Error parsing JS file {jsUrl}: {ex.Message}", "#ffcc00"); }
                finally { sem.Release(); }
            }, ct));

            await Task.WhenAll(tasks);
            return discovered.Distinct().ToList();
        }
    }
}
