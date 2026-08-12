using Cutout.Providers;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// The other half of a fault: saying when it is over.
///
/// The hub announced failures and never announced recoveries, so the tray tooltip said
/// "sensor provider degraded" for the rest of the session — through the recovery, through
/// hours of live readings on the band beside it, until the app was restarted. A status
/// that can only ever get worse trains the user to ignore the one place the app has to
/// report trouble.
/// </summary>
public class ProviderRecoveryTests
{
    /// <summary>A provider the test can break and mend.</summary>
    private sealed class Flaky : IProvider
    {
        public string Scheme { get; init; } = "test";
        public int IntervalMs => 20;

        public bool Throw { get; set; }
        public Dictionary<string, object?> Results { get; set; } = [];

        public Task<IReadOnlyDictionary<string, object?>> PollAsync(CancellationToken ct)
        {
            if (Throw) throw new InvalidOperationException("scripted failure");
            return Task.FromResult<IReadOnlyDictionary<string, object?>>(Results);
        }

        /// <summary>Reports a fault without throwing, the way the sensor service client does.</summary>
        public void ReportFault() =>
            Faulted?.Invoke(this, new ProviderFault(Scheme, "scripted", null, 1, TimeSpan.Zero));

        public event EventHandler<ProviderFault>? Faulted;
        public void Dispose() => Faulted = null;
    }

    private static async Task<bool> WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 150; i++)
        {
            if (condition()) return true;
            await Task.Delay(20);
        }
        return condition();
    }

    [Fact]
    public async Task A_provider_that_starts_answering_again_is_announced()
    {
        var provider = new Flaky { Throw = true, Results = { ["cpu"] = 42.0 } };

        await using var hub = new ProviderHub();
        var faulted = 0;
        var recovered = new List<string>();
        hub.ProviderFaulted += (_, _) => Interlocked.Increment(ref faulted);
        hub.ProviderRecovered += (_, scheme) => recovered.Add(scheme);

        hub.Register(provider);
        hub.Start();

        Assert.True(await WaitFor(() => Volatile.Read(ref faulted) > 0), "no fault was raised");
        Assert.Empty(recovered);

        provider.Throw = false;

        Assert.True(await WaitFor(() => recovered.Count > 0),
            "the provider came back and nothing said so");
        Assert.Equal("test", recovered[0]);
    }

    /// <summary>
    /// A provider can report a fault through the event without throwing — that is how an
    /// optional source signals absence without putting the whole scheme into backoff. The
    /// recovery has to work from that path too, and it is the path the sensor service uses.
    /// </summary>
    [Fact]
    public async Task Recovery_works_for_a_fault_reported_without_throwing()
    {
        var provider = new Flaky { Results = { ["cpu"] = 42.0 } };

        await using var hub = new ProviderHub();
        var recovered = new List<string>();
        hub.ProviderRecovered += (_, scheme) => recovered.Add(scheme);

        hub.Register(provider);
        provider.ReportFault();
        hub.Start();

        Assert.True(await WaitFor(() => recovered.Count > 0),
            "a fault raised through the event never cleared");
    }

    /// <summary>
    /// Two providers share the <c>sensor:</c> scheme — the in-process driverless tier and
    /// the ring0 service. One of them recovering does not make the scheme healthy, and
    /// saying it does would clear a warning that is still true.
    /// </summary>
    [Fact]
    public async Task A_scheme_with_two_providers_recovers_only_when_both_do()
    {
        var driverless = new Flaky { Scheme = "sensor", Throw = true, Results = { ["gpu"] = 1.0 } };
        var ring0 = new Flaky { Scheme = "sensor", Throw = true, Results = { ["cpu"] = 2.0 } };

        await using var hub = new ProviderHub();
        var recovered = new List<string>();
        hub.ProviderRecovered += (_, scheme) => recovered.Add(scheme);

        hub.Register(driverless);
        hub.Register(ring0);
        hub.Start();

        Assert.True(await WaitFor(() => hub.Providers.Count == 2));
        await Task.Delay(120);   // long enough for both to have failed at least once

        driverless.Throw = false;
        await Task.Delay(200);
        Assert.Empty(recovered);

        ring0.Throw = false;
        Assert.True(await WaitFor(() => recovered.Count > 0),
            "both providers were healthy and the scheme never recovered");
        Assert.Equal("sensor", recovered[0]);
    }

    /// <summary>Nothing is announced for a provider that never failed.</summary>
    [Fact]
    public async Task A_healthy_provider_announces_nothing()
    {
        var provider = new Flaky { Results = { ["cpu"] = 42.0 } };

        await using var hub = new ProviderHub();
        var recovered = new List<string>();
        hub.ProviderRecovered += (_, scheme) => recovered.Add(scheme);

        hub.Register(provider);
        hub.Start();

        Assert.True(await WaitFor(() => hub.Snapshot().ContainsKey("test:cpu")));
        await Task.Delay(150);

        Assert.Empty(recovered);
    }
}
