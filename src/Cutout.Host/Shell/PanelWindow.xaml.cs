using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Cutout.Config;
using Cutout.Diagnostics;
using Cutout.Interop;
using Cutout.Theming;

namespace Cutout.Shell;

/// <summary>
/// One reserved band on one monitor edge.
///
/// Implements the spec section 4 window behavior matrix:
///   overlap prevention .... SHAppBarMessage (delegated to AppBarManager)
///   stays above ........... WS_EX_TOPMOST
///   never takes focus ..... WS_EX_NOACTIVATE + MA_NOACTIVATE from WM_MOUSEACTIVATE
///   no Alt+Tab / taskbar .. WS_EX_TOOLWINDOW, no WS_EX_APPWINDOW
///   cannot move or resize . no WS_THICKFRAME/WS_CAPTION, swallow SC_MOVE/SC_SIZE,
///                           HTNOWHERE from WM_NCHITTEST
///   Explorer restart ...... TaskbarCreated (delegated to AppBarManager)
/// </summary>
public partial class PanelWindow : Window
{
    private readonly PanelConfig _config;
    private readonly PanelViewModel _vm;

    private AppBarManager? _appBar;
    private HwndSource? _source;
    private MonitorInfo _monitor;
    private nint _hwnd;

    public string PanelId => _config.Id;
    public PanelViewModel ViewModel => _vm;
    public AppBarManager? AppBar => _appBar;
    public MonitorInfo Monitor => _monitor;

    /// <summary>
    /// When true the whole window is click-through. Per-widget hit testing needs
    /// the WebView2 composition host (M3); until then this is all-or-nothing and
    /// WM_NCHITTEST returns HTTRANSPARENT for the entire client area.
    /// </summary>
    public bool ClickThrough { get; private set; }

    public PanelWindow(PanelConfig config, MonitorInfo monitor, PanelViewModel vm)
    {
        _config = config;
        _monitor = monitor;
        _vm = vm;

        InitializeComponent();
        DataContext = _vm;

        ClickThrough = config.ClickThrough;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ApplyOrientation(ParseEdge(config.Edge));
        ApplyTemplate(config.Template);

        // Fluent tracks the user's accent colour and light/dark setting, so it has to
        // react when they change them, not only at startup. The handle is disposed in
        // OnClosed; the listener list is static and would otherwise retain every panel
        // this window's lifetime ever produced.
        _themeSubscription = ThemeService.OnSystemThemeChanged(() =>
            Dispatcher.BeginInvoke(() => ApplyTemplate(_config.Template)));

        // Position in DIPs for the initial show. The AppBar immediately re-places the
        // window in physical pixels, but starting near the target avoids a visible
        // jump across monitors on first paint.
        var scale = monitor.Scale;
        Left = monitor.Bounds.Left / scale;
        Top = monitor.Bounds.Top / scale;
        Width = config.ThicknessDip;
        Height = monitor.Bounds.Height / scale;

        _vm.PanelTitle = config.Title ?? "Monitorly";
    }

