using System.IO;
using System.Text.Json;
using SafeDriveCleaner.Models;

namespace SafeDriveCleaner.Services;

public sealed class LargeFilesAndOverviewScanner
{
    private static readonly HashSet<string> DiscImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".iso", ".img", ".vhd", ".vhdx", ".esd", ".wim"
    };

    private static readonly HashSet<string> InstallerAndArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".zip", ".7z", ".rar", ".cab", ".tar", ".gz"
    };

    private static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".avi", ".mov", ".webm", ".wav", ".flac"
    };

    private static readonly HashSet<string> AiModelExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".gguf", ".safetensors", ".onnx", ".pt", ".pth", ".ckpt", ".mlmodel"
    };

    private static readonly HashSet<string> DumpAndLogExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dmp", ".mdmp", ".hdmp", ".log", ".etl", ".tmp"
    };

    private static readonly HashSet<string> SkipFolderNamesInLargeScan = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".git", ".dart_tool", "__pycache__", "venv", ".venv",
        "WinSxS", "System32", "SysWOW64", "servicing", "Assembly", "$Recycle.Bin", "System Volume Information",
        "Packages", ".nuget", "Microsoft", "Google", "Mozilla", ".vscode", ".gemini", ".agents"
    };

    public async Task<List<CleanupCandidate>> ScanLargeUserItemsAsync(
        IProgress<string>? progress,
        AppSettings settings,
        CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            var results = new List<CleanupCandidate>();
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

            long minThresholdBytes = Math.Max(10L, settings.LargeFileMinSizeMb) * 1024L * 1024L;
            long minMediaBytes = Math.Max(minThresholdBytes, 200L * 1024 * 1024);

            var scanRoots = new List<(string Label, string Root)>
            {
                ("Downloads", Path.Combine(userProfile, "Downloads")),
                ("Documents", Path.Combine(userProfile, "Documents")),
                ("Desktop", Path.Combine(userProfile, "Desktop")),
                ("Videos & Media", Path.Combine(userProfile, "Videos")),
                ("User Temp", Path.Combine(localApp, "Temp")),
                ("Ollama Models", Path.Combine(userProfile, ".ollama", "models")),
                ("HuggingFace Models", Path.Combine(userProfile, ".cache", "huggingface")),
                ("LM Studio Models", Path.Combine(userProfile, ".lmstudio", "models")),
                ("LM Studio Cache", Path.Combine(userProfile, ".cache", "lm-studio")),
                ("GPT4All Models", Path.Combine(localApp, "nomic.ai")),
                ("Android SDK Images", Path.Combine(localApp, "Android", "Sdk", "system-images")),
                ("NVIDIA Downloads", Path.Combine(programData, "NVIDIA Corporation")),
                ("NVIDIA Cache", Path.Combine(programData, "NVIDIA")),
                ("Package Cache", Path.Combine(programData, "Package Cache")),
                ("Windows Temp", Path.Combine(windowsDir, "Temp")),
                ("Windows Logs", Path.Combine(windowsDir, "Logs")),
                ("Windows Minidump", Path.Combine(windowsDir, "Minidump")),
                ("Windows Update Cache", Path.Combine(windowsDir, "SoftwareDistribution", "Download"))
            };

            // Also include non-OS root folders on C:\ (e.g., C:\Temp, C:\AMD, etc.)
            var skipTopRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Windows", "Program Files", "Program Files (x86)", "ProgramData", "Users", "Recovery", "System Volume Information", "$Recycle.Bin"
            };
            if (Directory.Exists(@"C:\"))
            {
                foreach (var topDir in Directory.EnumerateDirectories(@"C:\"))
                {
                    var di = new DirectoryInfo(topDir);
                    if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (skipTopRoots.Contains(di.Name)) continue;
                    scanRoots.Add((di.Name, topDir));
                }
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ollamaMap = BuildOllamaManifestLookup(userProfile);

            foreach (var (label, root) in scanRoots)
            {
                if (!Directory.Exists(root)) continue;
                progress?.Report($"Scanning {label} for large and unwanted files...");

                var stack = new Stack<string>();
                stack.Push(root);

                while (stack.Count > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    var current = stack.Pop();

                    try
                    {
                        var di = new DirectoryInfo(current);
                        if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;

                        foreach (var file in di.EnumerateFiles())
                        {
                            ct.ThrowIfCancellationRequested();
                            try
                            {
                                if (file.Length < minThresholdBytes) continue;
                                if ((file.Attributes & FileAttributes.ReparsePoint) != 0) continue;

                                var ext = file.Extension;
                                bool isDiscImage = DiscImageExtensions.Contains(ext);
                                bool isInstallerOrArchive = InstallerAndArchiveExtensions.Contains(ext);
                                bool isAiModel = AiModelExtensions.Contains(ext)
                                                 || file.FullName.Contains(@"\.ollama\models\", StringComparison.OrdinalIgnoreCase)
                                                 || file.FullName.Contains(@"\huggingface\", StringComparison.OrdinalIgnoreCase)
                                                 || file.FullName.Contains(@"\lm-studio\", StringComparison.OrdinalIgnoreCase)
                                                 || file.FullName.Contains(@"\.lmstudio\", StringComparison.OrdinalIgnoreCase);
                                bool isDumpOrLog = DumpAndLogExtensions.Contains(ext);
                                bool isLargeMedia = MediaExtensions.Contains(ext) && file.Length >= minMediaBytes;
                                bool isOtherLarge = file.Length >= Math.Max(minThresholdBytes * 2, 150L * 1024 * 1024);

                                if (!isDiscImage && !isInstallerOrArchive && !isAiModel && !isDumpOrLog && !isLargeMedia && !isOtherLarge)
                                {
                                    continue;
                                }

                                if (!seen.Add(file.FullName)) continue;

                                var (category, suggestion, safety) = ClassifyFile(file.FullName, ext, userProfile);
                                var (displayName, resolvedNote) = ResolveAiModelDetails(file.FullName, file.Name, suggestion, ollamaMap);
                                results.Add(new CleanupCandidate
                                {
                                    IsSelected = false,
                                    Category = category,
                                    Name = displayName,
                                    Description = $"{FileSystemHelper.FormatBytes(file.Length)} ({(string.IsNullOrEmpty(ext) ? "FILE" : ext.ToUpperInvariant().TrimStart('.'))})",
                                    SuggestionNote = resolvedNote,
                                    Path = file.FullName,
                                    SizeBytes = file.Length,
                                    FileCount = 1,
                                    LastModified = file.LastWriteTime,
                                    Safety = safety,
                                    Mode = CleanMode.DeleteFile
                                });
                            }
                            catch
                            {
                                // Skip inaccessible file.
                            }
                        }

                        foreach (var sub in di.EnumerateDirectories())
                        {
                            if ((sub.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            if (SkipFolderNamesInLargeScan.Contains(sub.Name)) continue;
                            stack.Push(sub.FullName);
                        }
                    }
                    catch
                    {
                        // Skip inaccessible directory.
                    }
                }
            }

            return results.OrderByDescending(r => r.SizeBytes).ToList();
        }, ct);
    }

    public async Task<List<FolderOverviewItem>> ScanDriveOverviewAsync(
        IProgress<string>? progress,
        CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            var items = new List<FolderOverviewItem>();
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            var topTargets = new (string Name, string Path, string Note)[]
            {
                ("Downloads", Path.Combine(userProfile, "Downloads"), "User downloads (check for ISOs, installers & old archives)"),
                ("Documents", Path.Combine(userProfile, "Documents"), "User documents & local projects"),
                ("Pictures", Path.Combine(userProfile, "Pictures"), "Personal photos (protected)"),
                ("Videos", Path.Combine(userProfile, "Videos"), "Personal videos (protected)"),
                ("Music", Path.Combine(userProfile, "Music"), "Personal audio (protected)"),
                ("AppData\\Local", Path.Combine(userProfile, "AppData", "Local"), "Local apps, SDKs & caches"),
                ("AppData\\Roaming", Path.Combine(userProfile, "AppData", "Roaming"), "Roaming app configs & UnityHub"),
                ("Program Files", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Installed 64-bit applications"),
                ("Program Files (x86)", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Installed 32-bit applications & SDKs"),
                ("ProgramData", Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Shared app/driver data (e.g. NVIDIA, Package Cache)")
            };

            foreach (var (name, path, note) in topTargets)
            {
                ct.ThrowIfCancellationRequested();
                if (!Directory.Exists(path)) continue;
                progress?.Report($"Measuring {name}...");
                var (bytes, _, _) = FileSystemHelper.MeasurePath(path, ct);
                items.Add(new FolderOverviewItem(name, path, bytes, note));
            }

            var crossDevice = Path.Combine(userProfile, "CrossDevice");
            if (Directory.Exists(crossDevice))
            {
                items.Add(new FolderOverviewItem(
                    "CrossDevice (Virtual Phone Link)",
                    crossDevice,
                    0,
                    "Virtual/remote phone mount — protected, not taking local SSD space."));
            }

            return items.OrderByDescending(i => i.SizeBytes).ToList();
        }, ct);
    }

    public static (string Category, string Suggestion, SafetyLevel Safety) ClassifyFile(string fullPath, string ext, string userProfile)
    {
        if (fullPath.Contains(@"\.ollama\models\", StringComparison.OrdinalIgnoreCase))
        {
            return ("AI Models (.ollama)",
                "Local Ollama LLM weight blob — delete via 'ollama rm' or here if unused.",
                SafetyLevel.Optional);
        }

        if (fullPath.Contains(@"\huggingface\", StringComparison.OrdinalIgnoreCase))
        {
            return ("AI Models (HuggingFace)",
                "Cached Hugging Face model weights — re-downloadable whenever needed.",
                SafetyLevel.Optional);
        }

        if (fullPath.Contains(@"\.lmstudio\", StringComparison.OrdinalIgnoreCase) ||
            fullPath.Contains(@"\lm-studio\", StringComparison.OrdinalIgnoreCase) ||
            AiModelExtensions.Contains(ext))
        {
            return ("AI Models (Weights)",
                "Downloaded local AI model weights (.gguf / .safetensors / .onnx) — safe to delete if no longer needed.",
                SafetyLevel.Optional);
        }

        if (fullPath.Contains(@"\Android\Sdk\", StringComparison.OrdinalIgnoreCase))
        {
            return ("Android SDK Image/Tool",
                "Large Android SDK / emulator image — re-downloadable from SDK Manager.",
                SafetyLevel.Optional);
        }

        if (fullPath.Contains(@"\ProgramData\NVIDIA", StringComparison.OrdinalIgnoreCase))
        {
            return ("Driver / OTA Package",
                "NVIDIA cached update/driver artifact — safe to remove if driver is installed.",
                SafetyLevel.Optional);
        }

        if (fullPath.Contains(@"\ProgramData\Package Cache", StringComparison.OrdinalIgnoreCase))
        {
            return ("System MSI Cache",
                "Windows/Visual Studio installer cache — keep unless repairing VS is not needed.",
                SafetyLevel.Sensitive);
        }

        if (DiscImageExtensions.Contains(ext))
        {
            return ("Disc Image (ISO/VHD)",
                "OS or VM disc image — delete only if you don't need it for bootable USB/VM.",
                SafetyLevel.Sensitive);
        }

        if (DumpAndLogExtensions.Contains(ext))
        {
            return ("Logs / Crash Dumps",
                "Large log, trace, or crash dump file — usually safe to remove.",
                SafetyLevel.ZeroRisk);
        }

        if (InstallerAndArchiveExtensions.Contains(ext))
        {
            return ("Installer / Archive",
                "Setup file or compressed archive — safe to delete if already installed.",
                SafetyLevel.Sensitive);
        }

        if (MediaExtensions.Contains(ext))
        {
            return ("Video / Media",
                "Personal video/audio file — review before removing.",
                SafetyLevel.Sensitive);
        }

        var scope = fullPath.StartsWith(userProfile, StringComparison.OrdinalIgnoreCase) ? "User" : "System/App";
        return ($"Other Large File ({scope})",
            "Large data file or package — inspect location before deleting.",
            SafetyLevel.Sensitive);
    }

    public static Dictionary<string, string> BuildOllamaManifestLookup(string userProfile)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var manifestsRoot = Path.Combine(userProfile, ".ollama", "models", "manifests");
        if (!Directory.Exists(manifestsRoot)) return map;

        try
        {
            foreach (var manifestFile in Directory.EnumerateFiles(manifestsRoot, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var rel = Path.GetRelativePath(manifestsRoot, manifestFile);
                    var parts = rel.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
                    // Typical layout: registry.ollama.ai\library\<model>\<tag>
                    string modelLabel = parts.Length >= 2
                        ? $"{parts[^2]}:{parts[^1]}"
                        : Path.GetFileName(manifestFile);

                    using var doc = JsonDocument.Parse(File.ReadAllText(manifestFile));
                    if (doc.RootElement.TryGetProperty("layers", out var layers) && layers.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var layer in layers.EnumerateArray())
                        {
                            if (layer.TryGetProperty("digest", out var digEl))
                            {
                                var dig = digEl.GetString()?.Replace(':', '-');
                                if (!string.IsNullOrWhiteSpace(dig))
                                {
                                    map.TryAdd(dig, modelLabel);
                                }
                            }
                        }
                    }

                    if (doc.RootElement.TryGetProperty("config", out var cfg) &&
                        cfg.TryGetProperty("digest", out var cfgDig))
                    {
                        var dig = cfgDig.GetString()?.Replace(':', '-');
                        if (!string.IsNullOrWhiteSpace(dig))
                        {
                            map.TryAdd(dig, modelLabel);
                        }
                    }
                }
                catch
                {
                    // Skip malformed manifest.
                }
            }
        }
        catch
        {
            // Skip inaccessible manifests directory.
        }

        return map;
    }

    public static (string DisplayName, string Note) ResolveAiModelDetails(
        string fullPath,
        string fileName,
        string defaultNote,
        IReadOnlyDictionary<string, string>? ollamaManifestMap = null)
    {
        if (fullPath.Contains(@"\.ollama\models\", StringComparison.OrdinalIgnoreCase))
        {
            if (ollamaManifestMap is not null && ollamaManifestMap.TryGetValue(fileName, out var modelName))
            {
                return ($"{modelName} (Ollama)", $"Ollama model '{modelName}' — {fileName}");
            }
            return ($"Ollama Blob ({(fileName.Length > 18 ? fileName[..18] : fileName)})", defaultNote);
        }

        const string hfMarker = "models--";
        int hfIdx = fullPath.IndexOf(hfMarker, StringComparison.OrdinalIgnoreCase);
        if (hfIdx >= 0)
        {
            var tail = fullPath[(hfIdx + hfMarker.Length)..];
            int slash = tail.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
            var repoSegment = slash > 0 ? tail[..slash] : tail;
            var repoName = repoSegment.Replace("--", "/");
            if (!string.IsNullOrWhiteSpace(repoName))
            {
                return ($"{repoName} ({fileName})", $"Hugging Face model '{repoName}' — {fileName}");
            }
        }

        if (fullPath.Contains(@"\lm-studio\", StringComparison.OrdinalIgnoreCase) ||
            fullPath.Contains(@"\.lmstudio\", StringComparison.OrdinalIgnoreCase))
        {
            var parent = Path.GetFileName(Path.GetDirectoryName(fullPath) ?? string.Empty);
            var grandParent = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(fullPath) ?? string.Empty) ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(parent) && !parent.Equals("models", StringComparison.OrdinalIgnoreCase))
            {
                var label = string.IsNullOrWhiteSpace(grandParent) || grandParent.Equals("models", StringComparison.OrdinalIgnoreCase)
                    ? parent
                    : $"{grandParent}/{parent}";
                return ($"{label} ({fileName})", $"LM Studio model '{label}' — {fileName}");
            }
        }

        return (fileName, defaultNote);
    }
}
