using System.IO;
using System.Text.Json;
using SafeDriveCleaner.Models;

namespace SafeDriveCleaner.Services;

public static class ScanReportService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public static string ReportFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SafeDriveCleaner",
        "scan_report.json");

    public static void Save(CachedScanReport report, string? customPath = null)
    {
        try
        {
            var path = customPath ?? ReportFilePath;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(report, JsonOptions));
        }
        catch
        {
            // Ignore non-fatal cache save errors.
        }
    }

    public static CachedScanReport? LoadAndPruneMissing(string? customPath = null)
    {
        try
        {
            var path = customPath ?? ReportFilePath;
            if (!File.Exists(path)) return null;

            var json = File.ReadAllText(path);
            var report = JsonSerializer.Deserialize<CachedScanReport>(json, JsonOptions);
            if (report is null) return null;

            report.Caches = PruneMissing(report.Caches);
            report.OrphansAndExes = PruneMissing(report.OrphansAndExes);
            report.LargeItems = PruneMissing(report.LargeItems);
            report.OverviewItems = report.OverviewItems
                .Where(o => Directory.Exists(o.FullPath))
                .ToList();
            return report;
        }
        catch
        {
            return null;
        }
    }

    public static void Clear(string? customPath = null)
    {
        try
        {
            var path = customPath ?? ReportFilePath;
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Ignore delete failures.
        }
    }

    public static string GetReportSummary(string? customPath = null)
    {
        try
        {
            var path = customPath ?? ReportFilePath;
            if (!File.Exists(path)) return "No saved scan report yet (first deep scan creates one).";
            var fi = new FileInfo(path);
            return $"Saved {fi.LastWriteTime:yyyy-MM-dd HH:mm} ({FileSystemHelper.FormatBytes(fi.Length)})";
        }
        catch
        {
            return "Saved report status unavailable.";
        }
    }

    private static List<CleanupCandidate> PruneMissing(List<CleanupCandidate> items)
    {
        var live = new List<CleanupCandidate>(items.Count);
        foreach (var item in items)
        {
            item.IsSelected = false;
            if (item.Mode == CleanMode.EmptyRecycleBin || Directory.Exists(item.Path) || File.Exists(item.Path))
            {
                live.Add(item);
            }
        }
        return live;
    }
}
