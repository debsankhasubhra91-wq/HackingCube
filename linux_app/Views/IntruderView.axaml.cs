using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using desktop_csharp.Core;
using desktop_csharp.Services;

namespace desktop_csharp.LinuxApp.Views
{
    public partial class IntruderView : UserControl
    {
        private IntruderEngine? _engine;
        private readonly ObservableCollection<IntruderResult> _results = new();

        public IntruderView()
        {
            InitializeComponent();
            ResultsList.ItemsSource = _results;
        }

        public void LoadRequest(string method, string url, string headers, string body)
        {
            for (int i = 0; i < MethodCombo.Items.Count; i++)
            {
                if (MethodCombo.Items[i] is ComboBoxItem item &&
                    string.Equals(item.Content?.ToString(), method, StringComparison.OrdinalIgnoreCase))
                {
                    MethodCombo.SelectedIndex = i;
                    break;
                }
            }
            UrlBox.Text = url;
            HeadersBox.Text = headers;
            BodyBox.Text = body;
        }

        private async void StartAttackBtn_Click(object? sender, RoutedEventArgs e)
        {
            var owner = TopLevel.GetTopLevel(this) as Window;
            string url = UrlBox.Text?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(url))
            {
                if (owner != null) await DialogHelper.ShowMessageAsync(owner, "Intruder", "Please enter a valid target URL.");
                return;
            }

            int threads = 10;
            int.TryParse(ThreadsBox.Text?.Trim(), out threads);
            threads = Math.Clamp(threads, 1, 50);

            var p1 = (PayloadList1Box.Text ?? "").Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)).ToList();
            var p2 = (PayloadList2Box.Text ?? "").Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)).ToList();

            if (p1.Count == 0)
            {
                if (owner != null) await DialogHelper.ShowMessageAsync(owner, "Intruder", "Payload List 1 cannot be empty.");
                return;
            }

            var attackType = AttackTypeCombo.SelectedIndex switch
            {
                1 => IntruderAttackType.BatteringRam,
                2 => IntruderAttackType.Pitchfork,
                3 => IntruderAttackType.ClusterBomb,
                _ => IntruderAttackType.Sniper
            };

            var enc = EncodingCombo.SelectedIndex switch
            {
                1 => PayloadEncoding.UrlEncode,
                2 => PayloadEncoding.Base64,
                3 => PayloadEncoding.HtmlEntity,
                _ => PayloadEncoding.None
            };

            var config = new IntruderConfig
            {
                Url = url,
                Method = (MethodCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "GET",
                Headers = HeadersBox.Text ?? "",
                Body = BodyBox.Text ?? "",
                AttackType = attackType,
                Encoding = enc,
                PayloadList1 = p1,
                PayloadList2 = p2,
                MaxConcurrency = threads
            };

            _results.Clear();
            ResponsePreviewBox.Text = "";
            StartAttackBtn.IsEnabled = false;
            StopAttackBtn.IsEnabled = true;
            ProgressStatusText.Text = "Running attack...";

            _engine?.Dispose();
            _engine = new IntruderEngine();
            _engine.OnResultReceived += res => Dispatcher.UIThread.Post(() =>
            {
                _results.Add(res);
                ResultsCounterText.Text = $"{_results.Count} requests";
            });
            _engine.OnProgressUpdated += prog => Dispatcher.UIThread.Post(() =>
            {
                ProgressStatusText.Text = $"Done: {prog.Completed}/{prog.Total} | {prog.RequestsPerSecond:F1} req/s";
            });

            try
            {
                await _engine.RunAttackAsync(config);
            }
            catch (Exception ex)
            {
                if (owner != null) await DialogHelper.ShowMessageAsync(owner, "Intruder Error", ex.Message);
            }
            finally
            {
                StartAttackBtn.IsEnabled = true;
                StopAttackBtn.IsEnabled = false;
                ProgressStatusText.Text = $"Attack finished ({_results.Count} requests)";
            }
        }

        private void StopAttackBtn_Click(object? sender, RoutedEventArgs e)
        {
            _engine?.Cancel();
            StopAttackBtn.IsEnabled = false;
            ProgressStatusText.Text = "Stopping...";
        }

        private void AddMarkerBtn_Click(object? sender, RoutedEventArgs e)
        {
            TextBox target = BodyBox.IsFocused ? BodyBox : HeadersBox.IsFocused ? HeadersBox : UrlBox;
            string txt = target.Text ?? "";
            int caret = Math.Clamp(target.CaretIndex, 0, txt.Length);
            target.Text = txt.Insert(caret, "§payload§");
            target.CaretIndex = caret + 9;
        }

        private void ClearMarkersBtn_Click(object? sender, RoutedEventArgs e)
        {
            UrlBox.Text = (UrlBox.Text ?? "").Replace("§", "");
            HeadersBox.Text = (HeadersBox.Text ?? "").Replace("§", "");
            BodyBox.Text = (BodyBox.Text ?? "").Replace("§", "");
        }

        private void PresetSqlBtn_Click(object? sender, RoutedEventArgs e)
        {
            PayloadList1Box.Text = string.Join(Environment.NewLine,
                "' OR '1'='1", "' OR '1'='1' --", "admin' --", "' UNION SELECT NULL, NULL--",
                "1' AND SLEEP(3)--", "{\"$ne\": null}", "{\"$gt\": \"\"}");
        }

        private void PresetAuthBtn_Click(object? sender, RoutedEventArgs e)
        {
            PayloadList1Box.Text = string.Join(Environment.NewLine, "admin", "administrator", "root", "guest", "test", "user");
            PayloadList2Box.Text = string.Join(Environment.NewLine, "password", "admin", "123456", "admin123", "root", "pass123");
        }

        private async void LoadFile1Btn_Click(object? sender, RoutedEventArgs e) => await LoadWordlistIntoAsync(PayloadList1Box);
        private async void LoadFile2Btn_Click(object? sender, RoutedEventArgs e) => await LoadWordlistIntoAsync(PayloadList2Box);

        private async System.Threading.Tasks.Task LoadWordlistIntoAsync(TextBox box)
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null) return;
            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Select Wordlist", AllowMultiple = false });
            if (files.Count > 0)
            {
                box.Text = await File.ReadAllTextAsync(files[0].Path.LocalPath);
            }
        }

        private void ResultsList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (ResultsList.SelectedItem is IntruderResult res)
            {
                ResponsePreviewBox.Text = res.IsError
                    ? $"ERROR: {res.ErrorMessage}"
                    : $"Payload: {res.Payload}\nHTTP {res.StatusCode} | {res.ResponseLength} B | {res.ResponseTimeMs} ms\n\n{res.ResponseHeaders}\n\n{res.ResponseSnippet}";
            }
        }
    }
}
