using Cutout.Diagnostics;
using Cutout.Interop;

namespace Cutout.Shell;

/// <summary>
/// One physical display, identified by a stable device interface path.
/// </summary>
public sealed record MonitorInfo(
    string DevicePath,     // \\?\DISPLAY#GSM5B09#5&...  stable across replug
    string DeviceName,     // \\.\DISPLAY1               reorders, do not persist
    string FriendlyName,   // "LG Ultra HD"
    RECT Bounds,
    RECT WorkArea,
    bool IsPrimary,
    uint Dpi)
{
    public double Scale => Dpi / 96.0;

    public override string ToString() =>
        $"{FriendlyName} [{DeviceName}] {Bounds.Width}x{Bounds.Height} @ ({Bounds.Left},{Bounds.Top}) " +
        $"dpi={Dpi} ({Scale:P0}){(IsPrimary ? " PRIMARY" : "")}";
}

/// <summary>
/// Enumerates displays and resolves the device path that config persists.
///
/// Spec section 5: monitor identity must use device path, not index. Display indices
/// reorder when monitors are replugged or a GPU driver updates, which silently moves
/// the panel to the wrong screen.
/// </summary>
public static class MonitorResolver
{
    public static unsafe IReadOnlyList<MonitorInfo> Enumerate()
    {
        var handles = new List<nint>();

        // The callback must stay alive for the duration of the call.
        NativeMethods.MonitorEnumProc callback = (hMonitor, _, _, _) =>
        {
            handles.Add(hMonitor);
            return true;
        };

        NativeMethods.EnumDisplayMonitors(0, 0, callback, 0);
        GC.KeepAlive(callback);

        // \\.\DISPLAY1 -> (device path, friendly name), built once per enumeration.
        var pathsByDeviceName = BuildDevicePathMap();

        var monitors = new List<MonitorInfo>(handles.Count);

        foreach (var h in handles)
        {
            var mi = MONITORINFOEX.Create();
            if (!NativeMethods.GetMonitorInfo(h, &mi)) continue;

            var deviceName = mi.DeviceName;
            pathsByDeviceName.TryGetValue(deviceName, out var ids);

            NativeMethods.GetDpiForMonitor(h, MonitorDpiType.Effective, out var dpiX, out _);
            if (dpiX == 0) dpiX = 96;

            monitors.Add(new MonitorInfo(
                DevicePath: ids.path ?? deviceName,
                DeviceName: deviceName,
                FriendlyName: string.IsNullOrWhiteSpace(ids.friendly) ? deviceName : ids.friendly,
                Bounds: mi.rcMonitor,
                WorkArea: mi.rcWork,
                IsPrimary: (mi.dwFlags & Win32.MONITORINFOF_PRIMARY) != 0,
                Dpi: dpiX));
        }

        return monitors;
    }

    private static unsafe Dictionary<string, (string? path, string? friendly)> BuildDevicePathMap()
    {
        var map = new Dictionary<string, (string?, string?)>(StringComparer.OrdinalIgnoreCase);

        for (uint adapterIndex = 0; ; adapterIndex++)
        {
            var adapter = DISPLAY_DEVICE.Create();
            if (!NativeMethods.EnumDisplayDevices(null, adapterIndex, &adapter, 0)) break;

            if ((adapter.StateFlags & Win32.DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) == 0) continue;

            var adapterName = adapter.NameOf;   // \\.\DISPLAY1

            // Index 0 is the monitor attached to this adapter output.
            var monitor = DISPLAY_DEVICE.Create();
            fixed (char* namePtr = adapterName)
            {
                if (!NativeMethods.EnumDisplayDevices(
                        namePtr, 0, &monitor, Win32.EDD_GET_DEVICE_INTERFACE_NAME))
                    continue;
            }

            map[adapterName] = (monitor.IdOf, monitor.StringOf);
        }

        return map;
    }

    /// <summary>
    /// Resolves the configured monitor.
    ///
    /// A panel with <b>no</b> configured device path means "wherever is sensible", so it
    /// resolves to the primary display. A panel <b>with</b> a device path that no longer
    /// resolves returns null instead of falling back: silently relocating a panel onto
    /// the primary display would carve a band out of the user's main screen because they
    /// unplugged a secondary one. The caller parks it until the display returns.
    ///
    /// <paramref name="allowPrimaryFallback"/> exists for read-only callers such as
    /// diagnostics, which would rather show a best guess than nothing.
    /// </summary>
    public static MonitorInfo? Resolve(
        string? devicePath,
        IReadOnlyList<MonitorInfo> monitors,
        bool allowPrimaryFallback = false)
    {
        if (monitors.Count == 0) return null;

        if (string.IsNullOrWhiteSpace(devicePath))
            return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];

        var exact = monitors.FirstOrDefault(m =>
            string.Equals(m.DevicePath, devicePath, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;

        // A driver update can rewrite the instance suffix while the hardware ID
        // (DISPLAY#GSM5B09) stays put. Match on that prefix before giving up.
        var hardwareId = HardwareIdOf(devicePath);
        if (hardwareId is not null)
        {
            var partial = monitors.FirstOrDefault(m => HardwareIdOf(m.DevicePath) == hardwareId);
            if (partial is not null)
            {
                Log.Warn($"Monitor device path changed but hardware ID '{hardwareId}' matched. " +
                         $"Using {partial.FriendlyName}. Config should be updated.");
                return partial;
            }
        }

        if (!allowPrimaryFallback) return null;

        Log.Warn($"Configured monitor '{devicePath}' not found among {monitors.Count} display(s).");
        return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
    }

    /// <summary>\\?\DISPLAY#GSM5B09#5&amp;abc&amp;0&amp;UID1 -> DISPLAY#GSM5B09</summary>
    private static string? HardwareIdOf(string devicePath)
    {
        var parts = devicePath.TrimStart('\\', '?').Split('#');
        return parts.Length >= 2 ? $"{parts[0]}#{parts[1]}" : null;
    }

    /// <summary>DPI of whichever monitor contains the centre of the given rect.</summary>
    public static uint GetDpiForRect(RECT rect)
    {
        var centre = new POINT(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
        var hMonitor = NativeMethods.MonitorFromPoint(centre, Win32.MONITOR_DEFAULTTONEAREST);
        if (hMonitor == 0) return 96;

        var hr = NativeMethods.GetDpiForMonitor(hMonitor, MonitorDpiType.Effective, out var dpiX, out _);
        return hr == 0 && dpiX > 0 ? dpiX : 96;
    }
}
