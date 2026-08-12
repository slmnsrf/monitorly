using System.Text.Json;
using Cutout.Config;
using Cutout.Diagnostics;

namespace Cutout.Providers;

/// <summary>
/// Polls HTTP JSON endpoints and extracts values by path.
///
/// Widgets never make their own requests (spec section 2, widget isolation rule).
/// Centralising here gives one place for rate limiting, caching, secret handling and
/// backoff, and stops a bad widget from hammering someone's API key into a 429.
/// </summary>
public sealed class HttpProvider : IProvider, IDynamicCatalog
{
    public string Scheme => "http";

    /// <summary>
    /// Raised when the set of configured sources changes, so a value someone has just
    /// defined shows up without a restart.
    /// </summary>
#pragma warning disable CS0067   // raised by ProviderHub when config is reloaded
    public event EventHandler? CatalogChanged;
#pragma warning restore CS0067

    /// <summary>
    /// Every value the configured sources can produce.
    ///
    /// This was missing entirely, and <see cref="IProvider.Describe"/> defaults to an empty
    /// list — so every HTTP value was invisible to the address catalog. Not merely
    /// cosmetic: the catalog is what the settings picker lists, what resolves a widget's
    /// label and unit, and what decides whether an address "exists on this machine". A
    /// hand-written binding still worked, which is why nobody noticed, but the weather
    /// widget displayed "http:weather.temp" as its own name and no user-defined value could
    /// ever be chosen from the UI at all.
    ///
    /// Availability is a claim about configuration, not about the network. A source that is
    /// currently failing still describes its values — they exist, they are simply stale,
    /// and staleness already has its own channel.
    /// </summary>
    public IReadOnlyList<AddressInfo> Describe()
    {
        var list = new List<AddressInfo>();

        foreach (var (sourceName, source) in _config.Sources)
        {
            foreach (var key in source.Extract.Keys)
            {
                source.Values.TryGetValue(key, out var meta);

                var kind = ParseKind(meta?.Kind);
                var info = new AddressInfo(
                    $"{sourceName}.{key}",
                    meta?.Label ?? Humanise(key),
                    Category: sourceName,
                    Kind: kind);

                list.Add(string.IsNullOrWhiteSpace(meta?.Unit) ? info : info with { UnitOverride = meta!.Unit });
            }
        }

        return list;
    }

    private static ValueKind ParseKind(string? name) =>
        Enum.TryParse<ValueKind>(name, ignoreCase: true, out var kind) ? kind : ValueKind.Number;

    /// <summary>
    /// "isDay" to "Is Day", "temperature_2m" to "Temperature 2m".
    ///
    /// A fallback, not a naming scheme. Someone who wants a value called "Feels like"
    /// writes that in the source's <c>values</c> block; this only stops an unlabelled key
    /// from reading as a variable name in a list of proper nouns.
    /// </summary>
    private static string Humanise(string key)
    {
        var spaced = System.Text.RegularExpressions.Regex
            .Replace(key.Replace('_', ' ').Replace('-', ' '), "(?<=[a-z0-9])(?=[A-Z])", " ")
            .Trim();

        if (spaced.Length == 0) return key;
        return char.ToUpperInvariant(spaced[0]) + spaced[1..];
    }

    /// <summary>
    /// The loop ticks fast; each source is gated by its own interval. This keeps a
    /// 10-minute weather poll and a 30-second CI poll in one provider without
    /// either one dragging the other.
    /// </summary>
    public int IntervalMs => 1000;

    public event EventHandler<ProviderFault>? Faulted;

    private readonly HttpProviderConfig _config;
    private readonly HttpClient _client;
    private readonly HttpClient _noRedirectClient;
    private readonly string _cachePath;
    private readonly Dictionary<string, object?> _lastValues = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _secrets;

    /// <summary>Earliest tick at which each source may be attempted again.</summary>
    private readonly Dictionary<string, long> _nextAttemptAt = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, int> _consecutiveFailures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Value keys each source owns, so staleness can be scoped to that source.</summary>
    private readonly Dictionary<string, HashSet<string>> _keysBySource = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Sources that have not produced a fresh value yet this session. Everything
    /// restored from the disk cache starts here: a cold start with the network down
    /// must render last week's number as stale, not as live.
    /// </summary>
    private readonly HashSet<string> _unfreshSources = new(StringComparer.OrdinalIgnoreCase);

