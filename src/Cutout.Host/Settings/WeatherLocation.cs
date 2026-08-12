using System.Globalization;
using System.Text.RegularExpressions;
using Cutout.Config;

namespace Cutout.Settings;

/// <summary>
/// Reads and rewrites the coordinates in a weather source's URL.
///
/// The location lives in the URL because the URL is the whole configuration of an HTTP
/// source — there is no separate latitude field to edit, and adding one would mean two
/// places that both claim to say where the weather is. So this edits the two query
/// parameters in place and leaves everything else in the URL exactly as the user left it,
/// including any extra fields they added to <c>current=</c>.
/// </summary>
public static partial class WeatherLocation
{
    [GeneratedRegex(@"(?<=[?&]latitude=)-?\d+(\.\d+)?", RegexOptions.IgnoreCase)]
    private static partial Regex Latitude();

    [GeneratedRegex(@"(?<=[?&]longitude=)-?\d+(\.\d+)?", RegexOptions.IgnoreCase)]
    private static partial Regex Longitude();

    /// <summary>
    /// Whether this source looks like a weather feed whose location can be moved.
    ///
    /// Matched on the URL carrying both coordinates rather than on the source being named
    /// "weather", because the name is the user's and they are free to call it anything. A
    /// source they added themselves that happens to take latitude and longitude is just as
    /// movable, and there is no reason to refuse it.
    /// </summary>
    public static bool IsMovable(HttpSource source) =>
        Latitude().IsMatch(source.Url) && Longitude().IsMatch(source.Url);

    /// <summary>The coordinates currently in the URL, or null if it does not carry both.</summary>
    public static (double Latitude, double Longitude)? Read(HttpSource source)
    {
        var lat = Latitude().Match(source.Url);
        var lon = Longitude().Match(source.Url);

        if (!lat.Success || !lon.Success) return null;

        return double.TryParse(lat.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var a) &&
               double.TryParse(lon.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var b)
            ? (a, b)
            : null;
    }

    /// <summary>
    /// Points the source at a place. Four decimal places is about eleven metres, which is
    /// far finer than any weather model, and stops the URL carrying fifteen digits of
    /// floating-point noise.
    /// </summary>
    public static bool MoveTo(HttpSource source, Place place)
    {
        var updated = Latitude().Replace(source.Url,
            place.Latitude.ToString("0.####", CultureInfo.InvariantCulture));

        updated = Longitude().Replace(updated,
            place.Longitude.ToString("0.####", CultureInfo.InvariantCulture));

        if (string.Equals(updated, source.Url, StringComparison.Ordinal)) return false;

        source.Url = updated;
        return true;
    }
}
