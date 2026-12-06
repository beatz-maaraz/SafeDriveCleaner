using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SafeDriveCleaner.Helpers;

public static class NativeWindowHelper
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static void ApplyWindows11Frame(Window window, bool isDark, bool customBorder = false)
    {
        window.SourceInitialized += (_, _) => SetTitleBarTheme(window, isDark, customBorder);
    }

    public static void SetTitleBarTheme(Window window, bool isDark, bool customBorder = false)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        int darkMode = isDark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

        int cornerPref = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        if (customBorder)
        {
            // COLORREF is 0x00BBGGRR
            int borderColor = isDark ? 0x00444444 : 0x00CCCCCC;
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
        }
    }
}
