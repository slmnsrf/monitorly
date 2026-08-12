using System.Text.Json;
using Cutout.Config;
using Cutout.Settings;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// The weather cell's clock format, as stored on the cell.
///
/// One string in one dictionary, and every interesting case is an absence: a cell that
/// predates the setting, a cell edited by hand into something nobody recognises, a cell
/// that is not a weather cell at all. All of them have to land on twenty-four hour, because
/// the control that reads this is a two-segment switch and there is no third state for it
/// to show.
///
/// The other half of the rule lives in the widget's own script, which cannot be reached
/// from here. These pin the half that can be, and both are written the same way round:
/// twelve hour only when the value says so, everything else twenty-four.
/// </summary>
public class WeatherClockTests
{
    private static WidgetInstance Cell(string widgetId = "weather", string? clock = null)
    {
        var cell = new WidgetInstance { WidgetId = widgetId, InstanceId = "weather" };
        if (clock is not null)
            cell.Settings["clock"] = JsonSerializer.SerializeToElement(clock);

        return cell;
    }

    [Fact]
    public void A_cell_that_has_never_been_told_reads_twenty_four_hour()
    {
        Assert.Equal(WeatherClock.TwentyFour, WeatherClock.Read(Cell()));
    }

    [Fact]
    public void Twelve_is_the_only_value_that_means_twelve()
    {
        Assert.Equal(WeatherClock.Twelve, WeatherClock.Read(Cell(clock: "12")));
        Assert.Equal(WeatherClock.TwentyFour, WeatherClock.Read(Cell(clock: "24")));
    }

    /// <summary>
    /// config.json is hand-editable, so anything at all can turn up here. None of it may
    /// produce a third state.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("AM/PM")]
    [InlineData("twelve")]
    [InlineData("0")]
    [InlineData("120")]
    public void Anything_unrecognised_reads_twenty_four_hour(string written)
    {
        Assert.Equal(WeatherClock.TwentyFour, WeatherClock.Read(Cell(clock: written)));
    }

    /// <summary>
    /// A number rather than a string, which is what someone writing the file by hand is
    /// most likely to try. <c>GetString</c> refuses a non-string, so this must not throw
    /// and must not read as twelve.
    /// </summary>
    [Fact]
    public void A_number_in_config_is_not_a_clock_format()
    {
        var cell = Cell();
        cell.Settings["clock"] = JsonSerializer.SerializeToElement(12);

        Assert.Equal(WeatherClock.TwentyFour, WeatherClock.Read(cell));
    }

    /// <summary>
    /// The settings window resolves the cell by id inside the edit, and config can be
    /// reloaded from under an open window — so the cell can genuinely be gone by the time
    /// this is asked.
    /// </summary>
    [Fact]
    public void A_missing_cell_reads_twenty_four_hour()
    {
        Assert.Equal(WeatherClock.TwentyFour, WeatherClock.Read(null));
    }

    [Fact]
    public void Writing_stores_the_value_and_reads_back()
    {
        var cell = Cell();

        Assert.True(WeatherClock.Write(cell, WeatherClock.Twelve));
        Assert.Equal(WeatherClock.Twelve, WeatherClock.Read(cell));

        Assert.True(WeatherClock.Write(cell, WeatherClock.TwentyFour));
        Assert.Equal(WeatherClock.TwentyFour, WeatherClock.Read(cell));
    }

    /// <summary>
    /// The default is written out rather than left implicit. A key that vanished when it
    /// was set back to 24 would be a setting the user could not see they had, in a file
    /// people read.
    /// </summary>
    [Fact]
    public void Setting_the_default_writes_the_key()
    {
        var cell = Cell();
        Assert.True(WeatherClock.Write(cell, WeatherClock.TwentyFour));

        Assert.True(cell.Settings.ContainsKey("clock"));
        Assert.Equal("24", cell.Settings["clock"].GetString());
    }

    /// <summary>
    /// The window saves only when something changed and reports only when it saved, so a
    /// write of the value already there has to say no.
    /// </summary>
    [Fact]
    public void Writing_what_is_already_there_is_not_a_change()
    {
        var cell = Cell(clock: "12");
        Assert.False(WeatherClock.Write(cell, WeatherClock.Twelve));

        var fresh = Cell(clock: "24");
        Assert.False(WeatherClock.Write(fresh, WeatherClock.TwentyFour));
    }

    /// <summary>
    /// Unrecognised input is normalised on the way in as well as on the way out, so a bad
    /// value cannot survive a visit to the settings window.
    /// </summary>
    [Fact]
    public void Writing_something_unrecognised_stores_the_default()
    {
        var cell = Cell(clock: "12");

        Assert.True(WeatherClock.Write(cell, "nonsense"));
        Assert.Equal("24", cell.Settings["clock"].GetString());

        Assert.True(WeatherClock.Write(Cell(clock: "12"), null));
    }

    /// <summary>Only a weather cell has a clock; nothing else may be offered one.</summary>
    [Fact]
    public void Only_a_weather_cell_carries_a_clock()
    {
        Assert.True(WeatherClock.Applies(Cell()));
        Assert.True(WeatherClock.Applies(Cell(widgetId: "WEATHER")));
        Assert.False(WeatherClock.Applies(Cell(widgetId: "usage")));
        Assert.False(WeatherClock.Applies(Cell(widgetId: "clock")));
        Assert.False(WeatherClock.Applies(null));
    }

    /// <summary>
    /// The key is the string the widget's script reads on the other side of the bridge.
    /// If it were renamed here alone the setting would save and do nothing, which is the
    /// one failure this pair of implementations can have and cannot detect.
    /// </summary>
    [Fact]
    public void The_key_and_the_values_are_the_ones_the_widget_reads()
    {
        Assert.Equal("clock", WeatherClock.Key);
        Assert.Equal("24", WeatherClock.TwentyFour);
        Assert.Equal("12", WeatherClock.Twelve);
        Assert.Equal("weather", WeatherClock.WidgetId);
    }
}
