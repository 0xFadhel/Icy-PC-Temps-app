using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IcTmp;
using IcTmp.Gui.Nexus;
using WpfProgressBar = System.Windows.Controls.ProgressBar;

namespace IcTmp.Gui;

public partial class MainWindow : Window
{
    private HardwareManager? _hw;
    private CurveEngine? _engine;
    private Profile? _profile;
    private System.Threading.CancellationTokenSource? _pollCts;
    private readonly object _hwLock = new();   // guards all _hw / _engine access
    private volatile bool _pollPaused;
    private volatile bool _boost;
    private AppConfig _config = new();
    private bool _alarmActive;
    private System.Windows.Forms.NotifyIcon? _tray;
    private System.Windows.Forms.ToolStripMenuItem? _desktopMenuItem;

    // Desktop mode = gauges-only, chrome stripped (the window WE's Application type hosts / a desktop pin).
    private bool _desktopMode;
    private System.Windows.Media.Brush? _cardBg, _cardBorder;
    private System.Windows.Media.Effects.Effect? _cardEffect;
    private Thickness _cardThickness;

    private readonly Dictionary<string, (TextBlock val, WpfProgressBar bar)> _rows = new();
    private readonly Dictionary<string, System.Windows.Controls.Button> _profileButtons = new();
    private readonly Dictionary<string, string> _fanNames = new();   // fan id → display name (for the Nexus)
    private NexusDisplay? _nexus;                                     // opt-in iCUE Nexus display
    private NexusData _lastNexusData = new();                         // latest readings (also fed to the editor preview)
    private Gauge? _gCpu, _gGpu, _gRam;
    private static string PosFile => Path.Combine(ProfileStore.BaseDir, "widget-pos.json");

    public MainWindow()
    {
        InitializeComponent();
        TrySetWindowIcon();   // alt-tab / window icon (title bar is hidden, but shells still use it)
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    // The snowflake icon is embedded as a WPF resource (see csproj). Load it for the window chrome
    // and the tray; both degrade silently to the system default if the resource can't be read.
    private void TrySetWindowIcon()
    {
        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico", UriKind.Absolute)); }
        catch { /* keep default */ }
    }

    private static System.Drawing.Icon LoadAppIcon()
    {
        try
        {
            var res = System.Windows.Application.GetResourceStream(new Uri("app.ico", UriKind.Relative));
            if (res != null)
            {
                using var stream = res.Stream;
                return new System.Drawing.Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize);
            }
        }
        catch { /* ignore */ }
        return System.Drawing.SystemIcons.Application;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try { SetBlur(true); } catch { /* cosmetic only; translucent fill still looks glassy */ }
    }

