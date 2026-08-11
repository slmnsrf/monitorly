using System.Globalization;

namespace Cutout.Providers;

/// <summary>
/// What kind of quantity an address carries. Drives unit symbols, default formatting,
/// sensible meter ranges and threshold semantics, so a user who binds a widget to an
/// address does not have to hand-enter four fields the host already knows.
/// </summary>
public enum ValueKind
{
    Number,
    Percentage,
    Temperature,
    Bytes,
    Megabytes,
    Gigabytes,
    BitsPerSecond,
    BytesPerSecond,
    Watts,
    Volts,
    Amps,
    Megahertz,
    Rpm,
    Duration,
    Text,
    Timestamp
}

/// <summary>
/// Metadata for one addressable value.
///
/// Without this, an address is a bare string and every binding costs the user four
/// manual fields (label, unit, min, max) plus a guess at what the number means. With
/// it, picking <c>sensor:gpu.gpu-core.temperature</c> auto-fills "GPU Core", "°C",
/// 20-95, and the settings UI can present a searchable, categorised, human-readable
/// picker instead of a list of slugs.
///
/// <see cref="Available"/> is deliberately part of the model: an address that exists
/// but cannot currently be read (ring0 sensors on an unelevated process) must be
/// discoverable, with the reason and the fix, rather than silently absent.
/// </summary>
public sealed record AddressInfo(
    string Address,
    string DisplayName,
    string Category,
    ValueKind Kind = ValueKind.Number,
    double? NaturalMin = null,
    double? NaturalMax = null,
    bool Available = true,
    string? UnavailableReason = null,
    string? FixHint = null)
{
    /// <summary>Unit symbol for display. Explicit override wins over the kind's default.</summary>
    public string? UnitOverride { get; init; }

    public string Unit => UnitOverride ?? Units.Symbol(Kind);

    /// <summary>Meter range, falling back to the kind's conventional range.</summary>
    public (double Min, double Max)? Range =>
        NaturalMin is { } lo && NaturalMax is { } hi && hi > lo
            ? (lo, hi)
            : Units.DefaultRange(Kind);
}

public static class Units
{
    public static string Symbol(ValueKind kind) => kind switch
    {
        ValueKind.Percentage => "%",
        ValueKind.Temperature => "°C",
        ValueKind.Bytes => "B",
        ValueKind.Megabytes => "MB",
        ValueKind.Gigabytes => "GB",
        ValueKind.BitsPerSecond => "Mb/s",
        ValueKind.BytesPerSecond => "MB/s",
        ValueKind.Watts => "W",
        ValueKind.Volts => "V",
        ValueKind.Amps => "A",
        ValueKind.Megahertz => "MHz",
        ValueKind.Rpm => "RPM",
        _ => ""
    };

    /// <summary>Conventional meter range where one exists. Null means "no natural bound".</summary>
    public static (double, double)? DefaultRange(ValueKind kind) => kind switch
    {
        ValueKind.Percentage => (0, 100),
        ValueKind.Temperature => (20, 95),
        _ => null
    };

    /// <summary>
    /// Display formatting. Keeps digit counts stable so an always-visible panel does
    /// not jitter its layout every time a value crosses a power of ten, and never
    /// emits floating point noise like 0.30000000000000004.
    /// </summary>
    public static string Format(double value, ValueKind kind)
    {
        var c = CultureInfo.CurrentCulture;
        return kind switch
        {
            ValueKind.Percentage => value.ToString(value >= 99.95 ? "0" : "0.#", c),
            ValueKind.Temperature => value.ToString("0.#", c),
            ValueKind.Megabytes or ValueKind.Gigabytes => value.ToString("0.#", c),
            ValueKind.Watts or ValueKind.Volts or ValueKind.Amps => value.ToString("0.#", c),
            ValueKind.Megahertz or ValueKind.Rpm => value.ToString("0", c),
            ValueKind.BitsPerSecond or ValueKind.BytesPerSecond =>
                value >= 100 ? value.ToString("0", c) : value.ToString("0.#", c),
            _ => Math.Abs(value) >= 1000
                ? value.ToString("#,0", c)
                : value.ToString(Math.Abs(value) >= 100 ? "0" : "0.##", c)
        };
    }
}
