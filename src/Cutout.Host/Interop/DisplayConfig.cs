using System.Runtime.InteropServices;

namespace Cutout.Interop;

/// <summary>
/// The Windows display-configuration API, for the one thing the monitor cannot be asked
/// directly: whether Windows is sending it an HDR signal.
///
/// <para>HDR is not a monitor setting. A display switches to its HDR picture mode because
/// Windows started sending HDR, so there is no VCP code to write — turning it on means
/// telling Windows, and the panel follows. That makes this the second half of
/// <see cref="Cutout.Display.MonitorControl"/>: DDC/CI for everything stored in the
/// monitor, this for the signal going to it.</para>
///
/// <para><b>The struct layouts are load-bearing.</b> Every call here identifies its target
/// by a LUID and id copied out of a <see cref="PathInfo"/>, so a layout that is even four
/// bytes short silently addresses the wrong display — or nothing, which surfaces as
/// <c>ERROR_INVALID_PARAMETER</c> rather than as visibly wrong data.
/// <see cref="PathInfo"/> is 72 bytes; the field most easily missed is the source's own
/// <c>StatusFlags</c>, without which it measures 68 and every path after the first is read
/// four bytes early.</para>
/// </summary>
internal static class DisplayConfig
{
    /// <summary>Only paths currently driving a display.</summary>
    internal const uint QdcOnlyActivePaths = 2;

    internal const int GetTargetName = 2;
    internal const int GetAdvancedColorInfo = 9;
    internal const int SetAdvancedColorState = 10;

    /// <summary>Set when the display is capable of advanced colour at all.</summary>
    internal const uint AdvancedColorSupported = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Luid
    {
        public uint Low;
        public int High;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DeviceInfoHeader
    {
        public int Type;
        public int Size;
        public Luid AdapterId;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SourceInfo
    {
        public Luid AdapterId;
        public uint Id;
        public uint ModeInfoIdx;

        /// <summary>
        /// Easy to omit and expensive to omit. Its absence makes <see cref="PathInfo"/> 68
        /// bytes instead of 72, which shifts every path but the first.
        /// </summary>
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct TargetInfo
    {
        public Luid AdapterId;
        public uint Id;
        public uint ModeInfoIdx;
        public int OutputTechnology;
        public int Rotation;
        public int Scaling;
        public uint RefreshNumerator;
        public uint RefreshDenominator;
        public int ScanLineOrdering;
        public int TargetAvailable;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PathInfo
    {
        public SourceInfo Source;
        public TargetInfo Target;
        public uint Flags;
    }

    /// <summary>
    /// A mode entry. The 48-byte union is never read here — only the array's <i>size</i>
    /// matters, because <c>QueryDisplayConfig</c> writes into it and a short element would
    /// corrupt the heap past the end.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ModeInfo
    {
        public int InfoType;
        public uint Id;
        public Luid AdapterId;
        public ulong Union0, Union1, Union2, Union3, Union4, Union5;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AdvancedColorInfo
    {
        public DeviceInfoHeader Header;
        public uint Value;
        public int ColorEncoding;
        public uint BitsPerColorChannel;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AdvancedColorState
    {
        public DeviceInfoHeader Header;
        public uint Value;
    }

    /// <summary>
    /// <c>CharSet.Unicode</c> is required. Without it the two <c>ByValTStr</c> fields
    /// marshal one byte per character, the struct measures 228 instead of 420, and the API
    /// rejects the request.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct TargetDeviceName
    {
        public DeviceInfoHeader Header;
        public uint Flags;
        public int OutputTechnology;
        public ushort EdidManufactureId;
        public ushort EdidProductCodeId;
        public uint ConnectorInstance;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string FriendlyName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DevicePath;
    }

    [DllImport("user32.dll")]
    internal static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll")]
    internal static extern int QueryDisplayConfig(
        uint flags,
        ref uint pathCount, [Out] PathInfo[] paths,
        ref uint modeCount, [Out] ModeInfo[] modes,
        nint currentTopology);

    // One entry point, distinct names. Overloads differing only by struct type are a
    // reliable way to have the wrong one selected.
    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    internal static extern int GetAdvancedColor(ref AdvancedColorInfo info);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    internal static extern int GetName(ref TargetDeviceName name);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigSetDeviceInfo")]
    internal static extern int SetAdvancedColor(ref AdvancedColorState state);
}
