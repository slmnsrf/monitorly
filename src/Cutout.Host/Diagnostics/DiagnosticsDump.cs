using System.Runtime.InteropServices;
using Cutout.Interop;
using Cutout.Shell;

namespace Cutout.Diagnostics;

/// <summary>
/// <c>--diagnostics</c> dumps monitor topology, per-monitor DPI, current work areas
/// and AppBar state to stdout, then exits (spec section 10).
///
/// The point is remote debugging: "the panel is on the wrong screen" and "the panel
/// is the wrong size at 150%" are both answered by this output without a round trip.
/// </summary>
public static class DiagnosticsDump
{
    public static void WriteToConsole(string appDataDir)
    {
        var w = Console.Out;

        w.WriteLine();
        w.WriteLine("Monitorly diagnostics");
        w.WriteLine("==================");
        w.WriteLine();

        w.WriteLine($"Version         : {typeof(DiagnosticsDump).Assembly.GetName().Version}");
        w.WriteLine($"OS              : {Environment.OSVersion.VersionString}");
        w.WriteLine($"Runtime         : {RuntimeInformation.FrameworkDescription}");
        w.WriteLine($"Architecture    : {RuntimeInformation.ProcessArchitecture}");
        w.WriteLine($"Elevated        : {IsElevated()}");
        w.WriteLine($"AppData         : {appDataDir}");
        w.WriteLine($"Config          : {Path.Combine(appDataDir, "config.json")}");
        w.WriteLine($"Logs            : {Path.Combine(appDataDir, "logs")}");
        w.WriteLine($"WebView2 runtime: {DetectWebView2Runtime()}");
        w.WriteLine();

        // -------------------------------------------------------------- displays

        var monitors = MonitorResolver.Enumerate();
        w.WriteLine($"Displays ({monitors.Count})");
        w.WriteLine("--------");

        foreach (var m in monitors)
        {
            w.WriteLine();
            w.WriteLine($"  {m.FriendlyName}{(m.IsPrimary ? "   [PRIMARY]" : "")}");
            w.WriteLine($"    deviceName  : {m.DeviceName}");
            w.WriteLine($"    devicePath  : {m.DevicePath}");
            w.WriteLine($"    bounds      : {m.Bounds}");
            w.WriteLine($"    workArea    : {m.WorkArea}");
            w.WriteLine($"    dpi         : {m.Dpi} ({m.Scale:P0})");

            // The gap between bounds and work area is exactly what the taskbar and
            // any registered AppBars, including ours, have reserved.
            var reservedLeft = m.WorkArea.Left - m.Bounds.Left;
            var reservedTop = m.WorkArea.Top - m.Bounds.Top;
            var reservedRight = m.Bounds.Right - m.WorkArea.Right;
            var reservedBottom = m.Bounds.Bottom - m.WorkArea.Bottom;
            w.WriteLine($"    reserved    : L={reservedLeft} T={reservedTop} R={reservedRight} B={reservedBottom} (px)");
        }

        w.WriteLine();

        // ------------------------------------------------------------- shell state

        w.WriteLine("Shell state");
        w.WriteLine("-----------");

        var abd = APPBARDATA.Create(0);
        abd.cbSize = (uint)Marshal.SizeOf<APPBARDATA>();
        var taskbarState = NativeMethods.SHAppBarMessage(Win32.ABM_GETSTATE, ref abd);
        w.WriteLine($"  taskbar state    : {DescribeTaskbarState((uint)taskbarState)}");

        var taskbarPos = APPBARDATA.Create(0);
        if (NativeMethods.SHAppBarMessage(Win32.ABM_GETTASKBARPOS, ref taskbarPos) != 0)
            w.WriteLine($"  taskbar rect     : {taskbarPos.rc} edge={DescribeEdge(taskbarPos.uEdge)}");

        var hr = NativeMethods.SHQueryUserNotificationState(out var notificationState);
        w.WriteLine($"  notification     : {(hr == 0 ? notificationState.ToString() : $"query failed 0x{hr:X8}")}");
        w.WriteLine($"  explorer present : {NativeMethods.FindWindow("Shell_TrayWnd", null) != 0}");
        w.WriteLine();

        // ------------------------------------------------------------------ config

        var configPath = Path.Combine(appDataDir, "config.json");
        w.WriteLine("Config");
        w.WriteLine("------");
        if (File.Exists(configPath))
        {
            var info = new FileInfo(configPath);
            w.WriteLine($"  exists, {info.Length} bytes, modified {info.LastWriteTime:yyyy-MM-dd HH:mm:ss}");

            var store = new Config.ConfigStore(configPath, System.Windows.Threading.Dispatcher.CurrentDispatcher);
            var result = store.Load();
            if (result.Ok)
            {
                w.WriteLine($"  valid, {result.Config!.Panels.Count} panel(s)");
                foreach (var p in result.Config.Panels)
                {
                    // Diagnostics would rather report a best guess than nothing.
                    var resolved = MonitorResolver.Resolve(
                        p.Monitor?.DevicePath, monitors, allowPrimaryFallback: true);
                    var thicknessPx = resolved is null
                        ? "?"
                        : ((int)Math.Round(p.ThicknessDip * resolved.Scale)).ToString();

                    w.WriteLine($"    [{p.Id}] edge={p.Edge} thickness={p.ThicknessDip}dip ({thicknessPx}px) " +
                                $"reserve={p.ReserveWorkArea} widgets={p.Widgets.Count}");
                    w.WriteLine($"          monitor -> {resolved?.FriendlyName ?? "UNRESOLVED"}");

                    if (resolved is not null &&
                        !string.Equals(resolved.DevicePath, p.Monitor?.DevicePath, StringComparison.OrdinalIgnoreCase))
                        w.WriteLine("          WARNING: configured devicePath did not match; fell back.");
                }
            }
            else
            {
                w.WriteLine("  INVALID:");
                foreach (var e in result.Errors) w.WriteLine($"    - {e}");
            }
            store.Dispose();
        }
        else
        {
            w.WriteLine("  not present (a default will be written on first normal launch)");
        }

        w.WriteLine();
        w.Flush();
    }

