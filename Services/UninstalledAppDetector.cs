using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using SafeDriveCleaner.Models;

namespace SafeDriveCleaner.Services;

public sealed record AppAuditResult(
    List<InstalledAppInfo> InstalledApps,
    List<CleanupCandidate> OrphanedFolders);

public sealed class UninstalledAppDetector
{
    private static readonly HashSet<string> SystemAndAllowlistedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Windows", "Packages", "Programs", "Temp", "Temporary Internet Files",
        "Application Data", "History", "Comms", "ConnectedDevicesPlatform", "CrashDumps",
        "D3DSCache", "ElevatedDiagnostics", "PlaceholderTileLogoFolder", "Publishers",
        "ToastNotificationManagerCompat", "VirtualStore", "Windows Master Store",
        "WindowsOobeAppHost", "Package Cache", ".IdentityService", "OneDrive", "Backup",
        "Speech", "fontconfig", "PeerDistRepub", "Diagnostics", "SquirrelTemp",
        "NVIDIA", "NVIDIA Corporation", "ASUS", "asus_framework", "AsusProArt",
        "Google", "Android", "Dart", "Pub", "NuGet", "pip", "pnpm", "pnpm-cache",
        "pnpm-dir-locks", "pnpm-state", "pnpm-store-operation-locks", "node", "npm", "npm-cache",
        "electron", "electron-builder", "ms-playwright", "ms-playwright-go", "JxBrowser",
        "CMakeTools", "Visual Studio Setup", "main.kts.compiled.cache", "kotlin", "matplotlib",
        "vitest", "biomejs", "cache", "firebase", "firebase-heartbeat", "firestore", "gcloud",
        ".dartServer", ".dart-tool", ".flutter-devtools", "dart_mcp_server", "Sun",
        ".android", ".android-studio", ".cache", ".config", ".dotnet", ".gemini", ".gradle",
        ".idlerc", ".local", ".mcp-auth", ".nuget", ".ssh", ".templateengine", ".aws", ".keras",
        ".agents", ".bun", ".vscode", ".vscode-shared", ".antigravity-ide", ".copilot",
        ".semantic_search", ".claude", ".codex", ".kiro", ".kiro-shared", ".opencode", ".commandcode",
        ".ollama", ".unity", "com.example", "aqt", "Ultralytics", "Electron", "Highresolution Enterprises"
    };

    private static readonly HashSet<string> KnownActiveAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        "Antigravity", "Antigravity IDE", "agy", "cloud-code", "google-vscode-extension",
        "Code", "Cursor", "Kiro", "Kiro-Cli", "kirocrew-desktop", "Command Code",
        "OpenAI", "Codex", "Claude", "Claude-Data", "Claude-3p",
        "GitHubDesktop", "GitHub Desktop", "com.github.githubapp",
        "copilot", "copilot-desktop-gh-2.98.0", "github-copilot-sdk", "github-copilot-git-2.53.0-4",
        "Unity", "UnityHub", "MongoDBCompass", "MongoDB Compass", "mongodb",
        "Citro Labs", "hex", "Beatz Control", "beatz-control", "BeatzConnect",
        "ArtCraft", "ArtCraft Launcher", "ai.storyteller.artcraft-launcher",
        "EffectCraft", "FigCraft", "FilmCraft", "PhotoCraft", "Photocraft",
        "dhiva-pet", "Ollama", "ollama app.exe", "vlc", "HonorSuite",
        "PC Manager Store", "AdbAppControl", "ai.opencode.desktop", "@opencode-ai", "gemini", "AcSdkInsLog"
    };

    public async Task<List<CleanupCandidate>> DetectAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var audit = await DetectWithInstalledAppsAsync(progress, ct);
        return audit.OrphanedFolders;
    }

    public async Task<AppAuditResult> DetectWithInstalledAppsAsync(IProgress<string>? progress, CancellationToken ct)
    {
        return await Task.Run(async () =>
        {
            progress?.Report("Indexing installed programs, Store apps, and processes...");
            var (installedTokens, installedApps) = await CollectInstalledInventoryAsync(ct);

            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var localLow = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow");
            var roamingApp = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            var roots = new (string Category, string Dir)[]
            {
                ("AppData\\Local", localApp),
                ("AppData\\LocalLow", localLow),
                ("AppData\\Roaming", roamingApp),
                ("User Dot-Folders", userProfile)
            };

            var findings = new List<CleanupCandidate>();

            foreach (var (category, rootDir) in roots)
            {
                if (!Directory.Exists(rootDir)) continue;

                foreach (var dir in Directory.EnumerateDirectories(rootDir))
                {
                    ct.ThrowIfCancellationRequested();
                    var di = new DirectoryInfo(dir);
                    if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;

                    var name = di.Name;
                    if (category == "User Dot-Folders" && !name.StartsWith('.')) continue;
                    if (name.EndsWith("-updater", StringComparison.OrdinalIgnoreCase) ||
                        name.EndsWith("-updater-major", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (SystemAndAllowlistedFolders.Contains(name) || KnownActiveAliases.Contains(name))
                    {
                        continue;
                    }

                    if (MatchesInstalledApp(name, installedTokens))
                    {
                        continue;
                    }

                    progress?.Report($"Measuring potential orphan: {name}...");
                    var (bytes, files, modified) = FileSystemHelper.MeasurePath(dir, ct);

                    var suggestion = modified == DateTime.MinValue
                        ? "Empty leftover folder"
                        : $"Unused since {modified:yyyy-MM-dd}";

                    findings.Add(new CleanupCandidate
                    {
                        IsSelected = false,
                        Category = $"Leftover ({category})",
                        Name = name,
                        Description = "No matching installed program, Store app, or running process found.",
                        SuggestionNote = suggestion,
                        Path = dir,
                        SizeBytes = bytes,
                        FileCount = files,
                        LastModified = modified,
                        Safety = SafetyLevel.Orphaned,
                        Mode = CleanMode.DeleteFolder
                    });
                }
            }

            return new AppAuditResult(
                installedApps.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList(),
                findings.OrderByDescending(f => f.SizeBytes).ToList());
        }, ct);
    }

    private static async Task<(HashSet<string> Tokens, List<InstalledAppInfo> Apps)> CollectInstalledInventoryAsync(CancellationToken ct)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var appsByName = new Dictionary<string, InstalledAppInfo>(StringComparer.OrdinalIgnoreCase);

        void AddToken(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            var norm = Normalize(raw);
            if (norm.Length >= 3) tokens.Add(norm);
        }

        void AddApp(string name, string publisher, string source, string location, string uninstallCommand = "", string iconPath = "")
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            var cleanPub = string.IsNullOrWhiteSpace(publisher) ? "—" : publisher.Trim();
            var cleanLoc = string.IsNullOrWhiteSpace(location) ? "—" : location.Trim();
            var cleanCmd = uninstallCommand?.Trim() ?? string.Empty;
            var cleanIcon = ResolveCandidateIconPath(name, iconPath, cleanLoc, cleanCmd);

            if (!appsByName.TryGetValue(name, out var existing))
            {
                appsByName[name] = new InstalledAppInfo(name, cleanPub, source, cleanLoc, cleanCmd, cleanIcon);
            }
            else if ((string.IsNullOrWhiteSpace(existing.UninstallCommand) && !string.IsNullOrWhiteSpace(cleanCmd)) ||
                     (string.IsNullOrWhiteSpace(existing.IconPath) && !string.IsNullOrWhiteSpace(cleanIcon)))
            {
                appsByName[name] = existing with
                {
                    UninstallCommand = string.IsNullOrWhiteSpace(existing.UninstallCommand) ? cleanCmd : existing.UninstallCommand,
                    Location = existing.Location == "—" ? cleanLoc : existing.Location,
                    Publisher = existing.Publisher == "—" ? cleanPub : existing.Publisher,
                    IconPath = string.IsNullOrWhiteSpace(existing.IconPath) ? cleanIcon : existing.IconPath
                };
            }
        }

        // 1. Registry Uninstall entries
        var registryLocations = new (RegistryHive Hive, RegistryView View, string SubKey)[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (RegistryHive.CurrentUser, RegistryView.Default, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")
        };

        foreach (var (hive, view, subKeyPath) in registryLocations)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var uninstallKey = baseKey.OpenSubKey(subKeyPath);
                if (uninstallKey is null) continue;

                foreach (var subName in uninstallKey.GetSubKeyNames())
                {
                    using var appKey = uninstallKey.OpenSubKey(subName);
                    if (appKey is null) continue;
                    var displayName = appKey.GetValue("DisplayName")?.ToString();
                    var publisher = appKey.GetValue("Publisher")?.ToString() ?? string.Empty;
                    var loc = appKey.GetValue("InstallLocation")?.ToString() ?? string.Empty;
                    var displayIcon = appKey.GetValue("DisplayIcon")?.ToString() ?? string.Empty;
                    var quietUninstall = appKey.GetValue("QuietUninstallString")?.ToString();
                    var uninstallString = appKey.GetValue("UninstallString")?.ToString();
                    var effectiveUninstall = !string.IsNullOrWhiteSpace(uninstallString)
                        ? uninstallString!
                        : (quietUninstall ?? string.Empty);

                    var sysComp = appKey.GetValue("SystemComponent");
                    if (sysComp is int sc && sc == 1) continue;

                    AddToken(displayName);
                    AddToken(publisher);
                    if (!string.IsNullOrWhiteSpace(loc))
                    {
                        AddToken(Path.GetFileName(loc.TrimEnd('\\', '"')));
                    }
                    if (!string.IsNullOrWhiteSpace(displayName))
                    {
                        AddApp(displayName.Trim(), publisher, "Desktop App", loc, effectiveUninstall, displayIcon);
                    }
                }
            }
            catch
            {
                // Ignore inaccessible registry entries.
            }
        }

        // 2. Program Files & Local\Programs directories
        var localPrograms = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
        var programDirs = new[]
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Program Files"),
            (Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Program Files (x86)"),
            (localPrograms, "User App")
        };

        foreach (var (pDir, src) in programDirs)
        {
            if (!Directory.Exists(pDir)) continue;
            foreach (var sub in Directory.EnumerateDirectories(pDir))
            {
                var name = Path.GetFileName(sub);
                AddToken(name);
                if (src == "User App")
                {
                    AddApp(name, "User Installed", src, sub);
                }
            }
        }

        // 3. Running processes
        foreach (var proc in Process.GetProcesses())
        {
            try { AddToken(proc.ProcessName); }
            catch { /* ignore */ }
            finally { proc.Dispose(); }
        }

        // 4. Appx / Store packages
        try
        {
            using var ps = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -NonInteractive -Command \"Get-AppxPackage | Where-Object { $_.IsFramework -eq $false } | ForEach-Object { $_.Name + '|' + $_.PublisherDisplayName }\"",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            ps.Start();
            var output = await ps.StandardOutput.ReadToEndAsync(ct);
            await ps.WaitForExitAsync(ct);

            foreach (var line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Split('|');
                var pkgName = parts[0].Trim();
                var pub = parts.Length > 1 ? parts[1].Trim() : "Microsoft Store";
                AddToken(pkgName);
                foreach (var seg in pkgName.Split('.')) AddToken(seg);

                if (!pkgName.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) &&
                    !pkgName.StartsWith("Windows.", StringComparison.OrdinalIgnoreCase))
                {
                    AddApp(pkgName, pub, "Store App", "WindowsApps");
                }
            }
        }
        catch
        {
            // Fallback gracefully.
        }

        return (tokens, appsByName.Values.ToList());
    }

    private static bool MatchesInstalledApp(string folderName, HashSet<string> installedTokens)
    {
        var norm = Normalize(folderName);
        if (norm.Length < 3) return false;
        if (installedTokens.Contains(norm)) return true;

        foreach (var token in installedTokens)
        {
            if (token.Length >= 4 && (token.Contains(norm, StringComparison.OrdinalIgnoreCase) ||
                                      norm.Contains(token, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
    }

    public static List<CleanupCandidate> FindDownloadedInstallersMatchingInstalled(
        IReadOnlyList<InstalledAppInfo> installedApps,
        CancellationToken ct)
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] candidateDirs =
        [
            Path.Combine(userProfile, "Downloads"),
            Path.Combine(userProfile, "Desktop"),
            Path.Combine(userProfile, "Documents")
        ];

        return FindInstallersMatchingInstalledInDirs(candidateDirs, installedApps, ct);
    }

    public static List<CleanupCandidate> FindInstallersMatchingInstalledInDirs(
        IEnumerable<string> directories,
        IReadOnlyList<InstalledAppInfo> installedApps,
        CancellationToken ct)
    {
        var results = new List<CleanupCandidate>();
        var appTokens = installedApps
            .Select(a =>
            {
                var stripped = StripNoiseTokens(a.Name).Trim();
                var firstWord = Normalize(stripped.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty);
                return (App: a, Norm: Normalize(stripped), FirstWord: firstWord);
            })
            .Where(x => x.Norm.Length >= 3)
            .ToList();

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var dir in directories)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir, "*.*", new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    MaxRecursionDepth = 2,
                    IgnoreInaccessible = true
                });
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                var ext = Path.GetExtension(file);
                if (!ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".msi", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".msix", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!seenPaths.Add(file)) continue;

                var stem = Path.GetFileNameWithoutExtension(file);
                var cleanedStem = Normalize(StripNoiseTokens(stem));
                if (cleanedStem.Length < 3) continue;

                var matched = appTokens.FirstOrDefault(t =>
                    (cleanedStem.Length >= 4 && (cleanedStem.Contains(t.Norm, StringComparison.OrdinalIgnoreCase) ||
                                                 t.Norm.Contains(cleanedStem, StringComparison.OrdinalIgnoreCase)))
                    || (cleanedStem.Length == 3 && (cleanedStem.Equals(t.Norm, StringComparison.OrdinalIgnoreCase) ||
                                                    cleanedStem.Equals(t.FirstWord, StringComparison.OrdinalIgnoreCase))));

                if (matched.App is null) continue;

                try
                {
                    var fi = new FileInfo(file);
                    results.Add(new CleanupCandidate
                    {
                        IsSelected = false,
                        Category = "Setup EXE (Installed)",
                        Name = Path.GetFileName(file),
                        Description = $"Matches installed app: {matched.App.Name}",
                        SuggestionNote = $"Setup for {matched.App.Name} (installed)",
                        Path = file,
                        SizeBytes = fi.Length,
                        FileCount = 1,
                        LastModified = fi.LastWriteTime,
                        Safety = SafetyLevel.Optional,
                        Mode = CleanMode.DeleteFile
                    });
                }
                catch
                {
                    // Skip inaccessible file metadata.
                }
            }
        }

        return results.OrderByDescending(r => r.SizeBytes).ToList();
    }

    public static (string FileName, string Arguments) ParseAndNormalizeUninstallCommand(string raw)
    {
        var trimmed = raw.Trim();
        if (string.IsNullOrEmpty(trimmed)) return (string.Empty, string.Empty);

        string file;
        string args;

        if (trimmed.StartsWith('"'))
        {
            int endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 1)
            {
                file = trimmed[1..endQuote];
                args = trimmed[(endQuote + 1)..].Trim();
            }
            else
            {
                file = trimmed.Trim('"');
                args = string.Empty;
            }
        }
        else
        {
            int exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx >= 0)
            {
                int split = exeIdx + 4;
                file = trimmed[..split].Trim();
                args = trimmed[split..].Trim();
            }
            else
            {
                int firstSpace = trimmed.IndexOf(' ');
                if (firstSpace > 0)
                {
                    file = trimmed[..firstSpace];
                    args = trimmed[(firstSpace + 1)..].Trim();
                }
                else
                {
                    file = trimmed;
                    args = string.Empty;
                }
            }
        }

        // Convert `MsiExec.exe /I{GUID}` (Repair/Modify) to `/X{GUID}` (Uninstall).
        var exeName = Path.GetFileName(file);
        if (exeName.Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            args = Regex.Replace(args, @"(?i)(^|\s)/I(?=\{|\s|$)", "$1/X");
        }

        return (file, args);
    }

    public static List<CleanupCandidate> FindRelatedAppResidues(
        InstalledAppInfo app,
        bool includeInstallLocationIfExists,
        CancellationToken ct = default)
    {
        var results = new List<CleanupCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localLow = Path.Combine(userProfile, "AppData", "LocalLow");
        var roamingApp = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        var cleanLoc = app.Location.Trim('"');
        if (includeInstallLocationIfExists &&
            cleanLoc != "—" &&
            Directory.Exists(cleanLoc) &&
            !IsProtectedSystemDirectory(cleanLoc))
        {
            var (bytes, files, modified) = FileSystemHelper.MeasurePath(cleanLoc, ct);
            seen.Add(cleanLoc);
            results.Add(new CleanupCandidate
            {
                IsSelected = true,
                Category = "Remaining Install Folder",
                Name = Path.GetFileName(cleanLoc.TrimEnd(Path.DirectorySeparatorChar)),
                Description = $"Remaining folder for {app.Name}",
                SuggestionNote = $"Leftover install folder remaining after uninstalling {app.Name}.",
                Path = cleanLoc,
                SizeBytes = bytes,
                FileCount = files,
                LastModified = modified == DateTime.MinValue ? DateTime.Now : modified,
                Safety = SafetyLevel.Orphaned,
                Mode = CleanMode.DeleteFolder
            });
        }

        var matchTokens = BuildAppMatchTokens(app, cleanLoc);
        var searchRoots = new (string Label, string Dir)[]
        {
            ("AppData\\Local", localApp),
            ("AppData\\LocalLow", localLow),
            ("AppData\\Roaming", roamingApp),
            ("ProgramData", programData)
        };

        foreach (var (label, root) in searchRoots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;

            IEnumerable<string> dirs;
            try { dirs = Directory.EnumerateDirectories(root); }
            catch { continue; }

            foreach (var dir in dirs)
            {
                ct.ThrowIfCancellationRequested();
                var di = new DirectoryInfo(dir);
                if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;

                var name = di.Name;
                if (SystemAndAllowlistedFolders.Contains(name)) continue;

                var norm = Normalize(name);
                if (norm.Length < 4) continue;
                if (!matchTokens.Any(t => t.Length >= 4 && (norm.Equals(t, StringComparison.OrdinalIgnoreCase) ||
                                                          norm.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                                                          t.Contains(norm, StringComparison.OrdinalIgnoreCase))))
                {
                    continue;
                }

                if (!seen.Add(dir)) continue;

                var (bytes, files, modified) = FileSystemHelper.MeasurePath(dir, ct);
                results.Add(new CleanupCandidate
                {
                    IsSelected = true,
                    Category = $"App Data ({label})",
                    Name = name,
                    Description = $"App data folder for {app.Name}",
                    SuggestionNote = $"Associated {label} data for {app.Name}.",
                    Path = dir,
                    SizeBytes = bytes,
                    FileCount = files,
                    LastModified = modified == DateTime.MinValue ? DateTime.Now : modified,
                    Safety = SafetyLevel.Orphaned,
                    Mode = CleanMode.DeleteFolder
                });
            }
        }

        foreach (var setup in FindDownloadedInstallersMatchingInstalled([app], ct))
        {
            if (!seen.Add(setup.Path)) continue;
            setup.IsSelected = true;
            results.Add(setup);
        }

        return results.OrderByDescending(r => r.SizeBytes).ToList();
    }

    private static List<string> BuildAppMatchTokens(InstalledAppInfo app, string cleanLoc)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw) || raw == "—") return;
            var stripped = StripNoiseTokens(raw);
            var n = Normalize(stripped);
            if (n.Length >= 4) tokens.Add(n);
            foreach (var part in stripped.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries))
            {
                var pn = Normalize(part);
                if (pn.Length >= 4) tokens.Add(pn);
            }
        }

        Add(app.Name);
        if (cleanLoc != "—") Add(Path.GetFileName(cleanLoc.TrimEnd(Path.DirectorySeparatorChar)));
        return tokens.ToList();
    }

    private static bool IsProtectedSystemDirectory(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string[] blocked =
        [
            @"C:",
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "WindowsApps"
        ];
        return blocked.Any(b => !string.IsNullOrEmpty(b) && trimmed.Equals(b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
    }

    private static string ResolveCandidateIconPath(string appName, string iconPath, string installLocation, string uninstallCommand)
    {
        var resolved = Converters.AppIconConverter.ResolveIconFile(iconPath);
        if (!string.IsNullOrEmpty(resolved)) return resolved;

        resolved = Converters.AppIconConverter.ResolveIconFile(installLocation);
        if (!string.IsNullOrEmpty(resolved)) return resolved;

        if (!string.IsNullOrWhiteSpace(uninstallCommand) &&
            !uninstallCommand.Contains("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            var trimmed = uninstallCommand.Trim();
            if (trimmed.StartsWith('"'))
            {
                int end = trimmed.IndexOf('"', 1);
                if (end > 1)
                {
                    var exe = trimmed[1..end];
                    if (File.Exists(exe)) return exe;
                }
            }
            else
            {
                int exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (exeIdx > 0)
                {
                    var exe = trimmed[..(exeIdx + 4)].Trim();
                    if (File.Exists(exe)) return exe;
                }
            }
        }

        // Fallback: probe Program Files / LocalAppData\Programs folder matching app first word
        var firstWord = StripNoiseTokens(appName).Trim().Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(firstWord) && firstWord.Length >= 3)
        {
            string[] bases =
            [
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
            ];
            foreach (var b in bases)
            {
                if (string.IsNullOrWhiteSpace(b) || !Directory.Exists(b)) continue;
                var candidateDir = Path.Combine(b, firstWord);
                resolved = Converters.AppIconConverter.ResolveIconFile(candidateDir);
                if (!string.IsNullOrEmpty(resolved)) return resolved;
            }
        }

        return string.Empty;
    }

    private static string StripNoiseTokens(string raw)
    {
        var stripped = Regex.Replace(
            raw,
            @"(?i)\b(setup|installer|install|win64|win32|x64|x86|amd64|arm64|user|system|offline|web|full|edition|stable|release|build)\b|v?\d+(\.\d+){1,3}",
            " ");
        return stripped;
    }

    private static string Normalize(string input)
        => Regex.Replace(input.ToLowerInvariant(), @"[^a-z0-9]", "");
}
