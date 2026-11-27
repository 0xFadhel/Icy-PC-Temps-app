using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using IcTmp;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Brushes = System.Windows.Media.Brushes;
using Orientation = System.Windows.Controls.Orientation;
using FontFamily = System.Windows.Media.FontFamily;
using Point = System.Windows.Point;

namespace IcTmp.Gui;

/// <summary>Runs a fan-calibration sweep (each fan is driven down until it stalls to find its lowest
/// reliable speed), shows the result per fan, and on Apply writes those minimums into every profile
/// so Silent is as quiet as possible without stalling. Glass theme, built in code.</summary>
public sealed class CalibrationWindow : Window
{
    private readonly HardwareManager _hw;
    private List<CalibrationResult>? _results;

    private readonly StackPanel _body;
    private readonly TextBlock _status;
    private readonly Button _start;
    private readonly Button _apply;
    private readonly List<(CalibrationResult res, CheckBox box)> _fanBoxes = new();

    public CalibrationWindow(HardwareManager hw)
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

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var close = new Button
        {
            Content = "✕", Foreground = B("#8FA7BB"), Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand,
            FontSize = 13, Width = 22, HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
        };
        close.Click += (_, _) => { DialogResult = false; Close(); };
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock { Text = "❄", Foreground = B("#7FE3FF"), FontSize = 16, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = System.Windows.VerticalAlignment.Center });
        title.Children.Add(new TextBlock { Text = "Calibrate Fans", Foreground = B("#EAF6FF"), FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = System.Windows.VerticalAlignment.Center });
        header.Children.Add(title);
        header.MouseLeftButtonDown += (_, _) => { try { DragMove(); } catch { /* not draggable right now */ } };
        _body.Children.Add(header);

        _status = new TextBlock
        {
            Text = "This briefly drives each fan down until it stops, to find its lowest stable speed. " +
                   "Fans will spin up and down for ~15–30s — that's normal.",
            Foreground = B("#C4D6E4"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
        };
        _body.Children.Add(_status);

        _start = MakeButton("Start calibration", "#D92F93DE", "#FFFFFF");
        _start.Click += Start_Click;
        _body.Children.Add(_start);

        _apply = MakeButton("Apply min speeds", "#D92F93DE", "#FFFFFF");
        _apply.IsEnabled = false;
        _apply.Click += Apply_Click;
        var cancel = MakeButton("Close", "#40223A52", "#BFD6E6");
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
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        _start.IsEnabled = false;
        _start.Visibility = Visibility.Collapsed;
        _status.Text = "Calibrating… please wait.";
        Task.Run(() =>
        {
            try
            {
                var results = Calibration.Run(_hw, (i, total, name) =>
                    Dispatcher.Invoke(() => _status.Text = $"Calibrating {name}  ({i}/{total})…"));
                Dispatcher.Invoke(() => Populate(results));
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() => _status.Text = "Calibration failed: " + ex.Message);
            }
        });
    }

    private void Populate(List<CalibrationResult> results)
    {
        _results = results;
        int measured = results.Count(r => r.Spun);
        _status.Text = $"Done — measured {measured} of {results.Count} fan(s). " +
                       "Apply writes these minimums into every profile (quietest without stalling).";

        _body.Children.Add(SectionLabel("RESULTS  ·  tick the ones to apply"));
        var list = new StackPanel();
        foreach (var r in results)
        {
            var box = new CheckBox
            {
                Content = $"{r.Name}   —  {r.StatusText}",
                IsChecked = r.Include && r.Spun,
                IsEnabled = r.Spun,
                Foreground = r.IsPump ? B("#7FE3FF") : !r.Spun ? B("#FFB07A") : B("#9FE6C0"),
                FontSize = 12,
                Margin = new Thickness(2, 2, 0, 2),
            };
            _fanBoxes.Add((r, box));
            list.Children.Add(box);
        }
        _body.Children.Add(new ScrollViewer
        {
            Content = list,
            MaxHeight = 196,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 0, 0, 4),
        });
        _apply.IsEnabled = measured > 0;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_results == null) return;
        try
        {
            foreach (var (res, box) in _fanBoxes) res.Include = box.IsChecked == true;
            if (!_results.Any(r => r.Include && r.Spun))
            {
                _status.Text = "Nothing to apply — tick at least one measured fan.";
                return;
            }
            Calibration.ApplyMinPercents(_results, _hw);
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            _status.Text = "Apply failed: " + ex.Message;
        }
    }

    // --- helpers (shared glass styling) ---

    private static TextBlock SectionLabel(string text) => new()
    {
        Text = text, Foreground = B("#6C8398"), FontSize = 10,
        FontWeight = FontWeights.SemiBold, Margin = new Thickness(1, 10, 0, 6),
    };

    private Button MakeButton(string text, string bg, string fg)
    {
        var b = new Button
        {
            Content = text, Foreground = B(fg), Background = B(bg),
            BorderBrush = B("#4D5FD0FF"), BorderThickness = new Thickness(1),
            FontSize = 12, FontWeight = FontWeights.SemiBold, Height = 32,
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

    private static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString(hex)!;

    private static LinearGradientBrush Grad(string top, string mid, string bottom) =>
        new(new GradientStopCollection
        {
            new GradientStop(ColorOf(top), 0),
            new GradientStop(ColorOf(mid), 0.5),
            new GradientStop(ColorOf(bottom), 1),
        }, new Point(0, 0), new Point(0, 1));
}
