using Cutout.Config;
using Cutout.Interop;
using Cutout.Providers;
using Cutout.Shell;
using Cutout.Theming;
using Cutout.Widgets;
using Xunit;

namespace Cutout.Tests;

public class ConfigValidationTests
{
    private static ConfigStore Store(out string path)
    {
        path = Path.Combine(Path.GetTempPath(), "cutout-tests", Guid.NewGuid().ToString("n"), "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return new ConfigStore(path, System.Windows.Threading.Dispatcher.CurrentDispatcher);
    }

    private static ConfigLoadResult LoadJson(string json)
    {
        var store = Store(out var path);
        File.WriteAllText(path, json);
        return store.Load();
    }

    [Fact]
    public void A_valid_config_loads()
    {
        var result = LoadJson("""
            { "schemaVersion": 1, "panels": [ { "id": "p", "edge": "right", "thicknessDip": 360 } ] }
            """);

        Assert.True(result.Ok);
        Assert.Single(result.Config!.Panels);
    }

    [Fact]
    public void An_unknown_schema_version_is_refused_rather_than_guessed()
    {
        var result = LoadJson("""{ "schemaVersion": 99, "panels": [ { "id": "p" } ] }""");

        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("schemaVersion"));
    }

    [Fact]
    public void An_action_bound_to_a_dangerous_scheme_fails_the_whole_config()
    {
        // Rejected at load, not at fire time. A binding that only reveals itself as
        // unusable when the user clicks it is worse than a config that refuses to load and
        // says why.
        var result = LoadJson("""
            { "schemaVersion": 1, "panels": [ { "id": "p", "edge": "top", "widgets": [
              { "widgetId": "readout", "instanceId": "w1",
                "actions": { "go": "ms-msdt:/id PCWDiagnostic" } } ] } ] }
            """);

        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("'go'"));
    }

    [Fact]
    public void An_action_bound_to_an_https_url_loads()
    {
        var result = LoadJson("""
            { "schemaVersion": 1, "panels": [ { "id": "p", "edge": "top", "widgets": [
              { "widgetId": "readout", "instanceId": "w1",
                "actions": { "go": "https://example.com/dash" } } ] } ] }
            """);

        Assert.True(result.Ok);
        Assert.Equal("https://example.com/dash", result.Config!.Panels[0].Widgets[0].Actions["go"]);
    }

    [Fact]
    public void An_invalid_edge_is_rejected()
    {
        var result = LoadJson("""
            { "schemaVersion": 1, "panels": [ { "id": "p", "edge": "sideways" } ] }
            """);

        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("edge"));
    }

    [Fact]
    public void An_absurd_thickness_is_rejected()
    {
        // A band thicker than the screen leaves the desktop unusable, and the settings
        // UI that would fix it is behind that desktop.
        var result = LoadJson("""
            { "schemaVersion": 1, "panels": [ { "id": "p", "edge": "right", "thicknessDip": 99999 } ] }
            """);

        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("thicknessDip"));
    }

    [Fact]
    public void Duplicate_panel_ids_are_rejected()
    {
        var result = LoadJson("""
            { "schemaVersion": 1, "panels": [ { "id": "p", "edge": "right" }, { "id": "p", "edge": "left" } ] }
            """);

        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("Duplicate"));
    }

    [Fact]
    public void An_input_address_without_a_scheme_is_rejected()
    {
        var result = LoadJson("""
            { "schemaVersion": 1, "panels": [ { "id": "p", "edge": "right",
              "widgets": [ { "widgetId": "meter", "instanceId": "w", "inputs": { "value": "cpu.load" } } ] } ] }
            """);

        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("scheme:path"));
    }

    [Fact]
    public void A_non_http_source_url_is_rejected()
    {
        var result = LoadJson("""
            { "schemaVersion": 1, "panels": [ { "id": "p", "edge": "right" } ],
              "providers": { "http": { "sources": { "s": { "url": "file:///C:/secrets.txt", "intervalMs": 5000 } } } } }
            """);

        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("scheme"));
    }

    [Fact]
    public void Syntactically_broken_json_reports_a_line_number()
    {
        var result = LoadJson("{ \"schemaVersion\": 1, ");

        Assert.False(result.Ok);
        Assert.Contains(result.Errors, e => e.Contains("JSON syntax error"));
    }

    [Fact]
    public void A_missing_file_after_a_successful_load_does_not_regenerate_defaults()
    {
        // Deleting config while running must hold last-known-good, not silently replace
        // the user's configuration with defaults.
        var store = Store(out var path);
        File.WriteAllText(path, """{ "schemaVersion": 1, "panels": [ { "id": "p", "edge": "right" } ] }""");
        Assert.True(store.Load().Ok);

        File.Delete(path);
        var second = store.Load();

        Assert.False(second.Ok);
        Assert.False(File.Exists(path));
    }
}

