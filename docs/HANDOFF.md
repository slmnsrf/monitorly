# Resumption notes

Updated 2026-08-12. Read this, then `PLAN.md` §14 for anything still open.

## State

Build green, 0 warnings. 157 tests pass. 39 commits on `build/cutout-foundation`.
Config at `%AppData%\Cutout\config.json` — **do not delete it**, see the testing
constraints below.

Running end to end on the Philips: AppBar reservation with the four flicker guards, four
providers (`system`, driverless `sensor`, sensor-service `sensor`, `aida64`), 191 addresses,
six bundled HTML widgets in a composition-hosted WebView2 with real transparency, click-
through state machine, gesture-bound actions, four templates, settings and first-run
windows, MSI and folder distribution, signing script.

```powershell
dotnet build src\Cutout.Host\Cutout.Host.csproj
dotnet test  tests\Cutout.Tests\Cutout.Tests.csproj
.\src\Cutout.Host\bin\Debug\net8.0-windows\Cutout.exe
```

## Verification commands

```powershell
# Topology, DPI, work areas, reserved edges, config resolution. Safe alongside a live instance.
Cutout.exe --diagnostics

# Every hardware sensor readable as the current user, plus the AIDA64 shared-memory tier.
Cutout.exe --sensors

# Does hiding the panel hide the widget band, and does it stay hidden and usable?
# Carries its own control case. The optional index picks among NON-PRIMARY displays,
# so it can never target the primary. Run it at 125% too -- the coordinate-scale
# check only has teeth on a scaled display.
Cutout.exe --spike-visibility 0
Cutout.exe --spike-visibility 1

# Which coordinate space does SendMouseInput want? Refuses to answer at 100%.
Cutout.exe --spike-pointer 1

# Widget sandbox, attacked rather than asserted.
Cutout.exe --spike-widgets

# No-flicker check: one ABM_SETPOS per registration, zero repositions at idle.
Get-Content "$env:APPDATA\Cutout\logs\cutout-*.log" | Select-String "APPBAR|ABN_POSCHANGED"
```

## Testing constraints on this machine — not negotiable

**Never place anything on the primary display (ASUS XG27ACDNG, `\\.\DISPLAY1`, 2560×1440
at 100%).** The user games on it. All panel testing goes on the Philips
(`\\?\DISPLAY#PHLC280#...`, 1080×1920 portrait at 100%, at 2560,-247).

**This includes deleting or renaming `%AppData%\Cutout\config.json`.** `DefaultConfig`
targets the *primary* display, so any test triggering a fresh first run puts a band on the
ASUS — which happened once, after the constraint was already known. To exercise first run,
seed a config with the Philips device path and `"reserveWorkArea": false`. Always restore
the saved config afterwards and verify the ASUS work area with `--diagnostics`.

Spikes that create windows must pick a non-primary monitor and **refuse to run if there
isn't one** — `OverlayVisibilitySpike` does exactly that; copy the pattern.

This is why `AppHost.PlaceOnPanelMonitor` exists: WPF's `CenterScreen` centres on the
primary, so settings and first-run would open over whatever is fullscreen on the user's main
screen. Do not revert it — it is product behaviour as much as courtesy.

Also avoid, or ask first: `taskkill /f /im explorer.exe`, `SetForegroundWindow`, and
synthetic clicks — all steal focus from a live session. Stop the running `Cutout.exe` before
building; it locks the exe.

## The lesson this project keeps re-learning

**An instrument built from a plausible understanding passes and proves nothing.** It has
happened seven times:

1. A spike used the `STATIC` window class, which returns `HTTRANSPARENT` for every message —
   so every configuration passed, *including the control*.
2. A CSP of `script-src 'self'` blocked the inline attack script, so the hostile widget never
   ran and the sandbox looked airtight.
3. The sandbox spike stopped injecting its payload after a refactor and kept reporting success.
4. `SetVisible` short-circuited on a cached flag, so a hide silently did nothing — caught only
   because the spike had a control case that forced the window visible behind its back.
5. A parser fixture written from prose would have tested the parser against that reading.
6. `Aida64Provider` reported the right stale paths and its tests passed, while the hub
   ignored them entirely — a test asserting a property nothing consumed.
7. **The worst one.** `--spike-visibility` passed 13/13 against a widget band that was
   completely invisible to the user. Every check tested a style bit (`IsWindowVisible`) or a
   layout number (reported rects), and an obscured window satisfies all of them perfectly.
   It took a screenshot from the user to find it. The spike now samples actual pixels and
   compares states; nothing else could have caught it.

And the corollary, learned the same evening: **a stand-in that cannot reproduce the failure
is not a stand-in.** The spike's owner window was invisible, so when the check for "does
raising the owner cover the overlay" was finally written, it passed against the bug — an
owner that paints nothing cannot cover anything. The owner is now visible and opaque like
the real panel, and the check fails when the fix is removed.

