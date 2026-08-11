# Resumption notes

Written at the end of the build session on 2026-08-11. Read this, then `PLAN.md` §14.

## State

Build green. `dotnet build src\Cutout.Host\Cutout.Host.csproj`. 31 source files.
Config lives at `%AppData%\Cutout\config.json`; delete it to regenerate a default.
Nothing committed — `git init` was run, no commits exist.

Working: AppBar reservation and lifecycle, `system` / `http` / driverless `sensor`
providers, staleness and per-source backoff, the address catalog, four templates,
threshold colouring, clickable widgets with sparkline popovers, and the settings window.

## Start here

**The narrow blocker is gone.** `--spike-transparency` proved on hardware that
`WS_EX_TRANSPARENT` composes with `WS_EX_NOREDIRECTIONBITMAP` (see ADR 0003), so the
click-through state machine is viable on a composition-hosted window and the renderer
plan does not change shape. What remains of A1 is the rest of the host — alpha-0 through
a real visual tree, 125%/150% DPI, `WM_DPICHANGED`, resize during
`AppBarManager.ApplyPosition`, and choosing DispatcherQueue vs raw DComp — which is now
ordinary work rather than a gamble on an unknown.

Reuse `Diagnostics/TransparencySpike.cs` as the harness: it already creates raw HWNDs on
a secondary display, pumps messages, and reports per-configuration results. Extend it
rather than starting over, and **keep a control case in every configuration matrix** —
see the methodology note in ADR 0003 for why that is not optional.


**Sequence position: PLAN.md §14 step 3 (A2b, window abstraction).** Steps 1 and 2 are
partly done — the lifecycle handlers listed under A0 are now verified except the 30-minute
idle run, 150%/200% DPI, and physical monitor replug.

The reason A2b comes before any WebView2 work: `WS_EX_NOREDIRECTIONBITMAP` is only
settable at `CreateWindowEx` and removes the redirection surface WPF renders into. So a
WPF window cannot have it, and a composition-hosted window cannot host the WPF fallback
renderer. "Fall back to native" is therefore a **window swap** — destroy one HWND, create
another, re-run `ABM_REMOVE`/`ABM_NEW` on a different handle mid-session. Every verified
M1/M2 behaviour currently lives on `PanelWindow`, so the shell contract (styles, WndProc
dispatch, AppBar lifecycle, geometry refresh) must be extracted to own *either* window
implementation before the spike code hardens into the real panel. Skipping this is the
rewrite scenario.

## Things that will bite you, learned the hard way here

- **`WM_NCHITTEST` must return `HTCLIENT`, not `HTNOWHERE`.** `HTNOWHERE` tells Windows
  the point is in no part of the window, so no client mouse message is generated and every
  interactive widget is silently dead. Immovability comes from having no `WS_CAPTION` /
  `WS_THICKFRAME` and from swallowing `SC_MOVE`/`SC_SIZE`, not from the hit test.
- **`HTTRANSPARENT` cannot pass clicks to another process.** It only forwards to windows
  *in the same thread*. Cross-process click-through is `WS_EX_LAYERED | WS_EX_TRANSPARENT`,
  which is all-or-nothing per window — hence the cursor-tracked state machine in A4.
- **A popover cannot dismiss on focus loss.** The panel is `WS_EX_NOACTIVATE`, so clicking
  a different widget moves focus nowhere and no `WM_KILLFOCUS` arrives. Worse, WPF raises
  `Deactivated` *during* `Show()` for a window owned by a non-activating owner, so an
  unguarded handler closes the popover before it paints. `PopoverWindow.Dismiss()` guards
  on both activation-happened and a settle delay, and is idempotent because `Deactivated`
  fires again during teardown and a second `Close()` throws.
- **Do not set `Owner` on the popover to the panel.** A `WS_EX_NOACTIVATE` owner prevents
  the owned window from activating properly.
- **LibreHardwareMonitor returns 0, not null, for ring0 sensors it cannot read.** PawnIO
  installed + unelevated process = `ACCESS_DENIED` = a confident 0 °C CPU. `SensorProvider`
  gates on `PawnIo.IsInstalled && IsElevated` and suppresses those sensors, surfacing them
  in the catalog as unavailable with a reason.
- **Rank GPUs by VRAM.** Naive enumeration order puts an integrated Radeon ahead of a
  discrete card, so `sensor:gpu` aliased the wrong device.
- **`System.Drawing` and `System.Windows.Forms` are removed from implicit usings** in the
  csproj because they collide with WPF on `Color`, `FontFamily`, `Point`, `Size`,
  `Application` and `MessageBox`. `Tray/TrayIcon.cs` imports them explicitly.
- WPF has no `FontWeights.SemiLight`; use `FontWeight.FromOpenTypeWeight(350)`.
- A `ScaleTransform` inside `RenderTransform` cannot be a `DataTrigger` target; set the
  whole `RenderTransform` in the setter instead.

## Verification commands

```powershell
# Topology, DPI, work areas, reserved edges, config resolution. Runs alongside a live instance.
.\src\Cutout.Host\bin\Debug\net8.0-windows\Cutout.exe --diagnostics

# Every hardware sensor readable as the current user, with the ring0 story explained.
.\src\Cutout.Host\bin\Debug\net8.0-windows\Cutout.exe --sensors

# No-flicker check: expect one ABM_SETPOS per registration and zero repositions at idle.
Get-Content "$env:APPDATA\Cutout\logs\cutout-*.log" | Select-String "APPBAR|ABN_POSCHANGED"
```

