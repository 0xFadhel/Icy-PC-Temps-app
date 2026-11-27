using System.IO;

namespace IcTmp;

/// <summary>What a calibration sweep found for one fan.</summary>
public sealed class CalibrationResult
{
    public required FanInfo Fan { get; init; }
    public bool IsPump { get; init; }
    public bool HasTach { get; init; }
    public bool Spun { get; set; }
    public double MaxRpm { get; set; }
    public double MinSpinPercent { get; set; } = 20;
    public bool Include { get; set; } = true;

    public string Id => Fan.Id;
    public string Name => Fan.Name;

    public string StatusText =>
        IsPump ? "pump — skipped (runs fixed)"
        : !HasTach ? "no tach — can't measure"
        : !Spun ? "no spin detected"
        : $"min spin ≈ {MinSpinPercent:F0}%   ·   {MaxRpm:F0} rpm max";
}

/// <summary>Finds each fan's lowest reliable spin speed by driving PWM down and watching RPM, so
/// profiles can clamp to a safe floor — as quiet as possible without ever stalling a fan. Builds on
/// the same hardware access as the spin-test used by Auto-Detect.</summary>
public static class Calibration
{
    private static readonly string[] PumpHints = { "pump", "aio", "w_pump", "waterpump", "d5", "ddc" };

    /// <summary>Calibrate every controllable fan. <paramref name="progress"/> fires as (index, total,
    /// name) before each fan. Pumps and tach-less headers are reported but not swept.</summary>
    /// <summary>Minimum PWM% to keep for a fan given the lowest % it still spun at: a small safety
    /// margin above the stall point, clamped to a sane range. Pure — unit-tested.</summary>
    public static double MinSpinFloor(double lastSpinPercent) => Math.Clamp(Math.Round(lastSpinPercent + 4), 5, 60);

    public static List<CalibrationResult> Run(HardwareManager hw, Action<int, int, string>? progress = null)
    {
        HardwareManager.EnsurePawnIo();
        hw.Update();
        var fans = hw.Fans();
        var results = new List<CalibrationResult>();
        int i = 0;
        foreach (var f in fans)
        {
            i++;
            progress?.Invoke(i, fans.Count, f.Name);
            bool isPump = PumpHints.Any(h => f.Name.Contains(h, StringComparison.OrdinalIgnoreCase));
            bool hasTach = f.Rpm != null;
            var r = new CalibrationResult
            {
                Fan = f, IsPump = isPump, HasTach = hasTach,
                Include = !isPump && hasTach,
            };
            if (!isPump && hasTach) Sweep(f, hw, r);
            results.Add(r);
        }
        return results;
    }

    private static void Sweep(FanInfo fan, HardwareManager hw, CalibrationResult r)
    {
        try
        {
            // spin up fully and confirm the fan actually moves
            HardwareManager.SetPercent(fan, 100);
            r.MaxRpm = Settle(fan, hw, 1.8);
            if (r.MaxRpm < 80) { r.Spun = false; return; }
            r.Spun = true;

            // step down; the lowest step that still spins is the stall floor
            double lastSpin = 100;
            for (int pct = 60; pct >= 8; pct -= 4)
            {
                HardwareManager.SetPercent(fan, pct);
                if (Settle(fan, hw, 1.3) > 70) lastSpin = pct;
                else break; // stalled — stop here
            }
            // keep a small margin above the stall point so it always starts reliably
            r.MinSpinPercent = MinSpinFloor(lastSpin);
        }
        catch { /* best effort */ }
        finally { try { HardwareManager.Release(fan); } catch { /* ignore */ } }
    }

    // hold for a moment so RPM settles, then return the latest reading
    private static double Settle(FanInfo fan, HardwareManager hw, double seconds)
    {
        int steps = Math.Max(3, (int)(seconds / 0.3));
        double rpm = 0;
        for (int i = 0; i < steps; i++)
        {
            Thread.Sleep(300);
            hw.Update();
            rpm = fan.RpmValue ?? 0;
        }
        return rpm;
    }

    /// <summary>Write each calibrated min-spin into every saved profile's matching fan rule, after
    /// backing the profiles up. Fans are matched by resolving each rule's token against the hardware.
    /// Returns the backup folder, or null if nothing was applied.</summary>
    public static string? ApplyMinPercents(List<CalibrationResult> results, HardwareManager hw)
    {
        var map = results.Where(r => r.Include && r.Spun)
                         .ToDictionary(r => r.Id, r => r.MinSpinPercent);
        if (map.Count == 0) return null;

        string? backup = BackupProfiles();
        foreach (var name in ProfileStore.ListNames())
        {
            Profile p;
            try { p = ProfileStore.Load(name); } catch { continue; }
            bool changed = false;
            foreach (var rule in p.Controls)
            {
                var token = !string.IsNullOrWhiteSpace(rule.Fan) ? rule.Fan : rule.Match;
                if (string.IsNullOrWhiteSpace(token)) continue;
                string? fid = null;
                try { fid = hw.ResolveFan(token!).Id; } catch { /* unresolved */ }
                if (fid != null && map.TryGetValue(fid, out double min))
                {
                    rule.MinPercent = min;
                    changed = true;
                }
            }
            if (changed) ProfileStore.Save(p);
        }
        return backup;
    }

    private static string? BackupProfiles()
    {
        if (!Directory.Exists(ProfileStore.ProfilesDir)) return null;
        var files = Directory.EnumerateFiles(ProfileStore.ProfilesDir, "*.json").ToList();
        if (files.Count == 0) return null;
        string backup = Path.Combine(ProfileStore.ProfilesDir, "backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(backup);
        foreach (var fp in files) File.Copy(fp, Path.Combine(backup, Path.GetFileName(fp)), true);
        return backup;
    }
}
