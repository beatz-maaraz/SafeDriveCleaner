using System.Globalization;
using System.IO;
using System.Windows.Media;
using SafeDriveCleaner.Converters;
using SafeDriveCleaner.Helpers;
using SafeDriveCleaner.Models;
using SafeDriveCleaner.Services;

namespace SafeDriveCleaner.Tests;

public sealed class V25FeatureTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "SDC_V25Test_" + Guid.NewGuid().ToString("N"));

    public V25FeatureTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public void FindInstallersMatchingInstalledInDirs_MatchesSetupExesAndIgnoresUninstalled()
    {
        var downloadsDir = Path.Combine(_tempRoot, "Downloads");
        Directory.CreateDirectory(downloadsDir);

        var vlcSetup = Path.Combine(downloadsDir, "vlc-3.0.21-win64.exe");
        var randomExe = Path.Combine(downloadsDir, "SomeRandomUtility.exe");
        var textDoc = Path.Combine(downloadsDir, "notes.txt");
        File.WriteAllBytes(vlcSetup, new byte[1024]);
        File.WriteAllBytes(randomExe, new byte[2048]);
        File.WriteAllBytes(textDoc, new byte[512]);

        var installed = new List<InstalledAppInfo>
        {
            new("VLC media player", "VideoLAN", "Desktop App", @"C:\Program Files\VideoLAN\VLC", "\"C:\\Program Files\\VideoLAN\\VLC\\uninstall.exe\""),
            new("7-Zip", "Igor Pavlov", "Desktop App", @"C:\Program Files\7-Zip", "")
        };

        var matches = UninstalledAppDetector.FindInstallersMatchingInstalledInDirs([downloadsDir], installed, CancellationToken.None);

        var match = Assert.Single(matches);
        Assert.Equal("vlc-3.0.21-win64.exe", match.Name);
        Assert.Equal("Setup EXE (Installed)", match.Category);
        Assert.Contains("VLC media player", match.Description);
    }

    [Theory]
    [InlineData(@"C:\Users\Test\.ollama\models\blobs\sha256-abc", ".bin", "AI Models (.ollama)")]
    [InlineData(@"C:\Users\Test\.cache\huggingface\hub\model.safetensors", ".safetensors", "AI Models (HuggingFace)")]
    [InlineData(@"C:\Users\Test\Downloads\llama-3-8b.gguf", ".gguf", "AI Models (Weights)")]
    [InlineData(@"C:\Users\Test\AppData\Local\Android\Sdk\system-images\android-35\system.img", ".img", "Android SDK Image/Tool")]
    [InlineData(@"C:\ProgramData\NVIDIA Corporation\Downloader\latest.exe", ".exe", "Driver / OTA Package")]
    [InlineData(@"C:\Downloads\Windows11.iso", ".iso", "Disc Image (ISO/VHD)")]
    public void ClassifyFile_IdentifiesSystemAndNonPersonalLargeFiles(string path, string ext, string expectedCategory)
    {
        var (category, _, _) = LargeFilesAndOverviewScanner.ClassifyFile(path, ext, @"C:\Users\Test");
        Assert.Equal(expectedCategory, category);
    }

    [Theory]
    [InlineData("Safe Cache")]
    [InlineData("Rebuilds")]
    [InlineData("Leftover")]
    [InlineData("AI / Models")]
    [InlineData("Protected OS")]
    public void TreeTagConverters_ReturnValidBrushes(string tag)
    {
        var fg = new TreeTagToForegroundConverter().Convert(tag, typeof(Brush), null!, CultureInfo.InvariantCulture) as SolidColorBrush;
        var bg = new TreeTagToBackgroundConverter().Convert(tag, typeof(Brush), null!, CultureInfo.InvariantCulture) as SolidColorBrush;

        Assert.NotNull(fg);
        Assert.NotNull(bg);
        Assert.NotEqual(fg!.Color, bg!.Color);
    }

    [Fact]
    public void MemoryManager_AndConverters_WorkWithoutLeaks()
    {
        var trim = MemoryManager.TrimMemory(compactLargeObjectHeap: true);
        Assert.True(trim.BeforeWorkingSetBytes > 0);
        Assert.True(trim.AfterWorkingSetBytes > 0);
        Assert.StartsWith("RAM:", MemoryManager.GetMemoryFootprintDisplay());

        var geo = new GlyphToGeometryConverter().Convert("\uE80F", typeof(Geometry), null!, CultureInfo.InvariantCulture) as Geometry;
        Assert.NotNull(geo);
        Assert.True(geo!.IsFrozen);

        var tempFile = Path.Combine(_tempRoot, "sample.exe");
        File.WriteAllBytes(tempFile, [1, 2, 3]);
        Assert.Equal(tempFile, AppIconConverter.ResolveIconFile($"\"{tempFile}\",0"));
        Assert.Null(AppIconConverter.ResolveIconFile("—"));
    }

    [Fact]
    public void ScanReportService_SavesLoadsAndPrunesDeletedFiles()
    {
        var existingFile = Path.Combine(_tempRoot, "alive.log");
        var missingFile = Path.Combine(_tempRoot, "already_deleted.log");
        File.WriteAllBytes(existingFile, [10, 20, 30]);

        var reportPath = Path.Combine(_tempRoot, "scan_report.json");
        var report = new CachedScanReport
        {
            SavedAtUtc = DateTime.UtcNow,
            Caches =
            [
                new CleanupCandidate { IsSelected = true, Category = "Temp", Name = "alive.log", Description = "Live", Path = existingFile, SizeBytes = 3, FileCount = 1, LastModified = DateTime.Now, Safety = SafetyLevel.ZeroRisk, Mode = CleanMode.DeleteFile },
                new CleanupCandidate { IsSelected = true, Category = "Temp", Name = "already_deleted.log", Description = "Gone", Path = missingFile, SizeBytes = 5, FileCount = 1, LastModified = DateTime.Now, Safety = SafetyLevel.ZeroRisk, Mode = CleanMode.DeleteFile }
            ],
            InstalledApps = [new InstalledAppInfo("SampleApp", "Pub", "Desktop App", _tempRoot, "", existingFile)]
        };

        ScanReportService.Save(report, reportPath);
        var loaded = ScanReportService.LoadAndPruneMissing(reportPath);

        Assert.NotNull(loaded);
        var alive = Assert.Single(loaded!.Caches);
        Assert.Equal(existingFile, alive.Path);
        Assert.False(alive.IsSelected); // Always resets checkboxes on load
        Assert.Single(loaded.InstalledApps);

        ScanReportService.Clear(reportPath);
        Assert.False(File.Exists(reportPath));
    }

    [Fact]
    public void SummarizeTree_AndGearIcon_ProduceExpectedMetrics()
    {
        var now = DateTime.Now;
        var root = new DriveTreeNode { Name = @"C:\", FullPath = @"C:\", SizeBytes = 1000, FileCount = 10, LastModified = now, CategoryTag = "Drive Root" };
        root.Children.Add(new DriveTreeNode { Name = "node_modules", FullPath = @"C:\proj\node_modules", SizeBytes = 300, FileCount = 3, LastModified = now, CategoryTag = "Build Bloat" });
        root.Children.Add(new DriveTreeNode { Name = ".ollama", FullPath = @"C:\Users\.ollama", SizeBytes = 400, FileCount = 2, LastModified = now, CategoryTag = "AI / Models" });
        root.Children.Add(new DriveTreeNode { Name = "Windows", FullPath = @"C:\Windows", SizeBytes = 250, FileCount = 5, LastModified = now, CategoryTag = "Protected OS" });

        var (bloat, aiSdk, os, count) = DriveTreeScannerService.SummarizeTree(root);
        Assert.Equal(300, bloat);
        Assert.Equal(400, aiSdk);
        Assert.Equal(250, os);
        Assert.Equal(1, count);

        var gear = new GlyphToGeometryConverter().Convert("\uE713", typeof(Geometry), null!, CultureInfo.InvariantCulture) as Geometry;
        Assert.NotNull(gear);
        Assert.True(gear!.Bounds.Width > 18);
    }

    [Fact]
    public void BulkObservableCollection_AndHistoryConverters_WorkCorrectly()
    {
        var bulk = new BulkObservableCollection<int>();
        int events = 0;
        bulk.CollectionChanged += (_, _) => events++;

        bulk.ReplaceAll([1, 2, 3, 4, 5]);
        Assert.Equal(5, bulk.Count);
        Assert.Equal(1, events); // Single Reset event for all 5 items

        var fg = new HistoryKindToForegroundConverter().Convert("Cleaned", typeof(Brush), null!, CultureInfo.InvariantCulture) as SolidColorBrush;
        var bg = new HistoryKindToBackgroundConverter().Convert("Cleaned", typeof(Brush), null!, CultureInfo.InvariantCulture) as SolidColorBrush;
        Assert.NotNull(fg);
        Assert.NotNull(bg);
    }

    [Fact]
    public void RustCoreEngine_FfiMeasuresAndHashesCorrectly()
    {
        Assert.True(RustCoreEngine.IsAvailable, $"Expected safedrive_core.dll to load. Engine: {RustCoreEngine.EngineDescription}");
        Assert.Contains("safedrive_core", RustCoreEngine.EngineDescription);

        var rustDir = Path.Combine(_tempRoot, "rust_bench");
        Directory.CreateDirectory(rustDir);
        var fileA = Path.Combine(rustDir, "alpha.bin");
        var fileB = Path.Combine(rustDir, "beta.bin");
        var fileC = Path.Combine(rustDir, "unique.bin");
        byte[] dupBytes = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        File.WriteAllBytes(fileA, dupBytes);
        File.WriteAllBytes(fileB, dupBytes);
        File.WriteAllBytes(fileC, [99, 98, 97]);

        Assert.True(RustCoreEngine.TryMeasurePath(rustDir, out var bytes, out var count, out var latest));
        Assert.Equal(23, bytes);
        Assert.Equal(3, count);
        Assert.True(latest > DateTime.MinValue);

        var singleHash = RustCoreEngine.TrySha256File(fileA);
        Assert.NotNull(singleHash);
        Assert.Equal(64, singleHash!.Length);

        var batch = RustCoreEngine.TryHashFilesParallel([fileA, fileB, fileC]);
        Assert.NotNull(batch);
        Assert.Equal(3, batch!.Count);
        Assert.Equal(singleHash, batch[fileA]);
        Assert.Equal(singleHash, batch[fileB]);
        Assert.NotEqual(singleHash, batch[fileC]);
        Assert.True(RustCoreEngine.TryTrimWorkingSet());
    }

    [Fact]
    public void ResolveAiModelDetails_And_FileThumbnailConverter_Work()
    {
        var manifestDir = Path.Combine(_tempRoot, ".ollama", "models", "manifests", "registry.ollama.ai", "library", "llama3.2");
        Directory.CreateDirectory(manifestDir);
        File.WriteAllText(
            Path.Combine(manifestDir, "latest"),
            """{"schemaVersion":2,"layers":[{"digest":"sha256:dde5aa3fc5ff"}]}""");

        var map = LargeFilesAndOverviewScanner.BuildOllamaManifestLookup(_tempRoot);
        Assert.True(map.TryGetValue("sha256-dde5aa3fc5ff", out var model));
        Assert.Equal("llama3.2:latest", model);

        var (ollamaName, _) = LargeFilesAndOverviewScanner.ResolveAiModelDetails(
            Path.Combine(_tempRoot, ".ollama", "models", "blobs", "sha256-dde5aa3fc5ff"),
            "sha256-dde5aa3fc5ff",
            "default",
            map);
        Assert.Equal("llama3.2:latest (Ollama)", ollamaName);

        var (hfName, _) = LargeFilesAndOverviewScanner.ResolveAiModelDetails(
            @"C:\Users\Test\.cache\huggingface\hub\models--meta-llama--Llama-3.2-1B\snapshots\1\model.safetensors",
            "model.safetensors",
            "default");
        Assert.Equal("meta-llama/Llama-3.2-1B (model.safetensors)", hfName);

        var sample = Path.Combine(_tempRoot, "preview.txt");
        File.WriteAllText(sample, "thumbnail test");
        var thumb = FileThumbnailConverter.LoadShellThumbnail(sample, 32);
        Assert.NotNull(thumb);
        Assert.True(thumb!.IsFrozen);
        FileThumbnailConverter.ClearCache();
    }

    [Fact]
    public void UninstallHelpers_NormalizeMsiAndDetectResidues()
    {
        var (msiExe, msiArgs) = UninstalledAppDetector.ParseAndNormalizeUninstallCommand("MsiExec.exe /I{12345678-1234-1234-1234-1234567890AB} /qb");
        Assert.Equal("MsiExec.exe", msiExe);
        Assert.Contains("/X{12345678-1234-1234-1234-1234567890AB}", msiArgs);

        var installDir = Path.Combine(_tempRoot, "DummyCleanApp");
        Directory.CreateDirectory(installDir);
        File.WriteAllBytes(Path.Combine(installDir, "app.dat"), new byte[256]);

        var app = new InstalledAppInfo("DummyCleanApp", "Acme", "Desktop App", installDir, $"\"{installDir}\\uninst.exe\"");
        var residues = UninstalledAppDetector.FindRelatedAppResidues(app, includeInstallLocationIfExists: true);
        Assert.Contains(residues, r => r.Path == installDir && r.SizeBytes == 256);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }
}
