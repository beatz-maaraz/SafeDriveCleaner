using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SafeDriveCleaner.Converters;

public sealed class AppIconConverter : IValueConverter
{
    private const int MaxCachedIcons = 160;
    private static readonly ConcurrentDictionary<string, BitmapSource?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Queue<string> CacheOrder = new();
    private static readonly object CacheLock = new();

    public static int CachedCount => Cache.Count;

    public static void ClearCache()
    {
        lock (CacheLock)
        {
            Cache.Clear();
            CacheOrder.Clear();
        }
    }

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var raw = value as string;
        var resolved = ResolveIconFile(raw);
        if (string.IsNullOrEmpty(resolved)) return null;

        if (Cache.TryGetValue(resolved, out var cached)) return cached;

        BitmapSource? bmp = null;
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(resolved);
            if (icon is not null)
            {
                bmp = Imaging.CreateBitmapSourceFromHIcon(
                    icon.Handle,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight(24, 24));
                bmp.Freeze();
            }
        }
        catch
        {
            bmp = null;
        }

        lock (CacheLock)
        {
            if (!Cache.ContainsKey(resolved))
            {
                if (CacheOrder.Count >= MaxCachedIcons && CacheOrder.TryDequeue(out var oldest))
                {
                    Cache.TryRemove(oldest, out _);
                }
                Cache[resolved] = bmp;
                CacheOrder.Enqueue(resolved);
            }
        }

        return bmp;
    }

    public static string? ResolveIconFile(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw == "—") return null;

        var cleaned = raw.Trim().Trim('"');
        int commaIdx = cleaned.IndexOf(',');
        if (commaIdx > 0)
        {
            cleaned = cleaned[..commaIdx].Trim().Trim('"');
        }

        cleaned = Environment.ExpandEnvironmentVariables(cleaned);
        if (File.Exists(cleaned)) return cleaned;

        if (Directory.Exists(cleaned))
        {
            try
            {
                var firstExe = Directory.EnumerateFiles(cleaned, "*.exe", SearchOption.TopDirectoryOnly).FirstOrDefault();
                if (!string.IsNullOrEmpty(firstExe)) return firstExe;
            }
            catch
            {
                // Ignore inaccessible directory.
            }
        }

        return null;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
