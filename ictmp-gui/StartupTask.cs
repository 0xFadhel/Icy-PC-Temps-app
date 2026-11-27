using System.Diagnostics;

namespace IcTmp.Gui;

/// <summary>Enables/disables the "ictmp" logon scheduled task (the widget runs elevated, so schtasks
/// works). Used by the Settings "Start at logon" toggle.</summary>
internal static class StartupTask
{
    private const string TaskName = "ictmp";

    public static bool IsEnabled()
    {
        string o = Run($"/query /tn {TaskName} /fo list");
        if (string.IsNullOrWhiteSpace(o) || o.Contains("ERROR", StringComparison.OrdinalIgnoreCase)) return false;
        return !o.Contains("Disabled", StringComparison.OrdinalIgnoreCase);
    }

    public static void Set(bool on, string exePath)
    {
        if (on)
        {
            string o = Run($"/change /tn {TaskName} /enable");
            if (o.Contains("ERROR", StringComparison.OrdinalIgnoreCase)) // task missing — (re)create it
                Run($"/create /tn {TaskName} /tr \"\\\"{exePath}\\\"\" /sc onlogon /rl highest /f");
        }
        else
        {
            Run($"/change /tn {TaskName} /disable");
        }
    }

    private static string Run(string args)
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", args)
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi)!;
            string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(5000);
            return o;
        }
        catch { return ""; }
    }
}
