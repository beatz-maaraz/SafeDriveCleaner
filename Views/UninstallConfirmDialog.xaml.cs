using System.Windows;
using System.Windows.Media.Imaging;
using SafeDriveCleaner.Converters;
using SafeDriveCleaner.Helpers;
using SafeDriveCleaner.Models;
using SafeDriveCleaner.Services;

namespace SafeDriveCleaner.Views;

public partial class UninstallConfirmDialog : Window
{
    public bool CleanLeftoversAfterUninstall => DeepCleanCheck.IsChecked == true;

    public UninstallConfirmDialog(
        InstalledAppInfo app,
        IReadOnlyList<CleanupCandidate> preScanResidues,
        bool isDarkTheme)
    {
        InitializeComponent();
        NativeWindowHelper.ApplyWindows11Frame(this, isDarkTheme, customBorder: true);

        AppNameText.Text = app.Name;
        AppMetaText.Text = $"{app.Publisher} · {app.Source}";
        LocationText.Text = app.Location == "—" ? "System / Store managed package" : app.Location;

        var resolvedIcon = AppIconConverter.ResolveIconFile(app.IconPath);
        if (!string.IsNullOrEmpty(resolvedIcon))
        {
            var bmp = FileThumbnailConverter.LoadShellThumbnail(resolvedIcon, 32);
            if (bmp is not null) AppIconImage.Source = bmp;
        }

        if (preScanResidues.Count > 0)
        {
            long bytes = preScanResidues.Sum(r => r.SizeBytes);
            ResidueSummaryText.Text = $"Found {preScanResidues.Count} related AppData / setup item(s) ({FileSystemHelper.FormatBytes(bytes)}) ready to review after uninstall.";
        }
        else
        {
            ResidueSummaryText.Text = "Will scan for any remaining folders or installers once the uninstaller finishes.";
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }
}
