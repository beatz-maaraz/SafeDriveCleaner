using System.Drawing;
using System.IO;
using System.Windows;
using SafeDriveCleaner.Views;
using Forms = System.Windows.Forms;

namespace SafeDriveCleaner.Services;

public sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Icon? _appIcon;
    private readonly Action _onOpenRequested;
    private readonly Action _onQuickClearTempRequested;
    private readonly Action _onScanRequested;
    private readonly Action _onCheckUpdateRequested;
    private readonly Action _onExitRequested;
    private bool _isDarkTheme;
    private TrayFlyoutWindow? _activeFlyout;

    public TrayService(
        Action onOpenRequested,
        Action onQuickClearTempRequested,
        Action onScanRequested,
        Action onCheckUpdateRequested,
        Action onExitRequested,
        bool isDarkTheme)
    {
        _onOpenRequested = onOpenRequested;
        _onQuickClearTempRequested = onQuickClearTempRequested;
        _onScanRequested = onScanRequested;
        _onCheckUpdateRequested = onCheckUpdateRequested;
        _onExitRequested = onExitRequested;
        _isDarkTheme = isDarkTheme;

        _appIcon = LoadEmbeddedIcon();

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _appIcon ?? SystemIcons.Shield,
            Text = "SafeDrive Cleaner",
            Visible = true
        };

        _notifyIcon.MouseUp += (_, args) =>
        {
            if (args.Button is Forms.MouseButtons.Left or Forms.MouseButtons.Right)
            {
                var pt = Forms.Control.MousePosition;
                Application.Current.Dispatcher.BeginInvoke(() => ShowFlyout(pt.X, pt.Y));
            }
        };

        _notifyIcon.DoubleClick += (_, _) => onOpenRequested();
    }

    public void ApplyTheme(bool isDark)
    {
        _isDarkTheme = isDark;
    }

    private void ShowFlyout(int screenX, int screenY)
    {
        if (_activeFlyout is { IsVisible: true })
        {
            _activeFlyout.Close();
            _activeFlyout = null;
            return;
        }

        var flyout = new TrayFlyoutWindow(
            _onOpenRequested,
            _onQuickClearTempRequested,
            _onScanRequested,
            _onCheckUpdateRequested,
            _onExitRequested,
            _isDarkTheme,
            screenX,
            screenY);

        flyout.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activeFlyout, flyout)) _activeFlyout = null;
        };

        _activeFlyout = flyout;
        flyout.Show();
        flyout.Activate();
    }

    public void ShowNotification(string title, string message, Forms.ToolTipIcon icon = Forms.ToolTipIcon.None)
    {
        _notifyIcon.BalloonTipIcon = icon;
        _notifyIcon.ShowBalloonTip(2800, title, message, icon);
    }

    private static Icon? LoadEmbeddedIcon()
    {
        try
        {
            var streamInfo = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (streamInfo?.Stream is not null)
            {
                using var stream = streamInfo.Stream;
                return new Icon(stream);
            }
        }
        catch
        {
            // Fallback to exe icon.
        }

        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
            {
                return Icon.ExtractAssociatedIcon(exe);
            }
        }
        catch
        {
            // Ignore icon errors.
        }

        return null;
    }

    public void Dispose()
    {
        _activeFlyout?.Close();
        _activeFlyout = null;
        _notifyIcon.Visible = false;
        _notifyIcon.Icon = null;
        _notifyIcon.Dispose();
        _appIcon?.Dispose();
    }
}
