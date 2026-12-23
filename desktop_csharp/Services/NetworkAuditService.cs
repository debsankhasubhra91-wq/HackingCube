using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using desktop_csharp.Core;

namespace desktop_csharp.Services
{
    public class NetworkAuditService : INetworkAuditor
    {
        private readonly EthicalHttpClient _httpClient;

        public NetworkAuditService(EthicalHttpClient httpClient)
        {
            _httpClient = httpClient;
        }

        public async Task<SslReport> AnalyzeSslAsync(ScanTarget target, ScanConfiguration config, CancellationToken ct)
        {
            var report = new SslReport { Protocol = "Unknown" };

            try
            {
                var uri = new Uri(target.BaseUrl);
                if (!uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
                {
                    report.Warnings.Add("Target is using HTTP, not HTTPS - all traffic is unencrypted");
                    return report;
                }

                using var tcp = new TcpClient();
                await tcp.ConnectAsync(uri.Host, uri.Port == -1 ? 443 : uri.Port, ct);

                using var ssl = new SslStream(tcp.GetStream(), false,
                    (sender, cert, chain, errors) =>
                    {
                        if (cert is X509Certificate2 cert2)
                        {
                            report.CommonName = cert2.GetNameInfo(X509NameType.SimpleName, false);
                            report.Issuer = cert2.GetNameInfo(X509NameType.SimpleName, true);
                            report.CertExpiry = cert2.NotAfter;
                            report.IsSelfSigned = cert2.Subject == cert2.Issuer;

                            if (report.IsSelfSigned)
                                report.Warnings.Add("Certificate is self-signed - not trusted by browsers");
                            if (cert2.NotAfter < DateTime.Now)
                                report.Warnings.Add("Certificate has EXPIRED");
                            else if (cert2.NotAfter < DateTime.Now.AddDays(30))
                                report.Warnings.Add($"Certificate expires soon: {cert2.NotAfter:yyyy-MM-dd}");
                        }
                        return true;
                    });

                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = uri.Host,
                    EnabledSslProtocols = System.Security.Authentication.SslProtocols.None
                }, ct);

                report.Protocol = ssl.SslProtocol.ToString();
                report.SupportsTls13 = ssl.SslProtocol == System.Security.Authentication.SslProtocols.Tls13;

#pragma warning disable SYSLIB0039 // Intentional: detect servers negotiating deprecated TLS 1.0/1.1
                if (ssl.SslProtocol == System.Security.Authentication.SslProtocols.Tls11 ||
                    ssl.SslProtocol == System.Security.Authentication.SslProtocols.Tls)
#pragma warning restore SYSLIB0039
                    report.Warnings.Add($"Outdated TLS version in use: {ssl.SslProtocol} - upgrade to TLS 1.3");

                // Check HSTS from HTTP response
                try
                {
                    using var resp = await _httpClient.GetAsync(target.BaseUrl, ct);
                    if (resp != null)
                        report.HasHsts = resp.Headers.Contains("Strict-Transport-Security");
                }
                catch { }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                report.Warnings.Add($"SSL analysis failed: {ex.Message}");
            }

            return report;
        }

