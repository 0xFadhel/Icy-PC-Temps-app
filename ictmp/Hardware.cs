using System.Diagnostics;
using LibreHardwareMonitor.Hardware;

namespace IcTmp;

public enum PawnIoState { Running, Started, NotInstalled, FailedToStart }

/// <summary>A controllable fan header: its Control sensor (PWM %), optional paired RPM sensor.</summary>
public sealed class FanInfo
{
    public required IHardware Hardware { get; init; }
    public required ISensor Control { get; init; }
    public ISensor? Rpm { get; init; }

    public string Id => Control.Identifier.ToString();
    public string ChipName => Hardware.Name;
    public string Name => Control.Name;

    public double? Percent => Control.Value;
    public double? RpmValue => Rpm?.Value;
    public ControlMode ControlModeNow => Control.Control?.ControlMode ?? ControlMode.Undefined;
}

public sealed class TempInfo
{
    public required IHardware Hardware { get; init; }
    public required ISensor Sensor { get; init; }
    public string Id => Sensor.Identifier.ToString();
    public string Name => Sensor.Name;
    public double? Value => Sensor.Value;
}

/// <summary>Wraps LibreHardwareMonitor: opens the hardware, enumerates fans/temps, applies control.</summary>
public sealed class HardwareManager : IDisposable
{
    private readonly Computer _computer;
    private bool _opened;

    public HardwareManager()
    {
        _computer = new Computer
        {
            IsMotherboardEnabled = true,
            IsControllerEnabled = true,
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsStorageEnabled = true,
            IsMemoryEnabled = true,   // RAM load % for the widget readout
            IsNetworkEnabled = false,
            IsPsuEnabled = false,
            IsBatteryEnabled = false,
        };
    }

    public void Open()
    {
        if (_opened) return;
        EnsurePawnIo();          // motherboard (Super-IO) + CPU MSR access needs the PawnIO driver running
        _computer.Open();
        _opened = true;
        _sensors = null;         // (re)discovered — drop any cached sensor list
        Update(); // prime values

        // LHM occasionally misses the Super-I/O chip if PawnIO wasn't fully ready at Open time,
        // leaving only GPU fans. If no motherboard/EC headers showed up, re-open once with the
        // driver confirmed running so we don't run on a half-detected machine.
        if (!Fans().Any(f => !IsGpu(f.Hardware)))
        {
            try { _computer.Close(); } catch { /* ignore */ }
            EnsurePawnIo();
            Thread.Sleep(500);
            _computer.Open();
            _sensors = null;     // re-discovered after reopen — rebuild on next access
            Update();
        }
    }

