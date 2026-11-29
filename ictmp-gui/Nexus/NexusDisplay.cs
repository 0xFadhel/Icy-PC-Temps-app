using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Control;

namespace IcTmp.Gui.Nexus;

/// <summary>
/// Drives a connected Corsair iCUE Nexus from a user-designed <see cref="NexusLayout"/>. Owns a single
/// loop thread that drains touch (~104Hz) then renders a frame only when something changed or the page
/// animates. Rendering is delegated to the shared <see cref="NexusRenderer"/> so the device shows exactly
/// what the Nexus Menu editor previews. Touch: swipe = change page; tap = the interactive widget under
/// that X (button action / profile / BOOST / media). The editor can live-mirror edits via SetPreview.
/// </summary>
internal sealed class NexusDisplay : IDisposable
{
    private const int W = NexusDevice.Width, H = NexusDevice.Height;
    private const int SwipeTravel = 70;
    private const double GapMergeMs = 70, TransMs = 170, IdleDimSec = 25;

    // callbacks into the widget (it marshals to the UI thread)
    public Action<string>? SetProfile;
    public Action? ToggleBoost;

    public string Status { get; private set; } = "off";
    public bool Active => _dev != null;

    private NexusDevice? _dev;
    private Thread? _loop;
    private volatile bool _run;
    private volatile NexusData _data = new();

    private readonly NexusRenderer _renderer = new();
    private readonly NowPlaying _np = new();
    private readonly DateTime _t0 = DateTime.UtcNow;

    private NexusLayout _layout = NexusLayout.Load();
    private volatile NexusLayout? _preview;      // editor live-mirror (transient)
    private volatile int _previewPage;

    // touch/animation state (single loop thread)
    private int _page, _pressedX = -1;
    private string _toast = "";
    private DateTime _toastUntil, _lastTouch = DateTime.UtcNow;
    private int _transFrom = -1, _transDir;
    private DateTime _transStart;
    private bool _transActive;
    private bool _gActive, _gDown, _gPendingFinalize;
    private int _gStartX, _gMinX, _gMaxX, _gLastX;
    private DateTime _gLiftUtc;
    private bool _dirty = true;

    // ---------------- lifecycle ----------------
    public bool Start()
    {
        if (_dev != null) return true;
        var dev = NexusDevice.Open(out var msg);
        Status = msg;
        if (dev == null) return false;
        _dev = dev;
        try { _dev.SetBrightness(100); } catch { }
        _np.Init();
        _run = true;
        _loop = new Thread(Loop) { IsBackground = true, Name = "nexus" };
        _loop.Start();
        Status = "Nexus active.";
        return true;
    }

    public void Stop()
    {
        _run = false;
        try { _loop?.Join(700); } catch { }
        _loop = null;
        var d = _dev; _dev = null;
        try { d?.Dispose(); } catch { }
        Status = "off";
    }

    public void Dispose() => Stop();

    public void Update(NexusData d) => _data = d;

    public void ReloadLayout() { _layout = NexusLayout.Load(); _dirty = true; }

    /// <summary>Editor live-mirror: show this layout/page on the panel instead of the saved one. Pass
    /// null to stop previewing.</summary>
    public void SetPreview(NexusLayout? layout, int pageIndex)
    {
        _preview = layout;
        _previewPage = pageIndex;
        _dirty = true;
    }

    private NexusLayout Eff => _preview ?? _layout;
    private int PageCount => Math.Max(1, Eff.Pages.Count);
    private NexusPage CurrentPage
    {
        get { var l = Eff; int i = _preview != null ? _previewPage : _page; return l.Pages[Math.Clamp(i, 0, l.Pages.Count - 1)]; }
    }

