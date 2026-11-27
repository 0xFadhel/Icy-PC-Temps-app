using System;
using System.IO;

namespace IcTmp.Gui;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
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
