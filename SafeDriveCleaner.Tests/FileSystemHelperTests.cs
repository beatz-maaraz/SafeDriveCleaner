using System.Diagnostics;
using System.IO;
using SafeDriveCleaner.Models;
using SafeDriveCleaner.Services;

namespace SafeDriveCleaner.Tests;

public sealed class FileSystemHelperTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "SDC_Test_" + Guid.NewGuid().ToString("N"));

    public FileSystemHelperTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1024, "1.00 KB")]
    [InlineData(1048576, "1.00 MB")]
    [InlineData(1073741824, "1.00 GB")]
    public void FormatBytes_FormatsExpectedUnits(long bytes, string expected)
    {
        Assert.Equal(expected, FileSystemHelper.FormatBytes(bytes));
    }

    [Fact]
    public void MeasurePath_SkipsDirectoryJunctions_AndMeasuresRealFiles()
    {
        var realDir = Path.Combine(_tempRoot, "real");
        var externalDir = Path.Combine(_tempRoot, "external");
        Directory.CreateDirectory(realDir);
        Directory.CreateDirectory(externalDir);

        File.WriteAllBytes(Path.Combine(realDir, "a.bin"), new byte[1024]);
        File.WriteAllBytes(Path.Combine(externalDir, "huge.bin"), new byte[50000]);

        var junctionPath = Path.Combine(realDir, "link_to_external");
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c mklink /J \"{junctionPath}\" \"{externalDir}\"",
            CreateNoWindow = true,
            UseShellExecute = false
        });
        proc?.WaitForExit();

        var (bytes, files, _) = FileSystemHelper.MeasurePath(realDir, CancellationToken.None);

        Assert.Equal(1024, bytes);
        Assert.Equal(1, files);
    }

    [Fact]
    public void ExecuteClean_SkipsLockedFile_AndDeletesUnlockedSibling()
    {
        var cacheDir = Path.Combine(_tempRoot, "cache");
        Directory.CreateDirectory(cacheDir);
        var lockedPath = Path.Combine(cacheDir, "locked.tmp");
        var freePath = Path.Combine(cacheDir, "free.tmp");

        File.WriteAllBytes(lockedPath, new byte[2048]);
        File.WriteAllBytes(freePath, new byte[4096]);

        using var lockStream = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var candidate = new CleanupCandidate
        {
            Category = "Temp",
            Name = "Test Cache",
            Description = "Test",
            Path = cacheDir,
            SizeBytes = 6144,
            FileCount = 2,
            LastModified = DateTime.Now,
            Safety = SafetyLevel.ZeroRisk,
            Mode = CleanMode.ClearContents
        };

        var (reclaimed, deleted, skipped, _) = FileSystemHelper.ExecuteClean(candidate, CancellationToken.None);

        Assert.Equal(4096, reclaimed);
        Assert.Equal(1, deleted);
        Assert.Equal(1, skipped);
        Assert.False(File.Exists(freePath));
        Assert.True(File.Exists(lockedPath));
    }

    [Fact]
    public void ExecuteClean_DeleteFolder_RemovesFolderCompletely()
    {
        var orphanDir = Path.Combine(_tempRoot, "orphan");
        Directory.CreateDirectory(Path.Combine(orphanDir, "nested"));
        File.WriteAllBytes(Path.Combine(orphanDir, "nested", "data.bin"), new byte[1500]);

        var candidate = new CleanupCandidate
        {
            Category = "Orphaned",
            Name = "orphan",
            Description = "Test orphan",
            Path = orphanDir,
            SizeBytes = 1500,
            FileCount = 1,
            LastModified = DateTime.Now,
            Safety = SafetyLevel.Orphaned,
            Mode = CleanMode.DeleteFolder
        };

        var (reclaimed, deleted, skipped, _) = FileSystemHelper.ExecuteClean(candidate, CancellationToken.None);

        Assert.Equal(1500, reclaimed);
        Assert.Equal(1, deleted);
        Assert.Equal(0, skipped);
        Assert.False(Directory.Exists(orphanDir));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true); } catch { }
    }
}
