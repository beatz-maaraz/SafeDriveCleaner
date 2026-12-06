using System.Windows;

namespace SafeDriveCleaner.Helpers;

public static class NavIcon
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.RegisterAttached(
        "Glyph",
        typeof(string),
        typeof(NavIcon),
        new PropertyMetadata(string.Empty));

    public static string GetGlyph(DependencyObject obj) => (string)obj.GetValue(GlyphProperty);
    public static void SetGlyph(DependencyObject obj, string value) => obj.SetValue(GlyphProperty, value);

    public static readonly DependencyProperty SpinOnActiveProperty = DependencyProperty.RegisterAttached(
        "SpinOnActive",
        typeof(bool),
        typeof(NavIcon),
        new PropertyMetadata(false));

    public static bool GetSpinOnActive(DependencyObject obj) => (bool)obj.GetValue(SpinOnActiveProperty);
    public static void SetSpinOnActive(DependencyObject obj, bool value) => obj.SetValue(SpinOnActiveProperty, value);
}
