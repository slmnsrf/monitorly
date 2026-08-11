# Cutout: Full Build Plan (rev 2)

> **This document is the plan, not the state.** It was written before the build and is kept
> as the record of what was decided and why. For what actually exists, what is verified and
> what is still open, read **[HANDOFF.md](HANDOFF.md)** — it is maintained; this is not.
>
> Everything in §14's sequence has been built. The parts of this plan that were *not* built
> as described, and why, are worth knowing:
>
> - **§2 shell/script bindings.** Shell bindings shipped with the per-item review UI this
>   plan required. A separate `script:` execution surface was not built — shell covers the
>   use case, and a second one would need its own gate.
> - **§4 action dispatch.** Built as specified, including the gesture token. The token is
>   bound to `(instanceId, timestamp)`; the `actionSlot` component was dropped as redundant
>   once the id was checked against the manifest separately.
> - **Accessibility** was not in this plan at all and should have been. It is now built for
>   the native renderer; the HTML renderer cannot be made accessible through the managed
>   WebView2 SDK, so a screen reader keeps the panel on the native one. See HANDOFF.

**Status:** Reviewed. Revised against three independent critiques — architecture/reliability,
security/sandboxing, product/UX.
**Baseline:** M1, M2 complete. Native WPF renderer, AppBar, config hot reload, `system`,
`http` and driverless `sensor` providers working. Address metadata layer landed.
**Target:** complete, production-ready app against six criteria — edge cases, reliability,
UI/UX, templates, deep customizability including user code, complete settings.

Rev 2 changes are marked **[A]** architecture review, **[S]** security review, **[U]** UX review.

---

## 0. Settled decisions

- **The UI host never elevates.** It renders user-authored JS. ADR 0002.
- **Sensors are two-tier.** Driverless tier shipped and working unelevated (GPU temp/load/
  VRAM/fan/power, per-core CPU load, memory, storage, network). Ring0 tier (CPU package
  temp, mobo fan RPM) via opt-in LocalSystem service. ADR 0001.
- **Composition hosting, not the windowed WebView2 control.** ADR 0003.
- **Click-through is a `WS_EX_TRANSPARENT` state machine**, not `WM_NCHITTEST`. ADR 0003.
- **The native WPF renderer is permanent**, not scaffolding.
- **[A] The renderer fallback is a window swap, not a control swap.** `WS_EX_NOREDIRECTIONBITMAP`
  is only settable at `CreateWindowEx` and removes the redirection surface WPF renders into.
  A WPF window cannot have it; a composition window cannot host WPF. "Fall back to native"
  therefore means destroy one HWND, create another, and re-run `ABM_REMOVE`/`ABM_NEW` on a
  *different* handle mid-session. **This is the single biggest rewrite risk in the plan.**
- **[A] The popover is native WPF**, not a second WebView2. Zero cold-start latency, no extra
  renderer process, free keyboard and UIA. HTML drill-downs are a later, explicitly budgeted
  addition.
- **[U] Layout is one-dimensional track flow**, not free positioning and not a 2D grid.
  Decided; see §6.

---

## 1. Trust model (rev 2)

| Tier | What | Trust | Enforcement |
|---|---|---|---|
| **Host** | Cutout.exe, sensor service | Full user privilege (service: SYSTEM) | Code review, signed build |
| **Config** | `config.json`, `secrets.json`, shell commands, script bodies, action bindings | Trusted **by policy, not by proof** | See the correction below |
| **Widget** | HTML/CSS/JS under `widgets/<id>/` | **Untrusted** | Host-served responses + CSP header, per-widget origin, capability manifest, clamped layout |

**[S] The critical correction.** Rev 1 called Config "fully trusted" because it is
user-authored. That is an assumption about provenance the system cannot verify. Combined
with unconditional hot reload, it means *anything able to write `config.json` gets code
execution at host trust, silently*, the moment `shell`/`script` exist. Consequences:

- The script engine needs **real confinement regardless of its tier label**. Hostile scripts
  arrive the instant a user pastes a shared config.
- **Imported config quarantines every executable item.** Panels, widgets and layout import
  normally; every `shell` command, `script` body and action binding arrives **disabled**,
  listed in a review UI, enabled per item by explicit user action. Never on first load.

