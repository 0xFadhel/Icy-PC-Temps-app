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
using Panel = System.Windows.Controls.Panel;
using Point = System.Windows.Point;

namespace IcTmp.Gui;

/// <summary>Glass settings dialog: refresh rate, temperature unit, always-on-top, start-at-logon,
/// and temperature alarms (thresholds + auto-ramp). Exposes the edited config on Save.</summary>
public sealed class SettingsWindow : Window
{
    public AppConfig Config { get; }

    private readonly CheckBox _fahrenheit, _onTop, _logon, _alarm, _autoRamp, _nexus;
    private readonly Slider _poll, _cpuAlarm, _gpuAlarm;
    private readonly TextBlock _pollVal, _cpuVal, _gpuVal;

    public SettingsWindow(AppConfig current)
    {
        // edit a copy; caller reads Config on DialogResult == true
        Config = new AppConfig
        {
            ActiveProfile = current.ActiveProfile,
            PollMs = current.PollMs,
            Fahrenheit = current.Fahrenheit,
            AlwaysOnTop = current.AlwaysOnTop,
            AlarmEnabled = current.AlarmEnabled,
            CpuAlarmC = current.CpuAlarmC,
            GpuAlarmC = current.GpuAlarmC,
            AutoRamp = current.AutoRamp,
            NexusEnabled = current.NexusEnabled,
        };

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
            Width = 320,
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1.2),
            Background = Grad("#C8223047", "#B4101A28", "#C00B1420"),
            BorderBrush = Grad("#807FE3FF", "#265CC8FF", "#145CC8FF"),
            Padding = new Thickness(16),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            { BlurRadius = 28, ShadowDepth = 0, Opacity = 0.6, Color = ColorOf("#0A1420") },
        };

        var root = new StackPanel();

        // header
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
        title.Children.Add(new TextBlock { Text = "⚙", Foreground = B("#7FE3FF"), FontSize = 16, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = System.Windows.VerticalAlignment.Center });
        title.Children.Add(new TextBlock { Text = "Settings", Foreground = B("#EAF6FF"), FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = System.Windows.VerticalAlignment.Center });
        header.Children.Add(title);
        header.MouseLeftButtonDown += (_, _) => { try { DragMove(); } catch { } };
        root.Children.Add(header);

        // general
        root.Children.Add(Section("GENERAL"));
        (_poll, _pollVal) = SliderRow(root, "Refresh rate", Config.PollMs, 500, 5000, 250, v => $"{v / 1000.0:0.##}s");
        _fahrenheit = CheckRow(root, "Show temperatures in °F", Config.Fahrenheit);
        _onTop = CheckRow(root, "Keep widget always on top", Config.AlwaysOnTop);
        _logon = CheckRow(root, "Start automatically at logon", StartupTask.IsEnabled());

        // alarms
        root.Children.Add(Section("TEMPERATURE ALARMS"));
        _alarm = CheckRow(root, "Alert when a temperature is too high", Config.AlarmEnabled);
        (_cpuAlarm, _cpuVal) = SliderRow(root, "CPU threshold", Config.CpuAlarmC, 60, 100, 1, v => $"{v:F0}°C");
        (_gpuAlarm, _gpuVal) = SliderRow(root, "GPU threshold", Config.GpuAlarmC, 60, 100, 1, v => $"{v:F0}°C");
        _autoRamp = CheckRow(root, "Auto-boost all fans while over threshold", Config.AutoRamp);

        // iCUE Nexus (opt-in external display)
        root.Children.Add(Section("ICUE NEXUS"));
        _nexus = CheckRow(root, "Show stats on my iCUE Nexus (takes it from iCUE)", Config.NexusEnabled);

        // buttons
        var save = MakeButton("Save", "#D92F93DE", "#FFFFFF");
        save.Click += Save_Click;
        var cancel = MakeButton("Cancel", "#40223A52", "#BFD6E6");
        cancel.Click += (_, _) => { DialogResult = false; Close(); };
        var buttons = new UniformGrid { Rows = 1, Margin = new Thickness(0, 14, 0, 0) };
        cancel.Margin = new Thickness(0, 0, 4, 0);
        save.Margin = new Thickness(4, 0, 0, 0);
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        root.Children.Add(buttons);

        card.Child = root;
        Content = card;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Config.PollMs = (int)_poll.Value;
            Config.Fahrenheit = _fahrenheit.IsChecked == true;
            Config.AlwaysOnTop = _onTop.IsChecked == true;
            Config.AlarmEnabled = _alarm.IsChecked == true;
            Config.CpuAlarmC = Math.Round(_cpuAlarm.Value);
            Config.GpuAlarmC = Math.Round(_gpuAlarm.Value);
            Config.AutoRamp = _autoRamp.IsChecked == true;
            Config.NexusEnabled = _nexus.IsChecked == true;

            try { StartupTask.Set(_logon.IsChecked == true, Environment.ProcessPath ?? ""); } catch { /* best effort */ }

            DialogResult = true;
            Close();
        }
        catch { DialogResult = false; Close(); }
    }

    // --- UI helpers ---

    private static TextBlock Section(string text) => new()
    {
        Text = text, Foreground = B("#6C8398"), FontSize = 10,
        FontWeight = FontWeights.SemiBold, Margin = new Thickness(1, 10, 0, 6),
    };

    private CheckBox CheckRow(Panel host, string label, bool value)
    {
        var cb = new CheckBox
        {
            Content = label, IsChecked = value, Foreground = B("#DDE9F2"),
            FontSize = 12, Margin = new Thickness(2, 3, 0, 3), Cursor = System.Windows.Input.Cursors.Hand,
        };
        host.Children.Add(cb);
        return cb;
    }

    private (Slider, TextBlock) SliderRow(Panel host, string label, double value, double min, double max, double tick, Func<double, string> fmt)
    {
        var row = new Grid { Margin = new Thickness(2, 4, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var lbl = new TextBlock { Text = label, Foreground = B("#C4D6E4"), FontSize = 12, VerticalAlignment = System.Windows.VerticalAlignment.Center };
        var val = new TextBlock { Text = fmt(value), Foreground = B("#7FE3FF"), FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = System.Windows.VerticalAlignment.Center };
        Grid.SetColumn(val, 1);
        row.Children.Add(lbl);
        row.Children.Add(val);
        host.Children.Add(row);

        var slider = new Slider
        {
            Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max),
            TickFrequency = tick, IsSnapToTickEnabled = true, SmallChange = tick, LargeChange = tick * 4,
            Foreground = B("#4FC3F7"), Margin = new Thickness(0, 0, 0, 2),
        };
        slider.ValueChanged += (_, ev) => val.Text = fmt(ev.NewValue);
        host.Children.Add(slider);
        return (slider, val);
    }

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
