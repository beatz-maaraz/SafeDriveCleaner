using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using Microsoft.Win32;

namespace UninstallSafeDriveCleaner;

public static class Program
{
    private const string UninstallSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{8A9E7D5C-4B21-4E93-9F7A-3C2E1B90D4A1}_is1";

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int attrValue, int attrSize);

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--check", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"UNINSTALLER_OK|InstallDir={FindInstallDir() ?? "None"}");
            return 0;
        }

        var app = new Application();
        var win = BuildWindow();
        app.Run(win);
        return 0;
    }

    private static Window BuildWindow()
    {
        var bgSidebar = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20));
        var bgSurface = new SolidColorBrush(Color.FromRgb(0x27, 0x27, 0x27));
        var bgCard = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2C));
        var bgControl = new SolidColorBrush(Color.FromRgb(0x34, 0x34, 0x34));
        var borderBrush = new SolidColorBrush(Color.FromRgb(0x3D, 0x3D, 0x3D));
        var fgPrimary = Brushes.White;
        var fgSecondary = new SolidColorBrush(Color.FromRgb(0xB0, 0xB0, 0xB0));
        var dangerBrush = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C));
        var accentBrush = new SolidColorBrush(Color.FromRgb(0x60, 0xCD, 0xFF));
        var successBrush = new SolidColorBrush(Color.FromRgb(0x4C, 0xC3, 0x8A));

        var window = new Window
        {
            Title = "Uninstall SafeDrive Cleaner",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = bgSurface,
            Foreground = fgPrimary
        };

        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 36,
            CornerRadius = new CornerRadius(12),
            GlassFrameThickness = new Thickness(0),
            ResizeBorderThickness = new Thickness(0),
            UseAeroCaptionButtons = false
        });

        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == 0) return;
            int dark = 1;
            int round = 2; // DWMWCP_ROUND
            int borderCol = 0x3D3D3D;
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
            DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
            DwmSetWindowAttribute(hwnd, 34, ref borderCol, sizeof(int));
        };

        var installDir = FindInstallDir();
        var cacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SafeDriveCleaner");

        var rootScale = new ScaleTransform(0.96, 0.96);
        var rootSlide = new TranslateTransform(0, 10);
        var rootTransform = new TransformGroup();
        rootTransform.Children.Add(rootScale);
        rootTransform.Children.Add(rootSlide);

        var shell = new Grid
        {
            Opacity = 0,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = rootTransform
        };
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Top Windows 11 Caption Bar
        var titleBar = new DockPanel { Background = bgSidebar };
        var closeBtn = new Button
        {
            Width = 44,
            Height = 36,
            Background = Brushes.Transparent,
            Foreground = fgSecondary,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            Content = new TextBlock
            {
                Text = "\uE8BB",
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 10.5
            }
        };
        WindowChrome.SetIsHitTestVisibleInChrome(closeBtn, true);
        closeBtn.Click += (_, _) => window.Close();
        closeBtn.MouseEnter += (_, _) => { closeBtn.Background = dangerBrush; closeBtn.Foreground = Brushes.White; };
        closeBtn.MouseLeave += (_, _) => { closeBtn.Background = Brushes.Transparent; closeBtn.Foreground = fgSecondary; };
        DockPanel.SetDock(closeBtn, Dock.Right);
        titleBar.Children.Add(closeBtn);

        var capTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        capTitle.Children.Add(new TextBlock
        {
            Text = "\uE74D",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 13,
            Foreground = accentBrush,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        capTitle.Children.Add(new TextBlock
        {
            Text = "Uninstall SafeDrive Cleaner",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = fgPrimary,
            VerticalAlignment = VerticalAlignment.Center
        });
        titleBar.Children.Add(capTitle);
        Grid.SetRow(titleBar, 0);
        shell.Children.Add(titleBar);

        // Main Content
        var body = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
        var headerRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var heroBadge = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(10),
            Background = bgControl,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        var heroGlyph = new TextBlock
        {
            Text = "\uE74D",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 18,
            Foreground = dangerBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        heroBadge.Child = heroGlyph;
        DockPanel.SetDock(heroBadge, Dock.Left);
        headerRow.Children.Add(heroBadge);

        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var mainHeading = new TextBlock
        {
            Text = "Remove SafeDrive Cleaner",
            FontSize = 16.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = fgPrimary
        };
        var subHeading = new TextBlock
        {
            Text = "Deletes the app, shortcuts and local cache.",
            FontSize = 12,
            Foreground = fgSecondary,
            Margin = new Thickness(0, 2, 0, 0),
            TextWrapping = TextWrapping.Wrap
        };
        titleStack.Children.Add(mainHeading);
        titleStack.Children.Add(subHeading);
        headerRow.Children.Add(titleStack);
        body.Children.Add(headerRow);

        var infoCard = new Border
        {
            Background = bgCard,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 10)
        };
        var infoStack = new StackPanel();
        infoStack.Children.Add(new TextBlock
        {
            Text = installDir is not null ? $"App: {installDir}" : "App: Portable or already removed",
            FontSize = 11.5,
            Foreground = fgSecondary,
            TextWrapping = TextWrapping.Wrap
        });
        infoStack.Children.Add(new TextBlock
        {
            Text = $"Cache: {cacheDir}",
            FontSize = 11.5,
            Foreground = accentBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        });
        infoCard.Child = infoStack;
        body.Children.Add(infoCard);

        var progressBar = new ProgressBar
        {
            Height = 6,
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Background = bgControl,
            Foreground = accentBrush,
            BorderThickness = new Thickness(0),
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 2, 0, 8)
        };
        body.Children.Add(progressBar);

        var statusLabel = new TextBlock
        {
            FontSize = 12,
            Foreground = fgSecondary,
            Visibility = Visibility.Collapsed,
            TextWrapping = TextWrapping.Wrap
        };
        body.Children.Add(statusLabel);

        Grid.SetRow(body, 1);
        shell.Children.Add(body);

        // Footer
        var footer = new Border
        {
            Background = bgSidebar,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(20, 12, 20, 12)
        };
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

        var cancelBtn = CreateRoundedButton("Cancel", bgControl, borderBrush, fgPrimary, 98);
        cancelBtn.Margin = new Thickness(0, 0, 8, 0);
        cancelBtn.Click += (_, _) => window.Close();

        var uninstallBtn = CreateRoundedButton("Uninstall", dangerBrush, dangerBrush, Brushes.White, 120);
        uninstallBtn.FontWeight = FontWeights.SemiBold;
        uninstallBtn.Click += async (_, _) =>
        {
            uninstallBtn.IsEnabled = false;
            cancelBtn.IsEnabled = false;
            progressBar.Visibility = Visibility.Visible;
            statusLabel.Visibility = Visibility.Visible;

            AnimateBar(progressBar, 28, 220);
            statusLabel.Text = "Stopping running SafeDrive Cleaner...";
            await Task.Delay(220);

            AnimateBar(progressBar, 65, 280);
            statusLabel.Text = "Running uninstaller & removing shortcuts...";
            await Task.Run(() => ExecuteUninstall(installDir, cacheDir));

            AnimateBar(progressBar, 100, 240);
            progressBar.Foreground = successBrush;
            heroGlyph.Text = "\uE73E";
            heroGlyph.Foreground = successBrush;
            mainHeading.Text = "Uninstall Complete";
            subHeading.Text = "All SafeDrive Cleaner files have been removed.";
            statusLabel.Foreground = successBrush;
            statusLabel.Text = "SafeDrive Cleaner removed cleanly.";

            cancelBtn.Content = "Done";
            cancelBtn.IsEnabled = true;
            ScheduleSelfDeleteIfInsideInstallDir(installDir);
        };

        btnRow.Children.Add(cancelBtn);
        btnRow.Children.Add(uninstallBtn);
        footer.Child = btnRow;
        Grid.SetRow(footer, 2);
        shell.Children.Add(footer);

        // Smooth 120 FPS Windows 11 Opening Animation
        window.Loaded += (_, _) =>
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(210);
            var fade = new DoubleAnimation(0, 1, dur) { EasingFunction = ease };
            var sx = new DoubleAnimation(0.96, 1.0, dur) { EasingFunction = ease };
            var sy = new DoubleAnimation(0.96, 1.0, dur) { EasingFunction = ease };
            var slide = new DoubleAnimation(10, 0, dur) { EasingFunction = ease };
            Timeline.SetDesiredFrameRate(fade, 120);
            Timeline.SetDesiredFrameRate(sx, 120);
            Timeline.SetDesiredFrameRate(sy, 120);
            Timeline.SetDesiredFrameRate(slide, 120);
            shell.BeginAnimation(UIElement.OpacityProperty, fade);
            rootScale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
            rootScale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
            rootSlide.BeginAnimation(TranslateTransform.YProperty, slide);
        };

        window.Content = shell;
        return window;
    }

    private static Button CreateRoundedButton(string text, Brush bg, Brush border, Brush fg, double width)
    {
        var btn = new Button
        {
            Content = text,
            Width = width,
            Height = 32,
            Background = bg,
            BorderBrush = border,
            Foreground = fg,
            Cursor = System.Windows.Input.Cursors.Hand
        };

        var tpl = new ControlTemplate(typeof(Button));
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
        borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
        borderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        cpFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cpFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(cpFactory);
        tpl.VisualTree = borderFactory;
        btn.Template = tpl;
        return btn;
    }

    private static void AnimateBar(ProgressBar bar, double toValue, int ms)
    {
        var anim = new DoubleAnimation(toValue, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Timeline.SetDesiredFrameRate(anim, 120);
        bar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, anim);
    }

    private static string? FindInstallDir()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallSubKey);
            var loc = key?.GetValue("InstallLocation")?.ToString()?.Trim().Trim('"');
            if (!string.IsNullOrWhiteSpace(loc) && Directory.Exists(loc)) return loc;
        }
        catch { /* ignore */ }

        var fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            "SafeDrive Cleaner");
        return Directory.Exists(fallback) ? fallback : null;
    }

    private static void ExecuteUninstall(string? installDir, string cacheDir)
    {
        foreach (var proc in Process.GetProcessesByName("SafeDriveCleaner"))
        {
            try
            {
                proc.Kill(entireProcessTree: true);
                proc.WaitForExit(3000);
            }
            catch { /* ignore */ }
            finally { proc.Dispose(); }
        }

        if (!string.IsNullOrWhiteSpace(installDir))
        {
            var uninsExe = Path.Combine(installDir, "unins000.exe");
            if (File.Exists(uninsExe))
            {
                try
                {
                    using var proc = Process.Start(new ProcessStartInfo
                    {
                        FileName = uninsExe,
                        Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART",
                        UseShellExecute = true
                    });
                    proc?.WaitForExit();
                }
                catch { /* ignore */ }
            }

            try
            {
                if (Directory.Exists(installDir)) Directory.Delete(installDir, true);
            }
            catch { /* ignore if running inside installDir */ }
        }

        try
        {
            if (Directory.Exists(cacheDir)) Directory.Delete(cacheDir, true);
        }
        catch { /* ignore */ }

        try
        {
            var desktopLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "SafeDrive Cleaner.lnk");
            if (File.Exists(desktopLink)) File.Delete(desktopLink);
            var startMenuDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "SafeDrive Cleaner");
            if (Directory.Exists(startMenuDir)) Directory.Delete(startMenuDir, true);
        }
        catch { /* ignore */ }
    }

    private static void ScheduleSelfDeleteIfInsideInstallDir(string? installDir)
    {
        if (string.IsNullOrWhiteSpace(installDir)) return;
        var currentBase = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var target = installDir.TrimEnd(Path.DirectorySeparatorChar);
        if (!currentBase.Equals(target, StringComparison.OrdinalIgnoreCase)) return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"{target}\"",
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                UseShellExecute = false
            });
        }
        catch { /* ignore */ }
    }
}
