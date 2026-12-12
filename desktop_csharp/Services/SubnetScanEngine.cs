using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using desktop_csharp.Core;

namespace desktop_csharp.Services
{
    public class SubnetScanEngine : IDisposable
    {
        private CancellationTokenSource? _cts;
        private bool _isRunning;

        public event Action<DiscoveredHost>? OnHostDiscovered;
        public event Action<SubnetScanProgress>? OnProgressUpdated;
        public event Action<string>? OnLog;

        public bool IsRunning => _isRunning;

        public async Task<List<DiscoveredHost>> ScanSubnetAsync(SubnetScanConfig config, CancellationToken externalCt = default)
        {
            if (_isRunning) return new List<DiscoveredHost>();
            _isRunning = true;

            _cts?.Dispose();
            _cts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
            var ct = _cts.Token;

            var ipList = ParseIpRange(config.TargetCidr);
            int total = ipList.Count;
            if (total == 0)
            {
                OnLog?.Invoke($"[SUBNET] Invalid target or empty IP range: '{config.TargetCidr}'.");
                _isRunning = false;
                return new List<DiscoveredHost>();
            }
            int scanned = 0;
            int alive = 0;

            OnLog?.Invoke($"[SUBNET] Initiating infrastructure audit on {total} targets (Concurrency: {config.MaxConcurrency})...");

            var discoveredHosts = new ConcurrentBag<DiscoveredHost>();
            using var sem = new SemaphoreSlim(Math.Max(5, config.MaxConcurrency));
            var sw = Stopwatch.StartNew();

            try
            {
                var tasks = ipList.Select(ip => Task.Run(async () =>
                {
                    await sem.WaitAsync(ct);
                    try
                    {
                        var host = await ProbeSingleHostAsync(ip, config, ct);
                        if (host != null && host.IsAlive)
                        {
                            discoveredHosts.Add(host);
                            Interlocked.Increment(ref alive);
                            OnHostDiscovered?.Invoke(host);
                        }
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
                    catch { /* Ignore probe errors */ }
                    finally
                    {
                        sem.Release();
                        int done = Interlocked.Increment(ref scanned);
                        int pct = total > 0 ? (int)((double)done / total * 100) : 100;
                        OnProgressUpdated?.Invoke(new SubnetScanProgress
                        {
                            ScannedHosts = done,
                            TotalHosts = total,
                            AliveHosts = alive,
                            CurrentIp = ip,
                            PercentComplete = pct
                        });
                    }
                }, ct)).ToArray();

                await Task.WhenAll(tasks);
                OnLog?.Invoke($"[SUBNET] Scan complete in {sw.Elapsed.TotalSeconds:F1}s — Found {alive} active host(s).");
            }
            catch (OperationCanceledException)
            {
                OnLog?.Invoke("[SUBNET] Scan cancelled by operator.");
            }
            catch (Exception ex)
            {
                OnLog?.Invoke($"[SUBNET] Error during network audit: {ex.Message}");
            }
            finally
            {
                _isRunning = false;
                sw.Stop();
            }

            return discoveredHosts.OrderBy(h => h.IpAddress).ToList();
        }

        private async Task<DiscoveredHost?> ProbeSingleHostAsync(string ipStr, SubnetScanConfig config, CancellationToken ct)
        {
            // Stage 1: Quick liveness check across discovery ports + configured custom ports
            int[] baseDiscovery = new[] { 80, 443, 22, 445, 8080, 139, 3389 };
            var discoveryPorts = config.Ports != null && config.Ports.Count > 0
                ? baseDiscovery.Concat(config.Ports).Distinct()
                : baseDiscovery;
            bool isAlive = false;
            long responseTimeMs = 0;

            foreach (int port in discoveryPorts)
            {
                ct.ThrowIfCancellationRequested();
                var sw = Stopwatch.StartNew();
                if (await IsPortOpenAsync(ipStr, port, config.TimeoutMs, ct))
                {
                    sw.Stop();
                    isAlive = true;
                    responseTimeMs = sw.ElapsedMilliseconds;
                    break;
                }
            }

            if (!isAlive) return null;

            var host = new DiscoveredHost
            {
                IpAddress = ipStr,
                IsAlive = true,
                ResponseTimeMs = responseTimeMs
            };

            // Reverse DNS lookup (safe, bounded)
            try
            {
                var entry = await Dns.GetHostEntryAsync(ipStr);
                host.Hostname = entry.HostName;
            }
            catch { host.Hostname = ipStr; }

            // Stage 2: Audit all configured ports on this alive host
            var openPorts = new List<int>();
            var banners = new Dictionary<int, string>();

            foreach (int port in config.Ports ?? new List<int>())
            {
                ct.ThrowIfCancellationRequested();
                if (await IsPortOpenAsync(ipStr, port, config.TimeoutMs, ct))
                {
                    openPorts.Add(port);
                    string banner = await GrabBannerAsync(ipStr, port, config.TimeoutMs, ct);
                    if (!string.IsNullOrEmpty(banner))
                    {
                        banners[port] = banner;
                    }
                }
            }

            host.OpenPorts = openPorts;
            host.ServiceBanners = banners;
            return host;
        }

        private async Task<bool> IsPortOpenAsync(string ip, int port, int timeoutMs, CancellationToken ct)
        {
            try
            {
                using var client = new TcpClient();
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(timeoutMs);

                var connectTask = client.ConnectAsync(ip, port, cts.Token).AsTask();
                await connectTask;
                return client.Connected;
            }
            catch { return false; }
        }

        private async Task<string> GrabBannerAsync(string ip, int port, int timeoutMs, CancellationToken ct)
        {
            try
            {
                using var client = new TcpClient();
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(timeoutMs + 200);

                await client.ConnectAsync(ip, port, cts.Token);
                if (!client.Connected) return "";

                var stream = client.GetStream();
                stream.ReadTimeout = timeoutMs;

                // For HTTP ports, send a quick HEAD request
                if (port == 80 || port == 8080 || port == 8000 || port == 8888)
                {
                    byte[] req = Encoding.ASCII.GetBytes($"HEAD / HTTP/1.0\r\nHost: {ip}\r\n\r\n");
                    await stream.WriteAsync(req, 0, req.Length, cts.Token);
                }

                byte[] buffer = new byte[256];
                int bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length, cts.Token);
                if (bytesRead > 0)
                {
                    string raw = Encoding.ASCII.GetString(buffer, 0, bytesRead).Trim();
                    // Extract first informative line
                    var firstLine = raw.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                    return firstLine?.Length > 50 ? firstLine.Substring(0, 50) + "..." : firstLine ?? "";
                }
            }
            catch { }

            return port switch
            {
                21 => "FTP",
                22 => "SSH",
                23 => "Telnet",
                25 => "SMTP",
                80 => "HTTP",
                110 => "POP3",
                139 => "NetBIOS",
                443 => "HTTPS",
                445 => "SMB",
                1433 => "MSSQL",
                3306 => "MySQL",
                3389 => "RDP",
                5432 => "PostgreSQL",
                6379 => "Redis",
                8080 => "HTTP-Alt",
                8443 => "HTTPS-Alt",
                _ => $"Port {port}"
            };
        }

