using System;
using System.IO;
using System.Runtime.InteropServices;
using LibVLCSharp.Shared;

namespace vmPing.Services
{
    /// <summary>
    /// Lazily initializes and owns the single process-wide LibVLC instance used for RTSP camera playback.
    /// </summary>
    public static class LibVlcEngine
    {
        private static readonly object s_lock = new object();
        private static bool s_initialized;
        private static bool s_shuttingDown;
        private static LibVLC s_instance;
        private static string s_initError;

        public static bool TryGetInstance(out LibVLC instance, out string error)
        {
            lock (s_lock)
            {
                if (s_shuttingDown)
                {
                    instance = null;
                    error = "Shutting down.";
                    return false;
                }

                if (s_initialized)
                {
                    instance = s_instance;
                    error = s_initError;
                    return s_instance != null;
                }

                s_initialized = true;
                try
                {
                    string libVlcDir = ResolveLibVlcDirectory();
                    if (!string.IsNullOrEmpty(libVlcDir))
                    {
                        Core.Initialize(libVlcDir);
                    }
                    else
                    {
                        Core.Initialize();
                    }

                    // Software decoding into 32-byte aligned memory buffers avoids WPF HwndHost
                    // airspace issues and GPU driver stalls on 24/7 NOC displays and remote sessions.
                    s_instance = new LibVLC(
                        enableDebugLogs: false,
                        "--no-audio",
                        "--no-osd",
                        "--no-spu",
                        "--no-snapshot-preview",
                        "--no-video-title-show",
                        "--rtsp-tcp",
                        "--network-caching=350",
                        "--avcodec-hw=none",
                        "--quiet");

                    s_initError = null;
                }
                catch (Exception ex)
                {
                    s_instance = null;
                    s_initError = $"LibVLC unavailable: {ex.Message}";
                }

                instance = s_instance;
                error = s_initError;
                return s_instance != null;
            }
        }

        public static string ResolveLibVlcDirectory()
        {
            string baseDir = AppContext.BaseDirectory;
            string archFolder = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X86 => "win-x86",
                Architecture.Arm64 => "win-arm64",
                _ => "win-x64"
            };

            string[] candidates =
            {
                Path.Combine(baseDir, "libvlc", archFolder),
                Path.Combine(baseDir, "libvlc", "win-x64"),
                Path.Combine(baseDir, "libvlc", "win-x86")
            };

            foreach (string candidate in candidates)
            {
                if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "libvlc.dll")))
                {
                    return candidate;
                }
            }

            return null;
        }

        public static void Shutdown()
        {
            LibVLC toDispose;
            lock (s_lock)
            {
                s_shuttingDown = true;
                toDispose = s_instance;
                s_instance = null;
            }

            if (toDispose != null)
            {
                try
                {
                    toDispose.Dispose();
                }
                catch
                {
                    // Ignore native teardown issues on process exit.
                }
            }
        }
    }
}
