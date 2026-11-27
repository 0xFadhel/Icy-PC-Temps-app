using System.Security.Principal;
using IcTmp;
using LibreHardwareMonitor.Hardware;

const string Version = AppInfo.Version;   // single source of truth (shared with the GUI/updater)

try
{
    return Run(args);
}
catch (Exception ex)
{
    Console.Error.WriteLine("Error: " + ex.Message);
    return 1;
}

static int Run(string[] args)
{
    if (args.Length == 0 || args[0] is "help" or "-h" or "--help" or "/?")
    {
        PrintHelp();
        return 0;
    }

    string cmd = args[0].ToLowerInvariant();
    string[] rest = args.Skip(1).ToArray();

    switch (cmd)
    {
        case "list": return CmdList(rest);
        case "temps": return CmdTemps();
        case "status": return CmdList(rest);
        case "set": return CmdSet(rest);
        case "reset": return CmdReset(rest);
        case "mode": return CmdMode(rest);
        case "profile": return CmdProfile(rest);
        case "run": return CmdRun(rest);
        case "calibrate": return CmdCalibrate(rest);
        case "debug": return CmdDebug();
        case "version": case "--version": Console.WriteLine("ictmp " + Version); return 0;
        default:
            Console.Error.WriteLine($"Unknown command '{cmd}'. Try 'ictmp help'.");
            return 2;
    }
}

// ---------- commands ----------

static int CmdList(string[] rest)
{
    using var hw = Open();
    var fans = hw.Fans();
    if (fans.Count == 0)
    {
        Console.WriteLine("No controllable fan headers found.");
        if (!IsAdmin()) Console.WriteLine("You are NOT running as administrator — fan control needs elevation.");
        return 0;
    }

    Console.WriteLine($"{"ID",-28} {"NAME",-16} {"RPM",8} {"PWM",6}  {"STATE"}");
    Console.WriteLine(new string('-', 74));
    foreach (var f in fans)
    {
        string rpm = f.RpmValue is double r ? r.ToString("F0") : "--";
        string pct = f.Percent is double p ? p.ToString("F0") + "%" : "--";
        string shortId = ShortId(f.Id);
        Console.WriteLine($"{shortId,-28} {Trunc(f.Name, 16),-16} {rpm,8} {pct,6}  {f.ControlModeNow}");
    }
    Console.WriteLine();
    Console.WriteLine("Use the ID (or a unique name substring) with: set / reset / mode / in a profile.");
    return 0;
}

static int CmdTemps()
{
    using var hw = Open();
    var temps = hw.Temperatures().Where(t => t.Value is not null).ToList();
    Console.WriteLine($"{"ID",-34} {"SENSOR",-26} {"°C"}");
    Console.WriteLine(new string('-', 70));
    foreach (var t in temps.OrderBy(t => t.Hardware.HardwareType).ThenBy(t => t.Name))
        Console.WriteLine($"{ShortId(t.Id),-34} {Trunc($"{t.Hardware.Name}/{t.Name}", 26),-26} {t.Value,5:F0}");
    Console.WriteLine();
    Console.WriteLine("Use an ID or a name substring (e.g. \"CPU Package\") as a curve 'source'.");
    return 0;
}

static int CmdSet(string[] rest)
{
    if (rest.Length < 2) { Console.Error.WriteLine("Usage: ictmp set <fan> <percent|auto>"); return 2; }
    using var hw = Open();
    var fan = hw.ResolveFan(rest[0]);
    if (rest[1].Equals("auto", StringComparison.OrdinalIgnoreCase))
    {
        HardwareManager.Release(fan);
        Console.WriteLine($"{fan.Name}: released to BIOS automatic control.");
        return 0;
    }
    if (!double.TryParse(rest[1].TrimEnd('%'), out double pct))
    { Console.Error.WriteLine($"'{rest[1]}' is not a percent."); return 2; }

    HardwareManager.SetPercent(fan, pct);
    hw.Update();
    Console.WriteLine($"{fan.Name}: set to {pct:F0}%  (now reads {(fan.Percent is double p ? p.ToString("F0") + "%" : "?")}, {(fan.RpmValue is double r ? r.ToString("F0") + " rpm" : "-- rpm")})");
    Console.WriteLine("Note: a one-shot 'set' holds until changed or reboot. The ASUS EC may reassert over time — use 'run' for lasting control.");
    return 0;
}

static int CmdReset(string[] rest)
{
    using var hw = Open();
    if (rest.Length == 0 || rest[0].Equals("all", StringComparison.OrdinalIgnoreCase))
    {
        foreach (var f in hw.Fans()) { HardwareManager.Release(f); Console.WriteLine($"{f.Name}: released to BIOS."); }
        return 0;
    }
    var fan = hw.ResolveFan(rest[0]);
    HardwareManager.Release(fan);
    Console.WriteLine($"{fan.Name}: released to BIOS automatic control.");
    return 0;
}

