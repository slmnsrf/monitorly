using Cutout.Widgets;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// The action binding grammar is the last gate between a widget's JavaScript and the
/// operating system. The gesture token proves a real click happened; this decides what that
/// click is allowed to cause. Everything it accepts, a widget can eventually reach.
/// </summary>
public class ActionBindingTests
{
    private static ActionBinding? Parse(string value)
    {
        ActionBinding.TryParse(value, out var binding, out _);
        return binding;
    }

    [Theory]
    [InlineData("https://grafana.local/d/abc")]
    [InlineData("http://192.168.1.10:3000/status")]
    public void Http_and_https_urls_bind(string url)
    {
        var binding = Parse(url);

        Assert.NotNull(binding);
        Assert.Equal(ActionBindingKind.OpenUrl, binding!.Kind);
    }

    /// <summary>
    /// Every one of these is a documented escalation route, not a hypothetical. file: and
    /// UNC paths launch executables through Explorer; ms-msdt: and search-ms: were the
    /// vehicles for Follina and its relatives; javascript: and vbscript: execute directly.
    /// An "open a link" feature that accepts arbitrary schemes is an arbitrary
    /// protocol-handler primitive, so this list must fail closed rather than filter.
    /// </summary>
    [Theory]
    [InlineData(@"file:///C:/Windows/System32/cmd.exe")]
    [InlineData(@"\\evil.example.com\share\payload.exe")]
    [InlineData("ms-msdt:/id PCWDiagnostic")]
    [InlineData("search-ms:query=x&crumb=location:\\\\evil\\share")]
    [InlineData("javascript:alert(1)")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("ftp://example.com/payload")]
    [InlineData("mailto:someone@example.com")]
    public void Every_other_scheme_is_refused(string value)
    {
        Assert.False(ActionBinding.TryParse(value, out var binding, out var error));
        Assert.Null(binding);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Built_in_verbs_bind_and_are_matched_exactly()
    {
        var binding = Parse("cutout:next-template");

        Assert.NotNull(binding);
        Assert.Equal(ActionBindingKind.Builtin, binding!.Kind);
        Assert.Equal("cutout:next-template", binding.Target);
    }

    [Fact]
    public void An_invented_built_in_is_refused_rather_than_ignored()
    {
        // The failure this prevents is silent: a typo like cutout:setting would otherwise
        // parse as "some cutout verb" and then find no handler at fire time.
        Assert.False(ActionBinding.TryParse("cutout:rm-rf", out _, out var error));
        Assert.Contains("not a built-in action", error);
    }

    [Fact]
    public void The_error_names_the_known_verbs_so_a_typo_is_self_correcting()
    {
        ActionBinding.TryParse("cutout:setting", out _, out var error);

        Assert.Contains("cutout:settings", error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a url at all")]
    [InlineData("C:\\Windows\\System32\\cmd.exe")]
    public void Anything_unparseable_is_refused(string value) =>
        Assert.False(ActionBinding.TryParse(value, out _, out _));

    [Fact]
    public void Only_shell_reaches_a_process_launch()
    {
        // shell: now binds, because the per-item review UI it was waiting on exists
        // (PLAN section 2) -- and binding is still not permission to run: see
        // ApprovalStoreTests. What must stay closed is every *other* spelling. Each of
        // these looks like it ought to work and would be an easy thing to add without
        // noticing it bypasses the approval gate, so this fails the moment one does.
        foreach (var attempt in new[]
                 {
                     "cmd:/c calc",
                     "script:return 1",
                     "powershell:Get-Process",
                     "pwsh:Get-Process",
                     "python:import os",
                     "exec:calc.exe",
                     "run:calc.exe",
                     "cutout:shell",
                 })
        {
            Assert.False(ActionBinding.TryParse(attempt, out _, out _),
                $"'{attempt}' must not bind: it would reach code execution without going " +
                "through the approval gate that only ActionBindingKind.Shell is subject to.");
        }
    }

    [Fact]
    public void Whitespace_around_a_binding_is_tolerated()
    {
        var binding = Parse("  https://example.com/status  ");

        Assert.NotNull(binding);
        Assert.Equal(ActionBindingKind.OpenUrl, binding!.Kind);
    }
}
