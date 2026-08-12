using Cutout.Config;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// Bringing a config written by an older build up to date.
///
/// The migration runs unasked on every load and rewrites the user's file, so the failure
/// modes worth pinning are not "does it add the parameter" but the ones that would damage
/// something: a second pass reporting a change and looping the file watcher, a field the
/// user added to <c>daily=</c> being dropped, or an endpoint that merely resembles
/// Open-Meteo acquiring Open-Meteo's query string.
/// </summary>
public class ConfigMigrationTests
{
    /// <summary>Exactly what the first release wrote, which is what has to be upgraded.</summary>
    private const string V1Url =
        "https://api.open-meteo.com/v1/forecast" +
        "?latitude=41.0138&longitude=28.9497" +
        "&current=temperature_2m,relative_humidity_2m,apparent_temperature,is_day," +
        "precipitation,weather_code,wind_speed_10m" +
        "&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1";

    private static CutoutConfig ConfigWithWeather(string url = V1Url, string sourceName = "weather")
    {
        var cfg = new CutoutConfig();

        cfg.Providers.Http.Sources[sourceName] = new HttpSource
        {
            Url = url,
            Extract =
            {
                ["temp"] = "$.current.temperature_2m",
                ["code"] = "$.current.weather_code",
                ["isDay"] = "$.current.is_day",
                ["high"] = "$.daily.temperature_2m_max[0]",
                ["low"] = "$.daily.temperature_2m_min[0]"
            }
        };

        cfg.Panels.Add(new PanelConfig
        {
            Id = "band",
            Widgets =
            {
                new WidgetInstance
                {
                    WidgetId = "weather",
                    InstanceId = "weather",
                    Inputs =
                    {
                        ["value"] = $"http:{sourceName}.temp",
                        ["code"] = $"http:{sourceName}.code",
                        ["isDay"] = $"http:{sourceName}.isDay"
                    }
                }
            }
        });

        return cfg;
    }

    private static HttpSource Weather(CutoutConfig cfg, string name = "weather") =>
        cfg.Providers.Http.Sources[name];

    private static WidgetInstance Cell(CutoutConfig cfg) => cfg.Panels[0].Widgets[0];

    [Fact]
    public void A_first_release_config_gains_sunrise_and_sunset()
    {
        var cfg = ConfigWithWeather();

        Assert.True(ConfigMigrations.Apply(cfg));

        var url = Weather(cfg).Url;
        Assert.Contains("daily=temperature_2m_max,temperature_2m_min,sunrise,sunset", url);

        // Tomorrow's sunrise is needed to draw tonight, and one day of forecast has no
        // tomorrow in it.
        Assert.Contains("forecast_days=2", url);
        Assert.DoesNotContain("forecast_days=1", url);

        Assert.Equal("$.daily.sunrise[0]", Weather(cfg).Extract["sunrise"]);
        Assert.Equal("$.daily.sunset[0]", Weather(cfg).Extract["sunset"]);
        Assert.Equal("$.daily.sunrise[1]", Weather(cfg).Extract["sunriseNext"]);
        Assert.Equal("$.utc_offset_seconds", Weather(cfg).Extract["utcOffset"]);
        Assert.Equal("$.latitude", Weather(cfg).Extract["lat"]);
    }

    /// <summary>
    /// The source knowing sunrise is half of it. A cell binds addresses one at a time, so
    /// without this the values exist and nothing is looking at them.
    /// </summary>
    [Fact]
    public void An_existing_weather_cell_is_bound_to_the_new_values()
    {
        var cfg = ConfigWithWeather();

        ConfigMigrations.Apply(cfg);

        Assert.Equal("http:weather.sunrise", Cell(cfg).Inputs["sunrise"]);
        Assert.Equal("http:weather.sunset", Cell(cfg).Inputs["sunset"]);
        Assert.Equal("http:weather.sunriseNext", Cell(cfg).Inputs["sunriseNext"]);
        Assert.Equal("http:weather.utcOffset", Cell(cfg).Inputs["utcOffset"]);
        Assert.Equal("http:weather.lat", Cell(cfg).Inputs["lat"]);

        // What was already there is untouched.
        Assert.Equal("http:weather.temp", Cell(cfg).Inputs["value"]);
        Assert.Equal("http:weather.isDay", Cell(cfg).Inputs["isDay"]);
    }

