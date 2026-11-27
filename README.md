# fanctl — motherboard fan control

A command-line tool to take full control of your motherboard fans: read every header,
set fixed speeds, and run **named profiles** whose fans follow **temperature curves**.

- **Board:** ASUS ROG Maximus XII Formula — Super-I/O chip **Nuvoton NCT6798D** (7 headers:
  CPU Fan, Chassis Fan 1–4, Waterpump, AIO Pump) + NVIDIA GPU fans.
- **Backend:** [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) 0.9.6.
- **Verified working on this machine** (detection + real speed control confirmed).

---

## ⚠️ Two things this board needs (both handled / documented here)

**1. The PawnIO driver (auto-handled).**
Low-level access to the Nuvoton chip and CPU goes through the **PawnIO** kernel driver
(modern, Microsoft-signed; the old WinRing0 driver silently fails to load on current Windows).
`fanctl` **starts PawnIO automatically** on launch. It's already installed on this PC
(`C:\Program Files\PawnIO`). If you ever see *"PawnIO driver not installed"*, install it once
from **https://pawnio.eu** and you're set.

**2. ASUS fan control must be OFF to *control* fans.**
`AsusFanControlService` (part of Armoury Crate) continuously reasserts fan speeds and will
**override** anything fanctl sets — *reading* works with it on, but *control* does not.
Run **`Disable ASUS fan control.cmd`** once (reversible) before using fanctl to control fans.
Undo anytime with **`Enable ASUS fan control.cmd`**. This does **not** touch RGB/Aura.

> `fanctl.exe` runs elevated automatically (fan access needs admin).

---

## Quick start

1. **`Disable ASUS fan control.cmd`** — approve UAC. (Frees the fans from ASUS. One time.)
2. **`fanctl (Admin).cmd`** — opens an elevated console with `fanctl` ready.
3. Try:

   ```
   fanctl list
   fanctl temps
   fanctl set "Chassis Fan 2" 40
   fanctl run --profile Balanced
   ```

