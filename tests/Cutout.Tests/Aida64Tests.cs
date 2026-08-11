using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Text;
using Cutout.Providers;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// The AIDA64 shared-memory reader.
///
/// The fixture below is <b>not</b> written from an understanding of the format — it is
/// FinalWire's own published example, transcribed from the figure in the AIDA64 Engineer
/// manual ("Shared Memory"), character for character including their spacing. That
/// distinction matters here: a fixture authored from a reading of the prose tests the parser
/// against that reading, passes, and proves nothing. This project has made that mistake
/// three times already (a STATIC window class that returned HTTRANSPARENT for every case
/// including the control, a CSP that blocked the attack script before it could run, and a
/// sandbox spike that stopped injecting its own payload).
///
/// What is still NOT covered: a live AIDA64 writing the section. It is not installed on the
/// development machine.
/// </summary>
public class Aida64ParserTests
{
    /// <summary>FinalWire's published example, verbatim.</summary>
    private const string VendorExample = """
        <temp><id>TMOBO</id><label>Motherboard</label><value>45</value></temp>
        <temp><id>TCPU</id><label>CPU</label><value>35</value></temp>
        <temp><id>TCC-1-1</id><label>CPU #1 / Core #1</label><value>58</value></temp>
        <temp><id>TCC-1-2</id><label>CPU #1 / Core #2</label><value>58</value></temp>
        <temp><id>TNB</id><label>North Bridge</label><value>62</value></temp>
        <temp><id>TGPU1</id><label>GPU</label><value>67</value></temp>
        <temp><id>THDD1</id><label>ST3320620AS</label><value>34</value></temp>
        <temp><id>THDD2</id><label>ST3320620AS</label><value>33</value></temp>
        <fan><id>FCPU</id><label>CPU</label><value>1430</value></fan>
        <fan><id>FSYS</id><label>System</label><value>1700</value></fan>
        <volt><id>VCPU</id><label>CPU Core</label><value>1.22</value></volt>
        <volt><id>VP5V</id><label>+5 V</label><value>5.00</value></volt>
        <volt><id>VP12V</id><label>+12 V</label><value>12.16</value></volt>
        <volt><id>VBAT</id><label>BAT Battery</label><value>3.20</value></volt>
        <volt><id>VDIMM</id><label>DIMM</label><value>1.94</value></volt>
        """;

