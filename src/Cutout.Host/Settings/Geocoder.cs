using System.Net.Http;
using System.Text.Json;
using Cutout.Diagnostics;

namespace Cutout.Settings;

/// <param name="Admin">State or region, when the service knows one. Often empty.</param>
public sealed record Place(
    string Name, string Country, string? Admin, double Latitude, double Longitude)
{
    /// <summary>
    /// "Ankara, Ankara, Turkey" collapses to "Ankara, Turkey" — repeating the city as its
    /// own region is noise, and it is exactly what the service returns for capitals.
    /// </summary>
    public string Full => string.IsNullOrWhiteSpace(Admin) ||
                          string.Equals(Admin, Name, StringComparison.OrdinalIgnoreCase)
        ? $"{Name}, {Country}"
        : $"{Name}, {Admin}, {Country}";
}

/// <summary>
/// Turns a place name into coordinates, using Open-Meteo's geocoding service.
///
/// The same provider the weather itself comes from, which is the reason to use it rather
/// than anything better known: no API key, no account, no terms that change, and one fewer
/// third party to explain in a README. It also means a place it can find is a place the
/// forecast endpoint can answer for.
///
/// Only ever called because somebody typed a name and pressed a button. Nothing here runs
/// on a timer or at startup — the app resolving the user's location unprompted is a
/// decision this code does not get to make.
/// </summary>
public static class Geocoder
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    public static async Task<IReadOnlyList<Place>> SearchAsync(string query, CancellationToken ct)
    {
        query = query.Trim();
        if (query.Length < 2) return [];

        var url = "https://geocoding-api.open-meteo.com/v1/search" +
                  $"?name={Uri.EscapeDataString(query)}&count=8&language=en&format=json";

        try
        {
            using var response = await Http.GetAsync(url, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

            // No matches comes back as the property being absent, not as an empty array.
            if (!json.RootElement.TryGetProperty("results", out var results) ||
                results.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var places = new List<Place>();
            foreach (var item in results.EnumerateArray())
            {
                if (!item.TryGetProperty("latitude", out var lat) ||
                    !item.TryGetProperty("longitude", out var lon)) continue;

                places.Add(new Place(
                    Name: item.TryGetProperty("name", out var n) ? n.GetString() ?? query : query,
                    Country: item.TryGetProperty("country", out var c) ? c.GetString() ?? "" : "",
                    Admin: item.TryGetProperty("admin1", out var a) ? a.GetString() : null,
                    Latitude: lat.GetDouble(),
                    Longitude: lon.GetDouble()));
            }

            return places;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warn($"Looking up '{query}' failed: {ex.Message}");
            throw new InvalidOperationException(
                "Could not reach the location service. Check your connection and try again.", ex);
        }
    }
}