**Diagnosing a blank or wrong-looking window: walk the z-order first.** Two of the three
theories tried on the blank band were wrong, and both cost a build-and-measure cycle.
`GetTopWindow` + `GetWindow(GW_HWNDNEXT)` filtered to the process, printing rect and
ex-style, answered it immediately and unambiguously.

**Therefore:** every configuration matrix carries a control case that is expected to fail;
every fixture comes from the vendor's own artifact, not from recall; a test asserts the
behaviour a user would notice, not a property some other component is supposed to read; and
after writing a test for a real bug, break the code on purpose and confirm the test fails.

Mutation-checked so far: the AIDA64 null-terminator handling (3 failures on mutation), the
hub's staleness path (4), and the command approval gate (4). Each time, restoring the code
returned the suite to green. A live UI Automation read is the same idea applied to the UI,
and it found two real bugs the markup looked fine for — a bare "°" announced as a degree
sign, and every settings row announcing its own type name.

## Things that will bite you, learned the hard way here

- **`WM_NCHITTEST` must return `HTCLIENT`, not `HTNOWHERE`.** `HTNOWHERE` means "no part of
  the window", so no client mouse message is generated and every interactive widget is
  silently dead. Immovability comes from having no `WS_CAPTION`/`WS_THICKFRAME` and from
  swallowing `SC_MOVE`/`SC_SIZE`.
- **`HTTRANSPARENT` cannot pass clicks to another process.** It only forwards to windows in
  the same thread. Cross-process click-through is `WS_EX_TRANSPARENT`, all-or-nothing per
  window — hence the cursor-polled state machine in `WidgetOverlay`. The usual recipe pairs
  it with `WS_EX_LAYERED`, and every reference will tell you to; do not, on a
  DirectComposition window. See the layered-window entry below.
- **Hiding a window does not hide the windows it owns.** Only *minimising* does. The widget
  overlay is a separate top-level window; `SetPanelVisible` must drive it explicitly.
- **Raising an owner puts it ABOVE the window it owns.** Ownership keeps an owned window on
  top through creation and activation, not through an explicit
  `SetWindowPos(owner, HWND_TOPMOST, …)`. `SWP_NOOWNERZORDER` does not help — it protects
  the owner *of* the window being moved, and the panel has none. This is what made the band
  go blank: the opaque panel covered its own overlay, with every widget still running and
  nothing in the log. `PanelWindow.ReassertTopmost` must re-raise the overlay afterwards,
  and the fullscreen watcher calls it constantly, so this reproduces within minutes on a
  machine where anything goes fullscreen.
- **In composition hosting the host owns `CoreWebView2Controller.IsVisible`.** The browser
  has no window to notice with. Leave it true and a hidden panel still renders and
  composites frames nobody can see.
- **A DirectComposition device is lost silently.** After a GPU reset the visual tree still
  exists, `Commit()` still returns S_OK, and nothing reaches the screen again.
  `CheckDeviceState` is the only way to find out.
- **A layered window is never displayed** until `SetLayeredWindowAttributes` or
  `UpdateLayeredWindow` supplies its content. `WS_EX_LAYERED | WS_EX_TRANSPARENT` is the
  usual click-through recipe, but only `WS_EX_TRANSPARENT` does that work, and
  DirectComposition supplies the alpha the other flag was for.
- **`SWP_SHOWWINDOW` un-hides.** `Follow()` carries it, so any geometry change while hidden
  resurrected the band over a fullscreen game. It is now conditional on intended visibility.
- **`WM_CAPTURECHANGED` (0x0215) is outside `WM_MOUSEFIRST..WM_MOUSEHWHEEL`.** Capture can be
  lost without a button-up; untracked, the held-button flag sticks and click-through freezes
  forever.
- **Never gate a "make sure it is hidden" call on cached state.** The cache records intent;
  it must not authorise the call. A desync turns the hide into a silent no-op.
- **Poll shared memory by re-opening it.** AIDA64 recreates its section on restart, and a
  cached mapping stays valid onto the dead one — never faulting, never updating.
- **A popover cannot dismiss on focus loss.** The panel is `WS_EX_NOACTIVATE`, so no
  `WM_KILLFOCUS` arrives. WPF also raises `Deactivated` *during* `Show()` for a window owned
  by a non-activating owner. `PopoverWindow.Dismiss()` guards on activation-happened plus a
  settle delay, and is idempotent because `Deactivated` fires again during teardown.
- **Do not set `Owner` on the popover.** A `WS_EX_NOACTIVATE` owner stops the owned window
  activating properly.
- **LibreHardwareMonitor returns 0, not null, for ring0 sensors it cannot read.** PawnIO
  installed + unelevated = `ACCESS_DENIED` = a confident 0 °C CPU. Gated on
  `PawnIo.IsInstalled && IsElevated`.
- **Rank GPUs by VRAM.** Naive enumeration puts an integrated Radeon ahead of a discrete card.
- **Parse vendor numbers with `InvariantCulture`.** Under de-DE, `1.22` volts becomes 122.
- **`RemoveRegistryValue` in WiX removes on *install*.** It compiles to the RemoveRegistry
  table. Uninstall-time cleanup needs a custom action conditioned on
  `REMOVE="ALL" AND NOT UPGRADINGPRODUCTCODE`, and impersonated if the value is in HKCU.