static int CmdMode(string[] rest)
{
    if (rest.Length < 1) { Console.Error.WriteLine("Usage: ictmp mode <fan> <dc|pwm|show>"); return 2; }
    using var hw = Open();
    var fan = hw.ResolveFan(rest[0]);
    string action = rest.Length > 1 ? rest[1].ToLowerInvariant() : "show";

    // Drive-mode (DC vs PWM) is a Super-I/O register bit that the LHM backend does not expose,
    // and a blind write on the NCT6798D can disturb the whole fan config. See README.
    Console.WriteLine($"Fan: {fan.Name}  ({ShortId(fan.Id)})");
    if (action is "dc" or "pwm")
    {
        Console.WriteLine($"Requested drive mode: {action.ToUpperInvariant()}");
        Console.WriteLine("Software DC/PWM switching is NOT enabled in this build — it is a BIOS-level");
        Console.WriteLine("setting on this chip (UEFI > Monitor/Q-Fan, or AI Suite 'Fan Xpert').");
        Console.WriteLine("See README.md ('DC/PWM mode') for the why and the safe way to change it.");
        return 3;
    }
    Console.WriteLine("Drive mode (DC/PWM) is set in UEFI on this board; this tool controls fan SPEED");
    Console.WriteLine("for whichever mode the header is in. See README.md.");
    return 0;
}

static int CmdProfile(string[] rest)
{
    if (rest.Length == 0) { Console.Error.WriteLine("Usage: ictmp profile <list|show|apply|init|active> ..."); return 2; }
    string sub = rest[0].ToLowerInvariant();
    string[] a = rest.Skip(1).ToArray();

    switch (sub)
    {
        case "list":
        {
            var names = ProfileStore.ListNames().ToList();
            var active = ProfileStore.LoadConfig().ActiveProfile;
            if (names.Count == 0) { Console.WriteLine("No profiles yet. Create one with: ictmp profile init <name>"); return 0; }
            foreach (var n in names)
                Console.WriteLine((n == active ? "* " : "  ") + n);
            Console.WriteLine("\n* = active");
            return 0;
        }
        case "show":
        {
            if (a.Length < 1) { Console.Error.WriteLine("Usage: ictmp profile show <name>"); return 2; }
            Console.WriteLine(File.ReadAllText(ProfileStore.PathFor(a[0])));
            return 0;
        }
        case "active":
        {
            var cfg = ProfileStore.LoadConfig();
            if (a.Length == 0) { Console.WriteLine(cfg.ActiveProfile ?? "(none)"); return 0; }
            if (!File.Exists(ProfileStore.PathFor(a[0]))) { Console.Error.WriteLine($"Profile '{a[0]}' does not exist."); return 2; }
            cfg.ActiveProfile = a[0];
            ProfileStore.SaveConfig(cfg);
            Console.WriteLine($"Active profile set to '{a[0]}'.");
            return 0;
        }
        case "init":
        {
            if (a.Length < 1) { Console.Error.WriteLine("Usage: ictmp profile init <name>"); return 2; }
            return CmdProfileInit(a[0]);
        }
        case "apply":
        {
            if (a.Length < 1) { Console.Error.WriteLine("Usage: ictmp profile apply <name>"); return 2; }
            return CmdProfileApply(a[0]);
        }
        default:
            Console.Error.WriteLine($"Unknown profile subcommand '{sub}'.");
            return 2;
    }
}

static int CmdProfileInit(string name)
{
    using var hw = Open();
    var fans = hw.Fans();
    if (fans.Count == 0) { Console.Error.WriteLine("No fans detected (are you elevated?)."); return 1; }

    // Pick a sensible default temp source for the curve (CPU package-ish).
    var temps = hw.Temperatures().Where(t => t.Value is not null).ToList();
    var cpuSrc = temps.FirstOrDefault(t => t.Name.Contains("Package", StringComparison.OrdinalIgnoreCase))
              ?? temps.FirstOrDefault(t => t.Hardware.HardwareType is HardwareType.Cpu)
              ?? temps.FirstOrDefault();

    var profile = new Profile
    {
        Name = name,
        Description = "Generated starter profile — edit the curves/sources to taste.",
        UpdateIntervalMs = 2000,
        Controls = fans.Select(f => new FanRule
        {
            Fan = ShortId(f.Id),
            Label = f.Name,
            Mode = "curve",
            Source = cpuSrc?.Name,
            MinPercent = 20,
            MaxPercent = 100,
            HysteresisC = 2.0,
            Curve = new()
            {
                new CurvePoint { Temp = 30, Percent = 20 },
                new CurvePoint { Temp = 45, Percent = 30 },
                new CurvePoint { Temp = 60, Percent = 50 },
                new CurvePoint { Temp = 75, Percent = 80 },
                new CurvePoint { Temp = 85, Percent = 100 },
            },
        }).ToList(),
    };
    ProfileStore.Save(profile);
    Console.WriteLine($"Created {ProfileStore.PathFor(name)}");
    Console.WriteLine($"  {fans.Count} fan(s), curve source = \"{cpuSrc?.Name ?? "(none found)"}\".");
    Console.WriteLine("Edit it, then:  ictmp profile apply " + name + "   or   ictmp run --profile " + name);
    return 0;
}