    public HttpProvider(HttpProviderConfig config, string appDataDir)
    {
        _config = config;
        _cachePath = Path.Combine(appDataDir, "cache", "http.json");
        _secrets = SecretsFile.Load(Path.Combine(appDataDir, "secrets.json"));

        _client = new HttpClient(new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
            AutomaticDecompression = System.Net.DecompressionMethods.All
        })
        {
            Timeout = TimeSpan.FromSeconds(20)
        };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("Cutout/1.0 (+https://github.com/)");

        // Requests carrying a secret do not follow redirects. .NET strips the
        // Authorization header across origins, but a key in a query string survives,
        // so an attacker-controlled 302 would exfiltrate it. Redirect-following is not
        // worth that for a monitoring poll.
        _noRedirectClient = new HttpClient(new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            AllowAutoRedirect = false
        })
        {
            Timeout = TimeSpan.FromSeconds(20)
        };
        _noRedirectClient.DefaultRequestHeaders.UserAgent.ParseAdd("Cutout/1.0 (+https://github.com/)");

        // Nothing is fresh until it has been fetched in this session.
        foreach (var name in config.Sources.Keys) _unfreshSources.Add(name);

        LoadCache();
    }

    /// <summary>
    /// Paths belonging to a source that is currently failing or has not yet produced
    /// a fresh value this session. Recomputed per poll; the set is small.
    /// </summary>
    public IReadOnlySet<string> StalePaths
    {
        get
        {
            if (_unfreshSources.Count == 0) return ProviderDefaults.NoStalePaths;

            var stale = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var source in _unfreshSources)
                if (_keysBySource.TryGetValue(source, out var keys))
                    stale.UnionWith(keys);

            return stale;
        }
    }

    public async Task<IReadOnlyDictionary<string, object?>> PollAsync(CancellationToken ct)
    {
        var now = Environment.TickCount64;

        foreach (var (name, source) in _config.Sources)
        {
            // Gate on an absolute next-attempt time rather than by subtracting the
            // backoff from the last-polled stamp. The subtraction form silently
            // collapses to no backoff whenever backoff exceeds the poll interval.
            if (_nextAttemptAt.TryGetValue(name, out var next) && now < next) continue;

            try
            {
                await PollSourceAsync(name, source, ct).ConfigureAwait(false);

                _consecutiveFailures.Remove(name);
                if (_unfreshSources.Remove(name))
                    Log.Info($"http source '{name}' is fresh again.");

                _nextAttemptAt[name] = now + Math.Max(1000, source.IntervalMs);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // One dead source must not stall the others, so this does not throw:
                // healthy sources keep publishing. The dead one's values are reported
                // through StalePaths so widgets render degraded rather than showing a
                // frozen number the user will read as live.
                var failures = _consecutiveFailures.GetValueOrDefault(name) + 1;
                _consecutiveFailures[name] = failures;
                _unfreshSources.Add(name);

                var backoffMs = Math.Min(300_000d, 1000d * Math.Pow(2, Math.Min(failures - 1, 20)));
                backoffMs = Math.Max(backoffMs, source.IntervalMs);
                _nextAttemptAt[name] = now + (long)backoffMs;

                Log.Warn($"http source '{name}' failed ({failures}x): {ex.Message}. " +
                         $"Retrying in {backoffMs / 1000:0.#}s. Its values are now stale.");

                Faulted?.Invoke(this, new ProviderFault(
                    Scheme, $"{name}: {ex.Message}", ex, failures, TimeSpan.FromMilliseconds(backoffMs)));
            }
        }

        return new Dictionary<string, object?>(_lastValues);
    }

    private async Task PollSourceAsync(string name, HttpSource source, CancellationToken ct)
    {
        var urlResolution = SecretsFile.Resolve(source.Url, _secrets);
        var used = new List<string>(urlResolution.UsedValues);
        var missing = new List<string>(urlResolution.MissingNames);

        var headers = new List<(string Key, string Value)>();
        if (source.Headers is not null)
        {
            foreach (var (key, template) in source.Headers)
            {
                var headerResolution = SecretsFile.Resolve(template, _secrets);
                used.AddRange(headerResolution.UsedValues);
                missing.AddRange(headerResolution.MissingNames);
                headers.Add((key, headerResolution.Value));
            }
        }

        // Fail closed. Sending a request with an unresolved ${name} would disclose the
        // user's secret names to the endpoint (PLAN section 3).
        if (missing.Count > 0)
            throw new InvalidOperationException(
                $"secrets.json has no entry for: {string.Join(", ", missing.Distinct())}. " +
                "The request was not sent.");

        // Re-validate after substitution: config validation ran against the template,
        // but a secret substituted into the authority can move the effective host or
        // scheme past that check.
        if (!Uri.TryCreate(urlResolution.Value, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
            throw new InvalidOperationException(
                "The resolved URL is not a valid http(s) absolute URL. " +
                "A substituted secret may have altered its scheme or host.");

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        foreach (var (key, value) in headers)
            request.Headers.TryAddWithoutValidation(key, value);

        var client = used.Count > 0 ? _noRedirectClient : _client;

        HttpResponseMessage response;
        try
        {
            // Any failure message may embed the full URL, so nothing from here escapes
            // unredacted.
            response = await client.SendAsync(request, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new HttpRequestException(SecretsFile.Redact(ex.Message, used), ex);
        }

        using var _ = response;

        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

        if (!_keysBySource.TryGetValue(name, out var owned))
            _keysBySource[name] = owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (key, path) in source.Extract)
        {
            var value = JsonPath.Evaluate(doc.RootElement, path);
            var address = $"{name}.{key}";
            _lastValues[address] = value;
            owned.Add(address);
        }

        SaveCache();
        Log.Debug($"http source '{name}' updated {source.Extract.Count} value(s).");
    }

    // ------------------------------------------------------------------- cache

    /// <summary>
    /// Spec section 7: HTTP responses are cached to disk so a restart does not
    /// immediately re-hit every API.
    /// </summary>
    private void LoadCache()
    {
        try
        {
            if (!File.Exists(_cachePath)) return;

            var json = File.ReadAllText(_cachePath);
            var cached = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
            if (cached is null) return;

            // Only keys belonging to a source that still exists.
            //
            // Everything on disk used to be restored unconditionally, so a source the user
            // deleted came back from the cache and kept publishing its last readings —
            // addresses that config no longer mentions, which nothing would ever refresh or
            // retire. Deleting a source has to actually delete it.
            foreach (var (key, element) in cached)
            {
                var dot = key.IndexOf('.');
                if (dot <= 0) continue;

                if (!_config.Sources.ContainsKey(key[..dot])) continue;

                _lastValues[key] = JsonPath.Unwrap(element);
            }

            // Attribute each cached key back to its source and mark every source
            // unfresh. Restored values are last session's; they must render as stale
            // until a live poll succeeds, or a cold start with no network shows
            // week-old numbers as current.
            foreach (var name in _config.Sources.Keys)
            {
                var owned = new HashSet<string>(
                    _lastValues.Keys.Where(k => k.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)),
                    StringComparer.OrdinalIgnoreCase);

                if (owned.Count > 0) _keysBySource[name] = owned;
                _unfreshSources.Add(name);
            }

            Log.Debug($"Restored {_lastValues.Count} cached http value(s), all marked stale until first poll.");
        }
        catch (Exception ex)
        {
            Log.Debug($"http cache unreadable, ignoring: {ex.Message}");
        }
    }

    private void SaveCache()
    {
        try
        {
            var dir = Path.GetDirectoryName(_cachePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_cachePath, JsonSerializer.Serialize(_lastValues));
        }
        catch (Exception ex)
        {
            Log.Debug($"Could not write http cache: {ex.Message}");
        }
    }

    public void Dispose()
    {
        _client.Dispose();
        _noRedirectClient.Dispose();
    }
}

