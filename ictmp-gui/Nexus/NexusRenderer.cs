using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;

namespace IcTmp.Gui.Nexus;

/// <summary>
/// Data-driven renderer for a <see cref="NexusPage"/> onto the 640x48 strip. Both the device loop
/// (<see cref="NexusDisplay"/>) and the Nexus Menu editor preview call this, so what you design is
/// exactly what the panel shows. Instance state holds eased animation values + backdrop caches, so each
/// consumer (device, editor) keeps its own smooth animation.
/// </summary>
internal sealed class NexusRenderer
{
    public const int W = NexusDevice.Width, H = NexusDevice.Height;

    // eased display values (smooth needles/bars) + network auto-scale
    private double _dCpu, _dGpu, _dRam, _dDn, _dUp, _netPeak = 65536;
    private Bitmap? _cyberBg;
    private readonly Dictionary<string, Bitmap?> _imgCache = new();

    // ---- fonts / brushes ----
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

    // =========================================================== public API

    public Bitmap RenderPageBitmap(NexusPage page, NexusFrame f)
    {
        var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        RenderPage(g, page, f);
        return bmp;
    }

    // The fonts/brushes below are static (shared across renderer instances). The device loop and the
    // editor preview render on different threads, so serialize all GDI+ drawing to avoid the GDI+
    // "Object is currently in use elsewhere" error.
    private static readonly object RenderLock = new();

    public void RenderPage(Graphics g, NexusPage page, NexusFrame f)
    {
        lock (RenderLock)
        {
            var d = f.Data;
            _dCpu += ((d.CpuLoad ?? 0) - _dCpu) * 0.18;
            _dGpu += ((d.GpuLoad ?? 0) - _dGpu) * 0.18;
            _dRam += ((d.RamLoad ?? 0) - _dRam) * 0.18;
            _dDn += (f.NetDown - _dDn) * 0.25;
            _dUp += (f.NetUp - _dUp) * 0.25;
            _netPeak = Math.Max(_netPeak * 0.97, Math.Max(f.NetDown, f.NetUp));
            if (_netPeak < 65536) _netPeak = 65536;

            DrawBackground(g, page, f.Time);
            foreach (var w in page.Widgets.ToArray()) DrawWidget(g, w, f);   // snapshot: the editor may mutate the list
        }
    }