static int CmdProfileApply(string name)
{
    using var hw = Open();
    var profile = ProfileStore.Load(name);
    var engine = new CurveEngine(hw, profile);
    foreach (var w in engine.Bind()) Console.WriteLine("! " + w);
    foreach (var line in engine.Tick()) Console.WriteLine("  " + line);
    var cfg = ProfileStore.LoadConfig(); cfg.ActiveProfile = name; ProfileStore.SaveConfig(cfg);
    Console.WriteLine($"\nApplied '{name}' once and set it active.");
    Console.WriteLine("For continuous curve tracking, run:  ictmp run --profile " + name);
    return 0;
}

static int CmdRun(string[] rest)
{
    string? name = null;
    bool once = false, keepOnExit = false;
    int? interval = null;
    for (int i = 0; i < rest.Length; i++)
    {
        switch (rest[i].ToLowerInvariant())
        {
            case "--profile": case "-p": name = rest[++i]; break;
            case "--once": once = true; break;
            case "--keep-on-exit": keepOnExit = true; break;
            case "--interval": interval = int.Parse(rest[++i]); break;
        }
    }
    name ??= ProfileStore.LoadConfig().ActiveProfile
        ?? throw new InvalidOperationException("No profile given and no active profile set. Use --profile <name>.");

    using var hw = Open();
    var profile = ProfileStore.Load(name);
    int periodMs = interval ?? profile.UpdateIntervalMs;
    var engine = new CurveEngine(hw, profile);

    Console.WriteLine($"Profile '{profile.Name}' — {(once ? "single pass" : $"every {periodMs} ms")}. Ctrl+C to stop.");
    foreach (var w in engine.Bind()) Console.WriteLine("! " + w);
    Console.WriteLine();

    using var stop = new ManualResetEventSlim(false);
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Set(); };

    bool released = false;
    void SafeRelease()
    {
        if (released || keepOnExit) return;
        released = true;
        engine.ReleaseAll();
        Console.WriteLine("\nReleased fans to BIOS automatic control.");
    }
    AppDomain.CurrentDomain.ProcessExit += (_, _) => SafeRelease();

    try
    {
        do
        {
            var lines = engine.Tick();
            Console.Write($"\r[{DateTime.Now:HH:mm:ss}] ");
            Console.WriteLine(string.Join(" | ", lines));
            if (once) break;
        } while (!stop.Wait(periodMs));
    }
    finally
    {
        SafeRelease();
    }
    return 0;
}

static int CmdCalibrate(string[] rest)
{
    using var hw = Open();
    if (hw.Fans().Count == 0) { Console.Error.WriteLine("No controllable fans (are you elevated?)."); return 1; }
    bool apply = rest.Any(a => a.Equals("--apply", StringComparison.OrdinalIgnoreCase));

    Console.WriteLine("Calibrating — each fan spins up, then steps down to find its lowest stable speed.");
    Console.WriteLine("Fans will get loud for a bit. Please wait…\n");
    var results = Calibration.Run(hw, (i, total, name) => Console.WriteLine($"  [{i}/{total}] {name} …"));

    Console.WriteLine();
    Console.WriteLine($"{"FAN",-18} RESULT");
    Console.WriteLine(new string('-', 54));
    foreach (var r in results)
        Console.WriteLine($"{Trunc(r.Name, 18),-18} {r.StatusText}");

    if (apply)
    {
        var backup = Calibration.ApplyMinPercents(results, hw);
        Console.WriteLine(backup != null
            ? $"\nApplied min speeds to all profiles. Backup: {backup}"
            : "\nNothing to apply (no fans measured).");
    }
    else
    {
        Console.WriteLine("\nRe-run with '--apply' to write these minimums into your profiles.");
    }
    return 0;
}

