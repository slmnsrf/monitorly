using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Text.RegularExpressions;
using Cutout.Diagnostics;

namespace Cutout.Providers;

/// <summary>
/// Reads sensors AIDA64 is already publishing, over its <c>AIDA64_SensorValues</c> shared
/// memory block.
///
/// <para><b>Why this exists.</b> Cutout runs unelevated, so it cannot read the sensors that
/// need ring0 — CPU package temperature, VRM, fan RPM, per-rail voltages
/// (<see href="file://docs/decisions/0001-sensor-driver.md">ADR 0001</see>). The opt-in
/// sensor service solves that by putting a LocalSystem process on the machine. On a machine
/// where the user already runs AIDA64, this solves it for free: AIDA64 has already done the
/// privileged read, and it is offering the results. No driver, no elevation, no second
/// service.</para>
///
/// <para><b>Format</b>, from FinalWire's own documentation (AIDA64 Engineer manual, "Shared
/// Memory"): the block is a null-terminated <c>char*</c> holding a run of XML tags that is
/// <i>not</i> a complete XML document — there is no root element and no declaration, so an
/// XML parser rejects it. Each entry looks like:</para>
/// <code>
/// &lt;temp&gt;&lt;id&gt;TCPU&lt;/id&gt;&lt;label&gt;CPU&lt;/label&gt;&lt;value&gt;35&lt;/value&gt;&lt;/temp&gt;
/// &lt;fan&gt;&lt;id&gt;FCPU&lt;/id&gt;&lt;label&gt;CPU&lt;/label&gt;&lt;value&gt;1430&lt;/value&gt;&lt;/fan&gt;
/// &lt;volt&gt;&lt;id&gt;VCPU&lt;/id&gt;&lt;label&gt;CPU Core&lt;/label&gt;&lt;value&gt;1.22&lt;/value&gt;&lt;/volt&gt;
/// </code>
///
/// <para>The element name is the category. The documentation's example shows temp, fan and
/// volt; the registry export shows id prefixes for system (S) and power (P) readings too.
/// Rather than hard-code a list I would be guessing at, the parser accepts <b>any</b>
/// element of that shape and carries the name through into the address. A category
/// FinalWire adds later appears on its own.</para>
///
/// <para><b>Not verified against a live AIDA64.</b> The format above is the vendor's, taken
/// verbatim from their documentation, and the parser is tested against their published
/// example bytes through a real shared-memory section. But AIDA64 is not installed on the
/// development machine, so the end-to-end path — a real AIDA64 writing, this reading — has
/// not been exercised. Said plainly here and in the README rather than implied to be
/// tested.</para>
/// </summary>
public sealed class Aida64Provider : IProvider, IDynamicCatalog
{
    /// <summary>
    /// Raised when the set of readable addresses changes — first successful read, AIDA64
    /// exiting, a sensor appearing or disappearing. The catalog is built once and cached,
    /// so without this an AIDA64 started after Cutout would never show up in Settings.
    /// </summary>
    public event EventHandler? CatalogChanged;

    /// <summary>
    /// Documented as available in both the local and global namespace. Global first: a
    /// Cutout and an AIDA64 in different sessions only meet there.
    /// </summary>
    public static readonly string[] DefaultSectionNames =
        ["Global\\AIDA64_SensorValues", "AIDA64_SensorValues"];

    /// <summary>
    /// Overridable so a test can drive a section it owns. Pointing a test at the real name
    /// would make it read a live AIDA64 on any machine that has one — passing or failing
    /// for reasons that have nothing to do with the code.
    /// </summary>
    private readonly string[] _sectionNames;

    /// <summary>
    /// One entry. Non-greedy and tolerant of whitespace between tags, because the exact
    /// spacing is not part of the contract — only the tag structure is.
    /// </summary>
    private static readonly Regex EntryPattern = new(
        @"<(?<kind>[a-zA-Z][a-zA-Z0-9_-]*)>\s*" +
        @"<id>(?<id>.*?)</id>\s*" +
        @"<label>(?<label>.*?)</label>\s*" +
        @"<value>(?<value>.*?)</value>\s*" +
        @"</\k<kind>>",
        RegexOptions.Compiled | RegexOptions.Singleline);

