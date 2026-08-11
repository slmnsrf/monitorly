# ADR 0003: WebView2 hosting mode and the click-through model

**Status:** Accepted (decides M3 before M3 is built)
**Date:** 2026-08-11
**Spec reference:** §4 (click-through row), M3 acceptance criteria.

## Context

The panel must satisfy three requirements simultaneously:

1. **Transparent background** — widgets composite with per-pixel alpha over the desktop.
2. **Per-widget click-through** — regions covered only by non-interactive widgets pass
   clicks to the window underneath; interactive widgets receive theirs.
3. **Never activates** — `WS_EX_NOACTIVATE`, `MA_NOACTIVATE` from `WM_MOUSEACTIVATE`.

The spec (§103) proposed satisfying (2) by hit testing widget bounds in `WM_NCHITTEST`
and returning `HTTRANSPARENT` for non-interactive regions. **That approach does not
work, for two independent reasons.** This ADR records both, because the second one
invalidates an assumption that appeared in our own early analysis too.

## Findings

Verified 2026-08-11 against Microsoft documentation and the WebView2 samples.

**Reason 1: the windowed WebView2 control interposes child HWNDs.** The WPF
`WebView2` control is an `HwndHost`. Hit testing reaches child windows before the
parent's `WM_NCHITTEST` handler, so a parent-level hit test never fires for regions
the control covers. Separately, WPF's `AllowsTransparency=true` uses
`UpdateLayeredWindow`, and `HwndHost` does not support layering — so windowed
WebView2 inside a transparent WPF window is broken independently of hit testing.
(WebView2Feedback #997 confirms, open and "tracked" since 2021.)

**Reason 2, the important one: `HTTRANSPARENT` cannot pass clicks to another process.**
The `WM_NCHITTEST` documentation is explicit that `HTTRANSPARENT` forwards the message
to underlying windows **in the same thread**. The window beneath our panel belongs to
Explorer or another application, in another process. No arrangement of `WM_NCHITTEST`
return values produces cross-process click-through.

Cross-process click-through has exactly three supported mechanisms:

- `WS_EX_LAYERED | WS_EX_TRANSPARENT` — the window's shape is ignored for hit
  testing and mouse events go to whatever is underneath. All-or-nothing per window.
- `SetWindowRgn` — the window does not exist outside the region. Rectangular only.
- Layered-window per-pixel hit testing — colour-keyed or zero-alpha pixels let mouse
  messages through.

**Composition hosting is available on stable.** `Microsoft.Web.WebView2` 1.0.4129.50
(2026-08-03) exposes `CreateCoreWebView2CompositionControllerAsync`, `RootVisualTarget`
(accepting `IDCompositionVisual` or `Windows.UI.Composition.ContainerVisual`),
`SendMouseInput`, `SendPointerInput`, `Cursor`/`SystemCursorId`/`CursorChanged`. No
prerelease required. Microsoft's own sample uses `Windows.UI.Composition` with
`ICompositorDesktopInterop::CreateDesktopWindowTarget`, not raw DirectComposition.

**Transparency in windowed mode is not simply absent** — `DefaultBackgroundColor`
accepts alpha 0 — but it reveals the *hosting app's* content behind the WebView2
within the same window, not the desktop. It does not meet requirement 1.

**Keyboard input cannot work while the window never activates.** There is no
keyboard-injection API; keyboard reaches the browser only through real Win32 focus.
`WS_EX_NOACTIVATE` blocks click-activation but still permits programmatic
`SetForegroundWindow`, so a future text-entry widget can temporarily opt into focus
and drop it again. v1 is read-only, so this is not blocking.

## Decision

**Use composition (visual) hosting.** The windowed control cannot deliver requirement 1
at all, so this is forced rather than chosen.

**Implement click-through as a `WS_EX_TRANSPARENT` state machine, not as hit testing.**
Widget rects flow up from the renderer via `postMessage`; a cursor tracker
(low-level mouse hook or a modest-frequency `GetCursorPos` poll) adds and removes
`WS_EX_TRANSPARENT` as the pointer crosses interactive regions. This is the same
pattern Electron exposes as `setIgnoreMouseEvents({forward: true})`.

**For v1, leave `WS_EX_LAYERED | WS_EX_TRANSPARENT` set permanently.** The panel is
read-only display, so the whole band is click-through and no state machine is needed.
The toggling machinery arrives with the first interactive widget.

**Note on §6 of the spec:** per-widget click-through requires widget rects to flow
*up* from the page, and §7 promises widgets a `stale: true` flag. Neither appears in
§6's runtime API, which is push-down only (`onData`, `settings`, `onSettingsChange`,
`onThemeChange`). The widget contract needs an upward channel and a staleness field
before M3.

## Verified 2026-08-11: the styles compose

The open question — whether `WS_EX_TRANSPARENT` still behaves on a
`WS_EX_NOREDIRECTIONBITMAP` window, given that layered-window semantics are defined in
terms of the redirection surface that style removes — is now answered empirically by
`--spike-transparency` (`Diagnostics/TransparencySpike.cs`), run on real hardware.

| Ex-styles | Hit test at centre | Click-through |
|---|---|---|
| `TOPMOST\|NOACTIVATE` (control) | the probe window | **no** |
| `LAYERED\|TRANSPARENT` | the window beneath | yes |
| `NOREDIRECTIONBITMAP` alone (control) | the probe window | **no** |
| `NOREDIRECTIONBITMAP\|LAYERED\|TRANSPARENT` | the window beneath | **yes** |

