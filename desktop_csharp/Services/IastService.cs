using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using desktop_csharp.Core;

namespace desktop_csharp.Services
{
    public class IastService : IDisposable
    {
        private HttpListener? _listener;
        private CancellationTokenSource? _cts;
        private bool _isRunning;
        private readonly int _port;

        private readonly ConcurrentDictionary<string, IastTelemetryEvent> _telemetryByProbe = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<IastTelemetryEvent> _allEvents = new();

        public string CallbackUrl => $"http://127.0.0.1:{_port}/iast/telemetry";
        public bool IsRunning => _isRunning;

        public event Action<IastTelemetryEvent>? OnTelemetryReceived;

        public IastService(int port = 8088)
        {
            _port = port;
        }

        public bool TryStart()
        {
            if (_isRunning) return true;

            try
            {
                _listener = new HttpListener();
                _listener.Prefixes.Add($"http://127.0.0.1:{_port}/iast/");
                _listener.Prefixes.Add($"http://localhost:{_port}/iast/");
                _listener.Start();

                _cts = new CancellationTokenSource();
                _isRunning = true;

                Task.Run(() => AcceptLoopAsync(_cts.Token));
                return true;
            }
            catch
            {
                try { _listener?.Close(); } catch { }
                _listener = null;
                _isRunning = false;
                return false;
            }
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _listener != null && _listener.IsListening)
            {
                try
                {
                    var context = await _listener.GetContextAsync();
                    _ = Task.Run(() => HandleRequestAsync(context, ct), ct);
                }
                catch (HttpListenerException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (OperationCanceledException) { break; }
                catch { }
            }
        }

        private async Task HandleRequestAsync(HttpListenerContext context, CancellationToken ct)
        {
            var resp = context.Response;
            try
            {
                var req = context.Request;

                // Handle CORS preflight
                resp.Headers.Add("Access-Control-Allow-Origin", "*");
                resp.Headers.Add("Access-Control-Allow-Headers", "*");
                resp.Headers.Add("Access-Control-Allow-Methods", "POST, GET, OPTIONS");

                if (req.HttpMethod.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase))
                {
                    resp.StatusCode = 200;
                    resp.Close();
                    return;
                }

                if (req.HttpMethod.Equals("POST", StringComparison.OrdinalIgnoreCase) &&
                    req.Url?.AbsolutePath.EndsWith("/telemetry", StringComparison.OrdinalIgnoreCase) == true)
                {
                    using var reader = new StreamReader(req.InputStream, req.ContentEncoding);
                    string json = await reader.ReadToEndAsync(ct);

                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        var telemetry = JsonSerializer.Deserialize<IastTelemetryEvent>(json, new JsonSerializerOptions
                        {
                            PropertyNameCaseInsensitive = true
                        });

                        if (telemetry != null)
                        {
                            telemetry.RemoteIp = req.RemoteEndPoint.Address.ToString();
                            telemetry.Timestamp = DateTime.UtcNow;

                            if (!string.IsNullOrEmpty(telemetry.ProbeId))
                            {
                                _telemetryByProbe[telemetry.ProbeId] = telemetry;
                            }

                            lock (_allEvents)
                            {
                                _allEvents.Add(telemetry);
                            }

                            OnTelemetryReceived?.Invoke(telemetry);
                        }
                    }

                    byte[] okBytes = Encoding.UTF8.GetBytes("{\"status\":\"ok\"}");
                    resp.ContentType = "application/json";
                    resp.StatusCode = 200;
                    await resp.OutputStream.WriteAsync(okBytes, 0, okBytes.Length, ct);
                    resp.Close();
                    return;
                }

                resp.StatusCode = 404;
            }
            catch { }
            finally
            {
                try { resp.Close(); } catch { }
            }
        }

        public bool TryGetTelemetry(string probeId, out IastTelemetryEvent? ev)
        {
            return _telemetryByProbe.TryGetValue(probeId, out ev);
        }

        public List<IastTelemetryEvent> GetAllTelemetry()
        {
            lock (_allEvents)
            {
                return new List<IastTelemetryEvent>(_allEvents);
            }
        }

        public void Stop()
        {
            _isRunning = false;
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
            try { _listener?.Stop(); } catch { }
            try { _listener?.Close(); } catch { }
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
