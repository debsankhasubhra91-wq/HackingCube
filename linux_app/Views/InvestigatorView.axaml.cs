using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using desktop_csharp.Core;
using desktop_csharp.Services;

namespace desktop_csharp.LinuxApp.Views
{
    public class FindingVm
    {
        public VulnerabilityReport Report { get; }
        public string Title => Report.Title;
        public string AffectedPath => Report.AffectedPath;
        public string SevLabel => Report.Severity.ToString().ToUpperInvariant();
        public IBrush SevBrush => ThemeManager.SeverityBrush(Report.Severity);

        public FindingVm(VulnerabilityReport report)
        {
            Report = report;
        }
    }

    public partial class InvestigatorView : UserControl
    {
        private EthicalHttpClient _client;
        private List<VulnerabilityReport> _findings = new();
        private VulnerabilityReport? _selected;

        public event Action<string, string, string, string>? OnSendToIntruder;

        public InvestigatorView()
        {
            InitializeComponent();
            _client = new EthicalHttpClient(new ScanTarget { BaseUrl = "https://localhost" }, new ScanConfiguration());
        }

        public void LoadFindings(List<VulnerabilityReport> findings)
        {
            _findings = findings ?? new List<VulnerabilityReport>();
            TxtFindingsCount.Text = $"{_findings.Count} Finding{(_findings.Count == 1 ? "" : "s")}";
            var vms = _findings.Select(f => new FindingVm(f)).ToList();
            FindingsList.ItemsSource = vms;

            if (vms.Count > 0)
            {
                FindingsList.SelectedIndex = 0;
            }
            else
            {
                _selected = null;
                DetailPanel.IsVisible = false;
                TxtPlaceholder.IsVisible = true;
            }
        }

        public void OpenRepeater(string method, string url, string headers, string body)
        {
            BtnTabRepeater_Click(this, new RoutedEventArgs());
            SelectMethod(method);
            RepUrlBox.Text = url;
            RepHeadersBox.Text = headers;
            RepBodyBox.Text = body;
        }

        private void SelectMethod(string method)
        {
            for (int i = 0; i < RepMethodCombo.Items.Count; i++)
            {
                if (RepMethodCombo.Items[i] is ComboBoxItem item &&
                    string.Equals(item.Content?.ToString(), method, StringComparison.OrdinalIgnoreCase))
                {
                    RepMethodCombo.SelectedIndex = i;
                    return;
                }
            }
            RepMethodCombo.SelectedIndex = 0;
        }

        private void BtnTabFindings_Click(object? sender, RoutedEventArgs e)
        {
            FindingsPanel.IsVisible = true;
            RepeaterPanel.IsVisible = false;
            BtnTabFindings.Classes.Set("NavTabActive", true);
            BtnTabFindings.Classes.Set("NavTab", false);
            BtnTabRepeater.Classes.Set("NavTabActive", false);
            BtnTabRepeater.Classes.Set("NavTab", true);
        }

        private void BtnTabRepeater_Click(object? sender, RoutedEventArgs e)
        {
            FindingsPanel.IsVisible = false;
            RepeaterPanel.IsVisible = true;
            BtnTabRepeater.Classes.Set("NavTabActive", true);
            BtnTabRepeater.Classes.Set("NavTab", false);
            BtnTabFindings.Classes.Set("NavTabActive", false);
            BtnTabFindings.Classes.Set("NavTab", true);
        }

        private void FindingsList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (FindingsList.SelectedItem is not FindingVm vm) return;
            var f = vm.Report;
            _selected = f;

            TxtPlaceholder.IsVisible = false;
            DetailPanel.IsVisible = true;

            TxtDetailTitle.Text = f.Title;
            TxtDetailSeverity.Text = f.Severity.ToString().ToUpperInvariant();
            TxtDetailSeverity.Foreground = ThemeManager.SeverityBrush(f.Severity);
            TxtDetailCvss.Text = $"CVSS {f.CvssScore:F1}";
            TxtDetailCwe.Text = string.IsNullOrEmpty(f.CweId) ? "CWE-N/A" : f.CweId;
            TxtDetailConfidence.Text = $"{f.Confidence:P0} Confidence";

