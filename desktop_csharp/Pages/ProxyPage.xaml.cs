using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using desktop_csharp.Services;

namespace desktop_csharp.Pages
{
    // ─── View model for one proxied request row ───────────────────────────────
    public class ProxiedRequestVm : INotifyPropertyChanged
    {
        private int _statusCode;
        private long _responseTimeMs;
        private long _responseBytes;
        private string _responseHeaders = string.Empty;
        private string _responseBody = string.Empty;
        private string _responseStatus = string.Empty;

        public event PropertyChangedEventHandler? PropertyChanged;

        public string RequestId      { get; set; } = string.Empty;
        public string Method         { get; set; } = string.Empty;
        public string Host           { get; set; } = string.Empty;
        public string Url            { get; set; } = string.Empty;
        public string RequestPath    { get; set; } = string.Empty;
        public string RequestHeaders { get; set; } = string.Empty;
        public string RequestBody    { get; set; } = string.Empty;
        public bool   IsHttps        { get; set; }

        public string ResponseHeaders
        {
            get => _responseHeaders;
            set { _responseHeaders = value; OnChanged(nameof(ResponseHeaders)); OnChanged(nameof(RawResponse)); }
        }
        public string ResponseBody
        {
            get => _responseBody;
            set { _responseBody = value; OnChanged(nameof(ResponseBody)); OnChanged(nameof(RawResponse)); }
        }
        public string ResponseStatus
        {
            get => _responseStatus;
            set { _responseStatus = value; OnChanged(nameof(ResponseStatus)); OnChanged(nameof(RawResponse)); }
        }
        public int StatusCode
        {
            get => _statusCode;
            set { _statusCode = value; OnChanged(nameof(StatusCode)); OnChanged(nameof(StatusColor)); }
        }
        public long ResponseTimeMs
        {
            get => _responseTimeMs;
            set { _responseTimeMs = value; OnChanged(nameof(ResponseTimeMs)); }
        }
        public long ResponseBytes
        {
            get => _responseBytes;
            set { _responseBytes = value; OnChanged(nameof(ResponseBytes)); }
        }

        // Raw text for the editor panels
        public string RawRequest =>
            $"{Method} {(string.IsNullOrEmpty(RequestPath) ? Url : RequestPath)} HTTP/1.1\r\n{RequestHeaders}\r\n{RequestBody}";
        public string RawResponse =>
            $"{ResponseStatus}\r\n{ResponseHeaders}\r\n{ResponseBody}";

        // DataGrid color for status code
        public Brush StatusColor =>
            StatusCode >= 500 ? new SolidColorBrush(Color.FromRgb(255, 51, 102))   // red
          : StatusCode >= 400 ? new SolidColorBrush(Color.FromRgb(255, 165, 0))    // orange
          : StatusCode >= 300 ? new SolidColorBrush(Color.FromRgb(100, 149, 237))  // blue
          : StatusCode >= 200 ? new SolidColorBrush(Color.FromRgb(46, 204, 113))   // green
          :                     new SolidColorBrush(Color.FromRgb(136, 153, 170)); // grey (pending)

        private void OnChanged(string name)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    // ─── Page code-behind ─────────────────────────────────────────────────────
    public partial class ProxyPage : Page
    {
        private ProxyEngine?                          _proxy;
        private readonly ObservableCollection<ProxiedRequestVm> _history = new();
        private ProxyRequestEventArgs?                _pendingIntercept;  // blocked, waiting for Forward/Drop
        private ProxiedRequestVm?                     _selectedVm;
        private bool                                  _showingResponse;

        public ProxyPage()
        {
            InitializeComponent();
            HistoryGrid.ItemsSource = _history;
        }

        // ══ Proxy start/stop ══════════════════════════════════════════════════

