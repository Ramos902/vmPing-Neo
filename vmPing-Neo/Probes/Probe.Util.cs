using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using vmPing.Configuration;
using vmPing.Models;
using vmPing.Services;
using vmPing.Views;

namespace vmPing.Probes
{
    public partial class Probe
    {
        public void StartStop()
        {
            if (string.IsNullOrWhiteSpace(Hostname))
            {
                return;
            }

            if (IsActive)
            {
                // Stopping probe.
                StopProbe(ProbeStatus.Inactive);
                return;
            }

            // Starting probe.
            CancelSource = new CancellationTokenSource();

            if (IsComment)
            {
                return;
            }

            if (Type == ProbeType.Dns)
            {
                _ = PerformDnsLookup(CancelSource.Token);
                return;
            }

            if (Type == ProbeType.Traceroute)
            {
                _ = PerformTraceroute(CancelSource.Token);
                return;
            }

            AddStatusHistory(ProbeStatus.Start);

            // Set IsActive before the background task starts.
            InitializeProbe();

            CancellationToken token = CancelSource.Token;
            if (IsTcpPing(Hostname))
            {
                Task.Run(() => PerformTcpProbe(token), token);
            }
            else
            {
                Task.Run(() => PerformIcmpProbe(token), token);
            }
        }

        public void Restart()
        {
            if (string.IsNullOrWhiteSpace(Hostname) || IsComment)
            {
                return;
            }

            if (IsActive)
            {
                CancelSource?.Cancel();
                Status = ProbeStatus.Inactive;
                IsActive = false;
                AddStatusHistory(ProbeStatus.Stop);
            }

            StartStop();
        }

        public void ResetInactiveState()
        {
            if (IsActive)
            {
                return;
            }

            Statistics.Reset();
            IndeterminateCount = 0;
            HighLatencyCount = 0;
            _isLatencyHigh = false;
            Status = ProbeStatus.Inactive;
            ClearHistory();
        }

        // Waits for the given time. Returns false if the probe was stopped while waiting.
        // WhenAny finishes without throwing when the delay is cancelled.
        private static async Task<bool> Delay(int milliseconds, CancellationToken cancellationToken)
        {
            await Task.WhenAny(Task.Delay(milliseconds, cancellationToken));
            return !cancellationToken.IsCancellationRequested;
        }

        private static bool IsTcpPing(string hostname)
        {
            return hostname.Count(f => f == ':') == 1 || hostname.Contains("]:");
        }

        private void InitializeProbe()
        {
            IsActive = true;
            Status = ProbeStatus.Inactive;
            Statistics.Reset();
            IndeterminateCount = 0;
            HighLatencyCount = 0;
            _isLatencyHigh = false;
            ClearHistory();
        }

        private void StopProbe(ProbeStatus status)
        {
            CancelSource.Cancel();
            Status = status;
            IsActive = false;

            if (status != ProbeStatus.Error)
            {
                // Post, so the statistics come after any output the probe has already posted.
                Application.Current.Dispatcher.BeginInvoke(new Action(WriteFinalStatisticsToHistory));
            }

            AddStatusHistory(ProbeStatus.Stop);
        }

        // The host for output lines, with the alias in front when there is one: "core-sw01 [10.0.0.1]".
        private string GetDisplayName(string host)
        {
            return string.IsNullOrEmpty(DisplayAlias) ? host : $"{DisplayAlias} [{host}]";
        }

        private void AddStatusHistory(ProbeStatus status, bool isHidden = false)
        {
            StatusChange entry = new StatusChange
            {
                Timestamp = DateTime.Now,
                Hostname = Hostname,
                Alias = DisplayAlias,
                Status = status,
                HasStatusBeenCleared = isHidden
            };

            // The status history is shown on screen, so it is only changed on the UI thread.
            Application.Current.Dispatcher.BeginInvoke(new Action(() => StatusChangeLog.Add(entry)));
        }

        private async Task<bool> IsHostInvalid(string host, CancellationToken token)
        {
            try
            {
                switch (Uri.CheckHostName(host))
                {
                    case UriHostNameType.IPv4:
                    case UriHostNameType.IPv6:
                        // IP address was entered. Record directly as resolved address.
                        ResolvedAddress = host;
                        break;
                    case UriHostNameType.Dns:
                        IPAddress[] ipAddresses = await Dns.GetHostAddressesAsync(host);
                        token.ThrowIfCancellationRequested();
                        if (ipAddresses.Length > 0)
                        {
                            ResolvedAddress = ipAddresses[0].ToString();
                            AddHistory($"    ({ipAddresses[0]})");
                        }
                        break;
                    default:
                        throw new Exception();
                }
                return false;
            }
            catch
            {
                if (!token.IsCancellationRequested)
                {
                    AddHistory($"{Environment.NewLine}Unable to resolve hostname");
                }
                return true;
            }
        }

