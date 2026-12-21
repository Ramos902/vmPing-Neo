using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using vmPing.Configuration;
using vmPing.Interop;
using ThemeMode = vmPing.Configuration.ThemeMode;

namespace vmPing.Services
{
    // Switches the app between the built-in color themes.
    public static class ThemeManager
    {
        private const string LightColorsUri = "pack://application:,,,/Themes/Colors.Light.xaml";
        private const string DarkColorsUri = "pack://application:,,,/Themes/Colors.Dark.xaml";
        private const string NocSlateColorsUri = "pack://application:,,,/Themes/Colors.NocSlate.xaml";
        private const string NordColorsUri = "pack://application:,,,/Themes/Colors.Nord.xaml";
        private const string EmeraldColorsUri = "pack://application:,,,/Themes/Colors.Emerald.xaml";
        private const string HighContrastColorsUri = "pack://application:,,,/Themes/Colors.HighContrast.xaml";
        private const string IconsUri = "pack://application:,,,/Themes/Icons.xaml";
        private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        private static readonly ProbeColors s_lightProbeColors = ProbeColors.CreateLightDefaults();
        private static readonly ProbeColors s_darkProbeColors = ProbeColors.CreateDarkDefaults();

        private static ResourceDictionary s_colors;
        private static ResourceDictionary s_icons;
        private static string s_currentColorsUri;

        public static ThemeMode Mode { get; private set; } = ThemeMode.System;
        public static bool IsDark { get; private set; }

        // The probe colors for the current theme: the custom theme's, or the built-in light or dark colors.
        public static ProbeColors ProbeColors
        {
            get
            {
                ColorTheme custom = ApplicationOptions.FindCustomTheme(ApplicationOptions.CustomThemeName);
                if (custom != null && custom.IsDark == IsDark)
                {
                    return custom.Colors;
                }

                return IsDark ? s_darkProbeColors : s_lightProbeColors;
            }
        }

        // Raised after the colors change, for anything the color resources can't update (such as the title bar).
        public static event EventHandler ThemeChanged;

        public static void Initialize(ThemeMode mode)
        {
            // Find the color set (the light one) and the icons merged in App.xaml. Both get replaced when the theme changes.
            foreach (ResourceDictionary dictionary in Application.Current.Resources.MergedDictionaries)
            {
                if (dictionary.Source == null)
                {
                    continue;
                }

                if (dictionary.Source.OriginalString.Contains("Themes/Colors."))
                {
                    s_colors = dictionary;
                }
                else if (dictionary.Source.OriginalString.Contains("Themes/Icons.xaml"))
                {
                    s_icons = dictionary;
                }
            }

            SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;
            Application.Current.Exit += (sender, e) => SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;

            SetMode(mode);
        }

        // Keeps a window's title bar in step with the theme. Call from the window's constructor.
        public static void RegisterWindow(Window window)
        {
            EventHandler themeChanged = (sender, e) => UpdateTitleBar(window);
            ThemeChanged += themeChanged;
            window.Closed += (sender, e) => ThemeChanged -= themeChanged;

            // The title bar is set once the window has a handle, before it's shown.
            window.SourceInitialized += (sender, e) => UpdateTitleBar(window);
        }

        private static void UpdateTitleBar(Window window)
        {
            SolidColorBrush caption = (SolidColorBrush)Application.Current.FindResource("Theme.TitleBar.Background");
            NativeMethods.SetTitleBarTheme(window, IsDark, caption.Color);
        }

        public static void SetMode(ThemeMode mode)
        {
            Mode = mode;
            bool isDark;
            string uri = ResolveThemeUri(mode, out isDark);
            ApplyColors(uri, isDark);
        }

        public static string GetThemeDisplayName(ThemeMode mode)
        {
            switch (mode)
            {
                case ThemeMode.Light:
                    return ColorTheme.LightName;
                case ThemeMode.Dark:
                    return ColorTheme.DarkName;
                case ThemeMode.NocSlate:
                    return ColorTheme.NocSlateName;
                case ThemeMode.Nord:
                    return ColorTheme.NordName;
                case ThemeMode.Emerald:
                    return ColorTheme.EmeraldName;
                case ThemeMode.HighContrast:
                    return ColorTheme.HighContrastName;
                default:
                    return ColorTheme.SystemName;
            }
        }

        private static string ResolveThemeUri(ThemeMode mode, out bool isDark)
        {
            switch (mode)
            {
                case ThemeMode.Light:
                    isDark = false;
                    return LightColorsUri;
                case ThemeMode.Dark:
                    isDark = true;
                    return DarkColorsUri;
                case ThemeMode.NocSlate:
                    isDark = true;
                    return NocSlateColorsUri;
                case ThemeMode.Nord:
                    isDark = true;
                    return NordColorsUri;
                case ThemeMode.Emerald:
                    isDark = true;
                    return EmeraldColorsUri;
                case ThemeMode.HighContrast:
                    isDark = true;
                    return HighContrastColorsUri;
                default:
                    isDark = IsWindowsInDarkMode();
                    return isDark ? DarkColorsUri : LightColorsUri;
            }
        }

        private static void ApplyColors(string colorsUri, bool isDark)
        {
            if (s_colors != null && string.Equals(s_currentColorsUri, colorsUri, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            s_colors = ReplaceDictionary(s_colors, colorsUri);
            s_currentColorsUri = colorsUri;

            // Icons look up their colors once, when they're created, so load a fresh copy that uses the new colors.
            s_icons = ReplaceDictionary(s_icons, IconsUri);

            IsDark = isDark;
            ThemeChanged?.Invoke(null, EventArgs.Empty);
        }

        // Loads the dictionary at uri and puts it where the old one was (or first, if there wasn't one).
        private static ResourceDictionary ReplaceDictionary(ResourceDictionary old, string uri)
        {
            ResourceDictionary replacement = new ResourceDictionary
            {
                Source = new Uri(uri, UriKind.Absolute)
            };

            Collection<ResourceDictionary> merged = Application.Current.Resources.MergedDictionaries;
            int index = old != null ? merged.IndexOf(old) : -1;
            if (index >= 0)
            {
                merged[index] = replacement;
            }
            else
            {
                merged.Insert(0, replacement);
            }

            return replacement;
        }

        // A theme's probe colors. Use Windows setting has none of its own: it uses the built-in set
        // for the mode Windows is in.
        public static ProbeColors GetProbeColors(ColorTheme theme)
        {
            if (theme.Colors != null)
            {
                return theme.Colors;
            }

            return IsWindowsInDarkMode() ? s_darkProbeColors : s_lightProbeColors;
        }

        public static bool IsDarkTheme(ColorTheme theme)
        {
            return theme.IsSystem ? IsWindowsInDarkMode() : theme.IsDark;
        }

        public static bool IsWindowsInDarkMode()
        {
            // AppsUseLightTheme is 0 when Windows apps are set to dark. It doesn't exist before Windows 10.
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(PersonalizeKey))
                {
                    return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            // Windows raises this (General category) when the app mode changes between light and dark.
            if (e.Category != UserPreferenceCategory.General || Mode != ThemeMode.System)
            {
                return;
            }

            Application.Current?.Dispatcher.BeginInvoke(new Action(() => SetMode(ThemeMode.System)));
        }
    }
}
