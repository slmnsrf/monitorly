using System.Windows;
using System.Windows.Threading;
using Cutout.Diagnostics;
using Cutout.Shell;

namespace Cutout;

public partial class App : Application
{
    private AppHost? _host;
    private static Mutex? _singleInstance;

    public static string AppDataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cutout");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var args = e.Args;
        var verbose = args.Contains("--verbose", StringComparer.OrdinalIgnoreCase);
        var diagnostics = args.Contains("--diagnostics", StringComparer.OrdinalIgnoreCase);
        var sensorProbe = args.Contains("--sensors", StringComparer.OrdinalIgnoreCase);

        Directory.CreateDirectory(AppDataDirectory);

        if (diagnostics || sensorProbe
            || args.Contains("--spike-transparency", StringComparer.OrdinalIgnoreCase)
            || args.Contains("--spike-composition", StringComparer.OrdinalIgnoreCase)
            || args.Contains("--spike-widgets", StringComparer.OrdinalIgnoreCase)
            || args.Contains("--spike-panel", StringComparer.OrdinalIgnoreCase)
            || args.Contains("--spike-visibility", StringComparer.OrdinalIgnoreCase)
            || args.Contains("--spike-pointer", StringComparer.OrdinalIgnoreCase)
            || args.Contains("--console", StringComparer.OrdinalIgnoreCase))
        {
            ConsoleHelper.Attach();
            Log.ConsoleAttached = true;
        }

        Log.Initialize(AppDataDirectory, verbose || diagnostics);

        // Spec section 10: --diagnostics dumps monitor topology, per-monitor DPI,
        // work areas and AppBar state to stdout, then exits. Saves hours of
        // remote debugging when a panel lands on the wrong screen.
        if (diagnostics)
        {
            DiagnosticsDump.WriteToConsole(AppDataDirectory);
            Shutdown(0);
            return;
        }

        // --sensors lists every hardware sensor readable as the current user. Which
        // sensors work without the kernel driver is hardware specific, so it has to be
        // measured on the machine in question rather than assumed.
        // --spike-transparency answers the one assumption ADR 0003 could not verify from
        // documentation. Places its probe on a secondary display by default.
        if (args.Contains("--spike-transparency", StringComparer.OrdinalIgnoreCase))
        {
            try { Console.Out.Write(TransparencySpike.Run()); }
            catch (Exception ex) { Console.Out.WriteLine($"Spike failed: {ex}"); }
            Console.Out.Flush();
            Shutdown(0);
            return;
        }

