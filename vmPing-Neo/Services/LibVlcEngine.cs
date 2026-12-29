using System;
using System.Collections.Generic;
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
                        string pluginsDir = Path.Combine(libVlcDir, "plugins");
                        if (Directory.Exists(pluginsDir))
                        {
                            Environment.SetEnvironmentVariable("VLC_PLUGIN_PATH", pluginsDir);
                        }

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
            string archFolder = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X86 => "win-x86",
                Architecture.Arm64 => "win-arm64",
                _ => "win-x64"
            };

            foreach (string rootDir in EnumerateSearchRoots())
            {
                string[] candidates =
                {
                    Path.Combine(rootDir, "libvlc", archFolder),
                    Path.Combine(rootDir, "libvlc"),
                    rootDir
                };

                foreach (string candidate in candidates)
                {
                    if (HasValidLibVlcBinaries(candidate))
                    {
                        return candidate;
                    }
                }
            }

            // Fallback to a matching-architecture VLC installation if native binaries were not bundled.
            foreach (string systemDir in EnumerateSystemVlcDirectories())
            {
                if (HasValidLibVlcBinaries(systemDir))
                {
                    return systemDir;
                }
            }

            return null;
        }

        private static IEnumerable<string> EnumerateSearchRoots()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Standard output directory (and any custom libvlc folder placed next to the exe).
            if (TryAddRoot(seen, AppContext.BaseDirectory, out string baseDir))
            {
                yield return baseDir;
            }

            // 2. Self-extracted native library directories for PublishSingleFile builds
            //    (%TEMP%\.net\vmPing-Neo\<bundle-hash>\).
            if (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") is string nativeDirs
                && !string.IsNullOrWhiteSpace(nativeDirs))
            {
                foreach (string entry in nativeDirs.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (TryAddRoot(seen, entry, out string normalized))
                    {
                        yield return normalized;
                    }
                }
            }

            // 3. Process executable directory as an additional guard.
            string processDir = !string.IsNullOrEmpty(Environment.ProcessPath)
                ? Path.GetDirectoryName(Environment.ProcessPath)
                : null;
            if (TryAddRoot(seen, processDir, out string normalizedProcessDir))
            {
                yield return normalizedProcessDir;
            }
        }

        private static IEnumerable<string> EnumerateSystemVlcDirectories()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (TryAddRoot(seen, string.IsNullOrEmpty(pf) ? null : Path.Combine(pf, "VideoLAN", "VLC"), out string dir))
                {
                    yield return dir;
                }
            }
            else if (RuntimeInformation.ProcessArchitecture == Architecture.X86)
            {
                string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                if (TryAddRoot(seen, string.IsNullOrEmpty(pf86) ? null : Path.Combine(pf86, "VideoLAN", "VLC"), out string dir86))
                {
                    yield return dir86;
                }

                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (TryAddRoot(seen, string.IsNullOrEmpty(pf) ? null : Path.Combine(pf, "VideoLAN", "VLC"), out string dir))
                {
                    yield return dir;
                }
            }
        }

        private static bool TryAddRoot(HashSet<string> seen, string path, out string normalized)
        {
            normalized = null;
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            string trimmed = path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.IsNullOrEmpty(trimmed))
            {
                return false;
            }

            if (seen.Add(trimmed))
            {
                normalized = trimmed;
                return true;
            }

            return false;
        }

        private static bool HasValidLibVlcBinaries(string dir)
        {
            return !string.IsNullOrWhiteSpace(dir)
                && Directory.Exists(dir)
                && File.Exists(Path.Combine(dir, "libvlc.dll"))
                && File.Exists(Path.Combine(dir, "libvlccore.dll"))
                && Directory.Exists(Path.Combine(dir, "plugins"));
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
