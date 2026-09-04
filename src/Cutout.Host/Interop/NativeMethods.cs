using System.Runtime.InteropServices;

namespace Cutout.Interop;

/// <summary>
/// Every P/Invoke in the application lives here (spec section 10).
/// Uses LibraryImport source generators rather than DllImport.
/// </summary>
internal static partial class NativeMethods
{
    // ---------------------------------------------------------------- shell32

    [LibraryImport("shell32.dll", EntryPoint = "SHAppBarMessage")]
    internal static partial nuint SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

    [LibraryImport("shell32.dll", EntryPoint = "SHQueryUserNotificationState")]
    internal static partial int SHQueryUserNotificationState(out UserNotificationState state);

    // ----------------------------------------------------------------- user32

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint RegisterWindowMessage(string lpString);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    internal static partial nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    internal static partial nint GetWindowLongPtr(nint hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowPos")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowPos(
        nint hWnd, nint hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowRect")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetWindowRect(nint hWnd, out RECT lpRect);

    [LibraryImport("user32.dll", EntryPoint = "MonitorFromWindow")]
    internal static partial nint MonitorFromWindow(nint hwnd, uint dwFlags);

    [LibraryImport("user32.dll", EntryPoint = "MonitorFromPoint")]
    internal static partial nint MonitorFromPoint(POINT pt, uint dwFlags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static unsafe partial bool GetMonitorInfo(nint hMonitor, MONITORINFOEX* lpmi);

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplayMonitors")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnumDisplayMonitors(
        nint hdc, nint lprcClip, MonitorEnumProc lpfnEnum, nint dwData);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate bool MonitorEnumProc(nint hMonitor, nint hdc, nint lprcMonitor, nint dwData);

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplayDevicesW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static unsafe partial bool EnumDisplayDevices(
        char* lpDevice, uint iDevNum, DISPLAY_DEVICE* lpDisplayDevice, uint dwFlags);

    [LibraryImport("user32.dll", EntryPoint = "GetDpiForWindow")]
    internal static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SystemParametersInfo(
        uint uiAction, uint uiParam, ref RECT pvParam, uint fWinIni);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint FindWindow(string? lpClassName, string? lpWindowName);

    [LibraryImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    internal static partial nint GetForegroundWindow();

    // ------------------------------------------------------------------ shcore

    [LibraryImport("shcore.dll", EntryPoint = "GetDpiForMonitor")]
    internal static partial int GetDpiForMonitor(
        nint hmonitor, MonitorDpiType dpiType, out uint dpiX, out uint dpiY);

    /// <summary>
    /// Subscribes an HWND to a power setting, e.g. GUID_CONSOLE_DISPLAY_STATE, which is
    /// the only reliable signal that the display has actually gone dark. Screensaver and
    /// session-lock notifications do not cover display sleep.
    /// </summary>
    [LibraryImport("user32.dll", EntryPoint = "RegisterPowerSettingNotification")]
    internal static partial nint RegisterPowerSettingNotification(
        nint hRecipient, in Guid PowerSettingGuid, uint Flags);

    [LibraryImport("user32.dll", EntryPoint = "UnregisterPowerSettingNotification")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnregisterPowerSettingNotification(nint Handle);

    // ------------------------------------------------- raw window creation (spike)

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateWindowEx(
        uint dwExStyle, string lpClassName, string? lpWindowName, uint dwStyle,
        int X, int Y, int nWidth, int nHeight,
        nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

    [LibraryImport("user32.dll", EntryPoint = "DestroyWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyWindow(nint hWnd);

    [LibraryImport("user32.dll", EntryPoint = "WindowFromPoint")]
    internal static partial nint WindowFromPoint(POINT point);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GetClassName(nint hWnd, [Out] char[] lpClassName, int nMaxCount);

    [LibraryImport("user32.dll", EntryPoint = "ShowWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ShowWindow(nint hWnd, int nCmdShow);

    [LibraryImport("user32.dll", EntryPoint = "ScreenToClient")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ScreenToClient(nint hWnd, ref POINT lpPoint);

    /// <summary>Virtual key code for either Shift.</summary>
    internal const int VkShift = 0x10;

    /// <summary>
    /// The state of a key as of the message being handled, rather than right now.
    ///
    /// That is the correct question for a modifier read while dispatching a click:
    /// <c>GetAsyncKeyState</c> answers about the present, so a Shift released in the moment
    /// between the click and the handler would change the answer.
    /// </summary>
    [LibraryImport("user32.dll", EntryPoint = "GetKeyState")]
    internal static partial short GetKeyState(int virtualKey);

    [LibraryImport("user32.dll", EntryPoint = "GetCursorPos")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCursorPos(out POINT lpPoint);

    [LibraryImport("user32.dll", EntryPoint = "SetCapture")]
    internal static partial nint SetCapture(nint hWnd);

    [LibraryImport("user32.dll", EntryPoint = "ReleaseCapture")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ReleaseCapture();

    [LibraryImport("user32.dll", EntryPoint = "SetCursor")]
    internal static partial nint SetCursor(nint hCursor);

    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PeekMessage(
        out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    internal static partial nint DispatchMessage(in MSG lpMsg);

    [LibraryImport("user32.dll", EntryPoint = "UpdateWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UpdateWindow(nint hWnd);

    [LibraryImport("user32.dll", EntryPoint = "IsWindowVisible")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(nint hWnd);

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(
        uint uiAction, uint uiParam, ref int pvParam, uint fWinIni);

    private const uint SPI_GETSCREENREADER = 0x0046;

    /// <summary>
    /// True when a screen reader is running.
    ///
    /// This is the flag Narrator, NVDA and JAWS all set, and it is the documented way for
    /// an application to know it should present itself differently. Cutout uses it to stay
    /// on the accessible native renderer rather than switching to the HTML one, whose
    /// automation tree is unreachable through the managed WebView2 SDK.
    ///
    /// Not cached: a user can start Narrator at any time, and the answer has to be current
    /// when it is asked.
    /// </summary>
    internal static bool IsScreenReaderRunning()
    {
        var running = 0;
        return SystemParametersInfo(SPI_GETSCREENREADER, 0, ref running, 0) && running != 0;
    }

    [LibraryImport("user32.dll", EntryPoint = "SetLayeredWindowAttributes")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetLayeredWindowAttributes(nint hwnd, uint crKey, byte bAlpha, uint dwFlags);

    // ---------------------------------------------------------------- kernel32

    /// <summary>
    /// CPU load without a performance counter or a kernel driver. Kernel time
    /// includes idle time, so load = 1 - idleDelta / (kernelDelta + userDelta).
    /// </summary>
    [LibraryImport("kernel32.dll", EntryPoint = "GetSystemTimes")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetSystemTimes(
        out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    /// <summary>
    /// Physically installed RAM, in kilobytes — read from SMBIOS, not from what the OS
    /// kept for itself.
    ///
    /// GlobalMemoryStatusEx reports usable physical memory, which on a 32 GB machine is
    /// about 31.1 GB once the firmware and integrated graphics have taken their share.
    /// That is the right number for "how much is left", and the wrong one for "out of how
    /// much" — nobody thinks of their machine as having 31.1 GB.
    /// </summary>
    [LibraryImport("kernel32.dll", EntryPoint = "GetPhysicallyInstalledSystemMemory")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetPhysicallyInstalledSystemMemory(out ulong totalKilobytes);

    [LibraryImport("kernel32.dll", EntryPoint = "GlobalMemoryStatusEx")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    // ---------------------------------------------------------------- service

    // Starting the sensor service, which is registered demand-start with a security
    // descriptor widened just enough to let the unelevated UI start it. That widening is
    // the entire reason elevation is a one-time install step rather than a prompt on every
    // launch, so this path must never need administrator rights.

    [LibraryImport("advapi32.dll", EntryPoint = "OpenSCManagerW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial nint OpenSCManager(string? machineName, string? databaseName, uint access);

    [LibraryImport("advapi32.dll", EntryPoint = "OpenServiceW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial nint OpenService(nint scManager, string serviceName, uint access);

    [LibraryImport("advapi32.dll", EntryPoint = "StartServiceW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool StartService(nint service, uint argc, nint argv);

    [LibraryImport("advapi32.dll", EntryPoint = "CloseServiceHandle", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseServiceHandle(nint handle);

    // ------------------------------------------------------------------ smbios

    /// <summary>
    /// The raw SMBIOS table, which is where memory speed lives.
    ///
    /// Nothing else exposes it. LibreHardwareMonitor reports a GPU's memory clock but not
    /// the system's, and the performance counters have no equivalent — the figure is
    /// firmware data about the installed DIMMs, not a sensor reading, so it is read once
    /// and never polled.
    ///
    /// Called with a null buffer to learn the size, then again to fill it.
    /// </summary>
    [LibraryImport("kernel32.dll", EntryPoint = "GetSystemFirmwareTable", SetLastError = true)]
    internal static partial uint GetSystemFirmwareTable(
        uint provider, uint tableId, [Out] byte[]? buffer, uint bufferSize);

    /// <summary>'RSMB' — the raw SMBIOS firmware table provider.</summary>
    internal const uint RawSmbiosProvider = 0x52534D42;

    // -------------------------------------------------------------- cpu clock

    /// <summary>
    /// Nominal processor frequency, among other things.
    ///
    /// Only <c>MaxMhz</c> is worth reading. <c>CurrentMhz</c> from this API reports the
    /// nominal figure unchanged on modern Windows — measured on a 9800X3D it sat at 4700
    /// across every sample while the machine was demonstrably boosting — so it is a
    /// constant wearing the name of a reading.
    /// </summary>
    [LibraryImport("powrprof.dll", EntryPoint = "CallNtPowerInformation")]
    internal static partial int CallNtPowerInformation(
        int informationLevel, nint inputBuffer, uint inputBufferLength,
        [Out] byte[] outputBuffer, uint outputBufferLength);

    /// <summary>ProcessorInformation, for <see cref="CallNtPowerInformation"/>.</summary>
    internal const int ProcessorInformation = 11;

    // Performance counters, through PDH.
    //
    // PdhAddEnglishCounter, never PdhAddCounter: counter names are localised in the
    // registry, so "% Processor Performance" is a different string on a German or Turkish
    // Windows and the counter would simply not be found. The English variant resolves
    // against the invariant names on every locale.

    [LibraryImport("pdh.dll", EntryPoint = "PdhOpenQueryW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint PdhOpenQuery(string? dataSource, nint userData, out nint query);

    [LibraryImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint PdhAddEnglishCounter(
        nint query, string counterPath, nint userData, out nint counter);

    [LibraryImport("pdh.dll", EntryPoint = "PdhCollectQueryData")]
    internal static partial uint PdhCollectQueryData(nint query);

    [LibraryImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterValue")]
    internal static partial uint PdhGetFormattedCounterValue(
        nint counter, uint format, out uint counterType, out PDH_FMT_COUNTERVALUE value);

    [LibraryImport("pdh.dll", EntryPoint = "PdhCloseQuery")]
    internal static partial uint PdhCloseQuery(nint query);

    // -------------------------------------------------------------------- dwm

    [LibraryImport("dwmapi.dll", EntryPoint = "DwmExtendFrameIntoClientArea")]
    internal static partial int DwmExtendFrameIntoClientArea(nint hWnd, ref MARGINS pMarInset);

    [LibraryImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
    internal static partial int DwmSetWindowAttribute(
        nint hwnd, uint dwAttribute, ref int pvAttribute, uint cbAttribute);
}

// ===================================================================== structs

// RECT and POINT are public because they appear on the public surface of
// MonitorInfo and AppBarManager. Everything else in this file stays internal.
[StructLayout(LayoutKind.Sequential)]
public struct RECT
{
    public int Left, Top, Right, Bottom;

    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;

    public readonly bool EqualsRect(in RECT o) =>
        Left == o.Left && Top == o.Top && Right == o.Right && Bottom == o.Bottom;

    public override readonly string ToString() =>
        $"({Left},{Top})-({Right},{Bottom}) {Width}x{Height}";
}

[StructLayout(LayoutKind.Sequential)]
public struct POINT
{
    public int X, Y;
    public POINT(int x, int y) { X = x; Y = y; }
}

[StructLayout(LayoutKind.Sequential)]
internal struct MSG
{
    public nint hwnd;
    public uint message;
    public nuint wParam;
    public nint lParam;
    public uint time;
    public POINT pt;
    public uint lPrivate;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MARGINS
{
    public int Left, Right, Top, Bottom;
}

/// <summary>FILETIME as a pair of DWORDs, kept blittable for LibraryImport.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FILETIME
{
    public uint dwLowDateTime;
    public uint dwHighDateTime;

    public readonly ulong Ticks => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
}

/// <summary>
/// POWERBROADCAST_SETTING header. The variable-length Data follows in memory; for
/// GUID_CONSOLE_DISPLAY_STATE it is a single byte.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct POWERBROADCAST_SETTING
{
    public Guid PowerSetting;
    public uint DataLength;
    public byte Data;
}

/// <summary>
/// A PDH counter sample. The union is declared as its double member only, because that is
/// the one format this app ever asks for.
/// </summary>
[StructLayout(LayoutKind.Explicit)]
internal struct PDH_FMT_COUNTERVALUE
{
    [FieldOffset(0)] public uint CStatus;

    // Offset 8, not 4: the union is aligned to eight bytes on x64, so a double packed at
    // four would read half of CStatus and half of the value.
    [FieldOffset(8)] public double doubleValue;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MEMORYSTATUSEX
{
    public uint dwLength;
    public uint dwMemoryLoad;
    public ulong ullTotalPhys;
    public ulong ullAvailPhys;
    public ulong ullTotalPageFile;
    public ulong ullAvailPageFile;
    public ulong ullTotalVirtual;
    public ulong ullAvailVirtual;
    public ulong ullAvailExtendedVirtual;

    public static MEMORYSTATUSEX Create() =>
        new() { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
}

/// <summary>
/// APPBARDATA. cbSize must be set before every call.
/// lParam carries the edge for ABN_* callbacks and the autohide flag elsewhere.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct APPBARDATA
{
    public uint cbSize;
    public nint hWnd;
    public uint uCallbackMessage;
    public uint uEdge;
    public RECT rc;
    public nint lParam;

    public static APPBARDATA Create(nint hwnd) => new()
    {
        cbSize = (uint)Marshal.SizeOf<APPBARDATA>(),
        hWnd = hwnd
    };
}

/// <summary>
/// MONITORINFOEXW. Uses a fixed buffer so the struct stays blittable for LibraryImport.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MONITORINFOEX
{
    public uint cbSize;
    public RECT rcMonitor;
    public RECT rcWork;
    public uint dwFlags;
    public fixed char szDevice[32];

    public static MONITORINFOEX Create() => new() { cbSize = (uint)sizeof(MONITORINFOEX) };

    public string DeviceName
    {
        get { fixed (char* p = szDevice) return new string(p); }
    }
}

/// <summary>
/// DISPLAY_DEVICEW. Fixed buffers keep it blittable.
/// DeviceID with EDD_GET_DEVICE_INTERFACE_NAME is the stable per-monitor identity
/// we persist in config, because display indices reorder on replug (spec section 5).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DISPLAY_DEVICE
{
    public uint cb;
    public fixed char DeviceName[32];
    public fixed char DeviceString[128];
    public uint StateFlags;
    public fixed char DeviceID[128];
    public fixed char DeviceKey[128];

    public static DISPLAY_DEVICE Create() => new() { cb = (uint)sizeof(DISPLAY_DEVICE) };

    public string NameOf { get { fixed (char* p = DeviceName) return new string(p); } }
    public string StringOf { get { fixed (char* p = DeviceString) return new string(p); } }
    public string IdOf { get { fixed (char* p = DeviceID) return new string(p); } }
}

// ==================================================================== constants

internal enum MonitorDpiType
{
    Effective = 0,
    Angular = 1,
    Raw = 2
}

/// <summary>SHQueryUserNotificationState result (spec section 3.2).</summary>
internal enum UserNotificationState
{
    NotPresent = 1,
    Busy = 2,
    RunningD3dFullScreen = 3,
    PresentationMode = 4,
    AcceptsNotifications = 5,
    QuietTime = 6,
    App = 7
}

internal static class Win32
{
    // AppBar messages
    public const uint ABM_NEW = 0x00000000;
    public const uint ABM_REMOVE = 0x00000001;
    public const uint ABM_QUERYPOS = 0x00000002;
    public const uint ABM_SETPOS = 0x00000003;
    public const uint ABM_GETSTATE = 0x00000004;
    public const uint ABM_GETTASKBARPOS = 0x00000005;
    public const uint ABM_WINDOWPOSCHANGED = 0x00000009;

    // AppBar notifications, delivered via uCallbackMessage in wParam
    public const int ABN_STATECHANGE = 0x0000;
    public const int ABN_FULLSCREENAPP = 0x0001;
    public const int ABN_POSCHANGED = 0x0002;
    public const int ABN_WINDOWARRANGE = 0x0003;

    // AppBar edges
    public const uint ABE_LEFT = 0;
    public const uint ABE_TOP = 1;
    public const uint ABE_RIGHT = 2;
    public const uint ABE_BOTTOM = 3;

    // Window styles
    public const int GWL_STYLE = -16;
    public const int GWL_EXSTYLE = -20;

    public const nint WS_CHILD = 0x40000000;
    // Not const: a conversion to nint is not a constant expression, so this is the
    // one style that has to be static readonly. Value is the 32-bit WS_POPUP bit,
    // kept positive so ORing it into a 64-bit style word does not sign-extend.
    // unchecked only matters on 32-bit, where nint is too narrow. This build is x64 only.
    public static readonly nint WS_POPUP = unchecked((nint)0x80000000L);
    public const nint WS_VISIBLE = 0x10000000;
    public const nint WS_CAPTION = 0x00C00000;
    public const nint WS_THICKFRAME = 0x00040000;
    public const nint WS_SYSMENU = 0x00080000;
    public const nint WS_MINIMIZEBOX = 0x00020000;
    public const nint WS_MAXIMIZEBOX = 0x00010000;

    public const nint WS_EX_TOPMOST = 0x00000008;
    public const nint WS_EX_TOOLWINDOW = 0x00000080;
    public const nint WS_EX_APPWINDOW = 0x00040000;
    public const nint WS_EX_NOACTIVATE = 0x08000000;
    public const nint WS_EX_LAYERED = 0x00080000;
    public const nint WS_EX_TRANSPARENT = 0x00000020;
    public const nint WS_EX_COMPOSITED = 0x02000000;
    public const nint WS_EX_NOREDIRECTIONBITMAP = 0x00200000;

    // Window messages
    public const int WM_ACTIVATE = 0x0006;
    public const int WM_NCACTIVATE = 0x0086;
    public const int WM_NCHITTEST = 0x0084;
    public const int WM_SETCURSOR = 0x0020;
    public const int WM_MOUSEACTIVATE = 0x0021;
    public const int WM_MOUSEMOVE = 0x0200;
    public const int WM_SYSCOMMAND = 0x0112;
    public const int WM_WINDOWPOSCHANGED = 0x0047;
    public const int WM_DISPLAYCHANGE = 0x007E;
    public const int WM_DPICHANGED = 0x02E0;
    public const int WM_SETTINGCHANGE = 0x001A;
    public const int WM_POWERBROADCAST = 0x0218;
    public const int WM_WTSSESSION_CHANGE = 0x02B1;
    public const int WM_DESTROY = 0x0002;
    public const int WM_ENTERSIZEMOVE = 0x0231;

    // Mouse input. WM_MOUSEFIRST..WM_MOUSEHWHEEL is the contiguous range the overlay
    // forwards to the browser; WM_CAPTURECHANGED sits outside it and must be handled
    // separately, because capture can be taken away without a matching button-up.
    public const int WM_MOUSEFIRST = 0x0200;
    public const int WM_MOUSEHWHEEL = 0x020E;
    public const int WM_LBUTTONDOWN = 0x0201;
    public const int WM_LBUTTONUP = 0x0202;
    public const int WM_RBUTTONDOWN = 0x0204;
    public const int WM_RBUTTONUP = 0x0205;
    public const int WM_MBUTTONDOWN = 0x0207;
    public const int WM_MBUTTONUP = 0x0208;
    public const int WM_CAPTURECHANGED = 0x0215;

    // ShowWindow commands
    public const int SW_HIDE = 0;
    public const int SW_SHOWNOACTIVATE = 4;

    // WM_GETOBJECT (0x003D) is deliberately absent. A handler for it was written, then
    // removed once reflection over the shipped WebView2 assembly showed the page's
    // automation provider is not reachable from managed code — see CompositionWebHost.
    // Leaving the constant behind would invite someone to write that handler again.

    // WM_MOUSEACTIVATE results
    public const int MA_ACTIVATE = 1;
    public const int MA_NOACTIVATE = 3;
    public const int MA_NOACTIVATEANDEAT = 4;

    // WM_NCHITTEST results
    public const int HTERROR = -2;
    public const int HTTRANSPARENT = -1;
    public const int HTNOWHERE = 0;
    public const int HTCLIENT = 1;
    public const int HTCAPTION = 2;

    // SC_* (masked with 0xFFF0)
    public const int SC_SIZE = 0xF000;
    public const int SC_MOVE = 0xF010;
    public const int SC_MINIMIZE = 0xF020;
    public const int SC_MAXIMIZE = 0xF030;

    // SetWindowPos flags
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_SHOWWINDOW = 0x0040;
    public const uint SWP_NOOWNERZORDER = 0x0200;

    public static readonly nint HWND_TOPMOST = -1;
    public static readonly nint HWND_NOTOPMOST = -2;
    public static readonly nint HWND_TOP = 0;

    // MonitorFromWindow / MonitorFromPoint flags
    public const uint MONITOR_DEFAULTTONULL = 0x00000000;
    public const uint MONITOR_DEFAULTTOPRIMARY = 0x00000001;
    public const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

    // EnumDisplayDevices flags
    public const uint EDD_GET_DEVICE_INTERFACE_NAME = 0x00000001;

    // DISPLAY_DEVICE StateFlags
    public const uint DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x00000001;
    public const uint DISPLAY_DEVICE_PRIMARY_DEVICE = 0x00000004;

    // MONITORINFO flags
    public const uint MONITORINFOF_PRIMARY = 0x00000001;

    // SystemParametersInfo
    public const uint SPI_GETWORKAREA = 0x0030;

    // PDH
    public const uint PDH_FMT_DOUBLE = 0x00000200;

    // Service control. Only the two rights this actually needs are requested — asking for
    // SERVICE_ALL_ACCESS would fail for an unelevated caller against a descriptor that was
    // widened for exactly START and QUERY_STATUS.
    public const uint SC_MANAGER_CONNECT = 0x0001;
    public const uint SERVICE_START = 0x0010;
    public const uint SERVICE_QUERY_STATUS = 0x0004;

    public const int ERROR_SERVICE_ALREADY_RUNNING = 1056;
    public const int ERROR_SERVICE_DOES_NOT_EXIST = 1060;
    public const int ERROR_ACCESS_DENIED = 5;

    // DWM
    //
    // Without the dark-mode attribute the frame is drawn light regardless of the app's
    // own colours, which on a dark window reads as a rendering fault rather than a choice.
    public const uint DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    public const uint DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    public const int DWMWCP_DEFAULT = 0;
    public const int DWMWCP_DONOTROUND = 1;
    public const int DWMWCP_ROUND = 2;
    public const int DWMWCP_ROUNDSMALL = 3;

    // Session change (WM_WTSSESSION_CHANGE)
    public const int WTS_SESSION_LOCK = 0x7;
    public const int WTS_SESSION_UNLOCK = 0x8;

    // Power (WM_POWERBROADCAST)
    public const int PBT_APMRESUMESUSPEND = 0x0007;
    public const int PBT_APMRESUMEAUTOMATIC = 0x0012;
    public const int PBT_POWERSETTINGCHANGE = 0x8013;

    public const uint DEVICE_NOTIFY_WINDOW_HANDLE = 0x00000000;

    /// <summary>Display state: Data is 0 off, 1 on, 2 dimmed.</summary>
    public static readonly Guid GUID_CONSOLE_DISPLAY_STATE =
        new("6FE69556-704A-47A0-8F24-C28D936FDA47");

    /// <summary>Message-only window parent.</summary>
    public static readonly nint HWND_MESSAGE = -3;
}
