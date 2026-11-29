using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;
using ListBox = System.Windows.Controls.ListBox;
using Image = System.Windows.Controls.Image;
using Rectangle = System.Windows.Shapes.Rectangle;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Cursors = System.Windows.Input.Cursors;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Orientation = System.Windows.Controls.Orientation;
using FontFamily = System.Windows.Media.FontFamily;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;
using DBitmap = System.Drawing.Bitmap;

namespace IcTmp.Gui.Nexus;

/// <summary>Modern WYSIWYG designer for the iCUE Nexus pages — themed dark/cyan, drag-and-resize on a
/// snap-to-grid preview, with a live mirror onto the real panel.</summary>
internal sealed class NexusMenuWindow : Window
{
    private const double S = 2.0;
    private static readonly double CW = NexusRenderer.W * S, CH = NexusRenderer.H * S;

    private readonly NexusDisplay? _nexus;
    private readonly Func<NexusData> _data;
    private readonly NexusRenderer _renderer = new();
    private readonly DateTime _t0 = DateTime.UtcNow;
    private readonly DispatcherTimer _timer;

    private NexusLayout _layout;
    private int _pageIndex;
    private NexusWidget? _selected;

    private int _grid = 4;
    private bool _snap = false;   // default: smart guides only (Canva-style); grid is opt-in

    // UI
    private readonly ListBox _pagesList = new();
    private readonly ListBox _widgetsList = new();
    private readonly Image _preview = new();
    private readonly Canvas _gridLayer = new();
    private readonly Canvas _overlay = new();
    private readonly Canvas _guideLayer = new();
    private bool _suppressListSel;
    private readonly StackPanel _props = new();
    private readonly CheckBox _liveCheck = new() { Content = "Show live on Nexus" };
    private readonly ComboBox _bgBox = new();
    private readonly TextBox _pageName = new();
    private Button? _bgBrowse;

    private bool _dragging, _resizing;
    private System.Windows.Point _dragStart;
    private double _ox, _oy, _ow, _oh;