    // Windows "blur behind": frosts whatever is under the translucent card (desktop/windows),
    // giving the Apple-glass look. We turn it OFF while dragging — with blur-behind active, moving
    // the window stutters and freezes for several seconds on Windows 10 (a known DWM bug).
    private void SetBlur(bool on)
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            var accent = new AccentPolicy { AccentState = on ? 3 : 0 }; // 3 = ENABLE_BLURBEHIND, 0 = disabled
            int size = Marshal.SizeOf(accent);
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, ptr, false);
                var data = new WindowCompositionAttributeData { Attribute = 19, Data = ptr, SizeOfData = size };
                SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally { Marshal.FreeHGlobal(ptr); }
        }
        catch { /* cosmetic only */ }
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy { public int AccentState; public int AccentFlags; public int GradientColor; public int AnimationId; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData { public int Attribute; public IntPtr Data; public int SizeOfData; }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        PlaceWindow();
        SetupTray();

        try
        {
            // Take over from the console daemon if it's running (avoid two controllers).
            foreach (var p in Process.GetProcessesByName("ictmp"))
                try { p.Kill(); } catch { /* ignore */ }

            HardwareManager.EnsurePawnIo();
            _hw = new HardwareManager();
            _hw.Open();
            _config = ProfileStore.LoadConfig();

            var names = ProfileStore.ListNames().ToList();
            if (names.Count == 0) names = new() { "Balanced" };
            var active = ProfileStore.LoadConfig().ActiveProfile;
            if (active == null || !names.Contains(active)) active = names[0];
            LoadProfile(active);
            BuildProfileButtons(names, active);

            _gCpu = new Gauge("CPU");
            _gGpu = new Gauge("GPU");
            _gRam = new Gauge("RAM");
            GaugesHost.Children.Add(_gCpu.Root);
            GaugesHost.Children.Add(_gGpu.Root);
            GaugesHost.Children.Add(_gRam.Root);
        }
        catch (Exception ex)
        {
            TxtStatus.Text = "init failed: " + ex.Message;
            return;
        }

        ApplySettings();
        CaptureChrome();
        SetDesktopMode(App.DesktopMode);   // honor --desktop on launch (also toggleable from the tray)
        SetupNexus();
        _pollCts = new System.Threading.CancellationTokenSource();
        _ = PollLoop(_pollCts.Token);
        RefreshNow();   // immediate first reading
    }

    private void ApplySettings() => Topmost = _config.AlwaysOnTop;

    // ---- iCUE Nexus (opt-in external display) ----

    // Create the Nexus service once, wire its touch callbacks (marshalled to the UI thread), then
    // open the panel if the user has the feature enabled.
    private void SetupNexus()
    {
        _nexus = new NexusDisplay
        {
            SetProfile = name => Dispatcher.BeginInvoke(() => ApplyProfileFromNexus(name)),
            ToggleBoost = () => Dispatcher.BeginInvoke(ToggleBoostFromNexus),
        };
        SyncNexus();
    }

    // Start/stop the Nexus to match the current config; surface the reason in the status line.
    private void SyncNexus()
    {
        if (_nexus == null) return;
        if (_config.NexusEnabled && !_nexus.Active)
        {
            try { _nexus.Start(); TxtStatus.Text = "Nexus · " + _nexus.Status; } catch { /* ignore */ }
        }
        else if (!_config.NexusEnabled && _nexus.Active)
        {
            _nexus.Stop();
        }
    }

    private void ApplyProfileFromNexus(string name)
    {
        if (_hw == null || !_profileButtons.ContainsKey(name)) return;
        PausePolling();
        try { LoadProfile(name); _boost = false; BtnBoost.IsChecked = false; HighlightActive(name); }
        catch (Exception ex) { TxtStatus.Text = "profile error: " + ex.Message; }
        finally { ResumePolling(); RefreshNow(); }
    }

    private void ToggleBoostFromNexus()
    {
        _boost = !_boost;
        BtnBoost.IsChecked = _boost;
        RefreshNow();
    }

    private void OpenNexusMenu()
    {
        try
        {
            var dlg = new NexusMenuWindow(_nexus, () => _lastNexusData);
            if (IsVisible) dlg.Owner = this; else dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dlg.ShowDialog();
        }
        catch (Exception ex) { TxtStatus.Text = "Nexus Menu error: " + ex.Message; }
    }

    private void BtnNexusMenu_Click(object sender, RoutedEventArgs e) => OpenNexusMenu();

    // Remember the glass-card brushes/effect so desktop mode can strip them and normal mode restore them.
    private void CaptureChrome()
    {
        _cardBg = Card.Background;
        _cardBorder = Card.BorderBrush;
        _cardEffect = Card.Effect;
        _cardThickness = Card.BorderThickness;
    }

    /// <summary>Switch between the full widget and gauges-only "desktop mode" (no title bar, buttons,
    /// fan rows, or glass card — just the three gauges on a transparent, drag-anywhere surface).</summary>
    internal void SetDesktopMode(bool on)
    {
        _desktopMode = on;

        TitleBar.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        ControlsSection.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        Sheen.Visibility = on ? Visibility.Collapsed : Visibility.Visible;

        Card.Background = on ? System.Windows.Media.Brushes.Transparent : _cardBg;
        Card.BorderBrush = on ? System.Windows.Media.Brushes.Transparent : _cardBorder;
        Card.BorderThickness = on ? new Thickness(0) : _cardThickness;
        Card.Effect = on ? null : _cardEffect;

        RootStack.Margin = on ? new Thickness(0) : new Thickness(14);
        GaugesHost.Margin = on ? new Thickness(0) : new Thickness(0, 2, 0, 12);

        // Blur-behind only makes sense with a visible card; off in desktop mode (and it avoids the
        // Win10 drag-freeze path, since the whole surface is draggable here).
        SetBlur(!on);

        if (_desktopMenuItem != null && _desktopMenuItem.Checked != on) _desktopMenuItem.Checked = on;
    }

    // Desktop mode has no title bar, so dragging anywhere on the gauges moves the window.
    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_desktopMode || e.ChangedButton != MouseButton.Left) return;
        try { DragMove(); } catch { /* not draggable right now */ }
        finally { SavePosition(); }
    }

    // Hardware I/O runs on this background loop (never the UI thread), so dragging the window never
    // stalls. Each pass reads sensors + applies control under _hwLock, then updates the UI.
    private async System.Threading.Tasks.Task PollLoop(System.Threading.CancellationToken ct)
    {
        // ConfigureAwait(false) + await-first ensures PollOnce runs on a thread-pool thread, never
        // the UI thread (the immediate first reading comes from RefreshNow in OnLoaded).
        while (!ct.IsCancellationRequested)
        {
            try { await System.Threading.Tasks.Task.Delay(Math.Clamp(_config.PollMs, 500, 10000), ct).ConfigureAwait(false); }
            catch { break; }
            if (!_pollPaused) PollOnce();
        }
    }

    private void RefreshNow() { if (!_pollPaused) System.Threading.Tasks.Task.Run(PollOnce); }

    // Stop the loop touching hardware and wait for any in-flight read to finish, so the UI thread can
    // use _hw/_engine exclusively (profile switches, dialogs). Always pair with ResumePolling.
    private void PausePolling() { _pollPaused = true; lock (_hwLock) { } }
    private void ResumePolling() => _pollPaused = false;

    private string FmtTemp(double? c)
    {
        if (c is not double v) return "";
        return _config.Fahrenheit ? $"{v * 9 / 5 + 32:F0}°F" : $"{v:F0}°";
    }

    private void LoadProfile(string name)
    {
        _profile = ProfileStore.Load(name);
        _engine = new CurveEngine(_hw!, _profile);
        _engine.Bind();
        BuildFanRows();
        var cfg = ProfileStore.LoadConfig();
        cfg.ActiveProfile = name;
        ProfileStore.SaveConfig(cfg);
    }

    private void BuildFanRows()
    {
        FansPanel.Children.Clear();
        _rows.Clear();
        _fanNames.Clear();
        foreach (var (fan, rule) in _engine!.Bindings)
        {
            _fanNames[fan.Id] = fan.Name;
            var row = new Grid
            {
                Margin = new Thickness(0, 0, 0, 7),
                Background = System.Windows.Media.Brushes.Transparent, // whole row hit-testable
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "Click to edit this fan's curve"
            };
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var nameTb = new TextBlock
            {
                Text = fan.Name,
                Foreground = B("#C4D6E4"),
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var pencil = new TextBlock
            {
                Text = "✎",   // ✎ edit hint
                Foreground = B("#4A6378"),
                FontSize = 11,
                Margin = new Thickness(6, 0, 8, 0),
                VerticalAlignment = System.Windows.VerticalAlignment.Bottom
            };
            Grid.SetColumn(pencil, 1);
            var valTb = new TextBlock
            {
                Foreground = B("#B8CCDA"),
                FontSize = 12,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                VerticalAlignment = System.Windows.VerticalAlignment.Bottom
            };
            Grid.SetColumn(valTb, 2);
            line.Children.Add(nameTb);
            line.Children.Add(pencil);
            line.Children.Add(valTb);
            Grid.SetRow(line, 0);
            row.Children.Add(line);

            var bar = new WpfProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Height = 4,
                Margin = new Thickness(0, 3, 0, 0),
                Foreground = B("#5AC8FA"),
                Background = B("#1C2A38"),
                BorderThickness = new Thickness(0)
            };
            Grid.SetRow(bar, 1);
            row.Children.Add(bar);

            row.MouseEnter += (_, _) => { row.Background = B("#163A6AA0"); pencil.Foreground = B("#7FE3FF"); };
            row.MouseLeave += (_, _) => { row.Background = System.Windows.Media.Brushes.Transparent; pencil.Foreground = B("#4A6378"); };
            var r = rule; var f = fan;
            row.MouseLeftButtonUp += (_, _) => OpenCurveEditor(r, f);

            FansPanel.Children.Add(row);
            _rows[fan.Id] = (valTb, bar);
        }
    }

    private void OpenCurveEditor(FanRule rule, FanInfo fan)
    {
        if (_hw == null || _profile == null) return;
        PausePolling();   // the editor reads hardware on the UI thread
        try
        {
            var dlg = new CurveEditorWindow(_hw, _profile, rule, fan) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                var name = _profile.Name;    // editor saved to disk — reload to rebind the engine
                _boost = false; BtnBoost.IsChecked = false;
                LoadProfile(name);
                TxtStatus.Text = $"Saved curve · {fan.Name}";
            }
        }
        catch (Exception ex) { TxtStatus.Text = "curve editor error: " + ex.Message; }
        finally { ResumePolling(); RefreshNow(); }
    }

    // Background thread: all hardware access happens here, under _hwLock. Produces a snapshot and
    // hands it to the UI thread — the UI never does hardware I/O, so the window stays responsive.
    private void PollOnce()
    {
        Snapshot snap;
        try
        {
            lock (_hwLock)
            {
                if (_hw == null || _engine == null) return;
                _hw.Update();
                double? cpu = _hw.CpuTemp(), gpu = _hw.GpuTemp();
                double? cpuLoad = _hw.CpuLoad(), gpuLoad = _hw.GpuLoad(), ramLoad = _hw.RamLoad();

                bool cpuAlarm = _config.AlarmEnabled && cpu is double cv && cv >= _config.CpuAlarmC;
                bool gpuAlarm = _config.AlarmEnabled && gpu is double gv && gv >= _config.GpuAlarmC;
                bool alarm = cpuAlarm || gpuAlarm;
                bool ramp = alarm && _config.AutoRamp;

                if (_boost || ramp) _engine.SetAll(100);
                else _engine.Tick();

                var fans = new Dictionary<string, (double pct, double? rpm)>();
                foreach (var f in _hw.Fans()) fans[f.Id] = (f.Percent ?? 0, f.RpmValue);

                snap = new Snapshot(cpu, gpu, cpuLoad, gpuLoad, ramLoad, cpuAlarm, gpuAlarm, alarm, ramp, fans);
            }
        }
        catch (Exception ex) { App.Log("poll", ex); return; }

        try { Dispatcher.BeginInvoke(() => ApplySnapshot(snap)); } catch { /* shutting down */ }
    }

    // UI thread: paint the latest snapshot.
    private void ApplySnapshot(Snapshot s)
    {
        try
        {
            if (s.Alarm && !_alarmActive)
            {
                _alarmActive = true;
                try
                {
                    string who = ((s.CpuAlarm ? "CPU " : "") + (s.GpuAlarm ? "GPU " : "")).Trim();
                    _tray?.ShowBalloonTip(5000, "Icy PC Temps — high temperature",
                        $"{who} over threshold" + (_config.AutoRamp ? " — fans forced to 100%." : "."),
                        System.Windows.Forms.ToolTipIcon.Warning);
                }
                catch { /* ignore */ }
            }
            else if (!s.Alarm) _alarmActive = false;

            _gCpu?.Set(s.CpuLoad, s.CpuAlarm ? B("#FF5555") : LevelColor(s.CpuLoad), FmtTemp(s.Cpu));
            _gGpu?.Set(s.GpuLoad, s.GpuAlarm ? B("#FF5555") : LevelColor(s.GpuLoad), FmtTemp(s.Gpu));
            _gRam?.Set(s.RamLoad, LevelColor(s.RamLoad), null);
            _gCpu?.PushHistory(s.Cpu);
            _gGpu?.PushHistory(s.Gpu);
            _gRam?.PushHistory(s.RamLoad);

            bool hot = _boost || s.Ramp;
            foreach (var kv in _rows)
            {
                if (!s.Fans.TryGetValue(kv.Key, out var fv)) continue;
                kv.Value.bar.Value = fv.pct;
                kv.Value.val.Text = fv.rpm is double r && r > 0 ? $"{fv.pct:F0}%   {r:F0} rpm" : $"{fv.pct:F0}%";
                kv.Value.bar.Foreground = hot ? B("#FF7A4A") : B("#5AC8FA");
            }

            TxtStatus.Text = _boost ? "BOOST — all fans at 100%"
                : s.Ramp ? "⚠ HIGH TEMP — fans at 100%"
                : s.Alarm ? $"⚠ {_profile?.Name}  ·  {FmtTemp(s.Cpu)}  ·  high temp"
                : $"{_profile?.Name}  ·  {FmtTemp(s.Cpu)}  ·  live";

            // keep the latest readings (fed to the Nexus device and the editor preview)
            _lastNexusData = new NexusData
            {
                CpuLoad = s.CpuLoad, GpuLoad = s.GpuLoad, RamLoad = s.RamLoad,
                CpuTemp = s.Cpu, GpuTemp = s.Gpu,
                Fans = s.Fans.Select(kv => new FanRow(
                    _fanNames.TryGetValue(kv.Key, out var nm) ? nm : kv.Key, kv.Value.pct, kv.Value.rpm)).ToArray(),
                Profiles = _profileButtons.Keys.ToArray(),
                ActiveProfile = _profile?.Name ?? "",
                Boost = _boost || s.Ramp,
                Fahrenheit = _config.Fahrenheit,
            };
            if (_nexus != null && _nexus.Active) _nexus.Update(_lastNexusData);
        }
        catch (Exception ex) { TxtStatus.Text = "err: " + ex.Message; }
    }

    private sealed record Snapshot(double? Cpu, double? Gpu, double? CpuLoad, double? GpuLoad, double? RamLoad,
        bool CpuAlarm, bool GpuAlarm, bool Alarm, bool Ramp, Dictionary<string, (double pct, double? rpm)> Fans);

    /// <summary>Gauge ring/value color by utilization level: icy cyan when calm, warming to
    /// amber/red as it gets busy.</summary>
    private static System.Windows.Media.Brush LevelColor(double? pct) => pct switch
    {
        null => B("#3C4A5A"),
        >= 90 => B("#FF6B6B"),   // hot — red
        >= 72 => B("#FFC14D"),   // busy — amber
        >= 45 => B("#5AB8F5"),   // moderate — sky blue
        _ => B("#66E3EE"),       // calm — icy cyan
    };

    // ---- UI events ----

    private void BuildProfileButtons(List<string> names, string active)
    {
        ProfilesBar.Children.Clear();
        _profileButtons.Clear();
        foreach (var name in names)
        {
            var btn = new System.Windows.Controls.Button
            {
                Content = name,
                Style = (Style)Resources["ProfileBtn"],
                Margin = new Thickness(2, 0, 2, 0),
                Tag = name
            };
            btn.Click += ProfileBtn_Click;
            ProfilesBar.Children.Add(btn);
            _profileButtons[name] = btn;
        }
        HighlightActive(active);
    }

    private void ProfileBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_hw == null || sender is not System.Windows.Controls.Button b || b.Tag is not string name) return;
        PausePolling();
        try
        {
            LoadProfile(name);
            _boost = false; BtnBoost.IsChecked = false;
            HighlightActive(name);
        }
        catch (Exception ex) { TxtStatus.Text = "profile error: " + ex.Message; }
        finally { ResumePolling(); RefreshNow(); }
    }

    private void HighlightActive(string name)
    {
        foreach (var kv in _profileButtons)
        {
            bool on = kv.Key == name;
            kv.Value.Background = on ? B("#D92F93DE") : B("#40223A52");
            kv.Value.Foreground = on ? B("#FFFFFF") : B("#BFD6E6");
        }
    }

    private void BtnBoost_Click(object sender, RoutedEventArgs e)
    {
        _boost = BtnBoost.IsChecked == true;
        RefreshNow();
    }

    private void BtnAutoDetect_Click(object sender, RoutedEventArgs e)
    {
        if (_hw == null) return;
        PausePolling();   // scan needs exclusive hardware access
        try
        {
            var dlg = new AutoDetectWindow(_hw) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                _boost = false;
                BtnBoost.IsChecked = false;
                var names = ProfileStore.ListNames().ToList();
                if (names.Count == 0) names = new() { "Balanced" };
                var active = names.Contains("Balanced") ? "Balanced" : names[0];
                LoadProfile(active);
                BuildProfileButtons(names, active);
                TxtStatus.Text = "Auto-Detect applied · " + active;
            }
        }
        catch (Exception ex) { TxtStatus.Text = "auto-detect error: " + ex.Message; }
        finally { ResumePolling(); RefreshNow(); }
    }

    private void BtnCalibrate_Click(object sender, RoutedEventArgs e)
    {
        if (_hw == null) return;
        PausePolling();   // calibration drives the fans directly; pause our control
        try
        {
            var dlg = new CalibrationWindow(_hw) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                _boost = false; BtnBoost.IsChecked = false;
                if (_profile != null) LoadProfile(_profile.Name);   // pick up the new minimums
                TxtStatus.Text = "Calibrated · min speeds applied";
            }
        }
        catch (Exception ex) { TxtStatus.Text = "calibrate error: " + ex.Message; }
        finally { ResumePolling(); RefreshNow(); }
    }

    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        // Blur-behind makes dragging freeze for seconds on Windows 10, so drop it for the duration
        // of the move and restore it on release. Polling keeps running, so the readouts stay live.
        SetBlur(false);
        try { DragMove(); }
        catch { /* not draggable right now */ }
        finally { SetBlur(true); SavePosition(); }
    }

    private void BtnSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new SettingsWindow(_config) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                _config = dlg.Config;
                ProfileStore.SaveConfig(_config);
                ApplySettings();
                SyncNexus();              // start/stop the Nexus display to match the new setting
                RefreshNow();
                TxtStatus.Text = "Settings saved";
            }
        }
        catch (Exception ex) { TxtStatus.Text = "settings error: " + ex.Message; }
    }

    private void BtnAbout_Click(object sender, RoutedEventArgs e) => ShowAbout();

    private void ShowAbout()
    {
        try
        {
            var about = new AboutWindow();
            if (IsVisible) about.Owner = this;                                  // center over the widget
            else about.WindowStartupLocation = WindowStartupLocation.CenterScreen; // opened from tray: center on screen
            about.ShowDialog();
        }
        catch { /* ignore */ }
    }

    private void BtnHide_Click(object sender, RoutedEventArgs e) => Hide();

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    // ---- tray ----

    private void SetupTray()
    {
        _tray = new System.Windows.Forms.NotifyIcon
        {
            Visible = true,
            Text = $"Icy PC Temps v{AppInfo.Version}",
            Icon = LoadAppIcon()
        };
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Show", null, (_, _) => ShowWidget());
        _desktopMenuItem = new System.Windows.Forms.ToolStripMenuItem("Desktop mode (gauges only)")
        {
            CheckOnClick = true
        };
        _desktopMenuItem.Click += (_, _) => { ShowWidget(); SetDesktopMode(_desktopMenuItem.Checked); };
        menu.Items.Add(_desktopMenuItem);
        menu.Items.Add("Nexus Menu…", null, (_, _) => OpenNexusMenu());
        menu.Items.Add("About", null, (_, _) => ShowAbout());
        menu.Items.Add("Exit (fans → BIOS)", null, (_, _) => Close());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ShowWidget();
    }

    private void ShowWidget()
    {
        Show();
        WindowState = WindowState.Normal;
        Topmost = _config.AlwaysOnTop;
        Activate();
    }

    // ---- placement persistence ----

    private void PlaceWindow()
    {
        try
        {
            if (File.Exists(PosFile))
            {
                var pos = JsonSerializer.Deserialize<WinPos>(File.ReadAllText(PosFile));
                if (pos != null && pos.W > 0)
                {
                    Left = pos.Left; Top = pos.Top;
                    return;
                }
            }
        }
        catch { /* fall through to default */ }

        // Default: right edge of the secondary monitor (or primary if only one).
        try
        {
            var src = PresentationSource.FromVisual(this);
            double scale = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            if (scale <= 0) scale = 1.0;
            var screens = System.Windows.Forms.Screen.AllScreens;
            var screen = screens.FirstOrDefault(s => !s.Primary) ?? System.Windows.Forms.Screen.PrimaryScreen!;
            var wa = screen.WorkingArea;
            Left = (wa.Right / scale) - Width - 16;
            Top = (wa.Top / scale) + 70;
        }
        catch { Left = 40; Top = 40; }
    }

    private void SavePosition()
    {
        try { File.WriteAllText(PosFile, JsonSerializer.Serialize(new WinPos { Left = Left, Top = Top, W = Width })); }
        catch { /* ignore */ }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        try { _pollCts?.Cancel(); } catch { /* ignore */ }
        try { _nexus?.Stop(); } catch { /* ignore */ }   // release the Nexus (restores its idle animation)
        PausePolling();   // drain any in-flight hardware read
        SavePosition();
        try { lock (_hwLock) { _engine?.ReleaseAll(); _hw?.Dispose(); } } catch { /* ignore */ }
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        System.Windows.Application.Current.Shutdown();
    }

    private static System.Windows.Media.Brush B(string hex) =>
        (System.Windows.Media.Brush)new BrushConverter().ConvertFromString(hex)!;

    private sealed class WinPos { public double Left { get; set; } public double Top { get; set; } public double W { get; set; } }
}

