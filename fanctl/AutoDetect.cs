using System.Diagnostics;
using System.IO;
using LibreHardwareMonitor.Hardware;

namespace FanCtl;

/// <summary>How a detected header was classified during a scan.</summary>
public enum FanStatus
{
    Active,        // reporting RPM right now — definitely connected
    SpunUp,        // was idle but spun up when we nudged it — connected
    NoTach,        // no tach wire; can't measure, assumed present (e.g. fans on a splitter/hub)
    Pump,          // looks like a pump — always driven at 100%, never probed
    NotConnected,  // has a tach but stayed at 0 RPM even when nudged — empty header / phantom
}

/// <summary>A controllable fan header found during a scan, with its verified connection status.</summary>
public sealed class DetectedFan
{
    public required FanInfo Fan { get; init; }
    public FanStatus Status { get; set; }
    public double Rpm { get; set; }
    public bool IsGpu { get; init; }
    public bool Include { get; set; }

    public string Id => Fan.Id;
    public string Name => Fan.Name;
    public bool IsPump => Status == FanStatus.Pump;

    public string StatusText => Status switch
    {
        FanStatus.Active => $"{Rpm:F0} rpm",
        FanStatus.SpunUp => "spun up — connected",
        FanStatus.NoTach => "no tach (assumed present)",
        FanStatus.Pump => "pump · 100%",
        _ => "no RPM — looks unplugged",
    };
}

/// <summary>A third-party fan-control service that can fight fanctl for the hardware.</summary>
public sealed class VendorService
{
    public required string ServiceName { get; init; }
    public required string Display { get; init; }
    public bool TouchesRgb { get; init; }
    public bool Installed { get; set; }
    public bool Running { get; set; }
}

/// <summary>Everything a scan found: chips, verified fans, chosen temp sources, vendor conflicts.</summary>
public sealed class DetectResult
{
    public string Chips { get; init; } = "";
    public List<DetectedFan> Fans { get; init; } = new();
    public string? CpuTempSource { get; init; }
    public string? GpuTempSource { get; init; }
    public List<VendorService> Vendors { get; init; } = new();

    public int FanCount => Fans.Count;
    public int ConnectedCount => Fans.Count(f => f.Status is FanStatus.Active or FanStatus.SpunUp or FanStatus.Pump);
    public IEnumerable<VendorService> ConflictsFound => Vendors.Where(v => v.Installed);
}

/// <summary>Makes the tool portable: scans whatever board is present, verifies which headers are
/// actually wired up (RPM, with a brief spin-test for idle ones), builds profiles from the live
/// fans, and knows the common vendor fan services that need to be stepped aside.</summary>
public static class AutoDetect
{
    private static readonly VendorService[] KnownVendors =
    {
        new() { ServiceName = "AsusFanControlService",       Display = "ASUS Fan Control" },
        new() { ServiceName = "ArmouryCrateControlInterface", Display = "ASUS Armoury Crate", TouchesRgb = true },
        new() { ServiceName = "asusoptimization",            Display = "ASUS Optimization" },
        new() { ServiceName = "MSI_Center_Service",          Display = "MSI Center" },
        new() { ServiceName = "Mystic_Light_Service",        Display = "MSI Mystic Light", TouchesRgb = true },
        new() { ServiceName = "GCC Service",                 Display = "Gigabyte Control Center" },
        new() { ServiceName = "ASRPolychromeRGBService",     Display = "ASRock Polychrome", TouchesRgb = true },
        new() { ServiceName = "CorsairService",              Display = "Corsair iCUE" },
    };

    private static readonly string[] PumpHints = { "pump", "aio", "w_pump", "waterpump", "d5", "ddc" };

    private static readonly string[] CpuTempPrefs =
        { "cpu package", "core (tctl", "tctl", "tdie", "cpu core", "core average", "package", "cpu" };
    private static readonly string[] GpuTempPrefs = { "gpu core", "gpu hot", "gpu", "core" };

    public static DetectResult Scan(HardwareManager hw)
    {
        HardwareManager.EnsurePawnIo();
        hw.Update();

        var fans = hw.Fans();
        string chips = string.Join(", ", fans.Select(f => f.ChipName).Distinct());

        var detected = new List<DetectedFan>();
        foreach (var f in fans)
        {
            bool isGpu = HardwareManager.IsGpu(f.Hardware);
            bool isPump = PumpHints.Any(h => f.Name.Contains(h, StringComparison.OrdinalIgnoreCase));
            double rpm = f.RpmValue ?? 0;
            bool hasTach = f.Rpm != null;

            FanStatus status;
            if (isPump) status = FanStatus.Pump;
            else if (rpm > 0) status = FanStatus.Active;
            else if (!hasTach) status = FanStatus.NoTach;
            else status = SpinTest(f, hw) ? FanStatus.SpunUp : FanStatus.NotConnected;

            detected.Add(new DetectedFan
            {
                Fan = f,
                Status = status,
                Rpm = Math.Max(rpm, status == FanStatus.SpunUp ? f.RpmValue ?? 0 : rpm),
                IsGpu = isGpu,
                Include = status != FanStatus.NotConnected,
            });
        }

        var vendors = KnownVendors.Select(v => new VendorService
        { ServiceName = v.ServiceName, Display = v.Display, TouchesRgb = v.TouchesRgb }).ToList();
        foreach (var v in vendors)
        {
            string q = RunSc($"query \"{v.ServiceName}\"");
            if (q.Contains("1060") || q.Contains("does not exist")) { v.Installed = false; continue; }
            v.Installed = true;
            v.Running = q.Contains("RUNNING");
        }

        return new DetectResult
        {
            Chips = chips,
            Fans = detected,
            CpuTempSource = PickTemp(hw, CpuTempPrefs, HardwareType.Cpu),
            GpuTempSource = PickTemp(hw, GpuTempPrefs, HardwareType.GpuNvidia, HardwareType.GpuAmd, HardwareType.GpuIntel),
            Vendors = vendors,
        };
    }

