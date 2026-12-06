using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace SafeDriveCleaner.Converters;

public sealed class GlyphToGeometryConverter : IValueConverter
{
    private static readonly Geometry HomeGeo = Geometry.Parse("M 3,11 L 12,3.5 L 21,11 V 20 H 14.5 V 14.5 H 9.5 V 20 H 3 Z");
    private static readonly Geometry TreeGeo = Geometry.Parse("M 3.5,4 H 9.5 V 9 H 3.5 Z M 14.5,5 H 20.5 V 10 H 14.5 Z M 14.5,14.5 H 20.5 V 19.5 H 14.5 Z M 6.5,9 V 17 H 14.5 M 9.5,7 H 14.5");
    private static readonly Geometry TrashGeo = Geometry.Parse("M 4,6 H 20 M 9,6 V 3.5 H 15 V 6 M 6.5,6 L 7.5,20.5 H 16.5 L 17.5,6 M 10.2,10.5 V 16.5 M 13.8,10.5 V 16.5");
    private static readonly Geometry AppsGeo = Geometry.Parse("M 3.5,3.5 H 10 V 10 H 3.5 Z M 14,3.5 H 20.5 V 10 H 14 Z M 3.5,14 H 10 V 20.5 H 3.5 Z M 14,14 H 20.5 V 20.5 H 14 Z");
    private static readonly Geometry FolderGeo = Geometry.Parse("M 3,6 H 9.5 L 11.5,8.5 H 21 V 19.5 H 3 Z");
    private static readonly Geometry DupGeo = Geometry.Parse("M 8.5,8.5 H 20 V 20 H 8.5 Z M 5,15.5 H 4 V 4 H 15.5 V 5");
    private static readonly Geometry HistoryGeo = Geometry.Parse("M 12,3.5 A 8.5,8.5 0 1 1 5.2,6.8 M 12,7.5 V 12 L 15.5,14 M 4,3.5 V 7.5 H 8");
    private static readonly Geometry GearGeo = Geometry.Parse("M 12,8.5 A 3.5,3.5 0 1 0 12,15.5 A 3.5,3.5 0 1 0 12,8.5 M 12,3 A 9,9 0 1 1 11.99,3 Z");
    private static readonly Geometry FallbackGeo = Geometry.Parse("M 12,3 L 21,12 L 12,21 L 3,12 Z");

    static GlyphToGeometryConverter()
    {
        HomeGeo.Freeze();
        TreeGeo.Freeze();
        TrashGeo.Freeze();
        AppsGeo.Freeze();
        FolderGeo.Freeze();
        DupGeo.Freeze();
        HistoryGeo.Freeze();
        GearGeo.Freeze();
        FallbackGeo.Freeze();
    }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var glyph = value as string ?? string.Empty;
        return glyph switch
        {
            "\uE80F" => HomeGeo,
            "\uE8A9" => TreeGeo,
            "\uE74D" => TrashGeo,
            "\uE74C" => AppsGeo,
            "\uE8B7" => FolderGeo,
            "\uE8C8" => DupGeo,
            "\uE81C" => HistoryGeo,
            "\uE713" => GearGeo,
            _ => FallbackGeo
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
