using Cutout.Config;
using Cutout.Display;
using Cutout.Widgets;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// Display modes are the only thing in Monitorly that changes the machine rather than
/// reporting on it, so what a <c>display:</c> binding can name — and what it cannot — is
/// worth pinning down.
///
/// Nothing here talks to a monitor. The DDC/CI calls need real hardware and would make the
/// suite depend on which displays the build agent has; what is testable without one is the
/// grammar, the code parsing, and the rule that a mode's identity comes from its writes.
/// </summary>
public class DisplayModeTests
{
    private static ActionBinding? Parse(string value)
    {
        ActionBinding.TryParse(value, out var binding, out _);
        return binding;
    }

    [Theory]
    [InlineData("display:tarkov", "tarkov")]
    [InlineData("display:daily", "daily")]
    [InlineData("  display:night-mode  ", "night-mode")]
    [InlineData("DISPLAY:Tarkov", "Tarkov")]
    public void Display_bindings_carry_the_mode_name(string text, string expected)
    {
        var binding = Parse(text);

        Assert.NotNull(binding);
        Assert.Equal(ActionBindingKind.Display, binding!.Kind);
        Assert.Equal(expected, binding.Target);
    }

    [Fact]
    public void A_display_binding_naming_no_mode_is_refused()
    {
        Assert.False(ActionBinding.TryParse("display:", out _, out var error));
        Assert.Contains("names no mode", error);
    }

    /// <summary>
    /// The name is a key into the user's own config, never a path, a command or a URL.
    /// Keeping the character set closed means a mode name cannot grow into any of those
    /// later without this test failing first.
    /// </summary>
    [Theory]
    [InlineData("display:../../etc/passwd")]
    [InlineData("display:tarkov; shutdown /s")]
    [InlineData("display:mode name")]
    [InlineData("display:C:\\windows\\system32")]
    public void Display_names_are_a_closed_character_set(string attempt)
    {
        Assert.False(ActionBinding.TryParse(attempt, out _, out _), $"'{attempt}' should not parse");
    }

    /// <summary>
    /// The parser deliberately accepts a name with no matching mode.
    ///
    /// <see cref="ActionBinding.TryParse"/> is shared by the config validator and the
    /// dispatcher, and the contract is that neither can refuse what the other accepted.
    /// Mode definitions and the bindings that name them are edited independently, so
    /// checking config here would break that symmetry the moment a mode was renamed. The
    /// dispatcher reports the missing mode to the user instead.
    /// </summary>
    [Fact]
    public void A_name_with_no_configured_mode_still_parses()
    {
        var binding = Parse("display:not-configured-anywhere");

        Assert.NotNull(binding);
        Assert.Equal(ActionBindingKind.Display, binding!.Kind);
    }

    [Theory]
    [InlineData("0xDC", 0xDC)]
    [InlineData("0xdc", 0xDC)]
    [InlineData("DC", 0xDC)]
    [InlineData("E5", 0xE5)]
    [InlineData("10", 0x10)]
    [InlineData("220", 220)]
    public void Vcp_codes_parse_the_way_monitor_documentation_writes_them(string text, int expected)
    {
        Assert.True(MonitorControl.TryParseCode(text, out var code));
        Assert.Equal(expected, code);
    }

    [Theory]
    [InlineData("0x1DC")]
    [InlineData("256")]
    [InlineData("")]
    [InlineData("brightness")]
    public void A_value_that_is_not_a_single_byte_is_not_a_vcp_code(string text)
    {
        Assert.False(MonitorControl.TryParseCode(text, out _));
    }

    /// <summary>
    /// A mode with nothing in it is refused rather than reported as applied. A cell bound
    /// to an empty mode is a button that does nothing, and it should say so.
    /// </summary>
    [Fact]
    public void An_empty_mode_does_not_claim_to_have_been_applied()
    {
        var outcome = MonitorControl.Apply("empty", new DisplayMode());

        Assert.False(outcome.Applied);
        Assert.Contains("does nothing", outcome.Reason);
    }

    [Fact]
    public void A_mode_whose_code_is_not_a_code_is_refused_before_anything_is_written()
    {
        var mode = new DisplayMode { Writes = { ["brightness"] = 100 } };

        var outcome = MonitorControl.Apply("typo", mode);

        Assert.False(outcome.Applied);
        Assert.Contains("not a VCP code", outcome.Reason);
    }

    [Fact]
    public void A_value_too_large_for_a_vcp_write_is_refused()
    {
        var mode = new DisplayMode { Writes = { ["0x10"] = 70000 } };

        var outcome = MonitorControl.Apply("silly", mode);

        Assert.False(outcome.Applied);
        Assert.Contains("out of range", outcome.Reason);
    }

    /// <summary>
    /// Config carries no display modes unless somebody wrote one. This is the property
    /// that keeps a feature which changes the user's monitor from arriving switched on.
    /// </summary>
    [Fact]
    public void A_fresh_config_has_no_display_modes()
    {
        Assert.Empty(new CutoutConfig().DisplayModes);
        Assert.Empty(DefaultConfig.Create().DisplayModes);
    }

    /// <summary>
    /// Mode names are matched the way the rest of config matches names, so a binding
    /// written "display:Tarkov" finds a mode stored as "tarkov".
    /// </summary>
    [Fact]
    public void Mode_lookup_ignores_case()
    {
        var config = new CutoutConfig();
        config.DisplayModes["tarkov"] = new DisplayMode { Writes = { ["0xDC"] = 7 } };

        Assert.True(config.DisplayModes.ContainsKey("TARKOV"));
    }
}
