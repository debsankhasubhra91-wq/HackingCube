using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using desktop_csharp.Services;

namespace desktop_csharp.Core
{
    public class ScanOrchestrator : IDisposable
    {
        private EthicalHttpClient? _httpClient;
        private IReconModule? _recon;
        private IJsEndpointExtractor? _jsExtractor;
        private IVulnerabilityScanner? _vulnScanner;
        private IDirectoryFuzzer? _directoryFuzzer;
        private IOastService? _oast;
        private INetworkAuditor? _networkAuditor;
        private ISmartLogic? _smartLogic;
        private CancellationTokenSource? _cts;
        private readonly Stopwatch _stopwatch = new();
        // Rolling window for more accurate EST: track (elapsed, percent) over last N SetPhase calls
        private readonly System.Collections.Generic.Queue<(double elapsed, int percent)> _progressWindow = new();
        private const int ProgressWindowSize = 6;

        public event Action<ScanProgressEvent>? OnProgress;
        public event Action<string, string, string>? OnConsoleLog;

        public ScanPhase CurrentPhase { get; private set; } = ScanPhase.Idle;
        public List<VulnerabilityReport> Findings { get; private set; } = new();
        public List<string> DiscoveredUrls { get; private set; } = new();
        public TechStack? DetectedTech { get; private set; }
        public SslReport? SslAnalysis { get; private set; }
        public HeaderReport? HeaderAnalysis { get; private set; }
        public List<OastInteraction> OastInteractions { get; private set; } = new();
        public HoneypotDetectionResult? HoneypotAnalysis { get; private set; }
        public ScanTarget? LastTarget { get; private set; }
        public ScanConfiguration? LastConfig { get; private set; }
        public TimeSpan LastScanDuration { get; private set; }
        private int _totalRequestsSent;
        public int TotalRequestsSent
        {
            get => _httpClient?.RequestCount ?? _totalRequestsSent;
            set => _totalRequestsSent = value;
        }

