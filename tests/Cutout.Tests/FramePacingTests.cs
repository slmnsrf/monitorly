using Cutout.Widgets;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// The band draws at a rate the host picks, not at the rate of the fastest monitor.
///
/// Composition-hosted WebView2 ticks at the primary display's refresh rate wherever the
/// band actually is. On a machine with a 360 Hz main screen the band drew 360 frames a
/// second onto a 75 Hz one, and held more than a whole CPU core all day doing it.
///
/// What the pacer does needs a browser to see. What these hold is that it is there, that it
/// comes first, and that it covers both of the things that drive frames.
/// </summary>
public class FramePacingTests
{
    private static readonly string Script = WidgetShell.BuildWidgetFrameScript("cpu", "{}");

    [Fact]
    public void The_band_is_paced_at_thirty_frames_a_second()
    {
        Assert.Equal(30, WidgetShell.FramesPerSecond);
        Assert.Contains("const INTERVAL = 1000 / 30;", Script);
    }

    [Fact]
    public void Scripted_and_stylesheet_animation_are_both_paced()
    {
        // Pacing only one is worth nothing: a single animation still running at the
        // display's rate makes the whole band composite at that rate.
        Assert.Contains("window.requestAnimationFrame =", Script);
        Assert.Contains("window.cancelAnimationFrame =", Script);
        Assert.Contains("document.getAnimations()", Script);
        Assert.Contains("'animationstart'", Script);
        Assert.Contains("'transitionrun'", Script);
    }

    [Fact]
    public void The_pacer_is_installed_before_the_widget_can_take_the_native_function()
    {
        Assert.True(
            Script.IndexOf("window.requestAnimationFrame =", StringComparison.Ordinal)
            < Script.IndexOf("window.cutout =", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_cell_keeps_the_same_beat()
    {
        // Each cell is a process with its own clock. Paced separately, they take turns, and
        // the band is composited once for each of them.
        Assert.Contains("performance.timeOrigin", Script);
    }

    [Fact]
    public void Running_the_script_twice_does_not_pace_twice()
    {
        // It reaches a frame by two routes, and a paced clock pacing a paced clock halves it.
        Assert.Contains("if (window.__cutoutPaced) return;", Script);
    }
}
