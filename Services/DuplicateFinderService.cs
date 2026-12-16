using System.IO;
using System.Security.Cryptography;
using SafeDriveCleaner.Models;

namespace SafeDriveCleaner.Services;

public sealed class DuplicateFinderService
{
    private static readonly HashSet<string> DefaultExcludedFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", ".venv", "venv", "build", ".dart_tool", "obj", "bin", "Library", "__pycache__"
    };

    public async Task<List<DuplicateGroup>> FindDuplicatesAsync(
        IReadOnlyList<string> roots,
        long minFileBytes,
        bool includeDevBuildFolders,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            var filesBySize = new Dictionary<long, List<string>>();

            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;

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
                                if ((file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                                if (file.Length < minFileBytes) continue;

                                if (!filesBySize.TryGetValue(file.Length, out var list))
                                {
                                    list = [];
                                    filesBySize[file.Length] = list;
                                }
                                list.Add(file.FullName);
                            }
                            catch
                            {
                                // Skip inaccessible file.
                            }
                        }

                        foreach (var sub in di.EnumerateDirectories())
                        {
                            if ((sub.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            if (!includeDevBuildFolders && DefaultExcludedFolderNames.Contains(sub.Name)) continue;
                            stack.Push(sub.FullName);
                        }
                    }
                    catch
                    {
                        // Skip inaccessible directory.
                    }
                }
            }

            var candidates = filesBySize
                .Where(kv => kv.Value.Count > 1)
                .OrderByDescending(kv => kv.Key * (kv.Value.Count - 1))
                .ToList();

            // Release unique size buckets before hashing so RAM stays low.
            filesBySize.Clear();

            var groups = new List<DuplicateGroup>();
            int processed = 0;

            foreach (var (size, filePaths) in candidates)
            {
                ct.ThrowIfCancellationRequested();
                processed++;
                progress?.Report($"Hashing size group {processed}/{candidates.Count} ({FileSystemHelper.FormatBytes(size)})...");

                var byHash = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                var parallelHashes = Helpers.RustCoreEngine.TryHashFilesParallel(filePaths);
                foreach (var path in filePaths)
                {
                    ct.ThrowIfCancellationRequested();
                    string? hash = null;
                    if (parallelHashes is null || !parallelHashes.TryGetValue(path, out hash))
                    {
                        hash = ComputeSha256(path);
                    }
                    if (hash is null) continue;

                    if (!byHash.TryGetValue(hash, out var list))
                    {
                        list = [];
                        byHash[hash] = list;
                    }
                    list.Add(path);
                }

                foreach (var (hash, dupPaths) in byHash.Where(kv => kv.Value.Count > 1))
                {
                    var group = new DuplicateGroup
                    {
                        Hash = hash,
                        FileSizeBytes = size
                    };

                    var ordered = dupPaths
                        .Select(p => new FileInfo(p))
                        .OrderByDescending(f => f.LastWriteTime)
                        .ToList();
                    for (int i = 0; i < ordered.Count; i++)
                    {
                        var f = ordered[i];
                        group.Files.Add(new DuplicateFileItem
                        {
                            GroupId = hash[..10],
                            FileName = f.Name,
                            FullPath = f.FullName,
                            SizeBytes = size,
                            LastWriteTime = f.LastWriteTime,
                            Sha256Short = hash[..10],
                            IsSelected = i > 0 // Keep newest (index 0) unchecked by default
                        });
                    }

                    groups.Add(group);
                }
            }

            candidates.Clear();
            return groups.OrderByDescending(g => g.WastedBytes).ToList();
        }, ct);
    }

    private static string? ComputeSha256(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1024 * 64);
            var hash = SHA256.HashData(stream);
            return Convert.ToHexString(hash);
        }
        catch
        {
            return null;
        }
    }
}
