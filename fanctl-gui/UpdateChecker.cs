using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using FanCtl;

namespace FanCtl.Gui;

/// <summary>What the latest GitHub release looks like compared to this build.</summary>
public sealed record UpdateInfo(string LatestVersion, string Notes, string PageUrl, string? ExeAssetUrl, bool IsNewer);

/// <summary>Checks the project's GitHub Releases for a newer build and, if the user wants it,
/// downloads the new exe and hands off to a tiny updater that swaps it in and relaunches.</summary>
public static class UpdateChecker
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        // Generic UA (GitHub requires one); no personal info.
        c.DefaultRequestHeaders.UserAgent.ParseAdd("IcyPCTemps-Updater");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    public static async Task<UpdateInfo> CheckAsync()
    {
        using var resp = await Http.GetAsync(AppInfo.LatestReleaseApi);
        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync();
        using var doc = await JsonDocument.ParseAsync(stream);
        var root = doc.RootElement;

        string tag = Str(root, "tag_name");
        string notes = Str(root, "body");
        string page = root.TryGetProperty("html_url", out var h) ? (h.GetString() ?? AppInfo.ReleasesPage) : AppInfo.ReleasesPage;

        string? exeUrl = FindExeAsset(root);
        string latest = tag.TrimStart('v', 'V');
        return new UpdateInfo(latest.Length > 0 ? latest : tag, notes, page, exeUrl, IsNewer(tag, AppInfo.Version));
    }

    private static string? FindExeAsset(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        string? firstExe = null;
        foreach (var a in assets.EnumerateArray())
        {
            string name = Str(a, "name");
            if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
            string url = Str(a, "browser_download_url");
            firstExe ??= url;
            if (name.Contains("gui", StringComparison.OrdinalIgnoreCase)) return url; // prefer the widget exe
        }
        return firstExe;
    }

    private static bool IsNewer(string tag, string current)
    {
        string t = tag.TrimStart('v', 'V').Trim();
        return Version.TryParse(t, out var tv) && Version.TryParse(current, out var cv) && tv > cv;
    }

    private static string Str(JsonElement e, string prop) =>
        e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";

    /// <summary>Download the new exe next to the current one, then launch a small updater that waits
    /// for this app to close, swaps the exe in, and relaunches it. Returns an error on failure, or
    /// null on success (in which case the app is shutting down to be replaced).</summary>
    public static async Task<string?> DownloadAndInstallAsync(string exeAssetUrl)
    {
        try
        {
            string dir = ProfileStore.BaseDir;
            string target = Path.Combine(dir, "fanctl-gui.exe");
            string newExe = Path.Combine(dir, "fanctl-gui.update.exe");

            // Stream the download: ResponseHeadersRead means the 20s client timeout only covers the
            // headers, not the (large) body — and we don't buffer the whole exe in memory.
            using (var resp = await Http.GetAsync(exeAssetUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                await using var fs = File.Create(newExe);
                await resp.Content.CopyToAsync(fs);
            }
            if (new FileInfo(newExe).Length < 1_000_000)
                return "The downloaded update looks incomplete — try again.";

            // Updater: wait for this app to exit, swap the exe in (retrying if briefly locked), and
            // relaunch. The :run fallback guarantees the app comes back even if the swap can't finish.
            string cmd = Path.Combine(dir, "apply-update.cmd");
            File.WriteAllText(cmd,
                "@echo off\r\n" +
                ":wait\r\n" +
                "tasklist /fi \"imagename eq fanctl-gui.exe\" | find /i \"fanctl-gui.exe\" >nul && (ping -n 2 127.0.0.1 >nul & goto wait)\r\n" +
                "set /a n=0\r\n" +
                ":swap\r\n" +
                $"move /y \"{newExe}\" \"{target}\" >nul 2>&1 && goto run\r\n" +
                "set /a n+=1\r\n" +
                "if %n% geq 15 goto run\r\n" +
                "ping -n 2 127.0.0.1 >nul\r\n" +
                "goto swap\r\n" +
                ":run\r\n" +
                $"start \"\" \"{target}\"\r\n" +
                "del \"%~f0\"\r\n");

            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{cmd}\"")
            { UseShellExecute = false, CreateNoWindow = true });

            System.Windows.Application.Current.Shutdown();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }
}
