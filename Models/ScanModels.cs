using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SafeDriveCleaner.Models;

public enum SafetyLevel
{
    ZeroRisk,
    Rebuilds,
    Optional,
    Orphaned,
    Duplicate,
    Sensitive
}

public enum CleanMode
{
    ClearContents,
    DeleteFolder,
    DeleteFile,
    EmptyRecycleBin
}

public sealed class CleanupCandidate : INotifyPropertyChanged
{
    private bool _isSelected;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public required string Category { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public string SuggestionNote { get; init; } = string.Empty;
    public required string Path { get; init; }
    public required long SizeBytes { get; init; }
    public required int FileCount { get; init; }
    public required DateTime LastModified { get; init; }
    public required SafetyLevel Safety { get; init; }
    public required CleanMode Mode { get; init; }
    public bool RequiresAdmin { get; init; }

    public bool IsSensitiveOrRisky => Safety is SafetyLevel.Sensitive or SafetyLevel.Orphaned or SafetyLevel.Duplicate or SafetyLevel.Optional;

    public string SizeDisplay => Services.FileSystemHelper.FormatBytes(SizeBytes);
    public string LastModifiedDisplay => LastModified == DateTime.MinValue ? "—" : LastModified.ToString("yyyy-MM-dd");
    public string SafetyBadge => Safety switch
    {
        SafetyLevel.ZeroRisk => "Safe",
        SafetyLevel.Rebuilds => "Cache (Rebuilds)",
        SafetyLevel.Optional => "Optional",
        SafetyLevel.Orphaned => "Leftover",
        SafetyLevel.Duplicate => "Duplicate",
        SafetyLevel.Sensitive => "Review First",
        _ => "Review"
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed class DuplicateFileItem : INotifyPropertyChanged
{
    private bool _isSelected;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public required string GroupId { get; init; }
    public required string FileName { get; init; }
    public required string FullPath { get; init; }
    public required long SizeBytes { get; init; }
    public required DateTime LastWriteTime { get; init; }
    public required string Sha256Short { get; init; }

    public string SizeDisplay => Services.FileSystemHelper.FormatBytes(SizeBytes);
    public string DateDisplay => LastWriteTime.ToString("yyyy-MM-dd HH:mm");

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed class DuplicateGroup
{
    public required string Hash { get; init; }
    public required long FileSizeBytes { get; init; }
    public ObservableCollection<DuplicateFileItem> Files { get; } = [];
    public long WastedBytes => Math.Max(0, Files.Count - 1) * FileSizeBytes;
    public string Summary => $"{Files.Count} copies × {Services.FileSystemHelper.FormatBytes(FileSizeBytes)} (Wasted: {Services.FileSystemHelper.FormatBytes(WastedBytes)})";
}

public sealed record FolderOverviewItem(
    string Name,
    string FullPath,
    long SizeBytes,
    string Note)
{
    public string SizeDisplay => Services.FileSystemHelper.FormatBytes(SizeBytes);
}

public sealed record InstalledAppInfo(
    string Name,
    string Publisher,
    string Source,
    string Location,
    string UninstallCommand = "",
    string IconPath = "");

public sealed record HistoryEntry(
    DateTime Timestamp,
    string Kind,
    string Message)
{
    public string TimeDisplay => Timestamp.ToString("HH:mm:ss");
    public string DateTimeDisplay => Timestamp.ToString("yyyy-MM-dd HH:mm:ss");
}

public sealed record CleanExecutionResult(
    int ItemsProcessed,
    long ReclaimedBytes,
    long FreeBytesBefore,
    long FreeBytesAfter,
    int DeletedEntries,
    int SkippedLockedEntries,
    IReadOnlyList<string> Logs);

public sealed record DriveSummary(
    long TotalBytes,
    long FreeBytes,
    long UsedBytes,
    bool IsAdmin);