    /// <summary>
    /// A left or right band is tall and narrow, so tiles stack. A top or bottom band
    /// is short and wide, where a stack would clip everything past the first tile, so
    /// tiles share one row and the header moves inline to the left.
    /// </summary>
    private void ApplyOrientation(PanelEdge edge)
    {
        var horizontal = edge is PanelEdge.Top or PanelEdge.Bottom;
        _vm.IsHorizontal = horizontal;

        TilesHost.ItemsPanel = (ItemsPanelTemplate)FindResource(
            horizontal ? "HorizontalPanel" : "VerticalPanel");

        if (!horizontal) return;

        DockPanel.SetDock(HeaderHost, Dock.Left);
        HeaderHost.LastChildFill = false;
        HeaderHost.Margin = new Thickness(2, 0, 12, 0);
        HeaderHost.VerticalAlignment = VerticalAlignment.Center;

        // The header's two children dock left and right against each other inside a
        // narrow column when the band is horizontal; stack them instead.
        var stack = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
        var children = HeaderHost.Children.Cast<UIElement>().ToList();
        HeaderHost.Children.Clear();
        foreach (var child in children)
        {
            DockPanel.SetDock(child, Dock.Top);
            stack.Children.Add(child);
        }
        HeaderHost.Children.Add(stack);

        // The status line would eat vertical room that the single tile row needs.
        StatusHost.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// Swaps the active template in place. Deliberately does not rebuild the window:
    /// every themed value is a DynamicResource, and rebuilding would churn the AppBar
    /// and resize every window on the desktop for a colour change.
    /// </summary>
    public void ApplyTemplate(string? templateId)
    {
        var template = Templates.ById(templateId);
        _activeTheme = template.Tokens;

        ThemeService.Apply(Resources, template.Tokens, _vm.IsHorizontal);
        _vm.ApplyTheme(template.Tokens);
        ApplyLayout();

        // And tell the HTML widgets, which is the half that was missing. Everything above
        // restyles the native tiles — collapsed and invisible whenever the widget renderer
        // is up — so switching template did nothing the user could see. The runtime has
        // always exposed cutout.onThemeChange and the shell has always relayed a 'theme'
        // channel; nothing ever sent one.
        _ = _overlay?.PushThemeAsync(ThemeJson(_activeTheme));

        Log.Debug($"[{_config.Id}] template '{template.Id}' applied.");
    }

    /// <summary>
    /// The theme as the widgets see it.
    ///
    /// Every token, not the four this used to send. `kit.css` exposes eight custom
    /// properties and `CutoutKit.applyTheme` maps eight tokens; sending accent, ink and
    /// surface alone left widgets holding their built-in defaults for edge, dim ink and the
    /// three threshold colours — so the templates barely differed from each other in widget
    /// mode even once they were being delivered at all.
    /// </summary>
    internal static string ThemeJson(ThemeTokens? theme) => System.Text.Json.JsonSerializer.Serialize(new
    {
        // The band's own backdrop, and the only opaque colour a widget is given.
        //
        // `surface` is translucent in most templates -- the fluent one is white at 8% --
        // because a tile is meant to sit *in* the band and take its colour from it. That
        // works until a widget needs something genuinely opaque to put over its own
        // content: a control laid on an animation cannot be 92% transparent, and without a
        // base colour there is nothing to composite it against.
        background = Css(theme?.Background),
        ink = Css(theme?.Ink),
        inkDim = Css(theme?.InkDim),
        surface = Css(theme?.Surface),
        edge = Css(theme?.SurfaceEdge),
        accent = Css(theme?.Accent),
        accentInk = Css(theme is null ? null : Contrast.InkOn(theme.Accent)),
        ok = Css(theme?.Ok),
        warn = Css(theme?.Warn),
        critical = Css(theme?.Critical),
        meterTrack = Css(theme?.MeterTrack),
        valueWeight = theme?.WidgetValueWeight,
        uppercaseLabels = theme?.UppercaseLabels ?? true,
    });

    /// <summary>
    /// A WPF colour as CSS.
    ///
    /// <c>Color.ToString()</c> gives <c>#AARRGGBB</c>. CSS reads eight hex digits as
    /// <c>#RRGGBBAA</c> — the same characters, a different meaning. Passing one straight
    /// through turned the fluent surface <c>#33FFFFFF</c>, a barely-there white, into
    /// <c>rgb(51, 255, 255)</c>: the entire band came up cyan. Every other template was
    /// equally wrong in its own direction, which is worse than the obvious failure, because
    /// a plausible-looking wrong colour reads as a design choice.
    /// </summary>
    private static string? Css(System.Windows.Media.Color? colour)
    {
        if (colour is not { } c) return null;

        return c.A == 255
            ? $"#{c.R:X2}{c.G:X2}{c.B:X2}"
            : string.Create(System.Globalization.CultureInfo.InvariantCulture,
                            $"rgba({c.R},{c.G},{c.B},{c.A / 255.0:0.###})");
    }

    /// <summary>
    /// Recomputes presentation variants for the current geometry. Called on template
    /// change, widget change, and any geometry change, because all three alter how much
    /// room each tile actually has.
    /// </summary>
    public void ApplyLayout()
    {
        if (_activeTheme is null) return;

        var horizontal = _vm.IsHorizontal;
        var scale = _monitor.Scale;

        // Prefer the window's realised size. The AppBar rect is authoritative but only
        // exists after registration, and ApplyTemplate runs from the constructor — using
        // the XAML placeholder size there produced a band that thought it was 800 dip
        // tall and compacted every tile to Minimal.
        var rect = _appBar?.CurrentRect;
        var widthDip = ActualWidth > 1 ? ActualWidth
            : rect is { } r && r.Width > 0 ? r.Width / scale : Width;
        var heightDip = ActualHeight > 1 ? ActualHeight
            : rect is { } r2 && r2.Height > 0 ? r2.Height / scale : Height;

        var thickness = horizontal ? heightDip : widthDip;
        var mainAxis = horizontal ? widthDip : heightDip;

        // The header occupies main-axis room in a horizontal band and cross-axis room in
        // a vertical one.
        if (horizontal) mainAxis -= 80;
        else thickness -= 0;

        TrackLayout.Apply(_vm.Tiles.ToList(), _activeTheme, horizontal, thickness, mainAxis);
    }

    private ThemeTokens? _activeTheme;
    public ThemeTokens? ActiveTheme => _activeTheme;

    // ------------------------------------------------------------- interaction

    private PopoverWindow? _popover;
    private WidgetTile? _pressedTile;

    /// <summary>
    /// Raised when the user right-clicks a cell, with that cell's instance id.
    ///
    /// The host decides whether there is anything to offer; most cells have nothing, and
    /// for those nothing opens. It replaces a menu that appeared on every cell and said the
    /// same six things about all of them — copy this value, copy its address, next template,
    /// hide it, open settings — none of which is a question anyone asks of the cell they are
    /// pointing at. What is left is per-widget and specific: where the weather is, and which
    /// ambient is playing.
    ///
    /// Three routes reach it, because the band is three things at once: the overlay for a
    /// widget that takes clicks, this window's WndProc for one that does not, and the native
    /// tiles when the HTML renderer is not the one on screen.
    /// </summary>
    public event EventHandler<string>? CellContextRequested;

    /// <summary>
    /// Raised when an HTML widget invokes a declared action with a valid gesture token.
    /// The host resolves the id against the user's config; the widget never sends a command.
    /// </summary>
    public event EventHandler<Widgets.WidgetActionRequest>? WidgetActionRequested;

    /// <summary>
    /// Raised once the HTML renderer is genuinely up and will accept pushes.
    ///
    /// The renderer takes seconds to start — a WebView2 environment, a composition
    /// controller and a frame per cell — and drops anything pushed before it is ready. That
    /// silently loses one-shot state which is read once and never repeats: a value that
    /// arrives on a timer merely looks late, but a display mode read once at startup would
    /// be gone for the session.
    /// </summary>
    public event EventHandler? WidgetRendererReady;

    /// <summary>
    /// Hover and press tracking.
    ///
    /// The panel is WS_EX_NOACTIVATE, so Windows gives the user no focus feedback
    /// whatsoever when they click it. The tile's own pressed state is the only
    /// confirmation the click landed, which is why press feedback is instant and
    /// hover is deliberately delayed — an undelayed hover makes the panel shimmer
    /// every time the cursor merely transits it on the way to the desktop.
    /// </summary>
    private void HookTileInteraction()
    {
        TilesHost.AddHandler(MouseEnterEvent, new MouseEventHandler(OnTileMouseEnter), true);
        TilesHost.AddHandler(MouseLeaveEvent, new MouseEventHandler(OnTileMouseLeave), true);
        TilesHost.AddHandler(MouseLeftButtonDownEvent, new MouseButtonEventHandler(OnTileMouseDown), true);
        TilesHost.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(OnTileMouseUp), true);

        // Right-click on the native renderer means what it means on the HTML one. This path
        // is the fallback the app lands on when a screen reader is running or the browser
        // has crashed, and a feature that quietly is not there in the accessible renderer is
        // the wrong kind of fallback.
        TilesHost.AddHandler(MouseRightButtonUpEvent, new MouseButtonEventHandler(OnTileRightClick), true);
    }

