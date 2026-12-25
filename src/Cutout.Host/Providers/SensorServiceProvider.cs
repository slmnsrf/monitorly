using System.Text;
using Cutout.Diagnostics;

namespace Cutout.Providers;

/// <summary>
/// Supplies the ring0 sensors the in-process provider deliberately suppresses — CPU
/// package temperature, motherboard fan RPM, voltages — by reading them from the elevated
/// service over the named pipe.
///
/// It shares the <c>sensor:</c> scheme with <see cref="SensorProvider"/> on purpose. The
/// two are complementary rather than competing: the in-process provider drops ring0
/// sensors when it cannot read them, and this one contributes exactly those. A user
/// binding <c>sensor:cpu.core-tctl-tdie.temperature</c> does not need to know, or change
/// their config, depending on whether the service is installed — the address either
/// resolves or is reported unavailable with a reason.
///
/// Only CPU and motherboard categories are taken from the service. GPU, storage and
/// memory usage already work unelevated in-process, and round-tripping them through a pipe
/// would add latency and a failure mode for no benefit. The memory modules' own
/// temperatures are the exception: those sit behind the SMBus, which needs the driver.
/// </summary>
public sealed class SensorServiceProvider : IProvider, IDynamicCatalog
{
    public string Scheme => "sensor";
    public int IntervalMs { get; }

    public event EventHandler<ProviderFault>? Faulted;

    private readonly SensorServiceClient _client = new();

    /// <summary>
    /// The hottest memory module, derived from however many answered.
    ///
    /// A module's own address carries the slot it sits in, so nothing that has to work on
    /// every machine can bind one. This is also the question a single number on a band is
    /// being asked: whether any of them is running hot, not how the second one is doing.
    /// </summary>
    internal const string HottestModule = "memory.dimms-max.temperature";

    private readonly Dictionary<string, string> _addressById = new(StringComparer.Ordinal);

    /// <summary>Service ids of the module temperatures <see cref="HottestModule"/> is drawn from.</summary>
    private readonly List<string> _moduleIds = [];

    private List<AddressInfo> _catalog = [];
    private bool _enumerated;
    private bool _disposed;
    private int _consecutiveFailures;

    /// <summary>True once a handshake has succeeded, for the settings UI.</summary>
    public bool ServiceAvailable { get; private set; }
    public string? ServiceVersion => _client.ServiceVersion;
    public string? LastError => _client.LastError;

    /// <summary>Where the service stands, for the settings banner to give advice from.</summary>
    public SensorServiceState State => _client.State;

    /// <summary>
    /// Whether the service can actually reach ring0, as opposed to merely answering.
    ///
    /// The two come apart whenever the service is installed and PawnIO is not, and that gap
    /// is the difference between a working install and one that looks identical from every
    /// angle except the readings. The banner needs it in order to say so.
    /// </summary>
    public bool Ring0Usable => _client.Ring0Usable;

    /// <summary>
    /// Everything this provider supplies, once the service stops answering.
    ///
    /// Returning an empty dictionary from a failed poll is not enough. The hub only visits
    /// addresses that appear in a poll's results, so a provider that signals absence by
    /// returning nothing has its silence read as "no change" — and the CPU package
    /// temperature from the moment the service died stays on the band, at full brightness,
    /// indistinguishable from a live reading. A frozen number presented as current is worse
    /// than a dash, because a dash is a fact and a stale number is a lie about the hardware.
    /// </summary>
    public IReadOnlySet<string> StalePaths => _stale;
    private IReadOnlySet<string> _stale = ProviderDefaults.NoStalePaths;

    /// <summary>
    /// Marks everything stale, or nothing. Built from the last enumeration rather than from
    /// the last poll's results, because a poll that failed has no results to build it from —
    /// which is exactly the case this exists for.
    /// </summary>
    private void SetStale(bool stale)
    {
        if (!stale || _addressById.Count == 0)
        {
            _stale = ProviderDefaults.NoStalePaths;
            return;
        }

        var paths = new HashSet<string>(_addressById.Values, StringComparer.OrdinalIgnoreCase);
        if (_moduleIds.Count > 0) paths.Add(HottestModule);
        _stale = paths;
    }

    public SensorServiceProvider(int intervalMs) => IntervalMs = Math.Max(1000, intervalMs);

