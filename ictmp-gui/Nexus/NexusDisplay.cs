using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Control;

namespace IcTmp.Gui.Nexus;

/// <summary>
/// Drives a connected Corsair iCUE Nexus (640x48 touch strip) with the widget's live data. Owns a
/// background render thread (~22fps) + touch thread; renders four swipeable pages — STATS, cyberpunk
/// GAUGES, FANS (tap to switch profile / toggle BOOST), NOW PLAYING (Windows media session). Data comes
/// from <see cref="NexusData"/> fed by the widget; touch actions are raised via callbacks the widget
/// marshals to its UI thread. Start()/Stop() open/release the panel (restoring the Corsair idle anim).
/// </summary>
internal sealed class NexusDisplay : IDisposable
{
    private const int W = NexusDevice.Width, H = NexusDevice.Height;
    private const int N = 4;                    // STATS, GAUGES, FANS, NOW PLAYING
    private const int SwipeTravel = 70;
    private const double GapMergeMs = 70, TransMs = 170, IdleDimSec = 25;

    // callbacks into the widget (it marshals to the UI thread)
    public Action<string>? SetProfile;
    public Action? ToggleBoost;

    public string Status { get; private set; } = "off";

    private NexusDevice? _dev;
    private Thread? _loop;
    private volatile bool _run;
    private volatile NexusData _data = new();

    private readonly NowPlaying _np = new();
    private readonly DateTime _t0 = DateTime.UtcNow;

    // touch/animation state (single loop thread — no locking needed)
    private int _page, _pressedZone = -1;
    private string _toast = "";
    private DateTime _toastUntil, _lastTouch = DateTime.UtcNow;
    private int _transFrom = -1, _transDir;
    private DateTime _transStart;
    private bool _transActive;
    private bool _gActive, _gDown, _gPendingFinalize;
    private int _gStartX, _gMinX, _gMaxX, _gLastX;
    private DateTime _gLiftUtc;

    // animation (render thread)
    private double _dCpu, _dGpu, _dRam, _dDn, _dUp, _netPeak = 65536;
    private Bitmap? _bg, _userBg;
    private bool _dirty = true;            // push a frame only when something changed (or a page animates)

    public bool Active => _dev != null;