/// <summary>A small radial arc gauge: a 270° track with a colored value arc, a big % in the
/// middle, an optional sub-caption (e.g. temperature), and a label underneath. Built in code so
/// the value arc can be re-drawn each tick.</summary>
internal sealed class Gauge
{
    private const double Size = 88;
    private const double Stroke = 9;
    private const double StartAngle = 135;   // bottom-left; sweep clockwise with a gap at the bottom
    private const double SweepFull = 270;
    private static readonly System.Windows.Point C = new(Size / 2, Size / 2);
    private static readonly double R = (Size - Stroke) / 2 - 1;

    public Grid Root { get; }
    private readonly System.Windows.Shapes.Path _value;
    private readonly TextBlock _center;
    private readonly TextBlock _sub;
    private readonly System.Windows.Shapes.Polyline _spark;
    private readonly List<double?> _hist = new();
    private const int HistMax = 44;
    private const double SparkW = 62, SparkH = 16;

    public Gauge(string label)
    {
        var track = new System.Windows.Shapes.Path
        {
            Stroke = Brush("#243545"),
            StrokeThickness = Stroke,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Data = Arc(StartAngle, StartAngle + SweepFull)
        };
        _value = new System.Windows.Shapes.Path
        {
            Stroke = Brush("#4FC3F7"),
            StrokeThickness = Stroke,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };

        _center = new TextBlock
        {
            Text = "--",
            Foreground = Brush("#8DA2B4"),
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };
        _sub = new TextBlock
        {
            Foreground = Brush("#9FC0D6"),
            FontSize = 11,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 7)
        };

