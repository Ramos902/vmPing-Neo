using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Threading;
using System.Windows;
using vmPing.Configuration;
using vmPing.Models;
using vmPing.Probes;
using vmPing.Views;

namespace vmPing.Services
{
    /// <summary>
    /// Coordinates down-host and down-camera tracking and configurable intermittent audio alerts
    /// so multiple simultaneous outages produce one clean repeating alarm until all monitored items recover.
    /// </summary>
    public static class DownAlertManager
    {
        private const int ImmediateDebounceMs = 400;

        private static readonly object s_lock = new object();
        private static readonly HashSet<Probe> s_downProbes = new HashSet<Probe>();
        private static readonly HashSet<string> s_downCameraIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static Timer s_repeatTimer;
        private static SoundPlayer s_activeDownPlayer;
        private static bool s_isSilenced;
        private static long s_lastDownSoundTicks;

        public static event EventHandler StateChanged;
        public static event EventHandler<Probe> ProbeWentDown;
        public static event EventHandler<CameraFeed> CameraWentDown;

        private static int TotalDownLocked => s_downProbes.Count + s_downCameraIds.Count;

        public static int DownCount
        {
            get
            {
                lock (s_lock)
                {
                    return TotalDownLocked;
                }
            }
        }

        public static int DownCameraCount
        {
            get
            {
                lock (s_lock)
                {
                    return s_downCameraIds.Count;
                }
            }
        }

        public static bool IsSilenced
        {
            get
            {
                lock (s_lock)
                {
                    return s_isSilenced;
                }
            }
        }

        public static bool IsRepeatAlarmActive
        {
            get
            {
                lock (s_lock)
                {
                    return TotalDownLocked > 0
                        && ApplicationOptions.IsAudioDownAlertEnabled
                        && ApplicationOptions.IsAudioDownRepeatEnabled;
                }
            }
        }

        /// <summary>
        /// Tracks every status change on a probe so the down list stays accurate
        /// across recoveries, stops, errors, and initial-down probes.
        /// </summary>
        public static void UpdateProbeStatus(Probe probe, ProbeStatus previousStatus, ProbeStatus newStatus)
        {
            if (probe == null || probe.IsComment)
            {
                return;
            }

            bool changed = false;
            bool wentDown = false;

            lock (s_lock)
            {
                if (newStatus == ProbeStatus.Down)
                {
                    if (s_downProbes.Add(probe))
                    {
                        // A new host went down: clear any previous outage silence.
                        s_isSilenced = false;
                        changed = true;
                        wentDown = true;
                    }

                    EnsureTimerStateLocked(resetInterval: false);
                }
                else if (previousStatus == ProbeStatus.Down)
                {
                    if (s_downProbes.Remove(probe))
                    {
                        changed = true;
                    }

                    if (TotalDownLocked == 0)
                    {
                        StopTimerAndSoundLocked();
                        s_isSilenced = false;
                    }
                }
            }

            if (changed)
            {
                RaiseStateChanged();
            }

            if (wentDown)
            {
                ProbeWentDown?.Invoke(null, probe);
            }
        }

        /// <summary>
        /// Tracks status transitions for cameras with AlertOnDown enabled, triggering unified
        /// audio alerts, repeating outage alarms, and automatic page-jump notifications.
        /// </summary>
        public static void UpdateCameraStatus(CameraFeed feed, ProbeStatus previousStatus, ProbeStatus newStatus)
        {
            if (feed == null || string.IsNullOrWhiteSpace(feed.Id))
            {
                return;
            }

            if (!feed.AlertOnDown)
            {
                UnregisterCamera(feed.Id);
                return;
            }

            bool changed = false;
            bool wentDown = false;
            bool recoveredFromDown = false;
            bool shouldPlayDownNow = false;
            string soundPath = null;

            lock (s_lock)
            {
                if (newStatus == ProbeStatus.Down)
                {
                    if (s_downCameraIds.Add(feed.Id))
                    {
                        s_isSilenced = false;
                        changed = true;
                        wentDown = true;

                        if (ApplicationOptions.IsAudioDownAlertEnabled)
                        {
                            long now = Environment.TickCount64;
                            if (now - s_lastDownSoundTicks >= ImmediateDebounceMs)
                            {
                                s_lastDownSoundTicks = now;
                                shouldPlayDownNow = true;
                                soundPath = ApplicationOptions.AudioDownFilePath;
                            }

                            EnsureTimerStateLocked(resetInterval: true);
                        }
                        else
                        {
                            StopTimerAndSoundLocked();
                        }
                    }
                    else
                    {
                        EnsureTimerStateLocked(resetInterval: false);
                    }
                }
                else if (previousStatus == ProbeStatus.Down)
                {
                    if (s_downCameraIds.Remove(feed.Id))
                    {
                        changed = true;
                        if (newStatus == ProbeStatus.Up)
                        {
                            recoveredFromDown = true;
                        }
                    }

                    if (TotalDownLocked == 0)
                    {
                        StopTimerAndSoundLocked();
                        s_isSilenced = false;
                    }
                }
            }

            if (shouldPlayDownNow)
            {
                PlayDownSound(soundPath);
            }
            else if (recoveredFromDown)
            {
                PlayUpAlert();
            }

            if (changed)
            {
                RaiseStateChanged();
            }

            if (wentDown)
            {
                CameraWentDown?.Invoke(null, feed);
            }
        }

