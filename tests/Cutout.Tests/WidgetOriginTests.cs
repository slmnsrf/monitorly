using Cutout.Widgets;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// Each widget instance gets its own origin, and "its own" has to mean it.
///
/// The whole widget sandbox rests on this one property. Widgets are mutually untrusted, and
/// what makes them untrusted is being cross-origin to each other — two instances sharing a
/// host are same-origin, and can then reach into each other's documents.
/// </summary>
public class WidgetOriginTests
{
    private static string HostFor(string instanceId)
    {
        // Only the instance id matters here; the manifest is not consulted for the host.
        var binding = new WidgetInstanceBinding(instanceId, null!, "{}");
        return binding.VirtualHost;
    }

    /// <summary>
    /// The case that was broken. Every character that is not a letter or a digit becomes a
    /// hyphen, so these three ids collapsed to one host — and config lets a user name a cell
    /// anything they like.
    /// </summary>
    [Fact]
    public void Ids_that_sanitise_to_the_same_text_still_get_different_origins()
    {
        var hosts = new[] { "cell_1", "cell-1", "cell 1", "cell.1", "cell+1" }
            .Select(HostFor)
            .ToList();

        Assert.Equal(hosts.Count, hosts.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Different_ids_get_different_origins()
    {
        Assert.NotEqual(HostFor("cpu"), HostFor("gpu"));
        Assert.NotEqual(HostFor("weather"), HostFor("weather2"));
    }

    /// <summary>
    /// Stable across processes, because a widget's storage and its granted permissions are
    /// keyed to its origin. string.GetHashCode is randomised per process in .NET Core and
    /// would have quietly moved every widget's storage on each launch.
    /// </summary>
    [Fact]
    public void An_origin_is_the_same_every_time_it_is_computed()
    {
        Assert.Equal(HostFor("cell_1"), HostFor("cell_1"));

        // Pinned literally: if this changes, every installed widget loses its storage, so
        // the change should have to be deliberate enough to edit a test.
        Assert.Equal("w-cell-1-7cb2f6.invalid", HostFor("cell_1"));
    }

    [Fact]
    public void A_host_is_a_legal_dns_name_under_invalid()
    {
        foreach (var id in new[] { "CPU", "cell_1", "über", "a/b", "  " })
        {
            var host = HostFor(id);

            Assert.EndsWith(".invalid", host, StringComparison.Ordinal);
            Assert.Equal(host.ToLowerInvariant(), host);
            Assert.All(host, c => Assert.True(
                char.IsAsciiLetterOrDigit(c) || c is '-' or '.',
                $"'{c}' is not legal in a host name (from id '{id}')"));
        }
    }

    /// <summary>Case is folded, so an id differing only in case must still not collide.</summary>
    [Fact]
    public void Ids_differing_only_by_case_get_different_origins()
    {
        Assert.NotEqual(HostFor("Cpu"), HostFor("cpu"));
    }
}
