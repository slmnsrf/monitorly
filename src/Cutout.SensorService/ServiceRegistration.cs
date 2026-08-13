using System.Diagnostics;
using System.Security.Principal;

namespace Cutout.SensorService;

/// <summary>
/// Registers and removes the sensor service, from the service's own binary.
///
/// This used to live only in <c>tools/Install-SensorService.ps1</c>, which meant the only
/// way to get CPU package temperature was to find a PowerShell prompt, elevate it, work out
/// where the app had been installed, and type a path. The banner in Settings told people to
/// do exactly that and got the path wrong for both distributions — the publish script copies
/// the script to the install root, so the <c>tools\</c> it named does not exist on any
/// installed machine. A command that is wrong on every PC is not an instruction.
///
/// It lives on the <b>service</b> binary rather than on the UI's, deliberately. Putting a
/// <c>--register</c> verb on Cutout.exe would mean the process that renders user-authored
/// HTML and JavaScript has a supported way to run elevated, which is the one thing the whole
/// two-process design exists to prevent (ADR 0002). It would also have to be threaded past
/// the single-instance mutex, and would start a whole WPF application to make four service
/// control calls. This binary already runs as LocalSystem by design, starts in milliseconds,
/// and has no UI to be confused about.
/// </summary>
public static class ServiceRegistration
{
    public const string ServiceName = "CutoutSensors";
    private const string DisplayName = "Cutout Sensors";

    private const string Description =
        "Provides kernel-level hardware sensor readings (CPU package temperature, " +
        "motherboard fans) to Monitorly. Monitorly's user interface runs unelevated and " +
        "cannot read these itself.";

    /// <summary>
    /// The service's security descriptor, and the reason demand-start works without a UAC
    /// prompt every single time.
    ///
    /// Grants Interactive Users:
    ///   CC SERVICE_QUERY_CONFIG   LC SERVICE_QUERY_STATUS   SW SERVICE_ENUMERATE_DEPENDENTS
    ///   RP SERVICE_START          WP SERVICE_STOP           LO SERVICE_INTERROGATE
    ///   RC READ_CONTROL
    ///
    /// Stop is granted, after initially being withheld. The reasoning for withholding it was
    /// "do not let a user stop it out from under another session", which does not survive
    /// contact with reality: this is a single-user desktop utility, a user who can start a
    /// service should be able to stop it, and the service holds a kernel driver handle that
    /// contends a global ISA-bus mutex with other monitoring tools — so being unable to stop
    /// it is a real problem rather than a theoretical one. It also made the app impossible to
    /// update without elevation, because the running service locks its own binary.
    ///
    /// Still NOT granted: DT (SERVICE_PAUSE_CONTINUE), and WD/WO (change DACL/owner). Being
    /// able to rewrite the service's permissions would make every restriction above advisory.
    /// </summary>
    public const string Sddl =
        "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)" +           // LocalSystem: full
        "(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)" +     // Administrators: full, including delete
        "(A;;CCLCSWRPWPLORC;;;IU)" +                 // Interactive users: query, start, stop
        "(A;;CCLCSWLOCRRC;;;SU)" +                   // Service accounts: query only
        "S:(AU;FA;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;WD)"; // audit failures

