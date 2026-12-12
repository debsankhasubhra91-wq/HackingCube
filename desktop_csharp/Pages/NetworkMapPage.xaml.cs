using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using desktop_csharp.Core;
using desktop_csharp.Services;

namespace desktop_csharp.Pages
{
    public partial class NetworkMapPage : Page
    {
        private SubnetScanEngine? _engine;
        private readonly ObservableCollection<DiscoveredHost> _hosts = new();

        public NetworkMapPage()
        {
            InitializeComponent();
            HostsGrid.ItemsSource = _hosts;
        }

        private async void StartScanBtn_Click(object sender, RoutedEventArgs e)
        {
            string cidr = CidrBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(cidr))
            {
                MessageBox.Show("Please enter a valid CIDR or IP range (e.g. 192.168.1.0/24)", "Network Auditor", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            int concurrency = 30;
            int.TryParse(ConcurrencyBox.Text.Trim(), out concurrency);
            concurrency = Math.Clamp(concurrency, 5, 100);

            var portStrings = PortsBox.Text.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var ports = new List<int>();
            foreach (var pStr in portStrings)
            {
                if (int.TryParse(pStr.Trim(), out int p)) ports.Add(p);
            }

            if (ports.Count == 0)
            {
                ports = new List<int> { 80, 443, 22, 445, 8080 };
            }

            var config = new SubnetScanConfig
            {
                TargetCidr = cidr,
                Ports = ports,
                MaxConcurrency = concurrency,
                TimeoutMs = 400
            };

            _hosts.Clear();
            InspectorHostTitle.Text = "Scanning subnet...";
            InspectorBannersBox.Text = "";
            StartScanBtn.IsEnabled = false;
            StopScanBtn.IsEnabled = true;
            StatusLabel.Text = "Sweeping subnet...";

            _engine?.Dispose();
            _engine = new SubnetScanEngine();

            _engine.OnHostDiscovered += host =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _hosts.Add(host);
                    HostCountText.Text = $"{_hosts.Count} live host(s) identified";
                });
            };

            _engine.OnProgressUpdated += prog =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    StatusLabel.Text = $"Scanned: {prog.ScannedHosts}/{prog.TotalHosts} ({prog.PercentComplete}%) | Alive: {prog.AliveHosts}";
                });
            };

            bool cancelled = false;
            try
            {
                await _engine.ScanSubnetAsync(config);
                cancelled = StatusLabel.Text == "Stopping...";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Subnet audit error: {ex.Message}", "Network Auditor", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                StartScanBtn.IsEnabled = true;
                StopScanBtn.IsEnabled = false;
                StatusLabel.Text = cancelled ? "Scan Cancelled" : "Scan Complete";
            }
        }

        private void StopScanBtn_Click(object sender, RoutedEventArgs e)
        {
            _engine?.Cancel();
            StopScanBtn.IsEnabled = false;
            StatusLabel.Text = "Stopping...";
        }

        private void HostsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (HostsGrid.SelectedItem is DiscoveredHost host)
            {
                InspectorHostTitle.Text = $"{host.IpAddress} ({host.Hostname})";
                var sb = new StringBuilder();
                sb.AppendLine($"Host IP:        {host.IpAddress}");
                sb.AppendLine($"Hostname:       {host.Hostname}");
                sb.AppendLine($"Response Time:  {host.ResponseTimeMs} ms");
                sb.AppendLine($"Open Ports:     {host.OpenPortsString}");
                sb.AppendLine();
                sb.AppendLine("── Port Services & Banners ──");

                if (host.ServiceBanners.Count > 0)
                {
                    foreach (var kvp in host.ServiceBanners)
                    {
                        sb.AppendLine($"Port {kvp.Key,5}: {kvp.Value}");
                    }
                }
                else
                {
                    sb.AppendLine("No service banner responses captured.");
                }

                InspectorBannersBox.Text = sb.ToString();
            }
        }

        private void AuditHostInMainBtn_Click(object sender, RoutedEventArgs e)
        {
            if (HostsGrid.SelectedItem is DiscoveredHost host)
            {
                if (Application.Current.MainWindow is MainWindow mw)
                {
                    // Navigate to Dashboard and pre-fill Target URL
                    string target = host.OpenPorts.Contains(443) ? $"https://{host.IpAddress}" : $"http://{host.IpAddress}";
                    mw.UrlTextBox.Text = target;
                    mw.NavDashboard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
            }
            else
            {
                CustomMessageBox.Show("Please select a host from the list first.", "Network Auditor", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
    }
}
