using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using vmPing.Configuration;
using vmPing.Models;
using vmPing.Probes;
using vmPing.Services;

namespace vmPing.Views
{
    public partial class CameraZoomWindow : Window
    {
        private readonly CameraFeed _feed;
        private readonly CameraMonitorService _monitorService;
        private readonly Action<string> _refreshAction;
        private readonly object _sessionLock = new object();

        private RtspVideoSession _hdSession;
        private CancellationTokenSource _hdCts;
        private bool _isClosing;

        public CameraZoomWindow(CameraFeed feed, CameraMonitorService monitorService)
            : this(feed, id => monitorService?.TriggerRefresh(id))
        {
            _monitorService = monitorService;
        }

        public CameraZoomWindow(CameraFeed feed, Action<string> refreshAction)
        {
            InitializeComponent();
            ThemeManager.RegisterWindow(this);

            _feed = feed;
            _refreshAction = refreshAction;
            DataContext = feed;
            Title = string.IsNullOrWhiteSpace(feed?.Name) ? "Camera" : feed.Name;

            if (_feed != null && _feed.IsRtspMode)
            {
                bool hasDedicatedHd = _feed.Config.Preset == CameraPreset.Intelbras
                    || !string.IsNullOrWhiteSpace(_feed.Config.CustomRtspHdUrl);
                ModeBadgeText.Text = hasDedicatedHd ? "RTSP HD" : "RTSP";
            }
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (_feed != null && _feed.IsRtspMode)
            {
                // Pause the grid substream while Zoom owns the HD RTSP slot (crucial for facials/NVRs with strict session limits).
                _monitorService?.PauseGridStreamForZoom(_feed.Id);
                StartHdRtspStream();
            }
        }

        private void StartHdRtspStream()
        {
            if (_feed == null || !_feed.IsRtspMode || _isClosing)
            {
                return;
            }

            StopHdRtspStream();

            CancellationTokenSource cts = new CancellationTokenSource();
            lock (_sessionLock)
            {
                _hdCts = cts;
            }

            // Show last grid frame under the connecting pill so there is no black flash while HD negotiates.
            if (_feed.CurrentFrame != null)
            {
                ZoomVideoImage.Source = _feed.CurrentFrame;
                EmptyPlaceholder.Visibility = Visibility.Collapsed;
            }

            HdStatusPillText.Text = "Connecting HD...";
            HdStatusPill.Visibility = Visibility.Visible;

            Task.Run(() => RunHdRtspLoopAsync(cts.Token));
        }

        private async Task RunHdRtspLoopAsync(CancellationToken ct)
        {
            CameraConfig config = _feed.Config;
            bool useHighDefinition = true;

            while (!ct.IsCancellationRequested && !_isClosing)
            {
                Uri streamUri = config.BuildRtspUri(highDefinition: useHighDefinition, includeCredentials: true);
                if (streamUri == null)
                {
                    UpdateOverlayOnUi("Invalid RTSP URL.", showPill: true);
                    return;
                }

                TaskCompletionSource<bool> firstFrameTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                bool failed = false;

                RtspVideoSession session = new RtspVideoSession(
                    dispatcher: Dispatcher,
                    streamUri: streamUri,
                    maxWidth: 1920,
                    maxFps: 30,
                    networkCachingMs: 300,
                    onFrame: bmp =>
                    {
                        if (!_isClosing && !ct.IsCancellationRequested)
                        {
                            ZoomVideoImage.Source = bmp;
                            EmptyPlaceholder.Visibility = Visibility.Collapsed;
                            HdStatusPill.Visibility = Visibility.Collapsed;
                            _feed.LastFrameTime = DateTime.Now;
                        }
                    },
                    onFirstFrame: () => firstFrameTcs.TrySetResult(true),
                    onError: _ =>
                    {
                        failed = true;
                        firstFrameTcs.TrySetResult(false);
                    },
                    onEndReached: () =>
                    {
                        failed = true;
                        firstFrameTcs.TrySetResult(false);
                    });

                lock (_sessionLock)
                {
                    if (ct.IsCancellationRequested || _isClosing)
                    {
                        session.Dispose();
                        return;
                    }
                    _hdSession = session;
                }

                if (!session.Start(out string startError))
                {
                    ClearActiveSession(session);
                    UpdateOverlayOnUi(startError ?? "RTSP HD unavailable.", showPill: true);
                    await DelaySafeAsync(3000, ct).ConfigureAwait(false);
                    continue;
                }

                using (CancellationTokenSource waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    waitCts.CancelAfter(8000);
                    using (waitCts.Token.Register(() => firstFrameTcs.TrySetResult(false)))
                    {
                        await firstFrameTcs.Task.ConfigureAwait(false);
                    }
                }

                if (ct.IsCancellationRequested || _isClosing)
                {
                    ClearActiveSession(session);
                    return;
                }

                if (session.HasReceivedFrame)
                {
                    _ = Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!_isClosing)
                        {
                            ProbeStatus prevStatus = _feed.Status;
                            _feed.Status = ProbeStatus.Up;
                            _feed.StatusMessage = useHighDefinition ? "RTSP HD live" : "RTSP live";
                            HdStatusPill.Visibility = Visibility.Collapsed;
                            if (prevStatus != ProbeStatus.Up)
                            {
                                DownAlertManager.UpdateCameraStatus(_feed, prevStatus, ProbeStatus.Up);
                                if (prevStatus == ProbeStatus.Down)
                                {
                                    Probe.RecordExternalStatusChange(_feed.SafeAddress, _feed.Name, ProbeStatus.Up, triggerPopup: _feed.AlertOnDown);
                                }
                            }
                        }
                    }));

