using System;
using System.Collections.Generic;

namespace desktop_csharp.Core
{
    public enum ComplianceStatus
    {
        Pass,
        ConditionalPass,
        Fail
    }

    public enum ComplianceFramework
    {
        PciDss,
        Hipaa,
        OwaspTop10,
        CisBenchmarks,
        Iso27001,
        Soc2TypeII
    }

    public class ComplianceRequirement
    {
        public string Standard { get; set; } = string.Empty;       // e.g. "PCI-DSS v4.0"
        public string SectionId { get; set; } = string.Empty;      // e.g. "Req 6.5.1"
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public ComplianceStatus Status { get; set; } = ComplianceStatus.Pass;
        public string FindingsSummary { get; set; } = string.Empty;
        public string RemediationGuidance { get; set; } = string.Empty;
    }

    public class ClauseResult : ComplianceRequirement { }

    public class ComplianceFrameworkResult
    {
        public ComplianceFramework Framework { get; set; } = ComplianceFramework.PciDss;
        public string FrameworkName { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public ComplianceStatus OverallStatus { get; set; } = ComplianceStatus.Pass;
        public int ScorePercent { get; set; } = 100;
        public int TotalRequirements { get; set; }
        public int PassedRequirements { get; set; }
        public int FailedRequirements { get; set; }
        public List<ComplianceRequirement> Requirements { get; set; } = new();
    }

    public class ComplianceScore : ComplianceFrameworkResult { }

    public static class ComplianceFrameworkExtensions
    {
        public static string GetDisplayName(this ComplianceFramework framework) => framework switch
        {
            ComplianceFramework.PciDss => "PCI-DSS",
            ComplianceFramework.Hipaa => "HIPAA Security Rule",
            ComplianceFramework.OwaspTop10 => "OWASP Top 10",
            ComplianceFramework.CisBenchmarks => "CIS Benchmarks",
            ComplianceFramework.Iso27001 => "ISO 27001",
            ComplianceFramework.Soc2TypeII => "SOC 2 Type II",
            _ => framework.ToString()
        };
    }

    public class GlobalComplianceAudit
    {
        public DateTime AuditDate { get; set; } = DateTime.UtcNow;
        public string TargetUrl { get; set; } = string.Empty;
        public int OverallComplianceScore { get; set; } = 100;
        public string Grade { get; set; } = "A+";
        public List<ComplianceFrameworkResult> Frameworks { get; set; } = new();
    }
}
