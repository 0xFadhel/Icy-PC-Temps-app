using LibreHardwareMonitor.Hardware;

namespace FanCtl;

/// <summary>Applies a profile's rules. In "run" mode it loops: read temps, interpolate curves,
/// apply PWM % with hysteresis. On stop it releases controlled fans back to BIOS (safe fallback).</summary>
public sealed class CurveEngine
{
    private readonly HardwareManager _hw;
    private readonly Profile _profile;
    private readonly List<Binding> _bindings = new();

    private sealed class Binding
    {
        public required FanRule Rule;
        public required FanInfo Fan;
        public TempInfo? Source;
        public double LastTempUsed = double.NaN;
        public double LastApplied = double.NaN;
    }

    public CurveEngine(HardwareManager hw, Profile profile)
    {
        _hw = hw;
        _profile = profile;
    }

    /// <summary>Resolve every rule to real hardware. Returns warnings for unresolved items.</summary>
    public List<string> Bind()
    {
        var warnings = new List<string>();
        _bindings.Clear();
        foreach (var rule in _profile.Controls)
        {
            FanInfo fan;
            try
            {
                var token = !string.IsNullOrWhiteSpace(rule.Fan) ? rule.Fan! : rule.Match ?? "";
                if (string.IsNullOrWhiteSpace(token)) { warnings.Add($"Rule '{rule.Label}' has no fan/match."); continue; }
                fan = _hw.ResolveFan(token);
            }
            catch (Exception ex) { warnings.Add(ex.Message); continue; }

            TempInfo? src = null;
            if (rule.Mode.Equals("curve", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(rule.Source))
                    warnings.Add($"{fan.Name}: curve mode but no source sensor; will hold at MinPercent.");
                else
                {
                    src = _hw.ResolveTemp(rule.Source!);
                    if (src == null) warnings.Add($"{fan.Name}: temp source '{rule.Source}' not found; will hold at MinPercent.");
                }
                if (rule.Curve.Count == 0) warnings.Add($"{fan.Name}: curve mode but no points defined.");
            }
            _bindings.Add(new Binding { Rule = rule, Fan = fan, Source = src });
        }
        return warnings;
    }

    /// <summary>One control pass. Returns a per-fan status line list for display.</summary>
    public List<string> Tick()
    {
        _hw.Update();
        var lines = new List<string>();
        foreach (var b in _bindings)
        {
            double target;
            string note;
            switch (b.Rule.Mode.ToLowerInvariant())
            {
                case "auto":
                    HardwareManager.Release(b.Fan);
                    lines.Add($"{b.Fan.Name,-16} AUTO (BIOS)   {Rpm(b.Fan)}");
                    continue;
                case "fixed":
                    target = b.Rule.FixedPercent;
                    note = "fixed";
                    break;
                default: // curve
                    double? t = b.Source?.Value;
                    if (t is null)
                    {
                        target = b.Rule.MinPercent;
                        note = "no-temp";
                    }
                    else
                    {
                        double eff = ApplyHysteresis(b, t.Value);
                        target = Interpolate(b.Rule.Curve, eff);
                        note = $"{t.Value:F0}C";
                    }
                    break;
            }

            target = Math.Clamp(target, b.Rule.MinPercent, b.Rule.MaxPercent);
            if (double.IsNaN(b.LastApplied) || Math.Abs(target - b.LastApplied) >= 0.5)
            {
                HardwareManager.SetPercent(b.Fan, target);
                b.LastApplied = target;
            }
            lines.Add($"{b.Fan.Name,-16} {target,5:F0}%  {note,-7} {Rpm(b.Fan)}");
        }
        return lines;
    }

    private static string Rpm(FanInfo f) => f.RpmValue is double r ? $"{r,5:F0} rpm" : "   -- rpm";

    private static double ApplyHysteresis(Binding b, double currentTemp)
    {
        if (double.IsNaN(b.LastTempUsed)) { b.LastTempUsed = currentTemp; return currentTemp; }
        if (currentTemp >= b.LastTempUsed) { b.LastTempUsed = currentTemp; return currentTemp; } // rising: react now
        if (currentTemp <= b.LastTempUsed - b.Rule.HysteresisC) { b.LastTempUsed = currentTemp; return currentTemp; } // fell enough
        return b.LastTempUsed; // hold
    }

    /// <summary>Linear interpolation across sorted curve points; clamps outside the range.</summary>
    public static double Interpolate(List<CurvePoint> curve, double temp)
    {
        if (curve.Count == 0) return 0;
        var pts = curve.OrderBy(p => p.Temp).ToList();
        if (temp <= pts[0].Temp) return pts[0].Percent;
        if (temp >= pts[^1].Temp) return pts[^1].Percent;
        for (int i = 0; i < pts.Count - 1; i++)
        {
            var a = pts[i];
            var c = pts[i + 1];
            if (temp >= a.Temp && temp <= c.Temp)
            {
                double span = c.Temp - a.Temp;
                if (span <= 0) return c.Percent;
                double frac = (temp - a.Temp) / span;
                return a.Percent + frac * (c.Percent - a.Percent);
            }
        }
        return pts[^1].Percent;
    }

    /// <summary>The fans this engine is managing (resolved from the profile). For GUI display/boost.</summary>
    public IReadOnlyList<FanInfo> ManagedFans => _bindings.Select(b => b.Fan).ToList();

    /// <summary>The resolved (fan, rule) pairs — lets the GUI open a curve editor for a fan's rule.
    /// Editing the returned rule mutates the live profile; re-bind to apply.</summary>
    public IReadOnlyList<(FanInfo Fan, FanRule Rule)> Bindings =>
        _bindings.Select(b => (b.Fan, b.Rule)).ToList();

    /// <summary>Force every managed fan to a fixed percent (used by the widget's BOOST).</summary>
    public void SetAll(double percent)
    {
        foreach (var b in _bindings)
        {
            try { HardwareManager.SetPercent(b.Fan, percent); } catch { /* best effort */ }
        }
    }

    /// <summary>Release every fan this engine bound, back to BIOS automatic control.</summary>
    public void ReleaseAll()
    {
        foreach (var b in _bindings)
        {
            try { HardwareManager.Release(b.Fan); } catch { /* best effort */ }
        }
    }
}
