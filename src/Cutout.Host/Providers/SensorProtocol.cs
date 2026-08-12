using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cutout.Providers;

/// <summary>
/// Wire protocol between the unelevated UI host and the LocalSystem sensor service.
///
/// The verb set is a <b>closed enumeration over a pre-bound sensor tree</b>, and that is
/// load-bearing, not stylistic. The service holds a ring0 driver. If any verb accepted an
/// MSR address, an I/O port, or a module path, the service would hand every interactive
/// user an arbitrary ring0 read — precisely the escalation the elevation split exists to
/// prevent (ADR 0002). Sensor identity is an <b>opaque server-assigned id</b> and is
/// validated server-side against the service's own enumeration; it is never a passthrough
/// to the driver.
///
/// There is deliberately no "rescan" or "reload modules" verb either, because that would
/// let a client drive Pawn module loading on demand.
/// </summary>
public static class SensorProtocol
{
    /// <summary>
    /// Pipe name. Not per-user: the service runs as LocalSystem and serves the
    /// interactive session, with access controlled by the pipe's DACL rather than by
    /// name obscurity.
    /// </summary>
    public const string PipeName = "Cutout.Sensors";

    /// <summary>
    /// The Windows service name, as registered by <c>tools/Install-SensorService.ps1</c>.
    /// The two must agree: the UI starts the service by this name on demand.
    /// </summary>
    public const string ServiceName = "CutoutSensors";

    /// <summary>
    /// Bumped on any breaking change. The updater is unelevated and the service binary
    /// needs elevation to replace, so UI-newer-than-service is the steady state rather
    /// than an edge case; both sides negotiate and the UI degrades with an actionable
    /// message instead of failing opaquely.
    /// </summary>
    public const int Version = 1;

    /// <summary>Minimum peer version this build can still talk to.</summary>
    public const int MinimumVersion = 1;

    public static JsonSerializerOptions Json { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Verbs travel as names, not ordinals. Without this every request deserialises
        // to "malformed", and ordinals would silently change meaning if the enum ever
        // gains a member — a bad property for a privilege boundary.
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>Cap on a single framed message, so a hostile peer cannot force an OOM.</summary>
    public const int MaxMessageBytes = 1 << 20;
}

public enum SensorVerb
{
    /// <summary>Version handshake. Must be the first message.</summary>
    Hello,

    /// <summary>Returns the full sensor tree with opaque ids and metadata.</summary>
    Enumerate,

    /// <summary>Returns current values for every enumerated sensor.</summary>
    ReadAll
}

public sealed record SensorRequest(SensorVerb Verb, int ProtocolVersion = SensorProtocol.Version);

public sealed record SensorResponse(
    bool Ok,
    string? Error = null,
    int ProtocolVersion = SensorProtocol.Version,
    string? ServiceVersion = null,
    bool Ring0Usable = false,
    IReadOnlyList<SensorDescriptor>? Sensors = null,
    IReadOnlyDictionary<string, double>? Values = null);

/// <summary>
/// One sensor as the service sees it. <paramref name="Id"/> is assigned by the service
/// and means nothing to the driver — it indexes the service's own enumeration.
/// </summary>
public sealed record SensorDescriptor(
    string Id,
    string Name,
    string Category,
    string Hardware,
    string Kind);
