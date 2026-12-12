using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using desktop_csharp.Core;
using desktop_csharp.Services;

namespace desktop_csharp.Pages
{
    public partial class InvestigatorPage : Page
    {
        private readonly EthicalHttpClient _client;
        private List<VulnerabilityReport> _findings = new();
        private VulnerabilityReport? _selectedFinding;

        public InvestigatorPage()
        {
            InitializeComponent();
            _client = new EthicalHttpClient(new ScanTarget { BaseUrl = "https://localhost" }, new ScanConfiguration());
        }

        public void LoadFindings(List<VulnerabilityReport> findings)
        {
            _findings = findings ?? new List<VulnerabilityReport>();
            TxtFindingsCount.Text = $"{_findings.Count} Finding{(_findings.Count == 1 ? "" : "s")}";
            FindingsGrid.ItemsSource = _findings;
            if (_findings.Count > 0)
            {
                FindingsGrid.SelectedIndex = 0;
            }
            else
            {
                _selectedFinding = null;
                FindingsGrid.SelectedItem = null;
                FindingDetailContainer.Visibility = Visibility.Collapsed;
                TxtFindingPlaceholder.Visibility = Visibility.Visible;
            }
        }

        private void TabFindingsBtn_Click(object sender, RoutedEventArgs e)
        {
            FindingsPanel.Visibility = Visibility.Visible;
            RepeaterPanel.Visibility = Visibility.Collapsed;
            TabFindingsBtn.SetResourceReference(Control.BackgroundProperty, "Accent");
            TabFindingsBtn.Foreground = Brushes.White;
            TabRepeaterBtn.SetResourceReference(Control.BackgroundProperty, "ControlBg");
            TabRepeaterBtn.SetResourceReference(Control.ForegroundProperty, "TextSecondary");
        }

        private void TabRepeaterBtn_Click(object sender, RoutedEventArgs e)
        {
            FindingsPanel.Visibility = Visibility.Collapsed;
            RepeaterPanel.Visibility = Visibility.Visible;
            TabRepeaterBtn.SetResourceReference(Control.BackgroundProperty, "Accent");
            TabRepeaterBtn.Foreground = Brushes.White;
            TabFindingsBtn.SetResourceReference(Control.BackgroundProperty, "ControlBg");
            TabFindingsBtn.SetResourceReference(Control.ForegroundProperty, "TextSecondary");
        }

        private void FindingsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (FindingsGrid.SelectedItem is VulnerabilityReport finding)
            {
                _selectedFinding = finding;
                TxtFindingPlaceholder.Visibility = Visibility.Collapsed;
                FindingDetailContainer.Visibility = Visibility.Visible;

                TxtDetailTitle.Text = finding.Title;
                TxtDetailSeverity.Text = finding.Severity.ToString().ToUpper();
                TxtDetailCvss.Text = $"CVSS {finding.CvssScore:F1}";
                TxtDetailCwe.Text = string.IsNullOrEmpty(finding.CweId) ? "CWE-N/A" : finding.CweId;
                TxtDetailConfidence.Text = $"{finding.Confidence:P0} Confidence";

                string sevBrushKey = finding.Severity switch
                {
                    SeverityLevel.Critical => "CriticalBrush",
                    SeverityLevel.High => "HighBrush",
                    SeverityLevel.Medium => "MediumBrush",
                    SeverityLevel.Low => "LowBrush",
                    _ => "InfoBrush"
                };
                TxtDetailSeverity.SetResourceReference(TextBlock.ForegroundProperty, sevBrushKey);

                string method = string.IsNullOrWhiteSpace(finding.HttpMethod) ? "GET" : finding.HttpMethod;
                string path = string.IsNullOrWhiteSpace(finding.AffectedPath) ? "/" : finding.AffectedPath;
                TxtDetailPathMethod.Text = $"{method} {path}";
                TxtDetailParam.Text = string.IsNullOrWhiteSpace(finding.VulnerableParameter) ? "None (Header/Path/Body)" : finding.VulnerableParameter;

                TxtDetailDescription.Text = finding.Description;
                TxtDetailEvidence.Text = finding.Evidence;
                TxtDetailRemediation.Text = finding.Remediation;
            }
        }

