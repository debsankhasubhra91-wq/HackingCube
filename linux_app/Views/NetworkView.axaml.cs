using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using desktop_csharp.Core;
using desktop_csharp.Services;

namespace desktop_csharp.LinuxApp.Views
{
    public partial class NetworkView : UserControl
    {
        private SubnetScanEngine? _engine;
        private readonly ObservableCollection<DiscoveredHost> _hosts = new();

        public NetworkView()
        {
            InitializeComponent();
            HostsList.ItemsSource = _hosts;
        }

        public void SetTargetUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(AuditUrlBox.Text) && !string.IsNullOrWhiteSpace(url))
                AuditUrlBox.Text = url;
        }

        private async void StartScanBtn_Click(object? sender, RoutedEventArgs e)
        {
            var owner = TopLevel.GetTopLevel(this) as Window;
            string cidr = CidrBox.Text?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(cidr))
            {
                if (owner != null) await DialogHelper.ShowMessageAsync(owner, "Network Map", "Enter a valid CIDR or IP (e.g. 192.168.1.0/24).");
                return;
            }

            int concurrency = 30;
            int.TryParse(ConcurrencyBox.Text?.Trim(), out concurrency);
            concurrency = Math.Clamp(concurrency, 5, 100);

            var ports = new List<int>();
            foreach (var p in (PortsBox.Text ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(p.Trim(), out int port) && port > 0 && port <= 65535) ports.Add(port);
            }
            if (ports.Count == 0) ports = new List<int> { 80, 443, 22, 445, 8080 };

            _hosts.Clear();
            HostCountText.Text = "0 live host(s) discovered";
            InspectorTitle.Text = $"Sweeping {cidr}...";
            InspectorDetailsBox.Text = "";
            StartScanBtn.IsEnabled = false;
            StopScanBtn.IsEnabled = true;

            _engine?.Dispose();
            _engine = new SubnetScanEngine();
            _engine.OnHostDiscovered += h => Dispatcher.UIThread.Post(() =>
            {
                _hosts.Add(h);
                HostCountText.Text = $"{_hosts.Count} live host(s) discovered";
            });
            _engine.OnProgressUpdated += p => Dispatcher.UIThread.Post(() =>
            {
                StatusLabel.Text = $"Scanned {p.ScannedHosts}/{p.TotalHosts} ({p.PercentComplete}%) | Alive: {p.AliveHosts}";
            });

            try
            {
                await _engine.ScanSubnetAsync(new SubnetScanConfig
                {
                    TargetCidr = cidr,
                    Ports = ports,
                    MaxConcurrency = concurrency,
                    TimeoutMs = 400
                });
                StatusLabel.Text = $"Complete — {_hosts.Count} host(s) found";
            }
            catch (Exception ex)
            {
                if (owner != null) await DialogHelper.ShowMessageAsync(owner, "Subnet Scan Error", ex.Message);
            }
            finally
            {
                StartScanBtn.IsEnabled = true;
                StopScanBtn.IsEnabled = false;
            }
        }

        private void StopScanBtn_Click(object? sender, RoutedEventArgs e)
        {
            _engine?.Cancel();
            StopScanBtn.IsEnabled = false;
            StatusLabel.Text = "Cancelling...";
        }

        private void HostsList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (HostsList.SelectedItem is not DiscoveredHost h) return;
            InspectorTitle.Text = $"HOST: {h.IpAddress} ({h.Hostname})";
            var sb = new StringBuilder();
            sb.AppendLine($"IP Address  : {h.IpAddress}");
            sb.AppendLine($"Hostname    : {h.Hostname}");
            sb.AppendLine($"Open Ports  : {h.OpenPortsString}");
            sb.AppendLine("\n=== SERVICE BANNERS ===");
            foreach (var kvp in h.ServiceBanners)
                sb.AppendLine($"[Port {kvp.Key}] {kvp.Value}");
            InspectorDetailsBox.Text = sb.ToString();
        }

        private async void BtnAuditTlsHeaders_Click(object? sender, RoutedEventArgs e)
        {
            string url = AuditUrlBox.Text?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(url)) return;
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                url = "https://" + url;
                AuditUrlBox.Text = url;
            }
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;

            BtnAuditTlsHeaders.IsEnabled = false;
            InspectorTitle.Text = $"SSL/TLS & Header Audit: {url}";
            InspectorDetailsBox.Text = "Running audit...";

            try
            {
                var target = new ScanTarget { BaseUrl = url, Domain = uri.Host, InScopeDomains = new List<string> { uri.Host } };
                var cfg = new ScanConfiguration { TimeoutMs = 10000, RequestDelayMs = 0 };
                using var client = new EthicalHttpClient(target, cfg);
                var auditor = new NetworkAuditService(client);

                var ssl = await auditor.AnalyzeSslAsync(target, cfg, default);
                var hdrs = await auditor.CheckHeadersAsync(target, cfg, default);

                var sb = new StringBuilder();
                sb.AppendLine($"=== SSL / TLS POSTURE ({url}) ===");
                sb.AppendLine($"Protocol           : {ssl.Protocol ?? "Unknown"} (TLS 1.3: {ssl.SupportsTls13})");
                sb.AppendLine($"HSTS Enabled       : {ssl.HasHsts} | Self-Signed: {ssl.IsSelfSigned}");
                if (!string.IsNullOrEmpty(ssl.CommonName))
                    sb.AppendLine($"Certificate        : {ssl.CommonName} (Issuer: {ssl.Issuer}, Expires: {ssl.CertExpiry:yyyy-MM-dd})");
                if (ssl.Warnings.Count > 0)
                {
                    sb.AppendLine("Warnings:");
                    foreach (var w in ssl.Warnings) sb.AppendLine($"  - {w}");
                }
                else
                {
                    sb.AppendLine("Warnings           : None");
                }

                sb.AppendLine();
                sb.AppendLine($"=== HTTP SECURITY HEADERS (Score: {hdrs.Score}/100) ===");
                sb.AppendLine("Missing Headers: " + (hdrs.MissingHeaders.Count == 0 ? "None" : string.Join(", ", hdrs.MissingHeaders)));
                foreach (var f in hdrs.Findings)
                    sb.AppendLine($"  [{f.Severity}] {f.Title}: {f.Description}");

                InspectorDetailsBox.Text = sb.ToString();
                StatusLabel.Text = $"Header Score: {hdrs.Score}/100";
            }
            catch (Exception ex)
            {
                InspectorDetailsBox.Text = $"Audit error: {ex.Message}";
            }
            finally
            {
                BtnAuditTlsHeaders.IsEnabled = true;
            }
        }
    }
}
