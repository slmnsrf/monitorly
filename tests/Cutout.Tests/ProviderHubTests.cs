using Cutout.Providers;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// The hub's side of staleness.
///
/// These exist because a provider-level test is not enough and was actively misleading:
/// <c>Aida64Provider</c> reported the right <see cref="IProvider.StalePaths"/>, its tests
/// passed, and the hub ignored them entirely — <c>Publish</c> only visited addresses present
/// in the poll's results, so a provider that signals absence by returning an empty
/// dictionary had its staleness dropped on the floor and its last readings stayed on screen
/// looking live. A test that asserts a property nothing consumes is a fix-shaped test.
/// </summary>
public class ProviderHubStalenessTests
{
    /// <summary>A provider whose results and stale set the test drives directly.</summary>
    private sealed class ScriptedProvider : IProvider
    {
        public string Scheme => "test";
        public int IntervalMs => 100;

        public Dictionary<string, object?> Results { get; set; } = [];
        public HashSet<string> Stale { get; set; } = [];

        public IReadOnlySet<string> StalePaths => Stale;

        public Task<IReadOnlyDictionary<string, object?>> PollAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, object?>>(Results);

        public event EventHandler<ProviderFault>? Faulted;
        public void Dispose() => Faulted = null;
    }

    /// <summary>
    /// Runs the hub until it has published the given address, or gives up. Polling is on a
    /// background loop, so the alternative is a fixed sleep that is either flaky or slow.
    /// </summary>
    private static async Task<bool> WaitFor(ProviderHub hub, Func<bool> condition)
    {
        for (var i = 0; i < 100; i++)
        {
            if (condition()) return true;
            await Task.Delay(20);
        }
        return condition();
    }

    [Fact]
    public async Task A_provider_that_stops_returning_a_value_marks_it_stale()
    {
        // The AIDA64 case exactly: AIDA64 exits, the provider returns nothing rather than
        // throwing (so no tray fault for an optional source), and names what went stale.
        var provider = new ScriptedProvider { Results = { ["cpu"] = 42.0 } };

        await using var hub = new ProviderHub();
        hub.Register(provider);
        hub.Start();

        Assert.True(await WaitFor(hub, () => hub.Snapshot().ContainsKey("test:cpu")));
        Assert.False(hub.Snapshot()["test:cpu"].Stale);

        provider.Results = [];
        provider.Stale = ["cpu"];

        Assert.True(await WaitFor(hub, () => hub.Snapshot()["test:cpu"].Stale),
            "the hub ignored StalePaths for an address absent from the results");

        // The last reading is kept, so the widget can dim it rather than blanking.
        Assert.Equal(42.0, hub.Snapshot()["test:cpu"].Value);
    }

    [Fact]
    public async Task Going_stale_is_broadcast_so_the_panel_can_redraw()
    {
        // Mutating the store without notifying would leave the tile rendered un-dimmed:
        // PanelViewModel.ApplyValues only runs from this event.
        var provider = new ScriptedProvider { Results = { ["cpu"] = 42.0 } };

        await using var hub = new ProviderHub();
        var staleBroadcasts = new List<ProviderValue>();
        hub.ValuesChanged += (_, changed) =>
            staleBroadcasts.AddRange(changed.Where(v => v.Stale));

        hub.Register(provider);
        hub.Start();

        Assert.True(await WaitFor(hub, () => hub.Snapshot().ContainsKey("test:cpu")));

        provider.Results = [];
        provider.Stale = ["cpu"];

        Assert.True(await WaitFor(hub, () => staleBroadcasts.Count > 0),
            "staleness was stored but never announced");
        Assert.Equal("test:cpu", staleBroadcasts[0].Address);
    }

    [Fact]
    public async Task Recovering_clears_staleness_and_is_broadcast()
    {
        var provider = new ScriptedProvider { Results = { ["cpu"] = 42.0 } };

        await using var hub = new ProviderHub();
        hub.Register(provider);
        hub.Start();

        Assert.True(await WaitFor(hub, () => hub.Snapshot().ContainsKey("test:cpu")));

        provider.Results = [];
        provider.Stale = ["cpu"];
        Assert.True(await WaitFor(hub, () => hub.Snapshot()["test:cpu"].Stale));

        provider.Results = new Dictionary<string, object?> { ["cpu"] = 50.0 };
        provider.Stale = [];

        Assert.True(await WaitFor(hub, () => !hub.Snapshot()["test:cpu"].Stale));
        Assert.Equal(50.0, hub.Snapshot()["test:cpu"].Value);
    }

    [Fact]
    public async Task Staleness_does_not_leak_across_providers_sharing_a_scheme()
    {
        // Two providers share the "sensor" scheme in the real app -- the in-process
        // driverless tier and the ring0 service -- and each contributes addresses the other
        // cannot read. One going quiet must not flag the other's values.
        var a = new ScriptedProvider { Results = { ["one"] = 1.0 } };
        var b = new ScriptedProvider { Results = { ["two"] = 2.0 } };

        await using var hub = new ProviderHub();
        hub.Register(a);
        hub.Register(b);
        hub.Start();

        Assert.True(await WaitFor(hub, () =>
            hub.Snapshot().ContainsKey("test:one") && hub.Snapshot().ContainsKey("test:two")));

        a.Results = [];
        a.Stale = ["one"];

        Assert.True(await WaitFor(hub, () => hub.Snapshot()["test:one"].Stale));
        Assert.False(hub.Snapshot()["test:two"].Stale);
    }
}
