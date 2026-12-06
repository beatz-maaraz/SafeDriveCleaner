using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;

namespace SafeDriveCleaner.Services;

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    Version CurrentVersion,
    Version LatestVersion,
    string? InstallerPath,
    string Summary,
    DateTime CheckedAt);

public sealed class AppUpdateService
{
    private static readonly Regex SetupVersionRegex = new(
        @"^SafeDriveCleanerSetup-(\d+(?:\.\d+)+)\.exe$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public Version CurrentVersion { get; }

    public AppUpdateService(Version? overrideCurrentVersion = null)
    {
        if (overrideCurrentVersion is not null)
        {
            CurrentVersion = NormalizeVersion(overrideCurrentVersion);
        }
        else
        {
            var asmVer = Assembly.GetExecutingAssembly().GetName().Version;
            CurrentVersion = asmVer is not null ? NormalizeVersion(asmVer) : new Version(1, 9, 0);
        }
    }

    public Task<UpdateCheckResult> CheckForUpdatesAsync(
        IEnumerable<string>? customSearchFolders = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var folders = customSearchFolders?.ToList() ?? GetDefaultSearchFolders();
            Version bestVersion = CurrentVersion;
            string? bestInstaller = null;

            foreach (var folder in folders)
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) continue;

                try
                {
                    foreach (var file in Directory.EnumerateFiles(folder, "SafeDriveCleanerSetup-*.exe"))
                    {
                        ct.ThrowIfCancellationRequested();
                        var name = Path.GetFileName(file);
                        if (TryParseSetupVersion(name, out var found) && found > bestVersion)
                        {
                            bestVersion = found;
                            bestInstaller = file;
                        }
                    }
                }
                catch
                {
                    // Skip unreadable directories.
                }
            }

            var now = DateTime.Now;
            if (bestInstaller is not null && bestVersion > CurrentVersion)
            {
                return new UpdateCheckResult(
                    IsUpdateAvailable: true,
                    CurrentVersion: CurrentVersion,
                    LatestVersion: bestVersion,
                    InstallerPath: bestInstaller,
                    Summary: $"Update v{FormatVersion(bestVersion)} found ({Path.GetFileName(bestInstaller)}).",
                    CheckedAt: now);
            }

            return new UpdateCheckResult(
                IsUpdateAvailable: false,
                CurrentVersion: CurrentVersion,
                LatestVersion: CurrentVersion,
                InstallerPath: null,
                Summary: $"You are on the latest version (v{FormatVersion(CurrentVersion)}).",
                CheckedAt: now);
        }, ct);
    }

    public static bool TryParseSetupVersion(string fileName, out Version version)
    {
        var match = SetupVersionRegex.Match(fileName);
        if (!match.Success)
        {
            version = new Version(0, 0, 0);
            return false;
        }

        return TryParseFlexibleVersion(match.Groups[1].Value, out version);
    }

    public static bool TryParseFlexibleVersion(string raw, out Version version)
    {
        var parts = raw.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Length > 4)
        {
            version = new Version(0, 0, 0);
            return false;
        }

        var nums = new int[3];
        for (int i = 0; i < Math.Min(3, parts.Length); i++)
        {
            if (!int.TryParse(parts[i], out nums[i]) || nums[i] < 0)
            {
                version = new Version(0, 0, 0);
                return false;
            }
        }

        version = new Version(nums[0], nums[1], nums[2]);
        return true;
    }

    public static string FormatVersion(Version v)
        => v.Build > 0 ? $"{v.Major}.{v.Minor}.{v.Build}" : $"{v.Major}.{v.Minor}";

    private static Version NormalizeVersion(Version v)
        => new(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));

    private static List<string> GetDefaultSearchFolders()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return
        [
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Path.Combine(userProfile, "Downloads"),
            AppContext.BaseDirectory
        ];
    }
}