A ready-made **Balanced** profile is already in `profiles\` and set active.

---

## Icy PC Temps widget (GUI)

`fanctl-gui.exe` is a dockable desktop widget (frosted-glass panel) that runs the same engine as
the CLI: radial gauges for **CPU / GPU / RAM** load (with CPU/GPU temps), **Silent / Balanced /
Max** profile buttons, a **BOOST** (all fans 100%), and live fan rows. It replaces the console
daemon — launching it takes over control from any running `fanctl.exe`. It starts at logon via the
`fanctl` scheduled task and remembers its screen position.

### Auto-Detect — make it work on another PC

The widget has an **Auto-Detect** button that makes the tool portable to any machine:

1. Starts PawnIO, then **scans** the board for every controllable fan header (pairing RPM sensors)
   and picks a **CPU temperature source** automatically.
2. **Classifies** each header — anything that looks like a pump (`pump`, `aio`, `d5`, `ddc`) is set
   to a fixed 100%; the rest get a temperature curve.
3. Detects **conflicting vendor fan software** (ASUS, MSI, Gigabyte, ASRock, Corsair…) and lets you
   tick which services to **disable** (so they stop overriding fanctl). RGB-capable suites are
   flagged before you disable them.
4. On **Apply** it backs up your existing profiles (to `profiles\backup-<timestamp>\`) and writes
   fresh **Silent / Balanced / Max** profiles bound to the fans it found, then activates Balanced.

So on a brand-new PC: run the widget → **Auto-Detect** → tick the conflicting service(s) → **Apply**.
The detection/profile logic lives in `AutoDetect.cs` and is shared by the CLI project too.

---

## Commands

| Command | What it does |
|---|---|
| `fanctl list` | All controllable fans: ID, name, RPM, PWM %, control state |
| `fanctl temps` | Temperature sensors (use their names/IDs as curve *sources*) |
| `fanctl set <fan> <pct>` | Set a fan to a fixed percent (e.g. `fanctl set "CPU Fan" 50`) |
| `fanctl set <fan> auto` / `fanctl reset [fan\|all]` | Release fan(s) to BIOS |
| `fanctl mode <fan> <dc\|pwm\|show>` | Drive mode — see **DC/PWM** below |
| `fanctl profile list` | List saved profiles (`*` = active) |
| `fanctl profile init <name>` | Generate a starter profile from your current fans |
| `fanctl profile show <name>` | Print a profile's JSON |
| `fanctl profile apply <name>` | Apply a profile once and mark it active |
| `fanctl profile active [name]` | Get or set the active profile |
| `fanctl run [--profile <name>] [--interval <ms>] [--once] [--keep-on-exit]` | Daemon: continuously track curves |
| `fanctl debug` | Full hardware dump + driver status (for troubleshooting) |

`<fan>` = an **ID** from `fanctl list` (e.g. `nct6798d/0/control/2`) **or** a unique part of
its name (e.g. `"CPU Fan"`, `"Chassis Fan 2"`).

### Manual presets vs. automatic curves — you have both
- **Manual preset:** a profile with `"mode": "fixed"` fans → `fanctl profile apply Silent` / `Max`.
- **Automatic curves:** fans with `"mode": "curve"` follow temperature → `fanctl run --profile Balanced`.
- A profile can mix both (fans on curves, pumps fixed at 100%).

> **Use `run` for real control.** A one-shot `set` can be undone when the process exits or by
> the ASUS service; the **daemon** (`run`) holds control by re-applying every interval and, on
> exit, safely releases fans back to the BIOS (unless `--keep-on-exit`).

---

## Profiles

Plain JSON in **`profiles\`** next to `fanctl.exe`. The included **Balanced** profile:
CPU Fan + all Chassis fans on a CPU-temperature curve, both pumps fixed at 100%. Example rule:

```jsonc
{
  "fan": "nct6798d/0/control/1",   // ID from `fanctl list`
  "label": "CPU Fan",
  "mode": "curve",                 // curve | fixed | auto
  "source": "CPU Package",         // a sensor name/ID from `fanctl temps`
  "minPercent": 25,
  "maxPercent": 100,
  "hysteresisC": 2.0,              // don't step down until temp drops 2°C (anti-oscillation)
  "curve": [
    { "temp": 30, "percent": 25 },
    { "temp": 60, "percent": 45 },
    { "temp": 82, "percent": 100 }
  ]
}
```

Between points the percent is **linearly interpolated**; below/above the ends it holds.

### Run automatically at every boot
```powershell
$exe = "F:\Claude Projects\FanControl\dist\fanctl.exe"
$action  = New-ScheduledTaskAction -Execute $exe -Argument 'run --profile Balanced'
$trigger = New-ScheduledTaskTrigger -AtLogOn
$pr      = New-ScheduledTaskPrincipal -UserId "$env:USERNAME" -RunLevel Highest
Register-ScheduledTask -TaskName 'fanctl' -Action $action -Trigger $trigger -Principal $pr
```
(With ASUS fan control disabled, nothing fights the daemon.)

---

## DC/PWM drive mode

Whether a header drives by **PWM** (4-pin) or **DC** (3-pin voltage) is a per-header bit in
the NCT6798D. `fanctl` does **not** flip it from software — on this chip a wrong register write
can disturb the whole fan config, and it's not worth the risk. `fanctl` controls fan **speed**
correctly in whichever mode a header is in. To change it, use **UEFI → Monitor → Q-Fan
Configuration → [header] → Control Mode: Auto / DC / PWM** (F10 to save).

---

## Troubleshooting

- **Motherboard fans missing / CPU temp blank** → PawnIO isn't running. fanctl tries to start
  it; if it can't, install PawnIO from https://pawnio.eu. Run `fanctl debug` to see driver status.
- **A fan ignores fanctl / snaps back to 100%** → ASUS fan control is still on. Run
  `Disable ASUS fan control.cmd`, and turn off fan control in Armoury Crate if it's open.
- **Fans jump to full for a moment** when control is handed over — normal and safe.
- **Safety:** the daemon clamps to each fan's min/max, never commands a stop, and falls back to
  a fan's `minPercent` if it can't read the curve's temperature. Pumps default to 100%.

---

## How it was verified

On this machine: `fanctl` detected the NCT6798D and all 7 headers; with ASUS fan control
stopped, forcing Chassis Fan 2 to 30% dropped it from **2188 → 836 RPM**, confirming real
control. With ASUS fan control running, writes were overridden (hence requirement #2 above).

## Building from source

Portable .NET 8 SDK lives at `F:\dotnet`.
```powershell
$env:NUGET_PACKAGES="F:\nuget-packages"; $env:DOTNET_CLI_HOME="F:\dotnet-home"
& "F:\dotnet\dotnet.exe" publish "F:\Claude Projects\FanControl\fanctl" -c Release -o "F:\Claude Projects\FanControl\dist"
```
Source: `Program.cs` (CLI), `Hardware.cs` (LHM + PawnIO), `CurveEngine.cs` (curves/daemon),
`Models.cs` / `ProfileStore.cs` (profiles).
