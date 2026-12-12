using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace desktop_csharp.Services
{
    public class ProxyRequestEventArgs : EventArgs
    {
        public string RequestId        { get; set; } = string.Empty;
        public string Method           { get; set; } = string.Empty;
        public string Host             { get; set; } = string.Empty;
        public string Url              { get; set; } = string.Empty;
        public string RequestPath      { get; set; } = string.Empty;
        public string RequestHeaders   { get; set; } = string.Empty;
        public string RequestBody      { get; set; } = string.Empty;
        public bool   IsHttps          { get; set; }

        // Response fields — populated after the request is forwarded
        public int    StatusCode        { get; set; }
        public string ResponseStatus    { get; set; } = string.Empty;
        public string ResponseHeaders   { get; set; } = string.Empty;
        public string ResponseBody      { get; set; } = string.Empty;
        public long   ResponseTimeMs    { get; set; }
        public long   ResponseBytes     { get; set; }
        public string MimeType          { get; set; } = string.Empty;

        // Legacy alias kept so callers still compile
        public string Headers { get => RequestHeaders; set => RequestHeaders = value; }
        public string Body    { get => RequestBody;    set => RequestBody    = value; }

        // Intercept control
        public bool IsIntercepted { get; set; }

        // Called by UI when user clicks Forward (pass the (possibly modified) raw request text)
        public Action<string>? ForwardAction { get; set; }
        // Called by UI when user clicks Drop
        public Action? DropAction { get; set; }
    }

    public class ProxyEngine : IDisposable
    {
        private TcpListener?           _listener;
        private CancellationTokenSource? _cts;
        private bool                   _isRunning;
        private readonly int           _port;
        private int                    _reqCounter;

        public event EventHandler<ProxyRequestEventArgs>? OnRequestIntercepted;
        public event EventHandler<ProxyRequestEventArgs>? OnResponseReceived;
        public bool IsRunning => _isRunning;

        public ProxyEngine(int port = 8081)
        {
            _port = port;
        }

        public void Start()
        {
            if (_isRunning) return;
            if (!SslCertificateService.IsInitialized)
                SslCertificateService.Initialize();
            _cts      = new CancellationTokenSource();
            _listener = new TcpListener(IPAddress.Any, _port);
            _listener.ExclusiveAddressUse = false;
            _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _listener.Start();
            _isRunning = true;
            Task.Run(() => AcceptLoopAsync(_cts.Token));
        }

        public void Stop()
        {
            _isRunning = false;
            _cts?.Cancel();
            _listener?.Stop();
        }

        // ─────────────────────────── Accept loop ───────────────────────────────

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var client = await _listener!.AcceptTcpClientAsync(ct);
                    client.ReceiveTimeout = 30_000;
                    client.SendTimeout    = 30_000;
                    _ = Task.Run(() => HandleClientAsync(client, ct), ct);
                }
                catch (OperationCanceledException) { break; }
                catch { /* accept errors — keep looping */ }
            }
        }

        // ─────────────────────────── Per-client handler ────────────────────────

        private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
        {
            using (client)
            {
                NetworkStream clientStream;
                try { clientStream = client.GetStream(); }
                catch { return; }

                // Keep-alive: handle multiple HTTP/1.1 pipelined requests
                bool keepAlive = true;
                while (keepAlive && !ct.IsCancellationRequested)
                {
                    bool next = false;
                    try
                    {
                        next = await HandleOneRequestAsync(client, clientStream, ct);
                    }
                    catch (OperationCanceledException) { break; }
                    catch { break; }
                    keepAlive = next;
                }
            }
        }

        private async Task<bool> HandleOneRequestAsync(
            TcpClient client, NetworkStream clientStream,
            CancellationToken ct)
        {
            bool keepAlive = false;
            // ── 1. Read request line ──────────────────────────────────────────
            string? requestLine = await ReadLineAsync(clientStream, ct);
            if (string.IsNullOrEmpty(requestLine)) return false;

            var parts = requestLine.Split(' ');
            if (parts.Length < 2) return false;

            string method  = parts[0].ToUpperInvariant();
            string url     = parts[1];
            string version = parts.Length > 2 ? parts[2] : "HTTP/1.1";

            // ── 2. Read headers ───────────────────────────────────────────────
            var headerLines  = new List<string>();
            string host      = string.Empty;
            int contentLen   = 0;
            bool isConnect   = method == "CONNECT";
            string connHeader = string.Empty;

            while (true)
            {
                string? hLine = await ReadLineAsync(clientStream, ct);
                if (hLine == null || hLine.Length == 0) break;
                headerLines.Add(hLine);

                if (hLine.StartsWith("Host:", StringComparison.OrdinalIgnoreCase))
                    host = hLine.Substring(5).Trim();
                if (hLine.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    int.TryParse(hLine.Substring(15).Trim(), out contentLen);
                if (hLine.StartsWith("Connection:", StringComparison.OrdinalIgnoreCase))
                    connHeader = hLine.Substring(11).Trim().ToLowerInvariant();
                if (hLine.StartsWith("Proxy-Connection:", StringComparison.OrdinalIgnoreCase))
                    connHeader = hLine.Substring(17).Trim().ToLowerInvariant();
            }

            if (string.IsNullOrEmpty(host))
            {
                // For plain HTTP, derive host from URL
                if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                {
                    var uri = new Uri(url);
                    host = uri.Host + (uri.Port != 80 ? $":{uri.Port}" : "");
                }
                else host = url;
            }

            // Self-loop guard
            if (host.Contains($"127.0.0.1:{_port}") || host.Contains($"localhost:{_port}"))
            {
                await WriteStringAsync(clientStream,
                    "HTTP/1.1 400 Bad Request\r\nContent-Type: text/plain\r\n\r\n" +
                    "HackingCube Proxy: Configure your browser's proxy settings to 127.0.0.1:8081.", ct);
                return false;
            }

            keepAlive = connHeader == "keep-alive" || version == "HTTP/1.1" && connHeader != "close";

            // ── 3. Read body ──────────────────────────────────────────────────
            byte[] bodyBytes = Array.Empty<byte>();
            if (contentLen > 0 && !isConnect)
            {
                bodyBytes = new byte[contentLen];
                int totalRead = 0;
                while (totalRead < contentLen)
                {
                    int n = await clientStream.ReadAsync(bodyBytes, totalRead, contentLen - totalRead, ct);
                    if (n == 0) break;
                    totalRead += n;
                }
            }
            string body = Encoding.UTF8.GetString(bodyBytes);

            // ── 4. CONNECT (HTTPS MITM or tunnel) ────────────────────────────
            if (isConnect)
            {
                await HandleConnectAsync(client, clientStream, host, ct);
                return false; // tunnel takes over, no keep-alive on this layer
            }

            // ── 5. Fire intercept event and optionally pause ──────────────────
            string reqId  = $"#{Interlocked.Increment(ref _reqCounter)}";
            string rawUrl = url;
            string reqPath = Uri.TryCreate(rawUrl, UriKind.Absolute, out var parsedUri)
                ? parsedUri.PathAndQuery
                : rawUrl;

            var headerSb = new StringBuilder();
            foreach (var h in headerLines) headerSb.AppendLine(h);

            var eventArgs = new ProxyRequestEventArgs
            {
                RequestId      = reqId,
                Method         = method,
                Host           = host,
                Url            = rawUrl,
                RequestPath    = reqPath,
                RequestHeaders = headerSb.ToString(),
                RequestBody    = body,
                IsHttps        = false,
                IsIntercepted  = true
            };

            var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);

            eventArgs.ForwardAction = modifiedRaw =>
                tcs.TrySetResult(modifiedRaw);

            eventArgs.DropAction = () =>
                tcs.TrySetResult(null); // null = drop

            if (OnRequestIntercepted != null)
                OnRequestIntercepted.Invoke(this, eventArgs);
            else
                tcs.TrySetResult(BuildRawRequest(method, rawUrl, version, headerLines, bodyBytes));

            string? finalRaw = await tcs.Task;
            if (finalRaw == null) return false; // dropped

            // ── 6. Forward to real server and capture response ────────────────
            await ForwardAndCaptureAsync(clientStream, finalRaw, method, host, eventArgs, ct);
            return keepAlive;
        }

        // ─────────────────────────── CONNECT handler ───────────────────────────

        private async Task HandleConnectAsync(
            TcpClient client, NetworkStream clientStream, string hostAndPort, CancellationToken ct)
        {
            var hp    = hostAndPort.Split(':');
            string h  = hp[0];
            int    p  = hp.Length > 1 && int.TryParse(hp[1], out int pp) ? pp : 443;

            bool sent200 = false;

            // Try MITM if CA is ready
            if (SslCertificateService.IsInitialized)
            {
                var hostCert = SslCertificateService.GetOrCreateHostCertificate(h);
                if (hostCert != null)
                {
                    try
                    {
                        await WriteStringAsync(clientStream, "HTTP/1.1 200 Connection Established\r\n\r\n", ct);
                        sent200 = true;

                        using var clientSsl = new SslStream(clientStream, leaveInnerStreamOpen: false);
                        await clientSsl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                        {
                            ServerCertificate            = hostCert,
                            ClientCertificateRequired    = false,
                            EnabledSslProtocols          = SslProtocols.None,
                            CertificateRevocationCheckMode = X509RevocationMode.NoCheck
                        }, ct);

                        using var targetTcp = new TcpClient();
                        targetTcp.ReceiveTimeout = 30_000;
                        targetTcp.SendTimeout    = 30_000;
                        await targetTcp.ConnectAsync(h, p, ct);

                        using var targetSsl = new SslStream(targetTcp.GetStream(), leaveInnerStreamOpen: false);
                        await targetSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                        {
                            TargetHost = h,
                            EnabledSslProtocols = SslProtocols.None,
                            RemoteCertificateValidationCallback = (_, _, _, _) => true
                        }, ct);

                        await PipeInspectedHttpsAsync(clientSsl, targetSsl, h, ct);
                        return;
                    }
                    catch (OperationCanceledException) { return; }
                    catch
                    {
                        // If 200 Connection Established was already sent and TLS started, do not send a second 200.
                        if (sent200) return;
                    }
                }
            }

            // Fallback opaque tunnel (only when MITM was not started)
            try
            {
                if (!sent200)
                    await WriteStringAsync(clientStream, "HTTP/1.1 200 Connection Established\r\n\r\n", ct);
                using var target = new TcpClient();
                await target.ConnectAsync(h, p, ct);
                var ts = target.GetStream();
                await Task.WhenAny(clientStream.CopyToAsync(ts, ct), ts.CopyToAsync(clientStream, ct));
            }
            catch { }
        }

        // ─────────────────────────── Inspected HTTPS pipe ──────────────────────

        private async Task PipeInspectedHttpsAsync(
            SslStream clientSsl, SslStream targetSsl, string host, CancellationToken ct)
        {
            // Handle keep-alive within the tunnel
            bool keepAlive = true;
            while (keepAlive && !ct.IsCancellationRequested)
            {
                keepAlive = false;
                try
                {
                    // Read one HTTP request from decrypted browser stream
                    string? requestLine = await ReadLineAsync(clientSsl, ct);
                    if (string.IsNullOrEmpty(requestLine)) break;

                    var rp     = requestLine.Split(' ');
                    string method  = rp.Length > 0 ? rp[0] : "GET";
                    string path    = rp.Length > 1 ? rp[1] : "/";
                    string version = rp.Length > 2 ? rp[2] : "HTTP/1.1";

                    var headerLines = new List<string>();
                    int contentLen  = 0;
                    string connHeader = string.Empty;

                    while (true)
                    {
                        string? hl = await ReadLineAsync(clientSsl, ct);
                        if (hl == null || hl.Length == 0) break;
                        headerLines.Add(hl);
                        if (hl.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            int.TryParse(hl.Substring(15).Trim(), out contentLen);
                        if (hl.StartsWith("Connection:", StringComparison.OrdinalIgnoreCase))
                            connHeader = hl.Substring(11).Trim().ToLowerInvariant();
                    }

                    keepAlive = connHeader == "keep-alive" || version == "HTTP/1.1" && connHeader != "close";

                    byte[] bodyBytes = Array.Empty<byte>();
                    if (contentLen > 0)
                    {
                        bodyBytes = new byte[contentLen];
                        int total = 0;
                        while (total < contentLen)
                        {
                            int n = await clientSsl.ReadAsync(bodyBytes, total, contentLen - total, ct);
                            if (n == 0) break;
                            total += n;
                        }
                    }

                    string reqId  = $"#{Interlocked.Increment(ref _reqCounter)}";
                    string fullUrl = path.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                        ? path
                        : $"https://{host}{path}";

                    var headerSb = new StringBuilder();
                    foreach (var h in headerLines) headerSb.AppendLine(h);

                    var eventArgs = new ProxyRequestEventArgs
                    {
                        RequestId      = reqId,
                        Method         = method,
                        Host           = host,
                        Url            = fullUrl,
                        RequestPath    = path,
                        RequestHeaders = headerSb.ToString(),
                        RequestBody    = Encoding.UTF8.GetString(bodyBytes),
                        IsHttps        = true,
                        IsIntercepted  = true
                    };

                    var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                    eventArgs.ForwardAction = raw => tcs.TrySetResult(raw);
                    eventArgs.DropAction    = ()  => tcs.TrySetResult(null);

                    if (OnRequestIntercepted != null)
                        OnRequestIntercepted.Invoke(this, eventArgs);
                    else
                        tcs.TrySetResult(BuildRawRequest(method, path, version, headerLines, bodyBytes));

                    string? finalRaw = await tcs.Task;
                    if (finalRaw == null) break; // dropped

                    // Forward to real server via the existing targetSsl connection
                    string wireReq = NormalizeWireRequest(finalRaw);
                    byte[] reqBytes = Encoding.UTF8.GetBytes(wireReq);
                    await targetSsl.WriteAsync(reqBytes, 0, reqBytes.Length, ct);
                    await targetSsl.FlushAsync(ct);

                    // Read and log response
                    var sw = Stopwatch.StartNew();
                    var (respStatus, respHeaders, respBody, statusCode, respBytes) =
                        await ReadHttpResponseAsync(targetSsl, method, ct);
                    sw.Stop();

                    // Forward exact wire bytes to browser (preserves binary/compressed data cleanly)
                    if (respBytes.Length > 0)
                    {
                        await clientSsl.WriteAsync(respBytes, 0, respBytes.Length, ct);
                        await clientSsl.FlushAsync(ct);
                    }

                    // Update event and fire OnResponseReceived
                    eventArgs.StatusCode      = statusCode;
                    eventArgs.ResponseStatus  = respStatus;
                    eventArgs.ResponseHeaders = respHeaders;
                    eventArgs.ResponseBody    = respBody;
                    eventArgs.ResponseTimeMs  = sw.ElapsedMilliseconds;
                    eventArgs.ResponseBytes   = respBytes.LongLength;
                    eventArgs.MimeType        = ExtractMime(respHeaders);

                    OnResponseReceived?.Invoke(this, eventArgs);
                }
                catch (OperationCanceledException) { break; }
                catch { break; }
            }
        }

        // ─────────────────────────── HTTP forward & capture ────────────────────

        private async Task ForwardAndCaptureAsync(
            NetworkStream clientStream, string rawRequest, string method,
            string hostAndPort, ProxyRequestEventArgs eventArgs, CancellationToken ct)
        {
            var hp   = hostAndPort.Split(':');
            string h = hp[0];
            int    p = hp.Length > 1 && int.TryParse(hp[1], out int pp) ? pp : 80;

            try
            {
                using var target = new TcpClient();
                target.ReceiveTimeout = 30_000;
                target.SendTimeout    = 30_000;
                await target.ConnectAsync(h, p, ct);
                var ts = target.GetStream();

                string wireReq = NormalizeWireRequest(rawRequest);
                byte[] reqBytes = Encoding.UTF8.GetBytes(wireReq);
                await ts.WriteAsync(reqBytes, 0, reqBytes.Length, ct);
                await ts.FlushAsync(ct);

                var sw = Stopwatch.StartNew();
                var (respStatus, respHeaders, respBody, statusCode, respBytes) =
                    await ReadHttpResponseAsync(ts, method, ct);
                sw.Stop();

                // Send exact wire bytes back to browser
                if (respBytes.Length > 0)
                {
                    await clientStream.WriteAsync(respBytes, 0, respBytes.Length, ct);
                    await clientStream.FlushAsync(ct);
                }

                // Fire response event
                eventArgs.StatusCode      = statusCode;
                eventArgs.ResponseStatus  = respStatus;
                eventArgs.ResponseHeaders = respHeaders;
                eventArgs.ResponseBody    = respBody;
                eventArgs.ResponseTimeMs  = sw.ElapsedMilliseconds;
                eventArgs.ResponseBytes   = respBytes.LongLength;
                eventArgs.MimeType        = ExtractMime(respHeaders);

                OnResponseReceived?.Invoke(this, eventArgs);
            }
            catch { }
        }

        // ─────────────────────────── HTTP response reader ──────────────────────

        private static async Task<(string status, string headers, string body, int code, byte[] rawWireBytes)>
            ReadHttpResponseAsync(Stream stream, string requestMethod, CancellationToken ct)
        {
            // Read status line
            string? statusLine = await ReadLineAsync(stream, ct);
            if (string.IsNullOrEmpty(statusLine))
                return ("HTTP/1.1 0 (empty)", "", "", 0, Array.Empty<byte>());

            int code = 0;
            var sp = statusLine.Split(' ');
            if (sp.Length >= 2) int.TryParse(sp[1], out code);

            // Read response headers
            var headerLines = new List<string>();
            int contentLen  = -1; // -1 = unknown
            bool chunked    = false;

            while (true)
            {
                string? hl = await ReadLineAsync(stream, ct);
                if (hl == null || hl.Length == 0) break;
                headerLines.Add(hl);

                if (hl.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    int.TryParse(hl.Substring(15).Trim(), out contentLen);
                if (hl.StartsWith("Transfer-Encoding:", StringComparison.OrdinalIgnoreCase)
                    && hl.Contains("chunked", StringComparison.OrdinalIgnoreCase))
                    chunked = true;
            }

            var headerSb = new StringBuilder();
            foreach (var h in headerLines) headerSb.AppendLine(h);

            // Responses that never carry a body (RFC 9110)
            bool noBody = requestMethod.Equals("HEAD", StringComparison.OrdinalIgnoreCase)
                       || (code >= 100 && code < 200)
                       || code == 204
                       || code == 304;

            byte[] bodyBytes = Array.Empty<byte>();
            if (!noBody)
            {
                if (chunked)
                    bodyBytes = await ReadChunkedBodyAsync(stream, ct);
                else if (contentLen >= 0)
                    bodyBytes = await ReadExactAsync(stream, contentLen, ct);
                else
                    bodyBytes = await ReadUntilCloseAsync(stream, ct);
            }

            // Build RFC-compliant wire bytes: if original was chunked, replace Transfer-Encoding with exact Content-Length
            var wireHeaderSb = new StringBuilder();
            wireHeaderSb.Append(statusLine).Append("\r\n");
            foreach (var h in headerLines)
            {
                if (chunked && h.StartsWith("Transfer-Encoding:", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (chunked && h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    continue;
                wireHeaderSb.Append(h).Append("\r\n");
            }
            if (chunked)
                wireHeaderSb.Append("Content-Length: ").Append(bodyBytes.Length).Append("\r\n");
            wireHeaderSb.Append("\r\n");

            byte[] headerWire = Encoding.ASCII.GetBytes(wireHeaderSb.ToString());
            byte[] rawWireBytes = new byte[headerWire.Length + bodyBytes.Length];
            Buffer.BlockCopy(headerWire, 0, rawWireBytes, 0, headerWire.Length);
            if (bodyBytes.Length > 0)
                Buffer.BlockCopy(bodyBytes, 0, rawWireBytes, headerWire.Length, bodyBytes.Length);

            // Decode text copy (decompressing gzip/deflate/br if needed) for UI display only
            string body = TryDecodeText(bodyBytes, headerSb.ToString());

            return (statusLine, headerSb.ToString(), body, code, rawWireBytes);
        }

        private static async Task<byte[]> ReadChunkedBodyAsync(Stream stream, CancellationToken ct)
        {
            var ms = new MemoryStream();
            while (true)
            {
                string? sizeLine = await ReadLineAsync(stream, ct);
                if (sizeLine == null) break;
                if (!int.TryParse(sizeLine.Trim().Split(';')[0],
                    System.Globalization.NumberStyles.HexNumber, null, out int chunkSize))
                    break;
                if (chunkSize == 0)
                {
                    // Consume optional trailer headers up to blank line
                    while (!string.IsNullOrEmpty(await ReadLineAsync(stream, ct))) { }
                    break;
                }
                byte[] chunk = await ReadExactAsync(stream, chunkSize, ct);
                ms.Write(chunk, 0, chunk.Length);
                await ReadLineAsync(stream, ct); // trailing CRLF
            }
            return ms.ToArray();
        }

        private static async Task<byte[]> ReadExactAsync(Stream stream, int count, CancellationToken ct)
        {
            if (count <= 0) return Array.Empty<byte>();
            var buf   = new byte[count];
            int total = 0;
            while (total < count)
            {
                int n = await stream.ReadAsync(buf, total, count - total, ct);
                if (n == 0) break;
                total += n;
            }
            if (total < count) Array.Resize(ref buf, total);
            return buf;
        }

        private static async Task<byte[]> ReadUntilCloseAsync(Stream stream, CancellationToken ct)
        {
            var ms  = new MemoryStream();
            var buf = new byte[8192];
            try
            {
                int n;
                while ((n = await stream.ReadAsync(buf, 0, buf.Length, ct)) > 0)
                    ms.Write(buf, 0, n);
            }
            catch { }
            return ms.ToArray();
        }

        // ─────────────────────────── Line reader (works on any Stream) ──────────

        private static async Task<string?> ReadLineAsync(Stream stream, CancellationToken ct)
        {
            var sb  = new StringBuilder();
            var buf = new byte[1];
            while (true)
            {
                int n;
                try { n = await stream.ReadAsync(buf, 0, 1, ct); }
                catch { return sb.Length > 0 ? sb.ToString() : null; }

                if (n == 0) return sb.Length > 0 ? sb.ToString() : null;

                char c = (char)buf[0];
                if (c == '\n')
                {
                    // Strip trailing \r
                    if (sb.Length > 0 && sb[sb.Length - 1] == '\r')
                        sb.Remove(sb.Length - 1, 1);
                    return sb.ToString();
                }
                sb.Append(c);
            }
        }

        // ─────────────────────────── Helpers ───────────────────────────────────

        private static string NormalizeWireRequest(string rawRequest)
        {
            if (string.IsNullOrEmpty(rawRequest)) return rawRequest;

            // Split headers and body regardless of \r\n or \n
            string normalized = rawRequest.Replace("\r\n", "\n");
            int sep = normalized.IndexOf("\n\n", StringComparison.Ordinal);
            string headPart = sep >= 0 ? normalized.Substring(0, sep) : normalized;
            string bodyPart = sep >= 0 ? normalized.Substring(sep + 2) : string.Empty;

            var lines = headPart.Split('\n');
            if (lines.Length == 0) return rawRequest;

            // Normalize request target from full URL (e.g. https://host/path -> /path) for origin server
            var reqParts = lines[0].Split(' ');
            if (reqParts.Length >= 2 &&
                (reqParts[1].StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                 reqParts[1].StartsWith("https://", StringComparison.OrdinalIgnoreCase)) &&
                Uri.TryCreate(reqParts[1], UriKind.Absolute, out var reqUri))
            {
                reqParts[1] = reqUri.PathAndQuery;
                lines[0] = string.Join(" ", reqParts);
            }

            int bodyByteLen = string.IsNullOrEmpty(bodyPart) ? 0 : Encoding.UTF8.GetByteCount(bodyPart);
            bool sawContentLength = false;

            var sb = new StringBuilder();
            sb.Append(lines[0]).Append("\r\n");
            for (int i = 1; i < lines.Length; i++)
            {
                string h = lines[i].TrimEnd('\r');
                if (string.IsNullOrEmpty(h)) continue;
                if (h.StartsWith("Proxy-Connection:", StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append("Connection:").Append(h.Substring(17)).Append("\r\n");
                    continue;
                }
                if (h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append("Content-Length: ").Append(bodyByteLen).Append("\r\n");
                    sawContentLength = true;
                    continue;
                }
                sb.Append(h).Append("\r\n");
            }
            if (!sawContentLength && bodyByteLen > 0)
                sb.Append("Content-Length: ").Append(bodyByteLen).Append("\r\n");

            sb.Append("\r\n");
            if (bodyPart.Length > 0)
                sb.Append(bodyPart);
            return sb.ToString();
        }

        private static string BuildRawRequest(
            string method, string url, string version,
            IEnumerable<string> headerLines, byte[] body)
        {
            var sb = new StringBuilder();
            sb.Append(method).Append(' ').Append(url).Append(' ').Append(version).Append("\r\n");
            foreach (var h in headerLines) sb.Append(h).Append("\r\n");
            sb.Append("\r\n"); // blank line
            if (body.Length > 0) sb.Append(Encoding.UTF8.GetString(body));
            return sb.ToString();
        }

        private static string TryDecodeText(byte[] data, string headers)
        {
            if (data.Length == 0) return string.Empty;
            // Check for binary content types — show summary for UI only (wire bytes remain untouched)
            if (headers.Contains("image/", StringComparison.OrdinalIgnoreCase)
             || headers.Contains("application/octet", StringComparison.OrdinalIgnoreCase)
             || headers.Contains("application/pdf", StringComparison.OrdinalIgnoreCase)
             || headers.Contains("font/", StringComparison.OrdinalIgnoreCase))
            {
                return $"[Binary data — {data.Length:N0} bytes]";
            }

            byte[] displayBytes = data;
            try
            {
                if (headers.Contains("Content-Encoding:", StringComparison.OrdinalIgnoreCase))
                {
                    if (headers.Contains("gzip", StringComparison.OrdinalIgnoreCase))
                    {
                        using var src = new MemoryStream(data);
                        using var gz = new GZipStream(src, CompressionMode.Decompress);
                        using var dst = new MemoryStream();
                        gz.CopyTo(dst);
                        displayBytes = dst.ToArray();
                    }
                    else if (headers.Contains("deflate", StringComparison.OrdinalIgnoreCase))
                    {
                        using var src = new MemoryStream(data);
                        using var df = new DeflateStream(src, CompressionMode.Decompress);
                        using var dst = new MemoryStream();
                        df.CopyTo(dst);
                        displayBytes = dst.ToArray();
                    }
                    else if (headers.Contains("br", StringComparison.OrdinalIgnoreCase))
                    {
                        using var src = new MemoryStream(data);
                        using var br = new BrotliStream(src, CompressionMode.Decompress);
                        using var dst = new MemoryStream();
                        br.CopyTo(dst);
                        displayBytes = dst.ToArray();
                    }
                }
            }
            catch { displayBytes = data; }

            try { return Encoding.UTF8.GetString(displayBytes); }
            catch { return $"[Binary data — {data.Length:N0} bytes]"; }
        }

        private static string ExtractMime(string headers)
        {
            foreach (var line in headers.Split('\n'))
            {
                if (line.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase))
                {
                    var val = line.Substring(13).Trim();
                    var idx = val.IndexOf(';');
                    return idx >= 0 ? val.Substring(0, idx).Trim() : val.Trim();
                }
            }
            return string.Empty;
        }

        private static async Task WriteStringAsync(Stream stream, string text, CancellationToken ct)
        {
            byte[] b = Encoding.UTF8.GetBytes(text);
            await stream.WriteAsync(b, 0, b.Length, ct);
            await stream.FlushAsync(ct);
        }

        public void Dispose() => Stop();
    }
}
