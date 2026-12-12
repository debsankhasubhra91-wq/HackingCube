using System;
using System.Collections.Generic;
using System.Linq;
using desktop_csharp.Core;

namespace desktop_csharp.Services
{
    public class ComplianceEngine
    {
        public GlobalComplianceAudit EvaluateCompliance(
            string targetUrl,
            List<VulnerabilityReport> findings,
            SslReport? sslReport = null,
            HeaderReport? headerReport = null)
        {
            var audit = new GlobalComplianceAudit
            {
                TargetUrl = targetUrl,
                AuditDate = DateTime.UtcNow
            };

            var openFindings = findings.Where(f => f.Status == FindingStatus.Open).ToList();

            // 1. Evaluate PCI-DSS v4.0
            audit.Frameworks.Add(EvaluatePciDss(openFindings, sslReport, headerReport));

            // 2. Evaluate HIPAA Security Rule
            audit.Frameworks.Add(EvaluateHipaa(openFindings, sslReport, headerReport));

            // 3. Evaluate OWASP Top 10 (2021)
            audit.Frameworks.Add(EvaluateOwaspTop10(openFindings));

            // 4. Evaluate CIS Benchmarks
            audit.Frameworks.Add(EvaluateCisControls(openFindings, sslReport, headerReport));

            // 5. Evaluate ISO 27001
            audit.Frameworks.Add(ScoreIso27001(openFindings, sslReport, headerReport));

            // 6. Evaluate SOC 2 Type II
            audit.Frameworks.Add(ScoreSoc2TypeII(openFindings, sslReport, headerReport));

            // Calculate overall score
            int avgScore = (int)audit.Frameworks.Average(f => f.ScorePercent);
            audit.OverallComplianceScore = Math.Clamp(avgScore, 0, 100);

            audit.Grade = audit.OverallComplianceScore switch
            {
                >= 95 => "A+",
                >= 85 => "A",
                >= 70 => "B",
                >= 55 => "C",
                >= 40 => "D",
                _ => "F"
            };

            return audit;
        }

        private ComplianceFrameworkResult EvaluatePciDss(
            List<VulnerabilityReport> findings, SslReport? ssl, HeaderReport? headers)
        {
            var result = new ComplianceFrameworkResult
            {
                Framework = ComplianceFramework.PciDss,
                FrameworkName = "PCI-DSS",
                Version = "v4.0"
            };

            // Req 6.4.1 / 6.5.1: Injection flaws
            var injectionFlaws = findings.Where(f => 
                f.Category == VulnCategory.SqlInjection || 
                f.Category == VulnCategory.NoSqlInjection ||
                f.Category == VulnCategory.Unknown ||
                f.Category == VulnCategory.LocalFileInclusion).ToList();

            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "PCI-DSS v4.0",
                SectionId = "Req 6.5.1",
                Title = "Injection Flaw Prevention (SQLi, CMDi, LFI)",
                Description = "Address common software vulnerabilities in public-facing web applications including injection flaws.",
                Status = injectionFlaws.Count == 0 ? ComplianceStatus.Pass : ComplianceStatus.Fail,
                FindingsSummary = injectionFlaws.Count == 0 ? "Compliant. Zero injection vulnerabilities detected." : $"NON-COMPLIANT: {injectionFlaws.Count} injection vulnerability(s) discovered.",
                RemediationGuidance = "Use parameterized queries, strictly validate user input, and sanitize system execution calls."
            });

