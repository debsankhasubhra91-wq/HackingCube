using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using desktop_csharp.Core;

namespace desktop_csharp.Core
{
    public class EthicalHttpClient : IDisposable
    {
        private readonly HttpClient _client;
        private readonly HttpClient _noRedirectClient;
        private readonly ScanTarget _target;
        private readonly ScanConfiguration _config;
        private int _requestCount;
        private int _blockedCount;

        public event Action<string>? OnRequestBlocked;
        public event Action<string, string>? OnRequestSent;

        public int RequestCount => _requestCount;
        public int BlockedCount => _blockedCount;

        private static readonly string[] UserAgents = new[]
        {
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120.0 Safari/537.36",
            "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 Safari/605.1.15",
            "Mozilla/5.0 (X11; Linux x86_64; rv:109.0) Gecko/20100101 Firefox/119.0",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Edge/120.0"
        };

        public EthicalHttpClient(ScanTarget target, ScanConfiguration config)
        {
            _target = target;
            _config = config;
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 5,
                SslOptions = new System.Net.Security.SslClientAuthenticationOptions
                {
                    RemoteCertificateValidationCallback = delegate { return true; }
                },
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
                MaxConnectionsPerServer = config.MaxConcurrentRequests * 2
            };
            _client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromMilliseconds(config.TimeoutMs)
            };

