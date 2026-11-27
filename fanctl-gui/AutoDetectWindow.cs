using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using FanCtl;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Brushes = System.Windows.Media.Brushes;
using Orientation = System.Windows.Controls.Orientation;
using FontFamily = System.Windows.Media.FontFamily;
using Point = System.Windows.Point;

namespace FanCtl.Gui;

/// <summary>Scans the current machine, shows what it found (fans, temp source, conflicting vendor
/// software), and on Apply writes fresh profiles and disables the services the user confirms.
/// Built entirely in code to match the widget's glass theme.</summary>
public sealed class AutoDetectWindow : Window
{
    private readonly HardwareManager _hw;
    private DetectResult? _result;

    private readonly StackPanel _body;
    private readonly TextBlock _status;
    private readonly Button _apply;
    private readonly List<(VendorService svc, CheckBox box)> _vendorBoxes = new();
    private readonly List<(DetectedFan fan, CheckBox box)> _fanBoxes = new();

    public AutoDetectWindow(HardwareManager hw)
    {
        _hw = hw;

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
            Width = 340,
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1.2),
            Background = Grad("#C8223047", "#B4101A28", "#C00B1420"),
            BorderBrush = Grad("#807FE3FF", "#265CC8FF", "#145CC8FF"),
            Padding = new Thickness(16),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            { BlurRadius = 28, ShadowDepth = 0, Opacity = 0.6, Color = ColorOf("#0A1420") },
        };

        _body = new StackPanel();

        // header
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var close = new Button
        {
            Content = "✕",
            Foreground = B("#8FA7BB"),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            FontSize = 13,
            Width = 22,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
        };
        close.Click += (_, _) => { DialogResult = false; Close(); };
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock { Text = "❄", Foreground = B("#7FE3FF"), FontSize = 16, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = System.Windows.VerticalAlignment.Center });
        title.Children.Add(new TextBlock { Text = "Auto-Detect", Foreground = B("#EAF6FF"), FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = System.Windows.VerticalAlignment.Center });
        header.Children.Add(title);
        header.MouseLeftButtonDown += (_, _) => { try { DragMove(); } catch { /* not draggable right now */ } };
        _body.Children.Add(header);

        _status = new TextBlock
        {
            Text = "Scanning your hardware…",
            Foreground = B("#C4D6E4"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
        };
        _body.Children.Add(_status);

        _apply = MakeButton("Apply", "#D92F93DE", "#FFFFFF");
        _apply.IsEnabled = false;
        _apply.Click += Apply_Click;
        var cancel = MakeButton("Cancel", "#40223A52", "#BFD6E6");
        cancel.Click += (_, _) => { DialogResult = false; Close(); };

        var buttons = new UniformGrid { Rows = 1, Margin = new Thickness(0, 12, 0, 0) };
        cancel.Margin = new Thickness(0, 0, 4, 0);
        _apply.Margin = new Thickness(4, 0, 0, 0);
        buttons.Children.Add(cancel);
        buttons.Children.Add(_apply);

        var outer = new StackPanel();
        outer.Children.Add(_body);
        outer.Children.Add(buttons);
        card.Child = outer;
        Content = card;

        Loaded += (_, _) => StartScan();
    }

    private void StartScan()
    {
        Task.Run(() =>
        {
            try { var r = AutoDetect.Scan(_hw); Dispatcher.Invoke(() => Populate(r)); }
            catch (Exception ex) { Dispatcher.Invoke(() => _status.Text = "Scan failed: " + ex.Message); }
        });
    }

    private void Populate(DetectResult r)
    {
        _result = r;

        _status.Text = r.FanCount == 0
            ? "No controllable fan headers were found. Make sure the PawnIO driver is installed and running."
            : $"Found {r.FanCount} header(s) on {r.Chips}; {r.ConnectedCount} look connected.\n" +
              (r.CpuTempSource != null ? $"CPU source: {r.CpuTempSource}." : "No CPU temp sensor — non-GPU fans use fixed speeds.") +
              (r.GpuTempSource != null ? $"   GPU source: {r.GpuTempSource}." : "");

        if (r.FanCount > 0)
        {
            _body.Children.Add(SectionLabel("FANS  ·  tick the ones to control"));
            var list = new StackPanel();
            foreach (var f in r.Fans)
            {
                var box = new CheckBox
                {
                    Content = $"{f.Name}   —  {f.StatusText}",
                    IsChecked = f.Include,
                    Foreground = StatusColor(f.Status),
                    FontSize = 12,
                    Margin = new Thickness(2, 2, 0, 2),
                };
                _fanBoxes.Add((f, box));
                list.Children.Add(box);
            }
            _body.Children.Add(new ScrollViewer
            {
                Content = list,
                MaxHeight = 168,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 0, 0, 4),
            });
            _apply.IsEnabled = true;
        }

        var conflicts = r.ConflictsFound.ToList();
        _body.Children.Add(SectionLabel("CONFLICTING SOFTWARE"));
        if (conflicts.Count == 0)
        {
            _body.Children.Add(new TextBlock
            {
                Text = "None found — nothing else is fighting for the fans. ❄",
                Foreground = B("#8FA7BB"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 0, 0, 2),
            });
        }
        else
        {
            _body.Children.Add(new TextBlock
            {
                Text = "These can override fanctl. Tick the ones to disable:",
                Foreground = B("#C4D6E4"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 0, 0, 5),
            });
            foreach (var v in conflicts)
            {
                string label = v.Display + (v.Running ? " (running)" : " (installed)") + (v.TouchesRgb ? " — also controls RGB" : "");
                var box = new CheckBox
                {
                    Content = label,
                    IsChecked = v.Running && !v.TouchesRgb,  // default-on for plain fan services only
                    Foreground = v.TouchesRgb ? B("#FFC14D") : B("#DDE9F2"),
                    FontSize = 12,
                    Margin = new Thickness(2, 2, 0, 2),
                };
                _vendorBoxes.Add((v, box));
                _body.Children.Add(box);
            }
        }

        if (r.FanCount > 0)
        {
            _body.Children.Add(new TextBlock
            {
                Text = "Apply backs up your current profiles, then writes fresh Silent / Balanced / Max for the ticked fans.",
                Foreground = B("#6C8398"), FontSize = 11, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 12, 0, 0),
            });
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_result == null) return;
        try
        {
            foreach (var (fan, box) in _fanBoxes) fan.Include = box.IsChecked == true;
            if (!_result.Fans.Any(f => f.Include))
            {
                _status.Text = "Tick at least one fan to control first.";
                return;
            }

            foreach (var (svc, box) in _vendorBoxes)
                if (box.IsChecked == true) AutoDetect.DisableService(svc.ServiceName);

            var profiles = AutoDetect.BuildProfiles(_result);
            AutoDetect.WriteProfiles(profiles);

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            _status.Text = "Apply failed: " + ex.Message;
        }
    }

    // --- small UI helpers ---

    private static System.Windows.Media.Brush StatusColor(FanStatus s) => s switch
    {
        FanStatus.Pump => B("#7FE3FF"),
        FanStatus.Active or FanStatus.SpunUp => B("#9FE6C0"),
        FanStatus.NoTach => B("#C4D6E4"),
        _ => B("#FFB07A"),   // NotConnected
    };

    private static TextBlock SectionLabel(string text) => new()
    {
        Text = text,
        Foreground = B("#6C8398"),
        FontSize = 10,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(1, 10, 0, 6),
    };

    private Button MakeButton(string text, string bg, string fg)
    {
        var b = new Button
        {
            Content = text,
            Foreground = B(fg),
            Background = B(bg),
            BorderBrush = B("#4D5FD0FF"),
            BorderThickness = new Thickness(1),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Height = 32,
            Cursor = System.Windows.Input.Cursors.Hand,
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

    private static System.Windows.Media.Brush B(string hex) =>
        (System.Windows.Media.Brush)new BrushConverter().ConvertFromString(hex)!;

    private static Color ColorOf(string hex) =>
        (Color)ColorConverter.ConvertFromString(hex)!;

    private static LinearGradientBrush Grad(string top, string mid, string bottom)
    {
        return new LinearGradientBrush(
            new GradientStopCollection
            {
                new GradientStop(ColorOf(top), 0),
                new GradientStop(ColorOf(mid), 0.5),
                new GradientStop(ColorOf(bottom), 1),
            },
            new Point(0, 0), new Point(0, 1));
    }
}
