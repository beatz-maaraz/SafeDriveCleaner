namespace SafeDriveCleaner.Models;

public sealed class CachedScanReport
{
    public DateTime SavedAtUtc { get; set; }
    public List<CleanupCandidate> Caches { get; set; } = [];
    public List<InstalledAppInfo> InstalledApps { get; set; } = [];
    public List<CleanupCandidate> OrphansAndExes { get; set; } = [];
    public List<CleanupCandidate> LargeItems { get; set; } = [];
    public List<FolderOverviewItem> OverviewItems { get; set; } = [];
    public List<FolderOverviewItem> AppOverlaps { get; set; } = [];
}