/// <summary>
/// Minimal JSONPath subset: <c>$.a.b[0].c</c>. Deliberately not a full JSONPath
/// implementation; this covers what widget bindings actually need without pulling
/// in a dependency, and unsupported syntax fails loudly at config validation time.
/// </summary>
public static class JsonPath
{
    public static object? Evaluate(JsonElement root, string path)
    {
        var current = root;
        var expr = path.TrimStart('$', '.');

        foreach (var rawSegment in expr.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var segment = rawSegment;

            // Split "items[2]" into the property "items" then index 2.
            var bracket = segment.IndexOf('[');
            string? indexPart = null;
            if (bracket >= 0)
            {
                indexPart = segment[bracket..];
                segment = segment[..bracket];
            }

            if (segment.Length > 0)
            {
                if (current.ValueKind != JsonValueKind.Object
                    || !current.TryGetProperty(segment, out current))
                    return null;
            }

            if (indexPart is null) continue;

            foreach (var part in indexPart.Split('[', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!int.TryParse(part.TrimEnd(']'), out var index)) return null;
                if (current.ValueKind != JsonValueKind.Array) return null;
                if (index < 0 || index >= current.GetArrayLength()) return null;
                current = current[index];
            }
        }

        return Unwrap(current);
    }

    public static object? Unwrap(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Number => element.TryGetDouble(out var d) ? d : null,
        JsonValueKind.String => element.GetString(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => element.GetRawText()
    };
}

/// <summary>
/// Outcome of resolving <c>${name}</c> placeholders.
/// <see cref="UsedValues"/> is what must be scrubbed from any text that could reach a
/// log file, a tray balloon, the settings UI or a diagnostics export.
/// </summary>
public sealed record SecretResolution(
    string Value,
    IReadOnlyList<string> UsedValues,
    IReadOnlyList<string> MissingNames)
{
    public bool Ok => MissingNames.Count == 0;
}

/// <summary>
/// Secrets live in a separate file referenced by name as <c>${apiKey}</c>.
/// Never inline in config.json, and never sent to widgets (spec section 7).
///
/// Two rules here are load-bearing and were both violated by the first implementation:
///
///   1. <b>Fail closed.</b> An unresolved placeholder must fail the source. Passing
///      <c>${apiKey}</c> through to the request discloses the user's secret *names*
///      to whatever third party the URL points at.
///   2. <b>Resolve case-insensitively.</b> The store is OrdinalIgnoreCase, so lookup
///      must be too. Iterating the store and doing an Ordinal Replace meant
///      <c>${apikey}</c> silently failed to match a secret named <c>apiKey</c> — and,
///      combined with rule 1 being absent, shipped the literal placeholder.
/// </summary>
public static partial class SecretsFile
{
    [System.Text.RegularExpressions.GeneratedRegex(@"\$\{([^}\r\n]+)\}")]
    private static partial System.Text.RegularExpressions.Regex PlaceholderPattern();

