using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using desktop_csharp.Core;
using desktop_csharp.Services;

namespace desktop_csharp
{
    public partial class MainWindow : Window
    {
        private ScanOrchestrator? _orchestrator;

        private Pages.InvestigatorPage? _investigatorPage;
        private Pages.IntruderPage? _intruderPage;
        private Pages.ProxyPage? _proxyPage;
        private Pages.NetworkMapPage? _networkMapPage;
        private Pages.CompliancePage? _compliancePage;
        private Pages.ConfigPage? _configPage;
        private bool _isScanning = false;

        private readonly List<string> _recentTargets = new();
        private List<VulnerabilityReport> _allFindings = new();
        private string _currentFilter = "All";

        private bool _isDarkMode = true;

        private System.Windows.Threading.DispatcherTimer? _requestCountTimer;

        public MainWindow()
        {
            InitializeComponent();
            
            // Prevent crashes from rapid Frame navigation or aborted async transitions
            PageFrame.NavigationFailed += (s, e) => { e.Handled = true; };
            Closing += (s, e) =>
            {
                _proxyPage?.ShutdownProxy();
                _orchestrator?.CancelScan();
                _orchestrator?.Dispose();
            };

            // Initialize active nav tab visual
            UpdateNavTabVisuals(NavDashboard);

            AddConsoleLine("HACKINGCUBE", " v5.0 ready. Enter a target URL and click Start Scan.", "AccentText");
            AddConsoleLine("INFO:", " OWASP Top 10 profile loaded. All modules active.", "TextMuted");
        }

        private void StartRequestCountTimer()
        {
            if (_requestCountTimer == null)
            {
                _requestCountTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(500)
                };
                _requestCountTimer.Tick += (s, e) =>
                {
                    if (_orchestrator != null)
                    {
                        TxtRequestCount.Text = $"Requests: {_orchestrator.TotalRequestsSent:N0}";
                    }
                };
            }
            _requestCountTimer.Start();
        }

        private void StopRequestCountTimer()
        {
            _requestCountTimer?.Stop();
            if (_orchestrator != null)
            {
                TxtRequestCount.Text = $"Requests: {_orchestrator.TotalRequestsSent:N0}";
            }
        }

        // ═══════════ NAV & THEME ═══════════
        private void ThemeToggleCb_Checked(object sender, RoutedEventArgs e)
        {
            // Checked = Light Mode
            SetTheme(false);
        }

        private void ThemeToggleCb_Unchecked(object sender, RoutedEventArgs e)
        {
            // Unchecked = Dark Mode
            SetTheme(true);
        }

        private void SetTheme(bool isDark)
        {
            try
            {
                _isDarkMode = isDark;
                var themeUri = new Uri($"pack://application:,,,/Themes/{(isDark ? "DarkTheme" : "LightTheme")}.xaml", UriKind.Absolute);
                var dict = new ResourceDictionary { Source = themeUri };
                
                // Never clear MergedDictionaries completely to prevent resource lookup crashes during render passes
                if (Application.Current.Resources.MergedDictionaries.Count > 0)
                    Application.Current.Resources.MergedDictionaries[0] = dict;
                else
                    Application.Current.Resources.MergedDictionaries.Add(dict);

                if (_allFindings != null && _allFindings.Count > 0)
                {
                    var crit = _allFindings.Count(f => f.Severity == SeverityLevel.Critical && f.Status == FindingStatus.Open);
                    var high = _allFindings.Count(f => f.Severity == SeverityLevel.High     && f.Status == FindingStatus.Open);
                    var med  = _allFindings.Count(f => f.Severity == SeverityLevel.Medium   && f.Status == FindingStatus.Open);
                    var low  = _allFindings.Count(f => f.Severity == SeverityLevel.Low      && f.Status == FindingStatus.Open);

                    PopulateResultsTable(_allFindings);
                    DrawDonutChart(crit, high, med, low);
                    AnimateBarChart(_allFindings);
                }
                else
                {
                    DrawDonutChart(0, 0, 0, 0);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[THEME ERROR]: {ex.Message}");
            }
        }

        private void NavTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn) return;
            string tag = btn.Tag?.ToString() ?? "";
            
            // Update button visuals safely without destroying ControlTemplates
            UpdateNavTabVisuals(btn);
            
            DashboardContent.Visibility = tag == "Dashboard" ? Visibility.Visible : Visibility.Collapsed;
            PageFrame.Visibility = tag != "Dashboard" ? Visibility.Visible : Visibility.Collapsed;
            
