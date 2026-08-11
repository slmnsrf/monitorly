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
                    Title = "Cutout",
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
                        Meter("cpu", "CPU", "system:cpu.load", "%", 0, 100),
                        Meter("mem", "MEMORY", "system:memory.usedPercent", "%", 0, 100),
                        // GPU sensors need no driver and no elevation (ADR 0001), and
                        // sensor:gpu aliases the discrete card rather than an iGPU.
                        Meter("gpu", "GPU", "sensor:gpu.gpu-core.load", "%", 0, 100),
                        Meter("gpu-temp", "GPU TEMP", "sensor:gpu.gpu-core.temperature", "degC", 20, 95),
                        Readout("net-down", "DOWN", "system:net.downMbps", "Mb/s"),
                        Meter("disk", "DISK C:", "system:disk.system.usedPercent", "%", 0, 100),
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
                Http = new HttpProviderConfig { Enabled = true, Sources = [] }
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

    private static WidgetInstance Meter(
        string instanceId, string label, string address, string unit, double min, double max) => new()
        {
            WidgetId = "meter",
            InstanceId = instanceId,
            Inputs = { ["value"] = address },
            Settings =
            {
                ["label"] = Str(label),
                ["unit"] = Str(unit),
                ["min"] = Num(min),
                ["max"] = Num(max)
            }
        };

    private static WidgetInstance Readout(
        string instanceId, string label, string address, string unit) => new()
        {
            WidgetId = "readout",
            InstanceId = instanceId,
            Inputs = { ["value"] = address },
            Settings =
            {
                ["label"] = Str(label),
                ["unit"] = Str(unit)
            }
        };

    private static JsonElement Str(string v) =>
        JsonSerializer.SerializeToElement(v, CutoutConfig.JsonOptions);

    private static JsonElement Num(double v) =>
        JsonSerializer.SerializeToElement(v, CutoutConfig.JsonOptions);
}
