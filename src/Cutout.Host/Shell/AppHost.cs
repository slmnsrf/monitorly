using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Cutout.Config;
using Cutout.Diagnostics;
using Cutout.Providers;
using Cutout.Tray;

namespace Cutout.Shell;

/// <summary>
/// Wires everything together: config, monitors, panels, providers, tray, fullscreen
/// policy. Owns the application lifetime.
/// </summary>
public sealed class AppHost : IAsyncDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly string _appDataDir;
    private readonly ConfigStore _configStore;
    private readonly Dictionary<string, PanelWindow> _panels = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Serialized panel config per panel id, so hot reload only rebuilds what changed.</summary>
    private readonly Dictionary<string, string> _panelFingerprints = new(StringComparer.OrdinalIgnoreCase);

    private ProviderHub? _hub;
    private TrayIcon? _tray;
    private FullscreenWatcher? _fullscreen;
    private bool _paused;

    /// <summary>Which command bindings the user has agreed to run. Never null after Start.</summary>
    private Widgets.ApprovalStore? _approvals;
    private bool _disposed;

    /// <summary>
    /// Panels that are configured but whose monitor is not currently attached.
    ///
    /// Without this, a panel bound to a display that is absent at startup was skipped
    /// and never retried: WM_DISPLAYCHANGE only reaches panels that already exist, so
    /// a laptop docked after launch never got its panel until someone touched config.
    /// The same path covers unplug/replug and RDP reconnect, where displays come back
    /// with different device paths.
    /// </summary>
    private readonly Dictionary<string, PanelConfig> _pendingPanels = new(StringComparer.OrdinalIgnoreCase);

    private DispatcherTimer? _topologyDebounce;
    private SystemMessageWindow? _messageWindow;
    private Widgets.WidgetRegistry? _widgetRegistry;
    private bool _displayOff;
    private bool _sessionLocked;

    /// <summary>Set by <c>--settings</c>; opens the settings window once panels exist.</summary>
    public bool OpenSettingsOnStart { get; init; }

    public IReadOnlyDictionary<string, PanelWindow> Panels => _panels;
    public ConfigStore Config => _configStore;
    public ProviderHub? Hub => _hub;

    public AppHost(Dispatcher dispatcher, string appDataDir)
    {
        _dispatcher = dispatcher;
        _appDataDir = appDataDir;
        _configStore = new ConfigStore(Path.Combine(appDataDir, "config.json"), dispatcher);
        _approvals = new Widgets.ApprovalStore(appDataDir);
    }

    public void Start()
    {
        var load = _configStore.Load();
        if (!load.Ok)
        {
            foreach (var e in load.Errors) Log.Error($"Config error: {e}");
            MessageBox.Show(
                "Monitorly could not start because config.json is invalid:\n\n" +
                string.Join("\n", load.Errors) +
                $"\n\nFile: {_configStore.Path}",
                "Monitorly", MessageBoxButton.OK, MessageBoxImage.Error);
            Application.Current.Shutdown(1);
            return;
        }

        var config = load.Config!;

        _providerFingerprint = FingerprintProviders(config);
        StartProviders(config);
        BuildPanels(config);

        _tray = new TrayIcon(this);
        _tray.Show();

        // Build the address catalog off the UI thread, then re-seed the panels so their
        // widgets pick up labels, units and ranges. Doing this after the panels are up
        // means hardware enumeration never delays the band appearing.
        RebuildCatalogAndReseed();

        _fullscreen = new FullscreenWatcher(_dispatcher);
        _fullscreen.StateChanged += OnFullscreenChanged;
        _fullscreen.Start();

        StartSystemWatchers();

        _configStore.Reloaded += (_, cfg) => _dispatcher.Invoke(() => ApplyReloadedConfig(cfg));
        _configStore.ReloadFailed += (_, errors) =>
            _dispatcher.Invoke(() => _tray?.ShowConfigError(errors));
        _configStore.StartWatching();

        Log.Info($"Started with {_panels.Count} panel(s).");

        // One read, so a display-mode cell opens showing the monitor's real state instead
        // of a guess. Off the UI thread and fire-and-forget: a display that is asleep or
        // has DDC/CI switched off takes its time refusing, and nothing here is worth
        // delaying the band's first paint for.
        _ = ResolveDisplayModeAsync("startup");

        if (OpenSettingsOnStart) _dispatcher.BeginInvoke(OpenSettings);

        // Start with Windows, once, on the first run only — the same condition as the window
        // below, because that window is where it is disclosed. An app that adds itself to
        // startup and lets you find out later is one people are right to resent, and an
        // upgrade is not a first run.
        Settings.StartupRegistration.ApplyDefault(_configStore.WasSeeded);

        // First run: explain the reservation rather than silently resizing the user's
        // desktop. Deferred to Background priority so the band is already painted and
        // showing live data when the window appears.
        if (_configStore.WasSeeded && config.Panels.FirstOrDefault() is { } firstPanel)
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                try
                {
                    var window = new Settings.FirstRunWindow(this, firstPanel);
                    PlaceOnPanelMonitor(window, firstPanel.Id);
                    window.Show();
                    window.Activate();
                }
                catch (Exception ex)
                {
                    Log.Error("First run window failed to open", ex);
                }
            });
        }
    }

    // ---------------------------------------------------------------- providers

    /// <summary>
    /// The installed-widget registry, created on demand so the settings window can browse
    /// widgets even on a panel that is running the native renderer and never needed one.
    /// </summary>
    public Widgets.WidgetRegistry WidgetRegistry
    {
        get
        {
            if (_widgetRegistry is not null) return _widgetRegistry;

            _widgetRegistry = new Widgets.WidgetRegistry(_appDataDir);
            _widgetRegistry.InstallBundledWidgets();
            _widgetRegistry.Scan();
            return _widgetRegistry;
        }
    }

    /// <summary>Re-reads the widgets folder, so a widget copied in appears without a restart.</summary>
    public void RescanWidgets()
    {
        WidgetRegistry.InstallBundledWidgets();
        WidgetRegistry.Scan();
    }

    // Adding a widget used to live here, patching the live panel in place after saving
    // instead of going round the reload that every other edit uses. It was the only caller's
    // second way of doing one thing, and the two behaved differently: this one rebuilt the
    // renderer itself and never touched the cell's share, so a cell added through it on a
    // full band was saved to config nought percent wide. Settings now composes the edit and
    // saves, and the reload applies it — one path. See SettingsWindow.AddCell.

    /// <summary>A shell binding found in config, and whether the user has allowed it.</summary>
    public sealed record PendingCommand(
        string Id, string PanelId, string InstanceId, string ActionId,
        string Command, bool Approved);

    private void StartProviders(CutoutConfig config)
    {
        _hub = new ProviderHub();

        if (config.Providers.System.Enabled)
            _hub.Register(new SystemProvider(config.Providers.System.IntervalMs));

        if (config.Providers.Http.Enabled && config.Providers.Http.Sources.Count > 0)
            _hub.Register(new HttpProvider(config.Providers.Http, _appDataDir));

        if (config.Providers.Device.Enabled)
            _hub.Register(new DeviceProvider(config.Providers.Device.IntervalMs));

        if (config.Providers.Sensor.Enabled)
        {
            // Constructing this opens hardware, which can take a second, so it is
            // deliberately not on the startup path's critical section. A failure here
            // (missing vendor DLL, hostile driver state) must not stop the app.
            try
            {
                _hub.Register(new SensorProvider(
                    config.Providers.Sensor.IntervalMs,
                    config.Providers.Sensor.IncludeRing0));
            }
            catch (Exception ex)
            {
                Log.Error("Sensor provider failed to initialise; continuing without it.", ex);
            }

            // The ring0 tier. Registered unconditionally: its absence is the normal case
            // and it reports that quietly rather than faulting, so there is nothing for
            // the user to configure when the service is not installed.
            try
            {
                _hub.Register(new SensorServiceProvider(config.Providers.Sensor.IntervalMs));
            }
            catch (Exception ex)
            {
                Log.Error("Sensor service provider failed to initialise.", ex);
            }
        }

        // Sensors another tool has already read privileged. On a machine that runs AIDA64
        // this reaches CPU package temperature, fan RPM and voltages with no driver and no
        // elevation. Registered whenever enabled, not only when AIDA64 is detected: it may
        // start later, and it reports its own absence rather than faulting.
        if (config.Providers.Aida64.Enabled)
        {
            try
            {
                _hub.Register(new Aida64Provider(config.Providers.Aida64.IntervalMs));
            }
            catch (Exception ex)
            {
                Log.Error("AIDA64 provider failed to initialise; continuing without it.", ex);
            }
        }

        // Kept as fields so every one of them can be detached again when the hub is
        // replaced. Only ValuesChanged used to be, and a hub being disposed still raises
        // events: its loops get three seconds to stop and are then abandoned, so a poll
        // wedged in a hardware read past that deadline throws against a disposed provider
        // and faults — putting a "provider degraded" balloon in the tray for a hub that no
        // longer exists, which only the *new* hub recovering that same scheme would clear.
        _onProviderFaulted = (_, fault) =>
            _dispatcher.BeginInvoke(() => _tray?.ShowProviderFault(fault));

        _onProviderRecovered = (_, scheme) =>
            _dispatcher.BeginInvoke(() => _tray?.ClearProviderFault(scheme));

        // A provider can discover addresses after the catalog was built -- AIDA64 started
        // later, or closed. Rebuild off the UI thread and re-seed, exactly as at startup.
        _onCatalogChanged = (_, _) => RebuildCatalogAndReseed();

        _hub.ValuesChanged += OnValuesChanged;
        _hub.ProviderFaulted += _onProviderFaulted;
        _hub.ProviderRecovered += _onProviderRecovered;
        _hub.CatalogChanged += _onCatalogChanged;

        _hub.Start();
    }

    private void OnValuesChanged(object? sender, IReadOnlyList<ProviderValue> changed)
    {
        if (_disposed || _paused) return;

        // Fires on a provider's background thread. Marshal once for the whole batch
        // rather than per value, and at Background priority so a burst of updates
        // never competes with input or rendering.
        _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            foreach (var panel in _panels.Values)
            {
                panel.ViewModel.ApplyValues(changed);

                // Widgets get the same batch. Fire and forget: pushing into the browser
                // is async and must not stall the UI-thread update for the native tiles.
                _ = panel.PushToWidgetsAsync(changed);
            }
        });
    }

    // ------------------------------------------------------------------- panels

    private void BuildPanels(CutoutConfig config)
    {
        var monitors = MonitorResolver.Enumerate();
        Log.Info($"Displays detected: {monitors.Count}");
        foreach (var m in monitors) Log.Info($"  {m}");

        foreach (var panelConfig in config.Panels)
        {
            CreatePanel(panelConfig, monitors);
            _panelFingerprints[panelConfig.Id] = Fingerprint(panelConfig);
        }
    }

    private void CreatePanel(PanelConfig panelConfig, IReadOnlyList<MonitorInfo> monitors)
    {
        var monitor = MonitorResolver.Resolve(panelConfig.Monitor?.DevicePath, monitors);
        if (monitor is null)
        {
            // Park it rather than drop it. RefreshTopology retries every pending panel
            // whenever the display configuration changes.
            _pendingPanels[panelConfig.Id] = panelConfig;
            Log.Warn($"[{panelConfig.Id}] no monitor available; panel is pending until one appears.");
            return;
        }

        _pendingPanels.Remove(panelConfig.Id);

        var vm = new PanelViewModel();

        // What this machine can actually show, which is not always what config asks for.
        var display = ForDisplay(panelConfig, _hub?.CatalogIfBuilt);
        _shownWidgets[panelConfig.Id] = ShownSet(display);

        // Catalog only if it has already been built. Building it walks the hardware tree
        // and takes the sensor provider's lock, and this runs on the UI thread — so a
        // first-run build here would stall the panel appearing behind a second or more of
        // hardware enumeration. The panel is seeded again once the catalog exists.
        vm.LoadWidgets(display.Widgets, _hub?.CatalogIfBuilt);
        vm.StatusLine = $"{monitor.FriendlyName} · {panelConfig.Edge} · {panelConfig.ThicknessDip:0}dip";

        var panel = new PanelWindow(display, monitor, vm);
        panel.CellContextRequested += (_, id) => OnCellContextRequested(panel, panelConfig.Id, id);
        panel.WidgetActionRequested += (_, request) => OnWidgetActionRequested(panelConfig, request);

        // Replays the display mode to a renderer that has just come up. The startup read
        // finishes seconds before the first frame exists, and a push made in between is
        // dropped — which left a display-mode cell showing "unknown" for the session.
        panel.WidgetRendererReady += (_, _) => PushDisplayMode();

        // Shown first, then hidden if it should be. Show is what creates the window handle
        // and registers the AppBar, so a panel that skipped it would reserve nothing.
        //
        // This is not a fresh start every time. Panels are destroyed and recreated whenever
        // config changes, and by a catalog change that alters which cells are readable —
        // which AIDA64 starting or stopping does on its own. Without this a game running
        // fullscreen with the Hide policy got its band back the moment anything rebuilt the
        // panel, and it stayed there: the fullscreen watcher only reports transitions, and
        // no transition was coming.
        panel.Show();
        panel.SetPanelVisible(ShouldShow(panel));

        // Attempted after Show so the native renderer is already on screen with live data.
        // If the widget renderer cannot start, the user keeps a working panel rather than
        // an empty band.
        if (string.Equals(panelConfig.Renderer, "widgets", StringComparison.OrdinalIgnoreCase))
        {
            if (_widgetRegistry is null)
            {
                _widgetRegistry = new Widgets.WidgetRegistry(_appDataDir);
                _widgetRegistry.InstallBundledWidgets();
                _widgetRegistry.Scan();
            }

            _ = _dispatcher.BeginInvoke(DispatcherPriority.Background, async () =>
            {
                try
                {
                    await panel.TryStartWidgetRendererAsync(_widgetRegistry, _appDataDir);

                    // Seed from the current snapshot. Widgets otherwise receive only
                    // *changed* values, so anything slow-moving — uptime, drive free
                    // space, a 10-minute weather poll — stays blank until it happens to
                    // change, which can be minutes or never.
                    if (_hub is not null)
                        await panel.PushToWidgetsAsync(_hub.Snapshot().Values.ToList());
                }
                catch (Exception ex) { Log.Error($"[{panelConfig.Id}] widget renderer start failed", ex); }
            });
        }

        _panels[panelConfig.Id] = panel;

        // Seed from the current snapshot so a panel created mid-session is populated
        // immediately rather than waiting for the next change on every address.
        if (_hub is not null)
        {
            var seed = _hub.Snapshot().Values.ToList();
            if (seed.Count > 0) vm.ApplyValues(seed);
        }
    }

    private void DestroyPanel(string panelId)
    {
        if (!_panels.TryGetValue(panelId, out var panel)) return;

        Log.Info($"[{panelId}] tearing down.");
        panel.Close();          // OnClosed disposes the AppBarManager, which calls ABM_REMOVE
        _panels.Remove(panelId);
        _panelFingerprints.Remove(panelId);
    }

    /// <summary>
    /// Applies a hot-reloaded config. Only panels whose configuration actually changed
    /// are rebuilt, because rebuilding an AppBar churns the work area and every open
    /// window resizes twice.
    /// </summary>
    /// <summary>
    /// What the providers section says, so a reload can tell whether any of it changed.
    /// </summary>
    private string _providerFingerprint = "";

    private static string FingerprintProviders(CutoutConfig config) =>
        System.Text.Json.JsonSerializer.Serialize(config.Providers, CutoutConfig.JsonOptions);

    /// <summary>
    /// Volatile because it is now cleared off the dispatcher: the restart awaits disposal on
    /// a pool thread, so the write and the read that guards re-entry are on different threads.
    /// </summary>
    private volatile bool _restartingProviders;

    /// <summary>
    /// A config that arrived while a restart was already running, to be applied when it
    /// finishes.
    ///
    /// Dropping it was wrong twice over. Disposing the old hub is deliberately slow — three
    /// seconds for the poll loops, plus however long a wedged hardware read holds its lock —
    /// and <see cref="ApplyReloadedConfig"/> records the new provider fingerprint *before*
    /// starting the restart. So a second edit landing in that window was refused by the
    /// re-entry guard while the fingerprint claimed it had been applied, and no later reload
    /// of the same content would try again. Changing the weather location twice in quick
    /// succession was enough: the band kept fetching the first city, indefinitely, with the
    /// status line reporting success.
    /// </summary>
    private volatile CutoutConfig? _providerRestartQueued;

    private EventHandler<ProviderFault>? _onProviderFaulted;
    private EventHandler<string>? _onProviderRecovered;
    private EventHandler? _onCatalogChanged;

    /// <summary>
    /// Rebuilds the provider hub after its configuration changed.
    ///
    /// Nothing did this. Providers were constructed once at startup and a reload only ever
    /// reconciled panels, so editing a source — the weather URL being the obvious one, since
    /// changing your location <i>is</i> editing that URL — did nothing at all, while the
    /// tray and the settings window both reported the reload had succeeded. Silently
    /// ignoring an edit is worse than refusing it.
    ///
    /// The old hub is disposed before the new one exists rather than alongside it. Two
    /// sensor providers open the same process-wide hardware library, and overlapping them
    /// would contend the ISA-bus mutex against ourselves.
    /// </summary>
    private async Task RestartProvidersAsync(CutoutConfig config)
    {
        if (_disposed) return;

        // An edit arriving mid-restart replaces the one queued behind it rather than being
        // refused: only the newest config is worth applying, and the running restart is
        // already too far along to redirect.
        if (_restartingProviders) { _providerRestartQueued = config; return; }
        _restartingProviders = true;

        try
        {
            if (_hub is { } old)
            {
                _hub = null;

                old.ValuesChanged -= OnValuesChanged;
                if (_onProviderFaulted is not null) old.ProviderFaulted -= _onProviderFaulted;
                if (_onProviderRecovered is not null) old.ProviderRecovered -= _onProviderRecovered;
                if (_onCatalogChanged is not null) old.CatalogChanged -= _onCatalogChanged;

                // Off the dispatcher. Disposing a provider can block on the lock a hardware
                // read holds — bounded, but bounded at seconds — and this path runs on every
                // edit to the providers section of config, which includes changing where the
                // weather is. Resuming here would freeze the settings window the user is
                // still looking at.
                await old.DisposeAsync().ConfigureAwait(false);
            }

            if (_disposed) return;

            // ...and back, because everything below binds providers to panels.
            await _dispatcher.InvokeAsync(() =>
            {
                if (_disposed) return;

                StartProviders(config);
                RebuildCatalogAndReseed();
                Log.Info("Providers restarted from reloaded config.");
            });
        }
        catch (Exception ex)
        {
            Log.Error("Restarting providers after a config reload failed", ex);

            // The tray icon is a Windows Forms component and belongs to the UI thread; this
            // catch can now run on a pool thread. Posted rather than awaited — the message is
            // an aside, and nothing below it depends on the balloon having appeared.
            _ = _dispatcher.BeginInvoke(() => _tray?.ShowMessage(
                "Data sources not reloaded",
                "The panel is still running the previous data sources. See the log."));
        }
        finally
        {
            _restartingProviders = false;
        }

        // Whatever arrived while that was running. Recursive rather than a loop because the
        // depth is the number of edits made during one restart, which is one or two — and
        // the guard is clear by now, so this is an ordinary call.
        if (_providerRestartQueued is { } queued && !_disposed)
        {
            _providerRestartQueued = null;
            await RestartProvidersAsync(queued);
        }
    }

    private void ApplyReloadedConfig(CutoutConfig config)
    {
        var monitors = MonitorResolver.Enumerate();

        // Providers first: a panel rebuilt below binds against the hub, and rebuilding it
        // afterwards would leave every tile seeded from the hub that is about to be thrown
        // away.
        var providers = FingerprintProviders(config);
        if (providers != _providerFingerprint)
        {
            _providerFingerprint = providers;
            _ = RestartProvidersAsync(config);
        }

        var incoming = config.Panels.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var removedId in _panels.Keys.Except(incoming.Keys, StringComparer.OrdinalIgnoreCase).ToList())
            DestroyPanel(removedId);

        // Panels parked for a missing display are deleted the same way as live ones.
        //
        // Only live panels were being reconciled, so deleting a panel whose monitor happened
        // to be unplugged removed nothing — its config sat in _pendingPanels, and plugging
        // the display back in recreated a panel the user had deleted, possibly weeks later.
        foreach (var parkedId in _pendingPanels.Keys.Except(incoming.Keys, StringComparer.OrdinalIgnoreCase).ToList())
        {
            _pendingPanels.Remove(parkedId);
            _panelFingerprints.Remove(parkedId);
            Log.Info($"[{parkedId}] removed from config while parked; it will not come back.");
        }

        // A parked panel that is still in config keeps its place in the queue, but the queue
        // must hold what config says now rather than what it said when the display vanished.
        foreach (var parkedId in _pendingPanels.Keys.ToList())
            _pendingPanels[parkedId] = incoming[parkedId];

        foreach (var (id, panelConfig) in incoming)
        {
            // Its display is still missing, so there is nothing to rebuild. Leaving it out
            // of the fingerprint map means the recreate path treats it as new when the
            // display returns, which is what it is.
            if (_pendingPanels.ContainsKey(id)) continue;

            var fingerprint = Fingerprint(panelConfig);

            if (_panelFingerprints.TryGetValue(id, out var existing) && existing == fingerprint)
                continue;   // genuinely unchanged, leave it alone

            if (_panels.ContainsKey(id)) DestroyPanel(id);

            CreatePanel(panelConfig, monitors);
            _panelFingerprints[id] = fingerprint;
            Log.Info($"[{id}] rebuilt from reloaded config.");
        }

        // FullscreenPolicy is config, so changing it has to take effect now rather than at
        // the next time a game happens to start or stop. Panels that were not rebuilt above
        // never had their visibility reconsidered at all.
        ApplyVisibility();

        _tray?.ClearError();
        ConfigReloaded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Which widgets each live panel was actually built with, so a later catalog can tell
    /// whether the answer has changed.
    ///
    /// The set, not its size. Counting was enough until two widgets changed in opposite
    /// directions in one catalog rebuild — one hide-if-unavailable cell losing its sensor
    /// while another gained one, which two AIDA64-bound cells do every time AIDA64 starts.
    /// The count matched, the panel was left alone, and the band went on showing the cell
    /// that had gone and hiding the one that had come back for the rest of the session.
    /// </summary>
    private readonly Dictionary<string, HashSet<string>> _shownWidgets =
        new(StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> ShownSet(PanelConfig panel) =>
        panel.Widgets.Select(w => w.InstanceId).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The panel as it should be rendered on this machine: the user's config, minus any
    /// widget that opted out of appearing when the value it reads cannot be read.
    ///
    /// With no catalog nothing is hidden. That is deliberate — before the hardware has
    /// been enumerated, "unavailable" and "not looked at yet" are the same state, and
    /// hiding on the second one would make widgets flicker in on every start.
    /// </summary>
    private static PanelConfig ForDisplay(
        PanelConfig panel, IReadOnlyDictionary<string, AddressInfo>? catalog)
    {
        if (catalog is null || !panel.Widgets.Any(w => w.HideIfUnavailable)) return panel;

        var visible = panel.Widgets.Where(widget =>
        {
            if (!widget.HideIfUnavailable) return true;
            if (!widget.Inputs.TryGetValue("value", out var address)) return true;
            return catalog.TryGetValue(address, out var info) && info.Available;
        }).ToList();

        return visible.Count == panel.Widgets.Count ? panel : panel.WithWidgets(visible);
    }

    /// <summary>
    /// Raised after config has been re-read and applied, whatever triggered it.
    ///
    /// A reload replaces <see cref="ConfigStore.Current"/> with a freshly deserialized
    /// graph, so anything holding on to the old one is now editing objects that will never
    /// be saved. The settings window listens and rebuilds rather than keeping a view of a
    /// graph that no longer exists.
    /// </summary>
    public event EventHandler? ConfigReloaded;

    private static string Fingerprint(PanelConfig panel) =>
        JsonSerializer.Serialize(panel, CutoutConfig.JsonOptions);

    // -------------------------------------------------------------- interaction

    /// <summary>
    /// Builds the contextual actions for a clicked widget and shows the popover.
    ///
    /// The action list is assembled <b>host-side</b> from config, never from anything a
    /// widget supplied. When widget-authored actions land, the widget will be able to
    /// send only an action id plus a host-minted, gesture-bound token — never a command
    /// string — so that a widget can neither invent an action nor fire one without a
    /// real click. See PLAN section 4.
    /// </summary>
    /// <summary>
    /// The action id a cell binds to give right-click a meaning of its own.
    ///
    /// Reserved rather than declared by a widget, because right-click never reaches a
    /// widget: the host keeps it for the cell menu, so a widget cannot ask for it and no
    /// manifest can name it. A binding under this id in the user's own config is therefore
    /// the only way it can be spoken for — and the widget is not involved in the dispatch
    /// at all, which makes this path strictly safer than a left-click. There is no gesture
    /// token because no widget code runs: the host received the click and resolved the cell
    /// itself.
    /// </summary>
    private const string ContextActionId = "context";

    /// <summary>
    /// True while Shift is held, which is how the cell menu is reached on a cell whose
    /// right-click is bound to something else.
    /// </summary>
    private static bool IsShiftDown() =>
        (Interop.NativeMethods.GetKeyState(Interop.NativeMethods.VkShift) & 0x8000) != 0;

    private void OnCellContextRequested(PanelWindow panel, string panelId, string instanceId)
    {
        // Resolved from the live graph on every open, never from the PanelConfig this
        // panel was built with.
        //
        // That object stops being the current one the first time anything saves: every
        // reload replaces ConfigStore.Current wholesale, including the reload this commit's
        // own scheme deliberately provokes and then suppresses by fingerprint. The panel
        // rightly survives it, so a captured config is one edit stale from then on — and the
        // menu reads the setting it is about to put a tick against. Change the ambient twice
        // and the tick sits on the first choice while the band plays the second.
        var panelConfig = _configStore.Current.Panels.FirstOrDefault(p =>
            string.Equals(p.Id, panelId, StringComparison.OrdinalIgnoreCase));

        var instance = panelConfig?.Widgets.FirstOrDefault(w =>
            string.Equals(w.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase));

        if (panelConfig is null || instance is null) return;

        // A cell that bound right-click to an action gets the action instead of the menu,
        // unless Shift is held. Losing the only way to reach a cell's own menu would be too
        // high a price for a shortcut, so the menu keeps a way in rather than moving out to
        // the settings window.
        if (!IsShiftDown() &&
            instance.Actions.TryGetValue(ContextActionId, out var contextBinding) &&
            Widgets.ActionBinding.Parse(contextBinding) is { } parsed)
        {
            Log.Info($"[{panelId}] cell '{instanceId}' right-click -> {parsed.Kind} {parsed.Target}");
            DispatchBinding(panelConfig, new Widgets.WidgetActionRequest(instanceId, ContextActionId), parsed);
            return;
        }

        var actions = MenuFor(panelConfig, instance);

        // The popover reads the cell's own value, history and source off the tile. A cell
        // hidden for being unreadable has no tile, and nothing to say.
        var tile = panel.ViewModel.Tiles.FirstOrDefault(t =>
            string.Equals(t.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase));

        if (tile is null) return;

        // Open when there is either a reading to show or something to do. The reading is the
        // reason it opens on a CPU or GPU cell: the popover charts the last three minutes of
        // that value, which is the one thing a band 150 pixels tall has no room for and the
        // only reason to point at a number that is already on screen. A cell that is neither
        // a reading nor one of the two configurable ones — a picture, a video — has nothing
        // in it and does not open.
        if (actions.Count == 0 && !instance.Inputs.ContainsKey("value")) return;

        panel.ShowPopover(tile, actions);
    }

    /// <summary>
    /// What right-clicking this particular cell offers, which for most cells is nothing.
    ///
    /// Keyed on the widget, because that is the only thing that makes a contextual menu
    /// contextual. The menu this replaced was the same six entries over every cell on the
    /// band -- copy the value, copy the address, next template, hide it, open settings -- and
    /// not one of them is a question anyone asks of the cell they are pointing at. Template
    /// and visibility are properties of the panel, and they already live in the tray menu and
    /// in Settings; copying a number off a band nobody had asked to copy from was filling a
    /// menu rather than answering a need.
    ///
    /// What is left is the two cells that are *about* something a user changes their mind
    /// about while looking at the band: a weather cell is about a place, an ambient cell is
    /// about which animation is playing. Both were several screens deep in Settings before.
    /// </summary>
    private List<PopoverAction> MenuFor(PanelConfig panelConfig, WidgetInstance instance)
    {
        var actions = new List<PopoverAction>();

        switch (instance.WidgetId.ToLowerInvariant())
        {
            case "animation":
            {
                var current = Settings.Animations.Find(instance.GetString("preset")).Id;

                foreach (var preset in Settings.Animations.All)
                {
                    var id = preset.Id;

                    // The tick goes in the glyph column every entry already has, so the list
                    // can say which one is playing without a second kind of row.
                    actions.Add(new PopoverAction(
                        preset.Name,
                        string.Equals(id, current, StringComparison.OrdinalIgnoreCase) ? "" : "",
                        () => SetWidgetSetting(panelConfig.Id, instance.InstanceId, "preset",
                                               JsonSerializer.SerializeToElement(id)),
                        Detail: preset.Detail));
                }

                break;
            }

            case "weather":
            {
                if (Settings.WeatherSources.MovableSourceFor(_configStore.Current, instance)
                    is not { } sourceName) break;

                actions.Add(new PopoverAction("Change location…", "",
                    () => ChangeWeatherLocation(sourceName)));

                break;
            }
        }

        return actions;
    }

    /// <summary>
    /// Asks for a place and points the weather at it, from the band rather than from
    /// Settings.
    ///
    /// The dialog is deliberately ownerless. The only window that could own it here is a
    /// panel, every panel is WS_EX_NOACTIVATE, and a dialog owned by one of those cannot take
    /// focus properly -- the same reason the popover refuses to be owned by its panel.
    /// </summary>
    private void ChangeWeatherLocation(string sourceName)
    {
        try
        {
            var dialog = new Settings.LocationWindow(
                Settings.WeatherSources.LabelOf(_configStore.Current, sourceName),
                Settings.DesignTokens.Load());

            if (dialog.ShowDialog() != true || dialog.Chosen is not { } place) return;

            if (Settings.WeatherSources.MoveTo(this, sourceName, place) is { } message)
                _tray?.ShowMessage("Weather moved", message);
        }
        catch (Exception ex)
        {
            Log.Error("Changing the weather location from the panel failed", ex);
        }
    }

    /// <summary>
    /// Runs the action a widget invoked, as the <i>user</i> defined it.
    ///
    /// Everything security-relevant has already happened by the time this runs: the bridge
    /// verified a live, single-use, instance-bound gesture token the host minted from a
    /// click it injected itself, and checked the id against the widget's own manifest. What
    /// is left is the step that keeps the widget out of the decision entirely — the id is
    /// looked up in config, and only a binding found there can run. An unbound id does
    /// nothing, which is the correct behaviour and not an error.
    /// </summary>
    private void OnWidgetActionRequested(PanelConfig panelConfig, Widgets.WidgetActionRequest request)
    {
        var instance = panelConfig.Widgets.FirstOrDefault(w =>
            string.Equals(w.InstanceId, request.InstanceId, StringComparison.OrdinalIgnoreCase));

        if (instance is null) return;

        if (!instance.Actions.TryGetValue(request.ActionId, out var bindingText))
        {
            Log.Debug($"[{panelConfig.Id}] widget '{request.InstanceId}' invoked " +
                      $"'{request.ActionId}', which is not bound in config. Ignored.");
            return;
        }

        // Re-parsed rather than trusted: config is validated at load, but it is also the
        // file the user edits by hand while the app is running.
        if (Widgets.ActionBinding.Parse(bindingText) is not { } binding) return;

        Log.Info($"[{panelConfig.Id}] widget '{request.InstanceId}' action " +
                 $"'{request.ActionId}' -> {binding.Kind} {binding.Target}");

        DispatchBinding(panelConfig, request, binding);
    }

    /// <summary>
    /// Carries out an already-parsed, already-authorised binding.
    ///
    /// Split from the checks above so the two ways a binding can be reached — a widget's
    /// gesture-bound action, and a right-click the host resolved itself — run exactly the
    /// same code. What differs between them is who is allowed to ask, which is settled
    /// before either gets here.
    /// </summary>
    private void DispatchBinding(
        PanelConfig panelConfig, Widgets.WidgetActionRequest request, Widgets.ActionBinding binding)
    {
        switch (binding.Kind)
        {
            case Widgets.ActionBindingKind.OpenUrl:
                try
                {
                    System.Diagnostics.Process.Start(
                        new System.Diagnostics.ProcessStartInfo(binding.Target) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    Log.Error($"Opening '{binding.Target}' failed.", ex);
                }
                break;

            case Widgets.ActionBindingKind.Builtin:
                RunBuiltin(binding.Target, panelConfig, request.InstanceId);
                break;

            case Widgets.ActionBindingKind.Shell:
                RunShellBinding(panelConfig, request, binding.Target);
                break;

            case Widgets.ActionBindingKind.Display:
                ApplyDisplayMode(binding.Target);
                break;
        }
    }

    /// <summary>
    /// Runs a shell binding, but only one the user has approved for this exact command in
    /// this exact place.
    ///
    /// Being present in config is not consent. Config is a file people copy from templates
    /// and forums, and a widget's JavaScript can ask for any action its manifest declares —
    /// so without this gate a helpful-looking binding in a shared config would be arbitrary
    /// code execution one click after installing a widget. Refusal is loud rather than
    /// silent: the tray says an approval is waiting, because a command that does nothing
    /// with no explanation is its own kind of bug.
    /// </summary>
    private void RunShellBinding(PanelConfig panelConfig, Widgets.WidgetActionRequest request, string command)
    {
        if (_approvals is not { } approvals) return;

        var outcome = Widgets.CommandRunner.Run(
            approvals, panelConfig.Id, request.InstanceId, request.ActionId, command);

        if (outcome.Ran) return;

        // Loud, not silent. A click that does nothing is indistinguishable from a broken
        // widget, and the user cannot find the review UI without being told it exists.
        _tray?.ShowMessage("Command needs approval",
            $"'{request.ActionId}' is bound to a command Monitorly has not been allowed to " +
            "run. Open Settings > Commands to review it.");
    }

    /// <summary>
    /// Applies a named display mode and tells the band which one is now active.
    ///
    /// <para>The read-back is not decoration. A toggle that assumes its own write worked
    /// lies whenever the monitor was asleep, the cable was pulled, or DDC/CI is switched
    /// off in the panel's menu — all of which fail silently by design. Reading the value
    /// back means the cell shows the display's answer rather than our intention.</para>
    ///
    /// <para>Nothing polls. This runs on the click that caused the change and at startup,
    /// which covers every moment the user did something, and leaves the display cable quiet
    /// the rest of the time.</para>
    /// </summary>
    private void ApplyDisplayMode(string name)
    {
        var modes = _configStore.Current.DisplayModes;

        if (!modes.TryGetValue(name, out var mode))
        {
            // Loud, because a click that does nothing is indistinguishable from a broken
            // widget. The binding parser passes any well-formed name so that a mode can be
            // renamed without invalidating bindings; this is where that is paid for.
            Log.Warn($"No display mode named '{name}' is configured.");
            _tray?.ShowMessage("Display mode missing",
                $"This cell is bound to a display mode called '{name}', which is not in your " +
                "configuration. Add it under displayModes, or rebind the cell.");
            return;
        }

        // Off the UI thread: a DDC/CI exchange is tens of milliseconds per code and an HDR
        // switch renegotiates the display link, which is far too long to block the band's
        // rendering for.
        _ = Task.Run(() =>
        {
            var outcome = Display.MonitorControl.Apply(name, mode);

            if (!outcome.Applied)
            {
                _dispatcher.BeginInvoke(() => _tray?.ShowMessage(
                    "Display mode not applied", $"'{name}': {outcome.Reason}"));
            }

            PublishActiveDisplayMode();
        });
    }

    /// <summary>
    /// Reads which display mode is actually in force and pushes it to the band as
    /// <c>display:mode</c>, for any cell bound to it.
    ///
    /// Sent as an ordinary provider value because that is all a widget understands, and
    /// because a cell showing the display's state should not need a private channel to do
    /// it. No provider is registered for the address: values are matched to bindings by
    /// name, so publishing one directly is enough.
    /// </summary>
    private void PublishActiveDisplayMode()
    {
        var modes = _configStore.Current.DisplayModes;
        if (modes.Count == 0) return;

        _activeDisplayMode = Display.MonitorControl.ActiveWithin(modes, DisplayReadTimeout);
        PushDisplayMode();
    }

    /// <summary>How long anything waits on a single display read before giving up on it.</summary>
    private static readonly TimeSpan DisplayReadTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// When to try again after a display that would not say what mode it is in.
    ///
    /// A monitor is routinely unable to answer DDC/CI for several seconds after the desktop
    /// appears: the link is still negotiating, the driver is still starting, a KVM has not
    /// finished switching. The first attempt at sign-in therefore fails on a cold boot far
    /// more often than it does when the app is restarted by hand — which is exactly the
    /// difference between "works when I try it" and "broken every morning".
    ///
    /// Spread out rather than tight, because each attempt is traffic on a cable that may be
    /// feeding a game, and stopping the moment one succeeds.
    /// </summary>
    private static readonly TimeSpan[] DisplayReadRetries =
    [
        TimeSpan.Zero,
        TimeSpan.FromSeconds(3),
        TimeSpan.FromSeconds(8),
        TimeSpan.FromSeconds(20),
        TimeSpan.FromSeconds(45),
    ];

    /// <summary>Guards against two resolves overlapping, which would double the traffic.</summary>
    private int _resolvingDisplayMode;

    /// <summary>
    /// Establishes which display mode is in force, retrying while the display has nothing
    /// to say.
    ///
    /// <para>This is the whole fallback. The read is deliberately not on a timer — a
    /// recurring DDC/CI exchange against the monitor someone is gaming on is not worth the
    /// certainty — so without this a single failed read at sign-in left the cell blank for
    /// the rest of the session, with no way back short of restarting the app.</para>
    ///
    /// <para>Every attempt publishes what it found, so a late success corrects the cell
    /// rather than waiting for a click, and a genuine "cannot tell" still reaches the widget
    /// as an honest unknown.</para>
    /// </summary>
    private async Task ResolveDisplayModeAsync(string reason)
    {
        if (_configStore.Current.DisplayModes.Count == 0) return;

        // One at a time. Several of these events arrive together — a resume raises a power
        // change and a display-settings change within a second of each other — and running
        // the reads concurrently would just make the display answer more slowly.
        if (Interlocked.Exchange(ref _resolvingDisplayMode, 1) == 1) return;

        try
        {
            for (var attempt = 0; attempt < DisplayReadRetries.Length; attempt++)
            {
                if (_disposed) return;

                if (DisplayReadRetries[attempt] > TimeSpan.Zero)
                    await Task.Delay(DisplayReadRetries[attempt]);

                if (_disposed) return;

                var modes = _configStore.Current.DisplayModes;
                if (modes.Count == 0) return;

                _activeDisplayMode = Display.MonitorControl.ActiveWithin(modes, DisplayReadTimeout);
                PushDisplayMode();

                if (_activeDisplayMode is not null)
                {
                    // Said out loud every time, including the ordinary first-try case. The
                    // failure this retry exists for is invisible from the outside -- a cell
                    // showing no side looks the same as one nobody has clicked yet -- so the
                    // log is the only place the difference is recorded.
                    Log.Info($"Display mode is '{_activeDisplayMode}' " +
                             $"({reason}, attempt {attempt + 1} of {DisplayReadRetries.Length}).");
                    return;
                }

                Log.Debug($"The display did not say which mode it is in " +
                          $"({reason}, attempt {attempt + 1} of {DisplayReadRetries.Length}).");
            }

            Log.Warn($"The display never said which mode it is in ({reason}). The cell will " +
                     "show no side until it does, and a click still works.");
        }
        finally
        {
            Interlocked.Exchange(ref _resolvingDisplayMode, 0);
        }
    }

    /// <summary>
    /// The display mode last read, remembered so a renderer that starts later can be told
    /// what it missed without going back to the monitor.
    ///
    /// Reading is the expensive half — tens of milliseconds of I2C on a cable that may be
    /// feeding a game — so it happens when something changed, and this is what gets replayed
    /// to anything that was not listening at the time.
    /// </summary>
    private string? _activeDisplayMode;

    private void PushDisplayMode()
    {
        if (_configStore.Current.DisplayModes.Count == 0) return;

        var active = _activeDisplayMode;

        var value = new ProviderValue(
            "display:mode", active, Stale: active is null, DateTimeOffset.Now);

        _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (_disposed) return;

            foreach (var panel in _panels.Values)
            {
                panel.ViewModel.ApplyValues([value]);
                _ = panel.PushToWidgetsAsync([value]);
            }
        });
    }

    /// <summary>Every shell binding in config, whether approved or not, for the review UI.</summary>
    public IReadOnlyList<PendingCommand> CommandBindings()
    {
        var list = new List<PendingCommand>();

        foreach (var panel in _configStore.Current.Panels)
        foreach (var widget in panel.Widgets)
        foreach (var (actionId, text) in widget.Actions)
        {
            if (Widgets.ActionBinding.Parse(text) is not { Kind: Widgets.ActionBindingKind.Shell } b)
                continue;

            var id = Widgets.ApprovalStore.IdFor(panel.Id, widget.InstanceId, actionId, b.Target);
            list.Add(new PendingCommand(
                id, panel.Id, widget.InstanceId, actionId, b.Target,
                _approvals?.IsApproved(id) == true));
        }

        // Approvals for bindings that no longer exist are dropped here rather than
        // lingering as permissions for something the user deleted.
        _approvals?.PruneTo(list.Select(c => c.Id).ToHashSet(StringComparer.Ordinal));

        return list;
    }

    public void ApproveCommand(PendingCommand command) =>
        _approvals?.Approve(command.Id, $"{command.PanelId}/{command.InstanceId}/{command.ActionId}",
                            command.Command);

    public void RevokeCommand(PendingCommand command) => _approvals?.Revoke(command.Id);

    private void RunBuiltin(string verb, PanelConfig panelConfig, string instanceId)
    {
        switch (verb)
        {
            case "cutout:settings": OpenSettings(); break;
            case "cutout:next-template": CycleTemplate(panelConfig.Id); break;
            case "cutout:hide-widget": RemoveWidget(panelConfig.Id, instanceId); break;
            case "cutout:reload": ReloadNow(); break;
            case "cutout:pause": SetPaused(!_paused); break;
            default: Log.Warn($"Unknown built-in action '{verb}'."); break;
        }
    }

    /// <summary>Rotates the panel's template and persists it.</summary>
    public void CycleTemplate(string panelId)
    {
        var panelConfig = _configStore.Current.Panels.FirstOrDefault(p =>
            string.Equals(p.Id, panelId, StringComparison.OrdinalIgnoreCase));
        if (panelConfig is null) return;

        var all = Theming.Templates.All();
        var index = all.ToList().FindIndex(t =>
            string.Equals(t.Id, panelConfig.Template, StringComparison.OrdinalIgnoreCase));

        SetTemplate(panelId, all[(index + 1 + all.Count) % all.Count].Id);
    }

    /// <summary>
    /// Restyles a panel in place and persists the choice.
    ///
    /// The fingerprint update is the whole point, and the settings window did not have it.
    /// A template is part of the panel's config, so saving one makes the file watcher fire,
    /// and the reload compares the incoming panel against the fingerprint recorded when the
    /// panel was built. Restyling live without refreshing that record left the two
    /// disagreeing, so half a second after a restyle that cost nothing the reload tore the
    /// window down and built it again — AppBar re-registration and, on a widget panel, a
    /// WebView2 environment and seven cross-origin frames. The tray path always did this;
    /// the dropdown on Appearance did not, and its comment claimed otherwise.
    /// </summary>
    public void SetTemplate(string panelId, string templateId)
    {
        var config = _configStore.Current;
        var panelConfig = config.Panels.FirstOrDefault(p =>
            string.Equals(p.Id, panelId, StringComparison.OrdinalIgnoreCase));

        if (panelConfig is null ||
            string.Equals(panelConfig.Template, templateId, StringComparison.OrdinalIgnoreCase)) return;

        panelConfig.Template = templateId;

        // Apply live rather than waiting for the file watcher. Applying a template never
        // rebuilds the window, so the AppBar is untouched.
        if (_panels.TryGetValue(panelId, out var panel))
        {
            panel.ApplyTemplate(templateId);
            _panelFingerprints[panelId] = Fingerprint(panelConfig);
        }

        _configStore.Save(config);
        Log.Info($"[{panelId}] template -> {templateId}");
    }

    /// <summary>
    /// Changes one setting on one cell and shows it immediately, without rebuilding
    /// anything.
    ///
    /// The counterpart to <see cref="SetTemplate"/>, and it exists for the same reason.
    /// Every other route to a widget's settings went through the settings window, which
    /// saves and lets the file watcher work out what changed — and any difference in a
    /// panel's fingerprint means that panel is destroyed and built again: the AppBar is
    /// re-registered, a WebView2 environment is created from nothing, and one cross-origin
    /// frame per cell is loaded. For picking a different ambient that is several seconds of
    /// the whole band going away and coming back, to change one word in one cell's config.
    /// Worse than slow, it was lossy: widgets are only ever sent values that <i>changed</i>,
    /// so any cell whose reading is slow to move came back empty and stayed empty.
    ///
    /// So: mutate, apply live, refresh the fingerprint, and only then save. The watcher
    /// still fires, compares, finds nothing to do, and leaves the panel alone.
    ///
    /// Only for settings a widget can genuinely adopt in place. Changing which widget a cell
    /// runs, or how many cells there are, changes the shell document itself and is still a
    /// rebuild — see <see cref="RemoveWidget"/>.
    /// </summary>
    public void SetWidgetSetting(string panelId, string instanceId, string key, JsonElement value)
    {
        var config = _configStore.Current;
        var panelConfig = config.Panels.FirstOrDefault(p =>
            string.Equals(p.Id, panelId, StringComparison.OrdinalIgnoreCase));

        var instance = panelConfig?.Widgets.FirstOrDefault(w =>
            string.Equals(w.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase));

        if (panelConfig is null || instance is null) return;

        // Unchanged is not a no-op worth doing loudly, but it is worth not doing: a save
        // rewrites the file and wakes the watcher for nothing.
        //
        // Compared as raw text rather than with JsonElement.DeepEquals, which is .NET 9.
        // Adequate because everything that reaches here is a scalar written by this app —
        // the risk text comparison carries is 1.0 against 1.00, and no caller produces one.
        if (instance.Settings.TryGetValue(key, out var existing) &&
            string.Equals(existing.GetRawText(), value.GetRawText(), StringComparison.Ordinal))
            return;

        instance.Settings[key] = value;

        ApplyWidgetSettingsLive(panelConfig, instance, AffectsTile(key));

        _configStore.Save(config);
        Log.Info($"[{panelId}] widget '{instanceId}' setting '{key}' -> {value}");
    }

    /// <summary>
    /// Whether a setting is one the native tile displays, and so whether changing it means
    /// rebuilding the view model.
    ///
    /// These four are what <c>SettingsJsonFor</c> resolves from the address catalog and what
    /// a <see cref="WidgetTile"/> is built out of. Everything else — an ambient preset, a
    /// widget's own options — is the widget's business and reaches it on the settings
    /// channel without the tiles being touched.
    /// </summary>
    private static bool AffectsTile(string key) =>
        key is "label" or "unit" or "min" or "max";

    /// <summary>
    /// Re-applies cells whose settings a caller has already edited in the live graph, then
    /// saves once.
    ///
    /// For an edit that spans cells or panels — moving the weather renames every cell
    /// reading that source — where saving per cell would rewrite the file and wake the
    /// watcher once per rename.
    /// </summary>
    public void CommitWidgetSettings(IEnumerable<(string PanelId, string InstanceId)> touched)
    {
        var config = _configStore.Current;

        // Every caller of this is renaming cells, so the tiles do need rebuilding — but once
        // per panel, not once per cell. LoadWidgets rebuilds every tile on the panel, so
        // doing it per rename threw away and re-seeded the same view model N times, and N is
        // "how many cells read this weather source".
        var reloaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (panelId, instanceId) in touched)
        {
            var panelConfig = config.Panels.FirstOrDefault(p =>
                string.Equals(p.Id, panelId, StringComparison.OrdinalIgnoreCase));

            var instance = panelConfig?.Widgets.FirstOrDefault(w =>
                string.Equals(w.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase));

            if (panelConfig is null || instance is null) continue;

            ApplyWidgetSettingsLive(panelConfig, instance, reloadTiles: reloaded.Add(panelId));
        }

        _configStore.Save(config);
    }

    /// <summary>
    /// Shows a cell's edited settings on the band, and records that the panel now matches
    /// what config says.
    ///
    /// The fingerprint refresh is the load-bearing half. Without it the save that follows
    /// wakes the file watcher, the reload finds the panel's fingerprint no longer matches
    /// config, and it destroys and rebuilds the very panel this just updated in place — so
    /// the change would appear instantly and then cost a full rebuild half a second later
    /// anyway. Same trap <see cref="SetTemplate"/> documents.
    /// </summary>
    /// <param name="reloadTiles">
    /// Whether the native view model has to be rebuilt as well.
    ///
    /// Only for settings the <i>tile</i> reads — its label, unit or range. Rebuilding it
    /// constructs new WidgetTiles, and each one carries the last 180 samples of its value:
    /// the history the popover charts, which is now the only reason to right-click a CPU or
    /// GPU cell at all. Doing it unconditionally meant changing the ambient reset every
    /// other cell's chart to "collecting…", which is neither seamless nor "only that cell
    /// updates".
    /// </param>
    private void ApplyWidgetSettingsLive(
        PanelConfig panelConfig, WidgetInstance instance, bool reloadTiles)
    {
        if (!_panels.TryGetValue(panelConfig.Id, out var panel)) return;

        if (reloadTiles)
        {
            // The native tiles first, because the metadata the widget is about to be sent is
            // read off them — a setting that renames a cell has to reach the tile before the
            // push, or the widget is handed the label it is replacing.
            var display = ForDisplay(panelConfig, _hub?.CatalogIfBuilt);
            panel.ViewModel.LoadWidgets(display.Widgets, _hub?.CatalogIfBuilt);
            if (panel.ActiveTheme is not null) panel.ViewModel.ApplyTheme(panel.ActiveTheme);
            SeedFromSnapshot(panel.ViewModel);
            panel.ApplyLayout();
        }

        panel.PushWidgetSettings(instance);

        _panelFingerprints[panelConfig.Id] = Fingerprint(panelConfig);
    }

    private void RemoveWidget(string panelId, string instanceId)
    {
        var config = _configStore.Current;
        var panelConfig = config.Panels.FirstOrDefault(p =>
            string.Equals(p.Id, panelId, StringComparison.OrdinalIgnoreCase));
        if (panelConfig is null) return;

        var removed = panelConfig.Widgets.RemoveAll(w =>
            string.Equals(w.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase));
        if (removed == 0) return;

        if (_panels.TryGetValue(panelId, out var panel))
        {
            // What this machine can show, not what config asks for — the same filter
            // CreatePanel applies. Loading the raw list here put a cell that was hidden for
            // being unreadable back on a native-renderer panel as an unavailable tile.
            var display = ForDisplay(panelConfig, _hub?.CatalogIfBuilt);

            panel.ViewModel.LoadWidgets(display.Widgets, _hub?.CatalogIfBuilt);
            if (panel.ActiveTheme is not null) panel.ViewModel.ApplyTheme(panel.ActiveTheme);
            SeedFromSnapshot(panel.ViewModel);
            _panelFingerprints[panelId] = Fingerprint(panelConfig);

            // And the record of what is on screen, or the next catalog change compares
            // against a set still containing the widget just removed, decides the visible
            // set has changed, and rebuilds the whole panel — AppBar re-registration and a
            // fresh WebView2 environment — for a panel that is already correct.
            _shownWidgets[panelId] = ShownSet(display);

            // The HTML renderer lays every cell out when its document is built, so a
            // removed widget stays on screen -- and its interactive rects stay live over
            // it -- until the renderer is rebuilt. Rects are dropped first so the band
            // stops capturing clicks over the removed widget during the rebuild.
            if (panel.UsesWidgetRenderer && _widgetRegistry is not null)
            {
                panel.ForgetWidgetInstance(instanceId);
                _ = _dispatcher.BeginInvoke(DispatcherPriority.Background, async () =>
                {
                    try { await panel.RestartWidgetRendererAsync(_widgetRegistry, _appDataDir); }
                    catch (Exception ex) { Log.Error($"[{panelId}] renderer rebuild failed.", ex); }
                });
            }
        }

        _configStore.Save(config);
        Log.Info($"[{panelId}] widget '{instanceId}' removed.");
    }

    /// <summary>
    /// Re-applies widget metadata once the catalog exists, so labels, units and ranges
    /// resolve for panels that were created before it was built.
    /// </summary>
    private void ReseedPanelMetadata(IReadOnlyDictionary<string, AddressInfo> catalog)
    {
        // A panel built before the catalog existed showed everything, because nothing was
        // yet known to be missing. Now that it is, any panel whose visible set shrank has
        // to be rebuilt — the widget renderer lays its cells out once, so a widget cannot
        // be dropped from a running band in place.
        foreach (var panelConfig in _configStore.Current.Panels.ToList())
        {
            if (!_panels.ContainsKey(panelConfig.Id)) continue;

            var shown = ShownSet(ForDisplay(panelConfig, catalog));
            if (_shownWidgets.TryGetValue(panelConfig.Id, out var was) && was.SetEquals(shown)) continue;

            Log.Info($"[{panelConfig.Id}] rebuilding: showing {shown.Count} of " +
                     $"{panelConfig.Widgets.Count} cell(s), was {was?.Count.ToString() ?? "unknown"}.");
            DestroyPanel(panelConfig.Id);
            CreatePanel(panelConfig, MonitorResolver.Enumerate());
        }

        foreach (var (panelId, panel) in _panels)
        {
            var panelConfig = _configStore.Current.Panels
                .FirstOrDefault(p => string.Equals(p.Id, panelId, StringComparison.OrdinalIgnoreCase));
            if (panelConfig is null) continue;

            panel.ViewModel.LoadWidgets(ForDisplay(panelConfig, catalog).Widgets, catalog);
            if (panel.ActiveTheme is not null) panel.ViewModel.ApplyTheme(panel.ActiveTheme);
            SeedFromSnapshot(panel.ViewModel);
            panel.ApplyLayout();

            // The HTML widgets need the same correction. Re-seeding only the tiles left a
            // widget bound with no explicit label showing its own instance id — which for
            // anything added from the Data tab is the address slug, e.g.
            // "SENSOR-MEMORY-MEMORY-USED-DATA".
            panel.PushResolvedMetadataToWidgets();

            // ...and their values, which is the difference between a labelled cell and a
            // labelled empty cell.
            //
            // A panel rebuilt while the providers were also restarting seeded nothing at
            // all. ApplyReloadedConfig starts the provider restart first, and
            // RestartProvidersAsync clears _hub *before* its first await — so the panel
            // loop below it runs with no hub, and every seed in CreatePanel is skipped by
            // its own null check. The renderer then comes up empty and stays empty: widgets
            // are only ever sent values that *changed*, the one-shot snapshot seed has
            // already been skipped, and nothing retries. Any cell whose address is slow to
            // move — weather on a ten-minute poll above all — is blank for the rest of the
            // session, which is exactly the reported "it resetted, then there is no data at
            // all". This runs after the catalog is built, by which point the new hub exists,
            // and so is the retry that path never had.
            if (_hub is { } hub)
            {
                var seed = hub.Snapshot().Values.ToList();
                if (seed.Count > 0) _ = panel.PushToWidgetsAsync(seed);
            }
        }

        Log.Debug($"Panel metadata re-seeded from {catalog.Count} address(es).");
    }

    /// <summary>
    /// Builds the address catalog off the UI thread and re-seeds every panel from it, so
    /// widgets pick up labels, units and ranges.
    ///
    /// Runs at startup after the panels are already on screen — hardware enumeration must
    /// never delay the band appearing — and again whenever a provider's address set
    /// changes. Coalesced, because a provider that flaps would otherwise queue a hardware
    /// walk per poll and the build takes the sensor provider's lock.
    ///
    /// Coalescing is a <b>dirty flag re-checked on completion</b>, not a "build already in
    /// flight, ignore this" guard. The hub drops the cached catalog and <i>then</i> raises
    /// the event, so a request arriving mid-build refers to data the running build has
    /// already passed: swallowing it would let that build write its pre-change snapshot
    /// back into the cache with the drop signal consumed, and nothing would rebuild until
    /// an unrelated topology change.
    /// </summary>
    private void RebuildCatalogAndReseed()
    {
        if (_hub is not { } hub || _disposed) return;

        Interlocked.Exchange(ref _catalogDirty, 1);
        if (Interlocked.Exchange(ref _catalogBuilding, 1) == 1) return;

        BuildOnce(hub);
    }

    private void BuildOnce(ProviderHub hub)
    {
        Interlocked.Exchange(ref _catalogDirty, 0);

        _ = hub.BuildCatalogAsync().ContinueWith(t =>
        {
            if (t.IsFaulted) Log.Error("Catalog build failed", t.Exception);
            else _dispatcher.BeginInvoke(() => { if (!_disposed) ReseedPanelMetadata(t.Result); });

            // Anything that came in while this build was running referred to state it never
            // saw, so run one more pass rather than dropping the edge.
            //
            // Release first, then re-check, then re-acquire. Checking before releasing
            // leaves a window where a request sets the dirty flag, sees a build in flight,
            // returns -- and then this clears `building`, stranding the flag with nobody to
            // act on it. Losing a rebuild is the bug; an occasional redundant one is not.
            Interlocked.Exchange(ref _catalogBuilding, 0);

            if (_disposed) return;

            if (Interlocked.Exchange(ref _catalogDirty, 0) == 1
                && Interlocked.Exchange(ref _catalogBuilding, 1) == 0)
            {
                BuildOnce(hub);
            }
        }, TaskScheduler.Default);
    }

    private int _catalogBuilding;
    private int _catalogDirty;

    private void SeedFromSnapshot(PanelViewModel vm)
    {
        if (_hub is null) return;
        var seed = _hub.Snapshot().Values.ToList();
        if (seed.Count > 0) vm.ApplyValues(seed);
    }

    // --------------------------------------------------------- system watchers

    /// <summary>
    /// Global system hooks. These must exist at the host level, not on a panel window:
    /// the cases that matter most are precisely the ones where no panel window exists
    /// (monitor absent at startup, every display gone during an RDP disconnect).
    /// </summary>
    private void StartSystemWatchers()
    {
        _topologyDebounce = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            // A display change storms events; one settle is enough, and it must be
            // longer than the AppBar's own 250ms debounce so the two do not interleave.
            Interval = TimeSpan.FromMilliseconds(600)
        };
        _topologyDebounce.Tick += (_, _) =>
        {
            _topologyDebounce!.Stop();
            RefreshTopology("display-settings-changed");
        };

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _messageWindow = new SystemMessageWindow();
        _messageWindow.DisplayPowerChanged += (_, off) =>
        {
            _displayOff = off;
            Log.Info($"Display {(off ? "off" : "on")}; idle={ShouldIdle}.");
            _dispatcher.BeginInvoke(ApplyIdleState);

            // A panel that has just woken can say what mode it is in, and may have been
            // changed from its own menu while the screen was off. This is an event, not a
            // poll: it costs one read at the moment the answer can have changed.
            if (!off) _ = ResolveDisplayModeAsync("display-on");
        };
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        _dispatcher.BeginInvoke(() =>
        {
            _topologyDebounce?.Stop();
            _topologyDebounce?.Start();
        });
    }

    /// <summary>
    /// Re-resolves every panel against the current display set. Panels whose monitor
    /// has gone are torn down and parked; parked panels whose monitor has returned are
    /// recreated. Hiding a panel whose monitor vanished is not enough — its AppBar
    /// reservation must be released too.
    /// </summary>
    private void RefreshTopology(string reason)
    {
        if (_disposed) return;

        var monitors = MonitorResolver.Enumerate();
        Log.Info($"Topology refresh ({reason}): {monitors.Count} display(s).");

        // A display that has just appeared, come back from sleep or finished switching
        // behind a KVM is a display that can now be asked what mode it is in — and one
        // whose answer may have changed while it was away. Covers the resume path too,
        // which arrives here as "power-resume".
        _ = ResolveDisplayModeAsync(reason);

        // Hardware may have changed underneath the sensor provider.
        _hub?.InvalidateCatalog();

        foreach (var panelId in _panels.Keys.ToList())
        {
            var panel = _panels[panelId];
            var panelConfig = _configStore.Current.Panels
                .FirstOrDefault(p => string.Equals(p.Id, panelId, StringComparison.OrdinalIgnoreCase));

            if (panelConfig is null) continue;

            if (MonitorResolver.Resolve(panelConfig.Monitor?.DevicePath, monitors) is null)
            {
                Log.Warn($"[{panelId}] its display is gone; releasing the reservation and parking.");
                DestroyPanel(panelId);
                _pendingPanels[panelId] = panelConfig;
            }
            else
            {
                panel.RefreshMonitorGeometry(reason);
            }
        }

        foreach (var (panelId, panelConfig) in _pendingPanels.ToList())
        {
            if (MonitorResolver.Resolve(panelConfig.Monitor?.DevicePath, monitors) is null) continue;

            Log.Info($"[{panelId}] its display is back; recreating.");
            CreatePanel(panelConfig, monitors);
            _panelFingerprints[panelId] = Fingerprint(panelConfig);
        }
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        var locked = e.Reason is SessionSwitchReason.SessionLock
                                or SessionSwitchReason.ConsoleDisconnect
                                or SessionSwitchReason.RemoteDisconnect;
        var unlocked = e.Reason is SessionSwitchReason.SessionUnlock
                                or SessionSwitchReason.ConsoleConnect
                                or SessionSwitchReason.RemoteConnect;

        if (!locked && !unlocked) return;

        _sessionLocked = locked;
        Log.Info($"Session {e.Reason}; idle={ShouldIdle}.");

        _dispatcher.BeginInvoke(() =>
        {
            ApplyIdleState();
            // Reconnecting brings displays back, often with different device paths.
            if (unlocked) RefreshTopology("session-reconnect");
        });
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        Log.Info("Resume from sleep.");
        _dispatcher.BeginInvoke(() => RefreshTopology("power-resume"));
    }

    /// <summary>
    /// Nobody is looking at the panel while the session is locked or the display is
    /// off. An always-on panel that keeps polling and repainting through the night is
    /// a battery and thermals bug, not a feature.
    /// </summary>
    private bool ShouldIdle => _sessionLocked || _displayOff;

    /// <summary>
    /// Whether a panel belongs on screen, decided from every input at once.
    ///
    /// Three things hide a panel — the user paused it, the session went idle, or a
    /// fullscreen application appeared and this panel is set to hide for one — and each used
    /// to set visibility from its own input alone, so whichever fired last won.
    ///
    /// <para>
    /// Both halves of that were reachable. Pause the panel, then quit a fullscreen game: the
    /// watcher fired, the Hide policy called SetPanelVisible(true), and a paused panel came
    /// back. Or, with a game running and the panel hidden for it, lock and unlock the
    /// session: the idle handler consulted pause and idle but never fullscreen, and put the
    /// band over the still-fullscreen game.
    /// </para>
    /// </summary>
    private bool ShouldShow(PanelWindow panel)
    {
        if (_paused || ShouldIdle) return false;

        return PolicyFor(panel) != FullscreenPolicy.Hide || _fullscreen?.IsFullscreenActive != true;
    }

    private FullscreenPolicy PolicyFor(PanelWindow panel) =>
        _configStore.Current.Panels
            .FirstOrDefault(p => string.Equals(p.Id, panel.PanelId, StringComparison.OrdinalIgnoreCase))
            ?.FullscreenPolicy
        ?? FullscreenPolicy.ReassertTopmost;

    private void ApplyVisibility()
    {
        foreach (var panel in _panels.Values) panel.SetPanelVisible(ShouldShow(panel));
    }

    private void ApplyIdleState() => ApplyVisibility();

    // ------------------------------------------------------------- fullscreen

    private void OnFullscreenChanged(object? sender, bool fullscreenActive)
    {
        // Hide is handled by the shared rule; the watcher's state is one of its inputs.
        ApplyVisibility();

        // Reasserting is not about visibility at all — it puts a panel that a fullscreen
        // window pushed down the z-order back on top, which only makes sense once the
        // fullscreen window has gone.
        if (fullscreenActive) return;

        foreach (var panel in _panels.Values)
        {
            if (PolicyFor(panel) == FullscreenPolicy.ReassertTopmost) panel.ReassertTopmost();
        }
    }

    // ------------------------------------------------------------ tray actions

    public bool IsPaused => _paused;

    public void SetPaused(bool paused)
    {
        _paused = paused;

        // Unpausing does not mean "show": the session may be locked, or a fullscreen game
        // may be running with this panel set to hide for one.
        ApplyVisibility();
        Log.Info($"Paused: {paused}");
    }

    public void ReloadNow()
    {
        var result = _configStore.Load();
        if (result.Ok) ApplyReloadedConfig(result.Config!);
        else _tray?.ShowConfigError(result.Errors);
    }

    private Settings.SettingsWindow? _settings;

    /// <summary>
    /// Centres a window on the monitor its panel lives on, inside that monitor's work
    /// area.
    ///
    /// WPF's CenterScreen centres on the primary display, which is wrong for this app:
    /// a settings window for a panel on a secondary monitor should not appear over
    /// whatever is fullscreen on the user's main screen. The panel's own display is
    /// where the user is already looking.
    /// </summary>
    private void PlaceOnPanelMonitor(Window window, string? panelId = null)
    {
        var panel = panelId is not null && _panels.TryGetValue(panelId, out var byId)
            ? byId
            : _panels.Values.FirstOrDefault();

        var monitor = panel?.Monitor
                      ?? MonitorResolver.Enumerate().FirstOrDefault(m => m.IsPrimary);
        if (monitor is null) return;

        window.WindowStartupLocation = WindowStartupLocation.Manual;

        var scale = monitor.Scale;
        var waLeft = monitor.WorkArea.Left / scale;
        var waTop = monitor.WorkArea.Top / scale;
        var waWidth = monitor.WorkArea.Width / scale;
        var waHeight = monitor.WorkArea.Height / scale;

        var w = window.Width > 0 ? window.Width : 560;
        var h = window.Height > 0 ? window.Height : 470;

        // Clamp so a window taller than a portrait monitor's work area still lands inside it.
        window.Left = waLeft + Math.Max(0, (waWidth - w) / 2);
        window.Top = waTop + Math.Max(0, (waHeight - h) / 2);
        window.Height = Math.Min(h, waHeight);
        window.Width = Math.Min(w, waWidth);
    }

    /// <summary>
    /// Opens the settings window, or brings the existing one forward. Single instance:
    /// two windows editing the same config object would race each other's saves.
    /// </summary>
    public void OpenSettings()
    {
        if (_settings is not null)
        {
            _settings.Activate();
            return;
        }

        try
        {
            _settings = new Settings.SettingsWindow(this);
            _settings.Closed += (_, _) => _settings = null;
            PlaceOnPanelMonitor(_settings);
            _settings.Show();
            _settings.Activate();
        }
        catch (Exception ex)
        {
            Log.Error("Settings window failed to open", ex);
            _settings = null;
        }
    }

    public void OpenConfigInEditor()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = _configStore.Path,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Error($"Could not open {_configStore.Path}", ex);
        }
    }

    /// <summary>
    /// The folder holding config, logs, widgets and the browser's user data — everything an
    /// uninstall deliberately leaves behind, so the user needs to be able to find it.
    /// </summary>
    public string AppDataDir => _appDataDir;

    public void OpenAppDataFolder()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = _appDataDir,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Error($"Could not open {_appDataDir}", ex);
        }
    }

    public void OpenLogFolder()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Log.LogDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Error("Could not open the log folder", ex);
        }
    }

    /// <summary>Diagnostic counters used to verify the M1 no-flicker criterion.</summary>
    public string FlickerReport()
    {
        var lines = _panels.Values.Select(p =>
        {
            var ab = p.AppBar;
            return ab is null
                ? $"[{p.PanelId}] no AppBar"
                : $"[{p.PanelId}] ABN_POSCHANGED={ab.PosChangedCount} " +
                  $"repositions={ab.RepositionCount} suppressed={ab.SuppressedCount} rect={ab.CurrentRect}";
        });
        return string.Join(Environment.NewLine, lines);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        Log.Info("Shutting down.");

        // SystemEvents holds static handlers; failing to detach leaks this host and can
        // fire callbacks into a half-disposed object during shutdown.
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _topologyDebounce?.Stop();
        _messageWindow?.Dispose();

        _fullscreen?.Dispose();
        _tray?.Dispose();
        _configStore.Dispose();

        // Panels must close before the process exits so every AppBar issues ABM_REMOVE
        // and the user's work area is restored. Skipping this leaves a permanently
        // shrunk desktop until the next Explorer restart.
        foreach (var panel in _panels.Values.ToList())
        {
            try { panel.Close(); }
            catch (Exception ex) { Log.Error($"[{panel.PanelId}] close failed", ex); }
        }
        _panels.Clear();

        if (_hub is not null) await _hub.DisposeAsync();

        Log.Info("Shutdown complete.");
        Log.Shutdown();
    }
}
