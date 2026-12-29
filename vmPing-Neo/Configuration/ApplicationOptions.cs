using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Text;

namespace vmPing.Configuration
{
    public static class ApplicationOptions
    {
        // Ping & probe options.
        public static int PingInterval { get; set; } = Constants.DefaultInterval;
        public static int PingTimeout { get; set; } = Constants.DefaultTimeout;
        public static int AlertThreshold { get; set; } = 2;
        public static LatencyMode LatencyDetectionMode { get; set; } = LatencyMode.Off;
        public static long HighLatencyMilliseconds { get; set; } = 50;
        public static int HighLatencyAlertTriggerCount { get; set; } = 2;
        public static int TTL { get; set; } = Constants.DefaultTTL;
        public static bool DontFragment { get; set; } = false;
        public static bool UseCustomPacketData { get; set; } = false;
        public static int PacketSize { get; set; } = Constants.DefaultPacketSize;
        public static string CustomPacketData { get; set; } = string.Empty;
        public static byte[] PingData { get; private set; }
        public static PingOptions PingOptions { get; }

        // Popup notifications.
        public static PopupNotificationOption PopupOption { get; set; } = PopupNotificationOption.Always;
        public static bool IsAutoDismissEnabled { get; set; } = false;
        public static int AutoDismissMilliseconds { get; set; } = 7000;

        // Email notifications.
        public static bool IsEmailAlertEnabled { get; set; } = false;
        public static bool IsEmailSslEnabled { get; set; } = false;
        public static string EmailServer { get; set; }
        public static string EmailUser { get; set; }
        public static string EmailPassword { get; set; }
        public static string EmailPort { get; set; } = "25";
        public static string EmailRecipient { get; set; }
        public static string EmailFromAddress { get; set; }

        // Audio alerts.
        public static bool IsAudioUpAlertEnabled { get; set; } = false;
        public static bool IsAudioDownAlertEnabled { get; set; } = false;
        public static string AudioUpFilePath { get; set; }
        public static string AudioDownFilePath { get; set; }
        public static bool IsAudioDownRepeatEnabled { get; set; } = true;
        public static int AudioDownRepeatIntervalSeconds { get; set; } = 10;

        // Logging.
        public static string LogFolder { get; set; }
        public static bool IsLogOutputEnabled { get; set; } = false;
        public static bool IsLogStatusChangesEnabled { get; set; } = false;

        // Startup options.
        public static StartMode InitialStartMode { get; set; } = StartMode.Blank;
        public static int InitialProbeCount { get; set; } = 2;
        public static int InitialColumnCount { get; set; } = 2;
        public static string InitialFavorite { get; set; } = null;
        public static bool IsStartMinimizedEnabled { get; set; } = false;
        public static WindowStartupOption WindowSizeOption { get; set; } = WindowStartupOption.Fixed;
        public static int WindowWidth { get; set; } = 800;
        public static int WindowHeight { get; set; } = 400;
        public static bool IsWindowMaximized { get; set; } = false;
        public static WindowStartupOption WindowPositionOption { get; set; } = WindowStartupOption.Default;
        public static int WindowLeft { get; set; } = 100;
        public static int WindowTop { get; set; } = 100;

        // Window options.
        public static bool IsAlwaysOnTopEnabled { get; set; } = false;
        public static bool IsMinimizeToTrayEnabled { get; set; } = false;
        public static bool IsExitToTrayEnabled { get; set; } = false;
        public static bool IsAlwaysShowTrayIconEnabled { get; set; } = false;

        // Fonts.
        public static int ProbeFontSize { get; set; } = 11;
        public static int ToolFontSize { get; set; } = 16;

        // Theme. CustomThemeName is the selected custom theme, or empty when a built-in theme is selected.
        public static ThemeMode Theme { get; set; } = ThemeMode.System;
        public static string CustomThemeName { get; set; } = string.Empty;
        public static List<ColorTheme> CustomThemes { get; set; } = new List<ColorTheme>();
        public static bool IsProbeSpacingEnabled { get; set; } = true;
        public static bool IsModernCardStyleEnabled { get; set; } = true;
        public static bool IsChartVisible { get; set; } = true;
        public static bool IsPingLogVisible { get; set; } = true;
        public static bool IsHostIpVisible { get; set; } = true;
        public static bool IsCompactModeEnabled { get; set; } = false;
        public static bool IsDownPulseAnimationEnabled { get; set; } = true;
        public static bool IsStatusBarVisible { get; set; } = true;
        public static int UiZoomPercent { get; set; } = 100;
        public static bool IsIndividualStartStopVisible { get; set; } = false;
        public static CategoryHeaderStyle CategoryHeaderStyle { get; set; } = CategoryHeaderStyle.Banner;
        public static bool IsOneCategoryPerPageEnabled { get; set; } = false;
        public static int PageRows { get; set; } = 0;
        public static bool IsPageRotationEnabled { get; set; } = true;
        public static int PageRotationIntervalSeconds { get; set; } = 15;
        public static bool IsJumpToDownPageEnabled { get; set; } = true;