        public static void UnregisterCamera(string cameraId)
        {
            if (string.IsNullOrWhiteSpace(cameraId))
            {
                return;
            }

            bool changed;
            lock (s_lock)
            {
                changed = s_downCameraIds.Remove(cameraId);
                if (TotalDownLocked == 0)
                {
                    StopTimerAndSoundLocked();
                    s_isSilenced = false;
                }
            }

            if (changed)
            {
                RaiseStateChanged();
            }
        }

        public static void SyncActiveCameras(IEnumerable<string> activeAlertCameraIds)
        {
            HashSet<string> allowed = new HashSet<string>(
                activeAlertCameraIds ?? Array.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);

            bool changed = false;
            lock (s_lock)
            {
                if (s_downCameraIds.Count > 0)
                {
                    int removed = s_downCameraIds.RemoveWhere(id => !allowed.Contains(id));
                    changed = removed > 0;
                    if (TotalDownLocked == 0)
                    {
                        StopTimerAndSoundLocked();
                        s_isSilenced = false;
                    }
                }
            }

            if (changed)
            {
                RaiseStateChanged();
            }
        }

        /// <summary>
        /// Called when an active probe transitions to Down and triggers a status-change alert.
        /// Plays the down sound immediately (debounced) and restarts the intermittent repeat cycle.
        /// </summary>
        public static void NotifyHostDown(Probe probe)
        {
            bool shouldPlayNow = false;
            string soundPath = null;

            lock (s_lock)
            {
                if (probe != null && !probe.IsComment)
                {
                    s_downProbes.Add(probe);
                }

                s_isSilenced = false;

                if (ApplicationOptions.IsAudioDownAlertEnabled)
                {
                    long now = Environment.TickCount64;
                    if (now - s_lastDownSoundTicks >= ImmediateDebounceMs)
                    {
                        s_lastDownSoundTicks = now;
                        shouldPlayNow = true;
                        soundPath = ApplicationOptions.AudioDownFilePath;
                    }

                    EnsureTimerStateLocked(resetInterval: true);
                }
                else
                {
                    StopTimerAndSoundLocked();
                }
            }

            if (shouldPlayNow)
            {
                PlayDownSound(soundPath);
            }

            RaiseStateChanged();
        }

        public static void PlayUpAlert()
        {
            if (!ApplicationOptions.IsAudioUpAlertEnabled)
            {
                return;
            }

            if (!PlaySoundFile(ApplicationOptions.AudioUpFilePath, isDownAlert: false))
            {
                ApplicationOptions.IsAudioUpAlertEnabled = false;
            }
        }

        public static void UnregisterProbe(Probe probe)
        {
            if (probe == null)
            {
                return;
            }

            bool changed;
            lock (s_lock)
            {
                changed = s_downProbes.Remove(probe);
                if (TotalDownLocked == 0)
                {
                    StopTimerAndSoundLocked();
                    s_isSilenced = false;
                }
            }

            if (changed)
            {
                RaiseStateChanged();
            }
        }

        public static void ClearCameras()
        {
            bool changed;
            lock (s_lock)
            {
                changed = s_downCameraIds.Count > 0;
                s_downCameraIds.Clear();
                if (TotalDownLocked == 0)
                {
                    StopTimerAndSoundLocked();
                    s_isSilenced = false;
                }
            }

            if (changed)
            {
                RaiseStateChanged();
            }
        }

        public static void Clear()
        {
            bool changed;
            lock (s_lock)
            {
                changed = TotalDownLocked > 0 || s_isSilenced;
                s_downProbes.Clear();
                s_downCameraIds.Clear();
                s_isSilenced = false;
                StopTimerAndSoundLocked();
            }

            if (changed)
            {
                RaiseStateChanged();
            }
        }

