using Cutout.Diagnostics;
using Cutout.Providers.Hid;

namespace Cutout.Providers;

/// <summary>One peripheral this provider knows how to ask.</summary>
/// <param name="Slug">The address prefix, e.g. "mouse" in <c>device:mouse.battery</c>.</param>
public sealed record KnownPeripheral(
    string Slug, string DisplayName, ushort Vid, ushort Pid,
    Func<IReadOnlyList<HidInterface>, ushort, BatteryReading?> Read);

/// <summary>
/// Battery for wireless peripherals, over their own HID protocols.
///
/// The band already answers "is the machine working hard"; this answers the other question
/// people glance at a screen for, which is whether the thing in their hand is about to stop
/// working. Nothing else on the panel comes from a device rather than the PC.
///
/// Addressed as <c>device:mouse.battery</c> and <c>device:headset.battery</c>. The slug is
/// the role rather than the model, so replacing a mouse with a different supported one
/// keeps a working config: only the entry in <see cref="Catalog"/> changes.
///
/// Polled slowly on purpose. A battery moves by a percent an hour, every read is real I/O
/// to a device over a radio link, and the mouse's own answer is only accurate to about
/// 0.4% anyway. Once a minute is far more often than the number can actually change.
/// </summary>
public sealed class DeviceProvider : IProvider
{
    public string Scheme => "device";
    public int IntervalMs { get; }

#pragma warning disable CS0067
    /// <summary>Never raised: every read here fails by returning null rather than throwing.</summary>
    public event EventHandler<ProviderFault>? Faulted;
#pragma warning restore CS0067

    /// <summary>
    /// The peripherals with a known protocol.
    ///
    /// Deliberately a short, explicit list rather than an attempt at every device a vendor
    /// makes. These protocols vary by model and a wrong guess is not a failed read — it is
    /// a plausible wrong number, or a write to a channel that also carries the device's
    /// settings. A device that is not here reports nothing, which is honest.
    /// </summary>
    public static readonly IReadOnlyList<KnownPeripheral> Catalog =
    [
        new("mouse", "Razer Basilisk V3 Pro",
            PeripheralBattery.RazerVendor, 0x00CD, PeripheralBattery.ReadRazer),

        new("headset", "SteelSeries Arctis Pro Wireless",
            PeripheralBattery.SteelSeriesVendor, 0x1290, PeripheralBattery.ReadArctis)
    ];

    private readonly Dictionary<string, BatteryReading> _last = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _present = new(StringComparer.OrdinalIgnoreCase);

    public DeviceProvider(int intervalMs) => IntervalMs = intervalMs;

    public IReadOnlyList<AddressInfo> Describe()
    {
        var list = new List<AddressInfo>();

        foreach (var device in Catalog)
        {
            var here = _present.Contains(device.Slug);

            // Listed even when absent, with the reason, rather than hidden. A user who
            // unplugs a dongle should find the address greyed out and explained, not
            // silently gone — the same rule the ring0 sensors follow.
            list.Add(new AddressInfo(
                $"{device.Slug}.battery",
                $"{device.DisplayName} battery",
                "Peripherals",
                ValueKind.Percentage,
                Available: here,
                UnavailableReason: here ? null : $"{device.DisplayName} is not connected.",
                FixHint: here ? null : "Switch the device on, or plug its wireless receiver in."));

            list.Add(new AddressInfo(
                $"{device.Slug}.online",
                $"{device.DisplayName} connected",
                "Peripherals",
                ValueKind.Number,
                Available: here));

            list.Add(new AddressInfo(
                $"{device.Slug}.charging",
                $"{device.DisplayName} charging",
                "Peripherals",
                ValueKind.Number,
                Available: here));
        }

        return list;
    }

    public Task<IReadOnlyDictionary<string, object?>> PollAsync(CancellationToken ct)
    {
        var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

        // Enumerated once per poll and shared, rather than per device: walking the HID
        // interface list is the expensive half, and both devices are found in one pass.
        var interfaces = HidDevices.Enumerate(
            PeripheralBattery.RazerVendor, PeripheralBattery.SteelSeriesVendor);

        _present.Clear();

        foreach (var device in Catalog)
        {
            ct.ThrowIfCancellationRequested();

            if (!interfaces.Any(i => i.Vid == device.Vid && i.Pid == device.Pid)) continue;
            _present.Add(device.Slug);

            BatteryReading? reading;
            try { reading = device.Read(interfaces, device.Pid); }
            catch (Exception ex)
            {
                Log.Debug($"[device] reading {device.Slug} threw: {ex.Message}");
                continue;
            }

            if (reading is null) continue;

            reading = Debounce(device.Slug, reading);
            _last[device.Slug] = reading;

            values[$"{device.Slug}.online"] = reading.Online ? 1 : 0;
            if (reading.Percent is { } percent) values[$"{device.Slug}.battery"] = percent;
            if (reading.Charging is { } charging) values[$"{device.Slug}.charging"] = charging ? 1 : 0;
        }

        return Task.FromResult<IReadOnlyDictionary<string, object?>>(values);
    }

    /// <summary>
    /// Rejects a single implausible reading in favour of the last good one.
    ///
    /// The mouse occasionally answers a query with zero — observed across repeated reads
    /// minutes apart, with a success status and a well-formed reply, while the true level
    /// was unchanged. It is the radio link rather than the battery: the device answers
    /// before it has the figure to hand.
    ///
    /// A band that reports a mouse as flat when it is not is worse than one that is a
    /// minute out of date, so a drop to zero from a healthy level is discarded once. Only
    /// once: two zeroes in a row are believed, because a device really can go flat, and a
    /// filter that can never be convinced is a filter that lies in the other direction.
    /// </summary>
    private BatteryReading Debounce(string slug, BatteryReading reading)
    {
        _last.TryGetValue(slug, out var previous);

        if (!IsDroppedRead(reading, previous, _suspect.Contains(slug)))
        {
            _suspect.Remove(slug);
            return reading;
        }

        _suspect.Add(slug);
        Log.Debug($"[device] {slug} reported 0% after {previous!.Percent}%; " +
                  "treating it as a dropped read and keeping the previous value.");
        return previous;
    }

    /// <summary>
    /// Whether a zero should be disbelieved this once. Pure, so the rule can be tested
    /// without a device on the desk.
    /// </summary>
    internal static bool IsDroppedRead(BatteryReading incoming, BatteryReading? previous, bool alreadySuspect)
    {
        if (incoming.Percent is not 0) return false;
        if (previous?.Percent is null or 0) return false;

        // The second consecutive zero is believed: a device really can go flat, and a
        // filter that can never be convinced lies in the other direction.
        return !alreadySuspect;
    }

    private readonly HashSet<string> _suspect = new(StringComparer.OrdinalIgnoreCase);

    public void Dispose() { }
}
