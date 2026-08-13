using System.Text.Json;
using System.Windows;
using Cutout.Diagnostics;
using Cutout.Providers;
using Cutout.Shell;

namespace Cutout.Widgets;

/// <summary>
/// Renders a panel's widgets in a composition-hosted WebView2.
///
/// Owns the shell document, the per-widget frames, and the push of provider values down
/// to each widget. Cell geometry is reported back up by the shell, so interactive-rect
/// clamping and popover anchoring use real layout rather than assumptions about it.
/// </summary>
public sealed class WidgetPanelHost : IAsyncDisposable
{
    private readonly CompositionWebHost _web;
    private readonly WidgetRegistry _registry;
    private readonly WidgetBridge _bridge = new();

    private readonly Dictionary<string, InstalledWidget> _byInstance = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Rect> _cells = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Per instance, every declared input and the address it is bound to.
    ///
    /// The name has to be kept. This used to store addresses only, and the lookup that
    /// mapped a value back to an input name returned the constant "value" — so a widget
    /// declaring several inputs received every one of them under the same key, each
    /// overwriting the last. Anything needing more than one number could not work, which
    /// no bundled widget happened to do.
    /// </summary>
    private readonly Dictionary<string, List<WidgetInputBinding>> _inputsByInstance =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly record struct WidgetInputBinding(string Input, string Address);

    /// <summary>Each instance's config, so its settings can be re-merged and re-sent.</summary>
    private readonly Dictionary<string, Config.WidgetInstance> _configByInstance =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<WidgetRect>> _rectsByInstance = new(StringComparer.OrdinalIgnoreCase);

    private bool _ready;

    /// <summary>
    /// A settings push that arrived before the renderer was ready, held until it is.
    ///
    /// The catalog is built off the UI thread while the browser is still navigating, so
    /// the resolved-metadata push routinely lands in that window. Dropping it left every
    /// widget bound to an unlabelled address showing its own instance id — the address
    /// slug — for the rest of the session, because nothing rebuilds the catalog again.
    /// </summary>
    private IReadOnlyDictionary<string, ResolvedMetadata>? _pendingMetadata;

    /// <summary>Diagnostic: when set, served HTML is written here for inspection.</summary>
    public string? DumpServedHtmlTo { get; set; }

    public WidgetBridge Bridge => _bridge;
    public bool IsReady => _ready;

    /// <summary>Raised when the browser process dies, so the panel can fall back.</summary>
    public event EventHandler? RendererLost;

    /// <summary>
    /// Raised whenever <see cref="InteractiveRects"/> changes. The overlay uses it to know
    /// that the rects it is hit-testing against describe the current geometry.
    /// </summary>
    public event EventHandler? LayoutChanged;

    /// <summary>Interactive rects, already clamped to their widgets' cells.</summary>
    public IReadOnlyList<WidgetRect> InteractiveRects { get; private set; } = [];

    /// <summary>
    /// Every cell's rect, in the same host units as <see cref="InteractiveRects"/>.
    ///
    /// Distinct from the interactive rects, and deliberately so: those are the regions a
    /// widget <i>asked</i> to receive the pointer in, and most widgets ask for none. These
    /// are simply where each cell is, which the shell reports for all of them regardless.
    ///
    /// The host needs both because they answer different questions. "Should the band capture
    /// the cursor here" is the interactive set, and widening it would break the contract that
    /// makes the band safe to live under — the weather widget goes out of its way to report
    /// nothing so that it never takes a click. "Which cell did the user just right-click" is
    /// this one, and it has to include cells that take no clicks at all, because those are
    /// exactly the ones the contextual menu is for.
    /// </summary>
    public IReadOnlyList<WidgetRect> CellRects { get; private set; } = [];

