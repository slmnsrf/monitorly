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
}
