using System.Text.Json;
using Cutout.Config;
using Cutout.Settings;
using Cutout.Shell;
using Cutout.Widgets;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// Changing one cell without rebuilding the band.
///
/// Picking a different ambient used to cost a full panel teardown: the AppBar deregistered
/// and registered again, a WebView2 environment built from nothing, one cross-origin frame
/// per cell reloaded. Seconds of the whole band disappearing to change one word in one
/// cell's config — and lossy with it, because widgets are only ever sent values that
/// <i>changed</i>, so every cell whose reading is slow to move came back empty and stayed
/// empty until it happened to move.
///
/// The scheme that replaces it rests on one invariant, tested here: a settings edit applied
/// live and then saved must produce a panel fingerprint identical to the one the file
/// watcher computes when it re-reads that saved file. If the two ever disagree the reload
/// concludes the panel has changed, and the rebuild comes back — half a second later,
/// invisibly, for a change that had already been applied.
/// </summary>
public class SeamlessCellUpdateTests
{
    /// <summary>Exactly what AppHost.Fingerprint does, which is the point of comparing to it.</summary>
    private static string Fingerprint(PanelConfig panel) =>
        JsonSerializer.Serialize(panel, CutoutConfig.JsonOptions);

    private static PanelConfig Panel() => new()
    {
        Id = "top-rail",
        Widgets =
        [
            new WidgetInstance { WidgetId = "weather", InstanceId = "weather" },
            new WidgetInstance { WidgetId = "animation", InstanceId = "ambient" }
        ]
    };

    /// <summary>
    /// Save, re-read, re-serialize: the round trip the file watcher actually performs.
    /// </summary>
    private static PanelConfig RoundTrip(PanelConfig panel)
    {
        var config = new CutoutConfig { Panels = [panel] };
        var json = JsonSerializer.Serialize(config, CutoutConfig.JsonOptions);
        var reread = JsonSerializer.Deserialize<CutoutConfig>(json, CutoutConfig.JsonOptions)!;
        return reread.Panels[0];
    }

    [Fact]
    public void A_changed_setting_survives_a_save_and_reload_byte_for_byte()
    {
        var panel = Panel();
        panel.Widgets[1].Settings["preset"] = JsonSerializer.SerializeToElement("waves");

        Assert.Equal(Fingerprint(panel), Fingerprint(RoundTrip(panel)));
    }

    /// <summary>
    /// The first edit on a cell that had no settings block at all, which is the state a
    /// freshly added ambient cell is in. Adding the first key is the case most likely to
    /// change the serialized shape rather than just a value.
    /// </summary>
    [Fact]
    public void Adding_the_first_setting_survives_a_save_and_reload()
    {
        var panel = Panel();
        Assert.Empty(panel.Widgets[1].Settings);

        panel.Widgets[1].Settings["preset"] = JsonSerializer.SerializeToElement("dunes");

        Assert.Equal(Fingerprint(panel), Fingerprint(RoundTrip(panel)));
    }

    /// <summary>
    /// Two edits in a row, because the reported symptom was a second change appearing to
    /// take the first one's value.
    /// </summary>
    [Fact]
    public void A_second_edit_replaces_the_first_rather_than_accumulating()
    {
        var panel = Panel();
        var cell = panel.Widgets[1];

        cell.Settings["preset"] = JsonSerializer.SerializeToElement("waves");
        cell.Settings["preset"] = JsonSerializer.SerializeToElement("ember");

        Assert.Equal("ember", cell.GetString("preset"));
        Assert.Equal(Fingerprint(panel), Fingerprint(RoundTrip(panel)));
    }

    /// <summary>
    /// A label edit on a weather cell, which is what moving the location writes. Same
    /// invariant, different key, and this one is applied across every panel at once.
    /// </summary>
    [Fact]
    public void A_relabelled_weather_cell_survives_a_save_and_reload()
    {
        var panel = Panel();
        panel.Widgets[0].Settings["label"] = JsonSerializer.SerializeToElement("Izmir");

        Assert.Equal(Fingerprint(panel), Fingerprint(RoundTrip(panel)));
    }

    /// <summary>
    /// The push a widget receives has to carry the whole settings object, not just the key
    /// that changed. The frame script rebuilds its injected stylesheet from `border` on every
    /// settings message and the kit's bindSettings replaces rather than merges, so a partial
    /// push reads as "the user cleared everything else" — the ambient would swap and lose its
    /// frame in the same instant.
    /// </summary>
    [Fact]
    public void A_settings_push_carries_the_whole_object_and_not_just_the_change()
    {
        var cell = new WidgetInstance { WidgetId = "animation", InstanceId = "ambient" };
        cell.Settings["preset"] = JsonSerializer.SerializeToElement("swirl");
        cell.Settings["speed"] = JsonSerializer.SerializeToElement(0.5);

        var payload = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
            WidgetPanelHost.SettingsJsonFor(cell, null))!;

