using System.Text.Json;
using Cutout.Config;

namespace Cutout.Settings;

/// <summary>
/// The weather cell's clock format, as it is stored on a cell.
///
/// A separate type for what is, in the end, one string in one dictionary — because that
/// string has to be read and written identically in two places that must never disagree:
/// the control in the settings window, and any other caller that wants to know what a cell
/// is currently set to. The widget's own script applies the same rule on the other side of
/// the bridge (anything that is not "12" is twenty-four hour), so the default lives in two
/// languages and this is the half of it that can be tested.
///
/// There is deliberately no generic mechanism behind this. <c>widget.json</c>'s
/// <c>settings</c> block documents what a widget accepts and nothing in the host reads it;
/// see <see cref="Widgets.WidgetManifest.Settings"/>. Every setting a user can change from
/// the window is named explicitly somewhere, and this is where this one is named.
/// </summary>
public static class WeatherClock
{
    /// <summary>The widget this setting belongs to. Cells drawing anything else have no clock.</summary>
    public const string WidgetId = "weather";

    /// <summary>The settings key, which is the same string the widget's script reads.</summary>
    public const string Key = "clock";

    public const string TwentyFour = "24";
    public const string Twelve = "12";

    /// <summary>
    /// What this cell's clock currently reads as.
    ///
    /// Twenty-four hour for a cell that has never been told, for a cell told something
    /// nobody recognises, and for a null cell — which is what the settings window has for a
    /// moment after config is reloaded from under it. Every unknown lands on the default
    /// rather than on an error, because the alternative is a segmented control with neither
    /// segment lit and no way for the user to tell what the cell is actually doing.
    /// </summary>
    public static string Read(WidgetInstance? cell) =>
        string.Equals(cell?.GetString(Key), Twelve, StringComparison.OrdinalIgnoreCase)
            ? Twelve
            : TwentyFour;

    /// <summary>
    /// Sets it, and reports whether that changed anything.
    ///
    /// The edit model in the settings window saves only when something actually changed and
    /// says so only when it saved, so a write that is already the current value has to be
    /// able to say "no" rather than rewriting config and claiming a change.
    ///
    /// The default is stored explicitly rather than removed. A cell whose config says
    /// nothing and a cell whose config says "24" behave identically today, but a key that
    /// disappears when it is set back to the default is a setting the user cannot see they
    /// have set, and config is a file people read.
    /// </summary>
    public static bool Write(WidgetInstance cell, string? value)
    {
        ArgumentNullException.ThrowIfNull(cell);

        var wanted = string.Equals(value, Twelve, StringComparison.OrdinalIgnoreCase)
            ? Twelve
            : TwentyFour;

        if (string.Equals(cell.GetString(Key), wanted, StringComparison.Ordinal)) return false;

        cell.Settings[Key] = JsonSerializer.SerializeToElement(wanted);
        return true;
    }

    /// <summary>Whether this cell is one that draws a clock at all.</summary>
    public static bool Applies(WidgetInstance? cell) =>
        cell is not null &&
        string.Equals(cell.WidgetId, WidgetId, StringComparison.OrdinalIgnoreCase);
}