        public async Task<HeaderReport> CheckHeadersAsync(ScanTarget target, ScanConfiguration config, CancellationToken ct = default)
        {
            var findings = new List<VulnerabilityReport>();
            var present = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var missing = new List<string>();
            int score = 100;
            int findingId = 1;

            try
            {
                using var resp = await _httpClient.GetAsync(target.BaseUrl, ct);
                if (resp == null)
                    return new HeaderReport { Url = target.BaseUrl, Score = 0, MissingHeaders = new List<string> { "Could not connect" } };

                foreach (var h in resp.Headers)
                    present[h.Key] = string.Join(", ", h.Value);
                foreach (var h in resp.Content.Headers)
                    present[h.Key] = string.Join(", ", h.Value);

                var checks = new[]
                {
                    ("Content-Security-Policy",   "High",   15, "CWE-693",  6.1, "Missing CSP - XSS attacks can load any external script", "Add: Content-Security-Policy: default-src 'self'"),
                    ("X-Frame-Options",           "High",   12, "CWE-1021", 5.4, "Missing X-Frame-Options - clickjacking attacks possible", "Add: X-Frame-Options: DENY"),
                    ("Strict-Transport-Security", "High",   12, "CWE-319",  7.4, "Missing HSTS - SSL stripping attacks possible", "Add: Strict-Transport-Security: max-age=31536000; includeSubDomains"),
                    ("X-Content-Type-Options",    "Medium", 10, "CWE-693",  4.3, "Missing X-Content-Type-Options - MIME sniffing attacks", "Add: X-Content-Type-Options: nosniff"),
                    ("Referrer-Policy",           "Medium",  8, "CWE-201",  3.7, "Missing Referrer-Policy - URL data leaks to third parties", "Add: Referrer-Policy: strict-origin-when-cross-origin"),
                    ("Permissions-Policy",        "Low",     5, "CWE-1021", 2.7, "Missing Permissions-Policy - no browser feature restrictions", "Add: Permissions-Policy: camera=(), microphone=(), geolocation=()"),
                };

                foreach (var (header, severity, deduction, cwe, cvss, desc, remedy) in checks)
                {
                    if (!present.ContainsKey(header))
                    {
                        missing.Add(header);
                        score -= deduction;
                        findings.Add(new VulnerabilityReport
                        {
                            Id = findingId++,
                            Severity = severity == "High" ? SeverityLevel.High : severity == "Medium" ? SeverityLevel.Medium : SeverityLevel.Low,
                            Category = VulnCategory.WeakHeaders,
                            Title = $"Missing {header} Header",
                            Description = desc,
                            AffectedPath = target.BaseUrl,
                            HttpMethod = "GET",
                            Remediation = remedy,
                            CvssScore = cvss,
                            CweId = cwe,
                            Confidence = 1.0,
                            Evidence = $"Header '{header}' absent from server response."
                        });
                    }
                }

                if (present.TryGetValue("Server", out var serverVal) && !string.IsNullOrWhiteSpace(serverVal))
                {
                    bool hasVersion = System.Text.RegularExpressions.Regex.IsMatch(serverVal, @"\d+\.\d+");
                    if (hasVersion)
                    {
                        score -= 5;
                        findings.Add(new VulnerabilityReport
                        {
                            Id = findingId++, Severity = SeverityLevel.Low,
                            Category = VulnCategory.SecurityMisconfiguration,
                            Title = "Server Version Disclosure",
                            Description = $"Server header reveals version: '{serverVal}'",
                            AffectedPath = target.BaseUrl, Evidence = $"Server: {serverVal}",
                            Remediation = "Remove version from Server header. nginx: server_tokens off; Apache: ServerTokens Prod",
                            CvssScore = 3.7, CweId = "CWE-200", Confidence = 1.0
                        });
                    }
                }

                if (present.ContainsKey("X-Powered-By"))
                {
                    score -= 5;
                    findings.Add(new VulnerabilityReport
                    {
                        Id = findingId++, Severity = SeverityLevel.Low,
                        Category = VulnCategory.SecurityMisconfiguration,
                        Title = "Technology Disclosure via X-Powered-By",
                        Description = $"X-Powered-By: {present["X-Powered-By"]}",
                        AffectedPath = target.BaseUrl, Evidence = $"X-Powered-By: {present["X-Powered-By"]}",
                        Remediation = "Remove X-Powered-By. PHP: expose_php=Off; Express: app.disable('x-powered-by')",
                        CvssScore = 3.1, CweId = "CWE-200", Confidence = 1.0
                    });
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                findings.Add(new VulnerabilityReport
                {
                    Id = findingId++, Severity = SeverityLevel.Info, Category = VulnCategory.WeakHeaders,
                    Title = "Header Analysis Error", Description = $"Could not analyze headers: {ex.Message}",
                    AffectedPath = target.BaseUrl, Confidence = 1.0
                });
            }

            return new HeaderReport
            {
                Url = target.BaseUrl, PresentHeaders = present,
                MissingHeaders = missing, Findings = findings, Score = Math.Max(0, score)
            };
        }
    }
}
