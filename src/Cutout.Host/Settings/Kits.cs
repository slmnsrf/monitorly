using System.Text.Json;
using Cutout.Config;

namespace Cutout.Settings;

/// <summary>
/// A ready-made cell: one part of the machine, with every reading about it already wired.
///
/// The picker started as a list of individual addresses, which is honest and almost
/// useless as a starting point — "CPU Load" and "Core (Tctl/Tdie) Temperature" and
/// "% Processor Performance" are three entries a newcomer has no reason to connect, and
/// getting a good CPU cell meant knowing to bind five of them to the right inputs.
///
/// So the four cells anyone actually wants come first, named after the part rather than
/// after the sensor, and each one binds its whole set at once. Everything underneath is
/// still there for someone who wants a specific reading.
/// </summary>
public sealed record WidgetKit(
    string Id,
    string Name,
    string Summary,
    string WidgetId,
    Dictionary<string, string> Inputs,
    Dictionary<string, object> Settings)
{
    /// <summary>Applies this kit to a cell, replacing whatever was there.</summary>
    public void ApplyTo(WidgetInstance cell)
    {
        cell.WidgetId = WidgetId;
        cell.Inputs.Clear();
        cell.Settings.Clear();

        foreach (var (name, address) in Inputs) cell.Inputs[name] = address;
        foreach (var (key, value) in Settings)
            cell.Settings[key] = JsonSerializer.SerializeToElement(value);
    }
}

public static class Kits
{
    /// <summary>
    /// In the order they belong on a band: what the weather is doing, then what the machine
    /// is doing, heaviest part first, then the clock.
    /// </summary>
    public static IReadOnlyList<WidgetKit> All { get; } =
    [
        // The last five are what make the sky track the real sun and moon rather than a
        // fixed noon. They are bound here as well as in DefaultConfig so a cell added from
        // the picker gets the same sky as one that came with the install — the whole point
        // of a kit being that those two cannot describe the same part differently.
        new("weather", "Weather",
            "Conditions where you are, with a sky that follows the real sunrise and sunset. " +
            "Needs no account or API key.",
            "weather",
            new()
            {
                ["value"] = "http:weather.temp",
                ["code"] = "http:weather.code",
                ["isDay"] = "http:weather.isDay",
                ["feels"] = "http:weather.feels",
                ["wind"] = "http:weather.wind",
                ["humidity"] = "http:weather.humidity",
                ["high"] = "http:weather.high",
                ["low"] = "http:weather.low",
                ["sunrise"] = "http:weather.sunrise",
                ["sunset"] = "http:weather.sunset",
                ["sunriseNext"] = "http:weather.sunriseNext",
                ["utcOffset"] = "http:weather.utcOffset",
                ["lat"] = "http:weather.lat"
            },
            new() { ["label"] = "Weather", ["detail"] = "feels" }),

        new("cpu", "CPU",
            "Load and temperature, with the live clock beside it. Fan and pump on hover.",
            "usage",
            new()
            {
                ["value"] = "system:cpu.load",
                ["temp"] = "sensor:cpu.core-tctl-tdie.temperature",
                ["clock"] = "system:cpu.clockMhz",
                ["detail1"] = "sensor:mobo.cpu-fan.control",
                ["detail2"] = "sensor:mobo.pump-fan.control"
            },
            new()
            {
                ["label"] = "CPU", ["unit"] = "%", ["min"] = 0, ["max"] = 100,
                ["tempWarn"] = 70, ["tempCritical"] = 80, ["clockUnit"] = "ghz",
                ["detail1Label"] = "CPU Fan", ["detail1Unit"] = "%",
                ["detail2Label"] = "CPU Pump", ["detail2Unit"] = "%"
            }),

        // "How much of the card is being used" is two questions, not one: the cores and the
        // memory. Neither answers the other — a card at 4% load holding 15 of 16 GB is
        // about to stutter, and a load figure alone says it is idle — so both are bound
        // here, and the capacity with them, because a used figure with nothing to be a
        // fraction of is a number with no scale.
        new("gpu", "GPU",
            "Load and VRAM, with temperature top right. Core clock, fan and power draw on hover.",
            "usage",
            new()
            {
                ["value"] = "sensor:gpu.gpu-core.load",
                ["temp"] = "sensor:gpu.gpu-core.temperature",
                ["clock"] = "sensor:gpu.gpu-core.clock",
                ["vram"] = "sensor:gpu.gpu-memory-used.smalldata",
                ["vramTotal"] = "sensor:gpu.gpu-memory-total.smalldata",
                ["detail1"] = "sensor:gpu.gpu-fan-1.fan",
                ["detail2"] = "sensor:gpu.gpu-package.power"
            },
            new()
            {
                ["label"] = "GPU", ["unit"] = "%", ["min"] = 0, ["max"] = 100,
                ["tempWarn"] = 70, ["tempCritical"] = 80,
                // LibreHardwareMonitor reports VRAM in megabytes, so the two addresses above
                // arrive as 2,388 and 16,303 for a card holding 2.3 of 16 GB. Without this
                // the tile reads "2,388 / 16,303 GB".
                ["vramUnit"] = "gb",
                ["detail1Label"] = "GPU Fan", ["detail1Unit"] = "RPM",
                ["detail2Label"] = "Power", ["detail2Unit"] = "W"
            }),

        new("memory", "Memory",
            "How much is in use against how much is installed, with the hottest module's " +
            "temperature top right. Speed on hover.",
            "readout",
            new()
            {
                ["value"] = "system:memory.usedGb",
                ["total"] = "system:memory.installedGb",
                ["temp"] = "sensor:memory.dimms-max.temperature",
                ["detail1"] = "system:memory.speedMts"
            },
            new()
            {
                ["label"] = "Memory", ["unit"] = "GB",
                // The high and critical limits DDR5 modules report about themselves.
                ["tempWarn"] = 55, ["tempCritical"] = 85,
                ["detail1Label"] = "Speed", ["detail1Unit"] = "MT/s"
            }),

        // The clock widget takes the time on one input and the date on another, so a cell
        // built by binding "Time" to a readout gets the time and loses the date. Nothing
        // about that is discoverable from a list of addresses, which is what a kit is for.
        // The only cell on the band that reports on something other than the PC. Both
        // devices are bound at once because "how much charge is left" is one question
        // asked of everything on the desk, not one per device.
        new("battery", "Peripheral battery",
            "Charge left in your wireless mouse and headset. Each bar turns amber and then " +
            "red as it runs down.",
            "battery",
            new()
            {
                ["value"] = "device:mouse.battery",
                ["charging"] = "device:mouse.charging",
                ["online"] = "device:mouse.online",
                ["second"] = "device:headset.battery",
                ["secondCharging"] = "device:headset.charging",
                ["secondOnline"] = "device:headset.online"
            },
            new()
            {
                ["label"] = "Mouse", ["icon"] = "mouse",
                ["secondLabel"] = "Headset", ["secondIcon"] = "headset",
                ["warnBelow"] = 30, ["criticalBelow"] = 15
            }),

        new("clock", "Clock",
            "The time, with today's date under it.",
            "clock",
            new()
            {
                ["value"] = "system:clock.time",
                ["date"] = "system:clock.date"
            },
            new() { ["label"] = "Clock" })
    ];