    public string Scheme => "aida64";
    public int IntervalMs { get; }

    /// <summary>
    /// Never raised, and that is the design. AIDA64 not running is the normal state on most
    /// machines; a fault would put a permanent error badge in the tray for an optional data
    /// source. Absence is reported through <see cref="Describe"/> instead, as unavailable
    /// addresses carrying the reason and the fix.
    /// </summary>
#pragma warning disable CS0067
    public event EventHandler<ProviderFault>? Faulted;
#pragma warning restore CS0067

    private readonly object _gate = new();
    private List<AddressInfo> _catalog = [];
    private bool _disposed;

    /// <summary>
    /// Paths the last successful read produced, so they can be marked stale when AIDA64
    /// goes away.
    ///
    /// This provider reports absence by returning nothing rather than throwing, which keeps
    /// a missing AIDA64 from raising a fault the user never asked for — but on its own that
    /// left the hub out of backoff with nothing marked stale, so every widget bound to
    /// aida64:* went on showing its last reading indefinitely, presented as live. A frozen
    /// temperature that looks current is worse than a blank one.
    /// </summary>
    private HashSet<string> _stalePaths = [];
    private HashSet<string> _lastGoodPaths = [];

    public IReadOnlySet<string> StalePaths
    {
        get { lock (_gate) return _stalePaths; }
    }

    /// <summary>Why the last read produced nothing, for the address catalog to explain.</summary>
    private string? _unavailableReason = "AIDA64 has not been read yet.";

    public Aida64Provider(int intervalMs, string[]? sectionNames = null)
    {
        IntervalMs = Math.Max(500, intervalMs);
        _sectionNames = sectionNames ?? DefaultSectionNames;
    }

    public Task<IReadOnlyDictionary<string, object?>> PollAsync(CancellationToken ct)
    {
        var values = new Dictionary<string, object?>(64);
        if (_disposed) return Task.FromResult<IReadOnlyDictionary<string, object?>>(values);

        if (!TryRead(_sectionNames, out var raw, out var reason))
        {
            bool wasAvailable;
            lock (_gate)
            {
                // "Was any of it readable", not "was the list non-empty". The list stays
                // non-empty after AIDA64 goes away — see below — so counting entries would
                // re-announce the same change on every poll, forever.
                wasAvailable = _catalog.Any(a => a.Available);

                // Keep describing the addresses, marked unavailable with the real reason,
                // rather than dropping them. Dropping them made a widget bound to
                // aida64:temp.tcpu report "nothing on this machine provides this" -- true,
                // but the specific and actionable answer is "AIDA64 is not running", and we
                // have it right here. Same treatment the sensor provider gives ring0
                // addresses it cannot read.
                _catalog = [.. _catalog.Select(a => a with
                {
                    Available = false,
                    UnavailableReason = reason,
                    FixHint = "Start AIDA64 and enable Shared Memory under " +
                              "Preferences → Hardware Monitoring → External Applications.",
                })];

                _unavailableReason = reason;

                // Everything that was readable a moment ago is now frozen, so say so. Not a
                // fault: AIDA64 not running is the normal state on most machines, and a
                // fault would put a permanent error badge in the tray for a data source the
                // user never asked for. Absence is reported as staleness plus unavailable
                // addresses carrying the reason.
                _stalePaths = [.. _lastGoodPaths];
            }

            // AIDA64 was there and is not now: the catalog has to stop advertising its
            // sensors as readable, or Settings keeps offering addresses that cannot read.
            if (wasAvailable) CatalogChanged?.Invoke(this, EventArgs.Empty);

            return Task.FromResult<IReadOnlyDictionary<string, object?>>(values);
        }

        var catalog = new List<AddressInfo>();

        foreach (var entry in Parse(raw))
        {
            values[entry.Path] = entry.Value;
            catalog.Add(entry.Info);
        }

        bool catalogChanged;
        lock (_gate)
        {
            // By address set, not count: a sensor swapped for another is a change even
            // though the total is unchanged.
            //
            // And by availability, because AIDA64 coming back changes nothing about the
            // set — the previous poll left exactly these addresses in place, marked
            // unavailable. Comparing only the set would leave the catalog advertising them
            // as unreadable after they started reading again.
            catalogChanged = _catalog.Count != catalog.Count
                || _catalog.Any(a => !a.Available)
                || !_catalog.Select(a => a.Address).ToHashSet(StringComparer.OrdinalIgnoreCase)
                            .SetEquals(catalog.Select(a => a.Address));

            _catalog = catalog;

            // Anything that used to read and does not now is stale, whether AIDA64 went
            // away entirely or simply stopped publishing that sensor -- a card pulled, a
            // sensor removed from its layout. Computed against the previous good set before
            // that set is replaced, and previously-stale paths that are still absent stay
            // stale rather than being quietly forgotten.
            _stalePaths =
            [
                .. _lastGoodPaths.Concat(_stalePaths).Where(p => !values.ContainsKey(p))
            ];

            _lastGoodPaths = [.. values.Keys];

            _unavailableReason = catalog.Count == 0
                ? "AIDA64 is publishing an empty sensor block. Check that hardware monitoring is running."
                : null;
        }

        if (catalogChanged) CatalogChanged?.Invoke(this, EventArgs.Empty);

        return Task.FromResult<IReadOnlyDictionary<string, object?>>(values);
    }