    public async Task<IReadOnlyDictionary<string, object?>> PollAsync(CancellationToken ct)
    {
        var empty = new Dictionary<string, object?>();
        if (_disposed) return empty;

        if (!_client.IsConnected)
        {
            if (!await _client.TryConnectAsync(ct).ConfigureAwait(false))
            {
                // Absence is the normal case, not an error: most installs never add the
                // service. Report it once, then stay quiet and keep retrying on interval.
                if (ServiceAvailable || _consecutiveFailures == 0)
                {
                    Log.Info($"Sensor service unavailable ({_client.LastError}). " +
                             "Ring0 sensors stay unavailable; every other tier is unaffected.");
                }
                _consecutiveFailures++;
                ServiceAvailable = false;
                _enumerated = false;
                SetStale(true);
                return empty;
            }

            ServiceAvailable = true;
            _consecutiveFailures = 0;
        }

        if (!_enumerated && !await EnumerateAsync(ct).ConfigureAwait(false)) return empty;

        var response = await _client.RequestAsync(new SensorRequest(SensorVerb.ReadAll), ct)
            .ConfigureAwait(false);

        if (response is not { Ok: true, Values: not null })
        {
            ServiceAvailable = false;
            _enumerated = false;
            SetStale(true);
            Faulted?.Invoke(this, new ProviderFault(
                Scheme, response?.Error ?? "No response from the sensor service.",
                null, ++_consecutiveFailures, TimeSpan.FromMilliseconds(IntervalMs)));
            return empty;
        }

        SetStale(false);
        return Resolve(response.Values);
    }

    /// <summary>The service's readings, by id, as the addresses the rest of the app knows.</summary>
    internal Dictionary<string, object?> Resolve(IReadOnlyDictionary<string, double> readings)
    {
        var values = new Dictionary<string, object?>(_addressById.Count + 1);
        foreach (var (id, value) in readings)
            if (_addressById.TryGetValue(id, out var address))
                values[address] = value;

        double? hottest = null;
        foreach (var id in _moduleIds)
            if (readings.TryGetValue(id, out var t) && !(t <= hottest))
                hottest = t;

        if (hottest is { } max) values[HottestModule] = max;
        return values;
    }

    private async Task<bool> EnumerateAsync(CancellationToken ct)
    {
        var response = await _client.RequestAsync(new SensorRequest(SensorVerb.Enumerate), ct)
            .ConfigureAwait(false);

        if (response is not { Ok: true, Sensors: not null }) return false;

        Adopt(response.Sensors);
        _enumerated = true;

        Log.Info($"Sensor service enumerated {_addressById.Count} ring0 address(es).");

        // The catalog is built once and cached, and this provider learns its addresses
        // several seconds after that — the service is demand-started, connects, and only
        // then reports what it can read. Without this the ring0 sensors existed and were
        // being polled while the catalog denied they were there, so CPU package temperature
        // worked on a panel that was already bound to it, but could not be found in the
        // picker or resolve its own label until the next restart.
        CatalogChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Picks out the sensors this provider supplies and gives each its address.</summary>
    internal void Adopt(IReadOnlyList<SensorDescriptor> sensors)
    {
        _addressById.Clear();
        _moduleIds.Clear();
        var catalog = new List<AddressInfo>();
        var counters = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var seenHardware = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var sensor in sensors)
        {
            if (IsModuleTemperature(sensor))
            {
                // "DIMM #3" is already unique on the machine, so it needs no device index,
                // and "memory" is the in-process tier's prefix for the usage beside it.
                var module = $"memory.{Slug(sensor.Name)}.temperature";
                _addressById[sensor.Id] = module;
                _moduleIds.Add(sensor.Id);
                catalog.Add(ModuleInfo(module, sensor.Name));
                continue;
            }

            var group = GroupOf(sensor.Category);
            if (group is null) continue;   // GPU/storage/memory usage are handled in-process

            // Index devices of the same kind the way the in-process provider does, so
            // addresses line up: cpu, cpu1, ...
            if (!seenHardware.TryGetValue(sensor.Hardware, out var prefix))
            {
                var index = counters.GetValueOrDefault(group);
                counters[group] = index + 1;
                prefix = index == 0 ? group : $"{group}{index}";
                seenHardware[sensor.Hardware] = prefix;
            }

            // Prefix first, filter second, so which sensors we keep cannot change what a
            // device is called. Addresses are in the user's config.
            if (!Contributes(group, sensor.Kind)) continue;

            var address = $"{prefix}.{Slug(sensor.Name)}.{sensor.Kind.ToLowerInvariant()}";
            _addressById[sensor.Id] = address;

            catalog.Add(new AddressInfo(
                Address: address,
                DisplayName: sensor.Name,
                Category: sensor.Category,
                Kind: KindOf(sensor.Kind),
                NaturalMin: sensor.Kind is "Temperature" ? 20 : sensor.Kind is "Load" ? 0 : null,
                NaturalMax: sensor.Kind is "Temperature" ? 95 : sensor.Kind is "Load" ? 100 : null));
        }

        if (_moduleIds.Count > 0) catalog.Add(ModuleInfo(HottestModule, "Hottest module"));

        _catalog = catalog;
    }

