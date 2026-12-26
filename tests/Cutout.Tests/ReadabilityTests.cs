using System.Text.Json;
using System.Windows.Media;
using Cutout.Shell;
using Cutout.Theming;
using Cutout.Widgets;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// The band is read at a glance from across a desk, so what is written on it has to stand
/// out from what it is written on. The ratios are WCAG's: 4.5 for text, 7 for small text
/// that has to be read without leaning in.
/// </summary>
public class ReadabilityTests
{
    private static ThemeTokens Instrument => Templates.Instrument().Tokens;

    private static double OnCard(Color c) => Contrast.Ratio(c, Instrument.Surface);

    [Fact]
    public void Contrast_is_measured_the_way_WCAG_does()
    {
        Assert.Equal(21, Contrast.Ratio(Colors.White, Colors.Black), 2);
        Assert.Equal(1, Contrast.Ratio(Colors.Gray, Colors.Gray), 2);
        // The grey WCAG's own guidance gives as the lightest that passes on white.
        Assert.Equal(4.54, Contrast.Ratio(Color.FromRgb(0x76, 0x76, 0x76), Colors.White), 2);
    }

    [Fact]
    public void Everything_written_on_an_instrument_card_can_be_read()
    {
        Assert.True(OnCard(Instrument.Ink) >= 7);
        // Labels and units: the smallest type on the band.
        Assert.True(OnCard(Instrument.InkDim) >= 7, $"dim ink {OnCard(Instrument.InkDim):0.0}");
        foreach (var c in new[] { Instrument.Accent, Instrument.Ok, Instrument.Warn, Instrument.Critical })
            Assert.True(OnCard(c) >= 5.5, $"{c} {OnCard(c):0.0}");
    }

    [Fact]
    public void An_empty_meter_and_a_card_edge_can_be_seen()
    {
        Assert.True(OnCard(Instrument.MeterTrack) >= 1.5, $"track {OnCard(Instrument.MeterTrack):0.00}");
        Assert.True(Contrast.Ratio(Instrument.SurfaceEdge, Instrument.Background) >= 1.7);
    }

    [Theory]
    [InlineData(0x54, 0xC7, 0xEC)]   // instrument's cyan
    [InlineData(0x4C, 0x9A, 0xFF)]   // the fallback accent
    [InlineData(0x00, 0x67, 0xC0)]   // Windows blue
    [InlineData(0xE8, 0x11, 0x23)]   // Windows red
    [InlineData(0xFF, 0xB9, 0x00)]   // Windows gold
    [InlineData(0x10, 0x10, 0x10)]
    public void Text_on_the_accent_can_be_read_whatever_the_accent_is(byte r, byte g, byte b)
    {
        var accent = Color.FromRgb(r, g, b);
        Assert.True(Contrast.Ratio(Contrast.InkOn(accent), accent) >= 4.5);
    }

    [Fact]
    public void Widgets_are_told_what_to_write_on_the_accent_with()
    {
        foreach (var template in Templates.All())
        {
            using var json = JsonDocument.Parse(PanelWindow.ThemeJson(template.Tokens));
            var ink = (Color)ColorConverter.ConvertFromString(json.RootElement.GetProperty("accentInk").GetString()!);
            Assert.True(Contrast.Ratio(ink, template.Tokens.Accent) >= 4.5, template.Id);
        }
    }

    /// <summary>
    /// Fluent takes its accent from Windows, so it has to hold for one nobody chose with a
    /// band in mind: a dark red on dark grey, a pale yellow on white.
    /// </summary>
    [Theory]
    [InlineData(true, 0xE2, 0x24, 0x1A)]
    [InlineData(true, 0x00, 0x3E, 0x92)]
    [InlineData(true, 0x4A, 0x4A, 0x4A)]
    [InlineData(false, 0xFF, 0xD7, 0x5E)]
    [InlineData(false, 0x4C, 0xC2, 0xFF)]
    [InlineData(false, 0xE2, 0x24, 0x1A)]
    public void Everything_written_on_a_fluent_card_can_be_read(bool dark, byte r, byte g, byte b)
    {
        var t = Templates.Fluent(dark, Color.FromRgb(r, g, b)).Tokens;
        var card = Contrast.Over(t.Surface, t.Background);
        double On(Color c) => Contrast.Ratio(Contrast.Over(c, card), card);

        Assert.True(On(t.Ink) >= 7);
        Assert.True(On(t.InkDim) >= 7, $"dim ink {On(t.InkDim):0.0}");
        foreach (var c in new[] { t.Accent, t.Ok, t.Warn, t.Critical })
            Assert.True(On(c) >= 4.5, $"{c} {On(c):0.0}");
        Assert.True(On(t.MeterTrack) >= 1.4, $"track {On(t.MeterTrack):0.00}");
        Assert.True(Contrast.Ratio(Contrast.InkOn(t.Accent), t.Accent) >= 4.5);
    }

    [Fact]
    public void An_accent_that_can_already_be_read_is_left_alone()
    {
        var blue = Color.FromRgb(0x4C, 0xC2, 0xFF);
        Assert.Equal(blue, Contrast.Readable(blue, Color.FromRgb(0x20, 0x20, 0x20), 4.5));
    }

    /// <summary>
    /// A drag across the band selected its cells as if they were words, and the browser laid
    /// its selection grey over each of them until the app was restarted.
    /// </summary>
    [Fact]
    public void Nothing_on_the_band_can_be_selected()
    {
        Assert.Contains("user-select:none", WidgetShell.BuildDocument([], horizontal: true));
        Assert.Contains("user-select:none !important", WidgetShell.BuildWidgetFrameScript("cpu", "{}"));
    }
}
