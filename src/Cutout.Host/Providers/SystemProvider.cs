using System.Net.NetworkInformation;
using Cutout.Diagnostics;
using Cutout.Interop;

namespace Cutout.Providers;

/// <summary>
/// Everything obtainable with managed APIs and plain user-mode Win32: no kernel
/// driver, no elevation, no network.
///
/// This is deliberately the default provider. It means a fresh unelevated install
/// shows live, useful data immediately, and the ring0 sensor path stays a genuinely
/// optional add-on rather than a prerequisite (spec 3.3).
/// </summary>
public sealed class SystemProvider : IProvider
{
    public string Scheme => "system";
    public int IntervalMs { get; }

    /// <summary>
    /// Never raised. Every read here is a local, non-throwing call, so failure is
    /// handled by the hub's catch rather than reported out of band. Declared to
    /// satisfy IProvider.
    /// </summary>
#pragma warning disable CS0067
    public event EventHandler<ProviderFault>? Faulted;
#pragma warning restore CS0067

    private readonly DateTimeOffset _startedAt = DateTimeOffset.Now;

    // CPU: previous kernel/user/idle tick counts.
    private ulong _prevIdle, _prevKernel, _prevUser;
    private bool _hasCpuBaseline;

    // Network: previous cumulative byte counters and the timestamp they were read.
    private long _prevBytesRecv, _prevBytesSent;
    private long _prevNetTimestamp;
    private bool _hasNetBaseline;

    public SystemProvider(int intervalMs) => IntervalMs = intervalMs;

    public IReadOnlyList<AddressInfo> Describe()
    {
        var list = new List<AddressInfo>
        {
            new("cpu.load", "CPU Load", "CPU", ValueKind.Percentage),
            new("cpu.cores", "Logical Cores", "CPU"),
            new("cpu.clockMhz", "CPU Clock", "CPU", ValueKind.Megahertz),
            new("cpu.baseMhz", "CPU Base Clock", "CPU", ValueKind.Megahertz),

            new("memory.usedPercent", "Memory Used", "Memory", ValueKind.Percentage),
            new("memory.usedGb", "Memory Used", "Memory", ValueKind.Gigabytes),
            new("memory.availableGb", "Memory Available", "Memory", ValueKind.Gigabytes),
            new("memory.totalGb", "Memory Total", "Memory", ValueKind.Gigabytes),
            new("memory.installedGb", "Memory Installed", "Memory", ValueKind.Gigabytes),
            new("memory.speedMts", "Memory Speed", "Memory", ValueKind.Number) { UnitOverride = "MT/s" },

            new("net.downMbps", "Download", "Network", ValueKind.BitsPerSecond),
            new("net.upMbps", "Upload", "Network", ValueKind.BitsPerSecond),
            new("net.downKbps", "Download", "Network", ValueKind.Number) { UnitOverride = "Kb/s" },
            new("net.upKbps", "Upload", "Network", ValueKind.Number) { UnitOverride = "Kb/s" },
            new("net.totalRecvGb", "Total Received", "Network", ValueKind.Gigabytes),
            new("net.totalSentGb", "Total Sent", "Network", ValueKind.Gigabytes),

            new("clock.time", "Time", "Clock", ValueKind.Text),
            new("clock.timeSeconds", "Time with Seconds", "Clock", ValueKind.Text),
            new("clock.date", "Date", "Clock", ValueKind.Text),
            new("clock.iso", "Date and Time (ISO)", "Clock", ValueKind.Text),

            new("uptime.text", "Uptime", "System", ValueKind.Text),
            new("uptime.seconds", "Uptime", "System", ValueKind.Duration),
            new("uptime.appSeconds", "Monitorly Uptime", "System", ValueKind.Duration),
        };

        // Drives are enumerated live so the picker offers the letters that exist on
        // this machine rather than a guess.
        foreach (var drive in EnumerateFixedDrives())
        {
            var letter = drive.Name.TrimEnd('\\', ':').ToLowerInvariant();
            var label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                ? $"{letter.ToUpperInvariant()}:"
                : $"{drive.VolumeLabel} ({letter.ToUpperInvariant()}:)";

            list.Add(new($"disk.{letter}.usedPercent", $"{label} Used", "Storage", ValueKind.Percentage));
            list.Add(new($"disk.{letter}.freeGb", $"{label} Free", "Storage", ValueKind.Gigabytes));
            list.Add(new($"disk.{letter}.totalGb", $"{label} Total", "Storage", ValueKind.Gigabytes));
        }

        list.Add(new("disk.system.usedPercent", "System Drive Used", "Storage", ValueKind.Percentage));
        list.Add(new("disk.system.freeGb", "System Drive Free", "Storage", ValueKind.Gigabytes));
        list.Add(new("disk.system.totalGb", "System Drive Total", "Storage", ValueKind.Gigabytes));

        return list;
    }

