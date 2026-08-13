using System.Windows.Interop;
using System.Windows.Threading;
using Cutout.Config;
using Cutout.Diagnostics;
using Cutout.Interop;
using Cutout.Providers;
using Cutout.Widgets;

namespace Cutout.Shell;

/// <summary>
/// The composition-hosted widget renderer, as a window that tracks the panel, plus the
/// click-through state machine that makes its widgets clickable.
///
/// It is a separate top-level window rather than part of <see cref="PanelWindow"/> because
/// the two are mutually exclusive at the Win32 level: composition hosting requires
/// <c>WS_EX_NOREDIRECTIONBITMAP</c>, which removes the redirection surface WPF renders
/// into (ADR 0003). Splitting them also protects everything already verified — the panel
/// keeps the AppBar registration, flicker guards and lifecycle handling that were tested
/// against real hardware, and the overlay only has to follow its geometry.
/// </summary>
public sealed class WidgetOverlay : IAsyncDisposable
{
    /// <summary>
    /// Cursor poll interval. Polling rather than a low-level mouse hook because
    /// <c>WH_MOUSE_LL</c> receives nothing while an elevated application is foreground —
    /// so a hook would silently stop working exactly when a user is in an admin tool.
    /// </summary>
    private static readonly TimeSpan CursorPoll = TimeSpan.FromMilliseconds(60);

    private readonly PanelConfig _config;
    private readonly WidgetRegistry _registry;
    private readonly string _appDataDir;
    private readonly Dispatcher _dispatcher;

    private HwndSource? _source;
    private WidgetPanelHost? _host;
    private DispatcherTimer? _cursorTimer;

    private nint _hwnd;
    private bool _clickThrough = true;
    private bool _visible = true;

    /// <summary>Bitmask of buttons currently held: 1 left, 2 right, 4 middle.</summary>
    private int _buttonsDown;

    /// <summary>
    /// Bumped by every geometry change, and copied into <see cref="_rectsVersion"/> when
    /// the shell reports fresh rects. Stale iff they differ.
    ///
    /// This replaces a 250ms timer that cleared a stale flag whether or not a report had
    /// arrived. The timer was wrong in both directions: two moves in quick succession let
    /// the first timer declare the second one's rects fresh, and a wedged renderer that
    /// never reported again was treated as up to date. A counter cannot do either, and it
    /// fails in the safe direction — an overlay that stays click-through — rather than
    /// silently swallowing clicks aimed at the desktop.
    /// </summary>
    private int _geometryVersion;
    private int _rectsVersion;

    /// <summary>
    /// The last rectangle <see cref="Follow"/> was given, so it can tell a move from a
    /// resize. Only the second one invalidates the reported rects.
    /// </summary>
    private RECT _lastFollow;

    private string? _hoveredInstance;
    private bool _disposed;
    private int _tickCount;

    /// <summary>Latched, so a lost device is reported once rather than every poll.</summary>
    private bool _deviceLost;

    public bool IsReady => _host?.IsReady == true;

    /// <summary>The overlay's own window. Exposed so diagnostics can inspect its real state
    /// rather than infer it from behaviour.</summary>
    public nint WindowHandle => _hwnd;

    /// <summary>
    /// True when the reported rects describe the current geometry. While false the overlay
    /// refuses to hit-test at all, so this is the single condition that decides whether
    /// widgets are clickable — worth asserting on directly rather than inferring from
    /// whether a synthetic click happened to land.
    /// </summary>
    public bool GeometryFresh => _rectsVersion == _geometryVersion;
    public IReadOnlyList<WidgetRect> InteractiveRects => _host?.InteractiveRects ?? [];

    /// <summary>
    /// Raised when the browser process dies. The panel restores its native tiles in
    /// response; without this a renderer or GPU-process crash leaves the band blank
    /// forever, because the native host is hidden once the widget renderer starts.
    /// </summary>
    public event EventHandler? RendererLost;

    /// <summary>
    /// Raised when a widget legitimately invokes one of its declared actions, having proved
    /// a real user gesture. The host resolves the id against the user's config.
    /// </summary>
    public event EventHandler<WidgetActionRequest>? ActionRequested;

