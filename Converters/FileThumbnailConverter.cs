using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace SafeDriveCleaner.Converters;

public sealed class FileThumbnailConverter : IValueConverter
{
    private const int MaxCachedThumbnails = 180;
    private static readonly ConcurrentDictionary<string, BitmapSource?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Queue<string> CacheOrder = new();
    private static readonly object CacheLock = new();

    private static readonly Guid IidShellItemImageFactory = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, int flags, out nint phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        string pszPath,
        nint pbc,
        ref Guid riid,
        out IShellItemImageFactory? ppv);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint hObject);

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
        if (value is not string path || string.IsNullOrWhiteSpace(path)) return null;
        if (!File.Exists(path) && !Directory.Exists(path)) return null;

        if (Cache.TryGetValue(path, out var cached)) return cached;

        BitmapSource? bmp = LoadShellThumbnail(path, 32);

        lock (CacheLock)
        {
            if (!Cache.ContainsKey(path))
            {
                if (CacheOrder.Count >= MaxCachedThumbnails && CacheOrder.TryDequeue(out var oldest))
                {
                    Cache.TryRemove(oldest, out _);
                }
                Cache[path] = bmp;
                CacheOrder.Enqueue(path);
            }
        }

        return bmp;
    }

    public static BitmapSource? LoadShellThumbnail(string path, int sizePx = 32)
    {
        IShellItemImageFactory? factory = null;
        nint hBitmap = 0;
        try
        {
            var iid = IidShellItemImageFactory;
            int hr = SHCreateItemFromParsingName(path, 0, ref iid, out factory);
            if (hr == 0 && factory is not null)
            {
                // SIIGBF_BIGGERSIZEOK (0x01): prefers cached thumbnail when available, cleanly falls back to shell file icon.
                hr = factory.GetImage(new SIZE { cx = sizePx, cy = sizePx }, 0x01, out hBitmap);
                if (hr == 0 && hBitmap != 0)
                {
                    var src = Imaging.CreateBitmapSourceFromHBitmap(
                        hBitmap,
                        0,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromWidthAndHeight(sizePx, sizePx));
                    src.Freeze();
                    return src;
                }
            }
        }
        catch
        {
            // Fallback handled below.
        }
        finally
        {
            if (hBitmap != 0) DeleteObject(hBitmap);
            if (factory is not null && Marshal.IsComObject(factory))
            {
                Marshal.ReleaseComObject(factory);
            }
        }

        try
        {
            if (File.Exists(path))
            {
                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (icon is not null)
                {
                    var fallback = Imaging.CreateBitmapSourceFromHIcon(
                        icon.Handle,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromWidthAndHeight(sizePx, sizePx));
                    fallback.Freeze();
                    return fallback;
                }
            }
        }
        catch
        {
            // Ignore icon extraction errors.
        }

        return null;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
