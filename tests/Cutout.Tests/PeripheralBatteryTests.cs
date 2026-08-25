using Cutout.Providers;
using Cutout.Providers.Hid;
using Cutout.Widgets;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// The rule that decides whether a peripheral's battery reading is believed.
///
/// The mouse occasionally answers a well-formed query with zero while its real level is
/// unchanged — observed live, three reads minutes apart, two reporting 26/255 and one
/// reporting nothing at all with the same success status. It is the radio link rather than
/// the battery, and a band that announces a flat mouse because of it is worse than one that
/// is a minute out of date.
/// </summary>
public class BatteryDebounceTests
{
    private static BatteryReading At(double? percent) => new(percent, null, Online: true);

    [Fact]
    public void A_normal_reading_is_always_believed() =>
        Assert.False(DeviceProvider.IsDroppedRead(At(42), At(45), alreadySuspect: false));

    [Fact]
    public void A_lone_zero_after_a_healthy_level_is_discarded() =>
        Assert.True(DeviceProvider.IsDroppedRead(At(0), At(26), alreadySuspect: false));

    /// <summary>
    /// The point of the whole rule: a device really can go flat, so the filter has to be
    /// convincible. A second zero is the device meaning it.
    /// </summary>
    [Fact]
    public void A_second_consecutive_zero_is_believed() =>
        Assert.False(DeviceProvider.IsDroppedRead(At(0), At(26), alreadySuspect: true));

    /// <summary>
    /// Nothing to fall back to. A first-ever reading of zero is the only thing known about
    /// the device, and inventing a better number would be worse than reporting it.
    /// </summary>
    [Fact]
    public void A_zero_with_no_previous_reading_is_believed() =>
        Assert.False(DeviceProvider.IsDroppedRead(At(0), null, alreadySuspect: false));

    [Fact]
    public void A_zero_after_a_zero_is_believed() =>
        Assert.False(DeviceProvider.IsDroppedRead(At(0), At(0), alreadySuspect: false));

    /// <summary>A device that did not answer is not the same as one reporting empty.</summary>
    [Fact]
    public void A_missing_reading_is_not_treated_as_a_dropped_zero() =>
        Assert.False(DeviceProvider.IsDroppedRead(At(null), At(26), alreadySuspect: false));
}

/// <summary>
/// Every address the device provider offers, present or not.
///
/// A peripheral that is switched off must still appear in the Data tab, greyed with the
/// reason, rather than vanishing — the same rule the ring0 sensors follow, and for the same
/// reason: an address that disappears looks like a bug in the app rather than a device
/// that is off.
/// </summary>
public class DeviceCatalogTests
{
    [Fact]
    public void Every_peripheral_offers_a_battery_address_even_when_absent()
    {
        var described = new DeviceProvider(60000).Describe();

        foreach (var device in DeviceProvider.Catalog)
        {
            var battery = described.FirstOrDefault(a => a.Address == $"{device.Slug}.battery");

            Assert.NotNull(battery);
            Assert.Equal(ValueKind.Percentage, battery.Kind);

            // Nothing is plugged in during a test run, so these carry their explanation.
            Assert.False(battery.Available);
            Assert.NotNull(battery.UnavailableReason);
            Assert.NotNull(battery.FixHint);
        }
    }

    [Fact]
    public void A_battery_address_ranges_zero_to_a_hundred() =>
        Assert.Equal((0d, 100d),
            new DeviceProvider(60000).Describe().First(a => a.Address.EndsWith(".battery")).Range);

    [Fact]
    public void Peripheral_slugs_are_unique() =>
        Assert.Equal(DeviceProvider.Catalog.Count,
            DeviceProvider.Catalog.Select(d => d.Slug).Distinct(StringComparer.OrdinalIgnoreCase).Count());

    /// <summary>
    /// Polling with no supported hardware present yields nothing and throws nothing. This
    /// runs on every machine the suite runs on, none of which has the devices.
    /// </summary>
    [Fact]
    public async Task Polling_with_no_devices_present_is_quiet()
    {
        var values = await new DeviceProvider(60000).PollAsync(CancellationToken.None);
        Assert.All(values.Keys, k => Assert.Contains('.', k));
    }
}

/// <summary>
/// How much of the band each cell gets.
///
/// Pinned because adding a sixth cell to a five-cell band silently produced a cell of zero
/// width: the five existing cells carried explicit shares summing to exactly 100, so the
/// new one — left blank, meaning "an equal cut of what is left" — was allotted the nothing
/// that remained. It was in the layout, it received its settings, and it drew a strip zero
/// pixels wide, which looks exactly like a widget that failed to load.
/// </summary>
public class BandShareTests
{
    [Fact]
    public void A_blank_cell_gets_nothing_when_the_others_have_claimed_the_band()
    {
        var shares = BandShares.Effective([24, 18, 18, 18, null, 22]);

        Assert.Equal(0, shares[4]);
        Assert.Equal(100, shares.Sum());
    }

    [Fact]
    public void A_blank_cell_takes_what_is_left()
    {
        var shares = BandShares.Effective([25, 25, null]);
        Assert.Equal(50, shares[2]);
    }

    [Fact]
    public void Two_blank_cells_split_what_is_left()
    {
        var shares = BandShares.Effective([50, null, null]);
        Assert.Equal(25, shares[1]);
        Assert.Equal(25, shares[2]);
    }

    [Fact]
    public void Six_explicit_shares_are_used_exactly()
    {
        var shares = BandShares.Effective([22, 16, 16, 16, 16, 14], "stretch");

        Assert.Equal(22, shares[0]);
        Assert.Equal(16, shares[4]);
        Assert.Equal(100, shares.Sum());
    }
}
