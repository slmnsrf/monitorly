using Cutout.Config;
using Cutout.Diagnostics;
using Cutout.Interop;
using Cutout.Providers;
using Cutout.Widgets;

namespace Cutout.Shell;

/// <summary>
/// The composition-hosted widget renderer, as a window that tracks the panel.
///
/// It is a separate top-level window rather than part of <see cref="PanelWindow"/> because
/// the two are mutually exclusive at the Win32 level: composition hosting requires
/// <c>WS_EX_NOREDIRECTIONBITMAP</c>, which removes the redirection surface WPF renders
/// into, so no WPF window can carry it (ADR 0003).
///
/// Splitting them this way also protects everything already verified. The panel keeps the
/// AppBar registration, the flicker guards, the DPI handling and the lifecycle handling
/// that were tested against real hardware; the overlay only has to follow its geometry.
/// The alternative — swapping the AppBar-owning window at runtime — would put all of that
/// back in play every time the renderer changed.
///
/// It is created as an <b>owned</b> window of the panel (the panel's HWND is passed as
/// hWndParent with WS_POPUP), so Windows keeps it above its owner and the panel's
/// fullscreen-policy ReassertTopmost cannot reorder the panel above its own content.
/// </summary>
public sealed class WidgetOverlay : IAsyncDisposable
{
    private const int SW_SHOWNOACTIVATE = 4;

    private readonly PanelConfig _config;
    private readonly WidgetRegistry _registry;
    private readonly string _appDataDir;

    private nint _hwnd;
    private WidgetPanelHost? _host;
    private bool _disposed;

    public bool IsReady => _host?.IsReady == true;
    public IReadOnlyList<WidgetRect> InteractiveRects => _host?.InteractiveRects ?? [];

    /// <summary>
    /// Raised when the browser process dies. The panel restores its native tiles in
    /// response; without this a renderer or GPU-process crash leaves the band blank
    /// forever, because the native host is hidden once the widget renderer starts.
    /// </summary>
    public event EventHandler? RendererLost;

    public WidgetOverlay(PanelConfig config, WidgetRegistry registry, string appDataDir)
    {
        _config = config;
        _registry = registry;
        _appDataDir = appDataDir;
    }

    /// <summary>
    /// Creates the overlay over the panel's rect and loads its widgets. Returns false on
    /// any failure, which the caller treats as "stay on the native renderer" — the panel
    /// must never end up blank because a browser could not start.
    /// </summary>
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
            _hwnd = NativeMethods.CreateWindowEx(
                (uint)(Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_TOPMOST
                       | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW),
                // "Button", not "Static". STATIC's window procedure returns HTTRANSPARENT
                // from WM_NCHITTEST, so a STATIC-classed overlay is skipped by hit testing
                // entirely — the same trap that made the transparency spike report a false
                // positive (ADR 0003, methodology note). Using it here would also mean the
                // product shipped a window class the spikes never exercise, since both use
                // BUTTON. The classes must match or the spikes validate the wrong thing.
                "Button", $"CutoutWidgets_{_config.Id}",
                (uint)(Win32.WS_POPUP | Win32.WS_VISIBLE),
                panelRect.Left, panelRect.Top, panelRect.Width, panelRect.Height,
                ownerHwnd, 0, 0, 0);

            if (_hwnd == 0)
            {
                Log.Error($"[{_config.Id}] overlay window creation failed " +
                          $"(win32 {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}).");
                return false;
            }

            NativeMethods.ShowWindow(_hwnd, SW_SHOWNOACTIVATE);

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

    /// <summary>Keeps the overlay exactly over the panel after any geometry change.</summary>
    public void Follow(RECT panelRect)
    {
        if (_hwnd == 0) return;

        NativeMethods.SetWindowPos(
            _hwnd, Win32.HWND_TOPMOST,
            panelRect.Left, panelRect.Top, panelRect.Width, panelRect.Height,
            Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);

        _host?.Resize(panelRect.Width, panelRect.Height);
        _host?.NotifyMoved();
    }

    public void SetVisible(bool visible)
    {
        if (_hwnd == 0) return;
        NativeMethods.ShowWindow(_hwnd, visible ? SW_SHOWNOACTIVATE : 0 /* SW_HIDE */);
    }

    public Task PushValuesAsync(IReadOnlyList<ProviderValue> changed) =>
        _host?.PushValuesAsync(changed) ?? Task.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        if (_host is not null)
        {
            await _host.DisposeAsync();
            _host = null;
        }

        if (_hwnd != 0)
        {
            NativeMethods.DestroyWindow(_hwnd);
            _hwnd = 0;
        }
    }
}