    private static IEnumerable<DriveInfo> EnumerateFixedDrives()
    {
        DriveInfo[] drives;
        try { drives = DriveInfo.GetDrives(); }
        catch (IOException) { yield break; }

        foreach (var d in drives)
        {
            bool ok;
            try { ok = d.IsReady && d.DriveType == DriveType.Fixed; }
            catch (IOException) { ok = false; }
            if (ok) yield return d;
        }
    }

    public Task<IReadOnlyDictionary<string, object?>> PollAsync(CancellationToken ct)
    {
        var values = new Dictionary<string, object?>(24);

        ReadClock(values);
        ReadUptime(values);
        ReadCpu(values);
        ReadMemory(values);
        ReadDisks(values);
        ReadNetwork(values);

        return Task.FromResult<IReadOnlyDictionary<string, object?>>(values);
    }

    // ------------------------------------------------------------------- clock

    private static void ReadClock(Dictionary<string, object?> v)
    {
        var now = DateTime.Now;
        v["clock.time"] = now.ToString("HH:mm");
        v["clock.timeSeconds"] = now.ToString("HH:mm:ss");
        v["clock.date"] = now.ToString("ddd d MMM");
        v["clock.iso"] = now.ToString("yyyy-MM-ddTHH:mm:ss");
    }

    private void ReadUptime(Dictionary<string, object?> v)
    {
        // TickCount64 is milliseconds since boot and does not wrap.
        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        v["uptime.seconds"] = Math.Round(uptime.TotalSeconds, 0);
        v["uptime.text"] = uptime.TotalDays >= 1
            ? $"{(int)uptime.TotalDays}d {uptime.Hours}h"
            : $"{uptime.Hours}h {uptime.Minutes}m";

        var session = DateTimeOffset.Now - _startedAt;
        v["uptime.appSeconds"] = Math.Round(session.TotalSeconds, 0);
    }

    // --------------------------------------------------------------------- cpu

    private void ReadCpu(Dictionary<string, object?> v)
    {
        if (!NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user))
            return;

        var idleTicks = idle.Ticks;
        var kernelTicks = kernel.Ticks;
        var userTicks = user.Ticks;

        if (_hasCpuBaseline)
        {
            var idleDelta = idleTicks - _prevIdle;
            var kernelDelta = kernelTicks - _prevKernel;
            var userDelta = userTicks - _prevUser;

            // Kernel time already includes idle, so total is kernel + user.
            var total = kernelDelta + userDelta;
            if (total > 0)
            {
                var load = (1.0 - (double)idleDelta / total) * 100.0;
                v["cpu.load"] = Math.Round(Math.Clamp(load, 0, 100), 1);
            }
        }

        _prevIdle = idleTicks;
        _prevKernel = kernelTicks;
        _prevUser = userTicks;
        _hasCpuBaseline = true;

        v["cpu.cores"] = Environment.ProcessorCount;