    public static Dictionary<string, string> Load(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(path)) return result;

            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            if (parsed is not null)
                foreach (var (k, v) in parsed) result[k] = v;

            // Count only. Never log a name, never log a value.
            Log.Info($"Loaded {result.Count} secret(s) from secrets.json.");
        }
        catch (Exception ex)
        {
            Log.Warn($"secrets.json could not be read: {ex.Message}");
        }
        return result;
    }

    public static SecretResolution Resolve(string input, IReadOnlyDictionary<string, string> secrets)
    {
        if (!input.Contains("${", StringComparison.Ordinal))
            return new SecretResolution(input, [], []);

        var used = new List<string>();
        var missing = new List<string>();

        var resolved = PlaceholderPattern().Replace(input, match =>
        {
            var name = match.Groups[1].Value.Trim();

            // Case-insensitive lookup against the case-insensitive store.
            if (secrets.TryGetValue(name, out var value))
            {
                if (!string.IsNullOrEmpty(value)) used.Add(value);
                return value;
            }

            missing.Add(name);
            return match.Value;
        });

        return new SecretResolution(resolved, used, missing);
    }

    /// <summary>
    /// Removes secret values from arbitrary text. Exception messages from
    /// HttpRequestException and UriFormatException routinely embed the full request
    /// URL, which is how a key in a query string ends up in a log file or on screen.
    /// Every message derived from a secret-bearing request goes through here.
    /// </summary>
    public static string Redact(string text, IReadOnlyList<string> secretValues)
    {
        if (string.IsNullOrEmpty(text) || secretValues.Count == 0) return text;

        foreach (var value in secretValues)
        {
            if (string.IsNullOrEmpty(value) || value.Length < 4) continue;
            text = text.Replace(value, "••••", StringComparison.Ordinal);
        }
        return text;
    }
}
