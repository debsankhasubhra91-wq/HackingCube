using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using desktop_csharp.Services;

namespace desktop_csharp.LinuxApp.Views
{
    public class ProxyEntryVm : INotifyPropertyChanged
    {
        public string RequestId { get; set; } = "";
        public string Method { get; set; } = "";
        public string Host { get; set; } = "";
        public string Url { get; set; } = "";
        public string RequestPath { get; set; } = "";
        public string RequestHeaders { get; set; } = "";
        public string RequestBody { get; set; } = "";
        public bool IsHttps { get; set; }

        private int _statusCode;
        public int StatusCode
        {
            get => _statusCode;
            set { _statusCode = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusDisplay)); }
        }

        private string _responseStatus = "pending";
        public string ResponseStatus
        {
            get => _responseStatus;
            set { _responseStatus = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusDisplay)); }
        }

        public string ResponseHeaders { get; set; } = "";
        public string ResponseBody { get; set; } = "";
        public long ResponseTimeMs { get; set; }
        public long ResponseBytes { get; set; }

        public string StatusDisplay => StatusCode == 0 ? "..." : StatusCode.ToString();
        public string RawRequest => $"{Method} {(string.IsNullOrEmpty(RequestPath) ? Url : RequestPath)} HTTP/1.1\r\n{RequestHeaders}\r\n{RequestBody}";
        public string RawResponse => StatusCode == 0
            ? "Waiting for response..."
            : $"HTTP/1.1 {StatusCode} {ResponseStatus}\r\n{ResponseHeaders}\r\n{ResponseBody}";

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? prop = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }

    public partial class ProxyView : UserControl
    {
        private ProxyEngine? _proxy;
        private ProxyRequestEventArgs? _pendingIntercept;
        private ProxyEntryVm? _selectedVm;
        private bool _showingResponse;
        private readonly ObservableCollection<ProxyEntryVm> _history = new();

        public event Action<string, string, string, string>? OnSendToRepeater;
        public event Action<string, string, string, string>? OnSendToIntruder;

        public ProxyView()
        {
            InitializeComponent();
            HistoryList.ItemsSource = _history;
        }

        public void ShutdownProxy() => StopProxy();

        private async void ToggleProxyBtn_Click(object? sender, RoutedEventArgs e)
        {
            if (_proxy == null || !_proxy.IsRunning)
            {
                if (!int.TryParse(PortBox.Text?.Trim(), out int port) || port < 1024 || port > 65535)
                    port = 8081;

                try
                {
                    _proxy = new ProxyEngine(port);
                    _proxy.OnRequestIntercepted += Proxy_OnRequestIntercepted;
                    _proxy.OnResponseReceived += Proxy_OnResponseReceived;
                    _proxy.Start();

                    ToggleProxyBtn.Content = "⏹  STOP PROXY";
                    StatusText.Text = $"● Listening on 127.0.0.1:{port}";
                    StatusText.Foreground = Avalonia.Application.Current?.Resources["SuccessBrush"] as IBrush ?? Brushes.LimeGreen;
                }
                catch (Exception ex)
                {
                    if (TopLevel.GetTopLevel(this) is Window w)
                        await DialogHelper.ShowMessageAsync(w, "Proxy Error", $"Failed to start proxy: {ex.Message}");
                }
            }
            else
            {
                StopProxy();
            }
        }

        private void StopProxy()
        {
            if (_proxy == null) return;
            _proxy.OnRequestIntercepted -= Proxy_OnRequestIntercepted;
            _proxy.OnResponseReceived -= Proxy_OnResponseReceived;
            _proxy.Stop();
            _proxy.Dispose();
            _proxy = null;

            ToggleProxyBtn.Content = "▶  START PROXY";
            StatusText.Text = "Proxy stopped";
            StatusText.Foreground = Avalonia.Application.Current?.Resources["TextMuted"] as IBrush ?? Brushes.Gray;

            _pendingIntercept?.DropAction?.Invoke();
            _pendingIntercept = null;
            ForwardBtn.IsEnabled = false;
            DropBtn.IsEnabled = false;
        }

        private void InterceptCheck_Changed(object? sender, RoutedEventArgs e)
        {
            if (InterceptCheck.IsChecked != true && _pendingIntercept != null)
            {
                var args = _pendingIntercept;
                _pendingIntercept = null;
                ForwardBtn.IsEnabled = false;
                DropBtn.IsEnabled = false;
                args.ForwardAction?.Invoke(BuildRawRequest(args));
            }
        }

        private void Proxy_OnRequestIntercepted(object? sender, ProxyRequestEventArgs e)
        {
            Dispatcher.UIThread.Post(() =>
            {
                bool intercept = InterceptCheck.IsChecked == true;
                var vm = new ProxyEntryVm
                {
                    RequestId = e.RequestId,
                    Method = e.Method,
                    Host = e.Host,
                    Url = e.Url,
                    RequestPath = e.RequestPath,
                    RequestHeaders = e.RequestHeaders,
                    RequestBody = e.RequestBody,
                    IsHttps = e.IsHttps
                };
                _history.Insert(0, vm);

                if (!intercept || _pendingIntercept != null)
                {
                    e.ForwardAction?.Invoke(BuildRawRequest(e));
                    return;
                }

                _pendingIntercept = e;
                _selectedVm = vm;
                HistoryList.SelectedItem = vm;
                ShowSelected();
                ForwardBtn.IsEnabled = true;
                DropBtn.IsEnabled = true;
                StatusText.Text = $"⏸ INTERCEPTED: {e.Method} {e.Host}";
            });
        }

        private void Proxy_OnResponseReceived(object? sender, ProxyRequestEventArgs e)
        {
            Dispatcher.UIThread.Post(() =>
            {
                foreach (var vm in _history)
                {
                    if (vm.RequestId == e.RequestId)
                    {
                        vm.ResponseStatus = e.ResponseStatus;
                        vm.ResponseHeaders = e.ResponseHeaders;
                        vm.ResponseBody = e.ResponseBody;
                        vm.StatusCode = e.StatusCode;
                        vm.ResponseTimeMs = e.ResponseTimeMs;
                        vm.ResponseBytes = e.ResponseBytes;
                        if (_selectedVm == vm) ShowSelected();
                        break;
                    }
                }
            });
        }

        private void ForwardBtn_Click(object? sender, RoutedEventArgs e)
        {
            if (_pendingIntercept == null) return;
            var args = _pendingIntercept;
            _pendingIntercept = null;
            ForwardBtn.IsEnabled = false;
            DropBtn.IsEnabled = false;
            StatusText.Text = $"● Listening on 127.0.0.1:{PortBox.Text?.Trim()}";
            args.ForwardAction?.Invoke(RequestEditor.Text ?? BuildRawRequest(args));
        }

        private void DropBtn_Click(object? sender, RoutedEventArgs e)
        {
            if (_pendingIntercept == null) return;
            var args = _pendingIntercept;
            _pendingIntercept = null;
            ForwardBtn.IsEnabled = false;
            DropBtn.IsEnabled = false;
            StatusText.Text = $"● Listening on 127.0.0.1:{PortBox.Text?.Trim()}";
            args.DropAction?.Invoke();
        }

        private void HistoryList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (HistoryList.SelectedItem is ProxyEntryVm vm)
            {
                _selectedVm = vm;
                ShowSelected();
            }
        }

        private void TabReqBtn_Click(object? sender, RoutedEventArgs e)
        {
            _showingResponse = false;
            RequestEditor.IsVisible = true;
            ResponseViewer.IsVisible = false;
            TabReqBtn.Classes.Set("NavTabActive", true);
            TabReqBtn.Classes.Set("NavTab", false);
            TabRespBtn.Classes.Set("NavTabActive", false);
            TabRespBtn.Classes.Set("NavTab", true);
            ShowSelected();
        }

        private void TabRespBtn_Click(object? sender, RoutedEventArgs e)
        {
            _showingResponse = true;
            RequestEditor.IsVisible = false;
            ResponseViewer.IsVisible = true;
            TabRespBtn.Classes.Set("NavTabActive", true);
            TabRespBtn.Classes.Set("NavTab", false);
            TabReqBtn.Classes.Set("NavTabActive", false);
            TabReqBtn.Classes.Set("NavTab", true);
            ShowSelected();
        }

        private void ShowSelected()
        {
            if (_selectedVm == null) return;
            if (_showingResponse)
            {
                ResponseViewer.Text = _selectedVm.RawResponse;
                InspectorStatus.Text = _selectedVm.StatusCode == 0
                    ? "Waiting for response..."
                    : $"{_selectedVm.StatusCode} {_selectedVm.ResponseStatus} — {_selectedVm.ResponseTimeMs} ms ({_selectedVm.ResponseBytes:N0} B)";
            }
            else
            {
                RequestEditor.Text = _selectedVm.RawRequest;
                InspectorStatus.Text = $"{_selectedVm.Method} {_selectedVm.Url}";
            }
        }

        private void ClearHistoryBtn_Click(object? sender, RoutedEventArgs e)
        {
            if (_pendingIntercept != null)
            {
                var args = _pendingIntercept;
                _pendingIntercept = null;
                ForwardBtn.IsEnabled = false;
                DropBtn.IsEnabled = false;
                args.ForwardAction?.Invoke(BuildRawRequest(args));
            }
            _history.Clear();
            _selectedVm = null;
            RequestEditor.Text = "";
            ResponseViewer.Text = "";
            InspectorStatus.Text = "No request selected";
        }

        private async void ExportCaBtn_Click(object? sender, RoutedEventArgs e)
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is not Window win) return;
            try
            {
                SslCertificateService.Initialize();
                if (!File.Exists(SslCertificateService.CaCrtPath))
                {
                    await DialogHelper.ShowMessageAsync(win, "CA Certificate", "Could not generate CA certificate.");
                    return;
                }

                var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Save HackingCube Root CA Certificate",
                    SuggestedFileName = "hkcube_ca.crt",
                    DefaultExtension = "crt"
                });
                if (file != null)
                {
                    File.Copy(SslCertificateService.CaCrtPath, file.Path.LocalPath, overwrite: true);
                    await DialogHelper.ShowMessageAsync(
                        win,
                        "Root CA Exported",
                        $"Saved to:\n{file.Path.LocalPath}\n\n" +
                        "To inspect HTTPS traffic on Linux:\n" +
                        "• Firefox / Chromium: Settings -> Certificates -> Authorities -> Import this .crt file\n" +
                        "• Ubuntu/Kali/Debian system trust:\n" +
                        $"  sudo cp \"{file.Path.LocalPath}\" /usr/local/share/ca-certificates/hkcube_ca.crt && sudo update-ca-certificates");
                }
            }
            catch (Exception ex)
            {
                await DialogHelper.ShowMessageAsync(win, "CA Export Error", ex.Message);
            }
        }

        private void SendRepeaterBtn_Click(object? sender, RoutedEventArgs e)
        {
            if (_selectedVm == null) return;
            OnSendToRepeater?.Invoke(_selectedVm.Method, _selectedVm.Url, _selectedVm.RequestHeaders, _selectedVm.RequestBody);
        }

        private void SendIntruderBtn_Click(object? sender, RoutedEventArgs e)
        {
            if (_selectedVm == null) return;
            OnSendToIntruder?.Invoke(_selectedVm.Method, _selectedVm.Url, _selectedVm.RequestHeaders, _selectedVm.RequestBody);
        }

        private static string BuildRawRequest(ProxyRequestEventArgs e)
            => $"{e.Method} {(string.IsNullOrEmpty(e.RequestPath) ? e.Url : e.RequestPath)} HTTP/1.1\r\n{e.RequestHeaders}\r\n{e.RequestBody}";
    }
}