        // The full A1 spike needs a live message pump and an async WebView2 handshake, so
        // it runs on the dispatcher rather than inline, then shuts the app down.
        if (args.Contains("--spike-composition", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(async () =>
            {
                try { await CompositionSpike.RunAsync(); }
                catch (Exception ex) { Console.Out.WriteLine($"Spike failed: {ex}"); }
                Console.Out.Flush();
                Shutdown(0);
            });
            return;
        }

        if (args.Contains("--spike-panel", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(async () =>
            {
                try { await WidgetPanelSpike.RunAsync(AppDataDirectory); }
                catch (Exception ex) { Console.Out.WriteLine($"Spike failed: {ex}"); }
                Console.Out.Flush();
                Shutdown(0);
            });
            return;
        }

        // Verifies that hiding the panel hides the widget overlay and keeps it hidden
        // through a geometry change. Carries its own control case; see the spike.
        if (args.Contains("--spike-visibility", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(async () =>
            {
                // Optional index selects among the *non-primary* displays, so this can
                // never be pointed at the primary. Used to run the same checks on a
                // scaled monitor, where the coordinate-scale check actually has teeth.
                var index = 0;
                var at = Array.FindIndex(args, a =>
                    a.Equals("--spike-visibility", StringComparison.OrdinalIgnoreCase));
                if (at >= 0 && at + 1 < args.Length) int.TryParse(args[at + 1], out index);

                try { await OverlayVisibilitySpike.RunAsync(AppDataDirectory, Dispatcher, index); }
                catch (Exception ex) { Console.Out.WriteLine($"Spike failed: {ex}"); }
                Console.Out.Flush();
                Shutdown(0);
            });
            return;
        }

        // Settles which coordinate space SendMouseInput wants. Only meaningful on a scaled
        // display, and says so rather than reporting a false pass at 100%.
        if (args.Contains("--spike-pointer", StringComparer.OrdinalIgnoreCase))
        {
            var index = 0;
            var at = Array.FindIndex(args, a =>
                a.Equals("--spike-pointer", StringComparison.OrdinalIgnoreCase));
            if (at >= 0 && at + 1 < args.Length) int.TryParse(args[at + 1], out index);

            Dispatcher.BeginInvoke(async () =>
            {
                try { await PointerSpaceSpike.RunAsync(Dispatcher, index); }
                catch (Exception ex) { Console.Out.WriteLine($"Spike failed: {ex}"); }
                Console.Out.Flush();
                Shutdown(0);
            });
            return;
        }

        if (args.Contains("--spike-widgets", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(async () =>
            {
                try { await WidgetSandboxSpike.RunAsync(AppDataDirectory); }
                catch (Exception ex) { Console.Out.WriteLine($"Spike failed: {ex}"); }
                Console.Out.Flush();
                Shutdown(0);
            });
            return;
        }

        if (sensorProbe)
        {
            try
            {
                Console.Out.Write(Providers.SensorProvider.Probe(
                    includeRing0Hardware: !args.Contains("--no-ring0", StringComparer.OrdinalIgnoreCase)));
            }
            catch (Exception ex)
            {
                Console.Out.WriteLine($"Sensor probe failed: {ex}");
            }

            // Reported in the same breath as the native tier: on a machine running AIDA64
            // this is where the ring0 sensors the driverless tier cannot reach come from,
            // and the user needs to see both lists side by side to know which they have.
            try { Console.Out.Write(Providers.Aida64Provider.Probe()); }
            catch (Exception ex) { Console.Out.WriteLine($"AIDA64 probe failed: {ex}"); }
            Console.Out.Flush();
            Shutdown(0);
            return;
        }

        // A second instance would register a second AppBar for the same panel and
        // reserve the band twice, shrinking the work area cumulatively.
        _singleInstance = new Mutex(true, @"Local\Cutout.Host.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            // Hand the intent to the instance that is already running rather than refusing.
            //
            // Launching an app that is already open means "show me it", and for something
            // that lives in the tray the thing to show is Settings. Telling the user to go
            // and find a tray icon is an answer to a question nobody asked — worse, the
            // dialog opens on the primary display, which is the one place a panel app should
            // never put something the user has to dismiss.
            if (Signal(ShowSettingsEvent))
            {
                Shutdown(0);
                return;
            }

            // Only if the running instance cannot be reached, which should not happen: the
            // mutex it holds and the event it waits on are created together.
            MessageBox.Show(
                "Monitorly is already running. Check the system tray.",
                "Monitorly", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, ue) =>
            Log.Error("Unhandled domain exception", ue.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, te) =>
        {
            Log.Error("Unobserved task exception", te.Exception);
            te.SetObserved();
        };

        _host = new AppHost(Dispatcher, AppDataDirectory)
        {
            OpenSettingsOnStart = args.Contains("--settings", StringComparer.OrdinalIgnoreCase)
        };
        _host.Start();

        ListenForSecondLaunch();
    }

    /// <summary>
    /// Named in the Local namespace, so it is per-session: two users logged in at once each
    /// get their own panel and neither can reach the other's.
    /// </summary>
    private const string ShowSettingsEvent = @"Local\Cutout.Host.ShowSettings";

    private EventWaitHandle? _showSettings;

    /// <summary>
    /// Opens Settings when another launch of the app asks us to.
    ///
    /// An event rather than a pipe or a broadcast window message. There is nothing to send
    /// beyond "you were launched again", the Local namespace already scopes it to this
    /// session, and a message-only window — which is what this app's other native window is
    /// — cannot receive a broadcast at all.
    /// </summary>
    private void ListenForSecondLaunch()
    {
        try
        {
            _showSettings = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSettingsEvent);
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not listen for a second launch: {ex.Message}");
            return;
        }

        var listener = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    _showSettings.WaitOne();
                    Dispatcher.BeginInvoke(() => _host?.OpenSettings());
                }
                catch (Exception ex)
                {
                    Log.Warn($"Second-launch listener stopped: {ex.Message}");
                    return;
                }
            }
        })
        {
            // Background, so this never keeps the process alive after the tray's Exit.
            IsBackground = true,
            Name = "cutout-second-launch"
        };

        listener.Start();
    }

    private static bool Signal(string name)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(name, out var handle)) return false;
            using (handle) return handle.Set();
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not reach the running instance: {ex.Message}");
            return false;
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unhandled dispatcher exception", e.Exception);

        // A provider or binding fault must not take the panel down with it. The
        // AppBar registration is process-lifetime state; crashing leaves the user's
        // work area shrunk until Explorer reaps it.
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            if (_host is not null)
                _host.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            Log.Error("Shutdown failed", ex);
        }
        finally
        {
            _singleInstance?.Dispose();
            Log.Shutdown();
        }

        base.OnExit(e);
    }
}
