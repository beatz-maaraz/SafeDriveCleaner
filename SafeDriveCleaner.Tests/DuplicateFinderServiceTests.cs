using System.IO;
using SafeDriveCleaner.Services;

namespace SafeDriveCleaner.Tests;

public sealed class DuplicateFinderServiceTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "SDC_DupTest_" + Guid.NewGuid().ToString("N"));

    public DuplicateFinderServiceTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public async Task FindDuplicatesAsync_MatchesSameSha256_IgnoresDifferentContentOfSameSize()
    {
        var payloadA = new byte[4096];
        Array.Fill(payloadA, (byte)0x41);

        var payloadB = new byte[4096];
        Array.Fill(payloadB, (byte)0x42);

        var file1 = Path.Combine(_tempRoot, "copy1.bin");
        var file2 = Path.Combine(_tempRoot, "copy2.bin");
        var diffSameSize = Path.Combine(_tempRoot, "diff.bin");
        var tiny = Path.Combine(_tempRoot, "tiny.bin");

        File.WriteAllBytes(file1, payloadA);
        File.WriteAllBytes(file2, payloadA);
        File.WriteAllBytes(diffSameSize, payloadB);
        File.WriteAllBytes(tiny, new byte[128]);

        File.SetLastWriteTime(file1, DateTime.Now.AddMinutes(-10));
        File.SetLastWriteTime(file2, DateTime.Now); // newest

        var service = new DuplicateFinderService();
        var groups = await service.FindDuplicatesAsync([_tempRoot], minFileBytes: 1024, includeDevBuildFolders: false, progress: null, CancellationToken.None);

        var group = Assert.Single(groups);
        Assert.Equal(2, group.Files.Count);
        Assert.Equal(4096, group.WastedBytes);

        // Newest copy stays unchecked, older copy is selected
        var newest = group.Files.Single(f => f.FileName == "copy2.bin");
        var older = group.Files.Single(f => f.FileName == "copy1.bin");
        Assert.False(newest.IsSelected);
        Assert.True(older.IsSelected);
    }

    [Fact]
    public async Task FindDuplicatesAsync_RespectsBuildFolderExclusionFlag()
    {
        var nodeModules = Path.Combine(_tempRoot, "node_modules");
        Directory.CreateDirectory(nodeModules);

        var bytes = new byte[2048];
        Array.Fill(bytes, (byte)0x55);
        File.WriteAllBytes(Path.Combine(_tempRoot, "root.bin"), bytes);
        File.WriteAllBytes(Path.Combine(nodeModules, "mod.bin"), bytes);

        var service = new DuplicateFinderService();
        var excluded = await service.FindDuplicatesAsync([_tempRoot], 1024, includeDevBuildFolders: false, null, CancellationToken.None);
        var included = await service.FindDuplicatesAsync([_tempRoot], 1024, includeDevBuildFolders: true, null, CancellationToken.None);

        Assert.Empty(excluded);
        Assert.Single(included);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true); } catch { }
    }
}
