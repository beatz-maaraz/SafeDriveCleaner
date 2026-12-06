using System.Windows;
using SafeDriveCleaner.Helpers;
using SafeDriveCleaner.Services;

namespace SafeDriveCleaner.Views;

public partial class TrayFlyoutWindow : Window
{
    private readonly Action _onOpen;
    private readonly Action _onQuickTemp;
    private readonly Action _onScan;
    private readonly Action _onCheckUpdate;
    private readonly Action _onExit;
    private bool _closing;

    public TrayFlyoutWindow(
        Action onOpen,
        Action onQuickTemp,
        Action onScan,
        Action onCheckUpdate,
        Action onExit,
        bool isDarkTheme,
        double anchorScreenX,
        double anchorScreenY)
    {
        InitializeComponent();
        NativeWindowHelper.ApplyWindows11Frame(this, isDarkTheme, customBorder: true);

        _onOpen = onOpen;
        _onQuickTemp = onQuickTemp;
        _onScan = onScan;
        _onCheckUpdate = onCheckUpdate;
        _onExit = onExit;

        var drive = FileSystemHelper.GetDriveSummary();
        FreeSpaceChip.Text = $"{FileSystemHelper.FormatBytes(drive.FreeBytes)} free";

        Loaded += (_, _) => PositionNearTray(anchorScreenX, anchorScreenY);
        Deactivated += (_, _) => SafeClose();
    }

    private void PositionNearTray(double screenX, double screenY)
    {
        var source = PresentationSource.FromVisual(this);
        double dpiX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

        double dipX = screenX * dpiX;
        double dipY = screenY * dpiY;
        var workArea = SystemParameters.WorkArea;

        double left = Math.Clamp(dipX - ActualWidth / 2.0, workArea.Left + 8, workArea.Right - ActualWidth - 8);
        double top = Math.Clamp(dipY - ActualHeight - 10, workArea.Top + 8, workArea.Bottom - ActualHeight - 8);

        Left = left;
        Top = top;
    }

    private void SafeClose()
    {
        if (_closing) return;
        _closing = true;
        try { Close(); } catch { /* ignore */ }
    }

    private void Open_Click(object sender, RoutedEventArgs e) { SafeClose(); _onOpen(); }
    private void QuickTemp_Click(object sender, RoutedEventArgs e) { SafeClose(); _onQuickTemp(); }
    private void Scan_Click(object sender, RoutedEventArgs e) { SafeClose(); _onScan(); }
    private void CheckUpdate_Click(object sender, RoutedEventArgs e) { SafeClose(); _onCheckUpdate(); }
    private void Exit_Click(object sender, RoutedEventArgs e) { SafeClose(); _onExit(); }
}
