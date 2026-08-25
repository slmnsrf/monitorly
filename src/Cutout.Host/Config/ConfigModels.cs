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

    /// <summary>
    /// fluent | instrument | terminal | ambient.
    ///
    /// Ambient by default. This is a band that is on screen permanently and mostly not being
    /// looked at, and Ambient is the one template designed for that — calm, spacious, slow.
    /// Fluent follows the Windows accent and is the better answer for someone who wants the
    /// band to match the rest of the desktop, which is a preference rather than a default.
    /// </summary>
    public string Template { get; set; } = "ambient";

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

    /// <summary>
    /// Where the cells sit along the band when their shares do not add up to all of it:
    /// start | center | end | stretch.
    ///
    /// start means left on a horizontal band and top on a vertical one, which is the
    /// default because a band is read from its leading edge. stretch ignores the shares
    /// and gives every cell the same width, which is what a panel with no layout set has
    /// always done.
    /// </summary>
    public string Align { get; set; } = "start";

    public List<WidgetInstance> Widgets { get; set; } = [];

    /// <summary>
    /// A shallow copy carrying a different widget list.
    ///
    /// Used to render a panel without the widgets whose data this machine cannot produce,
    /// without editing what the user actually wrote. The copy is never saved: hiding a fan
    /// tile on a board with no readable fan must not delete it from config, because the
    /// same config may be on a machine — or a driver state — where the fan is there.
    /// </summary>
    public PanelConfig WithWidgets(List<WidgetInstance> widgets) => new()
    {
        Id = Id,
        Title = Title,
        Monitor = Monitor,
        Edge = Edge,
        ThicknessDip = ThicknessDip,
        ReserveWorkArea = ReserveWorkArea,
        ClickThrough = ClickThrough,
        RoundedCorners = RoundedCorners,
        Template = Template,
        Renderer = Renderer,
        FullscreenPolicy = FullscreenPolicy,
        Align = Align,
        Widgets = widgets
    };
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

    /// <summary>
    /// This cell's share of the band along its long axis, as a percentage.
    ///
    /// Null means "an equal share of whatever the sized cells left behind", so a panel
    /// that has never been laid out behaves exactly as it always did. Shares are honoured
    /// as written even when they do not total 100 — a band deliberately filled to 80% with
    /// the rest left bare is a layout, not a mistake, and <see cref="PanelConfig.Align"/>
    /// decides where the slack goes.
    /// </summary>
    public double? Percent { get; set; }

    /// <summary>
    /// Draw this cell's card outline and background. Off for cells showing an image, a
    /// video or an animation, where a border cuts the picture out of the band instead of
    /// letting it sit in it.
    /// </summary>
    public bool Border { get; set; } = true;

    /// <summary>
    /// Leave this widget off the panel entirely when the address it reads cannot be read
    /// on this machine.
    ///
    /// The default is false, because a widget that silently disappears is worse than one
    /// showing a dash: normally the dash plus the reason in Settings is how a user finds
    /// out a sensor is missing. It is opt-in for the cases where the widget only makes
    /// sense if the hardware answers — a chassis fan tile on a board that exposes no fan
    /// is not information, it is a gap.
    /// </summary>
    public bool HideIfUnavailable { get; set; }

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
    public DeviceProviderConfig Device { get; set; } = new();
}

/// <summary>
/// Battery for wireless peripherals, read over their own HID protocols.
///
/// On by default because it costs nothing when none of the supported devices is present:
/// one walk of the HID interface list per minute, which finds nothing and stops. No driver,
/// no elevation, no network.
///
/// Twenty seconds, which is not about how fast a battery moves.
///
/// A charge changes by about a percent an hour, so on that reasoning alone a minute would
/// be generous — and a minute is what this was, until switching a headset on took that long
/// to show up on the band. Turning a device on is not a level change. It is instant, it is
/// the moment someone is actually looking at the cell, and the interval has to be chosen
/// for the fastest thing being watched rather than the slowest.
///
/// A poll is a few hundred milliseconds, nearly all of it blocked on device I/O rather than
/// spending CPU, so the cost of the shorter interval is close to nothing.
/// </summary>
public sealed class DeviceProviderConfig
{
    public bool Enabled { get; set; } = true;
    public int IntervalMs { get; set; } = 20000;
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

    /// <summary>
    /// Optional presentation for the keys above: what to call them, and what kind of value
    /// they are.
    ///
    /// Entirely optional — a key with no entry still appears, named after itself. It exists
    /// so a value someone defines here arrives in the picker looking like the built-in
    /// ones, with a real name and a unit, rather than as a bare key nobody but its author
    /// recognises.
    /// </summary>
    public Dictionary<string, HttpValueMeta> Values { get; set; } = [];

    public Dictionary<string, string>? Headers { get; set; }
}

/// <summary>How one extracted key should be presented.</summary>
public sealed class HttpValueMeta
{
    public string? Label { get; set; }

    /// <summary>A <see cref="Providers.ValueKind"/> name, e.g. "Temperature". Unknown names
    /// fall back to Number rather than failing the config.</summary>
    public string? Kind { get; set; }

    /// <summary>Overrides the unit the kind would imply.</summary>
    public string? Unit { get; set; }
}
