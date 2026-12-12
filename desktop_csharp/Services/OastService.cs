using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using desktop_csharp.Core;

namespace desktop_csharp.Services
{
    public class OastService : IOastService, IDisposable
    {
        private HttpListener? _listener;
        private readonly ConcurrentBag<OastInteraction> _interactions = new();
        private CancellationTokenSource? _cts;
        private int _port;

        public string CallbackBaseUrl => $"http://localhost:{_port}/oast/";
        public bool IsRunning => _listener?.IsListening == true;

        public bool TryStart()
        {
            for (int p = 18080; p <= 18090; p++)
            {
                try
                {
                    _port = p;
                    _listener = new HttpListener();
                    _listener.Prefixes.Add($"http://localhost:{p}/oast/");
                    _listener.Start();
                    _cts = new CancellationTokenSource();
                    _ = ListenAsync(_cts.Token);
                    return true;
                }
                catch
                {
                    _listener?.Close();
                    _listener = null;
                }
            }
            return false;
        }

        private async Task ListenAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _listener?.IsListening == true)
            {
                try
                {
                    var ctx = await _listener.GetContextAsync();
                    var parts = ctx.Request.Url?.AbsolutePath.Trim('/').Split('/') ?? Array.Empty<string>();
                    _interactions.Add(new OastInteraction
                    {
                        TestId = parts.Length > 1 ? parts[1] : "unknown",
                        RemoteIp = ctx.Request.RemoteEndPoint?.Address.ToString() ?? "unknown",
                        Method = ctx.Request.HttpMethod,
                        Path = ctx.Request.Url?.AbsolutePath ?? "/",
                        Timestamp = DateTime.UtcNow
                    });
                    ctx.Response.StatusCode = 200;
                    ctx.Response.Close();
                }
                catch (OperationCanceledException) { break; }
                catch { break; }
            }
        }

        public List<OastInteraction> GetInteractions() => new(_interactions);

        public void Dispose()
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _listener?.Close();
        }
    }
}