/// <summary>
/// A tile bound to an address that produces no value must say so. The failure this guards
/// is not a crash: it is a tile that renders a bare dash, which on a machine without the
/// hardware in question is indistinguishable from the app being broken.
/// </summary>
public class TileAvailabilityTests
{
    private static WidgetTile Tile(string address, AddressInfo? info, bool catalogKnown) =>
        new(new WidgetInstance
        {
            WidgetId = "readout",
            InstanceId = "w1",
            Inputs = { ["value"] = address },
        }, info, catalogKnown);

    [Fact]
    public void An_address_no_provider_offers_is_unavailable_with_a_reason()
    {
        var tile = Tile("sensor:gpu.gpu-core.temperature", info: null, catalogKnown: true);

        Assert.True(tile.Unavailable);
        Assert.False(string.IsNullOrWhiteSpace(tile.UnavailableReason));
        // The reason has to name the address; "unavailable" alone tells the user nothing
        // about which of their widgets to go and fix.
        Assert.Contains("sensor:gpu.gpu-core.temperature", tile.UnavailableReason);
    }

    [Fact]
    public void An_address_the_catalog_marks_unreadable_keeps_the_providers_own_reason()
    {
        var info = new AddressInfo("sensor:cpu.package.temperature", "CPU Package", "CPU",
            ValueKind.Temperature, Available: false,
            UnavailableReason: "Requires the Cutout sensor service.");

        var tile = Tile(info.Address, info, catalogKnown: true);

        Assert.True(tile.Unavailable);
        Assert.Equal("Requires the Cutout sensor service.", tile.UnavailableReason);
    }

    [Fact]
    public void A_readable_address_is_available()
    {
        var info = new AddressInfo("system:cpu.load", "CPU Load", "CPU", ValueKind.Percentage);

        var tile = Tile(info.Address, info, catalogKnown: true);

        Assert.False(tile.Unavailable);
        Assert.Null(tile.UnavailableReason);
    }

    [Fact]
    public void Before_the_catalog_exists_nothing_is_claimed_either_way()
    {
        // The panel builds tiles once before providers have been enumerated. Declaring
        // everything unavailable at that moment would flash a wall of errors on startup.
        var tile = Tile("system:cpu.load", info: null, catalogKnown: false);

        Assert.False(tile.Unavailable);
    }

    [Fact]
    public void A_widget_with_no_bound_address_is_not_reported_as_unavailable()
    {
        // A clock has no input. It is not broken; it simply has nothing to resolve.
        var tile = Tile("", info: null, catalogKnown: true);

        Assert.False(tile.Unavailable);
    }
}

/// <summary>
/// What a screen reader says for a tile.
///
/// The visual tile relates its label, number and unit by position, size and colour. None of
/// that survives being spoken, so the whole reading is composed as one sentence — and the
/// composition is the entire accessible experience of this app for a blind user, which makes
/// it worth asserting rather than eyeballing.
/// </summary>
public class AccessibleNameTests
{
    private static WidgetTile Tile(AddressInfo? info, string address = "system:cpu.load") =>
        new(new WidgetInstance
        {
            WidgetId = "meter",
            InstanceId = "w1",
            Inputs = { ["value"] = address },
        }, info, catalogKnown: true);

    private static AddressInfo Info(ValueKind kind, string name = "CPU Load") =>
        new("system:cpu.load", name, "CPU", kind);

    [Fact]
    public void A_reading_is_one_sentence_of_label_value_and_spoken_unit()
    {
        var tile = Tile(Info(ValueKind.Percentage));
        tile.Apply(new ProviderValue("system:cpu.load", 42.0, false, DateTimeOffset.UtcNow));

        Assert.Equal("CPU Load, 42 percent", tile.AccessibleName);
    }