        // Cameras.
        public static List<CameraConfig> Cameras { get; set; } = new List<CameraConfig>();
        public static int CameraGridColumns { get; set; } = 2;
        public static int CameraGridRows { get; set; } = 2;
        public static bool IsCameraPagesInRotationEnabled { get; set; } = true;
        public static int CameraPageRotationIntervalSeconds { get; set; } = 0;

        static ApplicationOptions()
        {
            // Set the default ping data.
            PingData = CreatePingData(PacketSize);

            // Set the default ping options.
            PingOptions = new PingOptions(TTL, DontFragment);
        }

        public static void ResetToDefaults()
        {
            PingInterval = Constants.DefaultInterval;
            PingTimeout = Constants.DefaultTimeout;
            AlertThreshold = 2;
            LatencyDetectionMode = LatencyMode.Off;
            HighLatencyMilliseconds = 50;
            HighLatencyAlertTriggerCount = 2;
            TTL = Constants.DefaultTTL;
            DontFragment = false;
            UseCustomPacketData = false;
            PacketSize = Constants.DefaultPacketSize;
            CustomPacketData = string.Empty;

            PopupOption = PopupNotificationOption.Always;
            IsAutoDismissEnabled = false;
            AutoDismissMilliseconds = 7000;

            IsEmailAlertEnabled = false;
            IsEmailSslEnabled = false;
            EmailServer = null;
            EmailUser = null;
            EmailPassword = null;
            EmailPort = "25";
            EmailRecipient = null;
            EmailFromAddress = null;

            IsAudioUpAlertEnabled = false;
            IsAudioDownAlertEnabled = false;
            AudioUpFilePath = null;
            AudioDownFilePath = null;
            IsAudioDownRepeatEnabled = true;
            AudioDownRepeatIntervalSeconds = 10;

            LogFolder = null;
            IsLogOutputEnabled = false;
            IsLogStatusChangesEnabled = false;

            InitialStartMode = StartMode.Blank;
            InitialProbeCount = 2;
            InitialColumnCount = 2;
            InitialFavorite = null;
            IsStartMinimizedEnabled = false;
            WindowSizeOption = WindowStartupOption.Fixed;
            WindowWidth = 800;
            WindowHeight = 400;
            IsWindowMaximized = false;
            WindowPositionOption = WindowStartupOption.Default;
            WindowLeft = 100;
            WindowTop = 100;

            IsAlwaysOnTopEnabled = false;
            IsMinimizeToTrayEnabled = false;
            IsExitToTrayEnabled = false;
            IsAlwaysShowTrayIconEnabled = false;

            Theme = ThemeMode.System;
            CustomThemeName = string.Empty;
            CustomThemes = new List<ColorTheme>();
            IsProbeSpacingEnabled = true;
            IsModernCardStyleEnabled = true;
            IsChartVisible = true;
            IsPingLogVisible = true;
            IsHostIpVisible = true;
            IsCompactModeEnabled = false;
            IsDownPulseAnimationEnabled = true;
            IsStatusBarVisible = true;
            UiZoomPercent = 100;
            IsIndividualStartStopVisible = false;
            CategoryHeaderStyle = CategoryHeaderStyle.Banner;
            IsOneCategoryPerPageEnabled = false;
            PageRows = 0;
            IsPageRotationEnabled = true;
            PageRotationIntervalSeconds = 15;
            IsJumpToDownPageEnabled = true;

            Cameras = new List<CameraConfig>();
            CameraGridColumns = 2;
            CameraGridRows = 2;
            IsCameraPagesInRotationEnabled = true;
            CameraPageRotationIntervalSeconds = 0;

            UpdatePingOptions();
        }

        // The custom theme with this name, or null. Case doesn't matter.
        public static ColorTheme FindCustomTheme(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            return CustomThemes.Find(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        public static void UpdatePingOptions()
        {
            PingOptions.Ttl = TTL;
            PingOptions.DontFragment = DontFragment;
            PingData = UseCustomPacketData
                ? Encoding.ASCII.GetBytes(CustomPacketData)
                : CreatePingData(PacketSize);
        }

        // Ping data of the given size, filled the same way as Windows ping.
        public static byte[] CreatePingData(int size)
        {
            byte[] data = new byte[size];
            for (int i = 0; i < size; i++)
            {
                data[i] = (byte)Constants.PingDataPattern[i % Constants.PingDataPattern.Length];
            }
            return data;
        }
    }
}