    /// <summary>
    /// The kit a cell was built from, or null if it was not built from one.
    ///
    /// Matched on what the cell reads and how it draws it, not on the instance id: the id
    /// is only a name and the user is free to change it. Both halves are needed — a bare
    /// meter bound to <c>system:cpu.load</c> is a perfectly good cell but it is not the CPU
    /// kit, and calling it "CPU" would promise the temperature and clock that a meter has
    /// nowhere to put.
    ///
    /// Deliberately not stamped into the cell's settings. A mark saved in config goes stale
    /// the moment someone edits the file by hand, and then the name on screen describes a
    /// cell that no longer exists; derived from the binding it cannot disagree with itself.
    /// </summary>
    public static WidgetKit? Match(WidgetInstance? cell)
    {
        if (cell is null || !cell.Inputs.TryGetValue("value", out var bound)) return null;

        return All.FirstOrDefault(k =>
            string.Equals(k.WidgetId, cell.WidgetId, StringComparison.OrdinalIgnoreCase) &&
            k.Inputs.TryGetValue("value", out var address) &&
            string.Equals(address, bound, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Whether a panel already carries this kit. Two cells showing the same part is not an
    /// error, but it is almost never what someone means to do, so the picker offers it as
    /// already taken rather than silently allowing a duplicate.
    /// </summary>
    public static bool IsOnPanel(this WidgetKit kit, PanelConfig? panel) =>
        panel is not null && panel.Widgets.Any(w =>
            string.Equals(Match(w)?.Id, kit.Id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The first sentence of the summary, for places with one line to spend. Kept as a
    /// prefix of the full text rather than a second string so the two cannot drift apart.
    /// </summary>
    public static string ShortSummary(this WidgetKit kit)
    {
        var stop = kit.Summary.IndexOf(". ", StringComparison.Ordinal);
        return stop < 0 ? kit.Summary : kit.Summary[..stop];
    }
}
