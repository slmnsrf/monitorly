<div align="center">

<img src="assets/icon-256.png" width="104" height="104" alt="" />

# Monitorly

### A permanent hardware monitor on the edge of your screen — not a window, not an overlay.

Monitorly carves a strip out of a monitor and fills it with live CPU, GPU, memory,
network and weather readouts. Windows treats the strip as if that part of the screen
does not exist: **maximized windows size around it**, it never steals focus, and it
stays out of Alt+Tab and the taskbar.

[![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows&logoColor=white)](#install)
[![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)](#build-from-source)
[![License: MIT](https://img.shields.io/badge/License-MIT-22C55E)](LICENSE)
[![Tests](https://img.shields.io/badge/tests-193%20passing-22C55E)](#build-from-source)

<br/>

<!-- ─────────────────────────────────────────────────────────────────────────
     DEMO VIDEO

     GitHub only plays a video inline when the URL is a user-content upload or
     a release asset. A repo-relative path renders as a download link however
     it is marked up, so the poster below links to the file rather than
     pretending to embed it.

     To make it play inline: drag assets/monitorly-15s.mp4 into any GitHub
     issue comment, copy the https://github.com/user-attachments/... URL it
     produces, and replace this block with that bare URL on its own line.
     Do not submit the comment.

     Both cuts are built from promo/ — see promo/README.md.
     ───────────────────────────────────────────────────────────────────── -->

[<img src="assets/explainer-poster.png" width="760" alt="Watch the explainer" />](assets/monitorly-15s.mp4)

<sup><b>▶ 15 seconds</b> ([watch](assets/monitorly-15s.mp4)) · <b>the longer cut</b> ([30 seconds](assets/monitorly-30s.mp4))</sup>

<br/>

</div>

---

## What it does

Most system monitors give you a window you have to keep on top, or a widget layer that
disappears the moment you click something. Monitorly registers as a Windows **AppBar** —
the same mechanism the taskbar uses — so the space is genuinely reserved. Nothing ever
covers it, and nothing ever has to be moved out of the way.

| | |
|---|---|
| **Real hardware sensors** | CPU package temperature, GPU core temperature, fan RPM and duty, voltages, power draw |
| **No elevation** | GPU, load, memory, clocks, storage and network all work unelevated. See [sensors](#sensors-and-elevation) |
| **HTML widgets** | Each widget is plain HTML/CSS/JS in its own sandboxed origin. Write one in a text editor |
| **Four templates** | Ambient by default — calm and spacious. Or Fluent (follows your Windows accent), Instrument, Terminal |
| **Grid layouts** | 1–8 cells, per-cell width, alignment, optional frames |
| **Images and video** | A cell can hold your own pictures, a GIF or a looping video |
| **Ambient animations** | Eleven slow, continuous canvas presets, drawn in your accent colour |
| **Live weather** | Animated sky driven by WMO codes, via Open-Meteo. Search for your city in Settings; no API key, no account |
| **Clickable** | Click a tile for history, source address and contextual actions |
| **Any JSON API** | Point it at a URL, extract with a path, get a value you can put on the band |

---

## Screenshots

> Replace with your own once the video lands.

```
┌──────────┬──────────────┬──────────────┬──────────────┬───────────────┐
│ ISTANBUL │ CPU     55°  │ GPU     51°  │ MEMORY       │               │
│   29.6   │ 15.3%  4.8GHz│  5.0%  1.8GHz│ 19.9 / 32 GB │   ~ ambient ~ │
│  clear    │ ▮▮▯▯▯▯▯▯▯▯▯▯ │ ▮▯▯▯▯▯▯▯▯▯▯▯ │              │               │
└──────────┴──────────────┴──────────────┴──────────────┴───────────────┘
```

---

## Install

Grab the MSI from [Releases](../../releases) and run it. That's it — no runtime to
install first, nothing to configure before it works. You get a desktop icon and a Start
menu entry.

On first launch Monitorly reserves a strip on your primary display, explains what it just
did, and registers itself to start when you sign in — which the same window tells you, and
**Settings → System** turns off. Move the band to another monitor, or another edge, from
**tray → Settings → Panel**.

> **Uninstalling leaves nothing behind.** Config, logs and widgets live in
> `%AppData%\Cutout` and the uninstaller removes them; nothing is written to
> `HKLM` except the optional sensor service.

---

## Sensors and elevation

Monitorly **does not run as administrator**, on purpose. It renders HTML and JavaScript
that you or a widget author wrote, and that code must never hold administrator rights.

Everything below works with no driver and no elevation:

`GPU temperature` · `GPU load` · `VRAM` · `GPU fan` · `GPU power` · `GPU clock` ·
`CPU load` · `CPU clock` · `memory used / total / installed` · `disk` · `network` ·
`uptime` · `clock` · `weather` · `any JSON API`

A handful of readings can only come from kernel-level access — **CPU package
temperature, motherboard fan RPM and duty, voltages**. Those are read by a small
LocalSystem service that hands values back over a pipe. You install it once; the app
starts it on demand afterwards and never asks for elevation again.

```powershell
# once, from an elevated PowerShell
.\tools\Install-SensorService.ps1
```

If it isn't installed, those sensors are listed in Settings **greyed with the reason**
rather than hidden — a missing sensor should never be indistinguishable from a bug.

Already running [AIDA64](https://www.aida64.com/)? Turn on its shared-memory export and
Monitorly reads those sensors too, no service needed.

---

## Widgets

A widget is a folder with a manifest and an `index.html`:

```
%AppData%\Cutout\widgets\my-widget\
├── widget.json     name, inputs, settings, permissions
├── index.html
└── widget.js
```

```js
cutout.onData(d => {
  document.getElementById('value').textContent = d.value;
});
```

The host pushes data in; the widget never fetches anything itself. Each one runs on its
own synthetic origin, so widgets are mutually untrusted and land in separate renderer
processes.

`widget.json` declares what the widget reads and what the user can configure:

```jsonc
{
  "id": "my-widget",
  "entry": "index.html",
  "permissions": ["interactive"],
  "inputs":   { "value": { "type": "number", "required": true } },
  "settings": { "label": { "type": "string" } }
}
```

The runtime injected into every widget:

```js
cutout.instanceId            // this cell's id
cutout.settings              // resolved settings, label and unit filled in for you
cutout.onData(fn)            // values, keyed by input name
cutout.onStale(fn)           // a source stopped answering
cutout.onSettingsChange(fn)  // settings resolved or edited
cutout.onThemeChange(fn)     // template changed
cutout.reportLayout(rects)   // where this widget wants to be clickable
cutout.onGesture(fn)         // the user actually clicked
cutout.invokeAction(id)      // run an action the user bound in their own config
cutout.log(...)              // reaches the host log
```

`CutoutKit` adds conveniences on top — `bindSettings`, `details`, `format`, `threshold`,
`fraction`, `applyTheme`, `interactive`.

The ten in **[`widgets/`](widgets/)** are the reference: readout, meter, gauge, sparkline,
text, clock, weather, usage, media and animation. Copy the closest one and edit it.

---

## Custom values

Anything that returns JSON can become a value on the band. In `config.json`:

```jsonc
"providers": { "http": { "sources": {
  "ci": {
    "url": "https://api.example.com/builds/latest",
    "intervalMs": 60000,
    "extract": { "queue": "$.queue.length" },
    "values":  { "queue": { "label": "Build queue", "kind": "Number" } }
  }
}}}
```

`http:ci.queue` is now selectable anywhere a built-in sensor is.

---

## Build from source

```powershell
git clone https://github.com/slmnsrf/monitorly.git
cd monitorly
dotnet build   src/Cutout.Host/Cutout.Host.csproj -c Release
dotnet test    tests/Cutout.Tests/Cutout.Tests.csproj -c Release
dotnet run  --project src/Cutout.Host/Cutout.Host.csproj
```

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) and Windows
10 1809 or later. `tools/Publish-Cutout.ps1` produces the self-contained build and MSI.

Useful switches: `--settings` opens settings on launch, `--sensors` dumps every readable
address, `--verbose` raises the log level.

---

## Known limits

Stated up front rather than buried:

- The HTML renderer is not accessible; it falls back to the native renderer when a screen
  reader is running
- Monitorly runs happily alongside HWiNFO, but cannot read its sensors. HWiNFO's shared
  memory is a packed C struct and the official SDK is unreachable, so the only layouts
  available are reverse-engineered — and a binary struct read at the wrong offsets does not
  fail loudly, it reports plausible temperatures. AIDA64 is supported instead because
  FinalWire publish their format
- Binaries ship unsigned unless you sign them yourself

---

## Licence

[MIT](LICENSE). Do what you like with it.
