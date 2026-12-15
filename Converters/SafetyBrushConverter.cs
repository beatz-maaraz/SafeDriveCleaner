using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using SafeDriveCleaner.Models;

namespace SafeDriveCleaner.Converters;

public sealed class SafetyToForegroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not SafetyLevel safety) return new SolidColorBrush(Color.FromRgb(148, 163, 184));
        return safety switch
        {
            SafetyLevel.ZeroRisk => new SolidColorBrush(Color.FromRgb(52, 211, 153)),
            SafetyLevel.Rebuilds => new SolidColorBrush(Color.FromRgb(251, 191, 36)),
            SafetyLevel.Optional => new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            SafetyLevel.Orphaned => new SolidColorBrush(Color.FromRgb(251, 146, 60)),
            SafetyLevel.Duplicate => new SolidColorBrush(Color.FromRgb(192, 132, 252)),
            SafetyLevel.Sensitive => new SolidColorBrush(Color.FromRgb(251, 113, 133)),
            _ => new SolidColorBrush(Color.FromRgb(148, 163, 184))
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class SafetyToBackgroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not SafetyLevel safety) return new SolidColorBrush(Color.FromArgb(40, 148, 163, 184));
        return safety switch
        {
            SafetyLevel.ZeroRisk => new SolidColorBrush(Color.FromArgb(38, 16, 185, 129)),
            SafetyLevel.Rebuilds => new SolidColorBrush(Color.FromArgb(38, 245, 158, 11)),
            SafetyLevel.Optional => new SolidColorBrush(Color.FromArgb(38, 56, 189, 248)),
            SafetyLevel.Orphaned => new SolidColorBrush(Color.FromArgb(42, 249, 115, 22)),
            SafetyLevel.Duplicate => new SolidColorBrush(Color.FromArgb(42, 168, 85, 247)),
            SafetyLevel.Sensitive => new SolidColorBrush(Color.FromArgb(42, 244, 63, 94)),
            _ => new SolidColorBrush(Color.FromArgb(40, 148, 163, 184))
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class TreeTagToForegroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var tag = value?.ToString() ?? string.Empty;
        return tag switch
        {
            "Build Bloat" or "Build / Dependencies" => new SolidColorBrush(Color.FromRgb(192, 132, 252)),
            "Safe Cache" or "Scratch / Cache" => new SolidColorBrush(Color.FromRgb(52, 211, 153)),
            "AI / Models" => new SolidColorBrush(Color.FromRgb(244, 114, 182)),
            "IDE / SDK" => new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            "Virtual Phone Link" or "Junction / Virtual" or "Virtual / Link" => new SolidColorBrush(Color.FromRgb(45, 212, 191)),
            "Protected OS" or "Windows OS" or "Windows System" or "System File" => new SolidColorBrush(Color.FromRgb(251, 191, 36)),
            "Installed Apps" => new SolidColorBrush(Color.FromRgb(96, 205, 255)),
            "Downloads" or "Media & Docs" => new SolidColorBrush(Color.FromRgb(129, 140, 248)),
            "Large File" => new SolidColorBrush(Color.FromRgb(251, 113, 133)),
            _ => new SolidColorBrush(Color.FromRgb(176, 176, 176))
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class TreeTagToBackgroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var tag = value?.ToString() ?? string.Empty;
        return tag switch
        {
            "Build Bloat" or "Build / Dependencies" => new SolidColorBrush(Color.FromArgb(38, 168, 85, 247)),
            "Safe Cache" or "Scratch / Cache" => new SolidColorBrush(Color.FromArgb(38, 16, 185, 129)),
            "AI / Models" => new SolidColorBrush(Color.FromArgb(38, 236, 72, 153)),
            "IDE / SDK" => new SolidColorBrush(Color.FromArgb(38, 14, 165, 233)),
            "Virtual Phone Link" or "Junction / Virtual" or "Virtual / Link" => new SolidColorBrush(Color.FromArgb(38, 20, 184, 166)),
            "Protected OS" or "Windows OS" or "Windows System" or "System File" => new SolidColorBrush(Color.FromArgb(38, 245, 158, 11)),
            "Installed Apps" => new SolidColorBrush(Color.FromArgb(38, 56, 189, 248)),
            "Downloads" or "Media & Docs" => new SolidColorBrush(Color.FromArgb(38, 99, 102, 241)),
            "Large File" => new SolidColorBrush(Color.FromArgb(38, 244, 63, 94)),
            _ => new SolidColorBrush(Color.FromArgb(32, 148, 163, 184))
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class HistoryKindToForegroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var kind = value?.ToString() ?? string.Empty;
        return kind switch
        {
            "Cleaned" => new SolidColorBrush(Color.FromRgb(52, 211, 153)),
            "Scan" => new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            "Memory" => new SolidColorBrush(Color.FromRgb(192, 132, 252)),
            "Update" => new SolidColorBrush(Color.FromRgb(251, 191, 36)),
            "Error" => new SolidColorBrush(Color.FromRgb(248, 113, 113)),
            _ => new SolidColorBrush(Color.FromRgb(148, 163, 184))
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class HistoryKindToBackgroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var kind = value?.ToString() ?? string.Empty;
        return kind switch
        {
            "Cleaned" => new SolidColorBrush(Color.FromArgb(38, 16, 185, 129)),
            "Scan" => new SolidColorBrush(Color.FromArgb(38, 56, 189, 248)),
            "Memory" => new SolidColorBrush(Color.FromArgb(38, 168, 85, 247)),
            "Update" => new SolidColorBrush(Color.FromArgb(38, 245, 158, 11)),
            "Error" => new SolidColorBrush(Color.FromArgb(42, 239, 68, 68)),
            _ => new SolidColorBrush(Color.FromArgb(32, 148, 163, 184))
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
