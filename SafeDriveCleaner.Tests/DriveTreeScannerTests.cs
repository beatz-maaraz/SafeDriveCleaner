using System.Diagnostics;
using System.IO;
using SafeDriveCleaner.Services;

namespace SafeDriveCleaner.Tests;

public sealed class DriveTreeScannerTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "SDC_TreeTest_" + Guid.NewGuid().ToString("N"));

    public DriveTreeScannerTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public async Task ScanFullTreeAsync_BuildsSortedTreeWithPercentages_AndDetectsBuildAndScratchBloat()
    {
        var userRoot = Path.Combine(_tempRoot, "User");
        var projectA = Path.Combine(userRoot, "Projects", "MyApp");
        var nodeModules = Path.Combine(projectA, "node_modules");
        var scratch = Path.Combine(userRoot, ".tool", "scratch");
        var appDataCache = Path.Combine(userRoot, "AppData", "Local", "SomeApp", "Cache");
        var normalDocs = Path.Combine(userRoot, "Documents");

        Directory.CreateDirectory(nodeModules);
        Directory.CreateDirectory(scratch);
        Directory.CreateDirectory(appDataCache);
        Directory.CreateDirectory(normalDocs);

        File.WriteAllBytes(Path.Combine(nodeModules, "pkg.bin"), new byte[12000]);
        File.WriteAllBytes(Path.Combine(scratch, "staged.msi"), new byte[8000]);
        File.WriteAllBytes(Path.Combine(appDataCache, "c.dat"), new byte[5000]);
        File.WriteAllBytes(Path.Combine(normalDocs, "notes.txt"), new byte[2000]);

        var scanner = new DriveTreeScannerService();
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var report = await scanner.ScanFullTreeAsync(
            userRoot,
            known,
            progress: null,
            CancellationToken.None,
            minNodeBytes: 1024,
            maxTreeDepth: 4,
            userProfileOverride: userRoot,
            minBloatBytes: 2048);

        Assert.Equal(27000, report.RootNode.SizeBytes);
        Assert.Equal(4, report.RootNode.FileCount);
        Assert.True(report.RootNode.Children.Count >= 3);

        // Largest child is Projects (12,000 bytes)
        Assert.Equal("Projects", report.RootNode.Children[0].Name);
        Assert.True(report.RootNode.Children[0].PercentOfParent > 40.0);

        // Heuristic bloat detected node_modules, scratch, and AppData Cache
        Assert.Contains(report.DynamicBloatItems, b => b.Path == nodeModules && b.Category == "Build & Venv Bloat");
        Assert.Contains(report.DynamicBloatItems, b => b.Path == scratch);
        Assert.Contains(report.DynamicBloatItems, b => b.Path == appDataCache && b.Category == "Deep Scan (App Cache/Log)");
    }

    [Fact]
    public async Task ScanFullTreeAsync_SkipsAlreadyKnownPaths_AndMarksJunctionsVirtual()
    {
        var userRoot = Path.Combine(_tempRoot, "User2");
        var project = Path.Combine(userRoot, "Projects", "App");
        var buildDir = Path.Combine(project, "build");
        var externalTarget = Path.Combine(_tempRoot, "ExternalPhone");
        var junctionDir = Path.Combine(userRoot, "CrossDevice");

        Directory.CreateDirectory(buildDir);
        Directory.CreateDirectory(externalTarget);
        File.WriteAllBytes(Path.Combine(buildDir, "out.apk"), new byte[5000]);
        File.WriteAllBytes(Path.Combine(externalTarget, "movie.mp4"), new byte[90000]);

        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c mklink /J \"{junctionDir}\" \"{externalTarget}\"",
            CreateNoWindow = true,
            UseShellExecute = false
        });
        proc?.WaitForExit();

        var scanner = new DriveTreeScannerService();
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { buildDir };

        var report = await scanner.ScanFullTreeAsync(
            userRoot,
            known,
            progress: null,
            CancellationToken.None,
            minNodeBytes: 512,
            maxTreeDepth: 4,
            userProfileOverride: userRoot,
            minBloatBytes: 1024);

        // ExternalPhone (90,000 bytes) must NOT be counted in userRoot
        Assert.Equal(5000, report.RootNode.SizeBytes);
        var virtualNode = Assert.Single(report.RootNode.Children, c => c.Name == "CrossDevice");
        Assert.True(virtualNode.IsVirtualMount);
        Assert.Equal(0, virtualNode.SizeBytes);

        // buildDir was already in known set so should not be duplicated
        Assert.DoesNotContain(report.DynamicBloatItems, b => b.Path == buildDir);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true); } catch { }
    }
}