        private void WriteToLog(string message)
        {
            if (!ApplicationOptions.IsLogOutputEnabled || string.IsNullOrEmpty(ApplicationOptions.LogFolder))
            {
                return;
            }

            // The log is named after the label or alias, or after the host when there's neither.
            string filename = Util.GetSafeFilename(DisplayAlias);
            if (filename.Length == 0)
            {
                filename = Util.GetSafeFilename(Hostname);
            }
            string logPath = Path.Combine(ApplicationOptions.LogFolder, filename + ".txt");

            try
            {
                // Probes with the same name share a log file, and can write to it from different threads at the same time.
                lock (s_outputLogFileLock)
                {
                    File.AppendAllText(logPath, message.Insert(1, $"{DateTime.Now.ToShortDateString()} ") + Environment.NewLine);
                }
            }
            catch (Exception ex)
            {
                ApplicationOptions.IsLogOutputEnabled = false;
                ShowError($"Failed writing to log file. Logging has been disabled. Error: {ex.Message}");
            }
        }

        private void WriteToStatusChangesLog(StatusChange status)
        {
            if (!ApplicationOptions.IsLogStatusChangesEnabled || string.IsNullOrEmpty(ApplicationOptions.LogFolder))
            {
                return;
            }

            try
            {
                File.AppendAllText(Path.Combine(ApplicationOptions.LogFolder, Constants.StatusLogFileName),
                    $"{DateTime.Now.ToShortDateString()} {DateTime.Now.ToLongTimeString()}\t{status.Hostname}\t{status.Alias}\t{status.StatusAsString}{Environment.NewLine}");
            }
            catch (Exception ex)
            {
                ApplicationOptions.IsLogStatusChangesEnabled = false;
                ShowError($"Failed writing to log file. Logging has been disabled. Error: {ex.Message}");
            }
        }

        private void OnStatusChange(ProbeStatus newStatus, string alertType)
        {
            Status = newStatus;
            TriggerStatusChange(new StatusChange
            {
                Timestamp = DateTime.Now,
                Hostname = Hostname,
                Alias = DisplayAlias,
                Status = newStatus
            });

            if (ApplicationOptions.IsEmailAlertEnabled)
            {
                Email.SendAlert(alertType, Hostname, DisplayAlias);
            }
        }

        private void TriggerStatusChange(StatusChange status)
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                bool shouldPopup = ApplicationOptions.PopupOption == PopupNotificationOption.Always
                    || (ApplicationOptions.PopupOption == PopupNotificationOption.WhenMinimized
                    && Application.Current.MainWindow.WindowState == WindowState.Minimized);
                bool isNewPopup = shouldPopup && !Application.Current.Windows.OfType<PopupNotificationWindow>().Any();

                // A new popup only shows changes that happened since the last one.
                if (isNewPopup)
                {
                    foreach (StatusChange entry in StatusChangeLog)
                    {
                        entry.HasStatusBeenCleared = true;
                    }
                }

                StatusChangeLog.Add(status);

                if (isNewPopup)
                {
                    new PopupNotificationWindow(StatusChangeLog).Show();
                }
            }));

            if (ApplicationOptions.IsLogStatusChangesEnabled)
            {
                // Probes can write to this file from different threads at the same time.
                lock (s_statusLogFileLock)
                {
                    WriteToStatusChangesLog(status);
                }
            }

            if (status.Status == ProbeStatus.Down)
            {
                DownAlertManager.NotifyHostDown(this);
            }
            else if (status.Status == ProbeStatus.Up)
            {
                DownAlertManager.PlayUpAlert();
            }
        }

        /// <summary>
        /// Records a status transition from an external monitored source (such as an IP camera)
        /// into the unified Status History log, optional popup window, and status-change log file.
        /// </summary>
        public static void RecordExternalStatusChange(string safeAddress, string displayName, ProbeStatus newStatus, bool triggerPopup = true)
        {
            StatusChange status = new StatusChange
            {
                Timestamp = DateTime.Now,
                Hostname = safeAddress ?? string.Empty,
                Alias = displayName ?? string.Empty,
                Status = newStatus
            };

            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                bool shouldPopup = triggerPopup
                    && (ApplicationOptions.PopupOption == PopupNotificationOption.Always
                        || (ApplicationOptions.PopupOption == PopupNotificationOption.WhenMinimized
                            && Application.Current.MainWindow != null
                            && Application.Current.MainWindow.WindowState == WindowState.Minimized));
                bool isNewPopup = shouldPopup && !Application.Current.Windows.OfType<PopupNotificationWindow>().Any();

                if (isNewPopup)
                {
                    foreach (StatusChange entry in StatusChangeLog)
                    {
                        entry.HasStatusBeenCleared = true;
                    }
                }

                StatusChangeLog.Add(status);

                if (isNewPopup)
                {
                    new PopupNotificationWindow(StatusChangeLog).Show();
                }
            }));

            if (ApplicationOptions.IsLogStatusChangesEnabled)
            {
                lock (s_statusLogFileLock)
                {
                    try
                    {
                        File.AppendAllText(Path.Combine(ApplicationOptions.LogFolder, Constants.StatusLogFileName),
                            $"{DateTime.Now.ToShortDateString()} {DateTime.Now.ToLongTimeString()}\t{status.Hostname}\t{status.Alias}\t{status.StatusAsString}{Environment.NewLine}");
                    }
                    catch
                    {
                        // Ignore external log write errors to keep camera monitoring non-blocking.
                    }
                }
            }
        }

        private void ShowError(string message)
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                DialogWindow.ErrorWindow(message).ShowDialog()));
        }
    }
}
