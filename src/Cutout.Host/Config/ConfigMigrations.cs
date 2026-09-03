using System.Text.RegularExpressions;
using Cutout.Diagnostics;

namespace Cutout.Config;

/// <summary>
/// Brings a config written by an older build up to what the current one expects.
///
/// <para>
/// Nothing here changes what the user asked for. Every migration is <i>additive</i>: it
/// binds a value that did not exist when the file was written, and it never rewrites,
/// reorders or removes anything the user chose. That is the rule that makes it safe to run
/// on every load without asking, and it is why the schema version does not move —
/// <see cref="ConfigStore.Validate"/> rejects anything above 1, so a build that bumped the
/// version would refuse the file it had just written, and an older build would refuse a
/// file it can in fact read perfectly well.
/// </para>
/// <para>
/// Everything is idempotent by construction: each step asks whether the thing it would add
/// is already there. A second pass changes nothing and writes nothing, which matters
/// because the file is watched — a migration that always reported a change would reload,
/// migrate and save in a loop.
/// </para>
/// <para>
/// <b>That property is load-bearing, not tidiness.</b> The write-back happens inside
/// <see cref="ConfigStore.Load"/>, and the save it performs wakes the watcher, which reloads,
/// which runs this again. The cycle terminates on the second pass returning false and on
/// nothing else. A step added later that reports a change unconditionally — because it
/// rewrites a value rather than asking whether it is already right — is not a slow migration.
/// It is an infinite save loop on the user's config file.
/// </para>
/// </summary>
public static partial class ConfigMigrations
{
    /// <summary>Applies every migration in place. True if anything actually changed.</summary>
    public static bool Apply(CutoutConfig cfg)
    {
        var changed = false;

        foreach (var (name, source) in cfg.Providers.Http.Sources)
        {
            if (!UpgradeOpenMeteoSource(source)) continue;

            changed = true;
            Log.Info($"Config migration: http source '{name}' now also reports sunrise, sunset " +
                     "and the location's UTC offset, so the weather sky can follow the real sun.");
        }

        if (BindWeatherCelestialInputs(cfg))
        {
            changed = true;
            Log.Info("Config migration: existing weather cells are now bound to the sunrise " +
                     "and sunset values above.");
        }

        if (BindGpuVramInputs(cfg))
        {
            changed = true;
            Log.Info("Config migration: existing GPU cells now also read VRAM in use against " +
                     "the card's capacity.");
        }

        return changed;
    }

    // ------------------------------------------------------- the weather source's URL

    /// <summary>
    /// What the weather widget needs beyond the readings the first version asked for, as
    /// extract key to path. Two days of forecast rather than one, because the night the
    /// widget draws runs from this evening's sunset to <i>tomorrow's</i> sunrise.
    /// </summary>
    private static readonly (string Key, string Path)[] CelestialValues =
    [
        ("sunrise", "$.daily.sunrise[0]"),
        ("sunset", "$.daily.sunset[0]"),
        ("sunriseNext", "$.daily.sunrise[1]"),
        ("utcOffset", "$.utc_offset_seconds"),
        ("lat", "$.latitude")
    ];

    /// <summary>
    /// What to call the three timestamps, and that they are timestamps.
    ///
    /// A migrated config has to describe these values exactly as a freshly seeded one does,
    /// or the Data destination offers the same address as a number here and as a time there.
    /// An address with no kind is a Number, and putting a Number on the band gets a readout,
    /// whose value input is declared numeric — so a user who wanted tonight's sunset on the
    /// band would get NaN on a machine that had upgraded and 20:09 on one that had not.
    /// </summary>
    private static readonly (string Key, string Label)[] CelestialLabels =
    [
        ("sunrise", "Sunrise"),
        ("sunset", "Sunset"),
        ("sunriseNext", "Sunrise tomorrow")
    ];

    [GeneratedRegex(@"(?<=[?&]daily=)[^&#]*", RegexOptions.IgnoreCase)]
    private static partial Regex DailyFields();

    [GeneratedRegex(@"(?<=[?&]forecast_days=)\d+", RegexOptions.IgnoreCase)]
    private static partial Regex ForecastDays();