    /// <summary>LHM 0.9.6 reaches the Super-IO chip and CPU MSRs through the PawnIO kernel driver,
    /// but does not start it. On this machine the driver is installed yet left stopped, so nothing
    /// motherboard-side appears until we start the service. Best-effort; requires admin.</summary>
    public static PawnIoState EnsurePawnIo()
    {
        try
        {
            string q = RunSc("query PawnIO");
            if (q.Contains("FAILED 1060") || q.Contains("does not exist"))
                return PawnIoState.NotInstalled;
            if (q.Contains("RUNNING"))
                return PawnIoState.Running;

            RunSc("start PawnIO");
            // poll up to ~3s for RUNNING
            for (int i = 0; i < 12; i++)
            {
                if (RunSc("query PawnIO").Contains("RUNNING")) return PawnIoState.Started;
                Thread.Sleep(250);
            }
            return PawnIoState.FailedToStart;
        }
        catch { return PawnIoState.FailedToStart; }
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

    /// <summary>Top-level hardware nodes (for diagnostics).</summary>
    public IEnumerable<IHardware> Roots => _computer.Hardware;

    /// <summary>LHM's full diagnostic report (includes Ring0 driver + LPC/Super-IO detection).</summary>
    public string Report() => _computer.GetReport();

    /// <summary>Refresh every hardware node (and sub-node) so sensor .Value is current.</summary>
    public void Update()
    {
        foreach (var hw in _computer.Hardware) UpdateRecursive(hw);
    }

    private static void UpdateRecursive(IHardware hw)
    {
        hw.Update();
        foreach (var sub in hw.SubHardware) UpdateRecursive(sub);
    }

    // The set of sensors is fixed once the hardware is opened — only their .Value changes on Update().
    // So we walk the tree once and reuse the list; this turns several full tree-walks per tick
    // (fans + temps + loads) into cheap list scans. Invalidated whenever the Computer re-opens.
    private List<(IHardware Hw, ISensor Sensor)>? _sensors;

    private List<(IHardware Hw, ISensor Sensor)> AllSensors()
    {
        if (_sensors is { } cached) return cached;
        var list = new List<(IHardware, ISensor)>();
        foreach (var hw in _computer.Hardware)
            foreach (var pair in Walk(hw))
                list.Add(pair);
        return _sensors = list;
    }

    private static IEnumerable<(IHardware, ISensor)> Walk(IHardware hw)
    {
        foreach (var s in hw.Sensors) yield return (hw, s);
        foreach (var sub in hw.SubHardware)
            foreach (var pair in Walk(sub))
                yield return pair;
    }

    /// <summary>All controllable fan headers (Control sensors that expose an IControl).</summary>
    public List<FanInfo> Fans()
    {
        var all = AllSensors().ToList();
        var result = new List<FanInfo>();
        foreach (var (hw, sensor) in all)
        {
            if (sensor.SensorType != SensorType.Control || sensor.Control == null) continue;
            // Pair with an RPM (Fan) sensor on the same chip, preferring equal Index then name proximity.
            var rpm = all
                .Where(x => ReferenceEquals(x.Hw, hw) && x.Sensor.SensorType == SensorType.Fan)
                .OrderBy(x => x.Sensor.Index == sensor.Index ? 0 : 1)
                .ThenBy(x => Math.Abs(x.Sensor.Index - sensor.Index))
                .Select(x => (ISensor?)x.Sensor)
                .FirstOrDefault();
            result.Add(new FanInfo { Hardware = hw, Control = sensor, Rpm = rpm });
        }
        return result;
    }

    public List<TempInfo> Temperatures() => AllSensors()
        .Where(x => x.Sensor.SensorType == SensorType.Temperature)
        .Select(x => new TempInfo { Hardware = x.Hw, Sensor = x.Sensor })
        .ToList();

    // --- Load (utilization %) readouts for the widget ---

    public static bool IsGpu(IHardware h) =>
        h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel;

    /// <summary>First Load% sensor on hardware matching <paramref name="hwMatch"/>, preferring one
    /// named <paramref name="preferName"/>; falls back to any Load sensor on that hardware; null if none.</summary>
    private double? FindLoad(Func<IHardware, bool> hwMatch, string preferName)
    {
        ISensor? fallback = null;
        foreach (var (hw, s) in AllSensors())
        {
            if (s.SensorType != SensorType.Load || !hwMatch(hw)) continue;
            if (s.Name.Equals(preferName, StringComparison.OrdinalIgnoreCase)) return s.Value;
            fallback ??= s;
        }
        return fallback?.Value;
    }

    public double? CpuLoad() => FindLoad(h => h.HardwareType == HardwareType.Cpu, "CPU Total");
    public double? GpuLoad() => FindLoad(IsGpu, "GPU Core");
    public double? RamLoad() => FindLoad(h => h.HardwareType == HardwareType.Memory, "Memory");

    /// <summary>Best CPU temperature sensor — tries common names across vendors, then any CPU temp.
    /// Replaces hard-coded sensor names so the gauges work on boards that name things differently.</summary>
    public double? CpuTemp() => FindTemp(h => h.HardwareType == HardwareType.Cpu,
        "CPU Package", "Core (Tctl", "Tctl", "Tdie", "CPU Core", "Core Average", "Package", "CPU");

    /// <summary>Best GPU temperature sensor (NVIDIA/AMD/Intel), else any GPU temp.</summary>
    public double? GpuTemp() => FindTemp(IsGpu, "GPU Core", "GPU Hot Spot", "GPU Hot", "GPU", "Core");

    private double? FindTemp(Func<IHardware, bool> match, params string[] prefs)
    {
        var temps = AllSensors()
            .Where(x => x.Sensor.SensorType == SensorType.Temperature && match(x.Hw))
            .Select(x => x.Sensor).ToList();
        foreach (var p in prefs)
        {
            var s = temps.FirstOrDefault(t => t.Name.Contains(p, StringComparison.OrdinalIgnoreCase));
            if (s?.Value is float v) return v;
        }
        return temps.FirstOrDefault()?.Value;
    }

    /// <summary>Resolve a user token to exactly one fan. Matches full identifier, trailing path
    /// (e.g. "control/1"), or a case-insensitive substring of "ChipName Name". Throws if ambiguous.</summary>
    public FanInfo ResolveFan(string token)
    {
        var fans = Fans();
        token = token.Trim();

        var exact = fans.FirstOrDefault(f => f.Id.Equals(token, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;

        var tail = fans.Where(f => f.Id.EndsWith("/" + token.TrimStart('/'), StringComparison.OrdinalIgnoreCase)).ToList();
        if (tail.Count == 1) return tail[0];

        var byName = fans.Where(f =>
            ($"{f.ChipName} {f.Name}").Contains(token, StringComparison.OrdinalIgnoreCase) ||
            f.Name.Contains(token, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byName.Count == 1) return byName[0];

        if (byName.Count > 1)
            throw new InvalidOperationException(
                $"'{token}' matches {byName.Count} fans: {string.Join(", ", byName.Select(f => f.Name))}. Use the full id from 'ictmp list'.");

        throw new InvalidOperationException($"No fan matches '{token}'. Run 'ictmp list' to see ids.");
    }

    /// <summary>Resolve a temperature source by identifier or name substring. Returns null if none.</summary>
    public TempInfo? ResolveTemp(string token)
    {
        var temps = Temperatures();
        token = token.Trim();
        var exact = temps.FirstOrDefault(t => t.Id.Equals(token, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;
        return temps.FirstOrDefault(t =>
            ($"{t.Hardware.Name} {t.Name}").Contains(token, StringComparison.OrdinalIgnoreCase) ||
            t.Name.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    public static void SetPercent(FanInfo fan, double percent)
    {
        var ctrl = fan.Control.Control ?? throw new InvalidOperationException($"{fan.Name} is not software-controllable.");
        double clamped = Math.Clamp(percent, ctrl.MinSoftwareValue, ctrl.MaxSoftwareValue);
        ctrl.SetSoftware((float)clamped);
    }

    public static void Release(FanInfo fan) => fan.Control.Control?.SetDefault();

    public void Dispose()
    {
        if (_opened) _computer.Close();
    }
}