    private static Dictionary<string, Aida64Provider.Entry> ParseVendorExample() =>
        Aida64Provider.Parse(VendorExample).ToDictionary(e => e.Path, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void The_vendors_own_example_yields_every_sensor_in_it()
    {
        var entries = ParseVendorExample();

        Assert.Equal(15, entries.Count);   // 8 temps + 2 fans + 5 volts
    }

    [Theory]
    [InlineData("temp.tcpu", "CPU", 35.0)]
    [InlineData("temp.tmobo", "Motherboard", 45.0)]
    [InlineData("temp.tgpu1", "GPU", 67.0)]
    [InlineData("fan.fcpu", "CPU", 1430.0)]
    [InlineData("volt.vcpu", "CPU Core", 1.22)]
    [InlineData("volt.vp12v", "+12 V", 12.16)]
    public void Addresses_labels_and_values_come_through(string path, string label, double value)
    {
        var entry = ParseVendorExample()[path];

        Assert.Equal(label, entry.Info.DisplayName);
        Assert.Equal(value, Assert.IsType<double>(entry.Value), 3);
    }

    [Fact]
    public void Ids_with_punctuation_become_stable_addresses()
    {
        // TCC-1-1 is per-core. The address has to survive being written into a user's
        // config file, so it is slugged rather than passed through raw.
        var entries = ParseVendorExample();

        Assert.True(entries.ContainsKey("temp.tcc-1-1"));
        Assert.Equal("CPU #1 / Core #1", entries["temp.tcc-1-1"].Info.DisplayName);
    }

    [Fact]
    public void Categories_carry_their_unit_and_kind()
    {
        var entries = ParseVendorExample();

        Assert.Equal(ValueKind.Temperature, entries["temp.tcpu"].Info.Kind);
        Assert.Equal("RPM", entries["fan.fcpu"].Info.Unit);
        Assert.Equal("V", entries["volt.vcpu"].Info.Unit);
    }

    [Fact]
    public void Decimals_parse_under_a_comma_decimal_culture()
    {
        // AIDA64 writes 1.22 regardless of the machine's locale. Parsing that under a
        // comma-decimal culture without InvariantCulture yields 122 -- a plausible-looking
        // number, which is the worst kind of wrong for a voltage.
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var entry = ParseVendorExample()["volt.vcpu"];

            Assert.Equal(1.22, Assert.IsType<double>(entry.Value), 3);
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    [Fact]
    public void A_category_the_documentation_never_showed_still_parses()
    {
        // The vendor figure shows temp, fan and volt only. Hard-coding that list would
        // silently drop power and current readings that the registry export proves exist,
        // and anything FinalWire adds later.
        var entries = Aida64Provider
            .Parse("<pwr><id>PCPUPKG</id><label>CPU Package</label><value>15.98</value></pwr>" +
                   "<curr><id>ICPU</id><label>CPU Current</label><value>9.55</value></curr>" +
                   "<quux><id>XNEW</id><label>Something New</label><value>7</value></quux>")
            .ToList();

        Assert.Equal(3, entries.Count);
        Assert.Contains(entries, e => e.Path == "pwr.pcpupkg" && e.Info.Kind == ValueKind.Watts);
        Assert.Contains(entries, e => e.Path == "curr.icpu");
        Assert.Contains(entries, e => e.Path == "quux.xnew");
    }

    [Fact]
    public void Entities_in_labels_are_decoded_without_double_decoding()
    {
        var entry = Aida64Provider
            .Parse("<temp><id>TX</id><label>A &amp;lt; B &amp; C</label><value>1</value></temp>")
            .Single();

        // &amp;lt; is a literal "&lt;", not a "<". Decoding &amp; last is what keeps that
        // true; doing it first turns the escaped entity into a real one.
        Assert.Equal("A &lt; B & C", entry.Info.DisplayName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not xml at all")]
    [InlineData("<temp><id>T</id><label>L</label></temp>")]              // no value
    [InlineData("<temp><id></id><label>L</label><value>1</value></temp>")] // no id
    [InlineData("<temp><id>T</id><label>L</label><value>1</value></fan>")] // mismatched close
    public void Malformed_input_yields_nothing_rather_than_throwing(string raw)
    {
        var exception = Record.Exception(() => Aida64Provider.Parse(raw).ToList());

        Assert.Null(exception);
        Assert.Empty(Aida64Provider.Parse(raw));
    }

    [Fact]
    public void A_non_numeric_value_is_kept_as_text_rather_than_dropped()
    {
        // The registry export shows SDATE and STIME, which are not numbers. A widget bound
        // to one should show the string, not a dash.
        var entry = Aida64Provider
            .Parse("<sys><id>SDATE</id><label>Date</label><value>9/23/2013</value></sys>")
            .Single();

        Assert.Equal("9/23/2013", entry.Value);
    }

    [Fact]
    public void A_duplicate_id_does_not_produce_a_duplicate_address()
    {
        var entries = Aida64Provider
            .Parse("<temp><id>TCPU</id><label>CPU</label><value>35</value></temp>" +
                   "<temp><id>TCPU</id><label>CPU again</label><value>99</value></temp>")
            .ToList();

        var entry = Assert.Single(entries);
        Assert.Equal(35.0, entry.Value);   // first wins; a dictionary insert would have thrown
    }

    [Fact]
    public void The_documented_section_names_are_the_ones_used()
    {
        // The tests below drive a section they own, so nothing else asserts that the real
        // names are right. FinalWire documents the block as available in both the local and
        // global namespace, under exactly this name.
        Assert.Equal(
            ["Global\\AIDA64_SensorValues", "AIDA64_SensorValues"],
            Aida64Provider.DefaultSectionNames);
    }
}

/// <summary>
/// The shared-memory half, driven through the real Win32 mapping APIs against a section
/// this test creates. It does not prove AIDA64 writes what the manual says — nothing here
/// can, without AIDA64 installed — but it does prove Cutout reads a section of that exact
/// documented shape correctly, which is the part that is this codebase's to get wrong.
/// </summary>
public class Aida64SharedMemoryTests : IDisposable
{
    private readonly string _section = $"CutoutTest_AIDA64_{Guid.NewGuid():n}";
    private MemoryMappedFile? _mmf;

    /// <summary>
    /// Writes the block the way FinalWire documents it: a null-terminated char*, in a
    /// buffer far larger than the content, with the tail left undefined. The junk after the
    /// NUL is deliberate — a reader that uses the section's capacity instead of stopping at
    /// the terminator picks it up, and this is what catches that.
    /// </summary>
    private void Publish(string content)
    {
        _mmf?.Dispose();
        _mmf = MemoryMappedFile.CreateNew(_section, 16 * 1024);

        using var view = _mmf.CreateViewAccessor();
        var bytes = Encoding.UTF8.GetBytes(content);
        view.WriteArray(0, bytes, 0, bytes.Length);
        view.Write(bytes.Length, (byte)0);

        var junk = Encoding.UTF8.GetBytes("<temp><id>GHOST</id><label>Stale</label><value>999</value></temp>");
        view.WriteArray(bytes.Length + 1, junk, 0, junk.Length);
    }

    private Aida64Provider Provider() => new(1000, [_section]);

    private static async Task<IReadOnlyDictionary<string, object?>> Poll(Aida64Provider p) =>
        await p.PollAsync(CancellationToken.None);

    public void Dispose() => _mmf?.Dispose();

    [Fact]
    public async Task With_no_section_at_all_the_reason_names_the_setting_to_turn_on()
    {
        // The control for every test below: if this reported values, they would prove
        // nothing about whether the section is actually being read.
        using var provider = Provider();

        Assert.Empty(await Poll(provider));

        var status = Assert.Single(provider.Describe());
        Assert.False(status.Available);
        Assert.Contains("Shared Memory", status.UnavailableReason);
        Assert.False(string.IsNullOrWhiteSpace(status.FixHint));
    }

    [Fact]
    public async Task A_published_section_is_read_through_the_real_mapping()
    {
        Publish("<temp><id>TCPU</id><label>CPU</label><value>42</value></temp>" +
                "<fan><id>FCPU</id><label>CPU Fan</label><value>1200</value></fan>");

        using var provider = Provider();
        var values = await Poll(provider);

        Assert.Equal(42.0, values["temp.tcpu"]);
        Assert.Equal(1200.0, values["fan.fcpu"]);
    }

    [Fact]
    public async Task Reading_stops_at_the_terminator()
    {
        Publish("<temp><id>TCPU</id><label>CPU</label><value>42</value></temp>");

        using var provider = Provider();
        var values = await Poll(provider);

        // Publish writes a decoy entry after the NUL. Reading to the section's capacity
        // instead of the terminator would surface it as a real sensor.
        Assert.False(values.ContainsKey("temp.ghost"), "read past the null terminator");
        Assert.Single(values);
    }

    [Fact]
    public async Task A_restarted_AIDA64_is_picked_up_rather_than_frozen()
    {
        // AIDA64 recreates its section on restart. Caching the mapping leaves a valid view
        // onto the old one, which never faults and never updates -- the panel would show
        // the numbers from the moment AIDA64 was last closed, forever, with nothing in the
        // log. This is the reason the provider re-opens on every poll.
        Publish("<temp><id>TCPU</id><label>CPU</label><value>42</value></temp>");

        using var provider = Provider();
        Assert.Equal(42.0, (await Poll(provider))["temp.tcpu"]);

        Publish("<temp><id>TCPU</id><label>CPU</label><value>77</value></temp>");

        Assert.Equal(77.0, (await Poll(provider))["temp.tcpu"]);
    }

    [Fact]
    public async Task Describe_reports_live_addresses_once_a_poll_has_succeeded()
    {
        Publish("<temp><id>TCPU</id><label>CPU</label><value>42</value></temp>");

        using var provider = Provider();
        await Poll(provider);

        var info = Assert.Single(provider.Describe());
        Assert.True(info.Available);
        Assert.Equal("temp.tcpu", info.Address);
        Assert.Equal(ValueKind.Temperature, info.Kind);
    }

    [Fact]
    public async Task When_AIDA64_goes_away_its_values_are_marked_stale()
    {
        // The bug this prevents: the provider reports absence by returning nothing rather
        // than throwing, so the hub never enters backoff and nothing is marked stale --
        // and every widget bound to aida64:* goes on showing its last reading as if live.
        // A frozen temperature presented as current is worse than a blank one.
        Publish("<temp><id>TCPU</id><label>CPU</label><value>42</value></temp>" +
                "<fan><id>FCPU</id><label>CPU Fan</label><value>1200</value></fan>");

        using var provider = Provider();
        await Poll(provider);
        Assert.Empty(provider.StalePaths);

        _mmf!.Dispose();   // AIDA64 exits
        _mmf = null;

        await Poll(provider);

        Assert.Equal(["fan.fcpu", "temp.tcpu"], provider.StalePaths.OrderBy(p => p).ToArray());
    }

    [Fact]
    public async Task A_sensor_that_disappears_while_AIDA64_runs_is_stale_too()
    {
        // A card pulled, or a sensor removed from AIDA64's layout. The provider looks
        // perfectly healthy, so nothing else would notice.
        Publish("<temp><id>TCPU</id><label>CPU</label><value>42</value></temp>" +
                "<temp><id>TGPU1</id><label>GPU</label><value>60</value></temp>");

        using var provider = Provider();
        await Poll(provider);

        Publish("<temp><id>TCPU</id><label>CPU</label><value>43</value></temp>");
        await Poll(provider);

        Assert.Equal(["temp.tgpu1"], provider.StalePaths.ToArray());
    }

    [Fact]
    public async Task Coming_back_clears_staleness()
    {
        Publish("<temp><id>TCPU</id><label>CPU</label><value>42</value></temp>");
        using var provider = Provider();
        await Poll(provider);

        _mmf!.Dispose();
        _mmf = null;
        await Poll(provider);
        Assert.NotEmpty(provider.StalePaths);

        Publish("<temp><id>TCPU</id><label>CPU</label><value>50</value></temp>");
        await Poll(provider);

        Assert.Empty(provider.StalePaths);
    }

    [Fact]
    public async Task The_catalog_announces_itself_when_AIDA64_appears_and_when_it_leaves()
    {
        // The address catalog is built once and cached. Without this signal an AIDA64
        // started after Cutout would publish sensors that never appeared in Settings and
        // never filled in a widget's label or unit.
        using var provider = Provider();
        var changes = 0;
        provider.CatalogChanged += (_, _) => changes++;

        await Poll(provider);                       // nothing there yet
        Assert.Equal(0, changes);

        Publish("<temp><id>TCPU</id><label>CPU</label><value>42</value></temp>");
        await Poll(provider);
        Assert.Equal(1, changes);                   // appeared

        await Poll(provider);
        Assert.Equal(1, changes);                   // unchanged set does not re-announce

        _mmf!.Dispose();
        _mmf = null;
        await Poll(provider);
        Assert.Equal(2, changes);                   // left

        await Poll(provider);
        Assert.Equal(2, changes);                   // still gone, still quiet
    }

    [Fact]
    public async Task When_AIDA64_leaves_its_addresses_stay_described_with_the_real_reason()
    {
        // Dropping them made a widget bound to aida64:temp.tcpu report "nothing on this
        // machine provides this" — true, but the specific answer is "AIDA64 is not
        // running", and the provider has it. Same treatment the sensor provider gives
        // ring0 addresses it cannot read.
        Publish("<temp><id>TCPU</id><label>CPU</label><value>42</value></temp>");

        using var provider = Provider();
        await Poll(provider);

        _mmf!.Dispose();
        _mmf = null;
        await Poll(provider);

        var info = Assert.Single(provider.Describe());
        Assert.Equal("temp.tcpu", info.Address);
        Assert.False(info.Available);
        Assert.Contains("Shared Memory", info.UnavailableReason);
        Assert.False(string.IsNullOrWhiteSpace(info.FixHint));
    }

    [Fact]
    public async Task Leaving_is_announced_once_no_matter_how_long_it_stays_away()
    {
        // The list stays non-empty after AIDA64 goes, so a "was it non-empty" check would
        // re-announce the same change on every poll — once a second, forever, each one
        // dropping the catalog and triggering a hardware walk.
        Publish("<temp><id>TCPU</id><label>CPU</label><value>42</value></temp>");

        using var provider = Provider();
        var changes = 0;
        await Poll(provider);
        provider.CatalogChanged += (_, _) => changes++;

        _mmf!.Dispose();
        _mmf = null;

        await Poll(provider);
        await Poll(provider);
        await Poll(provider);

        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task Coming_back_is_announced_even_though_the_address_set_is_unchanged()
    {
        // The previous poll left exactly these addresses in place, marked unavailable, so
        // comparing only the address set would see no change — and the catalog would go on
        // advertising them as unreadable after they started reading again.
        Publish("<temp><id>TCPU</id><label>CPU</label><value>42</value></temp>");

        using var provider = Provider();
        await Poll(provider);

        _mmf!.Dispose();
        _mmf = null;
        await Poll(provider);

        var changes = 0;
        provider.CatalogChanged += (_, _) => changes++;

        Publish("<temp><id>TCPU</id><label>CPU</label><value>42</value></temp>");
        await Poll(provider);

        Assert.Equal(1, changes);
        Assert.True(Assert.Single(provider.Describe()).Available);
    }

    [Fact]
    public async Task An_empty_block_is_reported_as_empty_rather_than_missing()
    {
        // AIDA64 running with monitoring stopped publishes a section with nothing in it.
        // "AIDA64 is not running" would be the wrong thing to tell that user.
        Publish("");

        using var provider = Provider();
        await Poll(provider);

        var status = Assert.Single(provider.Describe());
        Assert.False(status.Available);
        Assert.Contains("empty", status.UnavailableReason, StringComparison.OrdinalIgnoreCase);
    }
}
