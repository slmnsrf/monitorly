using System.Text;
using Cutout.Diagnostics;
using LibreHardwareMonitor.Hardware;

namespace Cutout.Providers;

/// <summary>
/// Hardware sensors via LibreHardwareMonitorLib.
///
/// Runs <b>in-process and unelevated</b>. Per ADR 0001 this is the driverless tier:
/// GPU temperature, load, VRAM, fan RPM and power all come from vendor user-mode APIs
/// (NVAPI, ADLX, IGCL) and need neither the PawnIO kernel driver nor administrator
/// rights. Storage, memory, network and battery likewise.
///
/// CPU package temperature and motherboard fan RPM do need ring0 and are therefore
/// absent here; they arrive later through the opt-in LocalSystem sensor service.
///
/// The library's documented failure mode is silent: without the driver, affected
/// sensors appear in the tree and read null or zero rather than throwing. So this
/// provider drops null-valued sensors instead of publishing a confident zero, and
/// records whether PawnIO is present so the UI can explain what is missing and why.
/// </summary>
public sealed class SensorProvider : IProvider
{
    public string Scheme => "sensor";
    public int IntervalMs { get; }

#pragma warning disable CS0067
    public event EventHandler<ProviderFault>? Faulted;
#pragma warning restore CS0067

    private readonly Computer _computer;
    private readonly UpdateVisitor _visitor = new();
    private readonly object _gate = new();

    /// <summary>
    /// The in-flight hardware read, or null when there is none.
    ///
    /// Kept across polls because the previous version abandoned a read that ran past its
    /// four-second bound and carried straight on to enumerate the same objects the
    /// abandoned read was still writing to — then started another one on the next tick, and
    /// another, for as long as the wedge lasted. The whole point of taking <c>_gate</c> is
    /// that this library is not thread safe, and the watchdog was stepping around it.
    /// </summary>
    private Task? _update;

    /// <summary>
    /// Every address this provider last produced, while it cannot read the hardware.
    ///
    /// A poll that returns nothing is read by the hub as "no change", so without this a
    /// wedged SuperIO left the last temperatures on the band looking current.
    /// </summary>
    public IReadOnlySet<string> StalePaths => _stale;
    private IReadOnlySet<string> _stale = ProviderDefaults.NoStalePaths;

    /// <summary>Built from the last successful poll, since a failed one has no results.</summary>
    private HashSet<string> _lastEmitted = new(StringComparer.OrdinalIgnoreCase);

    private void MarkEverythingStale() =>
        _stale = _lastEmitted.Count > 0
            ? new HashSet<string>(_lastEmitted, StringComparer.OrdinalIgnoreCase)
            : ProviderDefaults.NoStalePaths;
    private bool _opened;
    private bool _disposed;
    private Task? _openTask;

    /// <summary>How long to wait for the hardware tree to open before giving up on a pass.</summary>
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(10);

    /// <summary>True when the ring0 driver is present, so ring0 sensors may work.</summary>
    public static bool Ring0Available { get; private set; }

    /// <summary>
    /// True only when the driver is installed <i>and</i> this process can actually open
    /// it. Installation alone is not enough: PawnIO's device ACL grants access to
    /// SYSTEM and Administrators only, so an unelevated process gets ACCESS_DENIED and
    /// the library then reports <b>0</b> — not null — for every ring0 sensor.
    ///
    /// Measured on the development machine: PawnIO installed, process unelevated,
    /// <c>cpu.core-tctl-tdie.temperature</c> reads 0.0 while CPU load reads correctly.
    /// A 0 degree CPU is the most dangerous possible output, so this gate exists to
    /// suppress those sensors entirely rather than display them.
    /// </summary>
    public static bool Ring0Usable { get; private set; }

    private readonly bool _ring0;

