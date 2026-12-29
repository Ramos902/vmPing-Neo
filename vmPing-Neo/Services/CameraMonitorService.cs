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

    public class CameraFeedStatusChangedEventArgs : EventArgs
    {
        public CameraFeed Feed { get; }
        public ProbeStatus PreviousStatus { get; }
        public ProbeStatus NewStatus { get; }

        public CameraFeedStatusChangedEventArgs(CameraFeed feed, ProbeStatus previousStatus, ProbeStatus newStatus)
        {
            Feed = feed;
            PreviousStatus = previousStatus;
            NewStatus = newStatus;
        }
    }

    /// <summary>
    /// Coordinates HTTP snapshot polling and live LibVLC RTSP decoding for configured cameras.
    /// RTSP streams run only while visible on screen (auto-pausing off-screen with lightweight TCP/OPTIONS checks).
    /// </summary>
    public sealed class CameraMonitorService : IDisposable
    {
        private sealed class FeedWorker : IDisposable
        {
            private int _zoomActive;
            private int _reconnectRequested;

            public CameraFeed Feed { get; }
            public CancellationTokenSource StopCts { get; } = new CancellationTokenSource();
            public SemaphoreSlim WakeSignal { get; } = new SemaphoreSlim(0, 1);
            public Task LoopTask { get; set; }

            public bool IsZoomActive
            {
                get => Volatile.Read(ref _zoomActive) != 0;
                set => Volatile.Write(ref _zoomActive, value ? 1 : 0);
            }

            public FeedWorker(CameraFeed feed)
            {
                Feed = feed;
            }

            public void RequestReconnect()
            {
                Interlocked.Exchange(ref _reconnectRequested, 1);
                TriggerNow();
            }

            public bool ConsumeReconnectRequest()
            {
                return Interlocked.Exchange(ref _reconnectRequested, 0) != 0;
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

        public event EventHandler<CameraFeedStatusChangedEventArgs> FeedStatusChanged;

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
            DownAlertManager.SyncActiveCameras(enabledConfigs.Where(c => c.AlertOnDown).Select(c => c.Id));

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
            List<FeedWorker> changedWorkers = new List<FeedWorker>();

            lock (_syncLock)
            {
                HashSet<string> nextVisible = new HashSet<string>(
                    cameraIds ?? Enumerable.Empty<string>(),
                    StringComparer.OrdinalIgnoreCase);

                foreach (KeyValuePair<string, FeedWorker> entry in _workers)
                {
                    bool wasVisible = entry.Value.Feed.IsVisibleOnScreen;
                    bool isNowVisible = nextVisible.Contains(entry.Key);
                    entry.Value.Feed.IsVisibleOnScreen = isNowVisible;

                    // Wake both newly visible (start RTSP / immediate snapshot) and newly hidden (pause RTSP off-screen).
                    if (isNowVisible != wasVisible)
                    {
                        changedWorkers.Add(entry.Value);
                    }
                }

                _visibleCameraIds.Clear();
                foreach (string id in nextVisible)
                {
                    _visibleCameraIds.Add(id);
                }
            }

            foreach (FeedWorker worker in changedWorkers)
            {
                worker.TriggerNow();
            }
        }

        public void PauseGridStreamForZoom(string cameraId)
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

            if (worker != null)
            {
                worker.IsZoomActive = true;
                worker.TriggerNow();
            }
        }

        public void ResumeGridStreamAfterZoom(string cameraId)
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

            if (worker != null)
            {
                worker.IsZoomActive = false;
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

            if (worker == null)
            {
                return;
            }

            if (worker.Feed.IsRtspMode)
            {
                worker.RequestReconnect();
            }
            else
            {
                worker.TriggerNow();
            }
        }

        public void StopAll()
        {
            StopAllWorkers();
            DownAlertManager.ClearCameras();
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

            if (config.StreamMode == CameraStreamMode.Rtsp)
            {
                await RunRtspLoopAsync(worker, ct).ConfigureAwait(false);
                return;
            }

            await RunSnapshotLoopAsync(worker, ct).ConfigureAwait(false);
        }

        private async Task RunSnapshotLoopAsync(FeedWorker worker, CancellationToken ct)
        {
            CameraFeed feed = worker.Feed;
            CameraConfig config = feed.Config;

            HttpClient httpClient = null;
            try
            {
                httpClient = CreateSnapshotHttpClient(config);

                while (!ct.IsCancellationRequested)
                {
                    var (success, frame, latencyMs, message) = await FetchSnapshotOnceAsync(httpClient, config, ct).ConfigureAwait(false);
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

        private async Task RunRtspLoopAsync(FeedWorker worker, CancellationToken ct)
        {
            CameraFeed feed = worker.Feed;
            CameraConfig config = feed.Config;

            bool preferMainStream = false;
            bool everReceivedFrame = false;
            RtspVideoSession activeSession = null;

            try
            {
                while (!ct.IsCancellationRequested)
                {
                    bool visible = feed.IsVisibleOnScreen;
                    bool zoomed = worker.IsZoomActive;
                    bool forceReconnect = worker.ConsumeReconnectRequest();

                    if (zoomed)
                    {
                        DisposeSessionSafe(ref activeSession);
                        await WaitInterruptibleAsync(worker.WakeSignal, TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
                        continue;
                    }

                    if (!visible)
                    {
                        DisposeSessionSafe(ref activeSession);

                        // Lightweight background RTSP health probe while the camera page is not visible.
                        var (ok, latencyMs, probeMessage) = await ProbeRtspEndpointAsync(config, ct).ConfigureAwait(false);
                        if (ct.IsCancellationRequested)
                        {
                            break;
                        }

                        UpdateFeedOnUi(feed, ok, null, latencyMs, ok ? "RTSP ready" : probeMessage);

                        int bgDelaySec = Math.Max(Math.Clamp(config.SnapshotIntervalSeconds, 1, 60), 5);
                        await WaitInterruptibleAsync(worker.WakeSignal, TimeSpan.FromSeconds(bgDelaySec), ct).ConfigureAwait(false);
                        continue;
                    }

                    if (forceReconnect)
                    {
                        DisposeSessionSafe(ref activeSession);
                    }

                    // Visible on screen: stream live video via LibVLC.
                    Uri streamUri = config.BuildRtspUri(highDefinition: preferMainStream, includeCredentials: true);
                    if (streamUri == null)
                    {
                        UpdateFeedOnUi(feed, false, null, 0, "Invalid RTSP URL.");
                        await WaitInterruptibleAsync(worker.WakeSignal, TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
                        continue;
                    }

                    if (!LibVlcEngine.TryGetInstance(out _, out string vlcErr))
                    {
                        var (ok, latencyMs, probeMessage) = await ProbeRtspEndpointAsync(config, ct).ConfigureAwait(false);
                        if (ct.IsCancellationRequested)
                        {
                            break;
                        }

                        UpdateFeedOnUi(feed, ok, null, latencyMs, ok ? "RTSP reachable (no decoder)" : (vlcErr ?? probeMessage));
                        await WaitInterruptibleAsync(worker.WakeSignal, TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
                        continue;
                    }

                    TaskCompletionSource<bool> firstFrameTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    string streamError = null;
                    bool streamEnded = false;
                    Stopwatch connectSw = Stopwatch.StartNew();

                    activeSession = new RtspVideoSession(
                        dispatcher: _dispatcher,
                        streamUri: streamUri,
                        maxWidth: 960,
                        maxFps: 20,
                        networkCachingMs: 350,
                        onFrame: bmp =>
                        {
                            if (!_isDisposed && !ct.IsCancellationRequested)
                            {
                                feed.CurrentFrame = bmp;
                            }
                        },
                        onFirstFrame: () =>
                        {
                            firstFrameTcs.TrySetResult(true);
                            worker.TriggerNow();
                        },
                        onError: err =>
                        {
                            streamError = err;
                            firstFrameTcs.TrySetResult(false);
                            worker.TriggerNow();
                        },
                        onEndReached: () =>
                        {
                            streamEnded = true;
                            firstFrameTcs.TrySetResult(false);
                            worker.TriggerNow();
                        });

                    if (!activeSession.Start(out string startError))
                    {
                        DisposeSessionSafe(ref activeSession);
                        UpdateFeedOnUi(feed, false, null, 0, startError ?? "RTSP start failed.");
                        await WaitInterruptibleAsync(worker.WakeSignal, TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
                        continue;
                    }

                    // Wait up to 8s for the first decoded frame, reacting immediately to visibility/zoom/cancel.
                    long connectDeadline = Environment.TickCount64 + 8000;
                    while (!ct.IsCancellationRequested
                        && feed.IsVisibleOnScreen
                        && !worker.IsZoomActive
                        && !firstFrameTcs.Task.IsCompleted
                        && Environment.TickCount64 < connectDeadline)
                    {
                        await WaitInterruptibleAsync(worker.WakeSignal, TimeSpan.FromMilliseconds(250), ct).ConfigureAwait(false);
                    }

                    if (ct.IsCancellationRequested || !feed.IsVisibleOnScreen || worker.IsZoomActive)
                    {
                        DisposeSessionSafe(ref activeSession);
                        continue;
                    }

                    if (activeSession.HasReceivedFrame)
                    {
                        everReceivedFrame = true;
                        connectSw.Stop();
                        string liveMsg = config.Preset == CameraPreset.Intelbras && preferMainStream
                            ? "RTSP live (main)"
                            : "RTSP live";
                        UpdateFeedOnUi(feed, true, null, connectSw.ElapsedMilliseconds, liveMsg);

                        long lastTimestampPush = Environment.TickCount64;
                        while (!ct.IsCancellationRequested
                            && feed.IsVisibleOnScreen
                            && !worker.IsZoomActive
                            && streamError == null
                            && !streamEnded)
                        {
                            if (worker.ConsumeReconnectRequest())
                            {
                                break;
                            }

                            long now = Environment.TickCount64;
                            long lastFrameAge = now - activeSession.LastFrameTickMs;
                            if (lastFrameAge > 10_000)
                            {
                                streamError = "RTSP stream stalled.";
                                break;
                            }

                            if (now - lastTimestampPush >= 1000 && lastFrameAge < 3000)
                            {
                                lastTimestampPush = now;
                                UpdateLastFrameTimeOnUi(feed);
                            }

                            await WaitInterruptibleAsync(worker.WakeSignal, TimeSpan.FromMilliseconds(500), ct).ConfigureAwait(false);
                        }

                        DisposeSessionSafe(ref activeSession);

                        if (!ct.IsCancellationRequested
                            && feed.IsVisibleOnScreen
                            && !worker.IsZoomActive
                            && (streamError != null || streamEnded))
                        {
                            UpdateFeedOnUi(feed, false, null, 0, streamError ?? "RTSP disconnected.");
                            await WaitInterruptibleAsync(worker.WakeSignal, TimeSpan.FromSeconds(3), ct).ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        DisposeSessionSafe(ref activeSession);

                        // Some Intelbras devices (such as facial access terminals) only expose subtype=0.
                        // Automatically fall back to main stream when substream fails before any frame arrives.
                        if (config.Preset == CameraPreset.Intelbras && !preferMainStream && !everReceivedFrame)
                        {
                            preferMainStream = true;
                            continue;
                        }

                        var (reachable, probeMs, probeMsg) = await ProbeRtspEndpointAsync(config, ct).ConfigureAwait(false);
                        if (ct.IsCancellationRequested)
                        {
                            break;
                        }

                        string failMsg = reachable
                            ? (streamError ?? "RTSP auth or stream error.")
                            : probeMsg;
                        UpdateFeedOnUi(feed, false, null, probeMs, failMsg);
                        await WaitInterruptibleAsync(worker.WakeSignal, TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown or reload.
            }
            finally
            {
                DisposeSessionSafe(ref activeSession);
            }
        }

        private static void DisposeSessionSafe(ref RtspVideoSession session)
        {
            if (session != null)
            {
                try
                {
                    session.Dispose();
                }
                catch
                {
                    // Ignore native teardown failures.
                }
                session = null;
            }
        }

        private static async Task WaitInterruptibleAsync(SemaphoreSlim signal, TimeSpan duration, CancellationToken ct)
        {
            try
            {
                await signal.WaitAsync(duration, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Handled by caller loop condition.
            }
        }

        private void UpdateLastFrameTimeOnUi(CameraFeed feed)
        {
            if (_isDisposed || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
            {
                return;
            }

            _dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_isDisposed)
                {
                    feed.LastFrameTime = DateTime.Now;
                }
            }), DispatcherPriority.Background);
        }

        private void UpdateFeedOnUi(CameraFeed feed, bool success, BitmapImage frame, long latencyMs, string message)
        {
            if (_isDisposed || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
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
                    DownAlertManager.UpdateCameraStatus(feed, previousStatus, feed.Status);

                    if (feed.Status == ProbeStatus.Down)
                    {
                        Probe.RecordExternalStatusChange(feed.SafeAddress, feed.Name, ProbeStatus.Down, triggerPopup: feed.AlertOnDown);
                    }
                    else if (previousStatus == ProbeStatus.Down && feed.Status == ProbeStatus.Up)
                    {
                        Probe.RecordExternalStatusChange(feed.SafeAddress, feed.Name, ProbeStatus.Up, triggerPopup: feed.AlertOnDown);
                    }

                    FeedStatusChanged?.Invoke(this, new CameraFeedStatusChangedEventArgs(feed, previousStatus, feed.Status));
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
                return await TestRtspConnectionAsync(copy, ct).ConfigureAwait(false);
            }
        }

        private static async Task<CameraConnectionTestResult> TestRtspConnectionAsync(CameraConfig config, CancellationToken ct)
        {
            var (reachable, probeMs, probeMessage) = await ProbeRtspEndpointAsync(config, ct).ConfigureAwait(false);
            if (!reachable)
            {
                return new CameraConnectionTestResult
                {
                    Success = false,
                    LatencyMs = probeMs,
                    Message = probeMessage
                };
            }

            if (!LibVlcEngine.TryGetInstance(out _, out _))
            {
                return new CameraConnectionTestResult
                {
                    Success = true,
                    LatencyMs = probeMs,
                    Message = $"RTSP port OK ({probeMs} ms)"
                };
            }

            // Try decoding a real video frame via LibVLC so credentials and stream path are genuinely verified.
            bool tryMainFallback = config.Preset == CameraPreset.Intelbras;
            var firstAttempt = await CaptureSingleRtspFrameAsync(
                config.BuildRtspUri(highDefinition: false, includeCredentials: true),
                timeoutMs: tryMainFallback ? 4500 : 6500,
                ct).ConfigureAwait(false);

            if (firstAttempt.Frame != null)
            {
                return new CameraConnectionTestResult
                {
                    Success = true,
                    LatencyMs = firstAttempt.ElapsedMs,
                    PreviewFrame = firstAttempt.Frame,
                    Message = $"RTSP OK ({firstAttempt.ElapsedMs} ms)"
                };
            }

            if (tryMainFallback && !ct.IsCancellationRequested)
            {
                var mainAttempt = await CaptureSingleRtspFrameAsync(
                    config.BuildRtspUri(highDefinition: true, includeCredentials: true),
                    timeoutMs: 5000,
                    ct).ConfigureAwait(false);

                if (mainAttempt.Frame != null)
                {
                    return new CameraConnectionTestResult
                    {
                        Success = true,
                        LatencyMs = mainAttempt.ElapsedMs,
                        PreviewFrame = mainAttempt.Frame,
                        Message = $"RTSP OK ({mainAttempt.ElapsedMs} ms)"
                    };
                }
            }

            return new CameraConnectionTestResult
            {
                Success = false,
                LatencyMs = probeMs,
                Message = "RTSP auth or stream failed."
            };
        }

        private static async Task<(BitmapSource Frame, long ElapsedMs)> CaptureSingleRtspFrameAsync(
            Uri rtspUri,
            int timeoutMs,
            CancellationToken ct)
        {
            if (rtspUri == null)
            {
                return (null, 0);
            }

            Stopwatch sw = Stopwatch.StartNew();
            TaskCompletionSource<bool> frameReady = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            RtspVideoSession session = new RtspVideoSession(
                dispatcher: Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher,
                streamUri: rtspUri,
                maxWidth: 640,
                maxFps: 15,
                networkCachingMs: 300,
                onFrame: null,
                onFirstFrame: () => frameReady.TrySetResult(true),
                onError: _ => frameReady.TrySetResult(false),
                onEndReached: () => frameReady.TrySetResult(false));

            try
            {
                if (!session.Start(out _))
                {
                    return (null, sw.ElapsedMilliseconds);
                }

                using (CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    timeoutCts.CancelAfter(timeoutMs);
                    using (timeoutCts.Token.Register(() => frameReady.TrySetResult(false)))
                    {
                        bool gotFrame = await frameReady.Task.ConfigureAwait(false);
                        sw.Stop();
                        if (gotFrame)
                        {
                            BitmapSource snapshot = session.CaptureFrozenCurrentFrame();
                            return (snapshot, sw.ElapsedMilliseconds);
                        }
                    }
                }

                return (null, sw.ElapsedMilliseconds);
            }
            finally
            {
                await Task.Run(() => session.Dispose()).ConfigureAwait(false);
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
            DownAlertManager.ClearCameras();
        }
    }
}
