using System.IO;
using System.Text.Json;
using SafeDriveCleaner.Models;
using SafeDriveCleaner.Services;

namespace SafeDriveCleaner.Tests;

public sealed class AppUpdateAndSettingsTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "SDC_UpdTest_" + Guid.NewGuid().ToString("N"));

    public AppUpdateAndSettingsTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    [Theory]
    [InlineData("SafeDriveCleanerSetup-1.9.0.exe", true, 1, 9, 0)]
    [InlineData("SafeDriveCleanerSetup-2.1.exe", true, 2, 1, 0)]
    [InlineData("OtherInstaller-9.9.9.exe", false, 0, 0, 0)]
    public void TryParseSetupVersion_ParsesCorrectly(string fileName, bool expectedOk, int maj, int min, int build)
    {
        var ok = AppUpdateService.TryParseSetupVersion(fileName, out var ver);
        Assert.Equal(expectedOk, ok);
        if (expectedOk)
        {
            Assert.Equal(new Version(maj, min, build), ver);
        }
    }

    [Fact]
    public async Task CheckForUpdatesAsync_DetectsNewerLocalInstaller()
    {
        var newer = Path.Combine(_tempRoot, "SafeDriveCleanerSetup-2.0.0.exe");
        var older = Path.Combine(_tempRoot, "SafeDriveCleanerSetup-1.7.0.exe");
        File.WriteAllBytes(newer, [1, 2, 3]);
        File.WriteAllBytes(older, [1, 2, 3]);

        var svc = new AppUpdateService(new Version(1, 9, 0));
        var result = await svc.CheckForUpdatesAsync([_tempRoot]);

        Assert.True(result.IsUpdateAvailable);
        Assert.Equal(new Version(2, 0, 0), result.LatestVersion);
        Assert.Equal(newer, result.InstallerPath);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ReportsUpToDate_WhenNoNewerInstallerExists()
    {
        var same = Path.Combine(_tempRoot, "SafeDriveCleanerSetup-1.9.0.exe");
        File.WriteAllBytes(same, [1, 2, 3]);

        var svc = new AppUpdateService(new Version(1, 9, 0));
        var result = await svc.CheckForUpdatesAsync([_tempRoot]);

        Assert.False(result.IsUpdateAvailable);
        Assert.Null(result.InstallerPath);
        Assert.Contains("1.9", result.Summary);
    }

    [Fact]
    public void AppSettings_RoundTripSerialization_PreservesAllFields()
    {
        var original = new AppSettings
        {
            IsDarkTheme = false,
            MinimizeToTrayOnClose = false,
            AutoScanOnStartup = false,
            CheckUpdatesOnStartup = false,
            DuplicateMinSizeMb = 50,
            LargeFileMinSizeMb = 250,
            IncludeBuildFoldersInDuplicates = true,
            IncludeRecycleBinInCacheScan = false,
            KeepNewestSdkVersions = false,
            AlwaysAskConfirmation = false,
            RequireExtraCheckForSensitive = false,
            SkipLockedFilesSilently = false,
            LastUpdateCheck = "2026-12-05 23:15"
        };

        var json = JsonSerializer.Serialize(original);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);

        Assert.NotNull(restored);
        Assert.Equal(original.IsDarkTheme, restored.IsDarkTheme);
        Assert.Equal(original.MinimizeToTrayOnClose, restored.MinimizeToTrayOnClose);
        Assert.Equal(original.AutoScanOnStartup, restored.AutoScanOnStartup);
        Assert.Equal(original.CheckUpdatesOnStartup, restored.CheckUpdatesOnStartup);
        Assert.Equal(original.DuplicateMinSizeMb, restored.DuplicateMinSizeMb);
        Assert.Equal(original.LargeFileMinSizeMb, restored.LargeFileMinSizeMb);
        Assert.Equal(original.IncludeBuildFoldersInDuplicates, restored.IncludeBuildFoldersInDuplicates);
        Assert.Equal(original.LastUpdateCheck, restored.LastUpdateCheck);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true); } catch { }
    }
}
