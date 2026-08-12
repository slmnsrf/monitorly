using Cutout.Providers;

namespace Cutout.Settings;

/// <summary>
/// Which presentation widget suits a value, for the one place a cell is built from nothing
/// but an address: the Data destination's "Show on the band".
///
/// Only a starting point. Every cell's "Draws as" column offers the whole set, so this has
/// to be a good guess rather than the right answer — but a bad guess is expensive, because
/// it is the first thing the user sees after clicking and it teaches them what the app
/// thinks their value is.
/// </summary>
public static class Presentations
{
    public static string For(ValueKind kind) => kind switch
    {
        // Both have a range worth drawing against, and the meter draws that range.
        ValueKind.Percentage or ValueKind.Temperature => "meter",

        // The readout's manifest declares its `value` input as a number, so handing it a
        // string is asking for a cell that renders NaN. The text widget exists for exactly
        // this — "any string value, such as uptime or a shell command result".
        ValueKind.Text or ValueKind.Timestamp => "text",

        // Bytes, rates, watts, volts, clocks, fan speeds and plain numbers. None has a
        // natural full-scale to draw a bar against, so the number itself is the reading.
        _ => "readout"
    };
}
