using System;
using System.Collections.Generic;

namespace desktop_csharp.Core
{
    public class ScanTarget
    {
        public string BaseUrl { get; set; } = string.Empty;
        public string Domain { get; set; } = string.Empty;
        public List<string> InScopeDomains { get; set; } = new();
        public List<string> ExcludedPaths { get; set; } = new();
        public int MaxCrawlDepth { get; set; } = 5;
        public int MaxPages { get; set; } = 200;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public bool IsInScope(string url)
        {
            try
            {
                var uri = new Uri(url);
                string host = uri.Host.ToLowerInvariant();
                bool domainAllowed = InScopeDomains.Count == 0
                    || InScopeDomains.Exists(d => host.Equals(d, StringComparison.OrdinalIgnoreCase)
                                                || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));
                bool pathExcluded = ExcludedPaths.Exists(p =>
                    uri.AbsolutePath.StartsWith(p, StringComparison.OrdinalIgnoreCase));
                return domainAllowed && !pathExcluded;
            }
            catch { return false; }
        }
    }

    public class VulnerabilityReport
    {
        public int Id { get; set; }
        public SeverityLevel Severity { get; set; }
        public VulnCategory Category { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string AffectedPath { get; set; } = string.Empty;
        public string HttpMethod { get; set; } = "GET";
        public string VulnerableParameter { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
        public string Remediation { get; set; } = string.Empty;
        public double CvssScore { get; set; }
        public string CweId { get; set; } = string.Empty;
        public FindingStatus Status { get; set; } = FindingStatus.Open;
        public double Confidence { get; set; } = 1.0;
        public DateTime DiscoveredAt { get; set; } = DateTime.UtcNow;
    }

    public class ScanConfiguration
    {
        public ScanProfile Profile { get; set; } = ScanProfile.OwaspTop10;
        public bool DeepScan { get; set; } = false;
        public bool Comprehensive { get; set; } = false;
        public bool AnonymousMode { get; set; } = false;
        public bool HeadlessCrawling { get; set; } = false;
        public bool CveMapping { get; set; } = true;
        public bool DirectoryFuzz { get; set; } = true;
        public bool OastEnabled { get; set; } = true;
        public int RequestDelayMs { get; set; } = 200;
        public int TimeoutMs { get; set; } = 15000;
        public int MaxConcurrentRequests { get; set; } = 10;
        public string CustomWordlistPath { get; set; } = string.Empty;
    }

    public class ScanProgressEvent
    {
        public ScanPhase Phase { get; set; }
        public int PercentComplete { get; set; }
        public string StatusMessage { get; set; } = string.Empty;
        public int FindingsCount { get; set; }
        public int UrlsCrawled { get; set; }
        public TimeSpan ElapsedTime { get; set; }
        public TimeSpan? EstimatedRemaining { get; set; }
    }

    public class TechStack
    {
        public string? WebServer { get; set; }
        public string? BackendFramework { get; set; }
        public string? Cms { get; set; }
        public List<string> JsFrameworks { get; set; } = new();
        public List<string> KnownCves { get; set; } = new();
    }

    public class SslReport
    {
        public string? Protocol { get; set; }
        public bool SupportsTls13 { get; set; }
        public bool HasHsts { get; set; }
        public bool IsSelfSigned { get; set; }
        public string? CommonName { get; set; }
        public string? Issuer { get; set; }
        public DateTime CertExpiry { get; set; }
        public List<string> Warnings { get; set; } = new();
    }

    public class HeaderReport
    {
        public string Url { get; set; } = string.Empty;
        public Dictionary<string, string> PresentHeaders { get; set; } = new();
        public List<string> MissingHeaders { get; set; } = new();
        public List<VulnerabilityReport> Findings { get; set; } = new();
        public int Score { get; set; } = 100;
    }

    public class OastInteraction
    {
        public string TestId { get; set; } = string.Empty;
        public string RemoteIp { get; set; } = string.Empty;
        public string Method { get; set; } = string.Empty;
        public string Path { get; set; } = string.Empty;
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    }

    public class HoneypotDetectionResult
    {
        public string TargetUrl { get; set; } = string.Empty;
        public bool IsHoneypot { get; set; }
        public int SuspicionScore { get; set; }      // 0-100
        public double ConfidencePenalty { get; set; } = 1.0; // Multiplier applied to all findings
        public string Verdict { get; set; } = string.Empty;
        public List<HoneypotTestResult> TestResults { get; set; } = new();
    }

    public class HoneypotTestResult
    {
        public string TestName { get; set; } = string.Empty;
        public int Score { get; set; }
        public string Reason { get; set; } = string.Empty;
    }
}