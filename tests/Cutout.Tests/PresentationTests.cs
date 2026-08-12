using Cutout.Providers;
using Cutout.Settings;
using Cutout.Widgets;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// The one place a cell is built from nothing but an address — "Show on the band" on the
/// Data destination — has to guess which widget draws it, and a bad guess is not merely
/// untidy: it is the first thing the user sees after clicking.
/// </summary>
public class PresentationTests
{
    [Theory]
    [InlineData(ValueKind.Percentage)]
    [InlineData(ValueKind.Temperature)]
    public void ValuesWithARangeGetABarToDrawItAgainst(ValueKind kind) =>
        Assert.Equal("meter", Presentations.For(kind));

    /// <summary>
    /// The readout's manifest declares <c>value</c> as a number, so a string address bound
    /// to it renders as NaN. Uptime, the clock and any text-valued custom source all land
    /// here, and the text widget exists for exactly them.
    /// </summary>
    [Theory]
    [InlineData(ValueKind.Text)]
    [InlineData(ValueKind.Timestamp)]
    public void StringsGoToTheWidgetThatCanDrawAString(ValueKind kind) =>
        Assert.Equal("text", Presentations.For(kind));

    [Theory]
    [InlineData(ValueKind.Gigabytes)]
    [InlineData(ValueKind.BitsPerSecond)]
    [InlineData(ValueKind.Watts)]
    [InlineData(ValueKind.Megahertz)]
    [InlineData(ValueKind.Rpm)]
    [InlineData(ValueKind.Number)]
    public void QuantitiesWithNoFullScaleAreJustTheNumber(ValueKind kind) =>
        Assert.Equal("readout", Presentations.For(kind));

    /// <summary>
    /// Every kind has to answer, including ones added later. A kind with no case would fall
    /// to the default, and this asserts the default is a widget that exists rather than "".
    /// </summary>
    [Fact]
    public void EveryValueKindNamesAWidgetThatShips()
    {
        var shipped = new[] { "meter", "readout", "text" };

        foreach (var kind in Enum.GetValues<ValueKind>())
            Assert.Contains(Presentations.For(kind), shipped);
    }

    /// <summary>
    /// Why <c>AddCell</c> has to make room.
    ///
    /// A cell arrives with no share, which means "an equal cut of what the sized cells did
    /// not claim" — and the default panel is five cells of twenty, which claim all of it. So
    /// the sixth cell was nought percent wide: config changed, the band did not, and from
    /// the user's side the button did nothing.
    /// </summary>
    [Fact]
    public void ANewCellOnAFullBandWouldGetNothing()
    {
        double?[] full = [20, 20, 20, 20, 20, null];

        Assert.Equal(0, BandShares.Effective(full)[^1]);
        Assert.Equal(0, BandShares.Effective(full, "stretch")[^1]);
    }

    /// <summary>And why it does not make room when there is already some.</summary>
    [Fact]
    public void ANewCellOnAPartlyFullBandTakesTheSlack()
    {
        Assert.Equal(40, BandShares.Effective([20, 20, 20, null])[^1]);
    }
}
