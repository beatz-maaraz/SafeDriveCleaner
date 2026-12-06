namespace SafeDriveCleaner.Models;

public sealed class AppSettings
{
    public bool IsDarkTheme { get; set; } = true;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool AutoScanOnStartup { get; set; } = true;
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public int DuplicateMinSizeMb { get; set; } = 10;
    public int LargeFileMinSizeMb { get; set; } = 50;
    public bool IncludeBuildFoldersInDuplicates { get; set; } = false;
    public bool IncludeRecycleBinInCacheScan { get; set; } = true;
    public bool KeepNewestSdkVersions { get; set; } = true;
    public bool AlwaysAskConfirmation { get; set; } = true;
    public bool RequireExtraCheckForSensitive { get; set; } = true;
    public bool SkipLockedFilesSilently { get; set; } = true;
    public bool UseCachedReportOnStartup { get; set; } = true;
    public bool AutoTrimMemory { get; set; } = true;
    public string LastUpdateCheck { get; set; } = "Never checked";
}
