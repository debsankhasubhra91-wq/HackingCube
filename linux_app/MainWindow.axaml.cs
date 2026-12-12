using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using desktop_csharp.Core;
using desktop_csharp.LinuxApp.Views;
using desktop_csharp.Services;

namespace desktop_csharp.LinuxApp
{
    public class ConsoleLineVm
    {
        public string Text { get; set; } = "";
        public IBrush ColorBrush { get; set; } = Brushes.LightGray;
    }

    public class DashboardFindingVm
    {
        public VulnerabilityReport Report { get; }
        public string Title => Report.Title;
        public string AffectedPath => Report.AffectedPath;
        public string CweId => string.IsNullOrEmpty(Report.CweId) ? "N/A" : Report.CweId;
        public string SevLabel => Report.Severity.ToString().ToUpperInvariant();
        public IBrush SevBrush => ThemeManager.SeverityBrush(Report.Severity);

        public DashboardFindingVm(VulnerabilityReport report)
        {
            Report = report;
        }
    }

    public partial class MainWindow : Window
    {
        private ScanOrchestrator? _orchestrator;
        private bool _isScanning;
        private List<VulnerabilityReport> _allFindings = new();
        private string _currentFilter = "All";
        private readonly ObservableCollection<ConsoleLineVm> _consoleLines = new();
        private DispatcherTimer? _reqTimer;

        public MainWindow()
        {
            InitializeComponent();
            ConsoleList.ItemsSource = _consoleLines;

            InvestigatorView.OnSendToIntruder += (m, u, h, b) =>
            {
                IntruderView.LoadRequest(m, u, h, b);
                SwitchTab("Intruder");
            };
            ProxyView.OnSendToRepeater += (m, u, h, b) =>
            {
                InvestigatorView.OpenRepeater(m, u, h, b);
                SwitchTab("Repeater");
            };
            ProxyView.OnSendToIntruder += (m, u, h, b) =>
            {
                IntruderView.LoadRequest(m, u, h, b);
                SwitchTab("Intruder");
            };

            Closing += (_, _) =>
            {
                ProxyView.ShutdownProxy();
                _orchestrator?.CancelScan();
                _orchestrator?.Dispose();
            };

            AddConsoleLine("HACKINGCUBE", " v5.0 ready. Enter a target URL and click START SCAN.", "#00d4ff");
            AddConsoleLine("INFO:", " Full DAST + NoSQLi + Proxy MITM + Intruder + Compliance loaded.", "#8899aa");
        }

        private void ThemeToggleBtn_Changed(object? sender, RoutedEventArgs e)
        {
            bool dark = ThemeToggleBtn.IsChecked == true;
            ThemeToggleBtn.Content = dark ? "☾ Dark" : "☀ Light";
            ThemeManager.Apply(dark);
            RefreshFindingsList();
            UpdateSectors(_allFindings);
        }

        private void NavTab_Click(object? sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
                SwitchTab(tag);
        }

        private void SwitchTab(string tag)
        {
            DashboardView.IsVisible = tag == "Dashboard";
            InvestigatorView.IsVisible = tag == "Repeater";
            IntruderView.IsVisible = tag == "Intruder";
            ProxyView.IsVisible = tag == "Proxy";
            NetworkView.IsVisible = tag == "Network";
            ComplianceView.IsVisible = tag == "Compliance";
            ConfigView.IsVisible = tag == "Config";

            if (tag == "Network")
                NetworkView.SetTargetUrl(UrlTextBox.Text?.Trim() ?? "");
            if (tag == "Compliance")
                ComplianceView.SetAuditData(
                    _orchestrator?.LastTarget?.BaseUrl ?? UrlTextBox.Text?.Trim() ?? "https://target.local",
                    _allFindings,
                    _orchestrator?.SslAnalysis,
                    _orchestrator?.HeaderAnalysis);

            var navMap = new (Button Btn, string Key)[]
            {
                (NavDashboard, "Dashboard"), (NavRepeater, "Repeater"), (NavIntruder, "Intruder"),
                (NavProxy, "Proxy"), (NavNetwork, "Network"), (NavCompliance, "Compliance"), (NavConfig, "Config")
            };
            foreach (var (btn, key) in navMap)
            {
                bool active = key == tag;
                btn.Classes.Set("NavTabActive", active);
                btn.Classes.Set("NavTab", !active);
            }
        }

