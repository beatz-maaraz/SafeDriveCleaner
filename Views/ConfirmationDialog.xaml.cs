using System.Windows;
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

        SummaryText.Text = $"{active.Count} item(s) selected — locked files are skipped automatically.";
        HeaderSizePill.Text = FileSystemHelper.FormatBytes(totalBytes);
        LiveTotalText.Text = $"Selected: {active.Count} item(s) ({FileSystemHelper.FormatBytes(totalBytes)})";

        SensitiveBanner.Visibility = hasSensitive ? Visibility.Visible : Visibility.Collapsed;
        ConfirmSensitiveCheck.Visibility = hasSensitive ? Visibility.Visible : Visibility.Collapsed;

        ConfirmButton.IsEnabled = active.Count > 0 && (!hasSensitive || ConfirmSensitiveCheck.IsChecked == true);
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
