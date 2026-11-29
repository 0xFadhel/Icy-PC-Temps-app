<div align="center">

<img src="assets/icon-256.png" width="132" alt="Icy PC Temps" />

# ❄️ Icy PC Temps

### Take full control of your PC's fans — with style.

A frosted‑glass desktop **widget** and a powerful **command‑line tool** for Windows that read every
fan header on your motherboard, drive them from live **temperature curves**, and keep your build
cool and quiet. One‑click **Auto‑Detect** makes it work on *any* PC — not just the one it was born on.

<br/>

[![Release](https://img.shields.io/github/v/release/0xFadhel/Icy-PC-Temps-app?style=for-the-badge&label=Release&color=4FC3F7&labelColor=0B1C33)](https://github.com/0xFadhel/Icy-PC-Temps-app/releases/latest)
[![CI](https://img.shields.io/github/actions/workflow/status/0xFadhel/Icy-PC-Temps-app/ci.yml?style=for-the-badge&label=CI&labelColor=0B1C33)](https://github.com/0xFadhel/Icy-PC-Temps-app/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-9FE6C0?style=for-the-badge&labelColor=0B1C33)](LICENSE)
[![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-4FC3F7?style=for-the-badge&logo=windows&logoColor=white&labelColor=0B1C33)](#-requirements)
[![.NET 10](https://img.shields.io/badge/.NET-10-5FD0FF?style=for-the-badge&logo=dotnet&logoColor=white&labelColor=0B1C33)](#-building-from-source)
[![Downloads](https://img.shields.io/github/downloads/0xFadhel/Icy-PC-Temps-app/total?style=for-the-badge&label=Downloads&color=9FE6C0&labelColor=0B1C33)](https://github.com/0xFadhel/Icy-PC-Temps-app/releases)
[![Ko-fi](https://img.shields.io/badge/Support-Ko--fi-FF5E5B?style=for-the-badge&logo=ko-fi&logoColor=white&labelColor=0B1C33)](https://ko-fi.com/0xbhf)

<a href="https://github.com/0xFadhel/Icy-PC-Temps-app/releases/latest"><b>⬇️ Download the latest release</b></a>

<br/><br/>

<img src="assets/widget.png" width="320" alt="Icy PC Temps widget — glass panel with CPU/GPU/RAM gauges, profile buttons, live fan rows, BOOST and Auto-Detect" />

</div>

---

## ✨ Why Icy PC Temps

> Vendor fan apps are bloated, locked to one brand, and love to fight you for control.
> **Icy PC Temps** is a single, tiny app that just controls your fans — beautifully.

- ❄️ **Gorgeous glass widget** — a dockable, translucent panel with radial **CPU / GPU / RAM** gauges
  (load + temperature), that stays out of your way and remembers where you put it.
- 🌡️ **Temperature‑curve profiles** — fans ramp smoothly with heat, with hysteresis so they never
  hunt or buzz. Ships with **Silent / Balanced / Max**.
- 🔍 **One‑click Auto‑Detect** — scans your board, *verifies which headers are really wired up*
  (RPM + a gentle spin‑test), picks temp sources, and builds profiles for **your** hardware.
- 🛑 **Conflict‑aware** — spots vendor fan services (ASUS, MSI, Gigabyte, ASRock, Corsair…) that
  would override it and offers to step them aside — RGB suites clearly flagged first.
- 🚀 **BOOST** — slam every fan to 100% for a heavy render or benchmark, one click.
- 🎚️ **Fan calibration** — sweeps each fan to find its lowest reliable speed and writes it into your profile minimums, so Silent stays quiet without ever stalling a fan.
- 🚨 **Temperature alarms** — set CPU/GPU thresholds; cross one and the widget warns you (tray notification + red gauge) and can auto‑ramp every fan to 100% until it cools back down.
- 📈 **Live sparklines** — a rolling trend line under each gauge, so you can see temperatures climbing at a glance.
- ⚙️ **In‑app settings** — refresh rate, °C/°F, always‑on‑top, and start‑at‑logon, no scripts required.
- 🧊 **Safe by design** — clamps to each fan's limits, never stalls a fan, keeps pumps at full,
  and releases everything back to the BIOS on exit.
- 🔄 **Self‑updating** — **About → Check for updates** pulls the newest release straight from GitHub.
- 🎛️ **iCUE Nexus support** *(new in v1.4.0)* — optionally drive a Corsair **iCUE Nexus** touch strip
  with live, swipeable pages you **design yourself** in a built‑in WYSIWYG editor — no iCUE required.

---

## 🖥️ The widget

`ictmp-gui.exe` is the star of the show — a frosted‑glass desktop widget running the same control
engine as the CLI:

| | |
|---|---|
| **Live gauges** | Radial dials for CPU / GPU / RAM load, with CPU & GPU temperatures, color‑shifting from icy cyan when calm to amber & red under load. |
| **Profiles** | **Silent · Balanced · Max** buttons — switch instantly. |
| **BOOST** | All fans to 100% on demand. |
| **Fan rows** | Every controlled header with live % and RPM. |
| **Auto‑Detect** | Make it work on a brand‑new PC in seconds (below). |
| **Tray + logon** | Lives in the system tray and starts quietly at logon; drag it anywhere and it remembers. |

Launching the widget automatically takes over from any running CLI daemon, so there's only ever one
thing in charge of your fans.

---

## 🎛️ iCUE Nexus — your PC's vitals on a touch strip

Got a **Corsair iCUE Nexus**? Icy PC Temps can drive it **directly — no iCUE required**. Turn it on in
**Settings → ICUE NEXUS** and your panel comes alive with live, swipeable pages, straight from the same
engine as the widget. Turn it off (or quit the app) and the panel goes back to iCUE.

**Cyberpunk gauges** — neon arc gauges with **7‑segment digital** temperatures and network readouts:

![Nexus gauges page](assets/nexus-gauges.png)

**Stats, fans & now‑playing** — swipe between pages; on the **Fans** page, *tap to switch profile or hit BOOST*:

![Nexus stats page](assets/nexus-stats.png)

![Nexus fans page](assets/nexus-fans.png)

### 🖌️ Design your own pages — the **Nexus Menu**

A built‑in **WYSIWYG editor** (button on the widget, and in the tray). Drag‑and‑resize widgets on a **live
preview** with Canva‑style alignment guides and size‑matching, add **Stat / Text / Button / Image / Fans /
Now Playing** widgets, wire buttons to **actions** (switch profile, BOOST, media keys, launch an app or URL,
send a hotkey), reorder pages — and tick **“Show live on Nexus”** to mirror your edits onto the real panel
as you work.

![Nexus Menu — the WYSIWYG page editor](assets/nexus-menu.png)

> The Nexus is **optional** — the widget and CLI work fully without one. *(The backdrop shown is Icy PC
> Temps' own neon skyline; drop a `nexus-bg.png` next to the exe to use your own.)*

---

## 🔍 Auto‑Detect — portable to any machine

Press **Auto‑Detect** and Icy PC Temps makes itself at home on whatever board it finds:

1. **Starts the driver** and **scans** every controllable header, pairing each with its RPM sensor.
2. **Verifies what's actually connected** — a header reading RPM is live; an idle one gets a brief
   spin‑test (nudged up, watched for a response) so empty headers don't end up in your profiles.
3. **Classifies** each fan — pumps (`pump`, `aio`, `d5`, `ddc`…) are pinned to 100%; everything else
   gets a temperature curve, tied to the **CPU** (or **GPU**) sensor it picks automatically.
4. **Finds conflicting software** — vendor fan services that fight for the hardware, with RGB‑capable
   suites flagged so you don't disable your lighting by accident.
5. On **Apply**, it **backs up** your current profiles, then writes fresh **Silent / Balanced / Max**
   for the fans you ticked — and activates Balanced.

> New PC? Run the widget → **Auto‑Detect** → tick the conflicting service(s) → **Apply**. Done.

---

## ⚡ CLI quick start

Prefer the terminal? `ictmp.exe` does everything the widget does, scriptably. It runs elevated
automatically (fan access needs admin).

```powershell
ictmp list                      # every controllable fan: ID, name, RPM, PWM %, state
ictmp temps                     # temperature sensors (use their names as curve sources)
ictmp set "Chassis Fan 2" 40    # set a fan to a fixed 40%
ictmp run --profile Balanced    # track temperature curves continuously
```

<details>
<summary><b>Full command reference</b></summary>

| Command | What it does |
|---|---|
| `ictmp list` | All controllable fans: ID, name, RPM, PWM %, control state |
| `ictmp temps` | Temperature sensors (use their names/IDs as curve *sources*) |
| `ictmp set <fan> <pct>` | Set a fan to a fixed percent (e.g. `ictmp set "CPU Fan" 50`) |
| `ictmp set <fan> auto` · `ictmp reset [fan\|all]` | Release fan(s) back to the BIOS |
| `ictmp mode <fan> <dc\|pwm\|show>` | Drive mode — see **DC / PWM** below |
| `ictmp profile list` | List saved profiles (`*` = active) |
| `ictmp profile init <name>` | Generate a starter profile from your current fans |
| `ictmp profile show <name>` | Print a profile's JSON |
| `ictmp profile apply <name>` | Apply a profile once and mark it active |
| `ictmp profile active [name]` | Get or set the active profile |
| `ictmp run [--profile <name>] [--interval <ms>] [--once] [--keep-on-exit]` | Daemon: continuously track curves |
| `ictmp calibrate [--apply]` | Find each fan's lowest stable speed and set profile minimums |
| `ictmp debug` | Full hardware dump + driver status (troubleshooting) |

`<fan>` = an **ID** from `ictmp list` (e.g. `nct6798d/0/control/2`) **or** a unique part of its
name (e.g. `"CPU Fan"`, `"Chassis Fan 2"`).

> **Use `run` for lasting control.** A one‑shot `set` can be undone when the process exits or by a
> vendor service; the **daemon** holds control by re‑applying every interval and, on exit, safely
> releases fans back to the BIOS (unless `--keep-on-exit`).

</details>

---

## 🧊 Profiles

Profiles are plain, human‑editable **JSON** in the `profiles\` folder next to the exe. Fans can be
`curve` (follow temperature), `fixed` (a set percent), or `auto` (hand back to the BIOS) — and a
single profile can mix them (fans on curves, pumps pinned at 100%).

```jsonc
{
  "fan": "nct6798d/0/control/1",   // ID from `ictmp list`
  "label": "CPU Fan",
  "mode": "curve",                 // curve | fixed | auto
  "source": "CPU Package",         // a sensor name/ID from `ictmp temps`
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

Between points the percent is **linearly interpolated**; past the ends it holds flat.

---

## 📋 Requirements

- **Windows 10 / 11, 64‑bit.**
- **Administrator** — fan control is a low‑level operation (the app requests elevation itself).
- **[PawnIO](https://pawnio.eu) driver** — a modern, Microsoft‑signed kernel driver for Super‑I/O and
  CPU access (the old WinRing0 driver fails to load on current Windows). Icy PC Temps **starts it
  automatically**; if you ever see *"PawnIO driver not installed,"* install it once from pawnio.eu.
- **Vendor fan software off for the fans you control** — services like `AsusFanControlService`
  continuously reassert speeds and will override any tool. Auto‑Detect can disable them for you; it
  does **not** touch RGB/lighting.

> **Developed and verified on** an ASUS ROG Maximus XII Formula (Nuvoton **NCT6798D**, 7 headers) —
> forcing a chassis fan to 30% dropped it from **2188 → 836 RPM**, confirming real control. Auto‑Detect
> generalizes the same engine to other boards.

---

## 🛠️ DC / PWM drive mode

Whether a header drives by **PWM** (4‑pin) or **DC** (3‑pin voltage) is a per‑header bit on the
Super‑I/O chip. Icy PC Temps controls fan **speed** correctly in whichever mode a header is already
in, but it intentionally **won't flip that bit from software** — a bad write can disturb the whole
fan configuration. Change it in **UEFI → Monitor → Q‑Fan Configuration → [header] → Control Mode**.

---

## 🩹 Troubleshooting

- **Motherboard fans missing / CPU temp blank** → PawnIO isn't running. The app tries to start it;
  if it can't, install it from [pawnio.eu](https://pawnio.eu). Run `ictmp debug` for driver status.
- **A fan ignores the app / snaps back to full** → a vendor fan service is still on. Let Auto‑Detect
  disable it, and turn off fan control in the vendor app if it's open.
- **Fans jump to full for a moment** when control is handed over — normal and safe.

---

## 🔄 Updating

Open **About → Check for updates** in the widget — it checks GitHub Releases and can download and
install the newest build in place. Or grab `ictmp-gui.exe` from the
[**latest release**](https://github.com/0xFadhel/Icy-PC-Temps-app/releases/latest) yourself.

---

## 🧑‍💻 Building from source

Requires the **.NET 10 SDK**.

```powershell
# the widget
dotnet publish ictmp-gui/ictmp-gui.csproj -c Release -o dist
# the CLI
dotnet publish ictmp/ictmp.csproj -c Release -o dist
```

Both produce a self‑contained, single‑file exe (no runtime to install). The control engine is shared
between them: `Hardware.cs` (sensors + PawnIO), `CurveEngine.cs` (curves/daemon), `AutoDetect.cs`
(portable detection), `Models.cs` / `ProfileStore.cs` (profiles). The app icon lives in `assets/`.

---

<div align="center">

Made with ❄️ by **[0xFadhel](https://github.com/0xFadhel)** · [0xbh.com](https://0xbh.com)

<sub>Licensed under the <a href="LICENSE">MIT License</a></sub>

<sub>Powered by <a href="https://github.com/LibreHardwareMonitor/LibreHardwareMonitor">LibreHardwareMonitor</a> · <a href="https://pawnio.eu">PawnIO</a></sub>

</div>