        private async void StartBtn_Click(object? sender, RoutedEventArgs e)
        {
            if (_isScanning) return;

            string rawUrl = UrlTextBox.Text?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(rawUrl) || rawUrl == "https://")
            {
                await DialogHelper.ShowMessageAsync(this, "No Target", "Please enter a target URL before scanning.");
                return;
            }
            if (!rawUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !rawUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                rawUrl = "https://" + rawUrl;
                UrlTextBox.Text = rawUrl;
            }
            if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
            {
                await DialogHelper.ShowMessageAsync(this, "Invalid URL", "Please enter a valid http:// or https:// URL.");
                return;
            }

            _isScanning = true;
            StartBtn.IsVisible = false;
            StopBtn.IsVisible = true;
            _allFindings.Clear();
            _consoleLines.Clear();
            ResultsList.ItemsSource = null;
            CritCount.Text = HighCount.Text = MedCount.Text = LowCount.Text = "0";
            ScanProgressBar.Value = 0;
            StatusPhaseText.Text = "Starting...";
            TxtRequestCount.Text = "Requests: 0";
            ResetSectors();

            _reqTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _reqTimer.Tick -= ReqTimer_Tick;
            _reqTimer.Tick += ReqTimer_Tick;
            _reqTimer.Start();

            var cfg = ConfigView.GetConfig();
            cfg.Profile = ProfileCombo.SelectedIndex switch
            {
                1 => ScanProfile.FullScan,
                2 => ScanProfile.QuickRecon,
                3 => ScanProfile.HeaderAnalysis,
                _ => ScanProfile.OwaspTop10
            };
            cfg.DeepScan = DeepScanCb.IsChecked == true;
            cfg.Comprehensive = CompScanCb.IsChecked == true;
            cfg.DirectoryFuzz = DirFuzzCb.IsChecked == true;
            cfg.OastEnabled = OastCb.IsChecked == true;
            cfg.AnonymousMode = AnonCb.IsChecked == true;

            var target = new ScanTarget
            {
                BaseUrl = rawUrl,
                Domain = uri.Host,
                InScopeDomains = new List<string> { uri.Host }
            };

            _orchestrator?.Dispose();
            _orchestrator = new ScanOrchestrator();
            _orchestrator.OnConsoleLog += (prefix, msg, hex) => Dispatcher.UIThread.Post(() => AddConsoleLine(prefix, msg, hex));
            _orchestrator.OnProgress += p => Dispatcher.UIThread.Post(() =>
            {
                ScanProgressBar.Value = p.PercentComplete;
                StatusPhaseText.Text = $"{p.PercentComplete}% — {p.StatusMessage}";
            });

            try
            {
                _allFindings = await _orchestrator.ExecuteScanAsync(target, cfg);
                OnScanComplete(_allFindings);
            }
            catch (Exception ex)
            {
                AddConsoleLine("ERROR:", $" {ex.Message}", "#ff3366");
                await DialogHelper.ShowMessageAsync(this, "Scan Error", ex.Message);
            }
            finally
            {
                _reqTimer?.Stop();
                if (_orchestrator != null)
                    TxtRequestCount.Text = $"Requests: {_orchestrator.TotalRequestsSent:N0}";
                StartBtn.IsVisible = true;
                StopBtn.IsVisible = false;
                _isScanning = false;
            }
        }

        private void ReqTimer_Tick(object? sender, EventArgs e)
        {
            if (_orchestrator != null)
                TxtRequestCount.Text = $"Requests: {_orchestrator.TotalRequestsSent:N0}";
        }

        private void StopBtn_Click(object? sender, RoutedEventArgs e)
        {
            _orchestrator?.CancelScan();
            AddConsoleLine("ABORT:", " Cancellation requested...", "#ffcc00");
        }

