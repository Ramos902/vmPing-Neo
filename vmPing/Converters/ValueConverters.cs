using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using vmPing.Configuration;
using vmPing.Probes;
using vmPing.Properties;
using vmPing.Services;

namespace vmPing.Converters
{
    public class BoolToValueConverter<T> : IValueConverter
    {
        public T FalseValue { get; set; }
        public T TrueValue { get; set; }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is bool v && v
                ? TrueValue
                : FalseValue;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value != null && value.Equals(TrueValue);
        }
    }

    public class BoolToStringConverter : BoolToValueConverter<string> { }

    public class BooleanToHiddenVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return (value is bool v && v)
                ? Visibility.Visible
                : Visibility.Hidden;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    public class InverseBooleanConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return !(value is bool v && v);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    public class InverseHiddenToBoolConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            // Returns true if visibility is hidden or collapsed.
            if (value is Visibility v)
            {
                return v == Visibility.Hidden || v == Visibility.Collapsed;
            }
            return false;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    internal static class ProbeBrushHelper
    {
        private static readonly BrushConverter s_brushConverter = new BrushConverter();

        public static Brush FromColorString(string color)
        {
            try
            {
                Brush brush = s_brushConverter.ConvertFromString(color) as Brush;
                return brush ?? Brushes.Transparent;
            }
            catch
            {
                return Brushes.Transparent;
            }
        }
    }

    public class ProbeStatusToBackgroundBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (!(value is ProbeStatus))
            {
                return Brushes.Transparent;
            }

            ProbeColors colors = ThemeManager.ProbeColors;
            switch ((ProbeStatus)value)
            {
                case ProbeStatus.Up:
                    return ProbeBrushHelper.FromColorString(colors.BackgroundUp);
                case ProbeStatus.Down:
                    return ProbeBrushHelper.FromColorString(colors.BackgroundDown);
                case ProbeStatus.Error:
                    return ProbeBrushHelper.FromColorString(colors.BackgroundError);
                case ProbeStatus.LatencyHigh:
                case ProbeStatus.Indeterminate:
                    return ProbeBrushHelper.FromColorString(colors.BackgroundIndeterminate);
                case ProbeStatus.Tool:
                    return ProbeBrushHelper.FromColorString(colors.BackgroundTool);
                default:
                    return ProbeBrushHelper.FromColorString(colors.BackgroundInactive);
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    public class ProbeStatusToForegroundBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (!(value is ProbeStatus))
            {
                return Brushes.Transparent;
            }

            ProbeColors colors = ThemeManager.ProbeColors;
            switch ((ProbeStatus)value)
            {
                case ProbeStatus.Up:
                    return ProbeBrushHelper.FromColorString(colors.ForegroundUp);
                case ProbeStatus.Down:
                    return ProbeBrushHelper.FromColorString(colors.ForegroundDown);
                case ProbeStatus.Error:
                    return ProbeBrushHelper.FromColorString(colors.ForegroundError);
                case ProbeStatus.LatencyHigh:
                case ProbeStatus.Indeterminate:
                    return ProbeBrushHelper.FromColorString(colors.ForegroundIndeterminate);
                case ProbeStatus.Tool:
                    return ProbeBrushHelper.FromColorString(colors.ForegroundTool);
                default:
                    return ProbeBrushHelper.FromColorString(colors.ForegroundInactive);
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    public class ProbeStatusToStatisticsBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (!(value is ProbeStatus))
            {
                return Brushes.Transparent;
            }

            ProbeColors colors = ThemeManager.ProbeColors;
            switch ((ProbeStatus)value)
            {
                case ProbeStatus.Up:
                    return ProbeBrushHelper.FromColorString(colors.StatisticsUp);
                case ProbeStatus.Down:
                    return ProbeBrushHelper.FromColorString(colors.StatisticsDown);
                case ProbeStatus.Error:
                    return ProbeBrushHelper.FromColorString(colors.StatisticsError);
                case ProbeStatus.LatencyHigh:
                case ProbeStatus.Indeterminate:
                    return ProbeBrushHelper.FromColorString(colors.StatisticsIndeterminate);
                case ProbeStatus.Tool:
                    // Traceroute and DNS have no status bar color of their own, so they use their text color.
                    return ProbeBrushHelper.FromColorString(colors.ForegroundTool);
                default:
                    return ProbeBrushHelper.FromColorString(colors.StatisticsInactive);
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    public class StringToBrushConverter : IValueConverter
    {
        private static readonly BrushConverter s_brushConverter = new BrushConverter();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string str = value as string;
            if (string.IsNullOrWhiteSpace(str))
            {
                return Binding.DoNothing;
            }

            try
            {
                Brush brush = s_brushConverter.ConvertFromString(str) as Brush;
                return brush ?? Binding.DoNothing;
            }
            catch
            {
                return Binding.DoNothing;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    public class HostnameFontsizeConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (!(value is double))
            {
                return 12.5;
            }

            double width = (double)value;

            if (width > 250) return 18;
            if (width > 225) return 17;
            if (width > 200) return 16;
            if (width > 175) return 15;
            if (width > 150) return 14;
            if (width > 125) return 13;
            return 12.5;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    /// <summary>
    /// Computes a responsive hostname/alias font size from card width, card height,
    /// and displayed text length so long names stay readable without unnecessary ellipsis.
    /// </summary>
    public class ResponsiveHostnameFontSizeConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values == null || values.Length < 4
                || !(values[0] is double cardWidth) || double.IsNaN(cardWidth) || cardWidth <= 0
                || !(values[1] is double cardHeight) || double.IsNaN(cardHeight) || cardHeight <= 0)
            {
                return 13.0;
            }

            double zoomScale = 1.0;
            if (values.Length >= 5 && values[4] is double z && !double.IsNaN(z) && z > 0)
            {
                zoomScale = Math.Clamp(z, 0.75, 1.8);
            }

            bool isStartStopVisible = true;
            if (values.Length >= 6 && values[5] is bool showBtn)
            {
                isStartStopVisible = showBtn;
            }

            string displayAlias = values[2] as string;
            string hostLine = values[3] as string;
            string text = !string.IsNullOrWhiteSpace(displayAlias)
                ? displayAlias.Trim()
                : (hostLine ?? string.Empty).Trim();

            // Base ceiling based on both height and width of the card, scaled by user Display Zoom.
            double baseMaxSize;
            if (cardHeight >= 150 && cardWidth >= 240) baseMaxSize = 16.0;
            else if (cardHeight >= 105 && cardWidth >= 190) baseMaxSize = 14.0;
            else if (cardHeight >= 80 && cardWidth >= 145) baseMaxSize = 12.5;
            else baseMaxSize = 11.5;

            double heightCeiling = Math.Max(11.0, cardHeight * 0.32);
            double maxSize = Math.Min(heightCeiling, baseMaxSize * zoomScale);

            if (text.Length == 0)
            {
                return Math.Round(maxSize * 2.0) / 2.0;
            }

            // Reserve space for status glyph, probe type tag, optional button, and padding.
            double chromeWidth = isStartStopVisible
                ? (cardWidth > 300 ? 110.0 : 62.0)
                : 32.0;
            double availableTextWidth = Math.Max(40.0, cardWidth - chromeWidth);

            // Estimate average glyph width (~0.60em for SemiBold Segoe UI).
            double fitSize = availableTextWidth / (text.Length * 0.60);

            // When zooming up, let text grow noticeably while staying within vertical bounds
            // (long aliases smoothly trim with ellipsis only if wider than the card).
            double zoomedFitAllowance = zoomScale > 1.0
                ? fitSize * (1.0 + (zoomScale - 1.0) * 0.55)
                : fitSize;

            double minSize = Math.Clamp(9.5 * zoomScale, 8.0, Math.Min(15.0, heightCeiling));
            double clamped = Math.Max(minSize, Math.Min(maxSize, zoomedFitAllowance));
            return Math.Round(clamped * 2.0) / 2.0;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        {
            return null;
        }
    }

    public class ScaleDoubleConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (!(value is double size) || double.IsNaN(size) || size <= 0)
            {
                return 11.0;
            }

            double factor = 0.75;
            if (parameter is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && parsed > 0)
            {
                factor = parsed;
            }

            double scaled = Math.Max(8.5, size * factor);
            return Math.Round(scaled * 2.0) / 2.0;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    public class ButtonTextVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return (value is double v && v > 300)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    public class ProbeStatusToGlyphConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (!(value is ProbeStatus))
            {
                return string.Empty;
            }

            switch ((ProbeStatus)value)
            {
                case ProbeStatus.Up:
                    return "t";
                case ProbeStatus.Down:
                    return "u";
                case ProbeStatus.LatencyHigh:
                case ProbeStatus.Indeterminate:
                    return "i";
                default:
                    return string.Empty;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }


    public class ProbeCountToGlobalStartStopText : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            long count = (value is long v) ? v : 0;
            return count > 0
                ? Strings.Toolbar_StopAll
                : Strings.Toolbar_StartAll;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    public class ProbeTypeToFontSizeConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (!(value is ProbeType))
            {
                return ApplicationOptions.ProbeFontSize;
            }

            switch ((ProbeType)value)
            {
                case ProbeType.Ping:
                    return ApplicationOptions.ProbeFontSize;
                default:
                    return ApplicationOptions.ToolFontSize;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    public class StringLengthToBoolConverter : IValueConverter
    {
        // Return true if string is not empty.
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return !string.IsNullOrEmpty(value as string);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    internal static class ThemeResourceHelper
    {
        public static Brush FindBrush(string key, Brush fallback)
        {
            return Application.Current?.TryFindResource(key) as Brush ?? fallback;
        }
    }

    public class ProbeStatusToAccentBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (!(value is ProbeStatus status))
            {
                return ThemeResourceHelper.FindBrush("Theme.Status.Accent.Inactive", Brushes.Gray);
            }

            switch (status)
            {
                case ProbeStatus.Up:
                    return ThemeResourceHelper.FindBrush("Theme.Status.Accent.Up", Brushes.MediumSeaGreen);
                case ProbeStatus.Down:
                    return ThemeResourceHelper.FindBrush("Theme.Status.Accent.Down", Brushes.IndianRed);
                case ProbeStatus.LatencyHigh:
                case ProbeStatus.Indeterminate:
                    return ThemeResourceHelper.FindBrush("Theme.Status.Accent.Indeterminate", Brushes.Goldenrod);
                case ProbeStatus.Error:
                    return ThemeResourceHelper.FindBrush("Theme.Status.Accent.Error", Brushes.MediumOrchid);
                case ProbeStatus.Tool:
                    return ThemeResourceHelper.FindBrush("Theme.Status.Accent.Tool", Brushes.DodgerBlue);
                default:
                    return ThemeResourceHelper.FindBrush("Theme.Status.Accent.Inactive", Brushes.Gray);
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    public class ProbeStatusToBadgeBackgroundConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (!(value is ProbeStatus status))
            {
                return ThemeResourceHelper.FindBrush("Theme.Status.Badge.Inactive.Background", Brushes.Transparent);
            }

            switch (status)
            {
                case ProbeStatus.Up:
                    return ThemeResourceHelper.FindBrush("Theme.Status.Badge.Up.Background", Brushes.Transparent);
                case ProbeStatus.Down:
                    return ThemeResourceHelper.FindBrush("Theme.Status.Badge.Down.Background", Brushes.Transparent);
                case ProbeStatus.LatencyHigh:
                case ProbeStatus.Indeterminate:
                    return ThemeResourceHelper.FindBrush("Theme.Status.Badge.Indeterminate.Background", Brushes.Transparent);
                case ProbeStatus.Error:
                    return ThemeResourceHelper.FindBrush("Theme.Status.Badge.Error.Background", Brushes.Transparent);
                case ProbeStatus.Tool:
                    return ThemeResourceHelper.FindBrush("Theme.Status.Badge.Tool.Background", Brushes.Transparent);
                default:
                    return ThemeResourceHelper.FindBrush("Theme.Status.Badge.Inactive.Background", Brushes.Transparent);
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    public class ProbeStatusToLabelConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (!(value is ProbeStatus status))
            {
                return "IDLE";
            }

            switch (status)
            {
                case ProbeStatus.Up:
                    return "ONLINE";
                case ProbeStatus.Down:
                    return "OFFLINE";
                case ProbeStatus.LatencyHigh:
                    return "HIGH MS";
                case ProbeStatus.Indeterminate:
                    return "CHECKING";
                case ProbeStatus.Error:
                    return "ERROR";
                case ProbeStatus.Tool:
                    return "TOOL";
                default:
                    return "IDLE";
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    public class ProbeStatusToCardBackgroundConverter : IValueConverter
    {
        private static readonly ProbeStatusToBackgroundBrushConverter s_classic = new ProbeStatusToBackgroundBrushConverter();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (ApplicationOptions.IsModernCardStyleEnabled)
            {
                return ThemeResourceHelper.FindBrush("Theme.Card.Background", Brushes.Transparent);
            }

            return s_classic.Convert(value, targetType, parameter, culture);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    public class ProbeStatusToCardForegroundConverter : IValueConverter
    {
        private static readonly ProbeStatusToForegroundBrushConverter s_classic = new ProbeStatusToForegroundBrushConverter();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (ApplicationOptions.IsModernCardStyleEnabled)
            {
                return ThemeResourceHelper.FindBrush("Theme.Text", Brushes.Black);
            }

            return s_classic.Convert(value, targetType, parameter, culture);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    public class ProbeStatusToCardStatsBrushConverter : IValueConverter
    {
        private static readonly ProbeStatusToStatisticsBrushConverter s_classic = new ProbeStatusToStatisticsBrushConverter();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (ApplicationOptions.IsModernCardStyleEnabled)
            {
                return ThemeResourceHelper.FindBrush("Theme.Text.Secondary", Brushes.Gray);
            }

            return s_classic.Convert(value, targetType, parameter, culture);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }
}
