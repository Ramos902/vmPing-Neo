using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;
using vmPing.Configuration;
using vmPing.Probes;

namespace vmPing.Models
{
    public class CameraFeed : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private CameraConfig _config;
        private ProbeStatus _status = ProbeStatus.Inactive;
        private BitmapSource _currentFrame;
        private DateTime? _lastFrameTime;
        private long? _lastLatencyMs;
        private string _statusMessage = "Idle";
        private int _consecutiveFailures;
        private bool _isVisibleOnScreen;

        public CameraFeed(CameraConfig config)
        {
            _config = config?.Clone() ?? new CameraConfig();
            _config.Normalize();
        }

        public CameraConfig Config
        {
            get => _config;
            set
            {
                if (value == null)
                {
                    return;
                }

                _config = value.Clone();
                _config.Normalize();
                OnPropertyChanged();
                OnPropertyChanged(nameof(Id));
                OnPropertyChanged(nameof(Name));
                OnPropertyChanged(nameof(SafeAddress));
                OnPropertyChanged(nameof(ModeBadge));
                OnPropertyChanged(nameof(IsRtspMode));
                OnPropertyChanged(nameof(AlertOnDown));
            }
        }

        public string Id => _config.Id;
        public string Name => _config.Name;
        public string SafeAddress => _config.GetSafeDisplayAddress();
        public string ModeBadge => _config.ShortModeBadge;
        public bool IsRtspMode => _config.StreamMode == CameraStreamMode.Rtsp;
        public bool AlertOnDown => _config.AlertOnDown;

        public ProbeStatus Status
        {
            get => _status;
            set
            {
                if (_status != value)
                {
                    _status = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(StatusBadgeText));
                    OnPropertyChanged(nameof(IsOffline));
                }
            }
        }

        public string StatusBadgeText => _status switch
        {
            ProbeStatus.Up => "ONLINE",
            ProbeStatus.Down => "OFFLINE",
            ProbeStatus.Error => "ERROR",
            ProbeStatus.Indeterminate => "CONNECTING",
            _ => "STOPPED"
        };

        public bool IsOffline => _status == ProbeStatus.Down || _status == ProbeStatus.Error;

        public BitmapSource CurrentFrame
        {
            get => _currentFrame;
            set
            {
                if (!ReferenceEquals(_currentFrame, value))
                {
                    _currentFrame = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasFrame));
                }
            }
        }

        public bool HasFrame => _currentFrame != null;

        public DateTime? LastFrameTime
        {
            get => _lastFrameTime;
            set
            {
                if (_lastFrameTime != value)
                {
                    _lastFrameTime = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(LastUpdatedText));
                }
            }
        }

        public string LastUpdatedText => _lastFrameTime.HasValue
            ? _lastFrameTime.Value.ToString("HH:mm:ss")
            : "--:--:--";

        public long? LastLatencyMs
        {
            get => _lastLatencyMs;
            set
            {
                if (_lastLatencyMs != value)
                {
                    _lastLatencyMs = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(LatencyText));
                }
            }
        }

        public string LatencyText => _lastLatencyMs.HasValue
            ? (_lastLatencyMs.Value < 1 ? "<1 ms" : $"{_lastLatencyMs.Value} ms")
            : string.Empty;

        public string StatusMessage
        {
            get => _statusMessage;
            set
            {
                if (_statusMessage != value)
                {
                    _statusMessage = value ?? string.Empty;
                    OnPropertyChanged();
                }
            }
        }

        public int ConsecutiveFailures
        {
            get => _consecutiveFailures;
            set
            {
                if (_consecutiveFailures != value)
                {
                    _consecutiveFailures = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsVisibleOnScreen
        {
            get => _isVisibleOnScreen;
            set
            {
                if (_isVisibleOnScreen != value)
                {
                    _isVisibleOnScreen = value;
                    OnPropertyChanged();
                }
            }
        }

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