                    // Monitor live HD stream until closed, refreshed, or stalled.
                    while (!ct.IsCancellationRequested && !_isClosing && !failed)
                    {
                        if (Environment.TickCount64 - session.LastFrameTickMs > 10_000)
                        {
                            failed = true;
                            break;
                        }

                        await DelaySafeAsync(500, ct).ConfigureAwait(false);
                    }

                    ClearActiveSession(session);

                    if (!ct.IsCancellationRequested && !_isClosing)
                    {
                        UpdateOverlayOnUi("Reconnecting HD...", showPill: true);
                        await DelaySafeAsync(2000, ct).ConfigureAwait(false);
                    }
                }
                else
                {
                    ClearActiveSession(session);

                    // If a dedicated HD stream failed, fall back once to the standard RTSP stream.
                    if (useHighDefinition && (config.Preset == CameraPreset.Intelbras || !string.IsNullOrWhiteSpace(config.CustomRtspHdUrl)))
                    {
                        useHighDefinition = false;
                        UpdateOverlayOnUi("Falling back to standard stream...", showPill: true);
                        continue;
                    }

                    UpdateOverlayOnUi("Reconnecting...", showPill: true);
                    await DelaySafeAsync(3000, ct).ConfigureAwait(false);
                }
            }
        }

        private void UpdateOverlayOnUi(string text, bool showPill)
        {
            if (_isClosing || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
            {
                return;
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_isClosing)
                {
                    return;
                }

                HdStatusPillText.Text = text;
                HdStatusPill.Visibility = showPill ? Visibility.Visible : Visibility.Collapsed;
            }));
        }

        private void ClearActiveSession(RtspVideoSession session)
        {
            lock (_sessionLock)
            {
                if (ReferenceEquals(_hdSession, session))
                {
                    _hdSession = null;
                }
            }

            try
            {
                session.Dispose();
            }
            catch
            {
                // Ignore native teardown failures.
            }
        }

        private void StopHdRtspStream()
        {
            CancellationTokenSource ctsToCancel;
            RtspVideoSession sessionToDispose;

            lock (_sessionLock)
            {
                ctsToCancel = _hdCts;
                _hdCts = null;
                sessionToDispose = _hdSession;
                _hdSession = null;
            }

            try { ctsToCancel?.Cancel(); } catch { }
            try { ctsToCancel?.Dispose(); } catch { }
            sessionToDispose?.DisposeAsync();
        }

        private static async Task DelaySafeAsync(int milliseconds, CancellationToken ct)
        {
            try
            {
                await Task.Delay(milliseconds, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Ignored on cancellation.
            }
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            if (_feed == null)
            {
                return;
            }

            if (_feed.IsRtspMode)
            {
                StartHdRtspStream();
            }
            else
            {
                _refreshAction?.Invoke(_feed.Id);
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            _isClosing = true;
            StopHdRtspStream();
            if (_feed != null && _feed.IsRtspMode)
            {
                _monitorService?.ResumeGridStreamAfterZoom(_feed.Id);
            }
            base.OnClosed(e);
        }
    }
}
