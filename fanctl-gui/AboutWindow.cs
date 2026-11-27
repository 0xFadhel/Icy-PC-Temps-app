using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Button = System.Windows.Controls.Button;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Cursors = System.Windows.Input.Cursors;
using FontFamily = System.Windows.Media.FontFamily;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;

namespace FanCtl.Gui;

/// <summary>Small glass "About" dialog: app blurb plus clickable GitHub / website / email links.</summary>
public sealed class AboutWindow : Window
{
    private const string Author = "0xFadhel";
    private const string GitHubUrl = "https://github.com/0xFadhel";
    private const string WebsiteUrl = "https://0xbh.com";
    private const string Email = "0x@0xbh.com";

    private Button _updBtn = null!;
    private TextBlock _updStatus = null!;
    private UpdateInfo? _upd;

    public AboutWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI");

        var card = new Border
        {
            Width = 300,
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1.2),
            Background = Grad("#C8223047", "#B4101A28", "#C00B1420"),
            BorderBrush = Grad("#807FE3FF", "#265CC8FF", "#145CC8FF"),
            Padding = new Thickness(16),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            { BlurRadius = 28, ShadowDepth = 0, Opacity = 0.6, Color = ColorOf("#0A1420") },
        };

        var root = new StackPanel();

        // header with close
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var close = new Button
        {
            Content = "✕",
            Foreground = B("#8FA7BB"),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            FontSize = 13,
            Width = 22,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
        };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock { Text = "❄", Foreground = B("#7FE3FF"), FontSize = 20, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = System.Windows.VerticalAlignment.Center });
        title.Children.Add(new TextBlock { Text = "Icy PC Temps", Foreground = B("#EAF6FF"), FontSize = 17, FontWeight = FontWeights.SemiBold, VerticalAlignment = System.Windows.VerticalAlignment.Center });
        header.Children.Add(title);
        header.MouseLeftButtonDown += (_, _) => { try { DragMove(); } catch { /* not draggable right now */ } };
        root.Children.Add(header);

        root.Children.Add(new TextBlock
        {
            Text = "Full control of your motherboard fans — live gauges, temperature-curve profiles, and one-click Auto-Detect for any PC.",
            Foreground = B("#C4D6E4"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4),
        });
        root.Children.Add(new TextBlock
        {
            Text = $"Version {AppInfo.Version}  ·  by " + Author,
            Foreground = B("#8FA7BB"), FontSize = 11,
            Margin = new Thickness(0, 0, 0, 10),
        });

        root.Children.Add(new Border { Height = 1, Background = B("#2240A0FF"), Margin = new Thickness(0, 0, 0, 10) });

        root.Children.Add(LinkRow("GitHub", "github.com/" + Author, GitHubUrl));
        root.Children.Add(LinkRow("Website", "0xbh.com", WebsiteUrl));
        root.Children.Add(LinkRow("Email", Email, "mailto:" + Email));

        root.Children.Add(new Border { Height = 1, Background = B("#2240A0FF"), Margin = new Thickness(0, 11, 0, 11) });

        _updBtn = MakeButton("Check for updates", "#FF1C2A3C", "#E8F3FC");
        _updBtn.Click += CheckUpdates_Click;
        root.Children.Add(_updBtn);

        _updStatus = new TextBlock
        {
            Foreground = B("#8FA7BB"), FontSize = 11, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 7, 0, 0),
        };
        root.Children.Add(_updStatus);

        card.Child = root;
        Content = card;
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        // If a newer release is already known, this click acts on it.
        if (_upd is { IsNewer: true } u)
        {
            if (u.ExeAssetUrl != null)
            {
                _updBtn.IsEnabled = false;
                _updStatus.Foreground = B("#8FA7BB");
                _updStatus.Text = "Downloading v" + u.LatestVersion + "… the app will restart.";
                var err = await UpdateChecker.DownloadAndInstallAsync(u.ExeAssetUrl);
                if (err != null) { _updStatus.Foreground = B("#FFB07A"); _updStatus.Text = "Update failed: " + err; _updBtn.IsEnabled = true; }
            }
            else Open(u.PageUrl);
            return;
        }

        _updBtn.IsEnabled = false;
        _updStatus.Foreground = B("#8FA7BB");
        _updStatus.Text = "Checking GitHub…";
        try
        {
            var info = await UpdateChecker.CheckAsync();
            _upd = info;
            if (info.IsNewer)
            {
                _updStatus.Foreground = B("#9FE6C0");
                _updStatus.Text = $"Update available: v{info.LatestVersion} (you have v{AppInfo.Version}).";
                _updBtn.Content = info.ExeAssetUrl != null ? $"Download & install v{info.LatestVersion}" : "Open release page";
            }
            else
            {
                _updStatus.Text = $"You're on the latest version (v{AppInfo.Version}).";
            }
        }
        catch (Exception ex)
        {
            _updStatus.Foreground = B("#FFB07A");
            _updStatus.Text = "Couldn't check for updates — " + ex.Message;
        }
        finally { _updBtn.IsEnabled = true; }
    }

    private Button MakeButton(string text, string bg, string fg)
    {
        var b = new Button
        {
            Content = text, Foreground = B(fg), Background = B(bg),
            BorderBrush = B("#4D5FD0FF"), BorderThickness = new Thickness(1),
            FontSize = 12, FontWeight = FontWeights.SemiBold, Height = 32,
            Cursor = Cursors.Hand,
        };
        b.Template = RoundButtonTemplate();
        return b;
    }

    private static ControlTemplate RoundButtonTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        content.SetValue(ContentPresenter.VerticalAlignmentProperty, System.Windows.VerticalAlignment.Center);
        border.AppendChild(content);
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }

    private FrameworkElement LinkRow(string label, string display, string target)
    {
        var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var lbl = new TextBlock
        {
            Text = label,
            Foreground = B("#8FA7BB"),
            FontSize = 12,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
        };
        Grid.SetColumn(lbl, 0);

        var link = new TextBlock
        {
            Text = display,
            Foreground = B("#5FD0FF"),
            FontSize = 12,
            Cursor = Cursors.Hand,
            TextDecorations = TextDecorations.Underline,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        link.MouseLeftButtonUp += (_, _) => Open(target);
        link.MouseEnter += (_, _) => link.Foreground = B("#9BE6FF");
        link.MouseLeave += (_, _) => link.Foreground = B("#5FD0FF");
        Grid.SetColumn(link, 1);

        grid.Children.Add(lbl);
        grid.Children.Add(link);
        return grid;
    }

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch { /* no handler; ignore */ }
    }

    private static System.Windows.Media.Brush B(string hex) =>
        (System.Windows.Media.Brush)new BrushConverter().ConvertFromString(hex)!;

    private static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString(hex)!;

    private static LinearGradientBrush Grad(string top, string mid, string bottom) =>
        new(new GradientStopCollection
        {
            new GradientStop(ColorOf(top), 0),
            new GradientStop(ColorOf(mid), 0.5),
            new GradientStop(ColorOf(bottom), 1),
        }, new Point(0, 0), new Point(0, 1));
}