    public static byte[] ToBgra(Bitmap bmp)
    {
        var data = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var px = new byte[W * H * 4];
        try { for (int y = 0; y < H; y++) System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, px, y * W * 4, W * 4); }
        finally { bmp.UnlockBits(data); }
        return px;
    }

    // =========================================================== background

    private void DrawBackground(Graphics g, NexusPage page, double t)
    {
        switch (page.Background)
        {
            case "cyber":
                g.DrawImageUnscaled(_cyberBg ??= BuildNightCity(), 0, 0);
                using (var topdark = new LinearGradientBrush(new Rectangle(0, 0, W, 22), Color.FromArgb(80, 0, 0, 6), Color.FromArgb(0, 0, 0, 0), 90f))
                    g.FillRectangle(topdark, 0, 0, W, 22);
                float sy = (float)((t * 20) % H);
                using (var sc = new Pen(Color.FromArgb(40, 0, 230, 255), 2f)) g.DrawLine(sc, 0, sy, W, sy);
                break;
            case "image":
                var img = LoadImage(page.Image);
                if (img != null) g.DrawImageUnscaled(img, 0, 0);
                else g.Clear(Color.FromArgb(255, 8, 12, 20));
                break;
            default:
                g.Clear(Color.FromArgb(255, 8, 12, 20));
                break;
        }
    }

    // =========================================================== widgets

    private void DrawWidget(Graphics g, NexusWidget w, NexusFrame f)
    {
        switch (w.Type)
        {
            case NxWidget.Stat: DrawStat(g, w, f); break;
            case NxWidget.Text: DrawText(g, w, f); break;
            case NxWidget.Image: DrawImageWidget(g, w); break;
            case NxWidget.Button: DrawButton(g, w, f.PressedX); break;
            case NxWidget.FanControls: DrawFanControls(g, w, f); break;
            case NxWidget.NowPlaying: DrawNowPlaying(g, w, f); break;
        }
    }

    private void DrawStat(Graphics g, NexusWidget w, NexusFrame f)
    {
        var r = Rect(w);
        bool isNet = w.Source is "net-down" or "net-up";
        if (isNet)
        {
            bool down = w.Source == "net-down";
            double raw = down ? f.NetDown : f.NetUp, eased = down ? _dDn : _dUp;
            Color col = ParseColor(w.Color, down ? NeonCyan : NeonPink);
            string glyph = down ? "↓" : "↑";
            switch (w.Style)
            {
                case "arc":
                    NeonArc(g, r.X + r.Width / 2f, r.Y + r.Height / 2f, Math.Min(r.Width, r.Height) / 2f - 1, eased / _netPeak, col, glyph, w.Label ?? "", f.Time, 3);
                    break;
                case "value":
                    using (var b = new SolidBrush(col)) g.DrawString($"{glyph} {Rate(raw)}", FSmall, b, r.X, r.Y);
                    break;
                case "digital":
                    var (num, unit) = RateParts(raw);
                    DrawDigital(g, r.X, r.Y, Math.Min((float)r.Height, 16f), null, num, unit, col);
                    break;
                default:
                    DrawBar(g, r, glyph, eased / _netPeak * 100.0, $"{glyph} {Rate(raw)}", col);
                    break;
            }
            return;
        }

        double? load = w.Source switch { "cpu" => f.Data.CpuLoad, "gpu" => f.Data.GpuLoad, "ram" => f.Data.RamLoad, _ => null };
        double? temp = w.Source switch { "cpu" => f.Data.CpuTemp, "gpu" => f.Data.GpuTemp, _ => null };
        double eased2 = w.Source switch { "cpu" => _dCpu, "gpu" => _dGpu, "ram" => _dRam, _ => 0 };
        string label = w.Label ?? (w.Source ?? "").ToUpperInvariant();
        string valTxt = load is double l ? (w.ShowTemp && temp is double ? $"{l:F0}% {FmtTemp(temp, f.Data.Fahrenheit)}" : $"{l:F0}%") : "--";

        switch (w.Style)
        {
            case "arc":
                Color col = ParseColor(w.Color, NeonCyan);
                float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, rad = Math.Min(r.Width, r.Height) / 2f - 1;
                NeonArc(g, cx, cy, rad, eased2 / 100.0, col, load is double ? $"{load:0}" : "--", label, f.Time, 0);
                if (w.ShowTemp && temp is double tv) DrawSevenSeg(g, FmtTemp(tv, f.Data.Fahrenheit), cx + rad + 3, cy - 8f, 16f, col);
                break;
            case "value":
                using (var vb = new SolidBrush(ParseColor(w.Color, Color.White))) g.DrawString(valTxt, FSmall, vb, r.X, r.Y);
                break;
            case "digital":
                DrawDigital(g, r.X, r.Y, Math.Min((float)r.Height, 16f), null, load is double ? $"{load:0}" : "--", "%", ParseColor(w.Color, Color.White));
                break;
            default:
                DrawBar(g, r, label, load, valTxt, w.Color == "auto" ? (load is double ll ? LevelColor(ll) : Color.Gray) : ParseColor(w.Color, Color.Gray));
                break;
        }
    }

    private static void DrawBar(Graphics g, RectangleF r, string label, double? load, string valueText, Color fill)
    {
        g.DrawString(label, FSmall, BDim, r.X, r.Y);
        float barX = r.X + 34, barRight = r.Right - 62;
        using var tb = new SolidBrush(Color.FromArgb(255, 24, 36, 50));
        FillRound(g, tb, new RectangleF(barX, r.Y + 4, Math.Max(2, barRight - barX), 8), 4);
        if (load is double l)
        {
            using var fb = new SolidBrush(fill);
            float fw = (barRight - barX) * (float)(Math.Clamp(l, 0, 100) / 100.0);
            if (fw > 2) FillRound(g, fb, new RectangleF(barX, r.Y + 4, fw, 8), 4);
        }
        var vs = g.MeasureString(valueText, FSmall);
        g.DrawString(valueText, FSmall, load.HasValue ? BWhite : BDim, r.Right - vs.Width, r.Y);
    }

    private static void DrawText(Graphics g, NexusWidget w, NexusFrame f)
    {
        string s = w.Style switch
        {
            "clock" => DateTime.Now.ToString(string.IsNullOrWhiteSpace(w.Text) ? "HH:mm" : w.Text),
            "date" => DateTime.Now.ToString(string.IsNullOrWhiteSpace(w.Text) ? "ddd dd MMM" : w.Text),
            _ => w.Text ?? "",
        };
        var font = w.H >= 26 ? FTitle : FSmall;
        using var b = new SolidBrush(ParseColor(w.Color, Color.White));
        g.DrawString(s, font, b, (float)w.X, (float)w.Y);
    }

    private void DrawImageWidget(Graphics g, NexusWidget w)
    {
        var img = LoadImage(w.Text);
        if (img == null) return;
        g.DrawImage(img, Rect(w));
    }

    private static void DrawButton(Graphics g, NexusWidget w, int pressedX)
    {
        var r = Rect(w);
        bool hot = pressedX >= 0 && pressedX >= w.X && pressedX < w.X + w.W;
        using var fill = new SolidBrush(hot ? Color.FromArgb(255, 40, 110, 160) : Color.FromArgb(255, 22, 36, 52));
        using var pen = new Pen(ParseColor(w.Color, Color.FromArgb(255, 90, 200, 245)), hot ? 2.2f : 1f);
        FillRound(g, fill, r, 8); DrawRound(g, pen, r, 8);
        string label = w.Label ?? "Button";
        var ts = g.MeasureString(label, FBtn);
        g.DrawString(label, FBtn, BWhite, r.X + (r.Width - ts.Width) / 2f, r.Y + (r.Height - ts.Height) / 2f);
    }

    private static void DrawFanControls(Graphics g, NexusWidget w, NexusFrame f)
    {
        var d = f.Data;
        float fy = (float)w.Y + 3;
        foreach (var fan in d.Fans.Take(2))
        {
            string rpm = fan.Rpm is double r && r > 0 ? $"{r:F0} rpm" : "";
            g.DrawString($"{Short(fan.Name)}   {fan.Pct:F0}%   {rpm}", FSmall, BWhite, (float)w.X + 8, fy);
            fy += 14;
        }
        if (d.Fans.Length == 0) g.DrawString("no controllable fans", FSmall, BDim, (float)w.X + 8, (float)w.Y + 3);

        int n = FanZoneCount(d);
        for (int i = 0; i < n; i++)
        {
            var rect = FanButtonRect(w, n, i);
            bool isProfile = i < Math.Min(3, d.Profiles.Length);
            bool active = isProfile ? d.Profiles[i] == d.ActiveProfile : d.Boost;
            bool pressed = f.PressedX >= rect.X && f.PressedX < rect.Right;
            Color fill = active
                ? (isProfile ? Color.FromArgb(255, 47, 147, 222) : Color.FromArgb(255, 230, 85, 42))
                : (pressed ? Color.FromArgb(255, 40, 110, 160) : Color.FromArgb(255, 22, 36, 52));
            using var fb = new SolidBrush(fill);
            using var pen = new Pen(Color.FromArgb(255, 90, 200, 245), active || pressed ? 1.6f : 1f);
            FillRound(g, fb, rect, 7); DrawRound(g, pen, rect, 7);
            string label = isProfile ? d.Profiles[i] : "BOOST";
            var ts = g.MeasureString(label, FBtn);
            g.DrawString(label, FBtn, BWhite, rect.X + (rect.Width - ts.Width) / 2f, rect.Y + (rect.Height - ts.Height) / 2f);
        }
    }

    private static void DrawNowPlaying(Graphics g, NexusWidget w, NexusFrame f)
    {
        for (int i = 0; i < 3; i++)
        {
            var r = NpZoneRect(w, i);
            if (f.PressedX >= r.X && f.PressedX < r.Right) { using var hot = new SolidBrush(Color.FromArgb(70, 90, 200, 245)); g.FillRectangle(hot, r); }
            if (i > 0) { using var div = new Pen(Color.FromArgb(40, 120, 160, 200)); g.DrawLine(div, r.X, (float)w.Y + 6, r.X, (float)(w.Y + w.H) - 6); }
        }
        string title = string.IsNullOrWhiteSpace(f.NpTitle) ? "Now Playing" : f.NpTitle;
        g.DrawString(Ellipsize(g, title, FNp, (int)w.W - 20), FNp, BWhite, (float)w.X + 10, (float)w.Y + 4);
        if (!string.IsNullOrWhiteSpace(f.NpArtist))
            g.DrawString(Ellipsize(g, f.NpArtist, FSmall, (int)w.W - 120), FSmall, BDim, (float)w.X + 10, (float)w.Y + 26);
        string[] gl = { "⏮", f.NpPlaying ? "⏸" : "▶", "⏭" };
        for (int i = 0; i < 3; i++)
        {
            var r = NpZoneRect(w, i);
            var sz = g.MeasureString(gl[i], FSmall);
            g.DrawString(gl[i], FSmall, BIcy, r.X + (r.Width - sz.Width) / 2f, (float)(w.Y + w.H) - 18);
        }
    }

    // =========================================================== interactive zones (shared with hit-testing)

    public static int FanZoneCount(NexusData d) => Math.Min(3, d.Profiles.Length) + 1;

    public static RectangleF FanButtonRect(NexusWidget w, int n, int i) =>
        new((float)(w.X + i * w.W / n + 3), (float)(w.Y + w.H - 17), (float)(w.W / n - 6), 15);

    public static RectangleF NpZoneRect(NexusWidget w, int i) =>
        new((float)(w.X + i * w.W / 3), (float)w.Y, (float)(w.W / 3), (float)w.H);

    // =========================================================== primitives

    private static void NeonArc(Graphics g, float cx, float cy, float r, double frac, Color neon, string center, string label, double time, int phase)
    {
        double pulse = 0.5 + 0.5 * Math.Sin(time * 2.2 + phase * 0.7);
        using (var track = new Pen(Color.FromArgb(55, neon), 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawArc(track, cx - r, cy - r, 2 * r, 2 * r, 135, 270);
        float sweep = (float)(270 * Math.Clamp(frac, 0, 1));
        if (frac > 0.003)
        {
            PenArc(g, cx, cy, r, 135, sweep, Color.FromArgb((int)(40 + 35 * pulse), neon), 9f);
            PenArc(g, cx, cy, r, 135, sweep, Color.FromArgb(150, neon), 5f);
            PenArc(g, cx, cy, r, 135, sweep, Color.FromArgb(255, Lighten(neon, 0.55)), 2.3f);
        }
        if (center.Length > 0)
        {
            var sz = g.MeasureString(center, FGauge);
            float x = cx - sz.Width / 2, y = cy - sz.Height / 2 - 1;
            using var glow = new SolidBrush(Color.FromArgb(120, neon));
            g.DrawString(center, FGauge, glow, x - 1, y); g.DrawString(center, FGauge, glow, x + 1, y);
            g.DrawString(center, FGauge, glow, x, y - 1); g.DrawString(center, FGauge, glow, x, y + 1);
            g.DrawString(center, FGauge, BWhite, x, y);
        }
        if (label.Length > 0)
        {
            var ls = g.MeasureString(label, FSmall);
            using var lb = new SolidBrush(Color.FromArgb(210, neon));
            g.DrawString(label, FSmall, lb, cx - ls.Width / 2, cy + r - 1);
        }
    }

    // ---- 7-segment digital digits (cyberpunk temperature readout) ----
    /// <summary>Draw digits/°/decimal as glowing 7-segment segments. Returns the x after the last glyph.</summary>
    private static float DrawSevenSeg(Graphics g, string text, float x, float y, float h, Color col)
    {
        float w = h * 0.52f, gap = h * 0.18f, t = Math.Max(1.7f, h * 0.15f);
        using var lit = new SolidBrush(col);
        using var glow = new SolidBrush(Color.FromArgb(90, col));
        using var off = new SolidBrush(Color.FromArgb(34, col));   // faint unlit segments, for the LCD look
        float cx = x;
        foreach (char ch in text)
        {
            if (ch == '°')
            {
                float d = h * 0.32f;
                using var pen = new Pen(col, Math.Max(1.5f, t * 0.8f));
                g.DrawEllipse(pen, cx, y + 1, d, d);
                cx += d + gap;
                continue;
            }
            if (ch == '.')
            {
                float ds = Math.Max(2f, t);
                g.FillEllipse(lit, cx, y + h - ds, ds, ds);
                cx += ds + gap * 0.5f;
                continue;
            }
            string on = SegMap(ch);
            if (on.Length == 0) { cx += w * 0.6f; continue; }
            foreach (char s in "abcdefg") DrawSeg(g, s, cx, y, w, h, t, on.IndexOf(s) >= 0 ? lit : off, on.IndexOf(s) >= 0 ? glow : null);
            cx += w + gap;
        }
        return cx;
    }

    /// <summary>A digital readout: optional small prefix glyph, 7-seg digits, optional small unit.</summary>
    private static void DrawDigital(Graphics g, float x, float y, float h, string? prefix, string digits, string? unit, Color col)
    {
        float cx = x;
        using var tb = new SolidBrush(col);
        if (!string.IsNullOrEmpty(prefix)) { g.DrawString(prefix, FSmall, tb, cx, y + (h - 12) / 2); cx += g.MeasureString(prefix, FSmall).Width; }
        cx = DrawSevenSeg(g, digits, cx, y, h, col);
        if (!string.IsNullOrEmpty(unit)) g.DrawString(unit, FSmall, tb, cx + 2, y + h - 11);
    }

    private static (string num, string unit) RateParts(double bps) =>
        bps >= 1048576 ? ($"{bps / 1048576:0.0}", "M/s") : bps >= 1024 ? ($"{bps / 1024:0}", "K/s") : ($"{bps:0}", "B/s");

    private static string SegMap(char d) => d switch
    {
        '0' => "abcdef", '1' => "bc", '2' => "abdeg", '3' => "abcdg", '4' => "bcfg",
        '5' => "acdfg", '6' => "acdefg", '7' => "abc", '8' => "abcdefg", '9' => "abcdfg", _ => "",
    };

    private static void DrawSeg(Graphics g, char seg, float x, float y, float w, float h, float t, Brush fill, Brush? glow)
    {
        float m = h / 2f;
        RectangleF r = seg switch
        {
            'a' => new(x, y, w, t),
            'g' => new(x, y + m - t / 2, w, t),
            'd' => new(x, y + h - t, w, t),
            'f' => new(x, y, t, m),
            'b' => new(x + w - t, y, t, m),
            'e' => new(x, y + m, t, m),
            'c' => new(x + w - t, y + m, t, m),
            _ => RectangleF.Empty,
        };
        if (r.IsEmpty) return;
        if (glow != null) FillRound(g, glow, RectangleF.Inflate(r, 1.1f, 1.1f), 2);
        FillRound(g, fill, r, 2);
    }

    private static void PenArc(Graphics g, float cx, float cy, float r, float start, float sweep, Color col, float w)
    { using var p = new Pen(col, w) { StartCap = LineCap.Round, EndCap = LineCap.Round }; g.DrawArc(p, cx - r, cy - r, 2 * r, 2 * r, start, sweep); }

    private static Color LevelColor(double pct) => pct >= 90 ? Color.FromArgb(255, 255, 107, 107)
        : pct >= 72 ? Color.FromArgb(255, 255, 193, 77)
        : pct >= 45 ? Color.FromArgb(255, 90, 184, 245)
        : Color.FromArgb(255, 102, 227, 238);

    private static Color Lighten(Color c, double a) =>
        Color.FromArgb(c.A, (int)(c.R + (255 - c.R) * a), (int)(c.G + (255 - c.G) * a), (int)(c.B + (255 - c.B) * a));

    private static void FillRound(Graphics g, Brush b, RectangleF r, int rad) { using var p = Round(r, rad); g.FillPath(b, p); }
    private static void DrawRound(Graphics g, Pen pen, RectangleF r, int rad) { using var p = Round(r, rad); g.DrawPath(pen, p); }
    private static GraphicsPath Round(RectangleF r, int rad)
    {
        var p = new GraphicsPath(); float d = rad * 2;
        if (r.Width < d || r.Height < d) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }

    private static RectangleF Rect(NexusWidget w) => new((float)w.X, (float)w.Y, (float)w.W, (float)w.H);

    private static Color ParseColor(string? s, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(s) || s == "auto") return fallback;
        try { return ColorTranslator.FromHtml(s); } catch { return fallback; }
    }

    private static string Rate(double bps) => bps >= 1048576 ? $"{bps / 1048576:0.0}M/s" : bps >= 1024 ? $"{bps / 1024:0}K/s" : $"{bps:0}B/s";
    private static string FmtTemp(double? c, bool f) => c is not double v ? "" : f ? $"{v * 9 / 5 + 32:F0}°" : $"{v:F0}°";
    private static string Short(string s) => s.Length <= 16 ? s : s[..15] + "…";

    private static string Ellipsize(Graphics g, string s, Font f, int maxW)
    {
        if (g.MeasureString(s, f).Width <= maxW) return s;
        while (s.Length > 1 && g.MeasureString(s + "…", f).Width > maxW) s = s[..^1];
        return s + "…";
    }

    // ---- backdrop image loader (local, gitignored) ----
    private Bitmap? LoadImage(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (_imgCache.TryGetValue(name, out var cached)) return cached;
        Bitmap? result = null;
        try
        {
            var p = Path.IsPathRooted(name) ? name : Path.Combine(AppContext.BaseDirectory, name);
            if (File.Exists(p)) { using var src = new Bitmap(p); result = CoverCrop(src); }
        }
        catch { result = null; }
        _imgCache[name] = result;
        return result;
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
}
