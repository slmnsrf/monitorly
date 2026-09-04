using Cutout.Diagnostics;

namespace Cutout.Widgets;

/// <summary>What a bound action does when it fires.</summary>
public enum ActionBindingKind
{
    /// <summary>Open an http/https URL in the user's default browser.</summary>
    OpenUrl,

    /// <summary>Run one of the host's own built-in verbs.</summary>
    Builtin,

    /// <summary>
    /// Run a command line. Never runs without a per-item approval recorded in
    /// <see cref="ApprovalStore"/>; parsing one is not permission to execute it.
    /// </summary>
    Shell,

    /// <summary>
    /// Apply one of the user's named display modes, by name.
    ///
    /// A separate kind rather than a <see cref="Shell"/> binding to a helper, because the
    /// blast radius is the point. A <c>display:</c> binding can do exactly one thing —
    /// look up a name in the user's own <c>displayModes</c> and write the monitor settings
    /// found there — so it needs no approval ceremony, and reading this enum still tells
    /// you everything a widget can cause.
    /// </summary>
    Display,
}

/// <summary>
/// A parsed <c>actions</c> entry from a widget instance's config.
///
/// The grammar is deliberately closed. Everything a widget can cause to happen has to be
/// spelled here, so reading this type is enough to know the full blast radius of a widget
/// invoking an action — which is the only way that blast radius stays reviewable.
///
/// <para><b>Shell commands (PLAN §2).</b> Supported, and inert until approved. Parsing a
/// <c>shell:</c> binding is not permission to run it: dispatch requires a matching entry in
/// <see cref="ApprovalStore"/>, recorded by the user against that exact command in that
/// exact place. Config is a file people copy from the internet, so a binding nobody
/// consciously agreed to must never execute — and editing an approved command revokes its
/// approval rather than inheriting it. Approval is granted in Settings → Commands, which
/// shows the command in full.</para>
///
/// <para><b>URL constraint (PLAN D3).</b> http and https only. <c>file:</c> and UNC paths
/// open Explorer or run executables; custom protocol handlers — <c>ms-msdt:</c>,
/// <c>search-ms:</c>, <c>javascript:</c> — turn an "open a link" feature into an
/// arbitrary-protocol-handler primitive, which is how several real Office and Windows
/// exploits worked.</para>
/// </summary>
public sealed record ActionBinding(ActionBindingKind Kind, string Target)
{
    /// <summary>The verbs a binding may name. Anything else is a config error.</summary>
    public static readonly string[] Builtins =
    [
        "cutout:settings",       // open the settings window
        "cutout:next-template",  // cycle this panel's template
        "cutout:hide-widget",    // remove the invoking widget from the panel
        "cutout:reload",         // re-read config from disk
        "cutout:pause",          // toggle the paused state
    ];

    /// <summary>
    /// Parses a binding, or explains in one sentence why it is not one.
    ///
    /// Fail-closed and shared by the validator and the dispatcher, so a binding the config
    /// UI accepted can never be rejected at fire time or -- much worse -- the reverse.
    /// </summary>
    public static bool TryParse(string? value, out ActionBinding? binding, out string? error)
    {
        binding = null;
        error = null;

        if (string.IsNullOrWhiteSpace(value))
        {
            error = "the binding is empty";
            return false;
        }

        var trimmed = value.Trim();

        // Checked before the generic URI parse, because "shell:" is a real Windows shell
        // protocol ("shell:Startup") and Uri would happily accept it as an absolute URI.
        if (trimmed.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            var command = trimmed[6..].Trim();
            if (command.Length == 0)
            {
                error = "the shell binding has no command";
                return false;
            }

            binding = new ActionBinding(ActionBindingKind.Shell, command);
            return true;
        }

        if (trimmed.StartsWith("display:", StringComparison.OrdinalIgnoreCase))
        {
            var name = trimmed[8..].Trim();

            if (name.Length == 0)
            {
                error = "the display binding names no mode";
                return false;
            }

            // Shape only. Whether a mode by this name exists is deliberately NOT checked
            // here: this parser is shared by the config validator and the dispatcher, and
            // the contract that a binding accepted by one is never refused by the other is
            // what keeps a bound action from failing at click time for reasons the settings
            // UI never showed. Mode definitions can be edited and deleted independently of
            // the bindings that name them, so validating against them here would break that
            // symmetry the moment somebody renamed a mode. A name with no mode is reported
            // loudly at dispatch instead, where it can say so to the user.
            if (!name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            {
                error = $"'{name}' is not a display mode name; use letters, digits, - and _";
                return false;
            }

            binding = new ActionBinding(ActionBindingKind.Display, name);
            return true;
        }

        if (trimmed.StartsWith("cutout:", StringComparison.OrdinalIgnoreCase))
        {
            var match = Builtins.FirstOrDefault(b =>
                string.Equals(b, trimmed, StringComparison.OrdinalIgnoreCase));

            if (match is null)
            {
                error = $"'{trimmed}' is not a built-in action. Known: {string.Join(", ", Builtins)}";
                return false;
            }

            binding = new ActionBinding(ActionBindingKind.Builtin, match);
            return true;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            error = $"'{trimmed}' is neither a built-in action nor an absolute URL";
            return false;
        }

        if (uri.Scheme is not ("http" or "https"))
        {
            error = $"scheme '{uri.Scheme}' is not allowed; only http and https URLs can be bound";
            return false;
        }

        // A UNC authority survives Uri parsing as an http host in some spellings; the
        // scheme check above already covers file:, and this catches the rest.
        if (uri.IsUnc || uri.IsFile)
        {
            error = $"'{trimmed}' resolves to a local or network path, which cannot be bound";
            return false;
        }

        binding = new ActionBinding(ActionBindingKind.OpenUrl, uri.AbsoluteUri);
        return true;
    }

    /// <summary>Parses without an error message, for the dispatch path.</summary>
    public static ActionBinding? Parse(string? value)
    {
        if (TryParse(value, out var binding, out var error)) return binding;
        Log.Warn($"Action binding refused: {error}");
        return null;
    }
}