    /// <summary>
    /// Publishes the interactive rects in the host's own units.
    ///
    /// Everything the page reports — cell layout and widget rects alike — is in CSS pixels,
    /// and clamping happens entirely in that space, so it stays internally consistent. But
    /// the overlay hit-tests against client coordinates from <c>ScreenToClient</c>, which
    /// are physical. This is the one boundary where the two meet, so the conversion belongs
    /// here and nowhere else.
    ///
    /// At 100% the units coincide and the bug is invisible — measured on a 125% display, a
    /// widget filling a 600px band reported 464px, so every widget was clickable across
    /// only the left 80% of itself, with the remainder passing clicks to the desktop.
    ///
    /// The scale is read live rather than cached: WebView2 updates it when the window moves
    /// to a display with different DPI, and that move goes through Follow, which triggers a
    /// fresh report and lands back here.
    /// </summary>
    private void RebuildInteractiveRects()
    {
        var scale = _web.RasterizationScale;

        InteractiveRects = Scaled(_rectsByInstance.Values.SelectMany(r => r), scale);

        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Re-publishes <see cref="CellRects"/> after the shell reports a new layout.</summary>
    private void RebuildCellRects() =>
        CellRects = Scaled(
            _cells.Select(kv => new WidgetRect(kv.Key, kv.Value.X, kv.Value.Y,
                                               kv.Value.Width, kv.Value.Height)),
            _web.RasterizationScale);

    private static IReadOnlyList<WidgetRect> Scaled(IEnumerable<WidgetRect> rects, double scale) =>
        scale is > 0.999 and < 1.001
            ? [.. rects]
            : [.. rects.Select(r => r with
              {
                  X = r.X * scale,
                  Y = r.Y * scale,
                  Width = r.Width * scale,
                  Height = r.Height * scale,
              })];

    /// <summary>
    /// Drops every trace of an instance that is no longer on the panel.
    ///
    /// Removing a widget from config previously left its rects behind, so the band went on
    /// capturing clicks over a region with nothing in it.
    /// </summary>
    public void ForgetInstance(string instanceId)
    {
        _byInstance.Remove(instanceId);
        _inputsByInstance.Remove(instanceId);

        // The cell goes the same way as the interactive rects, and for the same reason one
        // step further along: leaving it would offer a contextual menu for a widget that is
        // no longer on the band.
        if (_cells.Remove(instanceId)) RebuildCellRects();

        if (_rectsByInstance.Remove(instanceId)) RebuildInteractiveRects();
    }

    private readonly string _appDataDir;
    private WidgetContentServer? _serverInstance;

    public WidgetPanelHost(nint hwnd, string appDataDir, WidgetRegistry registry)
    {
        _registry = registry;
        _appDataDir = appDataDir;
        _web = new CompositionWebHost(hwnd, Path.Combine(appDataDir, "webview"));

        // Merge per instance rather than replace. Each widget reports only its own rects,
        // so assigning wholesale meant the last widget to report erased every other
        // widget's interactive regions.
        //
        // A report replaces that instance's entry outright, including when it is empty:
        // the report is the widget's complete current state, not an addition to it.
        _bridge.LayoutReported += (_, report) =>
        {
            if (report.Rects.Count == 0) _rectsByInstance.Remove(report.InstanceId);
            else _rectsByInstance[report.InstanceId] = [.. report.Rects];

            RebuildInteractiveRects();
        };
    }

    /// <summary>
    /// Label, unit and range resolved from the bound address, per instance.
    ///
    /// Supplied by the panel rather than recomputed here, so both renderers get their
    /// metadata from the same place: these come straight off the native tiles, which have
    /// always done this resolution. Without them the promise in the README — bind a widget
    /// to an address and the label, unit and range fill themselves in — held only for the
    /// native renderer. An HTML widget saw the raw settings object and nothing else, so a
    /// widget added from the Data tab, which writes no label at all, displayed its own
    /// instance id: "SENSOR-MEMORY-MEMORY-USED-DATA".
    /// </summary>
    public sealed record ResolvedMetadata(string? Label, string? Unit, double? Min, double? Max);

    public async Task<bool> InitialiseAsync(
        IReadOnlyList<Config.WidgetInstance> instances,
        bool horizontal,
        int widthPx,
        int heightPx,
        string themeJson,
        IReadOnlyDictionary<string, ResolvedMetadata>? metadata = null,
        string align = "start")
    {
        if (!await _web.InitialiseAsync(widthPx, heightPx)) return false;

        var placements = new List<WidgetShell.Placement>();
        var bindings = new List<WidgetInstanceBinding>();
        var order = 0;

        foreach (var instance in instances)
        {
            if (!_registry.Widgets.TryGetValue(instance.WidgetId, out var widget))
            {
                Log.Warn($"Widget '{instance.WidgetId}' (instance '{instance.InstanceId}') is not installed.");
                continue;
            }

            _byInstance[instance.InstanceId] = widget;
            _configByInstance[instance.InstanceId] = instance;
            _inputsByInstance[instance.InstanceId] =
                [.. instance.Inputs.Select(i => new WidgetInputBinding(i.Key, i.Value))];

            var binding = new WidgetInstanceBinding(
                instance.InstanceId, widget,
                SettingsJsonFor(instance, metadata));
            bindings.Add(binding);
            placements.Add(new WidgetShell.Placement(
                binding, order++, instance.Percent, instance.Border));
        }

        if (placements.Count == 0)
        {
            Log.Warn("No installed widgets matched this panel's configuration.");
            return false;
        }

        // The runtime is injected into each served HTML document rather than through
        // AddScriptToExecuteOnDocumentCreated, which does not reach these frames.
        _serverInstance = new WidgetContentServer(bindings)
        {
            ShellDocument = WidgetShell.BuildDocument(placements, horizontal, align),
            DumpServedHtmlTo = DumpServedHtmlTo
        };

        if (DumpServedHtmlTo is { } dumpDir)
        {
            Directory.CreateDirectory(dumpDir);
            File.WriteAllText(Path.Combine(dumpDir, "shell.served.html"), _serverInstance.ShellDocument!);
        }
        _serverInstance.Attach(_web.WebView!);

        // Now that frames actually load, inject each instance's runtime into its own
        // origin. The earlier conclusion that this never reaches frames was wrong — it
        // was measured while frames were failing to load for an unrelated reason.
        foreach (var binding in bindings)
        {
            await _web.WebView!.AddScriptToExecuteOnDocumentCreatedAsync(
                $$"""
                (() => {
                  if (location.origin !== {{JsonSerializer.Serialize(binding.Origin)}}) return;
                  {{WidgetShell.BuildWidgetFrameScript(binding.InstanceId, binding.SettingsJson)}}
                })();
                """);
        }

        _web.MessageReceived += OnShellMessage;
        _web.ProcessFailed += (_, e) =>
        {
            Log.Error($"Widget renderer process failed ({e.ProcessFailedKind}); reporting loss.");
            _ready = false;
            RendererLost?.Invoke(this, EventArgs.Empty);
        };

        var done = new TaskCompletionSource<bool>();
        _web.WebView!.NavigationCompleted += (_, e) => done.TrySetResult(e.IsSuccess);
        _web.WebView.Navigate($"{WidgetShell.ShellOrigin}/index.html");

        _ready = await done.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Log.Info($"Widget panel host {(_ready ? "ready" : "failed")} with {placements.Count} widget(s).");

        if (_ready && _pendingMetadata is { } pending)
        {
            _pendingMetadata = null;
            await PushSettingsAsync(pending);
        }

        return _ready;
    }

    private void OnShellMessage(object? sender, string json)
    {
        try
        {
            Log.Trace($"shell -> host: {(json.Length > 160 ? json[..160] + "..." : json)}");

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("kind", out var kindProperty)) return;

            switch (kindProperty.GetString())
            {
                case "cellLayout":
                    if (!root.TryGetProperty("rects", out var rects)) return;
                    foreach (var r in rects.EnumerateArray())
                    {
                        var id = r.GetProperty("instanceId").GetString();
                        if (id is null) continue;
                        _cells[id] = new Rect(
                            r.GetProperty("x").GetDouble(), r.GetProperty("y").GetDouble(),
                            r.GetProperty("width").GetDouble(), r.GetProperty("height").GetDouble());
                    }
                    RebuildCellRects();
                    break;

                case "fromWidget":
                    // The shell stamps the sender from the frame the message actually came
                    // from, so this id is trustworthy in a way a self-declared one is not.
                    var instanceId = root.GetProperty("instanceId").GetString();
                    if (instanceId is null || !_byInstance.TryGetValue(instanceId, out var widget)) return;

                    var cell = _cells.TryGetValue(instanceId, out var c) ? c : new Rect(0, 0, 0, 0);
                    _bridge.HandleMessage(widget, instanceId, root.GetProperty("message").GetRawText(), cell);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Debug($"Shell message handling failed: {ex.Message}");
        }
    }

    /// <summary>Pushes changed values to whichever widgets are bound to them.</summary>
    public async Task PushValuesAsync(IReadOnlyList<ProviderValue> changed)
    {
        if (!_ready || _web.WebView is null) return;

        foreach (var (instanceId, inputs) in _inputsByInstance)
        {
            // Keyed by input name, so a widget declaring value, code and wind receives
            // three distinct keys. Built by walking the bindings rather than the values,
            // because two inputs may legitimately point at the same address and both are
            // entitled to it.
            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            var stale = new Dictionary<string, bool>(StringComparer.Ordinal);

            foreach (var binding in inputs)
            {
                var match = changed.FirstOrDefault(v =>
                    string.Equals(v.Address, binding.Address, StringComparison.OrdinalIgnoreCase));

                if (match is null) continue;

                values[binding.Input] = match.Value;
                if (match.Stale) stale[binding.Input] = true;
            }

            if (values.Count == 0) continue;

            var payload = JsonSerializer.Serialize(new { channel = "data", value = values });
            await Execute($"window.__cutoutToWidget({JsonSerializer.Serialize(instanceId)}, {payload})");

            if (stale.Count > 0)
            {
                var stalePayload = JsonSerializer.Serialize(new { channel = "stale", value = stale });
                await Execute($"window.__cutoutToWidget({JsonSerializer.Serialize(instanceId)}, {stalePayload})");
            }
        }
    }

    /// <summary>
    /// A widget's settings, with anything it did not specify filled in from the address it
    /// is bound to.
    ///
    /// Explicit settings always win — this only supplies what is missing, exactly as the
    /// native tiles do. Nothing is invented: if the catalog has no metadata for the address,
    /// the widget gets what the user wrote and nothing more.
    /// </summary>
    internal static string SettingsJsonFor(
        Config.WidgetInstance instance,
        IReadOnlyDictionary<string, ResolvedMetadata>? metadata)
    {
        var merged = new Dictionary<string, JsonElement>(instance.Settings, StringComparer.OrdinalIgnoreCase);

        /*
          Nothing is invented, and a blank is not an answer.

          An address the catalog knows nothing about resolves to an empty unit rather than a
          null one, and an empty string is a value: it lands in the payload, the widget's own
          `?? '°C'` never fires, and the temperature loses its degree sign. The widget was
          right and the host overrode it with nothing at all.

          So a whitespace-only string counts as absent, exactly as null does. The rule this
          method promises — explicit settings win, this only supplies what is missing — is
          unchanged; what changes is that "" stops counting as something to supply. A widget
          that genuinely wants no unit says so in its own config, where an empty string is
          deliberate rather than a gap in a catalog.
        */
        void Fill(string key, object? value)
        {
            if (value is null || merged.ContainsKey(key)) return;
            if (value is string text && string.IsNullOrWhiteSpace(text)) return;

            merged[key] = JsonSerializer.SerializeToElement(value);
        }

        if (metadata is not null && metadata.TryGetValue(instance.InstanceId, out var resolved))
        {
            Fill("label", resolved.Label);
            Fill("unit", resolved.Unit);
            Fill("min", resolved.Min);
            Fill("max", resolved.Max);
        }

        // Layout, not a widget setting — but the frame script reads it from here, because
        // that is the one channel every widget has whether or not it loads the kit.
        // Written last so a widget cannot override it from its own config.
        merged["border"] = JsonSerializer.SerializeToElement(instance.Border);

        return JsonSerializer.Serialize(merged);
    }

    /// <summary>
    /// Re-sends each widget's settings with freshly resolved address metadata.
    ///
    /// Needed because the catalog does not exist when the panel is built — enumerating it
    /// walks the hardware tree, so it is deliberately deferred and the panel appears first.
    /// The widget renderer therefore starts with whatever the tiles could work out with no
    /// catalog, which for a binding carrying no explicit label is its instance id. This is
    /// the correction that arrives a moment later, on the same 'settings' channel the
    /// runtime already exposes for a user editing config.
    /// </summary>
    public async Task PushSettingsAsync(IReadOnlyDictionary<string, ResolvedMetadata> metadata)
    {
        if (!_ready || _web.WebView is null)
        {
            // Held rather than dropped; InitialiseAsync replays it once the shell loads.
            _pendingMetadata = metadata;
            return;
        }

        foreach (var (instanceId, instance) in _configByInstance)
        {
            if (!metadata.ContainsKey(instanceId)) continue;

            var payload = $"{{\"channel\":\"settings\",\"value\":{SettingsJsonFor(instance, metadata)}}}";
            Log.Debug($"settings -> {instanceId}: {payload}");
            await Execute($"window.__cutoutToWidget({JsonSerializer.Serialize(instanceId)}, {payload})");
        }
    }

    /// <summary>
    /// Sends one widget its settings, so a single cell can change without the panel being
    /// torn down and rebuilt.
    ///
    /// The instance arrives as a <b>parameter</b> rather than being looked up in
    /// <see cref="_configByInstance"/>, and that is the whole point. Every reload replaces
    /// <c>ConfigStore.Current</c> with a freshly deserialized graph — including the reload
    /// the caller's own save triggers, which the fingerprint check then correctly suppresses.
    /// The panel survives that, still holding instances from the graph before it, so the map
    /// here goes stale the first time anything saves. Reading from it would serialize the
    /// value as it was one edit ago: change the ambient twice and the band shows the first
    /// choice, then the second, always one behind.
    ///
    /// The map is refreshed on the way past for the same reason in reverse — a later
    /// catalog-driven <see cref="PushSettingsAsync"/> serializes from it, and a stale entry
    /// there would quietly undo this change the next time AIDA64 started or a display moved.
    ///
    /// The full settings object is sent, never a patch of the one key that changed. The
    /// frame script derives its injected stylesheet from <c>border</c> on every settings
    /// message, and the kit's <c>bindSettings</c> replaces rather than merges — so a partial
    /// push reads as "the user cleared everything else".
    /// </summary>
    public async Task PushSettingsForAsync(
        Config.WidgetInstance instance,
        IReadOnlyDictionary<string, ResolvedMetadata>? metadata)
    {
        _configByInstance[instance.InstanceId] = instance;

        if (!_ready || _web.WebView is null) return;

        var payload = $"{{\"channel\":\"settings\",\"value\":{SettingsJsonFor(instance, metadata)}}}";
        Log.Debug($"settings -> {instance.InstanceId}: {payload}");
        await Execute(
            $"window.__cutoutToWidget({JsonSerializer.Serialize(instance.InstanceId)}, {payload})");
    }

    /// <summary>
    /// Sends a new theme to every widget on this panel.
    ///
    /// The counterpart to <c>cutout.onThemeChange</c>, which existed on the widget side
    /// from the start with nothing ever driving it.
    /// </summary>
    public async Task PushThemeAsync(string themeJson)
    {
        if (!_ready || _web.WebView is null) return;

        var payload = $"{{\"channel\":\"theme\",\"value\":{themeJson}}}";

        foreach (var instanceId in _byInstance.Keys)
            await Execute($"window.__cutoutToWidget({JsonSerializer.Serialize(instanceId)}, {payload})");
    }


    private async Task Execute(string script)
    {
        try { await _web.WebView!.ExecuteScriptAsync(script); }
        catch (Exception ex) { Log.Trace($"Widget push failed: {ex.Message}"); }
    }

    /// <summary>
    /// Surfaces browser console output, including CSP violation reports, via the DevTools
    /// Protocol. There is no first-class console API on CoreWebView2 in this SDK, and
    /// without this a blocked resource is completely silent on the host side — which cost
    /// several wrong hypotheses before it was wired up.
    /// </summary>
    public async Task EnableConsoleCaptureAsync(Action<string> sink)
    {
        try
        {
            var log = _web.WebView!.GetDevToolsProtocolEventReceiver("Log.entryAdded");
            log.DevToolsProtocolEventReceived += (_, e) => sink(e.ParameterObjectAsJson);

            var console = _web.WebView.GetDevToolsProtocolEventReceiver("Runtime.consoleAPICalled");
            console.DevToolsProtocolEventReceived += (_, e) => sink(e.ParameterObjectAsJson);

            await _web.WebView.CallDevToolsProtocolMethodAsync("Log.enable", "{}");
            await _web.WebView.CallDevToolsProtocolMethodAsync("Runtime.enable", "{}");
        }
        catch (Exception ex)
        {
            Log.Debug($"Console capture unavailable: {ex.Message}");
        }
    }

    /// <summary>Diagnostic: what the shell actually built, from the shell's own view.</summary>
    /// <summary>
    /// Records where the page believes the pointer is, so a synthetic mouse move can be
    /// compared against it.
    ///
    /// This settles a question the documentation leaves ambiguous and that a 100% display
    /// cannot answer: <c>SendMouseInput</c> takes a point in "the WebView's client
    /// coordinate space", and whether that is physical pixels (matching Bounds) or CSS
    /// pixels (matching what the page measures) only becomes visible when the two differ.
    /// Guessing wrong makes every click land somewhere other than where the user aimed on
    /// any scaled display.
    /// </summary>
    public async Task<(double X, double Y)?> ProbePointerAsync()
    {
        try
        {
            var json = await _web.WebView!.ExecuteScriptAsync(
                "JSON.stringify(window.__cutoutLastPointer ?? null)");

            if (string.IsNullOrEmpty(json) || json == "null") return null;

            using var doc = JsonDocument.Parse(JsonSerializer.Deserialize<string>(json) ?? "null");
            if (doc.RootElement.ValueKind is JsonValueKind.Null) return null;

            return (doc.RootElement.GetProperty("x").GetDouble(),
                    doc.RootElement.GetProperty("y").GetDouble());
        }
        catch (Exception ex) { Log.Debug($"Pointer probe failed: {ex.Message}"); return null; }
    }

    /// <summary>Installs the listener <see cref="ProbePointerAsync"/> reads.</summary>
    public Task StartPointerProbeAsync() => Execute("""
        window.__cutoutLastPointer = null;
        window.addEventListener('mousemove', (e) => {
          window.__cutoutLastPointer = JSON.stringify({ x: e.clientX, y: e.clientY });
        }, true);
        """);

    public async Task<string> ProbeShellAsync()
    {
        try
        {
            return await _web.WebView!.ExecuteScriptAsync("""
                JSON.stringify({
                  cells: document.querySelectorAll('.cell').length,
                  frames: [...document.querySelectorAll('iframe')].map(f => ({
                    src: f.getAttribute('src'),
                    w: Math.round(f.getBoundingClientRect().width),
                    h: Math.round(f.getBoundingClientRect().height)
                  })),
                  relay: typeof window.__cutoutToWidget,
                  postMessage: typeof (window.chrome && window.chrome.webview && window.chrome.webview.postMessage)
                })
                """);
        }
        catch (Exception ex) { return $"probe failed: {ex.Message}"; }
    }

    public async Task ReloadAsync()
    {
        var done = new TaskCompletionSource<bool>();
        void OnNav(object? s, Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs e)
            => done.TrySetResult(e.IsSuccess);
        _web.WebView!.NavigationCompleted += OnNav;
        _web.WebView.Reload();
        try { await done.Task.WaitAsync(TimeSpan.FromSeconds(15)); }
        finally { _web.WebView.NavigationCompleted -= OnNav; }
    }

    /// <summary>Current cursor the page requests; the host sets it in WM_SETCURSOR.</summary>
    public nint Cursor => _web.Cursor;

    public void SendMouseLeave() => _web.SendMouseLeave();

    /// <summary>
    /// Hands a widget a single-use gesture token for a click the host received.
    ///
    /// The widget cannot mint one, so this is the only way an action can fire — which is
    /// what stops a widget invoking a user's bound shell command from a timer.
    /// </summary>
    public async Task OfferGestureTokenAsync(string instanceId, string token)
    {
        if (!_ready || _web.WebView is null) return;

        var payload = JsonSerializer.Serialize(new
        {
            channel = "gesture",
            value = new { token }
        });

        await Execute($"window.__cutoutToWidget({JsonSerializer.Serialize(instanceId)}, {payload})");
    }

    /// <summary>False once the GPU has reset under us and nothing can reach the screen.</summary>
    public bool IsDeviceValid() => _web.IsDeviceValid();

    /// <summary>Tells the browser whether it is on screen; it cannot tell on its own.</summary>
    public void SetVisible(bool visible) => _web.SetVisible(visible);

    public void Resize(int widthPx, int heightPx) => _web.Resize(widthPx, heightPx);
    public void NotifyMoved() => _web.NotifyParentMoved();
    public void SendMouse(int msg, nuint wParam, nint lParam) => _web.SendMouse(msg, wParam, lParam);

    public async ValueTask DisposeAsync() => await _web.DisposeAsync();
}
