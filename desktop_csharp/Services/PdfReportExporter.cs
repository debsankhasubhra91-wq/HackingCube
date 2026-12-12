using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using desktop_csharp.Core;

namespace desktop_csharp.Services
{
    public static class PdfReportExporter
    {
        private const string CBg     = "0f1923";
        private const string CAcc    = "00a8cc";
        private const string CCrit   = "ff3366";
        private const string CHigh   = "ff9900";
        private const string CMed    = "e6b800";
        private const string CLow    = "007a99";
        private const string CInfo   = "888888";
        private const string CMuted  = "667788";
        private const string CGreen  = "2ecc71";
        private const string CRowAlt = "f5f8fa";

        static PdfReportExporter()
        {
            QuestPDF.Settings.License = LicenseType.Community;
            if (!OperatingSystem.IsWindows())
                QuestPDF.Settings.CheckIfAllTextGlyphsAreAvailable = false;
        }

        private static string PdfFont => OperatingSystem.IsWindows() ? "Arial" : Fonts.Lato;

        private static string H(string c) => "#" + c;

        public static void GeneratePdfReport(
            string outputPath,
            ScanTarget target,
            ScanConfiguration? config,
            List<VulnerabilityReport> findings,
            TechStack? techStack,
            SslReport? sslReport,
            HeaderReport? headerReport,
            List<OastInteraction>? oastInteractions,
            List<string>? discoveredUrls,
            TimeSpan scanDuration,
            int requestCount)
        {
            var safeOast = oastInteractions ?? new List<OastInteraction>();
            var safeUrls = discoveredUrls ?? new List<string>();
            var safeFindings = findings ?? new List<VulnerabilityReport>();
            var dir = System.IO.Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);

            var open = safeFindings.Where(f => f.Status == FindingStatus.Open).ToList();
            int crit = open.Count(f => f.Severity == SeverityLevel.Critical);
            int high = open.Count(f => f.Severity == SeverityLevel.High);
            int med  = open.Count(f => f.Severity == SeverityLevel.Medium);
            int low  = open.Count(f => f.Severity == SeverityLevel.Low);
            int info = open.Count(f => f.Severity == SeverityLevel.Info);

