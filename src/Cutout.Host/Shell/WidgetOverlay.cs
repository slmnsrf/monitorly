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
    private bool _buttonDown;
    private bool _geometryStale;
    private string? _hoveredInstance;
    private bool _disposed;
    private int _tickCount;

    public bool IsReady => _host?.IsReady == true;
    public IReadOnlyList<WidgetRect> InteractiveRects => _host?.InteractiveRects ?? [];

    /// <summary>
    /// Raised when the browser process dies. The panel restores its native tiles in
    /// response; without this a renderer or GPU-process crash leaves the band blank
    /// forever, because the native host is hidden once the widget renderer starts.
    /// </summary>
    public event EventHandler? RendererLost;

    public WidgetOverlay(PanelConfig config, WidgetRegistry registry, string appDataDir, Dispatcher dispatcher)
    {
        _config = config;
        _registry = registry;
        _appDataDir = appDataDir;
        _dispatcher = dispatcher;
    }

    public async Task<bool> TryStartAsync(nint ownerHwnd, RECT panelRect, MonitorInfo monitor, string themeJson)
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
                ExtendedWindowStyle = unchecked((int)(
                    Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_TOPMOST |
                    Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW |
                    Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT)),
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

            var horizontal = PanelWindow.ParseEdge(_config.Edge) is PanelEdge.Top or PanelEdge.Bottom;
            var ok = await _host.InitialiseAsync(
                _config.Widgets, horizontal, panelRect.Width, panelRect.Height, themeJson);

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

        // Never flip while a button is held. Doing so would either strand a drag that
        // began inside the panel, or make the panel a drop target for a drag it never
        // received the press for.
        if (_buttonDown) return;

        // After a geometry change the reported rects describe the old layout. Fail
        // transparent until fresh ones arrive: a band that wrongly swallows clicks is a
        // far worse failure than one that wrongly passes them through.
        if (_geometryStale)
        {
            SetClickThrough(true);
            return;
        }

        if (!NativeMethods.GetCursorPos(out var screen)) return;

        var client = screen;
        if (!NativeMethods.ScreenToClient(_hwnd, ref client)) return;

        if (++_tickCount % 50 == 0)
            Log.Trace($"[{_config.Id}] tracker: cursor ({client.X},{client.Y}) " +
                      $"rects={_host.InteractiveRects.Count} stale={_geometryStale}");

        var over = HitTest(_host.InteractiveRects, client.X, client.Y);
        SetClickThrough(over is null);

        if (over?.InstanceId != _hoveredInstance)
        {
            // Tell the page the pointer left, so hover styles and tooltips do not latch:
            // with no child HWND there is no WM_MOUSELEAVE for the browser to observe.
            if (_hoveredInstance is not null && over is null) _host.SendMouseLeave();
            _hoveredInstance = over?.InstanceId;
        }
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

        var ex = NativeMethods.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
        ex = clickThrough
            ? ex | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_LAYERED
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

            case >= 0x0200 and <= 0x020E:   // WM_MOUSEFIRST..WM_MOUSEHWHEEL
                if (msg is 0x0201) { _buttonDown = true; NativeMethods.SetCapture(hwnd); }
                if (msg is 0x0202)
                {
                    _buttonDown = false;
                    NativeMethods.ReleaseCapture();
                    OnClickReleased(lParam);
                }

                _host.SendMouse(msg, (nuint)wParam, lParam);
                handled = true;
                return 0;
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

        var x = unchecked((short)(lParam & 0xFFFF));
        var y = unchecked((short)((lParam >> 16) & 0xFFFF));

        var hit = _host.InteractiveRects.FirstOrDefault(r =>
            x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height);

        if (hit is null) return;

        var token = _host.Bridge.IssueGestureToken(hit.InstanceId);
        _ = _host.OfferGestureTokenAsync(hit.InstanceId, token);
    }

    // -------------------------------------------------------------------- geometry

    /// <summary>Keeps the overlay exactly over the panel after any geometry change.</summary>
    public void Follow(RECT panelRect)
    {
        if (_hwnd == 0) return;

        // Rects from before the move describe the wrong layout, so hit testing is
        // suspended until the shell reports fresh ones.
        _geometryStale = true;
        SetClickThrough(true);

        NativeMethods.SetWindowPos(
            _hwnd, Win32.HWND_TOPMOST,
            panelRect.Left, panelRect.Top, panelRect.Width, panelRect.Height,
            Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);

        _host?.Resize(panelRect.Width, panelRect.Height);
        _host?.NotifyMoved();

        // The shell re-reports cell geometry via its ResizeObserver; give it a moment.
        _dispatcher.BeginInvoke(DispatcherPriority.Background, async () =>
        {
            await Task.Delay(250);
            _geometryStale = false;
        });
    }

    public void SetVisible(bool visible)
    {
        if (_hwnd == 0) return;
        NativeMethods.ShowWindow(_hwnd, visible ? 4 /* SW_SHOWNOACTIVATE */ : 0 /* SW_HIDE */);
    }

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
