using System.Text.Json;
using Cutout.Config;
using Cutout.Widgets;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// What a widget is told about itself.
///
/// The host fills in what a cell's config did not say from the metadata of the address it
/// reads — a label, a unit, a range. The rule is that explicit settings win and nothing is
/// invented, and the second half of that turned out to have a hole in it: an address the
/// catalog carries no unit for resolves to an empty string, not to null, and an empty string
/// was being sent as though it were an answer. It arrives as a real key, so the widget's own
/// `?? '°C'` never fires and the weather cell loses its degree sign.
/// </summary>
public class WidgetSettingsPayloadTests
{
    private static Dictionary<string, JsonElement> Payload(
        WidgetInstance cell, WidgetPanelHost.ResolvedMetadata? resolved)
    {
        var metadata = resolved is null
            ? null
            : new Dictionary<string, WidgetPanelHost.ResolvedMetadata> { [cell.InstanceId] = resolved };

        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
            WidgetPanelHost.SettingsJsonFor(cell, metadata))!;
    }

    private static WidgetInstance Cell() =>
        new() { WidgetId = "weather", InstanceId = "weather" };

    /// <summary>
    /// The defect, pinned. An address with no unit must leave the key absent so the widget
    /// supplies its own.
    /// </summary>
    [Fact]
    public void An_empty_unit_is_not_sent_at_all()
    {
        var payload = Payload(Cell(), new WidgetPanelHost.ResolvedMetadata("Izmir", "", 0, 100));

        Assert.False(payload.ContainsKey("unit"));
        Assert.Equal("Izmir", payload["label"].GetString());
        Assert.Equal(0, payload["min"].GetDouble());
        Assert.Equal(100, payload["max"].GetDouble());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    public void Neither_is_a_blank_label(string blank)
    {
        var payload = Payload(Cell(), new WidgetPanelHost.ResolvedMetadata(blank, blank, null, null));

        Assert.False(payload.ContainsKey("label"));
        Assert.False(payload.ContainsKey("unit"));
    }

    /// <summary>A real unit still arrives; this is not a licence to drop metadata.</summary>
    [Fact]
    public void A_real_unit_is_still_filled_in()
    {
        var payload = Payload(Cell(), new WidgetPanelHost.ResolvedMetadata("CPU", "%", 0, 100));

        Assert.Equal("%", payload["unit"].GetString());
        Assert.Equal("CPU", payload["label"].GetString());
    }

    /// <summary>
    /// And a cell that deliberately asked for no unit keeps it. An empty string the user
    /// wrote is a choice; an empty string the catalog produced is a gap, and only the second
    /// is discarded.
    /// </summary>
    [Fact]
    public void An_empty_unit_the_user_wrote_survives()
    {
        var cell = Cell();
        cell.Settings["unit"] = JsonSerializer.SerializeToElement("");

        var payload = Payload(cell, new WidgetPanelHost.ResolvedMetadata("CPU", "%", null, null));

        Assert.True(payload.ContainsKey("unit"));
        Assert.Equal("", payload["unit"].GetString());
    }

    /// <summary>Layout, not a widget setting, and written last so config cannot override it.</summary>
    [Fact]
    public void The_frame_is_always_reported()
    {
        var cell = Cell();
        cell.Border = false;
        cell.Settings["border"] = JsonSerializer.SerializeToElement(true);

        Assert.False(Payload(cell, null)["border"].GetBoolean());
    }

    /// <summary>With no catalog yet, a widget gets what the user wrote and nothing more.</summary>
    [Fact]
    public void Without_metadata_nothing_is_added()
    {
        var cell = Cell();
        cell.Settings["label"] = JsonSerializer.SerializeToElement("Izmir");

        var payload = Payload(cell, null);

        Assert.Equal("Izmir", payload["label"].GetString());
        Assert.False(payload.ContainsKey("unit"));
        Assert.False(payload.ContainsKey("min"));
    }
}
