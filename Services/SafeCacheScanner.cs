using System.IO;
using System.Text.RegularExpressions;
using SafeDriveCleaner.Models;

namespace SafeDriveCleaner.Services;

public sealed class SafeCacheScanner
{
    private sealed record StaticTarget(
        string Category,
        string Name,
        string Description,
        string Path,
        SafetyLevel Safety,
        CleanMode Mode,
        bool DefaultSelected,
        string SuggestionNote = "",
        bool RequiresAdmin = false);

    public async Task<List<CleanupCandidate>> ScanQuickTempAsync(CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

            var quickTargets = new StaticTarget[]
            {
                new("Temp & Logs", "User Temp", "Temporary files created by installers and apps.", Path.GetTempPath().TrimEnd('\\'), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),
                new("Temp & Logs", "Windows Temp", "System temporary files (locked files are skipped).", Path.Combine(windowsDir, "Temp"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true, RequiresAdmin: true),
                new("Temp & Logs", "Local Crash Dumps", "App crash memory dumps.", Path.Combine(localApp, "CrashDumps"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),
                new("Temp & Logs", "Gradle .tmp", "Stale Gradle temporary files.", Path.Combine(userProfile, ".gradle", ".tmp"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true)
            };

            var results = new List<CleanupCandidate>();
            foreach (var target in quickTargets)
            {
                ct.ThrowIfCancellationRequested();
                if (!Directory.Exists(target.Path)) continue;

                var (bytes, files, modified) = FileSystemHelper.MeasurePath(target.Path, ct);
                if (bytes <= 0 && files == 0) continue;

                results.Add(new CleanupCandidate
                {
                    IsSelected = true,
                    Category = target.Category,
                    Name = target.Name,
                    Description = target.Description,
                    SuggestionNote = "Safe temporary files only.",
                    Path = target.Path,
                    SizeBytes = bytes,
                    FileCount = files,
                    LastModified = modified,
                    Safety = target.Safety,
                    Mode = target.Mode,
                    RequiresAdmin = target.RequiresAdmin
                });
            }
            return results;
        }, ct);
    }

    public async Task<List<CleanupCandidate>> ScanAsync(IProgress<string>? progress, AppSettings settings, CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            var results = new List<CleanupCandidate>();
            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roamingApp = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

            var targets = new List<StaticTarget>
            {
                // Zero-risk temporary files & browser HTTP caches
                new("Temp & Logs", "User Temp", "Temporary files created by installers and apps.", Path.GetTempPath().TrimEnd('\\'), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),
                new("Temp & Logs", "Windows Temp", "System temporary files (locked files are skipped).", Path.Combine(windowsDir, "Temp"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true, RequiresAdmin: true),
                new("Temp & Logs", "Local Crash Dumps", "App crash memory dumps.", Path.Combine(localApp, "CrashDumps"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),
                new("Temp & Logs", "Windows Error Reporting", "Queued/archived crash reports.", Path.Combine(programData, "Microsoft", "Windows", "WER"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),
                new("Temp & Logs", "Gradle .tmp", "Stale Gradle temporary files.", Path.Combine(userProfile, ".gradle", ".tmp"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),
                new("Browser Caches", "Chrome HTTP Cache", "Cached web images and assets.", Path.Combine(localApp, "Google", "Chrome", "User Data", "Default", "Cache"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),
                new("Browser Caches", "Chrome Code Cache", "Compiled JS/Wasm browser cache.", Path.Combine(localApp, "Google", "Chrome", "User Data", "Default", "Code Cache"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),
                new("Browser Caches", "Chrome GPU Cache", "Cached browser GPU shaders.", Path.Combine(localApp, "Google", "Chrome", "User Data", "Default", "GPUCache"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),
                new("Browser Caches", "Edge HTTP Cache", "Microsoft Edge cached web assets.", Path.Combine(localApp, "Microsoft", "Edge", "User Data", "Default", "Cache"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),
                new("Browser Caches", "Edge Code Cache", "Microsoft Edge compiled JS/Wasm cache.", Path.Combine(localApp, "Microsoft", "Edge", "User Data", "Default", "Code Cache"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),
                new("Browser Caches", "Edge GPU Cache", "Microsoft Edge GPU shader cache.", Path.Combine(localApp, "Microsoft", "Edge", "User Data", "Default", "GPUCache"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),
                new("Browser Caches", "Brave HTTP Cache", "Brave Browser cached web assets.", Path.Combine(localApp, "BraveSoftware", "Brave-Browser", "User Data", "Default", "Cache"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),
                new("GPU & Shader Caches", "DirectX Shader Cache", "Compiled DirectX shaders (rebuilds automatically).", Path.Combine(localApp, "D3DSCache"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),
                new("GPU & Shader Caches", "NVIDIA DXCache", "NVIDIA DirectX shader pipeline cache.", Path.Combine(localApp, "NVIDIA", "DXCache"), SafetyLevel.Rebuilds, CleanMode.ClearContents, false),
                new("GPU & Shader Caches", "NVIDIA GLCache", "NVIDIA OpenGL/Vulkan shader cache.", Path.Combine(localApp, "NVIDIA", "GLCache"), SafetyLevel.Rebuilds, CleanMode.ClearContents, false),
                new("GPU & Shader Caches", "AMD DirectX Cache", "AMD shader pipeline cache.", Path.Combine(localApp, "AMD", "DxCache"), SafetyLevel.Rebuilds, CleanMode.ClearContents, false),
                new("Temp & Logs", "WinGet Temp", "Windows Package Manager temporary installers.", Path.Combine(localApp, "Temp", "WinGet"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),

                // Developer & app caches that rebuild automatically
                new("Dev & App Caches", "Dart Analysis Server (.dartServer)", "Dart/Flutter IDE analysis cache (rebuilds on open).", Path.Combine(localApp, ".dartServer"), SafetyLevel.Rebuilds, CleanMode.ClearContents, true),
                new("Dev & App Caches", "VS Code Cache", "VS Code Electron renderer cache.", Path.Combine(roamingApp, "Code", "Cache"), SafetyLevel.Rebuilds, CleanMode.ClearContents, true),
                new("Dev & App Caches", "VS Code CachedData", "VS Code compiled V8 bytecode cache.", Path.Combine(roamingApp, "Code", "CachedData"), SafetyLevel.Rebuilds, CleanMode.ClearContents, true),
                new("Dev & App Caches", "Cursor Cache", "Cursor editor renderer cache.", Path.Combine(roamingApp, "Cursor", "Cache"), SafetyLevel.Rebuilds, CleanMode.ClearContents, true),
                new("Dev & App Caches", "Antigravity Cache", "Antigravity editor renderer cache.", Path.Combine(roamingApp, "Antigravity", "Cache"), SafetyLevel.Rebuilds, CleanMode.ClearContents, true),
                new("Dev & App Caches", "Gradle Caches", "Downloaded Android/Java dependencies.", Path.Combine(userProfile, ".gradle", "caches"), SafetyLevel.Rebuilds, CleanMode.ClearContents, false),
                new("Dev & App Caches", "Gradle Wrapper", "Downloaded Gradle wrapper distributions.", Path.Combine(userProfile, ".gradle", "wrapper"), SafetyLevel.Rebuilds, CleanMode.ClearContents, false),
                new("Dev & App Caches", "npm Cache", "Cached Node.js tarballs.", Path.Combine(localApp, "npm-cache"), SafetyLevel.Rebuilds, CleanMode.ClearContents, true),
                new("Dev & App Caches", "uv Python Cache", "Cached uv wheels and archives.", Path.Combine(localApp, "uv", "cache"), SafetyLevel.Rebuilds, CleanMode.ClearContents, true),
                new("Dev & App Caches", "Flutter / Dart Pub Cache", "Downloaded Pub packages (re-fetched via pub get).", Path.Combine(localApp, "Pub", "Cache"), SafetyLevel.Rebuilds, CleanMode.ClearContents, false),
                new("Dev & App Caches", "NuGet Packages", "Cached .NET NuGet packages.", Path.Combine(userProfile, ".nuget", "packages"), SafetyLevel.Rebuilds, CleanMode.ClearContents, false),
                new("Dev & App Caches", "NuGet Local HTTP Cache", "NuGet v3 metadata/temp cache.", Path.Combine(localApp, "NuGet"), SafetyLevel.Rebuilds, CleanMode.ClearContents, true),
                new("Dev & App Caches", "pip Cache", "Cached Python wheels.", Path.Combine(localApp, "pip", "Cache"), SafetyLevel.Rebuilds, CleanMode.ClearContents, true),
                new("Dev & App Caches", "pnpm Cache / Store", "pnpm cached packages.", Path.Combine(localApp, "pnpm"), SafetyLevel.Rebuilds, CleanMode.ClearContents, false),
                new("Dev & App Caches", "Electron Cache", "Cached Electron binary downloads.", Path.Combine(localApp, "electron"), SafetyLevel.Rebuilds, CleanMode.ClearContents, true),
                new("Dev & App Caches", "electron-builder Cache", "Cached Electron packaging tools.", Path.Combine(localApp, "electron-builder"), SafetyLevel.Rebuilds, CleanMode.ClearContents, true),
                new("Dev & App Caches", "Playwright Browsers", "Downloaded Playwright Chromium/Firefox/WebKit binaries.", Path.Combine(localApp, "ms-playwright"), SafetyLevel.Rebuilds, CleanMode.ClearContents, false),
                new("Dev & App Caches", "Playwright Go Browsers", "Playwright-Go browser binaries.", Path.Combine(localApp, "ms-playwright-go"), SafetyLevel.Rebuilds, CleanMode.ClearContents, false),
                new("Dev & App Caches", "JxBrowser Cache", "Cached JxBrowser Chromium runtime.", Path.Combine(localApp, "JxBrowser"), SafetyLevel.Rebuilds, CleanMode.ClearContents, false),
                new("Dev & App Caches", "JavaCPP Cache", "Cached JavaCPP native JNI binaries.", Path.Combine(userProfile, ".javacpp"), SafetyLevel.Rebuilds, CleanMode.ClearContents, false),
                new("Dev & App Caches", "Unity Cache", "Unity editor package/build cache.", Path.Combine(localApp, "Unity", "cache"), SafetyLevel.Rebuilds, CleanMode.ClearContents, true),
                new("Dev & App Caches", "Unity Caches", "Unity secondary cache.", Path.Combine(localApp, "Unity", "Caches"), SafetyLevel.Rebuilds, CleanMode.ClearContents, true),
                new("Dev & App Caches", "UnityHub Downloads", "Downloaded Unity editor installers already extracted.", Path.Combine(roamingApp, "UnityHub", "downloads"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),
                new("Dev & App Caches", "Kiro Crew Scratch", "Staged Kiro installer MSIs and scratch runtimes.", Path.Combine(userProfile, ".kiro", "crew", "scratch"), SafetyLevel.ZeroRisk, CleanMode.ClearContents, true),

                // Optional large caches
                new("Optional", "Windows Update Cache", "Downloaded Windows Update packages (re-downloads if needed).", Path.Combine(windowsDir, "SoftwareDistribution", "Download"), SafetyLevel.Optional, CleanMode.ClearContents, false, "Old Windows Update staging files (requires Admin).", RequiresAdmin: true),
                new("Optional", "Windows Delivery Optimization", "Peer-to-peer Windows update cache.", Path.Combine(programData, "Microsoft", "Windows", "DeliveryOptimization", "Cache"), SafetyLevel.Optional, CleanMode.ClearContents, false, "Windows update delivery cache (requires Admin).", RequiresAdmin: true),
                new("Optional", "NVIDIA OTA Update Artifacts", "Old NVIDIA App driver update downloads.", Path.Combine(programData, "NVIDIA Corporation", "NVIDIA App", "UpdateFramework", "ota-artifacts"), SafetyLevel.Sensitive, CleanMode.ClearContents, false, "Old NVIDIA driver downloads (may require Admin)."),
                new("Optional", "Chrome On-Device Model", "Local browser model files (~4 GB).", Path.Combine(localApp, "Google", "Chrome", "User Data", "OptGuideOnDeviceModel"), SafetyLevel.Optional, CleanMode.ClearContents, false, "Chrome may re-download this if browser features stay enabled."),
                new("Optional", "Chrome Service Worker Cache", "Offline web app service worker cache.", Path.Combine(localApp, "Google", "Chrome", "User Data", "Default", "Service Worker"), SafetyLevel.Optional, CleanMode.ClearContents, false, "Offline site data rebuilds on next visit."),
                new("Optional", "UnityHub Templates", "Starter project templates.", Path.Combine(roamingApp, "UnityHub", "Templates"), SafetyLevel.Optional, CleanMode.ClearContents, false, "Re-downloads when creating new Unity templates.")
            };

            // Dynamically include Firefox profile caches
            var firefoxProfiles = Path.Combine(localApp, "Mozilla", "Firefox", "Profiles");
            if (Directory.Exists(firefoxProfiles))
            {
                foreach (var prof in Directory.EnumerateDirectories(firefoxProfiles))
                {
                    var ffCache = Path.Combine(prof, "cache2", "entries");
                    if (Directory.Exists(ffCache))
                    {
                        targets.Add(new StaticTarget(
                            "Browser Caches",
                            $"Firefox Cache ({Path.GetFileName(prof)})",
                            "Mozilla Firefox cached web files.",
                            ffCache,
                            SafetyLevel.ZeroRisk,
                            CleanMode.ClearContents,
                            true));
                    }
                }
            }

            // Dynamically add *-updater folders in AppData\Local
            if (Directory.Exists(localApp))
            {
                foreach (var dir in Directory.EnumerateDirectories(localApp, "*-updater"))
                {
                    var folderName = Path.GetFileName(dir);
                    targets.Add(new StaticTarget(
                        "App Updater Leftovers",
                        folderName,
                        "Electron/desktop auto-updater installer cache.",
                        dir,
                        SafetyLevel.ZeroRisk,
                        CleanMode.ClearContents,
                        true));
                }

                var majorUpdater = Path.Combine(localApp, "@opencode-aidesktop-updater-major");
                if (Directory.Exists(majorUpdater))
                {
                    targets.Add(new StaticTarget(
                        "App Updater Leftovers",
                        "@opencode-aidesktop-updater-major",
                        "Electron/desktop major auto-updater installer cache.",
                        majorUpdater,
                        SafetyLevel.ZeroRisk,
                        CleanMode.ClearContents,
                        true));
                }
            }

            if (settings.KeepNewestSdkVersions)
            {
                // Dynamically detect older Android Studio folders (auto-keeps the newest version)
                AddOlderVersionedSubfolders(
                    targets,
                    Path.Combine(localApp, "Google"),
                    @"^AndroidStudio(\d+(?:\.\d+)+)$",
                    "Old IDE & SDK",
                    "Android Studio Cache",
                    "Old Android Studio cache folder.",
                    SafetyLevel.ZeroRisk,
                    true);

                AddOlderVersionedSubfolders(
                    targets,
                    Path.Combine(roamingApp, "Google"),
                    @"^AndroidStudio(\d+(?:\.\d+)+)$",
                    "Old IDE & SDK",
                    "Android Studio Config",
                    "Old Android Studio config/plugins folder.",
                    SafetyLevel.Optional,
                    false);

                // Dynamically detect older Android NDK versions (auto-keeps the newest NDK)
                AddOlderVersionedSubfolders(
                    targets,
                    Path.Combine(localApp, "Android", "Sdk", "ndk"),
                    @"^(\d+(?:\.\d+)+)$",
                    "Old IDE & SDK",
                    "Android NDK",
                    "Older Android NDK version.",
                    SafetyLevel.Optional,
                    false);
            }

            // Dynamically detect old Codex runtime leftovers
            var codexRoot = Path.Combine(userProfile, ".cache", "codex-runtimes");
            if (Directory.Exists(codexRoot))
            {
                foreach (var dir in Directory.EnumerateDirectories(codexRoot))
                {
                    var name = Path.GetFileName(dir);
                    var isPrevious = name.StartsWith("codex-primary-runtime.previous-", StringComparison.OrdinalIgnoreCase);
                    var isOldInstall = name.StartsWith("codex-runtime-install-", StringComparison.OrdinalIgnoreCase)
                        && Directory.GetLastWriteTime(dir) < DateTime.Now.AddHours(-12);

                    if (isPrevious || isOldInstall)
                    {
                        targets.Add(new StaticTarget(
                            "Old IDE & SDK Versions",
                            $"Codex runtime leftover ({name})",
                            "Previous or stale Codex runtime staging folder.",
                            dir,
                            SafetyLevel.ZeroRisk,
                            CleanMode.DeleteFolder,
                            true));
                    }
                }
            }

            // Measure all existing targets
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var target in targets)
            {
                ct.ThrowIfCancellationRequested();
                if (!seenPaths.Add(target.Path) || !Directory.Exists(target.Path)) continue;

                progress?.Report($"Scanning {target.Name}...");
                var (bytes, files, modified) = FileSystemHelper.MeasurePath(target.Path, ct);
                if (bytes <= 0 && files == 0) continue;

                results.Add(new CleanupCandidate
                {
                    IsSelected = target.DefaultSelected,
                    Category = target.Category,
                    Name = target.Name,
                    Description = target.Description,
                    SuggestionNote = string.IsNullOrEmpty(target.SuggestionNote) ? GetDefaultSuggestion(target.Safety) : target.SuggestionNote,
                    Path = target.Path,
                    SizeBytes = bytes,
                    FileCount = files,
                    LastModified = modified,
                    Safety = target.Safety,
                    Mode = target.Mode,
                    RequiresAdmin = target.RequiresAdmin
                });
            }

            // Recycle Bin entry
            if (settings.IncludeRecycleBinInCacheScan)
            {
                progress?.Report("Checking Recycle Bin...");
                var (rbBytes, rbCount) = FileSystemHelper.GetRecycleBinStats();
                if (rbBytes > 0 || rbCount > 0)
                {
                    results.Add(new CleanupCandidate
                    {
                        IsSelected = false,
                        Category = "Recycle Bin",
                        Name = "Recycle Bin",
                        Description = "Items currently in the Windows Recycle Bin.",
                        SuggestionNote = "Permanent removal — deleted items cannot be restored.",
                        Path = "Recycle Bin (C:\\)",
                        SizeBytes = rbBytes,
                        FileCount = rbCount,
                        LastModified = DateTime.Now,
                        Safety = SafetyLevel.Sensitive,
                        Mode = CleanMode.EmptyRecycleBin
                    });
                }
            }

            return results.OrderByDescending(r => r.SizeBytes).ToList();
        }, ct);
    }

    private static string GetDefaultSuggestion(SafetyLevel safety) => safety switch
    {
        SafetyLevel.ZeroRisk => "Safe to remove — temporary files only.",
        SafetyLevel.Rebuilds => "Safe to clear — rebuilds automatically on next use.",
        SafetyLevel.Optional => "Optional cache — re-downloads if needed later.",
        _ => "Review before removing."
    };

    public static List<(string Path, string Name, Version Parsed, string KeptName)> FindOlderVersionFolders(
        string parentDir,
        string regexPattern)
    {
        var older = new List<(string Path, string Name, Version Parsed, string KeptName)>();
        if (!Directory.Exists(parentDir)) return older;

        var regex = new Regex(regexPattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);
        var versioned = new List<(string Path, string Name, Version Parsed)>();

        foreach (var dir in Directory.EnumerateDirectories(parentDir))
        {
            var name = Path.GetFileName(dir);
            var match = regex.Match(name);
            if (!match.Success) continue;

            if (TryParseFlexibleVersion(match.Groups[1].Value, out var ver))
            {
                versioned.Add((dir, name, ver));
            }
        }

        if (versioned.Count <= 1) return older;

        var ordered = versioned.OrderByDescending(v => v.Parsed).ToList();
        var keptName = ordered[0].Name;
        foreach (var item in ordered.Skip(1))
        {
            older.Add((item.Path, item.Name, item.Parsed, keptName));
        }

        return older;
    }

    private static void AddOlderVersionedSubfolders(
        List<StaticTarget> targets,
        string parentDir,
        string regexPattern,
        string category,
        string titlePrefix,
        string description,
        SafetyLevel safety,
        bool defaultSelected)
    {
        foreach (var item in FindOlderVersionFolders(parentDir, regexPattern))
        {
            targets.Add(new StaticTarget(
                category,
                $"{titlePrefix}: {item.Name}",
                description,
                item.Path,
                safety,
                CleanMode.DeleteFolder,
                defaultSelected,
                $"Older version (keeps {item.KeptName})."));
        }
    }

    private static bool TryParseFlexibleVersion(string raw, out Version version)
    {
        var parts = raw.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var nums = new int[4];
        for (int i = 0; i < Math.Min(4, parts.Length); i++)
        {
            if (!int.TryParse(parts[i], out nums[i]))
            {
                version = new Version(0, 0);
                return false;
            }
        }
        version = new Version(nums[0], nums[1], nums[2], nums[3]);
        return true;
    }
}
