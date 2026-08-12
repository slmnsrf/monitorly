using Cutout.Providers;
using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Logging;

namespace Cutout.SensorService;

/// <summary>
/// Owns LibreHardwareMonitorLib inside the service.
///
/// This process runs as LocalSystem, so it can open the PawnIO device and the ring0
/// sensors — CPU package temperature, motherboard fan RPM, voltages — actually return
/// values instead of a flat 0.
///
/// A poll watchdog is mandatory here, not defensive padding: the library is known to hang
/// inside SuperIO and SMBus reads, and it contends the global ISA-bus mutex with other
/// monitoring tools. Without the watchdog a hang presents to the UI as permanent
/// staleness behind an apparently healthy service.
/// </summary>
public sealed class SensorReader : IDisposable
{
    private readonly ILogger<SensorReader> _log;
    private readonly Computer _computer;
    private readonly UpdateVisitor _visitor = new();
    private readonly object _gate = new();

    /// <summary>The in-flight hardware read, or null when there is none. See ReadAll.</summary>
    private Task? _update;

    private readonly Dictionary<string, ISensor> _byId = new(StringComparer.Ordinal);
    private List<SensorDescriptor> _descriptors = [];
    private bool _opened;
    private bool _disposed;

    public bool Ring0Usable { get; private set; }

    public SensorReader(ILogger<SensorReader> log)
    {
        _log = log;

        try { Ring0Usable = LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled; }
        catch (Exception ex)
        {
            Ring0Usable = false;
            _log.LogWarning("PawnIO probe failed: {Message}", ex.Message);
        }

        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsStorageEnabled = true,
            IsMotherboardEnabled = true,
            IsControllerEnabled = true,
            IsPsuEnabled = true,
            IsBatteryEnabled = true,
            // Network throughput is better measured in the UI process, which already has
            // per-adapter managed counters and needs no privilege for them.
            IsNetworkEnabled = false
        };
    }

    private void EnsureOpen()
    {
        if (_opened) return;
        _computer.Open();
        _opened = true;
        RebuildIndex();
        _log.LogInformation("Hardware opened. {Count} sensors indexed, ring0={Ring0}.",
            _byId.Count, Ring0Usable);
    }

    /// <summary>
    /// Assigns each sensor a stable opaque id. The id encodes nothing a driver could act
    /// on — it is a position in this enumeration, resolved server-side.
    /// </summary>
    private void RebuildIndex()
    {
        _byId.Clear();
        var descriptors = new List<SensorDescriptor>();

        var flat = new List<IHardware>();
        foreach (var hw in _computer.Hardware) Flatten(hw, flat);

        var n = 0;
        foreach (var hw in flat)
        {
            foreach (var sensor in hw.Sensors)
            {
                var id = $"s{n++}";
                _byId[id] = sensor;
                descriptors.Add(new SensorDescriptor(
                    Id: id,
                    Name: sensor.Name,
                    Category: hw.HardwareType.ToString(),
                    Hardware: hw.Name,
                    Kind: sensor.SensorType.ToString()));
            }
        }

        _descriptors = descriptors;
    }

    private static void Flatten(IHardware hw, List<IHardware> into)
    {
        into.Add(hw);
        foreach (var sub in hw.SubHardware) Flatten(sub, into);
    }

    public IReadOnlyList<SensorDescriptor> Describe()
    {
        lock (_gate)
        {
            if (_disposed) return [];
            try { EnsureOpen(); }
            catch (Exception ex) { _log.LogError(ex, "Could not open hardware."); return []; }
            return _descriptors;
        }
    }

    public IReadOnlyDictionary<string, double> ReadAll()
    {
        lock (_gate)
        {
            if (_disposed) return new Dictionary<string, double>();

            // A read from a previous call is still going. Enumerating the sensors now would
            // read fields that the abandoned Accept is still writing, in a library that is
            // not thread safe — and starting a second Accept on top of it, which is what
            // happened on every call for as long as the wedge lasted, is worse. Report
            // nothing until it finishes; the host reads that as stale, which it is.
            if (_update is { IsCompleted: false })
            {
                _log.LogWarning("A sensor read is still wedged; reporting no values.");
                return new Dictionary<string, double>();
            }

            try
            {
                EnsureOpen();

                // Watchdog: a SuperIO or SMBus read can wedge indefinitely. Bound it rather
                // than holding the pipe open forever.
                _update = Task.Run(() => _computer.Accept(_visitor));

                if (!_update.Wait(TimeSpan.FromSeconds(4)))
                {
                    _log.LogWarning("Sensor update exceeded 4s; reporting no values until it " +
                                    "finishes. This usually means a SuperIO or SMBus read is wedged.");

                    // Left set on purpose — it is how the next call knows to stay out.
                    return new Dictionary<string, double>();
                }

                _update = null;
            }
            catch (Exception ex)
            {
                _update = null;
                _log.LogError(ex, "Sensor update failed.");
            }

            var values = new Dictionary<string, double>(_byId.Count);
            foreach (var (id, sensor) in _byId)
            {
                if (sensor.Value is not { } v) continue;
                if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                values[id] = Math.Round((double)v, 2);
            }
            return values;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (!_opened) return;
            try { _computer.Close(); }
            catch (Exception ex) { _log.LogDebug("Computer.Close threw: {Message}", ex.Message); }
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
