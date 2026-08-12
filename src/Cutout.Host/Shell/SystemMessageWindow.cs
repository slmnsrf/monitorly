using System.Runtime.InteropServices;
using System.Windows.Interop;
using Cutout.Diagnostics;
using Cutout.Interop;

namespace Cutout.Shell;

/// <summary>
/// A hidden window owned by the host, used for global notifications that must arrive
/// whether or not any panel exists.
///
/// This is not a convenience. The situations that matter most are exactly the ones
/// where there is no panel window to receive a message: every display disconnected
/// during an RDP session, or a panel bound to a monitor that is absent at startup.
///
/// Hidden, not message-only, and the difference is the whole reason this comment exists.
/// A message-only window (HWND_MESSAGE parent) is cheaper and tidier in every way except
/// one: <c>HWND_BROADCAST</c> only reaches top-level windows, and message-only windows are
/// not top-level. <c>TaskbarCreated</c> — the message Explorer broadcasts when it restarts,
/// and the only signal that every AppBar registration on the machine has just been thrown
/// away — was therefore never delivered. The handler for it was correct and had never once
/// run, so an Explorer restart left the band unregistered until the user restarted the app.
///
/// Targeted messages are unaffected either way; <c>WM_POWERBROADCAST</c> from
/// <c>RegisterPowerSettingNotification</c> is posted to a specific window handle and
/// reached the message-only version fine. Only the broadcast was lost.
///
/// So it is a normal top-level window that is never shown: zero size, no WS_VISIBLE,
/// WS_EX_TOOLWINDOW to keep it out of Alt+Tab and WS_EX_NOACTIVATE so it can never take
/// focus. Invisible in every way a user can observe, and reachable by a broadcast.
/// </summary>
public sealed class SystemMessageWindow : IDisposable
{
    private readonly HwndSource _source;
    private nint _displayNotifyHandle;
    private bool _disposed;

    /// <summary>Raised with true when the console display turns off, false when it comes back.</summary>
    public event EventHandler<bool>? DisplayPowerChanged;

    /// <summary>Raised when Explorer restarts, so AppBars can be re-registered.</summary>
    public event EventHandler? TaskbarCreated;

    private readonly uint _taskbarCreatedMessage;

    public nint Handle => _source.Handle;

    public SystemMessageWindow()
    {
        _source = new HwndSource(new HwndSourceParameters("Cutout.SystemMessageWindow")
        {
            // Top-level, because a broadcast cannot reach anything else. Never shown:
            // WS_VISIBLE is left out of the style, so the window is created hidden and
            // nothing ever calls Show on it.
            ParentWindow = 0,
            WindowStyle = unchecked((int)Win32.WS_POPUP),
            ExtendedWindowStyle = unchecked((int)(Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE)),
            Width = 0,
            Height = 0,
            PositionX = -32000,
            PositionY = -32000
        });

        _source.AddHook(WndProc);

        _taskbarCreatedMessage = NativeMethods.RegisterWindowMessage("TaskbarCreated");

        // Display sleep is not covered by session-lock or screensaver notifications;
        // this is the only reliable signal.
        _displayNotifyHandle = NativeMethods.RegisterPowerSettingNotification(
            _source.Handle,
            Win32.GUID_CONSOLE_DISPLAY_STATE,
            Win32.DEVICE_NOTIFY_WINDOW_HANDLE);

        if (_displayNotifyHandle == 0)
            Log.Warn("Could not subscribe to display power notifications; " +
                     "the panel will keep updating while the screen is off.");

        Log.Debug($"System message window created (hwnd=0x{_source.Handle:X}).");
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == _taskbarCreatedMessage)
        {
            Log.Info("TaskbarCreated observed by the host message window.");
            TaskbarCreated?.Invoke(this, EventArgs.Empty);
            return 0;
        }

        if (msg == Win32.WM_POWERBROADCAST && (int)wParam == Win32.PBT_POWERSETTINGCHANGE)
        {
            var setting = Marshal.PtrToStructure<POWERBROADCAST_SETTING>(lParam);
            if (setting.PowerSetting == Win32.GUID_CONSOLE_DISPLAY_STATE)
            {
                // 0 off, 1 on, 2 dimmed. Dimmed still counts as visible.
                var off = setting.Data == 0;
                Log.Info($"Console display state: {setting.Data} (off={off})");
                DisplayPowerChanged?.Invoke(this, off);
                handled = true;
                return 1;
            }
        }

        return 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_displayNotifyHandle != 0)
        {
            NativeMethods.UnregisterPowerSettingNotification(_displayNotifyHandle);
            _displayNotifyHandle = 0;
        }

        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
