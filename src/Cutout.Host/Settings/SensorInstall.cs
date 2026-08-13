using System.Diagnostics;
using System.IO;
using Cutout.Diagnostics;

namespace Cutout.Settings;

/// <summary>What happened when the user asked for the sensor service.</summary>
public enum SensorInstallOutcome
{
    Installed,
    Declined,
    Missing,
    Failed
}

/// <summary>
/// Installing the optional sensor service from inside the app, with one prompt.
///
/// The elevation this needs is real and unavoidable — registering a Windows service always
/// requires it — but it was being charged to the user as an errand rather than a prompt:
/// open an elevated PowerShell, find the install folder, and type a path that the banner
/// printed wrongly for every distribution the app ships. That is a development task standing
/// between an ordinary user and their CPU temperature.
///
/// So the app asks Windows for the rights instead. UAC is a far better place to make this
/// decision than a paragraph of instructions: it says which binary is asking, it is the
/// dialog people already know means "this needs administrator", and declining it is one
/// click rather than an abandoned terminal.
///
/// The elevated process is the <b>service's</b> binary, never this one. Monitorly renders
/// HTML and JavaScript that the user or a widget author wrote, and no path through this app
/// may end with that code holding administrator rights.
/// </summary>
public static class SensorInstall
{
    /// <summary>
    /// Where the service binary is, which is beside this one in every distribution — the
    /// MSI puts both in Program Files and the portable zip is one folder.
    ///
    /// From <see cref="AppContext.BaseDirectory"/> rather than from a relative path, which
    /// is the whole point: the old instructions were relative to a working directory the
    /// user happened to be standing in, so they were wrong on every machine except one.
    /// </summary>
    public static string ServicePath =>
        Path.Combine(AppContext.BaseDirectory, "Cutout.SensorService.exe");

    public static bool ServicePresent => File.Exists(ServicePath);

    /// <summary>
    /// The command a user can run themselves, correct for this machine and ready to paste.
    ///
    /// Still offered, because UAC can be disabled by policy, because some people would
    /// rather see what they are about to run, and because a copyable command is the only
    /// form of these instructions that survives being pasted into a support thread. Quoted
    /// unconditionally: "C:\Program Files\Cutout" contains a space, which is where the old
    /// unquoted instructions failed even when the path happened to be right.
    /// </summary>
    public static string ManualCommand => $"& \"{ServicePath}\" --register";

    /// <summary>
    /// Asks for elevation and registers the service. Returns once it has finished, so the
    /// caller can re-read the state rather than guess at it.
    /// </summary>
    public static async Task<SensorInstallOutcome> RegisterAsync() => await RunAsync("--register");

    public static async Task<SensorInstallOutcome> UnregisterAsync() => await RunAsync("--unregister");

    private static async Task<SensorInstallOutcome> RunAsync(string verb)
    {
        if (!ServicePresent)
        {
            Log.Warn($"Sensor service binary not found at {ServicePath}.");
            return SensorInstallOutcome.Missing;
        }

        var start = new ProcessStartInfo
        {
            FileName = ServicePath,
            Arguments = verb,

            // Both are required together. "runas" is what raises the UAC prompt, and it only
            // works with UseShellExecute — which in turn means output cannot be redirected,
            // so the window style is the only thing keeping a console from flashing up over
            // whatever the user is doing.
            Verb = "runas",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        try
        {
            using var process = Process.Start(start);
            if (process is null) return SensorInstallOutcome.Failed;

            // Awaited rather than fired and forgotten. The banner refreshes itself from the
            // service's state the moment this returns, and refreshing before the service
            // exists would show the user the failure they just fixed.
            await process.WaitForExitAsync();

            if (process.ExitCode == 0)
            {
                Log.Info($"Sensor service {verb} completed.");
                return SensorInstallOutcome.Installed;
            }

            Log.Warn($"Sensor service {verb} exited with {process.ExitCode}.");
            return SensorInstallOutcome.Failed;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // ERROR_CANCELLED: the user said no at the UAC prompt. An ordinary answer to a
            // question, not a fault, and it must not be reported as one.
            Log.Info("The user declined elevation for the sensor service.");
            return SensorInstallOutcome.Declined;
        }
        catch (Exception ex)
        {
            Log.Error($"Sensor service {verb} failed to launch", ex);
            return SensorInstallOutcome.Failed;
        }
    }
}
