using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SafeDriveCleaner.Helpers;
using SafeDriveCleaner.Models;
using SafeDriveCleaner.Services;

namespace SafeDriveCleaner.Views;

public partial class ConfirmationDialog : Window
{
    private readonly List<CleanupCandidate> _items;
    private readonly bool _requireExtraCheck;

    public IReadOnlyList<CleanupCandidate> ApprovedItems => _items.Where(i => i.IsSelected).ToList();

    public ConfirmationDialog(IEnumerable<CleanupCandidate> selectedItems, bool isDarkTheme, bool requireExtraCheckForSensitive)
    {
        InitializeComponent();
        NativeWindowHelper.ApplyWindows11Frame(this, isDarkTheme, customBorder: true);

        _requireExtraCheck = requireExtraCheckForSensitive;
        _items = selectedItems.OrderByDescending(i => i.IsSensitiveOrRisky).ThenByDescending(i => i.SizeBytes).ToList();
        ItemsList.ItemsSource = _items;
        RefreshState();
    }

    private void RefreshState()
    {
        var active = _items.Where(i => i.IsSelected).ToList();
        var totalBytes = active.Sum(i => i.SizeBytes);
        bool hasSensitive = _requireExtraCheck && active.Any(i => i.IsSensitiveOrRisky);

        SummaryText.Text = $"{active.Count} of {_items.Count} item(s) checked (locked files skipped).";
        HeaderSizePill.Text = FileSystemHelper.FormatBytes(totalBytes);
        LiveTotalText.Text = $"Selected: {active.Count} item(s) ({FileSystemHelper.FormatBytes(totalBytes)})";

        SensitiveBanner.Visibility = hasSensitive ? Visibility.Visible : Visibility.Collapsed;
        ConfirmSensitiveCheck.Visibility = hasSensitive ? Visibility.Visible : Visibility.Collapsed;

        ConfirmButton.IsEnabled = active.Count > 0 && (!hasSensitive || ConfirmSensitiveCheck.IsChecked == true);
    }

    private void ItemRow_Click(object sender, MouseButtonEventArgs e)
    {
        // Let direct checkbox press handle itself cleanly without double-toggling.
        DependencyObject? cur = e.OriginalSource as DependencyObject;
        while (cur is not null)
        {
            if (cur is CheckBox) return;
            cur = VisualTreeHelper.GetParent(cur);
        }

        if (sender is FrameworkElement fe && fe.DataContext is CleanupCandidate item)
        {
            item.IsSelected = !item.IsSelected;
            RefreshState();
        }
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _items) item.IsSelected = true;
        RefreshState();
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _items) item.IsSelected = false;
        RefreshState();
    }

    private void ItemCheckChanged(object sender, RoutedEventArgs e) => RefreshState();

    private void ConfirmSensitiveCheck_Changed(object sender, RoutedEventArgs e) => RefreshState();

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }
}
