using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using desktop_csharp.Core;

namespace desktop_csharp.Services
{
    public class IntruderEngine : IDisposable
    {
        private readonly HttpClient _client;
        private CancellationTokenSource? _cts;
        private bool _isRunning;

        public event Action<IntruderResult>? OnResultReceived;
        public event Action<IntruderProgress>? OnProgressUpdated;
        public event Action<string>? OnLog;

        public bool IsRunning => _isRunning;

        public IntruderEngine()
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                MaxConnectionsPerServer = 50,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                ConnectTimeout = TimeSpan.FromSeconds(4),
                SslOptions = new System.Net.Security.SslClientAuthenticationOptions
                {
                    RemoteCertificateValidationCallback = delegate { return true; }
                }
            };

            _client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(10)
            };
            _client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) HackingCube/5.0-Intruder");
        }

        public async Task RunAttackAsync(IntruderConfig config, CancellationToken externalCt = default)
        {
            if (_isRunning) return;
            _isRunning = true;

            _cts?.Dispose();
            _cts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
            var ct = _cts.Token;

            var tasksToExecute = GenerateAttackTasks(config);
            int total = tasksToExecute.Count;
            int completed = 0;
            int successCount = 0;
            int errorCount = 0;
            int requestIdCounter = 0;

            OnLog?.Invoke($"[INTRUDER] Starting {config.AttackType} attack with {total} total requests (Concurrency: {config.MaxConcurrency})...");

            var swTotal = Stopwatch.StartNew();
            using var sem = new SemaphoreSlim(Math.Max(1, config.MaxConcurrency));

            try
            {
                var runningTasks = tasksToExecute.Select(taskData => Task.Run(async () =>
                {
                    await sem.WaitAsync(ct);
                    int currentId = Interlocked.Increment(ref requestIdCounter);
                    var reqSw = Stopwatch.StartNew();

                    try
                    {
                        if (config.DelayMs > 0)
                        {
                            await Task.Delay(config.DelayMs, ct);
                        }

                        var result = await ExecuteSingleRequestAsync(currentId, taskData, config, ct, reqSw);
                        if (result.IsError)
                            Interlocked.Increment(ref errorCount);
                        else
                            Interlocked.Increment(ref successCount);

                        OnResultReceived?.Invoke(result);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
                    catch (Exception ex)
                    {
                        reqSw.Stop();
                        Interlocked.Increment(ref errorCount);
                        OnResultReceived?.Invoke(new IntruderResult
                        {
                            RequestId = currentId,
                            Payload = taskData.PayloadSummary,
                            StatusCode = 0,
                            StatusReason = "EXCEPTION",
                            IsError = true,
                            ErrorMessage = ex.Message,
                            ResponseTimeMs = reqSw.ElapsedMilliseconds
                        });
                    }
                    finally
                    {
                        sem.Release();
                        int done = Interlocked.Increment(ref completed);
                        
                        double rps = done > 0 && swTotal.Elapsed.TotalSeconds > 0
                            ? Math.Round(done / swTotal.Elapsed.TotalSeconds, 1)
                            : 0;

                        OnProgressUpdated?.Invoke(new IntruderProgress
                        {
                            Completed = done,
                            Total = total,
                            SuccessCount = successCount,
                            ErrorCount = errorCount,
                            RequestsPerSecond = rps
                        });
                    }
                }, ct)).ToArray();

                await Task.WhenAll(runningTasks);
                OnLog?.Invoke($"[INTRUDER] Attack completed in {swTotal.Elapsed.TotalSeconds:F1}s ({completed} requests executed).");
            }
            catch (OperationCanceledException)
            {
                OnLog?.Invoke("[INTRUDER] Attack cancelled by user.");
            }
            catch (Exception ex)
            {
                OnLog?.Invoke($"[INTRUDER] Attack terminated with error: {ex.Message}");
            }
            finally
            {
                _isRunning = false;
                swTotal.Stop();
            }
        }

        private async Task<IntruderResult> ExecuteSingleRequestAsync(
            int reqId, AttackTaskData taskData, IntruderConfig config, CancellationToken ct, Stopwatch reqSw)
        {
            string url = taskData.AppliedUrl;
            string headersRaw = taskData.AppliedHeaders;
            string bodyRaw = taskData.AppliedBody;

            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && 
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                url = "https://" + url;
            }

            using var req = new HttpRequestMessage(new HttpMethod(config.Method), url);

            if (!string.IsNullOrWhiteSpace(headersRaw))
            {
                var lines = headersRaw.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var line in lines)
                {
                    var parts = line.Split(new[] { ':' }, 2);
                    if (parts.Length == 2)
                    {
                        string k = parts[0].Trim();
                        string v = parts[1].Trim();
                        if (!k.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                        {
                            req.Headers.TryAddWithoutValidation(k, v);
                        }
                    }
                }
            }

            if (!string.IsNullOrEmpty(bodyRaw) &&
                (config.Method.Equals("POST", StringComparison.OrdinalIgnoreCase) ||
                 config.Method.Equals("PUT", StringComparison.OrdinalIgnoreCase) ||
                 config.Method.Equals("PATCH", StringComparison.OrdinalIgnoreCase)))
            {
                req.Content = new StringContent(bodyRaw, Encoding.UTF8);
                var ctLine = headersRaw.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                    .FirstOrDefault(l => l.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase));
                if (ctLine != null)
                {
                    var ctVal = ctLine.Split(new[] { ':' }, 2)[1].Trim();
                    try { req.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(ctVal); } catch { }
                }
            }

            using var reqTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (config.TimeoutMs > 0) reqTimeoutCts.CancelAfter(config.TimeoutMs);
            using var resp = await _client.SendAsync(req, reqTimeoutCts.Token);
            reqSw.Stop();

            long length = 0;
            string snippet = "";
            if (resp.Content != null)
            {
                var contentBytes = await resp.Content.ReadAsByteArrayAsync(reqTimeoutCts.Token);
                length = contentBytes.LongLength;
                snippet = Encoding.UTF8.GetString(contentBytes, 0, Math.Min(contentBytes.Length, 65536));
            }

            var headerSb = new StringBuilder();
            foreach (var h in resp.Headers)
                headerSb.AppendLine($"{h.Key}: {string.Join(", ", h.Value)}");
            foreach (var h in resp.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
                headerSb.AppendLine($"{h.Key}: {string.Join(", ", h.Value)}");

            return new IntruderResult
            {
                RequestId = reqId,
                Payload = taskData.PayloadSummary,
                Position = taskData.Position,
                StatusCode = (int)resp.StatusCode,
                StatusReason = resp.ReasonPhrase ?? "",
                ResponseLength = length,
                ResponseTimeMs = reqSw.ElapsedMilliseconds,
                IsError = false,
                ResponseHeaders = headerSb.ToString(),
                ResponseSnippet = snippet
            };
        }

        public void Cancel()
        {
            _cts?.Cancel();
        }

        private static string ApplyEncoding(string value, PayloadEncoding encoding) => encoding switch
        {
            PayloadEncoding.UrlEncode => Uri.EscapeDataString(value),
            PayloadEncoding.Base64 => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value)),
            PayloadEncoding.HtmlEntity => System.Net.WebUtility.HtmlEncode(value),
            _ => value
        };

        private List<AttackTaskData> GenerateAttackTasks(IntruderConfig config)
        {
            var tasks = new List<AttackTaskData>();
            var p1 = config.PayloadList1.Count > 0 ? config.PayloadList1 : new List<string> { "test" };
            var p2 = config.PayloadList2.Count > 0 ? config.PayloadList2 : new List<string> { "test" };

            // Find all marker pairs: §value§
            var markerRegex = new Regex(@"§([^§]*)§");

            string template = $"{config.Url}\n{config.Headers}\n{config.Body}";
            var matches = markerRegex.Matches(template);

            if (matches.Count == 0)
            {
                // Fallback: append payload to URL if no marker specified
                foreach (var item in p1)
                {
                    string encodedPayload = config.Encoding == PayloadEncoding.None
                        ? Uri.EscapeDataString(item)
                        : ApplyEncoding(item, config.Encoding);
                    tasks.Add(new AttackTaskData
                    {
                        PayloadSummary = item,
                        Position = "URL",
                        AppliedUrl = config.Url.Contains("?") ? $"{config.Url}&fuzz={encodedPayload}" : $"{config.Url}?fuzz={encodedPayload}",
                        AppliedHeaders = config.Headers,
                        AppliedBody = config.Body
                    });
                }
                return tasks;
            }

            switch (config.AttackType)
            {
                case IntruderAttackType.Sniper:
                    // Tests each marker position one-by-one with list 1, leaving others at default
                    for (int mIndex = 0; mIndex < matches.Count; mIndex++)
                    {
                        foreach (var payload in p1)
                        {
                            string encodedPayload = ApplyEncoding(payload, config.Encoding);
                            tasks.Add(BuildTaskWithReplacement(config, (idx, defaultVal) => idx == mIndex ? encodedPayload : defaultVal, payload, $"Pos {mIndex + 1}"));
                        }
                    }
                    break;

                case IntruderAttackType.BatteringRam:
                    // Injects the same payload into all markers simultaneously
                    foreach (var payload in p1)
                    {
                        string encodedPayload = ApplyEncoding(payload, config.Encoding);
                        tasks.Add(BuildTaskWithReplacement(config, (idx, defaultVal) => encodedPayload, payload, "All"));
                    }
                    break;

                case IntruderAttackType.Pitchfork:
                    // Injects item i of list 1 into marker 1, item i of list 2 into marker 2 (if >= 2 markers)
                    int count = matches.Count == 1 ? p1.Count : Math.Min(p1.Count, p2.Count);
                    for (int i = 0; i < count; i++)
                    {
                        string val1 = p1[i];
                        string val2 = i < p2.Count ? p2[i] : "";
                        string encVal1 = ApplyEncoding(val1, config.Encoding);
                        string encVal2 = ApplyEncoding(val2, config.Encoding);
                        string summary = matches.Count == 1 ? val1 : $"{val1} | {val2}";
                        tasks.Add(BuildTaskWithReplacement(config, (idx, defaultVal) => idx == 0 ? encVal1 : (idx == 1 ? encVal2 : defaultVal), summary, "1,2"));
                    }
                    break;

                case IntruderAttackType.ClusterBomb:
                    // Permutations of all elements from list 1 and list 2
                    if (matches.Count == 1)
                    {
                        foreach (var val1 in p1)
                        {
                            string encVal1 = ApplyEncoding(val1, config.Encoding);
                            tasks.Add(BuildTaskWithReplacement(config, (idx, defaultVal) => encVal1, val1, "Pos 1"));
                        }
                    }
                    else
                    {
                        foreach (var val1 in p1)
                        {
                            foreach (var val2 in p2)
                            {
                                string encVal1 = ApplyEncoding(val1, config.Encoding);
                                string encVal2 = ApplyEncoding(val2, config.Encoding);
                                tasks.Add(BuildTaskWithReplacement(config, (idx, defaultVal) => idx == 0 ? encVal1 : (idx == 1 ? encVal2 : defaultVal), $"{val1} x {val2}", "1 x 2"));
                            }
                        }
                    }
                    break;
            }

            return tasks;
        }

        private AttackTaskData BuildTaskWithReplacement(
            IntruderConfig config, Func<int, string, string> getReplacement, string summary, string position)
        {
            string ReplaceIn(string input, ref int markerIdx)
            {
                var sb = new StringBuilder();
                int lastPos = 0;
                var rx = new Regex(@"§([^§]*)§");
                var localMatches = rx.Matches(input);

                foreach (Match m in localMatches)
                {
                    sb.Append(input.Substring(lastPos, m.Index - lastPos));
                    string defaultVal = m.Groups[1].Value;
                    string replacement = getReplacement(markerIdx++, defaultVal);
                    sb.Append(replacement);
                    lastPos = m.Index + m.Length;
                }
                sb.Append(input.Substring(lastPos));
                return sb.ToString();
            }

            int index = 0;
            string url = ReplaceIn(config.Url, ref index);
            string headers = ReplaceIn(config.Headers, ref index);
            string body = ReplaceIn(config.Body, ref index);

            return new AttackTaskData
            {
                PayloadSummary = summary,
                Position = position,
                AppliedUrl = url,
                AppliedHeaders = headers,
                AppliedBody = body
            };
        }

        public void Dispose()
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _client.Dispose();
        }

        private class AttackTaskData
        {
            public string PayloadSummary { get; set; } = string.Empty;
            public string Position { get; set; } = string.Empty;
            public string AppliedUrl { get; set; } = string.Empty;
            public string AppliedHeaders { get; set; } = string.Empty;
            public string AppliedBody { get; set; } = string.Empty;
        }
    }
}