    /// <summary>
    /// Adds <c>sunrise</c> and <c>sunset</c> to an Open-Meteo forecast source and binds the
    /// values the widget reads them through.
    ///
    /// <para>
    /// Matched on the endpoint rather than on the source being named "weather": the name is
    /// the user's, and a second Open-Meteo source pointed at a different city is exactly as
    /// entitled to a working sky as the first. Conversely a source that merely calls itself
    /// weather and fetches something else entirely must not have Open-Meteo's parameters
    /// stapled onto its URL.
    /// </para>
    /// </summary>
    public static bool UpgradeOpenMeteoSource(HttpSource source)
    {
        if (!IsOpenMeteoForecast(source.Url)) return false;
        if (!Settings.WeatherLocation.IsMovable(source)) return false;

        var changed = AddDailyFields(source);

        // forecast_days=1 asks for today only, which has no tomorrow's sunrise in it. Left
        // alone when absent: the endpoint's own default is seven days, which already does.
        var days = ForecastDays().Match(source.Url);
        if (days.Success && days.Value == "1")
        {
            source.Url = ForecastDays().Replace(source.Url, "2", 1);
            changed = true;
        }

        foreach (var (key, path) in CelestialValues)
        {
            // A key the user has already defined is theirs, whatever it points at.
            if (source.Extract.ContainsKey(key)) continue;
            source.Extract[key] = path;
            changed = true;
        }

        foreach (var (key, label) in CelestialLabels)
        {
            // Only for keys this migration owns. A key the user defined themselves keeps
            // whatever presentation they gave it, including none.
            if (source.Values.ContainsKey(key) || !source.Extract.ContainsKey(key)) continue;

            source.Values[key] = new HttpValueMeta { Label = label, Kind = "Text" };
            changed = true;
        }

        return changed;
    }

    private static bool AddDailyFields(HttpSource source)
    {
        var match = DailyFields().Match(source.Url);

        if (!match.Success)
        {
            source.Url += (source.Url.Contains('?', StringComparison.Ordinal) ? "&" : "?")
                          + "daily=sunrise,sunset";
            return true;
        }

        // Appended, never replaced: the list may carry fields the user added for values of
        // their own, and those keep working only if they stay in it.
        var fields = match.Value
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        var added = false;
        foreach (var want in (string[])["sunrise", "sunset"])
        {
            if (fields.Contains(want, StringComparer.OrdinalIgnoreCase)) continue;
            fields.Add(want);
            added = true;
        }

        if (!added) return false;

        source.Url = string.Concat(
            source.Url.AsSpan(0, match.Index),
            string.Join(",", fields),
            source.Url.AsSpan(match.Index + match.Length));

        return true;
    }

