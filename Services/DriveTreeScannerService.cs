using System.IO;
using SafeDriveCleaner.Models;

namespace SafeDriveCleaner.Services;

public sealed record DeepScanReport(
    DriveTreeNode RootNode,
    List<CleanupCandidate> DynamicBloatItems);

public sealed class DriveTreeScannerService
{
    private static readonly HashSet<string> BuildAndVenvNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".venv", "venv", "build", ".dart_tool", "target"
    };

    private static readonly HashSet<string> DynamicScratchNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "scratch", "ota-artifacts", "CrashDumps", "Crashpad", "SquirrelTemp", "Temp", ".tmp",
        "Cache", "Caches", "Code Cache", "GPUCache", "DawnGraphiteCache", "DawnWebGPUCache",
        "Logs", "UpdateFramework"
    };

    private static readonly HashSet<string> ProtectedRootNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "Users", "System Volume Information", "Recovery", "$Recycle.Bin"
    };

    public async Task<DeepScanReport> ScanFullTreeAsync(
        string rootPath,
        IReadOnlySet<string> alreadyKnownPaths,
        IProgress<string>? progress,
        CancellationToken ct,
        long minNodeBytes = 10L * 1024 * 1024,
        int maxTreeDepth = 5,
        string? userProfileOverride = null,
        long minBloatBytes = 10L * 1024 * 1024)
    {
        return await Task.Run(() =>
        {
            var bloatFindings = new List<CleanupCandidate>();
            var userProfile = userProfileOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var appData = Path.Combine(userProfile, "AppData");

            var rootNode = ScanRecursive(
                new DirectoryInfo(rootPath),
                depth: 0,
                maxTreeDepth,
                minNodeBytes,
                minBloatBytes,
                userProfile,
                appData,
                alreadyKnownPaths,
                bloatFindings,
                progress,
                ct);

            ComputePercentages(rootNode);

            return new DeepScanReport(
                rootNode,
                bloatFindings.OrderByDescending(b => b.SizeBytes).ToList());
        }, ct);
    }

    private static DriveTreeNode ScanRecursive(
        DirectoryInfo dir,
        int depth,
        int maxTreeDepth,
        long minNodeBytes,
        long minBloatBytes,
        string userProfile,
        string appData,
        IReadOnlySet<string> alreadyKnownPaths,
        List<CleanupCandidate> bloatFindings,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            return new DriveTreeNode
            {
                Name = dir.Name,
                FullPath = dir.FullName,
                SizeBytes = 0,
                FileCount = 0,
                LastModified = dir.LastWriteTime,
                CategoryTag = "Virtual / Link",
                IsVirtualMount = true,
                IsSystemProtected = true
            };
        }

        if (depth <= 2)
        {
            progress?.Report($"Scanning tree: {dir.FullName}");
        }

        long totalBytes = 0;
        int totalFiles = 0;
        DateTime latest = dir.LastWriteTime;
        var childNodes = new List<DriveTreeNode>();

        // Single-pass directory + file enumeration (halves NTFS metadata calls)
        long directFilesBytes = 0;
        int directFileCount = 0;
        var subDirs = new List<DirectoryInfo>();
        var fastOptions = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            BufferSize = 16384
        };

        try
        {
            foreach (var entry in dir.EnumerateFileSystemInfos("*", fastOptions))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (entry is DirectoryInfo subDir)
                    {
                        subDirs.Add(subDir);
                        continue;
                    }

                    if (entry is FileInfo file)
                    {
                        if ((file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        totalBytes += file.Length;
                        totalFiles++;
                        directFilesBytes += file.Length;
                        directFileCount++;
                        if (file.LastWriteTime > latest) latest = file.LastWriteTime;

                        if (depth < maxTreeDepth && file.Length >= minNodeBytes * 5)
                        {
                            childNodes.Add(new DriveTreeNode
                            {
                                Name = file.Name,
                                FullPath = file.FullName,
                                SizeBytes = file.Length,
                                FileCount = 1,
                                LastModified = file.LastWriteTime,
                                CategoryTag = IsRootSystemFile(file.FullName) ? "System File" : "Large File",
                                IsFolder = false,
                                IsSystemProtected = IsRootSystemFile(file.FullName)
                            });
                        }
                    }
                }
                catch
                {
                    // Skip inaccessible entry.
                }
            }
        }
        catch
        {
            // Skip inaccessible directory.
        }

        // Subdirectories
        bool insideWindows = dir.FullName.StartsWith(@"C:\Windows", StringComparison.OrdinalIgnoreCase);
        bool insideWinSxS = dir.Name.Equals("WinSxS", StringComparison.OrdinalIgnoreCase);

        try
        {
            foreach (var sub in subDirs)
            {
                ct.ThrowIfCancellationRequested();

                // Detect CrossDevice or junctions immediately without descending
                if ((sub.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    if (depth <= 2)
                    {
                        childNodes.Add(new DriveTreeNode
                        {
                            Name = sub.Name,
                            FullPath = sub.FullName,
                            SizeBytes = 0,
                            FileCount = 0,
                            LastModified = sub.LastWriteTime,
                            CategoryTag = "Junction / Virtual",
                            IsVirtualMount = true,
                            IsSystemProtected = true
                        });
                    }
                    continue;
                }

                // Special handling for WinSxS / Installer: measure shallowly without walking 20k subdirs into TreeView
                if (insideWinSxS || (insideWindows && depth >= 2))
                {
                    var (b, fc, mod) = FileSystemHelper.MeasurePath(sub.FullName, ct);
                    totalBytes += b;
                    totalFiles += fc;
                    if (mod > latest) latest = mod;
                    if (b >= minNodeBytes && depth < maxTreeDepth)
                    {
                        childNodes.Add(new DriveTreeNode
                        {
                            Name = sub.Name,
                            FullPath = sub.FullName,
                            SizeBytes = b,
                            FileCount = fc,
                            LastModified = mod,
                            CategoryTag = "Windows System",
                            IsSystemProtected = true
                        });
                    }
                    continue;
                }

                // If we've hit maxTreeDepth, measure the rest of this subtree quickly
                DriveTreeNode childNode;
                if (depth >= maxTreeDepth)
                {
                    var (b, fc, mod) = FileSystemHelper.MeasurePath(sub.FullName, ct);
                    childNode = new DriveTreeNode
                    {
                        Name = sub.Name,
                        FullPath = sub.FullName,
                        SizeBytes = b,
                        FileCount = fc,
                        LastModified = mod,
                        CategoryTag = ClassifyFolderTag(sub.FullName, sub.Name, userProfile),
                        IsSystemProtected = IsProtectedFolder(sub.FullName, sub.Name)
                    };
                }
                else
                {
                    childNode = ScanRecursive(
                        sub,
                        depth + 1,
                        maxTreeDepth,
                        minNodeBytes,
                        minBloatBytes,
                        userProfile,
                        appData,
                        alreadyKnownPaths,
                        bloatFindings,
                        progress,
                        ct);
                }

                totalBytes += childNode.SizeBytes;
                totalFiles += childNode.FileCount;
                if (childNode.LastModified > latest) latest = childNode.LastModified;

                if (childNode.SizeBytes >= minNodeBytes || childNode.IsVirtualMount || depth == 0)
                {
                    childNodes.Add(childNode);
                }

                // Dynamic unwanted / build-bloat heuristic check (only inside UserProfile or ProgramData)
                TryFlagDynamicBloat(sub, childNode.SizeBytes, childNode.FileCount, childNode.LastModified, minBloatBytes, userProfile, appData, alreadyKnownPaths, bloatFindings);
            }
        }
        catch
        {
            // Skip protected directory.
        }

        if (directFilesBytes >= minNodeBytes && directFileCount > 0 && depth < maxTreeDepth && childNodes.Count > 0)
        {
            childNodes.Add(new DriveTreeNode
            {
                Name = $"[Files in {dir.Name}] ({directFileCount})",
                FullPath = dir.FullName,
                SizeBytes = directFilesBytes,
                FileCount = directFileCount,
                LastModified = latest,
                CategoryTag = "Direct Files",
                IsFolder = false,
                IsSystemProtected = true
            });
        }

        var node = new DriveTreeNode
        {
            Name = string.IsNullOrEmpty(dir.Name) ? dir.FullName : dir.Name,
            FullPath = dir.FullName,
            SizeBytes = totalBytes,
            FileCount = totalFiles,
            LastModified = latest,
            CategoryTag = depth == 0 ? "Drive Root" : ClassifyFolderTag(dir.FullName, dir.Name, userProfile),
            IsSystemProtected = depth == 0 || IsProtectedFolder(dir.FullName, dir.Name),
            IsExpanded = depth == 0
        };

        var ordered = childNodes.OrderByDescending(c => c.SizeBytes);
        foreach (var c in (depth >= 1 ? ordered.Take(150) : ordered))
        {
            node.Children.Add(c);
        }
        childNodes.Clear();

        return node;
    }

    private static void TryFlagDynamicBloat(
        DirectoryInfo sub,
        long sizeBytes,
        int fileCount,
        DateTime modified,
        long minBloatBytes,
        string userProfile,
        string appData,
        IReadOnlySet<string> alreadyKnownPaths,
        List<CleanupCandidate> bloatFindings)
    {
        if (alreadyKnownPaths.Contains(sub.FullName)) return;

        bool underUserContent = sub.FullName.StartsWith(userProfile, StringComparison.OrdinalIgnoreCase) &&
                                !sub.FullName.StartsWith(appData, StringComparison.OrdinalIgnoreCase);
        bool underProgramDataOrAppData = sub.FullName.StartsWith(appData, StringComparison.OrdinalIgnoreCase) ||
                                         sub.FullName.StartsWith(@"C:\ProgramData", StringComparison.OrdinalIgnoreCase);

        // 1. Project build / venv bloat under user project folders
        if (underUserContent && sizeBytes >= minBloatBytes && BuildAndVenvNames.Contains(sub.Name))
        {
            var parentProject = sub.Parent?.Name ?? "Project";
            bloatFindings.Add(new CleanupCandidate
            {
                IsSelected = false,
                Category = "Build & Venv Bloat",
                Name = $"{parentProject}\\{sub.Name}",
                Description = $"Project build or dependency folder ({FileSystemHelper.FormatBytes(sizeBytes)}).",
                SuggestionNote = "Rebuildable project folder (npm install / flutter pub get / pip install recreates it).",
                Path = sub.FullName,
                SizeBytes = sizeBytes,
                FileCount = fileCount,
                LastModified = modified,
                Safety = SafetyLevel.Optional,
                Mode = CleanMode.DeleteFolder
            });
            return;
        }

        // 2. Dynamic scratch / OTA / crash / cache / log folders
        if ((underUserContent || underProgramDataOrAppData) &&
            sizeBytes >= minBloatBytes &&
            (DynamicScratchNames.Contains(sub.Name) ||
             sub.Name.EndsWith("-updater", StringComparison.OrdinalIgnoreCase) ||
             sub.Name.Contains(".previous-", StringComparison.OrdinalIgnoreCase)))
        {
            var isAppDataCache = sub.FullName.StartsWith(appData, StringComparison.OrdinalIgnoreCase);
            bloatFindings.Add(new CleanupCandidate
            {
                IsSelected = false,
                Category = isAppDataCache ? "Deep Scan (App Cache/Log)" : "Deep Scan (Scratch/Temp)",
                Name = $"{sub.Parent?.Name}\\{sub.Name}",
                Description = "Discovered cache, log, or update staging folder.",
                SuggestionNote = "Found by deep folder-tree scan. Safe to clear contents if the app isn't actively updating.",
                Path = sub.FullName,
                SizeBytes = sizeBytes,
                FileCount = fileCount,
                LastModified = modified,
                Safety = SafetyLevel.Optional,
                Mode = CleanMode.ClearContents
            });
        }
    }

    public static List<FolderOverviewItem> DetectOverlappingAppsAndTools()
    {
        var overlaps = new List<FolderOverviewItem>();
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        // 1. Multiple Android SDK platforms / build-tools / NDKs
        var androidSdk = Path.Combine(localApp, "Android", "Sdk");
        CheckMultiVersionDir(overlaps, Path.Combine(androidSdk, "ndk"), "Android NDK Versions");
        CheckMultiVersionDir(overlaps, Path.Combine(androidSdk, "platforms"), "Android SDK Platforms");
        CheckMultiVersionDir(overlaps, Path.Combine(androidSdk, "build-tools"), "Android Build-Tools");

        // 2. Side-by-side Antigravity / Antigravity IDE conversation mirrors
        var agyConv = Path.Combine(userProfile, ".gemini", "antigravity", "conversations");
        var agyIdeConv = Path.Combine(userProfile, ".gemini", "antigravity-ide", "conversations");
        if (Directory.Exists(agyConv) && Directory.Exists(agyIdeConv))
        {
            var (b1, _, _) = FileSystemHelper.MeasurePath(agyConv, CancellationToken.None);
            var (b2, _, _) = FileSystemHelper.MeasurePath(agyIdeConv, CancellationToken.None);
            overlaps.Add(new FolderOverviewItem(
                "Antigravity & Antigravity IDE (Mirrored DBs)",
                agyIdeConv,
                b1 + b2,
                "Both Antigravity and Antigravity IDE store parallel conversation databases."));
        }

        // 3. Multiple AI code editors in Local\Programs
        var programsDir = Path.Combine(localApp, "Programs");
        if (Directory.Exists(programsDir))
        {
            var editorNames = new[] { "Microsoft VS Code", "cursor", "Kiro", "KiroCrew", "Antigravity IDE", "antigravity", "@opencode-aidesktop", "Command Code", "GitHub Copilot" };
            var found = Directory.EnumerateDirectories(programsDir)
                .Select(Path.GetFileName)
                .Where(n => n is not null && editorNames.Contains(n, StringComparer.OrdinalIgnoreCase))
                .ToList();
            if (found.Count >= 3)
            {
                long sum = 0;
                foreach (var name in found)
                {
                    var (b, _, _) = FileSystemHelper.MeasurePath(Path.Combine(programsDir, name!), CancellationToken.None);
                    sum += b;
                }
                overlaps.Add(new FolderOverviewItem(
                    $"Multiple Code Editors Installed ({found.Count})",
                    programsDir,
                    sum,
                    $"Installed side-by-side: {string.Join(", ", found)}"));
            }
        }

        // 4. Visual Studio side-by-side editions
        var vsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft Visual Studio");
        if (Directory.Exists(vsDir))
        {
            var editions = Directory.EnumerateDirectories(vsDir, "*", SearchOption.AllDirectories)
                .Where(d => Path.GetFileName(d) is "Community" or "Professional" or "Enterprise" or "Insiders")
                .ToList();
            if (editions.Count > 1)
            {
                overlaps.Add(new FolderOverviewItem(
                    $"Visual Studio Side-by-Side ({editions.Count} editions)",
                    vsDir,
                    0,
                    $"Multiple editions detected: {string.Join(", ", editions.Select(e => Path.GetFileName(Path.GetDirectoryName(e)) + "\\" + Path.GetFileName(e)))}"));
            }
        }

        return overlaps;
    }

    private static void CheckMultiVersionDir(List<FolderOverviewItem> list, string dir, string label)
    {
        if (!Directory.Exists(dir)) return;
        var subs = Directory.EnumerateDirectories(dir).ToList();
        if (subs.Count <= 1) return;
        var (bytes, _, _) = FileSystemHelper.MeasurePath(dir, CancellationToken.None);
        list.Add(new FolderOverviewItem(
            $"{label} ({subs.Count} versions)",
            dir,
            bytes,
            $"Versions: {string.Join(", ", subs.Select(Path.GetFileName))}"));
    }

    private static void ComputePercentages(DriveTreeNode parent)
    {
        foreach (var child in parent.Children)
        {
            var pct = parent.SizeBytes > 0 ? (double)child.SizeBytes / parent.SizeBytes * 100.0 : 0.0;
            ComputePercentagesInternal(child, pct);
        }
    }

    private static void ComputePercentagesInternal(DriveTreeNode node, double pctOfParent)
    {
        node.PercentOfParent = pctOfParent;
        foreach (var child in node.Children)
        {
            var childPct = node.SizeBytes > 0 ? (double)child.SizeBytes / node.SizeBytes * 100.0 : 0.0;
            ComputePercentagesInternal(child, childPct);
        }
    }

    public static (long CachesAndBloatBytes, long AiAndSdkBytes, long ProtectedOsBytes, int BloatFolderCount) SummarizeTree(DriveTreeNode root)
    {
        long bloat = 0, aiSdk = 0, os = 0;
        int bloatCount = 0;

        void Walk(DriveTreeNode n)
        {
            if (n.CategoryTag is "Build Bloat" or "Safe Cache" or "Build / Dependencies" or "Scratch / Cache")
            {
                bloat += n.SizeBytes;
                bloatCount++;
                return;
            }
            if (n.CategoryTag is "AI / Models" or "IDE / SDK")
            {
                aiSdk += n.SizeBytes;
                return;
            }
            if (n.CategoryTag is "Protected OS" or "Windows OS" or "Windows System")
            {
                os += n.SizeBytes;
                return;
            }
            foreach (var c in n.Children) Walk(c);
        }

        foreach (var child in root.Children) Walk(child);
        return (bloat, aiSdk, os, bloatCount);
    }

    private static string ClassifyFolderTag(string fullPath, string name, string userProfile)
    {
        if (name.Equals("CrossDevice", StringComparison.OrdinalIgnoreCase)) return "Virtual / Link";
        if (BuildAndVenvNames.Contains(name)) return "Build Bloat";
        if (DynamicScratchNames.Contains(name) ||
            name.EndsWith("-updater", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("D3DSCache", StringComparison.OrdinalIgnoreCase))
        {
            return "Safe Cache";
        }
        if (name.Equals(".ollama", StringComparison.OrdinalIgnoreCase) ||
            fullPath.Contains(@"\.ollama", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Ultralytics", StringComparison.OrdinalIgnoreCase) ||
            name.Equals(".keras", StringComparison.OrdinalIgnoreCase))
        {
            return "AI / Models";
        }
        if (fullPath.Contains(@"\Android\Sdk", StringComparison.OrdinalIgnoreCase) ||
            name.Equals(".gradle", StringComparison.OrdinalIgnoreCase) ||
            name.Equals(".nuget", StringComparison.OrdinalIgnoreCase) ||
            name.Equals(".dartServer", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("flutter", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Pub", StringComparison.OrdinalIgnoreCase))
        {
            return "IDE / SDK";
        }
        if (fullPath.StartsWith(@"C:\Windows", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Recovery", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase))
        {
            return "Protected OS";
        }
        if (fullPath.StartsWith(@"C:\Program Files", StringComparison.OrdinalIgnoreCase) ||
            fullPath.Contains(@"\AppData\Local\Programs", StringComparison.OrdinalIgnoreCase))
        {
            return "Installed Apps";
        }
        if (fullPath.StartsWith(Path.Combine(userProfile, "Downloads"), StringComparison.OrdinalIgnoreCase)) return "Downloads";
        if (fullPath.StartsWith(Path.Combine(userProfile, "Videos"), StringComparison.OrdinalIgnoreCase) ||
            fullPath.StartsWith(Path.Combine(userProfile, "Pictures"), StringComparison.OrdinalIgnoreCase) ||
            fullPath.StartsWith(Path.Combine(userProfile, "Documents"), StringComparison.OrdinalIgnoreCase))
        {
            return "Media & Docs";
        }
        if (fullPath.StartsWith(Path.Combine(userProfile, "AppData"), StringComparison.OrdinalIgnoreCase)) return "AppData";
        return "Folder";
    }

    private static bool IsRootSystemFile(string path)
    {
        var name = Path.GetFileName(path);
        return name.Equals("pagefile.sys", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("hiberfil.sys", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("swapfile.sys", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsProtectedFolder(string fullPath, string name)
    {
        if (ProtectedRootNames.Contains(name)) return true;
        if (fullPath.StartsWith(@"C:\Windows", StringComparison.OrdinalIgnoreCase)) return true;
        if (fullPath.StartsWith(@"C:\Program Files", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
