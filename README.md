<div align="center">

<img src="assets/icon-256.png" width="96" height="96" alt="" />

# Monitorly

### A permanent hardware monitor on the edge of your screen — not a window, not an overlay.

[![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows&logoColor=white)](#install)
[![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)](#build-from-source)
[![License: MIT](https://img.shields.io/badge/License-MIT-22C55E)](LICENSE)
[![Tests](https://img.shields.io/badge/tests-341%20passing-22C55E)](#build-from-source)

<br/>

<img src="assets/explainer-poster.png" width="720" alt="NOTHING COVERS IT — the words sliced flat by the reserved line, with the band below it untouched" />

<br/><br/>

<img src="assets/band.png" width="900" alt="The band: weather, CPU, GPU, memory and an ambient animation" />

</div>

---

## Why it exists

Put a system monitor on your second screen and the first window you open buries it. Pin it
on top instead and it is in the way of everything. That is not a flaw in the app — windows
overlap, because overlapping is what a window is for.

So Monitorly is not a window. It registers a strip of a monitor as a Windows **AppBar** —
the same mechanism the taskbar uses — and Windows then behaves as if the screen ends there.
Maximized windows stop at the band. Nothing covers it, nothing has to be moved out of the
way, it never steals focus, and it stays out of Alt+Tab and the taskbar.

It is built for people with a second, third or fourth monitor who want a fixed place to
glance at.

| | |
|---|---|
| **Real sensors** | CPU and GPU temperature, load, clocks, fan RPM and duty, VRAM, power draw, disk, network |
| **No elevation** | Almost everything works unelevated. See [sensors](#sensors-and-elevation) |
| **Live weather** | Animated sky that follows the real sunrise and sunset. No API key, no account |
| **Four templates** | Instrument by default, drawn to be read at a glance. Or Ambient, Terminal, and Fluent, which follows your Windows accent |
| **Grid layouts** | 1–8 cells, per-cell width, alignment, optional frames |
| **Pictures and video** | A cell can hold your own images, a GIF or a looping video |
| **HTML widgets** | Every cell is plain HTML, CSS and JS in its own sandbox. [Write one](docs/widgets.md) in a text editor |
| **Peripheral battery** | Charge left in a wireless mouse or headset, read from the device itself |
| **Any JSON API** | Point it at a URL and put the result on the band |

---

## Install

Grab the MSI from [Releases](../../releases) and run it. No runtime to install first,
nothing to configure before it works. You get a desktop icon and a Start menu entry.

On first launch Monitorly reserves a strip on your primary display, explains what it just
did, and sets itself to start when you sign in — which that same window tells you, and
**Settings → System** turns off.

Move the band to another monitor, or another edge, from **tray → Settings → Panel**.

> Config, logs and widgets live in `%AppData%\Cutout`. Uninstalling leaves that folder
> alone — it holds your settings — so delete it by hand if you want a clean sweep.
> Nothing is written to `HKLM` except the optional sensor service.

---

## Sensors and elevation

Monitorly **does not run as administrator**, on purpose: it renders HTML and JavaScript
that you or a widget author wrote, and that code must never hold administrator rights.

Everything here works with no driver and no elevation:

`GPU temperature` · `GPU load` · `VRAM` · `GPU fan` · `GPU power` · `GPU clock` ·
`CPU load` · `CPU clock` · `memory` · `disk` · `network` · `uptime` · `weather` ·
`peripheral battery` · `any JSON API`

A few readings need kernel-level access — **CPU package temperature, memory module
temperature, motherboard fan RPM and duty, voltages**. A small service reads those and hands them back over a pipe.

Open **Settings** and press **Install sensor service** in the banner at the top. Windows
asks for administrator once; the app starts the service on demand from then on and never
asks again. It also needs the [PawnIO](https://pawnio.eu) driver, and the banner says so if
it is missing.

Without the service, those sensors appear in Settings **greyed with the reason** rather than
hidden — a missing sensor should never look the same as a bug.

<details>
<summary>Installing it without the button</summary>

The same registration, from an elevated PowerShell in the Monitorly folder:

```powershell
& ".\Cutout.SensorService.exe" --register     # --unregister to remove it
```

Or during an MSI install: `msiexec /i Cutout-1.2.0-x64.msi SENSORSERVICE=1`
</details>

Already running [AIDA64](https://www.aida64.com/)? Turn on its shared-memory export and
Monitorly reads those sensors too, no service needed.

---

## Build from source

```powershell
git clone https://github.com/slmnsrf/monitorly.git
cd monitorly
dotnet build src/Cutout.Host/Cutout.Host.csproj -c Release
dotnet test  tests/Cutout.Tests/Cutout.Tests.csproj -c Release
dotnet run --project src/Cutout.Host/Cutout.Host.csproj
```

Needs the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) and Windows 10
1809 or later. `tools/Publish-Cutout.ps1` produces the self-contained build and the MSI.

Switches: `--settings` opens settings on launch, `--sensors` lists every readable address,
`--verbose` raises the log level.

---

## Known limits

- The HTML renderer is not accessible. It falls back to the native renderer when a screen
  reader is running.
- Monitorly runs alongside HWiNFO but cannot read its sensors. HWiNFO's shared memory is a
  packed C struct with no reachable official SDK, and a struct read at the wrong offsets
  does not fail loudly — it reports plausible temperatures. AIDA64 is supported instead,
  because FinalWire publish their format.
- Peripheral battery covers the devices whose HID protocol is known — currently the Razer
  Basilisk V3 Pro and the SteelSeries Arctis Pro Wireless. There is no common standard to
  fall back on: each vendor speaks its own language, and guessing at one risks writing to
  the same channel that carries the device's own settings.
- Binaries ship unsigned unless you sign them yourself.

---

## Licence

[MIT](LICENSE). Do what you like with it.