    private static bool IsOpenMeteoForecast(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Host.Equals("open-meteo.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".open-meteo.com", StringComparison.OrdinalIgnoreCase))
        && uri.AbsolutePath.Contains("/forecast", StringComparison.OrdinalIgnoreCase);

    // --------------------------------------------------- the weather cells' bindings

    /// <summary>
    /// Points existing weather cells at the new values.
    ///
    /// <para>
    /// A cell binds addresses one at a time, so upgrading the source alone leaves the widget
    /// exactly as blind as it was — the values exist and nothing is looking at them. Which
    /// source a given cell reads is taken from the bindings it already has rather than
    /// assumed to be the one called "weather", because a user is free to rename it and two
    /// cells may well watch two different cities.
    /// </para>
    /// <para>
    /// An input is only added when the source can actually produce it. That is what keeps a
    /// hand-rolled weather source — someone's own API, bound to this widget — from acquiring
    /// five bindings to addresses that will never carry a value.
    /// </para>
    /// </summary>
    private static bool BindWeatherCelestialInputs(CutoutConfig cfg)
    {
        var changed = false;

        foreach (var panel in cfg.Panels)
        {
            foreach (var cell in panel.Widgets)
            {
                if (!string.Equals(cell.WidgetId, "weather", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (HttpSourceOf(cell) is not { } sourceName) continue;
                if (FindSource(cfg, sourceName) is not { } source) continue;

                foreach (var (key, _) in CelestialValues)
                {
                    if (cell.Inputs.ContainsKey(key)) continue;
                    if (!source.Extract.ContainsKey(key)) continue;

                    cell.Inputs[key] = $"http:{sourceName}.{key}";
                    changed = true;
                }
            }
        }

        return changed;
    }

    /// <summary>
    /// The http source a weather cell reads, from whichever binding names one.
    ///
    /// The temperature first because it is the one input the manifest marks required, then
    /// the two the sky is drawn from, then anything at all — a cell wired by hand may bind
    /// only the pieces its author cared about.
    /// </summary>
    private static string? HttpSourceOf(WidgetInstance cell)
    {
        foreach (var input in (string[])["value", "isDay", "code"])
            if (cell.Inputs.TryGetValue(input, out var address) && TryReadSource(address, out var named))
                return named;

        foreach (var address in cell.Inputs.Values)
            if (TryReadSource(address, out var named))
                return named;

        return null;
    }

    /// <summary>"http:weather.isDay" to "weather". False for any other scheme.</summary>
    private static bool TryReadSource(string address, out string name)
    {
        name = "";
        if (!address.StartsWith("http:", StringComparison.OrdinalIgnoreCase)) return false;

        var rest = address["http:".Length..];
        var dot = rest.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0) return false;

        name = rest[..dot];
        return true;
    }

    /// <summary>
    /// Looked up case-insensitively. The sources dictionary is deserialised with the
    /// default comparer, so "Weather" in a binding and "weather" in the source list are two
    /// different keys to it and the same source to everyone else.
    /// </summary>
    private static HttpSource? FindSource(CutoutConfig cfg, string name)
    {
        foreach (var (key, source) in cfg.Providers.Http.Sources)
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                return source;

        return null;
    }

    // ------------------------------------------------------------- the GPU cell's VRAM

    /// <summary>
    /// What the usage widget needs to draw memory alongside load, as input key to sensor
    /// name. Both or neither: the used figure on its own is a number with no scale, and the
    /// widget draws "2.3 GB" rather than "2.3 / 16 GB" without the capacity beside it.
    /// </summary>
    private static readonly (string Key, string Sensor)[] VramValues =
    [
        ("vram", "gpu-memory-used"),
        ("vramTotal", "gpu-memory-total")
    ];

    /// <summary>
    /// A GPU cell seeded before the tile could draw VRAM, matched on the address it already
    /// reads. <c>gpu</c> is the primary card's alias and <c>gpu1</c> the second, so the
    /// prefix is captured rather than assumed — a machine with an APU and a discrete card
    /// has both, and the second cell's memory is not the first cell's.
    /// </summary>
    [GeneratedRegex(@"^sensor:(gpu\d*)\.gpu-core\.load$", RegexOptions.IgnoreCase)]
    private static partial Regex GpuCoreLoad();

    /// <summary>
    /// Points existing GPU cells at the card's memory.
    ///
    /// <para>
    /// The kit binds these for any cell built from this build onwards, which does nothing
    /// for the one already on the user's band: a cell is a set of bindings written to config
    /// at the moment it was created, and re-picking the kit to acquire two of them would
    /// also discard every setting they had changed since.
    /// </para>
    /// <para>
    /// Deliberately narrow. Only the <c>usage</c> widget, because it is the only one with
    /// somewhere to draw a second reading — a meter bound to GPU load is a perfectly good
    /// cell and has nowhere to put this. And only a cell whose value is the card's core
    /// load, which is what every seeded or kit-picked GPU cell reads; a usage cell wired by
    /// hand to some other GPU sensor is not obviously about the card as a whole, and
    /// guessing wrong here writes two bindings into a file the user did not ask to have
    /// edited.
    /// </para>
    /// </summary>
    private static bool BindGpuVramInputs(CutoutConfig cfg)
    {
        var changed = false;

        foreach (var panel in cfg.Panels)
        {
            foreach (var cell in panel.Widgets)
            {
                if (!string.Equals(cell.WidgetId, "usage", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!cell.Inputs.TryGetValue("value", out var bound)) continue;

                var match = GpuCoreLoad().Match(bound);
                if (!match.Success) continue;

                var prefix = match.Groups[1].Value;

                foreach (var (key, sensor) in VramValues)
                {
                    // An input the user chose is theirs, whatever it points at. Someone
                    // watching shared memory rather than dedicated has not made a mistake.
                    if (cell.Inputs.ContainsKey(key)) continue;

                    cell.Inputs[key] = $"sensor:{prefix}.{sensor}.smalldata";
                    changed = true;
                }
            }
        }

        return changed;
    }
}