**[S] The widget→action boundary is about gesture, not just provenance.** "A widget can only
invoke actions the user bound in config" is necessary and *insufficient* — it says nothing
about whether the user actually clicked. A widget could fire a bound `deploy` command from a
`setInterval`, unattended. See §4 D1.

---

## 2. Phase A — Renderer

- **A0 [A]. Lifecycle verification debt. Do this first.** Six handlers are implemented and
  unexercised (DPI change, resolution change, replug, Explorer restart, lock, sleep), plus
  the 30-minute flicker run. Phase A rebuilds the window these live on, so verify them now:
  they become the regression suite for the new window rather than latent bugs copied into it.
- **A1. Composition spike.** Raw HWND, `WS_EX_NOREDIRECTIONBITMAP`, visual tree,
  `CoreWebView2CompositionController`, alpha-0 background.
  **[A] Widened exit criteria** — the rev 1 criteria would pass and the phase would still
  fail later:
  - Desktop visible through the page, and a click reaches a page button
  - Correct at **125% and 150% DPI**, and across `WM_DPICHANGED`
  - Controller bounds survive resize during `AppBarManager.ApplyPosition`
  - **`WS_EX_TRANSPARENT` (± `WS_EX_LAYERED`) verified on a `NOREDIRECTIONBITMAP` window** —
    layered semantics depend on the redirection surface that style removes. Load-bearing
    for A4, and genuinely uncertain.
  - **DispatcherQueue vs raw DComp decided.** `Windows.UI.Composition.Compositor` throws on a
    thread without a `DispatcherQueueController`, and WPF's Dispatcher is not one. Raw
    `IDCompositionVisual` via `RootVisualTarget` avoids WinRT entirely.
  - Wheel and touchpad precision scroll assessed (WebView2Feedback #3435)
  - Transparency self-check harness (rev 1's A6, folded in). Cannot sample "a known pixel"
    against an uncontrolled desktop; the workable test is capture-with-panel-hidden vs
    capture-with-alpha-0-page, diffed.
- **A2. Gate.** If alpha fails, spike `WebView2CompositionControl` in an `AllowsTransparency`
  window. If both fail, native renderer stays primary.
- **A2b [A]. Window abstraction. Gates A3–A7 and B.** Extract the shell contract — styles,
  WndProc dispatch, AppBar lifecycle, geometry refresh — so it owns *either* window
  implementation. Every verified M1/M2 behaviour currently lives on the WPF window.
- **A3. Input pump.** `SendMouseInput` with the coordinate contract written down
  (CSS px → client physical px → virtual-screen px, per-monitor DPI). Wheel arrives in screen
  coords. Capture for drags. Cursor via `CursorChanged`.
- **A4. Click-through state machine.** Mandatory — §5 requires clickable widgets.
  - **Single owner of `WS_EX_TRANSPARENT`.** Three writers exist today (config flag, tray
    toggle, future tracker). Design ownership in or the watchdog fights the tray menu.
  - **[A] Poll `GetCursorPos`; treat a low-level hook as an optimisation only.** An unelevated
    `WH_MOUSE_LL` hook receives nothing while an elevated app is foreground.
  - **[A] Never flip to interactive while a button is down** whose press the panel did not
    receive (guards against OLE drag-in becoming an unregistered drop target).
  - **[A] Freeze the tracker while capture is held** or a drag started inside the panel dies
    when the pointer leaves.
  - **[A] On geometry or DPI change, invalidate all rects and fail *transparent*** until fresh
    layout arrives. The fail-safe direction matters (#5668).
  - **[S] Clamp every reported rect to the instance's own grid cell**, and treat
    `setInteractive(true)` as a request the per-instance setting can veto. Otherwise a widget
    claims the whole band — a desktop denial of service — or overlays invisible interactive
    regions on real buttons to harvest clicks.
  - **[A] Touch and stylus are structurally unreachable** under cursor-tracked click-through:
    a tap hit-tests at contact with no prior hover. Document the limitation or design a
    `WM_POINTER` path. Do not discover this from a Surface user.
- **A5. Crash recovery.** Per `ProcessFailedKind`. On TDR the visual tree and GPU process both
  need reattachment, and the click-through machine must **force transparent** for the duration
  — a dead renderer reporting stale interactive rects is #5668 with extra steps.
- **A6 [A]. WebView2 user data folder in `%LocalAppData%\Cutout`.** The default sits beside the
  exe; under Program Files that is unwritable and environment creation fails on a clean
  install. Classic ship-blocker.
- **A7. Popover host.** Native WPF, **owned by the panel window** so `ReassertTopmost` cannot
  reorder the panel above it.
  **[A] Dismissal cannot use focus events**: the panel is `WS_EX_NOACTIVATE`, so clicking a
  different widget moves focus nowhere and the popover never sees `WM_KILLFOCUS`. Use the A4
  cursor tracker for click-outside, plus Escape, plus `ABN_FULLSCREENAPP`, plus topology change.
  **[A] State the honest cost**: opening a popover *does* deactivate the user's app. Inherent
  and acceptable — return focus on dismiss.

---

## 3. Phase B — Widget runtime

- **B1. Manifest v1**, including `actions` from the start (adding later is a v2 migration).
  **[S] Manifest actions declare `{id, label, icon}` only.** Binding an id to shell/script/URL
  is Config tier and exists solely in `config.json`. If those ever share a namespace,
  "install a widget from the internet" becomes arbitrary command execution on first click.
- **B2. Runtime API** — `onData`, `onStale`, `settings`, `onSettingsChange`, `onThemeChange`,
  `reportLayout`, `setInteractive`, `invokeAction(id, token)`, `log`.
  **[A] A minimal subset (`onData`, `reportLayout`, `setInteractive`) moves into Phase A**, so
  A4 is built against its real input rather than stubs.
- **B3. Transport.** Changed values only, batched per frame.
- **B4. Isolation — rev 2 is materially stronger [S]:**
  - **Each widget instance gets a unique virtual host** (`w-<instanceId>.invalid`). Widgets
    become cross-origin to each other, so same-origin policy isolates DOM/JS — and because
    site isolation is on by default, distinct origins land in **separate renderer processes**
    for free. One environment, N origins; not N environments (each costs ~100 MB+).
  - **Serve every widget response through the host** so a `Content-Security-Policy` *response
    header* is authoritative. A `<meta>` CSP the widget author writes is worthless as a host
    control — they can simply omit it.
  - CSP: `default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src
    'self' data:; font-src 'self'; connect-src 'none'; frame-src 'none'; object-src 'none';
    base-uri 'none'; form-action 'none'`. `connect-src 'none'` is what actually kills
    fetch/XHR/EventSource/WebSocket — **not** `WebResourceRequested`, which is defence in
    depth and does not reliably cover the WS upgrade.
  - `NavigationStarting` cancels off-origin navigation; `NewWindowRequested` denies;
    WebRTC disabled via `AdditionalBrowserArguments`; **refuse to serve worker/service-worker
    script responses** — `SetVirtualHostNameToFolderMapping` explicitly does **not** apply to
    service workers.
  - **Reject widget folders containing reparse points.** The mapping is a filesystem-backed
    file server; a junction inside a widget folder pointing at `secrets.json` would serve it
    under the widget origin.
  - **Derive the mapped folder only from the enumerated directory.** `manifest.id` is compared
    to it, never used to build it.
- **B5. Capability model [S].** Deny by default; host-enforced; enumerated
  (`interactive`, `actions: [ids]`, `assets: [globs]`). Deliberately **no** network, filesystem,
  shell or clipboard capability on offer to Widget tier. First-run consent listing requested
  capabilities in plain language; a manifest update widening capabilities re-prompts. A
  capability with no enforcement point is theatre and does not get listed.

---

## 4. Action dispatch [S] — the design that makes untrusted widgets safe

**D1. Host-authoritative, gesture-bound.** The host owns the input pump, so it knows the
coordinate and timestamp of every click it injected.

1. Host injects a real click and resolves which instance's **host-computed** rect contains it.
2. Host mints a **single-use, short-TTL token** bound to `(instanceId, actionSlot, timestamp)`.
3. The widget may send **only an action id plus the token** — never a command, URL or script.
4. Host verifies the token is live, unconsumed and matches the instance; looks the id up in
   **config for that instance**; executes the config-defined binding; consumes the token.
5. No binding → nothing happens.

This makes timer-driven firing impossible (no token without a host-injected click) and
manifest-smuggled commands impossible (the command exists only in config).

**D3. Constrain URL actions.** `http`/`https` only. Reject `file:`, UNC, and custom protocol
handlers (`ms-msdt:`, `search-ms:`, `javascript:`). An unconstrained URL action is an
arbitrary-protocol-handler primitive.

**D5. Validate instance settings against the manifest** — type, min/max, enum; drop unknown
keys; no manifest field may influence any config key outside that instance's `settings` object.

---

## 5. Phase C — Providers

- **C2. Driverless sensors — DONE.** Shipped and verified unelevated.
- **C3. `shell`.** stdout capture, hard timeout, working dir, env, exit code. Never string
  concatenation from widget input.
- **C4. `file`.** Watch and read, same debounce discipline as config.
- **C5. `script` — [A] deferred, [S] hardened when it lands.** Reserve the `script:` scheme so
  it is additive. When built: Jint, **zero CLR objects exposed** (one exposed object is a full
  escape via `GetType().Assembly`), explicit **recursion-depth cap** (`StackOverflowException`
  is uncatchable and kills the process — statement limits do not stop it), dedicated worker
  thread with a wall-clock kill, pinned version.
- **C1. Sensor service — [A] co-scheduled with G1**, because SD provisioning and install
  ordering *are* installer work.
  - **Pipe SDDL:** `O:SY G:SY D:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;0x12019B;;;IU)` — interactive
    users get read/write **without** `FILE_CREATE_PIPE_INSTANCE`. No `NU` ACE; named pipes are
    remotely reachable by default.
  - **`FILE_FLAG_FIRST_PIPE_INSTANCE`** on the service side: if the name exists, an impostor
    holds it — log and refuse rather than coexist.
  - **[S] Authenticate the *server*, not the client.** The dangerous direction is a fake
    server feeding the UI spoofed data. Client verifies the server process SID is
    `S-1-5-18` before trusting a byte, and connects with `SECURITY_IDENTIFICATION` QoS.
    Verifying "the client is really Cutout.exe" is TOCTOU-racy, bypassable by same-user code,
    and protects no privilege — the *user* is the boundary, enforced by the ACL. Do not build it.
  - **Closed verb enumeration.** `hello`, `enumerate`, `read {opaque serverAssignedId}`,
    `subscribe`. **No verb may accept an MSR address, port, or module path**, and none may
    trigger a rescan that reloads Pawn modules on client demand. Otherwise the service hands
    any interactive user a ring0 read — exactly what the elevation split exists to prevent.
    Add a test asserting the verb set contains no address- or path-bearing parameter.
  - Demand-start, idle-stop, SCM recovery, plus an **internal poll watchdog**: LHM can hang
    inside SuperIO/SMBus reads, which presents as permanent staleness behind a healthy service.
  - **Version skew is the steady state**, not an edge: the updater is unelevated, the service
    binary needs elevation to replace. Real handshake, compatibility floor, actionable
    "service update requires admin" state.
- **C6. Supervision.** Per-source backoff and staleness — **done**. Circuit breaker and health
  view remain.

---

## 6. Phase D — Layout [U]: one-dimensional track flow, decided

Free positioning is wrong: a band that changes thickness, edge, monitor and DPI has no stable
coordinate space, so every absolute layout silently breaks on the first geometry change. That
is Rainmeter's disease and must not be imported.

- Widgets **flow along the main axis in order**; the cross axis fills. Changing edge rotates
  the axis and the same order re-flows — the only model where "move the panel from right to
  top" needs zero user rework.
- Sizes are **abstract modules in DIP**, never pixels. Thick bands may open a second track.
- **Widgets declare presentation variants (`full`, `compact`) in the manifest**; the layout
  picks what fits the cross axis. This is what makes one layout genuinely work on a 360px rail
  and a 140px strip — and it is also what makes templates more than recolours.
- **Overflow is priority-based compaction, not scrolling.** Hidden information on an
  always-visible surface is a contradiction. full → compact → collapsed into a "+N" chip whose
  click opens the overflow in the popover. (Scroll also may not reach composition controllers
  from touchpads — see A1.)
- **Escape hatch:** a `canvas` widget occupying N modules inside which the author's HTML does
  whatever it wants. Free positioning *inside* a widget, flow *between* widgets.

---

## 7. Phase E — Settings [U]: reorganised around tasks

Rev 1's E1–E7 was the architecture diagram with screens bolted on. Users do not think in
providers, addresses or manifests.

**The biggest miss: the panel itself is the best settings surface.** Add an **edit mode** —
the band shows its grid, widgets get drag handles and a gear, empty slots show "+".
Manipulating an abstract picture of the panel in another window while the real panel sits
right there is exactly what makes desktop tools feel unfinished.

Settings window, five sections:

1. **Panels** — monitor picker drawn as real topology, edge, thickness with live preview,
   reserve/float, fullscreen policy, background.
   **[A] Needs an in-place geometry path**: `ApplyReloadedConfig` currently tears down and
   rebuilds on any change, so a thickness slider would churn the AppBar every tick.
2. **Widgets** — gallery with rendered previews; per-instance settings auto-generated from
   manifests. Explicitly the fallback for what edit mode does better.
3. **Data** — sources with inline health and interval; HTTP editor with JSONPath tester and
   response preview (**[S] showing the *template*, never the resolved request — never render
   a substituted URL or `Authorization` header**). The address browser lives here as the power
   tab, and **shows unavailable addresses greyed with the reason and the fix**, making it the
   tier-2 upsell surface rather than a silent gap.
4. **Appearance** — template picker with live previews; theme tokens and per-panel CSS behind
   progressive disclosure, against a **documented, stable class/token contract** so user CSS
   survives updates.
5. **System** — startup, updates, hotkeys, sensor service install, profiles, import/export
   (**with executable-item quarantine**, §1), diagnostics, and the "why is my panel not
   showing" troubleshooter.

**Address metadata — DONE.** Providers describe every address with display name, category,
kind, unit and natural range, including unavailable ones with reasons. Binding
`sensor:gpu.gpu-core.temperature` now auto-fills "GPU Core", "°C" and 20–95 instead of four
blank fields. This was the review's highest-leverage recommendation and it is landed.

---

## 8. First run [U]

The current silent work-area grab reads as malware. **The "get it" moment is watching a
maximized window snap around the band** — the one thing Rainmeter and Zebar cannot do. Engineer
it rather than hope for it.

1. Band slides in (200ms, eased), already populated — **including GPU temp**, since the
   driverless tier now makes that work with zero configuration.
2. A setup card opens in the popover window, **maximized, so the user watches it stop at the
   band edge**: "Cutout reserved this strip. Windows maximize around it — this one just did."
3. Three live controls: monitor/edge picker, thickness slider, template thumbnails. Two
   buttons: **Keep it** and **Remove the band** (full undo — already verified to work).
4. "Cutout lives in your tray. Click any widget for more."
5. **Default thickness resolution-relative**, `min(360, 20% of width)`. 360px on a 1366-wide
   laptop is theft.

---

## 9. Interaction [U]

**Left-click opens the widget's popover, whose primary content is the drill-down** — history,
per-core grid, per-NIC table — with quick actions beneath and an overflow menu for built-ins.
Right-click goes straight to the menu. One rule: *click a widget, get more of that widget.*
A menu-first click punishes the 90% case (curiosity) to serve the 10% case (configuration).

Taxonomy by **behaviour**, not authorship: **inspect**, **command**, **toggle**, **navigate**.
Authorship is the orthogonal, security-relevant axis: **widget-authored action labels render in
host chrome and must be visually distinguishable from host actions**, or a widget titles its
action "Open settings" and phishes a click.

Discoverability, three layers: cursor changes to a pointer over interactive widgets (A3 already
plumbs `CursorChanged`); a ~150ms dwell fades in a border brighten and a "…" glyph; the
first-run card says so.

Visual language for a surface in peripheral vision — silent at rest, unmistakable when active:
rest nothing; hover 150ms delayed 120ms fade (the delay stops the panel shimmering as the
cursor transits to the desktop); **press instant (<1 frame)** — the window never activates, so
the widget's own pressed state is the *only* confirmation the click landed.
**Hover visuals derive from host-confirmed hover, never CSS `:hover` alone**, so the affordance
and the `WS_EX_TRANSPARENT` state share one source of truth and "highlights but swallows
clicks" is impossible by construction.

---

## 10. Templates [U]

**Theme** = token values, a live binding; switching recolours and never touches layout.
**Template** = theme + designed default layout per orientation + default widget selection +
per-widget variants + background treatment + motion identity; applied once, then the user owns
the result.

Four: **Fluent** (default — Segoe UI Variable, Mica-adjacent, system accent, follows light/dark;
Cutout draws a permanent band next to the taskbar and looking native there is the difference
between "part of my system" and "a mod I installed"), **Instrument**, **Terminal**, **Ambient**.
Rev 1's "Card" folds into Fluent as its soft variant.

What makes a template not a recolour, in order: **per-template widget variants** (the meter is
`[▓▓▓░░]` in Terminal, a hairline arc in Instrument, absent in Ambient where the number *is*
the display) — which requires the manifest variant mechanism from §6, without which "genuinely
distinct" is unreachable; then deliberate default layout; typography with intent; motion
identity; and the band's relationship to the desktop edge.

---

## 11. Customizability ladder [U]

Rev 1 had a solid ground floor and a good top floor with a cliff between. The rungs:

1. **Pick** — template, accent, manifest-generated settings. *Planned.*
2. **Arrange** — drag/reorder on-canvas. *Moved into edit mode.*
3. **Bind** — the metadata picker. *Metadata done; picker pending.*
4. **Compose — missing, and the most important.** A no-code custom readout: pick an address,
   pick a presentation (number/meter/sparkline/gauge), label auto-filled from metadata.
   **The generic bundled widgets *are* the no-code composer** — that is a design goal for the
   widget set, not an accident.
5. **Format and thresholds — missing.** Format strings (`{value:0.0} GB free`) and per-widget
   threshold bands mapped to theme tokens ("red above 85°"). Conditional colour is the most
   requested customization in every monitoring tool ever shipped; requiring JavaScript for it
   is a product failure.
6. **Expressions** — surface `script:` behind an "fx" affordance in the picker with a live
   result, rather than raw JSON only.
7. **CSS** — per-panel and per-widget, against the documented token contract.
8. **Code** — full widgets, plus a **widget dev mode**: folder watch with hot reload,
   `cutout.log` surfaced in a console, and a sample-data harness that replays values without
   live sensors. Zebar's authoring DX is its whole appeal; ours is currently zero.

---

## 12. Scenes [U] — the differentiating idea

A **scene** is a named panel state (layout + template + thickness + behaviour) bound to a system
condition. Game enters fullscreen → dense GPU HUD. On battery → power-focused, dimmed, slower
polling. Screen sharing → minimal, sensitive widgets hidden. Manual switch from tray or hotkey;
conditions later.

Both ingredients already exist: `FullscreenWatcher` watches foreground state today, and config
application is already hot. Nothing in the architecture changes — scenes are config selection.
It exploits the product's unique posture (permanently present) in a way a static skin cannot,
and it turns the driverless GPU tier into the headline demo.

Runner-up worth stealing: a **local push endpoint**, `POST localhost:<port>/value/{address}`,
letting any script or build job light up a widget. Inverts the HTTP provider, fits the trust
model exactly (data in, nothing out).

---

## 13. Edge cases

Rev 1's list stands, with these corrections and additions.

**[A] Mis-analysed in rev 1:**
- **UIPI and z-order — rev 1 was wrong.** Z-order is not integrity-gated; an unelevated
  `HWND_TOPMOST` window sits above elevated non-topmost windows routinely. Where UIPI actually
  bites: **low-level hook filtering while an elevated app is foreground** (breaks the A4
  tracker — hence polling) and the popover's `SetForegroundWindow` after UAC.
- **Mirrored displays are backwards.** Clone mode is one source (one `HMONITOR`) with multiple
  targets, not one path with two logical monitors. The real hazard is that which target's
  device path the monitor reports is unstable, so resolution may miss on the saved path when
  duplication toggles.
- **"All monitors gone" on RDP rarely happens literally.** The session retains a pseudo-display;
  on reconnect, monitors are RDP indirect displays with *different device paths*. The real
  failure is "no path resolves." Handler: hide panels whose monitor is unresolvable, subscribe
  WTS session notifications, re-resolve on reconnect, expect different DPI.

**[A] Missing from rev 1:**
- Autohide-taskbar unhide strip stolen by an interactive widget region on the same edge — the
  taskbar can then never unhide.
- App started before Explorer (Run-key autostart race): `ABM_NEW` with no shell.
- **Two-party AppBar oscillation** with a competing same-edge AppBar: guard 1 stops self-loops,
  not ping-pong. Needs a convergence rule (same alternating rect N times → yield).
- Docked Magnifier / on-screen keyboard as legitimate work-area consumers.
- `WM_QUERYENDSESSION` / Restart Manager: logoff and MSI-driven update-in-place.
- **Pause on lock and display-off.** An always-on panel polling and decoding video all night is
  a battery and thermals bug. `WTSRegisterSessionNotification` + `GUID_CONSOLE_DISPLAY_STATE`.
- GPU driver update mid-session invalidates the WebView2 GPU process *and* NVAPI/ADLX handles —
  LHM needs re-init, not backoff.
- `WEBVIEW2_DEFAULT_BACKGROUND_COLOR` is process-wide and leaks to the settings and popover
  instances; use the per-controller property.
- `NewBrowserVersionAvailable` — the evergreen runtime updating under a running app.
- **Accessibility.** A composition-hosted WebView2 has no HWND; without wiring `WM_GETOBJECT`
  to the controller's automation provider, the entire panel is invisible to Narrator and UIA.
  Rev 1 did not mention accessibility at all.

**[A] Existing-code gaps — status:**
- Config deleted while running regenerated defaults over the user's config — **FIXED**.
- Secrets `${...}` passthrough and case-mismatch leak — **FIXED and verified**.
- Panel whose monitor is absent at startup is skipped and never retried — **open**.
- `ApplyReloadedConfig` rebuilds on any change, blocking live geometry preview — **open**.
- Secrets loaded once in the constructor, no hot reload — **open**.

---

## 14. Sequence

1. **A0** — lifecycle verification debt; fix the skipped-panel-never-retried gap.
2. **A1–A2** — spike and gate, widened criteria.
3. **A2b** — window abstraction. Gates everything after.
4. **A3 + minimal bridge** — with the coordinate contract written down.
5. **A4** — state machine, watchdog, single style owner, clamped rects.
6. **B1–B5** — manifest with `actions`, per-widget origins, host-served CSP, capabilities.
7. **§4** — gesture-bound dispatch.
8. **D1–D4** — layout.
9. **A5–A7** — recovery, UDF, popover.
10. **F** — tokens, four templates, six widgets.
11. **C3, C4, C6** — shell, file, supervision.
12. **E** — settings, edit mode, first run.
13. **G1 + C1 together** — MSI (MSIX cannot run the PawnIO installer and constrains services),
    service, PawnIO ordering.
14. **G2 notify-only, G3.**

**[A] Rev 1's claim that "nothing else is blocked by Phase A" was false** — B and F3 are
renderer-coupled. Only C, E and G are genuinely independent, which is what may be parallelised.

---

## 15. Cut list [A]

- Popover as a second WebView2 → native WPF.
- `script` provider → deferred; reserve the scheme.
- Ten bundled widgets → six (gauge, meter, sparkline, text, clock, disk/net). Media and weather
  drag in real integration surface.
- Video backgrounds → an always-on decode loop in a monitoring panel is a power bug shipped as
  a feature. Solid/gradient/image for v1.
- Update download-and-apply → check-and-notify; the MSI is the applier.

**Not cut:** the address browser, the native renderer's permanence, and the token system (F1) —
the token system is the architecture even where template count is reduced.
