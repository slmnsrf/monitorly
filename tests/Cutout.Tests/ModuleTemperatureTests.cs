using Cutout.Providers;
using Cutout.Settings;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// Memory module temperatures. The sensors are on the modules themselves, behind the SMBus,
/// so only the service can read them — but the service reports them as "Memory", alongside
/// the usage figures the in-process tier already supplies and a page of SPD timings.
/// </summary>
public class ModuleTemperatureTests
{
    private const string Hottest = "memory.dimms-max.temperature";

    /// <summary>As LibreHardwareMonitor 0.9.6 describes a two-module DDR5 kit.</summary>
    private static readonly SensorDescriptor[] TwoModules =
    [
        new("s0", "Memory Used", "Memory", "Total Memory", "Data"),
        new("s1", "Memory", "Memory", "Total Memory", "Load"),
        new("s2", "DIMM #1", "Memory", "Corsair (#1)", "Temperature"),
        new("s3", "Temperature Sensor Resolution", "Memory", "Corsair (#1)", "Temperature"),
        new("s4", "Thermal Sensor Critical High Limit", "Memory", "Corsair (#1)", "Temperature"),
        new("s5", "tAA (CAS Latency Time)", "Memory", "Corsair (#1)", "Timing"),
        new("s6", "Capacity", "Memory", "Corsair (#1)", "Data"),
        new("s7", "DIMM #3", "Memory", "Corsair (#3)", "Temperature"),
        new("s8", "Thermal Sensor Critical High Limit", "Memory", "Corsair (#3)", "Temperature")
    ];

    private static readonly Dictionary<string, double> Readings = new()
    {
        ["s0"] = 16.6, ["s1"] = 26, ["s2"] = 41.5, ["s3"] = 0.25, ["s4"] = 85,
        ["s5"] = 12.67, ["s6"] = 32, ["s7"] = 43, ["s8"] = 85
    };

    private static SensorServiceProvider Provider(params SensorDescriptor[] sensors)
    {
        var provider = new SensorServiceProvider(1000);
        provider.Adopt(sensors);
        return provider;
    }

    [Fact]
    public void EachModuleIsPublishedUnderItsOwnSlot()
    {
        using var provider = Provider(TwoModules);
        var values = provider.Resolve(Readings);

        Assert.Equal(41.5, values["memory.dimm-1.temperature"]);
        Assert.Equal(43.0, values["memory.dimm-3.temperature"]);
    }

    /// <summary>
    /// The 85 is the point. A module reports the limits it was built to beside the
    /// temperature it is at, all as temperatures, and the hottest of <i>those</i> is a
    /// constant that looks like memory about to fail.
    /// </summary>
    [Fact]
    public void TheHottestModuleIsAReadingAndNeverALimit()
    {
        using var provider = Provider(TwoModules);

        Assert.Equal(43.0, provider.Resolve(Readings)[Hottest]);
    }

    /// <summary>Usage comes from the in-process tier; two writers for one address flicker.</summary>
    [Fact]
    public void NothingElseAboutMemoryIsTakenFromTheService()
    {
        using var provider = Provider(TwoModules);

        Assert.Equal(
            ["memory.dimm-1.temperature", "memory.dimm-3.temperature", Hottest],
            provider.Resolve(Readings).Keys.Order(StringComparer.Ordinal));
        Assert.Equal(
            ["memory.dimm-1.temperature", "memory.dimm-3.temperature", Hottest],
            provider.Describe().Select(a => a.Address).Order(StringComparer.Ordinal));
    }

    /// <summary>No sensor, no address: a cell bound to it then shows no number at all.</summary>
    [Fact]
    public void ModulesWithoutASensorPublishNoTemperature()
    {
        using var provider = Provider(TwoModules[0], TwoModules[1], TwoModules[6]);

        Assert.Empty(provider.Resolve(Readings));
        Assert.Empty(provider.Describe());
    }

    [Fact]
    public void AModuleThatDidNotAnswerDoesNotHideTheOneThatDid()
    {
        using var provider = Provider(TwoModules);
        var values = provider.Resolve(new Dictionary<string, double> { ["s2"] = 41.5 });

        Assert.Equal(41.5, values[Hottest]);
    }

    [Fact]
    public void TheMemoryKitShowsTheHottestModule()
    {
        var memory = Kits.All.First(k => k.Id == "memory");

        Assert.Equal($"sensor:{Hottest}", memory.Inputs["temp"]);
    }
}
