using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace IcTmp.Gui;

public partial class App : System.Windows.Application
{
    /// <summary>True when launched with <c>--desktop</c>: start chrome-free in gauges-only
    /// "desktop mode" (the window Wallpaper Engine's Application type hosts, or a desktop pin).
    /// Also toggleable at runtime from the tray.</summary>
    internal static bool DesktopMode { get; private set; }

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        // Hidden utility: render the default Nexus pages to PNGs (for docs/README), then exit.
        for (int i = 0; i < e.Args.Length; i++)
            if (e.Args[i].Equals("--render-pages", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                try { RenderNexusPages(e.Args[i + 1]); } catch (Exception ex) { Log("render", ex); }
                Shutdown();
                return;
            }

        // Hidden utility: open just the Nexus Menu editor with demo data (for docs/screenshots),
        // optionally capturing it to a PNG (--nexus-menu-shot <path>) and exiting.
        string? shot = null;
        for (int i = 0; i < e.Args.Length; i++)
            if (e.Args[i].Equals("--nexus-menu-shot", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
                shot = e.Args[i + 1];
        if (shot != null || e.Args.Any(a => a.Equals("--nexus-menu", StringComparison.OrdinalIgnoreCase)))
        {
            var demo = DemoData();
            var win = new Nexus.NexusMenuWindow(null, () => demo) { WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen };
            MainWindow = win;
            if (shot != null)
                win.ContentRendered += (_, _) =>
                {
                    var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                    t.Tick += (_, _) => { t.Stop(); try { CaptureWindow(win, shot); } catch (Exception ex) { Log("shot", ex); } Shutdown(); };
                    t.Start();
                };
            win.Show();
            return;   // skip base.OnStartup so the widget window is never created
        }

        foreach (var a in e.Args)
            if (a.Equals("--desktop", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("/desktop", StringComparison.OrdinalIgnoreCase))
                DesktopMode = true;

        // Never let an unexpected error kill the widget silently — log it and keep running.
        DispatcherUnhandledException += (_, ex) =>
        {
            Log("UI", ex.Exception);
            System.Windows.MessageBox.Show(ex.Exception.Message, "Icy PC Temps");
            ex.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => Log("Domain", ex.ExceptionObject as Exception);
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, ex) =>
        {
            Log("Task", ex.Exception);
            ex.SetObserved();
        };
        base.OnStartup(e);
    }

    /// <summary>Render each default Nexus page to a scaled PNG in <paramref name="dir"/> (docs helper).
    /// Forces the coded skyline backdrop so no personal/game image leaks into committed screenshots.</summary>
    private static void RenderNexusPages(string dir)
    {
        Directory.CreateDirectory(dir);
        var layout = Nexus.NexusLayout.Default();
        var data = DemoData();
        const int scale = 5;
        foreach (var page in layout.Pages)
        {
            if (page.Background == "image") page.Background = "cyber";   // never embed a personal/game backdrop
            var r = new Nexus.NexusRenderer();                           // fresh easing per page
            System.Drawing.Bitmap? last = null;
            for (int i = 0; i < 32; i++)
            {
                last?.Dispose();
                last = r.RenderPageBitmap(page, new Nexus.NexusFrame
                {
                    Data = data, NetDown = 2_400_000, NetUp = 180_000,
                    NpTitle = "Midnight City", NpArtist = "M83", NpPlaying = true, Time = 1.1 + i * 0.03, PressedX = -1,
                });
            }
            using var big = new System.Drawing.Bitmap(Nexus.NexusRenderer.W * scale, Nexus.NexusRenderer.H * scale);
            using (var g = System.Drawing.Graphics.FromImage(big))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                g.DrawImage(last!, 0, 0, big.Width, big.Height);
            }
            last!.Dispose();
            var name = page.Name.ToLowerInvariant().Replace(' ', '-');
            big.Save(Path.Combine(dir, $"nexus-{name}.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

    private static void CaptureWindow(System.Windows.Window w, string path)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero) return;
        GetWindowRect(hwnd, out var r);
        int width = r.Right - r.Left, height = r.Bottom - r.Top;
        if (width <= 0 || height <= 0) return;
        using var bmp = new System.Drawing.Bitmap(width, height);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            IntPtr hdc = g.GetHdc();
            PrintWindow(hwnd, hdc, 2);   // PW_RENDERFULLCONTENT — needed for WPF/DirectX content
            g.ReleaseHdc(hdc);
        }
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static Nexus.NexusData DemoData() => new()
    {
        CpuLoad = 42, GpuLoad = 61, RamLoad = 54, CpuTemp = 58, GpuTemp = 64,
        Fans = new[] { new Nexus.FanRow("Chassis Fan 2", 38, 1180), new Nexus.FanRow("AIO Pump", 100, 2900) },
        Profiles = new[] { "Silent", "Balanced", "Max" }, ActiveProfile = "Balanced", Boost = false, Fahrenheit = false,
    };

    /// <summary>Append an exception to crash.log next to the exe (best effort, never throws).</summary>
    internal static void Log(string source, Exception? ex)
    {
        if (ex == null) return;
        try
        {
            var path = Path.Combine(IcTmp.ProfileStore.BaseDir, "crash.log");
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}: {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { /* ignore */ }
    }
}