            string method = string.IsNullOrWhiteSpace(f.HttpMethod) ? "GET" : f.HttpMethod;
            string paramNote = string.IsNullOrEmpty(f.VulnerableParameter) ? "" : $"  [Param: {f.VulnerableParameter}]";
            TxtDetailPath.Text = $"{method} {f.AffectedPath}{paramNote}";
            TxtDetailEvidence.Text = string.IsNullOrEmpty(f.Evidence) ? "(No extra evidence captured)" : f.Evidence;
            TxtDetailDesc.Text = f.Description;
            TxtDetailRemediation.Text = "Remediation: " + f.Remediation;
            TxtDetailPoc.Text = $"curl -ik -X {method} \"{f.AffectedPath}\"";
        }

        private void BtnSendToRepeater_Click(object? sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            string method = string.IsNullOrWhiteSpace(_selected.HttpMethod) ? "GET" : _selected.HttpMethod;
            OpenRepeater(method, _selected.AffectedPath, "User-Agent: HackingCube/5.0\nAccept: */*", "");
        }

        private void BtnSendToIntruder_Click(object? sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            string method = string.IsNullOrWhiteSpace(_selected.HttpMethod) ? "GET" : _selected.HttpMethod;
            OnSendToIntruder?.Invoke(method, _selected.AffectedPath, "User-Agent: HackingCube/5.0", "");
        }

        private async void BtnSendRepeater_Click(object? sender, RoutedEventArgs e)
        {
            string url = RepUrlBox.Text?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(url)) return;
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                url = "https://" + url;
                RepUrlBox.Text = url;
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                TxtRepStatus.Text = "Invalid URL";
                return;
            }

            BtnSendRepeater.IsEnabled = false;
            TxtRepStatus.Text = "Sending...";
            var sw = Stopwatch.StartNew();

            try
            {
                _client.Dispose();
                _client = new EthicalHttpClient(
                    new ScanTarget { BaseUrl = uri.GetLeftPart(UriPartial.Authority), Domain = uri.Host, InScopeDomains = new List<string> { uri.Host } },
                    new ScanConfiguration { TimeoutMs = 15000, RequestDelayMs = 0 });

                string methodStr = (RepMethodCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "GET";
                var req = new HttpRequestMessage(new HttpMethod(methodStr), uri);

                string headersRaw = RepHeadersBox.Text ?? "";
                string? contentType = null;
                foreach (var line in headersRaw.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int colon = line.IndexOf(':');
                    if (colon <= 0) continue;
                    string k = line[..colon].Trim();
                    string v = line[(colon + 1)..].Trim();
                    if (k.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                        contentType = v;
                    else
                        req.Headers.TryAddWithoutValidation(k, v);
                }

                string body = RepBodyBox.Text ?? "";
                if (!string.IsNullOrEmpty(body) && methodStr != "GET" && methodStr != "HEAD")
                {
                    req.Content = new StringContent(body, Encoding.UTF8, contentType ?? "application/x-www-form-urlencoded");
                }

                using var resp = await _client.SendRawAsync(req, CancellationToken.None);
                sw.Stop();
                if (resp == null)
                {
                    TxtRepStatus.Text = "Request failed / timeout";
                    RepResponseBox.Text = "No response received.";
                    return;
                }

                var sb = new StringBuilder();
                sb.AppendLine($"HTTP/{resp.Version} {(int)resp.StatusCode} {resp.ReasonPhrase}");
                foreach (var h in resp.Headers)
                    sb.AppendLine($"{h.Key}: {string.Join(", ", h.Value)}");
                foreach (var h in resp.Content.Headers)
                    sb.AppendLine($"{h.Key}: {string.Join(", ", h.Value)}");
                sb.AppendLine();
                string respBody = await resp.Content.ReadAsStringAsync();
                sb.Append(respBody);

                TxtRepStatus.Text = $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase} ({sw.ElapsedMilliseconds} ms, {respBody.Length:N0} B)";
                RepResponseBox.Text = sb.ToString();
            }
            catch (Exception ex)
            {
                TxtRepStatus.Text = "Error";
                RepResponseBox.Text = ex.Message;
            }
            finally
            {
                BtnSendRepeater.IsEnabled = true;
            }
        }
    }
}
