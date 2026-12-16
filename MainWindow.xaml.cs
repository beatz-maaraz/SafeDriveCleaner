using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SafeDriveCleaner.Helpers;
using SafeDriveCleaner.Models;
using SafeDriveCleaner.Services;
using SafeDriveCleaner.Views;

namespace SafeDriveCleaner;

public partial class MainWindow : Window
{
    private readonly SafeCacheScanner _cacheScanner = new();
    private readonly UninstalledAppDetector _orphanDetector = new();
    private readonly LargeFilesAndOverviewScanner _largeScanner = new();
    private readonly DuplicateFinderService _duplicateFinder = new();
    private readonly DriveTreeScannerService _treeScanner = new();
    private readonly CleanupAnalysisService _cleanupEngine = new();
    private readonly AppUpdateService _updateService = new();

    private readonly ObservableCollection<DriveTreeNode> _treeRoots = [];
    private readonly BulkObservableCollection<CleanupCandidate> _cacheItems = [];
    private readonly BulkObservableCollection<CleanupCandidate> _orphanItems = [];
    private readonly BulkObservableCollection<InstalledAppInfo> _installedApps = [];
    private readonly BulkObservableCollection<CleanupCandidate> _largeItems = [];
    private readonly BulkObservableCollection<FolderOverviewItem> _overviewItems = [];
    private readonly BulkObservableCollection<FolderOverviewItem> _appOverlaps = [];
    private readonly BulkObservableCollection<DuplicateFileItem> _duplicateItems = [];
    private readonly BulkObservableCollection<HistoryEntry> _historyItems = [];
    private readonly List<DuplicateGroup> _duplicateGroups = [];
    private readonly List<CleanupCandidate> _allCacheItems = [];
    private readonly List<InstalledAppInfo> _allInstalledApps = [];
    private readonly List<CleanupCandidate> _allOrphanViewItems = [];
    private readonly List<CleanupCandidate> _allLargeItems = [];
    private readonly List<HistoryEntry> _allHistory = [];

    private readonly TrayService _trayService;
    private AppSettings _settings;
    private bool _loadingSettings;
    private bool _isExplicitExit;
    private string? _lastSelectedExplorerPath;
    private string? _pendingInstallerPath;
    private string _cacheFilter = "All";
    private string _treeFilter = "All";
    private string _orphanFilter = "All";
    private string _largeFilter = "All";
    private string _historyFilter = "All";
    private DriveTreeNode? _fullTreeRoot;
    private CancellationTokenSource? _cts;
    private System.Windows.Threading.DispatcherTimer? _ramTimer;
    private long _sessionReclaimedBytes;

    public MainWindow()
    {
        InitializeComponent();
        _settings = SettingsService.Load();
        NativeWindowHelper.ApplyWindows11Frame(this, _settings.IsDarkTheme, customBorder: true);
        StateChanged += (_, _) =>
        {
            bool max = WindowState == WindowState.Maximized;
            MaximizeGlyph.Text = max ? "\uE923" : "\uE922";
            WindowShellRoot.Margin = max ? new Thickness(7) : new Thickness(0);
        };

        DriveTree.ItemsSource = _treeRoots;
        CacheGrid.ItemsSource = _cacheItems;
        OrphanGrid.ItemsSource = _orphanItems;
        InstalledAppsGrid.ItemsSource = _installedApps;
        LargeFilesGrid.ItemsSource = _largeItems;
        OverviewGrid.ItemsSource = _overviewItems;
        AppOverlapsGrid.ItemsSource = _appOverlaps;
        DuplicateGrid.ItemsSource = _duplicateItems;
        HistoryGrid.ItemsSource = _historyItems;

        _trayService = new TrayService(
            onOpenRequested: () => Dispatcher.Invoke(RestoreFromTray),
            onQuickClearTempRequested: () => Dispatcher.Invoke(() => _ = QuickClearTempAsync(fromTray: true)),
            onScanRequested: () => Dispatcher.Invoke(() => { RestoreFromTray(); RunAllScans_Click(this, new RoutedEventArgs()); }),
            onCheckUpdateRequested: () => Dispatcher.Invoke(() =>
            {
                RestoreFromTray();
                NavSettings.IsChecked = true;
                _ = CheckForUpdatesInternalAsync(showPopup: true);
            }),
            onExitRequested: () => Dispatcher.Invoke(ExitFromTray),
            isDarkTheme: _settings.IsDarkTheme);

        LoadSettingsIntoUi();
        EngineStatusText.Text = $"Scan Engine: {Helpers.RustCoreEngine.EngineDescription}";
        Loaded += OnWindowLoaded;
        AddLog($"SafeDrive Cleaner ready. Engine: {Helpers.RustCoreEngine.EngineDescription}", "System");
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        RefreshDriveHeader();
        UpdateSelectionSummaries();
        UpdateRamMeter();
        UpdateCachedReportStatus();

        _ramTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _ramTimer.Tick += (_, _) =>
        {
            if (Visibility == Visibility.Visible) UpdateRamMeter();
        };
        _ramTimer.Start();

        AnimateNavPill(NavOverview, immediate: true);
        SizeChanged += (_, _) =>
        {
            var active = GetCheckedNavButton();
            if (active is not null) AnimateNavPill(active, immediate: true);
        };
        PlayPageTransition();

        _settings.UseCachedReportOnStartup = true;
        bool loadedFromCache = TryLoadCachedReport();

        if (!loadedFromCache && _settings.AutoScanOnStartup)
        {
            await RunBusyAsync("Running initial deep C: drive scan...", async (progress, ct) =>
            {
                await ScanCachesInternalAsync(progress, ct);
                await ScanOrphansInternalAsync(progress, ct);
                await ScanLargeAndOverviewInternalAsync(progress, ct);
                await ScanTreeInternalAsync(progress, ct);
                RefreshAppOverlaps();
                SaveCurrentScanReport();
                StatusText.Text = $"Deep scan ready & report saved: {_allCacheItems.Count} caches, {_allOrphanViewItems.Count} app/EXE items, {_allLargeItems.Count} large files.";
            });
            if (_settings.AutoTrimMemory) MemoryManager.TrimMemory(compactLargeObjectHeap: false);
            UpdateRamMeter();
        }
        else if (loadedFromCache && _settings.AutoTrimMemory)
        {
            MemoryManager.TrimMemory(compactLargeObjectHeap: false);
            UpdateRamMeter();
        }

        if (_settings.CheckUpdatesOnStartup)
        {
            await CheckForUpdatesInternalAsync(showPopup: false);
        }
    }

