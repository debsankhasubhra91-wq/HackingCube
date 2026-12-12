using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using desktop_csharp.Core;
using desktop_csharp.Services;

namespace desktop_csharp.LinuxApp.Views
{
    public class ComplianceReqVm
    {
        public string Standard { get; set; } = "";
        public string SectionId { get; set; } = "";
        public string Title { get; set; } = "";
        public string FindingsSummary { get; set; } = "";
        public string StatusText { get; set; } = "";
        public IBrush StatusBrush { get; set; } = Brushes.Gray;
    }

    public partial class ComplianceView : UserControl
    {
        private readonly ComplianceEngine _engine = new();
        private string _targetUrl = "https://target.local";
        private List<VulnerabilityReport> _findings = new();
        private SslReport? _ssl;
        private HeaderReport? _headers;

        public ComplianceView()
        {
            InitializeComponent();
            RefreshDisplay();
        }

        public void SetAuditData(string targetUrl, List<VulnerabilityReport> findings, SslReport? ssl = null, HeaderReport? headers = null)
        {
            _targetUrl = string.IsNullOrWhiteSpace(targetUrl) ? "https://target.local" : targetUrl;
            _findings = findings ?? new List<VulnerabilityReport>();
            _ssl = ssl;
            _headers = headers;
            RefreshDisplay();
        }

        private void BtnReevaluate_Click(object? sender, RoutedEventArgs e) => RefreshDisplay();

        private async void BtnExportPdf_Click(object? sender, RoutedEventArgs e)
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null) return;

            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export Compliance Report",
                SuggestedFileName = $"compliance_report_{DateTime.Now:yyyyMMdd_HHmmss}.pdf",
                DefaultExtension = "pdf"
            });
            if (file == null) return;

            try
            {
                var audit = _engine.EvaluateCompliance(_targetUrl, _findings, _ssl, _headers);
                await PdfReportExporter.ExportComplianceAsync(audit, file.Path.LocalPath);
                if (topLevel is Window w)
                    await DialogHelper.ShowMessageAsync(w, "Compliance PDF Export", $"Compliance report saved to:\n{file.Path.LocalPath}");
            }
            catch (Exception ex)
            {
                if (topLevel is Window w)
                    await DialogHelper.ShowMessageAsync(w, "Export Error", ex.Message);
            }
        }

        private void RefreshDisplay()
        {
            var audit = _engine.EvaluateCompliance(_targetUrl, _findings, _ssl, _headers);
            TxtOverallScore.Text = $"COMPLIANCE SCORECARD — Grade {audit.Grade} ({audit.OverallComplianceScore}%)";
            TxtTargetSummary.Text = $"Target: {_targetUrl} | Open Findings Evaluated: {_findings.Count(f => f.Status == FindingStatus.Open)}";

            CardsGrid.Children.Clear();
            var reqVms = new List<ComplianceReqVm>();

            foreach (var fw in audit.Frameworks)
            {
                IBrush statusBrush = fw.OverallStatus switch
                {
                    ComplianceStatus.Pass => Application.Current?.Resources["SuccessBrush"] as IBrush ?? Brushes.Green,
                    ComplianceStatus.ConditionalPass => Application.Current?.Resources["HighBrush"] as IBrush ?? Brushes.Orange,
                    _ => Application.Current?.Resources["CriticalBrush"] as IBrush ?? Brushes.Red
                };

                CardsGrid.Children.Add(new Border
                {
                    Classes = { "GlassPanel" },
                    Padding = new Thickness(12, 10),
                    Margin = new Thickness(4),
                    Child = new StackPanel
                    {
                        Spacing = 4,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = $"{fw.FrameworkName} ({fw.Version})",
                                FontSize = 12, FontWeight = FontWeight.Bold,
                                Foreground = Application.Current?.Resources["TextPrimary"] as IBrush ?? Brushes.White
                            },
                            new TextBlock
                            {
                                Text = $"{fw.OverallStatus.ToString().ToUpperInvariant()} — {fw.ScorePercent}%",
                                FontSize = 13, FontWeight = FontWeight.Bold,
                                Foreground = statusBrush
                            },
                            new TextBlock
                            {
                                Text = $"{fw.PassedRequirements}/{fw.TotalRequirements} controls passed",
                                FontSize = 11,
                                Foreground = Application.Current?.Resources["TextMuted"] as IBrush ?? Brushes.Gray
                            }
                        }
                    }
                });

                foreach (var r in fw.Requirements)
                {
                    IBrush rb = r.Status switch
                    {
                        ComplianceStatus.Pass => Application.Current?.Resources["SuccessBrush"] as IBrush ?? Brushes.Green,
                        ComplianceStatus.ConditionalPass => Application.Current?.Resources["HighBrush"] as IBrush ?? Brushes.Orange,
                        _ => Application.Current?.Resources["CriticalBrush"] as IBrush ?? Brushes.Red
                    };
                    reqVms.Add(new ComplianceReqVm
                    {
                        Standard = r.Standard,
                        SectionId = r.SectionId,
                        Title = r.Title,
                        FindingsSummary = r.FindingsSummary,
                        StatusText = r.Status.ToString().ToUpperInvariant(),
                        StatusBrush = rb
                    });
                }
            }

            ReqsList.ItemsSource = reqVms;
        }
    }
}
