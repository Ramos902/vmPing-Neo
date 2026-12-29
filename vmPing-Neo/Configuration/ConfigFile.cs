using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using vmPing.Properties;
using vmPing.Services;

namespace vmPing.Configuration
{
    internal static class ConfigFile
    {
        public const string RootElementName = "vmping-neo";
        public const string LegacyRootElementName = "vmping";
        public const string EmbeddedSeedResourceName = "vmPing-Neo.Configuration.seed.xml";
        public static readonly string DefaultFilePath = Environment.ExpandEnvironmentVariables(@"%APPDATA%\vmPing-Neo\vmPing-Neo.xml");
        public static readonly string LegacyAppDataFilePath = Environment.ExpandEnvironmentVariables(@"%APPDATA%\vmPing\vmPing.xml");
        public static readonly string LegacyFilePath = Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\vmPing\vmPing.xml");
        public static readonly string PortableFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "vmPing-Neo.xml");
        public static readonly string LegacyPortableFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "vmPing.xml");

        public static string FilePath = DefaultFilePath;

        public static bool IsPortableMode =>
            string.Equals(FilePath, PortableFilePath, StringComparison.OrdinalIgnoreCase)
            || string.Equals(FilePath, LegacyPortableFilePath, StringComparison.OrdinalIgnoreCase);

        static ConfigFile()
        {
            // If a configuration file exists in the current directory, use it (portable mode).
            // Otherwise, the default location is used (%APPDATA%\vmPing-Neo\vmPing-Neo.xml).
            if (File.Exists(PortableFilePath))
            {
                FilePath = PortableFilePath;
            }
            else if (File.Exists(LegacyPortableFilePath))
            {
                FilePath = LegacyPortableFilePath;
            }
            else
            {
                FilePath = DefaultFilePath;
            }
        }

        public static bool IsValidRootElementName(string name)
        {
            return string.Equals(name, RootElementName, StringComparison.Ordinal)
                || string.Equals(name, LegacyRootElementName, StringComparison.Ordinal);
        }

        public static XElement GetRootElement(XDocument document)
        {
            return document?.Root != null && IsValidRootElementName(document.Root.Name.LocalName)
                ? document.Root
                : null;
        }

        public static XmlNode GetRootNode(XmlDocument document)
        {
            return document?.DocumentElement != null && IsValidRootElementName(document.DocumentElement.Name)
                ? document.DocumentElement
                : null;
        }

        public static bool Exists()
        {
            return File.Exists(FilePath);
        }

        public static bool HasEmbeddedSeed()
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedSeedResourceName))
            {
                return stream != null;
            }
        }

        public static bool EnsureInitialized(bool showErrorDialog = true)
        {
            if (Exists())
            {
                return true;
            }

            try
            {
                EnsureDirectoryExists();

                // Migrate legacy configuration from %APPDATA%\vmPing or %LOCALAPPDATA%\vmPing if present.
                if (!IsPortableMode)
                {
                    string legacySourcePath = File.Exists(LegacyAppDataFilePath)
                        ? LegacyAppDataFilePath
                        : (File.Exists(LegacyFilePath) ? LegacyFilePath : null);
                    if (legacySourcePath != null)
                    {
                        string legacyXml = File.ReadAllText(legacySourcePath, Encoding.UTF8);
                        WriteSafely(path => File.WriteAllText(path, legacyXml, new UTF8Encoding(false)));
                        return true;
                    }
                }

                WriteDefaultDocument();
                return true;
            }
            catch (Exception ex)
            {
                if (showErrorDialog)
                {
                    Util.ShowError($"{Strings.Error_CreateConfig} {ex.Message}");
                }
                return false;
            }
        }

        public static bool IsReady()
        {
            return EnsureInitialized(showErrorDialog: true);
        }

        public static string ReadRawXml()
        {
            EnsureInitialized(showErrorDialog: false);
            return Exists()
                ? File.ReadAllText(FilePath, Encoding.UTF8)
                : string.Empty;
        }

        public static bool TryValidateXml(string xmlText, out XDocument document, out string errorMessage)
        {
            document = null;
            errorMessage = null;

            if (string.IsNullOrWhiteSpace(xmlText))
            {
                errorMessage = "The configuration XML cannot be empty.";
                return false;
            }

            try
            {
                document = XDocument.Parse(xmlText);
                if (GetRootElement(document) == null)
                {
                    errorMessage = "Invalid configuration XML: the root element must be <vmping-neo> or <vmping>.";
                    document = null;
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                errorMessage = $"Invalid XML syntax: {ex.Message}";
                return false;
            }
        }

        public static bool SaveRawXml(string xmlText, out string errorMessage)
        {
            if (!TryValidateXml(xmlText, out _, out errorMessage))
            {
                return false;
            }

            try
            {
                EnsureDirectoryExists();
                WriteSafely(path => File.WriteAllText(path, xmlText, new UTF8Encoding(false)));
                Load();
                ThemeManager.SetMode(ApplicationOptions.Theme);
                DownAlertManager.RefreshSettings();
                errorMessage = null;
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        public static bool RestoreDefaults(out string errorMessage)
        {
            try
            {
                EnsureDirectoryExists();
                ApplicationOptions.ResetToDefaults();
                WriteDefaultDocument();
                Load();
                ThemeManager.SetMode(ApplicationOptions.Theme);
                DownAlertManager.RefreshSettings();
                errorMessage = null;
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        private static void EnsureDirectoryExists()
        {
            string directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        private static void WriteDefaultDocument()
        {
            if (TryReadEmbeddedSeed(out string seedXml) && TryValidateXml(seedXml, out _, out _))
            {
                WriteSafely(path => File.WriteAllText(path, seedXml, new UTF8Encoding(false)));
                return;
            }

            XDocument xd = new XDocument(
                new XDeclaration("1.0", "utf-8", null),
                new XElement(RootElementName,
                    new XElement("aliases"),
                    new XElement("favorites"),
                    GenerateConfigurationNode(),
                    new XElement("themes"),
                    new XElement("cameras")));
            WriteSafely(xd.Save);
        }

        private static bool TryReadEmbeddedSeed(out string seedXml)
        {
            seedXml = null;
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedSeedResourceName))
            {
                if (stream == null)
                {
                    return false;
                }

                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    seedXml = reader.ReadToEnd();
                    return !string.IsNullOrWhiteSpace(seedXml);
                }
            }
        }

        // Saves to a temporary file first, then replaces the config file with it.
        // If saving fails, the config file is left as it was.
        public static void WriteSafely(Action<string> save)
        {
            string tempPath = FilePath + ".tmp";
            try
            {
                save(tempPath);
                if (File.Exists(FilePath))
                {
                    File.Replace(tempPath, FilePath, null);
                }
                else
                {
                    File.Move(tempPath, FilePath);
                }
            }
            catch
            {
                File.Delete(tempPath);
                throw;
            }
        }

        public static string GetEscapedXpath(string xpath)
        {
            if (!xpath.Contains("'"))
            {
                return '\'' + xpath + '\'';
            }
            else if (!xpath.Contains("\""))
            {
                return '"' + xpath + '"';
            }
            else
            {
                return "concat('" + xpath.Replace("'", "',\"'\",'") + "')";
            }
        }

        public static void Save()
        {
            if (!IsReady())
            {
                return;
            }

            try
            {
                // Open XML configuration file and get root <vmping-neo> or <vmping> node.
                XDocument xd = XDocument.Load(FilePath);
                XElement root = GetRootElement(xd)
                    ?? throw new XmlException("Invalid configuration file.");

                // Delete old nodes then recreate them with current config.
                // <colors> is from before saved themes. It's read once when upgrading, then replaced by <themes>.
                root.Descendants("configuration").Remove();
                root.Descendants("colors").Remove();
                root.Descendants("themes").Remove();
                root.Descendants("cameras").Remove();
                root.Add(GenerateConfigurationNode());
                root.Add(GenerateThemesNode());
                root.Add(GenerateCamerasNode());

                WriteSafely(xd.Save);
            }
            catch (Exception ex)
            {
                Util.ShowError($"{Strings.Error_WriteConfig} {ex.Message}");
            }
        }

        // Saves only the <cameras> section and camera display options without altering other unsaved settings.
        public static void SaveCameras()
        {
            if (!IsReady())
            {
                return;
            }

            try
            {
                XDocument xd = XDocument.Load(FilePath);
                XElement root = GetRootElement(xd)
                    ?? throw new XmlException("Invalid configuration file.");

                XElement configuration = root.Element("configuration");
                if (configuration == null)
                {
                    configuration = GenerateConfigurationNode();
                    root.Add(configuration);
                }
                else
                {
                    SetOption(configuration, "CameraGridColumns", ApplicationOptions.CameraGridColumns);
                    SetOption(configuration, "CameraGridRows", ApplicationOptions.CameraGridRows);
                    SetOption(configuration, "IsCameraPagesInRotationEnabled", ApplicationOptions.IsCameraPagesInRotationEnabled);
                    SetOption(configuration, "CameraPageRotationIntervalSeconds", ApplicationOptions.CameraPageRotationIntervalSeconds);
                }

                root.Elements("cameras").Remove();
                root.Add(GenerateCamerasNode());

                WriteSafely(xd.Save);
            }
            catch (Exception ex)
            {
                Util.ShowError($"{Strings.Error_WriteConfig} {ex.Message}");
            }
        }

        // Updates only the window size and position in the config file.
        public static void SaveWindowPlacement(bool saveSize, bool savePosition)
        {
            if (!Exists())
            {
                return;
            }

            try
            {
                XDocument xd = XDocument.Load(FilePath);
                XElement configuration = GetRootElement(xd)?.Element("configuration")
                    ?? throw new XmlException("Invalid configuration file.");

                if (saveSize)
                {
                    SetOption(configuration, "WindowWidth", ApplicationOptions.WindowWidth);
                    SetOption(configuration, "WindowHeight", ApplicationOptions.WindowHeight);
                    SetOption(configuration, "IsWindowMaximized", ApplicationOptions.IsWindowMaximized);
                }
                if (savePosition)
                {
                    SetOption(configuration, "WindowLeft", ApplicationOptions.WindowLeft);
                    SetOption(configuration, "WindowTop", ApplicationOptions.WindowTop);
                }

                WriteSafely(xd.Save);
            }
            catch
            {
                // Called while closing, so an error message isn't worth showing.
            }
        }

        private static void SetOption(XElement configuration, string name, object value)
        {
            XElement option = configuration.Elements("option")
                .FirstOrDefault(x => (string)x.Attribute("name") == name);
            if (option == null)
            {
                configuration.Add(new XElement("option", new XAttribute("name", name), value));
            }
            else
            {
                option.SetValue(value);
            }
        }

        private static XElement GenerateConfigurationNode()
        {
            // In XML, options are written as:
            // <configuration>
            //   <option name="MyOptionName">myValue</option>
            // </configuration>

            // Local function to create nodes.
            XElement Node(string name, object value) =>
                new XElement("option", new XAttribute("name", name), value ?? string.Empty);

            return new XElement("configuration",
                Node("PingInterval", ApplicationOptions.PingInterval),
                Node("PingTimeout", ApplicationOptions.PingTimeout),
                Node("TTL", ApplicationOptions.TTL),
                Node("DontFragment", ApplicationOptions.DontFragment),
                Node("UseCustomPacketData", ApplicationOptions.UseCustomPacketData),
                Node("PacketSize", ApplicationOptions.PacketSize),
                Node("CustomPacketData", ApplicationOptions.CustomPacketData),
                Node("AlertThreshold", ApplicationOptions.AlertThreshold),
                new XComment(" LatencyDetectionMode: [Off, Dynamic, Fixed] "),
                Node("LatencyDetectionMode", ApplicationOptions.LatencyDetectionMode),
                Node("HighLatencyMilliseconds", ApplicationOptions.HighLatencyMilliseconds),
                Node("HighLatencyAlertTriggerCount", ApplicationOptions.HighLatencyAlertTriggerCount),
                new XComment(" InitialStartMode: [Blank, MultiInput, Favorite] "),
                Node("InitialStartMode", ApplicationOptions.InitialStartMode),
                Node("InitialProbeCount", ApplicationOptions.InitialProbeCount),
                Node("InitialColumnCount", ApplicationOptions.InitialColumnCount),
                Node("InitialFavorite", ApplicationOptions.InitialFavorite),
                Node("IsStartMinimizedEnabled", ApplicationOptions.IsStartMinimizedEnabled),
                new XComment(" WindowSizeOption: [Remember, Fixed] "),
                Node("WindowSizeOption", ApplicationOptions.WindowSizeOption),
                Node("WindowWidth", ApplicationOptions.WindowWidth),
                Node("WindowHeight", ApplicationOptions.WindowHeight),
                Node("IsWindowMaximized", ApplicationOptions.IsWindowMaximized),
                new XComment(" WindowPositionOption: [Default, Remember, Fixed] "),
                Node("WindowPositionOption", ApplicationOptions.WindowPositionOption),
                Node("WindowLeft", ApplicationOptions.WindowLeft),
                Node("WindowTop", ApplicationOptions.WindowTop),
                new XComment(" PopupNotifications: [Always, Never, WhenMinimized] "),
                Node("PopupNotifications", ApplicationOptions.PopupOption),
                Node("IsAutoDismissEnabled", ApplicationOptions.IsAutoDismissEnabled),
                Node("AutoDismissMilliseconds", ApplicationOptions.AutoDismissMilliseconds),
                Node("IsEmailAlertEnabled", ApplicationOptions.IsEmailAlertEnabled),
                Node("EmailServer", ApplicationOptions.EmailServer),
                Node("EmailPort", ApplicationOptions.EmailPort),
                Node("IsEmailSslEnabled", ApplicationOptions.IsEmailSslEnabled),
                Node("EmailUser", string.IsNullOrWhiteSpace(ApplicationOptions.EmailUser)
                    ? string.Empty
                    : StringCipher.Encrypt(ApplicationOptions.EmailUser)),
                Node("EmailPassword", string.IsNullOrWhiteSpace(ApplicationOptions.EmailPassword)
                        ? string.Empty
                        : StringCipher.Encrypt(ApplicationOptions.EmailPassword)),
                Node("EmailRecipient", ApplicationOptions.EmailRecipient),
                Node("EmailFromAddress", ApplicationOptions.EmailFromAddress),
                Node("IsAudioUpAlertEnabled", ApplicationOptions.IsAudioUpAlertEnabled),
                Node("AudioUpFilePath", ApplicationOptions.AudioUpFilePath),
                Node("IsAudioDownAlertEnabled", ApplicationOptions.IsAudioDownAlertEnabled),
                Node("AudioDownFilePath", ApplicationOptions.AudioDownFilePath),
                Node("IsAudioDownRepeatEnabled", ApplicationOptions.IsAudioDownRepeatEnabled),
                Node("AudioDownRepeatIntervalSeconds", ApplicationOptions.AudioDownRepeatIntervalSeconds),
                Node("LogFolder", ApplicationOptions.LogFolder),
                Node("IsLogOutputEnabled", ApplicationOptions.IsLogOutputEnabled),
                Node("IsLogStatusChangesEnabled", ApplicationOptions.IsLogStatusChangesEnabled),
                Node("IsAlwaysOnTopEnabled", ApplicationOptions.IsAlwaysOnTopEnabled),
                Node("IsMinimizeToTrayEnabled", ApplicationOptions.IsMinimizeToTrayEnabled),
                Node("IsExitToTrayEnabled", ApplicationOptions.IsExitToTrayEnabled),
                Node("IsAlwaysShowTrayIconEnabled", ApplicationOptions.IsAlwaysShowTrayIconEnabled),
                new XComment(" Theme: [System, Light, Dark, NocSlate, Nord, Emerald, HighContrast] "),
                Node("Theme", ApplicationOptions.Theme),
                new XComment(" CustomTheme: the name of a theme under <themes>, or empty for the built-in colors "),
                Node("CustomTheme", ApplicationOptions.CustomThemeName),
                Node("IsProbeSpacingEnabled", ApplicationOptions.IsProbeSpacingEnabled),
                Node("IsModernCardStyleEnabled", ApplicationOptions.IsModernCardStyleEnabled),
                Node("IsChartVisible", ApplicationOptions.IsChartVisible),
                Node("IsPingLogVisible", ApplicationOptions.IsPingLogVisible),
                Node("IsHostIpVisible", ApplicationOptions.IsHostIpVisible),
                Node("IsCompactModeEnabled", ApplicationOptions.IsCompactModeEnabled),
                Node("IsDownPulseAnimationEnabled", ApplicationOptions.IsDownPulseAnimationEnabled),
                Node("IsStatusBarVisible", ApplicationOptions.IsStatusBarVisible),
                Node("UiZoomPercent", ApplicationOptions.UiZoomPercent),
                Node("IsIndividualStartStopVisible", ApplicationOptions.IsIndividualStartStopVisible),
                new XComment(" CategoryHeaderStyle: [Banner, BoldLine, Minimal] "),
                Node("CategoryHeaderStyle", ApplicationOptions.CategoryHeaderStyle),
                Node("IsOneCategoryPerPageEnabled", ApplicationOptions.IsOneCategoryPerPageEnabled),
                Node("PageRows", ApplicationOptions.PageRows),
                Node("IsPageRotationEnabled", ApplicationOptions.IsPageRotationEnabled),
                Node("PageRotationIntervalSeconds", ApplicationOptions.PageRotationIntervalSeconds),
                Node("IsJumpToDownPageEnabled", ApplicationOptions.IsJumpToDownPageEnabled),
                Node("CameraGridColumns", ApplicationOptions.CameraGridColumns),
                Node("CameraGridRows", ApplicationOptions.CameraGridRows),
                Node("IsCameraPagesInRotationEnabled", ApplicationOptions.IsCameraPagesInRotationEnabled),
                Node("CameraPageRotationIntervalSeconds", ApplicationOptions.CameraPageRotationIntervalSeconds)
            );
        }

        private static XElement GenerateCamerasNode()
        {
            return new XElement("cameras", ApplicationOptions.Cameras.Select(GenerateCameraNode));
        }

        internal static XElement GenerateCameraNode(CameraConfig camera)
        {
            camera.Normalize();

            XElement Node(string name, object value) =>
                new XElement("option", new XAttribute("name", name), value ?? string.Empty);

            return new XElement("camera",
                new XAttribute("id", camera.Id),
                new XAttribute("name", camera.Name),
                new XAttribute("enabled", camera.IsEnabled),
                new XAttribute("mode", camera.StreamMode),
                new XAttribute("preset", camera.Preset),
                new XAttribute("alertOnDown", camera.AlertOnDown),
                Node("Host", camera.Host),
                Node("HttpPort", camera.HttpPort),
                Node("RtspPort", camera.RtspPort),
                Node("Channel", camera.Channel),
                Node("CustomSnapshotUrl", camera.CustomSnapshotUrl),
                Node("CustomRtspUrl", camera.CustomRtspUrl),
                Node("CustomRtspHdUrl", camera.CustomRtspHdUrl),
                Node("Username", ProtectConfigSecret(camera.Username)),
                Node("Password", ProtectConfigSecret(camera.Password)),
                Node("SnapshotIntervalSeconds", camera.SnapshotIntervalSeconds),
                Node("FailureThreshold", camera.FailureThreshold));
        }

        private static string ProtectConfigSecret(string plainText)
        {
            if (string.IsNullOrEmpty(plainText))
            {
                return string.Empty;
            }

            return "enc:" + StringCipher.Encrypt(plainText);
        }

        private static string UnprotectConfigSecret(string storedValue)
        {
            if (string.IsNullOrEmpty(storedValue))
            {
                return string.Empty;
            }

            if (storedValue.StartsWith("enc:", StringComparison.Ordinal))
            {
                try
                {
                    return StringCipher.Decrypt(storedValue.Substring(4));
                }
                catch
                {
                    // Avoid failing the entire config load if the XML was copied from another machine/user.
                    return string.Empty;
                }
            }

            // Allow manually edited plain-text values in vmPing-Neo.xml; they will be protected on next save.
            return storedValue;
        }

        private static XElement GenerateThemesNode()
        {
            // In XML, themes are written as:
            // <themes>
            //   <theme name="My theme" mode="Dark">
            //     <option name="Probe.Background.Up">#2ec267</option>
            //   </theme>
            // </themes>
            return new XElement("themes", ApplicationOptions.CustomThemes.Select(GenerateThemeNode));
        }

        internal static XElement GenerateThemeNode(ColorTheme theme)
        {
            return new XElement("theme",
                new XAttribute("name", theme.Name),
                new XAttribute("mode", theme.IsDark ? "Dark" : "Light"),
                GenerateProbeColorNodes(theme.Colors));
        }

        private static object[] GenerateProbeColorNodes(ProbeColors colors)
        {
            // Local function to create nodes.
            XElement Node(string name, string value) =>
                new XElement("option", new XAttribute("name", name), value ?? string.Empty);

            return new object[]
            {
                new XComment(" Probe background "),
                Node("Probe.Background.Inactive", colors.BackgroundInactive),
                Node("Probe.Background.Up", colors.BackgroundUp),
                Node("Probe.Background.Down", colors.BackgroundDown),
                Node("Probe.Background.Indeterminate", colors.BackgroundIndeterminate),
                Node("Probe.Background.Error", colors.BackgroundError),
                Node("Probe.Background.Tool", colors.BackgroundTool),

                new XComment(" Probe text "),
                Node("Probe.Foreground.Inactive", colors.ForegroundInactive),
                Node("Probe.Foreground.Up", colors.ForegroundUp),
                Node("Probe.Foreground.Down", colors.ForegroundDown),
                Node("Probe.Foreground.Indeterminate", colors.ForegroundIndeterminate),
                Node("Probe.Foreground.Error", colors.ForegroundError),
                Node("Probe.Foreground.Tool", colors.ForegroundTool),

                new XComment(" Statistics text "),
                Node("Statistics.Foreground.Inactive", colors.StatisticsInactive),
                Node("Statistics.Foreground.Up", colors.StatisticsUp),
                Node("Statistics.Foreground.Down", colors.StatisticsDown),
                Node("Statistics.Foreground.Indeterminate", colors.StatisticsIndeterminate),
                Node("Statistics.Foreground.Error", colors.StatisticsError)
            };
        }

        public static void Load()
        {
            if (!EnsureInitialized(showErrorDialog: false) || !Exists())
            {
                return;
            }

            try
            {
                ApplicationOptions.ResetToDefaults();

                XmlDocument xd = new XmlDocument();
                xd.Load(FilePath);

                XmlNode root = GetRootNode(xd);
                if (root == null)
                {
                    throw new XmlException("Invalid configuration file.");
                }

                LoadAppOptions(root.SelectNodes("configuration/option"));
                LoadThemes(root.SelectNodes("themes/theme"));
                LoadCameras(root.SelectNodes("cameras/camera"));
                if (root.SelectSingleNode("themes") == null)
                {
                    UpgradeColors(root.SelectNodes("colors/option"));
                }
                CheckCustomTheme();
                ApplicationOptions.UpdatePingOptions();
            }

            catch (Exception ex)
            {
                Util.ShowError($"{Strings.Error_LoadConfig} {ex.Message}");
            }
        }

        private static void LoadCameras(XmlNodeList nodes)
        {
            if (nodes == null)
            {
                return;
            }

            foreach (XmlNode node in nodes)
            {
                CameraConfig camera = ReadCamera(node);
                if (camera != null)
                {
                    ApplicationOptions.Cameras.Add(camera);
                }
            }
        }

        internal static CameraConfig ReadCamera(XmlNode node)
        {
            string name = node.Attributes?["name"]?.Value?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            CameraConfig camera = new CameraConfig
            {
                Id = node.Attributes?["id"]?.Value?.Trim(),
                Name = name
            };

            if (bool.TryParse(node.Attributes?["enabled"]?.Value, out bool enabled))
            {
                camera.IsEnabled = enabled;
            }
            if (Enum.TryParse(node.Attributes?["mode"]?.Value, out CameraStreamMode mode) && Enum.IsDefined(typeof(CameraStreamMode), mode))
            {
                camera.StreamMode = mode;
            }
            if (Enum.TryParse(node.Attributes?["preset"]?.Value, out CameraPreset preset) && Enum.IsDefined(typeof(CameraPreset), preset))
            {
                camera.Preset = preset;
            }
            if (bool.TryParse(node.Attributes?["alertOnDown"]?.Value, out bool alertOnDown))
            {
                camera.AlertOnDown = alertOnDown;
            }

            Dictionary<string, string> options = ToOptions(node.SelectNodes("option"));
            ApplyString("Host", v => camera.Host = v, options);
            ApplyInt("HttpPort", 1, 65535, v => camera.HttpPort = v, options);
            ApplyInt("RtspPort", 1, 65535, v => camera.RtspPort = v, options);
            ApplyInt("Channel", 1, 64, v => camera.Channel = v, options);
            ApplyString("CustomSnapshotUrl", v => camera.CustomSnapshotUrl = v, options);
            ApplyString("CustomRtspUrl", v => camera.CustomRtspUrl = v, options);
            ApplyString("CustomRtspHdUrl", v => camera.CustomRtspHdUrl = v, options);
            ApplyString("Username", v => camera.Username = UnprotectConfigSecret(v), options);
            ApplyString("Password", v => camera.Password = UnprotectConfigSecret(v), options);
            ApplyInt("SnapshotIntervalSeconds", 1, 60, v => camera.SnapshotIntervalSeconds = v, options);
            ApplyInt("FailureThreshold", 1, 20, v => camera.FailureThreshold = v, options);

            camera.Normalize();
            return camera;
        }

        private static void LoadThemes(XmlNodeList nodes)
        {
            if (nodes == null)
            {
                return;
            }

            foreach (XmlNode node in nodes)
            {
                ColorTheme theme = ReadTheme(node);
                if (theme != null
                    && !ColorTheme.IsBuiltInName(theme.Name)
                    && ApplicationOptions.FindCustomTheme(theme.Name) == null)
                {
                    ApplicationOptions.CustomThemes.Add(theme);
                }
            }
        }

        // Reads a <theme> node. Colors that are missing or not valid keep the built-in light or dark color.
        internal static ColorTheme ReadTheme(XmlNode node)
        {
            string name = node.Attributes?["name"]?.Value?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            bool isDark = string.Equals(node.Attributes?["mode"]?.Value, "Dark", StringComparison.OrdinalIgnoreCase);
            ColorTheme theme = new ColorTheme
            {
                Name = name,
                IsDark = isDark,
                Colors = isDark ? ProbeColors.CreateDarkDefaults() : ProbeColors.CreateLightDefaults()
            };
            ApplyProbeColors(theme.Colors, ToOptions(node.SelectNodes("option")));
            return theme;
        }

        // Before saved themes, <colors> held the probe colors. If they were changed from the defaults,
        // they become a light custom theme and it's selected, so the probes look the same as before.
        private static void UpgradeColors(XmlNodeList nodes)
        {
            if (nodes == null || nodes.Count == 0)
            {
                return;
            }

            ProbeColors defaults = ProbeColors.CreateLightDefaults();
            ProbeColors colors = defaults.Clone();
            ApplyProbeColors(colors, ToOptions(nodes));
            if (colors.Matches(defaults))
            {
                return;
            }

            ColorTheme theme = new ColorTheme
            {
                Name = ColorTheme.GetUniqueName("My colors", ApplicationOptions.CustomThemes),
                Colors = colors
            };
            ApplicationOptions.CustomThemes.Add(theme);
            ApplicationOptions.Theme = ThemeMode.Light;
            ApplicationOptions.CustomThemeName = theme.Name;
        }

        // A custom theme that no longer exists falls back to the built-in colors. One that does
        // exist sets the light or dark mode, so the two always agree.
        private static void CheckCustomTheme()
        {
            ColorTheme custom = ApplicationOptions.FindCustomTheme(ApplicationOptions.CustomThemeName);
            if (custom == null)
            {
                ApplicationOptions.CustomThemeName = string.Empty;
                return;
            }

            ApplicationOptions.CustomThemeName = custom.Name;
            ApplicationOptions.Theme = custom.IsDark ? ThemeMode.Dark : ThemeMode.Light;
        }

        private static Dictionary<string, string> ToOptions(XmlNodeList nodes)
        {
            Dictionary<string, string> options = new Dictionary<string, string>();
            foreach (XmlNode node in nodes.Cast<XmlNode>().Where(n => n.Attributes?["name"] != null))
            {
                options[node.Attributes["name"].Value] = node.InnerText;
            }
            return options;
        }

        private static void ApplyProbeColors(ProbeColors colors, IDictionary<string, string> options)
        {
            ApplyColor("Probe.Background.Inactive", v => colors.BackgroundInactive = v, options);
            ApplyColor("Probe.Background.Up", v => colors.BackgroundUp = v, options);
            ApplyColor("Probe.Background.Down", v => colors.BackgroundDown = v, options);
            ApplyColor("Probe.Background.Indeterminate", v => colors.BackgroundIndeterminate = v, options);
            ApplyColor("Probe.Background.Error", v => colors.BackgroundError = v, options);
            ApplyColor("Probe.Background.Tool", v => colors.BackgroundTool = v, options);
            ApplyColor("Probe.Foreground.Inactive", v => colors.ForegroundInactive = v, options);
            ApplyColor("Probe.Foreground.Up", v => colors.ForegroundUp = v, options);
            ApplyColor("Probe.Foreground.Down", v => colors.ForegroundDown = v, options);
            ApplyColor("Probe.Foreground.Indeterminate", v => colors.ForegroundIndeterminate = v, options);
            ApplyColor("Probe.Foreground.Error", v => colors.ForegroundError = v, options);
            ApplyColor("Probe.Foreground.Tool", v => colors.ForegroundTool = v, options);
            ApplyColor("Statistics.Foreground.Inactive", v => colors.StatisticsInactive = v, options);
            ApplyColor("Statistics.Foreground.Up", v => colors.StatisticsUp = v, options);
            ApplyColor("Statistics.Foreground.Down", v => colors.StatisticsDown = v, options);
            ApplyColor("Statistics.Foreground.Indeterminate", v => colors.StatisticsIndeterminate = v, options);
            ApplyColor("Statistics.Foreground.Error", v => colors.StatisticsError = v, options);
        }

        private static void ApplyColor(string key, Action<string> setter, IDictionary<string, string> options)
        {
            if (options.TryGetValue(key, out string value) && Util.IsValidHtmlColor(value))
            {
                setter(value);
            }
        }

        private static void LoadAppOptions(XmlNodeList nodes)
        {
            if (nodes == null)
            {
                return;
            }

            Dictionary<string, string> options = nodes.Cast<XmlNode>()
                .Where(n => n.Attributes?["name"] != null)
                .ToDictionary(n => n.Attributes["name"].Value, n => n.InnerText);

            ApplyInt("PingInterval", 1000, 86400000, v => ApplicationOptions.PingInterval = v, options);
            ApplyInt("PingTimeout", 1000, 60000, v => ApplicationOptions.PingTimeout = v, options);
            ApplyInt("TTL", 1, 255, v => ApplicationOptions.TTL = v, options);
            ApplyBool("DontFragment", v => ApplicationOptions.DontFragment = v, options);
            ApplyBool("UseCustomPacketData", v => ApplicationOptions.UseCustomPacketData = v, options);
            ApplyInt("PacketSize", 0, 65500, v => ApplicationOptions.PacketSize = v, options);
            ApplyString("CustomPacketData", v => ApplicationOptions.CustomPacketData = v, options);
            ApplyInt("AlertThreshold", 1, 60, v => ApplicationOptions.AlertThreshold = v, options);
            ApplyEnum<LatencyMode>("LatencyDetectionMode", v => ApplicationOptions.LatencyDetectionMode = v, options);
            ApplyInt("HighLatencyMilliseconds", 1, 60000, v => ApplicationOptions.HighLatencyMilliseconds = v, options);
            ApplyInt("HighLatencyAlertTriggerCount", 1, 60, v => ApplicationOptions.HighLatencyAlertTriggerCount = v, options);
            ApplyEnum<StartMode>("InitialStartMode", v => ApplicationOptions.InitialStartMode = v, options);
            ApplyInt("InitialProbeCount", 1, 20, v => ApplicationOptions.InitialProbeCount = v, options);
            ApplyInt("InitialColumnCount", 1, 10, v => ApplicationOptions.InitialColumnCount = v, options);
            ApplyString("InitialFavorite", v => ApplicationOptions.InitialFavorite = v, options);
            ApplyBool("IsStartMinimizedEnabled", v => ApplicationOptions.IsStartMinimizedEnabled = v, options);
            ApplyEnum<WindowStartupOption>("WindowSizeOption", v => ApplicationOptions.WindowSizeOption = v, options);
            ApplyInt("WindowWidth", 350, 9999, v => ApplicationOptions.WindowWidth = v, options);
            ApplyInt("WindowHeight", 200, 9999, v => ApplicationOptions.WindowHeight = v, options);
            ApplyBool("IsWindowMaximized", v => ApplicationOptions.IsWindowMaximized = v, options);
            ApplyEnum<WindowStartupOption>("WindowPositionOption", v => ApplicationOptions.WindowPositionOption = v, options);
            ApplyInt("WindowLeft", -9999, 9999, v => ApplicationOptions.WindowLeft = v, options);
            ApplyInt("WindowTop", -9999, 9999, v => ApplicationOptions.WindowTop = v, options);
            ApplyEnum<PopupNotificationOption>("PopupNotifications", v => ApplicationOptions.PopupOption = v, options);
            ApplyBool("IsAutoDismissEnabled", v => ApplicationOptions.IsAutoDismissEnabled = v, options);
            ApplyInt("AutoDismissMilliseconds", 1000, 99000, v => ApplicationOptions.AutoDismissMilliseconds = v, options);
            ApplyBool("IsEmailAlertEnabled", v => ApplicationOptions.IsEmailAlertEnabled = v, options);
            ApplyString("EmailServer", v => ApplicationOptions.EmailServer = v, options);
            ApplyString("EmailPort", v => ApplicationOptions.EmailPort = v, options);
            ApplyBool("IsEmailSslEnabled", v => ApplicationOptions.IsEmailSslEnabled = v, options);
            ApplyString("EmailRecipient", v => ApplicationOptions.EmailRecipient = v, options);
            ApplyString("EmailFromAddress", v => ApplicationOptions.EmailFromAddress = v, options);

            // For compatibility with version 1.3.4 and lower.
            ApplyBool("IsAudioAlertEnabled", v => ApplicationOptions.IsAudioDownAlertEnabled = v, options);
            ApplyString("AudioFilePath", v => ApplicationOptions.AudioDownFilePath = v, options);

            ApplyBool("IsAudioUpAlertEnabled", v => ApplicationOptions.IsAudioUpAlertEnabled = v, options);
            ApplyBool("IsAudioDownAlertEnabled", v => ApplicationOptions.IsAudioDownAlertEnabled = v, options);
            ApplyString("AudioUpFilePath", v => ApplicationOptions.AudioUpFilePath = v, options);
            ApplyString("AudioDownFilePath", v => ApplicationOptions.AudioDownFilePath = v, options);
            ApplyBool("IsAudioDownRepeatEnabled", v => ApplicationOptions.IsAudioDownRepeatEnabled = v, options);
            ApplyInt("AudioDownRepeatIntervalSeconds", 1, 3600, v => ApplicationOptions.AudioDownRepeatIntervalSeconds = v, options);
            // For compatibility with version 1.4.0 and lower, which had a separate path for each log.
            // The ping output folder is used if set, else the status log file's folder.
            ApplyString("LogStatusChangesPath", v => ApplicationOptions.LogFolder = GetFolderOrNull(v) ?? ApplicationOptions.LogFolder, options);
            ApplyString("LogPath", v => ApplicationOptions.LogFolder = string.IsNullOrEmpty(v) ? ApplicationOptions.LogFolder : v, options);

            ApplyString("LogFolder", v => ApplicationOptions.LogFolder = v, options);
            ApplyBool("IsLogOutputEnabled", v => ApplicationOptions.IsLogOutputEnabled = v, options);
            ApplyBool("IsLogStatusChangesEnabled", v => ApplicationOptions.IsLogStatusChangesEnabled = v, options);
            ApplyBool("IsAlwaysOnTopEnabled", v => ApplicationOptions.IsAlwaysOnTopEnabled = v, options);
            ApplyBool("IsMinimizeToTrayEnabled", v => ApplicationOptions.IsMinimizeToTrayEnabled = v, options);
            ApplyBool("IsExitToTrayEnabled", v => ApplicationOptions.IsExitToTrayEnabled = v, options);
            ApplyBool("IsAlwaysShowTrayIconEnabled", v => ApplicationOptions.IsAlwaysShowTrayIconEnabled = v, options);
            ApplyEnum<ThemeMode>("Theme", v => ApplicationOptions.Theme = v, options);
            ApplyString("CustomTheme", v => ApplicationOptions.CustomThemeName = v.Trim(), options);
            ApplyBool("IsProbeSpacingEnabled", v => ApplicationOptions.IsProbeSpacingEnabled = v, options);
            ApplyBool("IsModernCardStyleEnabled", v => ApplicationOptions.IsModernCardStyleEnabled = v, options);
            ApplyBool("IsChartVisible", v => ApplicationOptions.IsChartVisible = v, options);
            ApplyBool("IsPingLogVisible", v => ApplicationOptions.IsPingLogVisible = v, options);
            ApplyBool("IsHostIpVisible", v => ApplicationOptions.IsHostIpVisible = v, options);
            ApplyBool("IsCompactModeEnabled", v => ApplicationOptions.IsCompactModeEnabled = v, options);
            ApplyBool("IsDownPulseAnimationEnabled", v => ApplicationOptions.IsDownPulseAnimationEnabled = v, options);
            ApplyBool("IsStatusBarVisible", v => ApplicationOptions.IsStatusBarVisible = v, options);
            ApplyInt("UiZoomPercent", 75, 180, v => ApplicationOptions.UiZoomPercent = v, options);
            ApplyBool("IsIndividualStartStopVisible", v => ApplicationOptions.IsIndividualStartStopVisible = v, options);
            ApplyEnum<CategoryHeaderStyle>("CategoryHeaderStyle", v => ApplicationOptions.CategoryHeaderStyle = v, options);
            ApplyBool("IsOneCategoryPerPageEnabled", v => ApplicationOptions.IsOneCategoryPerPageEnabled = v, options);
            ApplyInt("PageRows", 0, 10, v => ApplicationOptions.PageRows = v, options);
            ApplyBool("IsPageRotationEnabled", v => ApplicationOptions.IsPageRotationEnabled = v, options);
            ApplyInt("PageRotationIntervalSeconds", 3, 3600, v => ApplicationOptions.PageRotationIntervalSeconds = v, options);
            ApplyBool("IsJumpToDownPageEnabled", v => ApplicationOptions.IsJumpToDownPageEnabled = v, options);
            ApplyInt("CameraGridColumns", 1, 4, v => ApplicationOptions.CameraGridColumns = v, options);
            ApplyInt("CameraGridRows", 1, 4, v => ApplicationOptions.CameraGridRows = v, options);
            ApplyBool("IsCameraPagesInRotationEnabled", v => ApplicationOptions.IsCameraPagesInRotationEnabled = v, options);
            ApplyInt("CameraPageRotationIntervalSeconds", 0, 3600, v => ApplicationOptions.CameraPageRotationIntervalSeconds = v, options);

            // Loaded last, since a value that can't be decrypted stops the load with an error.
            if (options.TryGetValue("EmailUser", out string emailUser) && emailUser.Length > 0)
            {
                ApplicationOptions.EmailUser = StringCipher.Decrypt(emailUser);
            }
            if (options.TryGetValue("EmailPassword", out string emailPassword) && emailPassword.Length > 0)
            {
                ApplicationOptions.EmailPassword = StringCipher.Decrypt(emailPassword);
            }
        }

        // The folder of a file path, or null if there isn't one.
        private static string GetFolderOrNull(string path)
        {
            try
            {
                string folder = Path.GetDirectoryName(path);
                return string.IsNullOrEmpty(folder) ? null : folder;
            }
            catch
            {
                return null;
            }
        }

        private static void ApplyString(string key, Action<string> setter, IDictionary<string, string> options)
        {
            if (options.TryGetValue(key, out string value))
            {
                setter(value);
            }
        }

        private static void ApplyBool(string key, Action<bool> setter, IDictionary<string, string> options)
        {
            if (options.TryGetValue(key, out string value) && bool.TryParse(value, out bool result))
            {
                setter(result);
            }
        }

        private static void ApplyInt(string key, int min, int max, Action<int> setter, IDictionary<string, string> options)
        {
            if (options.TryGetValue(key, out string value) && int.TryParse(value, out int result) && result >= min && result <= max)
            {
                setter(result);
            }
        }

        private static void ApplyEnum<T>(string key, Action<T> setter, IDictionary<string, string> options) where T : struct
        {
            if (options.TryGetValue(key, out string value) && Enum.TryParse(value, out T result) && Enum.IsDefined(typeof(T), result))
            {
                setter(result);
            }
        }
    }
}