    private void OnTileRightClick(object sender, MouseButtonEventArgs e)
    {
        if (TileOf(e.OriginalSource) is not { } tile) return;
        e.Handled = true;
        CellContextRequested?.Invoke(this, tile.InstanceId);
    }

    private static WidgetTile? TileOf(object? source) =>
        (source as FrameworkElement)?.DataContext as WidgetTile;

    /// <summary>
    /// Hover feedback, without the hand cursor.
    ///
    /// A hand says "clicking this does something", and on the native renderer a left click
    /// now does nothing — the contextual menu moved to the right button so that both
    /// renderers agree about whose gesture the primary click is. The highlight stays,
    /// because it tells the user which cell the pointer is on, which is still true.
    /// </summary>
    private void OnTileMouseEnter(object sender, MouseEventArgs e)
    {
        if (TileOf(e.OriginalSource) is not { } tile || !tile.Interactive) return;
        tile.IsHovered = true;
    }

    private void OnTileMouseLeave(object sender, MouseEventArgs e)
    {
        if (TileOf(e.OriginalSource) is not { } tile) return;
        tile.IsHovered = false;
        tile.IsPressed = false;
    }

    /// <summary>
    /// Press feedback only. Nothing is activated on release any more, but a cell that does
    /// not acknowledge being pressed reads as a dead panel — and this one is WS_EX_NOACTIVATE,
    /// so Windows gives the user no other confirmation that the click landed at all.
    /// </summary>
    private void OnTileMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (TileOf(e.OriginalSource) is not { } tile || !tile.Interactive) return;
        tile.IsPressed = true;
        _pressedTile = tile;
        e.Handled = true;
    }

    /// <summary>
    /// Ends the press feedback. Left-click no longer opens anything.
    ///
    /// It used to open the generic contextual menu, which made the native renderer behave
    /// unlike the HTML one — there a left click belongs to the widget, and only right-click
    /// is the host's. Now both renderers agree: the primary click is the widget's, the
    /// secondary one is the host's.
    /// </summary>
    private void OnTileMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_pressedTile is null) return;

        _pressedTile.IsPressed = false;
        _pressedTile = null;
    }

    /// <summary>
    /// Shows contextual UI for a tile. The popover is an owned window so the panel's
    /// ReassertTopmost cannot reorder itself above its own popover.
    /// </summary>
    public void ShowPopover(WidgetTile tile, IReadOnlyList<PopoverAction> actions)
    {
        ClosePopover();
        if (_activeTheme is null) { Log.Warn($"[{_config.Id}] no theme; popover skipped."); return; }

        var anchor = AnchorRectOf(tile);
        Log.Debug($"[{_config.Id}] opening popover for '{tile.InstanceId}' anchor={anchor}");

        try
        {
            // Deliberately NOT Owner = this. An owner that is WS_EX_NOACTIVATE prevents
            // the owned window from being activated properly, which is what a popover
            // needs in order to take keyboard focus and to stay up.
            _popover = new PopoverWindow(tile, _activeTheme, actions);
            _popover.Closed += (_, _) => _popover = null;
            _popover.Show();
            _popover.PositionNear(anchor, ParseEdge(_config.Edge), _monitor);
            _popover.Activate();

            Log.Debug($"[{_config.Id}] popover shown at ({_popover.Left:0},{_popover.Top:0}) " +
                      $"{_popover.ActualWidth:0}x{_popover.ActualHeight:0}");
        }
        catch (Exception ex)
        {
            Log.Error($"[{_config.Id}] popover failed to open", ex);
            _popover = null;
        }
    }

    public void ClosePopover()
    {
        if (_popover is null) return;
        var p = _popover;
        _popover = null;
        try { p.Close(); } catch (Exception ex) { Log.Debug($"Popover close threw: {ex.Message}"); }
    }

    /// <summary>Screen rect of a tile in physical pixels, for popover anchoring.</summary>
    private RECT AnchorRectOf(WidgetTile tile)
    {
        // With the widget renderer up, the native tiles are collapsed. WPF does not lay out
        // collapsed elements, so every container below would report zero size at the
        // window's origin and the popover would open at the far left of the band whichever
        // widget was clicked. Only the overlay knows where the widget really is.
        if (_overlay?.ScreenRectOf(tile.InstanceId) is { } fromOverlay) return fromOverlay;

        var container = TilesHost.ItemContainerGenerator.ContainerFromItem(tile) as FrameworkElement;
        var element = container ?? TilesHost;

        try
        {
            var topLeft = element.PointToScreen(new Point(0, 0));
            var bottomRight = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
            return new RECT
            {
                Left = (int)topLeft.X,
                Top = (int)topLeft.Y,
                Right = (int)bottomRight.X,
                Bottom = (int)bottomRight.Y
            };
        }
        catch (InvalidOperationException)
        {
            // Not yet connected to a presentation source; fall back to the whole panel.
            return _appBar?.CurrentRect ?? default;
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);

        HookTileInteraction();

        // The AppBar re-places the window in physical pixels after registration, so the
        // realised size is the only reliable input to the layout.
        SizeChanged += (_, _) => { ApplyLayout(); SyncOverlay(); };
        LocationChanged += (_, _) => SyncOverlay();

        ApplyWindowStyles();
        ApplyCornerPreference();

        _appBar = new AppBarManager(
            _hwnd,
            _config.Id,
            ParseEdge(_config.Edge),
            _config.ThicknessDip,
            _monitor.Bounds);

        if (_config.ReserveWorkArea)
        {
            _appBar.Register();
        }
        else
        {
            // Floating mode: topmost overlay that does not reserve work area.
            Log.Info($"[{_config.Id}] reserveWorkArea=false, running as a floating overlay.");
            PositionWithoutReservation();
        }

        Log.Info($"[{_config.Id}] panel initialised on {_monitor}");
    }

    // --------------------------------------------------------- widget renderer

    private WidgetOverlay? _overlay;

    /// <summary>
    /// Switches this panel to the HTML widget renderer if configured and possible.
    ///
    /// Failure is never fatal: the native renderer is already showing live data by the
    /// time this runs, so a missing WebView2 runtime, an uninstalled widget or a browser
    /// that will not start leaves the user with a working panel rather than a blank band.
    /// </summary>
    public async Task TryStartWidgetRendererAsync(Widgets.WidgetRegistry registry, string appDataDir)
    {
        if (!string.Equals(_config.Renderer, "widgets", StringComparison.OrdinalIgnoreCase)) return;
        if (_overlay is not null || _closed) return;

        // A screen reader changes which renderer is correct, not just how this one looks.
        // The HTML renderer is composition-hosted, so the browser has no HWND and its
        // automation tree cannot be reached at all through the managed WebView2 SDK — a
        // user running Narrator would get a band that reads as an empty window. The native
        // renderer shows the same data from the same providers and is fully described to
        // accessibility clients, so it is simply the right renderer for that user.
        if (NativeMethods.IsScreenReaderRunning())
        {
            Log.Info($"[{_config.Id}] a screen reader is running; staying on the native " +
                     "renderer, which is the accessible one. The HTML renderer's automation " +
                     "tree is unreachable in a composition-hosted WebView2.");
            return;
        }

        var rect = _appBar?.CurrentRect ?? default;
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            // No reservation (floating mode); use the window's own placement instead.
            NativeMethods.GetWindowRect(_hwnd, out rect);
        }

        var overlay = new WidgetOverlay(_config, registry, appDataDir, Dispatcher);
        var themeJson = ThemeJson(_activeTheme);

        // Falling back is the whole point of keeping the native renderer: a browser or GPU
        // process crash must restore working tiles, not leave a blank band.
        overlay.RendererLost += (_, _) => Dispatcher.BeginInvoke(FallBackToNativeRenderer);

        overlay.ActionRequested += (_, request) => WidgetActionRequested?.Invoke(this, request);

        // Right-click over a widget that takes clicks. The overlay is hit-testable there, so
        // the message never reaches this window's WndProc; over everything else the overlay
        // is transparent and the WndProc case handles it. Same event either way.
        overlay.ContextRequested += (_, instanceId) =>
            CellContextRequested?.Invoke(this, instanceId);

        // The native tiles have already resolved each binding's label, unit and range from
        // the address catalog. Handing that across means both renderers describe a widget
        // the same way, rather than the HTML one re-deriving it or, as before, doing
        // without and showing the instance id.
        var metadata = ViewModel.Tiles.ToDictionary(
            t => t.InstanceId,
            t => new Widgets.WidgetPanelHost.ResolvedMetadata(t.Label, t.Unit, t.Min, t.Max),
            StringComparer.OrdinalIgnoreCase);

        var started = await overlay.TryStartAsync(_hwnd, rect, _monitor, themeJson, metadata);

        // The window can have been destroyed while that ran, and routinely is: starting the
        // renderer takes seconds — a WebView2 environment, a composition controller and one
        // cross-origin frame per cell — and any config edit in that window tears the panel
        // down and builds a new one. Without this the continuation assigned `_overlay` on a
        // closed window, so OnClosed had already seen null and disposed nothing: the browser
        // process and its composition host leaked, and in the worst interleaving the start
        // was still inside its 20-second navigation timeout. The overlay's HWND is owned by
        // this window's, so Windows had already torn the visible part away — leaving a band
        // that showed nothing and a renderer nobody could reach.
        if (_closed)
        {
            Log.Info($"[{_config.Id}] the panel closed while its renderer was starting; " +
                     "discarding it.");
            await overlay.DisposeAsync();
            return;
        }

        if (started)
        {
            _overlay = overlay;
            _ = Dispatcher.BeginInvoke(() => WidgetRendererReady?.Invoke(this, EventArgs.Empty));
            // Hide the native tiles only once the widget renderer is genuinely up, so
            // there is never a frame where the panel shows nothing.
            NativeHost.Visibility = Visibility.Collapsed;

            // The panel can already be hidden — started while paused, or a game was
            // detected during startup — and the overlay comes up visible.
            if (Visibility != Visibility.Visible) overlay.SetVisible(false);

            // Deliver the theme now that the frames exist. It was previously embedded in
            // the shell's bootstrap JSON and read by nobody: shell.js uses boot.placements
            // and has never touched boot.theme, and a widget frame is cross-origin so it
            // cannot inherit the shell's CSS variables either. The result was that no
            // template ever reached a widget — every one of them rendered kit.css defaults,
            // and switching template appeared to do nothing at all.
            _ = overlay.PushThemeAsync(themeJson);

            // Re-read the tiles rather than reuse the snapshot above. Starting the renderer
            // takes several seconds — a WebView2 environment, a composition controller and
            // seven cross-origin frames — and the address catalog usually finishes first.
            // Its re-seed arrives while `_overlay` is still null, so the push it makes is
            // dropped on the floor, and nothing rebuilds the catalog to try again. Widgets
            // bound to an address with no explicit label therefore showed their instance id
            // — the address slug — for the rest of the session.
            PushResolvedMetadataToWidgets();
        }
        else
        {
            await overlay.DisposeAsync();
        }
    }

    private void FallBackToNativeRenderer()
    {
        if (_overlay is null) return;

        Log.Warn($"[{_config.Id}] widget renderer lost; restoring the native tiles.");

        var overlay = _overlay;
        _overlay = null;
        NativeHost.Visibility = Visibility.Visible;
        ApplyLayout();

        _ = overlay.DisposeAsync().AsTask();
    }

    public Task PushToWidgetsAsync(IReadOnlyList<Providers.ProviderValue> changed) =>
        _overlay?.PushValuesAsync(changed) ?? Task.CompletedTask;

    /// <summary>True when the HTML widget renderer is the one on screen.</summary>
    public bool UsesWidgetRenderer => _overlay is not null;

    /// <summary>
    /// Hands the widgets the label, unit and range the tiles have resolved.
    ///
    /// Called again after the address catalog is built, because the panel is deliberately
    /// shown before that work happens and the first pass has nothing to resolve against.
    /// </summary>
    public void PushResolvedMetadataToWidgets()
    {
        if (_overlay is null) return;

        var metadata = ViewModel.Tiles.ToDictionary(
            t => t.InstanceId,
            t => new Widgets.WidgetPanelHost.ResolvedMetadata(t.Label, t.Unit, t.Min, t.Max),
            StringComparer.OrdinalIgnoreCase);

        Log.Debug($"[{_config.Id}] resolved metadata: " +
            string.Join(", ", metadata.Select(kv => $"{kv.Key}=>'{kv.Value.Label}'")));

        _ = _overlay.PushSettingsAsync(metadata);
    }

    /// <summary>
    /// Sends one widget its settings, for a change that alters a single cell and nothing
    /// else — picking a different ambient, or renaming the weather cell after a move.
    ///
    /// The metadata is built from this instance's tile rather than retained from the last
    /// full push, so the label, unit and range the widget receives are the ones the native
    /// renderer has resolved right now. Callers that also changed the tile must reload the
    /// view model first; otherwise the widget is handed the metadata it is replacing.
    /// </summary>
    public void PushWidgetSettings(Config.WidgetInstance instance)
    {
        if (_overlay is null) return;

        var tile = ViewModel.Tiles.FirstOrDefault(t =>
            string.Equals(t.InstanceId, instance.InstanceId, StringComparison.OrdinalIgnoreCase));

        var metadata = tile is null
            ? null
            : new Dictionary<string, Widgets.WidgetPanelHost.ResolvedMetadata>(
                StringComparer.OrdinalIgnoreCase)
              {
                  [tile.InstanceId] =
                      new(tile.Label, tile.Unit, tile.Min, tile.Max)
              };

        _ = _overlay.PushSettingsForAsync(instance, metadata);
    }

    /// <summary>Drops an instance's interactive rects immediately, ahead of a rebuild.</summary>
    public void ForgetWidgetInstance(string instanceId) => _overlay?.ForgetInstance(instanceId);

    /// <summary>
    /// Rebuilds the widget renderer after this panel's widget list changed.
    ///
    /// Removing a widget cannot be done incrementally: the shell document lays every cell
    /// out at construction. Without a rebuild, "Hide this widget" removed the tile from
    /// config and from the native view model while the HTML widget stayed on screen — and
    /// its interactive rects stayed live over it.
    /// </summary>
    public async Task RestartWidgetRendererAsync(Widgets.WidgetRegistry registry, string appDataDir)
    {
        if (_overlay is null) return;

        var overlay = _overlay;
        _overlay = null;

        // Native tiles carry the panel across the gap, exactly as in the crash path.
        NativeHost.Visibility = Visibility.Visible;
        ApplyLayout();

        await overlay.DisposeAsync();
        await TryStartWidgetRendererAsync(registry, appDataDir);
    }

    /// <summary>Keeps the widget overlay aligned after any geometry change.</summary>
    private void SyncOverlay()
    {
        if (_overlay is null) return;
        var rect = _appBar?.CurrentRect ?? default;
        if (rect.Width <= 0 || rect.Height <= 0) NativeMethods.GetWindowRect(_hwnd, out rect);
        _overlay.Follow(rect);
    }

    // ------------------------------------------------------------ window styles

    private void ApplyWindowStyles()
    {
        var ex = NativeMethods.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);

        // Absent from Alt+Tab and the taskbar. TOOLWINDOW does the work; APPWINDOW
        // would undo it, so it must be cleared explicitly.
        ex |= Win32.WS_EX_TOOLWINDOW;
        ex &= ~Win32.WS_EX_APPWINDOW;

        // Never steal focus from the foreground window.
        ex |= Win32.WS_EX_NOACTIVATE;

        // Above normal windows. The AppBar reservation handles maximized windows;
        // topmost is what defends against borderless-fullscreen apps that size to
        // raw monitor bounds instead of the work area (spec 3.2).
        ex |= Win32.WS_EX_TOPMOST;

        if (ClickThrough)
            ex |= Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT;

        NativeMethods.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, ex);

        // Strip anything that would let the user move or resize the panel.
        var style = NativeMethods.GetWindowLongPtr(_hwnd, Win32.GWL_STYLE);
        style &= ~(Win32.WS_CAPTION | Win32.WS_THICKFRAME | Win32.WS_SYSMENU
                   | Win32.WS_MINIMIZEBOX | Win32.WS_MAXIMIZEBOX);
        NativeMethods.SetWindowLongPtr(_hwnd, Win32.GWL_STYLE, style);

        Log.Debug($"[{_config.Id}] styles applied ex=0x{ex:X} style=0x{style:X} clickThrough={ClickThrough}");
    }

    private void ApplyCornerPreference()
    {
        // Win11 only; the call is a harmless no-op returning a failure HRESULT on Win10.
        var pref = _config.RoundedCorners ? Win32.DWMWCP_ROUND : Win32.DWMWCP_DONOTROUND;
        NativeMethods.DwmSetWindowAttribute(
            _hwnd, Win32.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
    }

    /// <summary>Runtime toggle used by the tray menu and per-widget hit testing later.</summary>
    public void SetClickThrough(bool enabled)
    {
        if (ClickThrough == enabled) return;
        ClickThrough = enabled;

        var ex = NativeMethods.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
        if (enabled) ex |= Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT;
        else ex &= ~Win32.WS_EX_TRANSPARENT;
        NativeMethods.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, ex);

        Log.Info($"[{_config.Id}] clickThrough={enabled}");
    }

    private void PositionWithoutReservation()
    {
        var t = (int)Math.Round(_config.ThicknessDip * _monitor.Scale);
        var m = _monitor.Bounds;
        var (x, y, w, h) = ParseEdge(_config.Edge) switch
        {
            PanelEdge.Left => (m.Left, m.Top, t, m.Height),
            PanelEdge.Right => (m.Right - t, m.Top, t, m.Height),
            PanelEdge.Top => (m.Left, m.Top, m.Width, t),
            PanelEdge.Bottom => (m.Left, m.Bottom - t, m.Width, t),
            _ => (m.Right - t, m.Top, t, m.Height)
        };

        NativeMethods.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, x, y, w, h,
            Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
    }

    /// <summary>
    /// Re-assert topmost without activating. Used by the fullscreen policy.
    ///
    /// The overlay has to be raised afterwards or this hides it. Raising this window puts
    /// it at the top of the topmost band — above the overlay it owns — and the panel is
    /// opaque, so the widgets disappear behind their own background. The fullscreen watcher
    /// calls this on every state change, so on a machine where anything goes fullscreen the
    /// band goes blank within minutes and stays that way, with nothing wrong in the log and
    /// every widget still running.
    /// </summary>
    public void ReassertTopmost()
    {
        NativeMethods.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0,
            Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);

        _overlay?.ReassertAbovePanel();
    }

    /// <summary>
    /// Shows or hides the whole panel, widget overlay included.
    ///
    /// The overlay is a separate top-level window and is only <i>owned</i> by this one;
    /// hiding an owner does not hide what it owns. Hiding the panel alone therefore left
    /// the topmost widget band on screen — over the fullscreen game the fullscreen policy
    /// had just hidden the panel for.
    /// </summary>
    public void SetPanelVisible(bool visible)
    {
        if (visible)
        {
            if (Visibility != Visibility.Visible) Show();

            // The overlay is shown BEFORE the panel re-asserts topmost, and the order is
            // load-bearing. ReassertTopmost raises the overlay back above this window, but
            // ReassertAbovePanel does nothing while the overlay still believes it is
            // hidden — so doing it the other way round skipped the re-raise and left the
            // band covered by its own panel on every resume from idle, pause or a
            // fullscreen hide. Same defect as the one that made the band go blank, reached
            // by a different route.
            _overlay?.SetVisible(true);
            ReassertTopmost();
        }
        else
        {
            // Hide the overlay first and unconditionally: this window's Visibility may
            // already be Collapsed while the overlay is still up, and in that case the old
            // guard skipped the whole method.
            _overlay?.SetVisible(false);
            if (Visibility == Visibility.Visible) Hide();
        }
    }

    // -------------------------------------------------------------- message loop

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        // AppBar notifications and TaskbarCreated. Never does work inline.
        if (_appBar is not null && _appBar.HandleMessage(msg, wParam, lParam))
        {
            handled = true;
            return 0;
        }

        switch (msg)
        {
            // Clicking the panel must not move focus away from the foreground window.
            case Win32.WM_MOUSEACTIVATE:
                handled = true;
                return Win32.MA_NOACTIVATE;

            // Belt and braces alongside WS_EX_NOACTIVATE: never render as active.
            case Win32.WM_NCACTIVATE:
                handled = true;
                return 1;

            // The contextual menu for a cell whose widget takes no clicks.
            //
            // Raw WndProc rather than a WPF MouseRightButtonUp handler, because while the
            // widget renderer is up the entire native visual tree is collapsed and WPF has
            // nothing left to hit-test — the tile handlers below are dead in that mode. This
            // window is still an ordinary opaque HWND underneath, so the message arrives here
            // regardless of what is or is not in its visual tree.
            //
            // It arrives at all because the overlay above is WS_EX_TRANSPARENT wherever the
            // widget under the cursor reported no interactive rects, which is most of them.
            // Where the widget IS interactive the overlay is hit-testable and handles its own
            // right-click; both routes end at CellContextRequested.
            case Win32.WM_RBUTTONUP when _overlay is not null && !ClickThrough:
                var rx = unchecked((short)(lParam & 0xFFFF));
                var ry = unchecked((short)((lParam >> 16) & 0xFFFF));
                if (_overlay.InstanceAt(rx, ry) is { } hitInstance)
                {
                    CellContextRequested?.Invoke(this, hitInstance);
                    handled = true;
                    return 0;
                }
                break;

            case Win32.WM_NCHITTEST:
                handled = true;
                // HTCLIENT, not HTNOWHERE. HTNOWHERE tells Windows the point is not in
                // any part of the window, so no client mouse message is generated and
                // WPF never sees the click — which silently disabled every interactive
                // widget. Immovability does not need HTNOWHERE: it comes from having no
                // WS_CAPTION or WS_THICKFRAME and from swallowing SC_MOVE/SC_SIZE below.
                //
                // On HTTRANSPARENT: it does NOT pass clicks to the desktop. Per the
                // WM_NCHITTEST docs it only forwards to underlying windows *in the same
                // thread*, and the window beneath the panel belongs to another process.
                // The style bits in ApplyWindowStyles (WS_EX_LAYERED | WS_EX_TRANSPARENT)
                // are what actually make the panel click-through.
                //
                // This is the whole-panel switch. Per-widget click-through cannot be done
                // here at all, for the reason above — it is a WS_EX_TRANSPARENT state
                // machine driven by cursor polling, and it lives in WidgetOverlay
                return ClickThrough ? Win32.HTTRANSPARENT : Win32.HTCLIENT;

            // Refuse every move and resize command, including the keyboard ones
            // reachable through the system menu.
            case Win32.WM_SYSCOMMAND:
                var cmd = (int)wParam & 0xFFF0;
                if (cmd is Win32.SC_MOVE or Win32.SC_SIZE or Win32.SC_MINIMIZE or Win32.SC_MAXIMIZE)
                {
                    handled = true;
                    return 0;
                }
                break;

            // Refuse the modal move/size loop outright.
            case Win32.WM_ENTERSIZEMOVE:
                handled = true;
                return 0;

            case Win32.WM_DPICHANGED:
                // Per Monitor V2: the suggested rect arrives in lParam, but the AppBar
                // owns our placement. Recompute thickness at the new scale instead.
                var newDpi = (ushort)((uint)wParam & 0xFFFF);
                Log.Info($"[{_config.Id}] WM_DPICHANGED dpi={newDpi}");
                RefreshMonitorGeometry("dpi-changed");
                handled = true;
                return 0;

            case Win32.WM_DISPLAYCHANGE:
                Log.Info($"[{_config.Id}] WM_DISPLAYCHANGE");
                RefreshMonitorGeometry("display-changed");
                break;

            case Win32.WM_SETTINGCHANGE:
                // SPI_SETWORKAREA and friends. Debounced downstream.
                _appBar?.ScheduleReposition("WM_SETTINGCHANGE");

                // SPI_SETSCREENREADER arrives here too. A user who starts Narrator with the
                // panel already running would otherwise be left on the HTML renderer, whose
                // automation tree cannot be reached — the band would read as an empty
                // window until they restarted the app.
                if (_overlay is not null && NativeMethods.IsScreenReaderRunning())
                {
                    Log.Info($"[{_config.Id}] a screen reader started; falling back to the " +
                             "native renderer so the panel can be read.");
                    Dispatcher.BeginInvoke(FallBackToNativeRenderer);
                }
                break;

            case Win32.WM_POWERBROADCAST:
                if ((int)wParam is Win32.PBT_APMRESUMESUSPEND or Win32.PBT_APMRESUMEAUTOMATIC)
                {
                    Log.Info($"[{_config.Id}] resume from sleep");
                    RefreshMonitorGeometry("resume");
                }
                break;
        }

        return 0;
    }

    /// <summary>
    /// Re-resolves this panel's monitor after a topology, DPI or resolution change and
    /// hands the new bounds to the AppBar. Everything downstream is debounced, so a
    /// storm of these during a resolution change collapses into one reposition.
    /// </summary>
    public void RefreshMonitorGeometry(string reason)
    {
        var monitors = MonitorResolver.Enumerate();
        var resolved = MonitorResolver.Resolve(_config.Monitor?.DevicePath, monitors);
        if (resolved is null)
        {
            Log.Warn($"[{_config.Id}] no monitors resolved during '{reason}'.");
            return;
        }

        var changed = !resolved.Bounds.EqualsRect(_monitor.Bounds) || resolved.Dpi != _monitor.Dpi;
        _monitor = resolved;

        if (!changed)
        {
            Log.Trace($"[{_config.Id}] geometry refresh '{reason}': monitor unchanged, no action.");
            return;
        }

        // Scale or bounds changed, so the room each tile has changed with it.
        ApplyLayout();

        Log.Info($"[{_config.Id}] geometry changed ({reason}): {resolved}");

        if (_config.ReserveWorkArea)
            _appBar?.UpdateGeometry(ParseEdge(_config.Edge), _config.ThicknessDip, resolved.Bounds);
        else
            PositionWithoutReservation();
    }

    public static PanelEdge ParseEdge(string? edge) => edge?.ToLowerInvariant() switch
    {
        "left" => PanelEdge.Left,
        "top" => PanelEdge.Top,
        "bottom" => PanelEdge.Bottom,
        _ => PanelEdge.Right
    };

    private IDisposable? _themeSubscription;

    /// <summary>
    /// Set by <see cref="OnClosed"/> so work that was already in flight can tell that the
    /// window it was started for is gone. Starting the widget renderer takes seconds, and
    /// a config edit arriving in that window destroys the panel underneath it.
    /// </summary>
    private bool _closed;

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        ClosePopover();

        _themeSubscription?.Dispose();
        _themeSubscription = null;

        if (_overlay is not null)
        {
            // Fire and forget on close: the overlay owns a browser process whose teardown
            // must not block the panel's own shutdown, which has to reach ABM_REMOVE.
            var overlay = _overlay;
            _overlay = null;
            _ = overlay.DisposeAsync().AsTask();
        }

        _appBar?.Dispose();
        _appBar = null;
        _source?.RemoveHook(WndProc);
        _source = null;
        base.OnClosed(e);
    }
}
