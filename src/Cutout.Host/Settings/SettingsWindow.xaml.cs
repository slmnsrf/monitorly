using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using Cutout.Config;
using Cutout.Diagnostics;
using Cutout.Interop;
using Cutout.Providers;
using Cutout.Shell;
using Cutout.Theming;
using Cutout.Widgets;

namespace Cutout.Settings;

/// <summary>
/// The settings window.
///
/// Organised around what a user is trying to do, not around the implementation: "Data"
/// rather than "Providers", and every list entry shows its live value so the screen is a
/// discovery surface rather than a form. Addresses that exist but cannot be read appear
/// dimmed with the reason, so a missing sensor is never indistinguishable from a bug.
///
/// Native WPF rather than a hosted WebView2: this window is opaque chrome, so none of the
/// composition-hosting complexity applies, and it costs no extra renderer process.
///
/// <para>
/// Nothing in here holds a reference to a config object between events. Saving reloads,
/// and <see cref="ConfigStore.Load"/> assigns a freshly deserialized graph to
/// <c>Current</c> — so every <see cref="PanelConfig"/> and <see cref="WidgetInstance"/>
/// this window had captured became an orphan the moment the user changed anything. Edits
/// against those orphans mutated objects nobody would ever save, while the status line
/// reported success because it never checked. That is why removing a widget worked once
/// and then stopped, and why a second change on this screen appeared to do nothing.
/// Everything below resolves by id, at the moment of the edit.
/// </para>
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppHost _host;
    private readonly List<AddressRow> _allRows = [];
    private string _activePanelId;

    /// <summary>
    /// Set while controls are being populated. Assigning SelectedIndex or IsChecked raises
    /// the same events a user click does, and those handlers save and reload — which
    /// rebuilds these controls, which raises the events again.
    /// </summary>
    private bool _building;

    public SettingsWindow(AppHost host)
    {
        _host = host;
        InitializeComponent();

        // The window matches the desktop it opens on rather than picking a colour of its
        // own. Everything tinted by it binds with DynamicResource.
        var accent = SystemTheme.AccentColor();
        Resources["Accent"] = new SolidColorBrush(accent);
        Resources["AccentDim"] = new SolidColorBrush(Color.FromArgb(0x38, accent.R, accent.G, accent.B));

        VersionText.Text = (Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) is { } v)
            ? $"VERSION {v}"
            : "SETTINGS";

        _activePanelId = _host.Config.Current.Panels.FirstOrDefault()?.Id ?? "";

        // A config change from anywhere else — the file watcher, the tray, another edit
        // path — leaves every list on this screen describing a graph that no longer
        // exists. Rebuild instead of showing a stale one.
        _host.ConfigReloaded += OnConfigReloaded;
        Closed += (_, _) => _host.ConfigReloaded -= OnConfigReloaded;

        RebuildAll();
        Status($"Config: {_host.Config.Path}");
    }

    /// <summary>Dark title bar and rounded corners, so the frame agrees with the window.</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0) return;

        var dark = 1;
        NativeMethods.DwmSetWindowAttribute(
            hwnd, Win32.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

        var round = Win32.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(
            hwnd, Win32.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }

    private void OnConfigReloaded(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() =>
        {
            if (!IsLoaded) return;

            // The panel being edited can have been renamed or removed out from under us.
            if (ActivePanel is null)
                _activePanelId = _host.Config.Current.Panels.FirstOrDefault()?.Id ?? "";

            RebuildAll();
        });

    private void RebuildAll()
    {
        BuildPanelPicker();
        BuildPanelsTab();
        BuildLibrary();
        RefreshCommandList();
        BuildSystemTab();
        RefreshSensorBanner();
    }

    private SensorBanner? _sensorBanner;

    /// <summary>
    /// Rebuilt rather than bound, because the sensor service is demand-started: on a machine
    /// where it is installed, the first poll after the window opens can turn a warning into
    /// nothing to say. Cheap enough to redo whenever anything else is redrawn.
    /// </summary>
    private void RefreshSensorBanner()
    {
        if (_sensorBanner is null)
        {
            _sensorBanner = new SensorBanner(Resources);

            // An install changes the answer to every question the banner asks, but nothing
            // else is going to redraw at that moment — the user pressed a button inside the
            // banner and stayed where they were. Without this it went on saying the service
            // was missing until something unrelated happened to rebuild the page.
            _sensorBanner.InstallCompleted += (_, _) => RefreshSensorBanner();
        }

        BannerHost.Content = _sensorBanner;

        _sensorBanner.Show(_host.Hub?.Providers.OfType<SensorServiceProvider>().FirstOrDefault());
    }

    private void Status(string message) => StatusText.Text = message;

    /// <summary>
    /// The panel being edited, resolved from the live graph every time it is asked for.
    /// Never cache the result across an event.
    /// </summary>
    private PanelConfig? ActivePanel => _host.Config.Current.Panels
        .FirstOrDefault(p => string.Equals(p.Id, _activePanelId, StringComparison.OrdinalIgnoreCase));

    // ======================================================== the editing model

    /// <summary>
    /// Applies an edit to the active panel and reports what actually happened.
    ///
    /// The callback returns whether it changed anything, and a callback that changed
    /// nothing is never saved and never claims to have been. The old code saved
    /// unconditionally and printed a success message either way, which is how a removal
    /// that silently failed still said "Removed sensor-mobo-cpu-fan-control".
    /// </summary>
    private bool EditPanel(string message, Func<PanelConfig, bool> edit)
    {
        if (_building) return false;

        var panel = ActivePanel;
        if (panel is null)
        {
            Status("That panel is no longer in config. Reload from disk.");
            return false;
        }

        bool changed;
        try
        {
            changed = edit(panel);
        }
        catch (Exception ex)
        {
            Log.Error("Settings edit failed", ex);
            Status($"Could not apply that: {ex.Message}");
            return false;
        }

        if (!changed) { Status("Nothing to change."); return false; }

        try
        {
            _host.Config.Save(_host.Config.Current);
            _host.ReloadNow();
            Status(message);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Settings save failed", ex);
            Status($"Could not save: {ex.Message}");
            return false;
        }
    }

    // =============================================================== navigation

    /// <summary>
    /// Shows the destination the sidebar item names.
    ///
    /// By name rather than by index. The previous version read the item's tag as a number
    /// and indexed <c>Destinations.Children</c> with it, so the markup order and five
    /// integers spread across two files had to agree — and when they did not, the wrong
    /// screen appeared with nothing anywhere reporting a fault.
    /// </summary>
    private void OnNavChanged(object sender, RoutedEventArgs e)
    {
        if (Destinations is null || sender is not RadioButton { Tag: string wanted }) return;

        foreach (var child in Destinations.Children)
        {
            if (child is not FrameworkElement destination) continue;

            destination.Visibility = string.Equals(destination.Name, wanted, StringComparison.Ordinal)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        // Every reading in the Data list is a snapshot from whenever it was last built, and
        // nothing rebuilds it while it is hidden. Arriving on the destination to a column of
        // minutes-old numbers presented as live is the one thing this screen must not do.
        //
        // Not while the catalog is still being read, though: the filter clears the list
        // first, and with no rows to put back it would wipe the "reading available data
        // sources" line and leave an empty box saying nothing at all.
        if (string.Equals(wanted, nameof(DataDestination), StringComparison.Ordinal) && _allRows.Count > 0)
            ApplyAddressFilter(SearchBox.Text ?? "");
    }

    private void BuildPanelPicker()
    {
        var panels = _host.Config.Current.Panels;
        PanelPicker.Visibility = panels.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (panels.Count <= 1) return;

        _building = true;
        try
        {
            PanelCombo.Items.Clear();
            foreach (var panel in panels)
                PanelCombo.Items.Add(new ComboBoxItem { Content = panel.Id, Tag = panel.Id });

            PanelCombo.SelectedIndex = Math.Max(0, panels.ToList().FindIndex(p =>
                string.Equals(p.Id, _activePanelId, StringComparison.OrdinalIgnoreCase)));
        }
        finally { _building = false; }
    }

    private void OnActivePanelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_building || PanelCombo.SelectedItem is not ComboBoxItem { Tag: string id }) return;

        _activePanelId = id;
        RebuildAll();
        Status($"Editing {id}.");
    }

    // ============================================================== Panel tab

    private void BuildPanelsTab()
    {
        PanelsHost.Children.Clear();

        var panel = ActivePanel;
        if (panel is null)
        {
            PanelsHost.Children.Add(new TextBlock
            {
                Text = "No panels are defined. Add one in config.json.",
                Style = (Style)FindResource("Muted")
            });
            return;
        }

        _building = true;
        try
        {
            PanelsHost.Children.Add(BuildPlacementCard(panel));
            PanelsHost.Children.Add(BuildLayoutCard(panel));
            if (BuildWeatherCard() is { } weather) PanelsHost.Children.Add(weather);
            PanelsHost.Children.Add(BuildAppearanceCard(panel));
            PanelsHost.Children.Add(BuildBehaviourCard(panel));
        }
        finally { _building = false; }
    }

    /// <summary>Where the band sits: which screen, which edge, how thick.</summary>
    private Border BuildPlacementCard(PanelConfig panel)
    {
        var card = NewCard();
        var stack = (StackPanel)card.Child;

        stack.Children.Add(new TextBlock { Text = "Placement", Style = (Style)FindResource("Section") });
        stack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Muted"),
            Margin = new Thickness(0, 0, 0, 14),
            Text = "Click a screen to move the band to it, or an edge of the highlighted screen to move it round."
        });

        var monitors = MonitorResolver.Enumerate();

        var map = new MonitorMap
        {
            Background = (Brush)FindResource("Sunken"),
            BorderBrush = (Brush)FindResource("RuleSoft"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14),
            Margin = new Thickness(0, 0, 0, 16)
        };

        map.MonitorPicked += (_, devicePath) =>
        {
            var name = monitors.FirstOrDefault(m =>
                string.Equals(m.DevicePath, devicePath, StringComparison.OrdinalIgnoreCase))?.FriendlyName;

            EditPanel($"Moved to {name ?? "that display"}.", p =>
            {
                if (string.Equals(p.Monitor?.DevicePath, devicePath, StringComparison.OrdinalIgnoreCase))
                    return false;

                p.Monitor ??= new MonitorRef();
                p.Monitor.DevicePath = devicePath;
                p.Monitor.FriendlyName = name;
                return true;
            });

            BuildPanelsTab();
        };

        map.EdgePicked += (_, edge) =>
        {
            EditPanel($"Band moved to the {edge}.", p =>
            {
                if (string.Equals(p.Edge, edge, StringComparison.OrdinalIgnoreCase)) return false;
                p.Edge = edge;
                return true;
            });

            BuildPanelsTab();
        };

        map.Show(monitors, panel.Monitor?.DevicePath, panel.Edge, panel.ThicknessDip);
        stack.Children.Add(map);

        // Edge, as four segments laid out the way they sit on a screen.
        var edgeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) };
        edgeRow.Children.Add(new TextBlock
        {
            Text = "Edge",
            Style = (Style)FindResource("Eyebrow"),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center
        });

        var segments = new Border
        {
            Background = (Brush)FindResource("Sunken"),
            BorderBrush = (Brush)FindResource("RuleSoft"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(2)
        };
        var segmentRow = new StackPanel { Orientation = Orientation.Horizontal };

        foreach (var edge in new[] { "left", "top", "right", "bottom" })
        {
            var segment = new RadioButton
            {
                Content = char.ToUpperInvariant(edge[0]) + edge[1..],
                Style = (Style)FindResource("Segment"),
                GroupName = "edge",
                IsChecked = string.Equals(panel.Edge, edge, StringComparison.OrdinalIgnoreCase),
                MinWidth = 68
            };

            var picked = edge;
            segment.Checked += (_, _) =>
            {
                if (EditPanel($"Band moved to the {picked}.", p =>
                    {
                        if (string.Equals(p.Edge, picked, StringComparison.OrdinalIgnoreCase)) return false;
                        p.Edge = picked;
                        return true;
                    }))
                {
                    BuildPanelsTab();
                }
            };

            segmentRow.Children.Add(segment);
        }

        segments.Child = segmentRow;
        edgeRow.Children.Add(segments);
        stack.Children.Add(edgeRow);

        // Thickness. Applied on release rather than per tick: every change re-registers
        // the AppBar, which resizes every window on the desktop.
        var readout = new TextBlock
        {
            Text = $"{panel.ThicknessDip:0}",
            FontFamily = (FontFamily)FindResource("FontMono"),
            FontSize = 13,
            Foreground = (Brush)FindResource("Ink"),
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 34,
            TextAlignment = TextAlignment.Right
        };

        var slider = new Slider
        {
            Minimum = 60,
            Maximum = 720,
            Value = panel.ThicknessDip,
            TickFrequency = 10,
            IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center
        };

        // The map follows the slider live, so the size is chosen against a picture of it
        // rather than against a number.
        slider.ValueChanged += (_, e) =>
        {
            readout.Text = $"{e.NewValue:0}";
            map.Show(monitors, ActivePanel?.Monitor?.DevicePath, ActivePanel?.Edge ?? panel.Edge, e.NewValue);
        };

        slider.PreviewMouseUp += (_, _) =>
        {
            var value = Math.Round(slider.Value);
            EditPanel($"Thickness {value:0} dip.", p =>
            {
                if (Math.Abs(p.ThicknessDip - value) < 0.5) return false;
                p.ThicknessDip = value;
                return true;
            });
        };

        var thicknessRow = new Grid();
        thicknessRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        thicknessRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        thicknessRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new TextBlock
        {
            Text = "Thickness",
            Style = (Style)FindResource("Eyebrow"),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(label, 0);
        Grid.SetColumn(slider, 1);

        var unit = new TextBlock
        {
            Text = " dip",
            Style = (Style)FindResource("Mono"),
            VerticalAlignment = VerticalAlignment.Center
        };

        var readoutRow = new StackPanel { Orientation = Orientation.Horizontal };
        readoutRow.Children.Add(readout);
        readoutRow.Children.Add(unit);
        Grid.SetColumn(readoutRow, 2);

        thicknessRow.Children.Add(label);
        thicknessRow.Children.Add(slider);
        thicknessRow.Children.Add(readoutRow);
        stack.Children.Add(thicknessRow);

        return card;
    }

    /// <summary>
    /// The band divided into cells: how many, how wide each one is, and where they sit.
    ///
    /// Cells are the panel's widget list seen the other way round. Keeping one list rather
    /// than a layout model beside it means a cell cannot exist without something in it and
    /// a widget cannot exist off the grid — the two could otherwise disagree, and nothing
    /// on screen would say which one was right.
    /// </summary>
    private Border BuildLayoutCard(PanelConfig panel)
    {
        var card = NewCard();
        var stack = (StackPanel)card.Child;

        stack.Children.Add(new TextBlock { Text = "Layout", Style = (Style)FindResource("Section") });
        stack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Muted"),
            Margin = new Thickness(0, 0, 0, 16),
            Text = "How many cells the band is divided into, what goes in each one, and how much " +
                   "of the band it takes. Shares do not have to reach 100 — what is left stays bare."
        });

        // ---- cell count
        stack.Children.Add(Row("Cells", Segments(
            Enumerable.Range(1, 8).Select(n => (n.ToString(), (object)n)).ToList(),
            panel.Widgets.Count,
            chosen => SetCellCount((int)chosen),
            width: 38)));

        // ---- alignment
        stack.Children.Add(Row("Align", Segments(
            [("Start", "start"), ("Centre", "center"), ("End", "end"), ("Fill", "stretch")],
            panel.Align ?? "start",
            chosen => EditPanel($"Cells align to the {chosen}.", p =>
            {
                if (string.Equals(p.Align, (string)chosen, StringComparison.OrdinalIgnoreCase)) return false;
                p.Align = (string)chosen;
                return true;
            }),
            width: 72)));

        if (panel.Widgets.Count == 0)
        {
            stack.Children.Add(new TextBlock
            {
                Style = (Style)FindResource("Muted"),
                Margin = new Thickness(0, 6, 0, 0),
                Text = "This panel has no cells. Choose a number above and each one appears here."
            });
            return card;
        }

        // ---- the band, drawn to scale
        var shares = BandShares.Effective([.. panel.Widgets.Select(w => w.Percent)], panel.Align);

        var preview = new BandPreview { Margin = new Thickness(0, 8, 0, 7) };
        preview.Show(panel, [.. panel.Widgets.Select(w => DescribeCell(w).Face)], Resources);
        stack.Children.Add(preview);

        var vertical = panel.Edge is "left" or "right";
        stack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Muted"),
            FontSize = 11,
            Margin = new Thickness(0, 0, 0, 18),
            Text = vertical
                ? "The band unrolled — the left end here is the top of the screen."
                : "The band as it sits on the screen."
        });

        // ---- the cells, one row each under a heading that names every column
        var heading = CellGrid();
        heading.Children.Add(Heading("Shows", 1));
        heading.Children.Add(Heading("Draws as", 2));
        heading.Children.Add(Heading("Share", 3, TextAlignment.Right));
        heading.Children.Add(Heading("Frame", 4, TextAlignment.Center));
        stack.Children.Add(heading);

        stack.Children.Add(new Border
        {
            Height = 1,
            Background = (Brush)FindResource("RuleSoft"),
            Margin = new Thickness(0, 0, 0, 9)
        });

        for (var i = 0; i < panel.Widgets.Count; i++)
            stack.Children.Add(BuildCellRow(panel.Widgets[i], i + 1, shares[i]));

        // ---- what it all adds up to
        var claimed = panel.Widgets.Sum(w => w.Percent ?? 0);
        var covered = BandShares.Covered([.. panel.Widgets.Select(w => w.Percent)], panel.Align);

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };

        var even = new Button
        {
            Content = "Distribute evenly",
            Padding = new Thickness(11, 5, 11, 5),
            FontSize = 11.5
        };
        even.Click += (_, _) => DistributeEvenly();
        DockPanel.SetDock(even, Dock.Right);
        footer.Children.Add(even);

        var summary = new TextBlock
        {
            Style = (Style)FindResource("Muted"),
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 430,
            HorizontalAlignment = HorizontalAlignment.Left,
            Text = claimed > 100.5
                ? $"The shares add up to {claimed:0.#} %, so every cell is scaled down to fit the band."
                : covered >= 99.5
                    ? "The cells fill the band."
                    : $"{covered:0.#} % of the band is used. The remaining {100 - covered:0.#} % stays bare."
        };
        DockPanel.SetDock(summary, Dock.Left);
        footer.Children.Add(summary);

        stack.Children.Add(footer);
        return card;
    }

    /// <summary>
    /// The HTTP source this cell reads, if its location can be moved. Null for everything
    /// else, which is most cells.
    /// </summary>
    private string? MovableSourceFor(WidgetInstance widget) =>
        WeatherSources.MovableSourceFor(_host.Config.Current, widget);

    /// <summary>
    /// Everything about the weather that is not a property of a cell's box: where the
    /// forecast is for, and how the cell reads the time. Absent entirely when there is
    /// neither a source carrying coordinates nor a weather cell on this panel.
    ///
    /// The location lives in a URL — that is what an HTTP source is — so before this the
    /// only way to change it was to hand-edit a query string in config.json and know which
    /// of the two numbers was which. The seeded coordinates were never a guess at where
    /// anyone was; they were the coordinates of the machine this was written on, which is
    /// how a fresh install ended up reporting the weather in Istanbul.
    ///
    /// The clock is here for the same reason and not because the two are related. A widget
    /// setting has nowhere else to be: <c>widget.json</c>'s <c>settings</c> block is
    /// documentation and nothing generates a form from it, and the cell's own row is a
    /// table of properties every cell has — what it shows, how it draws it, how wide it is,
    /// whether it is framed. A choice that exists for exactly one kind of cell cannot be a
    /// column there. So it sits on the one card that is already about this kind of cell,
    /// and appears only when such a cell exists.
    /// </summary>
    private Border? BuildWeatherCard()
    {
        var sources = _host.Config.Current.Providers.Http.Sources
            .Where(s => WeatherLocation.IsMovable(s.Value))
            .ToList();

        var clocks = ActivePanel?.Widgets.Where(WeatherClock.Applies).ToList() ?? [];

        if (sources.Count == 0 && clocks.Count == 0) return null;

        var card = NewCard();
        var stack = (StackPanel)card.Child;

        stack.Children.Add(new TextBlock { Text = "Weather", Style = (Style)FindResource("Section") });
        stack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Muted"),
            Margin = new Thickness(0, 0, 0, 14),
            Text = sources.Count switch
            {
                0 => "How the weather cell reads.",
                1 => "Where the forecast is for. Right-clicking the weather cell above does the same thing.",
                _ => "Every source that takes coordinates. Right-clicking a cell above changes the one it reads."
            }
        });

        foreach (var (name, source) in sources)
        {
            var coordinates = WeatherLocation.Read(source);

            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };

            var change = new Button { Content = "Change…", Width = 96, Margin = new Thickness(10, 0, 0, 0) };
            change.Click += (_, _) => ChangeWeatherLocation(name);
            DockPanel.SetDock(change, Dock.Right);
            row.Children.Add(change);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock
            {
                Text = LocationLabel(name) ?? name,
                FontSize = 13,
                Foreground = (Brush)FindResource("Ink")
            });
            text.Children.Add(new TextBlock
            {
                Style = (Style)FindResource("Mono"),
                FontSize = 10.5,
                Margin = new Thickness(0, 2, 0, 0),
                Text = coordinates is { } c
                    ? $"{c.Latitude:0.####}, {c.Longitude:0.####}"
                    : "no coordinates in the URL"
            });

            row.Children.Add(text);
            stack.Children.Add(row);
        }

        // ---- how the cell reads the time
        if (clocks.Count > 0 && sources.Count > 0)
            stack.Children.Add(new Border
            {
                Height = 1,
                Background = (Brush)FindResource("RuleSoft"),
                Margin = new Thickness(0, 6, 0, 12)
            });

        foreach (var cell in clocks)
        {
            var cellId = cell.InstanceId;

            // One weather cell is the normal case and the word "clock" is the whole of what
            // needs saying. Two of them — the weather here and the weather where someone
            // lives — need telling apart, and the cell's own name is what the rows above
            // call them.
            var label = clocks.Count == 1 ? "Clock" : NameOf(cellId);

            stack.Children.Add(Row(label, Segments(
                [("24-hour", WeatherClock.TwentyFour), ("12-hour", WeatherClock.Twelve)],
                WeatherClock.Read(cell),
                value => EditPanel(
                    $"{NameOf(cellId)} shows a {value}-hour clock.",
                    panel => Find(panel, cellId) is { } live &&
                             WeatherClock.Write(live, value as string)),
                84)));
        }

        return card;
    }

    /// <summary>
    /// What to call the place, taken from the label on a cell that reads this source.
    ///
    /// There is nowhere else to keep it: an HTTP source stores a URL, and coordinates do not
    /// reverse into a name without asking the network again. The label is what the user sees
    /// on the band anyway, so it is the honest answer to "where is this".
    /// </summary>
    private string? LocationLabel(string sourceName) =>
        WeatherSources.LabelOf(_host.Config.Current, sourceName);

    /// <summary>
    /// Asks for a place and points the source at it, renaming every cell that reads it.
    ///
    /// Renaming matters more than it sounds: the label is the only thing on the band that
    /// says where the weather is, so moving the coordinates and leaving "ISTANBUL" over them
    /// would produce a tile that is confidently wrong about a fact the user just changed.
    /// </summary>
    private void ChangeWeatherLocation(string sourceName)
    {
        if (!_host.Config.Current.Providers.Http.Sources.ContainsKey(sourceName))
        {
            Status($"There is no source called {sourceName} any more.");
            return;
        }

        var dialog = new LocationWindow(LocationLabel(sourceName), Resources) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Chosen is not { } place) return;

        try
        {
            // The move itself is shared with the band's own right-click menu, which reaches
            // it with no settings window in existence. What is left here is what only makes
            // sense with one open: saying so, and redrawing the rows that now read wrong.
            if (WeatherSources.MoveTo(_host, sourceName, place) is not { } message)
            {
                Status($"There is no source called {sourceName} any more.");
                return;
            }

            Status(message);
            RebuildAll();
        }
        catch (Exception ex)
        {
            Log.Error("Changing the weather location failed", ex);
            Status($"Could not save that: {ex.Message}");
        }
    }

    /// <summary>
    /// Column widths for the cell table, defined once.
    ///
    /// The heading and the rows read from the same array because the previous version had
    /// them in different panels entirely — the one label that existed, "SHARE OF THE BAND",
    /// was docked left while the shares themselves sat in the fourth column, so it ended up
    /// printed over the cell names and appeared to title those instead.
    /// </summary>
    private static readonly GridLength[] CellColumns =
    [
        new(26),                    // which cell
        new(1, GridUnitType.Star),  // shows
        new(132),                   // draws as
        new(88),                    // share
        new(48),                    // frame
        new(30)                     // everything else about this cell
    ];

    private static Grid CellGrid()
    {
        var grid = new Grid();
        foreach (var width in CellColumns)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });

        return grid;
    }

    private UIElement Heading(string text, int column, TextAlignment align = TextAlignment.Left)
    {
        // The right-aligned heading is pulled in from its column's edge, because SHARE and
        // FRAME are adjacent columns and at the edge the two words touched and read as one.
        var block = new TextBlock
        {
            Text = text.ToUpperInvariant(),
            Style = (Style)FindResource("Eyebrow"),
            TextAlignment = align,
            Margin = align switch
            {
                TextAlignment.Left => new Thickness(4, 0, 0, 5),
                TextAlignment.Right => new Thickness(0, 0, 9, 5),
                _ => new Thickness(0, 0, 0, 5)
            }
        };

        Grid.SetColumn(block, column);
        return block;
    }

    /// <summary>One cell: which one it is, what is in it, how big it is, and whether it is framed.</summary>
    /// <param name="effective">
    /// What this cell actually gets once blank shares and any overflow are settled. Shown as
    /// a ghost in the box when the share is blank, so an empty field still says how wide the
    /// cell will be rather than leaving the user to work it out.
    /// </param>
    private UIElement BuildCellRow(WidgetInstance widget, int ordinal, double effective)
    {
        var grid = CellGrid();
        grid.Margin = new Thickness(0, 0, 0, 7);

        // ---- which cell this is, matching its segment in the preview above
        var chip = BandPreview.Chip(ordinal, Resources);
        chip.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(chip, 0);
        grid.Children.Add(chip);

        // What this cell shows, chosen here rather than on another screen. Assigning
        // content used to mean selecting a cell, walking to Widgets, walking to Data,
        // and coming back — four screens to answer one question about one cell.
        var (face, detail, address) = DescribeCell(widget);

        var picker = new ValuePicker(
            _host.Hub?.CatalogIfBuilt?.Values.ToList() ?? [],
            a => _host.Hub?.Get(a),
            Animations.All,
            [.. Kits.All.Select(k => (Kit: k, InUse: k.IsOnPanel(ActivePanel)))],
            face, detail, Resources)
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0),
            ToolTip = address is null ? null : $"Reads {address}"
        };

        var cellId = widget.InstanceId;
        picker.Chosen += (_, content) => ApplyCellContent(cellId, content);

        // Right-click acts on whatever this particular cell reads, which for a weather cell
        // is where the weather is. Only offered when there is something to change, so the
        // menu never appears empty.
        if (MovableSourceFor(widget) is { } sourceName)
        {
            var menu = new ContextMenu();
            var item = new MenuItem { Header = "Change location…" };
            item.Click += (_, _) => ChangeWeatherLocation(sourceName);
            menu.Items.Add(item);
            picker.ContextMenu = menu;
        }

        Grid.SetColumn(picker, 1);
        grid.Children.Add(picker);

        // How it draws it — only for cells showing a reading. Weather, media and
        // animation are their own presentation, so the choice would be a menu of one.
        var presentations = _host.WidgetRegistry.Widgets.Values
            .Where(w => w.Manifest.Presentation)
            .OrderBy(w => w.Manifest.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (presentations.Any(w =>
                string.Equals(w.Manifest.Id, widget.WidgetId, StringComparison.OrdinalIgnoreCase)))
        {
            var method = new ComboBox
            {
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "How this value is drawn on the band."
            };

            foreach (var w in presentations)
                method.Items.Add(new ComboBoxItem { Content = w.Manifest.Name, Tag = w.Manifest.Id });

            method.SelectedIndex = Math.Max(0, presentations.FindIndex(w =>
                string.Equals(w.Manifest.Id, widget.WidgetId, StringComparison.OrdinalIgnoreCase)));

            method.SelectionChanged += (_, _) =>
            {
                if (_building || method.SelectedItem is not ComboBoxItem { Tag: string widgetId }) return;

                EditPanel($"{cellId} draws as a {widgetId}.", panel =>
                {
                    var live = Find(panel, cellId);
                    if (live is null ||
                        string.Equals(live.WidgetId, widgetId, StringComparison.OrdinalIgnoreCase)) return false;

                    live.WidgetId = widgetId;
                    return true;
                });

                BuildPanelsTab();
                BuildLibrary();
            };

            Grid.SetColumn(method, 2);
            grid.Children.Add(method);
        }
        else
        {
            // Weather, pictures and the ambient animations are their own presentation, so
            // the choice would be a menu of one. An em dash says the column does not apply
            // here rather than leaving a hole the eye reads as a missing control.
            var none = new TextBlock
            {
                Text = "—",
                Style = (Style)FindResource("Mono"),
                Foreground = (Brush)FindResource("InkFaint"),
                Margin = new Thickness(14, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "This one draws itself — there is nothing to choose."
            };

            Grid.SetColumn(none, 2);
            grid.Children.Add(none);
        }

        // Applied on Enter or when focus leaves, never per keystroke: every apply
        // re-registers the AppBar, and typing "40" through "4" would resize the desktop
        // twice on the way.
        var share = new TextBox
        {
            Text = widget.Percent is { } p ? p.ToString("0.#") : "",
            Width = 64,
            // Tighter than the window's standard field. At the shared padding a two-digit
            // share had its second digit clipped, which turned 24 into "2." on screen.
            Padding = new Thickness(8, 7, 8, 7),
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "This cell's share of the band. Leave it blank to take an equal cut of " +
                      "whatever the sized cells have not claimed."
        };

        // A blank box still has an answer — the cell is some width — so it shows the width
        // it will get, greyed. Blank used to read as "no size", which is not a thing a cell
        // can be.
        var ghost = new TextBlock
        {
            Text = $"{effective:0.#}",
            Foreground = (Brush)FindResource("InkFaint"),
            FontSize = 12.5,
            Margin = new Thickness(0, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            IsHitTestVisible = false,
            Visibility = widget.Percent is null ? Visibility.Visible : Visibility.Collapsed
        };

        share.TextChanged += (_, _) =>
            ghost.Visibility = share.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        var sharePair = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };

        sharePair.Children.Add(new Grid { Children = { share, ghost }, Width = 64 });
        sharePair.Children.Add(new TextBlock
        {
            Text = "%",
            Style = (Style)FindResource("Mono"),
            Foreground = (Brush)FindResource("InkDim"),
            Margin = new Thickness(5, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        });

        var id = widget.InstanceId;
        void Commit()
        {
            var text = share.Text.Trim().TrimEnd('%');
            double? wanted = string.IsNullOrEmpty(text) ? null
                : double.TryParse(text, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.CurrentCulture, out var parsed)
                    ? Math.Clamp(parsed, 1, 100)
                    : null;

            if (!string.IsNullOrEmpty(text) && wanted is null)
            {
                Status($"\"{text}\" is not a percentage.");
                share.Text = widget.Percent is { } current ? current.ToString("0.#") : "";
                return;
            }

            EditPanel(wanted is null ? $"{id} takes an equal share." : $"{id} takes {wanted:0.#}%.", cfg =>
            {
                var live = cfg.Widgets.FirstOrDefault(w =>
                    string.Equals(w.InstanceId, id, StringComparison.OrdinalIgnoreCase));
                if (live is null || Nullable.Equals(live.Percent, wanted)) return false;

                live.Percent = wanted;
                return true;
            });

            BuildPanelsTab();
        }

        share.LostKeyboardFocus += (_, _) => { if (!_building) Commit(); };
        share.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            e.Handled = true;
            Commit();
        };

        Grid.SetColumn(sharePair, 3);
        grid.Children.Add(sharePair);

        // The column heading carries the word, so the switch does not repeat it.
        var border = new CheckBox
        {
            IsChecked = widget.Border,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            ToolTip = "Draw this cell's outline and background. Off suits a picture or an " +
                      "animation, which a frame cuts out of the band rather than sits in it."
        };

        border.Checked += (_, _) => SetBorder(id, true);
        border.Unchecked += (_, _) => SetBorder(id, false);

        Grid.SetColumn(border, 4);
        grid.Children.Add(border);

        // Everything else this cell can have done to it. Reordering and removing used to be
        // three buttons on the Widgets destination acting on a second list of the same cells,
        // two clicks away from the cell you were looking at; changing where the weather is
        // was a right-click nothing announced.
        var more = new Button
        {
            Content = "···",
            Width = 28,
            Padding = new Thickness(0, 1, 0, 7),
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            ToolTip = "Move this cell, remove it, or change where it reads from."
        };

        more.Click += (_, _) =>
        {
            // Built on each click so what it offers matches where the cell is now: the first
            // cell cannot move earlier, and the previous click may have moved it.
            //
            // Assigned to the button rather than opened free-standing, because a ContextMenu
            // finds its styles through its logical parent — without this it renders in WPF's
            // stock white menu chrome inside a dark window.
            more.ContextMenu = BuildCellMenu(cellId);
            more.ContextMenu.PlacementTarget = more;

            // Opens to the left of the button with its top on the row's top. This column is
            // the last one in the row, so below-and-right put half the menu outside the
            // window — WPF flips a popup at the screen edge, and the window edge is not the
            // screen edge. PlacementMode.Left alone centres it vertically, which drapes a
            // four-item menu across the two rows either side of the one it belongs to.
            more.ContextMenu.Placement = PlacementMode.Custom;
            more.ContextMenu.CustomPopupPlacementCallback = (popup, _, _) =>
                [new CustomPopupPlacement(new Point(-popup.Width - 5, -6), PopupPrimaryAxis.Horizontal)];

            more.ContextMenu.IsOpen = true;
        };

        Grid.SetColumn(more, 5);
        grid.Children.Add(more);

        return grid;
    }

    /// <summary>What can be done to one cell beyond what its row already shows.</summary>
    private ContextMenu BuildCellMenu(string cellId)
    {
        var panel = ActivePanel;
        var index = panel is null ? -1 : panel.Widgets.FindIndex(w =>
            string.Equals(w.InstanceId, cellId, StringComparison.OrdinalIgnoreCase));
        var count = panel?.Widgets.Count ?? 0;

        // On a left or right band the cells run down the screen, so "left" would be wrong.
        var vertical = panel?.Edge is "left" or "right";

        var menu = new ContextMenu();

        var earlier = new MenuItem
        {
            Header = vertical ? "Move up" : "Move left",
            IsEnabled = index > 0
        };
        earlier.Click += (_, _) => MoveCell(cellId, -1);
        menu.Items.Add(earlier);

        var later = new MenuItem
        {
            Header = vertical ? "Move down" : "Move right",
            IsEnabled = index >= 0 && index < count - 1
        };
        later.Click += (_, _) => MoveCell(cellId, +1);
        menu.Items.Add(later);

        if (panel is not null && Find(panel, cellId) is { } cell &&
            MovableSourceFor(cell) is { } sourceName)
        {
            menu.Items.Add(new Separator());

            var where = new MenuItem { Header = "Change location…" };
            where.Click += (_, _) => ChangeWeatherLocation(sourceName);
            menu.Items.Add(where);
        }

        menu.Items.Add(new Separator());

        var remove = new MenuItem { Header = "Remove this cell", IsEnabled = index >= 0 };
        remove.Click += (_, _) => RemoveCell(cellId);
        menu.Items.Add(remove);

        return menu;
    }

    /// <summary>
    /// Shifts a cell one place along the band.
    ///
    /// Resolved by id inside the edit rather than by the index the menu was built with: the
    /// menu is a popup, and config can be reloaded from under it while it is open.
    /// </summary>
    private void MoveCell(string cellId, int delta)
    {
        var name = NameOf(cellId);

        EditPanel($"Moved {name} {(delta < 0 ? "towards the start" : "towards the end")} of the band.",
            panel =>
            {
                var index = panel.Widgets.FindIndex(w =>
                    string.Equals(w.InstanceId, cellId, StringComparison.OrdinalIgnoreCase));
                var target = index + delta;
                if (index < 0 || target < 0 || target >= panel.Widgets.Count) return false;

                var cell = panel.Widgets[index];
                panel.Widgets.RemoveAt(index);
                panel.Widgets.Insert(target, cell);
                return true;
            });

        BuildPanelsTab();
        BuildLibrary();
        RefreshCommandList();
    }

    /// <summary>
    /// Takes a cell off the band.
    ///
    /// The remaining shares are left alone. Four cells of twenty leave the last fifth of the
    /// band bare, which is a layout rather than a mistake — the summary under the rows says
    /// so, and "Distribute evenly" is one click away for anyone who wanted the other thing.
    /// </summary>
    private void RemoveCell(string cellId)
    {
        var name = NameOf(cellId);

        EditPanel($"Removed {name}.", panel =>
        {
            var index = panel.Widgets.FindIndex(w =>
                string.Equals(w.InstanceId, cellId, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return false;

            panel.Widgets.RemoveAt(index);
            return true;
        });

        BuildPanelsTab();
        BuildLibrary();
        RefreshCommandList();
    }

    /// <summary>
    /// What to call a cell in a status line — what it shows, not its instance id. Falls back
    /// to the id for a cell that has already gone.
    /// </summary>
    private string NameOf(string cellId)
    {
        var cell = ActivePanel is { } panel ? Find(panel, cellId) : null;
        return cell is null ? cellId : DescribeCell(cell).Face;
    }

    private static WidgetInstance? Find(PanelConfig panel, string instanceId) =>
        panel.Widgets.FirstOrDefault(w =>
            string.Equals(w.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// What a cell calls itself, and one line about it.
    ///
    /// Named after the thing rather than after the wiring. A cell built from the CPU kit
    /// reads five addresses and used to be titled after whichever one happened to be bound
    /// to <c>value</c> — "CPU Load", over the raw text <c>system:cpu.load</c>. That names a
    /// binding, not a cell, and it is the wrong answer to "what is in this one".
    ///
    /// The address is not lost; it moves to the row's tooltip, which is where a debugging
    /// fact belongs.
    /// </summary>
    private (string Face, string Detail, string? Address) DescribeCell(WidgetInstance widget)
    {
        widget.Inputs.TryGetValue("value", out var address);

        if (Kits.Match(widget) is { } kit) return (kit.Name, kit.ShortSummary(), address);

        switch (widget.WidgetId.ToLowerInvariant())
        {
            case "media":
                return (widget.GetString("mode") switch
                {
                    "gif" => "GIF",
                    "video" => "Video",
                    _ => "Pictures"
                }, MediaDetail(widget), null);

            case "animation":
                var preset = Animations.Find(widget.GetString("preset"));
                return (preset.Name, preset.Detail, null);
        }

        if (address is null) return ("Empty", "Click to choose what goes in this cell", null);

        var info = _host.Hub?.DescribeIfBuilt(address);
        if (info is null) return (address, "Nothing on this machine produces this value", address);

        // Why a cell is blank is the most useful thing this line can say, and the moment
        // someone wonders is the moment they are looking at the cell.
        var detail = info.Available
            ? info.Category
            : info.UnavailableReason ?? $"{info.Category} — not available";

        return (info.DisplayName, detail, address);
    }

    private static string MediaDetail(WidgetInstance widget)
    {
        if (!widget.Settings.TryGetValue("sources", out var raw) ||
            raw.ValueKind != System.Text.Json.JsonValueKind.Array) return "No file chosen yet";

        var count = raw.GetArrayLength();
        return count switch
        {
            0 => "No file chosen yet",
            1 => System.IO.Path.GetFileName(raw[0].GetString() ?? "") is { Length: > 0 } name
                ? name : "One file",
            _ => $"{count} pictures, shown in turn"
        };
    }

    /// <summary>
    /// Applies what the user picked for a cell.
    ///
    /// Changing kind rewrites the cell wholesale — inputs and settings both — because the
    /// leftovers of the previous kind are never harmless: a media cell that kept a `label`
    /// from the sensor it used to be captions someone's photograph with "GPU CORE TEMP".
    /// </summary>
    private void ApplyCellContent(string instanceId, CellContent content)
    {
        // A kit binds every reading about one part at once, which is the whole reason it
        // exists: getting a good CPU cell by hand means knowing that load, Tctl
        // temperature, processor performance, fan duty and pump duty are five parts of one
        // answer, and which input each belongs on.
        if (content.KitId is { } kitId)
        {
            var kit = Kits.All.FirstOrDefault(k =>
                string.Equals(k.Id, kitId, StringComparison.OrdinalIgnoreCase));
            if (kit is null) return;

            EditPanel($"{instanceId} shows {kit.Name}.", panel =>
            {
                var live = Find(panel, instanceId);
                if (live is null) return false;

                kit.ApplyTo(live);
                return true;
            });

            BuildPanelsTab();
            BuildLibrary();
            return;
        }

        if (content.Kind is CellKind.Images or CellKind.Gif or CellKind.Video)
        {
            ChooseMedia(instanceId, content.Kind);
            return;
        }

        if (content.Kind == CellKind.Animation)
        {
            // Already an animation, so this is one word of one cell's config changing and
            // the widget can adopt it where it stands. Going through EditPanel would save,
            // reload, find the panel's fingerprint changed and rebuild the whole band —
            // several seconds of every cell disappearing to swap one canvas.
            if (ActivePanel is { } current &&
                Find(current, instanceId) is { WidgetId: "animation" } &&
                content.Preset is { } chosen)
            {
                _host.SetWidgetSetting(current.Id, instanceId, "preset",
                    System.Text.Json.JsonSerializer.SerializeToElement(chosen));

                Status($"{instanceId} plays {chosen}.");
                BuildPanelsTab();
                BuildLibrary();
                return;
            }

            EditPanel($"{instanceId} plays {content.Preset}.", panel =>
            {
                var live = Find(panel, instanceId);
                if (live is null) return false;

                live.WidgetId = "animation";
                live.Inputs.Clear();
                live.Settings.Clear();
                live.Settings["preset"] = System.Text.Json.JsonSerializer.SerializeToElement(content.Preset ?? "aurora");
                return true;
            });

            BuildPanelsTab();
            BuildLibrary();
            return;
        }

        if (content.Address is not { } address) return;

        var info = _host.Hub?.DescribeIfBuilt(address);

        EditPanel($"{instanceId} shows {info?.DisplayName ?? address}.", panel =>
        {
            var live = Find(panel, instanceId);
            if (live is null) return false;

            // Coming back from a media or animation cell there is no presentation to keep,
            // so one is chosen from what the value is: a percentage or a temperature has a
            // range worth drawing, anything else does not.
            var wasReading = _host.WidgetRegistry.Widgets.Values.Any(w =>
                w.Manifest.Presentation &&
                string.Equals(w.Manifest.Id, live.WidgetId, StringComparison.OrdinalIgnoreCase));

            if (!wasReading)
            {
                live.Settings.Clear();
                live.WidgetId = info?.Kind is ValueKind.Percentage or ValueKind.Temperature
                    ? "meter" : "readout";
            }

            live.Inputs.Clear();
            live.Inputs["value"] = address;

            // The label and unit described the address it used to read.
            live.Settings.Remove("label");
            live.Settings.Remove("unit");
            live.Settings.Remove("sources");
            live.Settings.Remove("preset");
            live.Settings.Remove("mode");
            return true;
        });

        BuildPanelsTab();
        BuildLibrary();
    }

    private void SetBorder(string instanceId, bool framed)
    {
        if (_building) return;

        EditPanel(framed ? $"{instanceId} is framed." : $"{instanceId} has no frame.", panel =>
        {
            var live = panel.Widgets.FirstOrDefault(w =>
                string.Equals(w.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase));
            if (live is null || live.Border == framed) return false;

            live.Border = framed;
            return true;
        });
    }

    /// <summary>
    /// Grows or shrinks the grid, then re-splits the band evenly.
    ///
    /// New cells arrive unbound rather than pre-filled with a guess: the next step is
    /// picking what goes in them, and a cell that already shows something invites the user
    /// to leave a value they did not choose.
    /// </summary>
    private void SetCellCount(int wanted)
    {
        if (_building) return;

        EditPanel($"{wanted} cell{(wanted == 1 ? "" : "s")}.", panel =>
        {
            if (panel.Widgets.Count == wanted) return false;

            while (panel.Widgets.Count > wanted)
                panel.Widgets.RemoveAt(panel.Widgets.Count - 1);

            for (var n = panel.Widgets.Count; n < wanted; n++)
            {
                var id = $"cell{n + 1}";
                var suffix = 2;
                while (panel.Widgets.Any(w => string.Equals(w.InstanceId, id, StringComparison.OrdinalIgnoreCase)))
                    id = $"cell{n + 1}-{suffix++}";

                panel.Widgets.Add(new WidgetInstance { WidgetId = "readout", InstanceId = id });
            }

            ApplyEvenShares(panel);
            return true;
        });

        BuildPanelsTab();
        BuildLibrary();
    }

    private void DistributeEvenly()
    {
        EditPanel("Shares distributed evenly.", panel =>
        {
            if (panel.Widgets.Count == 0) return false;
            ApplyEvenShares(panel);
            return true;
        });

        BuildPanelsTab();
    }

    /// <summary>
    /// Splits the band equally, giving the rounding remainder to the last cell so the
    /// shares total exactly 100 — three cells of 33.3 leave a 0.1% gap at the end of the
    /// band, which is a visible sliver on a wide monitor.
    /// </summary>
    private static void ApplyEvenShares(PanelConfig panel)
    {
        var count = panel.Widgets.Count;
        if (count == 0) return;

        var each = Math.Round(100d / count, 1);
        for (var i = 0; i < count; i++)
            panel.Widgets[i].Percent = each;

        panel.Widgets[^1].Percent = Math.Round(100 - each * (count - 1), 1);
    }

    /// <summary>A labelled row: an eyebrow on the left, a control on the right.</summary>
    private UIElement Row(string label, UIElement content)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var text = new TextBlock
        {
            Text = label.ToUpperInvariant(),
            Style = (Style)FindResource("Eyebrow"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0)
        };

        Grid.SetColumn(text, 0);
        Grid.SetColumn(content, 1);
        grid.Children.Add(text);
        grid.Children.Add(content);
        return grid;
    }

    /// <summary>A one-of-N picker drawn as a single segmented control.</summary>
    private UIElement Segments(
        IReadOnlyList<(string Label, object Value)> options,
        object current,
        Action<object> onChosen,
        double width)
    {
        var shell = new Border
        {
            Background = (Brush)FindResource("Sunken"),
            BorderBrush = (Brush)FindResource("RuleSoft"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Left
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var group = Guid.NewGuid().ToString("n");

        foreach (var (label, value) in options)
        {
            var segment = new RadioButton
            {
                Content = label,
                Style = (Style)FindResource("Segment"),
                GroupName = group,
                MinWidth = width,
                IsChecked = Equals(value, current) ||
                            (current is string s && value is string v &&
                             string.Equals(s, v, StringComparison.OrdinalIgnoreCase))
            };

            var chosen = value;
            segment.Checked += (_, _) => { if (!_building) onChosen(chosen); };
            row.Children.Add(segment);
        }

        shell.Child = row;
        return shell;
    }

    private Border BuildAppearanceCard(PanelConfig panel)
    {
        var card = NewCard();
        var stack = (StackPanel)card.Child;

        stack.Children.Add(new TextBlock { Text = "Appearance", Style = (Style)FindResource("Section") });
        stack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Muted"),
            Margin = new Thickness(0, 0, 0, 14),
            Text = "Templates restyle the band in place. Colours reach the widgets too."
        });

        var templates = Templates.All().ToList();
        var box = new ComboBox();
        foreach (var template in templates)
            box.Items.Add(new ComboBoxItem { Content = $"{template.Name} — {template.Description}", Tag = template.Id });

        box.SelectedIndex = Math.Max(0, templates.FindIndex(t =>
            string.Equals(t.Id, panel.Template, StringComparison.OrdinalIgnoreCase)));

        box.SelectionChanged += (_, _) =>
        {
            if (_building || box.SelectedItem is not ComboBoxItem { Tag: string id }) return;

            var current = ActivePanel;
            if (current is null || string.Equals(current.Template, id, StringComparison.OrdinalIgnoreCase)) return;

            // Templates restyle in place, so this does not go through EditPanel — but it
            // does go through the host, which knows to refresh the panel's fingerprint. Doing
            // the same three lines here without that meant the file watcher tore the panel
            // down and rebuilt it half a second after every restyle.
            _host.SetTemplate(current.Id, id);
            Status($"Template: {templates.First(t => t.Id == id).Name}.");
        };

        stack.Children.Add(Labelled("Template", box));
        return card;
    }

    private Border BuildBehaviourCard(PanelConfig panel)
    {
        var card = NewCard();
        var stack = (StackPanel)card.Child;

        stack.Children.Add(new TextBlock { Text = "Behaviour", Style = (Style)FindResource("Section") });
        stack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Muted"),
            Margin = new Thickness(0, 0, 0, 6),
            Text = "Both take effect immediately."
        });

        stack.Children.Add(Toggle(
            "Reserve screen space",
            "Maximized windows size around the band instead of sitting under it.",
            panel.ReserveWorkArea,
            on => EditPanel(on ? "Reserving screen space." : "Floating over the desktop.", p =>
            {
                if (p.ReserveWorkArea == on) return false;
                p.ReserveWorkArea = on;
                return true;
            })));

        stack.Children.Add(Toggle(
            "Click through the band",
            "Clicks pass to whatever is underneath. Widgets stop responding.",
            panel.ClickThrough,
            on => EditPanel(on ? "Clicks pass through." : "Widgets are clickable.", p =>
            {
                if (p.ClickThrough == on) return false;
                p.ClickThrough = on;
                return true;
            })));

        return card;
    }

    /// <summary>A switch with a title and a line of explanation, laid out as one row.</summary>
    private UIElement Toggle(string title, string detail, bool value, Action<bool> onChanged)
    {
        var text = new StackPanel { Margin = new Thickness(0, 0, 20, 0) };
        text.Children.Add(new TextBlock { Text = title, FontSize = 13 });
        text.Children.Add(new TextBlock
        {
            Text = detail,
            Style = (Style)FindResource("Muted"),
            Margin = new Thickness(0, 2, 0, 0)
        });

        var check = new CheckBox
        {
            Content = text,
            IsChecked = value,
            Margin = new Thickness(0, 10, 0, 0)
        };

        check.Checked += (_, _) => { if (!_building) onChanged(true); };
        check.Unchecked += (_, _) => { if (!_building) onChanged(false); };
        return check;
    }

    // ======================================================== Widget library

    /// <summary>
    /// What is installed, in two groups that answer "what is this thing".
    ///
    /// The list used to be flat, and every row's second line was the widget's capabilities —
    /// "Respond to clicks and hover" on all ten of them, which is not a description of
    /// anything. Each manifest already carries a sentence saying what the widget draws, and
    /// that sentence is what someone reading this list wants.
    ///
    /// The split is the manifest's own <see cref="WidgetManifest.Presentation"/> flag, so it
    /// cannot disagree with what the "Draws as" column on Panel actually offers. It is the
    /// distinction that makes the screen legible: a meter is a way of drawing any value and
    /// needs one from Data, whereas the weather brings its own.
    ///
    /// Widgets that failed to load stay visible with the reason. From the user's side a
    /// rejected folder is otherwise indistinguishable from having copied it to the wrong
    /// place, and the reasons are specific — a manifest id that disagrees with its folder,
    /// an entry file resolving outside it, a capability that does not exist.
    /// </summary>
    private void BuildLibrary()
    {
        var restore = (LibraryList.SelectedItem as ListBoxItem)?.Tag is InstalledWidget was
            ? was.Manifest.Id
            : null;

        LibraryList.Items.Clear();

        var registry = _host.WidgetRegistry;
        WidgetsFolderText.Text = registry.WidgetsRoot;
        WidgetsFolderText.ToolTip = registry.WidgetsRoot;

        var installed = registry.Widgets.Values
            .OrderBy(w => w.Manifest.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // The self-contained ones come first: they are the shorter group, so both headings
        // fit on screen at once, and they are the ones that do something the moment they are
        // added rather than sending the user off to find a value for them.
        AddLibraryGroup(
            installed.Where(w => !w.Manifest.Presentation),
            "CELLS THAT BRING THEIR OWN CONTENT",
            "Add one and it works straight away. There is nothing to bind.");

        AddLibraryGroup(
            installed.Where(w => w.Manifest.Presentation),
            "WAYS TO DRAW A VALUE",
            "Pick one as a cell's “Draws as” on Panel. Each needs a value from Data.");

        if (registry.Rejected.Count > 0)
        {
            LibraryList.Items.Add(GroupHeader(
                "NOT LOADED",
                $"{registry.Rejected.Count} folder(s) in the widgets folder could not be used."));

            foreach (var (folder, reason) in registry.Rejected)
            {
                var row = NewRow(folder, reason, dimmed: true);
                row.IsEnabled = false;
                LibraryList.Items.Add(row);
            }
        }

        if (LibraryList.Items.Count == 0)
        {
            LibraryList.Items.Add(EmptyRow(
                "No widgets installed. Open the folder, copy one in, then rescan."));
            return;
        }

        Reselect(LibraryList, tag => tag is InstalledWidget widget &&
            string.Equals(widget.Manifest.Id, restore, StringComparison.OrdinalIgnoreCase));
    }

    private void AddLibraryGroup(IEnumerable<InstalledWidget> widgets, string heading, string detail)
    {
        var group = widgets.ToList();
        if (group.Count == 0) return;

        LibraryList.Items.Add(GroupHeader(heading, detail));
        foreach (var widget in group) LibraryList.Items.Add(LibraryRow(widget));
    }

    /// <summary>
    /// One widget: what it is called, what it draws, and whether anything is using it.
    ///
    /// Tagged with the <see cref="InstalledWidget"/> rather than an id, which is safe here
    /// where it would not be for a cell: the registry object is immutable metadata about a
    /// folder on disk, not a slice of the config graph that the next save replaces.
    /// </summary>
    private ListBoxItem LibraryRow(InstalledWidget widget)
    {
        var manifest = widget.Manifest;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };

        // The name carries the weight and the id trails it in mono, because the two are not
        // equally interesting: the name is how you recognise it, the id is what you would
        // type into config.json. Separated by a middle dot they read as equals, which is how
        // "Animation · animation" ended up looking like a mistake.
        var title = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        title.Inlines.Add(new System.Windows.Documents.Run(manifest.Name) { FontSize = 13 });
        title.Inlines.Add(new System.Windows.Documents.Run("   " + manifest.Id)
        {
            FontFamily = (FontFamily)FindResource("FontMono"),
            FontSize = 10.5,
            Foreground = (Brush)FindResource("InkFaint")
        });

        text.Children.Add(title);
        text.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(manifest.Description)
                ? "This widget's manifest says nothing about what it draws."
                : manifest.Description,
            Style = (Style)FindResource("Muted"),
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        Grid.SetColumn(text, 0);
        grid.Children.Add(text);

        var side = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        side.Children.Add(new TextBlock
        {
            Text = UsageOf(manifest.Id),
            Style = (Style)FindResource("Eyebrow"),
            TextAlignment = TextAlignment.Right,
            Margin = new Thickness(0)
        });
        side.Children.Add(new TextBlock
        {
            Text = "v" + manifest.Version,
            Style = (Style)FindResource("Mono"),
            FontSize = 10.5,
            Foreground = (Brush)FindResource("InkFaint"),
            TextAlignment = TextAlignment.Right,
            Margin = new Thickness(0, 3, 0, 0)
        });

        Grid.SetColumn(side, 1);
        grid.Children.Add(side);

        var item = new ListBoxItem
        {
            Content = grid,
            Tag = widget,
            Padding = new Thickness(12, 8, 12, 8),
            ToolTip = LibraryTooltip(widget)
        };

        AutomationProperties.SetName(item, $"{manifest.Name}. {manifest.Description} {UsageOf(manifest.Id)}");
        return item;
    }

    /// <summary>
    /// How many cells use this widget, counted across every panel.
    ///
    /// Across every panel rather than only the one being edited, because "not in use" about
    /// a widget that is on the panel next door is simply false, and with more than one panel
    /// in config the sidebar makes it easy to be looking at the other one.
    /// </summary>
    private string UsageOf(string widgetId)
    {
        var here = 0;
        var elsewhere = 0;

        foreach (var panel in _host.Config.Current.Panels)
        {
            var count = panel.Widgets.Count(w =>
                string.Equals(w.WidgetId, widgetId, StringComparison.OrdinalIgnoreCase));

            if (string.Equals(panel.Id, _activePanelId, StringComparison.OrdinalIgnoreCase)) here += count;
            else elsewhere += count;
        }

        return (here, elsewhere) switch
        {
            (0, 0) => "not in use",
            (_, 0) => here == 1 ? "1 cell on this panel" : $"{here} cells on this panel",
            (0, _) => elsewhere == 1 ? "1 cell on another panel" : $"{elsewhere} cells elsewhere",
            _ => $"{here} here · {elsewhere} elsewhere"
        };
    }

    /// <summary>The facts a row has no room for: what it reads, and what it is allowed to do.</summary>
    private static string LibraryTooltip(InstalledWidget widget)
    {
        var manifest = widget.Manifest;
        var lines = new List<string> { $"{manifest.Name}  ·  {manifest.Id}  ·  version {manifest.Version}" };

        if (!string.IsNullOrWhiteSpace(manifest.Author)) lines.Add($"By {manifest.Author}");

        lines.Add(manifest.Inputs.Count == 0
            ? "Reads nothing — it draws itself."
            : "Reads: " + string.Join(", ", manifest.Inputs.Keys));

        lines.Add(widget.GrantedCapabilities.Count == 0
            ? "Allowed to do nothing beyond drawing."
            : "Allowed to: " + string.Join(", ",
                widget.GrantedCapabilities.Select(WidgetCapabilities.Describe)));

        if (manifest.Actions.Count > 0)
            lines.Add($"Offers {manifest.Actions.Count} action(s) you can bind a command to.");

        return string.Join("\n", lines);
    }

    private void OnRescanWidgets(object sender, RoutedEventArgs e)
    {
        _host.RescanWidgets();
        BuildLibrary();

        var registry = _host.WidgetRegistry;
        Status($"{registry.Widgets.Count} widget(s) installed" +
               (registry.Rejected.Count > 0 ? $", {registry.Rejected.Count} rejected" : "") + ".");
    }

    private void OnOpenWidgetsFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                _host.WidgetRegistry.WidgetsRoot) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("Could not open the widgets folder.", ex);
            Status("Could not open the widgets folder; see the log.");
        }
    }

    /// <summary>
    /// Puts a cell on the band using the selected widget.
    ///
    /// What "using this widget" means depends on the widget, and the previous version had one
    /// answer for all of them: append it with no inputs. For a meter that is right — the next
    /// question is which value, and Panel asks it. For the weather it produced an empty sky,
    /// and for the clock a cell that drew nothing, because both read specific named inputs
    /// that no list of addresses tells you about.
    ///
    /// <para>
    /// It also no longer quietly binds whatever happened to be selected on the Data
    /// destination. That was a real convenience and an invisible one: the selection survives
    /// leaving the screen, so adding a widget an hour later bound it to a value the user had
    /// forgotten they clicked, and nothing anywhere said where the binding came from. Picking
    /// content for a cell belongs on the cell's own row, which is where it now is.
    /// </para>
    /// </summary>
    private void OnAddFromLibrary(object sender, RoutedEventArgs e)
    {
        if (LibraryList.SelectedItem is not ListBoxItem { Tag: InstalledWidget widget })
        {
            Status("Pick a widget in the library first.");
            return;
        }

        var manifest = widget.Manifest;

        // A widget that is its own subject is useless unbound, and where exactly one
        // ready-made cell is built on it, that cell is what adding it means. Duplicates are
        // allowed: the row says how many are already on the band, and refusing a legal
        // arrangement because it is unusual is worse than making it.
        var kits = Kits.All
            .Where(k => string.Equals(k.WidgetId, manifest.Id, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (!manifest.Presentation && kits.Count == 1)
        {
            var kit = kits[0];
            AddCell(kit.Id, $"Added {kit.Name}.", kit.ApplyTo);
            return;
        }

        switch (manifest.Id.ToLowerInvariant())
        {
            // The next thing needed is a file, so ask for it rather than leaving an empty
            // cell and a status line about where to find the chooser.
            case "media":
                if (AddCell("media", "Added a picture cell.", cell =>
                    {
                        cell.WidgetId = "media";
                        cell.Border = false;
                    }) is { } mediaCell)
                {
                    ChooseMedia(mediaCell, CellKind.Images);
                }

                return;

            case "animation":
                var preset = Animations.Find("aurora");
                AddCell("ambient", $"Added {preset.Name}.", cell =>
                {
                    cell.WidgetId = "animation";
                    cell.Border = false;
                    cell.Settings["preset"] =
                        System.Text.Json.JsonSerializer.SerializeToElement(preset.Id);
                });
                return;
        }

        // A presentation widget draws whatever it is handed, so the cell arrives empty and
        // there is exactly one thing left to do. Going to Panel is the honest next step:
        // staying here would leave the user on a screen with no way to finish.
        if (AddCell(manifest.Id, $"Added a cell drawn as {manifest.Name}.",
                cell => cell.WidgetId = manifest.Id) is null) return;

        NavPanels.IsChecked = true;
        Status($"Added a cell drawn as {manifest.Name}. Choose what it shows under Layout.");
    }

    // ============================================================ adding cells

    /// <summary>
    /// Appends a cell to the active panel and returns its instance id, or null if nothing
    /// was added.
    ///
    /// Every add on this screen comes through here, so they cannot drift apart. There used
    /// to be two: this one, and <c>AppHost.AddWidget</c>, which saved and then patched the
    /// live panel itself instead of going round the reload every other edit uses.
    /// </summary>
    /// <param name="baseId">
    /// The instance id to aim for. Suffixed with a number if the panel already has it — ids
    /// key the per-instance origin the widget sandbox depends on, so a collision would put
    /// two widgets in one security context.
    /// </param>
    private string? AddCell(string baseId, string message, Action<WidgetInstance> fill)
    {
        if (ActivePanel is null) { Status("No panel selected."); return null; }

        var instanceId = "";
        var madeRoom = false;

        var added = EditPanel(message, panel =>
        {
            instanceId = UniqueId(panel, baseId);

            var cell = new WidgetInstance { WidgetId = "readout", InstanceId = instanceId };
            fill(cell);

            panel.Widgets.Add(cell);
            madeRoom = MakeRoomForLast(panel);
            return true;
        });

        if (!added) return null;

        BuildPanelsTab();
        BuildLibrary();
        RefreshCommandList();

        if (madeRoom) Status($"{message} The band was full, so the shares were split evenly.");
        return instanceId;
    }

    private static string UniqueId(PanelConfig panel, string baseId)
    {
        var id = string.IsNullOrWhiteSpace(baseId) ? "cell" : baseId;
        var candidate = id;

        for (var n = 2; panel.Widgets.Any(w =>
                 string.Equals(w.InstanceId, candidate, StringComparison.OrdinalIgnoreCase)); n++)
        {
            candidate = $"{id}{n}";
        }

        return candidate;
    }

    /// <summary>
    /// Splits the band evenly if the cell just appended would be invisible, and reports
    /// whether it did.
    ///
    /// A new cell arrives with no share, which means "an equal cut of what the sized cells
    /// did not claim" — and on the default panel they claim all of it. So adding a sixth cell
    /// to five twenties produced a cell nought percent wide: config changed, the band did
    /// not, and the only honest reading of that from the user's side is that the button is
    /// broken. Choosing the number of cells on Panel has always redistributed for this exact
    /// reason; adding one from the library or from Data now does the same.
    /// </summary>
    private static bool MakeRoomForLast(PanelConfig panel)
    {
        var shares = BandShares.Effective([.. panel.Widgets.Select(w => w.Percent)], panel.Align);
        if (shares.Length == 0 || shares[^1] >= 2) return false;

        ApplyEvenShares(panel);
        return true;
    }

    /// <summary>
    /// Picks the files a media cell shows.
    ///
    /// The chosen files are copied into the media widget's own folder rather than
    /// referenced where they sit. A widget origin can only fetch from itself, so pointing
    /// one at an arbitrary path would mean opening a general door out of the sandbox and
    /// into the user's disk — for every widget, including ones they did not write. Copying
    /// costs a few megabytes and leaves the isolation exactly as it was.
    /// </summary>
    private void ChooseMedia(string instanceId, CellKind kind)
    {
        // The filter follows the kind the user picked. Offering every media type behind
        // one "Media" button and letting the file extension decide what happens is how you
        // get someone quietly ending up with a rotating slideshow they asked to be a video.
        var (title, filter, many) = kind switch
        {
            CellKind.Gif => ("Pick a GIF", "Animated GIF|*.gif|All files|*.*", false),
            CellKind.Video => ("Pick a video", "Video|*.mp4;*.webm;*.m4v;*.mov|All files|*.*", false),
            _ => ("Pick one or more pictures",
                  "Pictures|*.png;*.jpg;*.jpeg;*.webp;*.avif;*.bmp;*.gif|All files|*.*", true)
        };

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = title,
            Multiselect = many,
            Filter = filter
        };

        if (dialog.ShowDialog(this) != true) return;

        var assets = Path.Combine(_host.WidgetRegistry.WidgetsRoot, "media", "assets");
        var names = new List<string>();

        try
        {
            Directory.CreateDirectory(assets);

            foreach (var source in dialog.FileNames)
            {
                // Two pictures called photo.jpg from different folders must not overwrite
                // each other, and the name has to stay a plain file name because the
                // widget builds a relative URL from it.
                var name = Path.GetFileName(source);
                var target = Path.Combine(assets, name);
                var n = 2;

                while (File.Exists(target) && !SameFile(source, target))
                {
                    name = $"{Path.GetFileNameWithoutExtension(source)}-{n++}{Path.GetExtension(source)}";
                    target = Path.Combine(assets, name);
                }

                File.Copy(source, target, overwrite: true);
                names.Add(name);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Copying media into the widget folder failed.", ex);
            Status($"Could not copy those files: {ex.Message}");
            return;
        }

        EditPanel($"{instanceId} shows {names.Count} file(s).", panel =>
        {
            var live = Find(panel, instanceId);
            if (live is null) return false;

            live.WidgetId = "media";
            live.Inputs.Clear();
            live.Settings.Clear();
            live.Settings["mode"] = System.Text.Json.JsonSerializer.SerializeToElement(
                kind switch { CellKind.Gif => "gif", CellKind.Video => "video", _ => "images" });
            live.Settings["sources"] = System.Text.Json.JsonSerializer.SerializeToElement(names);

            // A picture with a frame round it is a picture cut out of the band. Someone can
            // turn the frame back on in the same row if they want one.
            live.Border = false;
            return true;
        });

        BuildPanelsTab();
        BuildLibrary();
    }

    private static bool SameFile(string a, string b)
    {
        try { return new FileInfo(a).Length == new FileInfo(b).Length; }
        catch (IOException) { return false; }
    }

    // ============================================================== Data tab

    private sealed record AddressRow(AddressInfo Info, string Search);

    /// <summary>
    /// How many rows the list will draw at once.
    ///
    /// These items are built by hand rather than virtualised, so every one of them is a real
    /// visual. The catalog reaches several hundred entries on a machine with a few drives and
    /// a motherboard sensor chip, and drawing all of them costs more than anyone gains from
    /// scrolling past four hundred rows they did not search for.
    /// </summary>
    private const int AddressLimit = 400;

    /// <summary>
    /// Whether values that cannot be read right now are hidden.
    ///
    /// Shown by default, and deliberately: a sensor this machine has but cannot reach is
    /// exactly what someone hunting for a missing reading is looking for, and hiding it by
    /// default would make "my CPU temperature is not in the list" indistinguishable from
    /// "this app does not do CPU temperature". Hiding them is a choice, not the state.
    /// </summary>
    private bool _hideUnavailable;

    /// <summary>
    /// Fills the Data destination, building the address catalog off the UI thread if it
    /// does not exist yet.
    ///
    /// Building it enumerates every provider's addresses, which for the sensor provider
    /// means walking the hardware tree under a lock. Doing that inline froze the settings
    /// window during construction — for a fraction of a second on this machine, and for
    /// however long the slowest sensor stack on someone else's takes.
    /// </summary>
    private async void BuildAddressListAsync()
    {
        _allRows.Clear();
        AddressList.Items.Clear();

        if (_host.Hub is not { } hub) return;

        var catalog = hub.CatalogIfBuilt;
        if (catalog is null)
        {
            AddressList.Items.Add(EmptyRow("Reading available data sources…"));
            try
            {
                catalog = await hub.BuildCatalogAsync();
            }
            catch (Exception ex)
            {
                Log.Error("Building the address catalog failed.", ex);
                AddressList.Items.Clear();
                AddressList.Items.Add(EmptyRow("Could not read available data sources; see the log."));
                return;
            }

            // The window can be closed while the catalog is still being built.
            if (!IsLoaded) return;

            // The other screens rendered without metadata while this was in flight, so their
            // cells showed instance ids instead of names. Redraw them now.
            BuildPanelsTab();
            RefreshCommandList();
        }

        Populate(catalog);
    }

    private void Populate(IReadOnlyDictionary<string, AddressInfo> catalog)
    {
        _allRows.Clear();

        foreach (var info in catalog.Values
                     .OrderBy(v => v.Category, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(v => v.DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            _allRows.Add(new AddressRow(info,
                $"{info.DisplayName} {info.Category} {info.Address}".ToLowerInvariant()));
        }

        ApplyAddressFilter(SearchBox.Text ?? "");
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = string.IsNullOrEmpty(SearchBox.Text)
            ? Visibility.Visible : Visibility.Collapsed;

        ApplyAddressFilter(SearchBox.Text ?? "");
    }

    private void OnHideUnavailableChanged(object sender, RoutedEventArgs e)
    {
        _hideUnavailable = HideUnavailable.IsChecked == true;
        ApplyAddressFilter(SearchBox.Text ?? "");
    }

    /// <summary>
    /// Redraws the list: grouped by category, filtered by the search box, and re-read live
    /// as it goes.
    ///
    /// Grouped because the category used to be repeated on every one of several hundred rows,
    /// which spends the most valuable column in the row saying the same word as the row above.
    /// A header says it once.
    /// </summary>
    private void ApplyAddressFilter(string query)
    {
        var restore = (AddressList.SelectedItem as ListBoxItem)?.Tag is AddressInfo picked
            ? picked.Address
            : null;

        AddressList.Items.Clear();

        var terms = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var matched = _allRows
            .Where(r => !_hideUnavailable || r.Info.Available)
            .Where(r => terms.Length == 0 || terms.All(t => r.Search.Contains(t)))
            .ToList();

        // GroupBy keeps first-appearance order and _allRows is already sorted by category,
        // so the groups come out in the same order the rows would have.
        var shown = 0;
        var truncated = false;

        foreach (var group in matched.GroupBy(r => r.Info.Category, StringComparer.OrdinalIgnoreCase))
        {
            if (shown >= AddressLimit) { truncated = true; break; }

            AddressList.Items.Add(GroupHeader(group.Key.ToUpperInvariant()));

            foreach (var row in group)
            {
                if (shown >= AddressLimit) { truncated = true; break; }

                shown++;
                AddressList.Items.Add(AddressRowItem(row.Info));
            }
        }

        RefreshUnavailableToggle();

        if (_allRows.Count == 0) return;

        if (matched.Count == 0)
        {
            AddressList.Items.Add(EmptyRow(terms.Length > 0
                ? "Nothing matches that."
                : "Nothing to show. Turn the filter below off."));
        }

        // Said out loud rather than left as a silent cut-off, which is the difference between
        // a list that ran out and a machine that has no more sensors.
        AddressCount.Text = truncated
            ? $"first {shown} of {matched.Count} shown — narrow the search"
            : matched.Count == _allRows.Count
                ? $"{matched.Count} values"
                : $"{matched.Count} of {_allRows.Count} values";

        Reselect(AddressList, tag => tag is AddressInfo info &&
            string.Equals(info.Address, restore, StringComparison.OrdinalIgnoreCase));
    }

    private void RefreshUnavailableToggle()
    {
        var unavailable = _allRows.Count(r => !r.Info.Available);

        // Nothing to hide, so nothing to offer. A switch that cannot change anything still
        // invites the user to try it.
        HideUnavailable.Visibility = unavailable == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (unavailable == 0) return;

        HideUnavailable.Content = new TextBlock
        {
            Text = unavailable == 1
                ? "Hide the one value that cannot be read"
                : $"Hide the {unavailable} values that cannot be read",
            FontSize = 12.5
        };

        _building = true;
        try { HideUnavailable.IsChecked = _hideUnavailable; }
        finally { _building = false; }
    }

    /// <summary>
    /// One value: what it is, where it comes from, and what it says right now.
    ///
    /// The reading is in its own right-hand column so the numbers line up down the list.
    /// It used to be appended to the address in one run of monospace text, which put the
    /// only changing part of the row at a different horizontal position on every line.
    /// </summary>
    private ListBoxItem AddressRowItem(AddressInfo info)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(132) });

        var text = new StackPanel
        {
            Margin = new Thickness(0, 0, 12, 0),
            Opacity = info.Available ? 1.0 : 0.6
        };

        text.Children.Add(new TextBlock
        {
            Text = info.DisplayName,
            FontSize = 13,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        text.Children.Add(new TextBlock
        {
            Text = info.Address,
            Style = (Style)FindResource("Mono"),
            FontSize = 10.5,
            Foreground = (Brush)FindResource("InkFaint"),
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        Grid.SetColumn(text, 0);
        grid.Children.Add(text);

        var live = info.Available ? _host.Hub?.Get(info.Address) : null;

        var reading = new TextBlock
        {
            Text = !info.Available
                ? "cannot be read"
                : live is null ? "—" : $"{live.AsText} {info.Unit}".TrimEnd(),
            Style = (Style)FindResource("Mono"),
            FontSize = info.Available ? 13 : 11,
            Foreground = (Brush)FindResource(info.Available ? "Ink" : "InkFaint"),
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        Grid.SetColumn(reading, 1);
        grid.Children.Add(reading);

        var tip = new List<string> { info.Address, info.Category };
        if (!info.Available)
        {
            if (info.UnavailableReason is { Length: > 0 } reason) tip.Add(reason);
            if (info.FixHint is { Length: > 0 } fix) tip.Add(fix);
        }

        // Tighter than the window's standard row. There are two hundred of these and the
        // list is the whole screen, so a few pixels a row is a couple more rows visible.
        var item = new ListBoxItem
        {
            Content = grid,
            Tag = info,
            Padding = new Thickness(12, 7, 12, 7),
            ToolTip = string.Join("\n", tip)
        };

        AutomationProperties.SetName(item, $"{info.DisplayName}, {info.Category}. {reading.Text}");
        return item;
    }

    /// <summary>
    /// Puts a cell showing this value at the end of the band.
    ///
    /// Bound by address alone: the label, unit and range come from the catalog, so there is
    /// no form to fill in to get a correct cell out of this.
    /// </summary>
    private void OnAddAddress(object sender, RoutedEventArgs e)
    {
        if (AddressList.SelectedItem is not ListBoxItem { Tag: AddressInfo info })
        {
            Status("Pick a value first.");
            return;
        }

        if (!info.Available)
        {
            MessageBox.Show(
                $"{info.DisplayName} cannot be read right now.\n\n{info.UnavailableReason}\n\n{info.FixHint}",
                "Monitorly", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var address = info.Address;
        var widgetId = Presentations.For(info.Kind);

        AddCell(Slug(address), $"Added {info.DisplayName}.", cell =>
        {
            cell.WidgetId = widgetId;
            cell.Inputs["value"] = address;
        });
    }

    private void OnCopyAddress(object sender, RoutedEventArgs e)
    {
        if (AddressList.SelectedItem is not ListBoxItem { Tag: AddressInfo info })
        {
            Status("Pick a value first.");
            return;
        }

        try
        {
            Clipboard.SetText(info.Address);
            Status($"Copied {info.Address}.");
        }
        catch (Exception ex)
        {
            Log.Debug($"Clipboard set failed: {ex.Message}");
            Status("Could not reach the clipboard.");
        }
    }

    /// <summary>An address turned into something legal as an instance id.</summary>
    private static string Slug(string address) => new(address
        .Replace(':', '-')
        .Replace('.', '-')
        .Where(c => char.IsLetterOrDigit(c) || c == '-')
        .ToArray());

    // ============================================================ System tab

    private void BuildSystemTab()
    {
        SystemHost.Children.Clear();

        var startup = NewCard();
        var startupStack = (StackPanel)startup.Child;
        startupStack.Children.Add(new TextBlock { Text = "Startup", Style = (Style)FindResource("Section") });
        startupStack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Muted"),
            Text = "Registered for this user only, so it never needs administrator rights."
        });

        var startupCheck = new CheckBox
        {
            Content = new TextBlock { Text = "Start Monitorly when I sign in", FontSize = 13 },
            IsChecked = StartupRegistration.IsEnabled,
            Margin = new Thickness(0, 12, 0, 0)
        };
        startupCheck.Checked += (_, _) =>
        {
            if (!StartupRegistration.SetEnabled(true)) { startupCheck.IsChecked = false; Status("Could not enable startup."); }
            else Status("Monitorly will start when you sign in.");
        };
        startupCheck.Unchecked += (_, _) =>
        {
            StartupRegistration.SetEnabled(false);
            Status("Monitorly will not start automatically.");
        };
        startupStack.Children.Add(startupCheck);
        SystemHost.Children.Add(startup);

        var sensors = NewCard();
        var sensorStack = (StackPanel)sensors.Child;
        sensorStack.Children.Add(new TextBlock { Text = "Hardware sensors", Style = (Style)FindResource("Section") });
        sensorStack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Muted"),
            Text = SensorProvider.Ring0Usable
                ? "Full sensor access. CPU package temperature and motherboard fans are available."
                : SensorProvider.Ring0Available
                    ? "The PawnIO driver is installed, but Monitorly runs unelevated by design — it renders " +
                      "user-authored content, so it must not hold administrator rights. GPU temperature, " +
                      "load, VRAM, fan and power all work regardless. CPU package temperature and " +
                      "motherboard fan RPM need the sensor service."
                    : "No kernel driver is installed. GPU temperature, load, VRAM, fan and power work " +
                      "anyway through vendor APIs. CPU package temperature and motherboard fan RPM do not."
        });
        SystemHost.Children.Add(sensors);

        var diagnostics = NewCard();
        var diagnosticsStack = (StackPanel)diagnostics.Child;
        diagnosticsStack.Children.Add(new TextBlock { Text = "Diagnostics", Style = (Style)FindResource("Section") });
        diagnosticsStack.Children.Add(new TextBlock
        {
            Text = _host.FlickerReport(),
            Style = (Style)FindResource("Mono"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 14)
        });

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(NewButton("Open log folder", (_, _) => _host.OpenLogFolder()));
        row.Children.Add(NewButton("Open config", (_, _) => _host.OpenConfigInEditor()));
        row.Children.Add(NewButton("Refresh", (_, _) => BuildSystemTab()));
        diagnosticsStack.Children.Add(row);
        SystemHost.Children.Add(diagnostics);

        SystemHost.Children.Add(BuildRemoveCard());
    }

    /// <summary>
    /// Getting rid of Monitorly, from inside Monitorly.
    ///
    /// Last on the page, because it is the thing you want to be able to find and not the
    /// thing you want to meet first.
    ///
    /// It is here at all because this app is harder to remove than most: it reserves part of
    /// the screen, it adds itself to the per-user Run key on first launch, and it may have
    /// registered a LocalSystem service. The last two outlive a deleted folder, and nothing
    /// on the machine would ever tell you they were still there.
    /// </summary>
    private Border BuildRemoveCard()
    {
        var card = NewCard();
        var stack = (StackPanel)card.Child;

        stack.Children.Add(new TextBlock
        {
            Text = "Remove Monitorly",
            Style = (Style)FindResource("Section")
        });

        var installed = Uninstall.IsInstalled;

        stack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 620,
            HorizontalAlignment = HorizontalAlignment.Left,
            Text = installed
                ? "Removes the app, its shortcuts, the startup entry and the sensor service. " +
                  "Your settings are kept — the uninstaller does not touch them, because " +
                  "deleting somebody's configuration on the way out is not a tidy-up."
                : "This copy runs from a folder, so there is no uninstaller: quit Monitorly " +
                  $"and delete {Uninstall.Folder}. Two things live outside that folder and " +
                  "would be left behind, so remove them here first."
        });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 14, 0, 0)
        };

        if (installed)
        {
            buttons.Children.Add(NewButton("Uninstall Monitorly…", (_, _) =>
            {
                // Left running on purpose. Windows Installer sees its own files in use and
                // offers to close it, which is the normal experience — quitting first would
                // strand anyone who then cancels with no band and no obvious way back.
                Status(Uninstall.Start()
                    ? "Handed over to the Windows uninstaller."
                    : "Could not start the uninstaller. See the log.");
            }));
        }
        else
        {
            var startup = NewButton("Remove from startup", (_, _) =>
            {
                StartupRegistration.SetEnabled(false);
                Status("Monitorly will not start when you sign in.");
                BuildSystemTab();
            });
            startup.IsEnabled = StartupRegistration.IsEnabled;
            buttons.Children.Add(startup);

            var service = NewButton("Remove sensor service", async (_, _) =>
            {
                Status("Removing the sensor service…");
                var outcome = await SensorInstall.UnregisterAsync();

                Status(outcome switch
                {
                    SensorInstallOutcome.Installed => "The sensor service has been removed.",
                    SensorInstallOutcome.Declined => "Cancelled at the Windows prompt.",
                    SensorInstallOutcome.Missing => "Cutout.SensorService.exe is not in this folder.",
                    _ => "That did not work. See the log."
                });

                RefreshSensorBanner();
            });

            // Only offered when there is one to remove: a button that reports success for
            // having done nothing teaches people to distrust the rest of the page.
            service.IsEnabled = _host.Hub?.Providers.OfType<SensorServiceProvider>()
                                     .FirstOrDefault()?.State != SensorServiceState.NotInstalled;
            buttons.Children.Add(service);
        }

        buttons.Children.Add(NewButton("Open settings folder", (_, _) => _host.OpenAppDataFolder()));

        stack.Children.Add(buttons);
        return card;
    }

    // ================================================================ helpers

    private Border NewCard() => new()
    {
        Style = (Style)FindResource("Card"),
        Child = new StackPanel()
    };

    private Button NewButton(string text, RoutedEventHandler onClick)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
        b.Click += onClick;
        return b;
    }

    private UIElement Labelled(string label, UIElement content)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = label.ToUpperInvariant(), Style = (Style)FindResource("Eyebrow") });
        stack.Children.Add(content);
        return stack;
    }

    private ListBoxItem EmptyRow(string text) => new()
    {
        Content = new TextBlock
        {
            Text = text,
            Foreground = (Brush)FindResource("InkDim"),
            FontSize = 12.5
        },
        IsEnabled = false
    };

    /// <summary>
    /// A heading inside a list, optionally with a line saying what the group is for.
    ///
    /// Unfocusable and untouchable rather than disabled. Disabling it would work, but the
    /// row style dims a disabled item to 55% opacity, and an eyebrow is already the faintest
    /// thing on the screen — at 55% the headings were harder to read than the rows they were
    /// meant to organise.
    /// </summary>
    private ListBoxItem GroupHeader(string heading, string? detail = null)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = heading,
            Style = (Style)FindResource("Eyebrow"),
            Margin = new Thickness(0)
        });

        if (detail is { Length: > 0 })
        {
            stack.Children.Add(new TextBlock
            {
                Text = detail,
                Style = (Style)FindResource("Muted"),
                FontSize = 11,
                Margin = new Thickness(0, 3, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }

        var item = new ListBoxItem
        {
            Content = stack,
            Padding = new Thickness(12, 12, 12, 6),
            Focusable = false,
            IsHitTestVisible = false
        };

        // A ListBoxItem whose content is a panel announces its own type name, so every
        // heading in these lists read as "System.Windows.Controls.ListBoxItem" to a screen
        // reader — sitting between rows that name themselves properly, which is worse than
        // no heading at all.
        AutomationProperties.SetName(item, detail is { Length: > 0 } ? $"{heading}. {detail}" : heading);
        return item;
    }

    private UIElement BuildTwoLine(string title, string detail, bool dimmed)
    {
        var stack = new StackPanel { Opacity = dimmed ? 0.5 : 1.0 };
        stack.Children.Add(new TextBlock { Text = title, FontSize = 13 });
        stack.Children.Add(new TextBlock
        {
            Text = detail,
            Style = (Style)FindResource("Mono"),
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        return stack;
    }

    /// <summary>
    /// A two-line list row that announces itself properly.
    ///
    /// A ListBoxItem whose Content is a panel rather than a string reports its own type
    /// name — every row in this window read as "System.Windows.Controls.ListBoxItem".
    /// Found by reading the window's own automation tree rather than by inspection, and
    /// not fixed by naming the content: the item's peer takes its name from the item.
    /// Both lines are included, because the detail carries the address and the live value.
    /// </summary>
    private ListBoxItem NewRow(string title, string detail, bool dimmed, object? tag = null)
    {
        var item = new ListBoxItem
        {
            Content = BuildTwoLine(title, detail, dimmed),
            Tag = tag,
        };

        AutomationProperties.SetName(item, $"{title}. {detail}");
        return item;
    }

    /// <summary>
    /// Restores a selection across a rebuild, by what the row is about rather than by index.
    ///
    /// Every list on this screen is rebuilt from scratch whenever anything changes, and the
    /// rebuild clears the selection — so a second click on a button that acts on the
    /// selection found nothing selected and returned without a word, which reads exactly
    /// like the button not working.
    ///
    /// <para>
    /// Nothing is selected if the previous row has gone. Falling back to the first row was
    /// wrong once these lists grew headings: row zero is a heading, which is not a choice,
    /// and selecting it silently put the list in a state where every action refused.
    /// </para>
    /// </summary>
    private static void Reselect(ListBox list, Func<object?, bool> matches)
    {
        foreach (var item in list.Items)
        {
            if (item is not ListBoxItem row || !matches(row.Tag)) continue;

            list.SelectedItem = row;
            return;
        }
    }

    // ========================================================== Commands tab

    /// <summary>
    /// Lists every shell binding in config with its approval state.
    ///
    /// The command is shown <b>in full and never trimmed</b>, unlike every other list in
    /// this window. A truncated command is not something a person can consent to, and the
    /// whole purpose of this surface is informed consent — the ellipsis that makes the
    /// Data list tidy would here be a way to hide the second half of a command line.
    /// </summary>
    private void RefreshCommandList()
    {
        CommandList.Items.Clear();

        var commands = _host.CommandBindings();
        if (commands.Count == 0)
        {
            CommandList.Items.Add(EmptyRow("No widget on any panel is bound to a command."));
            return;
        }

        foreach (var command in commands.OrderBy(c => c.Approved).ThenBy(c => c.PanelId))
        {
            var stack = new StackPanel();

            stack.Children.Add(new TextBlock
            {
                Text = command.Approved ? "ALLOWED" : "NOT ALLOWED — WILL BE REFUSED",
                Style = (Style)FindResource("Eyebrow"),
                Foreground = command.Approved
                    ? (Brush)FindResource("Live")
                    : (Brush)FindResource("Warn")
            });

            stack.Children.Add(new TextBlock
            {
                Text = $"{command.PanelId} · {command.InstanceId} · action \"{command.ActionId}\"",
                FontSize = 12.5,
                Margin = new Thickness(0, 0, 0, 4)
            });

            stack.Children.Add(new TextBlock
            {
                Text = command.Command,
                Style = (Style)FindResource("Mono"),
                TextWrapping = TextWrapping.Wrap   // wrapped, never trimmed
            });

            CommandList.Items.Add(new ListBoxItem { Content = stack, Tag = command });
        }
    }

    private AppHost.PendingCommand? SelectedCommand =>
        CommandList.SelectedItem is ListBoxItem { Tag: AppHost.PendingCommand c } ? c : null;

    private void OnApproveCommand(object sender, RoutedEventArgs e)
    {
        if (SelectedCommand is not { } command) { Status("Pick a command first."); return; }
        if (command.Approved) { Status("That command is already allowed."); return; }

        // A second, explicit confirmation showing the command again. Selecting a row and
        // clicking a button is easy to do by accident; agreeing to run a specific command
        // line should not be.
        var answer = MessageBox.Show(
            $"Allow this command to run when the \"{command.ActionId}\" action fires?\n\n" +
            $"{command.Command}\n\n" +
            "It runs as you, with access to your files and network. Monitorly will not ask " +
            "again for this exact command, and editing it withdraws this approval.",
            "Monitorly — allow a command", MessageBoxButton.YesNo, MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes) { Status("Not allowed."); return; }

        _host.ApproveCommand(command);
        RefreshCommandList();
        Status($"Allowed: {command.ActionId}");
    }

    private void OnRevokeCommand(object sender, RoutedEventArgs e)
    {
        if (SelectedCommand is not { } command) { Status("Pick a command first."); return; }

        _host.RevokeCommand(command);
        RefreshCommandList();
        Status($"Withdrawn: {command.ActionId}");
    }

    private void OnRefreshCommands(object sender, RoutedEventArgs e)
    {
        RefreshCommandList();
        Status("Command list refreshed.");
    }

    private void OnReload(object sender, RoutedEventArgs e)
    {
        _host.ReloadNow();
        _activePanelId = _host.Config.Current.Panels.FirstOrDefault()?.Id ?? "";
        RebuildAll();
        BuildAddressListAsync();
        Status("Reloaded from disk.");
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// The address catalog is built once the window is up rather than in the constructor,
    /// so the window paints immediately and the hardware walk happens behind it.
    /// </summary>
    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (_allRows.Count == 0) BuildAddressListAsync();
    }
}
