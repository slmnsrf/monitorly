using System.Diagnostics;
using Cutout.Diagnostics;

namespace Cutout.Widgets;

/// <summary>What happened when a widget asked for a bound command to run.</summary>
public sealed record CommandOutcome(bool Ran, string Reason, Process? Process = null);

/// <summary>
/// The one place a widget's request can turn into a running process.
///
/// <para>Deliberately separated from <c>AppHost</c> so it can be driven directly by tests.
/// This is the highest-consequence decision in the application — everything else a widget
/// can do is confined to a sandboxed frame — and a gate that has never been observed
/// refusing anything is not a gate anybody should trust. The approval store's own tests
/// prove its properties; these prove that the properties are actually consulted before
/// <c>cmd.exe</c> starts.</para>
/// </summary>
public static class CommandRunner
{
    /// <summary>
    /// Runs a command binding if, and only if, the user approved this exact command for
    /// this exact panel, widget and action.
    /// </summary>
    public static CommandOutcome Run(
        ApprovalStore approvals,
        string panelId, string instanceId, string actionId, string command)
    {
        var id = ApprovalStore.IdFor(panelId, instanceId, actionId, command);

        if (!approvals.IsApproved(id))
        {
            var reason =
                $"'{actionId}' is bound to a command that has not been approved. Refused. " +
                $"Approve it in Settings > Commands: {ApprovalStore.Summarise(command)}";

            Log.Warn($"[{panelId}] widget '{instanceId}': {reason}");
            return new CommandOutcome(false, reason);
        }

        try
        {
            // cmd /c, because a binding is a command line and pipes, redirection and
            // built-ins are the reason to choose shell over a URL. Never elevated: the UI
            // host runs asInvoker and always will (ADR 0002), so an approved command has
            // exactly the user's own rights and no more.
            var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c {command}")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            });

            Log.Info($"[{panelId}] ran approved command for '{actionId}'.");
            return new CommandOutcome(true, "started", process);
        }
        catch (Exception ex)
        {
            Log.Error($"Command for '{actionId}' failed to start.", ex);
            return new CommandOutcome(false, $"failed to start: {ex.Message}");
        }
    }
}
