using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using FanCtl;
using Button = System.Windows.Controls.Button;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Cursors = System.Windows.Input.Cursors;
using FontFamily = System.Windows.Media.FontFamily;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;

namespace FanCtl.Gui;

/// <summary>A visual, interactive fan-curve editor built in code to match the glass widget.
/// Drag points on a temperature-vs-% graph, add (double-click) or remove (right-click) them, watch
/// a live operating-point dot track the fan's real temperature source, pick that source, or switch
/// the fan to a fixed speed / BIOS-auto. Saving writes the rule back to the active profile.</summary>
public sealed class CurveEditorWindow : Window
{
    private readonly HardwareManager _hw;
    private readonly Profile _profile;
    private readonly FanRule _rule;
    private readonly FanInfo _fan;

    private readonly List<CurvePoint> _points;
    private readonly List<string> _sources;
    private string? _source;
    private int _srcIndex;
    private string _mode;

    // plot geometry (device-independent units inside a fixed-size canvas)
    private const double TMin = 20, TMax = 100;
    private const double PlotLeft = 32, PlotTop = 10, PlotW = 286, PlotH = 156;

    private Canvas _plot = null!;
    private Polyline _curve = null!;
    private readonly List<Ellipse> _handles = new();
    private Ellipse _live = null!;
    private Line _liveGuide = null!;
    private TextBlock _liveLabel = null!;
    private TextBlock _dragLabel = null!;
    private int _dragIndex = -1;

    private StackPanel _curvePanel = null!, _fixedPanel = null!, _autoPanel = null!;
    private Button _srcBtn = null!;
    private Slider _fixedSlider = null!;
    private TextBlock _fixedVal = null!;
    private readonly Dictionary<string, Button> _modeButtons = new();

    private readonly DispatcherTimer _preview;

    public CurveEditorWindow(HardwareManager hw, Profile profile, FanRule rule, FanInfo fan)
    {
        _hw = hw; _profile = profile; _rule = rule; _fan = fan;

        _mode = (rule.Mode ?? "curve").ToLowerInvariant();
        if (_mode is not ("curve" or "fixed" or "auto")) _mode = "curve";
        _points = rule.Curve.Select(p => new CurvePoint { Temp = p.Temp, Percent = p.Percent })
                            .OrderBy(p => p.Temp).ToList();
        _sources = _hw.Temperatures().Select(t => t.Name)
                      .Where(n => !string.IsNullOrWhiteSpace(n)).Distinct()
                      .OrderBy(n => n).ToList();
        _source = rule.Source;
        _srcIndex = (_source != null) ? Math.Max(0, _sources.IndexOf(_source)) : 0;
        if (_source == null && _sources.Count > 0) _source = _sources[_srcIndex];

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI");
        Title = "Edit curve";

        var card = new Border
        {
            Width = 372,
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1.2),
            Background = Grad("#C8223047", "#B4101A28", "#C00B1420"),
            BorderBrush = Grad("#807FE3FF", "#265CC8FF", "#145CC8FF"),
            Padding = new Thickness(16),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            { BlurRadius = 28, ShadowDepth = 0, Opacity = 0.6, Color = ColorOf("#0A1420") },
        };

        var root = new StackPanel();
        root.Children.Add(BuildHeader());
        root.Children.Add(BuildModeRow());
        root.Children.Add(BuildCurvePanel());
        root.Children.Add(BuildFixedPanel());
        root.Children.Add(BuildAutoPanel());
        root.Children.Add(BuildButtons());
        card.Child = root;
        Content = card;

        RebuildHandles();
        UpdateCurve();
        ApplyMode();

