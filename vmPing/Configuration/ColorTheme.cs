using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace vmPing.Configuration
{
    // A named set of probe colors for light or dark mode.
    // The built-in themes are created here and never saved. Custom themes are saved in the config file.
    public class ColorTheme : INotifyPropertyChanged
    {
        public const string SystemName = "Use Windows setting";
        public const string LightName = "Clean Light";
        public const string DarkName = "Modern Dark";
        public const string NocSlateName = "NOC Slate";
        public const string NordName = "Nord";
        public const string EmeraldName = "Emerald Dark";
        public const string HighContrastName = "High Contrast";

        private string _name;

        public event PropertyChangedEventHandler PropertyChanged;

        public string Name
        {
            get => _name;
            set
            {
                if (_name != value)
                {
                    _name = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
                }
            }
        }

        public bool IsDark { get; set; }

        // Null for Use Windows setting, which shows the built-in Light or Dark colors.
        public ProbeColors Colors { get; set; }

        public bool IsBuiltIn { get; private set; }

        // Use Windows setting: the only theme that follows the Windows app mode.
        public bool IsSystem { get; private set; }

        public ThemeMode BuiltInMode { get; private set; } = ThemeMode.System;

        // Shown beside the name in the theme list.
        public string Description => IsBuiltIn ? "Built-in" : (IsDark ? "Dark" : "Light");

        public ColorTheme Clone()
        {
            return new ColorTheme
            {
                Name = Name,
                IsDark = IsDark,
                Colors = Colors?.Clone(),
                IsBuiltIn = IsBuiltIn,
                IsSystem = IsSystem,
                BuiltInMode = BuiltInMode
            };
        }

        public static ColorTheme CreateSystem()
        {
            return new ColorTheme { Name = SystemName, IsBuiltIn = true, IsSystem = true, BuiltInMode = ThemeMode.System };
        }

        public static ColorTheme CreateLight()
        {
            return new ColorTheme { Name = LightName, Colors = ProbeColors.CreateLightDefaults(), IsBuiltIn = true, BuiltInMode = ThemeMode.Light };
        }

        public static ColorTheme CreateDark()
        {
            return new ColorTheme { Name = DarkName, IsDark = true, Colors = ProbeColors.CreateDarkDefaults(), IsBuiltIn = true, BuiltInMode = ThemeMode.Dark };
        }

        public static ColorTheme CreateNocSlate()
        {
            return new ColorTheme { Name = NocSlateName, IsDark = true, Colors = ProbeColors.CreateDarkDefaults(), IsBuiltIn = true, BuiltInMode = ThemeMode.NocSlate };
        }

        public static ColorTheme CreateNord()
        {
            return new ColorTheme { Name = NordName, IsDark = true, Colors = ProbeColors.CreateDarkDefaults(), IsBuiltIn = true, BuiltInMode = ThemeMode.Nord };
        }

        public static ColorTheme CreateEmerald()
        {
            return new ColorTheme { Name = EmeraldName, IsDark = true, Colors = ProbeColors.CreateDarkDefaults(), IsBuiltIn = true, BuiltInMode = ThemeMode.Emerald };
        }

        public static ColorTheme CreateHighContrast()
        {
            return new ColorTheme { Name = HighContrastName, IsDark = true, Colors = ProbeColors.CreateDarkDefaults(), IsBuiltIn = true, BuiltInMode = ThemeMode.HighContrast };
        }

        public static List<ColorTheme> CreateBuiltInThemes()
        {
            return new List<ColorTheme>
            {
                CreateSystem(),
                CreateLight(),
                CreateDark(),
                CreateNocSlate(),
                CreateNord(),
                CreateEmerald(),
                CreateHighContrast()
            };
        }

        public static bool IsBuiltInName(string name)
        {
            name = name?.Trim();
            return string.Equals(name, SystemName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, LightName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Light", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, DarkName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Dark", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, NocSlateName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, NordName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, EmeraldName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, HighContrastName, StringComparison.OrdinalIgnoreCase);
        }

        // A name based on baseName that no theme uses yet: "Dark copy", then "Dark copy 2", and so on.
        public static string GetUniqueName(string baseName, IEnumerable<ColorTheme> themes)
        {
            string name = baseName;
            for (int i = 2; IsBuiltInName(name) || themes.Any(t => string.Equals(t.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase)); ++i)
            {
                name = $"{baseName} {i}";
            }
            return name;
        }
    }
}