            Document.Create(c => c.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.MarginHorizontal(36);
                page.MarginVertical(28);
                page.DefaultTextStyle(t => t.FontFamily(PdfFont).FontSize(10));

                page.Content().Column(col =>
                {
                    col.Item().Background(H(CBg)).Padding(22).Column(hdr =>
                    {
                        hdr.Item().Text("HackingCube 5.0  -  Security Audit Report")
                            .FontSize(20).Bold().FontColor(H(CAcc));
                        hdr.Item().PaddingTop(8).Row(r =>
                        {
                            KV(r.RelativeItem(), "Target",   target.BaseUrl, "ffffff");
                            KV(r.RelativeItem(), "Date",     DateTime.Now.ToString("yyyy-MM-dd HH:mm"), "ffffff");
                            KV(r.RelativeItem(), "Duration", scanDuration.TotalSeconds.ToString("F0") + "s", "ffffff");
                            KV(r.RelativeItem(), "Requests", requestCount.ToString("N0"), "ffffff");
                        });
                    });

                    col.Item().PaddingTop(18).Text("Executive Summary").FontSize(14).Bold();
                    col.Item().PaddingBottom(6).BorderBottom(2).BorderColor(H(CAcc));
                    col.Item().PaddingTop(10).Row(r =>
                    {
                        SevCard(r.RelativeItem(), "CRITICAL", crit, CCrit);
                        r.ConstantItem(6);
                        SevCard(r.RelativeItem(), "HIGH",     high, CHigh);
                        r.ConstantItem(6);
                        SevCard(r.RelativeItem(), "MEDIUM",   med,  CMed);
                        r.ConstantItem(6);
                        SevCard(r.RelativeItem(), "LOW",      low,  CLow);
                        r.ConstantItem(6);
                        SevCard(r.RelativeItem(), "INFO",     info, CInfo);
                    });

                    col.Item().PaddingTop(12).Background(H(CRowAlt)).Padding(10).Row(r =>
                    {
                        KV(r.RelativeItem(), "URLs Crawled",   safeUrls.Count.ToString());
                        KV(r.RelativeItem(), "Profile",        config?.Profile.ToString() ?? "Standard");
                        KV(r.RelativeItem(), "Anonymous Mode", config?.AnonymousMode == true ? "On" : "Off");
                        KV(r.RelativeItem(), "OAST Callbacks", safeOast.Count.ToString());
                    });

                    if (techStack != null)
                    {
                        col.Item().Background("eef3f8").PaddingHorizontal(10).PaddingVertical(6).Row(r =>
                        {
                            KV(r.RelativeItem(), "Server",  techStack.WebServer ?? "Unknown");
                            KV(r.RelativeItem(), "Backend", techStack.BackendFramework ?? "Unknown");
                            KV(r.RelativeItem(), "CMS",     techStack.Cms ?? "None");
                            KV(r.RelativeItem(), "JS Fw.",  techStack.JsFrameworks.Count > 0
                                ? string.Join(", ", techStack.JsFrameworks) : "None");
                        });
                    }

                    col.Item().PaddingTop(22).Text("Vulnerability Findings").FontSize(14).Bold();
                    col.Item().PaddingBottom(6).BorderBottom(2).BorderColor(H(CAcc));

                    if (open.Count == 0)
                    {
                        col.Item().PaddingTop(10).Background("eafaf1").Padding(14).Column(c2 =>
                        {
                            c2.Item().Text("No open vulnerabilities detected.").Bold().FontSize(12).FontColor(H(CGreen));
                            c2.Item().PaddingTop(4).Text("The scan completed without finding any security issues.").FontSize(10);
                        });
                    }
                    else
                    {
                        col.Item().PaddingTop(8).Table(tbl =>
                        {
                            tbl.ColumnsDefinition(cd =>
                            {
                                cd.ConstantColumn(22);
                                cd.ConstantColumn(58);
                                cd.RelativeColumn(3);
                                cd.RelativeColumn(2);
                                cd.ConstantColumn(36);
                            });
                            tbl.Header(h =>
                            {
                                foreach (var lbl in new[] { "#", "SEVERITY", "FINDING", "PATH", "CVSS" })
                                    h.Cell().Background(H(CBg)).Padding(5).AlignCenter()
                                        .Text(lbl).FontSize(8).Bold().FontColor("ffffff");
                            });
                            for (int i = 0; i < open.Count; i++)
                            {
                                var f  = open[i];
                                var bg = i % 2 == 0 ? "ffffff" : CRowAlt;
                                tbl.Cell().Background(H(bg)).Padding(4).Text((i + 1).ToString()).FontSize(9);
                                tbl.Cell().Background(H(bg)).Padding(3).AlignCenter()
                                    .Text(f.Severity.ToString().ToUpper()).Bold().FontSize(8)
                                    .FontColor(H(SevCol(f.Severity)));
                                tbl.Cell().Background(H(bg)).Padding(4).Text(f.Title).FontSize(9);
                                tbl.Cell().Background(H(bg)).Padding(4).Text(Trunc(f.AffectedPath, 55)).FontSize(8).FontColor(H(CMuted));
                                tbl.Cell().Background(H(bg)).Padding(4).AlignCenter()
                                    .Text(f.CvssScore > 0 ? f.CvssScore.ToString("F1") : "N/A").Bold().FontSize(9);
                            }
                        });

                        col.Item().PaddingTop(24).Text("Detailed Findings").FontSize(14).Bold();
                        col.Item().PaddingBottom(8).BorderBottom(2).BorderColor(H(CAcc));

                        foreach (var f in open)
                        {
                            col.Item().PaddingTop(10).Border(1).BorderColor("dde3ea").Column(card =>
                            {
                                card.Item().Background(H(SevCol(f.Severity))).Padding(8).Row(r =>
                                {
                                    r.RelativeItem().Text("[" + f.Severity.ToString().ToUpper() + "]  " + f.Title)
                                        .Bold().FontColor("ffffff").FontSize(10);
                                    if (!string.IsNullOrEmpty(f.CweId))
                                        r.AutoItem().AlignRight().Text(f.CweId).FontSize(8).FontColor("ffffff").Italic();
                                });
                                card.Item().Padding(10).Column(det =>
                                {
                                    det.Item().Row(r =>
                                    {
                                        KV(r.RelativeItem(), "CVSS",      f.CvssScore > 0 ? f.CvssScore.ToString("F1") : "N/A");
                                        KV(r.RelativeItem(), "Category",  CatName(f.Category));
                                        KV(r.RelativeItem(), "Method",    string.IsNullOrEmpty(f.HttpMethod) ? "GET" : f.HttpMethod);
                                        KV(r.RelativeItem(), "Parameter", string.IsNullOrEmpty(f.VulnerableParameter) ? "-" : f.VulnerableParameter);
                                    });
                                    det.Item().PaddingTop(6).Text("Path").Bold().FontSize(8).FontColor(H(CMuted));
                                    det.Item().Background(H(CRowAlt)).Padding(5).Text(f.AffectedPath).FontSize(8);
                                    if (!string.IsNullOrEmpty(f.Description))
                                    {
                                        det.Item().PaddingTop(6).Text("Description").Bold().FontSize(8).FontColor(H(CMuted));
                                        det.Item().Text(f.Description).FontSize(9);
                                    }
                                    if (!string.IsNullOrEmpty(f.Evidence))
                                    {
                                        det.Item().PaddingTop(6).Text("Evidence").Bold().FontSize(8).FontColor(H(CMuted));
                                        det.Item().Background("fff8e6").Padding(5).Text(Trunc(f.Evidence, 350)).FontSize(8);
                                    }
                                    if (!string.IsNullOrEmpty(f.Remediation))
                                    {
                                        det.Item().PaddingTop(6).Text("Remediation").Bold().FontSize(8).FontColor(H(CMuted));
                                        det.Item().Background("eafaf1").Padding(5).Text(f.Remediation).FontSize(9);
                                    }
                                });
                            });
                        }
                    }

                    if (sslReport != null)
                    {
                        col.Item().PaddingTop(22).Text("SSL / TLS Analysis").FontSize(14).Bold();
                        col.Item().PaddingBottom(6).BorderBottom(2).BorderColor(H(CAcc));
                        col.Item().PaddingTop(8).Background(H(CRowAlt)).Padding(10).Column(ssl =>
                        {
                            ssl.Item().Row(r =>
                            {
                                KV(r.RelativeItem(), "Protocol",    sslReport.Protocol ?? "N/A");
                                KV(r.RelativeItem(), "TLS 1.3",     sslReport.SupportsTls13 ? "Supported" : "Not supported");
                                KV(r.RelativeItem(), "HSTS",        sslReport.HasHsts ? "Enabled" : "Missing");
                                KV(r.RelativeItem(), "Self-signed", sslReport.IsSelfSigned ? "Yes" : "No");
                                KV(r.RelativeItem(), "Expires",     sslReport.CertExpiry.Year > 2000
                                    ? sslReport.CertExpiry.ToString("yyyy-MM-dd") : "N/A");
                            });
                            if (sslReport.Warnings.Count > 0)
                            {
                                ssl.Item().PaddingTop(8).Text("Warnings").Bold().FontSize(8).FontColor(H(CMuted));
                                foreach (var w in sslReport.Warnings)
                                    ssl.Item().Text("  " + w).FontSize(9).FontColor(H(CHigh));
                            }
                        });
                    }

                    if (headerReport != null && headerReport.MissingHeaders.Count > 0)
                    {
                        col.Item().PaddingTop(22).Text("HTTP Security Headers").FontSize(14).Bold();
                        col.Item().PaddingBottom(6).BorderBottom(2).BorderColor(H(CAcc));
                        col.Item().PaddingTop(8).Background(H(CRowAlt)).Padding(10).Column(hdr2 =>
                        {
                            hdr2.Item().Text("Header Security Score: " + headerReport.Score + " / 100").Bold().FontSize(11);
                            hdr2.Item().PaddingTop(8).Text("Missing Security Headers").Bold().FontSize(8).FontColor(H(CMuted));
                            foreach (var h in headerReport.MissingHeaders)
                                hdr2.Item().PaddingTop(2).Text("  * " + h).FontSize(9).FontColor(H(CCrit));
                        });
                    }

                    col.Item().PaddingTop(20).BorderTop(1).BorderColor("dde3ea").PaddingTop(8).Row(r =>
                    {
                        r.RelativeItem().Text("HackingCube 5.0  -  For authorized security testing only")
                            .FontSize(8).FontColor(H(CMuted)).Italic();
                        r.AutoItem().Text("Generated " + DateTime.Now.ToString("yyyy-MM-dd"))
                            .FontSize(8).FontColor(H(CMuted)).Italic();
                    });
                });
            })).GeneratePdf(outputPath);
        }

        public static void GenerateCompliancePdfReport(string outputPath, GlobalComplianceAudit audit)
        {
            var dir = System.IO.Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);

            Document.Create(c => c.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.MarginHorizontal(36);
                page.MarginVertical(28);
                page.DefaultTextStyle(t => t.FontFamily(PdfFont).FontSize(10));

                page.Content().Column(col =>
                {
                    col.Item().Background(H(CBg)).Padding(22).Column(hdr =>
                    {
                        hdr.Item().Text("HackingCube 5.0  -  Compliance Audit Report")
                            .FontSize(20).Bold().FontColor(H(CAcc));
                        hdr.Item().PaddingTop(8).Row(r =>
                        {
                            KV(r.RelativeItem(), "Target", string.IsNullOrEmpty(audit.TargetUrl) ? "N/A" : audit.TargetUrl, "ffffff");
                            KV(r.RelativeItem(), "Date", audit.AuditDate.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), "ffffff");
                            KV(r.RelativeItem(), "Overall Score", $"{audit.OverallComplianceScore}%", "ffffff");
                            KV(r.RelativeItem(), "Grade", audit.Grade, "ffffff");
                        });
                    });

                    col.Item().PaddingTop(18).Text("Framework Summary").FontSize(14).Bold();
                    col.Item().PaddingBottom(6).BorderBottom(2).BorderColor(H(CAcc));

                    foreach (var fw in audit.Frameworks)
                    {
                        string fwCol = fw.ScorePercent >= 80 ? CGreen : fw.ScorePercent >= 50 ? CHigh : CCrit;
                        col.Item().PaddingTop(10).Border(1).BorderColor("dde3ea").Column(card =>
                        {
                            card.Item().Background(H(CBg)).Padding(8).Row(r =>
                            {
                                r.RelativeItem().Text($"{fw.FrameworkName} ({fw.Version})")
                                    .Bold().FontColor("ffffff").FontSize(11);
                                r.AutoItem().Text($"{fw.ScorePercent}%  ({fw.PassedRequirements}/{fw.TotalRequirements} Passed)")
                                    .Bold().FontColor(H(fwCol)).FontSize(10);
                            });

                            card.Item().Padding(8).Table(tbl =>
                            {
                                tbl.ColumnsDefinition(cd =>
                                {
                                    cd.ConstantColumn(75);
                                    cd.RelativeColumn(2);
                                    cd.ConstantColumn(75);
                                    cd.RelativeColumn(3);
                                });
                                tbl.Header(h =>
                                {
                                    foreach (var lbl in new[] { "CLAUSE", "REQUIREMENT", "STATUS", "SUMMARY" })
                                        h.Cell().Background(H(CRowAlt)).Padding(4)
                                            .Text(lbl).FontSize(8).Bold().FontColor(H(CMuted));
                                });

                                foreach (var req in fw.Requirements)
                                {
                                    string sCol = req.Status == ComplianceStatus.Pass ? CGreen
                                        : req.Status == ComplianceStatus.ConditionalPass ? CHigh : CCrit;
                                    tbl.Cell().Padding(4).Text(req.SectionId).FontSize(8).Bold();
                                    tbl.Cell().Padding(4).Text(req.Title).FontSize(8);
                                    tbl.Cell().Padding(4).Text(req.Status.ToString().ToUpperInvariant()).FontSize(8).Bold().FontColor(H(sCol));
                                    tbl.Cell().Padding(4).Text(req.FindingsSummary).FontSize(8).FontColor(H(CMuted));
                                }
                            });
                        });
                    }

                    col.Item().PaddingTop(20).BorderTop(1).BorderColor("dde3ea").PaddingTop(8).Row(r =>
                    {
                        r.RelativeItem().Text("HackingCube 5.0  -  Compliance & Governance Audit")
                            .FontSize(8).FontColor(H(CMuted)).Italic();
                        r.AutoItem().Text("Generated " + DateTime.Now.ToString("yyyy-MM-dd"))
                            .FontSize(8).FontColor(H(CMuted)).Italic();
                    });
                });
            })).GeneratePdf(outputPath);
        }

        public static Task ExportComplianceAsync(GlobalComplianceAudit audit, string outputPath)
            => Task.Run(() => GenerateCompliancePdfReport(outputPath, audit));

        public static Task ExportAsync(
            List<VulnerabilityReport> findings,
            SslReport? sslReport,
            HeaderReport? headerReport,
            ScanTarget target,
            string outputPath)
        {
            return Task.Run(() =>
            {
                GeneratePdfReport(
                    outputPath: outputPath,
                    target: target,
                    config: null,
                    findings: findings ?? new List<VulnerabilityReport>(),
                    techStack: null,
                    sslReport: sslReport,
                    headerReport: headerReport,
                    oastInteractions: new List<OastInteraction>(),
                    discoveredUrls: new List<string>(),
                    scanDuration: TimeSpan.Zero,
                    requestCount: 0);
            });
        }

        public static Task ExportAsync(
            string outputPath,
            ScanTarget target,
            ScanConfiguration? config,
            List<VulnerabilityReport> findings,
            TechStack? techStack,
            SslReport? sslReport,
            HeaderReport? headerReport,
            List<OastInteraction> oastInteractions,
            List<string> discoveredUrls,
            TimeSpan scanDuration,
            int requestCount)
        {
            return Task.Run(() =>
            {
                GeneratePdfReport(
                    outputPath,
                    target,
                    config,
                    findings ?? new List<VulnerabilityReport>(),
                    techStack,
                    sslReport,
                    headerReport,
                    oastInteractions,
                    discoveredUrls,
                    scanDuration,
                    requestCount);
            });
        }

        private static void SevCard(IContainer c, string label, int count, string color) =>
            c.Background(H(color)).Padding(10).Column(col =>
            {
                col.Item().AlignCenter().Text(count.ToString()).FontSize(26).Bold().FontColor("ffffff");
                col.Item().AlignCenter().Text(label).FontSize(7).Bold().FontColor("ffffff");
            });

        private static void KV(IContainer c, string key, string val, string valCol = "1a1a2e") =>
            c.Column(col =>
            {
                col.Item().Text(key).FontSize(7).FontColor(H(CMuted));
                col.Item().Text(val).FontSize(9).Bold().FontColor(H(valCol));
            });

        private static string SevCol(SeverityLevel s) => s switch
        {
            SeverityLevel.Critical => CCrit,
            SeverityLevel.High     => CHigh,
            SeverityLevel.Medium   => CMed,
            SeverityLevel.Low      => CLow,
            _                      => CInfo
        };

        private static string CatName(VulnCategory c) => c switch
        {
            VulnCategory.SqlInjection              => "SQL Injection",
            VulnCategory.NoSqlInjection            => "NoSQL Injection",
            VulnCategory.CrossSiteScripting        => "XSS",
            VulnCategory.BrokenAccessControl       => "Broken Access",
            VulnCategory.SecurityMisconfiguration  => "Misconfiguration",
            VulnCategory.WeakHeaders               => "Weak Headers",
            VulnCategory.ServerSideRequestForgery  => "SSRF",
            VulnCategory.BrokenAuthentication      => "Broken Auth",
            VulnCategory.SensitiveDataExposure     => "Data Exposure",
            VulnCategory.InformationDisclosure     => "Info Disclosure",
            VulnCategory.LocalFileInclusion        => "Path Traversal / LFI",
            VulnCategory.CrossSiteRequestForgery   => "CSRF",
            VulnCategory.OpenRedirect              => "Open Redirect",
            VulnCategory.CorsMisconfiguration      => "CORS Misconfig",
            VulnCategory.HttpMethodTampering       => "HTTP Method Tampering",
            VulnCategory.JwtVulnerability          => "JWT Vulnerability",
            VulnCategory.GraphQL                   => "GraphQL",
            VulnCategory.SubdomainTakeover         => "Subdomain Takeover",
            _                                      => c.ToString()
        };

        private static string Trunc(string? s, int max)
        {
            if (s == null) return string.Empty;
            return s.Length <= max ? s : s[..max] + "...";
        }
    }
}