    public bool Start()
    {
        if (_dev != null) return true;
        var dev = NexusDevice.Open(out var msg);
        Status = msg;
        if (dev == null) return false;
        _dev = dev;
        try { _dev.SetBrightness(100); } catch { }
        _np.Init();
        _userBg = LoadUserBg();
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

    public void Update(NexusData d) => _data = d;

    public void Dispose() => Stop();

    // ---------------- single loop: read touch, then render a frame (no concurrent HID access) ----------------
    private void Loop()
    {
        var net = new NetMeter();
        var ctx = new Ctx();
        var lastSample = DateTime.MinValue;
        int bright = 100;

        while (_run)
        {
            var dev = _dev;
            if (dev == null) break;

            // 1) drain pending touch reports (input arrives ~104Hz; draining avoids a laggy backlog).
            // Cap per iteration so a held finger can't starve rendering.
            int drained = 0;
            while (drained++ < 64 && dev.TryReadTouch(out bool contact, out int x))
            {
                var tnow = DateTime.UtcNow;
                _lastTouch = tnow;
                var d = _data;
                if (contact)
                {
                    if (!_gActive) { _gActive = true; _gStartX = _gMinX = _gMaxX = _gLastX = x; }
                    else { _gLastX = x; if (x < _gMinX) _gMinX = x; if (x > _gMaxX) _gMaxX = x; }
                    _gDown = true; _gPendingFinalize = false;
                    _pressedZone = Zones(_page, d) > 0 ? ZoneAt(_page, _gLastX, d) : -1;
                }
                else if (_gDown) { _gDown = false; _gLiftUtc = tnow; _gPendingFinalize = true; _pressedZone = -1; }
                _dirty = true;
            }

            var now = DateTime.UtcNow;

            // 2) finalize a gesture once the merge window passes (swipe = page, tap = action)
            if (_gPendingFinalize && !_gDown && (now - _gLiftUtc).TotalMilliseconds > GapMergeMs)
            {
                var d = _data;
                int travel = _gMaxX - _gMinX, net2 = _gLastX - _gStartX;
                if (travel > SwipeTravel)
                {
                    int dir = net2 < 0 ? 1 : -1;
                    _transFrom = _page; _transDir = dir; _transStart = now; _transActive = true;
                    _page = ((_page + dir) % N + N) % N;
                }
                else if (Zones(_page, d) > 0)
                {
                    int z = ZoneAt(_page, _gLastX, d);
                    int page = _page;
                    _toast = ZoneLabel(page, z, d); _toastUntil = now.AddMilliseconds(1100);
                    try { Activate(page, z, d); } catch { }
                }
                _gActive = false; _gPendingFinalize = false; _pressedZone = -1;
                _dirty = true;
            }

            // 3) sample network + media ~1s
            if ((now - lastSample).TotalMilliseconds >= 1000)
            {
                (ctx.NetDown, ctx.NetUp) = net.Sample();
                _np.Poll(); ctx.NpTitle = _np.Title; ctx.NpArtist = _np.Artist; ctx.NpPlaying = _np.Playing;
                lastSample = now;
                _dirty = true;
            }
            ctx.Data = _data;
            ctx.Time = (now - _t0).TotalSeconds;

            // 4) auto-dim
            double idle = (now - _lastTouch).TotalSeconds;
            int wantBright = idle > IdleDimSec ? 30 : 100;
            if (wantBright != bright) { bright = wantBright; try { dev.SetBrightness(bright); } catch { } _dirty = true; }

            // 5) transition progress
            double progress = 1; bool trans = _transActive;
            if (trans)
            {
                progress = (now - _transStart).TotalMilliseconds / TransMs;
                if (progress >= 1) { progress = 1; _transActive = false; trans = false; }
            }

            // 6) render + push — only when something changed, or the page/transition is animating.
            // The GAUGES page (index 1) animates (scanline/pulse/eased needles); other pages are static
            // until data/touch/toast changes, so we avoid pushing a full 124 KB frame every loop.
            bool toastVisible = now < _toastUntil;
            bool animate = _page == 1 || trans || _gActive || toastVisible;
            if (animate || _dirty)
            {
                ctx.Pressed = _pressedZone;
                try
                {
                    using var frame = Compose(_page, _transFrom, _transDir, trans, progress, ctx, toastVisible ? _toast : "");
                    dev.PushFrame(ToBgra(frame));
                }
                catch { break; }   // device went away
                _dirty = false;
            }
            else Thread.Sleep(12);   // static page & idle → don't spin on reads
        }
    }

    private static int Zones(int page, NexusData d) => page switch
    {
        2 => Math.Min(3, d.Profiles.Length) + 1,   // FANS: profiles (≤3) + BOOST
        3 => 3,                                     // NOW PLAYING: prev / play-pause / next
        _ => 0,
    };

    private static int ZoneAt(int page, int x, NexusData d)
    {
        int n = Zones(page, d);
        if (n <= 0) return -1;
        int z = x * n / W;
        return z < 0 ? 0 : z >= n ? n - 1 : z;
    }

    private static string ZoneLabel(int page, int z, NexusData d)
    {
        if (page == 2)
        {
            var profs = d.Profiles.Take(3).ToArray();
            return z < profs.Length ? profs[z] : "BOOST";
        }
        if (page == 3) return z == 0 ? "⏮" : z == 1 ? "⏯" : "⏭";
        return "";
    }

    private void Activate(int page, int z, NexusData d)
    {
        if (page == 2)
        {
            var profs = d.Profiles.Take(3).ToArray();
            if (z < profs.Length) SetProfile?.Invoke(profs[z]); else ToggleBoost?.Invoke();
        }
        else if (page == 3) _np.Control(z);
    }

    // ---------------- compositing ----------------
    private Bitmap Compose(int page, int transFrom, int transDir, bool trans, double progress, Ctx ctx, string toast)
    {
        var frame = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(frame);
        g.Clear(Color.FromArgb(255, 8, 12, 20));
        if (trans && transFrom >= 0)
        {
            using var from = RenderContent(transFrom, ctx, -1);
            using var to = RenderContent(page, ctx, ctx.Pressed);
            g.DrawImageUnscaled(from, (int)(-transDir * W * progress), 0);
            g.DrawImageUnscaled(to, (int)(transDir * W * (1 - progress)), 0);
        }
        else
        {
            using var c = RenderContent(page, ctx, ctx.Pressed);
            g.DrawImageUnscaled(c, 0, 0);
        }
        DrawPageDots(g, page);
        if (toast.Length > 0) DrawToast(g, toast);
        return frame;
    }

    private Bitmap RenderContent(int page, Ctx ctx, int pressed)
    {
        var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(Color.FromArgb(255, 8, 12, 20));
        ctx.Pressed = pressed;
        switch (page)
        {
            case 0: DrawStats(g, ctx); break;
            case 1: DrawGauges(g, ctx); break;
            case 2: DrawFans(g, ctx); break;
            default: DrawNowPlaying(g, ctx); break;
        }
        return bmp;
    }

    // ---------------- fonts / brushes ----------------
    private static readonly Font FTitle = new("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel);
    private static readonly Font FBtn = new("Segoe UI", 13, FontStyle.Bold, GraphicsUnit.Pixel);
    private static readonly Font FNp = new("Segoe UI", 16, FontStyle.Bold, GraphicsUnit.Pixel);
    private static readonly Font FSmall = new("Segoe UI", 11, FontStyle.Regular, GraphicsUnit.Pixel);
    private static readonly Font FGauge = new("Segoe UI", 10, FontStyle.Bold, GraphicsUnit.Pixel);
    private static readonly SolidBrush BIcy = new(Color.FromArgb(255, 127, 227, 255));
    private static readonly SolidBrush BWhite = new(Color.White);
    private static readonly SolidBrush BDim = new(Color.FromArgb(255, 120, 141, 162));
    private static readonly Color NeonCyan = Color.FromArgb(255, 0, 230, 255);
    private static readonly Color NeonPink = Color.FromArgb(255, 255, 46, 151);
    private static readonly Color NeonLime = Color.FromArgb(255, 160, 255, 60);

    // ---------------- STATS ----------------
    private static void DrawStats(Graphics g, Ctx c)
    {
        var d = c.Data;
        DrawBar(g, 6, 40, 286, 290, 5, "CPU", d.CpuLoad, Val(d.CpuLoad, d.CpuTemp, d.Fahrenheit));
        DrawBar(g, 6, 40, 286, 290, 27, "RAM", d.RamLoad, Val(d.RamLoad, null, d.Fahrenheit));
        DrawBar(g, 330, 362, 556, 562, 5, "GPU", d.GpuLoad, Val(d.GpuLoad, d.GpuTemp, d.Fahrenheit));

        const int ny = 27;
        using var blue = new SolidBrush(Color.FromArgb(255, 80, 170, 255));
        using var red = new SolidBrush(Color.FromArgb(255, 255, 95, 95));
        string dn = "↓ " + Rate(c.NetDown);
        g.DrawString(dn, FSmall, blue, 330, ny);
        float dw = g.MeasureString(dn, FSmall).Width;
        g.DrawString("↑ " + Rate(c.NetUp), FSmall, red, 330 + dw + 10, ny);
        string clock = DateTime.Now.ToString("HH:mm");
        var cs = g.MeasureString(clock, FTitle);
        g.DrawString(clock, FTitle, BWhite, W - cs.Width - 6, ny - 2);
    }

    private static string Val(double? load, double? temp, bool f) =>
        load is not double l ? "--" : temp is double ? $"{l:F0}% {FmtTemp(temp, f)}" : $"{l:F0}%";

    private static string FmtTemp(double? c, bool f) =>
        c is not double v ? "" : f ? $"{v * 9 / 5 + 32:F0}°" : $"{v:F0}°";

    private static void DrawBar(Graphics g, int labelX, int barX, int barRight, int valueX, int y, string label, double? load, string valueText)
    {
        g.DrawString(label, FSmall, BDim, labelX, y);
        using var tb = new SolidBrush(Color.FromArgb(255, 24, 36, 50));
        FillRound(g, tb, new Rectangle(barX, y + 4, barRight - barX, 8), 4);
        if (load is double l)
        {
            using var fb = new SolidBrush(LevelColor(l));
            int fw = (int)((barRight - barX) * Math.Clamp(l, 0, 100) / 100.0);
            if (fw > 2) FillRound(g, fb, new Rectangle(barX, y + 4, fw, 8), 4);
        }
        g.DrawString(valueText, FSmall, load.HasValue ? BWhite : BDim, valueX, y);
    }

    private static Color LevelColor(double pct) => pct >= 90 ? Color.FromArgb(255, 255, 107, 107)
        : pct >= 72 ? Color.FromArgb(255, 255, 193, 77)
        : pct >= 45 ? Color.FromArgb(255, 90, 184, 245)
        : Color.FromArgb(255, 102, 227, 238);

    // ---------------- GAUGES (cyberpunk) ----------------
    private void DrawGauges(Graphics g, Ctx c)
    {
        var d = c.Data; double t = c.Time;
        DrawCyberBg(g, t);

        double cpu = d.CpuLoad ?? 0, gpu = d.GpuLoad ?? 0, ram = d.RamLoad ?? 0;
        _dCpu += (cpu - _dCpu) * 0.18; _dGpu += (gpu - _dGpu) * 0.18; _dRam += (ram - _dRam) * 0.18;
        _dDn += (c.NetDown - _dDn) * 0.25; _dUp += (c.NetUp - _dUp) * 0.25;

        NeonArc(g, 80, 20, 15, _dCpu / 100.0, NeonCyan, d.CpuLoad is double ? $"{cpu:0}" : "--", "CPU", Pulse(t, 0));
        NeonArc(g, 240, 20, 15, _dGpu / 100.0, NeonPink, d.GpuLoad is double ? $"{gpu:0}" : "--", "GPU", Pulse(t, 1));
        NeonArc(g, 400, 20, 15, _dRam / 100.0, NeonLime, d.RamLoad is double ? $"{ram:0}" : "--", "RAM", Pulse(t, 2));

        // temperatures printed to the right of each gauge (CPU/GPU have sensors; RAM doesn't)
        DrawGaugeTemp(g, 80, d.CpuTemp, d.Fahrenheit, NeonCyan);
        DrawGaugeTemp(g, 240, d.GpuTemp, d.Fahrenheit, NeonPink);

        _netPeak = Math.Max(_netPeak * 0.97, Math.Max(c.NetDown, c.NetUp));
        if (_netPeak < 65536) _netPeak = 65536;
        NeonArc(g, 545, 19, 11, _dDn / _netPeak, NeonCyan, "↓", "", Pulse(t, 3));
        NeonArc(g, 578, 19, 11, _dUp / _netPeak, NeonPink, "↑", "", Pulse(t, 4));
        DrawNetRate(g, 532, c.NetDown, NeonCyan, rightAlign: true);   // down rate, left of the ↓ arc
        DrawNetRate(g, 591, c.NetUp, NeonPink, rightAlign: false);    // up rate, right of the ↑ arc
        var ls = g.MeasureString("NET", FSmall);
        using var nb = new SolidBrush(Color.FromArgb(220, NeonCyan));
        g.DrawString("NET", FSmall, nb, 561 - ls.Width / 2, 32);
    }

    private static void DrawGaugeTemp(Graphics g, float cx, double? temp, bool f, Color col)
    {
        if (temp is not double) return;
        using var b = new SolidBrush(Color.FromArgb(235, col));
        g.DrawString(FmtTemp(temp, f), FGauge, b, cx + 16, 13);
    }

    private static void DrawNetRate(Graphics g, float x, double bps, Color col, bool rightAlign)
    {
        string s = RateShort(bps);
        var sz = g.MeasureString(s, FGauge);
        using var b = new SolidBrush(Color.FromArgb(235, col));
        g.DrawString(s, FGauge, b, rightAlign ? x - sz.Width : x, 13);
    }

    private static string RateShort(double bps) =>
        bps >= 1048576 ? $"{bps / 1048576:0.#}M" : bps >= 1024 ? $"{bps / 1024:0}K" : $"{bps:0}B";

    private static double Pulse(double t, int i) => 0.5 + 0.5 * Math.Sin(t * 2.2 + i * 0.7);

    private void DrawCyberBg(Graphics g, double t)
    {
        var bg = _userBg ?? (_bg ??= BuildNightCity());
        g.DrawImageUnscaled(bg, 0, 0);
        using (var topdark = new LinearGradientBrush(new Rectangle(0, 0, W, 22), Color.FromArgb(80, 0, 0, 6), Color.FromArgb(0, 0, 0, 0), 90f))
            g.FillRectangle(topdark, 0, 0, W, 22);
        float sy = (float)((t * 20) % H);
        using (var sc = new Pen(Color.FromArgb(40, 0, 230, 255), 2f)) g.DrawLine(sc, 0, sy, W, sy);
    }

    /// <summary>Original cyberpunk skyline backdrop (not game art). Generated once, cached.</summary>
    private static Bitmap BuildNightCity()
    {
        var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.None;
        using (var sky = new LinearGradientBrush(new Rectangle(0, 0, W, H), Color.FromArgb(255, 28, 6, 46), Color.FromArgb(255, 4, 2, 14), 90f))
            g.FillRectangle(sky, 0, 0, W, H);
        GlowEllipse(g, W * 0.46f, H + 8, 420, 70, Color.FromArgb(55, 255, 150, 40));
        GlowEllipse(g, W * 0.46f, H + 8, 240, 48, Color.FromArgb(45, 255, 180, 60));
        GlowEllipse(g, W * 0.74f, H + 6, 220, 46, Color.FromArgb(40, 255, 60, 140));
        var rnd = new Random(2077);
        int x = 0;
        while (x < W)
        {
            int bw = rnd.Next(14, 40), bh = rnd.Next(12, 32), top = H - bh;
            using (var bb = new SolidBrush(Color.FromArgb(255, 6, 8, 18))) g.FillRectangle(bb, x, top, bw, bh);
            using (var edge = new Pen(Color.FromArgb(90, 0, 230, 255), 1f)) g.DrawLine(edge, x, top, x + bw, top);
            for (int wy = top + 2; wy < H - 1; wy += 3)
                for (int wx = x + 2; wx < x + bw - 1; wx += 3)
                    if (rnd.NextDouble() < 0.45) { using var wb = new SolidBrush(WindowColor(rnd)); g.FillRectangle(wb, wx, wy, 1, 1); }
            x += bw + rnd.Next(1, 4);
        }
        return bmp;
    }

    private static void GlowEllipse(Graphics g, float cx, float cy, float rw, float rh, Color col)
    { using var b = new SolidBrush(col); g.FillEllipse(b, cx - rw / 2, cy - rh / 2, rw, rh); }

    private static Color WindowColor(Random r)
    {
        double v = r.NextDouble();
        return v < 0.6 ? Color.FromArgb(255, 255, 200, 90) : v < 0.82 ? Color.FromArgb(255, 0, 230, 255) : Color.FromArgb(255, 255, 70, 150);
    }

    private void NeonArc(Graphics g, float cx, float cy, float r, double frac, Color neon, string center, string label, double pulse)
    {
        using (var track = new Pen(Color.FromArgb(55, neon), 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawArc(track, cx - r, cy - r, 2 * r, 2 * r, 135, 270);
        float sweep = (float)(270 * Math.Clamp(frac, 0, 1));
        if (frac > 0.003)
        {
            PenArc(g, cx, cy, r, 135, sweep, Color.FromArgb((int)(40 + 35 * pulse), neon), 9f);
            PenArc(g, cx, cy, r, 135, sweep, Color.FromArgb(150, neon), 5f);
            PenArc(g, cx, cy, r, 135, sweep, Color.FromArgb(255, Lighten(neon, 0.55)), 2.3f);
        }
        if (center.Length > 0) GlowText(g, center, FGauge, neon, cx, cy - 1);
        if (label.Length > 0)
        {
            var ls = g.MeasureString(label, FSmall);
            using var lb = new SolidBrush(Color.FromArgb(210, neon));
            g.DrawString(label, FSmall, lb, cx - ls.Width / 2, cy + r - 1);
        }
    }

    private static void PenArc(Graphics g, float cx, float cy, float r, float start, float sweep, Color col, float w)
    { using var p = new Pen(col, w) { StartCap = LineCap.Round, EndCap = LineCap.Round }; g.DrawArc(p, cx - r, cy - r, 2 * r, 2 * r, start, sweep); }

    private static void GlowText(Graphics g, string s, Font f, Color neon, float cx, float cy)
    {
        var sz = g.MeasureString(s, f);
        float x = cx - sz.Width / 2, y = cy - sz.Height / 2;
        using var glow = new SolidBrush(Color.FromArgb(120, neon));
        g.DrawString(s, f, glow, x - 1, y); g.DrawString(s, f, glow, x + 1, y);
        g.DrawString(s, f, glow, x, y - 1); g.DrawString(s, f, glow, x, y + 1);
        g.DrawString(s, f, BWhite, x, y);
    }

    private static Color Lighten(Color c, double a) =>
        Color.FromArgb(c.A, (int)(c.R + (255 - c.R) * a), (int)(c.G + (255 - c.G) * a), (int)(c.B + (255 - c.B) * a));

    // ---------------- FANS ----------------
    private static void DrawFans(Graphics g, Ctx c)
    {
        var d = c.Data;
        int fy = 3;
        foreach (var f in d.Fans.Take(2))
        {
            string rpm = f.Rpm is double r && r > 0 ? $"{r:F0} rpm" : "";
            g.DrawString($"{Short(f.Name)}   {f.Pct:F0}%   {rpm}", FSmall, BWhite, 8, fy);
            fy += 14;
        }
        if (d.Fans.Length == 0) g.DrawString("no controllable fans", FSmall, BDim, 8, 3);

        var profs = d.Profiles.Take(3).ToArray();
        int n = profs.Length + 1;
        for (int i = 0; i < n; i++)
        {
            var rect = new Rectangle(i * W / n + 3, H - 17, W / n - 6, 15);
            bool isProfile = i < profs.Length;
            bool active = isProfile ? profs[i] == d.ActiveProfile : d.Boost;
            bool pressed = i == c.Pressed;
            Color fill = active
                ? (isProfile ? Color.FromArgb(255, 47, 147, 222) : Color.FromArgb(255, 230, 85, 42))
                : (pressed ? Color.FromArgb(255, 40, 110, 160) : Color.FromArgb(255, 22, 36, 52));
            using var fb = new SolidBrush(fill);
            using var pen = new Pen(Color.FromArgb(255, 90, 200, 245), active || pressed ? 1.6f : 1f);
            FillRound(g, fb, rect, 7); DrawRound(g, pen, rect, 7);
            string label = isProfile ? profs[i] : "BOOST";
            var ts = g.MeasureString(label, FBtn);
            g.DrawString(label, FBtn, BWhite, rect.X + (rect.Width - ts.Width) / 2f, rect.Y + (rect.Height - ts.Height) / 2f);
        }
    }

    private static string Short(string s) => s.Length <= 16 ? s : s[..15] + "…";

    // ---------------- NOW PLAYING ----------------
    private static void DrawNowPlaying(Graphics g, Ctx c)
    {
        for (int i = 0; i < 3; i++)
        {
            var r = new Rectangle(i * W / 3, 0, W / 3, H);
            if (i == c.Pressed) { using var hot = new SolidBrush(Color.FromArgb(70, 90, 200, 245)); g.FillRectangle(hot, r); }
            if (i > 0) { using var div = new Pen(Color.FromArgb(40, 120, 160, 200)); g.DrawLine(div, r.X, 6, r.X, H - 6); }
        }
        string title = string.IsNullOrWhiteSpace(c.NpTitle) ? "Now Playing" : c.NpTitle;
        g.DrawString(Ellipsize(g, title, FNp, W - 20), FNp, BWhite, 10, 4);
        if (!string.IsNullOrWhiteSpace(c.NpArtist))
            g.DrawString(Ellipsize(g, c.NpArtist, FSmall, W - 120), FSmall, BDim, 10, 26);
        string[] gl = { "⏮", c.NpPlaying ? "⏸" : "▶", "⏭" };
        for (int i = 0; i < 3; i++)
        {
            var sz = g.MeasureString(gl[i], FSmall);
            g.DrawString(gl[i], FSmall, BIcy, i * W / 3 + (W / 3 - sz.Width) / 2f, H - 18);
        }
    }

    // ---------------- shared drawing ----------------
    private void DrawPageDots(Graphics g, int page)
    {
        int d = 4, gap = 6; float totalW = N * d + (N - 1) * gap, x0 = (W - totalW) / 2f, y = H - 5;
        for (int i = 0; i < N; i++)
        {
            using var b = new SolidBrush(i == page ? Color.FromArgb(255, 127, 227, 255) : Color.FromArgb(255, 60, 74, 90));
            g.FillEllipse(b, x0 + i * (d + gap), y, d, d);
        }
    }

    private static void DrawToast(Graphics g, string toast)
    {
        var ts = g.MeasureString(toast, FTitle);
        using var tb = new SolidBrush(Color.FromArgb(235, 6, 10, 18));
        g.FillRectangle(tb, (W - ts.Width) / 2f - 10, (H - ts.Height) / 2f - 2, ts.Width + 20, ts.Height + 4);
        g.DrawString(toast, FTitle, BIcy, (W - ts.Width) / 2f, (H - ts.Height) / 2f);
    }

    private static string Ellipsize(Graphics g, string s, Font f, int maxW)
    {
        if (g.MeasureString(s, f).Width <= maxW) return s;
        while (s.Length > 1 && g.MeasureString(s + "…", f).Width > maxW) s = s[..^1];
        return s + "…";
    }

    private static void FillRound(Graphics g, Brush b, Rectangle r, int rad) { using var p = Round(r, rad); g.FillPath(b, p); }
    private static void DrawRound(Graphics g, Pen pen, Rectangle r, int rad) { using var p = Round(r, rad); g.DrawPath(pen, p); }
    private static GraphicsPath Round(Rectangle r, int rad)
    {
        var p = new GraphicsPath(); int d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }

    private static byte[] ToBgra(Bitmap bmp)
    {
        var data = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var px = new byte[W * H * 4];
        try { for (int y = 0; y < H; y++) Marshal.Copy(data.Scan0 + y * data.Stride, px, y * W * 4, W * 4); }
        finally { bmp.UnlockBits(data); }
        return px;
    }

    private static string Rate(double bps) =>
        bps >= 1048576 ? $"{bps / 1048576:0.0}M/s" : bps >= 1024 ? $"{bps / 1024:0}K/s" : $"{bps:0}B/s";

    // ---------------- backdrop image loader ----------------
    private static Bitmap? LoadUserBg()
    {
        foreach (var name in new[] { "nexus-bg.png", "nexus-bg.jpg", "nexus-bg.jpeg" })
        {
            var p = Path.Combine(AppContext.BaseDirectory, name);
            if (!File.Exists(p)) continue;
            try { using var src = new Bitmap(p); return CoverCrop(src); } catch { }
        }
        return null;
    }

    private static Bitmap CoverCrop(Image src)
    {
        var dst = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(dst);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        double scale = Math.Max((double)W / src.Width, (double)H / src.Height);
        int dw = (int)(src.Width * scale), dh = (int)(src.Height * scale);
        g.DrawImage(src, (W - dw) / 2, (H - dh) / 2, dw, dh);
        using (var dark = new SolidBrush(Color.FromArgb(120, 0, 0, 8))) g.FillRectangle(dark, 0, 0, W, H);
        return dst;
    }

    // ---------------- helpers: network + media ----------------
    private sealed class NetMeter
    {
        private long _rx, _tx; private DateTime _t; private bool _have;
        public (double down, double up) Sample()
        {
            long rx = 0, tx = 0;
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.OperationalStatus != OperationalStatus.Up) continue;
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

    private sealed class Ctx
    {
        public NexusData Data = new();
        public double NetDown, NetUp, Time;
        public string NpTitle = "", NpArtist = ""; public bool NpPlaying;
        public int Pressed = -1;
    }
}