static int CmdDebug()
{
    Console.WriteLine($"ictmp debug  |  Admin: {IsAdmin()}");

    // Ring-0 driver status via reflection into LHM internals.
    try
    {
        var asm = typeof(Computer).Assembly;
        var ring0 = asm.GetType("LibreHardwareMonitor.Interop.Ring0")
                 ?? asm.GetType("LibreHardwareMonitor.Hardware.Ring0");
        if (ring0 == null) Console.WriteLine("Ring0: type not found (" + asm.GetName().Version + ")");
        else
        {
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var isOpen = ring0.GetProperty("IsOpen", F)?.GetValue(null)
                      ?? ring0.GetField("IsOpen", F)?.GetValue(null);
            Console.WriteLine($"Ring0 ({ring0.FullName}): IsOpen = {isOpen}");
            var report = ring0.GetMethod("GetReport", F)?.Invoke(null, null) as string;
            if (!string.IsNullOrWhiteSpace(report))
                Console.WriteLine("Ring0 report:\n" + report.Trim());
        }
    }
    catch (Exception ex) { Console.WriteLine("Ring0 reflect error: " + ex.Message); }

    Console.WriteLine(new string('=', 60));
    using var hw = new HardwareManager();
    hw.Open();
    foreach (var root in hw.Roots)
        DumpHw(root, 0);

    Console.WriteLine(new string('=', 60));
    Console.WriteLine("LHM FULL REPORT:");
    Console.WriteLine(hw.Report());
    return 0;
}

static void DumpHw(IHardware h, int depth)
{
    string pad = new string(' ', depth * 2);
    Console.WriteLine($"{pad}[{h.HardwareType}] {h.Name}   ({h.Identifier})");
    foreach (var s in h.Sensors.OrderBy(s => s.SensorType).ThenBy(s => s.Index))
    {
        string val = s.Value is float v ? v.ToString("0.##") : "null";
        string ctrl = s.Control != null ? $"  <CONTROL mode={s.Control.ControlMode} min={s.Control.MinSoftwareValue} max={s.Control.MaxSoftwareValue}>" : "";
        Console.WriteLine($"{pad}   {s.SensorType,-12} #{s.Index,-2} {s.Name,-28} = {val}{ctrl}");
    }
    foreach (var sub in h.SubHardware) DumpHw(sub, depth + 1);
}

// ---------- helpers ----------

static HardwareManager Open()
{
    if (!IsAdmin())
        Console.Error.WriteLine("WARNING: not elevated — fan control will not work. Run as administrator.");
    switch (HardwareManager.EnsurePawnIo())
    {
        case PawnIoState.NotInstalled:
            Console.Error.WriteLine("NOTE: PawnIO driver not installed — motherboard fans/temps won't appear.");
            Console.Error.WriteLine("      Install it once from https://pawnio.eu (needed for Super-IO/CPU access).");
            break;
        case PawnIoState.FailedToStart:
            Console.Error.WriteLine("NOTE: Could not start the PawnIO driver — motherboard sensors may be unavailable.");
            break;
    }
    var hw = new HardwareManager();
    hw.Open();
    return hw;
}

static bool IsAdmin()
{
    try
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }
    catch { return false; }
}

// Trim the "/lpc/nct6798d/0/" prefix noise but keep it unique & usable by ResolveFan.
static string ShortId(string id)
{
    var parts = id.Trim('/').Split('/');
    // keep last 3 segments (chip/index/control/N) -> e.g. nct6798d/control/1
    if (parts.Length >= 4) return string.Join("/", parts[^4..]);
    return id;
}

static string Trunc(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";

static void PrintHelp()
{
    Console.WriteLine($@"ictmp {Version} — motherboard fan control (NCT6798D / LibreHardwareMonitor)

USAGE
  ictmp list                     Show controllable fans: RPM, PWM %, control state
  ictmp temps                    Show temperature sensors (use as curve sources)
  ictmp set <fan> <pct|auto>     Set a fan to a fixed % (or 'auto' = back to BIOS)
  ictmp reset [fan|all]          Release fan(s) to BIOS automatic control
  ictmp mode <fan> <dc|pwm|show> Drive mode (see README — BIOS-level on this board)

  ictmp profile list             List saved profiles (* = active)
  ictmp profile init <name>      Generate a starter profile from your current fans
  ictmp profile show <name>      Print a profile's JSON
  ictmp profile apply <name>     Apply a profile once, set it active
  ictmp profile active [name]    Get or set the active profile

  ictmp run [--profile <name>]   Daemon: track temperature curves continuously
            [--interval <ms>] [--once] [--keep-on-exit]
  ictmp calibrate [--apply]      Find each fan's lowest stable speed (set profile minimums)

<fan> = an ID from 'ictmp list' (e.g. nct6798d/control/1) or a unique name substring.
Profiles live in the 'profiles' folder next to ictmp.exe (plain JSON — edit freely).
Must run elevated (the exe requests admin automatically).");
}