        ReadCpuClock(v);
    }

    // --------------------------------------------------------------- cpu clock

    private nint _pdhQuery;
    private nint _perfCounter;
    private bool _clockTried;
    private double _baseMhz;

    /// <summary>
    /// Current CPU clock, without a driver and without elevation.
    ///
    /// The sensor tier cannot supply this: <see cref="SensorProvider"/> suppresses Clock
    /// along with Temperature and Power for CPU and motherboard hardware whenever ring0 is
    /// unusable, because without the driver those read a flat zero and publishing a zero
    /// is how a monitoring app confidently displays a stopped processor.
    ///
    /// So it is derived instead. <c>% Processor Performance</c> is the ratio of delivered
    /// to nominal frequency, it is an ordinary performance counter any user can read, and
    /// it exceeds 100 while the part is boosting — which is exactly the interesting case.
    /// Multiplying by the nominal frequency gives the real figure.
    ///
    /// Measured against the alternative: <c>CallNtPowerInformation</c>'s CurrentMhz sat at
    /// the nominal 4700 on every sample of a boosting 9800X3D, so it is a constant with a
    /// reading's name and is used here only for the nominal it actually knows.
    /// </summary>
    private void ReadCpuClock(Dictionary<string, object?> v)
    {
        if (!_clockTried) { _clockTried = true; OpenClockQuery(); }
        if (_perfCounter == 0) return;

        if (_baseMhz > 0) v["cpu.baseMhz"] = Math.Round(_baseMhz);

        if (NativeMethods.PdhCollectQueryData(_pdhQuery) != 0) return;
        if (NativeMethods.PdhGetFormattedCounterValue(
                _perfCounter, Win32.PDH_FMT_DOUBLE, out _, out var sample) != 0) return;

        var percent = sample.doubleValue;
        if (double.IsNaN(percent) || percent <= 0 || _baseMhz <= 0) return;

        v["cpu.clockMhz"] = Math.Round(_baseMhz * percent / 100.0);
    }

    private void OpenClockQuery()
    {
        try
        {
            _baseMhz = NominalMhz();
            if (_baseMhz <= 0) return;

            if (NativeMethods.PdhOpenQuery(null, 0, out _pdhQuery) != 0) { _pdhQuery = 0; return; }

            if (NativeMethods.PdhAddEnglishCounter(
                    _pdhQuery, @"\Processor Information(_Total)\% Processor Performance",
                    0, out _perfCounter) != 0)
            {
                NativeMethods.PdhCloseQuery(_pdhQuery);
                _pdhQuery = 0;
                _perfCounter = 0;
                return;
            }

            // A ratio counter needs two samples to produce a value, so the first collection
            // is primed here rather than throwing away the first reading at runtime.
            NativeMethods.PdhCollectQueryData(_pdhQuery);
        }
        catch (Exception ex)
        {
            Log.Debug($"CPU clock unavailable: {ex.Message}");
            _pdhQuery = 0;
            _perfCounter = 0;
        }
    }

    /// <summary>The processor's nominal frequency, which is the only field of
    /// PROCESSOR_POWER_INFORMATION worth reading.</summary>
    private static double NominalMhz()
    {
        const int stride = 24;   // sizeof(PROCESSOR_POWER_INFORMATION)
        var buffer = new byte[stride * Environment.ProcessorCount];

        if (NativeMethods.CallNtPowerInformation(
                NativeMethods.ProcessorInformation, 0, 0, buffer, (uint)buffer.Length) != 0)
            return 0;

        // MaxMhz sits at offset 4, after Number.
        return BitConverter.ToUInt32(buffer, 4);
    }

    // ------------------------------------------------------------------ memory

    private static void ReadMemory(Dictionary<string, object?> v)
    {
        var status = MEMORYSTATUSEX.Create();
        if (!NativeMethods.GlobalMemoryStatusEx(ref status)) return;

        const double gb = 1024d * 1024d * 1024d;
        var total = status.ullTotalPhys / gb;
        var avail = status.ullAvailPhys / gb;

        v["memory.usedPercent"] = (double)status.dwMemoryLoad;
        v["memory.totalGb"] = Math.Round(total, 1);
        v["memory.availableGb"] = Math.Round(avail, 1);
        v["memory.usedGb"] = Math.Round(total - avail, 1);

        // The number on the DIMMs, so "15.7 / 32 GB" reads the way the machine was bought
        // rather than "15.7 / 31.1". Falls back to usable memory on the rare system where
        // the firmware does not answer.
        v["memory.installedGb"] = NativeMethods.GetPhysicallyInstalledSystemMemory(out var kb)
            ? Math.Round(kb / (1024d * 1024d))
            : Math.Round(total);

        if (MemorySpeed is { } speed) v["memory.speedMts"] = speed;
    }

    // --------------------------------------------------------- memory speed

    private static double? _memorySpeed;
    private static bool _memorySpeedRead;

    /// <summary>
    /// Installed memory speed in MT/s, from SMBIOS.
    ///
    /// Read once and cached: this is firmware data describing the DIMMs, not a sensor, and
    /// it cannot change without the machine being powered down.
    ///
    /// MT/s rather than MHz, which is what Task Manager shows and what the spec means.
    /// DDR runs two transfers per clock, so DDR5-6000 is 6000 MT/s off a 3000 MHz clock;
    /// the industry quotes the first number and frequently calls it MHz anyway. Reporting
    /// the number everyone recognises under the unit that is actually true.
    /// </summary>
    private static double? MemorySpeed
    {
        get
        {
            if (_memorySpeedRead) return _memorySpeed;
            _memorySpeedRead = true;

            try { _memorySpeed = ReadMemorySpeed(); }
            catch (Exception ex) { Log.Debug($"SMBIOS memory speed unavailable: {ex.Message}"); }

            return _memorySpeed;
        }
    }

    /// <summary>
    /// Walks the SMBIOS table for Memory Device (type 17) structures and returns the
    /// fastest populated module's configured speed.
    ///
    /// The fastest rather than the first, because an unpopulated slot is still a type 17
    /// structure — it simply reports a size of zero — and a machine with DIMMs in channels
    /// B and D would otherwise report nothing at all.
    /// </summary>
    private static double? ReadMemorySpeed()
    {
        var size = NativeMethods.GetSystemFirmwareTable(NativeMethods.RawSmbiosProvider, 0, null, 0);
        if (size == 0) return null;

        var raw = new byte[size];
        if (NativeMethods.GetSystemFirmwareTable(NativeMethods.RawSmbiosProvider, 0, raw, size) != size)
            return null;

        // RawSMBIOSData: 4 header bytes, a 4-byte length, then the table itself.
        var i = 8;
        double best = 0;

        while (i + 4 <= raw.Length)
        {
            int type = raw[i];
            int length = raw[i + 1];
            if (length < 4) break;

            // Type 127 is the end-of-table marker.
            if (type == 127) break;

            if (type == 17 && i + 0x22 <= raw.Length)
            {
                // Size at 0x0C: zero means the slot is empty.
                var populated = BitConverter.ToUInt16(raw, i + 0x0C) != 0;

                // Configured Memory Speed at 0x20 is what the module is actually running
                // at. Speed at 0x15 is what it is rated for, and the two differ on any
                // machine where XMP was never switched on. Falls back when the table
                // predates SMBIOS 2.7 and has no configured field.
                var configured = BitConverter.ToUInt16(raw, i + 0x20);
                var rated = BitConverter.ToUInt16(raw, i + 0x15);
                var speed = configured > 0 ? configured : rated;

                if (populated && speed > best) best = speed;
            }

            // Step over the formatted area, then the string set, which ends at a double NUL.
            i += length;
            while (i + 1 < raw.Length && !(raw[i] == 0 && raw[i + 1] == 0)) i++;
            i += 2;
        }

        return best > 0 ? best : null;
    }

    // ------------------------------------------------------------------- disks

    private static void ReadDisks(Dictionary<string, object?> v)
    {
        var systemRoot = Path.GetPathRoot(Environment.SystemDirectory);

        foreach (var drive in DriveInfo.GetDrives())
        {
            if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;

            double total, free;
            try
            {
                total = drive.TotalSize;
                free = drive.AvailableFreeSpace;
            }
            catch (IOException)
            {
                // A drive can go away between GetDrives and the property read.
                continue;
            }

            if (total <= 0) continue;

            const double gb = 1024d * 1024d * 1024d;
            var letter = drive.Name.TrimEnd('\\', ':').ToLowerInvariant();
            var usedPercent = Math.Round((1 - free / total) * 100, 1);

            v[$"disk.{letter}.usedPercent"] = usedPercent;
            v[$"disk.{letter}.freeGb"] = Math.Round(free / gb, 1);
            v[$"disk.{letter}.totalGb"] = Math.Round(total / gb, 1);

            // Alias the boot volume so a portable config need not hardcode a letter.
            if (string.Equals(drive.Name, systemRoot, StringComparison.OrdinalIgnoreCase))
            {
                v["disk.system.usedPercent"] = usedPercent;
                v["disk.system.freeGb"] = Math.Round(free / gb, 1);
                v["disk.system.totalGb"] = Math.Round(total / gb, 1);
            }
        }
    }

    // ----------------------------------------------------------------- network

    private void ReadNetwork(Dictionary<string, object?> v)
    {
        long recv = 0, sent = 0;

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;

            try
            {
                var stats = nic.GetIPStatistics();
                recv += stats.BytesReceived;
                sent += stats.BytesSent;
            }
            catch (NetworkInformationException)
            {
                // Adapter disappeared mid-enumeration (VPN up/down, dock removed).
            }
        }

        var nowTicks = Environment.TickCount64;

        if (_hasNetBaseline)
        {
            var elapsedSeconds = (nowTicks - _prevNetTimestamp) / 1000.0;

            // Counters reset when an adapter is replaced; a negative delta means the
            // baseline is meaningless, so re-baseline instead of reporting nonsense.
            var recvDelta = recv - _prevBytesRecv;
            var sentDelta = sent - _prevBytesSent;

            if (elapsedSeconds > 0.05 && recvDelta >= 0 && sentDelta >= 0)
            {
                v["net.downMbps"] = Math.Round(recvDelta * 8 / elapsedSeconds / 1_000_000, 2);
                v["net.upMbps"] = Math.Round(sentDelta * 8 / elapsedSeconds / 1_000_000, 2);
                v["net.downKbps"] = Math.Round(recvDelta * 8 / elapsedSeconds / 1_000, 0);
                v["net.upKbps"] = Math.Round(sentDelta * 8 / elapsedSeconds / 1_000, 0);
            }
        }

        _prevBytesRecv = recv;
        _prevBytesSent = sent;
        _prevNetTimestamp = nowTicks;
        _hasNetBaseline = true;

        v["net.totalRecvGb"] = Math.Round(recv / (1024d * 1024d * 1024d), 2);
        v["net.totalSentGb"] = Math.Round(sent / (1024d * 1024d * 1024d), 2);
    }

    /// <summary>
    /// Closes the performance counter query.
    ///
    /// This used to be empty, which was harmless while a provider lived as long as the
    /// process. It stopped being harmless once editing anything in the providers section of
    /// config started disposing and rebuilding every provider: each such edit leaked one
    /// live PDH query and its counter, for as long as the session lasted.
    /// </summary>
    public void Dispose()
    {
        if (_pdhQuery == 0) return;

        try { NativeMethods.PdhCloseQuery(_pdhQuery); }
        catch (Exception ex) { Log.Debug($"Closing the PDH query failed: {ex.Message}"); }

        _pdhQuery = 0;
        _perfCounter = 0;
    }
}
