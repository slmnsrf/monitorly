using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cutout.Widgets;

/// <summary>
/// <c>widget.json</c>. Authored by whoever wrote the widget, therefore <b>untrusted
/// input</b> — every field here is validated before use and nothing in it can grant the
/// widget a capability the host would not otherwise give it.
/// </summary>
public sealed class WidgetManifest
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "1.0.0";
    public string Entry { get; set; } = "index.html";
    public string? Description { get; set; }
    public string? Author { get; set; }

    /// <summary>Data the widget expects, by name. The host resolves and pushes them.</summary>
    public Dictionary<string, WidgetInput> Inputs { get; set; } = [];

    /// <summary>
    /// User-editable settings, as documentation.
    ///
    /// <b>Nothing reads this.</b> It used to claim it drove an auto-generated settings
    /// form; there is no such form and there never was. Settings reach a cell one of three
    /// ways, all of them naming their keys explicitly: a <see cref="Settings.WidgetKit"/>
    /// applied when the cell is added, a control on the cell's row in the settings window,
    /// and the user's own <c>config.json</c>. Defaults declared here are not applied
    /// either — see <c>WidgetPanelHost.SettingsJsonFor</c>, which merges the instance's own
    /// settings with resolved address metadata and nothing else — so a widget supplies its
    /// own default for a key that is absent, in its own script.
    ///
    /// It is still worth declaring: it is where a widget author says what their widget can
    /// be told, and a false comment on the type that parses untrusted input is worse than
    /// no comment at all.
    /// </summary>
    public Dictionary<string, WidgetSetting> Settings { get; set; } = [];

    /// <summary>
    /// Actions the widget offers.
    ///
    /// <b>Label and id only.</b> A manifest can never bind an action to a shell command,
    /// a URL or a script — those live solely in the user's own config. If the two ever
    /// shared a namespace, installing a widget from the internet would become arbitrary
    /// command execution on first click.
    /// </summary>
    public List<WidgetActionDeclaration> Actions { get; set; } = [];

    /// <summary>Capabilities requested. Deny-by-default; the host enforces each one.</summary>
    public List<string> Permissions { get; set; } = [];

    /// <summary>Presentation variants the widget implements, e.g. full, compact.</summary>
    public List<string> Variants { get; set; } = ["full"];

    /// <summary>
    /// This widget is a general way of drawing any numeric value, so it can be offered as
    /// the "show it as" choice for a cell.
    ///
    /// False for widgets that are their own subject. The weather widget draws a sky and
    /// reads eight specific inputs; offering it as a way to render CPU load, or offering
    /// a gauge as a way to render the weather, would be a menu of things that cannot work.
    /// </summary>
    public bool Presentation { get; set; }

    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}

public sealed class WidgetInput
{
    /// <summary>number | string | boolean</summary>
    public string Type { get; set; } = "number";
    public bool Required { get; set; }
    public string? Description { get; set; }
}

public sealed class WidgetSetting
{
    public string Type { get; set; } = "string";
    public JsonElement? Default { get; set; }
    public double? Min { get; set; }
    public double? Max { get; set; }
    public List<string>? Enum { get; set; }
    public string? Description { get; set; }
}

public sealed record WidgetActionDeclaration
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string? Glyph { get; set; }
}

/// <summary>
/// The closed capability set. Deny by default, host-enforced, and unknown names are
/// rejected rather than ignored — a capability with no enforcement point is theatre and
/// does not appear here.
///
/// There is deliberately no network, filesystem, shell or clipboard capability on offer
/// to a widget. Those are not things this tier can be granted; if one is ever needed it
/// becomes a separate enumerated capability with a real gate behind it.
/// </summary>
public static class WidgetCapabilities
{
    /// <summary>May receive pointer events and report its interactive rects.</summary>
    public const string Interactive = "interactive";

    /// <summary>May request dispatch of its declared action ids (still gesture-bound).</summary>
    public const string Actions = "actions";

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>(StringComparer.Ordinal) { Interactive, Actions };

    public static string Describe(string capability) => capability switch
    {
        Interactive => "Respond to clicks and hover",
        Actions => "Offer actions you can click",
        _ => capability
    };
}
