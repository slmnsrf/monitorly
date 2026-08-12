using System.Text.Json;
using Cutout.Shell;

namespace Cutout.Config;

/// <summary>
/// The config written on first run.
///
/// Everything here works unelevated with no kernel driver. Some of what the CPU kit binds
/// does not — package temperature and fan duty are ring0 readings — and those cells show a
/// dash with the reason in Settings rather than being left out, because a sensor that is
/// missing and a sensor that was never wired up should not look the same.
/// </summary>
public static class DefaultConfig
{
    public static CutoutConfig Create()
    {
        var primary = MonitorResolver.Enumerate().FirstOrDefault(m => m.IsPrimary);

        return new CutoutConfig
        {
            SchemaVersion = 1,
            Panels =
            [
                new PanelConfig
                {
                    Id = "right-rail",
                    Title = "Monitorly",
                    Monitor = primary is null ? null : new MonitorRef
                    {
                        DevicePath = primary.DevicePath,
                        FriendlyName = primary.FriendlyName
                    },
                    Edge = "right",
                    // Resolution-relative. A flat 360px is 26% of a 1366-wide laptop,
                    // and a first run that takes a quarter of the screen reads as theft.
                    ThicknessDip = DefaultThicknessFor(primary),
                    ReserveWorkArea = true,
                    ClickThrough = false,
                    RoundedCorners = true,
                    FullscreenPolicy = FullscreenPolicy.ReassertTopmost,
                    // Four ready-made cells and something to look at.
                    //
                    // Built from the kits rather than assembled here, so a fresh install and
                    // the picker's "ready-made cells" list cannot describe the same part two
                    // different ways. Written by hand, the default CPU cell had load and
                    // temperature but no clock and no fan on hover, while choosing "CPU" from
                    // the picker gave all four — the same name for two different cells.
                    Widgets =
                    [
                        FromKit("weather", "weather", 20),
                        FromKit("cpu", "cpu", 20),
                        FromKit("gpu", "gpu", 20),
                        FromKit("memory", "memory", 20),

                        // The band does not have to be entirely instruments. A slow ambient
                        // cell at the end gives the eye somewhere to rest, and it is the one
                        // thing here that keeps working when every sensor on the machine is
                        // unreadable.
                        Ambient("ambient", "starfield", 20)
                    ]
                }
            ],
            Providers = new ProvidersConfig
            {
                System = new SystemProviderConfig { Enabled = true, IntervalMs = 1000 },

                // On. The earlier comment here claimed this "requires the elevated sensor
                // sidecar", which contradicts ADR 0001: the driverless tier needs neither
                // elevation nor a driver, and it is where GPU temperature, load, VRAM, fan
                // and power come from. Leaving it off meant the widgets seeded below were
                // bound to a provider that was never registered, so every first run showed
                // two permanently blank tiles that looked like a bug rather than a missing
                // sensor. Ring0 sensors are suppressed by SensorProvider itself when it
                // cannot read them, so enabling this is safe unelevated.
                Sensor = new SensorProviderConfig { Enabled = true, IntervalMs = 1000 },
                Http = new HttpProviderConfig
                {
                    Enabled = true,
                    Sources = { ["weather"] = DefaultWeatherSource() }
                }
            }
        };
    }

    /// <summary>
    /// A right-edge rail wants about 360 dip, but never more than a fifth of the
    /// display's width, and never so little that a value is unreadable.
    /// </summary>
    public static double DefaultThicknessFor(MonitorInfo? monitor)
    {
        if (monitor is null) return 360;
        var widthDip = monitor.Bounds.Width / monitor.Scale;
        return Math.Round(Math.Clamp(widthDip * 0.2, 240, 360));
    }