    public NexusMenuWindow(NexusDisplay? nexus, Func<NexusData> data)
    {
        _nexus = nexus;
        _data = data;
        _layout = NexusLayout.Load();
        if (_layout.Pages.Count == 0) _layout = NexusLayout.Default();

        try { Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/ictmp-gui;component/Nexus/NexusMenuTheme.xaml", UriKind.Relative) }); }
        catch { /* theme optional */ }

        Title = "Nexus Menu";
        Width = CW + 560; Height = 560; MinWidth = 960; MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Foreground = B("#E8F3FC");
        FontFamily = new FontFamily("Segoe UI");
        Background = new LinearGradientBrush(
            new GradientStopCollection { new(Col("#0C1420"), 0), new(Col("#0A1018"), 1) },
            new System.Windows.Point(0, 0), new System.Windows.Point(0, 1));

        BuildUi();
        RefreshPages();
        SelectPage(0);
        RebuildGrid();

        _liveCheck.Checked += (_, _) => PushLive();
        _liveCheck.Unchecked += (_, _) => _nexus?.SetPreview(null, 0);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _timer.Tick += (_, _) => RenderPreview();
        _timer.Start();
        Closed += (_, _) => { _timer.Stop(); _nexus?.SetPreview(null, 0); };
    }

    // ---------------- layout ----------------
    private void BuildUi()
    {
        var grid = new Grid { Margin = new Thickness(14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(176) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(312) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // title
        var title = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 0, 12) };
        title.Children.Add(new TextBlock { Text = "❄", Foreground = B("#7FE3FF"), FontSize = 18, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        title.Children.Add(new TextBlock { Text = "Nexus Menu", FontSize = 17, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        title.Children.Add(new TextBlock { Text = "design your panel", Foreground = B("#6C8398"), FontSize = 12, Margin = new Thickness(12, 2, 0, 0), VerticalAlignment = VerticalAlignment.Bottom });
        Grid.SetColumnSpan(title, 3); grid.Children.Add(title);

        // left card: pages
        var left = new DockPanel();
        var lh = Header("PAGES"); DockPanel.SetDock(lh, Dock.Top); left.Children.Add(lh);
        var pageBtns = new UniformGrid { Rows = 1, Margin = new Thickness(0, 8, 0, 0) };
        pageBtns.Children.Add(IconBtn("＋", "Add page", AddPage));
        pageBtns.Children.Add(IconBtn("✕", "Delete page", DeletePage));
        pageBtns.Children.Add(IconBtn("▲", "Move up", () => MovePage(-1)));
        pageBtns.Children.Add(IconBtn("▼", "Move down", () => MovePage(1)));
        DockPanel.SetDock(pageBtns, Dock.Bottom); left.Children.Add(pageBtns);
        _pagesList.SelectionChanged += (_, _) => { if (_pagesList.SelectedIndex >= 0 && _pagesList.SelectedIndex != _pageIndex) SelectPage(_pagesList.SelectedIndex); };
        left.Children.Add(_pagesList);
        var leftCard = Card(left); Grid.SetColumn(leftCard, 0); Grid.SetRow(leftCard, 1); grid.Children.Add(leftCard);

        // center: preview + controls
        var center = new DockPanel { Margin = new Thickness(14, 0, 14, 0) };
        var chead = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        chead.Children.Add(Header("PREVIEW   —   drag to move, corner to resize"));
        var snapRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        snapRow.Children.Add(new TextBlock { Text = "Snap", Foreground = B("#9FB4C6"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        var snapBox = new ComboBox { Width = 72, ItemsSource = new[] { "Off", "2", "4", "8", "16" }, SelectedItem = "Off" };
        snapBox.SelectionChanged += (_, _) =>
        {
            if (snapBox.SelectedItem is string s)
            { if (s == "Off") _snap = false; else { _snap = true; _grid = int.Parse(s); } RebuildGrid(); }
        };
        snapRow.Children.Add(snapBox);
        DockPanel.SetDock(snapRow, Dock.Right); chead.Children.Add(snapRow);
        DockPanel.SetDock(chead, Dock.Top); center.Children.Add(chead);

        var stage = new Grid { Width = CW, Height = CH, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        stage.Children.Add(new Border { BorderBrush = B("#2A4256"), BorderThickness = new Thickness(1), Background = Brushes.Black, CornerRadius = new CornerRadius(4) });
        _preview.Width = CW; _preview.Height = CH; RenderOptions.SetBitmapScalingMode(_preview, BitmapScalingMode.Fant);
        stage.Children.Add(_preview);
        _gridLayer.Width = CW; _gridLayer.Height = CH; _gridLayer.IsHitTestVisible = false; stage.Children.Add(_gridLayer);
        _overlay.Width = CW; _overlay.Height = CH; _overlay.Background = Brushes.Transparent;
        _overlay.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == _overlay) Select(null); };
        _overlay.MouseMove += Overlay_MouseMove;
        _overlay.MouseLeftButtonUp += Overlay_MouseUp;
        stage.Children.Add(_overlay);
        _guideLayer.Width = CW; _guideLayer.Height = CH; _guideLayer.IsHitTestVisible = false; stage.Children.Add(_guideLayer);
        var stageWrap = new StackPanel(); stageWrap.Children.Add(stage);

        // page controls
        var pgrid = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        pgrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pgrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        pgrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pgrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        pgrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pgrid.Children.Add(Lbl("Page name", 0));
        _pageName.TextChanged += (_, _) => { if (Page != null) { Page.Name = _pageName.Text; RefreshPages(); } };
        Grid.SetColumn(_pageName, 1); pgrid.Children.Add(_pageName);
        pgrid.Children.Add(Lbl("Background", 2, 14));
        _bgBox.ItemsSource = new[] { "plain", "cyber", "image" };
        _bgBox.SelectionChanged += (_, _) => { if (Page != null && _bgBox.SelectedItem is string s) { Page.Background = s; UpdateBgBrowse(); OnLayoutChanged(); } };
        Grid.SetColumn(_bgBox, 3); pgrid.Children.Add(_bgBox);
        _bgBrowse = new Button { Content = "Browse…", Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
        _bgBrowse.Click += (_, _) => { var f = PickImage(); if (f != null && Page != null) { Page.Image = f; OnLayoutChanged(); } };
        Grid.SetColumn(_bgBrowse, 4); pgrid.Children.Add(_bgBrowse);
        DockPanel.SetDock(pgrid, Dock.Bottom); center.Children.Add(pgrid);

        center.Children.Add(stageWrap);
        Grid.SetColumn(center, 1); Grid.SetRow(center, 1); grid.Children.Add(center);

        // right card: palette + properties
        var right = new DockPanel();
        var ah = Header("ADD WIDGET"); DockPanel.SetDock(ah, Dock.Top); right.Children.Add(ah);
        var palette = new WrapPanel { Margin = new Thickness(0, 6, 0, 10) };
        foreach (var (lbl, type) in new[] { ("▤ Stat", NxWidget.Stat), ("☰ Text", NxWidget.Text), ("◼ Button", NxWidget.Button), ("▣ Image", NxWidget.Image), ("≡ Fans", NxWidget.FanControls), ("♫ Now Playing", NxWidget.NowPlaying) })
            palette.Children.Add(PaletteBtn(lbl, type));
        DockPanel.SetDock(palette, Dock.Top); right.Children.Add(palette);
        var wh = Header("WIDGETS ON THIS PAGE"); DockPanel.SetDock(wh, Dock.Top); right.Children.Add(wh);
        _widgetsList.Height = 108; _widgetsList.Margin = new Thickness(0, 4, 0, 10);
        _widgetsList.SelectionChanged += (_, _) => { if (_suppressListSel) return; int i = _widgetsList.SelectedIndex; if (Page != null && i >= 0 && i < Page.Widgets.Count) Select(Page.Widgets[i]); };
        DockPanel.SetDock(_widgetsList, Dock.Top); right.Children.Add(_widgetsList);
        var ph = Header("PROPERTIES"); DockPanel.SetDock(ph, Dock.Top); right.Children.Add(ph);
        right.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _props, Margin = new Thickness(0, 4, 0, 0) });
        var rightCard = Card(right); Grid.SetColumn(rightCard, 2); Grid.SetRow(rightCard, 1); grid.Children.Add(rightCard);

        // bottom bar
        var bottom = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        _liveCheck.VerticalAlignment = VerticalAlignment.Center;
        if (_nexus == null || !_nexus.Active) { _liveCheck.IsEnabled = false; _liveCheck.ToolTip = "Enable the Nexus in Settings and connect it to mirror live."; }
        DockPanel.SetDock(_liveCheck, Dock.Left); bottom.Children.Add(_liveCheck);
        var save = new Button { Content = "Save", MinWidth = 96, Height = 34, Margin = new Thickness(6, 0, 0, 0) };
        if (TryFindResource("Accent.Button") is Style accent) save.Style = accent;
        save.Click += (_, _) => { _layout.Save(); _nexus?.ReloadLayout(); _nexus?.SetPreview(null, 0); Close(); };
        var cancel = new Button { Content = "Cancel", MinWidth = 90, Height = 34 };
        cancel.Click += (_, _) => Close();
        var rb = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        rb.Children.Add(cancel); rb.Children.Add(save);
        bottom.Children.Add(rb);
        Grid.SetColumn(bottom, 0); Grid.SetColumnSpan(bottom, 3); Grid.SetRow(bottom, 2); grid.Children.Add(bottom);

        Content = grid;
    }

    private NexusPage? Page => _pageIndex >= 0 && _pageIndex < _layout.Pages.Count ? _layout.Pages[_pageIndex] : null;

    // ---------------- grid ----------------
    private void RebuildGrid()
    {
        _gridLayer.Children.Clear();
        if (!_snap) return;
        RenderOptions.SetEdgeMode(_gridLayer, EdgeMode.Aliased);
        var minor = B("#15314A"); var major = B("#2A5478");
        double step = _grid * S;
        int k = 1;
        for (double x = step; x < CW; x += step, k++)
        {
            bool maj = k % 4 == 0;
            _gridLayer.Children.Add(new Line { X1 = Math.Round(x) + 0.5, Y1 = 0, X2 = Math.Round(x) + 0.5, Y2 = CH, Stroke = maj ? major : minor, StrokeThickness = 1 });
        }
        k = 1;
        for (double y = step; y < CH; y += step, k++)
        {
            bool maj = k % 4 == 0;
            _gridLayer.Children.Add(new Line { X1 = 0, Y1 = Math.Round(y) + 0.5, X2 = CW, Y2 = Math.Round(y) + 0.5, Stroke = maj ? major : minor, StrokeThickness = 1 });
        }
    }

    private double Snap(double v) => _snap ? Math.Round(v / _grid) * _grid : Math.Round(v);

    // ---------------- pages ----------------
    private void RefreshPages()
    {
        int sel = _pagesList.SelectedIndex;
        _pagesList.ItemsSource = null;
        _pagesList.ItemsSource = _layout.Pages.Select((p, i) => $"{i + 1}.  {p.Name}").ToList();
        if (sel >= 0 && sel < _layout.Pages.Count) _pagesList.SelectedIndex = sel;
    }

    private void SelectPage(int i)
    {
        if (i < 0 || i >= _layout.Pages.Count) return;
        _pageIndex = i;
        _pagesList.SelectedIndex = i;
        _pageName.Text = Page!.Name;
        _bgBox.SelectedItem = Page.Background;
        UpdateBgBrowse();
        Select(null);
        RebuildWidgetsList();
        RebuildOverlay();
        PushLive();
    }

    private void UpdateBgBrowse() { if (_bgBrowse != null) _bgBrowse.Visibility = Page?.Background == "image" ? Visibility.Visible : Visibility.Collapsed; }

    private void AddPage() { _layout.Pages.Add(new NexusPage { Name = "Page " + (_layout.Pages.Count + 1) }); RefreshPages(); SelectPage(_layout.Pages.Count - 1); }
    private void DeletePage() { if (_layout.Pages.Count <= 1) return; _layout.Pages.RemoveAt(_pageIndex); RefreshPages(); SelectPage(Math.Min(_pageIndex, _layout.Pages.Count - 1)); }
    private void MovePage(int dir)
    {
        int j = _pageIndex + dir; if (j < 0 || j >= _layout.Pages.Count) return;
        (_layout.Pages[_pageIndex], _layout.Pages[j]) = (_layout.Pages[j], _layout.Pages[_pageIndex]);
        RefreshPages(); SelectPage(j);
    }

    // ---------------- widgets ----------------
    private void AddWidget(NxWidget type)
    {
        if (Page == null) return;
        bool full = type is NxWidget.FanControls or NxWidget.NowPlaying;
        var w = new NexusWidget { Type = type, X = full ? 0 : 20, Y = full ? 0 : 12, W = full ? 640 : 120, H = full ? 48 : 20 };
        if (type == NxWidget.Stat) { w.Source = "cpu"; w.Style = "bar"; }
        if (type == NxWidget.Text) { w.Style = "clock"; w.Text = "HH:mm"; }
        if (type == NxWidget.Button) { w.Label = "Button"; w.Action = NxAction.Boost; }
        Page.Widgets.Add(w); RebuildWidgetsList(); RebuildOverlay(); Select(w); OnLayoutChanged();
    }

    private void RebuildOverlay()
    {
        _overlay.Children.Clear();
        if (Page == null) return;
        foreach (var w in Page.Widgets)
        {
            var rect = new Border
            {
                Width = Math.Max(6, w.W * S), Height = Math.Max(6, w.H * S),
                Background = w == _selected ? B("#1A5FD0FF") : Brushes.Transparent,
                BorderBrush = w == _selected ? B("#7FE3FF") : B("#5540607A"),
                BorderThickness = new Thickness(w == _selected ? 1.6 : 1),
                CornerRadius = new CornerRadius(3),
                Tag = w, Cursor = Cursors.SizeAll,
            };
            Canvas.SetLeft(rect, w.X * S); Canvas.SetTop(rect, w.Y * S);
            rect.MouseLeftButtonDown += Widget_MouseDown;
            _overlay.Children.Add(rect);

            if (w == _selected)
            {
                var handle = new Rectangle { Width = 12, Height = 12, Fill = B("#7FE3FF"), Stroke = B("#0C1420"), StrokeThickness = 1.5, RadiusX = 3, RadiusY = 3, Cursor = Cursors.SizeNWSE, Tag = w };
                Canvas.SetLeft(handle, w.X * S + w.W * S - 6); Canvas.SetTop(handle, w.Y * S + w.H * S - 6);
                handle.MouseLeftButtonDown += Handle_MouseDown;
                _overlay.Children.Add(handle);
            }
        }
    }

    // Mouse capture lives on the canvas (not the moving box), so re-selecting/rebuilding mid-gesture
    // never drops the drag. Content is re-rendered on every move so it tracks the cursor (Canva-style).
    private Border? SelBorder() => _overlay.Children.OfType<Border>().FirstOrDefault(x => ReferenceEquals(x.Tag, _selected));

    private void Widget_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border b || b.Tag is not NexusWidget w) return;
        if (w != _selected) Select(w);
        _dragging = true; _dragStart = e.GetPosition(_overlay); _ox = w.X; _oy = w.Y;
        _overlay.CaptureMouse(); e.Handled = true;
    }

    private void Handle_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_selected == null) return;
        _resizing = true; _dragStart = e.GetPosition(_overlay); _ow = _selected.W; _oh = _selected.H;
        _overlay.CaptureMouse(); e.Handled = true;
    }

    private void Overlay_MouseMove(object sender, MouseEventArgs e)
    {
        if (_selected == null || (!_dragging && !_resizing)) return;
        var p = e.GetPosition(_overlay);
        var others = Page!.Widgets.Where(o => o != _selected).ToList();
        if (_dragging)
        {
            double nx = Snap(_ox + (p.X - _dragStart.X) / S), ny = Snap(_oy + (p.Y - _dragStart.Y) / S);
            nx = SnapEdge(nx, _selected.W, others.SelectMany(o => new[] { o.X, o.X + o.W, o.X + o.W / 2 }), NexusRenderer.W, out var gx);
            ny = SnapEdge(ny, _selected.H, others.SelectMany(o => new[] { o.Y, o.Y + o.H, o.Y + o.H / 2 }), NexusRenderer.H, out var gy);
            _selected.X = Math.Clamp(nx, 0, NexusRenderer.W - 4);
            _selected.Y = Math.Clamp(ny, 0, NexusRenderer.H - 4);
            ShowGuides(gx, gy);
        }
        else
        {
            double nw = Snap(_ow + (p.X - _dragStart.X) / S), nh = Snap(_oh + (p.Y - _dragStart.Y) / S);
            nw = SnapSize(nw, _selected.X, others.Select(o => o.W), others.SelectMany(o => new[] { o.X, o.X + o.W }), NexusRenderer.W, out var gw);
            nh = SnapSize(nh, _selected.Y, others.Select(o => o.H), others.SelectMany(o => new[] { o.Y, o.Y + o.H }), NexusRenderer.H, out var gh);
            _selected.W = Math.Clamp(nw, 6, NexusRenderer.W - _selected.X);
            _selected.H = Math.Clamp(nh, 6, NexusRenderer.H - _selected.Y);
            ShowGuides(gw, gh);
        }
        if (SelBorder() is Border sb)
        {
            Canvas.SetLeft(sb, _selected.X * S); Canvas.SetTop(sb, _selected.Y * S);
            sb.Width = Math.Max(6, _selected.W * S); sb.Height = Math.Max(6, _selected.H * S);
        }
        RepositionHandle(); SyncPropFields(); RenderPreview(); PushLive();
    }

    private void Overlay_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging && !_resizing) return;
        _dragging = _resizing = false; _overlay.ReleaseMouseCapture();
        ClearGuides(); RebuildOverlay(); RenderPreview();
    }

