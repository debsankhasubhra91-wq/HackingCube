using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using desktop_csharp.Core;

namespace desktop_csharp.Services
{
    /// <summary>
    /// Smart Logic Service — Two-layer false positive elimination:
    ///   Layer 1: Honeypot penalty (from pre-scan deception analysis)
    ///   Layer 2: Per-finding verification via FindingVerifier control probes
    /// </summary>
    public class SmartLogicService : ISmartLogic
    {
        private const double ConfidenceThreshold = 0.55;
        private readonly int _baseDelayMs;
        private readonly int _timeoutMs;

        public SmartLogicService(int baseDelayMs = 200, int timeoutMs = 15000)
        {
            _baseDelayMs = baseDelayMs;
            _timeoutMs   = timeoutMs;
        }

        public async Task<List<VulnerabilityReport>> FilterFalsePositivesAsync(
            List<VulnerabilityReport> rawFindings, CancellationToken ct = default,
            HoneypotDetectionResult? honeypotResult = null)
        {
            ct.ThrowIfCancellationRequested();

            double penalty = honeypotResult?.ConfidencePenalty ?? 1.0;

            // ── Layer 1: Confirmed honeypot (penalty = 0.0) → suppress ALL instantly ──
            if (penalty <= 0.0)
            {
                foreach (var f in rawFindings)
                {
                    f.Confidence = 0.0;
                    f.Status     = FindingStatus.FalsePositive;
                    f.Evidence   = $"[⛔ HONEYPOT CONFIRMED (score {honeypotResult?.SuspicionScore}/100) — " +
                                   $"Finding suppressed. This target is a deception system.] " + f.Evidence;
                }
                return rawFindings;
            }

            // ── Layer 1b: Suspicious target — apply penalty before verification ──────
            if (penalty < 1.0)
            {
                foreach (var f in rawFindings)
                {
                    f.Confidence = Math.Round(f.Confidence * penalty, 3);
                    f.Evidence   = $"[⚠ DECEPTION WARNING: Suspicion score {honeypotResult?.SuspicionScore}/100, " +
                                   $"confidence reduced by {(1.0 - penalty) * 100:F0}%] " + f.Evidence;
                }
            }

            // ── Layer 2: Per-finding control probe verification ───────────────────────
            // Only verify findings that still have meaningful confidence after penalty
            var verifiableFindings = rawFindings
                .Where(f => f.Confidence >= 0.3 && f.Status != FindingStatus.FalsePositive)
                .ToList();

            if (verifiableFindings.Count > 0)
            {
                try
                {
                    using var verifier = new FindingVerifier(_timeoutMs);
                    await verifier.VerifyFindingsAsync(verifiableFindings, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (OperationCanceledException) { /* Verification budget expired — continue */ }
                catch { /* Never crash the filter */ }
            }

            // ── Final pass: apply threshold ──────────────────────────────────────────
            foreach (var finding in rawFindings)
            {
                ct.ThrowIfCancellationRequested();
                if (finding.Status == FindingStatus.FalsePositive) continue;
                finding.Status = finding.Confidence >= ConfidenceThreshold
                    ? FindingStatus.Open
                    : FindingStatus.FalsePositive;
            }

            return rawFindings;
        }

        public List<VulnerabilityReport> DeduplicateFindings(List<VulnerabilityReport> findings)
        {
            return findings
                .GroupBy(f => $"{f.Category}|{f.Title}|{f.AffectedPath}|{f.VulnerableParameter}")
                .Select(g => g.OrderByDescending(f => f.Confidence).First())
                .ToList();
        }
    }
}
