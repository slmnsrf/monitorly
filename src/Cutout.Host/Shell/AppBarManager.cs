using System.Windows.Threading;
using Cutout.Diagnostics;
using Cutout.Interop;

namespace Cutout.Shell;

public enum PanelEdge { Left, Top, Right, Bottom }

/// <summary>
/// Owns the AppBar reservation lifecycle for exactly one panel window.
///
/// The single most common failure in this class of application is the work-area
/// feedback loop (spec 3.4): registering an AppBar changes the work area, which
/// fires ABN_POSCHANGED, which naive code handles by repositioning, which changes
/// the work area again, forever. Four guards, all mandatory:
///
///   1. Cache the last applied rect. Return early when nothing actually changed.
///   2. Debounce work-area handling at 250ms.
///   3. Never call ABM_SETPOS synchronously from inside a message handler.
///      Everything goes through the dispatcher.
///   4. A reentrancy flag around every SHAppBarMessage call.
/// </summary>
public sealed class AppBarManager : IDisposable
{
    private const int DebounceMs = 250;

    private readonly nint _hwnd;
    private readonly string _panelId;
    private readonly DispatcherTimer _debounce;

    private PanelEdge _edge;
    private double _thicknessDip;
    private RECT _monitorBounds;

    /// <summary>Guard 1: the rect we last actually applied, in physical pixels.</summary>
    private RECT _lastAppliedRect;
    private bool _hasAppliedRect;

    /// <summary>Guard 4: reentrancy flag around SHAppBarMessage.</summary>
    private bool _inAppBarCall;

    private bool _registered;
    private bool _disposed;

    /// <summary>The private message the shell uses to deliver ABN_* notifications.</summary>
    public uint CallbackMessage { get; }

    /// <summary>Registered so we can re-register the AppBar after an Explorer restart.</summary>
    public uint TaskbarCreatedMessage { get; }

    /// <summary>The rect the window actually occupies, as returned by ABM_SETPOS.</summary>
    public RECT CurrentRect => _hasAppliedRect ? _appliedWindowRect : default;
    private RECT _appliedWindowRect;
    public bool IsRegistered => _registered;

    /// <summary>Counters surfaced by --diagnostics and asserted by the M1 flicker test.</summary>
    public int PosChangedCount { get; private set; }
    public int RepositionCount { get; private set; }
    public int SuppressedCount { get; private set; }

