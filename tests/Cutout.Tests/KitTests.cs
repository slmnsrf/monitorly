using Cutout.Config;
using Cutout.Settings;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// Ready-made cells. Each one binds every reading about one part of the machine at once,
/// which is the whole reason they exist — nothing in a list of addresses tells you that CPU
/// load, Tctl temperature and % processor performance are three parts of one answer, or
/// which input each belongs on.
/// </summary>
public class KitTests
{
    /// <summary>
    /// A kit that cannot be recognised after it is applied is a kit that names its cell
    /// wrongly for the rest of that cell's life: <see cref="Kits.Match"/> is derived from the
    /// binding rather than stamped into config, so it has to agree with
    /// <see cref="WidgetKit.ApplyTo"/> exactly.
    /// </summary>
    [Fact]
    public void EveryKitIsRecognisableAfterItIsApplied()
    {
        foreach (var kit in Kits.All)
        {
            var cell = new WidgetInstance { InstanceId = "cell1", WidgetId = "readout" };
            kit.ApplyTo(cell);

            Assert.Equal(kit.Id, Kits.Match(cell)?.Id);
        }
    }

    /// <summary>
    /// Applying a kit replaces the cell rather than merging into it. The leftovers of the
    /// previous content are never harmless — a photograph captioned "GPU CORE TEMP" is a
    /// label that outlived its subject.
    /// </summary>
    [Fact]
    public void ApplyingAKitLeavesNothingOfWhatWasThere()
    {
        var cell = new WidgetInstance { InstanceId = "cell1", WidgetId = "media" };
        cell.Inputs["value"] = "http:something.else";
        cell.Settings["mode"] = System.Text.Json.JsonSerializer.SerializeToElement("gif");

        Kits.All.First(k => k.Id == "gpu").ApplyTo(cell);

        Assert.Equal("usage", cell.WidgetId);
        Assert.Equal("sensor:gpu.gpu-core.load", cell.Inputs["value"]);
        Assert.False(cell.Settings.ContainsKey("mode"));
    }

    [Fact]
    public void EveryKitBindsTheInputEverythingElseKeysOff()
    {
        foreach (var kit in Kits.All)
            Assert.True(kit.Inputs.ContainsKey("value"), $"{kit.Id} binds nothing to 'value'");
    }

    /// <summary>
    /// The reason a clock kit exists at all. The widget takes the time on one input and the
    /// date on another, so a cell built by binding "Time" to a readout gets the time and
    /// silently loses the date — and no list of addresses says so.
    /// </summary>
    [Fact]
    public void TheClockKitBindsTheDateAsWellAsTheTime()
    {
        var clock = Kits.All.First(k => k.Id == "clock");

        Assert.Equal("clock", clock.WidgetId);
        Assert.Equal("system:clock.time", clock.Inputs["value"]);
        Assert.Equal("system:clock.date", clock.Inputs["date"]);
    }

    /// <summary>
    /// The library's "Add a cell" resolves a kit by widget id, and applies it only when
    /// exactly one kit claims that widget. Two kits share <c>usage</c> — CPU and GPU — so
    /// that rule is what keeps adding a "Usage" widget from silently meaning "CPU".
    /// </summary>
    [Fact]
    public void OnlyUsageIsClaimedByMoreThanOneKit()
    {
        var ambiguous = Kits.All
            .GroupBy(k => k.WidgetId, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        Assert.Equal(["usage"], ambiguous);
    }

    /// <summary>
    /// The short summary is used where there is one line to spend, and is a prefix of the
    /// full text rather than a second string, so the two cannot drift apart.
    /// </summary>
    [Fact]
    public void TheShortSummaryIsAlwaysAPrefixOfTheLongOne()
    {
        foreach (var kit in Kits.All)
            Assert.StartsWith(kit.ShortSummary(), kit.Summary, StringComparison.Ordinal);
    }

    /// <summary>
    /// The reason the GPU kit exists, same as the clock's. "How much of the card is being
    /// used" is two questions — the cores and the memory — and a list of addresses does not
    /// say that <c>gpu-core.load</c> and <c>gpu-memory-used</c> are two halves of one
    /// answer, or that the second is meaningless without the capacity beside it.
    /// </summary>
    [Fact]
    public void TheGpuKitBindsVramAsWellAsCoreLoad()
    {
        var gpu = Kits.All.First(k => k.Id == "gpu");

        Assert.Equal("sensor:gpu.gpu-core.load", gpu.Inputs["value"]);
        Assert.Equal("sensor:gpu.gpu-memory-used.smalldata", gpu.Inputs["vram"]);
        Assert.Equal("sensor:gpu.gpu-memory-total.smalldata", gpu.Inputs["vramTotal"]);
    }

    /// <summary>
    /// LibreHardwareMonitor reports VRAM in megabytes — 2,388 for a card holding 2.3 GB in
    /// use — so a kit that binds those two addresses and says nothing about the unit gets a
    /// tile reading "2,388 / 16,303 GB".
    /// </summary>
    [Fact]
    public void TheGpuKitSaysVramArrivesInMegabytes()
    {
        var gpu = Kits.All.First(k => k.Id == "gpu");

        Assert.Equal("gb", gpu.Settings["vramUnit"]);
    }
}
