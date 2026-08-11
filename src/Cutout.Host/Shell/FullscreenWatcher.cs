using System.Windows.Threading;
using Cutout.Diagnostics;
using Cutout.Interop;

namespace Cutout.Shell;

/// <summary>
/// Detects a fullscreen application and applies the configured policy (spec 3.2).
///
/// Exclusive fullscreen DirectX is not solvable: that application owns the display
/// pipeline and nothing composited by DWM appears over it. This watcher exists for
/// the murkier case, borderless-fullscreen windows that size to raw monitor bounds
/// instead of the work area and therefore cover a panel that would otherwise be safe.
///
/// Polls at 2000ms deliberately. This must never run per frame.
/// </summary>
public sealed class FullscreenWatcher : IDisposable
{
    private readonly DispatcherTimer _timer;
    private UserNotificationState _last = UserNotificationState.AcceptsNotifications;

    /// <summary>Raised when the fullscreen state changes. True means a fullscreen app is active.</summary>
    public event EventHandler<bool>? StateChanged;

    public bool IsFullscreenActive { get; private set; }

    public FullscreenWatcher(Dispatcher dispatcher, int intervalMs = 2000)
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(Math.Max(500, intervalMs))
        };
        _timer.Tick += (_, _) => Poll();
    }

    public void Start() => _timer.Start();
    public void Stop() => _timer.Stop();

    private void Poll()
    {
        var hr = NativeMethods.SHQueryUserNotificationState(out var state);
        if (hr != 0) return;

        if (state == _last) return;
        _last = state;

        // QUNS_BUSY means a fullscreen app that is not D3D (a presentation, a video
        // player). QUNS_RUNNING_D3D_FULL_SCREEN is the exclusive-fullscreen game case.
        var active = state is UserNotificationState.Busy
                            or UserNotificationState.RunningD3dFullScreen
                            or UserNotificationState.PresentationMode;

        if (active == IsFullscreenActive) return;

        IsFullscreenActive = active;
        Log.Info($"Fullscreen state changed: {state} (active={active})");
        StateChanged?.Invoke(this, active);
    }

    public void Dispose() => _timer.Stop();
}