            // Req 6.5.7: Cross-Site Scripting (XSS)
            var xssFlaws = findings.Where(f => f.Category == VulnCategory.CrossSiteScripting).ToList();
            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "PCI-DSS v4.0",
                SectionId = "Req 6.5.7",
                Title = "Cross-Site Scripting (XSS) Mitigation",
                Description = "Prevent reflected, stored, and DOM-based cross-site scripting vulnerabilities.",
                Status = xssFlaws.Count == 0 ? ComplianceStatus.Pass : ComplianceStatus.Fail,
                FindingsSummary = xssFlaws.Count == 0 ? "Compliant. Zero XSS vulnerabilities found." : $"NON-COMPLIANT: {xssFlaws.Count} XSS vulnerability(s) identified.",
                RemediationGuidance = "Context-encode all untrusted input before rendering and deploy a robust Content-Security-Policy."
            });

            // Req 4.1.2: Strong Cryptography & TLS
            ComplianceStatus tlsStatus;
            string tlsSummary;
            if (ssl == null)
            {
                tlsStatus = ComplianceStatus.ConditionalPass;
                tlsSummary = "TLS audit not yet executed — run a scan for full cryptographic verification.";
            }
            else
            {
                bool tlsFail = ssl.Warnings.Any(w => w.Contains("Outdated TLS") || w.Contains("EXPIRED") || w.Contains("self-signed")) || !ssl.HasHsts;
                tlsStatus = !tlsFail ? ComplianceStatus.Pass : ComplianceStatus.Fail;
                tlsSummary = !tlsFail ? "Compliant. Modern TLS enabled with valid certificate." : "NON-COMPLIANT: Insecure cryptographic protocol, missing HSTS, or invalid certificate.";
            }
            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "PCI-DSS v4.0",
                SectionId = "Req 4.1.2",
                Title = "Strong Cryptography in Transit (TLS 1.2+ / HSTS)",
                Description = "Use strong cryptography and secure protocols to protect sensitive cardholder data during transmission.",
                Status = tlsStatus,
                FindingsSummary = tlsSummary,
                RemediationGuidance = "Disable TLS 1.0/1.1, ensure trusted CA certificate, and enforce HTTP Strict Transport Security (HSTS)."
            });

            // Req 8.2.1: Authentication & Session Security
            var authFlaws = findings.Where(f =>
                f.Category == VulnCategory.BrokenAuthentication ||
                f.Category == VulnCategory.JwtVulnerability).ToList();
            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "PCI-DSS v4.0",
                SectionId = "Req 8.2.1",
                Title = "Authentication & Session Integrity",
                Description = "Ensure secure session management, strong cookie attributes, and credential protection.",
                Status = authFlaws.Count == 0 ? ComplianceStatus.Pass : ComplianceStatus.Fail,
                FindingsSummary = authFlaws.Count == 0 ? "Compliant. Secure cookies and authentication flags verified." : $"NON-COMPLIANT: {authFlaws.Count} authentication issue(s) identified.",
                RemediationGuidance = "Set HttpOnly, Secure, and SameSite flags on all session cookies."
            });

            FinalizeFramework(result);
            return result;
        }

        private ComplianceFrameworkResult EvaluateHipaa(
            List<VulnerabilityReport> findings, SslReport? ssl, HeaderReport? headers)
        {
            var result = new ComplianceFrameworkResult
            {
                Framework = ComplianceFramework.Hipaa,
                FrameworkName = "HIPAA Security Rule",
                Version = "45 CFR Part 164"
            };

            // 164.312(e)(1) Transmission Security
            ComplianceStatus txStatus;
            string txSummary;
            if (ssl == null)
            {
                txStatus = ComplianceStatus.ConditionalPass;
                txSummary = "TLS audit not yet executed — run a scan to verify transmission encryption.";
            }
            else
            {
                bool transmissionSecure = !ssl.Warnings.Any(w => w.Contains("HTTP, not HTTPS")) && ssl.HasHsts;
                txStatus = transmissionSecure ? ComplianceStatus.Pass : ComplianceStatus.Fail;
                txSummary = transmissionSecure ? "Compliant. Secure HTTPS transmission enforced." : "NON-COMPLIANT: Unencrypted traffic or missing transmission transport guards.";
            }
            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "HIPAA § 164.312(e)(1)",
                SectionId = "Transmission Security",
                Title = "End-to-End Encryption of ePHI in Transit",
                Description = "Implement technical security measures to guard against unauthorized access to electronic protected health information (ePHI).",
                Status = txStatus,
                FindingsSummary = txSummary,
                RemediationGuidance = "Enforce HTTPS redirect and activate HSTS with preload directives."
            });

            // 164.312(a)(1) Access Control
            var accessViolations = findings.Where(f => 
                f.Category == VulnCategory.BrokenAuthentication || 
                f.Category == VulnCategory.CorsMisconfiguration ||
                f.Category == VulnCategory.HttpMethodTampering).ToList();

            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "HIPAA § 164.312(a)(1)",
                SectionId = "Access Control",
                Title = "Unique User Identification & Access Restrictions",
                Description = "Implement technical policies and procedures for electronic information systems that maintain ePHI to allow access only to authorized personnel.",
                Status = accessViolations.Count == 0 ? ComplianceStatus.Pass : ComplianceStatus.Fail,
                FindingsSummary = accessViolations.Count == 0 ? "Compliant. Access control barriers verified." : $"NON-COMPLIANT: {accessViolations.Count} broken access control issue(s) found.",
                RemediationGuidance = "Validate API authorization checks on each request and lock down permissive CORS headers."
            });

            // 164.312(c)(1) Integrity Controls
            var integrityViolations = findings.Where(f => 
                f.Category == VulnCategory.SqlInjection || 
                f.Category == VulnCategory.NoSqlInjection ||
                f.Category == VulnCategory.CrossSiteRequestForgery || 
                f.Category == VulnCategory.Unknown).ToList();

            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "HIPAA § 164.312(c)(1)",
                SectionId = "Integrity Controls",
                Title = "Protection Against Unauthorized Data Alteration",
                Description = "Implement policies and procedures to protect electronic protected health information from improper alteration or destruction.",
                Status = integrityViolations.Count == 0 ? ComplianceStatus.Pass : ComplianceStatus.Fail,
                FindingsSummary = integrityViolations.Count == 0 ? "Compliant. Anti-tampering controls intact." : $"NON-COMPLIANT: {integrityViolations.Count} data integrity violation(s) identified.",
                RemediationGuidance = "Deploy anti-CSRF tokens and enforce strict input validation to avoid database corruption."
            });

            FinalizeFramework(result);
            return result;
        }

        private ComplianceFrameworkResult EvaluateOwaspTop10(List<VulnerabilityReport> findings)
        {
            var result = new ComplianceFrameworkResult
            {
                Framework = ComplianceFramework.OwaspTop10,
                FrameworkName = "OWASP Top 10",
                Version = "2021"
            };

            var categories = new Dictionary<string, (string Title, VulnCategory[] Cats)>
            {
                ["A01:2021"] = ("Broken Access Control", new[] { VulnCategory.BrokenAccessControl, VulnCategory.InsecureDirectObject, VulnCategory.CorsMisconfiguration, VulnCategory.HttpMethodTampering, VulnCategory.OpenRedirect, VulnCategory.CrossSiteRequestForgery }),
                ["A02:2021"] = ("Cryptographic Failures", new[] { VulnCategory.SensitiveDataExposure, VulnCategory.CryptographicFailure, VulnCategory.InformationDisclosure }),
                ["A03:2021"] = ("Injection", new[] { VulnCategory.SqlInjection, VulnCategory.NoSqlInjection, VulnCategory.CrossSiteScripting, VulnCategory.Unknown, VulnCategory.LocalFileInclusion, VulnCategory.GraphQL }),
                ["A05:2021"] = ("Security Misconfiguration", new[] { VulnCategory.SecurityMisconfiguration, VulnCategory.WeakHeaders, VulnCategory.SubdomainTakeover }),
                ["A07:2021"] = ("Identification and Authentication Failures", new[] { VulnCategory.BrokenAuthentication, VulnCategory.JwtVulnerability }),
                ["A10:2021"] = ("Server-Side Request Forgery (SSRF)", new[] { VulnCategory.ServerSideRequestForgery })
            };

            foreach (var kvp in categories)
            {
                var matched = findings.Where(f => kvp.Value.Cats.Contains(f.Category)).ToList();
                result.Requirements.Add(new ComplianceRequirement
                {
                    Standard = "OWASP Top 10",
                    SectionId = kvp.Key,
                    Title = kvp.Value.Title,
                    Description = $"Defense against {kvp.Value.Title} across all exposed endpoints.",
                    Status = matched.Count == 0 ? ComplianceStatus.Pass : ComplianceStatus.Fail,
                    FindingsSummary = matched.Count == 0 ? "Compliant. No active vulnerabilities mapped to this category." : $"NON-COMPLIANT: {matched.Count} vulnerability(s) mapped to {kvp.Key}.",
                    RemediationGuidance = "Review remediation recommendations in the technical audit report."
                });
            }

            FinalizeFramework(result);
            return result;
        }

        private ComplianceFrameworkResult EvaluateCisControls(
            List<VulnerabilityReport> findings, SslReport? ssl, HeaderReport? headers)
        {
            var result = new ComplianceFrameworkResult
            {
                Framework = ComplianceFramework.CisBenchmarks,
                FrameworkName = "CIS Benchmarks",
                Version = "v8"
            };

            // CIS Control 3: Data Protection
            var leakedSecrets = findings.Where(f =>
                f.Category == VulnCategory.SensitiveDataExposure ||
                f.Category == VulnCategory.InformationDisclosure).ToList();
            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "CIS Control 3",
                SectionId = "Control 3.11",
                Title = "Prevent Exposure of Secrets & Credentials",
                Description = "Ensure sensitive tokens, API credentials, and private keys are never exposed in public repositories or web roots.",
                Status = leakedSecrets.Count == 0 ? ComplianceStatus.Pass : ComplianceStatus.Fail,
                FindingsSummary = leakedSecrets.Count == 0 ? "Compliant. Zero leaked secrets or credentials." : $"NON-COMPLIANT: {leakedSecrets.Count} leaked secrets discovered.",
                RemediationGuidance = "Revoke exposed API keys immediately and store sensitive secrets in secure vault environments."
            });

            // CIS Control 4: Secure Configuration
            bool headersGood = headers == null || headers.Score >= 75;
            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "CIS Control 4",
                SectionId = "Control 4.1",
                Title = "Establish Secure HTTP Configurations & Defensive Headers",
                Description = "Harden web application configurations by mandating Content-Security-Policy, anti-framing, and MIME protections.",
                Status = headersGood ? ComplianceStatus.Pass : ComplianceStatus.ConditionalPass,
                FindingsSummary = headersGood ? "Compliant. Hardened HTTP security headers detected." : "WARNING: Weak HTTP header hardening score.",
                RemediationGuidance = "Deploy strict Content-Security-Policy, X-Frame-Options: DENY, and X-Content-Type-Options: nosniff."
            });

            FinalizeFramework(result);
            return result;
        }

        private ComplianceScore ScoreIso27001(
            List<VulnerabilityReport> findings, SslReport? ssl, HeaderReport? headers)
        {
            var result = new ComplianceScore
            {
                Framework = ComplianceFramework.Iso27001,
                FrameworkName = "ISO 27001",
                Version = "2022"
            };

            // A.9 Access Control
            // Score 0 if BrokenAuthentication findings exist, 100 otherwise
            var authFlaws = findings.Where(f => 
                f.Category == VulnCategory.BrokenAuthentication ||
                f.Category == VulnCategory.BrokenAccessControl).ToList();
            bool a9Pass = authFlaws.Count == 0;
            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "ISO 27001:2022",
                SectionId = "A.9",
                Title = "Access Control",
                Description = "Limit access to information and information processing facilities according to business requirements.",
                Status = a9Pass ? ComplianceStatus.Pass : ComplianceStatus.Fail,
                FindingsSummary = a9Pass 
                    ? "Compliant. Zero broken authentication or unauthorized access flaws detected." 
                    : $"NON-COMPLIANT: {authFlaws.Count} authentication/access control issue(s) discovered.",
                RemediationGuidance = "Enforce strong authentication mechanisms, secure session management, and principle of least privilege."
            });

            // A.10 Cryptography  
            // Score based on SSL: 0 if ssl has critical issues or TLS < 1.2, 100 if TLS 1.3
            ComplianceStatus a10Status;
            string a10Summary;
            if (ssl == null)
            {
                a10Status = ComplianceStatus.ConditionalPass;
                a10Summary = "CONDITIONAL PASS: SSL/TLS audit not yet executed — run a scan for full verification.";
            }
            else
            {
                bool sslCritical = ssl.Warnings.Any(w => w.Contains("Outdated TLS", StringComparison.OrdinalIgnoreCase) || 
                                                          w.Contains("EXPIRED", StringComparison.OrdinalIgnoreCase) || 
                                                          w.Contains("self-signed", StringComparison.OrdinalIgnoreCase) || 
                                                          w.Contains("HTTP, not HTTPS", StringComparison.OrdinalIgnoreCase)) ||
                                   (ssl.Protocol != null && (ssl.Protocol.Contains("1.0") || ssl.Protocol.Contains("1.1")));
                bool tls13 = ssl.SupportsTls13 || (ssl.Protocol != null && ssl.Protocol.Contains("1.3"));
                if (sslCritical)
                {
                    a10Status = ComplianceStatus.Fail;
                    a10Summary = "NON-COMPLIANT: Critical SSL/TLS vulnerabilities, outdated TLS protocol (< 1.2), or missing transport encryption.";
                }
                else if (tls13)
                {
                    a10Status = ComplianceStatus.Pass;
                    a10Summary = "Compliant. Modern TLS 1.3 protocol supported with valid cryptographic certificates.";
                }
                else
                {
                    a10Status = ComplianceStatus.ConditionalPass;
                    a10Summary = "CONDITIONAL PASS: TLS 1.2 in use. Upgrade to TLS 1.3 recommended for optimal cryptographic resilience.";
                }
            }

            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "ISO 27001:2022",
                SectionId = "A.10",
                Title = "Cryptography",
                Description = "Ensure proper and effective use of cryptography to protect the confidentiality, authenticity and integrity of information.",
                Status = a10Status,
                FindingsSummary = a10Summary,
                RemediationGuidance = "Enforce TLS 1.3, disable deprecated cipher suites, and verify trusted CA certificates with HSTS."
            });

            // A.12 Operations Security
            // Score 0 if any SensitiveDataExposure or directory findings exist, 100 otherwise
            var opsFlaws = findings.Where(f => 
                f.Category == VulnCategory.SensitiveDataExposure || 
                f.Category == VulnCategory.InformationDisclosure ||
                f.Title.Contains("Directory", StringComparison.OrdinalIgnoreCase) ||
                f.Title.Contains("Sensitive File Exposed", StringComparison.OrdinalIgnoreCase) ||
                f.Title.Contains("Admin Panel Discovered", StringComparison.OrdinalIgnoreCase) ||
                f.Description.Contains("Directory", StringComparison.OrdinalIgnoreCase)).ToList();
            bool a12Pass = opsFlaws.Count == 0;
            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "ISO 27001:2022",
                SectionId = "A.12",
                Title = "Operations Security",
                Description = "Ensure correct and secure operations of information processing facilities and prevent data leakage.",
                Status = a12Pass ? ComplianceStatus.Pass : ComplianceStatus.Fail,
                FindingsSummary = a12Pass 
                    ? "Compliant. Zero sensitive data exposure or directory listing vulnerabilities." 
                    : $"NON-COMPLIANT: {opsFlaws.Count} sensitive data exposure or directory listing flaw(s) identified.",
                RemediationGuidance = "Disable directory browsing, prevent indexing of sensitive files, and sanitize debug and log outputs."
            });

            // A.14 System Acquisition, Development and Maintenance
            // Score based on injection findings (SqlInjection, CrossSiteScripting, LocalFileInclusion)
            var injectionFlaws = findings.Where(f => 
                f.Category == VulnCategory.SqlInjection || 
                f.Category == VulnCategory.NoSqlInjection ||
                f.Category == VulnCategory.CrossSiteScripting || 
                f.Category == VulnCategory.LocalFileInclusion).ToList();
            ComplianceStatus a14Status = injectionFlaws.Count == 0 
                ? ComplianceStatus.Pass 
                : (injectionFlaws.Count <= 2 ? ComplianceStatus.ConditionalPass : ComplianceStatus.Fail);
            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "ISO 27001:2022",
                SectionId = "A.14",
                Title = "System Acquisition, Development and Maintenance",
                Description = "Ensure security is designed and implemented within the development lifecycle of information systems.",
                Status = a14Status,
                FindingsSummary = injectionFlaws.Count == 0 
                    ? "Compliant. Zero injection flaws (SQLi, XSS, LFI) detected." 
                    : $"NON-COMPLIANT: {injectionFlaws.Count} injection vulnerability(s) discovered in application endpoints.",
                RemediationGuidance = "Implement parameterized queries, context-aware output encoding, and validate file paths against allowlists."
            });

            // A.18 Compliance
            // Score based on total critical/high finding count: 0 criticals = 100, 1-2 = 60, 3+ = 20
            int critHighCount = findings.Count(f => f.Severity == SeverityLevel.Critical || f.Severity == SeverityLevel.High);
            ComplianceStatus a18Status = critHighCount == 0 
                ? ComplianceStatus.Pass 
                : (critHighCount <= 2 ? ComplianceStatus.ConditionalPass : ComplianceStatus.Fail);
            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "ISO 27001:2022",
                SectionId = "A.18",
                Title = "Compliance",
                Description = "Avoid breaches of legal, statutory, regulatory or contractual obligations related to information security.",
                Status = a18Status,
                FindingsSummary = critHighCount == 0 
                    ? "Compliant. Zero critical or high severity security vulnerabilities detected." 
                    : (critHighCount <= 2 
                        ? $"WARNING: {critHighCount} critical/high vulnerability(s) detected requiring prompt remediation." 
                        : $"NON-COMPLIANT: {critHighCount} critical/high vulnerabilities discovered."),
                RemediationGuidance = "Remediate all high and critical severity findings to maintain legal and regulatory compliance."
            });

            FinalizeFramework(result);
            return result;
        }

        private ComplianceFrameworkResult EvaluateIso27001(
            List<VulnerabilityReport> findings, SslReport? ssl, HeaderReport? headers) => ScoreIso27001(findings, ssl, headers);

        private ComplianceScore ScoreSoc2TypeII(
            List<VulnerabilityReport> findings, SslReport? ssl, HeaderReport? headers)
        {
            var result = new ComplianceScore
            {
                Framework = ComplianceFramework.Soc2TypeII,
                FrameworkName = "SOC 2 Type II",
                Version = "Trust Services Criteria"
            };

            // CC6 Logical and Physical Access Controls
            var accessFlaws = findings.Where(f => 
                f.Category == VulnCategory.BrokenAuthentication || 
                f.Category == VulnCategory.BrokenAccessControl || 
                f.Category == VulnCategory.InsecureDirectObject ||
                f.Category == VulnCategory.CorsMisconfiguration).ToList();
            bool cc6Pass = accessFlaws.Count == 0;
            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "SOC 2 Type II",
                SectionId = "CC6",
                Title = "Logical and Physical Access Controls",
                Description = "Implement logical access security software, infrastructure, and architectures over protected information assets.",
                Status = cc6Pass ? ComplianceStatus.Pass : ComplianceStatus.Fail,
                FindingsSummary = cc6Pass 
                    ? "Compliant. Strict logical access controls and authorization boundaries verified." 
                    : $"NON-COMPLIANT: {accessFlaws.Count} access control / authentication vulnerability(s) identified.",
                RemediationGuidance = "Enforce centralized authentication, multi-factor authorization, and strict object-level access controls."
            });

            // CC7 System Operations  
            var opsFlaws = findings.Where(f => 
                f.Category == VulnCategory.SecurityMisconfiguration || 
                f.Category == VulnCategory.LoggingMonitoringFailure ||
                f.Category == VulnCategory.WeakHeaders).ToList();
            bool headersGood = headers == null || headers.Score >= 70;
            bool cc7Pass = opsFlaws.Count == 0 && headersGood;
            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "SOC 2 Type II",
                SectionId = "CC7",
                Title = "System Operations & Anomaly Detection",
                Description = "Manage system operations, detect anomalies, and monitor system components against security misconfigurations.",
                Status = cc7Pass ? ComplianceStatus.Pass : (opsFlaws.Count <= 1 ? ComplianceStatus.ConditionalPass : ComplianceStatus.Fail),
                FindingsSummary = cc7Pass 
                    ? "Compliant. Defensive system configuration and security monitoring intact." 
                    : "NON-COMPLIANT: System misconfigurations or inadequate HTTP security header defenses identified.",
                RemediationGuidance = "Deploy defensive HTTP headers, harden server configurations, and activate comprehensive event logging."
            });

            // CC8 Change Management
            var changeFlaws = findings.Where(f => 
                f.Category == VulnCategory.SoftwareDataIntegrity || 
                f.Category == VulnCategory.SubdomainTakeover ||
                f.Category == VulnCategory.SqlInjection ||
                f.Category == VulnCategory.NoSqlInjection).ToList();
            bool cc8Pass = changeFlaws.Count == 0;
            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "SOC 2 Type II",
                SectionId = "CC8",
                Title = "Change Management & Software Integrity",
                Description = "Authorize, design, develop, configure, test, and implement changes to software and infrastructure securely.",
                Status = cc8Pass ? ComplianceStatus.Pass : ComplianceStatus.Fail,
                FindingsSummary = cc8Pass 
                    ? "Compliant. No software integrity violations or uncontrolled infrastructure takeover risks." 
                    : $"NON-COMPLIANT: {changeFlaws.Count} software integrity or change-control issue(s) identified.",
                RemediationGuidance = "Incorporate automated SAST/DAST testing into CI/CD pipelines and verify code integrity before deployment."
            });

            // CC9 Risk Mitigation
            var riskFlaws = findings.Where(f => 
                f.Category == VulnCategory.ServerSideRequestForgery || 
                f.Category == VulnCategory.CrossSiteRequestForgery || 
                f.Category == VulnCategory.SensitiveDataExposure ||
                f.Category == VulnCategory.CryptographicFailure).ToList();
            bool cc9Pass = riskFlaws.Count == 0;
            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "SOC 2 Type II",
                SectionId = "CC9",
                Title = "Risk Mitigation & Vulnerability Management",
                Description = "Identify, assess, and mitigate risks arising from vulnerabilities, external dependencies, and business disruptions.",
                Status = cc9Pass ? ComplianceStatus.Pass : ComplianceStatus.Fail,
                FindingsSummary = cc9Pass 
                    ? "Compliant. Vulnerability risks identified are within acceptable risk tolerances." 
                    : $"NON-COMPLIANT: {riskFlaws.Count} unmitigated threat vector(s) (SSRF, CSRF, data leakage) detected.",
                RemediationGuidance = "Mitigate identified threat vectors with CSRF protection, network segmentation for SSRF, and credential rotation."
            });

            // A1 Availability
            bool sslExpired = ssl != null && (ssl.CertExpiry < DateTime.UtcNow || ssl.Warnings.Any(w => w.Contains("EXPIRED", StringComparison.OrdinalIgnoreCase)));
            int criticalCount = findings.Count(f => f.Severity == SeverityLevel.Critical);
            bool a1Pass = !sslExpired && criticalCount == 0;
            result.Requirements.Add(new ComplianceRequirement
            {
                Standard = "SOC 2 Type II",
                SectionId = "A1",
                Title = "Availability & Service Continuity",
                Description = "Maintain operational uptime, system resilience, and prevent service disruptions or certificate outages.",
                Status = a1Pass ? ComplianceStatus.Pass : ComplianceStatus.Fail,
                FindingsSummary = a1Pass 
                    ? "Compliant. System resilience verified without critical outages or expired transport certificates." 
                    : "NON-COMPLIANT: Service disruption risk detected (expired SSL certificate or critical availability vulnerabilities).",
                RemediationGuidance = "Renew expiring certificates, monitor service uptime, and patch critical vulnerabilities immediately."
            });

            FinalizeFramework(result);
            return result;
        }

        private ComplianceFrameworkResult EvaluateSoc2TypeII(
            List<VulnerabilityReport> findings, SslReport? ssl, HeaderReport? headers) => ScoreSoc2TypeII(findings, ssl, headers);

        public System.Threading.Tasks.Task<GlobalComplianceAudit> RunComplianceAsync(
            string targetUrl,
            List<VulnerabilityReport> findings,
            SslReport? sslReport = null,
            HeaderReport? headerReport = null)
        {
            return System.Threading.Tasks.Task.FromResult(EvaluateCompliance(targetUrl, findings, sslReport, headerReport));
        }

        private void FinalizeFramework(ComplianceFrameworkResult result)
        {
            result.TotalRequirements = result.Requirements.Count;
            result.PassedRequirements = result.Requirements.Count(r => r.Status == ComplianceStatus.Pass);
            result.FailedRequirements = result.Requirements.Count(r => r.Status == ComplianceStatus.Fail);
            int conditionalCount = result.Requirements.Count(r => r.Status == ComplianceStatus.ConditionalPass);

            if (result.TotalRequirements > 0)
            {
                double weighted = result.PassedRequirements + (conditionalCount * 0.5);
                result.ScorePercent = (int)Math.Round(weighted / result.TotalRequirements * 100);
            }

            if (result.FailedRequirements == 0)
                result.OverallStatus = conditionalCount > 0 ? ComplianceStatus.ConditionalPass : ComplianceStatus.Pass;
            else if (result.FailedRequirements <= 1)
                result.OverallStatus = ComplianceStatus.ConditionalPass;
            else
                result.OverallStatus = ComplianceStatus.Fail;
        }
    }
}