    private static string DescribeTaskbarState(uint state) => (state & 0x1, state & 0x2) switch
    {
        (0, 0) => "normal",
        (1, 0) => "autohide",
        (0, 2) => "always-on-top",
        _ => "autohide + always-on-top"
    };

    private static string DescribeEdge(uint edge) => edge switch
    {
        Win32.ABE_LEFT => "left",
        Win32.ABE_TOP => "top",
        Win32.ABE_RIGHT => "right",
        Win32.ABE_BOTTOM => "bottom",
        _ => $"unknown({edge})"
    };

    private static bool IsElevated()
    {
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(identity)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static string DetectWebView2Runtime()
    {
        // The evergreen runtime can silently regress transparency behaviour between
        // versions (WebView2Feedback #5481), so the exact build is worth recording.
        const string key = @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        try
        {
            using var reg = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(key);
            var version = reg?.GetValue("pv") as string;
            return string.IsNullOrEmpty(version) ? "not detected" : version;
        }
        catch (Exception ex)
        {
            return $"detection failed: {ex.Message}";
        }
    }
}

/// <summary>
/// A WinExe has no console. Attach to the parent's when launched from a terminal so
/// --diagnostics output lands where the user ran it, and allocate one otherwise.
/// </summary>
internal static partial class ConsoleHelper
{
    private const int ATTACH_PARENT_PROCESS = -1;

    [LibraryImport("kernel32.dll", EntryPoint = "AttachConsole")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int dwProcessId);

    [LibraryImport("kernel32.dll", EntryPoint = "AllocConsole")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllocConsole();

    public static void Attach()
    {
        if (!AttachConsole(ATTACH_PARENT_PROCESS))
            AllocConsole();

        // Rebind stdout: the streams were bound to a null device at process start.
        var stdout = Console.OpenStandardOutput();
        var writer = new StreamWriter(stdout) { AutoFlush = true };
        Console.SetOut(writer);
    }
}