    [Theory]
    [InlineData(ValueKind.Temperature, "degrees Celsius")]
    [InlineData(ValueKind.Watts, "watts")]
    [InlineData(ValueKind.Percentage, "percent")]
    public void Units_are_spelled_for_speech_not_shown_as_symbols(ValueKind kind, string spoken)
    {
        // "°C" is read as "degree C" by some engines and skipped entirely by others, and a
        // bare "%" mid-sentence is inconsistent across all of them.
        var tile = Tile(Info(kind));
        tile.Apply(new ProviderValue("system:cpu.load", 50.0, false, DateTimeOffset.UtcNow));

        Assert.Contains(spoken, tile.AccessibleName);
        Assert.DoesNotContain("°", tile.AccessibleName);
    }

    [Fact]
    public void An_unavailable_tile_says_why_rather_than_reading_a_dash()
    {
        var tile = Tile(info: null, address: "sensor:gpu.gpu-core.temperature");

        Assert.Contains("unavailable", tile.AccessibleName);
        Assert.Contains("sensor:gpu.gpu-core.temperature", tile.AccessibleName);
        Assert.DoesNotContain("—", tile.AccessibleName);
    }

    [Fact]
    public void A_stale_tile_says_so_rather_than_presenting_a_frozen_number_as_current()
    {
        // Dimming conveys this visually. Without saying it, a screen reader user is given
        // an old number with no indication that it stopped updating.
        var tile = Tile(Info(ValueKind.Percentage));
        tile.Apply(new ProviderValue("system:cpu.load", 42.0, true, DateTimeOffset.UtcNow));

        Assert.Contains("not updating", tile.AccessibleName);
    }

    [Fact]
    public void A_tile_with_no_reading_yet_says_so_rather_than_being_silent()
    {
        var tile = Tile(Info(ValueKind.Percentage));

        Assert.Contains("no reading", tile.AccessibleName);
        Assert.StartsWith("CPU Load", tile.AccessibleName);
    }

    [Fact]
    public void The_name_updates_when_the_value_does()
    {
        // Bound through AutomationProperties.Name, so it only reaches a screen reader if
        // the change notification fires.
        var tile = Tile(Info(ValueKind.Percentage));
        var raised = new List<string>();
        tile.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? "");

        tile.Apply(new ProviderValue("system:cpu.load", 77.0, false, DateTimeOffset.UtcNow));

        Assert.Contains(nameof(WidgetTile.AccessibleName), raised);
        Assert.Contains("77", tile.AccessibleName);
    }
}

public class TrackLayoutTests
{
    private static ThemeTokens Theme => Templates.Instrument().Tokens;

    private static List<WidgetTile> Tiles(int count) =>
        Enumerable.Range(0, count)
            .Select(i => new WidgetTile(
                new WidgetInstance { WidgetId = "meter", InstanceId = $"w{i}" }, info: null))
            .ToList();

    [Fact]
    public void A_thick_horizontal_band_uses_the_full_variant()
    {
        var tiles = Tiles(4);
        TrackLayout.Apply(tiles, Theme, horizontal: true, thicknessDip: 200, mainAxisDip: 1000);

        Assert.All(tiles, t => Assert.Equal(TileVariant.Full, t.Variant));
    }

    [Fact]
    public void A_thin_band_steps_down_rather_than_clipping()
    {
        var tiles = Tiles(4);
        TrackLayout.Apply(tiles, Theme, horizontal: true, thicknessDip: 46, mainAxisDip: 1000);

        Assert.All(tiles, t => Assert.NotEqual(TileVariant.Full, t.Variant));
    }

    [Fact]
    public void Many_tiles_on_a_narrow_axis_compact_further()
    {
        var wide = Tiles(3);
        TrackLayout.Apply(wide, Theme, horizontal: true, thicknessDip: 200, mainAxisDip: 1200);

        var crowded = Tiles(14);
        TrackLayout.Apply(crowded, Theme, horizontal: true, thicknessDip: 200, mainAxisDip: 1200);

        Assert.Equal(TileVariant.Full, wide[0].Variant);
        Assert.NotEqual(TileVariant.Full, crowded[0].Variant);
    }