    // ---------------- loop ----------------
    private void Loop()
    {
        var net = new NetMeter();
        var frame = new NexusFrame();
        var lastSample = DateTime.MinValue;
        int bright = 100;

        while (_run)
        {
            var dev = _dev;
            if (dev == null) break;
            bool previewing = _preview != null;

            // 1) drain pending touch reports (capped so a held finger can't starve rendering)
            int drained = 0;
            while (drained++ < 64 && dev.TryReadTouch(out bool contact, out int x))
            {
                var tnow = DateTime.UtcNow;
                _lastTouch = tnow;
                if (contact)
                {
                    if (!_gActive) { _gActive = true; _gStartX = _gMinX = _gMaxX = _gLastX = x; }
                    else { _gLastX = x; if (x < _gMinX) _gMinX = x; if (x > _gMaxX) _gMaxX = x; }
                    _gDown = true; _gPendingFinalize = false; _pressedX = x;
                }
                else if (_gDown) { _gDown = false; _gLiftUtc = tnow; _gPendingFinalize = true; _pressedX = -1; }
                _dirty = true;
            }

            var now = DateTime.UtcNow;

            // 2) finalize a gesture (swipe = page, tap = widget action) — not while the editor previews
            if (_gPendingFinalize && !_gDown && (now - _gLiftUtc).TotalMilliseconds > GapMergeMs)
            {
                if (!previewing)
                {
                    int travel = _gMaxX - _gMinX, delta = _gLastX - _gStartX;
                    if (travel > SwipeTravel)
                    {
                        int dir = delta < 0 ? 1 : -1;
                        _transFrom = _page; _transDir = dir; _transStart = now; _transActive = true;
                        _page = ((_page + dir) % PageCount + PageCount) % PageCount;
                    }
                    else TapAt(_gLastX, now);
                }
                _gActive = false; _gPendingFinalize = false; _pressedX = -1; _dirty = true;
            }

            // 3) ambient sampling (network + media) ~1s
            if ((now - lastSample).TotalMilliseconds >= 1000)
            {
                (frame.NetDown, frame.NetUp) = net.Sample();
                _np.Poll(); frame.NpTitle = _np.Title; frame.NpArtist = _np.Artist; frame.NpPlaying = _np.Playing;
                lastSample = now;
                _dirty = true;
            }
            frame.Data = _data;
            frame.Time = (now - _t0).TotalSeconds;
            frame.PressedX = _pressedX;

            // 4) auto-dim
            double idle = (now - _lastTouch).TotalSeconds;
            int wantBright = idle > IdleDimSec ? 30 : 100;
            if (wantBright != bright) { bright = wantBright; try { dev.SetBrightness(bright); } catch { } _dirty = true; }

            // 5) transition progress
            double progress = 1; bool trans = _transActive && !previewing;
            if (trans)
            {
                progress = (now - _transStart).TotalMilliseconds / TransMs;
                if (progress >= 1) { progress = 1; _transActive = false; trans = false; }
            }

            // 6) render + push — only when changed, or the page/transition/preview animates
            var page = CurrentPage;
            bool toastVisible = now < _toastUntil;
            bool animate = previewing || trans || toastVisible || _pressedX >= 0 || PageAnimates(page);
            if (animate || _dirty)
            {
                try
                {
                    using var fb = Compose(page, trans, progress, frame, toastVisible ? _toast : "");
                    dev.PushFrame(NexusRenderer.ToBgra(fb));
                }
                catch { break; }
                _dirty = false;
            }
            else Thread.Sleep(12);
        }
    }

    private static bool PageAnimates(NexusPage p) =>
        p.Background == "cyber" || p.Widgets.Any(w => w.Type == NxWidget.Stat && w.Style == "arc");

    // compose the final frame: current page (or a slide between two), plus page dots + toast chrome
    private Bitmap Compose(NexusPage page, bool trans, double progress, NexusFrame frame, string toast)
    {
        var outp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(outp);
        g.Clear(Color.FromArgb(255, 8, 12, 20));

        if (trans && _transFrom >= 0 && _transFrom < Eff.Pages.Count)
        {
            using var from = _renderer.RenderPageBitmap(Eff.Pages[_transFrom], frame);
            using var to = _renderer.RenderPageBitmap(page, frame);
            g.DrawImageUnscaled(from, (int)(-_transDir * W * progress), 0);
            g.DrawImageUnscaled(to, (int)(_transDir * W * (1 - progress)), 0);
        }
        else
        {
            using var c = _renderer.RenderPageBitmap(page, frame);
            g.DrawImageUnscaled(c, 0, 0);
        }

        DrawPageDots(g, _preview != null ? _previewPage : _page);
        if (toast.Length > 0) DrawToast(g, toast);
        return outp;
    }

