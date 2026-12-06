using System.IO;
using SafeDriveCleaner.Services;

namespace SafeDriveCleaner.Tests;

public sealed class SafeCacheScannerTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "SDC_VerTest_" + Guid.NewGuid().ToString("N"));

    public SafeCacheScannerTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public void FindOlderVersionFolders_KeepsNewestAndroidStudio_FlagsOlderOnly()
    {
        Directory.CreateDirectory(Path.Combine(_tempRoot, "AndroidStudio2026.1.2"));
        Directory.CreateDirectory(Path.Combine(_tempRoot, "AndroidStudio2026.2.3"));
        Directory.CreateDirectory(Path.Combine(_tempRoot, "AndroidStudio2026.3.1"));
        Directory.CreateDirectory(Path.Combine(_tempRoot, "Chrome"));

        var older = SafeCacheScanner.FindOlderVersionFolders(_tempRoot, @"^AndroidStudio(\d+(?:\.\d+)+)$");

        Assert.Equal(2, older.Count);
        Assert.DoesNotContain(older, o => o.Name == "AndroidStudio2026.3.1");
        Assert.All(older, o => Assert.Equal("AndroidStudio2026.3.1", o.KeptName));
    }

    [Fact]
    public void FindOlderVersionFolders_KeepsNewestNdk_WhenMultipleExist()
    {
        var ndkRoot = Path.Combine(_tempRoot, "ndk");
        Directory.CreateDirectory(Path.Combine(ndkRoot, "25.1.8937393"));
        Directory.CreateDirectory(Path.Combine(ndkRoot, "28.2.13676358"));
        Directory.CreateDirectory(Path.Combine(ndkRoot, "30.0.16248370"));

        var older = SafeCacheScanner.FindOlderVersionFolders(ndkRoot, @"^(\d+(?:\.\d+)+)$");

        Assert.Equal(2, older.Count);
        Assert.Contains(older, o => o.Name == "25.1.8937393");
        Assert.Contains(older, o => o.Name == "28.2.13676358");
        Assert.DoesNotContain(older, o => o.Name == "30.0.16248370");
    }

    [Fact]
    public void FindOlderVersionFolders_ReturnsEmpty_WhenSingleVersionExists()
    {
        var singleRoot = Path.Combine(_tempRoot, "single");
        Directory.CreateDirectory(Path.Combine(singleRoot, "AndroidStudio2026.3.1"));

        var older = SafeCacheScanner.FindOlderVersionFolders(singleRoot, @"^AndroidStudio(\d+(?:\.\d+)+)$");

        Assert.Empty(older);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true); } catch { }
    }
}