        public void Cancel() => _cts?.Cancel();

        private List<string> ParseIpRange(string input)
        {
            var results = new List<string>();
            input = input.Trim();

            // CIDR /24, /32, /28 etc.
            if (input.Contains('/'))
            {
                var parts = input.Split('/');
                if (parts.Length == 2
                    && IPAddress.TryParse(parts[0].Trim(), out var ip)
                    && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                    && int.TryParse(parts[1].Trim(), out int mask)
                    && mask >= 0 && mask <= 32)
                {
                    if (mask == 32)
                    {
                        results.Add(ip.ToString());
                        return results;
                    }

                    byte[] ipBytes = ip.GetAddressBytes();
                    Array.Reverse(ipBytes);
                    uint ipNum = BitConverter.ToUInt32(ipBytes, 0);

                    uint maskNum = mask == 0 ? 0 : 0xFFFFFFFF << (32 - mask);
                    uint netAddr = ipNum & maskNum;
                    uint bcastAddr = ipNum | ~maskNum;
                    uint start = mask == 31 ? netAddr : netAddr + 1;
                    uint end = mask == 31 ? bcastAddr : bcastAddr - 1;

                    if (end >= start)
                    {
                        // Safety limit to prevent gigabytes of memory allocation on accidental /8
                        ulong count = Math.Min((ulong)(end - start) + 1UL, 512UL);
                        for (ulong i = 0; i < count; i++)
                        {
                            uint current = start + (uint)i;
                            byte[] curBytes = BitConverter.GetBytes(current);
                            Array.Reverse(curBytes);
                            results.Add(new IPAddress(curBytes).ToString());
                        }
                    }
                    return results;
                }
                return results;
            }

            // Range: 192.168.1.1-192.168.1.50 or 192.168.1.1-50
            if (input.Contains('-'))
            {
                var parts = input.Split('-');
                if (parts.Length == 2
                    && IPAddress.TryParse(parts[0].Trim(), out var startIp)
                    && startIp.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                {
                    string endStr = parts[1].Trim();
                    int endOctet = -1;
                    if (int.TryParse(endStr, out int val) && val >= 0 && val <= 255)
                    {
                        endOctet = val;
                    }
                    else if (IPAddress.TryParse(endStr, out var fullEndIp)
                             && fullEndIp.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                    {
                        endOctet = fullEndIp.GetAddressBytes()[3];
                    }

                    if (endOctet != -1)
                    {
                        byte[] startBytes = startIp.GetAddressBytes();
                        int startOctet = startBytes[3];
                        int maxOctet = Math.Min(255, Math.Min(endOctet, startOctet + 254));
                        for (int o = startOctet; o <= maxOctet; o++)
                        {
                            results.Add($"{startBytes[0]}.{startBytes[1]}.{startBytes[2]}.{o}");
                        }
                        return results;
                    }
                }
                return results;
            }

            // Single IP
            if (IPAddress.TryParse(input, out var singleIp)
                && singleIp.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            {
                results.Add(singleIp.ToString());
            }

            return results;
        }

        public void Dispose()
        {
            _cts?.Cancel();
            _cts?.Dispose();
        }
    }
}
