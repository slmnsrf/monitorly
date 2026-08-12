using Cutout.Widgets;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// The share arithmetic behind the band, and behind the picture of the band in Settings.
///
/// This exists because the rule now lives in two places that must agree — a stylesheet in
/// <see cref="WidgetShell"/> and <see cref="BandShares"/>, which the layout card draws
/// from. A preview that disagrees with the band is worse than no preview: it teaches the
/// user a layout model the app does not implement.
///
/// The cases below are the four the settings window can actually produce, not a sampling.
/// </summary>
public class BandSharesTests
{
    private const double Tolerance = 0.001;

    private static void Equal(double[] expected, double[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i], actual[i], Tolerance);
    }

    /// <summary>
    /// A panel nobody has laid out. Every cell blank is what every panel looked like before
    /// layouts existed, and it has to keep meaning "split it equally".
    /// </summary>
    [Fact]
    public void BlankCellsSplitTheBandEqually()
    {
        Equal([25, 25, 25, 25], BandShares.Effective([null, null, null, null]));
        Equal([100], BandShares.Effective([null]));
    }

    [Fact]
    public void SizedCellsGetWhatTheyAskFor()
    {
        Equal([50, 30, 20], BandShares.Effective([50, 30, 20]));
    }

    /// <summary>
    /// The tooltip on the share box promises that a blank cell takes an equal cut of what
    /// is left. The renderer implements it by giving blank cells a zero basis and letting
    /// them grow, which comes to the same thing — so it is worth pinning down.
    /// </summary>
    [Fact]
    public void BlankCellsDivideWhatTheSizedOnesLeave()
    {
        Equal([60, 20, 20], BandShares.Effective([60, null, null]));
        Equal([20, 50, 30], BandShares.Effective([20, null, 30]));
    }

    /// <summary>Under a hundred is a layout, not a mistake. The rest of the band stays bare.</summary>
    [Fact]
    public void UnclaimedBandStaysBare()
    {
        Equal([30, 30], BandShares.Effective([30, 30]));
        Assert.Equal(60, BandShares.Covered([30, 30]), Tolerance);
    }

    /// <summary>
    /// Over a hundred, every cell is scaled down in proportion. Before this, shrinking was
    /// off and the overflow simply ran off the end of the band and was clipped — so the
    /// cell being edited disappeared instead of getting tighter.
    /// </summary>
    [Fact]
    public void OverflowIsScaledDownInProportion()
    {
        Equal([50, 50], BandShares.Effective([100, 100]));
        Equal([60, 40], BandShares.Effective([90, 60]));

        // Nothing is left over to divide, so the blank cell gets none of it.
        Equal([50, 50, 0], BandShares.Effective([100, 100, null]));
    }

    /// <summary>
    /// Config is hand-editable, and the shell clamps each share to 1–100 before it reaches
    /// the stylesheet. The preview has to clamp identically or the two describe different
    /// layouts for the same file.
    /// </summary>
    [Fact]
    public void AbsurdSharesAreClampedTheSameWayTheShellClampsThem()
    {
        Equal([50, 50], BandShares.Effective([900, 900]));
        Equal([99, 1], BandShares.Effective([99, -40]));
    }

    /// <summary>
    /// Stretch is the one alignment where a share is a starting size rather than a final
    /// one: every cell grows until the band is full, so the slack is shared out on top.
    /// </summary>
    [Fact]
    public void StretchGrowsEveryCellUntilTheBandIsFull()
    {
        Equal([50, 30, 20], BandShares.Effective([40, 20, 10], "stretch"));
        Assert.Equal(100, BandShares.Covered([40, 20, 10], "stretch"), Tolerance);
    }

    [Fact]
    public void NoCellsIsNotAnError()
    {
        Assert.Empty(BandShares.Effective([]));
        Assert.Equal(0, BandShares.Covered([]), Tolerance);
    }
}
