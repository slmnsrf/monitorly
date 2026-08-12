namespace Cutout.Widgets;

/// <summary>
/// What each cell actually gets, as a percentage of the band.
///
/// The band is a flexbox and the numbers in config are flex bases, so "40" is only the
/// whole story when every cell is sized and the set totals a hundred. A cell left blank
/// takes an equal cut of whatever the sized cells did not claim, and a set totalling more
/// than a hundred is squeezed back down to fit.
///
/// Reproduced here rather than only in the stylesheet so the settings window can draw the
/// band as it will actually appear. A preview that disagrees with the band is worse than
/// no preview, so the two have to be one rule — this is that rule, and
/// <see cref="WidgetShell.BuildDocument"/> is the CSS that implements it.
/// </summary>
public static class BandShares
{
    /// <param name="percents">Config order. Null means "an equal share of what is left".</param>
    /// <param name="align">
    /// Stretch grows every cell until the band is full, so a share is a starting size
    /// there rather than a final one. Every other alignment leaves the slack bare.
    /// </param>
    public static double[] Effective(IReadOnlyList<double?> percents, string? align = null)
    {
        var n = percents.Count;
        var effective = new double[n];
        if (n == 0) return effective;

        // Clamped exactly as the shell clamps it, so a hand-edited 900 reads as 100 in the
        // preview and in the band rather than as two different layouts.
        var basis = new double[n];
        for (var i = 0; i < n; i++)
            basis[i] = percents[i] is { } p ? Math.Clamp(p, 1, 100) : 0;

        var claimed = basis.Sum();
        var free = 100 - claimed;

        if (string.Equals(align, "stretch", StringComparison.OrdinalIgnoreCase))
        {
            // Everything grows, so slack is split equally on top of each cell's own share,
            // and an overflowing set shrinks in proportion to what it asked for.
            for (var i = 0; i < n; i++)
                effective[i] = free >= 0
                    ? basis[i] + free / n
                    : claimed > 0 ? basis[i] * 100 / claimed : 0;

            return effective;
        }

        var blank = percents.Count(p => p is null);

        for (var i = 0; i < n; i++)
        {
            if (percents[i] is null)
            {
                // Blank cells divide what is left, and there is nothing left to divide once
                // the sized ones have overrun the band.
                effective[i] = free > 0 && blank > 0 ? free / blank : 0;
                continue;
            }

            effective[i] = free >= 0 ? basis[i] : basis[i] * 100 / claimed;
        }

        return effective;
    }

    /// <summary>
    /// How much of the band is covered. Under a hundred leaves the rest bare, which is a
    /// layout rather than a mistake — <c>PanelConfig.Align</c> decides where the gap sits.
    /// </summary>
    public static double Covered(IReadOnlyList<double?> percents, string? align = null) =>
        Math.Min(100, Effective(percents, align).Sum());
}