        public async Task<List<VulnerabilityReport>> ExecuteScanAsync(ScanTarget target, ScanConfiguration config)
        {
            _cts?.Dispose();
            _httpClient?.Dispose();
            _oast?.Dispose();
            _oast = null;

            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _stopwatch.Restart();
            Findings.Clear();
            DiscoveredUrls.Clear();
            OastInteractions.Clear();
            LastTarget = target;
            LastConfig = config;
            _totalRequestsSent = 0;
            int newJsUrls = 0;

            OastService? oastService = null;
            IastService? iastService = null;

            try
            {
                SetPhase(ScanPhase.Initializing, 0, "Initializing scan engine...");
                Log("INFO:", $" Target: {target.BaseUrl}", "#00ccff");
                Log("INFO:", $" Profile: {config.Profile}", "#00ccff");

                if (target.InScopeDomains.Count == 0)
                {
                    var uri = new Uri(target.BaseUrl);
                    target.Domain = uri.Host;
                    target.InScopeDomains.Add(uri.Host);
                }

                _httpClient = new EthicalHttpClient(target, config);
                _httpClient.OnRequestBlocked += url => Log("BLOCKED:", $" {url}", "#ff3366");
                _httpClient.OnRequestSent += (method, url) => Log("REQUEST:", $" {method} {url}", "#444444");

                Action<string, string, string> logger = (prefix, msg, color) => Log(prefix, msg, color);

                _recon = new ReconEngine(_httpClient, logger);
                _jsExtractor = new JsEndpointExtractor(_httpClient, logger);
                _vulnScanner = new VulnEngine(_httpClient, logger);
                _directoryFuzzer = new DirectoryFuzzer(_httpClient, logger);
                _networkAuditor = new NetworkAuditService(_httpClient);
                _smartLogic = new SmartLogicService(config.RequestDelayMs, config.TimeoutMs);

                // Initial reachability ping
                SetPhase(ScanPhase.Initializing, 5, "Verifying target reachability...");
                using var pingResp = await _httpClient.GetAsync(target.BaseUrl, ct);
                if (pingResp == null)
                {
                    Log("WARNING:", $" Target {target.BaseUrl} appears unreachable. The scan will proceed but may yield no results.", "#ffcc00");
                }

                // Honeypot / Deception Environment Detection
                SetPhase(ScanPhase.Initializing, 7, "Analyzing target for deceptive environments...");
                using var honeypotDetector = new HoneypotDetector(_httpClient, logger);
                HoneypotAnalysis = await honeypotDetector.AnalyzeAsync(target, ct);
                if (HoneypotAnalysis.IsHoneypot)
                {
                    Log("WARNING:", $" ⛔ HONEYPOT DETECTED — {HoneypotAnalysis.Verdict}", "#ff3366");
                    Log("WARNING:", " Scan will continue but ALL findings will be suppressed.", "#ff3366");
                }

                // Phase 2: Recon
                bool isHeaderOnly = config.Profile == ScanProfile.HeaderAnalysis;
                bool isQuickRecon = config.Profile == ScanProfile.QuickRecon;

                if (!isHeaderOnly)
                {
                    SetPhase(ScanPhase.Crawling, 8, "Crawling target website...");
                    Log("SCANNING:", " Gathering sitemap and link structure...", "#2ecc71");
                    DiscoveredUrls = await _recon.CrawlAsync(target, config, ct);
                    Log("INFO:", $" Discovered {DiscoveredUrls.Count} unique URLs.", "#00ccff");
                    ct.ThrowIfCancellationRequested();
                }

                SetPhase(ScanPhase.Fingerprinting, 14, "Fingerprinting technologies...");
                Log("SCANNING:", " Identifying server technologies...", "#2ecc71");
                DetectedTech = await _recon.FingerprintTechAsync(target, config, ct);
                Log("INFO:", $" Detected: {DetectedTech.WebServer} | {DetectedTech.BackendFramework}", "#00ccff");
                ct.ThrowIfCancellationRequested();

                if (!isHeaderOnly && config.DeepScan)
                {
                    Log("SCANNING:", " Port scanning target host...", "#2ecc71");
                    var openPorts = await _recon.ScanPortsAsync(target, config, ct);
                    Log("INFO:", $" Open ports: [{string.Join(", ", openPorts)}]", "#00ccff");
                }

                if (!isHeaderOnly && config.Comprehensive)
                {
                    Log("SCANNING:", " Discovering subdomains...", "#2ecc71");
                    var subdomains = await _recon.FindSubdomainsAsync(target, config, ct);
                    Log("INFO:", $" Found {subdomains.Count} subdomain(s).", "#00ccff");
                }

                if (!isHeaderOnly)
                {
                    SetPhase(ScanPhase.Crawling, 20, "Extracting JS endpoints...");
                    Log("SCANNING:", " Parsing JavaScript bundles for hidden API endpoints...", "#2ecc71");
                    var jsUrls = await _jsExtractor.ExtractEndpointsAsync(target, DiscoveredUrls, ct);
                    newJsUrls = jsUrls.Count;
                    if (newJsUrls > 0)
                    {
                        DiscoveredUrls.AddRange(jsUrls.Except(DiscoveredUrls, StringComparer.OrdinalIgnoreCase));
                        Log("INFO:", $" JS extraction found {newJsUrls} new endpoint(s).", "#00ccff");
                    }
                    ct.ThrowIfCancellationRequested();
                }

                if (!isHeaderOnly && !isQuickRecon && config.HeadlessCrawling)
                {
                    SetPhase(ScanPhase.Crawling, 24, "Headless crawling (WebView2)...");
                    Log("SCANNING:", " Launching headless browser for SPA crawling...", "#2ecc71");
                    try
                    {
                        using var crawler = new HeadlessCrawler();
                        await crawler.InitializeAsync();
                        var dynamicUrls = await crawler.ExtractDynamicLinksAsync(target.BaseUrl, 2000, ct);
                        if (dynamicUrls.Count > 0)
                        {
                            var newDynamicUrls = dynamicUrls.Except(DiscoveredUrls, StringComparer.OrdinalIgnoreCase).ToList();
                            DiscoveredUrls.AddRange(newDynamicUrls);
                            Log("INFO:", $" Headless crawler discovered {newDynamicUrls.Count} dynamic endpoint(s).", "#00ccff");
                        }
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (Exception ex)
                    {
                        Log("WARNING:", $" Headless crawling skipped due to error: {ex.Message}", "#ffcc00");
                    }
                    ct.ThrowIfCancellationRequested();
                }

                // OAST & IAST
                if (!isHeaderOnly && !isQuickRecon && config.OastEnabled)
                {
                    oastService = new OastService();
                    if (oastService.TryStart())
                    {
                        _oast = oastService;
                        Log("INFO:", $" OAST listener started: {oastService.CallbackBaseUrl}", "#00a8cc");
                    }
                    else
                    {
                        Log("WARNING:", " OAST listener failed to bind ports 18080-18090.", "#ffcc00");
                        oastService.Dispose();
                        oastService = null;
                    }

                    iastService = new IastService();
                    if (iastService.TryStart())
                    {
                        Log("INFO:", $" IAST telemetry listener active: {iastService.CallbackUrl}", "#00a8cc");
                    }
                    else
                    {
                        Log("WARNING:", " IAST telemetry listener failed to bind port 8088.", "#ffcc00");
                        iastService.Dispose();
                        iastService = null;
                    }
                }

                if (!isHeaderOnly && !isQuickRecon)
                {
                    // Phase 3: Vuln scan
                    SetPhase(ScanPhase.VulnerabilityScanning, 28, "Starting parallel vulnerability scan...");

                    var scanTasks = new List<Task<List<VulnerabilityReport>>>
                    {
                        _vulnScanner.ScanForInjectionAsync(target, DiscoveredUrls, config, ct),
                        _vulnScanner.ScanForNoSqlInjectionAsync(target, DiscoveredUrls, config, ct),
                        _vulnScanner.ScanForXssAsync(target, DiscoveredUrls, config, ct),
                        _vulnScanner.ScanForBrokenAuthAsync(target, DiscoveredUrls, config, ct),
                        _vulnScanner.ScanForMisconfigAsync(target, DiscoveredUrls, config, ct),
                        _vulnScanner.ScanForSecretsAndCsrfAsync(target, DiscoveredUrls, config, ct),
                        _vulnScanner.ScanForLfiAsync(target, DiscoveredUrls, config, ct),
                        _vulnScanner.ScanForCommandInjectionAsync(target, DiscoveredUrls, config, ct),
                        _vulnScanner.ScanForSubdomainTakeoverAsync(target, config, ct),
                        _vulnScanner.ScanForOpenRedirectAsync(target, DiscoveredUrls, config, ct),
                        _vulnScanner.ScanForCorsMisconfigAsync(target, config, ct),
                        _vulnScanner.ScanForHttpMethodTamperAsync(target, DiscoveredUrls, config, ct),
                        _vulnScanner.ScanForStoredXssAsync(target, DiscoveredUrls, config, ct),
                        _vulnScanner.ScanForJwtVulnAsync(target, DiscoveredUrls, config, ct),
                        _vulnScanner.ScanForGraphQLAsync(target, DiscoveredUrls, config, ct)
                    };

                    if (config.DeepScan)
                    {
                        scanTasks.Add(_vulnScanner.ScanForDeepFuzzAsync(target, DiscoveredUrls, config, ct));
                        var oastUrl = oastService?.CallbackBaseUrl ?? "";
                        scanTasks.Add(_vulnScanner.ScanForHeaderInjectionAsync(target, oastUrl, config, ct));
                    }

                    Log("AUDIT:", $" Launching {scanTasks.Count} scanning modules in parallel...", "#ffffff");
                    var results = await Task.WhenAll(scanTasks);

                    foreach (var resultList in results)
                    {
                        foreach (var f in resultList)
                        {
                            if (f.Severity == SeverityLevel.Critical) Log("CRITICAL:", $" {f.Title}", "#ff3366");
                            else if (f.Severity == SeverityLevel.High) Log("HIGH:", $" {f.Title}", "#ff9900");
                            Findings.Add(f);
                        }
                    }

                    SetPhase(ScanPhase.VulnerabilityScanning, 60, $"Parallel scan complete. Found {Findings.Count} issues.");
                    ct.ThrowIfCancellationRequested();

                    if (config.HeadlessCrawling)
                    {
                        Log("AUDIT:", " DOM-based XSS Execution (Headless)...", "#ffffff");
                        try
                        {
                            using var xssCrawler = new HeadlessCrawler();
                            await xssCrawler.InitializeAsync();
                            var xssUrls = DiscoveredUrls.Where(u => u.Contains("?")).Take(10).ToList();
                            foreach (var xUrl in xssUrls)
                            {
                                var uri = new Uri(xUrl);
                                var domXssUrl = uri.GetLeftPart(UriPartial.Path) + "?q=<img src=x onerror=alert(1)>#" + "<svg/onload=alert(1)>";
                                if (await xssCrawler.TestDomXssAsync(domXssUrl, ct))
                                {
                                    Findings.Add(new VulnerabilityReport
                                    {
                                        Id = Findings.Count + 1, Severity = SeverityLevel.Critical,
                                        Category = VulnCategory.CrossSiteScripting, Title = "DOM-based XSS Detected (Executed!)",
                                        Description = "A JavaScript payload was successfully executed inside the headless browser's DOM context.",
                                        AffectedPath = xUrl, Evidence = "Fired window.alert() in headless WebView2 instance.",
                                        Remediation = "Sanitize input properly on the client side before passing it to sinks like innerHTML or eval.",
                                        CvssScore = 9.8, CweId = "CWE-79", Confidence = 1.0
                                    });
                                    Log("CRITICAL:", $" DOM XSS Executed on {xUrl}", "#ff3366");
                                }
                            }
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                        catch { /* Ignore headless crashes */ }
                    }

                    if (config.OastEnabled && oastService != null)
                    {
                        Log("AUDIT:", " Injecting OAST payloads (SSRF)...", "#ffffff");
                        await _vulnScanner.ScanForSsrfAsync(target, DiscoveredUrls, oastService.CallbackBaseUrl, config, ct);
                        SetPhase(ScanPhase.VulnerabilityScanning, 62, "OAST payload injection complete.");
                        ct.ThrowIfCancellationRequested();
                    }

                    if (config.DirectoryFuzz)
                    {
                        SetPhase(ScanPhase.VulnerabilityScanning, 64, "Directory fuzzing (800+ paths)...");
                        Log("AUDIT:", " Directory fuzzing - probing 800+ sensitive paths...", "#ffffff");
                        var fuzzFindings = await _directoryFuzzer.FuzzAsync(target, config, ct);
                        foreach (var f in fuzzFindings.Where(f => f.Severity >= SeverityLevel.High))
                            Log("HIGH:", $" {f.Title}", "#ff9900");
                        Findings.AddRange(fuzzFindings);
                        SetPhase(ScanPhase.VulnerabilityScanning, 66, $"Dir fuzz: {fuzzFindings.Count} finding(s).");
                        ct.ThrowIfCancellationRequested();

                        // Hidden file scan (PDF, ZIP, RAR, SQL, etc.) — with live progress 67→77
                        SetPhase(ScanPhase.VulnerabilityScanning, 67, "Hunting hidden files (PDF/ZIP/RAR/SQL/...)...");
                        Log("AUDIT:", " Hidden file hunter - scanning for PDFs, ZIPs, RARs, SQL dumps, backups...", "#00e5ff");
                        var hiddenFileScanner = new HiddenFileScanner(
                            _httpClient,
                            (prefix, msg, color) => Log(prefix, msg, color),
                            (done, total, msg) =>
                            {
                                if (total <= 0) return;
                                // Map done/total onto progress range 67→77
                                int pct = 67 + (int)(10.0 * done / total);
                                SetPhase(ScanPhase.VulnerabilityScanning, Math.Min(77, pct), msg);
                            });
                        var hiddenFindings = await hiddenFileScanner.ScanAsync(target, config, ct);
                        Findings.AddRange(hiddenFindings);
                        SetPhase(ScanPhase.VulnerabilityScanning, 78, $"Hidden files: {hiddenFindings.Count} file(s) found.");
                        ct.ThrowIfCancellationRequested();
                    }
                }

                // Phase 4: Network
                SetPhase(ScanPhase.NetworkAuditing, 83, "Analyzing network security...");
                Log("AUDIT:", " Analyzing SSL/TLS...", "#ffffff");
                SslAnalysis = await _networkAuditor.AnalyzeSslAsync(target, config, ct);
                foreach (var w in SslAnalysis.Warnings) Log("WARNING:", $" {w}", "#ffcc00");

                Log("AUDIT:", " Checking HTTP security headers...", "#ffffff");
                HeaderAnalysis = await _networkAuditor.CheckHeadersAsync(target, config, ct);
                Log("INFO:", $" Header security score: {HeaderAnalysis.Score}/100", "#00ccff");
                Findings.AddRange(HeaderAnalysis.Findings);

                if (oastService != null && oastService.IsRunning)
                {
                    SetPhase(ScanPhase.NetworkAuditing, 88, "Collecting OAST callbacks...");
                    await Task.Delay(3000, ct);
                    OastInteractions = oastService.GetInteractions();
                    if (OastInteractions.Count > 0)
                    {
                        Log("CRITICAL:", $" {OastInteractions.Count} OOB interaction(s)!", "#ff3366");
                        foreach (var interaction in OastInteractions)
                        {
                            Findings.Add(new VulnerabilityReport
                            {
                                Severity = SeverityLevel.Critical,
                                Category = VulnCategory.ServerSideRequestForgery,
                                Title = "Out-of-Band Interaction - Blind Vulnerability Confirmed",
                                Description = $"Target made outbound request to OAST server. Callback from {interaction.RemoteIp}.",
                                AffectedPath = target.BaseUrl,
                                HttpMethod = interaction.Method,
                                Evidence = $"Callback: {interaction.Method} {interaction.Path} from {interaction.RemoteIp}",
                                Remediation = "Block outbound requests. Implement allowlist for legitimate connections.",
                                CvssScore = 9.8, CweId = "CWE-918", Confidence = 1.0
                            });
                        }
                    }
                }

                // Phase 5: Smart filter + per-finding control probe verification
                SetPhase(ScanPhase.SmartFiltering, 92, "Running dual-layer false positive elimination...");
                Log("AUDIT:", " Layer 1: Applying honeypot deception penalty...", "#00e5ff");
                Log("AUDIT:", " Layer 2: Control-probe verifying individual findings...", "#00e5ff");
                Findings = await _smartLogic.FilterFalsePositivesAsync(Findings, ct, HoneypotAnalysis);
                Findings = _smartLogic.DeduplicateFindings(Findings);

                int fpCount = Findings.Count(f => f.Status == FindingStatus.FalsePositive);
                Log("AUDIT:", $" Verification complete — {fpCount} false positive(s) eliminated.", "#2ecc71");

                // Phase 5b: IAST server telemetry correlation
                if (iastService != null)
                {
                    var iastEvents = iastService.GetAllTelemetry();
                    if (iastEvents.Count > 0)
                    {
                        Log("AUDIT:", $" Correlating {iastEvents.Count} IAST code-level trace(s)...", "#2ecc71");
                        foreach (var ev in iastEvents)
                        {
                            var matchedFinding = Findings.FirstOrDefault(f => f.Status == FindingStatus.Open && 
                                (f.Evidence.Contains(ev.ProbeId) || f.AffectedPath.Contains(ev.ProbeId) || f.VulnerableParameter.Contains(ev.ProbeId)));
                            
                            if (matchedFinding != null)
                            {
                                matchedFinding.Confidence = 1.0;
                                matchedFinding.Evidence = $"[★ IAST VERIFIED: {ev.SourceFile}:{ev.LineNumber}]\nExecuted: {ev.ExecutedPayload}\nStack: {ev.StackTrace}\n" + matchedFinding.Evidence;
                                Log("CRITICAL:", $" IAST confirmed code vulnerability at {ev.SourceFile}:{ev.LineNumber}", "#ff3366");
                            }
                            else
                            {
                                Findings.Add(new VulnerabilityReport
                                {
                                    Id = Findings.Count + 1,
                                    Severity = SeverityLevel.Critical,
                                    Category = ev.SinkType == IastSinkType.SqlExecution ? VulnCategory.SqlInjection : VulnCategory.Unknown,
                                    Title = $"IAST Verified: {ev.SinkType} in {ev.SourceFile}",
                                    Description = $"The server-side IAST sensor confirmed execution of an unvalidated payload directly inside a sink in {ev.SourceFile} at line {ev.LineNumber}.",
                                    AffectedPath = target.BaseUrl,
                                    Evidence = $"File: {ev.SourceFile}:{ev.LineNumber}\nExecuted: {ev.ExecutedPayload}\nStack:\n{ev.StackTrace}",
                                    Remediation = "Apply parameterization or strict validation directly in the identified source file.",
                                    CvssScore = 9.8,
                                    CweId = ev.SinkType == IastSinkType.SqlExecution ? "CWE-89" : "CWE-78",
                                    Confidence = 1.0
                                });
                                Log("CRITICAL:", $" IAST Sensor confirmed flaw at {ev.SourceFile}:{ev.LineNumber}", "#ff3366");
                            }
                        }
                    }
                    iastService.Dispose();
                }

                // Phase 6: Report
                SetPhase(ScanPhase.Reporting, 95, "Generating report...");
                for (int i = 0; i < Findings.Count; i++) Findings[i].Id = i + 1;

                _stopwatch.Stop();
                LastScanDuration = _stopwatch.Elapsed;
                TotalRequestsSent = _httpClient.RequestCount;

                var openFindings = Findings.Where(f => f.Status == FindingStatus.Open).ToList();
                Log("STATUS:", $" Scan complete in {LastScanDuration.TotalSeconds:F1}s.", "#2ecc71");
                Log("STATUS:", $" Total findings: {openFindings.Count} | Requests: {_httpClient.RequestCount}", "#2ecc71");
                Log("STATUS:", $" Critical:{openFindings.Count(f => f.Severity == SeverityLevel.Critical)} High:{openFindings.Count(f => f.Severity == SeverityLevel.High)} Med:{openFindings.Count(f => f.Severity == SeverityLevel.Medium)} Low:{openFindings.Count(f => f.Severity == SeverityLevel.Low)}", "#2ecc71");

                SetPhase(ScanPhase.Complete, 100, "Scan complete.");
                return openFindings;
            }
            catch (OperationCanceledException)
            {
                _stopwatch.Stop();
                LastScanDuration = _stopwatch.Elapsed;
                SetPhase(ScanPhase.Cancelled, 0, "Scan cancelled.");
                Log("WARNING:", " Scan was cancelled.", "#ffcc00");
                return Findings.Where(f => f.Status == FindingStatus.Open).ToList();
            }
            catch (Exception ex)
            {
                _stopwatch.Stop();
                LastScanDuration = _stopwatch.Elapsed;
                SetPhase(ScanPhase.Error, 0, $"Error: {ex.Message}");
                Log("ERROR:", $" {ex.GetType().Name}: {ex.Message}", "#ff3366");
                if (ex.InnerException != null)
                    Log("ERROR:", $" Inner: {ex.InnerException.Message}", "#ff3366");
                return Findings.Where(f => f.Status == FindingStatus.Open).ToList();
            }
            finally
            {
                oastService?.Dispose();
                if (_oast == oastService) _oast = null;
                iastService?.Dispose();
            }
        }

        public void CancelScan() => _cts?.Cancel();

        private void SetPhase(ScanPhase phase, int percent, string message)
        {
            CurrentPhase = phase;

            double elapsed = _stopwatch.Elapsed.TotalSeconds;
            TimeSpan? est = null;
            int findingsCount;

            lock (_progressWindow)
            {
                _progressWindow.Enqueue((elapsed, percent));
                while (_progressWindow.Count > ProgressWindowSize)
                    _progressWindow.Dequeue();

                if (percent > 5 && percent < 99 && _progressWindow.Count >= 2)
                {
                    var oldest = _progressWindow.Peek();
                    double deltaElapsed = elapsed - oldest.elapsed;
                    double deltaPercent = percent - oldest.percent;
                    if (deltaPercent > 0)
                    {
                        double secsPerPercent = deltaElapsed / deltaPercent;
                        double remaining = secsPerPercent * (100 - percent);
                        remaining = Math.Max(5, Math.Min(3600, remaining));
                        est = TimeSpan.FromSeconds(remaining);
                    }
                }
                findingsCount = Findings.Count;
            }

            OnProgress?.Invoke(new ScanProgressEvent
            {
                Phase = phase,
                PercentComplete = percent,
                StatusMessage = message,
                FindingsCount = findingsCount,
                UrlsCrawled = DiscoveredUrls.Count,
                ElapsedTime = _stopwatch.Elapsed,
                EstimatedRemaining = est
            });
        }

        private void Log(string prefix, string message, string color)
            => OnConsoleLog?.Invoke(prefix, message, color);

        public void Dispose()
        {
            _cts?.Dispose();
            _httpClient?.Dispose();
            _oast?.Dispose();
        }
    }
}