        private void OnScanComplete(List<VulnerabilityReport> findings)
        {
            CritCount.Text = findings.Count(f => f.Severity == SeverityLevel.Critical && f.Status == FindingStatus.Open).ToString();
            HighCount.Text = findings.Count(f => f.Severity == SeverityLevel.High && f.Status == FindingStatus.Open).ToString();
            MedCount.Text = findings.Count(f => f.Severity == SeverityLevel.Medium && f.Status == FindingStatus.Open).ToString();
            LowCount.Text = findings.Count(f => f.Severity == SeverityLevel.Low && f.Status == FindingStatus.Open).ToString();

            RefreshFindingsList();
            UpdateSectors(findings);
            InvestigatorView.LoadFindings(findings);
            ComplianceView.SetAuditData(
                _orchestrator?.LastTarget?.BaseUrl ?? UrlTextBox.Text?.Trim() ?? "",
                findings,
                _orchestrator?.SslAnalysis,
                _orchestrator?.HeaderAnalysis);
        }

        private void RefreshFindingsList()
        {
            var open = _allFindings
                .Where(f => f.Status == FindingStatus.Open)
                .Where(f => _currentFilter == "All" || f.Severity.ToString() == _currentFilter)
                .Select(f => new DashboardFindingVm(f))
                .ToList();
            ResultsList.ItemsSource = open;
            TxtResultsHeader.Text = $"FINDINGS ({open.Count} shown — click to inspect)";
        }

        private void FilterSeverity_Click(object? sender, RoutedEventArgs e)
        {
            if (sender is Button b && b.Tag is string sev)
            {
                _currentFilter = sev;
                RefreshFindingsList();
            }
        }