    // ------------------------------------------------------------------ parsing

    /// <summary>One parsed entry: where it lives, what it reads, and how to describe it.</summary>
    public sealed record Entry(string Path, object? Value, AddressInfo Info);

    /// <summary>
    /// Parses the shared-memory string. Public and pure so it can be tested against the
    /// vendor's published example without a live AIDA64 or a shared-memory section.
    /// </summary>
    public static IEnumerable<Entry> Parse(string raw)
    {
        if (string.IsNullOrEmpty(raw)) yield break;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in EntryPattern.Matches(raw))
        {
            var kind = match.Groups["kind"].Value.ToLowerInvariant();
            var id = match.Groups["id"].Value.Trim();
            var label = Decode(match.Groups["label"].Value).Trim();
            var text = match.Groups["value"].Value.Trim();

            if (id.Length == 0) continue;

            // Category and id, e.g. aida64:temp.tcpu. The id is AIDA64's own stable
            // identifier -- keying on the label instead would break the user's config
            // every time FinalWire reworded one.
            var path = $"{kind}.{Slug(id)}";
            if (!seen.Add(path)) continue;

            // Always invariant. AIDA64 writes decimals with a period regardless of the
            // machine's locale, so parsing under a comma-decimal culture turned 1.22 V
            // into 122 V -- a plausible-looking number, which is the worst kind of wrong.
            var value = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                ? d
                : (object?)(text.Length > 0 ? text : null);

            var kindInfo = KindOf(kind);

            yield return new Entry(path, value, new AddressInfo(
                Address: path,
                DisplayName: label.Length > 0 ? label : id,
                Category: kindInfo.Category,
                Kind: kindInfo.ValueKind)
            {
                UnitOverride = kindInfo.Unit
            });
        }
    }

    /// <summary>
    /// Maps AIDA64's element name to a value kind. Unknown categories are carried through
    /// as plain numbers rather than dropped: a category FinalWire adds later should show up
    /// unstyled, not vanish.
    /// </summary>
    private static (string Category, ValueKind ValueKind, string? Unit) KindOf(string kind) => kind switch
    {
        "temp" => ("AIDA64 temperatures", ValueKind.Temperature, null),
        "fan"  => ("AIDA64 fans",         ValueKind.Number,      "RPM"),
        "duty" => ("AIDA64 fans",         ValueKind.Percentage,  null),
        "volt" => ("AIDA64 voltages",     ValueKind.Number,      "V"),
        "pwr"  => ("AIDA64 power",        ValueKind.Watts,       null),
        "curr" => ("AIDA64 current",      ValueKind.Number,      "A"),
        "sys"  => ("AIDA64 system",       ValueKind.Number,      null),
        _      => ($"AIDA64 {kind}",      ValueKind.Number,      null),
    };

    private static string Slug(string id)
    {
        var sb = new StringBuilder(id.Length);
        foreach (var c in id)
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-');
        return sb.ToString().Trim('-');
    }

    /// <summary>
    /// Labels are free text and can carry entities. Only the five predefined XML ones
    /// exist here -- there is no DTD, so nothing else can be declared.
    /// </summary>
    private static string Decode(string value) => value
        .Replace("&lt;", "<").Replace("&gt;", ">")
        .Replace("&quot;", "\"").Replace("&apos;", "'")
        .Replace("&amp;", "&");   // last, so &amp;lt; does not become <

    // ------------------------------------------------------------- shared memory

    /// <summary>
    /// Opens, reads and closes on every poll rather than caching the mapping.
    ///
    /// AIDA64 recreates its section when it restarts. A handle held across that keeps a
    /// valid mapping onto the <i>old</i> section, which never faults and never changes
    /// again — the panel would show whatever the numbers were at the moment AIDA64 was last
    /// closed, indefinitely, with nothing in the log. Re-opening costs a handle per second
    /// and removes the entire failure mode.
    /// </summary>
    private static bool TryRead(string[] sectionNames, out string raw, out string? reason)
    {
        raw = "";

        foreach (var name in sectionNames)
        {
            try
            {
                using var mmf = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
                using var view = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);

                // Documented as a null-terminated char*, so the section is read to the
                // first NUL rather than to its capacity -- the block is sized generously
                // (at least 10 KB) and the tail is undefined.
                var length = (int)Math.Min(view.Capacity, 1 << 20);
                var bytes = new byte[length];
                view.ReadArray(0, bytes, 0, length);

                var end = Array.IndexOf(bytes, (byte)0);
                if (end < 0) end = length;

                raw = Encoding.UTF8.GetString(bytes, 0, end);
                reason = null;
                return true;
            }
            catch (FileNotFoundException)
            {
                // Not there under this name; try the next.
            }
            catch (UnauthorizedAccessException)
            {
                reason = $"AIDA64 is publishing sensors but Monitorly was refused access to " +
                         $"'{name}'. This happens when AIDA64 runs elevated and Monitorly does not.";
                return false;
            }
            catch (Exception ex)
            {
                reason = $"Reading AIDA64 shared memory failed: {ex.Message}";
                Log.Debug($"AIDA64 shared memory read failed for '{name}': {ex}");
                return false;
            }
        }

        reason = "AIDA64 is not running, or its shared memory export is off " +
                 "(AIDA64 → File → Preferences → Hardware Monitoring → External Applications " +
                 "→ Enable Shared Memory).";
        return false;
    }

    // ------------------------------------------------------------------ metadata

    public IReadOnlyList<AddressInfo> Describe()
    {
        lock (_gate)
        {
            if (_catalog.Count > 0) return _catalog;

            // Nothing to describe, but the reason must still reach the user. A single
            // placeholder address makes "AIDA64 is not running" visible in the settings
            // Data tab instead of the scheme silently not existing.
            return
            [
                new AddressInfo(
                    Address: "status",
                    DisplayName: "AIDA64",
                    Category: "AIDA64",
                    Kind: ValueKind.Number,
                    Available: false,
                    UnavailableReason: _unavailableReason ?? "AIDA64 is not available.",
                    FixHint: "Start AIDA64 and enable Shared Memory under " +
                             "Preferences → Hardware Monitoring → External Applications.")
            ];
        }
    }

    public void Dispose() => _disposed = true;

    /// <summary>Diagnostic: what is on this machine right now, for <c>--sensors</c>.</summary>
    public static string Probe()
    {
        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine("AIDA64 shared memory");
        sb.AppendLine("====================");

        if (!TryRead(DefaultSectionNames, out var raw, out var reason))
        {
            sb.AppendLine($"  unavailable: {reason}");
            return sb.ToString();
        }

        var entries = Parse(raw).ToList();
        sb.AppendLine($"  {raw.Length} bytes, {entries.Count} sensor(s)");
        foreach (var e in entries.Take(60))
            sb.AppendLine($"    aida64:{e.Path,-28} {e.Info.DisplayName,-30} = {e.Value} {e.Info.Unit}");
        if (entries.Count > 60) sb.AppendLine($"    ... and {entries.Count - 60} more");

        return sb.ToString();
    }
}