    private void RestoreFromTray()
    {
        if (Visibility != Visibility.Visible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void ExitFromTray()
    {
        _isExplicitExit = true;
        _ramTimer?.Stop();
        _trayService.Dispose();
        Converters.AppIconConverter.ClearCache();
        Converters.FileThumbnailConverter.ClearCache();
        Application.Current.Shutdown();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isExplicitExit && _settings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            Converters.AppIconConverter.ClearCache();
            Converters.FileThumbnailConverter.ClearCache();
            if (_settings.AutoTrimMemory) MemoryManager.TrimMemory(compactLargeObjectHeap: true);
            _trayService.ShowNotification("SafeDrive Cleaner", "Running in the system tray.", System.Windows.Forms.ToolTipIcon.None);
            return;
        }

        _ramTimer?.Stop();
        _trayService.Dispose();
        Converters.AppIconConverter.ClearCache();
        Converters.FileThumbnailConverter.ClearCache();
        base.OnClosing(e);
    }

    private void LoadSettingsIntoUi()
    {
        _loadingSettings = true;
        try
        {
            SetDarkThemeToggle.IsChecked = _settings.IsDarkTheme;
            SetTrayCloseToggle.IsChecked = _settings.MinimizeToTrayOnClose;
            SetAutoScanToggle.IsChecked = _settings.AutoScanOnStartup;
            SetAutoUpdateToggle.IsChecked = _settings.CheckUpdatesOnStartup;
            SetIncludeBuildToggle.IsChecked = _settings.IncludeBuildFoldersInDuplicates;
            SetRecycleBinToggle.IsChecked = _settings.IncludeRecycleBinInCacheScan;
            SetKeepNewestSdkToggle.IsChecked = _settings.KeepNewestSdkVersions;
            SetAlwaysAskToggle.IsChecked = _settings.AlwaysAskConfirmation;
            SetExtraSensitiveToggle.IsChecked = _settings.RequireExtraCheckForSensitive;
            SetSkipLockedToggle.IsChecked = _settings.SkipLockedFilesSilently;
            SetAutoTrimMemoryToggle.IsChecked = _settings.AutoTrimMemory;

            SelectComboByTag(SetDupMinCombo, _settings.DuplicateMinSizeMb);
            SelectComboByTag(SetLargeMinCombo, _settings.LargeFileMinSizeMb);
            UpdateStatusText.Text = $"Last checked: {_settings.LastUpdateCheck}";
            SettingsPathText.Text = $"Settings saved at: {SettingsService.SettingsFilePath}";
            UpdateCachedReportStatus();
        }
        finally
        {
            _loadingSettings = false;
        }
    }

    private static void SelectComboByTag(ComboBox combo, int targetTag)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (int.TryParse(item.Tag?.ToString(), out var val) && val == targetTag)
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private void SettingsChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings || !IsLoaded) return;
        SaveUiToSettings();
    }

    private void SettingsComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || !IsLoaded) return;
        SaveUiToSettings();
    }

    private void SaveUiToSettings()
    {
        bool themeChanged = _settings.IsDarkTheme != (SetDarkThemeToggle.IsChecked == true);
        _settings.IsDarkTheme = SetDarkThemeToggle.IsChecked == true;
        _settings.MinimizeToTrayOnClose = SetTrayCloseToggle.IsChecked == true;
        _settings.AutoScanOnStartup = SetAutoScanToggle.IsChecked == true;
        _settings.CheckUpdatesOnStartup = SetAutoUpdateToggle.IsChecked == true;
        _settings.IncludeBuildFoldersInDuplicates = SetIncludeBuildToggle.IsChecked == true;
        _settings.IncludeRecycleBinInCacheScan = SetRecycleBinToggle.IsChecked == true;
        _settings.KeepNewestSdkVersions = SetKeepNewestSdkToggle.IsChecked == true;
        _settings.AlwaysAskConfirmation = SetAlwaysAskToggle.IsChecked == true;
        _settings.RequireExtraCheckForSensitive = SetExtraSensitiveToggle.IsChecked == true;
        _settings.SkipLockedFilesSilently = SetSkipLockedToggle.IsChecked == true;
        _settings.UseCachedReportOnStartup = true;
        _settings.AutoTrimMemory = SetAutoTrimMemoryToggle.IsChecked == true;

        if (SetDupMinCombo.SelectedItem is ComboBoxItem dupItem && int.TryParse(dupItem.Tag?.ToString(), out var dMb))
            _settings.DuplicateMinSizeMb = dMb;
        if (SetLargeMinCombo.SelectedItem is ComboBoxItem lgItem && int.TryParse(lgItem.Tag?.ToString(), out var lMb))
            _settings.LargeFileMinSizeMb = lMb;

        SettingsService.Save(_settings);

        if (themeChanged)
        {
            App.ApplyThemeResources(_settings.IsDarkTheme);
            NativeWindowHelper.ApplyWindows11Frame(this, _settings.IsDarkTheme, customBorder: true);
            _trayService.ApplyTheme(_settings.IsDarkTheme);
        }
        StatusText.Text = "Settings saved.";
    }

    private void ResetSettings_Click(object sender, RoutedEventArgs e)
    {
        _settings = new AppSettings();
        SettingsService.Save(_settings);
        LoadSettingsIntoUi();
        App.ApplyThemeResources(_settings.IsDarkTheme);
        NativeWindowHelper.SetTitleBarTheme(this, _settings.IsDarkTheme);
        _trayService.ApplyTheme(_settings.IsDarkTheme);
        StatusText.Text = "Settings reset to defaults.";
        AddLog("Settings reset to defaults.");
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        await CheckForUpdatesInternalAsync(showPopup: true);
    }

    private async Task CheckForUpdatesInternalAsync(bool showPopup)
    {
        CheckUpdatesButton.IsEnabled = false;
        UpdateStatusText.Text = "Checking for updates...";
        try
        {
            var result = await _updateService.CheckForUpdatesAsync();
            _settings.LastUpdateCheck = $"{result.CheckedAt:yyyy-MM-dd HH:mm} — {result.Summary}";
            SettingsService.Save(_settings);
            UpdateStatusText.Text = result.Summary;
            AddLog($"Update check: {result.Summary}");

            if (result.IsUpdateAvailable && !string.IsNullOrWhiteSpace(result.InstallerPath))
            {
                _pendingInstallerPath = result.InstallerPath;
                InstallUpdateButton.Visibility = Visibility.Visible;
                if (showPopup)
                {
                    NoticeDialog.ShowNotice(this, "Update Available", $"{result.Summary}\nClick 'Install Update' in Settings to launch the setup wizard.", NoticeKind.Info, _settings.IsDarkTheme);
                }
            }
            else
            {
                _pendingInstallerPath = null;
                InstallUpdateButton.Visibility = Visibility.Collapsed;
                if (showPopup)
                {
                    NoticeDialog.ShowNotice(this, "App Updates", result.Summary, NoticeKind.Success, _settings.IsDarkTheme);
                }
            }
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"Update check failed: {ex.Message}";
            if (showPopup)
            {
                NoticeDialog.ShowNotice(this, "Update Check Failed", ex.Message, NoticeKind.Error, _settings.IsDarkTheme);
            }
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
        }
    }

    private void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_pendingInstallerPath) || !File.Exists(_pendingInstallerPath))
        {
            NoticeDialog.ShowNotice(this, "Installer Not Found", "The update installer file is no longer available.", NoticeKind.Warning, _settings.IsDarkTheme);
            InstallUpdateButton.Visibility = Visibility.Collapsed;
            return;
        }

        Process.Start(new ProcessStartInfo { FileName = _pendingInstallerPath, UseShellExecute = true });
        ExitFromTray();
    }

    private void RefreshDriveHeader()
    {
        var summary = FileSystemHelper.GetDriveSummary();
        var usedFraction = summary.TotalBytes > 0 ? Math.Clamp((double)summary.UsedBytes / summary.TotalBytes, 0.0, 1.0) : 0.0;
        var usedPct = usedFraction * 100.0;

        AnimateProgress(SidebarDriveBar, usedPct);
        AnimateProgress(OverviewDriveBar, usedPct);

        var freeStr = FileSystemHelper.FormatBytes(summary.FreeBytes);
        var usedStr = FileSystemHelper.FormatBytes(summary.UsedBytes);
        var totalStr = FileSystemHelper.FormatBytes(summary.TotalBytes);

        SidebarFreeText.Text = $"{freeStr} free";
        SidebarSubText.Text = $"{usedStr} / {totalStr}";
        DriveHeaderStats.Text = $"{freeStr} free of {totalStr}";
        DriveDetailLine.Text = $"{usedStr} used ({usedPct:N0}%)";
        SessionCleanedLine.Text = $"Cleaned this session: {FileSystemHelper.FormatBytes(_sessionReclaimedBytes)}";

        UpdateOverviewCards();

        if (summary.IsAdmin)
        {
            AdminBadgeText.Text = "Administrator";
            var accent = Application.Current.Resources["AccentBrush"] as Brush;
            if (accent is not null)
            {
                AdminShieldPath.Foreground = accent;
            }
            RestartAdminButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            AdminBadgeText.Text = "Standard User";
            var sec = Application.Current.Resources["FgSecondary"] as Brush;
            if (sec is not null)
            {
                AdminShieldPath.Foreground = sec;
            }
            RestartAdminButton.Visibility = Visibility.Visible;
        }
    }

    private static void AnimateProgress(ProgressBar bar, double targetValue)
    {
        var anim = new DoubleAnimation(targetValue, TimeSpan.FromMilliseconds(450))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        bar.BeginAnimation(RangeBase.ValueProperty, anim);
    }

    private void UpdateOverviewCards()
    {
        SetBadge(BadgeCaches, BadgeCachesText, _allCacheItems.Count);
        SetBadge(BadgeOrphans, BadgeOrphansText, _allOrphanViewItems.Count);
        SetBadge(BadgeLarge, BadgeLargeText, _allLargeItems.Count);
        SetBadge(BadgeDups, BadgeDupsText, _duplicateGroups.Count);

        if (_allCacheItems.Count > 0)
        {
            CardCachesSize.Text = FileSystemHelper.FormatBytes(_allCacheItems.Sum(i => i.SizeBytes));
            CardCachesSub.Text = $"{_allCacheItems.Count} item(s) found";
        }
        else
        {
            CardCachesSize.Text = "0 B";
            CardCachesSub.Text = "No junk found";
        }

        CardOrphansSize.Text = FileSystemHelper.FormatBytes(_allOrphanViewItems.Sum(i => i.SizeBytes));
        CardOrphansSub.Text = $"{_allOrphanViewItems.Count} item(s) · {_allInstalledApps.Count} apps";

        var totalLargeAndDups = _allLargeItems.Sum(i => i.SizeBytes) + _duplicateGroups.Sum(g => g.WastedBytes);
        CardLargeSize.Text = FileSystemHelper.FormatBytes(totalLargeAndDups);
        CardLargeSub.Text = $"{_allLargeItems.Count} large · {_duplicateGroups.Count} duplicate groups";
    }

    private void UpdateSelectionSummaries()
    {
        CacheSelectedSummary.Text = FormatSelectedSummary(_allCacheItems);
        OrphanSelectedSummary.Text = FormatSelectedSummary(_allOrphanViewItems);
        LargeSelectedSummary.Text = FormatSelectedSummary(_allLargeItems);

        var dupSel = _duplicateItems.Where(d => d.IsSelected).ToList();
        DupSelectedSummary.Text = $"Selected: {dupSel.Count} ({FileSystemHelper.FormatBytes(dupSel.Sum(d => d.SizeBytes))})";
    }

    private static string FormatSelectedSummary(IEnumerable<CleanupCandidate> items)
    {
        var sel = items.Where(i => i.IsSelected).ToList();
        return $"Selected: {sel.Count} ({FileSystemHelper.FormatBytes(sel.Sum(i => i.SizeBytes))})";
    }

    private static void SetBadge(Border badge, TextBlock label, int count)
    {
        if (count > 0)
        {
            badge.Visibility = Visibility.Visible;
            label.Text = count.ToString();
        }
        else
        {
            badge.Visibility = Visibility.Collapsed;
        }
    }

    private void MinimizeWindow_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void MaximizeRestoreWindow_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void CloseWindow_Click(object sender, RoutedEventArgs e)
        => Close();

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton rb || rb.Tag is null) return;
        int idx = Convert.ToInt32(rb.Tag);
        AnimateNavPill(rb, immediate: false);
        // Defer view visibility switch by one dispatcher turn so the pill animation submits to the composition thread smoothly without frame stutter.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => SwitchToTab(idx));
    }

    private RadioButton? GetCheckedNavButton()
    {
        RadioButton[] buttons = [NavOverview, NavTree, NavCaches, NavOrphans, NavLarge, NavDuplicates, NavLogs, NavSettings];
        return buttons.FirstOrDefault(b => b.IsChecked == true);
    }

    private void AnimateNavPill(RadioButton target, bool immediate)
    {
        if (!IsLoaded || target.ActualHeight <= 0) return;
        try
        {
            var pos = target.TransformToAncestor(NavRailHost).Transform(new Point(0, 0));
            double targetY = pos.Y + (target.ActualHeight - FloatingNavPill.Height) / 2.0;

            if (immediate)
            {
                PillSlide.BeginAnimation(TranslateTransform.YProperty, null);
                PillSlide.Y = targetY;
                return;
            }

            double currentY = PillSlide.Y;
            var slideAnim = new DoubleAnimation(currentY, targetY, TimeSpan.FromMilliseconds(200))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Timeline.SetDesiredFrameRate(slideAnim, 120);
            PillSlide.BeginAnimation(TranslateTransform.YProperty, slideAnim, HandoffBehavior.SnapshotAndReplace);

            var stretchAnim = new DoubleAnimationUsingKeyFrames();
            stretchAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.26, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(85))));
            stretchAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200))));
            Timeline.SetDesiredFrameRate(stretchAnim, 120);
            PillStretch.BeginAnimation(ScaleTransform.ScaleYProperty, stretchAnim, HandoffBehavior.SnapshotAndReplace);
        }
        catch
        {
            // Ignore layout race before visual tree is attached.
        }
    }

    private void SwitchToTab(int index)
    {
        ViewOverview.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        ViewTree.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        ViewCaches.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        ViewOrphans.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        ViewLarge.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;
        ViewDuplicates.Visibility = index == 5 ? Visibility.Visible : Visibility.Collapsed;
        ViewLogs.Visibility = index == 6 ? Visibility.Visible : Visibility.Collapsed;
        ViewSettings.Visibility = index == 7 ? Visibility.Visible : Visibility.Collapsed;
        PlayPageTransition();
    }

    private void OpenCachesTab_Click(object sender, RoutedEventArgs e) => NavCaches.IsChecked = true;
    private void OpenOrphansTab_Click(object sender, RoutedEventArgs e) => NavOrphans.IsChecked = true;
    private void OpenLargeTab_Click(object sender, RoutedEventArgs e) => NavLarge.IsChecked = true;

    private void PlayPageTransition()
    {
        if (Resources["PageEnterStoryboard"] is Storyboard sb) sb.Begin(this, true);
    }

    private void SetBusy(bool busy, string status)
    {
        StatusText.Text = status;
        BusyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        BusyBar.IsIndeterminate = busy;
        CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RunAllScansButton.IsEnabled = !busy;
        QuickClearTempButton.IsEnabled = !busy;

        if (busy)
        {
            var pulseAnim = new DoubleAnimation(1.0, 0.48, TimeSpan.FromMilliseconds(550))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            ScanButtonIcon.BeginAnimation(OpacityProperty, pulseAnim);
        }
        else
        {
            ScanButtonIcon.BeginAnimation(OpacityProperty, null);
            ScanButtonIcon.Opacity = 1.0;
        }
    }

    private void AddLog(string message, string? kind = null)
    {
        var resolvedKind = kind ?? InferHistoryKind(message);
        _allHistory.Insert(0, new HistoryEntry(DateTime.Now, resolvedKind, message));
        if (_allHistory.Count > 300)
        {
            _allHistory.RemoveRange(300, _allHistory.Count - 300);
        }
        ApplyHistoryFilter();
    }

    private static string InferHistoryKind(string message)
    {
        if (message.Contains("Error", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Failed", StringComparison.OrdinalIgnoreCase))
            return "Error";
        if (message.Contains("Reclaimed", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Deleted", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Cleaned", StringComparison.OrdinalIgnoreCase))
            return "Cleaned";
        if (message.Contains("Memory", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("RAM", StringComparison.OrdinalIgnoreCase))
            return "Memory";
        if (message.Contains("Update", StringComparison.OrdinalIgnoreCase))
            return "Update";
        if (message.Contains("Scan", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Loaded cached", StringComparison.OrdinalIgnoreCase))
            return "Scan";
        return "System";
    }

    private void ApplyHistoryFilter()
    {
        if (!IsInitialized || HistoryGrid is null) return;
        var query = HistorySearchBox?.Text?.Trim() ?? string.Empty;

        var filtered = _allHistory.Where(entry =>
        {
            bool kindMatch = _historyFilter switch
            {
                "Scan" => entry.Kind == "Scan",
                "Cleaned" => entry.Kind == "Cleaned",
                "Memory" => entry.Kind == "Memory",
                "UpdateError" => entry.Kind is "Update" or "Error",
                _ => true
            };
            if (!kindMatch) return false;

            return string.IsNullOrEmpty(query) ||
                   entry.Message.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   entry.Kind.Contains(query, StringComparison.OrdinalIgnoreCase);
        }).ToList();

        _historyItems.ReplaceAll(filtered);
        HistorySummaryText.Text = $"{_allHistory.Count} logged event(s) ({filtered.Count} shown).";
        HistoryReclaimedChip.Text = $"Reclaimed: {FileSystemHelper.FormatBytes(_sessionReclaimedBytes)}";
    }

    private void HistoryFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton rb || rb.Tag is null) return;
        _historyFilter = rb.Tag.ToString() ?? "All";
        ApplyHistoryFilter();
    }

    private void HistorySearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyHistoryFilter();
    }

    private void HistoryGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HistoryGrid.SelectedItem is not HistoryEntry entry) return;
        HistoryDetailText.Text = $"[{entry.DateTimeDisplay}] [{entry.Kind}]  {entry.Message}";
    }

    private void CopyHistory_Click(object sender, RoutedEventArgs e)
    {
        if (_historyItems.Count == 0)
        {
            NoticeDialog.ShowNotice(this, "History Empty", "There are no visible history entries to copy.", NoticeKind.Info, _settings.IsDarkTheme);
            return;
        }
        var text = string.Join(Environment.NewLine, _historyItems.Select(h => $"[{h.DateTimeDisplay}] [{h.Kind}] {h.Message}"));
        Clipboard.SetText(text);
        StatusText.Text = $"Copied {_historyItems.Count} history event(s) to clipboard.";
    }

    private void UpdateRamMeter()
    {
        RamStatusText.Text = MemoryManager.GetMemoryFootprintDisplay();
    }

    private void TrimMemory_Click(object sender, RoutedEventArgs e)
    {
        Converters.AppIconConverter.ClearCache();
        var trim = MemoryManager.TrimMemory(compactLargeObjectHeap: true);
        UpdateRamMeter();
        var msg = $"Memory optimized: {FileSystemHelper.FormatBytes(trim.BeforeWorkingSetBytes)} -> {FileSystemHelper.FormatBytes(trim.AfterWorkingSetBytes)} ({FileSystemHelper.FormatBytes(trim.ReclaimedBytes)} freed).";
        StatusText.Text = msg;
        AddLog(msg);
    }

    private async Task RunBusyAsync(string initialStatus, Func<IProgress<string>, CancellationToken, Task> work)
    {
        if (_cts is not null)
        {
            NoticeDialog.ShowNotice(this, "Busy", "An operation is already running.", NoticeKind.Info, _settings.IsDarkTheme);
            return;
        }

        _cts = new CancellationTokenSource();
        SetBusy(true, initialStatus);
        long lastProgressTick = 0;
        var progress = new Progress<string>(msg =>
        {
            long now = Environment.TickCount64;
            if (now - lastProgressTick >= 110)
            {
                lastProgressTick = now;
                StatusText.Text = msg;
            }
        });

        try
        {
            await work(progress, _cts.Token);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Cancelled.";
            AddLog("Operation cancelled.");
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Error: {ex.Message}";
            AddLog($"Error: {ex.Message}");
            NoticeDialog.ShowNotice(this, "Error", ex.Message, NoticeKind.Error, _settings.IsDarkTheme);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            SetBusy(false, StatusText.Text);
            RefreshDriveHeader();
            UpdateSelectionSummaries();
            UpdateRamMeter();
        }
    }

    private async void QuickClearTemp_Click(object sender, RoutedEventArgs e)
    {
        await QuickClearTempAsync(fromTray: false);
    }

    private async Task QuickClearTempAsync(bool fromTray)
    {
        List<CleanupCandidate> quickItems = [];
        await RunBusyAsync("Checking temporary folders...", async (_, ct) =>
        {
            quickItems = await _cacheScanner.ScanQuickTempAsync(ct);
        });

        if (quickItems.Count == 0)
        {
            const string emptyMsg = "Temp folders are already clean.";
            StatusText.Text = emptyMsg;
            if (fromTray) _trayService.ShowNotification("Quick Clear Temp", emptyMsg);
            else NoticeDialog.ShowNotice(this, "Clear Temp Files", emptyMsg, NoticeKind.Success, _settings.IsDarkTheme);
            return;
        }

        IReadOnlyList<CleanupCandidate> approved = quickItems;
        if (!fromTray && _settings.AlwaysAskConfirmation)
        {
            var dialog = new ConfirmationDialog(quickItems, _settings.IsDarkTheme, _settings.RequireExtraCheckForSensitive) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            approved = dialog.ApprovedItems;
        }

        await ExecuteApprovedCleanupAsync(approved, async (progress, ct) =>
        {
            if (_allCacheItems.Count > 0) await ScanCachesInternalAsync(progress, ct);
        }, notifyTray: fromTray, suppressPopup: fromTray);
    }

    private async void RunAllScans_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("Running deep C: drive scan...", async (progress, ct) =>
        {
            await ScanCachesInternalAsync(progress, ct);
            await ScanOrphansInternalAsync(progress, ct);
            await ScanLargeAndOverviewInternalAsync(progress, ct);
            await ScanTreeInternalAsync(progress, ct);
            RefreshAppOverlaps();
            SaveCurrentScanReport();
            StatusText.Text = $"Deep scan complete: {_allCacheItems.Count} caches/bloat, {_allOrphanViewItems.Count} app/EXE items, {_allLargeItems.Count} large files.";
        });
        if (_settings.AutoTrimMemory) MemoryManager.TrimMemory(compactLargeObjectHeap: false);
        UpdateRamMeter();
    }

    private bool TryLoadCachedReport()
    {
        var report = ScanReportService.LoadAndPruneMissing();
        if (report is null) return false;

        _allCacheItems.Clear();
        _allCacheItems.AddRange(report.Caches);
        ApplyCacheFilter();
        UpdateCacheSummaryBanner();

        _allInstalledApps.Clear();
        _allInstalledApps.AddRange(report.InstalledApps);
        ApplyInstalledAppFilter();

        _allOrphanViewItems.Clear();
        _allOrphanViewItems.AddRange(report.OrphansAndExes);
        ApplyOrphanFilter();

        _allLargeItems.Clear();
        _allLargeItems.AddRange(report.LargeItems);
        ApplyLargeFilter();

        _overviewItems.ReplaceAll(report.OverviewItems);
        _appOverlaps.ReplaceAll(report.AppOverlaps);

        UpdateOverviewCards();
        UpdateSelectionSummaries();
        UpdateCachedReportStatus();

        var localTime = report.SavedAtUtc.ToLocalTime();
        StatusText.Text = $"Loaded cached scan report ({localTime:yyyy-MM-dd HH:mm}, low-RAM startup). Click 'Scan C: Drive' anytime to refresh.";
        AddLog($"Loaded cached scan report from {localTime:yyyy-MM-dd HH:mm} ({_allCacheItems.Count} caches, {_allOrphanViewItems.Count} app items, {_allLargeItems.Count} large files).");
        return true;
    }

    private void SaveCurrentScanReport()
    {
        var report = new CachedScanReport
        {
            SavedAtUtc = DateTime.UtcNow,
            Caches = [.. _allCacheItems],
            InstalledApps = [.. _allInstalledApps],
            OrphansAndExes = [.. _allOrphanViewItems],
            LargeItems = [.. _allLargeItems],
            OverviewItems = [.. _overviewItems],
            AppOverlaps = [.. _appOverlaps]
        };
        ScanReportService.Save(report);
        UpdateCachedReportStatus();
    }

    private void UpdateCachedReportStatus()
    {
        if (CachedReportStatusText is not null)
        {
            CachedReportStatusText.Text = ScanReportService.GetReportSummary();
        }
    }

    private void ClearReportCache_Click(object sender, RoutedEventArgs e)
    {
        ScanReportService.Clear();
        UpdateCachedReportStatus();
        StatusText.Text = "Saved scan report cleared. Next startup or Scan will create a fresh report.";
        AddLog("Cleared saved startup scan report.");
    }

    private async void ScanTree_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("Scanning full C: folder tree...", async (progress, ct) =>
        {
            await ScanTreeInternalAsync(progress, ct);
        });
    }

    private async Task ScanTreeInternalAsync(IProgress<string> progress, CancellationToken ct)
    {
        _treeRoots.Clear();
        _fullTreeRoot = null;
        var knownPaths = _allCacheItems.Select(c => c.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var report = await _treeScanner.ScanFullTreeAsync(@"C:\", knownPaths, progress, ct);

        _fullTreeRoot = report.RootNode;
        ApplyTreeFilter();

        var (bloatBytes, aiSdkBytes, osBytes, bloatFolders) = DriveTreeScannerService.SummarizeTree(report.RootNode);
        TreeAnalysisBreakdownText.Text = $"Bloat: {FileSystemHelper.FormatBytes(bloatBytes)} ({bloatFolders}) · AI/SDK: {FileSystemHelper.FormatBytes(aiSdkBytes)} · OS: {FileSystemHelper.FormatBytes(osBytes)}";

        int addedDynamic = 0;
        foreach (var bloat in report.DynamicBloatItems)
        {
            if (knownPaths.Add(bloat.Path))
            {
                _allCacheItems.Add(bloat);
                addedDynamic++;
            }
        }

        if (addedDynamic > 0)
        {
            ApplyCacheFilter();
            UpdateCacheSummaryBanner();
        }

        TreeSummaryText.Text = $"Scanned C:\\ tree ({FileSystemHelper.FormatBytes(report.RootNode.SizeBytes)} across {report.RootNode.FileCount:N0} files; {report.DynamicBloatItems.Count} deep bloat folder(s) flagged).";
        StatusText.Text = $"Drive Tree ready ({report.DynamicBloatItems.Count} deep-scan bloat item(s) found).";
        AddLog($"Deep C: tree scan complete: {report.RootNode.FileCount:N0} files, {addedDynamic} additional bloat folders detected.");
    }

    private void TreeFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton rb || rb.Tag is null) return;
        _treeFilter = rb.Tag.ToString() ?? "All";
        ApplyTreeFilter();
    }

    private void TreeSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyTreeFilter();
    }

    private void ApplyTreeFilter()
    {
        _treeRoots.Clear();
        if (_fullTreeRoot is null) return;

        var query = TreeSearchBox?.Text?.Trim() ?? string.Empty;
        if (_treeFilter == "All" && string.IsNullOrEmpty(query))
        {
            _treeRoots.Add(_fullTreeRoot);
            return;
        }

        var filtered = FilterTreeNode(_fullTreeRoot, _treeFilter, query, depth: 0);
        if (filtered is not null) _treeRoots.Add(filtered);
    }

    private static DriveTreeNode? FilterTreeNode(DriveTreeNode source, string filter, string query, int depth)
    {
        bool queryMatch = string.IsNullOrEmpty(query) ||
                          source.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                          source.FullPath.Contains(query, StringComparison.OrdinalIgnoreCase);

        bool tagMatch = filter switch
        {
            "Bloat" => source.CategoryTag is "Build Bloat" or "Safe Cache" or "Build / Dependencies" or "Scratch / Cache",
            "AiSdk" => source.CategoryTag is "AI / Models" or "IDE / SDK",
            "User" => source.CategoryTag is "Downloads" or "Media & Docs",
            "Heavy" => source.IsFolder && source.SizeBytes >= 1024L * 1024 * 1024,
            _ => true
        };

        var keptChildren = new List<DriveTreeNode>();
        foreach (var child in source.Children)
        {
            var kept = FilterTreeNode(child, filter, query, depth + 1);
            if (kept is not null) keptChildren.Add(kept);
        }

        bool directMatch = depth > 0 && queryMatch && tagMatch;
        if (depth > 0 && !directMatch && keptChildren.Count == 0) return null;

        var copy = new DriveTreeNode
        {
            Name = source.Name,
            FullPath = source.FullPath,
            SizeBytes = source.SizeBytes,
            FileCount = source.FileCount,
            LastModified = source.LastModified,
            CategoryTag = source.CategoryTag,
            PercentOfParent = source.PercentOfParent,
            IsVirtualMount = source.IsVirtualMount,
            IsSystemProtected = source.IsSystemProtected,
            IsFolder = source.IsFolder,
            IsExpanded = depth == 0 || keptChildren.Count > 0
        };
        foreach (var c in keptChildren) copy.Children.Add(c);
        return copy;
    }

    private void RefreshAppOverlaps()
    {
        var overlaps = DriveTreeScannerService.DetectOverlappingAppsAndTools();
        _appOverlaps.ReplaceAll(overlaps);
    }

    private void ExpandTreeTop_Click(object sender, RoutedEventArgs e)
    {
        foreach (var root in _treeRoots)
        {
            root.IsExpanded = true;
            foreach (var child in root.Children) child.IsExpanded = true;
        }
    }

    private void ExpandTreeHeavy_Click(object sender, RoutedEventArgs e)
    {
        const long minHeavyBytes = 100L * 1024 * 1024;
        foreach (var root in _treeRoots)
        {
            ExpandHeavyRecursive(root, minHeavyBytes, depth: 0, maxDepth: 4);
        }
    }

    private static void ExpandHeavyRecursive(DriveTreeNode node, long minBytes, int depth, int maxDepth)
    {
        if (depth >= maxDepth)
        {
            node.IsExpanded = false;
            return;
        }

        bool hasHeavyChild = node.Children.Any(c => c.IsFolder && c.SizeBytes >= minBytes);
        node.IsExpanded = depth == 0 || (node.SizeBytes >= minBytes && hasHeavyChild);
        if (!node.IsExpanded) return;

        foreach (var child in node.Children)
        {
            if (child.IsFolder && child.SizeBytes >= minBytes)
            {
                ExpandHeavyRecursive(child, minBytes, depth + 1, maxDepth);
            }
            else
            {
                child.IsExpanded = false;
            }
        }
    }

    private void CollapseTreeAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var root in _treeRoots) CollapseRecursive(root);
    }

    private static void CollapseRecursive(DriveTreeNode node)
    {
        node.IsExpanded = false;
        foreach (var c in node.Children) CollapseRecursive(c);
    }

    private void DriveTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is not DriveTreeNode node) return;
        _lastSelectedExplorerPath = node.FullPath;
        TreeDetailText.Text = $"{node.FullPath}  ({node.SizeDisplay}, {node.FileCount:N0} files) — {node.CategoryTag}";
        CleanTreeFolderButton.IsEnabled = node.IsFolder && !node.IsVirtualMount && !node.IsSystemProtected && Directory.Exists(node.FullPath);
    }

    private async void CleanSelectedTreeNode_Click(object sender, RoutedEventArgs e)
    {
        if (DriveTree.SelectedItem is not DriveTreeNode node || !node.IsFolder || node.IsVirtualMount || node.IsSystemProtected)
            return;

        var candidate = new CleanupCandidate
        {
            IsSelected = true,
            Category = $"Drive Tree ({node.CategoryTag})",
            Name = node.Name,
            Description = $"Folder from C: tree ({node.SizeDisplay})",
            SuggestionNote = $"Contains {node.FileCount:N0} files (last modified {node.ModifiedDisplay}). Verify before deleting.",
            Path = node.FullPath,
            SizeBytes = node.SizeBytes,
            FileCount = node.FileCount,
            LastModified = node.LastModified,
            Safety = SafetyLevel.Sensitive,
            Mode = CleanMode.DeleteFolder
        };

        if (_settings.AlwaysAskConfirmation || _settings.RequireExtraCheckForSensitive)
        {
            var dialog = new ConfirmationDialog([candidate], _settings.IsDarkTheme, _settings.RequireExtraCheckForSensitive) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            await ExecuteApprovedCleanupAsync(dialog.ApprovedItems, ScanTreeInternalAsync);
        }
        else
        {
            await ExecuteApprovedCleanupAsync([candidate], ScanTreeInternalAsync);
        }
    }

    private async void ScanOverviewOnly_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("Measuring C: folders...", async (progress, ct) =>
        {
            var overview = await _largeScanner.ScanDriveOverviewAsync(progress, ct);
            _overviewItems.ReplaceAll(overview);
            StatusText.Text = "Folder breakdown updated.";
        });
    }

    private async void ScanCaches_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("Scanning junk and caches...", async (progress, ct) =>
        {
            await ScanCachesInternalAsync(progress, ct);
        });
    }

    private async Task ScanCachesInternalAsync(IProgress<string> progress, CancellationToken ct)
    {
        var items = await _cacheScanner.ScanAsync(progress, _settings, ct);
        _allCacheItems.Clear();
        _allCacheItems.AddRange(items);
        ApplyCacheFilter();
        UpdateCacheSummaryBanner();

        var totalBytes = items.Sum(i => i.SizeBytes);
        StatusText.Text = $"Junk & Caches: {items.Count} item(s) ({FileSystemHelper.FormatBytes(totalBytes)}).";
        AddLog($"Scanned Junk & Caches: {items.Count} item(s) ({FileSystemHelper.FormatBytes(totalBytes)}).");
    }

    private void CacheFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton rb || rb.Tag is null) return;
        _cacheFilter = rb.Tag.ToString() ?? "All";
        ApplyCacheFilter();
    }

    private void ApplyCacheFilter()
    {
        var query = CacheSearchBox?.Text?.Trim() ?? string.Empty;
        var filtered = _allCacheItems.Where(item =>
        {
            bool catOk = _cacheFilter switch
            {
                "Temp" => item.Safety == SafetyLevel.ZeroRisk || item.Category.Contains("Temp", StringComparison.OrdinalIgnoreCase) || item.Category.Contains("Updater", StringComparison.OrdinalIgnoreCase),
                "BrowserGpu" => item.Category.Contains("Browser", StringComparison.OrdinalIgnoreCase) || item.Category.Contains("GPU", StringComparison.OrdinalIgnoreCase),
                "Dev" => item.Category.Contains("Dev", StringComparison.OrdinalIgnoreCase) || item.Category.Contains("IDE", StringComparison.OrdinalIgnoreCase) || item.Category.Contains("Build", StringComparison.OrdinalIgnoreCase),
                "Optional" => item.Category.Contains("Optional", StringComparison.OrdinalIgnoreCase) || item.Category.Contains("Recycle", StringComparison.OrdinalIgnoreCase) || item.Category.Contains("Deep Scan", StringComparison.OrdinalIgnoreCase),
                _ => true
            };
            if (!catOk) return false;
            if (string.IsNullOrEmpty(query)) return true;

            return item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                   || item.Category.Contains(query, StringComparison.OrdinalIgnoreCase)
                   || item.Path.Contains(query, StringComparison.OrdinalIgnoreCase)
                   || item.SuggestionNote.Contains(query, StringComparison.OrdinalIgnoreCase);
        }).ToList();

        _cacheItems.ReplaceAll(filtered);
        if (CacheSummaryChip is not null)
        {
            CacheSummaryChip.Text = $"{_allCacheItems.Count} items ({FileSystemHelper.FormatBytes(_allCacheItems.Sum(i => i.SizeBytes))})";
        }
        UpdateSelectionSummaries();
    }

    private void CacheSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyCacheFilter();
    }

    private void UpdateCacheSummaryBanner()
    {
        var totalBytes = _allCacheItems.Sum(i => i.SizeBytes);
        var zeroRiskBytes = _allCacheItems.Where(i => i.Safety == SafetyLevel.ZeroRisk).Sum(i => i.SizeBytes);
        var devBytes = _allCacheItems.Where(i => i.Category.Contains("Dev", StringComparison.OrdinalIgnoreCase) || i.Category.Contains("IDE", StringComparison.OrdinalIgnoreCase) || i.Category.Contains("Build", StringComparison.OrdinalIgnoreCase)).Sum(i => i.SizeBytes);
        var gpuBrowserBytes = _allCacheItems.Where(i => i.Category.Contains("Browser", StringComparison.OrdinalIgnoreCase) || i.Category.Contains("GPU", StringComparison.OrdinalIgnoreCase)).Sum(i => i.SizeBytes);
        CacheSummaryText.Text = $"{_allCacheItems.Count} item(s) ({FileSystemHelper.FormatBytes(totalBytes)}) — Safe Temp: {FileSystemHelper.FormatBytes(zeroRiskBytes)} · Browser/GPU: {FileSystemHelper.FormatBytes(gpuBrowserBytes)} · Dev/IDE: {FileSystemHelper.FormatBytes(devBytes)}.";
    }

    private async void ScanOrphans_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("Checking leftover app folders...", async (progress, ct) =>
        {
            await ScanOrphansInternalAsync(progress, ct);
        });
    }

    private async Task ScanOrphansInternalAsync(IProgress<string> progress, CancellationToken ct)
    {
        var audit = await _orphanDetector.DetectWithInstalledAppsAsync(progress, ct);
        progress.Report("Matching downloaded .exe/.msi installers against installed apps...");
        var matchedExes = UninstalledAppDetector.FindDownloadedInstallersMatchingInstalled(audit.InstalledApps, ct);

        progress.Report("Checking extra app updaters, caches & older builds...");
        var cacheSource = _allCacheItems.Count > 0
            ? _allCacheItems.ToList()
            : await _cacheScanner.ScanAsync(progress, _settings, ct);

        var seenPaths = new HashSet<string>(
            audit.OrphanedFolders.Select(o => o.Path).Concat(matchedExes.Select(m => m.Path)),
            StringComparer.OrdinalIgnoreCase);

        var extraItems = new List<CleanupCandidate>();
        foreach (var item in cacheSource)
        {
            bool isAppExtra = item.Safety != SafetyLevel.ZeroRisk
                              || item.Name.Contains("updater", StringComparison.OrdinalIgnoreCase)
                              || item.Category.Contains("IDE", StringComparison.OrdinalIgnoreCase)
                              || item.Category.Contains("App", StringComparison.OrdinalIgnoreCase);
            if (!isAppExtra || !seenPaths.Add(item.Path)) continue;

            extraItems.Add(new CleanupCandidate
            {
                IsSelected = false,
                Category = "Extra App Clean",
                Name = item.Name,
                Description = item.Description,
                SuggestionNote = string.IsNullOrWhiteSpace(item.SuggestionNote) ? $"From {item.Category}." : item.SuggestionNote,
                Path = item.Path,
                SizeBytes = item.SizeBytes,
                FileCount = item.FileCount,
                LastModified = item.LastModified,
                Safety = item.Safety,
                Mode = item.Mode,
                RequiresAdmin = item.RequiresAdmin
            });
        }

        _allInstalledApps.Clear();
        _allInstalledApps.AddRange(audit.InstalledApps);
        ApplyInstalledAppFilter();

        _allOrphanViewItems.Clear();
        _allOrphanViewItems.AddRange(audit.OrphanedFolders);
        _allOrphanViewItems.AddRange(matchedExes);
        _allOrphanViewItems.AddRange(extraItems);
        ApplyOrphanFilter();

        var totalBytes = _allOrphanViewItems.Sum(i => i.SizeBytes);
        OrphanSummaryText.Text = $"{audit.InstalledApps.Count} apps · {audit.OrphanedFolders.Count} leftover · {matchedExes.Count} setups · {extraItems.Count} caches";
        StatusText.Text = $"Apps & Leftovers: {audit.InstalledApps.Count} installed, {_allOrphanViewItems.Count} cleanup candidate(s) ({FileSystemHelper.FormatBytes(totalBytes)}).";
        AddLog($"Scanned Apps & EXEs: {audit.InstalledApps.Count} installed, {audit.OrphanedFolders.Count} leftover(s), {matchedExes.Count} setup EXE(s), {extraItems.Count} extra item(s).");
    }

    private void ApplyInstalledAppFilter()
    {
        var query = InstalledAppSearchBox?.Text?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrEmpty(query)
            ? _allInstalledApps
            : _allInstalledApps.Where(app =>
                app.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                app.Publisher.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                app.Source.Contains(query, StringComparison.OrdinalIgnoreCase));

        _installedApps.ReplaceAll(filtered);
        InstalledAppsCountText.Text = $"{_installedApps.Count} apps";
    }

    private void ApplyOrphanFilter()
    {
        var query = OrphanSearchBox?.Text?.Trim() ?? string.Empty;
        var filtered = _allOrphanViewItems.Where(item =>
        {
            bool catOk = _orphanFilter switch
            {
                "Leftover" => item.Category.StartsWith("Leftover", StringComparison.OrdinalIgnoreCase),
                "Setup" => item.Category.StartsWith("Setup EXE", StringComparison.OrdinalIgnoreCase),
                "Extra" => item.Category.StartsWith("Extra App", StringComparison.OrdinalIgnoreCase),
                _ => true
            };
            if (!catOk) return false;
            if (string.IsNullOrEmpty(query)) return true;

            return item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                   || item.Category.Contains(query, StringComparison.OrdinalIgnoreCase)
                   || item.Path.Contains(query, StringComparison.OrdinalIgnoreCase)
                   || item.SuggestionNote.Contains(query, StringComparison.OrdinalIgnoreCase);
        }).ToList();

        _orphanItems.ReplaceAll(filtered);
        if (OrphanCleanupCountText is not null)
        {
            var shownBytes = filtered.Sum(i => i.SizeBytes);
            OrphanCleanupCountText.Text = $"{filtered.Count} items ({FileSystemHelper.FormatBytes(shownBytes)})";
        }
        UpdateSelectionSummaries();
    }

    private void OrphanSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyOrphanFilter();
    }

    private void OrphanFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton rb || rb.Tag is null) return;
        _orphanFilter = rb.Tag.ToString() ?? "All";
        ApplyOrphanFilter();
    }

    private void InstalledAppSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyInstalledAppFilter();
    }

    private void InstalledAppsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (InstalledAppsGrid.SelectedItem is not InstalledAppInfo app)
        {
            InstalledAppSelectedText.Text = "Select an installed app to uninstall or open folder.";
            OpenInstalledLocationButton.IsEnabled = false;
            UninstallSelectedAppButton.IsEnabled = false;
            return;
        }

        var cleanLoc = app.Location.Trim('"');
        bool hasDir = cleanLoc != "—" && Directory.Exists(cleanLoc);
        if (hasDir) _lastSelectedExplorerPath = cleanLoc;

        OpenInstalledLocationButton.IsEnabled = hasDir;
        bool hasUninstallCmd = !string.IsNullOrWhiteSpace(app.UninstallCommand);
        bool isStoreApp = app.Source.Equals("Store App", StringComparison.OrdinalIgnoreCase);

        UninstallSelectedAppButton.IsEnabled = hasUninstallCmd || isStoreApp;
        UninstallSelectedAppButton.Content = hasUninstallCmd ? "Uninstall App..." : (isStoreApp ? "Uninstall via Settings" : "Uninstall App...");
        InstalledAppSelectedText.Text = hasDir ? $"{app.Name} — {cleanLoc}" : $"{app.Name} ({app.Source})";
    }

    private void OpenInstalledAppLocation_Click(object sender, RoutedEventArgs e)
    {
        if (InstalledAppsGrid.SelectedItem is not InstalledAppInfo app) return;
        var cleanLoc = app.Location.Trim('"');
        if (Directory.Exists(cleanLoc))
        {
            try { Process.Start("explorer.exe", $"\"{cleanLoc}\""); } catch { /* ignore */ }
        }
    }

    private async void UninstallSelectedApp_Click(object sender, RoutedEventArgs e)
    {
        if (InstalledAppsGrid.SelectedItem is not InstalledAppInfo app) return;

        bool isStoreApp = app.Source.Equals("Store App", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(app.UninstallCommand) && !isStoreApp)
        {
            NoticeDialog.ShowNotice(this, "Uninstaller Unavailable", $"No registered uninstaller was found for {app.Name}.", NoticeKind.Warning, _settings.IsDarkTheme);
            return;
        }

        List<CleanupCandidate> preResidues = [];
        try
        {
            preResidues = await Task.Run(() => UninstalledAppDetector.FindRelatedAppResidues(app, includeInstallLocationIfExists: false));
        }
        catch
        {
            // Continue smoothly if pre-scan hits restricted dirs.
        }

        var dialog = new UninstallConfirmDialog(app, preResidues, _settings.IsDarkTheme) { Owner = this };
        if (dialog.ShowDialog() != true) return;

        bool uninstallLaunched = false;
        try
        {
            if (isStoreApp && string.IsNullOrWhiteSpace(app.UninstallCommand))
            {
                AddLog($"Uninstalling Store app {app.Name} via Appx...");
                StatusText.Text = $"Uninstalling {app.Name}...";
                var psExit = await Task.Run(() =>
                {
                    using var ps = Process.Start(new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = $"-NoProfile -NonInteractive -Command \"Get-AppxPackage -Name '{app.Name.Replace("'", "''")}' | Remove-AppxPackage\"",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                    ps?.WaitForExit();
                    return ps?.ExitCode ?? -1;
                });

                if (psExit != 0)
                {
                    Process.Start(new ProcessStartInfo { FileName = "ms-settings:appsfeatures", UseShellExecute = true });
                    StatusText.Text = $"Opened Windows Apps & Features for {app.Name}.";
                }
                else
                {
                    uninstallLaunched = true;
                }
            }
            else
            {
                var (exePath, args) = UninstalledAppDetector.ParseAndNormalizeUninstallCommand(app.UninstallCommand);
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    NoticeDialog.ShowNotice(this, "Uninstaller Unavailable", $"Could not parse uninstall command for {app.Name}.", NoticeKind.Warning, _settings.IsDarkTheme);
                    return;
                }

                AddLog($"Launching uninstaller for {app.Name}: {exePath} {args}");
                StatusText.Text = $"Uninstalling {app.Name}...";
                Process? proc = null;
                try
                {
                    proc = Process.Start(new ProcessStartInfo
                    {
                        FileName = exePath,
                        Arguments = args,
                        UseShellExecute = true
                    });
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == 740) // ERROR_ELEVATION_REQUIRED
                {
                    proc = Process.Start(new ProcessStartInfo
                    {
                        FileName = exePath,
                        Arguments = args,
                        UseShellExecute = true,
                        Verb = "runas"
                    });
                }

                if (proc is not null)
                {
                    using (proc)
                    {
                        await proc.WaitForExitAsync();
                    }
                    await Task.Delay(600);
                    uninstallLaunched = true;
                }
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // UAC cancelled
        {
            NoticeDialog.ShowNotice(this, "Uninstall Cancelled", $"Administrator elevation for {app.Name} was cancelled.", NoticeKind.Warning, _settings.IsDarkTheme);
            return;
        }
        catch (Exception ex)
        {
            NoticeDialog.ShowNotice(this, "Uninstall Failed", $"Could not launch uninstaller for {app.Name}:\n{ex.Message}", NoticeKind.Error, _settings.IsDarkTheme);
            return;
        }

        if (!uninstallLaunched) return;

        await RunBusyAsync($"Refreshing apps & scanning leftovers for {app.Name}...", async (progress, ct) =>
        {
            await ScanOrphansInternalAsync(progress, ct);
        });

        if (!dialog.CleanLeftoversAfterUninstall) return;

        var postResidues = await Task.Run(() => UninstalledAppDetector.FindRelatedAppResidues(app, includeInstallLocationIfExists: true));
        if (postResidues.Count == 0)
        {
            StatusText.Text = $"{app.Name} uninstalled cleanly with no leftover files detected.";
            AddLog($"Uninstalled {app.Name} cleanly (no leftover files found).");
            return;
        }

        var confirmClean = new ConfirmationDialog(postResidues, _settings.IsDarkTheme, _settings.RequireExtraCheckForSensitive) { Owner = this };
        if (confirmClean.ShowDialog() != true || confirmClean.ApprovedItems.Count == 0) return;

        await ExecuteApprovedCleanupAsync(confirmClean.ApprovedItems, ScanOrphansInternalAsync);
    }

    private async void ScanLargeAndOverview_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("Scanning large files and C: folders...", async (progress, ct) =>
        {
            await ScanLargeAndOverviewInternalAsync(progress, ct);
        });
    }

    private async Task ScanLargeAndOverviewInternalAsync(IProgress<string> progress, CancellationToken ct)
    {
        var large = await _largeScanner.ScanLargeUserItemsAsync(progress, _settings, ct);
        _allLargeItems.Clear();
        _allLargeItems.AddRange(large);
        ApplyLargeFilter();

        var overview = await _largeScanner.ScanDriveOverviewAsync(progress, ct);
        _overviewItems.ReplaceAll(overview);

        var totalBytes = large.Sum(i => i.SizeBytes);
        StatusText.Text = $"Large Files: {large.Count} item(s) across C: ({FileSystemHelper.FormatBytes(totalBytes)}).";
        AddLog($"Scanned Large Files across C:: {large.Count} item(s) ({FileSystemHelper.FormatBytes(totalBytes)}).");
    }

    private void ApplyLargeFilter()
    {
        var query = LargeSearchBox?.Text?.Trim() ?? string.Empty;
        var filtered = _allLargeItems.Where(item =>
        {
            bool catOk = _largeFilter switch
            {
                "AiModels" => item.Category.Contains("AI Model", StringComparison.OrdinalIgnoreCase),
                "System" => item.Category.Contains("AI Model", StringComparison.OrdinalIgnoreCase)
                            || item.Category.Contains("Android", StringComparison.OrdinalIgnoreCase)
                            || item.Category.Contains("Driver", StringComparison.OrdinalIgnoreCase)
                            || item.Category.Contains("System", StringComparison.OrdinalIgnoreCase)
                            || item.Category.Contains("Logs", StringComparison.OrdinalIgnoreCase),
                "Installer" => item.Category.Contains("Installer", StringComparison.OrdinalIgnoreCase)
                               || item.Category.Contains("Disc Image", StringComparison.OrdinalIgnoreCase),
                "Personal" => item.Category.Contains("Video", StringComparison.OrdinalIgnoreCase)
                              || item.Category.Contains("Other", StringComparison.OrdinalIgnoreCase),
                _ => true
            };
            if (!catOk) return false;
            if (string.IsNullOrEmpty(query)) return true;

            return item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                   || item.Category.Contains(query, StringComparison.OrdinalIgnoreCase)
                   || item.Path.Contains(query, StringComparison.OrdinalIgnoreCase)
                   || item.SuggestionNote.Contains(query, StringComparison.OrdinalIgnoreCase);
        }).ToList();

        _largeItems.ReplaceAll(filtered);
        if (LargeSummaryChip is not null)
        {
            var allBytes = _allLargeItems.Sum(i => i.SizeBytes);
            var aiItems = _allLargeItems.Where(i => i.Category.Contains("AI Model", StringComparison.OrdinalIgnoreCase)).ToList();
            var aiBytes = aiItems.Sum(i => i.SizeBytes);
            LargeSummaryChip.Text = aiItems.Count > 0
                ? $"{_allLargeItems.Count} files ({FileSystemHelper.FormatBytes(allBytes)}) · AI Models: {aiItems.Count} ({FileSystemHelper.FormatBytes(aiBytes)})"
                : $"{_allLargeItems.Count} files ({FileSystemHelper.FormatBytes(allBytes)})";
        }
        UpdateSelectionSummaries();
    }

    private void LargeSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyLargeFilter();
    }

    private void LargeFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton rb || rb.Tag is null) return;
        _largeFilter = rb.Tag.ToString() ?? "All";
        ApplyLargeFilter();
    }

    private async void ScanDuplicates_Click(object sender, RoutedEventArgs e)
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots = new List<string>();
        if (DupDownloadsCheck.IsChecked == true) roots.Add(Path.Combine(userProfile, "Downloads"));
        if (DupDocumentsCheck.IsChecked == true) roots.Add(Path.Combine(userProfile, "Documents"));
        if (DupDesktopCheck.IsChecked == true) roots.Add(Path.Combine(userProfile, "Desktop"));
        if (DupPicturesCheck.IsChecked == true) roots.Add(Path.Combine(userProfile, "Pictures"));
        if (DupVideosCheck.IsChecked == true) roots.Add(Path.Combine(userProfile, "Videos"));

        if (roots.Count == 0)
        {
            NoticeDialog.ShowNotice(this, "No Folder Selected", "Select at least one folder to scan.", NoticeKind.Warning, _settings.IsDarkTheme);
            return;
        }

        long minBytes = Math.Max(1, _settings.DuplicateMinSizeMb) * 1024L * 1024L;
        bool includeBuild = _settings.IncludeBuildFoldersInDuplicates;

        await RunBusyAsync($"Scanning duplicates (>= {_settings.DuplicateMinSizeMb} MB)...", async (progress, ct) =>
        {
            var groups = await _duplicateFinder.FindDuplicatesAsync(roots, minBytes, includeBuild, progress, ct);
            _duplicateGroups.Clear();
            _duplicateGroups.AddRange(groups);
            _duplicateItems.ReplaceAll(groups.SelectMany(g => g.Files));

            RefreshAppOverlaps();

            var wasted = groups.Sum(g => g.WastedBytes);
            DupSummaryChip.Text = $"{groups.Count} groups ({FileSystemHelper.FormatBytes(wasted)})";
            DuplicateSummaryBanner.Text = groups.Count == 0
                ? $"No duplicate files >= {_settings.DuplicateMinSizeMb} MB found. ({_appOverlaps.Count} app/SDK overlap(s) listed below.)"
                : $"{groups.Count} duplicate file group(s) ({FileSystemHelper.FormatBytes(wasted)} extra) + {_appOverlaps.Count} app/SDK overlap(s).";
            StatusText.Text = $"Duplicates: {groups.Count} group(s) ({FileSystemHelper.FormatBytes(wasted)}).";
            AddLog($"Duplicate scan: {groups.Count} group(s) ({FileSystemHelper.FormatBytes(wasted)}).");
        });
    }

    private void ItemCheck_Click(object sender, RoutedEventArgs e) => UpdateSelectionSummaries();

    private void DataGridRow_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGridRow row) return;

        // Avoid double-toggling when clicking directly on an interactive CheckBox or Button.
        DependencyObject? cur = e.OriginalSource as DependencyObject;
        while (cur is not null && !ReferenceEquals(cur, row))
        {
            if (cur is CheckBox or ButtonBase) return;
            cur = VisualTreeHelper.GetParent(cur);
        }

        if (row.Item is CleanupCandidate candidate)
        {
            candidate.IsSelected = !candidate.IsSelected;
            UpdateSelectionSummaries();
        }
        else if (row.Item is DuplicateFileItem dup)
        {
            dup.IsSelected = !dup.IsSelected;
            UpdateSelectionSummaries();
        }
    }

    private void CandidateGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not DataGrid grid || grid.SelectedItem is not CleanupCandidate item) return;
        _lastSelectedExplorerPath = item.Path;
        var text = $"{item.Path}  —  {item.SuggestionNote}";

        if (ReferenceEquals(grid, CacheGrid)) SelectedDetailText.Text = text;
        else if (ReferenceEquals(grid, OrphanGrid)) OrphanDetailText.Text = text;
        else if (ReferenceEquals(grid, LargeFilesGrid)) LargeDetailText.Text = text;
    }

    private void DuplicateGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DuplicateGrid.SelectedItem is not DuplicateFileItem item) return;
        _lastSelectedExplorerPath = item.FullPath;
        DupDetailText.Text = item.FullPath;
    }

    private void OpenSelectedFolder_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_lastSelectedExplorerPath)) return;
        try
        {
            if (File.Exists(_lastSelectedExplorerPath))
                Process.Start("explorer.exe", $"/select,\"{_lastSelectedExplorerPath}\"");
            else if (Directory.Exists(_lastSelectedExplorerPath))
                Process.Start("explorer.exe", $"\"{_lastSelectedExplorerPath}\"");
        }
        catch
        {
            // Ignore shell launch error.
        }
    }

    private void SelectZeroRisk_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _allCacheItems) item.IsSelected = item.Safety == SafetyLevel.ZeroRisk;
        UpdateSelectionSummaries();
    }

    private void SelectAllCaches_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _cacheItems) item.IsSelected = true;
        UpdateSelectionSummaries();
    }

    private void ClearCachesSelection_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _allCacheItems) item.IsSelected = false;
        UpdateSelectionSummaries();
    }

    private void SelectAllOrphans_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _orphanItems) item.IsSelected = true;
        UpdateSelectionSummaries();
    }

    private void ClearOrphansSelection_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _allOrphanViewItems) item.IsSelected = false;
        UpdateSelectionSummaries();
    }

    private void SelectAllLarge_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _largeItems) item.IsSelected = true;
        UpdateSelectionSummaries();
    }

    private void ClearLargeSelection_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _allLargeItems) item.IsSelected = false;
        UpdateSelectionSummaries();
    }

    private void SelectAllDuplicates_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _duplicateItems) item.IsSelected = true;
        UpdateSelectionSummaries();
    }

    private void KeepNewestDuplicates_Click(object sender, RoutedEventArgs e)
    {
        foreach (var group in _duplicateGroups)
        {
            var ordered = group.Files.OrderByDescending(f => f.LastWriteTime).ToList();
            for (int i = 0; i < ordered.Count; i++) ordered[i].IsSelected = i > 0;
        }
        UpdateSelectionSummaries();
    }

    private void KeepOldestDuplicates_Click(object sender, RoutedEventArgs e)
    {
        foreach (var group in _duplicateGroups)
        {
            var ordered = group.Files.OrderBy(f => f.LastWriteTime).ToList();
            for (int i = 0; i < ordered.Count; i++) ordered[i].IsSelected = i > 0;
        }
        UpdateSelectionSummaries();
    }

    private async void CleanCaches_Click(object sender, RoutedEventArgs e)
        => await ReviewAndCleanCandidatesAsync(_allCacheItems, ScanCachesInternalAsync);

    private async void CleanOrphans_Click(object sender, RoutedEventArgs e)
        => await ReviewAndCleanCandidatesAsync(_allOrphanViewItems, ScanOrphansInternalAsync);

    private async void CleanLarge_Click(object sender, RoutedEventArgs e)
        => await ReviewAndCleanCandidatesAsync(_allLargeItems, ScanLargeAndOverviewInternalAsync);

    private async void CleanDuplicates_Click(object sender, RoutedEventArgs e)
    {
        var selected = _duplicateItems.Where(d => d.IsSelected).Select(d => new CleanupCandidate
        {
            IsSelected = true,
            Category = $"Duplicate ({d.GroupId})",
            Name = d.FileName,
            Description = $"Duplicate file ({d.SizeDisplay})",
            SuggestionNote = $"Exact SHA-256 match ({d.Sha256Short}...). Keep at least one copy unchecked.",
            Path = d.FullPath,
            SizeBytes = d.SizeBytes,
            FileCount = 1,
            LastModified = d.LastWriteTime,
            Safety = SafetyLevel.Duplicate,
            Mode = CleanMode.DeleteFile
        }).ToList();

        if (selected.Count == 0)
        {
            NoticeDialog.ShowNotice(this, "Nothing Selected", "Select at least one duplicate file.", NoticeKind.Info, _settings.IsDarkTheme);
            return;
        }

        IReadOnlyList<CleanupCandidate> approved = selected;
        if (_settings.AlwaysAskConfirmation)
        {
            var dialog = new ConfirmationDialog(selected, _settings.IsDarkTheme, _settings.RequireExtraCheckForSensitive) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            approved = dialog.ApprovedItems;
        }

        await ExecuteApprovedCleanupAsync(approved, (_, _) =>
        {
            foreach (var done in approved)
            {
                var match = _duplicateItems.FirstOrDefault(x => x.FullPath.Equals(done.Path, StringComparison.OrdinalIgnoreCase));
                if (match is not null && !File.Exists(match.FullPath))
                    _duplicateItems.Remove(match);
            }
            return Task.CompletedTask;
        });
    }

    private async Task ReviewAndCleanCandidatesAsync(
        IEnumerable<CleanupCandidate> source,
        Func<IProgress<string>, CancellationToken, Task> rescanAfter)
    {
        var selected = source.Where(i => i.IsSelected).ToList();
        if (selected.Count == 0)
        {
            NoticeDialog.ShowNotice(this, "Nothing Selected", "Select at least one item first.", NoticeKind.Info, _settings.IsDarkTheme);
            return;
        }

        IReadOnlyList<CleanupCandidate> approved = selected;
        if (_settings.AlwaysAskConfirmation || selected.Any(i => i.IsSensitiveOrRisky))
        {
            var dialog = new ConfirmationDialog(selected, _settings.IsDarkTheme, _settings.RequireExtraCheckForSensitive) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            approved = dialog.ApprovedItems;
        }

        await ExecuteApprovedCleanupAsync(approved, rescanAfter);
    }

    private async Task ExecuteApprovedCleanupAsync(
        IReadOnlyList<CleanupCandidate> approved,
        Func<IProgress<string>, CancellationToken, Task> afterAction,
        bool notifyTray = false,
        bool suppressPopup = false)
    {
        if (approved.Count == 0) return;

        await RunBusyAsync($"Cleaning {approved.Count} item(s)...", async (progress, ct) =>
        {
            var result = await _cleanupEngine.ExecuteAsync(approved, _settings, progress, ct);
            _sessionReclaimedBytes += result.ReclaimedBytes;
            foreach (var line in result.Logs) AddLog(line);

            await afterAction(progress, ct);
            SaveCurrentScanReport();

            var summary = $"Reclaimed {FileSystemHelper.FormatBytes(result.ReclaimedBytes)} ({result.DeletedEntries} files removed, {result.SkippedLockedEntries} locked skipped). C: free: {FileSystemHelper.FormatBytes(result.FreeBytesAfter)}.";
            StatusText.Text = summary;
            AddLog(summary);

            if (notifyTray) _trayService.ShowNotification("Temp Files Cleared", summary);
            if (!suppressPopup) NoticeDialog.ShowNotice(this, "Cleanup Complete", summary, NoticeKind.Success, _settings.IsDarkTheme);
        });
    }

    private void RestartAdmin_Click(object sender, RoutedEventArgs e)
    {
        if (FileSystemHelper.RestartAsAdmin())
        {
            _isExplicitExit = true;
            _trayService.Dispose();
            Application.Current.Shutdown();
        }
        else
        {
            NoticeDialog.ShowNotice(this, "Run as Administrator", "Elevation was cancelled.", NoticeKind.Warning, _settings.IsDarkTheme);
        }
    }

    private void CancelOperation_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();
    private void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        _allHistory.Clear();
        _historyItems.Clear();
        HistorySummaryText.Text = "0 logged event(s).";
        HistoryDetailText.Text = "History cleared.";
    }
}