            var noRedirectHandler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                SslOptions = new System.Net.Security.SslClientAuthenticationOptions
                {
                    RemoteCertificateValidationCallback = delegate { return true; }
                },
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
                MaxConnectionsPerServer = config.MaxConcurrentRequests * 2
            };
            _noRedirectClient = new HttpClient(noRedirectHandler)
            {
                Timeout = TimeSpan.FromMilliseconds(config.TimeoutMs)
            };
        }

        public Task<HttpResponseMessage?> GetAsync(string url, CancellationToken ct = default)
        {
            var req = CreateRequest(HttpMethod.Get, url);
            return SendAsync(req, ct);
        }

        public async Task<HttpResponseMessage?> GetNoRedirectAsync(string url, CancellationToken ct = default)
        {
            if (!IsAllowed(url)) return null;
            try
            {
                await ApplyJitter(ct);
                OnRequestSent?.Invoke("GET", url);
                Interlocked.Increment(ref _requestCount);
                using var req = CreateRequest(HttpMethod.Get, url);
                return await _noRedirectClient.SendAsync(req, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { return null; }
        }

        public Task<HttpResponseMessage?> HeadAsync(string url, CancellationToken ct = default)
        {
            var req = CreateRequest(HttpMethod.Head, url);
            return SendAsync(req, ct);
        }

        public Task<HttpResponseMessage?> PostAsync(string url, HttpContent content, CancellationToken ct = default)
        {
            var req = CreateRequest(HttpMethod.Post, url);
            req.Content = content;
            return SendAsync(req, ct);
        }

        public async Task<HttpResponseMessage?> SendAsync(HttpRequestMessage request, CancellationToken ct = default)
        {
            if (request.RequestUri == null || !IsAllowed(request.RequestUri.ToString())) return null;

            byte[]? contentBytes = null;
            KeyValuePair<string, IEnumerable<string>>[]? contentHeaders = null;
            if (request.Content != null)
            {
                contentBytes = await request.Content.ReadAsByteArrayAsync(ct);
                contentHeaders = request.Content.Headers.ToArray();
            }

            int maxRetries = 2;
            int delayMs = 1000;

            for (int i = 0; i <= maxRetries; i++)
            {
                try
                {
                    await ApplyJitter(ct);
                    if (i == 0)
                    {
                        OnRequestSent?.Invoke(request.Method.Method, request.RequestUri.ToString());
                        Interlocked.Increment(ref _requestCount);
                    }

                    using var reqToSend = CloneRequest(request, contentBytes, contentHeaders);
                    var response = await _client.SendAsync(reqToSend, ct);

                    if (i < maxRetries && (response.StatusCode == (System.Net.HttpStatusCode)429 || response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable))
                    {
                        response.Dispose();
                        await Task.Delay(delayMs, ct);
                        delayMs *= 2;
                        continue;
                    }

                    return response;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch
                {
                    if (i == maxRetries) return null;
                    await Task.Delay(Math.Min(delayMs, 500), ct);
                }
            }
            return null;
        }

        private HttpRequestMessage CloneRequest(
            HttpRequestMessage request,
            byte[]? contentBytes,
            KeyValuePair<string, IEnumerable<string>>[]? contentHeaders)
        {
            var clone = new HttpRequestMessage(request.Method, request.RequestUri)
            {
                Version = request.Version
            };

            if (contentBytes != null)
            {
                var bc = new ByteArrayContent(contentBytes);
                if (contentHeaders != null)
                {
                    foreach (var ch in contentHeaders)
                        bc.Headers.TryAddWithoutValidation(ch.Key, ch.Value);
                }
                clone.Content = bc;
            }

            foreach (var header in request.Headers)
            {
                clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            return clone;
        }

        private bool IsAllowed(string url)
        {
            if (!_target.IsInScope(url))
            {
                Interlocked.Increment(ref _blockedCount);
                OnRequestBlocked?.Invoke(url);
                return false;
            }
            return true;
        }

        private HttpRequestMessage CreateRequest(HttpMethod method, string url)
        {
            var request = new HttpRequestMessage(method, url);
            request.Headers.TryAddWithoutValidation("User-Agent",
                _config.AnonymousMode
                    ? UserAgents[Random.Shared.Next(UserAgents.Length)]
                    : "HackingCube/5.0 Security Scanner (authorized testing)");
            request.Headers.TryAddWithoutValidation("Accept",
                "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
            
            if (_config.AnonymousMode)
            {
                // Generate a random, realistic-looking public IP address
                string fakeIp = $"{Random.Shared.Next(11,250)}.{Random.Shared.Next(0,255)}.{Random.Shared.Next(0,255)}.{Random.Shared.Next(1,254)}";
                
                // Noise Generator & WAF Evasion: Flood all common proxy/WAF headers with the fake IP
                request.Headers.TryAddWithoutValidation("X-Forwarded-For", fakeIp);
                request.Headers.TryAddWithoutValidation("X-Originating-IP", fakeIp);
                request.Headers.TryAddWithoutValidation("X-Remote-IP", fakeIp);
                request.Headers.TryAddWithoutValidation("X-Remote-Addr", fakeIp);
                request.Headers.TryAddWithoutValidation("X-Client-IP", fakeIp);
                request.Headers.TryAddWithoutValidation("Client-IP", fakeIp);
                request.Headers.TryAddWithoutValidation("True-Client-IP", fakeIp);
                request.Headers.TryAddWithoutValidation("Cluster-Client-IP", fakeIp);

                // Add standard browser headers to look legitimate
                request.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9,en-GB;q=0.8");
                request.Headers.TryAddWithoutValidation("Upgrade-Insecure-Requests", "1");
                request.Headers.TryAddWithoutValidation("Sec-Fetch-Dest", "document");
                request.Headers.TryAddWithoutValidation("Sec-Fetch-Mode", "navigate");
                
                // Occasional random referer (Google, Bing, Yahoo)
                string[] referers = { "https://www.google.com/", "https://www.bing.com/", "https://search.yahoo.com/" };
                request.Headers.TryAddWithoutValidation("Referer", referers[Random.Shared.Next(referers.Length)]);
            }

            // Inject Global Headers
            var customHeaders = GlobalConfig.GetParsedHeaders();
            foreach (var kvp in customHeaders)
            {
                request.Headers.TryAddWithoutValidation(kvp.Key, kvp.Value);
            }

            // Inject Global Cookies
            if (!string.IsNullOrWhiteSpace(GlobalConfig.GlobalCookies))
            {
                request.Headers.TryAddWithoutValidation("Cookie", GlobalConfig.GlobalCookies.Trim());
            }

            return request;
        }

        private async Task ApplyJitter(CancellationToken ct)
        {
            int delay = _config.RequestDelayMs + Random.Shared.Next(-50, 100);
            if (delay > 0) await Task.Delay(Math.Max(0, delay), ct);
        }

        public async Task<System.Net.Http.HttpResponseMessage?> SendRawAsync(System.Net.Http.HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri == null || !IsAllowed(request.RequestUri.ToString())) return null;
            try
            {
                await ApplyJitter(ct);
                foreach (var kvp in GlobalConfig.GetParsedHeaders())
                    request.Headers.TryAddWithoutValidation(kvp.Key, kvp.Value);
                if (!string.IsNullOrWhiteSpace(GlobalConfig.GlobalCookies))
                    request.Headers.TryAddWithoutValidation("Cookie", GlobalConfig.GlobalCookies.Trim());

                Interlocked.Increment(ref _requestCount);
                return await _client.SendAsync(request, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { return null; }
        }

        public async Task<System.Net.Http.HttpResponseMessage?> PostRawAsync(string url, System.Net.Http.HttpContent content, CancellationToken ct)
        {
            if (!IsAllowed(url)) return null;
            try
            {
                await ApplyJitter(ct);
                Interlocked.Increment(ref _requestCount);
                using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post, url);
                req.Content = content;
                req.Headers.TryAddWithoutValidation("User-Agent", "HackingCube/5.0 Security Scanner");
                foreach (var kvp in GlobalConfig.GetParsedHeaders())
                    req.Headers.TryAddWithoutValidation(kvp.Key, kvp.Value);
                if (!string.IsNullOrWhiteSpace(GlobalConfig.GlobalCookies))
                    req.Headers.TryAddWithoutValidation("Cookie", GlobalConfig.GlobalCookies.Trim());
                return await _client.SendAsync(req, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { return null; }
        }

        public HttpClient GetClient() => _client;

        public void Dispose()
        {
            _client.Dispose();
            _noRedirectClient.Dispose();
        }
    }
}