    /// <summary>
    /// The config file is watched. A migration that reported a change every time would
    /// save, wake the watcher, reload, migrate and save again, for as long as the app ran.
    /// </summary>
    [Fact]
    public void A_second_pass_changes_nothing()
    {
        var cfg = ConfigWithWeather();

        Assert.True(ConfigMigrations.Apply(cfg));

        var url = Weather(cfg).Url;
        var extractCount = Weather(cfg).Extract.Count;
        var inputCount = Cell(cfg).Inputs.Count;

        Assert.False(ConfigMigrations.Apply(cfg));
        Assert.False(ConfigMigrations.Apply(cfg));

        Assert.Equal(url, Weather(cfg).Url);
        Assert.Equal(extractCount, Weather(cfg).Extract.Count);
        Assert.Equal(inputCount, Cell(cfg).Inputs.Count);
    }

    /// <summary>A config already written by this build has nothing to do.</summary>
    [Fact]
    public void A_current_default_config_is_not_migrated()
    {
        var cfg = DefaultConfig.Create();
        Assert.False(ConfigMigrations.Apply(cfg));
    }

    /// <summary>
    /// The list may carry fields the user added for values of their own, and appending is
    /// the only way those survive. Replacing it wholesale would silently break every
    /// binding that read one.
    /// </summary>
    [Fact]
    public void Daily_fields_the_user_added_survive()
    {
        var cfg = ConfigWithWeather(V1Url.Replace(
            "daily=temperature_2m_max,temperature_2m_min",
            "daily=temperature_2m_max,uv_index_max,precipitation_sum"));

        ConfigMigrations.Apply(cfg);

        var url = Weather(cfg).Url;
        Assert.Contains("daily=temperature_2m_max,uv_index_max,precipitation_sum,sunrise,sunset", url);
    }

    [Fact]
    public void A_url_that_already_asks_for_sunrise_keeps_its_query_string()
    {
        var cfg = ConfigWithWeather(V1Url.Replace(
            "daily=temperature_2m_max,temperature_2m_min",
            "daily=sunset,temperature_2m_max,sunrise"));

        ConfigMigrations.Apply(cfg);

        Assert.Contains("daily=sunset,temperature_2m_max,sunrise&", Weather(cfg).Url);
    }

    /// <summary>A source with no daily block at all still gets one.</summary>
    [Fact]
    public void A_url_without_a_daily_block_gains_one()
    {
        var cfg = ConfigWithWeather(
            "https://api.open-meteo.com/v1/forecast?latitude=41&longitude=29&current=temperature_2m");

        ConfigMigrations.Apply(cfg);

        Assert.Contains("daily=sunrise,sunset", Weather(cfg).Url);
    }

    /// <summary>
    /// Absent means the endpoint's own default of seven days, which already carries
    /// tomorrow. Only the explicit one-day request is a problem.
    /// </summary>
    [Fact]
    public void Forecast_days_is_left_alone_when_it_is_not_one()
    {
        var cfg = ConfigWithWeather(V1Url.Replace("&forecast_days=1", ""));
        ConfigMigrations.Apply(cfg);
        Assert.DoesNotContain("forecast_days", Weather(cfg).Url);

        var three = ConfigWithWeather(V1Url.Replace("forecast_days=1", "forecast_days=3"));
        ConfigMigrations.Apply(three);
        Assert.Contains("forecast_days=3", Weather(three).Url);
    }