    // ---------------- touch → actions ----------------
    private void TapAt(int x, DateTime now)
    {
        var page = CurrentPage;
        var d = _data;
        // topmost first (last drawn wins)
        for (int i = page.Widgets.Count - 1; i >= 0; i--)
        {
            var w = page.Widgets[i];
            if (x < w.X || x >= w.X + w.W) continue;
            switch (w.Type)
            {
                case NxWidget.Button:
                    RunButton(w); Toast(w.Label ?? "", now); return;
                case NxWidget.FanControls:
                {
                    int n = NexusRenderer.FanZoneCount(d);
                    int sub = Math.Clamp((int)((x - w.X) * n / w.W), 0, n - 1);
                    var profs = d.Profiles.Take(3).ToArray();
                    if (sub < profs.Length) { SetProfile?.Invoke(profs[sub]); Toast(profs[sub], now); }
                    else { ToggleBoost?.Invoke(); Toast("BOOST", now); }
                    return;
                }
                case NxWidget.NowPlaying:
                {
                    int sub = Math.Clamp((int)((x - w.X) * 3 / w.W), 0, 2);
                    _np.Control(sub); Toast(sub == 0 ? "⏮" : sub == 1 ? "⏯" : "⏭", now); return;
                }
            }
        }
    }

    private void RunButton(NexusWidget w)
    {
        try
        {
            switch (w.Action)
            {
                case NxAction.Profile: if (!string.IsNullOrEmpty(w.ActionArg)) SetProfile?.Invoke(w.ActionArg); break;
                case NxAction.Boost: ToggleBoost?.Invoke(); break;
                case NxAction.MediaPrev: _np.Control(0); break;
                case NxAction.MediaPlayPause: _np.Control(1); break;
                case NxAction.MediaNext: _np.Control(2); break;
                case NxAction.Launch:
                    if (!string.IsNullOrWhiteSpace(w.ActionArg)) Process.Start(new ProcessStartInfo(w.ActionArg) { UseShellExecute = true });
                    break;
                case NxAction.Url:
                    if (!string.IsNullOrWhiteSpace(w.ActionArg)) Process.Start(new ProcessStartInfo(w.ActionArg) { UseShellExecute = true });
                    break;
                case NxAction.Hotkey:
                    if (!string.IsNullOrWhiteSpace(w.ActionArg)) SendHotkey(w.ActionArg);
                    break;
            }
        }
        catch { /* ignore action failures */ }
    }

    private void Toast(string s, DateTime now) { if (s.Length == 0) return; _toast = s; _toastUntil = now.AddMilliseconds(1100); }

    // ---------------- device chrome (page dots + toast) ----------------
    private static readonly Font FTitle = new("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel);
    private static readonly SolidBrush BIcy = new(Color.FromArgb(255, 127, 227, 255));

    private void DrawPageDots(Graphics g, int page)
    {
        int n = PageCount, d = 4, gap = 6; float totalW = n * d + (n - 1) * gap, x0 = (W - totalW) / 2f, y = H - 5;
        for (int i = 0; i < n; i++)
        {
            using var b = new SolidBrush(i == page ? Color.FromArgb(255, 127, 227, 255) : Color.FromArgb(255, 60, 74, 90));
            g.FillEllipse(b, x0 + i * (d + gap), y, d, d);
        }
    }

    private static void DrawToast(Graphics g, string toast)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var ts = g.MeasureString(toast, FTitle);
        using var tb = new SolidBrush(Color.FromArgb(235, 6, 10, 18));
        g.FillRectangle(tb, (W - ts.Width) / 2f - 10, (H - ts.Height) / 2f - 2, ts.Width + 20, ts.Height + 4);
        g.DrawString(toast, FTitle, BIcy, (W - ts.Width) / 2f, (H - ts.Height) / 2f);
    }

    // ---------------- hotkey sender ----------------
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    private const uint KEYUP = 0x2;

