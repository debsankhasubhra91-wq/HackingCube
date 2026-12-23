using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace desktop_csharp.Services
{
    public class HeadlessCrawler : IDisposable
    {
        private WebView2? _webView;
        private System.Windows.Window? _hostWindow;
        private bool _isInitialized;
        private bool _domXssHooked;
        private Dispatcher? _dispatcher;

        public async Task InitializeAsync()
        {
            if (_isInitialized) return;

            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            Thread thread = new Thread(() =>
            {
                _dispatcher = Dispatcher.CurrentDispatcher;
                _webView = new WebView2 { Width = 1280, Height = 720 };
                _hostWindow = new System.Windows.Window
                {
                    Width = 1280,
                    Height = 720,
                    Left = -32000,
                    Top = -32000,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    WindowStyle = System.Windows.WindowStyle.None,
                    Visibility = System.Windows.Visibility.Hidden,
                    Content = _webView
                };
                _hostWindow.Show();
                _hostWindow.Hide();

                _webView.CoreWebView2InitializationCompleted += (s, e) =>
                {
                    if (e.IsSuccess)
                    {
                        _isInitialized = true;
                        tcs.TrySetResult(true);
                    }
                    else
                    {
                        tcs.TrySetException(new Exception("WebView2 initialization failed: " + e.InitializationException?.Message));
                    }
                };

                try
                {
                    var userDataFolder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HackingCube_WebView2");
                    CoreWebView2Environment.CreateAsync(null, userDataFolder).ContinueWith(t =>
                    {
                        _ = _dispatcher.BeginInvoke(() =>
                        {
                            if (t.IsFaulted) tcs.TrySetException(t.Exception ?? new Exception("WebView2 environment failed."));
                            else _ = _webView.EnsureCoreWebView2Async(t.Result);
                        });
                    });
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(new Exception("WebView2 Runtime is not installed or failed to initialize: " + ex.Message));
                }
                
                Dispatcher.Run();
            });
            
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();

            var timeoutTask = Task.Delay(TimeSpan.FromSeconds(30));
            if (await Task.WhenAny(tcs.Task, timeoutTask) == timeoutTask)
            {
                _dispatcher?.BeginInvokeShutdown(DispatcherPriority.Normal);
                throw new TimeoutException("WebView2 initialization timed out after 30 seconds. Ensure the WebView2 runtime is installed.");
            }
            await tcs.Task;
        }

        public async Task<List<string>> ExtractDynamicLinksAsync(string url, int waitMs = 2000, CancellationToken ct = default)
        {
            if (!_isInitialized || _webView == null || _dispatcher == null)
                throw new InvalidOperationException("HeadlessCrawler is not initialized.");

            var tcs = new TaskCompletionSource<List<string>>(TaskCreationOptions.RunContinuationsAsynchronously);

            using var reg = ct.Register(() => tcs.TrySetCanceled(ct));
            EventHandler<CoreWebView2NavigationCompletedEventArgs>? handler = null;

            _dispatcher.Invoke(() =>
            {
                handler = async (s, e) =>
                {
                    _webView.NavigationCompleted -= handler;

                    if (ct.IsCancellationRequested) return;

                    // Wait for JS rendering to complete
                    try { await Task.Delay(waitMs, ct); } catch (OperationCanceledException) { return; }

                    if (ct.IsCancellationRequested) return;

                    try
                    {
                        string script = @"
                            Array.from(document.querySelectorAll('a, form, iframe, script, img, link'))
                                .map(el => el.getAttribute('href') || el.getAttribute('action') || el.getAttribute('src') || (typeof el.href === 'string' ? el.href : ''))
                                .map(u => { try { return u ? new URL(u, document.baseURI).href : ''; } catch { return ''; } })
                                .filter(u => typeof u === 'string' && u.startsWith('http'))
                        ";
                        string resultJson = await _webView.CoreWebView2.ExecuteScriptAsync(script);
                        var links = System.Text.Json.JsonSerializer.Deserialize<List<string>>(resultJson) ?? new List<string>();
                        tcs.TrySetResult(links);
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetException(ex);
                    }
                };

                _webView.NavigationCompleted += handler;
                _webView.CoreWebView2.Navigate(url);
            });

            try
            {
                var timeoutTask = Task.Delay(TimeSpan.FromSeconds(45), ct);
                var finished = await Task.WhenAny(tcs.Task, timeoutTask);
                ct.ThrowIfCancellationRequested();
                if (finished == timeoutTask)
                    throw new TimeoutException($"WebView2 navigation timed out for {url}");

                return await tcs.Task;
            }
            finally
            {
                if (handler != null && _dispatcher != null && !_dispatcher.HasShutdownStarted)
                    _ = _dispatcher.BeginInvoke(() => { if (_webView != null) _webView.NavigationCompleted -= handler; });
            }
        }

        public async Task<bool> TestDomXssAsync(string urlWithPayload, CancellationToken ct = default)
        {
            if (!_isInitialized || _webView == null || _dispatcher == null)
                return false;

            if (!_domXssHooked)
            {
                var hookTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _ = _dispatcher.Invoke(async () =>
                {
                    try
                    {
                        await _webView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(@"
                            window.alert = function(msg) { window.chrome.webview.postMessage('XSS_FIRED'); };
                            window.prompt = function(msg) { window.chrome.webview.postMessage('XSS_FIRED'); };
                            window.confirm = function(msg) { window.chrome.webview.postMessage('XSS_FIRED'); };
                        ");
                        _domXssHooked = true;
                        hookTcs.TrySetResult(true);
                    }
                    catch (Exception ex) { hookTcs.TrySetException(ex); }
                });
                await hookTcs.Task;
            }

            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var reg = ct.Register(() => tcs.TrySetCanceled(ct));
            EventHandler<CoreWebView2WebMessageReceivedEventArgs>? messageHandler = null;
            EventHandler<CoreWebView2NavigationCompletedEventArgs>? navHandler = null;

            _dispatcher.Invoke(() =>
            {
                messageHandler = (s, e) =>
                {
                    if (e.TryGetWebMessageAsString() == "XSS_FIRED")
                    {
                        _webView.CoreWebView2.WebMessageReceived -= messageHandler;
                        tcs.TrySetResult(true);
                    }
                };

                navHandler = async (s, e) =>
                {
                    _webView.NavigationCompleted -= navHandler;
                    if (ct.IsCancellationRequested) return;

                    // Give it a brief moment to process deferred scripts
                    try { await Task.Delay(1500, ct); } catch { }

                    if (!tcs.Task.IsCompleted)
                    {
                        _webView.CoreWebView2.WebMessageReceived -= messageHandler;
                        tcs.TrySetResult(false);
                    }
                };

                _webView.CoreWebView2.WebMessageReceived += messageHandler;
                _webView.NavigationCompleted += navHandler;
                _webView.CoreWebView2.Navigate(urlWithPayload);
            });

            try
            {
                var timeoutTask = Task.Delay(TimeSpan.FromSeconds(15), ct);
                var finishedTask = await Task.WhenAny(tcs.Task, timeoutTask);
                ct.ThrowIfCancellationRequested();
                if (finishedTask == timeoutTask) return false;

                return await tcs.Task;
            }
            finally
            {
                if (_dispatcher != null && !_dispatcher.HasShutdownStarted)
                {
                    _ = _dispatcher.BeginInvoke(() =>
                    {
                        if (_webView?.CoreWebView2 != null && messageHandler != null)
                            _webView.CoreWebView2.WebMessageReceived -= messageHandler;
                        if (_webView != null && navHandler != null)
                            _webView.NavigationCompleted -= navHandler;
                    });
                }
            }
        }

        public void Dispose()
        {
            if (_dispatcher != null && !_dispatcher.HasShutdownStarted)
            {
                try
                {
                    _dispatcher.Invoke(() =>
                    {
                        _webView?.Dispose();
                        _hostWindow?.Close();
                    });
                }
                catch { }
                _dispatcher.InvokeShutdown();
            }
        }

        /// <summary>
        /// Navigates to a URL and returns a PNG screenshot as a byte array.
        /// Returns null if capture fails for any reason.
        /// </summary>
        public async Task<byte[]?> CaptureScreenshotAsync(string url, int waitMs = 2000, CancellationToken ct = default)
        {
            if (!_isInitialized || _webView == null || _dispatcher == null) return null;
            try
            {
                var tcs = new TaskCompletionSource<byte[]?>();

                using var reg = ct.Register(() => 
                {
                    tcs.TrySetCanceled();
                });

                _dispatcher.Invoke(() =>
                {
                    EventHandler<CoreWebView2NavigationCompletedEventArgs>? handler = null;
                    handler = async (s, e) =>
                    {
                        _webView.NavigationCompleted -= handler;
                        
                        if (ct.IsCancellationRequested) return;

                        // Wait for rendering
                        try { await Task.Delay(waitMs, ct); } catch (OperationCanceledException) { return; }

                        if (ct.IsCancellationRequested) return;

                        try
                        {
                            using var stream = new MemoryStream();
                            await _webView.CoreWebView2.CapturePreviewAsync(
                                CoreWebView2CapturePreviewImageFormat.Png, stream);
                            tcs.TrySetResult(stream.ToArray());
                        }
                        catch (Exception ex)
                        {
                            tcs.TrySetException(ex);
                        }
                    };

                    _webView.NavigationCompleted += handler;
                    _webView.CoreWebView2.Navigate(url);
                });

                var timeoutTask = Task.Delay(TimeSpan.FromSeconds(45), ct);
                if (await Task.WhenAny(tcs.Task, timeoutTask) == timeoutTask)
                {
                    return null;
                }

                return await tcs.Task;
            }
            catch (OperationCanceledException) { return null; }
            catch { return null; }
        }

        public static string? SaveScreenshotToFile(byte[] pngBytes, string url)
        {
            try
            {
                string screenshotDir = System.IO.Path.Combine(
                    System.IO.Path.GetTempPath(), "HackingCube", "screenshots");
                System.IO.Directory.CreateDirectory(screenshotDir);
                
                // Create a safe filename from URL
                string safeName = System.Text.RegularExpressions.Regex
                    .Replace(url, @"[^a-zA-Z0-9]", "_");
                if (safeName.Length > 80) safeName = safeName.Substring(0, 80);
                string fileName = System.IO.Path.Combine(screenshotDir, safeName + ".png");
                
                System.IO.File.WriteAllBytes(fileName, pngBytes);
                return fileName;
            }
            catch { return null; }
        }
    }
}
