using System.Collections.Concurrent;
using Cutout.Diagnostics;

namespace Cutout.Providers;

/// <summary>
/// Owns every provider's polling loop, the resolved value store, and the failure
/// backoff policy.
///
/// Spec section 7 rules enforced here:
///   - each provider polls on its own interval on a background thread, never the UI thread
///   - a throwing provider enters exponential backoff (1s, 2s, 4s ... capped at 5min)
///     and reports stale state rather than disappearing
///   - only changed values are broadcast; the whole state is not re-sent every tick
/// </summary>
public sealed class ProviderHub : IAsyncDisposable
{
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(5);

    private readonly List<IProvider> _providers = [];
    private readonly List<Task> _loops = [];
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<string, ProviderValue> _values = new();

    /// <summary>Addresses each provider last published, so staleness is scoped per provider.</summary>
    private readonly ConcurrentDictionary<IProvider, HashSet<string>> _publishedByProvider = new();

    /// <summary>
    /// Raised on a background thread when one or more addresses changed value.
    /// Subscribers that touch UI must marshal themselves.
    /// </summary>
    public event EventHandler<IReadOnlyList<ProviderValue>>? ValuesChanged;

    public event EventHandler<ProviderFault>? ProviderFaulted;

    /// <summary>
    /// Raised with a scheme once every provider using it is answering again.
    ///
    /// Faults were announced and recoveries were not, so the tray tooltip said
    /// "sensor provider degraded" until the app was restarted — long after the provider
    /// came back, and while the panel beside it showed live readings. A status that only
    /// ever gets worse is not a status.
    /// </summary>
    public event EventHandler<string>? ProviderRecovered;

    /// <summary>
    /// Providers currently failing. Keyed by instance rather than scheme because two
    /// providers share <c>sensor:</c> — the in-process driverless tier and the ring0
    /// service — and one of them being down does not make the scheme degraded.
    /// </summary>
    private readonly HashSet<IProvider> _degraded = [];

    private void MarkDegraded(IProvider provider)
    {
        lock (_degraded) _degraded.Add(provider);
    }

    private void MarkHealthy(IProvider provider)
    {
        bool recovered;
        lock (_degraded)
        {
            if (!_degraded.Remove(provider)) return;
            recovered = !_degraded.Any(p =>
                string.Equals(p.Scheme, provider.Scheme, StringComparison.OrdinalIgnoreCase));
        }

        if (recovered) ProviderRecovered?.Invoke(this, provider.Scheme);
    }

    public IReadOnlyCollection<IProvider> Providers => _providers;

    /// <summary>
    /// Raised when a provider's set of addresses changed and the cached catalog has been
    /// dropped. The host rebuilds off the UI thread and re-seeds the panels.
    /// </summary>
    public event EventHandler? CatalogChanged;

    public void Register(IProvider provider)
    {
        _providers.Add(provider);
        provider.Faulted += (_, fault) =>
        {
            MarkDegraded(provider);
            ProviderFaulted?.Invoke(this, fault);
        };

        // A provider that discovers its addresses rather than knowing them up front can
        // change the catalog after it was built and cached. Without this an AIDA64 started
        // after Cutout would publish sensors that never appeared anywhere in the UI.
        if (provider is IDynamicCatalog dynamic)
        {
            dynamic.CatalogChanged += (_, _) =>
            {
                InvalidateCatalog();
                Log.Debug($"Provider '{provider.Scheme}' changed its address set; catalog dropped.");
                CatalogChanged?.Invoke(this, EventArgs.Empty);
            };
        }

        Log.Info($"Provider registered: {provider.Scheme} @ {provider.IntervalMs}ms");
    }

    public void Start()
    {
        foreach (var p in _providers)
            _loops.Add(Task.Run(() => PollLoopAsync(p, _cts.Token)));

        Log.Info($"Provider hub started with {_providers.Count} provider(s).");
    }

    public ProviderValue? Get(string address) =>
        _values.TryGetValue(address, out var v) ? v : null;

    private IReadOnlyDictionary<string, AddressInfo>? _catalog;

    /// <summary>
    /// Every address the registered providers can produce, scheme-qualified, including
    /// addresses that exist but are currently unreadable. This is what lets a widget
    /// binding auto-fill its label, unit and range, and what the settings picker
    /// browses instead of showing bare slugs.
    ///
    /// Built once on demand: describing sensors walks the hardware tree.
    /// </summary>
    public IReadOnlyDictionary<string, AddressInfo> Catalog
    {
        get
        {
            if (_catalog is not null) return _catalog;

            // Serialised, and re-checked inside. Two callers arrive at startup — the host
            // seeding panel metadata and the settings window filling its Data tab — and
            // without this both saw a null catalog and both walked the hardware tree. The
            // sensor provider's own gate kept that safe, but it meant a second caller sat
            // blocked through a full enumeration only to compute an identical answer.
            lock (_catalogGate)
            {
                if (_catalog is not null) return _catalog;
                return BuildCatalogLocked();
            }
        }
    }

