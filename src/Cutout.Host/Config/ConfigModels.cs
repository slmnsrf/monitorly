using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cutout.Config;

public sealed class CutoutConfig
{
    public int SchemaVersion { get; set; } = 1;
    public List<PanelConfig> Panels { get; set; } = [];
    public ProvidersConfig Providers { get; set; } = new();

    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
}

public sealed class PanelConfig
{
    public string Id { get; set; } = "main";
    public string? Title { get; set; }

    /// <summary>Null means "primary display".</summary>
    public MonitorRef? Monitor { get; set; }

    /// <summary>left | top | right | bottom. AppBars dock to an edge only (spec 3.1).</summary>
    public string Edge { get; set; } = "right";

    /// <summary>Band thickness in device independent pixels.</summary>
    public double ThicknessDip { get; set; } = 360;

    /// <summary>
    /// When true the band is carved out of the desktop work area, so maximized
    /// windows size around it. When false the panel is a plain topmost overlay.
    /// </summary>
    public bool ReserveWorkArea { get; set; } = true;

    public bool ClickThrough { get; set; }
    public bool RoundedCorners { get; set; } = true;

    /// <summary>fluent | instrument | terminal | ambient. Fluent follows the OS theme.</summary>
    public string Template { get; set; } = "fluent";

    /// <summary>
    /// native | widgets.
    ///
    /// <c>native</c> renders the built-in WPF tiles: no WebView2, no browser process,
    /// lowest cost, and it always works. <c>widgets</c> renders HTML widgets from
    /// %AppData%\Cutout\widgets in a composition-hosted WebView2 with a transparent
    /// background.
    ///
    /// Native is the default deliberately. It is the fallback whenever the WebView2
    /// runtime is missing, the renderer fails to initialise, or the browser process
    /// dies — so making it the default means the panel's baseline behaviour is the
    /// behaviour that cannot fail.
    /// </summary>
    public string Renderer { get; set; } = "native";

    /// <summary>hide | reassertTopmost | ignore (spec 3.2).</summary>
    public FullscreenPolicy FullscreenPolicy { get; set; } = FullscreenPolicy.ReassertTopmost;

    public List<WidgetInstance> Widgets { get; set; } = [];
}

public sealed class MonitorRef
{
    /// <summary>
    /// Stable device interface path, e.g. \\?\DISPLAY#GSM5B09#5&amp;...
    /// Machine specific. Keep out of any shareable config export (spec 5).
    /// </summary>
    public string? DevicePath { get; set; }

    /// <summary>Human readable, for diagnostics only. Never used for resolution.</summary>
    public string? FriendlyName { get; set; }
}

public enum FullscreenPolicy
{
    Hide,
    ReassertTopmost,
    Ignore
}

public sealed class WidgetInstance
{
    public string WidgetId { get; set; } = "readout";
    public string InstanceId { get; set; } = Guid.NewGuid().ToString("n")[..8];

    /// <summary>Input name to provider address, e.g. "value": "system:cpu.load".</summary>
    public Dictionary<string, string> Inputs { get; set; } = [];

    /// <summary>Free form per widget settings, validated against the widget manifest.</summary>
    public Dictionary<string, JsonElement> Settings { get; set; } = [];

    /// <summary>
    /// Action id to binding, e.g. <c>"open-dashboard": "https://grafana.local"</c>.
    ///
    /// The widget declares action <i>ids</i> in its manifest and can send nothing but an id
    /// plus a host-minted gesture token. What an id actually does lives here, in the user's
    /// own config, so a widget can neither invent an action nor smuggle a command through
    /// its manifest. An id with no entry here does nothing at all.
    /// </summary>
    public Dictionary<string, string> Actions { get; set; } = [];

    public GridPlacement? Grid { get; set; }

    public string? GetString(string key, string? fallback = null) =>
        Settings.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : fallback;

    public double? GetNumber(string key)
        => Settings.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.GetDouble() : null;
}

public sealed class GridPlacement
{
    public int Col { get; set; }
    public int Row { get; set; }
    public int ColSpan { get; set; } = 1;
    public int RowSpan { get; set; } = 1;
}

public sealed class ProvidersConfig
{
    public SystemProviderConfig System { get; set; } = new();
    public SensorProviderConfig Sensor { get; set; } = new();
    public HttpProviderConfig Http { get; set; } = new();
    public Aida64ProviderConfig Aida64 { get; set; } = new();
}

/// <summary>
/// Reads sensors AIDA64 already publishes over shared memory.
///
/// On by default because it costs nothing when AIDA64 is absent — one failed
/// OpenFileMapping per second, no driver, no elevation, no fault reported — and because a
/// user who runs AIDA64 gets CPU package temperature and fan RPM without installing
/// Cutout's sensor service to get them.
/// </summary>
public sealed class Aida64ProviderConfig
{
    public bool Enabled { get; set; } = true;
    public int IntervalMs { get; set; } = 1000;
}

public sealed class SystemProviderConfig
{
    public bool Enabled { get; set; } = true;
    public int IntervalMs { get; set; } = 1000;
}

public sealed class SensorProviderConfig
{
    /// <summary>
    /// On by default. The driverless tier needs neither elevation nor a kernel driver
    /// and still yields GPU temperature, load, VRAM, fan RPM and power, plus per-core
    /// CPU load, memory, storage and network (ADR 0001).
    /// </summary>
    public bool Enabled { get; set; } = true;

    public int IntervalMs { get; set; } = 1000;

    /// <summary>
    /// Attempt ring0 sensors (CPU package temperature, motherboard fan RPM). These
    /// require both the PawnIO driver and an elevated process; when either is missing
    /// the sensors are suppressed rather than published as a misleading 0.
    /// </summary>
    public bool IncludeRing0 { get; set; } = true;
}

public sealed class HttpProviderConfig
{
    public bool Enabled { get; set; } = true;
    public Dictionary<string, HttpSource> Sources { get; set; } = [];
}

public sealed class HttpSource
{
    public string Url { get; set; } = "";
    public int IntervalMs { get; set; } = 600_000;

    /// <summary>Output key to JSONPath-ish expression, e.g. "temp": "$.current.temperature_2m".</summary>
    public Dictionary<string, string> Extract { get; set; } = [];

    public Dictionary<string, string>? Headers { get; set; }
}