        public static void ToggleSilence()
        {
            bool playNow = false;
            string soundPath = null;

            lock (s_lock)
            {
                if (TotalDownLocked == 0)
                {
                    s_isSilenced = false;
                    StopTimerAndSoundLocked();
                }
                else
                {
                    s_isSilenced = !s_isSilenced;
                    if (s_isSilenced)
                    {
                        StopTimerAndSoundLocked();
                    }
                    else if (ApplicationOptions.IsAudioDownAlertEnabled)
                    {
                        s_lastDownSoundTicks = Environment.TickCount64;
                        playNow = true;
                        soundPath = ApplicationOptions.AudioDownFilePath;
                        EnsureTimerStateLocked(resetInterval: true);
                    }
                }
            }

            if (playNow)
            {
                PlayDownSound(soundPath);
            }

            RaiseStateChanged();
        }

        public static void RefreshSettings()
        {
            lock (s_lock)
            {
                if (TotalDownLocked == 0
                    || s_isSilenced
                    || !ApplicationOptions.IsAudioDownAlertEnabled
                    || !ApplicationOptions.IsAudioDownRepeatEnabled)
                {
                    StopTimerAndSoundLocked();
                }
                else
                {
                    EnsureTimerStateLocked(resetInterval: true);
                }
            }

            RaiseStateChanged();
        }

        private static void EnsureTimerStateLocked(bool resetInterval)
        {
            bool shouldRepeat = TotalDownLocked > 0
                && !s_isSilenced
                && ApplicationOptions.IsAudioDownAlertEnabled
                && ApplicationOptions.IsAudioDownRepeatEnabled;

            if (!shouldRepeat)
            {
                StopTimerLocked();
                return;
            }

            int intervalMs = Math.Clamp(ApplicationOptions.AudioDownRepeatIntervalSeconds, 1, 3600) * 1000;

            if (s_repeatTimer == null)
            {
                s_repeatTimer = new Timer(OnRepeatTimerTick, null, intervalMs, intervalMs);
            }
            else if (resetInterval)
            {
                s_repeatTimer.Change(intervalMs, intervalMs);
            }
        }

        private static void OnRepeatTimerTick(object state)
        {
            string soundPath;
            lock (s_lock)
            {
                if (TotalDownLocked == 0
                    || s_isSilenced
                    || !ApplicationOptions.IsAudioDownAlertEnabled
                    || !ApplicationOptions.IsAudioDownRepeatEnabled)
                {
                    StopTimerLocked();
                    return;
                }

                s_lastDownSoundTicks = Environment.TickCount64;
                soundPath = ApplicationOptions.AudioDownFilePath;
            }

            PlayDownSound(soundPath);
        }

        private static void PlayDownSound(string path)
        {
            if (!PlaySoundFile(path, isDownAlert: true))
            {
                lock (s_lock)
                {
                    ApplicationOptions.IsAudioDownAlertEnabled = false;
                    StopTimerAndSoundLocked();
                }
                RaiseStateChanged();
            }
        }

        private static bool PlaySoundFile(string path, bool isDownAlert)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    throw new FileNotFoundException("Audio file not found.", path);
                }

                if (isDownAlert)
                {
                    SoundPlayer player = new SoundPlayer(path);
                    SoundPlayer previous;
                    lock (s_lock)
                    {
                        previous = s_activeDownPlayer;
                        s_activeDownPlayer = player;
                    }

                    try
                    {
                        previous?.Stop();
                        previous?.Dispose();
                    }
                    catch
                    {
                        // Ignore cleanup errors on previous sound player.
                    }

                    player.Play();
                }
                else
                {
                    using (SoundPlayer player = new SoundPlayer(path))
                    {
                        player.Play();
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                    DialogWindow.ErrorWindow($"Failed to play audio file. Audio alerts have been disabled. Error: {ex.Message}").ShowDialog()));
                return false;
            }
        }

        private static void StopTimerAndSoundLocked()
        {
            StopTimerLocked();
            if (s_activeDownPlayer != null)
            {
                try
                {
                    s_activeDownPlayer.Stop();
                    s_activeDownPlayer.Dispose();
                }
                catch
                {
                    // Ignore stop/dispose errors.
                }
                s_activeDownPlayer = null;
            }
        }

        private static void StopTimerLocked()
        {
            if (s_repeatTimer != null)
            {
                s_repeatTimer.Dispose();
                s_repeatTimer = null;
            }
        }

        private static void RaiseStateChanged()
        {
            StateChanged?.Invoke(null, EventArgs.Empty);
        }
    }
}
