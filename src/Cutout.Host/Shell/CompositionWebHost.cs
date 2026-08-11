using System.Drawing;
using System.Runtime.InteropServices;
using Cutout.Diagnostics;
using Cutout.Interop;
using Microsoft.Web.WebView2.Core;

namespace Cutout.Shell;

/// <summary>
/// Hosts WebView2 in composition (visual hosting) mode on a raw HWND.
///
/// This exists because the windowed WebView2 control cannot render a background that is
/// transparent to the <i>desktop</i> — alpha-0 there reveals the hosting app's own
/// content, and WPF's AllowsTransparency is incompatible with hosting child HWNDs at all
/// (ADR 0003). Composition hosting removes the child HWND entirely: the browser renders
/// into a DirectComposition visual we own, and input is pumped in by hand.
///
/// The absence of a browser child window is also what makes the panel's core promise
/// keepable. There is no HWND under the cursor that can take focus, so clicking a widget
/// cannot steal focus from whatever the user was doing.
/// </summary>
public sealed class CompositionWebHost : IAsyncDisposable
{
    private readonly string _userDataFolder;
    private readonly nint _hwnd;

    private IDCompositionDevice? _device;
    private IDCompositionTarget? _target;
    private IDCompositionVisual? _rootVisual;

    private CoreWebView2Environment? _environment;
    private CoreWebView2CompositionController? _controller;
    private CoreWebView2? _webView;

    private bool _disposed;

    public CoreWebView2? WebView => _webView;
    public bool IsReady => _webView is not null;

    /// <summary>Raised when the browser process dies, so the panel can fall back.</summary>
    public event EventHandler<CoreWebView2ProcessFailedEventArgs>? ProcessFailed;

    /// <summary>Raised for every message a widget posts up the bridge.</summary>
    public event EventHandler<string>? MessageReceived;

    public CompositionWebHost(nint hwnd, string userDataFolder)
    {
        _hwnd = hwnd;

        // Must not be the default (alongside the executable): under Program Files that
        // path is unwritable and environment creation fails on a clean install. This is
        // the single most common WebView2 ship-blocker.
        _userDataFolder = userDataFolder;
        Directory.CreateDirectory(_userDataFolder);
    }