        _preview = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _preview.Tick += (_, _) => UpdateLive();
        Loaded += (_, _) => { _preview.Start(); UpdateLive(); };
        Closed += (_, _) => _preview.Stop();
    }

    // ---- layout ----

    private FrameworkElement BuildHeader()
    {
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var close = new Button
        {
            Content = "✕", Foreground = B("#8FA7BB"), Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Cursor = Cursors.Hand, FontSize = 13, Width = 22,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
        };
        close.Click += (_, _) => { DialogResult = false; Close(); };
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);

        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock { Text = "❄", Foreground = B("#7FE3FF"), FontSize = 16, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = System.Windows.VerticalAlignment.Center });
        title.Children.Add(new TextBlock
        {
            Text = "Edit curve — " + _fan.Name, Foreground = B("#EAF6FF"), FontSize = 15,
            FontWeight = FontWeights.SemiBold, VerticalAlignment = System.Windows.VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 250,
        });
        header.Children.Add(title);
        header.MouseLeftButtonDown += (_, _) => { try { DragMove(); } catch { /* not draggable right now */ } };
        return header;
    }

    private FrameworkElement BuildModeRow()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
        foreach (var (key, label) in new[] { ("curve", "Curve"), ("fixed", "Fixed"), ("auto", "Auto") })
        {
            var b = MakeButton(label, "#40223A52", "#BFD6E6");
            b.Width = 84; b.Height = 28; b.Margin = new Thickness(0, 0, 6, 0);
            string k = key;
            b.Click += (_, _) => { _mode = k; ApplyMode(); };
            _modeButtons[key] = b;
            row.Children.Add(b);
        }
        return row;
    }

    private FrameworkElement BuildCurvePanel()
    {
        _curvePanel = new StackPanel();

        // temperature-source picker (cycle button — themed, no raw ComboBox)
        _srcBtn = MakeButton("", "#40223A52", "#DDE9F2");
        _srcBtn.Height = 28; _srcBtn.Margin = new Thickness(0, 8, 0, 0);
        _srcBtn.Click += (_, _) => CycleSource();
        _srcBtn.ToolTip = "Temperature this curve follows — click to change";
        UpdateSrcButton();
        _curvePanel.Children.Add(_srcBtn);

        // plot
        _plot = new Canvas { Width = PlotLeft + PlotW + 8, Height = PlotTop + PlotH + 22, Background = B("#120B1C33") };
        _plot.MouseLeftButtonDown += Plot_Down;
        DrawGrid();
        DrawMinMax();

        _curve = new Polyline { Stroke = B("#4FC3F7"), StrokeThickness = 2.5, StrokeLineJoin = PenLineJoin.Round };
        System.Windows.Controls.Panel.SetZIndex(_curve, 10);
        _plot.Children.Add(_curve);

        _liveGuide = new Line { Stroke = B("#66FFC14D"), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 3 }, Visibility = Visibility.Collapsed };
        System.Windows.Controls.Panel.SetZIndex(_liveGuide, 20);
        _plot.Children.Add(_liveGuide);

        _live = new Ellipse { Width = 11, Height = 11, Fill = B("#FFC14D"), Stroke = B("#1A0E20"), StrokeThickness = 1.5, Visibility = Visibility.Collapsed };
        System.Windows.Controls.Panel.SetZIndex(_live, 25);
        _plot.Children.Add(_live);

        _dragLabel = new TextBlock { Foreground = B("#EAF6FF"), FontSize = 11, Background = B("#CC0B1C33"), Padding = new Thickness(4, 1, 4, 1), Visibility = Visibility.Collapsed };
        System.Windows.Controls.Panel.SetZIndex(_dragLabel, 100);
        _plot.Children.Add(_dragLabel);

        var plotBorder = new Border
        {
            CornerRadius = new CornerRadius(10), Background = B("#140B1C33"),
            BorderBrush = B("#2240A0FF"), BorderThickness = new Thickness(1),
            Padding = new Thickness(4), Margin = new Thickness(0, 8, 0, 0), Child = _plot,
        };
        _curvePanel.Children.Add(plotBorder);

        _curvePanel.Children.Add(new TextBlock
        {
            Text = "Drag points to shape the curve  ·  double-click to add  ·  right-click to remove",
            Foreground = B("#6C8398"), FontSize = 10, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 7, 0, 0),
        });

        _liveLabel = new TextBlock { Foreground = B("#FFC14D"), FontSize = 11, Margin = new Thickness(2, 3, 0, 0) };
        _curvePanel.Children.Add(_liveLabel);

        return _curvePanel;
    }

    private FrameworkElement BuildFixedPanel()
    {
        _fixedPanel = new StackPanel { Visibility = Visibility.Collapsed };
        _fixedPanel.Children.Add(new TextBlock
        {
            Text = "Run this fan at a constant speed (recommended for pumps).",
            Foreground = B("#C4D6E4"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 8),
        });
        _fixedSlider = new Slider
        {
            Minimum = 0, Maximum = 100, Value = Math.Clamp(_rule.FixedPercent, 0, 100),
            SmallChange = 1, LargeChange = 5, Foreground = B("#4FC3F7"), IsSnapToTickEnabled = false,
        };
        _fixedVal = new TextBlock
        {
            Text = $"{_rule.FixedPercent:F0}%", Foreground = B("#EAF6FF"), FontSize = 15,
            FontWeight = FontWeights.SemiBold, HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 2),
        };
        _fixedSlider.ValueChanged += (_, e) => _fixedVal.Text = $"{e.NewValue:F0}%";
        _fixedPanel.Children.Add(_fixedSlider);
        _fixedPanel.Children.Add(_fixedVal);
        return _fixedPanel;
    }

    private FrameworkElement BuildAutoPanel()
    {
        _autoPanel = new StackPanel { Visibility = Visibility.Collapsed };
        _autoPanel.Children.Add(new TextBlock
        {
            Text = "Released to the motherboard's BIOS automatic control. Icy PC Temps won't manage this header.",
            Foreground = B("#C4D6E4"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 2),
        });
        return _autoPanel;
    }

    private FrameworkElement BuildButtons()
    {
        var cancel = MakeButton("Cancel", "#40223A52", "#BFD6E6");
        cancel.Click += (_, _) => { DialogResult = false; Close(); };
        var save = MakeButton("Save", "#D92F93DE", "#FFFFFF");
        save.Click += (_, _) => Save();

        var grid = new UniformGrid { Rows = 1, Margin = new Thickness(0, 14, 0, 0) };
        cancel.Margin = new Thickness(0, 0, 4, 0);
        save.Margin = new Thickness(4, 0, 0, 0);
        grid.Children.Add(cancel);
        grid.Children.Add(save);
        return grid;
    }

    // ---- plot drawing ----

    private double X(double temp) => PlotLeft + (Math.Clamp(temp, TMin, TMax) - TMin) / (TMax - TMin) * PlotW;
    private double Y(double pct) => PlotTop + (1 - Math.Clamp(pct, 0, 100) / 100.0) * PlotH;
    private double TempAt(double x) => TMin + (x - PlotLeft) / PlotW * (TMax - TMin);
    private double PctAt(double y) => (1 - (y - PlotTop) / PlotH) * 100.0;

    private void DrawGrid()
    {
        var grid = B("#22436380");
        var lab = B("#5E7488");
        for (int t = 20; t <= 100; t += 20)
        {
            double x = X(t);
            _plot.Children.Add(new Line { X1 = x, X2 = x, Y1 = PlotTop, Y2 = PlotTop + PlotH, Stroke = grid, StrokeThickness = 1 });
            var tb = new TextBlock { Text = t + "°", Foreground = lab, FontSize = 9 };
            Canvas.SetLeft(tb, x - 8); Canvas.SetTop(tb, PlotTop + PlotH + 3);
            _plot.Children.Add(tb);
        }
        for (int p = 0; p <= 100; p += 25)
        {
            double y = Y(p);
            _plot.Children.Add(new Line { X1 = PlotLeft, X2 = PlotLeft + PlotW, Y1 = y, Y2 = y, Stroke = grid, StrokeThickness = 1 });
            var tb = new TextBlock { Text = p + "%", Foreground = lab, FontSize = 9 };
            Canvas.SetLeft(tb, 2); Canvas.SetTop(tb, y - 7);
            _plot.Children.Add(tb);
        }
    }

    private void DrawMinMax()
    {
        foreach (var (val, txt) in new[] { (_rule.MinPercent, "min"), (_rule.MaxPercent, "max") })
        {
            if (val <= 0 || val >= 100) continue;
            double y = Y(val);
            _plot.Children.Add(new Line
            {
                X1 = PlotLeft, X2 = PlotLeft + PlotW, Y1 = y, Y2 = y,
                Stroke = B("#553FD2FF"), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 2, 3 },
            });
            var tb = new TextBlock { Text = txt, Foreground = B("#6C8398"), FontSize = 8 };
            Canvas.SetLeft(tb, PlotLeft + PlotW - 20); Canvas.SetTop(tb, y - 10);
            _plot.Children.Add(tb);
        }
    }

    private void RebuildHandles()
    {
        foreach (var h in _handles) _plot.Children.Remove(h);
        _handles.Clear();
        for (int i = 0; i < _points.Count; i++)
        {
            var h = new Ellipse
            {
                Width = 13, Height = 13, Fill = B("#4FC3F7"), Stroke = B("#EAF6FF"),
                StrokeThickness = 1.5, Cursor = Cursors.SizeAll, Tag = i,
            };
            System.Windows.Controls.Panel.SetZIndex(h, 50);
            h.MouseLeftButtonDown += Handle_Down;
            h.MouseMove += Handle_Move;
            h.MouseLeftButtonUp += Handle_Up;
            h.MouseRightButtonUp += Handle_RightUp;
            _plot.Children.Add(h);
            _handles.Add(h);
            PositionHandle(h, i);
        }
    }

    private void PositionHandle(Ellipse h, int i)
    {
        Canvas.SetLeft(h, X(_points[i].Temp) - h.Width / 2);
        Canvas.SetTop(h, Y(_points[i].Percent) - h.Height / 2);
    }

    private void UpdateCurve()
    {
        if (_points.Count == 0) { _curve.Points = new PointCollection(); return; }
        var pc = new PointCollection { new Point(PlotLeft, Y(_points[0].Percent)) };
        foreach (var p in _points) pc.Add(new Point(X(p.Temp), Y(p.Percent)));
        pc.Add(new Point(PlotLeft + PlotW, Y(_points[^1].Percent)));
        _curve.Points = pc;
    }

    // ---- interaction ----

    private void Handle_Down(object sender, MouseButtonEventArgs e)
    {
        var s = (Ellipse)sender;
        _dragIndex = (int)s.Tag;
        s.CaptureMouse();
        ShowDragLabel(_dragIndex);
        e.Handled = true;
    }

    private void Handle_Move(object sender, MouseEventArgs e)
    {
        if (_dragIndex < 0) return;
        var s = (Ellipse)sender;
        if ((int)s.Tag != _dragIndex) return;

        var pos = e.GetPosition(_plot);
        double temp = Math.Clamp(TempAt(pos.X), TMin, TMax);
        double pct = Math.Clamp(PctAt(pos.Y), 0, 100);
        int i = _dragIndex;
        if (i > 0) temp = Math.Max(temp, _points[i - 1].Temp + 1);
        if (i < _points.Count - 1) temp = Math.Min(temp, _points[i + 1].Temp - 1);

        _points[i].Temp = Math.Round(temp);
        _points[i].Percent = Math.Round(pct);
        PositionHandle(s, i);
        UpdateCurve();
        ShowDragLabel(i);
    }

    private void Handle_Up(object sender, MouseButtonEventArgs e)
    {
        _dragIndex = -1;
        ((Ellipse)sender).ReleaseMouseCapture();
        _dragLabel.Visibility = Visibility.Collapsed;
        UpdateLive();
    }

    private void Handle_RightUp(object sender, MouseButtonEventArgs e)
    {
        int i = (int)((Ellipse)sender).Tag;
        if (_points.Count > 2)
        {
            _points.RemoveAt(i);
            RebuildHandles();
            UpdateCurve();
        }
        e.Handled = true;
    }

    private void Plot_Down(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2) return;
        var pos = e.GetPosition(_plot);
        if (pos.X < PlotLeft || pos.X > PlotLeft + PlotW || pos.Y < PlotTop || pos.Y > PlotTop + PlotH) return;
        if (_points.Count >= 8) return;
        AddPoint(TempAt(pos.X), PctAt(pos.Y));
    }

    private void AddPoint(double temp, double pct)
    {
        var np = new CurvePoint { Temp = Math.Round(Math.Clamp(temp, TMin, TMax)), Percent = Math.Round(Math.Clamp(pct, 0, 100)) };
        int idx = _points.FindIndex(p => p.Temp > np.Temp);
        if (idx < 0) _points.Add(np); else _points.Insert(idx, np);
        RebuildHandles();
        UpdateCurve();
    }

    private void ShowDragLabel(int i)
    {
        _dragLabel.Text = $"{_points[i].Temp:F0}° → {_points[i].Percent:F0}%";
        Canvas.SetLeft(_dragLabel, Math.Min(X(_points[i].Temp) + 8, PlotLeft + PlotW - 72));
        Canvas.SetTop(_dragLabel, Math.Max(Y(_points[i].Percent) - 20, PlotTop));
        _dragLabel.Visibility = Visibility.Visible;
    }

    private void UpdateLive()
    {
        if (_mode != "curve" || _points.Count == 0)
        {
            _live.Visibility = Visibility.Collapsed;
            _liveGuide.Visibility = Visibility.Collapsed;
            _liveLabel.Text = "";
            return;
        }
        double? t = _source != null ? _hw.ResolveTemp(_source)?.Value : null;
        if (t is double temp)
        {
            double p = Math.Clamp(CurveEngine.Interpolate(_points, temp), _rule.MinPercent, _rule.MaxPercent);
            double cx = X(temp), cy = Y(p);
            Canvas.SetLeft(_live, cx - _live.Width / 2);
            Canvas.SetTop(_live, cy - _live.Height / 2);
            _live.Visibility = Visibility.Visible;
            _liveGuide.X1 = cx; _liveGuide.X2 = cx; _liveGuide.Y1 = cy; _liveGuide.Y2 = PlotTop + PlotH;
            _liveGuide.Visibility = Visibility.Visible;
            _liveLabel.Text = $"● now: {temp:F0}° → {p:F0}%";
        }
        else
        {
            _live.Visibility = Visibility.Collapsed;
            _liveGuide.Visibility = Visibility.Collapsed;
            _liveLabel.Text = _source == null ? "No temperature sensor found." : "waiting for temperature…";
        }
    }

    // ---- source + mode ----

    private void UpdateSrcButton() =>
        _srcBtn.Content = _sources.Count == 0 ? "No temperature sensors" : $"Source:  {_source}   ▸";

    private void CycleSource()
    {
        if (_sources.Count == 0) return;
        _srcIndex = (_srcIndex + 1) % _sources.Count;
        _source = _sources[_srcIndex];
        UpdateSrcButton();
        UpdateLive();
    }

    private void EnsureSource()
    {
        if (_source != null && _sources.Contains(_source)) return;
        _source = _sources.FirstOrDefault(n => n.Contains("Package", StringComparison.OrdinalIgnoreCase))
               ?? _sources.FirstOrDefault(n => n.Contains("CPU", StringComparison.OrdinalIgnoreCase))
               ?? _sources.FirstOrDefault();
        _srcIndex = (_source != null) ? Math.Max(0, _sources.IndexOf(_source)) : 0;
        UpdateSrcButton();
    }

    private void ApplyMode()
    {
        if (_mode == "curve" && _points.Count < 2)
        {
            _points.Clear();
            _points.AddRange(DefaultCurve());
            EnsureSource();
            RebuildHandles();
            UpdateCurve();
        }
        _curvePanel.Visibility = _mode == "curve" ? Visibility.Visible : Visibility.Collapsed;
        _fixedPanel.Visibility = _mode == "fixed" ? Visibility.Visible : Visibility.Collapsed;
        _autoPanel.Visibility = _mode == "auto" ? Visibility.Visible : Visibility.Collapsed;

        foreach (var kv in _modeButtons)
        {
            bool on = kv.Key == _mode;
            kv.Value.Background = on ? B("#D92F93DE") : B("#40223A52");
            kv.Value.Foreground = on ? B("#FFFFFF") : B("#BFD6E6");
        }
        UpdateLive();
    }

    private static List<CurvePoint> DefaultCurve() => new()
    {
        new CurvePoint { Temp = 30, Percent = 25 },
        new CurvePoint { Temp = 50, Percent = 40 },
        new CurvePoint { Temp = 65, Percent = 60 },
        new CurvePoint { Temp = 80, Percent = 100 },
    };

    private void Save()
    {
        try
        {
            switch (_mode)
            {
                case "fixed":
                    _rule.Mode = "fixed";
                    _rule.FixedPercent = Math.Round(_fixedSlider.Value);
                    break;
                case "auto":
                    _rule.Mode = "auto";
                    break;
                default:
                    _rule.Mode = "curve";
                    _rule.Source = _source;
                    _rule.Curve = _points.OrderBy(p => p.Temp)
                        .Select(p => new CurvePoint { Temp = p.Temp, Percent = p.Percent }).ToList();
                    break;
            }
            ProfileStore.Save(_profile);
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            _liveLabel.Foreground = B("#FFB07A");
            _liveLabel.Text = "Save failed: " + ex.Message;
        }
    }

    // ---- shared glass helpers ----

    private Button MakeButton(string text, string bg, string fg)
    {
        var b = new Button
        {
            Content = text, Foreground = B(fg), Background = B(bg),
            BorderBrush = B("#4D5FD0FF"), BorderThickness = new Thickness(1),
            FontSize = 12, FontWeight = FontWeights.SemiBold, Height = 32, Cursor = Cursors.Hand,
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