    /// <summary>
    /// Matched on the endpoint, not on the name. Something else entirely called "weather"
    /// must not have Open-Meteo's query string stapled onto it, and a widget bound to it
    /// must not acquire five bindings to addresses that will never carry a value.
    /// </summary>
    [Fact]
    public void A_source_that_is_not_open_meteo_is_untouched()
    {
        var cfg = ConfigWithWeather("https://weather.example.com/v1/now?latitude=41&longitude=29");

        Assert.False(ConfigMigrations.Apply(cfg));

        Assert.Equal("https://weather.example.com/v1/now?latitude=41&longitude=29", Weather(cfg).Url);
        Assert.DoesNotContain("sunrise", Weather(cfg).Extract.Keys);
        Assert.DoesNotContain("sunrise", Cell(cfg).Inputs.Keys);
    }

    /// <summary>
    /// A lookalike host. "open-meteo.com.evil.example" ends with the right characters and is
    /// a different domain entirely.
    /// </summary>
    [Fact]
    public void A_lookalike_host_is_not_open_meteo()
    {
        var cfg = ConfigWithWeather(
            "https://api.open-meteo.com.evil.example/v1/forecast?latitude=41&longitude=29");

        Assert.False(ConfigMigrations.Apply(cfg));
    }

    /// <summary>
    /// The source name is the user's. Two cells may watch two cities, and neither is
    /// necessarily called "weather".
    /// </summary>
    [Fact]
    public void A_renamed_source_is_found_through_the_cells_own_bindings()
    {
        var cfg = ConfigWithWeather(sourceName: "home");

        Assert.True(ConfigMigrations.Apply(cfg));

        Assert.Equal("http:home.sunrise", Cell(cfg).Inputs["sunrise"]);
        Assert.Equal("$.daily.sunset[0]", Weather(cfg, "home").Extract["sunset"]);
    }

    /// <summary>
    /// A key or a binding the user has already written is theirs, whatever it points at.
    /// </summary>
    [Fact]
    public void Existing_keys_and_bindings_are_not_overwritten()
    {
        var cfg = ConfigWithWeather();
        Weather(cfg).Extract["sunrise"] = "$.something.else";
        Cell(cfg).Inputs["sunset"] = "http:weather.mySunset";

        ConfigMigrations.Apply(cfg);

        Assert.Equal("$.something.else", Weather(cfg).Extract["sunrise"]);
        Assert.Equal("http:weather.mySunset", Cell(cfg).Inputs["sunset"]);

        // The rest still filled in.
        Assert.Equal("http:weather.sunrise", Cell(cfg).Inputs["sunrise"]);
    }

    /// <summary>
    /// The migration is additive by rule, and the file it produces has to survive the same
    /// validation everything else does — it is applied before that check, not after it.
    /// </summary>
    [Fact]
    public void A_migrated_config_still_validates()
    {
        var cfg = ConfigWithWeather();
        cfg.Panels[0].Edge = "top";

        ConfigMigrations.Apply(cfg);

        var store = new ConfigStore(
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cutout-migration-test.json"),
            System.Windows.Threading.Dispatcher.CurrentDispatcher);

        // Round-trips through the real loader: write the migrated config, read it back.
        try
        {
            store.Save(cfg);
            var result = store.Load();
            Assert.True(result.Ok, string.Join("; ", result.Errors));
            Assert.Equal("http:weather.sunset", result.Config!.Panels[0].Widgets[0].Inputs["sunset"]);
        }
        finally
        {
            store.Dispose();
            System.IO.File.Delete(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cutout-migration-test.json"));
        }
    }

    /// <summary>
    /// A cell for some other widget bound to the same source is not a weather cell and
    /// gains nothing, however much of the weather it happens to read.
    /// </summary>
    [Fact]
    public void Only_weather_cells_are_bound()
    {
        var cfg = ConfigWithWeather();
        cfg.Panels[0].Widgets.Add(new WidgetInstance
        {
            WidgetId = "readout",
            InstanceId = "temp-only",
            Inputs = { ["value"] = "http:weather.temp" }
        });

        ConfigMigrations.Apply(cfg);

        Assert.DoesNotContain("sunrise", cfg.Panels[0].Widgets[1].Inputs.Keys);
    }
}
