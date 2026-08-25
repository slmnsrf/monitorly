using System.Runtime.InteropServices;

namespace Cutout.Providers.Hid;

/// <summary>One HID interface a device exposes, with the shapes its reports take.</summary>
public sealed record HidInterface(
    string Path, ushort Vid, ushort Pid,
    ushort UsagePage, ushort Usage,
    ushort InputLength, ushort OutputLength, ushort FeatureLength);

/// <summary>
/// Enough of the Windows HID API to ask a wireless peripheral how much charge it has left.
///
/// Peripheral battery is not available through any of the routes that would be easier.
/// Windows exposes battery in device properties only for Bluetooth LE, and these are
/// 2.4GHz dongles; neither vendor's software offers a local API that serves it — the
/// SteelSeries port that looks like one only accepts events for the RGB. What is left is
/// the device's own HID protocol, which is what every open-source tool in this space uses.
/// </summary>
public static class HidDevices
{
    [StructLayout(LayoutKind.Sequential)]
    private struct InterfaceData { public int Size; public Guid Guid; public int Flags; public nint Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Attributes { public int Size; public ushort Vid, Pid, Version; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Caps
    {
        public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort LinkCollections, InButtons, InValues, InIndices,
                      OutButtons, OutValues, OutIndices,
                      FeatButtons, FeatValues, FeatIndices;
    }

    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] private static extern bool HidD_GetAttributes(nint h, ref Attributes a);
    [DllImport("hid.dll")] private static extern bool HidD_GetPreparsedData(nint h, out nint p);
    [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(nint p);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(nint p, ref Caps c);
    [DllImport("hid.dll")] private static extern bool HidD_SetFeature(nint h, byte[] b, int len);
    [DllImport("hid.dll")] private static extern bool HidD_GetFeature(nint h, byte[] b, int len);
    [DllImport("hid.dll")] private static extern bool HidD_SetOutputReport(nint h, byte[] b, int len);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    private static extern nint SetupDiGetClassDevs(ref Guid g, nint e, nint w, int flags);
    [DllImport("setupapi.dll")]
    private static extern bool SetupDiEnumDeviceInterfaces(nint set, nint dev, ref Guid g, int i, ref InterfaceData d);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(nint set, ref InterfaceData d, nint detail, int size, ref int need, nint dev);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(nint set);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateFile(string name, uint access, uint share, nint sec, uint disp, uint flags, nint template);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll")] private static extern bool ReadFile(nint h, byte[] b, int n, out int read, nint overlapped);
    [DllImport("kernel32.dll")] private static extern bool CancelIoEx(nint h, nint overlapped);

    private const uint ReadWrite = 0x80000000 | 0x40000000;
    private const uint ShareBoth = 3;
    private const uint OpenExisting = 3;
    private const nint Invalid = -1;

    /// <summary>Every present HID interface belonging to one of the given vendors.</summary>
    public static List<HidInterface> Enumerate(params ushort[] vendors)
    {
        var found = new List<HidInterface>();
        HidD_GetHidGuid(out var guid);

        // DIGCF_PRESENT | DIGCF_DEVICEINTERFACE
        var set = SetupDiGetClassDevs(ref guid, 0, 0, 0x12);
        if (set == Invalid) return found;

        try
        {
            var data = new InterfaceData { Size = Marshal.SizeOf<InterfaceData>() };

            for (var i = 0; SetupDiEnumDeviceInterfaces(set, 0, ref guid, i, ref data); i++)
            {
                var need = 0;
                SetupDiGetDeviceInterfaceDetail(set, ref data, 0, 0, ref need, 0);
                if (need <= 0) continue;

                var detail = Marshal.AllocHGlobal(need);
                try
                {
                    Marshal.WriteInt32(detail, nint.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(set, ref data, detail, need, ref need, 0)) continue;

                    var path = Marshal.PtrToStringUni(detail + 4);
                    if (path is null) continue;

                    // Zero access rights: this asks for neither read nor write, so it can
                    // identify a device another process holds exclusively — which on a
                    // machine running the vendor's own software is most of them.
                    var h = CreateFile(path, 0, ShareBoth, 0, OpenExisting, 0, 0);
                    if (h == Invalid) continue;

                    try
                    {
                        var attr = new Attributes { Size = Marshal.SizeOf<Attributes>() };
                        if (!HidD_GetAttributes(h, ref attr)) continue;
                        if (vendors.Length > 0 && !vendors.Contains(attr.Vid)) continue;

                        var caps = new Caps();
                        if (HidD_GetPreparsedData(h, out var pre))
                        {
                            HidP_GetCaps(pre, ref caps);
                            HidD_FreePreparsedData(pre);
                        }

                        found.Add(new HidInterface(path, attr.Vid, attr.Pid,
                            caps.UsagePage, caps.Usage,
                            caps.InputLength, caps.OutputLength, caps.FeatureLength));
                    }
                    finally { CloseHandle(h); }
                }
                finally { Marshal.FreeHGlobal(detail); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }

        return found;
    }

    /// <summary>
    /// Opens a device, falling back to a handle with no access rights.
    ///
    /// The fallback is what lets this work at all while the vendor's software is running.
    /// Synapse holds the mouse's control interface open for read and write, so asking for
    /// those rights is refused outright with ERROR_ACCESS_DENIED. A handle opened with no
    /// rights whatsoever is still a valid target for HidD_SetFeature and HidD_GetFeature,
    /// because the HID class driver routes those as IOCTLs rather than as reads and writes
    /// — so both programs can talk to the device at the same time. Without this the whole
    /// feature would be dead on every machine that has the vendor's software installed,
    /// which is very nearly every machine that has the hardware.
    /// </summary>
    private static nint Open(string path)
    {
        var h = CreateFile(path, ReadWrite, ShareBoth, 0, OpenExisting, 0, 0);
        return h != Invalid ? h : CreateFile(path, 0, ShareBoth, 0, OpenExisting, 0, 0);
    }

    /// <summary>Sets a feature report, then reads the reply back from the same channel.</summary>
    public static byte[]? Feature(string path, byte[] request, int replyLength)
    {
        var h = Open(path);
        if (h == Invalid) return null;

        try
        {
            if (!HidD_SetFeature(h, request, request.Length)) return null;
            Thread.Sleep(FeatureSettleMs);

            var reply = new byte[replyLength];
            return HidD_GetFeature(h, reply, reply.Length) ? reply : null;
        }
        catch (Exception) { return null; }
        finally { CloseHandle(h); }
    }

    /// <summary>The device needs a moment between being asked and having an answer.</summary>
    private const int FeatureSettleMs = 60;

    /// <summary>
    /// Writes a request and reads the interrupt reply, giving up after a timeout.
    ///
    /// ReadFile is the only call that sees an interrupt IN report: HidD_GetInputReport
    /// returns the device's last cached report instead, which for these headsets is all
    /// zeroes no matter how often it is asked.
    ///
    /// The read runs on a worker because a HID read blocks until the device chooses to
    /// answer, and a headset that is switched off never does. Cancelling and abandoning the
    /// worker is deliberate — this must never be able to wedge a polling thread.
    /// </summary>
    public static byte[]? Interrupt(string path, byte[] request, int inputLength, int outputLength, int timeoutMs)
    {
        var h = Open(path);
        if (h == Invalid) return null;

        try
        {
            var report = new byte[outputLength];
            Array.Copy(request, 0, report, 1, Math.Min(request.Length, outputLength - 1));
            if (!HidD_SetOutputReport(h, report, report.Length)) return null;

            var buffer = new byte[inputLength];
            var ok = false;
            var worker = new Thread(() =>
            {
                try { ok = ReadFile(h, buffer, buffer.Length, out _, 0); }
                catch (Exception) { ok = false; }
            })
            { IsBackground = true };

            worker.Start();
            if (worker.Join(timeoutMs)) return ok ? buffer : null;

            CancelIoEx(h, 0);
            worker.Join(200);
            return null;
        }
        catch (Exception) { return null; }
        finally { CloseHandle(h); }
    }
}
