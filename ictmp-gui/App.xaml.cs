using System;
using System.IO;

namespace IcTmp.Gui;

public partial class App : System.Windows.Application
{
    /// <summary>True when launched with <c>--desktop</c>: start chrome-free in gauges-only
    /// "desktop mode" (the window Wallpaper Engine's Application type hosts, or a desktop pin).
    /// Also toggleable at runtime from the tray.</summary>
    internal static bool DesktopMode { get; private set; }

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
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
