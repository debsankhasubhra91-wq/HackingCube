using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using desktop_csharp.Core;
using desktop_csharp.Services;

namespace desktop_csharp.Pages
{
    public partial class CompliancePage : Page
    {
        private readonly ComplianceEngine _engine = new();
        private List<VulnerabilityReport> _findings = new();
        private List<VulnerabilityReport> _lastFindings = new();
        private SslReport? _sslReport;
        private HeaderReport? _headerReport;
        private string _targetUrl = "https://target.local";

        public CompliancePage()
        {
            InitializeComponent();
            RefreshDisplay();
        }

        public void SetAuditData(string targetUrl, List<VulnerabilityReport> findings, SslReport? ssl = null, HeaderReport? headers = null)
        {
            _targetUrl = targetUrl;
            _lastFindings = findings ?? new List<VulnerabilityReport>();
            _findings = _lastFindings;
            _sslReport = ssl;
            _headerReport = headers;
            RefreshDisplay();
        }

        private void ReevaluateBtn_Click(object sender, RoutedEventArgs e)
        {
            RefreshDisplay();
        }

        private void BtnExportCompliancePdf_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export Compliance Report",
                Filter = "PDF files (*.pdf)|*.pdf",
                FileName = $"compliance_report_{DateTime.Now:yyyyMMdd_HHmmss}.pdf"
            };
            if (dlg.ShowDialog() != true) return;

            try
            {
                var audit = _engine.EvaluateCompliance(_targetUrl, _lastFindings, _sslReport, _headerReport);
                _ = PdfReportExporter.ExportComplianceAsync(audit, dlg.FileName)
                    .ContinueWith(t =>
                    {
                        Dispatcher.Invoke(() =>
                            CustomMessageBox.Show(
                                t.IsFaulted ? $"Export failed: {t.Exception?.GetBaseException().Message}" : $"Compliance report saved to:\n{dlg.FileName}",
                                "Compliance PDF Export",
                                MessageBoxButton.OK,
                                t.IsFaulted ? MessageBoxImage.Error : MessageBoxImage.Information));
                    });
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show($"Export error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void RefreshDisplay()
        {
            var audit = _engine.EvaluateCompliance(_targetUrl, _lastFindings, _sslReport, _headerReport);

            var pci = audit.Frameworks.FirstOrDefault(f => f.FrameworkName == "PCI-DSS");
            var hipaa = audit.Frameworks.FirstOrDefault(f => f.FrameworkName == "HIPAA Security Rule");
            var owasp = audit.Frameworks.FirstOrDefault(f => f.FrameworkName == "OWASP Top 10");
            var cis = audit.Frameworks.FirstOrDefault(f => f.FrameworkName == "CIS Benchmarks");

            if (pci != null)
            {
                PciStatusText.Text = pci.OverallStatus.ToString().ToUpperInvariant();
                PciScoreText.Text = $"{pci.ScorePercent}% Compliance Score ({pci.PassedRequirements}/{pci.TotalRequirements} Req)";
                SetStatusColor(PciStatusText, pci.OverallStatus);
            }

            if (hipaa != null)
            {
                HipaaStatusText.Text = hipaa.OverallStatus.ToString().ToUpperInvariant();
                HipaaScoreText.Text = $"{hipaa.ScorePercent}% Compliance Score ({hipaa.PassedRequirements}/{hipaa.TotalRequirements} Req)";
                SetStatusColor(HipaaStatusText, hipaa.OverallStatus);
            }

            if (owasp != null)
            {
                OwaspStatusText.Text = owasp.OverallStatus.ToString().ToUpperInvariant();
                OwaspScoreText.Text = $"{owasp.ScorePercent}% Readiness ({owasp.PassedRequirements}/{owasp.TotalRequirements} Req)";
                SetStatusColor(OwaspStatusText, owasp.OverallStatus);
            }

            if (cis != null)
            {
                CisStatusText.Text = cis.OverallStatus.ToString().ToUpperInvariant();
                CisScoreText.Text = $"{cis.ScorePercent}% ({cis.PassedRequirements}/{cis.TotalRequirements} Req) | Global: {audit.Grade} ({audit.OverallComplianceScore}%)";
                SetStatusColor(CisStatusText, cis.OverallStatus);
            }

            var allReqs = audit.Frameworks.SelectMany(f => f.Requirements).ToList();
            RequirementsGrid.ItemsSource = allReqs;
        }

        private void SetStatusColor(TextBlock textBlock, ComplianceStatus status)
        {
            string key = status switch
            {
                ComplianceStatus.Pass => "SuccessBrush",
                ComplianceStatus.ConditionalPass => "HighBrush",
                _ => "CriticalBrush"
            };
            textBlock.SetResourceReference(TextBlock.ForegroundProperty, key);
        }
    }
}