    public static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>
    /// Handles <c>--register</c> / <c>--unregister</c> if present. Returns the process exit
    /// code, or null when the arguments are not ours and the service should start normally.
    /// </summary>
    public static int? Run(string[] args)
    {
        var verb = args.FirstOrDefault(a =>
            a.Equals("--register", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--unregister", StringComparison.OrdinalIgnoreCase));

        if (verb is null) return null;

        if (!IsElevated())
        {
            Console.Error.WriteLine(
                "This needs administrator rights: registering a Windows service always does. " +
                "That is exactly why Monitorly's own interface never asks for them.");
            return 5;   // ERROR_ACCESS_DENIED
        }

        try
        {
            return verb.Equals("--unregister", StringComparison.OrdinalIgnoreCase)
                ? Unregister()
                : Register();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static int Register()
    {
        // The binary that is running, whatever it is called and wherever it was installed.
        // This is what makes the operation PC-agnostic: there is no path to type, no working
        // directory to be standing in, and no way to point the service at the wrong copy.
        var exe = Environment.ProcessPath
            ?? throw new InvalidOperationException("Could not determine this executable's path.");

        // Replaced rather than reconfigured when it already exists, so the binary path is
        // refreshed. An install that moved would otherwise leave a service pointing at a
        // folder that is no longer there, and it would fail to start with nothing to say why.
        if (Exists()) Unregister();

        // start= demand, not auto. The panel starts the service when a user actually binds a
        // ring0 sensor; a SYSTEM process polling SMBus around the clock for a UI that may not
        // be running is a defect, not a feature.
        //
        // The binary path is quoted *inside* the argument as well as around it. The outer
        // quotes are consumed by sc.exe's own argument parsing, so passing them alone stores
        // an unquoted ImagePath — and "C:\Program Files\..." unquoted is the textbook
        // unquoted-service-path finding, on a LocalSystem service. The PowerShell script this
        // replaced embedded literal quotes deliberately; porting it lost them.
        Sc($"create {ServiceName} binPath= \"\\\"{exe}\\\"\" DisplayName= \"{DisplayName}\" " +
           "start= demand obj= LocalSystem");

        Sc($"description {ServiceName} \"{Description}\"");

        // Restart twice with backoff, then stop trying. LibreHardwareMonitorLib can wedge
        // inside SuperIO or SMBus reads; an infinite restart loop against wedged hardware
        // helps nobody.
        Sc($"failure {ServiceName} reset= 300 actions= restart/5000/restart/30000/none/0");

        Sc($"sdset {ServiceName} {Sddl}");

        // Started here, and this matters more than it looks. The app asks the SCM to start
        // the service once per session and remembers that it tried; an install that finished
        // with the service merely *registered* left the running app never asking again, so
        // the readings stayed missing until the next restart and the install appeared to have
        // done nothing at all.
        Sc($"start {ServiceName}", tolerateFailure: true);

        Console.WriteLine($"Registered '{ServiceName}' (demand-start, LocalSystem).");
        Console.WriteLine("Monitorly can now start it without prompting for elevation again.");

        if (!PawnIoPresent())
        {
            Console.WriteLine();
            Console.WriteLine("PawnIO is NOT installed. The service will run, but CPU package");
            Console.WriteLine("temperature and motherboard fan RPM stay unavailable until it is.");
            Console.WriteLine("Install version 2.2.0 or newer from https://pawnio.eu");
        }

        return 0;
    }

    private static int Unregister()
    {
        if (!Exists())
        {
            Console.WriteLine($"'{ServiceName}' is not registered. Nothing to do.");
            return 0;
        }

        Sc($"stop {ServiceName}", tolerateFailure: true);

        // sc stop only posts the stop control and returns; the service is still running, or
        // STOP_PENDING, when it comes back. Deleting one in that state succeeds but only
        // marks it delete-pending, and the sc create that follows a re-register then fails
        // with 1072, ERROR_SERVICE_MARKED_FOR_DELETE.
        //
        // Which is the path the banner sends people down: "the service is installed but not
        // responding" is a *running* process, and the button offered to re-register it. On a
        // clean machine — service absent — none of this happens, so the button tests fine
        // and fails exactly for the users it was meant to rescue. The script this replaced
        // waited (WaitForStatus 20s, then two more seconds); porting it dropped the wait.
        WaitForStopped(TimeSpan.FromSeconds(20));

        Sc($"delete {ServiceName}");

        Console.WriteLine($"Removed '{ServiceName}'.");
        Console.WriteLine();
        Console.WriteLine("PawnIO was deliberately NOT removed. It is a shared kernel driver");
        Console.WriteLine("that LibreHardwareMonitor, FanControl and other tools also depend on.");
        return 0;
    }

    private static bool Exists() => Sc($"query {ServiceName}", tolerateFailure: true) == 0;

    /// <summary>
    /// Polls until the service has actually stopped, or the wait runs out.
    ///
    /// Running out is not an error here. The caller is about to delete the service anyway,
    /// and a service wedged inside a hardware read — which is the failure this whole path
    /// exists to recover from — may genuinely never reach STOPPED. Deleting a wedged service
    /// still works; it just takes effect when its process finally exits.
    /// </summary>
    private static void WaitForStopped(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;

        while (DateTime.UtcNow < deadline)
        {
            if (QueryState() is null or "STOPPED") return;
            Thread.Sleep(250);
        }

        Console.WriteLine($"'{ServiceName}' did not stop within {timeout.TotalSeconds:0}s; " +
                          "removing it anyway.");
    }

    /// <summary>
    /// The service's current state as sc.exe names it, or null when it does not exist.
    ///
    /// Scraped from `sc query` output rather than read through ServiceController, which is
    /// in System.ServiceProcess and would be one more assembly in a self-contained build for
    /// a string this code already has in front of it.
    /// </summary>
    private static string? QueryState()
    {
        var (exitCode, output) = ScWithOutput($"query {ServiceName}");
        if (exitCode != 0) return null;

        // "        STATE              : 1  STOPPED"
        foreach (var line in output.Split('\n'))
        {
            if (!line.Contains("STATE", StringComparison.Ordinal)) continue;

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 0 ? null : parts[^1].Trim();
        }

        return null;
    }

    /// <summary>
    /// Whether the kernel driver the ring0 reads actually go through is installed. Without
    /// it the service registers, starts, answers, and reports nothing — which reads from the
    /// outside as the install having silently failed.
    /// </summary>
    public static bool PawnIoPresent()
    {
        // The driver's own service entry, which is what the read path actually opens. Cheaper
        // and more direct than walking the uninstall registry for a display name.
        return Sc("query PawnIO", tolerateFailure: true) == 0;
    }

    private static int Sc(string arguments, bool tolerateFailure = false)
    {
        var (exitCode, output) = ScWithOutput(arguments);

        if (exitCode != 0 && !tolerateFailure)
        {
            throw new InvalidOperationException(
                $"sc.exe {arguments.Split(' ')[0]} failed with exit code {exitCode}. {output.Trim()}");
        }

        return exitCode;
    }

    private static (int ExitCode, string Output) ScWithOutput(string arguments)
    {
        var start = new ProcessStartInfo
        {
            // Fully qualified: sc.exe is also a PowerShell alias for Set-Content, and a bare
            // "sc" resolves to the wrong thing often enough to be worth ruling out.
            FileName = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System), "sc.exe"),
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var process = Process.Start(start)
            ?? throw new InvalidOperationException("Could not start sc.exe.");

        // Read asynchronously rather than one stream then the other: a child that fills the
        // pipe this end is not reading deadlocks both. sc.exe never writes enough to do that,
        // but a blocking sequential read is the wrong pattern to leave lying around.
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();

        var output = stdout.Result;
        var error = stderr.Result;

        return (process.ExitCode, string.IsNullOrWhiteSpace(error) ? output : error);
    }
}
