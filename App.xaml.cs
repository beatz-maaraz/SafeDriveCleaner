using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using SafeDriveCleaner.Services;

namespace SafeDriveCleaner;

public partial class App : Application
{
    private async void Application_Startup(object sender, StartupEventArgs e)
    {
        var settings = SettingsService.Load();
        ApplyThemeResources(settings.IsDarkTheme);

        if (e.Args.Contains("--verify", StringComparer.OrdinalIgnoreCase))
        {
            int code = await RunHeadlessVerifyAsync(settings);
            Shutdown(code);
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    public static void ApplyThemeResources(bool isDark)
    {
        var res = Current.Resources;
        if (isDark)
        {
            res["BgWindow"] = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20));
            res["BgSidebar"] = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20));
            res["BgSurface"] = new SolidColorBrush(Color.FromRgb(0x27, 0x27, 0x27));
            res["BgCard"] = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2C));
            res["BgControl"] = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33));
            res["BgHover"] = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3A));
            res["BgSelected"] = new SolidColorBrush(Color.FromRgb(0x27, 0x38, 0x49));
            res["BorderCard"] = new SolidColorBrush(Color.FromRgb(0x3D, 0x3D, 0x3D));
            res["FgPrimary"] = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
            res["FgSecondary"] = new SolidColorBrush(Color.FromRgb(0xB0, 0xB0, 0xB0));
            res["ScrollThumb"] = new SolidColorBrush(Color.FromRgb(0x5A, 0x5A, 0x5A));
            res["ScrollThumbHover"] = new SolidColorBrush(Color.FromRgb(0x7D, 0x7D, 0x7D));
            res["AccentBrush"] = new SolidColorBrush(Color.FromRgb(0x60, 0xCD, 0xFF));
            res["AccentText"] = new SolidColorBrush(Color.FromRgb(0x00, 0x00, 0x00));
        }
        else
        {
            res["BgWindow"] = new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF3));
            res["BgSidebar"] = new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF3));
            res["BgSurface"] = new SolidColorBrush(Color.FromRgb(0xF9, 0xF9, 0xF9));
            res["BgCard"] = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
            res["BgControl"] = new SolidColorBrush(Color.FromRgb(0xEB, 0xEB, 0xEB));
            res["BgHover"] = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE3));
            res["BgSelected"] = new SolidColorBrush(Color.FromRgb(0xDA, 0xEC, 0xFA));
            res["BorderCard"] = new SolidColorBrush(Color.FromRgb(0xE2, 0xE2, 0xE2));
            res["FgPrimary"] = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
            res["FgSecondary"] = new SolidColorBrush(Color.FromRgb(0x5F, 0x5F, 0x5F));
            res["ScrollThumb"] = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xB8));
            res["ScrollThumbHover"] = new SolidColorBrush(Color.FromRgb(0x90, 0x90, 0x90));
            res["AccentBrush"] = new SolidColorBrush(Color.FromRgb(0x00, 0x67, 0xC0));
            res["AccentText"] = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show($"Unexpected UI error:\n{e.Exception.Message}\n\n{e.Exception.InnerException?.Message}",
            "SafeDrive Cleaner Error", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = false;
    }

    private static async Task<int> RunHeadlessVerifyAsync(Models.AppSettings settings)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var drive = FileSystemHelper.GetDriveSummary();
            var cacheScanner = new SafeCacheScanner();
            var caches = await cacheScanner.ScanAsync(null, settings, cts.Token);
            var orphanDetector = new UninstalledAppDetector();
            var audit = await orphanDetector.DetectWithInstalledAppsAsync(null, cts.Token);
            var largeScanner = new LargeFilesAndOverviewScanner();
            var large = await largeScanner.ScanLargeUserItemsAsync(null, settings, cts.Token);

            Console.WriteLine($"VERIFY_OK|Engine={(Helpers.RustCoreEngine.IsAvailable ? "Rust" : "Managed")}|FreeGB={drive.FreeBytes / 1073741824.0:N2}|Caches={caches.Count}|Apps={audit.InstalledApps.Count}|Orphans={audit.OrphanedFolders.Count}|LargeItems={large.Count}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"VERIFY_FAIL|{ex.GetType().Name}|{ex.Message}");
            return 1;
        }
    }
}