    [Fact]
    public void Capacity_never_reports_room_for_zero_tiles()
    {
        Assert.True(TrackLayout.Capacity(mainAxisDip: 10, minimumTileDip: 500, gapDip: 8) >= 1);
    }
}

public class UnitsTests
{
    [Theory]
    [InlineData(ValueKind.Percentage, "%")]
    [InlineData(ValueKind.Temperature, "°C")]
    [InlineData(ValueKind.Watts, "W")]
    [InlineData(ValueKind.Megabytes, "MB")]
    public void Kinds_carry_their_unit_symbol(ValueKind kind, string expected) =>
        Assert.Equal(expected, Units.Symbol(kind));

    [Fact]
    public void Percentages_and_temperatures_have_a_conventional_range()
    {
        Assert.Equal((0d, 100d), Units.DefaultRange(ValueKind.Percentage));
        Assert.NotNull(Units.DefaultRange(ValueKind.Temperature));
        Assert.Null(Units.DefaultRange(ValueKind.Number));
    }

    [Fact]
    public void Formatting_does_not_emit_floating_point_noise()
    {
        var text = Units.Format(0.1 + 0.2, ValueKind.Percentage);
        Assert.DoesNotContain("0000", text);
    }

    [Fact]
    public void Large_numbers_are_grouped_and_not_shown_with_decimals()
    {
        var text = Units.Format(16303, ValueKind.Number);
        Assert.DoesNotContain(".", text);
    }
}

public class MonitorResolverTests
{
    private static MonitorInfo Monitor(string path, bool primary) => new(
        DevicePath: path,
        DeviceName: @"\\.\DISPLAY1",
        FriendlyName: "Test",
        Bounds: new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 },
        WorkArea: new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1040 },
        IsPrimary: primary,
        Dpi: 96);

    [Fact]
    public void No_configured_path_resolves_to_the_primary()
    {
        var monitors = new[] { Monitor(@"\\?\DISPLAY#A", false), Monitor(@"\\?\DISPLAY#B", true) };
        var resolved = MonitorResolver.Resolve(null, monitors);

        Assert.True(resolved!.IsPrimary);
    }

    [Fact]
    public void A_configured_path_that_is_absent_resolves_to_nothing()
    {
        // Silently relocating to the primary would carve a band out of the user's main
        // screen because they unplugged a secondary one.
        var monitors = new[] { Monitor(@"\\?\DISPLAY#B", true) };
        var resolved = MonitorResolver.Resolve(@"\\?\DISPLAY#GONE", monitors);

        Assert.Null(resolved);
    }

    [Fact]
    public void Diagnostics_may_opt_into_a_primary_fallback()
    {
        var monitors = new[] { Monitor(@"\\?\DISPLAY#B", true) };
        var resolved = MonitorResolver.Resolve(@"\\?\DISPLAY#GONE", monitors, allowPrimaryFallback: true);

        Assert.NotNull(resolved);
    }

    [Fact]
    public void A_changed_instance_suffix_still_matches_on_hardware_id()
    {
        // A driver update rewrites the instance suffix while the hardware id is stable.
        var monitors = new[] { Monitor(@"\\?\DISPLAY#GSM5B09#5&NEW&0&UID1", true) };
        var resolved = MonitorResolver.Resolve(@"\\?\DISPLAY#GSM5B09#5&OLD&0&UID1", monitors);

        Assert.NotNull(resolved);
    }
}

public class JsonPathTests
{
    private static System.Text.Json.JsonElement Doc(string json) =>
        System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void Reads_a_nested_property() =>
        Assert.Equal(21.5, JsonPath.Evaluate(Doc("""{"current":{"t":21.5}}"""), "$.current.t"));

    [Fact]
    public void Reads_an_array_index() =>
        Assert.Equal(2d, JsonPath.Evaluate(Doc("""{"a":[1,2,3]}"""), "$.a[1]"));

    [Fact]
    public void A_missing_property_yields_null() =>
        Assert.Null(JsonPath.Evaluate(Doc("""{"a":1}"""), "$.b.c"));