        private void ToggleProxyBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_proxy == null || !_proxy.IsRunning)
            {
                try
                {
                    _proxy = new ProxyEngine(8081);
                    _proxy.OnRequestIntercepted += Proxy_OnRequestIntercepted;
                    _proxy.OnResponseReceived   += Proxy_OnResponseReceived;
                    _proxy.Start();

                    ToggleProxyBtn.Content    = "⏹  STOP PROXY";
                    ToggleProxyBtn.Background = new SolidColorBrush(Color.FromRgb(180, 30, 50));
                    StatusText.Text           = "● Listening on 127.0.0.1:8081";
                    StatusText.Foreground     = new SolidColorBrush(Color.FromRgb(46, 204, 113));
                }
                catch (Exception ex)
                {
                    CustomMessageBox.Show($"Failed to start proxy: {ex.Message}",
                        "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            else
            {
                StopProxy();
            }
        }

        public void ShutdownProxy() => StopProxy();

        private void StopProxy()
        {
            if (_proxy == null) return;
            _proxy.OnRequestIntercepted -= Proxy_OnRequestIntercepted;
            _proxy.OnResponseReceived   -= Proxy_OnResponseReceived;
            _proxy.Stop();
            _proxy.Dispose();
            _proxy = null;

            ToggleProxyBtn.Content = "▶  START PROXY";
            ToggleProxyBtn.SetResourceReference(Control.BackgroundProperty, "Accent");
            StatusText.Text        = "Proxy stopped";
            StatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");

            // Release any pending intercept so the client doesn't hang
            _pendingIntercept?.DropAction?.Invoke();
            _pendingIntercept = null;
            SetInterceptButtonsEnabled(false);
        }

        // ══ Intercept checkbox ════════════════════════════════════════════════

        private void InterceptBorder_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            InterceptCheckBox.IsChecked = !InterceptCheckBox.IsChecked;
        }

        private void InterceptCheckBox_Checked(object sender, RoutedEventArgs e)
        {
            if (InterceptBorder == null) return;
            InterceptCheckBox.Content = "🛑  INTERCEPT ON";
            InterceptCheckBox.SetResourceReference(Control.ForegroundProperty, "SuccessBrush");
            InterceptBorder.SetResourceReference(Border.BackgroundProperty, "BgLevel2");
            InterceptBorder.SetResourceReference(Border.BorderBrushProperty, "SuccessBrush");
        }

        private void InterceptCheckBox_Unchecked(object sender, RoutedEventArgs e)
        {
            if (InterceptBorder == null) return;
            InterceptCheckBox.Content = "⏩  INTERCEPT OFF";
            InterceptCheckBox.SetResourceReference(Control.ForegroundProperty, "CriticalBrush");
            InterceptBorder.SetResourceReference(Border.BackgroundProperty, "BgLevel2");
            InterceptBorder.SetResourceReference(Border.BorderBrushProperty, "CriticalBrush");

            // If we have a pending intercept, forward it immediately now that intercept is off
            if (_pendingIntercept != null)
            {
                var args = _pendingIntercept;
                _pendingIntercept = null;
                SetInterceptButtonsEnabled(false);
                args.ForwardAction?.Invoke(BuildRawRequest(args));
            }
        }

        // ══ Proxy events (called on background thread) ════════════════════════

        private void Proxy_OnRequestIntercepted(object? sender, ProxyRequestEventArgs e)
        {
            Dispatcher.BeginInvoke(() =>
            {
                bool intercept = InterceptCheckBox.IsChecked == true;

                // Add to history immediately
                var vm = new ProxiedRequestVm
                {
                    RequestId      = e.RequestId,
                    Method         = e.Method,
                    Host           = e.Host,
                    Url            = e.Url,
                    RequestPath    = e.RequestPath,
                    RequestHeaders = e.RequestHeaders,
                    RequestBody    = e.RequestBody,
                    IsHttps        = e.IsHttps,
                    StatusCode     = 0,          // pending
                    ResponseStatus = "pending"
                };
                _history.Insert(0, vm);

                // Scroll to top
                if (HistoryGrid.Items.Count > 0)
                    HistoryGrid.ScrollIntoView(HistoryGrid.Items[0]);

                if (!intercept || _pendingIntercept != null)
                {
                    // Auto-forward: intercept is off, or already paused on another request
                    e.ForwardAction?.Invoke(BuildRawRequest(e));
                    return;
                }

                // Pause — show in editor and wait for user action
                _pendingIntercept = e;
                _selectedVm       = vm;

                HistoryGrid.SelectedItem = vm;
                ShowRequest(vm);
                SetInterceptButtonsEnabled(true);
                StatusText.Text = $"⏸ INTERCEPTED: {e.Method}  {e.Host}";
            });
        }

        private void Proxy_OnResponseReceived(object? sender, ProxyRequestEventArgs e)
        {
            Dispatcher.BeginInvoke(() =>
            {
                // Find the matching VM and update its response fields in-place (preserves selection)
                foreach (ProxiedRequestVm vm in _history)
                {
                    if (vm.RequestId == e.RequestId)
                    {
                        vm.ResponseStatus  = e.ResponseStatus;
                        vm.ResponseHeaders = e.ResponseHeaders;
                        vm.ResponseBody    = e.ResponseBody;
                        vm.StatusCode      = e.StatusCode;
                        vm.ResponseTimeMs  = e.ResponseTimeMs;
                        vm.ResponseBytes   = e.ResponseBytes;

                        // If this row is currently selected, update inspector
                        if (HistoryGrid.SelectedItem == vm || _selectedVm == vm)
                            ShowResponse(vm);

                        break;
                    }
                }
            });
        }

        // ══ Forward / Drop ════════════════════════════════════════════════════

        private void ForwardBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_pendingIntercept == null) return;
            var args = _pendingIntercept;
            _pendingIntercept = null;
            SetInterceptButtonsEnabled(false);
            StatusText.Text = "● Listening on 127.0.0.1:8081";
            // Forward with whatever the user may have edited in RequestEditor
            args.ForwardAction?.Invoke(RequestEditor.Text);
        }