        private void ResultsList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (ResultsList.SelectedItem is DashboardFindingVm vm)
            {
                InvestigatorView.LoadFindings(_allFindings);
                SwitchTab("Repeater");
                AddConsoleLine("INSPECT:", $" Opened finding '{vm.Title}' in Investigator.", "#00d4ff");
            }
        }

        private void ResetSectors()
        {
            foreach (var txt in new[] { TxtSecSqli, TxtSecXss, TxtSecSsrf, TxtSecAuth, TxtSecDir, TxtSecHdr })
            {
                txt.Text = "SCAN";
                txt.Foreground = Application.Current?.Resources["AccentText"] as IBrush ?? Brushes.Cyan;
            }
        }

        private void UpdateSectors(List<VulnerabilityReport> findings)
        {
            var open = findings.Where(f => f.Status == FindingStatus.Open).ToList();
            SetSector(TxtSecSqli, open.Any(f => f.Category == VulnCategory.SqlInjection || f.Category == VulnCategory.NoSqlInjection));
            SetSector(TxtSecXss, open.Any(f => f.Category == VulnCategory.CrossSiteScripting));
            SetSector(TxtSecSsrf, open.Any(f => f.Category == VulnCategory.ServerSideRequestForgery));
            SetSector(TxtSecAuth, open.Any(f => f.Category == VulnCategory.BrokenAuthentication || f.Category == VulnCategory.JwtVulnerability || f.Category == VulnCategory.BrokenAccessControl));
            SetSector(TxtSecDir, open.Any(f => f.Category == VulnCategory.LocalFileInclusion || f.Category == VulnCategory.SensitiveDataExposure || f.Category == VulnCategory.InformationDisclosure));
            SetSector(TxtSecHdr, open.Any(f => f.Category == VulnCategory.WeakHeaders || f.Category == VulnCategory.SecurityMisconfiguration || f.Category == VulnCategory.CorsMisconfiguration));
        }

        private static void SetSector(TextBlock lbl, bool alert)
        {
            lbl.Text = alert ? "ALERT" : "CLEAN";
            string key = alert ? "CriticalBrush" : "SuccessBrush";
            lbl.Foreground = Application.Current?.Resources[key] as IBrush ?? (alert ? Brushes.Red : Brushes.Green);
        }

        private void AddConsoleLine(string prefix, string msg, string hexColor)
        {
            IBrush brush = Brushes.LightGray;
            try
            {
                brush = new SolidColorBrush(Color.Parse(hexColor.StartsWith('#') ? hexColor : "#8899aa"));
            }
            catch { }
            _consoleLines.Add(new ConsoleLineVm { Text = $"{prefix}{msg}", ColorBrush = brush });
            if (_consoleLines.Count > 500) _consoleLines.RemoveAt(0);
            if (_consoleLines.Count > 0) ConsoleList.ScrollIntoView(_consoleLines[^1]);
        }

        private async void BtnSaveSession_Click(object? sender, RoutedEventArgs e)
        {
            if (_allFindings.Count == 0 && string.IsNullOrWhiteSpace(UrlTextBox.Text)) return;
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save HackingCube Session",
                SuggestedFileName = $"HackingCube_Session_{DateTime.Now:yyyyMMdd_HHmmss}.hcs",
                DefaultExtension = "hcs"
            });
            if (file == null) return;
            try
            {
                SessionService.Save(new SessionData
                {
                    TargetUrl = UrlTextBox.Text?.Trim() ?? "",
                    Findings = _allFindings,
                    DiscoveredUrls = _orchestrator?.DiscoveredUrls ?? new List<string>(),
                    TotalRequestsSent = _orchestrator?.TotalRequestsSent ?? 0
                }, file.Path.LocalPath);
                await DialogHelper.ShowMessageAsync(this, "Session Saved", $"Saved to:\n{file.Path.LocalPath}");
            }
            catch (Exception ex) { await DialogHelper.ShowMessageAsync(this, "Save Error", ex.Message); }
        }

        private async void BtnLoadSession_Click(object? sender, RoutedEventArgs e)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Load HackingCube Session",
                AllowMultiple = false
            });
            if (files.Count == 0) return;
            try
            {
                var data = SessionService.Load(files[0].Path.LocalPath);
                if (data == null)
                {
                    await DialogHelper.ShowMessageAsync(this, "Load Error", "Could not parse session file.");
                    return;
                }
                UrlTextBox.Text = data.TargetUrl;
                _allFindings = data.Findings ?? new List<VulnerabilityReport>();
                TxtRequestCount.Text = $"Requests: {data.TotalRequestsSent:N0}";
                OnScanComplete(_allFindings);
                AddConsoleLine("SESSION:", $" Loaded {_allFindings.Count} findings from {files[0].Path.LocalPath}", "#2ecc71");
            }
            catch (Exception ex) { await DialogHelper.ShowMessageAsync(this, "Load Error", ex.Message); }
        }

        private async void BtnExportPdf_Click(object? sender, RoutedEventArgs e)
        {
            if (_allFindings.Count == 0 && _orchestrator == null)
            {
                await DialogHelper.ShowMessageAsync(this, "No Data", "Run a scan or load a session before exporting PDF.");
                return;
            }
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export HackingCube PDF Report",
                SuggestedFileName = $"HackingCube_Report_{DateTime.Now:yyyyMMdd_HHmmss}.pdf",
                DefaultExtension = "pdf"
            });
            if (file == null) return;

            try
            {
                PdfReportExporter.GeneratePdfReport(
                    outputPath: file.Path.LocalPath,
                    target: _orchestrator?.LastTarget ?? new ScanTarget { BaseUrl = UrlTextBox.Text ?? "" },
                    config: _orchestrator?.LastConfig,
                    findings: _allFindings,
                    techStack: _orchestrator?.DetectedTech,
                    sslReport: _orchestrator?.SslAnalysis,
                    headerReport: _orchestrator?.HeaderAnalysis,
                    oastInteractions: _orchestrator?.OastInteractions,
                    discoveredUrls: _orchestrator?.DiscoveredUrls,
                    scanDuration: _orchestrator?.LastScanDuration ?? TimeSpan.Zero,
                    requestCount: _orchestrator?.TotalRequestsSent ?? 0);

                await DialogHelper.ShowMessageAsync(this, "PDF Exported", $"Report saved to:\n{file.Path.LocalPath}");
            }
            catch (Exception ex) { await DialogHelper.ShowMessageAsync(this, "Export Error", ex.Message); }
        }
    }
}