    [Fact]
    public void An_out_of_range_index_yields_null_rather_than_throwing() =>
        Assert.Null(JsonPath.Evaluate(Doc("""{"a":[1]}"""), "$.a[9]"));
}

public class WidgetRegistryTests
{
    private static string NewWidgetsRoot()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cutout-tests", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(Path.Combine(dir, "widgets"));
        return dir;
    }

    private static void WriteWidget(string root, string folder, string manifestJson, bool withEntry = true)
    {
        var dir = Path.Combine(root, "widgets", folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "widget.json"), manifestJson);
        if (withEntry) File.WriteAllText(Path.Combine(dir, "index.html"), "<!doctype html>");
    }

    [Fact]
    public void A_valid_widget_loads()
    {
        var root = NewWidgetsRoot();
        WriteWidget(root, "good", """{"id":"good","name":"Good","entry":"index.html"}""");

        var registry = new WidgetRegistry(root);
        registry.Scan();

        Assert.True(registry.Widgets.ContainsKey("good"));
    }

    [Fact]
    public void A_manifest_id_that_disagrees_with_the_folder_is_rejected()
    {
        // The folder is authoritative; otherwise the manifest could influence the path.
        var root = NewWidgetsRoot();
        WriteWidget(root, "folder", """{"id":"different","name":"X","entry":"index.html"}""");

        var registry = new WidgetRegistry(root);
        registry.Scan();

        Assert.Empty(registry.Widgets);
        Assert.Contains(registry.Rejected, r => r.Reason.Contains("folder"));
    }

    [Fact]
    public void An_entry_outside_the_widget_folder_is_rejected()
    {
        var root = NewWidgetsRoot();
        WriteWidget(root, "escape", """{"id":"escape","name":"X","entry":"../../../secrets.json"}""");

        var registry = new WidgetRegistry(root);
        registry.Scan();

        Assert.Empty(registry.Widgets);
        Assert.Contains(registry.Rejected, r => r.Reason.Contains("outside"));
    }

    [Fact]
    public void An_unknown_capability_is_rejected_rather_than_ignored()
    {
        var root = NewWidgetsRoot();
        WriteWidget(root, "greedy",
            """{"id":"greedy","name":"X","entry":"index.html","permissions":["filesystem"]}""");

        var registry = new WidgetRegistry(root);
        registry.Scan();

        Assert.Empty(registry.Widgets);
        Assert.Contains(registry.Rejected, r => r.Reason.Contains("capability"));
    }

    [Fact]
    public void A_missing_entry_file_is_rejected()
    {
        var root = NewWidgetsRoot();
        WriteWidget(root, "hollow", """{"id":"hollow","name":"X","entry":"index.html"}""", withEntry: false);

        var registry = new WidgetRegistry(root);
        registry.Scan();

        Assert.Empty(registry.Widgets);
    }

    [Fact]
    public void Each_instance_gets_a_distinct_origin()
    {
        // Shared origins would mean shared identity and no isolation between copies.
        var widget = new InstalledWidget("w", @"C:\w", new WidgetManifest { Id = "w" },
            new HashSet<string>());

        var a = new WidgetInstanceBinding("cpu", widget, "{}");
        var b = new WidgetInstanceBinding("gpu", widget, "{}");

        Assert.NotEqual(a.Origin, b.Origin);
    }

    /// <summary>
    /// What a fresh install looks like, pinned.
    ///
    /// These are the only things about this app most people will ever see, because most
    /// people never open the settings window — so they are product decisions rather than
    /// implementation details, and worth having to edit a test to change. Ambient because
    /// this band is on screen permanently and mostly not being looked at, which is the one
    /// thing that template is designed for.
    /// </summary>
    [Fact]
    public void A_fresh_install_gets_the_ambient_template_and_five_cells()
    {
        var panel = DefaultConfig.Create().Panels.Single();

        Assert.Equal("ambient", panel.Template);
        Assert.Equal(
            ["weather", "usage", "usage", "readout", "animation"],
            panel.Widgets.Select(w => w.WidgetId));

        // The template a panel is seeded with has to be one that exists, or the band starts
        // up unstyled and nothing says why.
        Assert.Contains(Templates.All(), t =>
            string.Equals(t.Id, panel.Template, StringComparison.OrdinalIgnoreCase));
    }
}