        private void DropBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_pendingIntercept == null) return;
            var args = _pendingIntercept;
            _pendingIntercept = null;
            SetInterceptButtonsEnabled(false);
            StatusText.Text = "● Listening on 127.0.0.1:8081";
            args.DropAction?.Invoke();
        }

        // ══ History selection ════════════════════════════════════════════════

        private void HistoryGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (HistoryGrid.SelectedItem is ProxiedRequestVm vm)
            {
                _selectedVm = vm;
                if (_showingResponse)
                    ShowResponse(vm);
                else
                    ShowRequest(vm);
            }
        }

        // ══ Inspector tabs ════════════════════════════════════════════════════

        private void InspectorTab_Checked(object sender, RoutedEventArgs e)
        {
            if (RequestScroll == null) return;
            _showingResponse = TabResponse?.IsChecked == true;

            RequestScroll.Visibility  = _showingResponse ? Visibility.Collapsed : Visibility.Visible;
            ResponseScroll.Visibility = _showingResponse ? Visibility.Visible   : Visibility.Collapsed;

            if (_selectedVm != null)
            {
                if (_showingResponse) ShowResponse(_selectedVm);
                else                  ShowRequest(_selectedVm);
            }
        }

        private void ShowRequest(ProxiedRequestVm vm)
        {
            RequestEditor.Text = vm.RawRequest;
            InspectorStatus.Text = $"{vm.Method}  {vm.Url}";
        }

        private void ShowResponse(ProxiedRequestVm vm)
        {
            if (vm.StatusCode == 0)
                ResponseViewer.Text = "Waiting for response...";
            else
                ResponseViewer.Text = vm.RawResponse;

            InspectorStatus.Text = $"{vm.StatusCode}  {vm.ResponseStatus}  —  {vm.ResponseTimeMs} ms  —  {vm.ResponseBytes:N0} bytes";
        }

        // ══ Clear ═════════════════════════════════════════════════════════════

        private void ClearHistoryBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_pendingIntercept != null)
            {
                var args = _pendingIntercept;
                _pendingIntercept = null;
                SetInterceptButtonsEnabled(false);
                args.ForwardAction?.Invoke(BuildRawRequest(args));
            }
            _history.Clear();
            _selectedVm = null;
            RequestEditor.Text   = "History cleared.";
            ResponseViewer.Text  = "History cleared.";
            InspectorStatus.Text = "No request selected";
        }

        // ══ Copy raw ══════════════════════════════════════════════════════════

        private void CopyRawBtn_Click(object sender, RoutedEventArgs e)
        {
            string text = _showingResponse ? ResponseViewer.Text : RequestEditor.Text;
            SafeSetClipboard(text);
        }

        // ══ CA cert install ═══════════════════════════════════════════════════

        private void BtnInstallCa_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                SslCertificateService.Initialize();

                if (System.IO.File.Exists(SslCertificateService.CaCrtPath))
                {
                    // Try to auto-install into Windows Trusted Root store
                    try
                    {
                        var store = new System.Security.Cryptography.X509Certificates.X509Store(
                            System.Security.Cryptography.X509Certificates.StoreName.Root,
                            System.Security.Cryptography.X509Certificates.StoreLocation.CurrentUser);
                        store.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadWrite);

                        var caCert = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadCertificateFromFile(
                            SslCertificateService.CaCrtPath);
                        store.Add(caCert);
                        store.Close();

                        CustomMessageBox.Show(
                            "✅ CA Certificate installed to Current User → Trusted Root Certification Authorities.\n\n" +
                            "Please RESTART your browser for HTTPS inspection to work.\n\n" +
                            "Certificate location:\n" + SslCertificateService.CaCrtPath,
                            "CA Certificate Installed", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch
                    {
                        // Auto-install failed — open the cert file for manual install
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                            SslCertificateService.CaCrtPath) { UseShellExecute = true });

                        CustomMessageBox.Show(
                            "⚠️ Auto-install failed (admin rights may be needed).\n\n" +
                            "The certificate file has been opened — please install it manually:\n" +
                            "→ Install Certificate → Current User → Place in 'Trusted Root Certification Authorities'\n\n" +
                            "Then restart your browser.",
                            "Manual Install Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
                else
                {
                    CustomMessageBox.Show("Could not generate CA certificate.",
                        "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show($"CA cert error: {ex.Message}",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ══ Helpers ═══════════════════════════════════════════════════════════

        private void SetInterceptButtonsEnabled(bool enabled)
        {
            ForwardBtn.IsEnabled = enabled;
            DropBtn.IsEnabled    = enabled;
        }

        private static string BuildRawRequest(ProxyRequestEventArgs e)
            => $"{e.Method} {(string.IsNullOrEmpty(e.RequestPath) ? e.Url : e.RequestPath)} HTTP/1.1\r\n{e.RequestHeaders}\r\n{e.RequestBody}";

        private static void SafeSetClipboard(string text)
        {
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    Clipboard.SetDataObject(text, true);
                    return;
                }
                catch
                {
                    System.Threading.Thread.Sleep(50);
                }
            }
        }
    }
}