        Assert.Equal("swirl", payload["preset"].GetString());
        Assert.Equal(0.5, payload["speed"].GetDouble());
        Assert.True(payload.ContainsKey("border"));
    }

    /// <summary>
    /// Resolved metadata still fills the gaps on a single-cell push, so a live edit does not
    /// hand a widget back the instance id it had before the catalog was built.
    /// </summary>
    [Fact]
    public void A_single_cell_push_still_carries_resolved_metadata()
    {
        var cell = new WidgetInstance { WidgetId = "weather", InstanceId = "weather" };
        cell.Settings["label"] = JsonSerializer.SerializeToElement("Izmir");

        var metadata = new Dictionary<string, WidgetPanelHost.ResolvedMetadata>
        {
            ["weather"] = new("Weather", "°C", 0, 50)
        };

        var payload = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
            WidgetPanelHost.SettingsJsonFor(cell, metadata))!;

        // The explicit label wins; the unit the cell never specified is supplied.
        Assert.Equal("Izmir", payload["label"].GetString());
        Assert.Equal("°C", payload["unit"].GetString());
    }
}

/// <summary>
/// Which cell a right-click landed on.
///
/// A separate question from "should the band capture the cursor here", and it has to be:
/// the weather widget deliberately reports no interactive rects so that it never takes a
/// click, and it is one of exactly two widgets that now has a contextual menu. Hit-testing
/// the menu against the interactive set would have meant the menu was unreachable on the
/// widget it was built for.
/// </summary>
public class CellHitTestTests
{
    private static readonly IReadOnlyList<WidgetRect> Cells =
    [
        new("weather", 0, 0, 216, 150),
        new("cpu", 216, 0, 216, 150),
        new("ambient", 432, 0, 216, 150)
    ];

    [Fact]
    public void A_click_over_a_widget_that_takes_no_clicks_still_finds_its_cell() =>
        Assert.Equal("weather", WidgetOverlay.HitTest(Cells, 100, 75)?.InstanceId);

    [Fact]
    public void Cells_do_not_both_claim_the_pixel_on_their_shared_edge() =>
        Assert.Equal("cpu", WidgetOverlay.HitTest(Cells, 216, 75)?.InstanceId);

    [Fact]
    public void A_click_past_the_last_cell_finds_nothing() =>
        Assert.Null(WidgetOverlay.HitTest(Cells, 700, 75));
}

/// <summary>
/// Resolving a cell to the weather source it reads, which is what decides whether the cell
/// offers "Change location" at all.
/// </summary>
public class WeatherSourceResolutionTests
{
    private static CutoutConfig Config(string url)
    {
        var config = new CutoutConfig();
        config.Providers.Http.Sources["weather"] = new HttpSource { Url = url };
        return config;
    }

    private const string OpenMeteo =
        "https://api.open-meteo.com/v1/forecast?latitude=38.42&longitude=27.14&current=temperature_2m";

    private static WidgetInstance Bound(string address) =>
        new()
        {
            WidgetId = "weather",
            InstanceId = "weather",
            Inputs = { ["value"] = address }
        };

    [Fact]
    public void A_cell_reading_a_movable_source_resolves_to_it() =>
        Assert.Equal("weather",
            WeatherSources.MovableSourceFor(Config(OpenMeteo), Bound("http:weather.temp")));

    /// <summary>
    /// A source whose URL carries no coordinates cannot be moved, so the cell gets no menu
    /// entry rather than one that would do nothing.
    /// </summary>
    [Fact]
    public void A_cell_reading_a_source_with_no_coordinates_resolves_to_nothing() =>
        Assert.Null(WeatherSources.MovableSourceFor(
            Config("https://example.invalid/feed.json"), Bound("http:weather.temp")));

    [Fact]
    public void A_cell_reading_a_sensor_resolves_to_nothing() =>
        Assert.Null(WeatherSources.MovableSourceFor(
            Config(OpenMeteo), Bound("sensor:cpu.package.temp")));

    /// <summary>
    /// The label is the only record of where the weather is — coordinates do not reverse
    /// into a name without asking the network again — so it is read back off the cells.
    /// </summary>
    [Fact]
    public void The_place_name_is_read_back_from_a_cell_that_reads_the_source()
    {
        var config = Config(OpenMeteo);
        var cell = Bound("http:weather.temp");
        cell.Settings["label"] = JsonSerializer.SerializeToElement("Izmir");
        config.Panels.Add(new PanelConfig { Id = "top-rail", Widgets = [cell] });

        Assert.Equal("Izmir", WeatherSources.LabelOf(config, "weather"));
    }
}
