using Cutout.Providers;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// Secret substitution.
///
/// These exist because the original implementation shipped two bugs that a test would
/// have caught immediately: it built a case-insensitive store but replaced with an
/// ordinal comparison, and it never checked for placeholders it had failed to resolve —
/// so a mistyped name was sent verbatim to a third-party endpoint, disclosing the user's
/// secret names.
/// </summary>
public class SecretsTests
{
    private static Dictionary<string, string> Store(params (string Key, string Value)[] entries)
    {
        var store = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in entries) store[key] = value;
        return store;
    }

    [Fact]
    public void Resolves_a_placeholder()
    {
        var result = SecretsFile.Resolve("https://api/?k=${apiKey}", Store(("apiKey", "SECRET")));

        Assert.True(result.Ok);
        Assert.Equal("https://api/?k=SECRET", result.Value);
        Assert.Contains("SECRET", result.UsedValues);
    }

    [Theory]
    [InlineData("${apikey}")]
    [InlineData("${APIKEY}")]
    [InlineData("${ApiKey}")]
    public void Resolves_regardless_of_case(string placeholder)
    {
        // The store is case-insensitive, so lookup must be too. Iterating the store and
        // doing an ordinal Replace meant ${apikey} silently failed against apiKey.
        var result = SecretsFile.Resolve($"https://api/?k={placeholder}", Store(("apiKey", "SECRET")));

        Assert.True(result.Ok);
        Assert.Equal("https://api/?k=SECRET", result.Value);
    }

    [Fact]
    public void Reports_a_missing_secret_rather_than_passing_it_through()
    {
        var result = SecretsFile.Resolve("https://api/?k=${nope}", Store(("apiKey", "SECRET")));

        Assert.False(result.Ok);
        Assert.Contains("nope", result.MissingNames);

        // The caller must fail the request. What matters here is that the failure is
        // detectable at all: without MissingNames the literal went out on the wire.
        Assert.Contains("${nope}", result.Value);
    }

    [Fact]
    public void Reports_every_missing_name_not_just_the_first()
    {
        var result = SecretsFile.Resolve("${a}/${b}", Store());

        Assert.False(result.Ok);
        Assert.Equal(2, result.MissingNames.Distinct().Count());
    }

    [Fact]
    public void Leaves_text_without_placeholders_untouched()
    {
        var result = SecretsFile.Resolve("https://api/plain", Store(("apiKey", "SECRET")));

        Assert.True(result.Ok);
        Assert.Equal("https://api/plain", result.Value);
        Assert.Empty(result.UsedValues);
    }

    [Fact]
    public void Redacts_secret_values_from_text()
    {
        var redacted = SecretsFile.Redact(
            "connection failed for https://api/?k=SUPERSECRET",
            ["SUPERSECRET"]);

        Assert.DoesNotContain("SUPERSECRET", redacted);
        Assert.Contains("••••", redacted);
    }

    [Fact]
    public void Redaction_ignores_values_too_short_to_be_meaningful()
    {
        // Redacting a 2-character secret would mangle unrelated text far more often than
        // it would protect anything.
        var redacted = SecretsFile.Redact("an error at line 12", ["12"]);
        Assert.Equal("an error at line 12", redacted);
    }
}