    private const double SnapPx = 5;

    private static double SnapEdge(double val, double size, IEnumerable<double> edges, double max, out double? guide)
    {
        guide = null; double best = val, bestD = SnapPx + 0.001;
        foreach (var e in edges.Concat(new[] { 0.0, max, max / 2 }))
        {
            double dl = Math.Abs(val - e); if (dl < bestD) { bestD = dl; best = e; guide = e; }
            double dr = Math.Abs(val + size - e); if (dr < bestD) { bestD = dr; best = e - size; guide = e; }
            double dc = Math.Abs(val + size / 2 - e); if (dc < bestD) { bestD = dc; best = e - size / 2; guide = e; }
        }
        return best;
    }

    private static double SnapSize(double size, double origin, IEnumerable<double> otherSizes, IEnumerable<double> edges, double max, out double? guide)
    {
        guide = null; double best = size, bestD = SnapPx + 0.001;
        foreach (var os in otherSizes) { double d = Math.Abs(size - os); if (d < bestD) { bestD = d; best = os; guide = origin + os; } }
        foreach (var e in edges.Concat(new[] { max })) { double d = Math.Abs(origin + size - e); if (d < bestD) { bestD = d; best = e - origin; guide = e; } }
        return best;
    }

    private void ShowGuides(double? vx, double? hy)
    {
        _guideLayer.Children.Clear();
        if (vx is double x) _guideLayer.Children.Add(new Line { X1 = x * S, Y1 = 0, X2 = x * S, Y2 = CH, Stroke = B("#FF3DE0"), StrokeThickness = 1 });
        if (hy is double y) _guideLayer.Children.Add(new Line { X1 = 0, Y1 = y * S, X2 = CW, Y2 = y * S, Stroke = B("#FF3DE0"), StrokeThickness = 1 });
    }

