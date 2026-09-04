using System.Runtime.InteropServices;

namespace Cutout.Interop;

/// <summary>
/// The Monitor Configuration API: reading and writing a display's own settings over DDC/CI.
///
/// This is the one place in Monitorly that talks <i>to</i> hardware rather than about it.
/// Everything else here observes — sensors, weather, battery levels — and a panel that only
/// ever reads cannot break anything it looks at. A VCP write can, so the surface is kept
/// deliberately small: find a monitor, read a code, write a code.
///
/// <para><b>Why dxva2 and not WMI.</b> <c>WmiMonitorBrightness</c> covers brightness on
/// laptop panels and nothing else. Desktop monitors expose their whole OSD — presets, gamma,
/// vendor features — as VCP codes over the display cable, and dxva2 is the only Win32 route
/// to them. The vendor codes above <c>0xE0</c> are where the interesting settings live, and
/// they are undocumented by construction: what they mean is discovered per model, never
/// assumed. Monitorly therefore stores codes in config rather than naming any of them here.</para>
///
/// <para><b>Handles are not cached.</b> A physical monitor handle is invalidated by a
/// resolution change, a cable swap, a GPU driver reset and a wake from sleep — all routine
/// on a machine with four displays. Opening and destroying per operation costs a few
/// milliseconds on a path that runs on a click, which is the right trade against a handle
/// that goes stale in the background and fails the next time it matters.</para>
/// </summary>
internal static class Dxva2
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    /// <summary>
    /// A monitor handle plus the description string the driver reports for it.
    ///
    /// The description is how a mode in config names the display it means ("XG27"). It is
    /// not a stable identifier in any formal sense, but it is the only human-readable one
    /// the API offers, and matching it as a substring is what lets a user write a name they
    /// recognise instead of a device path.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct PhysicalMonitor
    {
        public nint Handle;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
    }

    internal delegate bool MonitorEnumProc(nint monitor, nint hdc, ref Rect clip, nint data);

    [DllImport("user32.dll")]
    internal static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorEnumProc callback, nint data);

    [DllImport("dxva2.dll", SetLastError = true)]
    internal static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint monitor, ref uint count);

    [DllImport("dxva2.dll", SetLastError = true)]
    internal static extern bool GetPhysicalMonitorsFromHMONITOR(
        nint monitor, uint count, [Out] PhysicalMonitor[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    internal static extern bool DestroyPhysicalMonitors(uint count, [In] PhysicalMonitor[] monitors);

    /// <summary>
    /// Reads one VCP code. <paramref name="current"/> is the live value,
    /// <paramref name="max"/> the largest the monitor will accept.
    /// </summary>
    [DllImport("dxva2.dll", SetLastError = true)]
    internal static extern bool GetVCPFeatureAndVCPFeatureReply(
        nint monitor, byte code, out uint type, out uint current, out uint max);

    /// <summary>Writes one VCP code. The monitor may simply ignore a value it dislikes.</summary>
    [DllImport("dxva2.dll", SetLastError = true)]
    internal static extern bool SetVCPFeature(nint monitor, byte code, uint value);
}
