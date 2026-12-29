using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using VlcMediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace vmPing.Services
{
    /// <summary>
    /// Decodes a single RTSP video stream via LibVLC video callbacks into a reusable WPF WriteableBitmap,
    /// avoiding Win32 HwndHost airspace conflicts with rounded cards, menus, slide animations, and alert overlays.
    /// </summary>
    public sealed class RtspVideoSession : IDisposable
    {
        private const int BufferCount = 3;

        private struct AlignedBuffer
        {
            public IntPtr RawPtr;
            public IntPtr AlignedPtr;
        }

        private readonly Dispatcher _dispatcher;
        private readonly Uri _streamUri;
        private readonly int _maxWidth;
        private readonly int _minFrameIntervalMs;
        private readonly int _networkCachingMs;
        private readonly Action<BitmapSource> _onFrame;
        private readonly Action _onFirstFrame;
        private readonly Action<string> _onError;
        private readonly Action _onEndReached;

        // Callback delegates stored as fields so GC cannot collect them while native LibVLC invokes them.
        private readonly VlcMediaPlayer.LibVLCVideoFormatCb _videoFormatCb;
        private readonly VlcMediaPlayer.LibVLCVideoCleanupCb _videoCleanupCb;
        private readonly VlcMediaPlayer.LibVLCVideoLockCb _videoLockCb;
        private readonly VlcMediaPlayer.LibVLCVideoUnlockCb _videoUnlockCb;
        private readonly VlcMediaPlayer.LibVLCVideoDisplayCb _videoDisplayCb;

        private readonly object _bufferLock = new object();
        private readonly object _frameLock = new object();
        private readonly object _lifecycleLock = new object();

        private AlignedBuffer[] _buffers;
        private int _videoWidth;
        private int _videoHeight;
        private int _videoStride;
        private int _bufferGeneration;

        private int _decodeIndex = -1;
        private int _readyIndex = -1;
        private int _uiIndex = -1;
        private bool _hasPendingFrame;
        private bool _uiDispatchPending;
        private long _lastUiDispatchTick;
        private long _lastFrameTick;
        private int _firstFrameRaised;
        private int _disposed;

        private WriteableBitmap _writeableBitmap;
        private VlcMediaPlayer _mediaPlayer;
        private Media _media;

        public long LastFrameTickMs => Interlocked.Read(ref _lastFrameTick);
        public bool HasReceivedFrame => Volatile.Read(ref _firstFrameRaised) != 0;

        public RtspVideoSession(
            Dispatcher dispatcher,
            Uri streamUri,
            int maxWidth,
            int maxFps,
            int networkCachingMs,
            Action<BitmapSource> onFrame,
            Action onFirstFrame = null,
            Action<string> onError = null,
            Action onEndReached = null)
        {
            _dispatcher = dispatcher ?? Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
            _streamUri = streamUri ?? throw new ArgumentNullException(nameof(streamUri));
            _maxWidth = Math.Clamp(maxWidth, 160, 3840);
            _minFrameIntervalMs = maxFps > 0 ? Math.Max(16, 1000 / Math.Clamp(maxFps, 1, 60)) : 50;
            _networkCachingMs = Math.Clamp(networkCachingMs, 100, 3000);
            _onFrame = onFrame;
            _onFirstFrame = onFirstFrame;
            _onError = onError;
            _onEndReached = onEndReached;

            _videoFormatCb = OnVideoFormat;
            _videoCleanupCb = OnVideoCleanup;
            _videoLockCb = OnVideoLock;
            _videoUnlockCb = OnVideoUnlock;
            _videoDisplayCb = OnVideoDisplay;
        }

        public bool Start(out string errorMessage)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                errorMessage = "Session disposed.";
                return false;
            }

            if (!LibVlcEngine.TryGetInstance(out LibVLC libVlc, out string initError))
            {
                errorMessage = initError ?? "LibVLC unavailable.";
                return false;
            }

            lock (_lifecycleLock)
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    errorMessage = "Session disposed.";
                    return false;
                }

                try
                {
                    _mediaPlayer = new VlcMediaPlayer(libVlc)
                    {
                        EnableHardwareDecoding = false
                    };
                    _mediaPlayer.SetVideoFormatCallbacks(_videoFormatCb, _videoCleanupCb);
                    _mediaPlayer.SetVideoCallbacks(_videoLockCb, _videoUnlockCb, _videoDisplayCb);
                    _mediaPlayer.EncounteredError += MediaPlayer_EncounteredError;
                    _mediaPlayer.EndReached += MediaPlayer_EndReached;

                    _media = new Media(libVlc, _streamUri.AbsoluteUri, FromType.FromLocation);
                    _media.AddOption(":rtsp-tcp");
                    _media.AddOption($":network-caching={_networkCachingMs}");
                    _media.AddOption(":no-audio");
                    _media.AddOption(":avcodec-hw=none");

                    if (!_mediaPlayer.Play(_media))
                    {
                        errorMessage = "Failed to start RTSP playback.";
                        CleanupPlayerLocked();
                        return false;
                    }

                    errorMessage = null;
                    return true;
                }
                catch (Exception ex)
                {
                    errorMessage = $"RTSP error: {ex.Message}";
                    CleanupPlayerLocked();
                    return false;
                }
            }
        }

        /// <summary>
        /// Captures a frozen, thread-safe snapshot of the most recently decoded frame (used for connection tests).
        /// </summary>
        public BitmapSource CaptureFrozenCurrentFrame()
        {
            lock (_bufferLock)
            {
                if (Volatile.Read(ref _disposed) != 0 || _buffers == null || _videoWidth <= 0 || _videoHeight <= 0)
                {
                    return null;
                }

                int idx;
                lock (_frameLock)
                {
                    idx = _readyIndex >= 0 ? _readyIndex : _uiIndex;
                }

                if (idx < 0 || idx >= _buffers.Length || _buffers[idx].AlignedPtr == IntPtr.Zero)
                {
                    return null;
                }

                int byteCount = _videoStride * _videoHeight;
                byte[] copy = new byte[byteCount];
                Marshal.Copy(_buffers[idx].AlignedPtr, copy, 0, byteCount);

                BitmapSource bmp = BitmapSource.Create(
                    _videoWidth,
                    _videoHeight,
                    96,
                    96,
                    PixelFormats.Bgr32,
                    null,
                    copy,
                    _videoStride);
                bmp.Freeze();
                return bmp;
            }
        }

        private uint OnVideoFormat(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
        {
            if (Volatile.Read(ref _disposed) != 0 || width == 0 || height == 0)
            {
                return 0;
            }

            uint targetWidth = width;
            uint targetHeight = height;
            if (targetWidth > (uint)_maxWidth)
            {
                double scale = (double)_maxWidth / targetWidth;
                targetWidth = (uint)_maxWidth;
                targetHeight = Math.Max(2u, (uint)Math.Round(targetHeight * scale));
            }

            // Keep dimensions even for clean YUV->RGB conversion inside swscale.
            targetWidth = Math.Max(2u, targetWidth & ~1u);
            targetHeight = Math.Max(2u, targetHeight & ~1u);

            // Request 32-bit BGRA (RV32 on little-endian Windows matches WPF PixelFormats.Bgr32).
            Marshal.WriteByte(chroma, 0, (byte)'R');
            Marshal.WriteByte(chroma, 1, (byte)'V');
            Marshal.WriteByte(chroma, 2, (byte)'3');
            Marshal.WriteByte(chroma, 3, (byte)'2');

            uint alignedPitch = Align32(targetWidth * 4u);
            uint alignedLines = Align32(targetHeight);
            long totalBytesLong = (long)alignedPitch * alignedLines;
            if (totalBytesLong <= 0 || totalBytesLong > 64L * 1024L * 1024L)
            {
                return 0;
            }

            int totalBytes = (int)totalBytesLong;

            lock (_bufferLock)
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return 0;
                }

                FreeBuffersLocked();

                AlignedBuffer[] allocated = new AlignedBuffer[BufferCount];
                try
                {
                    for (int i = 0; i < BufferCount; i++)
                    {
                        IntPtr raw = Marshal.AllocHGlobal(totalBytes + 32);
                        IntPtr aligned = new IntPtr((raw.ToInt64() + 31L) & ~31L);
                        allocated[i] = new AlignedBuffer { RawPtr = raw, AlignedPtr = aligned };
                    }
                }
                catch
                {
                    for (int i = 0; i < BufferCount; i++)
                    {
                        if (allocated[i].RawPtr != IntPtr.Zero)
                        {
                            Marshal.FreeHGlobal(allocated[i].RawPtr);
                        }
                    }
                    return 0;
                }

                _buffers = allocated;
                _videoWidth = (int)targetWidth;
                _videoHeight = (int)targetHeight;
                _videoStride = (int)alignedPitch;
                _bufferGeneration++;

                lock (_frameLock)
                {
                    _decodeIndex = -1;
                    _readyIndex = -1;
                    _uiIndex = -1;
                    _hasPendingFrame = false;
                }
            }

            width = targetWidth;
            height = targetHeight;
            pitches = alignedPitch;
            lines = alignedLines;
            return 1;
        }

        private void OnVideoCleanup(ref IntPtr opaque)
        {
            lock (_bufferLock)
            {
                FreeBuffersLocked();
            }
        }

        private IntPtr OnVideoLock(IntPtr opaque, IntPtr planes)
        {
            lock (_bufferLock)
            {
                if (_buffers == null)
                {
                    Marshal.WriteIntPtr(planes, IntPtr.Zero);
                    return IntPtr.Zero;
                }

                int chosen = 0;
                lock (_frameLock)
                {
                    for (int i = 0; i < BufferCount; i++)
                    {
                        if (i != _uiIndex && i != _readyIndex)
                        {
                            chosen = i;
                            break;
                        }
                    }

                    _decodeIndex = chosen;
                }

                Marshal.WriteIntPtr(planes, _buffers[chosen].AlignedPtr);
                return new IntPtr(chosen + 1);
            }
        }

        private void OnVideoUnlock(IntPtr opaque, IntPtr picture, IntPtr planes)
        {
            // Decoding into the selected native buffer is complete; presentation happens in OnVideoDisplay.
        }

        private void OnVideoDisplay(IntPtr opaque, IntPtr picture)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            int idx = picture.ToInt32() - 1;
            if (idx < 0 || idx >= BufferCount)
            {
                return;
            }

            long now = Environment.TickCount64;
            Interlocked.Exchange(ref _lastFrameTick, now);

            bool raisedFirst = Interlocked.Exchange(ref _firstFrameRaised, 1) == 0;
            bool shouldDispatch = false;

            lock (_frameLock)
            {
                _readyIndex = idx;
                _hasPendingFrame = true;

                if (!_uiDispatchPending && (raisedFirst || now - _lastUiDispatchTick >= _minFrameIntervalMs))
                {
                    _uiDispatchPending = true;
                    _lastUiDispatchTick = now;
                    shouldDispatch = true;
                }
            }

            if (raisedFirst)
            {
                try
                {
                    _onFirstFrame?.Invoke();
                }
                catch
                {
                    // Never allow callback exceptions to cross back into native LibVLC.
                }
            }

            if (shouldDispatch && _onFrame != null && !_dispatcher.HasShutdownStarted && !_dispatcher.HasShutdownFinished)
            {
                _dispatcher.BeginInvoke(new Action(PresentLatestFrameOnUi), DispatcherPriority.Render);
            }
        }

        private void PresentLatestFrameOnUi()
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            int presentIdx;
            lock (_frameLock)
            {
                _uiDispatchPending = false;
                if (!_hasPendingFrame || _readyIndex < 0)
                {
                    return;
                }

                // Swap UI buffer with the latest ready buffer so LibVLC can keep decoding without blocking.
                presentIdx = _readyIndex;
                _uiIndex = presentIdx;
                _hasPendingFrame = false;
            }

            WriteableBitmap wbToDeliver = null;
            lock (_bufferLock)
            {
                if (Volatile.Read(ref _disposed) != 0
                    || _buffers == null
                    || presentIdx < 0
                    || presentIdx >= _buffers.Length
                    || _buffers[presentIdx].AlignedPtr == IntPtr.Zero
                    || _videoWidth <= 0
                    || _videoHeight <= 0)
                {
                    return;
                }

                if (_writeableBitmap == null
                    || _writeableBitmap.PixelWidth != _videoWidth
                    || _writeableBitmap.PixelHeight != _videoHeight)
                {
                    _writeableBitmap = new WriteableBitmap(_videoWidth, _videoHeight, 96, 96, PixelFormats.Bgr32, null);
                }

                int bufferSize = _videoStride * _videoHeight;
                _writeableBitmap.WritePixels(
                    new Int32Rect(0, 0, _videoWidth, _videoHeight),
                    _buffers[presentIdx].AlignedPtr,
                    bufferSize,
                    _videoStride);

                wbToDeliver = _writeableBitmap;
            }

            if (wbToDeliver != null && Volatile.Read(ref _disposed) == 0)
            {
                _onFrame?.Invoke(wbToDeliver);
            }
        }

        private void MediaPlayer_EncounteredError(object sender, EventArgs e)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            // Never call back synchronously into LibVLC from a LibVLC event thread.
            Task.Run(() => _onError?.Invoke("RTSP playback error."));
        }

        private void MediaPlayer_EndReached(object sender, EventArgs e)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            Task.Run(() => _onEndReached?.Invoke());
        }

        private void FreeBuffersLocked()
        {
            _bufferGeneration++;
            if (_buffers != null)
            {
                for (int i = 0; i < _buffers.Length; i++)
                {
                    if (_buffers[i].RawPtr != IntPtr.Zero)
                    {
                        Marshal.FreeHGlobal(_buffers[i].RawPtr);
                        _buffers[i].RawPtr = IntPtr.Zero;
                        _buffers[i].AlignedPtr = IntPtr.Zero;
                    }
                }
                _buffers = null;
            }

            _videoWidth = 0;
            _videoHeight = 0;
            _videoStride = 0;
        }

        private void CleanupPlayerLocked()
        {
            if (_mediaPlayer != null)
            {
                try { _mediaPlayer.EncounteredError -= MediaPlayer_EncounteredError; } catch { }
                try { _mediaPlayer.EndReached -= MediaPlayer_EndReached; } catch { }
                try { _mediaPlayer.Stop(); } catch { }
                try { _mediaPlayer.Dispose(); } catch { }
                _mediaPlayer = null;
            }

            if (_media != null)
            {
                try { _media.Dispose(); } catch { }
                _media = null;
            }

            lock (_bufferLock)
            {
                FreeBuffersLocked();
            }

            GC.KeepAlive(_videoFormatCb);
            GC.KeepAlive(_videoCleanupCb);
            GC.KeepAlive(_videoLockCb);
            GC.KeepAlive(_videoUnlockCb);
            GC.KeepAlive(_videoDisplayCb);
        }

        /// <summary>
        /// Stops and releases LibVLC resources safely off the UI thread so the window never deadlocks.
        /// </summary>
        public void DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            Task.Run(() =>
            {
                lock (_lifecycleLock)
                {
                    CleanupPlayerLocked();
                }
            });
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            // If called from the WPF UI thread, offload LibVLC Stop/Dispose to prevent deadlocks.
            if (_dispatcher != null && _dispatcher.CheckAccess())
            {
                Task.Run(() =>
                {
                    lock (_lifecycleLock)
                    {
                        CleanupPlayerLocked();
                    }
                });
                return;
            }

            lock (_lifecycleLock)
            {
                CleanupPlayerLocked();
            }
        }

        private static uint Align32(uint value)
        {
            return (value + 31u) & ~31u;
        }
    }
}
