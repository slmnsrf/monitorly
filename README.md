# Monitorly

A Windows application that reserves a permanent band of a chosen monitor and fills it
with monitoring widgets. The reserved region behaves as if that part of the screen does
not exist to other applications: maximized windows size around it, it cannot be focused,
moved or resized, and it does not appear in Alt+Tab or the taskbar.

Status: **Working end to end.** AppBar reservation, four data tiers, native and HTML widget
renderers, clickable widgets with gesture-bound actions, approved shell commands, settings,
first run, accessibility, installer, MSI, and 154 tests. See [Milestones](#milestones),
[docs/WIDGETS.md](docs/WIDGETS.md), [docs/PLAN.md](docs/PLAN.md) and
[docs/HANDOFF.md](docs/HANDOFF.md).

Known limits, stated up front rather than buried: the AIDA64 reader has never been run
against a live AIDA64 (not installed here), HWiNFO is deliberately unimplemented, the HTML
renderer is not accessible and falls back to the native one when a screen reader is running,
and the binaries ship unsigned unless you sign them.


## What works today

- A reserved band on any monitor edge, verified on a 3-monitor mixed-DPI setup
- Live data with **no elevation and no kernel driver**: GPU temperature, load, VRAM, fan
  RPM and power (vendor APIs), per-core CPU load, memory, network, storage, clock, uptime
- **Four templates** — Fluent (follows your Windows accent and light/dark), Instrument,
  Terminal, Ambient
- **Clickable widgets.** Click any tile for a popover with a live sparkline of its
  history, its source address and update age, and contextual actions (copy value, copy
  address, cycle template, hide widget, edit config). The panel itself still never takes
  focus — the popover is a separate activatable window, which is also how keyboard input
  will work later without the panel ever activating.
- **Settings window** (tray → Settings, or double-click the tray icon, or `--settings`).
  Five tabs organised around tasks rather than around the implementation:
  - **Panels** — display picker showing real topology and scale, edge, thickness slider
    (applied on release, because every change re-registers the AppBar and resizes every
    window on the desktop), template, reserve/click-through
  - **Widgets** — reorder, switch meter/text, remove
  - **Data** — every address this machine can produce with its **live value**, searchable,
    add-to-panel in one click. Unavailable addresses are listed greyed with the reason
    rather than hidden, so a missing sensor is never indistinguishable from a bug
  - **Commands** — every shell command a widget is bound to, shown in full, each allowed\r\n    or withdrawn individually. Nothing here runs until you allow it\r\n  - **System** — AppBar counters, log folder, and an honest explanation of what sensor
    access you have and why
- **Adaptive track layout.** Widgets flow along the band's long axis and fill the short
  one. As the band gets thinner they step down through presentation variants — full
  (label + value + meter) → compact → minimal (value only) — rather than clipping.
  Verified: the same six widgets render correctly at 140, 92 and 62 dip, and threshold
  colouring survives every step down. Free positioning was rejected deliberately: a band
  that changes thickness, edge, monitor and DPI has no stable coordinate space, so
  absolute layouts break on the first geometry change.
- **Two renderers.** `"renderer": "native"` draws built-in WPF tiles — no browser process,
  lowest cost, and it always works. `"renderer": "widgets"` renders HTML/CSS/JS widgets
  from `%AppData%\Cutout\widgets` in a composition-hosted WebView2 with a genuinely
  transparent background, so the desktop shows through. Native is the default because it
  is also the fallback: if WebView2 is missing or the renderer fails to start, the panel
  keeps working rather than going blank.
- **Live weather with an animated sky.** Sun with turning rays by day, a masked crescent and
  twinkling stars by night, drifting cloud banks with parallax, falling rain, snow, shearing
  fog and lightning on an irregular cycle — chosen from the WMO code and cross-fading
  between conditions so a drizzle→rain step does not restart the scene. Data comes from
  **[Open-Meteo](https://open-meteo.com)**, which needs no API key and no account; set your
  coordinates in the URL. Everything animates with transform and opacity only, so it runs on
  the compositor and never repaints the band, and it honours `prefers-reduced-motion`.
- **Seven widgets in the box** — weather, meter, readout, sparkline (history graph), radial
  gauge, clock and text — plus a shared kit (`kit.css` / `kit.js`) copied into every widget
  folder, so third-party widgets get the same styling tokens and helpers. Widgets install
  into `%AppData%\Cutout\widgets` on first run and are never overwritten afterwards, so
  your edits survive updates.
- **Widget sandbox**, verified by attacking it. Each widget instance gets its own origin,
  so widgets are cross-origin to each other and to the shell and land in separate renderer
  processes. A hostile test widget cannot fetch, XHR, EventSource, WebSocket, traverse out
  of its folder, register a service worker, navigate away, invoke an undeclared action,
  forge a gesture token, or claim interactive area outside its own cell.
- **Clickable, with contextual options.** Left-click belongs to the widget; right-click
  opens the host's menu — live value, source address, update age, copy value, copy address,
  next template, hide this widget, edit config. Widgets can also offer their own actions,
  and **cannot decide what they do**: the manifest declares ids and labels only, and the
  binding lives in the user's config (`"actions": { "open-dashboard": "https://…" }`).
  Bindings are http/https URLs, one of five built-in verbs, or a shell command — validated
  when the config loads rather than when the click happens. **Shell commands start switched
  off**: being in config is not permission to run, because config is a file people copy from
  templates. Each one is allowed individually in Settings → Commands, which shows it in full;
  editing a command withdraws its approval, and an unapproved one is refused with a tray
  notice rather than silently doing nothing. See **[docs/WIDGETS.md](docs/WIDGETS.md)**.
- **Readable by a screen reader.** Each tile is a single automation element carrying its
  whole reading as a sentence — "CPU Load, 42 percent", "GPU, 58.8 degrees", and "not
  updating" rather than a frozen number presented as current. Units are spelled for speech.
  The HTML renderer cannot be made accessible (composition hosting removes the browser's
  HWND, and the automation provider is native-only in the WebView2 SDK), so Cutout detects a
  running screen reader and stays on the native renderer, which shows the same data.
- **Works alongside AIDA64, HWiNFO and CPU-Z — and reads AIDA64's sensors.** Coexistence is
  handled: LibreHardwareMonitorLib takes the same `Global\Access_ISABUS.HTP.Method` and
  `Global\Access_PCI` mutexes those tools use (verified in the shipped assembly), and the
  unelevated host does not touch those buses at all. On top of that, if AIDA64 is running
  with Shared Memory enabled, Cutout reads its sensors under the `aida64:` scheme — CPU
  package temperature, fan RPM and voltages with no driver, no elevation and no sensor
  service. Verified end to end against a stand-in producer (`tools\Emulate-Aida64.ps1`,
  which writes the documented block under the documented name): six addresses appear in the
  catalog, a bound widget follows the source live, and stopping the producer marks them
  unavailable and dims the tile rather than freezing it. **The one thing still unverified is
  AIDA64's own bytes** — it is not installed here, so the residual risk is that FinalWire's
  documentation is wrong, not that Cutout misread it. HWiNFO is deliberately
  not implemented: its layout is a packed C struct and the SDK is unreachable behind
  Cloudflare, and guessing struct offsets produces plausible wrong temperatures rather than
  a visible failure. See [ADR 0004](docs/decisions/0004-third-party-monitor-integration.md).
- **Threshold colouring** from config: `warnAbove` / `criticalAbove` per widget
- **Address metadata**: bind a widget to an address and the label, unit, and meter range
  fill themselves in
- Config hot reload, staleness, per-source backoff, tray control, `--diagnostics`,
  `--sensors`

## Quick start

```powershell
dotnet build src\Cutout.Host\Cutout.Host.csproj
.\src\Cutout.Host\bin\Debug\net8.0-windows\Cutout.exe
```

### Building a distributable

```powershell
dotnet publish src\Cutout.Host\Cutout.Host.csproj -c Release -p:PublishSelfContained=true -o dist\Cutout
```

Produces a **self-contained** ~153 MB folder that runs on a clean Windows 10 21H2+ / 11
x64 machine with no .NET installed — verified by running the published build and
confirming it reports its own bundled runtime rather than the machine's. Copy the folder
anywhere and run `Cutout.exe`; settings → System → "Start Cutout when I sign in" registers
it under the per-user Run key, so it never needs administrator rights.

Trimming is deliberately off: WPF does not support it, and LibreHardwareMonitorLib reaches
vendor GPU APIs reflectively.

Add `-Msi` to also produce `dist\Cutout-1.0.0-x64.msi` (needs the WiX 5 dotnet tool:
`dotnet tool install --global wix --version 5.0.2`). WiX 7 is deliberately not used — it
requires accepting a paid maintenance-fee EULA, which a build script should not agree to
on anyone's behalf.

### Signing

```powershell
.\tools\Sign-Cutout.ps1 -PfxPath .\cutout.pfx      # or -Thumbprint for a token/EV cert
```

**The binaries ship unsigned unless you do this**, and that is the largest remaining
barrier for a non-technical user: SmartScreen shows "Windows protected your PC" on first
run, and the per-machine MSI shows an unknown-publisher UAC prompt. Neither is fixable in
code — both need a certificate. Note that an ordinary OV certificate does not clear
SmartScreen immediately; reputation accrues per publisher over downloads and time, and
only EV carries it from the first signature.

### Sensor service (built, not installed)

`src\Cutout.SensorService` hosts LibreHardwareMonitorLib as LocalSystem and serves a named
pipe, so the ring0 sensors the UI deliberately cannot read — CPU package temperature,
motherboard fan RPM, voltages — come from a process that is allowed to, while the UI stays
unelevated because it renders user-authored content ([ADR 0002](docs/decisions/0002-elevation-split.md)).

Verified by driving the pipe directly: handshake reports `ring0Usable: true`, `enumerate`
returns 136 sensors, `readAll` returns 120 live values, an unknown verb is refused, and
malformed JSON returns a clean error rather than dropping the connection.

The privilege boundary is verified by execution, not assumed:

- **The client authenticates the *server*, not the client.** Sensor data is not secret, so
  proving "which program is asking" protects nothing and is TOCTOU-racy; the pipe DACL
  already restricts access to the interactive user. The dangerous direction is a fake
  server feeding fabricated readings, so the client requires the pipe be owned by
  LocalSystem before trusting a byte. Running the service unelevated produces a
  user-owned pipe and the client refuses it — confirmed in the log.
- **Closed verb set.** `hello` / `enumerate` / `readAll` only. No verb accepts an MSR
  address, I/O port or module path, and there is no rescan verb, so the service cannot be
  turned into a generic ring0 read primitive for any interactive user.
- DACL grants interactive users read/write but **not** CreateNewInstance; no Network or
  Anonymous ACE; `FirstPipeInstance` makes the service refuse to start rather than
  coexist with a squatter.

With no service running the app is unaffected: it logs the absence once and every other
sensor tier keeps working.

On first run it writes a default config to `%AppData%\Cutout\config.json` bound to the
primary display's right edge, and starts showing live CPU, memory, network, disk and
uptime. No elevation, no kernel driver, no network access.

Exit through the tray icon. That path issues `ABM_REMOVE`, which restores the work area.

### Diagnostics

```powershell
.\src\Cutout.Host\bin\Debug\net8.0-windows\Cutout.exe --diagnostics
```

Dumps monitor topology, per-monitor DPI, current work areas, reserved edges, shell
state, the WebView2 runtime build, and config resolution — including which display each
panel actually landed on. Runs even while another instance is live.

Other flags: `--sensors` (list every readable hardware sensor), `--settings` (open the
settings window at launch), `--verbose` (trace logging), `--console` (attach a console).

Logs: `%AppData%\Cutout\logs\`, rolling daily, 7-day retention. Every AppBar message is
logged with its before and after rect.

## Configuration

`%AppData%\Cutout\config.json`, hot reloaded within a second of saving. Invalid config
surfaces in the tray and leaves running panels untouched.

```jsonc
{
  "schemaVersion": 1,
  "panels": [{
    "id": "right-rail",
    "monitor": { "devicePath": "\\\\?\\DISPLAY#SAM76C1#5&..." },
    "edge": "right",           // left | top | right | bottom
    "thicknessDip": 360,       // device independent pixels
    "reserveWorkArea": true,   // false = floating topmost overlay
    "clickThrough": false,
    "template": "fluent",      // fluent | instrument | terminal | ambient
    "fullscreenPolicy": "reassertTopmost",   // hide | reassertTopmost | ignore
    "widgets": [{
      "widgetId": "meter",     // meter | readout
      "instanceId": "gpu-temp",
      // Bind by address alone — label, unit and meter range come from the catalog.
      "inputs":   { "value": "sensor:gpu.gpu-core.temperature" },
      "settings": { "warnAbove": 75, "criticalAbove": 85 }
    }]
  }],
  "providers": {
    "system": { "enabled": true, "intervalMs": 1000 },
    "sensor": { "enabled": false },
    "http":   { "enabled": true, "sources": {} }
  }
}
```

Monitors are identified by **device path**, not index — indices reorder when displays
are replugged or a GPU driver updates. Run `--diagnostics` to get the path for each
display. Device paths are machine specific; keep them out of any shared config.

Only left and right edges use a vertical card stack; top and bottom lay tiles out in a
single row automatically.

### Available values

`system:` needs no driver and no elevation.

| Address | |
|---|---|
| `system:cpu.load`, `cpu.cores` | via `GetSystemTimes`, no perf counters |
| `system:memory.usedPercent`, `.usedGb`, `.totalGb`, `.availableGb` | |
| `system:net.downMbps`, `.upMbps`, `.downKbps`, `.upKbps`, `.totalRecvGb`, `.totalSentGb` | summed over up, non-loopback NICs |
| `system:disk.<letter>.usedPercent`, `.freeGb`, `.totalGb` | plus `disk.system.*` aliasing the boot volume |
| `system:clock.time`, `.timeSeconds`, `.date`, `.iso` | |
| `system:uptime.seconds`, `.text`, `.appSeconds` | |

`sensor:` needs no driver and no elevation either. Run `--sensors` to list what your
hardware exposes. On the dev machine that is 163 addresses including
`sensor:gpu.gpu-core.temperature`, `.load`, `.clock`, `gpu-memory-used.smalldata`,
`gpu-package.power`, `gpu-fan-1.fan`, and per-core `cpu.cpu-core-N.load`.

`sensor:gpu` aliases the **discrete** card, ranked by VRAM, so it does not silently point
at an integrated GPU. Ring0-only sensors (CPU package temperature, motherboard fan RPM)
are **suppressed rather than shown as 0** when unavailable, and appear in the catalog as
unavailable with a reason — see [ADR 0001](docs/decisions/0001-sensor-driver.md).

**Staleness.** A value that can no longer be refreshed is published with a `stale`
flag and rendered with a STALE badge rather than left as a frozen number the user
would read as live. This is scoped per source, not per provider: one dead HTTP
endpoint marks only its own values stale while the healthy ones keep updating. Values
restored from the disk cache at startup stay stale until a live poll succeeds, so a
cold start with no network never presents last session's numbers as current.
Verified by pointing a source at a refusing port with a seeded cache.

`http:` sources are declared in config and extracted with a JSONPath subset
(`$.current.temperature_2m`). Secrets live in `%AppData%\Cutout\secrets.json` and are
referenced as `${name}`; they are never inlined in config and never sent to widgets.
Responses are cached to disk so a restart does not re-hit every API.

## Architecture

```
src/Cutout.Host/
├── Interop/      Every P/Invoke, LibraryImport source-generated
├── Shell/        AppBar lifecycle, panel window, monitor resolution, fullscreen policy
├── Config/       Schema, validation, hot reload
├── Providers/    Polling, backoff, value store
├── Tray/         Tray icon, lifetime
└── Diagnostics/  Logging, --diagnostics dump
```

Three decisions are recorded in [`docs/decisions/`](docs/decisions/) and each one
changed the plan:

- **[0001](docs/decisions/0001-sensor-driver.md)** — WinRing0 is comprehensively
  blocklisted; LibreHardwareMonitor replaced it with PawnIO, which is Microsoft-signed
  and clean. GPU temperature, load, VRAM, fan RPM and power all work with **no driver
  and no elevation**; only CPU package temperature and motherboard fan RPM need ring0.
- **[0002](docs/decisions/0002-elevation-split.md)** — the UI host never elevates,
  because it renders user-authored JavaScript. Sensors go in a separate service.
- **[0003](docs/decisions/0003-webview2-hosting.md)** — `HTTRANSPARENT` cannot pass
  clicks to another process, so the spec's per-widget hit-testing approach does not
  work. Click-through is a `WS_EX_TRANSPARENT` state machine, and WebView2 must use
  composition hosting rather than the windowed control.

### The flicker guards

Registering an AppBar changes the work area, which fires `ABN_POSCHANGED`, which naive
code handles by repositioning, which changes the work area again. Four guards in
`Shell/AppBarManager.cs`, all mandatory:

1. Cache the last applied rect; skip `ABM_SETPOS` entirely when nothing changed.
2. Debounce work-area handling at 250ms.
3. Never call `ABM_SETPOS` from inside a message handler — post to the dispatcher.
4. A reentrancy flag around every `SHAppBarMessage` call.

`AppBarManager` exposes `PosChangedCount`, `RepositionCount` and `SuppressedCount`;
tray → *Panel diagnostics* shows them. A healthy panel does one reposition at
registration and none afterwards.

## Milestones

| | | |
|---|---|---|
| **M1** | AppBar spike | Done — verified on a 3-monitor mixed-DPI setup (100%/100%/125%), work area reserved on both right and top edges, zero repositions after settle |
| **M2** | Multi-monitor and lifecycle | Done — device-path resolution with hardware-ID fallback, clean `ABM_REMOVE`, panels added/removed/moved via hot reload without restart. Force-killing the process (`Stop-Process -Force`) left **no** shrunk work area: the reservation was gone on the next check without an Explorer restart |
| **M3** | WebView2 host | Done — composition hosting with verified alpha over the desktop, per-instance widget origins, gesture-bound action dispatch, sandbox verified by attack |
| **M4** | Provider pipeline + first widget | Done for the native renderer — pipeline, per-source backoff, staleness, address metadata, and the `system`, `http` and driverless `sensor` providers |
| **M5** | Elevation and driver install | Done — LocalSystem sensor service, demand-start, started unelevated with no UAC prompt after a one-time install |
| **M6** | HTTP provider, hot reload, settings UI | Done — plus first run and startup registration |
| **M7** | Widget packaging and layout | Done — manifest, registry, sandbox, track layout, and browse/install/rescan with rejection reasons in Settings |
| **M8** | Accessibility | Done for the native renderer — tiles read as sentences, verified against the live UI Automation tree. The HTML renderer cannot be made accessible through the managed WebView2 SDK, so a running screen reader keeps the panel on the native one |

## Tests

```powershell
dotnet test tests\Cutout.Tests\Cutout.Tests.csproj
```

154 tests over the logic that fails silently: secret resolution and redaction, gesture
tokens and rect clamping, action-binding schemes, the command-approval gate, address
availability and staleness, AIDA64 shared-memory parsing and reading, spoken tile readings,
config validation, layout variants, monitor resolution, unit formatting, JSONPath and widget
path confinement.

They are chosen for consequence rather than coverage — each asserts a property that was
actually got wrong during development, or a boundary whose failure produces no error. The
suite found a real config-loss bug on its first run.

Three of them have been **mutation-checked**: the code was broken on purpose to confirm the
test notices. The AIDA64 null-terminator handling fails 3 tests when removed, the hub's
staleness path fails 4, and the command-approval gate fails 4 when replaced with `if (false)`.
That habit exists because this codebase has repeatedly produced instruments that could not
detect the bug they were written for — including, twice, a test asserting a property that
nothing else in the app actually consulted.

### Spikes

Some questions cannot be answered by a unit test, and several here were answered wrongly at
first by reasoning about them. Each spike carries a control case that is expected to fail,
and refuses to report a result it cannot have earned.

```powershell
Cutout.exe --spike-visibility 0   # hide/show, geometry, click-through, popover anchoring
Cutout.exe --spike-visibility 1   # the same on a scaled display, where DPI bugs show
Cutout.exe --spike-pointer 1      # which coordinate space SendMouseInput wants
Cutout.exe --spike-widgets        # the sandbox, attacked rather than asserted
```

`--spike-visibility` takes an index over the **non-primary** displays only, so it can never
target the primary. `--spike-pointer` refuses to answer at 100%, where the two coordinate
spaces are the same number and nothing can be distinguished.

### Verified on real hardware

| | |
|---|---|
| Work area reserved | Right edge 360px @100%, top edge 140dip → 175px @125% |
| Zero flicker | 0 `ABN_POSCHANGED`, 1 `ABM_SETPOS` per registration over ~8 min idle |
| Explorer restart | `TaskbarCreated` → re-register → identical rect restored |
| Force kill | No orphaned work area; shell reaps the reservation with no Explorer restart |
| Missing display | Panel parks instead of hijacking the primary; returns when the display does |
| Staleness | Cached HTTP value renders with a STALE badge while live tiles keep updating |
| Secrets | Missing secret fails the source; value never reaches the log |
| Cost | 0.16% CPU, 162 MB, six widgets at 1s |
| Widget click | Synthetic click opens the popover anchored to the tile; foreground window unchanged |

Two bugs this testing caught, both invisible without it: `WM_NCHITTEST` returned
`HTNOWHERE`, which tells Windows the point is in *no part of the window*, so WPF never
received a click and every interactive widget was silently dead — `HTCLIENT` is correct,
and immovability comes from having no caption, not from the hit test. And the popover's
`Deactivated` handler called `Close()` re-entrantly during teardown, throwing on every
dismissal.

### M1 acceptance, current state

| | |
|---|---|
| Maximized windows exclude the band | Verified — work area shrinks by exactly the configured thickness |
| Absent from Alt+Tab and taskbar | `WS_EX_TOOLWINDOW`, `WS_EX_APPWINDOW` cleared |
| Does not take focus | `WS_EX_NOACTIVATE` + `MA_NOACTIVATE` |
| Cannot be moved or resized | Styles stripped, `SC_MOVE`/`SC_SIZE` swallowed, `HTNOWHERE`, `WM_ENTERSIZEMOVE` refused |
| Zero flicker over 30 minutes | Instrumented and clean over a ~8 minute idle run: 0 `ABN_POSCHANGED`, 1 `ABM_SETPOS` per panel registration. **The full 30 minute run has not been performed** |
| Survives resolution / DPI change, replug, Explorer restart, lock, sleep | Handlers implemented for all six; **none exercised yet**. The Explorer restart path (`TaskbarCreated` → re-register) is the cheapest and most valuable to test next |
| Correct at 100%, 150%, 200% DPI | Verified at 100% and 125% on real hardware, including the DIP→physical conversion (140 DIP → 175px at 125%). 150% and 200% untested |

Steady-state cost with 6 widgets at a 1s interval: **0.16% CPU** (measured over a 20s
idle window, 16 logical cores), 162 MB working set. The M4 budget is 1%.

## Requirements

- Windows 10 21H2+ or Windows 11, x64
- .NET 8 desktop runtime
- WebView2 Runtime (for M3; not yet used)