    public AppBarManager(nint hwnd, string panelId, PanelEdge edge, double thicknessDip, RECT monitorBounds)
    {
        _hwnd = hwnd;
        _panelId = panelId;
        _edge = edge;
        _thicknessDip = thicknessDip;
        _monitorBounds = monitorBounds;

        // A per-instance callback message. RegisterWindowMessage returns the same
        // value for the same string process-wide, which is fine: we filter by hwnd.
        CallbackMessage = NativeMethods.RegisterWindowMessage($"CutoutAppBar_{panelId}");
        TaskbarCreatedMessage = NativeMethods.RegisterWindowMessage("TaskbarCreated");

        // Guard 2: debounce. Fires once, 250ms after the last work-area event.
        _debounce = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(DebounceMs)
        };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            ApplyPosition("debounced");
        };
    }

    // ------------------------------------------------------------- registration

    public void Register()
    {
        if (_registered || _disposed) return;

        var abd = APPBARDATA.Create(_hwnd);
        abd.uCallbackMessage = CallbackMessage;

        var result = NativeMethods.SHAppBarMessage(Win32.ABM_NEW, ref abd);
        _registered = result != 0;

        Log.AppBar(_panelId, "ABM_NEW", $"result={result} callbackMsg=0x{CallbackMessage:X4}");

        if (!_registered)
        {
            Log.Warn($"[{_panelId}] ABM_NEW failed. The panel will float without reserving work area.");
            return;
        }

        ApplyPosition("initial-register");
    }

    /// <summary>
    /// Removes the reservation and restores the work area. Must run on clean shutdown,
    /// otherwise the user is left with a permanently shrunk desktop until the next
    /// Explorer restart reaps the stale AppBar.
    /// </summary>
    public void Unregister()
    {
        if (!_registered) return;

        _debounce.Stop();

        var abd = APPBARDATA.Create(_hwnd);
        NativeMethods.SHAppBarMessage(Win32.ABM_REMOVE, ref abd);
        _registered = false;
        _hasAppliedRect = false;

        Log.AppBar(_panelId, "ABM_REMOVE", "work area released");
    }

    /// <summary>Explorer restarted; every AppBar registration in the session was lost.</summary>
    public void ReregisterAfterExplorerRestart()
    {
        Log.Info($"[{_panelId}] TaskbarCreated received. Re-registering AppBar.");
        _registered = false;
        _hasAppliedRect = false;
        Register();
    }

    // ---------------------------------------------------------------- geometry

    public void UpdateGeometry(PanelEdge edge, double thicknessDip, RECT monitorBounds)
    {
        _edge = edge;
        _thicknessDip = thicknessDip;
        _monitorBounds = monitorBounds;
        ScheduleReposition("geometry-changed");
    }

    /// <summary>
    /// Guard 3: everything that could touch ABM_SETPOS is funnelled through here,
    /// which posts to the dispatcher rather than acting inside the message handler.
    /// </summary>
    public void ScheduleReposition(string reason)
    {
        if (_disposed || !_registered) return;

        Log.Trace($"[{_panelId}] reposition scheduled: {reason}");
        _debounce.Stop();
        _debounce.Start();
    }

    private uint EdgeToAbe() => _edge switch
    {
        PanelEdge.Left => Win32.ABE_LEFT,
        PanelEdge.Top => Win32.ABE_TOP,
        PanelEdge.Right => Win32.ABE_RIGHT,
        PanelEdge.Bottom => Win32.ABE_BOTTOM,
        _ => Win32.ABE_RIGHT
    };

    private int ThicknessPx()
    {
        // AppBar rects are physical pixels. Config is DIP. Convert using the DPI of
        // the monitor this panel lives on, not the primary monitor's.
        var dpi = MonitorResolver.GetDpiForRect(_monitorBounds);
        return (int)Math.Round(_thicknessDip * dpi / 96.0);
    }

    /// <summary>The full-edge band we want, before the shell gets a say.</summary>
    private RECT DesiredRect()
    {
        var t = ThicknessPx();
        var m = _monitorBounds;

        return _edge switch
        {
            PanelEdge.Left => new RECT { Left = m.Left, Top = m.Top, Right = m.Left + t, Bottom = m.Bottom },
            PanelEdge.Right => new RECT { Left = m.Right - t, Top = m.Top, Right = m.Right, Bottom = m.Bottom },
            PanelEdge.Top => new RECT { Left = m.Left, Top = m.Top, Right = m.Right, Bottom = m.Top + t },
            PanelEdge.Bottom => new RECT { Left = m.Left, Top = m.Bottom - t, Right = m.Right, Bottom = m.Bottom },
            _ => new RECT { Left = m.Right - t, Top = m.Top, Right = m.Right, Bottom = m.Bottom }
        };
    }

    /// <summary>
    /// ABM_QUERYPOS slides the rect off other AppBars but does not preserve our
    /// thickness, so we re-pin the far edge against the near edge it gave us.
    /// </summary>
    private RECT PinThickness(RECT queried)
    {
        var t = ThicknessPx();
        var r = queried;

        switch (_edge)
        {
            case PanelEdge.Left: r.Right = r.Left + t; break;
            case PanelEdge.Right: r.Left = r.Right - t; break;
            case PanelEdge.Top: r.Bottom = r.Top + t; break;
            case PanelEdge.Bottom: r.Top = r.Bottom - t; break;
        }
        return r;
    }

    // ------------------------------------------------------------ the hot path

    private void ApplyPosition(string reason)
    {
        if (_disposed || !_registered) return;

        // Guard 4: reentrancy. SHAppBarMessage can pump messages, which can re-enter
        // this method through ABN_POSCHANGED. Without this flag that is an infinite loop.
        if (_inAppBarCall)
        {
            Log.Trace($"[{_panelId}] ApplyPosition reentered ({reason}), suppressed.");
            SuppressedCount++;
            return;
        }

        _inAppBarCall = true;
        try
        {
            var desired = DesiredRect();

            var abd = APPBARDATA.Create(_hwnd);
            abd.uEdge = EdgeToAbe();
            abd.rc = desired;

            NativeMethods.SHAppBarMessage(Win32.ABM_QUERYPOS, ref abd);
            var queried = PinThickness(abd.rc);

            // Guard 1, the one that actually breaks the feedback loop. If the shell
            // would place us exactly where we already are, do not call ABM_SETPOS at
            // all. ABM_SETPOS is what mutates the work area and re-fires ABN_POSCHANGED.
            if (_hasAppliedRect && queried.EqualsRect(_lastAppliedRect))
            {
                SuppressedCount++;
                Log.Trace($"[{_panelId}] no-op reposition suppressed ({reason}), rect unchanged {queried}");
                return;
            }

            var before = _hasAppliedRect ? _lastAppliedRect.ToString() : "<none>";

            abd.rc = queried;
            NativeMethods.SHAppBarMessage(Win32.ABM_SETPOS, ref abd);
            var final = abd.rc;

            NativeMethods.SetWindowPos(
                _hwnd, Win32.HWND_TOPMOST,
                final.Left, final.Top, final.Width, final.Height,
                Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);

            var confirm = APPBARDATA.Create(_hwnd);
            NativeMethods.SHAppBarMessage(Win32.ABM_WINDOWPOSCHANGED, ref confirm);

            // Store the *queried* rect, not the final one. Guard 1 compares the next
            // ABM_QUERYPOS result against this, so storing what ABM_SETPOS returned would
            // mismatch on the following notification whenever the shell adjusts the rect
            // during SETPOS — costing an extra reposition every cycle.
            _lastAppliedRect = queried;
            _appliedWindowRect = final;
            _hasAppliedRect = true;
            RepositionCount++;

            // Spec section 10: log every AppBar message with before and after rect.
            Log.AppBar(_panelId, "ABM_SETPOS", $"reason={reason} before={before} after={final}");
        }
        finally
        {
            _inAppBarCall = false;
        }
    }

    // ------------------------------------------------------------ message hook

    /// <summary>
    /// Called from the panel window's WndProc. Returns true when handled.
    /// Does no work inline beyond bookkeeping; all repositioning is deferred.
    /// </summary>
    public bool HandleMessage(int msg, nint wParam, nint lParam)
    {
        if (_disposed) return false;

        if (msg == TaskbarCreatedMessage)
        {
            ReregisterAfterExplorerRestart();
            return true;
        }

        if (msg != CallbackMessage) return false;

        switch ((int)wParam)
        {
            case Win32.ABN_POSCHANGED:
                PosChangedCount++;
                Log.Trace($"[{_panelId}] ABN_POSCHANGED #{PosChangedCount}");
                // Guard 3: never reposition inline. Debounce and let the dispatcher run it.
                ScheduleReposition("ABN_POSCHANGED");
                return true;

            case Win32.ABN_FULLSCREENAPP:
                Log.Info($"[{_panelId}] ABN_FULLSCREENAPP entering={lParam != 0}");
                FullscreenAppChanged?.Invoke(this, lParam != 0);
                return true;

            case Win32.ABN_WINDOWARRANGE:
                // lParam != 0 means arrange is beginning, 0 means it finished.
                if (lParam == 0) ScheduleReposition("ABN_WINDOWARRANGE-end");
                return true;

            case Win32.ABN_STATECHANGE:
                return true;
        }

        return false;
    }

    /// <summary>Raised when the shell reports a fullscreen application entering or leaving.</summary>
    public event EventHandler<bool>? FullscreenAppChanged;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _debounce.Stop();
        Unregister();
    }
}