    public SensorProvider(int intervalMs, bool includeRing0Hardware)
    {
        IntervalMs = intervalMs;

        try
        {
            Ring0Available = LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled;
        }
        catch (Exception ex)
        {
            Ring0Available = false;
            Log.Debug($"PawnIO probe failed, assuming absent: {ex.Message}");
        }

        Ring0Usable = Ring0Available && IsElevated();
        _ring0 = includeRing0Hardware && Ring0Usable;

        // CPU hardware is enabled regardless, because CPU *load* comes from performance
        // counters and works unelevated. Only its ring0-derived sensors are suppressed,
        // in Collect. Motherboard/SuperIO is entirely ring0, so it is gated wholesale.
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsStorageEnabled = true,
            IsNetworkEnabled = true,
            IsBatteryEnabled = true,
            IsPsuEnabled = true,
            IsControllerEnabled = _ring0,
            IsMotherboardEnabled = _ring0
        };

        Log.Info($"Sensor provider: PawnIO {(Ring0Available ? "installed" : "absent")}, " +
                 $"elevated={IsElevated()}, ring0 sensors {(_ring0 ? "enabled" : "suppressed")}.");

        if (Ring0Available && !Ring0Usable)
            Log.Info("PawnIO is installed but this process is unelevated, so ring0 sensors " +
                     "would read 0. They are suppressed. CPU package temperature requires " +
                     "the sensor service.");
    }

    /// <summary>
    /// Opens the hardware tree, bounded. False means it is not ready yet, not that it
    /// failed permanently.
    ///
    /// Open() probes every SuperIO chip, SMBus device and GPU on the machine, so it can
    /// wedge in exactly the ways the sensor read below can — and it holds the gate that
    /// Describe() needs, which is what the settings window waits on to list addresses.
    /// Unbounded, one stuck probe took the catalog with it.
    ///
    /// The in-flight task is reused rather than restarted: LibreHardwareMonitorLib is not
    /// thread safe, and a second Open() running concurrently with a wedged first one would
    /// be a data race inside it.
    /// </summary>
    private bool EnsureOpen()
    {
        if (_opened) return true;

        _openTask ??= Task.Run(() =>
        {
            _computer.Open();
            foreach (var hw in _computer.Hardware)
                Log.Debug($"  sensor hardware: {hw.HardwareType} '{hw.Name}'");
        });

        if (!_openTask.Wait(OpenTimeout))
        {
            Log.Warn($"Opening the hardware tree exceeded {OpenTimeout.TotalSeconds:0}s; " +
                     "sensors are unavailable for now. A SuperIO or SMBus probe is probably wedged.");
            return false;
        }

        if (_openTask.IsFaulted)
        {
            Log.Warn("Opening the hardware tree failed: " +
                     $"{_openTask.Exception?.GetBaseException().Message}");
            _openTask = null;   // a later attempt may succeed, e.g. after a driver install
            return false;
        }

        _opened = true;
        return true;
    }

    public Task<IReadOnlyDictionary<string, object?>> PollAsync(CancellationToken ct)
    {
        var values = new Dictionary<string, object?>(64);

        // LibreHardwareMonitorLib is not thread safe. All access is serialised here and
        // confined to the poll task.
        lock (_gate)
        {
            if (_disposed) return Task.FromResult<IReadOnlyDictionary<string, object?>>(values);

            if (!EnsureOpen())
                return Task.FromResult<IReadOnlyDictionary<string, object?>>(values);

            // A previous update is still going. Reading the library now would race a live
            // Accept inside code that is explicitly not thread safe — and starting a second
            // Accept on top of the first, which is what used to happen every poll for as
            // long as the wedge lasted, is worse still. Back off entirely and say the values
            // are stale, which is the truth: nothing has been read since it wedged.
            if (_update is { IsCompleted: false })
            {
                MarkEverythingStale();
                return Task.FromResult<IReadOnlyDictionary<string, object?>>(values);
            }

            // Bounded, for the same reason the sensor service bounds its own read: this
            // library can wedge inside SuperIO and SMBus reads, and it contends a global
            // ISA-bus mutex with other monitoring tools. The lock taken here is also held
            // by Describe(), which the catalog builds from — on the UI thread — so an
            // unbounded hang here would freeze the whole app rather than just stale a
            // provider.
            _update = Task.Run(() => _computer.Accept(_visitor), ct);

            if (!_update.Wait(TimeSpan.FromSeconds(4), ct))
            {
                Log.Warn("Sensor update exceeded 4s; the readings are marked stale until it " +
                         "finishes. A SuperIO or SMBus read is probably wedged.");

                // Deliberately not cleared: the task is still running and the field is how
                // the next poll knows not to touch the library.
                MarkEverythingStale();
                return Task.FromResult<IReadOnlyDictionary<string, object?>>(values);
            }

            _update = null;
            _stale = ProviderDefaults.NoStalePaths;

            // Flatten first so devices of the same kind can be ranked against each
            // other before addresses are assigned.
            var flat = new List<IHardware>();
            foreach (var hw in _computer.Hardware)
            {
                ct.ThrowIfCancellationRequested();
                Flatten(hw, flat);
            }

            foreach (var byGroup in flat.GroupBy(h => GroupOf(h.HardwareType)))
            {
                var group = byGroup.Key;

                // Rank so index 0 is the device a user means when they say "the GPU".
                // Naive enumeration order puts the integrated Radeon ahead of an
                // RTX 5070 Ti, which makes the unindexed alias point at the wrong card.
                var ranked = byGroup
                    .Select(h => (hw: h, score: PrimacyScore(h)))
                    .OrderByDescending(x => x.score)
                    .Select(x => x.hw)
                    .ToList();

                for (var i = 0; i < ranked.Count; i++)
                {
                    var prefixes = i == 0
                        ? new[] { group, $"{group}{i}" }   // alias the primary
                        : new[] { $"{group}{i}" };

                    Emit(ranked[i], prefixes, values, _ring0);
                }
            }

            // What to mark stale if the next poll cannot read anything.
            _lastEmitted = new HashSet<string>(values.Keys, StringComparer.OrdinalIgnoreCase);
        }

        return Task.FromResult<IReadOnlyDictionary<string, object?>>(values);
    }

    /// <summary>
    /// Describes every address, including the ring0 ones this process cannot read.
    /// Those are returned with Available=false plus the reason and the fix, so the
    /// settings UI can show "CPU Package Temperature — requires the sensor service"
    /// as a locked row. A silently missing sensor is indistinguishable from a bug.
    /// </summary>
    public IReadOnlyList<AddressInfo> Describe()
    {
        var list = new List<AddressInfo>();

        lock (_gate)
        {
            if (_disposed) return list;

            // EnsureOpen reports rather than throws, and an empty description is the right
            // answer: the catalog then has no sensor addresses, and PanelViewModel renders
            // any widget bound to one as unavailable with a reason.
            if (!EnsureOpen()) return list;

            var flat = new List<IHardware>();
            foreach (var hw in _computer.Hardware) Flatten(hw, flat);

            foreach (var byGroup in flat.GroupBy(h => GroupOf(h.HardwareType)))
            {
                var group = byGroup.Key;
                var ranked = byGroup
                    .Select(h => (hw: h, score: PrimacyScore(h)))
                    .OrderByDescending(x => x.score)
                    .Select(x => x.hw)
                    .ToList();

                for (var i = 0; i < ranked.Count; i++)
                {
                    var hw = ranked[i];
                    var prefix = i == 0 ? group : $"{group}{i}";
                    var category = ranked.Count > 1 ? $"{CategoryOf(hw)} · {hw.Name}" : CategoryOf(hw);

                    var ring0Hardware = hw.HardwareType is HardwareType.Cpu
                                                        or HardwareType.Motherboard
                                                        or HardwareType.SuperIO;

                    foreach (var sensor in hw.Sensors)
                    {
                        var suppressed = ring0Hardware && !_ring0 && sensor.SensorType
                            is SensorType.Temperature or SensorType.Power
                            or SensorType.Clock or SensorType.Voltage or SensorType.Current;

                        var kind = KindOf(sensor.SensorType, sensor.Name);
                        var (min, max) = NaturalRange(sensor, kind);

                        list.Add(new AddressInfo(
                            Address: $"{prefix}.{Slug(sensor.Name)}.{TypeSlug(sensor.SensorType)}",
                            DisplayName: FriendlyName(sensor.Name, sensor.SensorType),
                            Category: category,
                            Kind: kind,
                            NaturalMin: min,
                            NaturalMax: max,
                            Available: !suppressed,
                            UnavailableReason: suppressed
                                ? (Ring0Available
                                    ? "Requires elevation. The PawnIO driver is installed but this process runs unelevated by design."
                                    : "Requires the PawnIO kernel driver, which is not installed.")
                                : null,
                            FixHint: suppressed ? "Install the Monitorly sensor service" : null));
                    }
                }
            }
        }

        return list;
    }

    /// <summary>
    /// Sensor names alone are ambiguous: a GPU exposes "GPU Core" as load, temperature,
    /// clock and voltage, so four widgets would all be labelled "GPU Core". Append what
    /// is being measured unless the name already says it.
    /// </summary>
    private static string FriendlyName(string name, SensorType type)
    {
        var suffix = type switch
        {
            SensorType.Temperature => "Temp",
            SensorType.Load => "Load",
            SensorType.Clock => "Clock",
            SensorType.Power => "Power",
            SensorType.Voltage => "Voltage",
            SensorType.Fan => "Fan",
            SensorType.Current => "Current",
            SensorType.Throughput => "Rate",
            _ => null
        };

        if (suffix is null) return name;
        return name.Contains(suffix, StringComparison.OrdinalIgnoreCase)
               || name.Contains("Temperature", StringComparison.OrdinalIgnoreCase)
            ? name
            : $"{name} {suffix}";
    }

    private static string CategoryOf(IHardware hw) => hw.HardwareType switch
    {
        HardwareType.Cpu => "CPU",
        HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => "GPU",
        HardwareType.Memory => "Memory",
        HardwareType.Storage => "Storage",
        HardwareType.Network => "Network",
        HardwareType.Motherboard or HardwareType.SuperIO => "Motherboard",
        HardwareType.Battery => "Battery",
        HardwareType.Psu => "Power Supply",
        HardwareType.Cooler => "Cooling",
        _ => hw.HardwareType.ToString()
    };

    private static ValueKind KindOf(SensorType type, string name) => type switch
    {
        SensorType.Temperature => ValueKind.Temperature,
        SensorType.Load or SensorType.Level or SensorType.Control => ValueKind.Percentage,
        SensorType.Power => ValueKind.Watts,
        SensorType.Voltage => ValueKind.Volts,
        SensorType.Current => ValueKind.Amps,
        SensorType.Clock => ValueKind.Megahertz,
        SensorType.Fan => ValueKind.Rpm,
        // LibreHardwareMonitor reports SmallData in MB and Data in GB.
        SensorType.SmallData => ValueKind.Megabytes,
        SensorType.Data => ValueKind.Gigabytes,
        SensorType.Throughput => ValueKind.BytesPerSecond,
        _ => ValueKind.Number
    };

    /// <summary>
    /// A meter needs a top end. For VRAM and similar, the matching "total" sensor on
    /// the same device is the honest maximum; percentages and temperatures fall back
    /// to their conventional ranges.
    /// </summary>
    private static (double?, double?) NaturalRange(ISensor sensor, ValueKind kind)
    {
        if (kind is ValueKind.Percentage) return (0, 100);
        if (kind is ValueKind.Temperature) return (20, 95);

        if (kind is ValueKind.Megabytes or ValueKind.Gigabytes
            && sensor.Name.Contains("Used", StringComparison.OrdinalIgnoreCase))
        {
            var total = sensor.Hardware?.Sensors.FirstOrDefault(s =>
                s.SensorType == sensor.SensorType
                && s.Name.Equals(
                    sensor.Name.Replace("Used", "Total", StringComparison.OrdinalIgnoreCase),
                    StringComparison.OrdinalIgnoreCase));

            if (total?.Value is { } max && max > 0) return (0, Math.Round((double)max));
        }

        return (null, null);
    }

    private static void Flatten(IHardware hw, List<IHardware> into)
    {
        into.Add(hw);
        foreach (var sub in hw.SubHardware) Flatten(sub, into);
    }

    /// <summary>
    /// Higher wins the unindexed alias. Discrete GPUs beat integrated ones (by VRAM),
    /// physical memory beats the virtual-memory pseudo-device, and a NIC that has
    /// actually moved bytes beats three idle virtual adapters.
    /// </summary>
    private static double PrimacyScore(IHardware hw)
    {
        switch (hw.HardwareType)
        {
            case HardwareType.GpuNvidia:
            case HardwareType.GpuAmd:
            case HardwareType.GpuIntel:
            {
                // Total VRAM separates a discrete card from an APU sharing system RAM.
                var vram = hw.Sensors
                    .Where(s => s.SensorType == SensorType.SmallData
                                && s.Name.Contains("Memory Total", StringComparison.OrdinalIgnoreCase)
                                && !s.Name.Contains("Shared", StringComparison.OrdinalIgnoreCase)
                                && !s.Name.Contains("D3D", StringComparison.OrdinalIgnoreCase))
                    .Select(s => (double?)s.Value)
                    .FirstOrDefault() ?? 0;
                return vram;
            }

            case HardwareType.Memory:
                // "Total Memory" is physical RAM; "Virtual Memory" includes the pagefile.
                return hw.Name.Contains("Virtual", StringComparison.OrdinalIgnoreCase) ? 0 : 1;

            case HardwareType.Network:
            {
                var moved = hw.Sensors
                    .Where(s => s.SensorType == SensorType.Data)
                    .Sum(s => (double?)s.Value ?? 0);
                // Deprioritise virtual adapters even when they have moved bytes.
                var virtualPenalty = hw.Name.Contains("vEthernet", StringComparison.OrdinalIgnoreCase)
                                     || hw.Name.Contains("Loopback", StringComparison.OrdinalIgnoreCase)
                                     || hw.Name.Contains("VPN", StringComparison.OrdinalIgnoreCase) ? -1e9 : 0;
                return moved + virtualPenalty;
            }

            default:
                return 0;
        }
    }

    private static void Emit(
        IHardware hw,
        IReadOnlyList<string> prefixes,
        Dictionary<string, object?> values,
        bool ring0)
    {
        var ring0Hardware = hw.HardwareType is HardwareType.Cpu
                                            or HardwareType.Motherboard
                                            or HardwareType.SuperIO;

        foreach (var sensor in hw.Sensors)
        {
            if (sensor.Value is not { } value) continue;
            if (float.IsNaN(value) || float.IsInfinity(value)) continue;

            // Without usable ring0, a CPU's temperature/power/clock/voltage sensors read
            // a flat 0 rather than null. Publishing those is how a monitoring app ends up
            // confidently displaying a 0 degree CPU. Load comes from performance counters
            // and is unaffected, so it survives.
            if (ring0Hardware && !ring0 && sensor.SensorType
                is SensorType.Temperature or SensorType.Power
                or SensorType.Clock or SensorType.Voltage or SensorType.Current)
                continue;

            // -1 is LibreHardwareMonitor's "not applicable" sentinel for the fullscreen
            // FPS sensor when nothing is running fullscreen.
            if (sensor.SensorType == SensorType.Factor && value < 0) continue;

            var address = $"{Slug(sensor.Name)}.{TypeSlug(sensor.SensorType)}";
            var rounded = Math.Round((double)value, 2);

            foreach (var prefix in prefixes)
                values[$"{prefix}.{address}"] = rounded;
        }
    }

    private static string GroupOf(HardwareType type) => type switch
    {
        HardwareType.Cpu => "cpu",
        HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => "gpu",
        HardwareType.Memory => "memory",
        HardwareType.Storage => "disk",
        HardwareType.Network => "net",
        HardwareType.Motherboard or HardwareType.SuperIO => "mobo",
        HardwareType.Battery => "battery",
        HardwareType.Psu => "psu",
        HardwareType.Cooler => "cooler",
        _ => type.ToString().ToLowerInvariant()
    };

    private static string TypeSlug(SensorType type) => type switch
    {
        SensorType.Temperature => "temperature",
        SensorType.Load => "load",
        SensorType.Fan => "fan",
        SensorType.Power => "power",
        SensorType.Clock => "clock",
        SensorType.Voltage => "voltage",
        SensorType.Current => "current",
        SensorType.Data => "data",
        SensorType.SmallData => "smalldata",
        SensorType.Throughput => "throughput",
        SensorType.Level => "level",
        SensorType.Control => "control",
        SensorType.Factor => "factor",
        SensorType.Frequency => "frequency",
        SensorType.Flow => "flow",
        SensorType.Energy => "energy",
        SensorType.Noise => "noise",
        SensorType.TimeSpan => "timespan",
        _ => type.ToString().ToLowerInvariant()
    };

    /// <summary>"GPU Hot Spot" -> "hotspot", "D3D 3D" -> "d3d3d".</summary>
    private static string Slug(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        return sb.ToString().Trim('-') is { Length: > 0 } s ? s : "value";
    }

    /// <summary>
    /// Human-readable dump of everything discoverable on this machine, for
    /// <c>--sensors</c>. Exists because the honest answer to "which sensors work
    /// unelevated" is hardware specific and has to be measured, not assumed.
    /// </summary>
    public static string Probe(bool includeRing0Hardware)
    {
        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine("Sensor probe");
        sb.AppendLine("============");
        sb.AppendLine();

        bool pawnIo;
        try { pawnIo = LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled; }
        catch { pawnIo = false; }

        var elevated = IsElevated();
        sb.AppendLine($"PawnIO driver : {(pawnIo ? "installed" : "NOT installed")}");
        sb.AppendLine($"Elevated      : {elevated}");
        sb.AppendLine($"Ring0 sensors : {(includeRing0Hardware && pawnIo && elevated ? "enabled" : "SUPPRESSED")}");
        sb.AppendLine();

        if (pawnIo && !elevated)
        {
            sb.AppendLine("  NOTE: the driver is installed but this process is unelevated, so its");
            sb.AppendLine("  device cannot be opened and every ring0 sensor would read exactly 0.");
            sb.AppendLine("  Those sensors are suppressed rather than shown as a 0 degree CPU.");
            sb.AppendLine();
        }

        sb.AppendLine("Everything listed below is working right now, as this user, with no");
        sb.AppendLine("elevation. Index 0 of each group is also aliased without the number.");
        sb.AppendLine();

        using var provider = new SensorProvider(1000, includeRing0Hardware);

        // Two polls: many sensors are delta based and report nothing on the first pass.
        provider.PollAsync(CancellationToken.None).GetAwaiter().GetResult();
        Thread.Sleep(600);
        var values = provider.PollAsync(CancellationToken.None).GetAwaiter().GetResult();

        if (values.Count == 0)
        {
            sb.AppendLine("  No readable sensors found.");
            return sb.ToString();
        }

        foreach (var group in values.Keys
                     .GroupBy(k => k.Split('.')[0])
                     .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            // The unindexed alias duplicates device 0; show the indexed form only.
            if (!char.IsDigit(group.Key[^1]) && values.Keys.Any(k => k.StartsWith(group.Key + "0.")))
                continue;

            sb.AppendLine($"  {group.Key}");
            foreach (var address in group.OrderBy(a => a, StringComparer.OrdinalIgnoreCase))
                sb.AppendLine($"    sensor:{address,-46} = {values[address]}");
            sb.AppendLine();
        }

        sb.AppendLine($"  {values.Count} address(es), including unindexed aliases.");
        return sb.ToString();
    }

    private static bool IsElevated()
    {
        try
        {
            using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(id)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (!_opened) return;

            try { _computer.Close(); }
            catch (Exception ex) { Log.Debug($"Computer.Close threw: {ex.Message}"); }
        }
    }

    private sealed class UpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer) => computer.Traverse(this);

        public void VisitHardware(IHardware hardware)
        {
            hardware.Update();
            foreach (var sub in hardware.SubHardware) sub.Accept(this);
        }

        public void VisitSensor(ISensor sensor) { }
        public void VisitParameter(IParameter parameter) { }
    }
}