    private static AddressInfo ModuleInfo(string address, string name) => new(
        Address: address,
        DisplayName: name,
        Category: "Memory",
        Kind: ValueKind.Temperature,
        NaturalMin: 20,
        NaturalMax: 95);

    /// <summary>
    /// Whether this is the temperature a memory module is at.
    ///
    /// By name rather than by kind alone, because a module reports its limits and its
    /// sensor's resolution as temperatures too. Taking those would put a constant 85° on
    /// the band as the hottest module in the machine.
    /// </summary>
    private static bool IsModuleTemperature(SensorDescriptor sensor) =>
        sensor is { Category: "Memory", Kind: "Temperature" }
        && sensor.Name.StartsWith("DIMM #", StringComparison.Ordinal);

    /// <summary>
    /// Raised once the service has told us what it can read. See <see cref="IDynamicCatalog"/>:
    /// this provider's address set is discovered, not fixed.
    /// </summary>
    public event EventHandler? CatalogChanged;

    public IReadOnlyList<AddressInfo> Describe() => _catalog;

    /// <summary>
    /// Whether this sensor is one the in-process tier cannot read, and so one this provider
    /// should publish.
    ///
    /// The class comment has always said this provider "contributes exactly those ring0
    /// sensors the in-process tier drops", and nothing enforced it. Both providers answer to
    /// the <c>sensor:</c> scheme and both build addresses with the same slug algorithm and
    /// the same group prefixes, so every sensor they both keep is one address written twice
    /// per second by two writers. Correct values either way, but redundant broadcasts, and
    /// when one tier fell over it marked an address stale that the other was reading fine —
    /// so the tile's "not updating" mark flickered on a reading that was never interrupted.
    /// </summary>
    private static bool Contributes(string group, string kind)
    {
        // Elevated, the in-process tier opens the motherboard chip and the controllers
        // itself and drops nothing, so everything here would be a second copy.
        if (SensorProvider.Ring0Usable) return false;

        // Unelevated, LibreHardwareMonitor is told not to enumerate motherboard or
        // controller hardware at all, so those groups are this provider's alone.
        if (!string.Equals(group, "cpu", StringComparison.Ordinal)) return true;

        // The CPU is enumerated in-process either way — load comes from performance
        // counters and is unaffected by ring0. Only these kinds are dropped there, for
        // reading a flat zero without the driver, and only these are ours to supply.
        return kind is "Temperature" or "Power" or "Clock" or "Voltage" or "Current";
    }

    /// <summary>Null means "the in-process provider already covers this".</summary>
    private static string? GroupOf(string category) => category switch
    {
        "Cpu" => "cpu",
        "Motherboard" or "SuperIO" => "mobo",
        "Cooler" => "cooler",
        _ => null
    };

    private static ValueKind KindOf(string kind) => kind switch
    {
        "Temperature" => ValueKind.Temperature,
        "Load" or "Level" or "Control" => ValueKind.Percentage,
        "Power" => ValueKind.Watts,
        "Voltage" => ValueKind.Volts,
        "Current" => ValueKind.Amps,
        "Clock" => ValueKind.Megahertz,
        "Fan" => ValueKind.Rpm,
        "SmallData" => ValueKind.Megabytes,
        "Data" => ValueKind.Gigabytes,
        _ => ValueKind.Number
    };

    /// <summary>Must match SensorProvider.Slug so both tiers produce the same addresses.</summary>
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

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _client.Dispose();
    }
}