## Testing constraints on this machine — not negotiable

**Never place anything on the primary display (ASUS XG27ACDNG, `\\.\DISPLAY1`, 2560×1440
at 100%).** The user games on it. All panel testing goes on the Philips
(`\\?\DISPLAY#PHLC280#...`, 1080×1920 portrait at 100%, positioned at 2560,-247).

**This includes deleting or renaming `%AppData%\Cutout\config.json`.** `DefaultConfig`
targets the *primary* display, so any test that triggers a fresh first run puts a band on
the ASUS — which happened once, after the constraint was already known. To exercise first
run, seed a config with the Philips device path and `"reserveWorkArea": false` rather than
letting the default generate, or run the first-run path with the panel already pointed at
the Philips. Always restore the saved config immediately afterwards and verify the ASUS
work area is back to full width with `--diagnostics`.

This is why `AppHost.PlaceOnPanelMonitor` exists: WPF's `CenterScreen` centres on the
primary, so the settings and first-run windows would open over whatever is fullscreen on
the user's main screen. Both windows are `WindowStartupLocation="Manual"` and positioned
onto the panel's own monitor. Do not revert that — it is a product behaviour as much as a
courtesy: a settings window for a panel on a secondary display belongs on that display.

Also avoid, or ask first: `taskkill /f /im explorer.exe` (drops the taskbar),
`SetForegroundWindow`, and synthetic clicks — all steal focus from a live session. The
Explorer restart path is already verified and does not need repeating.

## Sensor service — built and protocol-verified, not yet installed

`src\Cutout.SensorService` is a Worker Service that hosts LibreHardwareMonitorLib as
LocalSystem and serves a named pipe. Verified by running it as a console app and driving
the pipe directly: `hello` → ok with `ring0Usable: true`, `enumerate` → 136 sensors,
`readAll` → 120 live values, unknown verb `readMsr` → refused, malformed JSON → clean
error rather than a crash.

The client's server-identity check is also verified by execution: run unelevated, the
pipe is owned by the interactive user rather than LocalSystem, and
`SensorServiceClient.VerifyServerIsSystem` refuses it. That is the anti-squatting
property — an unelevated impostor cannot produce a SYSTEM-owned pipe.

Two bugs this testing caught:
- `PipeSecurity.SetOwner(SYSTEM)` needs `SeRestorePrivilege` and fails at
  `CreateNamedPipe`, not at `SetOwner`, so it cannot be caught locally. The owner is now
  left to default to the creator, which is SYSTEM for a real service and the user for a
  console run — which is precisely the signal the client wants.
- `SensorVerb` needs `JsonStringEnumConverter`. Without it every request deserialised as
  malformed. Ordinals would also be a poor choice for a privilege boundary, since adding
  an enum member would silently change the meaning of existing values.

`SensorServiceProvider` (host side) is **done**. It shares the `sensor:` scheme with the
in-process provider on purpose — the in-process one drops ring0 sensors it cannot read and
this one contributes exactly those, so an address like
`sensor:cpu.core-tctl-tdie.temperature` is identical whether or not the service exists.
Both failure paths are verified by running them: with no service the absence is logged
once and every other tier is unaffected; with an untrusted (user-owned) pipe the client
refuses and says so.

`tools\Install-SensorService.ps1` is **written and validated but never executed**, because
running it needs elevation and would have prompted UAC during the user's game. Validated:
parses clean, the elevation guard fires correctly when unelevated, and the service SDDL
round-trips through `CommonSecurityDescriptor` with the Interactive Users mask at
`0x2009D` — `SERVICE_START` granted, `SERVICE_STOP` and `WRITE_DAC` denied. That is the
property that lets the unelevated panel start the service on demand without a UAC prompt
while not letting a user stop it or rewrite its permissions.

**To finish the sensor tier:** publish, then run the installer elevated once, then confirm
`sensor:cpu.*.temperature` appears in `--sensors` and resolves in the app. Everything
before that step is built and verified.

## Still open

In dependency order, per PLAN §14: A2b window abstraction → A1/A2 composition spike with
the widened exit criteria → A3 input pump + minimal bridge → A4 click-through state machine
→ B1–B5 widget runtime (per-widget origins, host-served CSP, capability manifest) →
§4 gesture-bound action dispatch → D layout engine (track flow with `full`/`compact`
variants) → A5–A7 → F bundled widgets → C3/C4 shell and file providers → E first-run and
on-canvas edit mode → G1+C1 MSI and sensor service together → G2/G3.

Known gaps in existing code, from the architecture review, still unfixed:
- Secrets are loaded once in `HttpProvider`'s constructor; no hot reload.
- `ApplyReloadedConfig` rebuilds a panel on any fingerprint change. The settings thickness
  slider works around this by applying on release, but an in-place geometry path
  (`AppBarManager.UpdateGeometry` exists and is unused by reload) is the real fix.
- No accessibility work at all. A composition-hosted WebView2 has no HWND, so `WM_GETOBJECT`
  must be wired to the controller's automation provider or the panel is invisible to
  Narrator.
