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
                IconGlyph.Text = "\uE73E";
                IconGlyph.Foreground = new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99));
                break;
            case NoticeKind.Warning:
                IconGlyph.Text = "\uE7BA";
                IconGlyph.Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));
                break;
            case NoticeKind.Error:
                IconGlyph.Text = "\uEA39";
                IconGlyph.Foreground = new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71));
                break;
            default:
                IconGlyph.Text = "\uE946";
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