        private void BtnCopyFinding_Click(object sender, RoutedEventArgs e)
        {
            var finding = _selectedFinding;
            if (finding == null) return;

            var sb = new StringBuilder();
            sb.AppendLine("=== VULNERABILITY FINDING ===");
            sb.AppendLine($"Title      : {finding.Title}");
            sb.AppendLine($"Severity   : {finding.Severity}");
            sb.AppendLine($"Category   : {finding.Category}");
            sb.AppendLine($"Path       : {finding.AffectedPath}");
            sb.AppendLine($"Method     : {finding.HttpMethod}");
            if (!string.IsNullOrWhiteSpace(finding.VulnerableParameter))
                sb.AppendLine($"Parameter  : {finding.VulnerableParameter}");
            sb.AppendLine($"CVSS Score : {finding.CvssScore:F1}");
            sb.AppendLine($"CWE ID     : {finding.CweId}");
            sb.AppendLine($"Confidence : {finding.Confidence:P0}");
            if (!string.IsNullOrWhiteSpace(finding.Description))
            {
                sb.AppendLine();
                sb.AppendLine("--- Description ---");
                sb.AppendLine(finding.Description);
            }
            if (!string.IsNullOrWhiteSpace(finding.Evidence))
            {
                sb.AppendLine();
                sb.AppendLine("--- Evidence ---");
                sb.AppendLine(finding.Evidence);
            }
            if (!string.IsNullOrWhiteSpace(finding.Remediation))
            {
                sb.AppendLine();
                sb.AppendLine("--- Remediation ---");
                sb.AppendLine(finding.Remediation);
            }

            SafeSetClipboard(sb.ToString());
            CustomMessageBox.Show("Vulnerability details copied to clipboard!", "Copied", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private string ResolveFindingUrl(string rawPath)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) rawPath = "/";
            if (rawPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                rawPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return rawPath;

            string baseUrl = UrlTextBox.Text.Trim();
            if ((baseUrl == "https://" || baseUrl == "http://" || !Uri.TryCreate(baseUrl, UriKind.Absolute, out _)) &&
                Application.Current?.MainWindow is MainWindow mw)
            {
                baseUrl = mw.UrlTextBox.Text.Trim();
            }

            if (Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri))
                return $"{uri.Scheme}://{uri.Authority}{(rawPath.StartsWith("/") ? "" : "/")}{rawPath}";

            return "https://" + rawPath.TrimStart('/');
        }

