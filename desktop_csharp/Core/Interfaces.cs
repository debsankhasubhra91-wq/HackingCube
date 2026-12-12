using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace desktop_csharp.Core
{
    public interface IReconModule
    {
        Task<List<string>> CrawlAsync(ScanTarget target, ScanConfiguration config, CancellationToken ct);
        Task<TechStack> FingerprintTechAsync(ScanTarget target, ScanConfiguration config, CancellationToken ct);
        Task<List<int>> ScanPortsAsync(ScanTarget target, ScanConfiguration config, CancellationToken ct);
        Task<List<string>> FindSubdomainsAsync(ScanTarget target, ScanConfiguration config, CancellationToken ct);
    }

    public interface IVulnerabilityScanner
    {
        Task<List<VulnerabilityReport>> ScanForInjectionAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForXssAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForBrokenAuthAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForMisconfigAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForLfiAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForSecretsAndCsrfAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForSsrfAsync(ScanTarget target, List<string> urls, string oastUrl, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForDeepFuzzAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForHeaderInjectionAsync(ScanTarget target, string oastUrl, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForCommandInjectionAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForSubdomainTakeoverAsync(ScanTarget target, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForOpenRedirectAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForCorsMisconfigAsync(ScanTarget target, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForHttpMethodTamperAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForStoredXssAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForJwtVulnAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForGraphQLAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct);
        Task<List<VulnerabilityReport>> ScanForNoSqlInjectionAsync(ScanTarget target, List<string> urls, ScanConfiguration config, CancellationToken ct);
    }

    public interface INetworkAuditor
    {
        Task<SslReport> AnalyzeSslAsync(ScanTarget target, ScanConfiguration config, CancellationToken ct);
        Task<HeaderReport> CheckHeadersAsync(ScanTarget target, ScanConfiguration config, CancellationToken ct);
    }

    public interface ISmartLogic
    {
        Task<List<VulnerabilityReport>> FilterFalsePositivesAsync(List<VulnerabilityReport> findings, CancellationToken ct, HoneypotDetectionResult? honeypotResult = null);
        List<VulnerabilityReport> DeduplicateFindings(List<VulnerabilityReport> findings);
    }

    public interface IJsEndpointExtractor
    {
        Task<List<string>> ExtractEndpointsAsync(ScanTarget target, List<string> knownUrls, CancellationToken ct);
    }

    public interface IDirectoryFuzzer
    {
        Task<List<VulnerabilityReport>> FuzzAsync(ScanTarget target, ScanConfiguration config, CancellationToken ct);
    }

    public interface IOastService
    {
        string CallbackBaseUrl { get; }
        bool IsRunning { get; }
        bool TryStart();
        List<OastInteraction> GetInteractions();
        void Dispose();
    }
}