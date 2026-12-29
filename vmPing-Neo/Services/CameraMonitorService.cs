using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using vmPing.Configuration;
using vmPing.Models;
using vmPing.Probes;

namespace vmPing.Services
{
    public class CameraConnectionTestResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public long LatencyMs { get; set; }
        public BitmapSource PreviewFrame { get; set; }
    }

    /// <summary>
    /// Coordinates background HTTP snapshot polling (and lightweight RTSP reachability checks in Stage 1)
    /// for configured cameras, decoding frozen BitmapImages off the UI thread for stable 24/7 memory usage.
    /// </summary>
    public sealed class CameraMonitorService : IDisposable
    {
        private sealed class FeedWorker : IDisposable
        {
            public CameraFeed Feed { get; }
            public CancellationTokenSource StopCts { get; } = new CancellationTokenSource();
            public SemaphoreSlim WakeSignal { get; } = new SemaphoreSlim(0, 1);
            public Task LoopTask { get; set; }

            public FeedWorker(CameraFeed feed)
            {
                Feed = feed;
            }

            public void TriggerNow()
            {
                try
                {
                    if (WakeSignal.CurrentCount == 0)
                    {
                        WakeSignal.Release();
                    }
                }
                catch
                {
                    // Ignore race during disposal.
                }
            }

            public void Dispose()
            {
                try { StopCts.Cancel(); } catch { }
                TriggerNow();
                try { StopCts.Dispose(); } catch { }
                try { WakeSignal.Dispose(); } catch { }
            }
        }

        private readonly Dispatcher _dispatcher;
        private readonly Dictionary<string, FeedWorker> _workers = new Dictionary<string, FeedWorker>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _visibleCameraIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _syncLock = new object();
        private bool _isDisposed;

        public ObservableCollection<CameraFeed> ActiveFeeds { get; } = new ObservableCollection<CameraFeed>();

        public event EventHandler<CameraFeed> FeedStatusChanged;

        public CameraMonitorService(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher ?? Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        }

        public void SyncWithConfiguration(IEnumerable<CameraConfig> configs)
        {
            if (_isDisposed)
            {
                return;
            }

            List<CameraConfig> enabledConfigs = (configs ?? Enumerable.Empty<CameraConfig>())
                .Where(c => c != null && c.IsEnabled)
                .Select(c =>
                {
                    CameraConfig clone = c.Clone();
                    clone.Normalize();
                    return clone;
                })
                .ToList();

            StopAllWorkers();
            ActiveFeeds.Clear();

            foreach (CameraConfig config in enabledConfigs)
            {
                CameraFeed feed = new CameraFeed(config)
                {
                    Status = ProbeStatus.Indeterminate,
                    StatusMessage = "Connecting..."
                };

                lock (_syncLock)
                {
                    feed.IsVisibleOnScreen = _visibleCameraIds.Contains(feed.Id);
                }

                ActiveFeeds.Add(feed);
                FeedWorker worker = new FeedWorker(feed);
                lock (_syncLock)
                {
                    _workers[feed.Id] = worker;
                }
                worker.LoopTask = Task.Run(() => RunFeedLoopAsync(worker));
            }
        }

        public void SetVisibleCameras(IEnumerable<string> cameraIds)
        {
            List<FeedWorker> newlyVisible = new List<FeedWorker>();

            lock (_syncLock)
            {
                HashSet<string> nextVisible = new HashSet<string>(
                    cameraIds ?? Enumerable.Empty<string>(),
                    StringComparer.OrdinalIgnoreCase);

                foreach (KeyValuePair<string, FeedWorker> entry in _workers)
                {
                    bool wasVisible = _visibleCameraIds.Contains(entry.Key);
                    bool isNowVisible = nextVisible.Contains(entry.Key);
                    entry.Value.Feed.IsVisibleOnScreen = isNowVisible;

                    if (isNowVisible && !wasVisible)
                    {
                        newlyVisible.Add(entry.Value);
                    }
                }

                _visibleCameraIds.Clear();
                foreach (string id in nextVisible)
                {
                    _visibleCameraIds.Add(id);
                }
            }

            foreach (FeedWorker worker in newlyVisible)
            {
                worker.TriggerNow();
            }
        }

        public void TriggerRefresh(string cameraId)
        {
            if (string.IsNullOrWhiteSpace(cameraId))
            {
                return;
            }

            FeedWorker worker = null;
            lock (_syncLock)
            {
                _workers.TryGetValue(cameraId, out worker);
            }
            worker?.TriggerNow();
        }

        public void StopAll()
        {
            StopAllWorkers();
            foreach (CameraFeed feed in ActiveFeeds)
            {
                feed.Status = ProbeStatus.Inactive;
                feed.StatusMessage = "Stopped";
            }
        }

        private void StopAllWorkers()
        {
            List<FeedWorker> toDispose;
            lock (_syncLock)
            {
                toDispose = _workers.Values.ToList();
                _workers.Clear();
            }

            foreach (FeedWorker worker in toDispose)
            {
                worker.Dispose();
            }
        }

        private async Task RunFeedLoopAsync(FeedWorker worker)
        {
            CameraFeed feed = worker.Feed;
            CameraConfig config = feed.Config;
            CancellationToken ct = worker.StopCts.Token;

            HttpClient httpClient = null;
            try
            {
                if (config.StreamMode == CameraStreamMode.SnapshotHttp)
                {
                    httpClient = CreateSnapshotHttpClient(config);
                }

                while (!ct.IsCancellationRequested)
                {
                    bool success;
                    string message;
                    long latencyMs;
                    BitmapImage frame = null;

                    if (config.StreamMode == CameraStreamMode.SnapshotHttp)
                    {
                        (success, frame, latencyMs, message) = await FetchSnapshotOnceAsync(httpClient, config, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        (success, latencyMs, message) = await ProbeRtspEndpointAsync(config, ct).ConfigureAwait(false);
                    }

                    if (ct.IsCancellationRequested)
                    {
                        break;
                    }

                    UpdateFeedOnUi(feed, success, frame, latencyMs, message);

                    int baseIntervalSec = Math.Clamp(config.SnapshotIntervalSeconds, 1, 60);
                    int delaySec = feed.IsVisibleOnScreen
                        ? baseIntervalSec
                        : Math.Max(baseIntervalSec, 5);

                    try
                    {
                        await worker.WakeSignal.WaitAsync(TimeSpan.FromSeconds(delaySec), ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown or reload.
            }
            finally
            {
                httpClient?.Dispose();
            }
        }

        private void UpdateFeedOnUi(CameraFeed feed, bool success, BitmapImage frame, long latencyMs, string message)
        {
            if (_isDisposed)
            {
                return;
            }

            _dispatcher.BeginInvoke(new Action(() =>
            {
                if (_isDisposed)
                {
                    return;
                }

                ProbeStatus previousStatus = feed.Status;
                if (success)
                {
                    feed.ConsecutiveFailures = 0;
                    feed.Status = ProbeStatus.Up;
                    feed.LastLatencyMs = latencyMs;
                    feed.LastFrameTime = DateTime.Now;
                    feed.StatusMessage = message;
                    if (frame != null)
                    {
                        feed.CurrentFrame = frame;
                    }
                }
                else
                {
                    feed.ConsecutiveFailures++;
                    int threshold = Math.Clamp(feed.Config.FailureThreshold, 1, 20);
                    feed.Status = feed.ConsecutiveFailures >= threshold
                        ? ProbeStatus.Down
                        : ProbeStatus.Indeterminate;
                    feed.StatusMessage = message;
                }

                if (feed.Status != previousStatus)
                {
                    FeedStatusChanged?.Invoke(this, feed);
                }
            }), DispatcherPriority.Background);
        }

        public static async Task<CameraConnectionTestResult> TestConnectionAsync(CameraConfig config, CancellationToken ct)
        {
            if (config == null)
            {
                return new CameraConnectionTestResult { Success = false, Message = "Invalid camera configuration." };
            }

            CameraConfig copy = config.Clone();
            if (!copy.Validate(out string validationError))
            {
                return new CameraConnectionTestResult { Success = false, Message = validationError };
            }

            if (copy.StreamMode == CameraStreamMode.SnapshotHttp)
            {
                using (HttpClient client = CreateSnapshotHttpClient(copy))
                {
                    var (success, frame, latencyMs, message) = await FetchSnapshotOnceAsync(client, copy, ct).ConfigureAwait(false);
                    return new CameraConnectionTestResult
                    {
                        Success = success,
                        LatencyMs = latencyMs,
                        PreviewFrame = frame,
                        Message = success
                            ? $"OK ({latencyMs} ms)"
                            : message
                    };
                }
            }
            else
            {
                var (success, latencyMs, message) = await ProbeRtspEndpointAsync(copy, ct).ConfigureAwait(false);
                return new CameraConnectionTestResult
                {
                    Success = success,
                    LatencyMs = latencyMs,
                    Message = success
                        ? $"RTSP OK ({latencyMs} ms)"
                        : message
                };
            }
        }

        private static HttpClient CreateSnapshotHttpClient(CameraConfig config)
        {
            HttpClientHandler handler = new HttpClientHandler
            {
                UseCookies = false,
                AllowAutoRedirect = true,
                AutomaticDecompression = DecompressionMethods.None,
                PreAuthenticate = false
            };

            (string user, string pass) = config.GetEffectiveCredentials();
            if (!string.IsNullOrEmpty(user) || !string.IsNullOrEmpty(pass))
            {
                // Supports HTTP Digest (Intelbras VIP/DVR) and Basic authentication automatically.
                handler.Credentials = new NetworkCredential(user, pass);
            }

            HttpClient client = new HttpClient(handler, disposeHandler: true)
            {
                Timeout = TimeSpan.FromSeconds(5)
            };
            client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue
            {
                NoCache = true,
                NoStore = true,
                MustRevalidate = true
            };
            client.DefaultRequestHeaders.Pragma.ParseAdd("no-cache");
            client.DefaultRequestHeaders.UserAgent.ParseAdd("vmPing-Neo/1.0");
            return client;
        }

        private static async Task<(bool Success, BitmapImage Frame, long LatencyMs, string Message)> FetchSnapshotOnceAsync(
            HttpClient client,
            CameraConfig config,
            CancellationToken ct)
        {
            Uri uri = config.BuildSnapshotUri();
            if (uri == null)
            {
                return (false, null, 0, "Invalid snapshot URL.");
            }

            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                using (HttpResponseMessage response = await client.GetAsync(uri, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
                {
                    if (response.StatusCode == HttpStatusCode.Unauthorized)
                    {
                        return (false, null, sw.ElapsedMilliseconds, "Auth failed (401).");
                    }

                    if (response.StatusCode == HttpStatusCode.Forbidden)
                    {
                        return (false, null, sw.ElapsedMilliseconds, "Access denied (403).");
                    }

                    if (response.StatusCode == HttpStatusCode.NotFound)
                    {
                        return (false, null, sw.ElapsedMilliseconds, "Not found (404).");
                    }

                    if (!response.IsSuccessStatusCode)
                    {
                        return (false, null, sw.ElapsedMilliseconds, $"HTTP {(int)response.StatusCode}.");
                    }

                    byte[] bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                    sw.Stop();

                    if (bytes == null || bytes.Length < 16)
                    {
                        return (false, null, sw.ElapsedMilliseconds, "Empty response.");
                    }

                    if (!LooksLikeImage(bytes, response.Content.Headers.ContentType?.MediaType))
                    {
                        return (false, null, sw.ElapsedMilliseconds, "Invalid image response.");
                    }

                    BitmapImage bmp = DecodeFrozenBitmap(bytes);
                    return (true, bmp, sw.ElapsedMilliseconds, $"Snapshot {config.SnapshotIntervalSeconds}s");
                }
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                return (false, null, sw.ElapsedMilliseconds, "Timeout.");
            }
            catch (HttpRequestException ex)
            {
                return (false, null, sw.ElapsedMilliseconds, $"Network error: {SanitizeErrorMessage(ex.Message)}");
            }
            catch (Exception ex)
            {
                return (false, null, sw.ElapsedMilliseconds, $"Decode error: {SanitizeErrorMessage(ex.Message)}");
            }
        }

        private static async Task<(bool Success, long LatencyMs, string Message)> ProbeRtspEndpointAsync(
            CameraConfig config,
            CancellationToken ct)
        {
            Uri rtspUri = config.BuildRtspUri(highDefinition: false, includeCredentials: false);
            if (rtspUri == null)
            {
                return (false, 0, "Invalid RTSP URL.");
            }

            string host = rtspUri.Host;
            int port = rtspUri.Port > 0 ? rtspUri.Port : 554;
            Stopwatch sw = Stopwatch.StartNew();

            try
            {
                using (TcpClient tcp = new TcpClient())
                using (CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));
                    await tcp.ConnectAsync(host, port, timeoutCts.Token).ConfigureAwait(false);

                    // Send a minimal RTSP OPTIONS request to verify the camera's RTSP server responds.
                    using (NetworkStream stream = tcp.GetStream())
                    {
                        string requestUrl = rtspUri.GetComponents(UriComponents.SchemeAndServer | UriComponents.PathAndQuery, UriFormat.Unescaped);
                        string payload = $"OPTIONS {requestUrl} RTSP/1.0\r\nCSeq: 1\r\nUser-Agent: vmPing-Neo\r\n\r\n";
                        byte[] requestBytes = Encoding.ASCII.GetBytes(payload);
                        await stream.WriteAsync(requestBytes, 0, requestBytes.Length, timeoutCts.Token).ConfigureAwait(false);

                        byte[] buffer = new byte[512];
                        int read = await stream.ReadAsync(buffer, 0, buffer.Length, timeoutCts.Token).ConfigureAwait(false);
                        sw.Stop();

                        if (read > 0)
                        {
                            string header = Encoding.ASCII.GetString(buffer, 0, read);
                            if (header.StartsWith("RTSP/", StringComparison.OrdinalIgnoreCase))
                            {
                                return (true, sw.ElapsedMilliseconds, "RTSP reachable");
                            }
                        }

                        return (true, sw.ElapsedMilliseconds, $"RTSP port {port} open");
                    }
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return (false, sw.ElapsedMilliseconds, $"RTSP timeout (port {port}).");
            }
            catch (SocketException ex)
            {
                return (false, sw.ElapsedMilliseconds, $"RTSP error ({ex.SocketErrorCode}).");
            }
            catch (Exception ex)
            {
                return (false, sw.ElapsedMilliseconds, $"RTSP error: {SanitizeErrorMessage(ex.Message)}");
            }
        }

        private static bool LooksLikeImage(byte[] bytes, string mediaType)
        {
            if (!string.IsNullOrEmpty(mediaType) && mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // JPEG (FF D8), PNG (89 50 4E 47), BMP (42 4D), GIF (47 49 46)
            if (bytes.Length >= 4)
            {
                if (bytes[0] == 0xFF && bytes[1] == 0xD8) return true;
                if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return true;
                if (bytes[0] == 0x42 && bytes[1] == 0x4D) return true;
                if (bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46) return true;
            }

            return false;
        }

        private static BitmapImage DecodeFrozenBitmap(byte[] bytes)
        {
            using (MemoryStream ms = new MemoryStream(bytes, writable: false))
            {
                BitmapImage bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
        }

        private static string SanitizeErrorMessage(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return "unknown error";
            }

            // Never risk leaking embedded credentials in exception messages.
            int atIndex = raw.IndexOf('@');
            int schemeIndex = raw.IndexOf("://", StringComparison.Ordinal);
            if (schemeIndex >= 0 && atIndex > schemeIndex)
            {
                return raw.Substring(0, schemeIndex + 3) + "***" + raw.Substring(atIndex);
            }

            return raw.Length > 120 ? raw.Substring(0, 120) + "..." : raw;
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            StopAllWorkers();
        }
    }
}
