using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace desktop_csharp.Services
{
    /// <summary>
    /// Linux-compatible stub for HeadlessCrawler (WebView2 DOM crawling is Windows-only).
    /// ScanOrchestrator catches PlatformNotSupportedException cleanly when HeadlessCrawling is enabled.
    /// </summary>
    public class HeadlessCrawler : IDisposable
    {
        public Task InitializeAsync() =>
            throw new PlatformNotSupportedException("WebView2 headless browser crawling is only supported on Windows.");

        public Task<List<string>> ExtractDynamicLinksAsync(string url, int waitMs = 2000, CancellationToken ct = default) =>
            Task.FromResult(new List<string>());

        public Task<bool> TestDomXssAsync(string urlWithPayload, CancellationToken ct = default) =>
            Task.FromResult(false);

        public Task<byte[]?> CaptureScreenshotAsync(string url, int waitMs = 2000, CancellationToken ct = default) =>
            Task.FromResult<byte[]?>(null);

        public static string? SaveScreenshotToFile(byte[] pngBytes, string url) => null;

        public void Dispose() { }
    }
}