- **`REMOVE="ALL"` is also true during a major upgrade's uninstall half.** Guard anything
  destructive with `NOT UPGRADINGPRODUCTCODE`.
- **`System.Drawing` and `System.Windows.Forms` are removed from implicit usings** — they
  collide with WPF on `Color`, `FontFamily`, `Point`, `Size`, `Application`, `MessageBox`.
- WPF has no `FontWeights.SemiLight`; use `FontWeight.FromOpenTypeWeight(350)`.
- A `ScaleTransform` inside `RenderTransform` cannot be a `DataTrigger` target.

## MSI — verified at the table level, never installed

`wix build installer\Cutout.wxs -arch x64 -o dist\Cutout-1.0.0-x64.msi`, against an existing
`dist\Cutout` from an earlier publish rather than a fresh one — that affects which binaries
are harvested, not the authoring, which is what had changed and what was being checked.
Compiling is not the check that matters either; the fix was about what lands in the tables,
so the built package was opened with `WindowsInstaller.Installer` and queried:

| | |
|---|---|
| `RemoveRegistry` | **absent** — this table was the destructive bug, and it is gone from the artifact, not just from the source |
| `CustomAction` type 98 | `RemoveStartupEntry` is immediate + impersonated, which HKCU requires |
| `CustomAction` type 3170 | the two `sc.exe` actions are deferred + no-impersonate, i.e. SYSTEM |
| `InstallExecuteSequence` | all three carry `REMOVE="ALL" AND NOT UPGRADINGPRODUCTCODE`, at 3497–3499, before `RemoveFiles` (3500) |
| `RemoveFile` | shortcut folder removed on uninstall (InstallMode 2) |
| `Upgrade` | both the upgrade and downgrade rows present |

**Never actually installed.** Doing so needs elevation and would put a per-machine product
on the user's box mid-session. Install, upgrade and uninstall behaviour is therefore reasoned
from the tables above, which is strong for the authoring and says nothing about runtime.

## Sensor service — built and protocol-verified, not yet installed

`src\Cutout.SensorService` hosts LibreHardwareMonitorLib as LocalSystem behind a named pipe.
Verified by driving the pipe directly: `hello` → `ring0Usable: true`, `enumerate` → 136
sensors, `readAll` → 120 live values, unknown verb refused, malformed JSON → clean error.
The client's server-identity check is verified by execution: run unelevated, the pipe is
user-owned, and `VerifyServerIsSystem` refuses it — an unelevated impostor cannot produce a
SYSTEM-owned pipe.

`tools\Install-SensorService.ps1` is **written and validated but never executed** — running
it needs elevation and would have prompted UAC during the user's game. Validated: parses
clean, the elevation guard fires, and the SDDL round-trips with the Interactive Users mask at
`0x2009D` (START granted, STOP and WRITE_DAC denied).

**To finish the tier:** publish, run the installer elevated once, confirm
`sensor:cpu.*.temperature` appears in `--sensors`.

## Still open

Genuinely blocked, not deferred:

- **AIDA64 has never been read from AIDA64 itself.** Everything else in that integration is
  verified end to end against `tools\Emulate-Aida64.ps1`, which writes the documented block
  under the documented name — six addresses in the catalog, a bound widget following the
  source live, and the departure path dimming the tile rather than freezing it. See ADR 0004.
  What remains is whether FinalWire's documentation matches what AIDA64 writes. **Five
  minutes for anyone who has it**: enable Shared Memory under Preferences → Hardware
  Monitoring → External Applications, run `--sensors`.
- **HWiNFO deliberately not implemented** — SDK unreachable behind Cloudflare, and its layout
  is a packed struct that fails silently at wrong offsets. ADR 0004 records what would change it.
- **The HTML renderer cannot be made accessible.** The page's automation provider is native-only
  in the managed WebView2 SDK (verified by reflection). Worked around rather than fixed: a
  running screen reader keeps the panel on the fully-accessible native renderer. If a future
  SDK exposes `AutomationProvider`, answering `WM_GETOBJECT` in `WidgetOverlay` is the whole job.
- **Physical monitor replug** is unexercised. The logic is covered — `MonitorResolverTests`
  includes the gone-and-returned case and UID matching — but no cable has been pulled.
- **200% DPI** is unexercised; 100% and 125% are both verified by `--spike-visibility`.

Smaller, and nobody is blocked on them:

- `ApplyReloadedConfig` rebuilds a panel on any fingerprint change; `AppBarManager.UpdateGeometry`
  exists and is unused by the reload path, which is the real fix for thickness changes.
- Secrets are loaded once in `HttpProvider`'s constructor; no hot reload.
- Widget install is a folder drop plus Rescan. There is no gallery or download flow, and
  there should not be one without a signing story.
- Script bindings in a language other than the shell (`script:`) are still unimplemented.
  Shell bindings cover the use case; a second execution surface would need its own gate.