    private static void SendHotkey(string spec)
    {
        var parts = spec.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var mods = new List<byte>(); byte key = 0;
        foreach (var p in parts)
        {
            switch (p.ToLowerInvariant())
            {
                case "ctrl": case "control": mods.Add(0x11); break;
                case "alt": mods.Add(0x12); break;
                case "shift": mods.Add(0x10); break;
                case "win": case "meta": mods.Add(0x5B); break;
                default: key = MapKey(p); break;
            }
        }
        if (key == 0 && mods.Count == 0) return;
        foreach (var m in mods) keybd_event(m, 0, 0, UIntPtr.Zero);
        if (key != 0) { keybd_event(key, 0, 0, UIntPtr.Zero); keybd_event(key, 0, KEYUP, UIntPtr.Zero); }
        for (int i = mods.Count - 1; i >= 0; i--) keybd_event(mods[i], 0, KEYUP, UIntPtr.Zero);
    }

    private static byte MapKey(string k)
    {
        k = k.ToLowerInvariant();
        if (k.Length == 1)
        {
            char c = k[0];
            if (c is >= 'a' and <= 'z') return (byte)char.ToUpperInvariant(c);
            if (c is >= '0' and <= '9') return (byte)c;
        }
        if (k.Length >= 2 && k[0] == 'f' && int.TryParse(k[1..], out int fn) && fn is >= 1 and <= 12) return (byte)(0x70 + fn - 1);
        return k switch
        {
            "space" => 0x20, "enter" or "return" => 0x0D, "tab" => 0x09, "esc" or "escape" => 0x1B,
            "play" or "playpause" => 0xB3, "next" => 0xB0, "prev" or "previous" => 0xB1, "stop" => 0xB2,
            "mute" => 0xAD, "volup" => 0xAF, "voldown" => 0xAE,
            "up" => 0x26, "down" => 0x28, "left" => 0x25, "right" => 0x27,
            _ => 0,
        };
    }

    // ---------------- helpers: network + media ----------------
    private sealed class NetMeter
    {
        private long _rx, _tx; private DateTime _t; private bool _have;
        public (double down, double up) Sample()
        {
            long rx = 0, tx = 0;
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback || ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                try { var s = ni.GetIPv4Statistics(); rx += s.BytesReceived; tx += s.BytesSent; } catch { }
            }
            var now = DateTime.UtcNow;
            if (!_have) { _rx = rx; _tx = tx; _t = now; _have = true; return (0, 0); }
            double dt = (now - _t).TotalSeconds; if (dt <= 0) dt = 1;
            double d = (rx - _rx) / dt, u = (tx - _tx) / dt; _rx = rx; _tx = tx; _t = now;
            return (Math.Max(0, d), Math.Max(0, u));
        }
    }

    private sealed class NowPlaying
    {
        private GlobalSystemMediaTransportControlsSessionManager? _mgr;
        public string Title = "", Artist = ""; public bool Playing;

        public void Init() { try { _mgr = Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync()); } catch { _mgr = null; } }

        public void Poll()
        {
            if (_mgr == null) { Title = "(media unavailable)"; return; }
            try
            {
                var s = _mgr.GetCurrentSession();
                if (s == null) { Title = "Nothing playing"; Artist = ""; Playing = false; return; }
                var p = Wait(s.TryGetMediaPropertiesAsync());
                Title = p.Title ?? ""; Artist = p.Artist ?? "";
                Playing = s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            }
            catch { }
        }

        public void Control(int zone)
        {
            if (_mgr == null) return;
            try
            {
                var s = _mgr.GetCurrentSession(); if (s == null) return;
                switch (zone)
                {
                    case 0: Wait(s.TrySkipPreviousAsync()); break;
                    case 1: Wait(s.TryTogglePlayPauseAsync()); break;
                    case 2: Wait(s.TrySkipNextAsync()); break;
                }
            }
            catch { }
        }

        private static T Wait<T>(IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>();
            op.Completed = (o, _) => { try { tcs.SetResult(o.GetResults()); } catch (Exception e) { tcs.SetException(e); } };
            return tcs.Task.GetAwaiter().GetResult();
        }
    }
}
