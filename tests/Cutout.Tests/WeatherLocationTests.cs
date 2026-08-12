using System.Globalization;
using Cutout.Config;
using Cutout.Settings;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// Moving the weather somewhere else.
///
/// The location lives in the source's URL, because that is the entire configuration of an
/// HTTP source. Rewriting a query string with a regular expression is the kind of thing
/// that works on the URL it was written against and quietly mangles the next one, so these
/// pin the cases that matter: negative coordinates, the parameters in either order, and
/// everything else in the URL surviving untouched.
/// </summary>
public class WeatherLocationTests
{
    private const string OpenMeteo =
        "https://api.open-meteo.com/v1/forecast" +
        "?latitude=41.0138&longitude=28.9497" +
        "&current=temperature_2m,is_day,weather_code&timezone=auto&forecast_days=1";

    private static HttpSource Source(string url) => new() { Url = url };

    private static Place At(double lat, double lon) =>
        new("Somewhere", "Nowhere", null, lat, lon);

    [Fact]
    public void A_url_with_both_coordinates_is_movable()
    {
        Assert.True(WeatherLocation.IsMovable(Source(OpenMeteo)));
        Assert.False(WeatherLocation.IsMovable(Source("https://api.example.com/builds/latest")));
        Assert.False(WeatherLocation.IsMovable(Source("https://x/?latitude=1")));
    }

    [Fact]
    public void Reading_gives_back_what_the_url_carries()
    {
        var read = WeatherLocation.Read(Source(OpenMeteo));

        Assert.NotNull(read);
        Assert.Equal(41.0138, read!.Value.Latitude, 0.0001);
        Assert.Equal(28.9497, read.Value.Longitude, 0.0001);
    }

    [Fact]
    public void Moving_replaces_only_the_coordinates()
    {
        var source = Source(OpenMeteo);

        Assert.True(WeatherLocation.MoveTo(source, At(39.9199, 32.8543)));

        Assert.Contains("latitude=39.9199", source.Url);
        Assert.Contains("longitude=32.8543", source.Url);

        // Everything the user might have added to the URL has to survive.
        Assert.Contains("current=temperature_2m,is_day,weather_code", source.Url);
        Assert.Contains("timezone=auto", source.Url);
        Assert.Contains("forecast_days=1", source.Url);
        Assert.DoesNotContain("41.0138", source.Url);
        Assert.DoesNotContain("28.9497", source.Url);
    }

    /// <summary>
    /// Half the planet is at a negative latitude or longitude, and a pattern that only
    /// matched digits would have rewritten "-33.87" into "-39.9199" by replacing the digits
    /// and leaving the sign — putting Sydney in the northern hemisphere.
    /// </summary>
    [Fact]
    public void Negative_coordinates_survive_a_round_trip()
    {
        var source = Source(OpenMeteo);

        Assert.True(WeatherLocation.MoveTo(source, At(-33.8688, 151.2093)));
        var read = WeatherLocation.Read(source);
        Assert.Equal(-33.8688, read!.Value.Latitude, 0.0001);

        Assert.True(WeatherLocation.MoveTo(source, At(-33.4489, -70.6693)));
        read = WeatherLocation.Read(source);
        Assert.Equal(-33.4489, read!.Value.Latitude, 0.0001);
        Assert.Equal(-70.6693, read.Value.Longitude, 0.0001);
    }

    /// <summary>
    /// "longitude" contains no substring that a latitude pattern should match, but a lazy
    /// pattern anchored on "latitude=" without checking what precedes it would match inside
    /// it and rewrite the wrong number.
    /// </summary>
    [Fact]
    public void Longitude_is_not_mistaken_for_latitude()
    {
        var source = Source("https://api.open-meteo.com/v1/forecast?longitude=28.9497&latitude=41.0138&x=1");

        Assert.True(WeatherLocation.MoveTo(source, At(1.5, 2.5)));

        Assert.Contains("longitude=2.5", source.Url);
        Assert.Contains("latitude=1.5", source.Url);
    }

    [Fact]
    public void An_integer_coordinate_is_handled()
    {
        var source = Source("https://x/?latitude=41&longitude=-29&a=b");

        var read = WeatherLocation.Read(source);
        Assert.Equal(41, read!.Value.Latitude, 0.0001);
        Assert.Equal(-29, read.Value.Longitude, 0.0001);

        Assert.True(WeatherLocation.MoveTo(source, At(0.5, 0.25)));
        Assert.Contains("latitude=0.5", source.Url);
        Assert.Contains("longitude=0.25", source.Url);
    }

    /// <summary>Moving somewhere it already is changes nothing and reports so.</summary>
    [Fact]
    public void Moving_to_the_same_place_is_not_a_change()
    {
        var source = Source(OpenMeteo);
        Assert.False(WeatherLocation.MoveTo(source, At(41.0138, 28.9497)));
        Assert.Equal(OpenMeteo, source.Url);
    }

    /// <summary>
    /// The URL is written for a machine, not for a locale. A comma decimal separator would
    /// make the query unparseable at the other end.
    /// </summary>
    [Fact]
    public void Coordinates_are_written_invariant()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");   // comma as the separator

            var source = Source(OpenMeteo);
            WeatherLocation.MoveTo(source, At(39.9199, 32.8543));

            Assert.Contains("latitude=39.9199", source.Url);
            Assert.DoesNotContain("39,9199", source.Url);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    /// <summary>A place is named for a person to read, not for a database to key on.</summary>
    [Fact]
    public void A_place_does_not_repeat_its_own_name_as_its_region()
    {
        Assert.Equal("Ankara, Turkey", new Place("Ankara", "Turkey", "Ankara", 0, 0).Full);
        Assert.Equal("Leeds, England, United Kingdom",
            new Place("Leeds", "United Kingdom", "England", 0, 0).Full);
        Assert.Equal("Springfield, United States",
            new Place("Springfield", "United States", null, 0, 0).Full);
    }
}
