using System.Text.Json;
using Cutout.Config;
using Cutout.Diagnostics;
using Cutout.Shell;

namespace Cutout.Settings;

/// <summary>
/// Moving the weather, from wherever the user asked.
///
/// This lives outside the settings window because there are now two ways in and only one of
/// them has a settings window open: the cell's own right-click menu on the band, and the
/// row in Settings. The window's copy could not be the shared one — it reached for
/// <c>Resources</c>, <c>Status</c> and <c>RebuildAll</c>, none of which exist when the user
/// is pointing at the band. The settings card already promised "right-clicking the weather
/// cell above does the same thing", which was untrue until this existed.
/// </summary>
public static class WeatherSources
{
    /// <summary>
    /// The HTTP source a cell reads, if that source's location can be moved. Null for
    /// everything else, which is most cells.
    /// </summary>
    public static string? MovableSourceFor(CutoutConfig config, WidgetInstance widget)
    {
        if (!widget.Inputs.TryGetValue("value", out var bound) ||
            !bound.StartsWith("http:", StringComparison.OrdinalIgnoreCase)) return null;

        // "http:weather.temp" — the source name is between the scheme and the first dot.
        var path = bound["http:".Length..];
        var dot = path.IndexOf('.');
        var name = dot < 0 ? path : path[..dot];

        return config.Providers.Http.Sources.TryGetValue(name, out var source) &&
               WeatherLocation.IsMovable(source)
            ? name
            : null;
    }

    /// <summary>
    /// What to call the place, taken from the label on a cell that reads this source.
    ///
    /// There is nowhere else to keep it: an HTTP source stores a URL, and coordinates do not
    /// reverse into a name without asking the network again. The label is what the user sees
    /// on the band anyway, so it is the honest answer to "where is this".
    /// </summary>
    public static string? LabelOf(CutoutConfig config, string sourceName)
    {
        var prefix = $"http:{sourceName}.";

        foreach (var panel in config.Panels)
        foreach (var cell in panel.Widgets)
        {
            if (!cell.Inputs.TryGetValue("value", out var bound) ||
                !bound.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;

            if (cell.GetString("label") is { Length: > 0 } label) return label;
        }

        return null;
    }

    /// <summary>
    /// Points the source at a place and renames every cell that reads it, then saves once.
    ///
    /// Renaming matters more than it sounds: the label is the only thing on the band that
    /// says where the weather is, so moving the coordinates and leaving "ISTANBUL" over them
    /// would produce a cell that is confidently wrong about the fact the user just changed.
    ///
    /// The renames go through the host so the panels are re-applied in place. A weather move
    /// touches both halves of config — the URL under <c>providers</c> and a label on every
    /// cell reading it — and the second half alone used to be enough to change each affected
    /// panel's fingerprint and have it torn down and rebuilt. That rebuild raced the provider
    /// restart the URL change had already started, and the panel that came back was seeded
    /// from a hub that no longer existed. Now only the providers restart, which is the part
    /// that genuinely has to.
    /// </summary>
    /// <returns>What to tell the user, or null if there was nothing to move.</returns>
    public static string? MoveTo(AppHost host, string sourceName, Place place)
    {
        var config = host.Config.Current;

        if (!config.Providers.Http.Sources.TryGetValue(sourceName, out var live))
            return null;

        WeatherLocation.MoveTo(live, place);

        var prefix = $"http:{sourceName}.";
        var renamed = new List<(string PanelId, string InstanceId)>();

        foreach (var panel in config.Panels)
        foreach (var cell in panel.Widgets)
        {
            if (!cell.Inputs.TryGetValue("value", out var bound) ||
                !bound.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;

            cell.Settings["label"] = JsonSerializer.SerializeToElement(place.Name);
            renamed.Add((panel.Id, cell.InstanceId));
        }

        host.CommitWidgetSettings(renamed);

        // Forces the provider restart the URL change needs, rather than waiting on the file
        // watcher. The panels are already correct and their fingerprints already refreshed,
        // so the reload finds nothing else to do.
        host.ReloadNow();

        Log.Info($"Weather source '{sourceName}' moved to {place.Full}.");

        // The forecast interval is ten minutes, so the cell keeps the old reading until the
        // next poll. Saying so stops it reading as a change that did not take.
        return $"Weather set to {place.Full}. The reading updates on the next fetch.";
    }
}
