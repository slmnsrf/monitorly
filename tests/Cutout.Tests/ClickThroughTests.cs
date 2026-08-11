using Cutout.Shell;
using Cutout.Widgets;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// The hit test behind the click-through state machine.
///
/// This is the decision that makes widgets clickable without the band swallowing every
/// click aimed at the desktop: the overlay is hit-testable only while the cursor is over
/// a region a widget reported. Tested directly rather than by driving the real cursor and
/// reading the window style back — that approach fights the user for their mouse and
/// produced a flaky, uninterpretable result when it was first attempted.
/// </summary>
public class ClickThroughTests
{
    private static WidgetRect Rect(string id, double x, double y, double w, double h) =>
        new(id, x, y, w, h);

    private static readonly IReadOnlyList<WidgetRect> TwoCells =
    [
        Rect("cpu", 8, 8, 200, 124),
        Rect("gpu", 216, 8, 200, 124)
    ];

    [Fact]
    public void A_point_inside_a_widget_identifies_that_widget() =>
        Assert.Equal("cpu", WidgetOverlay.HitTest(TwoCells, 100, 60)?.InstanceId);

    [Fact]
    public void A_point_inside_the_second_widget_identifies_it() =>
        Assert.Equal("gpu", WidgetOverlay.HitTest(TwoCells, 300, 60)?.InstanceId);

    [Fact]
    public void A_point_in_the_gap_between_widgets_hits_nothing()
    {
        // The band must stay click-through here, or the strip between widgets silently
        // eats clicks meant for whatever is underneath.
        Assert.Null(WidgetOverlay.HitTest(TwoCells, 212, 60));
    }

    [Fact]
    public void A_point_in_the_panel_padding_hits_nothing() =>
        Assert.Null(WidgetOverlay.HitTest(TwoCells, 4, 4));

    [Fact]
    public void A_point_past_the_last_widget_hits_nothing() =>
        Assert.Null(WidgetOverlay.HitTest(TwoCells, 500, 60));

    [Theory]
    [InlineData(8, 8, "cpu")]        // top-left corner is inside
    [InlineData(207, 131, "cpu")]    // last pixel inside
    public void Bounds_are_inclusive_at_the_origin(double x, double y, string expected) =>
        Assert.Equal(expected, WidgetOverlay.HitTest(TwoCells, x, y)?.InstanceId);

    [Theory]
    [InlineData(208, 60)]   // one past the right edge
    [InlineData(100, 132)]  // one past the bottom edge
    public void Bounds_are_exclusive_at_the_far_edge(double x, double y) =>
        Assert.Null(WidgetOverlay.HitTest(TwoCells, x, y));

    [Fact]
    public void Adjacent_cells_never_both_claim_a_boundary_pixel()
    {
        // Touching cells: cpu ends at x=208, gpu starts there.
        IReadOnlyList<WidgetRect> touching =
        [
            Rect("cpu", 8, 8, 200, 124),
            Rect("gpu", 208, 8, 200, 124)
        ];

        Assert.Equal("gpu", WidgetOverlay.HitTest(touching, 208, 60)?.InstanceId);
        Assert.Equal("cpu", WidgetOverlay.HitTest(touching, 207, 60)?.InstanceId);
    }

    [Fact]
    public void No_reported_rects_means_nothing_is_interactive()
    {
        // The state before any widget reports layout. The band must be fully
        // click-through then, not fully opaque to input.
        Assert.Null(WidgetOverlay.HitTest([], 100, 60));
    }
}