    private void ClearGuides() => _guideLayer.Children.Clear();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (_selected == null || Keyboard.FocusedElement is TextBox) return;
        double d = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 1;
        bool handled = true;
        switch (e.Key)
        {
            case Key.Left: _selected.X = Math.Max(0, _selected.X - d); break;
            case Key.Right: _selected.X = Math.Min(NexusRenderer.W - 4, _selected.X + d); break;
            case Key.Up: _selected.Y = Math.Max(0, _selected.Y - d); break;
            case Key.Down: _selected.Y = Math.Min(NexusRenderer.H - 4, _selected.Y + d); break;
            case Key.Delete: if (Page != null) { Page.Widgets.Remove(_selected); Select(null); RebuildWidgetsList(); OnLayoutChanged(); } break;
            default: handled = false; break;
        }
        if (handled) { e.Handled = true; RebuildOverlay(); SyncPropFields(); RenderPreview(); PushLive(); }
    }

    private void RepositionHandle()
    {
        foreach (var child in _overlay.Children.OfType<Rectangle>())
        { Canvas.SetLeft(child, _selected!.X * S + _selected.W * S - 5.5); Canvas.SetTop(child, _selected.Y * S + _selected.H * S - 5.5); }
    }

    private void Select(NexusWidget? w) { _selected = w; RebuildOverlay(); RebuildProps(); SyncWidgetSel(); ClearGuides(); }

    private void SyncWidgetSel()
    {
        if (Page == null) return;
        _suppressListSel = true;
        _widgetsList.SelectedIndex = _selected != null ? Page.Widgets.IndexOf(_selected) : -1;
        _suppressListSel = false;
    }

    private void RebuildWidgetsList()
    {
        _suppressListSel = true;
        _widgetsList.ItemsSource = Page?.Widgets.Select(WidgetLabel).ToList();
        _widgetsList.SelectedIndex = Page != null && _selected != null ? Page.Widgets.IndexOf(_selected) : -1;
        _suppressListSel = false;
    }

    private static string WidgetLabel(NexusWidget w) => w.Type switch
    {
        NxWidget.Stat => $"Stat · {w.Source} ({w.Style})",
        NxWidget.Button => $"Button · {w.Label}",
        NxWidget.Text => $"Text · {w.Style}",
        NxWidget.Image => "Image",
        NxWidget.FanControls => "Fan controls",
        NxWidget.NowPlaying => "Now Playing",
        _ => w.Type.ToString(),
    };

    // ---------------- properties ----------------
    private readonly List<Action> _syncers = new();

    private void RebuildProps()
    {
        _props.Children.Clear(); _syncers.Clear();
        if (_selected == null) { _props.Children.Add(new TextBlock { Text = "Select a widget on the preview, or add one above.", Foreground = B("#7D93A6"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) }); return; }
        var w = _selected;

        _props.Children.Add(Row("Type", w.Type.ToString()));
        if (w.Type == NxWidget.Stat)
        {
            _props.Children.Add(Combo("Source", new[] { "cpu", "gpu", "ram", "net-down", "net-up" }, w.Source ?? "cpu", v => w.Source = v));
            _props.Children.Add(Combo("Style", new[] { "bar", "arc", "value", "digital" }, w.Style, v => w.Style = v));
            _props.Children.Add(Check("Show temperature", w.ShowTemp, v => w.ShowTemp = v));
        }
        else if (w.Type == NxWidget.Text)
        {
            _props.Children.Add(Combo("Kind", new[] { "static", "clock", "date" }, w.Style, v => w.Style = v));
            _props.Children.Add(Text("Text / format", w.Text ?? "", v => w.Text = v));
        }
        else if (w.Type == NxWidget.Image)
        {
            _props.Children.Add(Text("Image file", w.Text ?? "", v => w.Text = v));
            var browse = new Button { Content = "Browse…", Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            browse.Click += (_, _) => { var f = PickImage(); if (f != null) { w.Text = f; RebuildProps(); OnLayoutChanged(); } };
            _props.Children.Add(browse);
        }
        else if (w.Type == NxWidget.Button)
        {
            _props.Children.Add(Text("Label", w.Label ?? "", v => w.Label = v));
            _props.Children.Add(Combo("Action", Enum.GetNames<NxAction>(), w.Action.ToString(), v => w.Action = Enum.Parse<NxAction>(v)));
            _props.Children.Add(Text("Action value", w.ActionArg ?? "", v => w.ActionArg = v));
            _props.Children.Add(new TextBlock { Text = "Profile = name · Launch = app path · Url = https://… · Hotkey = ctrl+alt+x", Foreground = B("#6C8398"), FontSize = 10.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 2, 0, 4) });
        }
        if (w.Type is NxWidget.Stat or NxWidget.Text or NxWidget.Button)
            _props.Children.Add(Text("Colour (#hex or auto)", w.Color, v => w.Color = v));

        var pos = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        for (int i = 0; i < 4; i++) pos.ColumnDefinitions.Add(new ColumnDefinition());
        pos.Children.Add(NumCell("X", w.X, v => w.X = v, 0));
        pos.Children.Add(NumCell("Y", w.Y, v => w.Y = v, 1));
        pos.Children.Add(NumCell("W", w.W, v => w.W = v, 2));
        pos.Children.Add(NumCell("H", w.H, v => w.H = v, 3));
        _props.Children.Add(pos);

        var row = new UniformGrid { Rows = 1, Margin = new Thickness(0, 12, 0, 0) };
        var dup = new Button { Content = "Duplicate", Margin = new Thickness(0, 0, 3, 0) };
        dup.Click += (_, _) => { var c = w.Clone(); c.X = Math.Min(w.X + 8, NexusRenderer.W - c.W); c.Y = Math.Min(w.Y + 6, NexusRenderer.H - c.H); Page!.Widgets.Add(c); RebuildWidgetsList(); RebuildOverlay(); Select(c); OnLayoutChanged(); };
        var del = new Button { Content = "Delete", Margin = new Thickness(3, 0, 0, 0), Foreground = B("#FF8E8E") };
        del.Click += (_, _) => { Page!.Widgets.Remove(w); Select(null); RebuildWidgetsList(); RebuildOverlay(); OnLayoutChanged(); };
        row.Children.Add(dup); row.Children.Add(del);
        _props.Children.Add(row);
    }

    private void SyncPropFields() { foreach (var s in _syncers) s(); }

    // ---------------- preview / live ----------------
    private void RenderPreview()
    {
        if (Page == null) return;
        var f = new NexusFrame
        {
            Data = _data(),
            NetDown = 2_400_000, NetUp = 180_000,
            NpTitle = "Now Playing", NpArtist = "Artist",
            Time = (DateTime.UtcNow - _t0).TotalSeconds,
            PressedX = -1,
        };
        using var bmp = _renderer.RenderPageBitmap(Page, f);
        _preview.Source = ToSource(bmp);
    }

    private void OnLayoutChanged() { SyncPropFields(); PushLive(); }
    private void PushLive() { if (_liveCheck.IsChecked == true && _nexus != null && _nexus.Active) _nexus.SetPreview(_layout, _pageIndex); }

    private static string? PickImage()
    {
        var dlg = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp|All files|*.*", Title = "Pick an image" };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    // ---------------- themed control helpers ----------------
    private static Brush B(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    private static Color Col(string hex) => (Color)ColorConverter.ConvertFromString(hex)!;

    private static Border Card(UIElement child) => new()
    {
        Background = B("#101C29"), BorderBrush = B("#223749"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(12), Padding = new Thickness(12), Child = child,
    };

    private static TextBlock Header(string t) => new() { Text = t, Foreground = B("#6C8398"), FontSize = 10.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(1, 0, 0, 0) };

    private static TextBlock Lbl(string t, int col, double left = 0)
    {
        var tb = new TextBlock { Text = t, Foreground = B("#9FB4C6"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(left, 0, 8, 0) };
        Grid.SetColumn(tb, col); return tb;
    }

    private Button IconBtn(string glyph, string tip, Action onClick)
    {
        var b = new Button { Content = glyph, Height = 28, Margin = new Thickness(2, 0, 2, 0), ToolTip = tip, FontSize = 13 };
        b.Click += (_, _) => onClick();
        return b;
    }

    private Button PaletteBtn(string label, NxWidget type)
    {
        var b = new Button { Content = label, Height = 30, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 0, 10, 0), FontWeight = FontWeights.Normal };
        b.Click += (_, _) => AddWidget(type);
        return b;
    }

    private FrameworkElement Row(string label, string value)
    {
        var g = LabelGrid(label);
        var tb = new TextBlock { Text = value, Foreground = B("#7FE3FF"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(tb, 1); g.Children.Add(tb); return g;
    }

    private FrameworkElement Combo(string label, string[] items, string value, Action<string> set)
    {
        var g = LabelGrid(label);
        var cb = new ComboBox { ItemsSource = items, SelectedItem = value };
        cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is string s) { set(s); RebuildProps(); OnLayoutChanged(); } };
        Grid.SetColumn(cb, 1); g.Children.Add(cb); return g;
    }

    private FrameworkElement Check(string label, bool value, Action<bool> set)
    {
        var cb = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 6, 0, 2) };
        cb.Checked += (_, _) => { set(true); OnLayoutChanged(); };
        cb.Unchecked += (_, _) => { set(false); OnLayoutChanged(); };
        return cb;
    }

    private FrameworkElement Text(string label, string value, Action<string> set)
    {
        var g = LabelGrid(label);
        var tb = new TextBox { Text = value };
        tb.TextChanged += (_, _) => { set(tb.Text); OnLayoutChanged(); };
        Grid.SetColumn(tb, 1); g.Children.Add(tb); return g;
    }

    private UIElement NumCell(string label, double value, Action<double> set, int col)
    {
        var sp = new StackPanel { Margin = new Thickness(col == 0 ? 0 : 4, 0, col == 3 ? 0 : 4, 0) };
        sp.Children.Add(new TextBlock { Text = label, Foreground = B("#9FB4C6"), FontSize = 11, Margin = new Thickness(2, 0, 0, 2) });
        var tb = new TextBox { Text = Math.Round(value).ToString(CultureInfo.InvariantCulture) };
        tb.TextChanged += (_, _) => { if (double.TryParse(tb.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var v)) { set(v); RebuildOverlay(); PushLive(); } };
        _syncers.Add(() => { var s = Math.Round(label == "X" ? _selected!.X : label == "Y" ? _selected!.Y : label == "W" ? _selected!.W : _selected!.H).ToString(CultureInfo.InvariantCulture); if (!tb.IsFocused && tb.Text != s) tb.Text = s; });
        sp.Children.Add(tb);
        Grid.SetColumn(sp, col); return sp;
    }

    private static Grid LabelGrid(string label)
    {
        var g = new Grid { Margin = new Thickness(0, 5, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(new TextBlock { Text = label, Foreground = B("#9FB4C6"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        return g;
    }

    // ---------------- GDI+ -> WPF ----------------
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);
    private static BitmapSource ToSource(DBitmap bmp)
    {
        IntPtr h = bmp.GetHbitmap();
        try
        {
            var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze(); return src;
        }
        finally { DeleteObject(h); }
    }
}