        private void BtnSendFindingToRepeater_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedFinding == null) return;

            UrlTextBox.Text = ResolveFindingUrl(_selectedFinding.AffectedPath);

            string method = _selectedFinding.HttpMethod?.ToUpper() ?? "GET";
            for (int i = 0; i < MethodCombo.Items.Count; i++)
            {
                if (MethodCombo.Items[i] is ComboBoxItem item &&
                    item.Content?.ToString()?.Equals(method, StringComparison.OrdinalIgnoreCase) == true)
                {
                    MethodCombo.SelectedIndex = i;
                    break;
                }
            }

            if ((method == "POST" || method == "PUT" || method == "PATCH") &&
                !string.IsNullOrEmpty(_selectedFinding.Evidence))
            {
                BodyTextBox.Text = _selectedFinding.Evidence;
            }
            else
            {
                BodyTextBox.Text = string.Empty;
            }

            TabRepeaterBtn_Click(this, new RoutedEventArgs());
        }

        private async void SendBtn_Click(object sender, RoutedEventArgs e)
        {
            string url = UrlTextBox.Text.Trim();
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                url = "https://" + url.TrimStart('/');
                UrlTextBox.Text = url;
            }

            string method = (MethodCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "GET";
            string headersRaw = HeadersTextBox.Text;
            string bodyRaw = BodyTextBox.Text;

            SendBtn.IsEnabled = false;
            SendBtn.Content = "SENDING...";
            StatusText.Text = "Sending...";
            StatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            TimeText.Text = "";
            RespHeadersBox.Text = "";
            RespBodyBox.Text = "";

            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), url);

                foreach (var kvp in GlobalConfig.GetParsedHeaders())
                    request.Headers.TryAddWithoutValidation(kvp.Key, kvp.Value);
                if (!string.IsNullOrWhiteSpace(GlobalConfig.GlobalCookies))
                    request.Headers.TryAddWithoutValidation("Cookie", GlobalConfig.GlobalCookies.Trim());

                if (!string.IsNullOrWhiteSpace(headersRaw))
                {
                    var lines = headersRaw.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (var line in lines)
                    {
                        var parts = line.Split(new[] { ':' }, 2);
                        if (parts.Length == 2)
                        {
                            string key = parts[0].Trim();
                            string value = parts[1].Trim();
                            if (key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                                continue;
                            request.Headers.TryAddWithoutValidation(key, value);
                        }
                    }
                }

                if ((method == "POST" || method == "PUT" || method == "PATCH") && !string.IsNullOrEmpty(bodyRaw))
                {
                    request.Content = new StringContent(bodyRaw, Encoding.UTF8);

                    var contentTypeLine = headersRaw.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                        .FirstOrDefault(l => l.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase));

                    if (contentTypeLine != null)
                    {
                        var ctValue = contentTypeLine.Split(new[] { ':' }, 2)[1].Trim();
                        request.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(ctValue);
                    }
                }

                var httpClient = _client.GetClient();
                using var response = await httpClient.SendAsync(request);
                sw.Stop();

                int statusCode = (int)response.StatusCode;
                StatusText.Text = $"{statusCode} {response.ReasonPhrase}";
                if (response.IsSuccessStatusCode)
                    StatusText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
                else if (statusCode >= 400 && statusCode < 500)
                    StatusText.SetResourceReference(TextBlock.ForegroundProperty, "HighBrush");
                else if (statusCode >= 500)
                    StatusText.SetResourceReference(TextBlock.ForegroundProperty, "CriticalBrush");
                else
                    StatusText.SetResourceReference(TextBlock.ForegroundProperty, "AccentText");

                TimeText.Text = $"{sw.ElapsedMilliseconds}ms";

                var sbHeaders = new StringBuilder();
                foreach (var header in response.Headers)
                {
                    sbHeaders.AppendLine($"{header.Key}: {string.Join(", ", header.Value)}");
                }
                foreach (var header in response.Content.Headers)
                {
                    sbHeaders.AppendLine($"{header.Key}: {string.Join(", ", header.Value)}");
                }
                RespHeadersBox.Text = sbHeaders.ToString();

                string responseBody = await response.Content.ReadAsStringAsync();
                if (responseBody.Length > 100000)
                {
                    RespBodyBox.Text = responseBody.Substring(0, 100000) + "\n\n... [TRUNCATED - RESPONSE TOO LARGE] ...";
                }
                else
                {
                    RespBodyBox.Text = responseBody;
                }
            }
            catch (Exception ex)
            {
                sw.Stop();
                StatusText.Text = "ERROR";
                StatusText.SetResourceReference(TextBlock.ForegroundProperty, "CriticalBrush");
                RespBodyBox.Text = ex.Message;
            }
            finally
            {
                SendBtn.IsEnabled = true;
                SendBtn.Content = "SEND REQUEST";
            }
        }

        private void BtnCopyCurl_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedFinding == null) return;
            try
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("# HackingCube 5.0 — Auto-Generated cURL PoC");
                sb.AppendLine($"# Finding: {_selectedFinding.Title}");
                sb.AppendLine($"# Severity: {_selectedFinding.Severity} | CVSS: {_selectedFinding.CvssScore:F1} | {_selectedFinding.CweId}");
                sb.AppendLine();

                string method = string.IsNullOrWhiteSpace(_selectedFinding.HttpMethod) ? "GET" : _selectedFinding.HttpMethod.ToUpper();
                string url = ResolveFindingUrl(_selectedFinding.AffectedPath);

                sb.Append($"curl -X {method}");
                sb.Append($" \"{url}\"");
                sb.Append(" -H \"User-Agent: HackingCube/5.0 Security PoC\"");
                sb.Append(" -H \"Accept: */*\"");

                if (!string.IsNullOrWhiteSpace(_selectedFinding.VulnerableParameter))
                    sb.Append($" # Vulnerable param: {_selectedFinding.VulnerableParameter}");

                if (_selectedFinding.Category == desktop_csharp.Core.VulnCategory.SqlInjection ||
                    _selectedFinding.Category == desktop_csharp.Core.VulnCategory.CrossSiteScripting ||
                    _selectedFinding.Category == desktop_csharp.Core.VulnCategory.LocalFileInclusion)
                {
                    sb.AppendLine();
                    sb.AppendLine("# Tip: Use -v flag to see full response headers");
                    sb.AppendLine($"# curl -v -X {method} \"{url}\"");
                }

                SafeSetClipboard(sb.ToString());
                BtnCopyCurl.Content = "✅ Copied!";
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                timer.Tick += (s, ev) => { BtnCopyCurl.Content = "📋 Copy cURL"; timer.Stop(); };
                timer.Start();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Copy failed: {ex.Message}", "Error");
            }
        }

        private void BtnCopyPython_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedFinding == null) return;
            try
            {
                string method = string.IsNullOrWhiteSpace(_selectedFinding.HttpMethod) ? "GET" : _selectedFinding.HttpMethod.ToUpper();
                string url = ResolveFindingUrl(_selectedFinding.AffectedPath);

                var sb = new System.Text.StringBuilder();
                sb.AppendLine("#!/usr/bin/env python3");
                sb.AppendLine("\"\"\"");
                sb.AppendLine($"HackingCube 5.0 — Auto-Generated Python PoC");
                sb.AppendLine($"Finding   : {_selectedFinding.Title}");
                sb.AppendLine($"Severity  : {_selectedFinding.Severity}");
                sb.AppendLine($"CVSS      : {_selectedFinding.CvssScore:F1}");
                sb.AppendLine($"CWE       : {_selectedFinding.CweId}");
                sb.AppendLine($"Path      : {_selectedFinding.AffectedPath}");
                if (!string.IsNullOrWhiteSpace(_selectedFinding.VulnerableParameter))
                    sb.AppendLine($"Param     : {_selectedFinding.VulnerableParameter}");
                sb.AppendLine("\"\"\"");
                sb.AppendLine();
                sb.AppendLine("import requests");
                sb.AppendLine("import sys");
                sb.AppendLine();
                sb.AppendLine($"TARGET = \"{url}\"");
                sb.AppendLine();
                sb.AppendLine("HEADERS = {");
                sb.AppendLine("    \"User-Agent\": \"HackingCube/5.0 Security PoC\",");
                sb.AppendLine("    \"Accept\": \"*/*\",");
                if (_selectedFinding.Category == desktop_csharp.Core.VulnCategory.JwtVulnerability)
                {
                    sb.AppendLine("    # alg:none JWT bypass — no signature needed");
                    sb.AppendLine("    \"Authorization\": \"Bearer eyJhbGciOiJub25lIiwidHlwIjoiSldUIn0.eyJzdWIiOiJhZG1pbiIsInJvbGUiOiJhZG1pbmlzdHJhdG9yIn0.\",");
                }
                sb.AppendLine("}");
                sb.AppendLine();
                sb.AppendLine("def run_poc():");
                sb.AppendLine($"    print(f\"[*] Testing: {{TARGET}}\")");
                sb.AppendLine($"    resp = requests.{method.ToLower()}(TARGET, headers=HEADERS, verify=False, allow_redirects=False, timeout=15)");
                sb.AppendLine($"    print(f\"[*] Status  : {{resp.status_code}}\")");
                sb.AppendLine($"    print(f\"[*] Length  : {{len(resp.text)}} bytes\")");
                sb.AppendLine();

                // Category-specific checks
                if (_selectedFinding.Category == desktop_csharp.Core.VulnCategory.SqlInjection)
                {
                    sb.AppendLine("    # Check for SQL error indicators");
                    sb.AppendLine("    sql_errors = ['sql', 'mysql', 'sqlite', 'syntax error', 'ORA-', 'SQLSTATE']");
                    sb.AppendLine("    if any(e.lower() in resp.text.lower() for e in sql_errors):");
                    sb.AppendLine("        print(\"[!] VULNERABLE: SQL error detected in response!\")");
                    sb.AppendLine("    else:");
                    sb.AppendLine("        print(\"[-] No SQL error indicators found.\")");
                }
                else if (_selectedFinding.Category == desktop_csharp.Core.VulnCategory.CrossSiteScripting)
                {
                    sb.AppendLine("    # Check for XSS payload reflection");
                    sb.AppendLine("    xss_indicators = ['<script', 'alert(', 'onerror=', 'onload=']");
                    sb.AppendLine("    if any(x.lower() in resp.text.lower() for x in xss_indicators):");
                    sb.AppendLine("        print(\"[!] VULNERABLE: XSS payload reflected in response!\")");
                    sb.AppendLine("    else:");
                    sb.AppendLine("        print(\"[-] XSS payload not reflected.\")");
                }
                else
                {
                    sb.AppendLine($"    # {_selectedFinding.Title}");
                    sb.AppendLine("    if resp.status_code == 200:");
                    sb.AppendLine("        print(\"[!] Endpoint accessible — review response manually.\")");
                    sb.AppendLine("    print(resp.text[:500])");
                }

                sb.AppendLine();
                sb.AppendLine("if __name__ == \"__main__\":");
                sb.AppendLine("    import urllib3");
                sb.AppendLine("    urllib3.disable_warnings()");
                sb.AppendLine("    run_poc()");

                SafeSetClipboard(sb.ToString());
                BtnCopyPython.Content = "✅ Copied!";
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                timer.Tick += (s, ev) => { BtnCopyPython.Content = "🐍 Python PoC"; timer.Stop(); };
                timer.Start();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Copy failed: {ex.Message}", "Error");
            }
        }

        private static void SafeSetClipboard(string text)
        {
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    Clipboard.SetDataObject(text, true);
                    return;
                }
                catch (System.Runtime.InteropServices.COMException)
                {
                    System.Threading.Thread.Sleep(30);
                }
                catch
                {
                    break;
                }
            }
        }

        private void SendToIntruderBtn_Click(object sender, RoutedEventArgs e)
        {
            string url = UrlTextBox.Text.Trim();
            string method = ((ComboBoxItem)MethodCombo.SelectedItem).Content.ToString() ?? "GET";
            string headers = HeadersTextBox.Text;
            string body = BodyTextBox.Text;

            if (Application.Current.MainWindow is MainWindow mw)
            {
                mw.OpenIntruderWithRequest(method, url, headers, body);
            }
        }
    }
}
