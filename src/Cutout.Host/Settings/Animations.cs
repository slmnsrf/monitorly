namespace Cutout.Settings;

/// <param name="Id">Matches a preset in the animation widget.</param>
/// <param name="Detail">What it looks like, for someone who cannot see it yet.</param>
public sealed record AmbientPreset(string Id, string Name, string Detail);

/// <summary>
/// The ambient presets, named and described.
///
/// A picker offering "aurora / dunes / swirl" asks the user to choose between eleven words
/// and find out what they meant by trying each one on a band they are looking at. One line
/// of description each is the difference between choosing and guessing.
/// </summary>
public static class Animations
{
    /// <summary>Alphabetical, because there is no other order that means anything here.</summary>
    public static IReadOnlyList<AmbientPreset> All { get; } =
    [
        new("aurora", "Aurora", "Slow curtains of light drifting across the cell"),
        new("breathe", "Breathe", "Three soft blooms swelling and fading, each at its own pace"),
        new("dunes", "Dunes", "Layered ridges rolling past like sand under a steady wind"),
        new("dust", "Dust", "Motes adrift at different depths, in no particular hurry"),
        new("ember", "Ember", "Sparks lifting off and going out"),
        new("grid", "Grid", "A quiet lattice with a light sweeping over it"),
        new("ripple", "Ripple", "Rings spreading out from a source that slowly wanders"),
        new("starfield", "Starfield", "A still sky, faintly breathing"),
        new("swirl", "Swirl", "Points turning around the centre, the inner ones faster"),
        new("tide", "Tide", "Water seen from the side, its level rising over about a minute"),
        new("waves", "Waves", "Four long swells crossing without ever lining up")
    ];

    public static AmbientPreset Find(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? All[0];
}