    private readonly object _catalogGate = new();
    private Task<IReadOnlyDictionary<string, AddressInfo>>? _catalogBuild;

    /// <summary>
    /// Bumped by every invalidation, so a build that started before one can tell that its
    /// result is already out of date rather than caching it over the top.
    /// </summary>
    private int _catalogGeneration;

    private IReadOnlyDictionary<string, AddressInfo> BuildCatalogLocked()
    {
        {
            var generation = _catalogGeneration;
            var map = new Dictionary<string, AddressInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var provider in _providers)
            {
                IReadOnlyList<AddressInfo> described;
                try
                {
                    described = provider.Describe();
                }
                catch (Exception ex)
                {
                    Log.Warn($"Provider '{provider.Scheme}' failed to describe its addresses: {ex.Message}");
                    continue;
                }

                foreach (var info in described)
                {
                    var qualified = info with { Address = $"{provider.Scheme}:{info.Address}" };
                    map[qualified.Address] = qualified;
                }
            }

            Log.Info($"Address catalog built: {map.Count} address(es), " +
                     $"{map.Values.Count(v => !v.Available)} unavailable.");

            // Only cache it if nothing invalidated the catalog while this build was
            // running. The build is not instantaneous -- it walks the hardware tree -- and
            // a provider that discovers addresses can invalidate at any moment, so without
            // this the pre-invalidation map is written back afterwards and every later
            // caller reads it until something unrelated triggers another rebuild.
            if (generation == _catalogGeneration) _catalog = map;
            return map;
        }
    }

    /// <summary>
    /// The catalog if it is already built, otherwise null. Lets UI-thread callers avoid
    /// triggering the build, which walks the hardware tree and can take a second or more.
    /// </summary>
    public IReadOnlyDictionary<string, AddressInfo>? CatalogIfBuilt => _catalog;

    /// <summary>
    /// Builds the catalog off the caller's thread, once.
    ///
    /// Single-flight: concurrent callers share one build rather than queueing behind each
    /// other for the same answer.
    /// </summary>
    public Task<IReadOnlyDictionary<string, AddressInfo>> BuildCatalogAsync()
    {
        lock (_catalogGate)
        {
            if (_catalog is { } built) return Task.FromResult(built);

            return _catalogBuild ??= Task.Run<IReadOnlyDictionary<string, AddressInfo>>(() =>
            {
                try { return Catalog; }
                finally { lock (_catalogGate) _catalogBuild = null; }
            });
        }
    }

    /// <summary>Discards the cached catalog, e.g. after hardware topology changes.</summary>
    public void InvalidateCatalog()
    {
        lock (_catalogGate)
        {
            _catalog = null;

            // Also drop any in-flight build: it was started against the state being
            // invalidated, so its result is exactly what the caller must not receive.
            _catalogBuild = null;

            // And tell that build not to cache what it is about to finish computing.
            _catalogGeneration++;
        }
    }

    public AddressInfo? Describe(string address) =>
        Catalog.TryGetValue(address, out var info) ? info : null;

    /// <summary>
    /// Describes an address only if the catalog already exists, otherwise null.
    ///
    /// The UI-thread counterpart to <see cref="Describe"/>: a label that is briefly missing
    /// is a far smaller problem than a window that will not paint until the hardware tree
    /// has been walked.
    /// </summary>
    public AddressInfo? DescribeIfBuilt(string address) =>
        _catalog is { } catalog && catalog.TryGetValue(address, out var info) ? info : null;

    public IReadOnlyDictionary<string, ProviderValue> Snapshot() =>
        _values.ToDictionary(kv => kv.Key, kv => kv.Value);

    // ----------------------------------------------------------------- the loop

    private async Task PollLoopAsync(IProvider provider, CancellationToken ct)
    {
        var consecutiveFailures = 0;

        while (!ct.IsCancellationRequested)
        {
            var interval = TimeSpan.FromMilliseconds(Math.Max(100, provider.IntervalMs));

            try
            {
                var results = await provider.PollAsync(ct).ConfigureAwait(false);

                if (consecutiveFailures > 0)
                {
                    Log.Info($"Provider '{provider.Scheme}' recovered after {consecutiveFailures} failure(s).");
                    consecutiveFailures = 0;
                }

                // A poll that returned is a working provider, whether it had thrown before
                // or reported its own fault through the Faulted event.
                MarkHealthy(provider);

                // A provider can succeed overall while some of its sources are dead;
                // it names those paths rather than throwing away the healthy ones.
                Publish(provider, results, provider.StalePaths);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                consecutiveFailures++;

                // 1s, 2s, 4s, 8s ... capped at 5 minutes.
                var backoffMs = Math.Min(
                    MaxBackoff.TotalMilliseconds,
                    1000d * Math.Pow(2, Math.Min(consecutiveFailures - 1, 20)));
                interval = TimeSpan.FromMilliseconds(backoffMs);

                // Only this provider's own addresses go stale. Two providers share the
                // "sensor" scheme — the in-process driverless tier and the ring0 service —
                // so marking the whole scheme would flag the service's CPU package
                // temperature stale because the in-process GPU read failed, or vice versa.
                MarkStale(provider);

                Log.Warn($"Provider '{provider.Scheme}' failed ({consecutiveFailures}x): {ex.Message}. " +
                         $"Retrying in {interval.TotalSeconds:0.#}s.");

                MarkDegraded(provider);
                ProviderFaulted?.Invoke(this, new ProviderFault(
                    provider.Scheme, ex.Message, ex, consecutiveFailures, interval));
            }

            try
            {
                await Task.Delay(interval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        Log.Debug($"Provider loop for '{provider.Scheme}' exited.");
    }

    private void Publish(
        IProvider provider,
        IReadOnlyDictionary<string, object?> results,
        IReadOnlySet<string> stalePaths)
    {
        var changed = new List<ProviderValue>();
        var now = DateTimeOffset.UtcNow;
        var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (path, value) in results)
        {
            var address = $"{provider.Scheme}:{path}";
            owned.Add(address);
            var stale = stalePaths.Count > 0 && stalePaths.Contains(path);
            var next = new ProviderValue(address, value, stale, now);

            // Only broadcast genuine changes. At a 1s interval with a dozen addresses
            // most ticks change nothing, and re-broadcasting would wake the UI thread
            // and the WebView2 bridge for no reason.
            if (_values.TryGetValue(address, out var prev)
                && prev.Stale == stale
                && Equals(prev.Value, value))
                continue;

            _values[address] = next;
            changed.Add(next);
        }

        // Stale paths the provider did NOT return a value for.
        //
        // The loop above only visits addresses present in this poll's results, so a
        // provider that reports absence by returning an empty dictionary rather than
        // throwing -- which the aida64 provider does deliberately, so a missing AIDA64
        // raises no fault -- had its staleness ignored entirely. Its last readings stayed
        // on screen indefinitely, presented as live.
        //
        // These addresses stay in `owned` as well: dropping them would empty this
        // provider's published set, and MarkStale (the throw path) early-returns on an
        // empty set, so a later hard failure could never mark anything either.
        foreach (var path in stalePaths)
        {
            var address = $"{provider.Scheme}:{path}";
            if (!owned.Add(address)) continue;   // already handled above

            if (!_values.TryGetValue(address, out var prev) || prev.Stale) continue;

            var staleValue = prev with { Stale = true };
            _values[address] = staleValue;
            changed.Add(staleValue);
        }

        _publishedByProvider[provider] = owned;

        if (changed.Count > 0)
            ValuesChanged?.Invoke(this, changed);
    }

    /// <summary>
    /// Marks stale only the addresses this provider last published, tracked per provider
    /// so schemes shared by more than one provider do not contaminate each other.
    /// </summary>
    private void MarkStale(IProvider provider)
    {
        if (!_publishedByProvider.TryGetValue(provider, out var owned) || owned.Count == 0) return;

        var changed = new List<ProviderValue>();

        foreach (var address in owned)
        {
            if (!_values.TryGetValue(address, out var value) || value.Stale) continue;

            var staleValue = value with { Stale = true };
            _values[address] = staleValue;
            changed.Add(staleValue);
        }

        if (changed.Count > 0)
            ValuesChanged?.Invoke(this, changed);
    }

    public async ValueTask DisposeAsync()
    {
        // ConfigureAwait(false) throughout, and it matters rather than being a habit: this
        // is awaited from the dispatcher when providers are rebuilt after a config edit, and
        // the loop below calls SensorProvider.Dispose, which takes the same lock a poll holds
        // for the length of a hardware read. Resuming on the UI thread would put that wait on
        // the thread drawing the settings window.
        await _cts.CancelAsync().ConfigureAwait(false);

        try
        {
            await Task.WhenAll(_loops).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Debug($"Provider loops did not all stop cleanly: {ex.Message}");
        }

        foreach (var p in _providers)
        {
            try { p.Dispose(); }
            catch (Exception ex) { Log.Debug($"Provider '{p.Scheme}' dispose threw: {ex.Message}"); }
        }

        _cts.Dispose();
    }
}
