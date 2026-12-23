using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace vmPing.Probes
{
    public class PingStatistics : INotifyPropertyChanged
    {
        public const int MaxLatencySamples = 40;
        public const long TimeoutSample = -1;

        public event PropertyChangedEventHandler PropertyChanged;
        public event EventHandler HistoryChanged;

        private readonly object _historyLock = new object();
        private readonly List<long> _latencyHistory = new List<long>(MaxLatencySamples);

        private uint _sent;
        public uint Sent
        {
            get => _sent;
            set { _sent = value; OnPropertyChanged(); }
        }

        private uint _received;
        public uint Received
        {
            get => _received;
            set { _received = value; OnPropertyChanged(); }
        }

        private uint _lost;
        public uint Lost
        {
            get => _lost;
            set { _lost = value; OnPropertyChanged(); }
        }

        // Round-trip times of the replies received, in milliseconds.
        public long MinimumTime { get; private set; }
        public long MaximumTime { get; private set; }
        public double AverageTime => _timeCount == 0 ? 0 : (double)_totalTime / _timeCount;

        private long _totalTime;
        private long _timeCount;

        // Latest sample: >= 0 for reply ms, null for timeout or before first sample.
        public long? LastLatency { get; private set; }
        public bool LastWasTimeout { get; private set; }

        public string LastLatencyText
        {
            get
            {
                if (LastWasTimeout)
                {
                    return "Timeout";
                }
                if (!LastLatency.HasValue)
                {
                    return "--";
                }
                return LastLatency.Value < 1 ? "<1 ms" : $"{LastLatency.Value} ms";
            }
        }

        public string AverageLatencyText =>
            _timeCount == 0 ? string.Empty : $"avg {AverageTime:0} ms";

        public long[] GetLatencySamplesSnapshot()
        {
            lock (_historyLock)
            {
                return _latencyHistory.ToArray();
            }
        }

        public void AddRoundTripTime(long milliseconds)
        {
            if (_timeCount == 0 || milliseconds < MinimumTime)
            {
                MinimumTime = milliseconds;
            }
            if (milliseconds > MaximumTime)
            {
                MaximumTime = milliseconds;
            }

            _totalTime += milliseconds;
            _timeCount++;

            LastLatency = milliseconds;
            LastWasTimeout = false;

            AppendSample(milliseconds);

            OnPropertyChanged(nameof(MinimumTime));
            OnPropertyChanged(nameof(MaximumTime));
            OnPropertyChanged(nameof(AverageTime));
            OnPropertyChanged(nameof(LastLatency));
            OnPropertyChanged(nameof(LastWasTimeout));
            OnPropertyChanged(nameof(LastLatencyText));
            OnPropertyChanged(nameof(AverageLatencyText));
        }

        public void AddTimeout()
        {
            LastLatency = null;
            LastWasTimeout = true;

            AppendSample(TimeoutSample);

            OnPropertyChanged(nameof(LastLatency));
            OnPropertyChanged(nameof(LastWasTimeout));
            OnPropertyChanged(nameof(LastLatencyText));
        }

        private void AppendSample(long value)
        {
            lock (_historyLock)
            {
                if (_latencyHistory.Count >= MaxLatencySamples)
                {
                    _latencyHistory.RemoveAt(0);
                }
                _latencyHistory.Add(value);
            }

            HistoryChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Reset()
        {
            _sent = _received = _lost = 0;
            MinimumTime = MaximumTime = 0;
            _totalTime = _timeCount = 0;
            LastLatency = null;
            LastWasTimeout = false;

            lock (_historyLock)
            {
                _latencyHistory.Clear();
            }

            OnPropertyChanged(nameof(Sent));
            OnPropertyChanged(nameof(Received));
            OnPropertyChanged(nameof(Lost));
            OnPropertyChanged(nameof(MinimumTime));
            OnPropertyChanged(nameof(MaximumTime));
            OnPropertyChanged(nameof(AverageTime));
            OnPropertyChanged(nameof(LastLatency));
            OnPropertyChanged(nameof(LastWasTimeout));
            OnPropertyChanged(nameof(LastLatencyText));
            OnPropertyChanged(nameof(AverageLatencyText));
            HistoryChanged?.Invoke(this, EventArgs.Empty);
        }

        protected void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
