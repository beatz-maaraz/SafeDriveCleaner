using System.Windows;
using System.Windows.Media;
using SafeDriveCleaner.Helpers;

namespace SafeDriveCleaner.Views;

public enum NoticeKind
{
    Info,
    Success,
    Warning,
    Error
}

public partial class NoticeDialog : Window
{
    public NoticeDialog(string title, string message, NoticeKind kind, bool isDarkTheme)
    {
        InitializeComponent();
        NativeWindowHelper.ApplyWindows11Frame(this, isDarkTheme, customBorder: true);

        Title = title;
        HeadingText.Text = title;
        BodyText.Text = message;

        switch (kind)
        {
            case NoticeKind.Success:
                IconPath.Data = Geometry.Parse("M 4,12.5 L 9.5,18 L 20,6.5");
                IconPath.Stroke = new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99));
                IconBadge.Background = new SolidColorBrush(Color.FromArgb(0x26, 0x34, 0xD3, 0x99));
                break;
            case NoticeKind.Warning:
                IconPath.Data = Geometry.Parse("M 12,3 L 22,20 H 2 Z M 12,9.5 V 14 M 12,16.8 V 17.2");
                IconPath.Stroke = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));
                IconBadge.Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFB, 0xBF, 0x24));
                break;
            case NoticeKind.Error:
                IconPath.Data = Geometry.Parse("M 6,6 L 18,18 M 18,6 L 6,18");
                IconPath.Stroke = new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71));
                IconBadge.Background = new SolidColorBrush(Color.FromArgb(0x26, 0xF8, 0x71, 0x71));
                break;
            default:
                IconPath.Data = Geometry.Parse("M 12,2.5 A 9.5,9.5 0 1 0 12,21.5 A 9.5,9.5 0 1 0 12,2.5 M 12,11 V 16 M 12,7.8 V 8.2");
                break;
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    public static void ShowNotice(Window? owner, string title, string message, NoticeKind kind, bool isDarkTheme)
    {
        var dlg = new NoticeDialog(title, message, kind, isDarkTheme);
        if (owner is not null && owner.IsVisible) dlg.Owner = owner;
        else dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dlg.ShowDialog();
    }
}
