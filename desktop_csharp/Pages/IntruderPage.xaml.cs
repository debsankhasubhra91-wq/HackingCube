using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;
using desktop_csharp.Core;
using desktop_csharp.Services;

namespace desktop_csharp.Pages
{
    public partial class IntruderPage : Page
    {
        private IntruderEngine? _engine;
        private readonly ObservableCollection<IntruderResult> _results = new();
        private string _baselineResponse = string.Empty;

        public IntruderPage()
        {
            InitializeComponent();
            ResultsGrid.ItemsSource = _results;
        }

        public void LoadRequest(string method, string url, string headers, string body)
        {
            for (int i = 0; i < MethodCombo.Items.Count; i++)
            {
                if (((ComboBoxItem)MethodCombo.Items[i]).Content.ToString()?.Equals(method, StringComparison.OrdinalIgnoreCase) == true)
                {
                    MethodCombo.SelectedIndex = i;
                    break;
                }
            }
            UrlBox.Text = url;
            HeadersBox.Text = headers;
            BodyBox.Text = body;
        }

        private async void StartAttackBtn_Click(object sender, RoutedEventArgs e)
        {
            string url = UrlBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(url))
            {
                MessageBox.Show("Please enter a valid target URL.", "Intruder", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            int threads = 10;
            int.TryParse(ThreadsBox.Text.Trim(), out threads);
            threads = Math.Clamp(threads, 1, 50);

            var p1 = PayloadList1Box.Text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)).ToList();

