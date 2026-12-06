using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using SafeDriveCleaner.Services;

namespace SafeDriveCleaner.Models;

public sealed class DriveTreeNode : INotifyPropertyChanged
{
    private bool _isExpanded;
    private bool _isSelected;

    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public required long SizeBytes { get; init; }
    public required int FileCount { get; init; }
    public required DateTime LastModified { get; init; }
    public double PercentOfParent { get; set; }
    public string CategoryTag { get; init; } = string.Empty;
    public bool IsFolder { get; init; } = true;
    public bool IsVirtualMount { get; init; }
    public bool IsSystemProtected { get; init; }

    public ObservableCollection<DriveTreeNode> Children { get; } = [];

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            OnPropertyChanged();
        }
    }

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

    public string SizeDisplay => IsVirtualMount ? "Virtual" : FileSystemHelper.FormatBytes(SizeBytes);
    public string PercentDisplay => IsVirtualMount ? "—" : $"{PercentOfParent:N1}%";
    public string ModifiedDisplay => LastModified == DateTime.MinValue ? "—" : LastModified.ToString("yyyy-MM-dd");

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