        var disc = new System.Windows.Shapes.Ellipse
        {
            Width = Size - 2 * Stroke - 10,
            Height = Size - 2 * Stroke - 10,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            Stroke = Brush("#1EFFFFFF"),
            StrokeThickness = 1,
            Fill = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Col("#22FFFFFF"), 0),
                    new GradientStop(Col("#08FFFFFF"), 0.45),
                    new GradientStop(Col("#00A8D8FF"), 1)
                },
                new System.Windows.Point(0.3, 0), new System.Windows.Point(0.7, 1))
        };

        var box = new Grid { Width = Size, Height = Size };
        box.Children.Add(track);
        box.Children.Add(_value);
        box.Children.Add(disc);
        box.Children.Add(_center);
        box.Children.Add(_sub);

        var lbl = new TextBlock
        {
            Text = label,
            Foreground = Brush("#8FA7BB"),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0)
        };

        _spark = new System.Windows.Shapes.Polyline
        {
            Stroke = Brush("#5AC8FA"),
            StrokeThickness = 1.4,
            StrokeLineJoin = PenLineJoin.Round,
        };
        var sparkBox = new Grid { Width = SparkW, Height = SparkH, Margin = new Thickness(0, 2, 0, 0) };
        sparkBox.Children.Add(_spark);

        var stack = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
        stack.Children.Add(box);
        stack.Children.Add(sparkBox);
        stack.Children.Add(lbl);
        Root = new Grid();
        Root.Children.Add(stack);
    }

    /// <summary>Append a sample to the rolling history and redraw the sparkline (auto-scaled).</summary>
    public void PushHistory(double? v)
    {
        _hist.Add(v);
        if (_hist.Count > HistMax) _hist.RemoveAt(0);

        var vals = _hist.Where(x => x.HasValue).Select(x => x!.Value).ToList();
        if (vals.Count < 2) { _spark.Points = new PointCollection(); return; }
        double min = vals.Min(), max = vals.Max();
        if (max - min < 1) { min -= 1; max += 1; }

        var pts = new PointCollection();
        for (int i = 0; i < _hist.Count; i++)
        {
            if (_hist[i] is not double val) continue;
            double x = (double)i / (HistMax - 1) * SparkW;
            double y = SparkH - 1 - (val - min) / (max - min) * (SparkH - 2);
            pts.Add(new System.Windows.Point(x, y));
        }
        _spark.Points = pts;
    }

    public void Set(double? pct, System.Windows.Media.Brush color, string? sub)
    {
        if (pct is double p && p > 0)
        {
            double f = Math.Clamp(p, 0, 100) / 100.0;
            _value.Data = Arc(StartAngle, StartAngle + SweepFull * f);
            _value.Stroke = color;
            _center.Text = $"{p:F0}%";
            _center.Foreground = Brush("#EAF6FF");
        }
        else
        {
            _value.Data = Geometry.Empty;
            _center.Text = "--";
            _center.Foreground = Brush("#5B7183");
        }
        _sub.Text = sub ?? "";
    }

    private static PathGeometry Arc(double a0, double a1)
    {
        var fig = new PathFigure { StartPoint = OnCircle(a0), IsClosed = false };
        fig.Segments.Add(new ArcSegment(OnCircle(a1), new System.Windows.Size(R, R), 0,
            (a1 - a0) > 180, SweepDirection.Clockwise, true));
        var g = new PathGeometry();
        g.Figures.Add(fig);
        return g;
    }

    private static System.Windows.Point OnCircle(double angleDeg)
    {
        double rad = angleDeg * Math.PI / 180.0;
        return new System.Windows.Point(C.X + R * Math.Cos(rad), C.Y + R * Math.Sin(rad));
    }

    private static System.Windows.Media.Brush Brush(string hex) =>
        (System.Windows.Media.Brush)new BrushConverter().ConvertFromString(hex)!;

    private static System.Windows.Media.Color Col(string hex) =>
        (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex)!;
}
