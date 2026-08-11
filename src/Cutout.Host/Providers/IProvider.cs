namespace Cutout.Providers;

/// <summary>
/// A data source. Values are addressed as <c>scheme:path</c>, e.g.
/// <c>system:cpu.load</c>, <c>http:weather.temp</c>, <c>sensor:cpu.package.temperature</c>.
/// </summary>
public interface IProvider : IDisposable
{
    /// <summary>"system", "sensor", "http", "shell", "file".</summary>
    string Scheme { get; }

    /// <summary>Poll interval in milliseconds.</summary>
    int IntervalMs { get; }

    /// <summary>
    /// Returns path to value, without the scheme prefix. Always called on a
    /// background thread, never on the UI thread.
    /// </summary>
    Task<IReadOnlyDictionary<string, object?>> PollAsync(CancellationToken ct);

    /// <summary>
    /// Paths whose last published value is no longer fresh, without the scheme prefix.
    ///
    /// A provider that aggregates several independently failing sources (the http
    /// provider aggregates one entry per configured URL) cannot signal staleness by
    /// throwing, because throwing would discard the sources that are still healthy.
    /// It reports the dead subset here instead. Providers that either wholly succeed
    /// or wholly throw leave this empty and let the hub handle it.
    /// </summary>
    IReadOnlySet<string> StalePaths => ProviderDefaults.NoStalePaths;

    /// <summary>
    /// Human-readable metadata for every address this provider can produce, keyed by
    /// path without the scheme prefix. Includes addresses that exist but are currently
    /// unreadable, flagged via <see cref="AddressInfo.Available"/>, so the settings UI
    /// can show them locked with a reason and a fix rather than hiding them.
    /// </summary>
    IReadOnlyList<AddressInfo> Describe() => [];

    event EventHandler<ProviderFault>? Faulted;
}

/// <summary>
/// A provider whose set of addresses is discovered rather than fixed, and can therefore
/// change while the app is running.
///
/// The address catalog is built once and cached, because building it walks the hardware
/// tree. That is right for providers that know their addresses up front, and wrong for one
/// that learns them from a source which may not exist yet: AIDA64 started ten minutes after
/// Cutout has sensors to offer, and without this its addresses would never appear in the
/// settings Data tab or fill in a widget's label and unit.
/// </summary>
public interface IDynamicCatalog
{
    /// <summary>Raised when <see cref="IProvider.Describe"/> would now return something different.</summary>
    event EventHandler? CatalogChanged;
}

internal static class ProviderDefaults
{
    public static readonly IReadOnlySet<string> NoStalePaths = new HashSet<string>();
}

public sealed record ProviderFault(
    string Scheme,
    string Message,
    Exception? Exception,
    int ConsecutiveFailures,
    TimeSpan NextRetryIn);

/// <summary>
/// One resolved value. <see cref="Stale"/> is true when the owning provider is in
/// backoff, so widgets can render a degraded state rather than a frozen number
/// they will mistake for live data (spec 7).
/// </summary>
public sealed record ProviderValue(
    string Address,
    object? Value,
    bool Stale,
    DateTimeOffset UpdatedAt)
{
    public double? AsNumber => Value switch
    {
        double d => d,
        float f => f,
        int i => i,
        long l => l,
        string s when double.TryParse(s, out var p) => p,
        _ => null
    };

    public string AsText => Value switch
    {
        null => "—",
        double d => d.ToString("0.##"),
        float f => f.ToString("0.##"),
        _ => Value.ToString() ?? "—"
    };
}
