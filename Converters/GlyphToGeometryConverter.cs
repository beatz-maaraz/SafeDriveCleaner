using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace SafeDriveCleaner.Converters;

public sealed class GlyphToGeometryConverter : IValueConverter
{
    // All geometries designed cleanly on a 24x24 integer coordinate grid with EvenOdd fill support
    private static readonly Geometry HomeGeo = Geometry.Parse(
        "M 3,10.5 L 12,3 L 21,10.5 V 20 A 1,1 0 0 1 20,21 H 14.5 V 14.5 H 9.5 V 21 H 4 A 1,1 0 0 1 3,20 Z");

    private static readonly Geometry TreeGeo = Geometry.Parse(
        "M 3.5,4 H 9.5 V 9 H 3.5 Z M 14.5,5 H 20.5 V 10 H 14.5 Z M 14.5,14.5 H 20.5 V 19.5 H 14.5 Z M 6.5,9 V 17 H 14.5 M 9.5,7 H 14.5");

    private static readonly Geometry TrashGeo = Geometry.Parse(
        "M 4,6 H 20 M 9,6 V 3.5 H 15 V 6 M 6,6 L 7,20.5 H 17 L 18,6 M 10,10.5 V 16.5 M 14,10.5 V 16.5");

    private static readonly Geometry AppsGeo = Geometry.Parse(
        "M 3.5,3.5 H 10 V 10 H 3.5 Z M 14,3.5 H 20.5 V 10 H 14 Z M 3.5,14 H 10 V 20.5 H 3.5 Z M 14,14 H 20.5 V 20.5 H 14 Z");

    private static readonly Geometry FolderGeo = Geometry.Parse(
        "M 3,6.5 A 1.5,1.5 0 0 1 4.5,5 H 9.5 L 11.5,7.5 H 19.5 A 1.5,1.5 0 0 1 21,9 V 18.5 A 1.5,1.5 0 0 1 19.5,20 H 4.5 A 1.5,1.5 0 0 1 3,18.5 Z");

    private static readonly Geometry DupGeo = Geometry.Parse(
        "M 8.5,8.5 H 20 V 20 H 8.5 Z M 4,15.5 V 4 H 15.5");

    private static readonly Geometry HistoryGeo = Geometry.Parse(
        "M 12,3.5 A 8.5,8.5 0 1 1 3.5,12 A 8.5,8.5 0 0 1 12,3.5 Z M 12,7.5 V 12 L 15.5,14");

    // True 8-tooth Windows 11 Settings cogwheel with center cutout
    private static readonly Geometry GearGeo = Geometry.Parse(
        "F 0 " +
        "M 10.4,2.2 H 13.6 L 14.2,4.7 A 7.6,7.6 0 0 1 16.3,5.6 L 18.5,4.2 L 20.8,6.5 L 19.4,8.7 " +
        "A 7.6,7.6 0 0 1 20.3,10.8 L 22.8,11.4 V 14.6 L 20.3,15.2 A 7.6,7.6 0 0 1 19.4,17.3 " +
        "L 20.8,19.5 L 18.5,21.8 L 16.3,20.4 A 7.6,7.6 0 0 1 14.2,21.3 L 13.6,23.8 H 10.4 " +
        "L 9.8,21.3 A 7.6,7.6 0 0 1 7.7,20.4 L 5.5,21.8 L 3.2,19.5 L 4.6,17.3 " +
        "A 7.6,7.6 0 0 1 3.7,15.2 L 1.2,14.6 V 11.4 L 3.7,10.8 A 7.6,7.6 0 0 1 4.6,8.7 " +
        "L 3.2,6.5 L 5.5,4.2 L 7.7,5.6 A 7.6,7.6 0 0 1 9.8,4.7 Z " +
        "M 12,9.5 A 3.5,3.5 0 1 0 12,16.5 A 3.5,3.5 0 1 0 12,9.5 Z");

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
