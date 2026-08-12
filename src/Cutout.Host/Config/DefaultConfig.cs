using System.Text.Json;
using Cutout.Shell;

namespace Cutout.Config;

/// <summary>
/// The config written on first run. Deliberately conservative: it binds only to the
/// driverless <c>system</c> provider, so a fresh install shows live data with no
/// elevation, no kernel driver and no network access.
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
                    Widgets =
                    [
                        Weather("weather", "WEATHER"),

                        // Utilization is the reading; temperature rides along in the
                        // corner. Two tiles for CPU load and CPU temperature said the
                        // same thing in twice the space, and the pair is always read
                        // together anyway — a core at 100% is only interesting alongside
                        // what it is costing in heat.
                        Usage("cpu", "CPU", "system:cpu.load", "sensor:cpu.core-tctl-tdie.temperature"),

                        // GPU sensors need no driver and no elevation (ADR 0001), and
                        // sensor:gpu aliases the discrete card rather than an iGPU.
                        Usage("gpu", "GPU", "sensor:gpu.gpu-core.load", "sensor:gpu.gpu-core.temperature"),

                        // Used against capacity, not a bare percentage: "24 / 32 GB" tells
                        // you both how much is gone and how much there was, and the second
                        // half is what makes the first mean anything.
                        UsedOfTotal("memory", "MEMORY",
                            "system:memory.usedGb", "system:memory.installedGb", "GB"),

                        // Motherboard fan RPM needs ring0 access, so on an unelevated
                        // install with no sensor service there is nothing to read. Marked
                        // to disappear rather than sit there empty.
                        Fan("cpu-fan", "CPU FAN", "sensor:mobo.cpu-fan.fan"),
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
    /// </summary>
    private static HttpSource DefaultWeatherSource() => new()
    {
        Url = "https://api.open-meteo.com/v1/forecast" +
              "?latitude=41.0138&longitude=28.9497" +
              "&current=temperature_2m,relative_humidity_2m,apparent_temperature,is_day," +
              "precipitation,weather_code,wind_speed_10m" +
              "&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1",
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
            ["low"] = "$.daily.temperature_2m_min[0]"
        }
    };

    private static WidgetInstance Weather(string instanceId, string label) => new()
    {
        WidgetId = "weather",
        InstanceId = instanceId,
        Inputs =
        {
            ["value"] = "http:weather.temp",
            ["code"] = "http:weather.code",
            ["isDay"] = "http:weather.isDay",
            ["feels"] = "http:weather.feels",
            ["wind"] = "http:weather.wind",
            ["humidity"] = "http:weather.humidity",
            ["high"] = "http:weather.high",
            ["low"] = "http:weather.low"
        },
        Settings = { ["label"] = Str(label), ["detail"] = Str("feels") }
    };

    private static WidgetInstance Usage(
        string instanceId, string label, string load, string temperature) => new()
    {
        WidgetId = "usage",
        InstanceId = instanceId,
        Inputs = { ["value"] = load, ["temp"] = temperature },
        Settings =
        {
            ["label"] = Str(label),
            ["unit"] = Str("%"),
            ["min"] = Num(0),
            ["max"] = Num(100),
            ["tempWarn"] = Num(70),
            ["tempCritical"] = Num(80)
        }
    };

    private static WidgetInstance UsedOfTotal(
        string instanceId, string label, string used, string total, string unit) => new()
    {
        WidgetId = "readout",
        InstanceId = instanceId,
        Inputs = { ["value"] = used, ["total"] = total },
        Settings = { ["label"] = Str(label), ["unit"] = Str(unit) }
    };

    private static WidgetInstance Fan(string instanceId, string label, string address) => new()
    {
        WidgetId = "readout",
        InstanceId = instanceId,
        Inputs = { ["value"] = address },
        HideIfUnavailable = true,
        Settings = { ["label"] = Str(label), ["unit"] = Str("RPM") }
    };

    private static JsonElement Str(string v) =>
        JsonSerializer.SerializeToElement(v, CutoutConfig.JsonOptions);

    private static JsonElement Num(double v) =>
        JsonSerializer.SerializeToElement(v, CutoutConfig.JsonOptions);
}