            try
            {
                switch (tag)
                {
                    case "Repeater":
                        _investigatorPage ??= new Pages.InvestigatorPage();
                        _investigatorPage.LoadFindings(_allFindings);
                        PageFrame.Content = _investigatorPage;
                        break;
                    case "Intruder":
                        _intruderPage ??= new Pages.IntruderPage();
                        PageFrame.Content = _intruderPage;
                        break;
                    case "Proxy":
                        _proxyPage ??= new Pages.ProxyPage();
                        PageFrame.Content = _proxyPage;
                        break;
                    case "Network":
                        _networkMapPage ??= new Pages.NetworkMapPage();
                        PageFrame.Content = _networkMapPage;
                        break;
                    case "Compliance":
                        _compliancePage ??= new Pages.CompliancePage();
                        _compliancePage.SetAuditData(UrlTextBox.Text.Trim(), _allFindings, _orchestrator?.SslAnalysis, _orchestrator?.HeaderAnalysis);
                        PageFrame.Content = _compliancePage;
                        break;
                    case "Config":
                        _configPage ??= new Pages.ConfigPage();
                        PageFrame.Content = _configPage;
                        break;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[NAVIGATION ERROR]: {ex.Message}");
            }
        }

        public void UpdateNavTabVisuals(Button activeBtn)
        {
            var navTabs = new[] { NavDashboard, NavRepeater, NavIntruder, NavProxy, NavNetwork, NavCompliance, NavConfig };

            foreach (var b in navTabs)
            {
                if (b == activeBtn)
                {
                    b.SetResourceReference(Control.BackgroundProperty, "BgLevel2");
                    b.SetResourceReference(Control.ForegroundProperty, "AccentText");
                }
                else
                {
                    b.Background = Brushes.Transparent;
                    b.SetResourceReference(Control.ForegroundProperty, "TextMuted");
                }
            }
        }

        public void OpenIntruderWithRequest(string method, string url, string headers, string body)
        {
            _intruderPage ??= new Pages.IntruderPage();
            _intruderPage.LoadRequest(method, url, headers, body);
            UpdateNavTabVisuals(NavIntruder);
            DashboardContent.Visibility = Visibility.Collapsed;
            PageFrame.Visibility = Visibility.Visible;
            PageFrame.Content = _intruderPage;
        }