    /// <summary>
    /// Open-Meteo, which needs no API key and no account.
    ///
    /// The coordinates are a starting point, not a guess at where the user is: there is no
    /// way to know that without asking or geolocating them, and quietly resolving someone's
    /// location over the network on first run is not a decision this file gets to make.
    /// Changing the two numbers in the URL is the whole edit.
    ///
    /// <para>
    /// <c>sunrise</c> and <c>sunset</c> are what let the weather widget put the sun where the
    /// sun actually is rather than parking it at a fixed height all day. They arrive as local
    /// wall-clock strings ("2026-08-12T06:11"), which say nothing about which zone they are
    /// in — so <c>utc_offset_seconds</c> comes with them. Without it a widget on a machine in
    /// a different zone from the weather would put sunset in the wrong hour, and with
    /// <c>timezone=auto</c> that is not a rare configuration, it is anyone watching the
    /// weather somewhere they are not.
    /// </para>
    /// <para>
    /// Two days rather than one, because the night the widget has to draw runs from this
    /// evening's sunset to <i>tomorrow's</i> sunrise. <c>high</c> and <c>low</c> stay on
    /// index 0 and are unaffected. <c>latitude</c> is echoed by the response and is read back
    /// rather than parsed out of the URL, because it decides which limb of the moon is lit.
    /// </para>
    /// </summary>
    private static HttpSource DefaultWeatherSource() => new()
    {
        Url = "https://api.open-meteo.com/v1/forecast" +
              "?latitude=41.0138&longitude=28.9497" +
              "&current=temperature_2m,relative_humidity_2m,apparent_temperature,is_day," +
              "precipitation,weather_code,wind_speed_10m" +
              "&daily=temperature_2m_max,temperature_2m_min,sunrise,sunset" +
              "&timezone=auto&forecast_days=2",
        IntervalMs = 600_000,
        Extract =
        {
            ["temp"] = "$.current.temperature_2m",
            ["feels"] = "$.current.apparent_temperature",
            ["humidity"] = "$.current.relative_humidity_2m",
            ["wind"] = "$.current.wind_speed_10m",
            ["code"] = "$.current.weather_code",
            ["isDay"] = "$.current.is_day",
            ["high"] = "$.daily.temperature_2m_max[0]",
            ["low"] = "$.daily.temperature_2m_min[0]",
            ["sunrise"] = "$.daily.sunrise[0]",
            ["sunset"] = "$.daily.sunset[0]",
            ["sunriseNext"] = "$.daily.sunrise[1]",
            ["utcOffset"] = "$.utc_offset_seconds",
            ["lat"] = "$.latitude"
        },

        // These three are timestamps, and saying so is what stops the Data destination
        // offering "Sunset" as a number: an address with no kind is a Number by default, and
        // putting a Number on the band gets a readout, whose value input is declared numeric.
        // Someone who wants tonight's sunset on their band should get 20:09, not NaN.
        Values =
        {
            ["sunrise"] = new() { Label = "Sunrise", Kind = "Text" },
            ["sunset"] = new() { Label = "Sunset", Kind = "Text" },
            ["sunriseNext"] = new() { Label = "Sunrise tomorrow", Kind = "Text" }
        }
    };

    /// <summary>
    /// One of the ready-made cells from <see cref="Settings.Kits"/>, at a given share.
    ///
    /// A kit binds every reading about one part — the CPU cell reads load, temperature,
    /// clock, fan duty and pump duty — which is exactly the knowledge a first run should
    /// not require its user to have.
    /// </summary>
    private static WidgetInstance FromKit(string kitId, string instanceId, double percent)
    {
        var cell = new WidgetInstance { InstanceId = instanceId, Percent = percent };

        Settings.Kits.All
            .First(k => string.Equals(k.Id, kitId, StringComparison.Ordinal))
            .ApplyTo(cell);

        return cell;
    }

    /// <summary>
    /// An ambient animation. Unframed on purpose: a border cuts the picture out of the band
    /// rather than letting it sit in it.
    /// </summary>
    private static WidgetInstance Ambient(string instanceId, string preset, double percent) => new()
    {
        WidgetId = "animation",
        InstanceId = instanceId,
        Percent = percent,
        Border = false,
        Settings = { ["preset"] = Str(preset) }
    };

    private static JsonElement Str(string v) =>
        JsonSerializer.SerializeToElement(v, CutoutConfig.JsonOptions);
}