Every requested ex-style was applied identically, and both controls correctly refused to
pass clicks. **The A4 click-through state machine can therefore be built on a
composition-hosted window**, and the renderer plan does not change shape.

Two methodology notes, because the spike produced a false positive twice before it
produced a fact:

1. The first run used the predefined `STATIC` class. Its window procedure returns
   `HTTRANSPARENT` from `WM_NCHITTEST`, so `WindowFromPoint` skipped it regardless of
   ex-styles and *every* row reported click-through — including the baseline, which is
   impossible. `BUTTON` hit-tests normally and makes the control fail as a control must.
2. Probe windows need their messages pumped before they are fully realised; a bare
   `ShowWindow` plus `Thread.Sleep` is not enough.

The lesson generalises: a spike whose control case passes is not evidence, it is a broken
instrument. This one was only trustworthy once the two negative rows came back negative.

## Verified 2026-08-11: rendering works too — A1 passes

`--spike-composition` (`Diagnostics/CompositionSpike.cs`) builds the real thing: a raw
`WS_EX_NOREDIRECTIONBITMAP` window, a DirectComposition device and visual bound to
`CoreWebView2CompositionController.RootVisualTarget`, `DefaultBackgroundColor` at
`argb(0,0,0,0)`, and an HTML page navigated into it.

Result on hardware:

- Composition host initialised against runtime 151.0.4129.72; navigation completed
- Pixel inside the page's opaque card: `#0B0E14` — exactly its CSS colour, so the page
  rendered through the composition visual
- Pixel in the page's transparent area: `#505239` — the desktop behind the window, not
  black, so **alpha-0 genuinely composites over the desktop**
- A `rgba(76,154,255,0.35)` panel showed the desktop through it, so this is per-pixel
  alpha compositing rather than binary transparency

The window used the predefined `BUTTON` class deliberately: a button paints itself via
GDI, and with no redirection surface that painting has nowhere to go. Anything visible
therefore came from the composition visual and nothing else.

**The DispatcherQueue question is settled by avoidance.** Raw DirectComposition is used
rather than `Windows.UI.Composition`, because a WinRT `Compositor` throws without a
`DispatcherQueueController` on the calling thread and WPF's `Dispatcher` is not one.
`RootVisualTarget` accepts an `IDCompositionVisual` directly, so nothing is given up.

**Still unverified**, and now ordinary work rather than an unknown: behaviour at 125%/150%
DPI, `WM_DPICHANGED`, and resize during `AppBarManager.ApplyPosition`.

## Current implementation status

`Shell/PanelWindow.xaml.cs` already applies `WS_EX_LAYERED | WS_EX_TRANSPARENT` when
`clickThrough` is configured — that is the mechanism that actually works. The
`WM_NCHITTEST` handler returns `HTNOWHERE` to make the panel immovable, which is a
separate and valid use of that message; its `HTTRANSPARENT` branch is cosmetic
alongside the style bits.

The window is currently opaque WPF with a native fallback renderer. Composition
hosting has not been built yet.

## Ranked alternatives considered

| Approach | Transparency | Per-region click-through | Never activates | Verdict |
|---|---|---|---|---|
| **Composition hosting + `WS_EX_TRANSPARENT` toggling** | Yes | Yes, via cursor tracking | Yes — no browser HWND exists to steal focus | **Chosen** |
| WPF `AllowsTransparency` + `WebView2CompositionControl` | Probably — renders into a WPF `Image` via `GraphicsCaptureSession`; **alpha survival unverified** | Free if alpha survives | Yes | Worth a one-day spike first; capture path costs framerate and continuous GPU for an always-on panel |
| One HWND per widget | Yes | Yes, statically | Yes | N × WebView2 instances; layout gymnastics |
| Windowed + `SetWindowRgn` | Rectangular only — no rounded corners, shadows or band background | Yes, deterministic | **No** — child HWND steals focus | Rejected |
| Windowed + `LWA_COLORKEY` | Binary, fringing | Per-pixel | No | Rejected |

## Landmines to watch

- **#1004** (open since 2021) — WebView2 will not provide per-pixel click-through;
  whatever we ship is our own machinery.
- **#5481** (closed) — runtime 145.x silently broke alpha-0 backgrounds for every
  overlay app for a release cycle. The evergreen runtime can regress transparency
  with no change on our side. Add a startup self-check; `--diagnostics` already
  records the runtime build for this reason.
- **#5668** (open) — transparent WebView2 windows that still swallow all mouse input.
  This is precisely what a desynced `WS_EX_TRANSPARENT` state machine looks like.
  Treat "transparent but not click-through" as a first-class failure state.
- **#4945** (open) — `backdrop-filter` and similar misrender over transparent
  backgrounds. Constrains what widget authors can use.
- **#3435** — touchpad precision-scroll gestures do not reach composition controllers
  via `SendMouseInput` wheel events. A right-edge panel will meet a lot of touchpads.

## Sources

- learn.microsoft.com — `CoreWebView2CompositionController` and members,
  `CreateCoreWebView2CompositionControllerAsync`, `DefaultBackgroundColor`,
  windowed vs visual hosting, `WM_NCHITTEST`, Window Features, Extended Window Styles,
  WPF "Troubleshooting Hybrid Applications" (`HwndHost` layering limitation)
- github.com/MicrosoftEdge/WebView2Samples — `WebView2SampleWinComp`
- nuget.org/packages/Microsoft.Web.WebView2 — 1.0.4129.50, 2026-08-03
- WebView2Feedback issues #997, #1004, #3435, #4945, #5481, #5668
