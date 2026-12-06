using SafeDriveCleaner.Models;

namespace SafeDriveCleaner.Services;

public sealed class CleanupAnalysisService
{
    public async Task<CleanExecutionResult> ExecuteAsync(
        IReadOnlyList<CleanupCandidate> approvedItems,
        AppSettings settings,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            var beforeFree = FileSystemHelper.GetDriveSummary().FreeBytes;
            long reclaimed = 0;
            int deleted = 0;
            int skipped = 0;
            var logs = new List<string>();

            for (int i = 0; i < approvedItems.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var item = approvedItems[i];
                progress?.Report($"Cleaning ({i + 1}/{approvedItems.Count}): {item.Name}...");

                var (bytes, delCount, skipCount, line) = FileSystemHelper.ExecuteClean(item, ct);
                reclaimed += bytes;
                deleted += delCount;
                skipped += skipCount;

                if (skipCount == 0 || !settings.SkipLockedFilesSilently)
                {
                    logs.Add(line);
                }
                else
                {
                    logs.Add($"{line} (in-use files safely skipped)");
                }
            }

            var afterFree = FileSystemHelper.GetDriveSummary().FreeBytes;

            return new CleanExecutionResult(
                ItemsProcessed: approvedItems.Count,
                ReclaimedBytes: reclaimed,
                FreeBytesBefore: beforeFree,
                FreeBytesAfter: afterFree,
                DeletedEntries: deleted,
                SkippedLockedEntries: skipped,
                Logs: logs);
        }, ct);
    }
}
