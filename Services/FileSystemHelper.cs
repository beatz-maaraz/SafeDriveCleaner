using System.Diagnostics;
using System.IO;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Security.Principal;
using SafeDriveCleaner.Models;

namespace SafeDriveCleaner.Services;

public static class FileSystemHelper
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("Shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    [DllImport("Shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBinW(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    private const uint SHERB_NOCONFIRMATION = 0x00000001;
    private const uint SHERB_NOPROGRESSUI = 0x00000002;
    private const uint SHERB_NOSOUND = 0x00000004;

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool RestartAsAdmin()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath)) return false;

        var startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = true,
            Verb = "runas"
        };

        try
        {
            Process.Start(startInfo);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static DriveSummary GetDriveSummary(string driveRoot = @"C:\")
    {
        var drive = new DriveInfo(driveRoot);
        var total = drive.TotalSize;
        var free = drive.AvailableFreeSpace;
        return new DriveSummary(total, free, total - free, IsAdministrator());
    }

    public static (long Bytes, int FileCount, DateTime LastModified) MeasurePath(string path, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(path)) return (0, 0, DateTime.MinValue);

        if (File.Exists(path))
        {
            try
            {
                var fi = new FileInfo(path);
                return (fi.Length, 1, fi.LastWriteTime);
            }
            catch
            {
                return (0, 0, DateTime.MinValue);
            }
        }

        if (!Directory.Exists(path)) return (0, 0, DateTime.MinValue);

        long totalBytes = 0;
        int fileCount = 0;
        DateTime latest = DateTime.MinValue;

        try
        {
            var rootInfo = new DirectoryInfo(path);
            if ((rootInfo.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return (0, 0, DateTime.MinValue);
            }
            latest = rootInfo.LastWriteTime;
        }
        catch
        {
            return (0, 0, DateTime.MinValue);
        }

        if (!ct.IsCancellationRequested &&
            Helpers.RustCoreEngine.TryMeasurePath(path, out var rustBytes, out var rustFiles, out var rustLatest))
        {
            return (rustBytes, rustFiles, rustLatest > latest ? rustLatest : latest);
        }

        var enumOptions = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            BufferSize = 16384
        };

        try
        {
            var enumerable = new FileSystemEnumerable<(long Length, DateTime LastWriteUtc)>(
                path,
                (ref FileSystemEntry entry) => (entry.Length, entry.LastWriteTimeUtc.UtcDateTime),
                enumOptions)
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory,
                ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                {
                    ct.ThrowIfCancellationRequested();
                    return (entry.Attributes & FileAttributes.ReparsePoint) == 0;
                }
            };

            foreach (var item in enumerable)
            {
                ct.ThrowIfCancellationRequested();
                totalBytes += item.Length;
                fileCount++;
                var localTime = item.LastWriteUtc.ToLocalTime();
                if (localTime > latest) latest = localTime;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Ignore inaccessible/protected directories.
        }

        return (totalBytes, fileCount, latest);
    }

    public static (long SizeBytes, int ItemCount) GetRecycleBinStats(string root = @"C:\")
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        var hr = SHQueryRecycleBinW(root, ref info);
        return hr == 0 ? (info.i64Size, (int)Math.Min(int.MaxValue, info.i64NumItems)) : (0, 0);
    }

    public static bool EmptyRecycleBin(string root = @"C:\")
    {
        var hr = SHEmptyRecycleBinW(IntPtr.Zero, root, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
        return hr == 0;
    }

    public static (long ReclaimedBytes, int DeletedEntries, int SkippedLocked, string LogLine) ExecuteClean(
        CleanupCandidate item,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (item.Mode == CleanMode.EmptyRecycleBin)
        {
            var (beforeBytes, count) = GetRecycleBinStats();
            if (beforeBytes == 0 && count == 0)
            {
                return (0, 0, 0, "Recycle Bin already empty.");
            }
            var ok = EmptyRecycleBin();
            return ok
                ? (beforeBytes, count, 0, $"Emptied Recycle Bin ({FormatBytes(beforeBytes)}, {count} items).")
                : (0, 0, count, "Failed to empty Recycle Bin (some items may be locked).");
        }

        if (item.Mode == CleanMode.DeleteFile)
        {
            if (!File.Exists(item.Path))
            {
                return (0, 0, 0, $"Skipped missing file: {item.Path}");
            }
            try
            {
                var len = new FileInfo(item.Path).Length;
                File.SetAttributes(item.Path, FileAttributes.Normal);
                File.Delete(item.Path);
                return (len, 1, 0, $"Deleted file: {item.Path} ({FormatBytes(len)})");
            }
            catch (Exception ex)
            {
                return (0, 0, 1, $"Locked/denied: {item.Path} ({ex.Message})");
            }
        }

        if (!Directory.Exists(item.Path))
        {
            return (0, 0, 0, $"Skipped missing folder: {item.Path}");
        }

        var (deletedBytes, deletedCount, skippedCount) = DeleteDirectoryContents(item.Path, ct);

        if (item.Mode == CleanMode.DeleteFolder && skippedCount == 0)
        {
            try
            {
                Directory.Delete(item.Path, recursive: true);
            }
            catch
            {
                skippedCount++;
            }
        }

        var status = skippedCount == 0
            ? $"Cleaned {item.Name}: reclaimed {FormatBytes(deletedBytes)} ({deletedCount} files)."
            : $"Partially cleaned {item.Name}: reclaimed {FormatBytes(deletedBytes)} ({deletedCount} files, {skippedCount} locked/protected skipped).";

        return (deletedBytes, deletedCount, skippedCount, status);
    }

    private static (long DeletedBytes, int DeletedFiles, int SkippedEntries) DeleteDirectoryContents(string rootPath, CancellationToken ct)
    {
        long reclaimed = 0;
        int deletedFiles = 0;
        int skipped = 0;

        var root = new DirectoryInfo(rootPath);
        if ((root.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            return (0, 0, 1);
        }

        foreach (var file in SafeEnumerateFiles(root))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var len = file.Length;
                if ((file.Attributes & FileAttributes.ReadOnly) != 0)
                {
                    file.Attributes = FileAttributes.Normal;
                }
                file.Delete();
                reclaimed += len;
                deletedFiles++;
            }
            catch
            {
                skipped++;
            }
        }

        foreach (var sub in SafeEnumerateDirectories(root))
        {
            ct.ThrowIfCancellationRequested();
            if ((sub.Attributes & FileAttributes.ReparsePoint) != 0) continue;

            var (subBytes, subFiles, subSkipped) = DeleteDirectoryContents(sub.FullName, ct);
            reclaimed += subBytes;
            deletedFiles += subFiles;
            skipped += subSkipped;

            if (subSkipped == 0)
            {
                try
                {
                    sub.Delete(recursive: false);
                }
                catch
                {
                    skipped++;
                }
            }
        }

        return (reclaimed, deletedFiles, skipped);
    }

    private static IEnumerable<FileInfo> SafeEnumerateFiles(DirectoryInfo dir)
    {
        try { return dir.EnumerateFiles().ToList(); }
        catch { return []; }
    }

    private static IEnumerable<DirectoryInfo> SafeEnumerateDirectories(DirectoryInfo dir)
    {
        try { return dir.EnumerateDirectories().ToList(); }
        catch { return []; }
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{value:N0} {units[unit]}" : $"{value:N2} {units[unit]}";
    }
}
