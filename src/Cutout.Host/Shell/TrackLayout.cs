using Cutout.Diagnostics;
using Cutout.Theming;

namespace Cutout.Shell;

/// <summary>
/// One-dimensional track layout.
///
/// A band is 1D by nature: a long main axis and a thin cross axis. Widgets flow along
/// the main axis in order and fill the cross axis. Changing edge rotates the axis and
/// the same order re-flows, which is the only model where "move the panel from the right
/// edge to the top" needs zero user rework.
///
/// Free positioning was rejected deliberately. A band that changes thickness, edge,
/// monitor and DPI has no stable coordinate space, so every absolute layout silently
/// breaks on the first geometry change — Rainmeter's characteristic failure.
///
/// Overflow is priority-based compaction rather than scrolling: hidden information on an
/// always-visible surface is a contradiction.
/// </summary>
public static class TrackLayout
{
    /// <summary>
    /// Cross-axis space each variant needs, in DIP, excluding card padding.
    /// Label line + value line + meter, measured against the theme's own type sizes
    /// rather than hard-coded, so Ambient's 34px numerals are accounted for.
    /// </summary>
    private static double CrossAxisNeed(TileVariant variant, ThemeTokens t) => variant switch
    {
        TileVariant.Full => t.LabelSize * 1.4 + t.ValueSize * 1.35 + t.MeterThickness + 14,
        TileVariant.Compact => t.LabelSize * 1.4 + t.ValueSize * 1.35 + 6,
        _ => t.ValueSize * 1.35
    };

    /// <summary>
    /// Chooses a variant for every tile given the band geometry.
    ///
    /// <paramref name="crossAxisDip"/> is the band thickness for a horizontal band, or
    /// the per-tile height budget for a vertical one.
    /// </summary>
    public static void Apply(
        IReadOnlyList<WidgetTile> tiles,
        ThemeTokens theme,
        bool horizontal,
        double thicknessDip,
        double mainAxisDip)
    {
        if (tiles.Count == 0) return;

        var chrome = theme.CardPadding * 2 + theme.BorderThickness * 2;

        if (horizontal)
        {
            // Cross axis is the band thickness, shared by the header and status line.
            var available = thicknessDip - theme.Gap * 2 - chrome - 8;
            var variant = ChooseForCrossAxis(available, theme);

            // Main axis: every tile shares one row, so a narrow share forces further
            // compaction even when the band is tall enough for a meter.
            var perTile = (mainAxisDip - theme.Gap * (tiles.Count + 1)) / Math.Max(1, tiles.Count);
            if (perTile < 108 && variant == TileVariant.Full) variant = TileVariant.Compact;
            if (perTile < 74) variant = TileVariant.Minimal;

            foreach (var tile in tiles) tile.Variant = variant;

            Log.Trace($"Track layout: horizontal, {tiles.Count} tiles, " +
                      $"{perTile:0} dip each, cross {available:0} dip -> {variant}");
        }
        else
        {
            // Vertical band: the main axis is height, so the budget is per tile.
            var perTile = (mainAxisDip - theme.Gap * (tiles.Count + 1)) / Math.Max(1, tiles.Count);
            var available = perTile - chrome;
            var variant = ChooseForCrossAxis(available, theme);

            foreach (var tile in tiles) tile.Variant = variant;

            Log.Trace($"Track layout: vertical, {tiles.Count} tiles, " +
                      $"{perTile:0} dip each -> {variant}");
        }
    }

    private static TileVariant ChooseForCrossAxis(double availableDip, ThemeTokens theme)
    {
        if (availableDip >= CrossAxisNeed(TileVariant.Full, theme)) return TileVariant.Full;
        if (availableDip >= CrossAxisNeed(TileVariant.Compact, theme)) return TileVariant.Compact;
        return TileVariant.Minimal;
    }

    /// <summary>
    /// How many tiles fit at the given variant before the rest must collapse.
    /// Returned rather than applied so the caller can decide what to do with the
    /// remainder — the collapsed set becomes a "+N" affordance, never silent clipping.
    /// </summary>
    public static int Capacity(double mainAxisDip, double minimumTileDip, double gapDip)
    {
        if (minimumTileDip <= 0) return int.MaxValue;
        return Math.Max(1, (int)((mainAxisDip + gapDip) / (minimumTileDip + gapDip)));
    }
}
