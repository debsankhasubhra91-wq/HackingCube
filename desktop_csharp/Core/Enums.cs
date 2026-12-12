namespace desktop_csharp.Core
{
    public enum SeverityLevel { Info, Low, Medium, High, Critical }
    public enum VulnCategory
    {
        SqlInjection, CrossSiteScripting, BrokenAccessControl,
        SecurityMisconfiguration, WeakHeaders, ServerSideRequestForgery,
        InsecureDirectObject, BrokenAuthentication, CryptographicFailure,
        SoftwareDataIntegrity, LoggingMonitoringFailure, SensitiveDataExposure,
        LocalFileInclusion, CrossSiteRequestForgery, SubdomainTakeover, InformationDisclosure, OpenRedirect, CorsMisconfiguration, HttpMethodTampering, JwtVulnerability, GraphQL, NoSqlInjection, Unknown
    }
    public enum FindingStatus { Open, FalsePositive, Resolved }
    public enum ScanPhase
    {
        Idle, Initializing, Reconnaissance, Crawling, Fingerprinting,
        VulnerabilityScanning, NetworkAuditing, SmartFiltering, Reporting,
        Complete, Cancelled, Error
    }
    public enum ScanProfile { OwaspTop10, FullScan, QuickRecon, HeaderAnalysis }
}