    /// <summary>Nudge an idle header to ~75% for up to ~1.3s and see whether it starts spinning.
    /// Restores it afterwards. Returns true if a real fan responded.</summary>
    private static bool SpinTest(FanInfo fan, HardwareManager hw)
    {
        try
        {
            HardwareManager.SetPercent(fan, 75);
            for (int i = 0; i < 8; i++)
            {
                Thread.Sleep(160);
                hw.Update();
                if ((fan.RpmValue ?? 0) > 80) { HardwareManager.Release(fan); return true; }
            }
            HardwareManager.Release(fan);
            return false;
        }
        catch { try { HardwareManager.Release(fan); } catch { /* ignore */ } return false; }
    }

    private static string? PickTemp(HardwareManager hw, string[] prefs, params HardwareType[] types)
    {
        var temps = hw.Temperatures();
        if (temps.Count == 0) return null;
        bool OnType(TempInfo t) => types.Contains(t.Hardware.HardwareType);

        foreach (var pref in prefs)
        {
            var onType = temps.FirstOrDefault(t => OnType(t) && t.Name.Contains(pref, StringComparison.OrdinalIgnoreCase));
            if (onType != null) return onType.Name;
        }
        return temps.FirstOrDefault(OnType)?.Name;
    }

    // --- Profile generation -------------------------------------------------

    private sealed record Preset(string Name, string Desc, double Min, double Max, double Hyst, (double t, double p)[] Curve);

    private static readonly Preset[] Presets =
    {
        new("Silent", "Quietest usable curve. Fans stay low; pumps full.", 20, 85, 4.0,
            new[] { (40.0, 22.0), (62, 28), (74, 42), (84, 65), (92, 85) }),
        new("Balanced", "Everyday balance of noise and cooling. Pumps full.", 25, 100, 4.0,
            new[] { (45.0, 30.0), (60, 35), (72, 50), (80, 70), (88, 100) }),
        new("Max", "Aggressive cooling. Fans ramp early and hard; pumps full.", 50, 100, 3.0,
            new[] { (30.0, 55.0), (50, 72), (65, 90), (75, 100) }),
    };

    private static readonly Dictionary<string, double> NoTempFixed = new() { ["Silent"] = 40, ["Balanced"] = 55, ["Max"] = 80 };

    /// <summary>Build Silent/Balanced/Max profiles from the fans flagged Include. GPU fans curve on
    /// GPU temperature; everything else on CPU temperature.</summary>
    public static List<Profile> BuildProfiles(DetectResult r)
    {
        var profiles = new List<Profile>();
        foreach (var preset in Presets)
        {
            var p = new Profile { Name = preset.Name, Description = preset.Desc, UpdateIntervalMs = 2000 };
            foreach (var f in r.Fans.Where(f => f.Include))
            {
                if (f.IsPump)
                {
                    p.Controls.Add(new FanRule { Fan = f.Id, Label = f.Name, Mode = "fixed", FixedPercent = 100 });
                    continue;
                }
                string? src = f.IsGpu ? (r.GpuTempSource ?? r.CpuTempSource) : (r.CpuTempSource ?? r.GpuTempSource);
                if (src != null)
                {
                    p.Controls.Add(new FanRule
                    {
                        Fan = f.Id,
                        Label = f.Name,
                        Mode = "curve",
                        Source = src,
                        MinPercent = preset.Min,
                        MaxPercent = preset.Max,
                        HysteresisC = preset.Hyst,
                        Curve = preset.Curve.Select(c => new CurvePoint { Temp = c.t, Percent = c.p }).ToList(),
                    });
                }
                else
                {
                    p.Controls.Add(new FanRule { Fan = f.Id, Label = f.Name, Mode = "fixed", FixedPercent = NoTempFixed[preset.Name] });
                }
            }
            profiles.Add(p);
        }
        return profiles;
    }

    /// <summary>Back up any existing profiles, then write freshly generated ones. Returns the backup
    /// folder path if one was made, else null.</summary>
    public static string? WriteProfiles(List<Profile> profiles)
    {
        string? backup = null;
        var existing = Directory.Exists(ProfileStore.ProfilesDir)
            ? Directory.EnumerateFiles(ProfileStore.ProfilesDir, "*.json").ToList()
            : new List<string>();
        if (existing.Count > 0)
        {
            backup = Path.Combine(ProfileStore.ProfilesDir, "backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(backup);
            foreach (var file in existing)
                File.Copy(file, Path.Combine(backup, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var p in profiles) ProfileStore.Save(p);
        return backup;
    }

    /// <summary>Stop and disable a service so it stops reasserting fan control. Needs admin.</summary>
    public static string DisableService(string serviceName)
    {
        RunSc($"stop \"{serviceName}\"");
        return RunSc($"config \"{serviceName}\" start= disabled");
    }

    private static string RunSc(string args)
    {
        try
        {
            var psi = new ProcessStartInfo("sc.exe", args)
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi)!;
            string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(5000);
            return o;
        }
        catch { return ""; }
    }
}
