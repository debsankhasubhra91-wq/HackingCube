using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using desktop_csharp.Core;

namespace desktop_csharp.Services
{
    public static class CliScanRunner
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AllocConsole();

        private const int ATTACH_PARENT_PROCESS = -1;

        public static async Task<int> RunAsync(string[] args)
        {
            // Attach to calling shell console on Windows
            if (OperatingSystem.IsWindows())
            {
                if (!AttachConsole(ATTACH_PARENT_PROCESS))
                {
                    AllocConsole();
                }
            }

            Console.WriteLine();
            Console.WriteLine("╔══════════════════════════════════════════════════════════════════╗");
            Console.WriteLine("║        HACKINGCUBE 5.0 — DEVSECOPS AUTOMATION CLI ENGINE         ║");
            Console.WriteLine("║      Department of Computer Applications, ICFAI University       ║");
            Console.WriteLine("╚══════════════════════════════════════════════════════════════════╝");
            Console.WriteLine();

            string targetUrl = "";
            string profileStr = "owasp";
            string failOnSeverity = "high";
            bool deepScan = false;
            bool comprehensive = false;
            string outputJsonPath = "";
            string outputSarifPath = "";
            string outputPdfPath = "";
            int timeoutSec = 15;

            bool showHelp = false;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i].ToLowerInvariant();
                if (arg == "--help" || arg == "-h") showHelp = true;
                else if ((arg == "--target" || arg == "-t") && i + 1 < args.Length) targetUrl = args[++i];
                else if ((arg == "--profile" || arg == "-p") && i + 1 < args.Length) profileStr = args[++i].ToLowerInvariant();
                else if (arg == "--fail-on" && i + 1 < args.Length) failOnSeverity = args[++i].ToLowerInvariant();
                else if (arg == "--deep-scan") deepScan = true;
                else if (arg == "--comprehensive") comprehensive = true;
                else if (arg == "--output-json" && i + 1 < args.Length) outputJsonPath = args[++i];
                else if (arg == "--output-sarif" && i + 1 < args.Length) outputSarifPath = args[++i];
                else if (arg == "--output-pdf" && i + 1 < args.Length) outputPdfPath = args[++i];
                else if (arg == "--timeout" && i + 1 < args.Length && int.TryParse(args[++i], out int t)) timeoutSec = t;
            }

            if (showHelp || string.IsNullOrWhiteSpace(targetUrl))
            {
                if (!showHelp)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("ERROR: Target URL is required. Use --target <URL>");
                    Console.ResetColor();
                    Console.WriteLine();
                }
                Console.WriteLine("Usage:");
                Console.WriteLine(OperatingSystem.IsWindows()
                    ? "  HackingCube_5.0.exe --cli --target https://example.com [options]"
                    : "  ./HackingCube_5.0_linux --target https://example.com [options]");
                Console.WriteLine();
                Console.WriteLine("Options:");
                Console.WriteLine("  --target, -t <url>          Target URL to audit");
                Console.WriteLine("  --profile, -p <name>        Profile: quick, owasp, full, headers (default: owasp)");
                Console.WriteLine("  --fail-on <severity>        Fail exit code on: critical, high, medium, low (default: high)");
                Console.WriteLine("  --deep-scan                 Enable port scan and deep fuzzing");
                Console.WriteLine("  --comprehensive             Enable full subdomain enumeration");
                Console.WriteLine("  --output-json <path>        Export findings to JSON file");
                Console.WriteLine("  --output-sarif <path>       Export findings to SARIF 2.1.0 format (GitHub Actions)");
                Console.WriteLine("  --output-pdf <path>         Export executive PDF audit report");
                Console.WriteLine("  --timeout <sec>             Network request timeout in seconds (default: 15)");
                return showHelp ? 0 : 2;
            }

            if (!targetUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !targetUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                targetUrl = "https://" + targetUrl;
            }

            var scanProfile = profileStr switch
            {
                "quick" => ScanProfile.QuickRecon,
                "full" or "fullscan" or "comprehensive" => ScanProfile.FullScan,
                "headers" or "header" => ScanProfile.HeaderAnalysis,
                _ => ScanProfile.OwaspTop10
            };

            var target = new ScanTarget
            {
                BaseUrl = targetUrl,
                MaxCrawlDepth = 3,
                MaxPages = 100
            };

            var config = new ScanConfiguration
            {
                Profile = scanProfile,
                DeepScan = deepScan,
                Comprehensive = comprehensive,
                TimeoutMs = timeoutSec * 1000
            };

            Console.WriteLine($"[+] Target:        {target.BaseUrl}");
            Console.WriteLine($"[+] Profile:       {config.Profile}");
            Console.WriteLine($"[+] Deep Scan:     {config.DeepScan}");
            Console.WriteLine($"[+] Fail Threshold: {failOnSeverity.ToUpperInvariant()}");
            Console.WriteLine();

            using var orchestrator = new ScanOrchestrator();
            orchestrator.OnConsoleLog += (prefix, msg, color) =>
            {
                switch (prefix)
                {
                    case "CRITICAL:":
                        Console.ForegroundColor = ConsoleColor.Red;
                        break;
                    case "HIGH:":
                        Console.ForegroundColor = ConsoleColor.DarkYellow;
                        break;
                    case "WARNING:":
                        Console.ForegroundColor = ConsoleColor.Yellow;
                        break;
                    case "STATUS:":
                    case "INFO:":
                        Console.ForegroundColor = ConsoleColor.Cyan;
                        break;
                    default:
                        Console.ForegroundColor = ConsoleColor.Gray;
                        break;
                }
                Console.WriteLine($"[{prefix.TrimEnd(':')}] {msg.TrimStart()}");
                Console.ResetColor();
            };

            orchestrator.OnProgress += prog =>
            {
                if (prog.PercentComplete % 20 == 0)
                {
                    Console.WriteLine($"[*] Progress: {prog.PercentComplete}% — {prog.StatusMessage}");
                }
            };

            Console.CancelKeyPress += (s, e) =>
            {
                e.Cancel = true;
                Console.WriteLine("[!] Abort requested by user. Terminating scan...");
                orchestrator.CancelScan();
            };

            try
            {
                Console.WriteLine("[*] Starting security assessment pipeline...");
                var findings = await orchestrator.ExecuteScanAsync(target, config);

                Console.WriteLine();
                Console.WriteLine("══════════════════════════════════════════════════════════════════");
                Console.WriteLine($"SCAN COMPLETE — Total Active Findings: {findings.Count}");
                Console.WriteLine($"Critical: {findings.Count(f => f.Severity == SeverityLevel.Critical)} | " +
                                  $"High: {findings.Count(f => f.Severity == SeverityLevel.High)} | " +
                                  $"Medium: {findings.Count(f => f.Severity == SeverityLevel.Medium)} | " +
                                  $"Low: {findings.Count(f => f.Severity == SeverityLevel.Low)}");
                Console.WriteLine("══════════════════════════════════════════════════════════════════");

                // Export JSON
                if (!string.IsNullOrWhiteSpace(outputJsonPath))
                {
                    var jsonDir = Path.GetDirectoryName(outputJsonPath);
                    if (!string.IsNullOrEmpty(jsonDir)) Directory.CreateDirectory(jsonDir);
                    var json = JsonSerializer.Serialize(findings, new JsonSerializerOptions { WriteIndented = true });
                    File.WriteAllText(outputJsonPath, json);
                    Console.WriteLine($"[✓] JSON report exported to: {outputJsonPath}");
                }

                // Export SARIF 2.1.0 (GitHub / GitLab standard)
                if (!string.IsNullOrWhiteSpace(outputSarifPath))
                {
                    ExportSarifReport(findings, target.BaseUrl, outputSarifPath);
                    Console.WriteLine($"[✓] SARIF report exported to: {outputSarifPath}");
                }

                // Export PDF
                if (!string.IsNullOrWhiteSpace(outputPdfPath))
                {
                    try
                    {
                        PdfReportExporter.GeneratePdfReport(
                            outputPdfPath, target, config, findings,
                            orchestrator.DetectedTech, orchestrator.SslAnalysis, orchestrator.HeaderAnalysis,
                            orchestrator.OastInteractions, orchestrator.DiscoveredUrls,
                            orchestrator.LastScanDuration, orchestrator.TotalRequestsSent);
                        Console.WriteLine($"[✓] PDF report exported to: {outputPdfPath}");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[!] PDF export failed: {ex.Message}");
                    }
                }

                if (orchestrator.CurrentPhase == ScanPhase.Error || orchestrator.CurrentPhase == ScanPhase.Cancelled)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"[ABORTED] Scan ended with phase: {orchestrator.CurrentPhase}");
                    Console.ResetColor();
                    return 2;
                }

                // Determine Exit Code based on fail threshold
                var thresholdSeverity = failOnSeverity switch
                {
                    "critical" => SeverityLevel.Critical,
                    "medium" => SeverityLevel.Medium,
                    "low" => SeverityLevel.Low,
                    _ => SeverityLevel.High
                };

                bool hasViolations = findings.Any(f => f.Severity >= thresholdSeverity && f.Status == FindingStatus.Open);
                if (hasViolations)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"[FAIL] Build policy violated! Detected vulnerabilities at or above {thresholdSeverity}.");
                    Console.ResetColor();
                    return 1;
                }
                else
                {
                    Console.ForegroundColor = ConsoleColor.Green;
                    Console.WriteLine("[PASS] Clean scan. No vulnerabilities violating policy threshold.");
                    Console.ResetColor();
                    return 0;
                }
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"[FATAL] Scan pipeline failed: {ex.Message}");
                Console.ResetColor();
                return 2;
            }
        }

        private static void ExportSarifReport(List<VulnerabilityReport> findings, string targetUrl, string path)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var rules = findings
                .GroupBy(f => string.IsNullOrEmpty(f.CweId) ? "VULN-GENERIC" : f.CweId)
                .Select(g => new
                {
                    id = g.Key,
                    name = g.First().Title,
                    shortDescription = new { text = g.First().Title },
                    fullDescription = new { text = g.First().Description },
                    defaultConfiguration = new
                    {
                        level = g.First().Severity switch
                        {
                            SeverityLevel.Critical => "error",
                            SeverityLevel.High => "error",
                            SeverityLevel.Medium => "warning",
                            _ => "note"
                        }
                    }
                }).ToList();

            var results = findings.Select(f => new
            {
                ruleId = string.IsNullOrEmpty(f.CweId) ? "VULN-GENERIC" : f.CweId,
                level = f.Severity switch
                {
                    SeverityLevel.Critical => "error",
                    SeverityLevel.High => "error",
                    SeverityLevel.Medium => "warning",
                    _ => "note"
                },
                message = new { text = $"{f.Title}: {f.Description}\nEvidence: {f.Evidence}\nRemediation: {f.Remediation}" },
                locations = new[]
                {
                    new
                    {
                        physicalLocation = new
                        {
                            artifactLocation = new { uri = f.AffectedPath },
                            region = new { startLine = 1 }
                        }
                    }
                }
            }).ToList();

            var sarifDoc = new Dictionary<string, object>
            {
                ["version"] = "2.1.0",
                ["$schema"] = "https://raw.githubusercontent.com/oasis-tcs/sarif-spec/master/Schemata/sarif-schema-2.1.0.json",
                ["runs"] = new[]
                {
                    new
                    {
                        tool = new
                        {
                            driver = new
                            {
                                name = "HackingCube DAST",
                                version = "5.0.0",
                                informationUri = "https://github.com/sankhasubhra/HackingCube",
                                rules = rules
                            }
                        },
                        results = results
                    }
                }
            };

            var json = JsonSerializer.Serialize(sarifDoc, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
        }
    }
}