            var p2 = PayloadList2Box.Text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)).ToList();

            if (p1.Count == 0)
            {
                MessageBox.Show("Payload List 1 cannot be empty.", "Intruder", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var attackType = AttackTypeCombo.SelectedIndex switch
            {
                1 => IntruderAttackType.BatteringRam,
                2 => IntruderAttackType.Pitchfork,
                3 => IntruderAttackType.ClusterBomb,
                _ => IntruderAttackType.Sniper
            };

            // Apply encoding selection
            var encodingMap = new[] { PayloadEncoding.None, PayloadEncoding.UrlEncode, PayloadEncoding.Base64, PayloadEncoding.HtmlEntity };
            var encoding = PayloadEncoding.None;
            if (CmbEncoding.SelectedIndex >= 0 && CmbEncoding.SelectedIndex < encodingMap.Length)
                encoding = encodingMap[CmbEncoding.SelectedIndex];

            var config = new IntruderConfig
            {
                Url = url,
                Method = (MethodCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "GET",
                Headers = HeadersBox.Text,
                Body = BodyBox.Text,
                AttackType = attackType,
                Encoding = encoding,
                PayloadList1 = p1,
                PayloadList2 = p2,
                MaxConcurrency = threads
            };

            _results.Clear();
            _baselineResponse = string.Empty;
            RtbDiff?.Document.Blocks.Clear();
            InspectorHeadersBox.Text = "";
            InspectorBodyBox.Text = "";
            StartAttackBtn.IsEnabled = false;
            StopAttackBtn.IsEnabled = true;
            ProgressStatusText.Text = "Running attack...";

            _engine?.Dispose();
            _engine = new IntruderEngine();

            _engine.OnResultReceived += result =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _results.Add(result);
                    ResultsCounterText.Text = $"{_results.Count} requests executed";
                });
            };

            _engine.OnProgressUpdated += progress =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    ProgressStatusText.Text = $"Done: {progress.Completed}/{progress.Total} | {progress.RequestsPerSecond:F1} req/s";
                });
            };

            try
            {
                await _engine.RunAttackAsync(config);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Attack error: {ex.Message}", "Intruder", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                StartAttackBtn.IsEnabled = true;
                StopAttackBtn.IsEnabled = false;
                ProgressStatusText.Text = "Attack Finished";
            }
        }

        private void StopAttackBtn_Click(object sender, RoutedEventArgs e)
        {
            _engine?.Cancel();
            StopAttackBtn.IsEnabled = false;
            ProgressStatusText.Text = "Stopping...";
        }

        private void AddMarkerBtn_Click(object sender, RoutedEventArgs e)
        {
            // Helper to wrap selected text with §
            TextBox? activeBox = null;
            if (UrlBox.IsFocused) activeBox = UrlBox;
            else if (HeadersBox.IsFocused) activeBox = HeadersBox;
            else if (BodyBox.IsFocused) activeBox = BodyBox;
            else activeBox = UrlBox;

            if (activeBox != null)
            {
                if (activeBox.SelectionLength > 0)
                {
                    string selected = activeBox.SelectedText;
                    activeBox.SelectedText = $"§{selected}§";
                }
                else
                {
                    int caret = activeBox.CaretIndex;
                    activeBox.Text = activeBox.Text.Insert(caret, "§payload§");
                    activeBox.CaretIndex = caret + 9;
                }
            }
        }

        private void ClearMarkersBtn_Click(object sender, RoutedEventArgs e)
        {
            UrlBox.Text = UrlBox.Text.Replace("§", "");
            HeadersBox.Text = HeadersBox.Text.Replace("§", "");
            BodyBox.Text = BodyBox.Text.Replace("§", "");
        }

        private void PresetSqlBtn_Click(object sender, RoutedEventArgs e)
        {
            var items = new[]
            {
                "' OR '1'='1",
                "' OR '1'='1' --",
                "admin' --",
                "' UNION SELECT NULL, NULL--",
                "1' AND SLEEP(3)--",
                "\" OR \"\"=\"",
                "1; WAITFOR DELAY '0:0:3'--",
                "1' ORDER BY 1--",
                "1' ORDER BY 10--"
            };
            PayloadList1Box.Text = string.Join(Environment.NewLine, items);
            if (TxtList1Count != null) TxtList1Count.Text = $"{items.Length} words";
        }

        private void PresetAuthBtn_Click(object sender, RoutedEventArgs e)
        {
            var users = new[] { "admin", "administrator", "root", "guest", "test", "demo", "support", "sysadmin", "user" };
            var passes = new[] { "password", "admin", "123456", "admin123", "root", "toor", "pass123", "welcome" };
            PayloadList1Box.Text = string.Join(Environment.NewLine, users);
            PayloadList2Box.Text = string.Join(Environment.NewLine, passes);
            if (TxtList1Count != null) TxtList1Count.Text = $"{users.Length} words";
            if (TxtList2Count != null) TxtList2Count.Text = $"{passes.Length} words";
        }

        private void BtnExportCsv_Click(object sender, RoutedEventArgs e)
        {
            // Get results from the DataGrid - use the actual ItemsSource name from the file
            var results = ResultsGrid?.ItemsSource;
            if (results == null) { CustomMessageBox.Show("No results to export."); return; }
            
            var list = results.Cast<object>().ToList();
            if (!list.Any()) { CustomMessageBox.Show("No results to export."); return; }
            
            var dlg = new SaveFileDialog
            {
                Title = "Export Results",
                Filter = "CSV files (*.csv)|*.csv",
                FileName = "intruder_results.csv"
            };
            if (dlg.ShowDialog() != true) return;
            
            try
            {
                var sb = new StringBuilder();
                var type = list[0].GetType();
                var props = type.GetProperties();
                sb.AppendLine(string.Join(",", props.Select(p => p.Name)));
                foreach (var item in list)
                {
                    sb.AppendLine(string.Join(",", props.Select(p =>
                    {
                        var val = p.GetValue(item)?.ToString() ?? "";
                        return $"\"{val.Replace("\"", "\"\"")}\"";
                    })));
                }
                File.WriteAllText(dlg.FileName, sb.ToString());
                CustomMessageBox.Show($"Exported {list.Count} results.\n{dlg.FileName}", "Export Complete", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show($"Export failed: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ShowResponseDiff(string currentBody)
        {
            if (RtbDiff == null) return;
            RtbDiff.Document.Blocks.Clear();
            if (string.IsNullOrEmpty(_baselineResponse)) return;
            
            var para = new Paragraph
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10.5,
                Margin = new Thickness(0)
            };
            
            var baseLines = new HashSet<string>(_baselineResponse.Split('\n'));
            var currentLines = (currentBody ?? "").Split('\n');
            
            foreach (var line in currentLines)
            {
                var run = new Run(line + "\n");
                run.Foreground = baseLines.Contains(line)
                    ? new SolidColorBrush(Color.FromRgb(80, 80, 80))   // gray = unchanged
                    : new SolidColorBrush(Color.FromRgb(46, 204, 113)); // green = new line
                para.Inlines.Add(run);
            }
            RtbDiff.Document.Blocks.Add(para);
        }

        private void ResultsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ResultsGrid.SelectedItem is IntruderResult res)
            {
                string responseBody = res.IsError ? res.ErrorMessage : res.ResponseSnippet;
                InspectorHeadersBox.Text = res.ResponseHeaders;
                InspectorBodyBox.Text = responseBody;

                // Set baseline from first result, show diff for subsequent selections
                if (_baselineResponse == string.Empty && (res == _results.FirstOrDefault() || ResultsGrid.SelectedIndex == 0))
                    _baselineResponse = responseBody;
                else if (_baselineResponse == string.Empty && _results.Count > 0)
                    _baselineResponse = _results[0].IsError ? _results[0].ErrorMessage : _results[0].ResponseSnippet;

                ShowResponseDiff(responseBody);
            }
        }
        private void BtnLoadList1_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Load Wordlist for Payload List 1",
                Filter = "Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
                CheckFileExists = true
            };
            if (dialog.ShowDialog() == true)
            {
                try
                {
                    var lines = System.IO.File.ReadAllLines(dialog.FileName);
                    var nonEmpty = lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToArray();
                    PayloadList1Box.Text = string.Join("\n", nonEmpty);
                    TxtList1Count.Text = $"{nonEmpty.Length:N0} words";
                }
                catch (Exception ex)
                {
                    System.Windows.MessageBox.Show($"Failed to load wordlist: {ex.Message}", "Load Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }

        private void BtnLoadList2_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Load Wordlist for Payload List 2",
                Filter = "Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
                CheckFileExists = true
            };
            if (dialog.ShowDialog() == true)
            {
                try
                {
                    var lines = System.IO.File.ReadAllLines(dialog.FileName);
                    var nonEmpty = lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToArray();
                    PayloadList2Box.Text = string.Join("\n", nonEmpty);
                    TxtList2Count.Text = $"{nonEmpty.Length:N0} words";
                }
                catch (Exception ex)
                {
                    System.Windows.MessageBox.Show($"Failed to load wordlist: {ex.Message}", "Load Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }
    }
}