    /// <summary>
    /// Raised when the user right-clicks a widget, so the host can offer contextual actions.
    ///
    /// Right-click rather than left: in widget mode the primary click belongs to the widget,
    /// which is the whole point of the gesture-token path. Without this the widget renderer
    /// had no contextual menu at all — it exists only on the native tile path.
    /// </summary>
    public event EventHandler<string>? ContextRequested;

    public WidgetOverlay(PanelConfig config, WidgetRegistry registry, string appDataDir, Dispatcher dispatcher)
    {
        _config = config;
        _registry = registry;
        _appDataDir = appDataDir;
        _dispatcher = dispatcher;
    }

    public async Task<bool> TryStartAsync(
        nint ownerHwnd, RECT panelRect, MonitorInfo monitor, string themeJson,
        IReadOnlyDictionary<string, WidgetPanelHost.ResolvedMetadata>? metadata = null)
    {
        if (_config.Widgets.Count == 0)
        {
            Log.Info($"[{_config.Id}] renderer=widgets but no widgets are configured.");
            return false;
        }

        if (_registry.Widgets.Count == 0)
        {
            Log.Warn($"[{_config.Id}] renderer=widgets but no widgets are installed in " +
                     $"{_registry.WidgetsRoot}. Staying on the native renderer.");
            return false;
        }

        try
        {
            // HwndSource rather than a bare CreateWindowEx: it gives a WndProc hook for
            // the input pump while still letting the extended styles be set at creation,
            // which is the only time WS_EX_NOREDIRECTIONBITMAP takes effect.
            //
            // Starts click-through. The window must be invisible to hit testing until a
            // widget reports an interactive rect, otherwise the band swallows every click
            // aimed at the desktop beneath it.
            _source = new HwndSource(new HwndSourceParameters($"CutoutWidgets_{_config.Id}")
            {
                ParentWindow = ownerHwnd,
                WindowStyle = unchecked((int)(Win32.WS_POPUP | Win32.WS_VISIBLE)),
                // No WS_EX_LAYERED. A layered window does not display until it is given
                // content through SetLayeredWindowAttributes or UpdateLayeredWindow, and
                // this window is painted by DirectComposition, which does neither. With the
                // bit set the overlay ran perfectly and rendered nothing: widgets loaded,
                // reported layout, tracked the cursor and toggled click-through, all inside
                // a window Windows was never showing. The band looked like an empty panel.
                //
                // The bit was there because WS_EX_LAYERED | WS_EX_TRANSPARENT is the usual
                // recipe for a click-through window. Only WS_EX_TRANSPARENT is doing that
                // work: it removes the window from hit testing. LAYERED is about how a
                // window's pixels reach the screen, and DirectComposition already answers
                // that — the two are alternatives, not partners.
                ExtendedWindowStyle = unchecked((int)(
                    Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_TOPMOST |
                    Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW |
                    Win32.WS_EX_TRANSPARENT)),
                PositionX = panelRect.Left,
                PositionY = panelRect.Top,
                Width = Math.Max(1, panelRect.Width),
                Height = Math.Max(1, panelRect.Height),
                UsesPerPixelOpacity = false
            });

            _hwnd = _source.Handle;
            if (_hwnd == 0) { Log.Error($"[{_config.Id}] overlay window creation failed."); return false; }

            _source.AddHook(WndProc);

            _host = new WidgetPanelHost(_hwnd, _appDataDir, _registry);
            _host.RendererLost += (_, _) => RendererLost?.Invoke(this, EventArgs.Empty);

            // Rects that arrive now describe the geometry current when they were measured.
            _host.LayoutChanged += (_, _) => _rectsVersion = _geometryVersion;

            _host.Bridge.ActionRequested += (_, request) =>
                ActionRequested?.Invoke(this, request);

            _host.Bridge.WidgetLogged += (_, entry) => WidgetLogged?.Invoke(this, entry);

            var horizontal = PanelWindow.ParseEdge(_config.Edge) is PanelEdge.Top or PanelEdge.Bottom;
            var ok = await _host.InitialiseAsync(
                _config.Widgets, horizontal, panelRect.Width, panelRect.Height, themeJson,
                metadata, _config.Align);

            if (!ok)
            {
                Log.Warn($"[{_config.Id}] widget renderer failed to load; native renderer stays.");
                await DisposeAsync();
                return false;
            }

            StartCursorTracking();

            Log.Info($"[{_config.Id}] widget renderer active with {_config.Widgets.Count} widget(s).");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"[{_config.Id}] widget renderer failed to start; native renderer stays.", ex);
            await DisposeAsync();
            return false;
        }
    }

    // ------------------------------------------------- click-through state machine

    private void StartCursorTracking()
    {
        _cursorTimer = new DispatcherTimer(DispatcherPriority.Input, _dispatcher)
        {
            Interval = CursorPoll
        };
        _cursorTimer.Tick += (_, _) => UpdateClickThrough();
        _cursorTimer.Start();
    }

    /// <summary>
    /// Decides, each tick, whether the overlay should be hit-testable.
    ///
    /// Click-through is all-or-nothing per window — <c>HTTRANSPARENT</c> cannot pass a
    /// click to another process (ADR 0003) — so per-widget behaviour has to come from
    /// toggling <c>WS_EX_TRANSPARENT</c> as the cursor crosses regions a widget reported.
    /// </summary>
    private void UpdateClickThrough()
    {
        if (_disposed || _hwnd == 0 || _host is null) return;

        // A hidden overlay must never become hit-testable. Without this the fullscreen and
        // pause policies would hide the panel while the tracker went on clearing
        // WS_EX_TRANSPARENT underneath a game.
        if (!_visible) return;

        // Never flip while a button is held. Doing so would either strand a drag that
        // began inside the panel, or make the panel a drop target for a drag it never
        // received the press for.
        if (_buttonsDown != 0) return;

        // After a geometry change the reported rects describe the old layout. Fail
        // transparent until fresh ones arrive: a band that wrongly swallows clicks is a
        // far worse failure than one that wrongly passes them through.
        if (_rectsVersion != _geometryVersion)
        {
            SetClickThrough(true);
            return;
        }

        if (!NativeMethods.GetCursorPos(out var screen)) return;

        var client = screen;
        if (!NativeMethods.ScreenToClient(_hwnd, ref client)) return;

        if (++_tickCount % 50 == 0)
            Log.Trace($"[{_config.Id}] tracker: cursor ({client.X},{client.Y}) " +
                      $"rects={_host.InteractiveRects.Count} geom={_geometryVersion}/{_rectsVersion}");

        // Roughly every five seconds, ask whether the composition device is still alive.
        //
        // A GPU reset loses it silently: the widgets keep running and laying out, Commit()
        // keeps succeeding, and nothing reaches the screen ever again. There is no event
        // for it and no error to catch — the only symptom is a band that has gone empty,
        // which is precisely how this surfaced. Reported as a lost renderer so the panel
        // falls back to the native tiles, which do not depend on the GPU device and will
        // show the same data.
        if (_tickCount % 80 == 0 && !_deviceLost && !_host.IsDeviceValid())
        {
            _deviceLost = true;
            Log.Error($"[{_config.Id}] the composition device was lost (GPU reset or driver " +
                      "change). The widget renderer cannot present any more; falling back " +
                      "to the native renderer.");
            RendererLost?.Invoke(this, EventArgs.Empty);
            return;
        }

        var over = HitTest(_host.InteractiveRects, client.X, client.Y);

        // Captured before the call: entering a widget is exactly the transition from
        // click-through to hit-testable, and afterwards there is no way to tell.
        var wasClickThrough = _clickThrough;
        SetClickThrough(over is null);

        if (over?.InstanceId != _hoveredInstance)
        {
            // Tell the page the pointer left, so hover styles and tooltips do not latch:
            // with no child HWND there is no WM_MOUSELEAVE for the browser to observe.
            if (_hoveredInstance is not null && over is null) _host.SendMouseLeave();
            _hoveredInstance = over?.InstanceId;
        }

        // Tell the page the pointer arrived, which nothing ever did.
        //
        // Hover reached the widgets only as a side effect of the overlay ceasing to be
        // click-through, after which real WM_MOUSEMOVE messages started landing on the
        // window. That works when the pointer moves in from outside, and fails whenever
        // hit-testing is turned off and back on beneath a pointer that is already still:
        // the rects go stale for a tick — a geometry bump, or a widget re-reporting its
        // layout — the window goes transparent, and when it becomes hit-testable again no
        // message ever arrives, because the mouse has not moved. The page keeps whatever
        // state it was left in and hover stays dead until the user jiggles the mouse.
        //
        // Which is precisely the reported symptom: hover, then a second or so later the
        // tile drops back to its resting state with the cursor still sitting on it.
        //
        // One synthesised move on the entering edge fixes it, and only on that edge: a
        // move every tick would fight the user's own input and re-trigger click handlers.
        if (over is not null && wasClickThrough)
            _host.SendMouse(Win32.WM_MOUSEMOVE, 0, (nint)((client.Y << 16) | (client.X & 0xFFFF)));
    }

    /// <summary>
    /// Which widget, if any, owns a point in overlay client coordinates.
    ///
    /// Pure and public so it can be tested directly. The alternative — driving the real
    /// cursor and reading the window style back — fights the user for their mouse and
    /// gives a flaky result, which is exactly what happened when it was first tried.
    /// Half-open bounds so adjacent widget cells never both claim a boundary pixel.
    /// </summary>
    public static WidgetRect? HitTest(IReadOnlyList<WidgetRect> rects, double x, double y) =>
        rects.FirstOrDefault(r =>
            x >= r.X && x < r.X + r.Width &&
            y >= r.Y && y < r.Y + r.Height);

    private void SetClickThrough(bool clickThrough)
    {
        if (_clickThrough == clickThrough || _hwnd == 0) return;

        // Only WS_EX_TRANSPARENT. Setting WS_EX_LAYERED here as well is what made the
        // overlay invisible: a layered window is not displayed until something gives it
        // content, and DirectComposition is not that something.
        var ex = NativeMethods.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
        ex = clickThrough
            ? ex | Win32.WS_EX_TRANSPARENT
            : ex & ~Win32.WS_EX_TRANSPARENT;

        NativeMethods.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, ex);
        _clickThrough = clickThrough;

        Log.Debug($"[{_config.Id}] click-through {(clickThrough ? "on" : "off")}" +
                  (clickThrough ? "" : $" for '{_hoveredInstance}'"));
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_disposed || _host is null) return 0;

        switch (msg)
        {
            // The window must never activate, even when it is hit-testable.
            case Win32.WM_MOUSEACTIVATE:
                handled = true;
                return Win32.MA_NOACTIVATE;

            // WM_GETOBJECT is deliberately not handled. The page's automation provider is
            // reachable only through a native WebView2 interface the managed SDK does not
            // expose, so any handler here could only ever return nothing — and a hook that
            // reads like accessibility support while providing none is worse than its
            // absence. The panel stays on the accessible native renderer when a screen
            // reader is running instead; see CompositionWebHost and PanelWindow.

            case Win32.WM_SETCURSOR:
                // In composition mode there is no browser HWND to set the cursor, so the
                // host owns it. This is also the affordance that a widget is clickable.
                var cursor = _host.Cursor;
                if (cursor != 0)
                {
                    NativeMethods.SetCursor(cursor);
                    handled = true;
                    return 1;
                }
                break;

            // Capture can be lost without a button-up: another window calls SetCapture, the
            // user alt-tabs, a system modal appears. Untracked, the held-button flag stayed
            // set forever and the click-through tracker early-returned on every tick after,
            // freezing the overlay in whatever state it was in — permanently swallowing
            // desktop clicks if it happened to be hit-testable.
            case Win32.WM_CAPTURECHANGED:
                if (_buttonsDown != 0)
                    Log.Debug($"[{_config.Id}] mouse capture lost mid-gesture; releasing.");
                _buttonsDown = 0;
                break;

            case >= Win32.WM_MOUSEFIRST and <= Win32.WM_MOUSEHWHEEL:
            {
                // All three buttons, not just left: a right-drag over a widget used to let
                // the tracker flip click-through mid-gesture, which matters now that a
                // right-click is how a widget's contextual menu is reached.
                var button = msg switch
                {
                    Win32.WM_LBUTTONDOWN or Win32.WM_LBUTTONUP => 1,
                    Win32.WM_RBUTTONDOWN or Win32.WM_RBUTTONUP => 2,
                    Win32.WM_MBUTTONDOWN or Win32.WM_MBUTTONUP => 4,
                    _ => 0
                };

                if (msg is Win32.WM_LBUTTONDOWN or Win32.WM_RBUTTONDOWN or Win32.WM_MBUTTONDOWN)
                {
                    // Capture on the first button down only, released when the last comes up.
                    if (_buttonsDown == 0) NativeMethods.SetCapture(hwnd);
                    _buttonsDown |= button;
                }
                else if (button != 0)
                {
                    _buttonsDown &= ~button;
                    if (_buttonsDown == 0) NativeMethods.ReleaseCapture();
                    if (msg is Win32.WM_LBUTTONUP) OnClickReleased(lParam);
                    if (msg is Win32.WM_RBUTTONUP) OnRightClickReleased(lParam);
                }

                // The right button is the host's contextual gesture and is not forwarded:
                // a widget that opened its own menu on right-click would render it inside
                // the band, unable to overflow, and competing with the host's.
                if (button != 2) _host.SendMouse(msg, (nuint)wParam, lParam);

                handled = true;
                return 0;
            }
        }

        return 0;
    }

    /// <summary>
    /// Mints a gesture token for a click the host actually received and hands it to the
    /// widget under the cursor.
    ///
    /// This is what makes widget actions safe: the token exists only as a consequence of
    /// a real click at a rect the host itself resolved, so a widget cannot invoke a bound
    /// action from a timer, and cannot forge one.
    /// </summary>
    private void OnClickReleased(nint lParam)
    {
        if (_host is null) return;

        var (x, y) = PointFrom(lParam);
        var hit = HitTest(_host.InteractiveRects, x, y);
        if (hit is null) return;

        var token = _host.Bridge.IssueGestureToken(hit.InstanceId);
        _ = _host.OfferGestureTokenAsync(hit.InstanceId, token);
    }

    /// <summary>
    /// Opens the host's contextual menu for the widget under the cursor.
    ///
    /// Uses the widget's cell rather than its interactive rects, so a widget that reports
    /// no clickable regions — the common case, and every read-only widget — still has a
    /// menu. The overlay is only hit-testable over reported rects, so this fires only when
    /// the widget declared itself interactive; the panel's own tray menu covers the rest.
    /// </summary>
    private void OnRightClickReleased(nint lParam)
    {
        var (x, y) = PointFrom(lParam);
        if (InstanceAt(x, y) is { } instanceId) ContextRequested?.Invoke(this, instanceId);
    }

    /// <summary>
    /// Which cell owns a point in overlay client coordinates, whether or not its widget
    /// takes clicks.
    ///
    /// The whole cell, not the widget's reported rects. An interactive widget usually
    /// reports one card inset from its cell, and a menu that only opens over the card while
    /// the strip around it does nothing is a menu users conclude is broken.
    ///
    /// Called from the panel window as well as from here, because the two of them see
    /// different halves of the band. Over a widget that reported no interactive rects the
    /// overlay is WS_EX_TRANSPARENT — that is the click-through tracker doing its job — so
    /// the click lands on the panel underneath and never reaches this window's WndProc at
    /// all. Over an interactive widget the overlay is hit-testable and swallows it. Both
    /// routes end at the same place, which is why this is public.
    /// </summary>
    public string? InstanceAt(double x, double y) =>
        _host is null ? null : HitTest(_host.CellRects, x, y)?.InstanceId;

    /// <summary>
    /// Client-relative point from a mouse message's lParam. Signed 16-bit halves, not
    /// unsigned: a click just off the left or top edge arrives as a negative coordinate,
    /// and reading it unsigned turns -1 into 65535.
    /// </summary>
    private static (double X, double Y) PointFrom(nint lParam) =>
        (unchecked((short)(lParam & 0xFFFF)), unchecked((short)((lParam >> 16) & 0xFFFF)));

    /// <summary>
    /// Puts the overlay back above the panel it belongs to.
    ///
    /// Being an owned window is not enough. Windows keeps an owned window above its owner
    /// as windows are created and activated, but an explicit
    /// <c>SetWindowPos(owner, HWND_TOPMOST, …)</c> raises the owner to the top of the
    /// topmost band and leaves the overlay below it. <c>SWP_NOOWNERZORDER</c> does not
    /// help: it protects the owner <i>of</i> the window being moved, and the panel has
    /// none — the overlay is the owned side.
    ///
    /// That is not a theoretical ordering: the panel is opaque, so it covers the overlay
    /// completely, and the band goes blank while everything behind it keeps working
    /// perfectly. The fullscreen watcher re-asserts topmost on every state change, so on a
    /// machine that games this happens within minutes and never recovers.
    /// </summary>
    public void ReassertAbovePanel()
    {
        if (_hwnd == 0 || !_visible) return;

        NativeMethods.SetWindowPos(
            _hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0,
            Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
    }

    /// <summary>Forgets an instance that is no longer configured on this panel.</summary>
    public void ForgetInstance(string instanceId) => _host?.ForgetInstance(instanceId);

    /// <summary>
    /// Diagnostics: injects a mouse move at a client point and reports where the page
    /// thinks the pointer went, without touching the real cursor. Used to pin down which
    /// coordinate space WebView2 expects.
    /// </summary>
    public async Task SendSyntheticMoveAsync(int clientX, int clientY)
    {
        if (_host is null) return;
        await _host.StartPointerProbeAsync();

        var lParam = (nint)((clientY << 16) | (clientX & 0xFFFF));
        _host.SendMouse(0x0200 /* WM_MOUSEMOVE */, 0, lParam);
    }

    /// <summary>
    /// Every <c>cutout.log</c> from a widget on this panel. Cross-origin frames cannot be
    /// read with ExecuteScriptAsync, so this is the only way to observe what one saw.
    /// </summary>
    public event EventHandler<(string InstanceId, string Text)>? WidgetLogged;

    /// <summary>
    /// Where an instance actually is on screen, in physical pixels, or null if it has
    /// reported nothing.
    ///
    /// The panel cannot work this out itself while the widget renderer is up: its native
    /// tiles are collapsed, and WPF does not lay out collapsed elements, so every tile
    /// container reports zero size at the panel's origin. A popover anchored on that opens
    /// at the far left of the band no matter which widget was right-clicked.
    ///
    /// The union of the instance's rects rather than the one under the cursor, so the
    /// popover points at the whole widget rather than at whichever sub-region reported.
    /// </summary>
    public RECT? ScreenRectOf(string instanceId)
    {
        if (_hwnd == 0 || _host is null) return null;

        var rects = _host.InteractiveRects
            .Where(r => string.Equals(r.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        // A widget that reports no interactive rects still has a cell, and now also has a
        // menu. Without this fallback the union below was empty for exactly those widgets,
        // the panel's anchor lookup fell through to a collapsed native tile, and the menu
        // opened at the band's top-left corner however far along the band the user clicked.
        if (rects.Count == 0)
            rects = _host.CellRects
                .Where(r => string.Equals(r.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase))
                .ToList();

        if (rects.Count == 0) return null;
        if (!NativeMethods.GetWindowRect(_hwnd, out var window)) return null;

        // The overlay is WS_POPUP with no border, so client (0,0) is the window's top-left
        // and no ClientToScreen round trip is needed.
        var left = rects.Min(r => r.X);
        var top = rects.Min(r => r.Y);
        var right = rects.Max(r => r.X + r.Width);
        var bottom = rects.Max(r => r.Y + r.Height);

        return new RECT
        {
            Left = window.Left + (int)left,
            Top = window.Top + (int)top,
            Right = window.Left + (int)right,
            Bottom = window.Top + (int)bottom,
        };
    }

    // -------------------------------------------------------------------- geometry

    /// <summary>Keeps the overlay exactly over the panel after any geometry change.</summary>
    public void Follow(RECT panelRect)
    {
        if (_hwnd == 0) return;

        // Only a resize invalidates the rects, and this is why:
        //
        // Reported rects are in the panel's client space — BoundsOf adds the window origin
        // when it needs screen coordinates — so moving the window leaves every one of them
        // correct. A resize does not, because the layout reflows.
        //
        // Bumping on a move as well was a deadlock. Nothing recovers the version except a
        // widget re-reporting its rects, every re-report in the system is driven by a
        // ResizeObserver, and no ResizeObserver fires when the size has not changed —
        // NotifyMoved only tells WebView2 where its parent went. So a pure move left
        // _rectsVersion permanently behind _geometryVersion, and the overlay stayed
        // click-through for the rest of the session: no clicks, no hover, no context menu
        // on any widget. A pure move is not exotic — a game changing the primary display's
        // resolution shifts a secondary monitor's origin, which repositions the band
        // without resizing it, and moves it back on exit for a second dose.
        var resized = panelRect.Width != _lastFollow.Width || panelRect.Height != _lastFollow.Height;
        _lastFollow = panelRect;

        if (resized)
        {
            // Rects from before the resize describe the wrong layout, so hit testing is
            // suspended until the shell reports fresh ones against this version.
            _geometryVersion++;
            SetClickThrough(true);
        }

        // SWP_SHOWWINDOW only when the overlay is meant to be visible. It un-hides, so
        // including it unconditionally meant any geometry change while hidden — a
        // resolution change when a game starts, a work-area change, a monitor arriving —
        // put the widget band back on top of whatever the panel had been hidden for.
        var flags = Win32.SWP_NOACTIVATE | (_visible ? Win32.SWP_SHOWWINDOW : 0);

        NativeMethods.SetWindowPos(
            _hwnd, Win32.HWND_TOPMOST,
            panelRect.Left, panelRect.Top, panelRect.Width, panelRect.Height,
            flags);

        _host?.Resize(panelRect.Width, panelRect.Height);
        _host?.NotifyMoved();
    }

    /// <summary>
    /// Shows or hides the overlay with the panel.
    ///
    /// The overlay is a separate top-level window, and hiding an owner does not cascade to
    /// windows it owns — only minimising does. So without this the fullscreen, idle and
    /// pause policies hid the panel and left a topmost widget band over the foreground
    /// application.
    /// </summary>
    public void SetVisible(bool visible)
    {
        if (_hwnd == 0) return;

        // Deliberately no "already in that state" short-circuit. _visible records what the
        // host intends, and window state can move without it: Follow() carries
        // SWP_SHOWWINDOW, and anything else holding the handle can show it too. Gating the
        // call on the cached flag turned a desync into a hide that silently did nothing —
        // which is the exact failure this method exists to prevent, and is what the
        // visibility spike's control case exposed.
        _visible = visible;

        // Give up hit testing before hiding rather than after, so there is no window in
        // which the overlay is invisible and still eating clicks.
        if (!visible) SetClickThrough(true);

        NativeMethods.ShowWindow(_hwnd, visible ? Win32.SW_SHOWNOACTIVATE : Win32.SW_HIDE);

        // And tell the browser, which has no window of its own to notice with. Hiding the
        // window alone left it rendering and compositing frames nobody could see; showing
        // it alone left a browser that had throttled itself with no signal to come back.
        _host?.SetVisible(visible);

        // Deliberately no version bump on show. The version tracks geometry, and every
        // geometry change routes through Follow whether the overlay is visible or not — so
        // rects measured before hiding are still correct on show. Bumping here would mark
        // them stale with nothing left to re-report, leaving the overlay permanently
        // click-through after the first pause or idle-hide.
    }

    /// <summary>Re-sends widget settings with freshly resolved address metadata.</summary>
    public Task PushSettingsAsync(
        IReadOnlyDictionary<string, WidgetPanelHost.ResolvedMetadata> metadata) =>
        _host?.PushSettingsAsync(metadata) ?? Task.CompletedTask;

    /// <summary>Sends one widget its settings, without disturbing any other cell.</summary>
    public Task PushSettingsForAsync(
        Config.WidgetInstance instance,
        IReadOnlyDictionary<string, WidgetPanelHost.ResolvedMetadata>? metadata) =>
        _host?.PushSettingsForAsync(instance, metadata) ?? Task.CompletedTask;

    /// <summary>Sends a new theme to the widgets, e.g. after a template change.</summary>
    public Task PushThemeAsync(string themeJson) =>
        _host?.PushThemeAsync(themeJson) ?? Task.CompletedTask;

    public Task PushValuesAsync(IReadOnlyList<ProviderValue> changed) =>
        _host?.PushValuesAsync(changed) ?? Task.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        _cursorTimer?.Stop();
        _cursorTimer = null;

        if (_host is not null)
        {
            await _host.DisposeAsync();
            _host = null;
        }

        if (_source is not null)
        {
            _source.RemoveHook(WndProc);
            _source.Dispose();
            _source = null;
        }

        _hwnd = 0;
    }
}