        // ═══════════ INFO ═══════════
        private void InfoBtn_Click(object sender, RoutedEventArgs e)
        {
            string infoText = "HackingCube 5.0\n\n" +
                              "A Cyber Security Tool for ethical hackers.\n\n" +
                              "How to use:\n" +
                              "1. Dashboard: Enter a Target URL and select a Scan Profile. Click Start Scan to begin discovering vulnerabilities.\n" +
                              "2. Repeater: Manually craft and send HTTP requests to test specific endpoints or reproduce findings.\n" +
                              "3. Config: Set global parameters like concurrency threads, delays, and authentication cookies/headers.\n\n" +
                              "Key Features:\n" +
                              "- Deep Scan: Aggressively crawls all available paths.\n" +
                              "- Anonymous Mode: Rotates User-Agents and X-Forwarded-For headers.\n" +
                              "- Export: Click 'Export Report' after a scan to generate a PDF summary.\n\n" +
                              "Disclaimer: This tool is intended for authorized security testing only.";
                              
            CustomMessageBox.Show(infoText, "About HackingCube", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ═══════════ SESSION ═══════════
        private void MenuSaveSession_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "HackingCube Session (*.hcs)|*.hcs|JSON Files (*.json)|*.json|All Files (*.*)|*.*",
                DefaultExt = ".hcs",
                FileName = $"session_{DateTime.Now:yyyyMMdd_HHmmss}.hcs"
            };

            if (dlg.ShowDialog() == true)
            {
                try
                {
                    var data = new SessionData
                    {
                        TargetUrl = UrlTextBox.Text.Trim(),
                        SavedAt = DateTime.Now,
                        AppVersion = "5.0",
                        Findings = _allFindings ?? new List<VulnerabilityReport>(),
                        DiscoveredUrls = _orchestrator?.DiscoveredUrls ?? new List<string>(),
                        DetectedWebServer = _orchestrator?.DetectedTech?.WebServer ?? string.Empty,
                        DetectedFramework = _orchestrator?.DetectedTech?.BackendFramework ?? string.Empty,
                        TotalRequestsSent = _orchestrator?.TotalRequestsSent ?? 0
                    };
                    SessionService.Save(data, dlg.FileName);
                    AddConsoleLine("SESSION:", $" Session saved successfully to {dlg.FileName}", "SuccessBrush");
                    CustomMessageBox.Show($"Session saved to {dlg.FileName}", "Session Saved", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    CustomMessageBox.Show($"Failed to save session:\n{ex.Message}", "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void MenuLoadSession_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "HackingCube Session (*.hcs)|*.hcs|JSON Files (*.json)|*.json|All Files (*.*)|*.*"
            };

            if (dlg.ShowDialog() == true)
            {
                try
                {
                    var data = SessionService.Load(dlg.FileName);
                    if (data == null)
                    {
                        CustomMessageBox.Show("Could not read session file.", "Load Error", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    UrlTextBox.Text = data.TargetUrl;
                    _allFindings = data.Findings ?? new List<VulnerabilityReport>();
                    OnScanComplete(_allFindings);

                    TxtRequestCount.Text = $"Requests: {data.TotalRequestsSent:N0}";

                    _investigatorPage ??= new Pages.InvestigatorPage();
                    _investigatorPage.LoadFindings(_allFindings);
                    PageFrame.Content = _investigatorPage;

                    UpdateNavTabVisuals(NavRepeater);
                    DashboardContent.Visibility = Visibility.Collapsed;
                    PageFrame.Visibility = Visibility.Visible;

                    AddConsoleLine("SESSION:", $" Loaded {data.Findings?.Count ?? 0} findings from {dlg.FileName} (Saved: {data.SavedAt})", "SuccessBrush");
                    CustomMessageBox.Show($"Session loaded successfully with {data.Findings?.Count ?? 0} findings.", "Session Loaded", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    CustomMessageBox.Show($"Failed to load session:\n{ex.Message}", "Load Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        // ═══════════ SCAN LOGIC ═══════════
        private async void StartBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning) return; // Prevent multiple concurrent scans from rapid clicks

            if (string.IsNullOrWhiteSpace(UrlTextBox.Text) || UrlTextBox.Text == "https://")
            {
                CustomMessageBox.Show("Please enter a target URL before scanning.", "No Target",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _isScanning = true;
            StartBtn.Visibility = Visibility.Collapsed;
            StopBtn.Visibility  = Visibility.Visible;
            StopBtn.IsEnabled   = true;

            TxtRequestCount.Text = "Requests: 0";
            StartRequestCountTimer();

            ResultsItemsControl.ItemsSource = null;
            ConsoleOutput.Inlines.Clear();
            DonutCanvas.Children.Clear();
            CritCount.Text = "0";
            HighCount.Text = "0";
            MedCount.Text  = "0";
            LowCount.Text  = "0";
            ProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            BarSQLi.BeginAnimation(WidthProperty, null);
            BarXSS.BeginAnimation(WidthProperty, null);
            BarHeaders.BeginAnimation(WidthProperty, null);
            BarVulnSpace.BeginAnimation(WidthProperty, null);
            
            ProgressScale.ScaleX = 0;
            BarSQLi.Width    = 0;
            BarXSS.Width     = 0;
            BarHeaders.Width = 0;
            BarVulnSpace.Width = 0;

            HexSQLi.BeginAnimation(OpacityProperty, null); HexTextSQLi.BeginAnimation(OpacityProperty, null);
            HexXSS.BeginAnimation(OpacityProperty, null); HexTextXSS.BeginAnimation(OpacityProperty, null);
            HexDir.BeginAnimation(OpacityProperty, null); HexTextDir.BeginAnimation(OpacityProperty, null);
            HexCore.BeginAnimation(OpacityProperty, null); HexTextCore.BeginAnimation(OpacityProperty, null);
            HexFile.BeginAnimation(OpacityProperty, null); HexTextFile.BeginAnimation(OpacityProperty, null);
            HexOast.BeginAnimation(OpacityProperty, null); HexTextOast.BeginAnimation(OpacityProperty, null);
            HexTLS.BeginAnimation(OpacityProperty, null); HexTextTLS.BeginAnimation(OpacityProperty, null);
            
            HexSQLi.Opacity = 0; HexTextSQLi.Opacity = 0;
            HexXSS.Opacity = 0; HexTextXSS.Opacity = 0;
            HexDir.Opacity = 0; HexTextDir.Opacity = 0;
            HexCore.Opacity = 0; HexTextCore.Opacity = 0;
            HexFile.Opacity = 0; HexTextFile.Opacity = 0;
            HexOast.Opacity = 0; HexTextOast.Opacity = 0;
            HexTLS.Opacity = 0; HexTextTLS.Opacity = 0;

            ShowScanningPlaceholder();

            string url = UrlTextBox.Text.Trim();
            if (!url.StartsWith("http://") && !url.StartsWith("https://"))
                url = "https://" + url;
            AddRecentTarget(url);

            var target = new ScanTarget { BaseUrl = url };
            var config = new ScanConfiguration
            {
                DeepScan              = DeepScanCb.IsChecked   == true,
                Comprehensive         = CompScanCb.IsChecked   == true,
                AnonymousMode         = AnonScanCb.IsChecked   == true,
                HeadlessCrawling      = HeadlessCb.IsChecked   == true || DomXssCb.IsChecked == true,
                CveMapping            = CveMappingCb.IsChecked == true,
                Profile               = GetSelectedProfile(),
                DirectoryFuzz         = true,
                OastEnabled           = true,
                MaxConcurrentRequests = GlobalConfig.MaxConcurrentRequests,
                RequestDelayMs        = GlobalConfig.RequestDelayMs,
                CustomWordlistPath    = GlobalConfig.CustomWordlistPath ?? string.Empty
            };

            _orchestrator?.Dispose();
            _orchestrator = new ScanOrchestrator();

            _orchestrator.OnProgress += progress =>
                Dispatcher.BeginInvoke(() =>
                {
                    if (!_isScanning) return; // Ignore stale queued progress updates after scan ends
                    UpdateProgress(progress.PercentComplete);
                    ProgressLabel.Text = progress.PercentComplete < 100
                        ? $"SCAN IN PROGRESS: {progress.PercentComplete}% — {progress.StatusMessage}"
                        : "SCAN COMPLETE: 100%";

                    if (progress.EstimatedRemaining.HasValue)
                    {
                        var r = progress.EstimatedRemaining.Value;
                        EstTimeText.Text = r.TotalMinutes >= 1
                            ? $"EST. {(int)r.TotalMinutes}m {r.Seconds:D2}s remaining"
                            : $"EST. {(int)r.TotalSeconds}s remaining";
                    }
                    else
                    {
                        EstTimeText.Text = "";
                    }

                    if (_orchestrator != null)
                    {
                        TxtRequestCount.Text = $"Requests: {_orchestrator.TotalRequestsSent:N0}";
                    }
                });

            _orchestrator.OnConsoleLog += (prefix, message, color) =>
                Dispatcher.BeginInvoke(() => AddConsoleLine(prefix, message, color));

            List<VulnerabilityReport>? findings = null;
            Exception? scanError = null;
            try
            {
                findings = await _orchestrator.ExecuteScanAsync(target, config);
            }
            catch (OperationCanceledException)
            {
                AddConsoleLine("WARNING:", " Scan was stopped.", "MediumBrush");
                findings = _orchestrator.Findings.Where(f => f.Status == FindingStatus.Open).ToList();
            }
            catch (Exception ex)
            {
                scanError = ex;
                AddConsoleLine("ERROR:", $" {ex.GetType().Name}: {ex.Message}", "CriticalBrush");
                if (ex.InnerException != null)
                    AddConsoleLine("ERROR:", $" Inner: {ex.InnerException.Message}", "CriticalBrush");
                findings = _orchestrator.Findings.Where(f => f.Status == FindingStatus.Open).ToList();
            }
            finally
            {
                _isScanning = false;
                StopRequestCountTimer();

                StartBtn.Visibility = Visibility.Visible;
                StopBtn.Visibility  = Visibility.Collapsed;
                ProgressLabel.Text  = scanError != null ? "SCAN ERROR - check console"
                    : (findings != null ? "SCAN COMPLETE" : "SCAN STOPPED");
                EstTimeText.Text = "";
            }

            OnScanComplete(findings ?? new List<VulnerabilityReport>());

            if (scanError != null)
                CustomMessageBox.Show(
                    $"The scan encountered an error:\n\n{scanError.GetType().Name}: {scanError.Message}\n\nPartial results (if any) are shown.",
                    "Scan Error", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void StopBtn_Click(object sender, RoutedEventArgs e)
        {
            _orchestrator?.CancelScan();
            StopRequestCountTimer();
            StopBtn.IsEnabled = false;
            ProgressLabel.Text = "STOPPING SCAN...";
        }

        private void ShowScanningPlaceholder()
        {
            ResultsItemsControl.ItemsSource = null;
            var placeholder = new TextBlock
            {
                Text = "Scanning in progress... Results will appear here as vulnerabilities are discovered.",
                Foreground = (Brush)Application.Current.FindResource("TextMuted"),
                FontSize = 13, TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 30, 0, 0)
            };
            // Ideally inject placeholder elsewhere.
        }

        private ScanProfile GetSelectedProfile() => ScanProfileCombo.SelectedIndex switch
        {
            0 => ScanProfile.OwaspTop10,
            1 => ScanProfile.FullScan,
            2 => ScanProfile.QuickRecon,
            3 => ScanProfile.HeaderAnalysis,
            _ => ScanProfile.OwaspTop10
        };

        private void UpdateProgress(int value)
        {
            double targetScale = value / 100.0;
            var anim = new DoubleAnimation(targetScale, TimeSpan.FromMilliseconds(400))
            {
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            };
            ProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        }

        private void OnScanComplete(List<VulnerabilityReport> findings)
        {
            _allFindings = findings;
            int crit = findings.Count(f => f.Severity == SeverityLevel.Critical && f.Status == FindingStatus.Open);
            int high = findings.Count(f => f.Severity == SeverityLevel.High     && f.Status == FindingStatus.Open);
            int med  = findings.Count(f => f.Severity == SeverityLevel.Medium   && f.Status == FindingStatus.Open);
            int low  = findings.Count(f => f.Severity == SeverityLevel.Low      && f.Status == FindingStatus.Open);

            CritCount.Text = crit.ToString();
            HighCount.Text = high.ToString();
            MedCount.Text  = med.ToString();
            LowCount.Text  = low.ToString();

            PopulateResultsTable(findings);
            DrawDonutChart(crit, high, med, low);
            AnimateBarChart(findings);
        }

        // ═══════════ RESULTS TABLE ═══════════
        private void PopulateResultsTable(List<VulnerabilityReport> findings)
        {
            var openFindings = findings.Where(f => f.Status == FindingStatus.Open)
                .Where(f => _currentFilter == "All" || f.Severity.ToString() == _currentFilter)
                .ToList();

            if (openFindings.Count == 0)
            {
                ResultsItemsControl.ItemsSource = null;
                return;
            }

            var viewModels = openFindings.Select(f => new VulnViewModel(f)).ToList();
            ResultsItemsControl.ItemsSource = viewModels;

            // Animate the entire results table safely
            try
            {
                var transform = new TranslateTransform { Y = 30 };
                ResultsItemsControl.RenderTransform = transform;
                ResultsItemsControl.Opacity = 0;

                var fadeIn = new DoubleAnimation(1, TimeSpan.FromMilliseconds(500))
                {
                    EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
                };
                var slideUp = new DoubleAnimation(0, TimeSpan.FromMilliseconds(500))
                {
                    EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
                };

                ResultsItemsControl.BeginAnimation(OpacityProperty, fadeIn);
                transform.BeginAnimation(TranslateTransform.YProperty, slideUp);
            }
            catch { }
        }

        private void ResultRow_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is Border border && border.DataContext is VulnViewModel vm)
            {
                ShowFindingDetail(vm.Report);
            }
        }


        private void ShowFindingDetail(VulnerabilityReport finding)
        {
            var detail = new StringBuilder();
            detail.AppendLine($"=== {finding.Title} ===");
            detail.AppendLine($"Severity : {finding.Severity}  |  CVSS: {finding.CvssScore:F1}  |  {finding.CweId}");
            detail.AppendLine($"Path     : {finding.AffectedPath}");
            detail.AppendLine($"Method   : {finding.HttpMethod}");
            if (!string.IsNullOrEmpty(finding.VulnerableParameter))
                detail.AppendLine($"Parameter: {finding.VulnerableParameter}");
            if (!string.IsNullOrEmpty(finding.Evidence))
                detail.AppendLine($"Evidence : {finding.Evidence}");
            if (!string.IsNullOrEmpty(finding.Description))
                detail.AppendLine($"\nDescription:\n{finding.Description}");
            if (!string.IsNullOrEmpty(finding.Remediation))
                detail.AppendLine($"\nRemediation:\n{finding.Remediation}");

            CustomMessageBox.Show(detail.ToString(), $"Finding: {finding.Title}",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ═══════════ CHARTS ═══════════
        private void DrawDonutChart(int crit, int high, int med, int low)
        {
            DonutCanvas.Children.Clear();
            int total = crit + high + med + low;
            if (total == 0)
            {
                var noData = new TextBlock { Text = "No data", Foreground = (Brush)Application.Current.FindResource("TextMuted"), FontSize = 10 };
                Canvas.SetLeft(noData, 45); Canvas.SetTop(noData, 60);
                DonutCanvas.Children.Add(noData);
                return;
            }

            double cx = 70, cy = 70, outerR = 60, innerR = 35;
            double startAngle = -Math.PI / 2;

            var segments = new[]
            {
                (crit, "CriticalBrush"), (high, "HighBrush"), (med, "MediumBrush"), (low, "LowBrush")
            };

            foreach (var (count, color) in segments)
            {
                if (count == 0) continue;
                double sweep = 2 * Math.PI * count / total;
                double endAngle = startAngle + sweep;

                var path = new System.Windows.Shapes.Path();
                var geo = new PathGeometry();
                var fig = new PathFigure { IsClosed = true };

                fig.StartPoint = new System.Windows.Point(cx + outerR * Math.Cos(startAngle), cy + outerR * Math.Sin(startAngle));
                bool isLarge = sweep > Math.PI;
                fig.Segments.Add(new ArcSegment(
                    new System.Windows.Point(cx + outerR * Math.Cos(endAngle), cy + outerR * Math.Sin(endAngle)),
                    new System.Windows.Size(outerR, outerR), 0, isLarge, SweepDirection.Clockwise, true));
                fig.Segments.Add(new LineSegment(
                    new System.Windows.Point(cx + innerR * Math.Cos(endAngle), cy + innerR * Math.Sin(endAngle)), true));
                fig.Segments.Add(new ArcSegment(
                    new System.Windows.Point(cx + innerR * Math.Cos(startAngle), cy + innerR * Math.Sin(startAngle)),
                    new System.Windows.Size(innerR, innerR), 0, isLarge, SweepDirection.Counterclockwise, true));

                geo.Figures.Add(fig);
                path.Data = geo;
                path.Fill = (Brush)Application.Current.FindResource(color);
                DonutCanvas.Children.Add(path);
                startAngle = endAngle;
            }

            var center = new TextBlock
            {
                Text = total.ToString(), Foreground = (Brush)Application.Current.FindResource("TextPrimary"),
                FontSize = 20, FontWeight = FontWeights.Bold
            };
            Canvas.SetLeft(center, cx - 14); Canvas.SetTop(center, cy - 14);
            DonutCanvas.Children.Add(center);

            var label = new TextBlock { Text = "total", Foreground = (Brush)Application.Current.FindResource("TextMuted"), FontSize = 9 };
            Canvas.SetLeft(label, cx - 10); Canvas.SetTop(label, cy + 10);
            DonutCanvas.Children.Add(label);
        }

        private void AnimateBarChart(List<VulnerabilityReport> findings)
        {
            int sqli    = findings.Count(f => f.Category == VulnCategory.SqlInjection      && f.Status == FindingStatus.Open);
            int xss     = findings.Count(f => f.Category == VulnCategory.CrossSiteScripting && f.Status == FindingStatus.Open);
            int headers = findings.Count(f => f.Category == VulnCategory.WeakHeaders        && f.Status == FindingStatus.Open);
            int other   = findings.Count(f => f.Status == FindingStatus.Open) - sqli - xss - headers;

            int max = Math.Max(1, new[] { sqli, xss, headers, Math.Max(0, other) }.Max());
            double barMaxWidth = 100;

            void AnimBar(Border bar, int count)
            {
                double target = count > 0 ? Math.Max(4, barMaxWidth * count / max) : 0;
                var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(800))
                {
                    EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
                };
                bar.BeginAnimation(WidthProperty, anim);
            }

            AnimBar(BarSQLi,    sqli);
            AnimBar(BarXSS,     xss);
            AnimBar(BarHeaders, headers);
            AnimBar(BarVulnSpace, Math.Max(0, other));

            UpdateHexagonGrid(findings);
        }

        private void UpdateHexagonGrid(List<VulnerabilityReport> findings)
        {
            void LightUpHex(System.Windows.Shapes.Path hex, TextBlock text, bool shouldLight)
            {
                if (shouldLight && hex.Opacity < 1.0)
                {
                    var anim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(600));
                    hex.BeginAnimation(OpacityProperty, anim);
                    text.BeginAnimation(OpacityProperty, anim);
                }
                else if (!shouldLight && hex.Opacity > 0.0)
                {
                    var anim = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(300));
                    hex.BeginAnimation(OpacityProperty, anim);
                    text.BeginAnimation(OpacityProperty, anim);
                }
            }

            bool hasSqli = findings.Any(f => (f.Category == VulnCategory.SqlInjection || f.Category == VulnCategory.NoSqlInjection) && f.Status == FindingStatus.Open);
            bool hasXss = findings.Any(f => f.Category == VulnCategory.CrossSiteScripting && f.Status == FindingStatus.Open);
            bool hasDir = findings.Any(f => (f.Category == VulnCategory.BrokenAccessControl || f.Category == VulnCategory.InsecureDirectObject) && f.Status == FindingStatus.Open);
            bool hasFile = findings.Any(f => (f.Category == VulnCategory.InformationDisclosure || f.Category == VulnCategory.SensitiveDataExposure || f.Category == VulnCategory.LocalFileInclusion) && f.Status == FindingStatus.Open);
            bool hasOast = findings.Any(f => f.Category == VulnCategory.ServerSideRequestForgery && f.Status == FindingStatus.Open);
            bool hasTls = findings.Any(f => (f.Category == VulnCategory.CryptographicFailure || f.Category == VulnCategory.WeakHeaders || f.Category == VulnCategory.SecurityMisconfiguration) && f.Status == FindingStatus.Open);
            bool hasCore = findings.Any(f => f.Severity >= SeverityLevel.Medium && f.Status == FindingStatus.Open);

            LightUpHex(HexSQLi, HexTextSQLi, hasSqli);
            LightUpHex(HexXSS, HexTextXSS, hasXss);
            LightUpHex(HexDir, HexTextDir, hasDir);
            LightUpHex(HexFile, HexTextFile, hasFile);
            LightUpHex(HexOast, HexTextOast, hasOast);
            LightUpHex(HexTLS, HexTextTLS, hasTls);
            LightUpHex(HexCore, HexTextCore, hasCore);
        }

        // ═══════════ FILTER ═══════════
        private void Filter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn) return;
            _currentFilter = btn.Tag?.ToString() ?? "All";
            PopulateResultsTable(_allFindings);
        }

        // ═══════════ EXPORT PDF ═══════════
        private void ExportReport_Click(object sender, RoutedEventArgs e)
        {
            var findingsToExport = _orchestrator != null && _orchestrator.Findings.Count > 0
                ? _orchestrator.Findings
                : _allFindings;

            if (findingsToExport == null || findingsToExport.Count == 0)
            {
                CustomMessageBox.Show("No scan results to export. Run a scan first.", "Export Report",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                string? chosenFolder = ShowFolderPickerDialog();
                if (chosenFolder == null) return;

                string safeDomain = "";
                try
                {
                    var uri = new Uri(_orchestrator?.LastTarget?.BaseUrl ?? UrlTextBox.Text);
                    safeDomain = "_" + uri.Host.Replace(".", "_").Replace(":", "_");
                }
                catch { }

                string fileName = $"HackingCube_Report{safeDomain}_{DateTime.Now:yyyyMMdd_HHmmss}.pdf";
                string fullPath = System.IO.Path.Combine(chosenFolder, fileName);

                PdfReportExporter.GeneratePdfReport(
                    outputPath:       fullPath,
                    target:           _orchestrator?.LastTarget ?? new ScanTarget { BaseUrl = UrlTextBox.Text },
                    config:           _orchestrator?.LastConfig,
                    findings:         findingsToExport,
                    techStack:        _orchestrator?.DetectedTech,
                    sslReport:        _orchestrator?.SslAnalysis,
                    headerReport:     _orchestrator?.HeaderAnalysis,
                    oastInteractions: _orchestrator?.OastInteractions,
                    discoveredUrls:   _orchestrator?.DiscoveredUrls,
                    scanDuration:     _orchestrator?.LastScanDuration ?? TimeSpan.Zero,
                    requestCount:     _orchestrator?.TotalRequestsSent ?? 0
                );

                var result = CustomMessageBox.ShowWithResult(
                    $"PDF Report saved!\n\nFile:\n{fullPath}\n\nOpen PDF now?",
                    "Export Complete", MessageBoxButton.YesNo, MessageBoxImage.Information);

                if (result == MessageBoxResult.Yes)
                {
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(fullPath) { UseShellExecute = true }); }
                    catch { CustomMessageBox.Show("Could not open PDF automatically. Location:\n" + fullPath, "Open PDF", MessageBoxButton.OK, MessageBoxImage.Information); }
                }
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show($"Failed to export PDF:\n\n{ex.Message}", "Export Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ═══════════ FOLDER PICKER ═══════════
        private string? ShowFolderPickerDialog()
        {
            string? selectedPath = null;
            var win = new Window
            {
                Title = "Choose Export Folder", Width = 420, Height = 340,
                Background = (Brush)Application.Current.FindResource("BgLevel1"),
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = this,
                ResizeMode = ResizeMode.NoResize
            };

            var outerStack = new StackPanel { Margin = new Thickness(20) };
            outerStack.Children.Add(new TextBlock
            {
                Text = "Choose where to save the PDF report:",
                Foreground = (Brush)Application.Current.FindResource("TextSecondary"),
                FontSize = 13, Margin = new Thickness(0, 0, 0, 16)
            });

            var folders = new[]
            {
                ("Desktop",   Environment.GetFolderPath(Environment.SpecialFolder.Desktop)),
                ("Downloads", System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")),
                ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
                ("D:\\",      "D:\\"),
                ("C:\\",      "C:\\"),
            };

            foreach (var (label, path) in folders)
            {
                if (!System.IO.Directory.Exists(path)) continue;
                var btn = new Button
                {
                    Content = label, Height = 32, Margin = new Thickness(0, 0, 0, 6),
                    Background = (Brush)Application.Current.FindResource("ControlBg"),
                    Foreground = (Brush)Application.Current.FindResource("TextSecondary"),
                    BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand,
                    Tag = path
                };
                btn.Click += (_, _) => { selectedPath = path; win.DialogResult = true; };
                outerStack.Children.Add(btn);
            }

            var browseBtn = new Button
            {
                Content = "Browse...", Height = 32, Margin = new Thickness(0, 8, 0, 0),
                Background = (Brush)Application.Current.FindResource("Accent"),
                Foreground = Brushes.White, BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            browseBtn.Click += (_, _) =>
            {
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "Choose Save Location",
                    FileName = "(Select Folder Here)",
                    Filter = "PDF Report|*.pdf",
                    DefaultExt = ".pdf",
                    CheckPathExists = true,
                };
                if (dlg.ShowDialog(win) == true)
                {
                    selectedPath = System.IO.Path.GetDirectoryName(dlg.FileName);
                    win.DialogResult = true;
                }
            };
            outerStack.Children.Add(browseBtn);

            var cancelBtn = new Button
            {
                Content = "Cancel", Height = 36, Margin = new Thickness(0, 8, 0, 0),
                Background = (Brush)Application.Current.FindResource("ControlBg"),
                Foreground = (Brush)Application.Current.FindResource("TextSecondary"),
                BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand
            };
            cancelBtn.Click += (_, _) => { win.DialogResult = false; };
            outerStack.Children.Add(cancelBtn);

            win.Content = outerStack;
            return win.ShowDialog() == true ? selectedPath : null;
        }

        // ═══════════ RECENT TARGETS ═══════════
        private void AddRecentTarget(string url)
        {
            if (_recentTargets.Contains(url)) return;
            _recentTargets.Insert(0, url);
            if (_recentTargets.Count > 5) _recentTargets.RemoveAt(5);
            QuickTargetsPanel.Children.Clear();
            foreach (var t in _recentTargets)
            {
                var btn = new Button
                {
                    Content = t.Length > 40 ? t[..40] + "..." : t,
                    Foreground = (Brush)Application.Current.FindResource("AccentText"),
                    Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                    FontSize = 11, HorizontalContentAlignment = HorizontalAlignment.Left,
                    Cursor = System.Windows.Input.Cursors.Hand, Margin = new Thickness(0, 2, 0, 2), Tag = t
                };
                btn.Click += (_, _) => UrlTextBox.Text = t;
                QuickTargetsPanel.Children.Add(btn);
            }
        }

        // ═══════════ CONSOLE ═══════════
        private void AddConsoleLine(string prefix, string message, string colorKey)
        {
            try
            {
                // Support both resource key names (e.g. "AccentText") and raw hex colors (e.g. "#00ccff")
                Brush prefixBrush;
                if (colorKey.StartsWith("#"))
                {
                    try
                    {
                        var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(colorKey);
                        prefixBrush = new SolidColorBrush(color);
                    }
                    catch
                    {
                        prefixBrush = (Brush)Application.Current.FindResource("AccentText");
                    }
                }
                else
                {
                    prefixBrush = Application.Current.FindResource(colorKey) as Brush
                                  ?? (Brush)Application.Current.FindResource("AccentText");
                }

                var prefixRun = new Run(prefix + " ")
                {
                    Foreground = prefixBrush,
                    FontWeight = FontWeights.Bold
                };
                var msgRun = new Run(message + "\n")
                {
                    Foreground = (Brush)Application.Current.FindResource("TextMuted")
                };
                ConsoleOutput.Inlines.Add(prefixRun);
                ConsoleOutput.Inlines.Add(msgRun);

                // Keep last ~500 lines
                while (ConsoleOutput.Inlines.Count > 1000)
                    ConsoleOutput.Inlines.Remove(ConsoleOutput.Inlines.FirstInline);

                ConsoleScroll.ScrollToEnd();
            }
            catch { }
        }
    }

    public class VulnViewModel
    {
        public VulnerabilityReport Report { get; }
        
        public VulnViewModel(VulnerabilityReport report)
        {
            Report = report;
        }

        public string Title => Report.Title;
        public string AffectedPath => Report.AffectedPath;
        public string Description => Report.Description;
        public string Severity => Report.Severity.ToString().ToUpper();
        public double CvssScore => Report.CvssScore;

        public System.Windows.Media.Brush SeverityColor
        {
            get
            {
                string colorKey = Report.Severity switch
                {
                    SeverityLevel.Critical => "CriticalBrush",
                    SeverityLevel.High => "HighBrush",
                    SeverityLevel.Medium => "MediumBrush",
                    SeverityLevel.Low => "LowBrush",
                    _ => "InfoBrush"
                };
                return (System.Windows.Media.Brush)System.Windows.Application.Current.FindResource(colorKey);
            }
        }
    }
}