    public async Task<bool> InitialiseAsync(int widthPx, int heightPx)
    {
        try
        {
            if (!CreateCompositionDevice()) return false;

            // Alpha-0 as an environment variable as well as a property: the property is
            // applied after the first frame, so without this a white flash is visible on
            // creation. Set before the environment exists or it has no effect.
            Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", "00000000");

            var options = new CoreWebView2EnvironmentOptions
            {
                // Widget content is untrusted. Disable the features that would let it
                // reach the network or the machine outside the bridge, at the process
                // level rather than relying on per-page policy.
                AdditionalBrowserArguments =
                    "--disable-features=WebRtcHideLocalIpsWithMdns,MediaFoundationVideoCapture " +
                    "--disable-webrtc " +
                    "--disable-background-networking " +
                    "--no-first-run"
            };

            _environment = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: _userDataFolder,
                options: options);

            _controller = await _environment.CreateCoreWebView2CompositionControllerAsync(_hwnd);
            _webView = _controller.CoreWebView2;

            _controller.RootVisualTarget = _rootVisual;
            _controller.DefaultBackgroundColor = Color.FromArgb(0, 0, 0, 0);
            _controller.Bounds = new Rectangle(0, 0, widthPx, heightPx);
            _controller.IsVisible = true;

            _device!.Commit();

            _controller.CursorChanged += (_, _) => CursorChanged?.Invoke(this, EventArgs.Empty);
            _webView.ProcessFailed += (_, e) =>
            {
                Log.Error($"WebView2 process failed: {e.ProcessFailedKind} / {e.Reason}");
                ProcessFailed?.Invoke(this, e);
            };
            _webView.WebMessageReceived += (_, e) =>
            {
                try { MessageReceived?.Invoke(this, e.WebMessageAsJson); }
                catch (Exception ex) { Log.Error("Widget message handler threw", ex); }
            };

            Log.Info($"Composition host ready. Runtime {_environment.BrowserVersionString}, " +
                     $"bounds {widthPx}x{heightPx}.");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Composition host initialisation failed; the native renderer stays primary.", ex);
            return false;
        }
    }

    public event EventHandler? CursorChanged;

    /// <summary>Current cursor the page wants, or 0. In composition mode the host owns the cursor.</summary>
    public nint Cursor => _controller?.Cursor ?? 0;

    private bool CreateCompositionDevice()
    {
        var hr = DComp.DCompositionCreateDevice(0, DComp.IID_IDCompositionDevice, out var devicePtr);
        if (hr != 0 || devicePtr == 0)
        {
            Log.Error($"DCompositionCreateDevice failed, hr=0x{hr:X8}");
            return false;
        }

        _device = (IDCompositionDevice)Marshal.GetObjectForIUnknown(devicePtr);
        Marshal.Release(devicePtr);

        // topmost: false — a NOREDIRECTIONBITMAP window has no redirection surface for
        // the tree to sit under, so either target works; false is the conventional choice.
        var hrTarget = _device.CreateTargetForHwnd(_hwnd, false, out _target);
        if (hrTarget != 0)
        {
            Log.Error($"CreateTargetForHwnd failed, hr=0x{hrTarget:X8}");
            return false;
        }

        var hrVisual = _device.CreateVisual(out _rootVisual);
        if (hrVisual != 0)
        {
            Log.Error($"CreateVisual failed, hr=0x{hrVisual:X8}");
            return false;
        }

        _target!.SetRoot(_rootVisual);
        _device.Commit();
        return true;
    }

    /// <summary>
    /// Physical pixels per CSS pixel in the hosted page.
    ///
    /// WebView2 derives this from the monitor's DPI and keeps it current as the window
    /// moves between displays (<c>ShouldDetectMonitorScaleChanges</c> defaults on). It
    /// matters because <see cref="CoreWebView2CompositionController.Bounds"/> is set in
    /// physical pixels while the page measures itself in CSS pixels — so on a 125% display
    /// everything the page reports about its own geometry is 80% of its true size, and
    /// anything the host compares against screen coordinates has to be scaled back up.
    /// </summary>
    public double RasterizationScale => _controller?.RasterizationScale ?? 1.0;

    /// <summary>
    /// Tells the browser whether it is on screen.
    ///
    /// In composition hosting the host owns this: there is no window for the browser to
    /// watch, so it cannot work out for itself that it has been hidden. Cutout set it true
    /// once at startup and never again, which is wrong in both directions. A hidden panel
    /// went on rendering and compositing frames nobody could see — pure battery and GPU
    /// cost through every idle period, pause, and fullscreen game. And re-asserting it on
    /// show is the documented way to bring a browser back that decided it was occluded and
    /// throttled itself, which is one of the two candidate explanations for a band that
    /// renders and then quietly stops.
    /// </summary>
    public void SetVisible(bool visible)
    {
        if (_controller is null) return;

        try
        {
            _controller.IsVisible = visible;
            _device?.Commit();
        }
        catch (Exception ex)
        {
            Log.Debug($"Setting composition visibility to {visible} failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Whether the composition device is still usable.
    ///
    /// A DirectComposition device is lost when the GPU resets — a driver update, a TDR, a
    /// mode change, some full-screen transitions. Nothing about that is loud: the visual
    /// tree still exists, <c>Commit()</c> still returns S_OK, the WebView2 keeps running
    /// and laying out, and not one pixel reaches the screen again. A panel in that state is
    /// indistinguishable from an empty band, which is exactly how it was reported.
    ///
    /// <c>CheckDeviceState</c> is the only way to find out, and asking is cheap.
    /// </summary>
    public bool IsDeviceValid()
    {
        if (_device is null) return false;

        try
        {
            var hr = _device.CheckDeviceState(out var valid);
            if (hr != 0)
            {
                Log.Warn($"CheckDeviceState failed, hr=0x{hr:X8}; treating the device as lost.");
                return false;
            }

            return valid != 0;
        }
        catch (Exception ex)
        {
            Log.Warn($"CheckDeviceState threw; treating the device as lost: {ex.Message}");
            return false;
        }
    }

    // ---------------------------------------------------------------- accessibility
    //
    // The widget renderer cannot be made accessible, and this is where that is decided.
    //
    // Composition hosting is what makes the transparent band possible, and it is also what
    // removes the browser's own HWND. With no child window there is nothing for a screen
    // reader to find, so the page's entire automation tree is unreachable unless the host
    // answers WM_GETOBJECT with the controller's UI Automation provider.
    //
    // That provider exists — ICoreWebView2CompositionController2::get_AutomationProvider —
    // but only natively. Verified by reflecting over the shipped managed assembly
    // (Microsoft.Web.WebView2.Core 1.0.4129.50): CoreWebView2CompositionController exposes
    // RasterizationScale and nothing resembling AutomationProvider, and the assembly
    // contains no automation types at all. Reaching it would mean declaring the COM
    // interface and its vtable by hand from memory, which is the one thing this codebase
    // has repeatedly been burned by.
    //
    // So the widget renderer is not accessible, and pretending otherwise with a
    // WM_GETOBJECT hook that can only ever return nothing would be worse than saying so.
    // The answer is at a level above this: a screen reader is detected and the panel stays
    // on the native renderer, which shows the same data and is fully accessible. See
    // PanelWindow.TryStartWidgetRendererAsync.

    public void Resize(int widthPx, int heightPx)
    {
        if (_controller is null) return;
        try
        {
            _controller.Bounds = new Rectangle(0, 0, widthPx, heightPx);
            _device?.Commit();
        }
        catch (Exception ex)
        {
            Log.Debug($"Composition resize failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Tells WebView2 the window moved. Without it, popups and IME position themselves
    /// against a stale screen origin — which an AppBar panel hits constantly, because the
    /// shell repositions it whenever the work area changes.
    /// </summary>
    public void NotifyParentMoved()
    {
        try { _controller?.NotifyParentWindowPositionChanged(); }
        catch (Exception ex) { Log.Debug($"NotifyParentWindowPositionChanged failed: {ex.Message}"); }
    }

    /// <summary>
    /// Forwards a mouse message. In composition mode no child window receives input, so
    /// every event the page sees arrives through here.
    ///
    /// Two coordinate traps, both from the WebView2 docs: the point must be in the
    /// WebView's client space, and wheel messages carry <i>screen</i> coordinates in
    /// lParam while every other mouse message carries client coordinates.
    /// </summary>
    public void SendMouse(int msg, nuint wParam, nint lParam)
    {
        if (_controller is null) return;

        try
        {
            var kind = (CoreWebView2MouseEventKind)msg;
            var virtualKeys = (CoreWebView2MouseEventVirtualKeys)(wParam & 0xFFFF);

            uint mouseData = 0;
            var point = new Point(unchecked((short)(lParam & 0xFFFF)),
                                  unchecked((short)((lParam >> 16) & 0xFFFF)));

            if (msg is 0x020A or 0x020E)   // WM_MOUSEWHEEL / WM_MOUSEHWHEEL
            {
                mouseData = (uint)(short)((wParam >> 16) & 0xFFFF);

                // Wheel lParam is in screen coordinates; convert to client.
                var screen = new POINT(point.X, point.Y);
                if (NativeMethods.ScreenToClient(_hwnd, ref screen))
                    point = new Point(screen.X, screen.Y);
            }
            else if (msg is 0x020B or 0x020C)   // WM_XBUTTONDOWN / WM_XBUTTONUP
            {
                mouseData = (uint)((wParam >> 16) & 0xFFFF);
            }

            _controller.SendMouseInput(kind, virtualKeys, mouseData, point);
        }
        catch (Exception ex)
        {
            Log.Trace($"SendMouseInput failed for msg 0x{msg:X}: {ex.Message}");
        }
    }

    /// <summary>
    /// Tells the page the pointer left. Without this, hover states and tooltips stay
    /// latched after the cursor leaves the panel, because no child window exists to
    /// generate WM_MOUSELEAVE for the browser.
    /// </summary>
    public void SendMouseLeave()
    {
        try
        {
            _controller?.SendMouseInput(
                CoreWebView2MouseEventKind.Leave,
                CoreWebView2MouseEventVirtualKeys.None, 0, new Point(0, 0));
        }
        catch (Exception ex)
        {
            Log.Trace($"Mouse leave failed: {ex.Message}");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            if (_controller is not null)
            {
                _controller.RootVisualTarget = null;
                _controller.Close();
            }

            _target?.SetRoot(null);
            _device?.Commit();
        }
        catch (Exception ex)
        {
            Log.Debug($"Composition host teardown: {ex.Message}");
        }

        _rootVisual = null;
        _target = null;
        _device = null;
        _controller = null;
        _webView = null;

        await Task.CompletedTask;
    }
}
