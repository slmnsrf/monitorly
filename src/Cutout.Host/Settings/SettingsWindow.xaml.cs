using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Cutout.Config;
using Cutout.Diagnostics;
using Cutout.Providers;
using Cutout.Shell;
using Cutout.Theming;
using Cutout.Widgets;

namespace Cutout.Settings;

/// <summary>
/// The settings window.
///
/// Organised around what a user is trying to do, not around the implementation:
/// "Data" rather than "Providers", and every list entry shows its live value so the
/// screen is a discovery surface rather than a form. Addresses that exist but cannot
/// be read appear greyed with the reason, so a missing sensor is never indistinguishable
/// from a bug.
///
/// Native WPF rather than a hosted WebView2: this window is opaque chrome, so none of
/// the composition-hosting complexity applies, and it costs no extra renderer process.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppHost _host;
    private readonly List<AddressRow> _allRows = [];
    private string _activePanelId;

    public SettingsWindow(AppHost host)
    {
        _host = host;
        InitializeComponent();

        _activePanelId = _host.Config.Current.Panels.FirstOrDefault()?.Id ?? "";

        BuildPanelsTab();
        BuildAddressListAsync();
        RefreshWidgetList();
        RefreshCommandList();
        RefreshInstalledWidgets();
        BuildSystemTab();

        Status($"Config: {_host.Config.Path}");
    }

    private void Status(string message) => StatusText.Text = message;

    private PanelConfig? ActivePanel => _host.Config.Current.Panels
        .FirstOrDefault(p => string.Equals(p.Id, _activePanelId, StringComparison.OrdinalIgnoreCase));

    // ============================================================ Panels tab

    private void BuildPanelsTab()
    {
        PanelsHost.Children.Clear();
        var monitors = MonitorResolver.Enumerate();

        foreach (var panel in _host.Config.Current.Panels)
        {
            var card = NewCard();
            var stack = (StackPanel)card.Child;

            stack.Children.Add(new TextBlock
            {
                Text = panel.Id,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 10)
            });

            // Monitor: shown as the real topology, with the resolved display named.
            var monitorBox = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var m in monitors)
                monitorBox.Items.Add(new ComboBoxItem
                {
                    Content = $"{m.FriendlyName}  ·  {m.Bounds.Width}×{m.Bounds.Height}  ·  {m.Scale:P0}" +
                              (m.IsPrimary ? "  ·  primary" : ""),
                    Tag = m.DevicePath
                });

            var currentIndex = monitors.ToList().FindIndex(m =>
                string.Equals(m.DevicePath, panel.Monitor?.DevicePath, StringComparison.OrdinalIgnoreCase));
            monitorBox.SelectedIndex = currentIndex >= 0 ? currentIndex : 0;

            monitorBox.SelectionChanged += (_, _) =>
            {
                if (monitorBox.SelectedItem is not ComboBoxItem item) return;
                panel.Monitor ??= new MonitorRef();
                panel.Monitor.DevicePath = item.Tag as string;
                panel.Monitor.FriendlyName = monitors.FirstOrDefault(m =>
                    string.Equals(m.DevicePath, panel.Monitor.DevicePath, StringComparison.OrdinalIgnoreCase))?.FriendlyName;
                SaveAndApply($"[{panel.Id}] moved to {panel.Monitor.FriendlyName}");
            };

            stack.Children.Add(Labelled("Display", monitorBox));

            // Edge
            var edgeBox = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
            string[] edges = ["left", "top", "right", "bottom"];
            foreach (var edge in edges) edgeBox.Items.Add(edge);
            edgeBox.SelectedIndex = Array.IndexOf(edges, panel.Edge);
            edgeBox.SelectionChanged += (_, _) =>
            {
                panel.Edge = (string)edgeBox.SelectedItem;
                SaveAndApply($"[{panel.Id}] edge {panel.Edge}");
            };
            stack.Children.Add(Labelled("Edge", edgeBox));

            // Thickness. Applied on release rather than per tick: every change
            // re-registers the AppBar, which resizes every window on the desktop.
            var thicknessLabel = new TextBlock
            {
                Text = $"{panel.ThicknessDip:0} dip",
                Style = (Style)FindResource("Muted"),
                Margin = new Thickness(0, 0, 0, 2)
            };
            var slider = new Slider
            {
                Minimum = 60,
                Maximum = 720,
                Value = panel.ThicknessDip,
                TickFrequency = 10,
                IsSnapToTickEnabled = true,
                Margin = new Thickness(0, 0, 0, 8)
            };
            slider.ValueChanged += (_, e) => thicknessLabel.Text = $"{e.NewValue:0} dip";
            slider.PreviewMouseUp += (_, _) =>
            {
                panel.ThicknessDip = Math.Round(slider.Value);
                SaveAndApply($"[{panel.Id}] thickness {panel.ThicknessDip:0} dip");
            };
            stack.Children.Add(Labelled("Thickness", thicknessLabel));
            stack.Children.Add(slider);

            // Template
            var templateBox = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
            var templates = Templates.All();
            foreach (var t in templates)
                templateBox.Items.Add(new ComboBoxItem { Content = $"{t.Name} — {t.Description}", Tag = t.Id });
            templateBox.SelectedIndex = Math.Max(0, templates.ToList()
                .FindIndex(t => string.Equals(t.Id, panel.Template, StringComparison.OrdinalIgnoreCase)));
            templateBox.SelectionChanged += (_, _) =>
            {
                if (templateBox.SelectedItem is not ComboBoxItem item) return;
                panel.Template = (string)item.Tag!;
                // Templates restyle in place; no window rebuild, so no AppBar churn.
                if (_host.Panels.TryGetValue(panel.Id, out var live)) live.ApplyTemplate(panel.Template);
                _host.Config.Save(_host.Config.Current);
                Status($"[{panel.Id}] template {panel.Template}");
            };
            stack.Children.Add(Labelled("Template", templateBox));

            // Reserve work area
            var reserve = new CheckBox
            {
                Content = "Reserve screen space (maximized windows size around the band)",
                IsChecked = panel.ReserveWorkArea,
                Foreground = (Brush)FindResource("Ink"),
                Margin = new Thickness(0, 6, 0, 4)
            };
            reserve.Checked += (_, _) => { panel.ReserveWorkArea = true; SaveAndApply($"[{panel.Id}] reserving"); };
            reserve.Unchecked += (_, _) => { panel.ReserveWorkArea = false; SaveAndApply($"[{panel.Id}] floating"); };
            stack.Children.Add(reserve);

            var clickThrough = new CheckBox
            {
                Content = "Click through the whole band (disables widget clicks)",
                IsChecked = panel.ClickThrough,
                Foreground = (Brush)FindResource("Ink"),
                Margin = new Thickness(0, 2, 0, 4)
            };
            clickThrough.Checked += (_, _) => { panel.ClickThrough = true; SaveAndApply($"[{panel.Id}] click-through"); };
            clickThrough.Unchecked += (_, _) => { panel.ClickThrough = false; SaveAndApply($"[{panel.Id}] clickable"); };
            stack.Children.Add(clickThrough);

            PanelsHost.Children.Add(card);
        }
    }

    // =========================================================== Widgets tab

    private void RefreshWidgetList()
    {
        WidgetList.Items.Clear();
        var panel = ActivePanel;
        if (panel is null) return;

        foreach (var widget in panel.Widgets)
        {
            widget.Inputs.TryGetValue("value", out var address);
            // Never the building overload: this runs during window construction, and
            // BuildAddressListAsync calls back here once the catalog exists.
            var info = address is not null ? _host.Hub?.DescribeIfBuilt(address) : null;
            var live = address is not null ? _host.Hub?.Get(address) : null;

            var text = $"{info?.DisplayName ?? widget.InstanceId}   ({widget.WidgetId})";
            var detail = live is not null
                ? $"{address}  =  {live.AsText} {info?.Unit}".TrimEnd()
                : address ?? "unbound";

            WidgetList.Items.Add(NewRow(text, detail, info is { Available: false }, widget));
        }
    }

    /// <summary>
    /// Lists what is installed, including what failed to load and why.
    ///
    /// A rejected widget was previously visible only in the log. From the user's side that
    /// is indistinguishable from having copied the folder to the wrong place, and the
    /// rejection reasons are specific and actionable — a manifest id that disagrees with
    /// the folder, an entry file that resolves outside it, an unknown capability.
    /// </summary>
    private void RefreshInstalledWidgets()
    {
        InstalledWidgetList.Items.Clear();
        var registry = _host.WidgetRegistry;

        foreach (var widget in registry.Widgets.Values.OrderBy(w => w.Manifest.Id, StringComparer.OrdinalIgnoreCase))
        {
            var caps = widget.GrantedCapabilities.Count == 0
                ? "no capabilities"
                : string.Join(", ", widget.GrantedCapabilities.Select(WidgetCapabilities.Describe));

            var detail = $"{widget.Manifest.Version}  ·  {caps}";
            if (widget.Manifest.Actions.Count > 0)
                detail += $"  ·  offers {widget.Manifest.Actions.Count} action(s)";

            InstalledWidgetList.Items.Add(NewRow(
                $"{widget.Manifest.Name}    ·    {widget.Manifest.Id}", detail, dimmed: false, widget));
        }

        foreach (var (folder, reason) in registry.Rejected)
        {
            var row = NewRow($"{folder}  —  not loaded", reason, dimmed: true);
            row.IsEnabled = false;
            InstalledWidgetList.Items.Add(row);
        }

        if (InstalledWidgetList.Items.Count == 0)
        {
            InstalledWidgetList.Items.Add(new ListBoxItem
            {
                Content = new TextBlock
                {
                    Text = "No widgets installed. Use \"Open folder\" and copy one in.",
                    Foreground = (Brush)FindResource("InkDim"),
                    Margin = new Thickness(2, 6, 2, 6)
                },
                IsEnabled = false
            });
        }
    }

    private void OnRescanWidgets(object sender, RoutedEventArgs e)
    {
        _host.RescanWidgets();
        RefreshInstalledWidgets();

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

    private void OnAddInstalledWidget(object sender, RoutedEventArgs e)
    {
        if (InstalledWidgetList.SelectedItem is not ListBoxItem { Tag: InstalledWidget widget })
        {
            Status("Select an installed widget first.");
            return;
        }

        var panel = ActivePanel;
        if (panel is null) { Status("No panel selected."); return; }

        // Carries the address selected on the Data tab if there is one, so the common flow
        // — find a value, pick a widget, add it — lands bound rather than blank.
        var address = (AddressList.SelectedItem as ListBoxItem)?.Tag is AddressInfo info
            ? info.Address
            : null;

        var instanceId = _host.AddWidget(panel.Id, widget.Manifest.Id, address);
        if (string.IsNullOrEmpty(instanceId)) { Status("Could not add the widget."); return; }

        RefreshWidgetList();
        Status(address is null
            ? $"Added {instanceId}. Bind it to a value on the Data tab."
            : $"Added {instanceId} bound to {address}.");
    }

    private void OnWidgetUp(object sender, RoutedEventArgs e) => MoveWidget(-1);
    private void OnWidgetDown(object sender, RoutedEventArgs e) => MoveWidget(+1);

    private void MoveWidget(int delta)
    {
        var panel = ActivePanel;
        if (panel is null || WidgetList.SelectedItem is not ListBoxItem { Tag: WidgetInstance widget }) return;

        var index = panel.Widgets.IndexOf(widget);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= panel.Widgets.Count) return;

        panel.Widgets.RemoveAt(index);
        panel.Widgets.Insert(target, widget);
        SaveAndApply($"Moved {widget.InstanceId}");
        RefreshWidgetList();
        RefreshCommandList();
        RefreshInstalledWidgets();
        WidgetList.SelectedIndex = target;
    }

    private void OnWidgetToggleKind(object sender, RoutedEventArgs e)
    {
        var panel = ActivePanel;
        if (panel is null || WidgetList.SelectedItem is not ListBoxItem { Tag: WidgetInstance widget }) return;

        widget.WidgetId = widget.WidgetId == "meter" ? "readout" : "meter";
        SaveAndApply($"{widget.InstanceId} → {widget.WidgetId}");
        RefreshWidgetList();
        RefreshCommandList();
        RefreshInstalledWidgets();
    }

    private void OnWidgetRemove(object sender, RoutedEventArgs e)
    {
        var panel = ActivePanel;
        if (panel is null || WidgetList.SelectedItem is not ListBoxItem { Tag: WidgetInstance widget }) return;

        panel.Widgets.Remove(widget);
        SaveAndApply($"Removed {widget.InstanceId}");
        RefreshWidgetList();
        RefreshCommandList();
        RefreshInstalledWidgets();
    }

    // ============================================================== Data tab

    private sealed record AddressRow(AddressInfo Info, string Search);

    /// <summary>
    /// Fills the Data tab, building the address catalog off the UI thread if it does not
    /// exist yet.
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
            AddressList.Items.Add("Reading available data sources…");
            try
            {
                catalog = await hub.BuildCatalogAsync();
            }
            catch (Exception ex)
            {
                Log.Error("Building the address catalog failed.", ex);
                AddressList.Items.Clear();
                AddressList.Items.Add("Could not read available data sources; see the log.");
                return;
            }

            // The window can be closed while the catalog is still being built.
            if (!IsLoaded) return;

            // The Widgets tab rendered without metadata while this was in flight, so its
            // entries showed instance ids instead of display names. Redraw it now.
            RefreshWidgetList();
            RefreshCommandList();
            RefreshInstalledWidgets();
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

        ApplyAddressFilter("");
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) =>
        ApplyAddressFilter(SearchBox.Text ?? "");

    private void ApplyAddressFilter(string query)
    {
        AddressList.Items.Clear();
        var terms = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var shown = 0;
        foreach (var row in _allRows)
        {
            if (terms.Length > 0 && !terms.All(t => row.Search.Contains(t))) continue;
            if (++shown > 400) break;   // the catalog can run to hundreds of entries

            var live = _host.Hub?.Get(row.Info.Address);
            var value = live is null
                ? "—"
                : $"{live.AsText} {row.Info.Unit}".TrimEnd();

            var detail = row.Info.Available
                ? $"{row.Info.Address}   =   {value}"
                : $"{row.Info.Address}   —   {row.Info.UnavailableReason}";

            AddressList.Items.Add(NewRow(
                $"{row.Info.DisplayName}    ·    {row.Info.Category}",
                detail, !row.Info.Available, row.Info));
        }

        var total = _allRows.Count;
        var unavailable = _allRows.Count(r => !r.Info.Available);
        Status($"{shown} of {total} addresses shown · {unavailable} unavailable in this process");
    }

    private void OnAddAddress(object sender, RoutedEventArgs e)
    {
        var panel = ActivePanel;
        if (panel is null || AddressList.SelectedItem is not ListBoxItem { Tag: AddressInfo info }) return;

        if (!info.Available)
        {
            MessageBox.Show(
                $"{info.DisplayName} cannot be read right now.\n\n{info.UnavailableReason}\n\n{info.FixHint}",
                "Cutout", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Bind by address alone. Label, unit and range resolve from the catalog, so no
        // form-filling is required to get a correct widget.
        var instanceId = MakeInstanceId(panel, info);
        panel.Widgets.Add(new WidgetInstance
        {
            WidgetId = info.Kind is ValueKind.Percentage or ValueKind.Temperature ? "meter" : "readout",
            InstanceId = instanceId,
            Inputs = { ["value"] = info.Address }
        });

        SaveAndApply($"Added {info.DisplayName}");
        RefreshWidgetList();
        RefreshCommandList();
        RefreshInstalledWidgets();
    }

    private static string MakeInstanceId(PanelConfig panel, AddressInfo info)
    {
        var baseId = new string(info.Address
            .Replace(':', '-')
            .Replace('.', '-')
            .Where(c => char.IsLetterOrDigit(c) || c == '-')
            .ToArray());

        var id = baseId;
        var n = 2;
        while (panel.Widgets.Any(w => string.Equals(w.InstanceId, id, StringComparison.OrdinalIgnoreCase)))
            id = $"{baseId}-{n++}";
        return id;
    }

    // ============================================================ System tab

    private void BuildSystemTab()
    {
        SystemHost.Children.Clear();

        var card = NewCard();
        var stack = (StackPanel)card.Child;
        stack.Children.Add(new TextBlock { Text = "Diagnostics", Style = (Style)FindResource("SectionHeader") });
        stack.Children.Add(new TextBlock
        {
            Text = _host.FlickerReport(),
            Style = (Style)FindResource("Muted"),
            FontFamily = new FontFamily("Consolas"),
            Margin = new Thickness(0, 0, 0, 10)
        });

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(NewButton("Open log folder", (_, _) => _host.OpenLogFolder()));
        row.Children.Add(NewButton("Open config", (_, _) => _host.OpenConfigInEditor()));
        row.Children.Add(NewButton("Refresh", (_, _) => BuildSystemTab()));
        stack.Children.Add(row);
        SystemHost.Children.Add(card);

        var startup = NewCard();
        var startupStack = (StackPanel)startup.Child;
        startupStack.Children.Add(new TextBlock { Text = "Startup", Style = (Style)FindResource("SectionHeader") });

        var startupCheck = new CheckBox
        {
            Content = "Start Cutout when I sign in",
            IsChecked = StartupRegistration.IsEnabled,
            Foreground = (Brush)FindResource("Ink")
        };
        startupCheck.Checked += (_, _) =>
        {
            if (!StartupRegistration.SetEnabled(true)) { startupCheck.IsChecked = false; Status("Could not enable startup."); }
            else Status("Cutout will start when you sign in.");
        };
        startupCheck.Unchecked += (_, _) =>
        {
            StartupRegistration.SetEnabled(false);
            Status("Cutout will not start automatically.");
        };
        startupStack.Children.Add(startupCheck);
        startupStack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Muted"),
            Margin = new Thickness(0, 6, 0, 0),
            Text = "Registered for this user only, so it never needs administrator rights."
        });
        SystemHost.Children.Add(startup);

        var sensors = NewCard();
        var sensorStack = (StackPanel)sensors.Child;
        sensorStack.Children.Add(new TextBlock { Text = "Hardware sensors", Style = (Style)FindResource("SectionHeader") });
        sensorStack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Muted"),
            Text = SensorProvider.Ring0Usable
                ? "Full sensor access. CPU package temperature and motherboard fans are available."
                : SensorProvider.Ring0Available
                    ? "The PawnIO driver is installed, but Cutout runs unelevated by design — it renders " +
                      "user-authored content, so it must not hold administrator rights. GPU temperature, " +
                      "load, VRAM, fan and power all work regardless. CPU package temperature and " +
                      "motherboard fan RPM need the sensor service, which is not shipped yet."
                    : "No kernel driver is installed. GPU temperature, load, VRAM, fan and power work " +
                      "anyway through vendor APIs. CPU package temperature and motherboard fan RPM do not."
        });
        SystemHost.Children.Add(sensors);
    }

    // ================================================================ helpers

    private void SaveAndApply(string message)
    {
        try
        {
            _host.Config.Save(_host.Config.Current);
            _host.ReloadNow();
            Status(message);
        }
        catch (Exception ex)
        {
            Log.Error("Settings save failed", ex);
            Status($"Could not save: {ex.Message}");
        }
    }

    private Border NewCard()
    {
        return new Border
        {
            Background = (Brush)FindResource("Card"),
            BorderBrush = (Brush)FindResource("Edge"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 0, 0, 12),
            Child = new StackPanel()
        };
    }

    private Button NewButton(string text, RoutedEventHandler onClick)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
        b.Click += onClick;
        return b;
    }

    private UIElement Labelled(string label, UIElement content)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
        stack.Children.Add(new TextBlock
        {
            Text = label,
            Style = (Style)FindResource("Muted"),
            Margin = new Thickness(0, 0, 0, 3)
        });
        stack.Children.Add(content);
        return stack;
    }

    private UIElement BuildTwoLine(string title, string detail, bool dimmed)
    {
        var stack = new StackPanel { Margin = new Thickness(2, 4, 2, 4), Opacity = dimmed ? 0.5 : 1.0 };
        stack.Children.Add(new TextBlock { Text = title, FontSize = 13 });
        stack.Children.Add(new TextBlock
        {
            Text = detail,
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            FontSize = 11,
            Foreground = (Brush)FindResource("InkDim"),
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

    // ========================================================== Commands tab

    /// <summary>
    /// Lists every shell binding in config with its approval state.
    ///
    /// The command is shown <b>in full and never trimmed</b>, unlike every other list in
    /// this window. A truncated command is not something a person can consent to, and the
    /// whole purpose of this surface is informed consent — the ellipsis that makes the
    /// Data tab tidy would here be a way to hide the second half of a command line.
    /// </summary>
    private void RefreshCommandList()
    {
        CommandList.Items.Clear();

        var commands = _host.CommandBindings();
        if (commands.Count == 0)
        {
            CommandList.Items.Add(new ListBoxItem
            {
                Content = new TextBlock
                {
                    Text = "No widget on any panel is bound to a command.",
                    Foreground = (Brush)FindResource("InkDim"),
                    Margin = new Thickness(2, 6, 2, 6)
                },
                IsEnabled = false
            });
            return;
        }

        foreach (var command in commands.OrderBy(c => c.Approved).ThenBy(c => c.PanelId))
        {
            var stack = new StackPanel { Margin = new Thickness(2, 6, 2, 6) };

            stack.Children.Add(new TextBlock
            {
                Text = command.Approved ? "Allowed" : "Not allowed — will be refused",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = command.Approved
                    ? (Brush)FindResource("Ink")
                    : (Brush)FindResource("Accent")
            });

            stack.Children.Add(new TextBlock
            {
                Text = $"{command.PanelId} · {command.InstanceId} · action \"{command.ActionId}\"",
                FontSize = 12,
                Margin = new Thickness(0, 2, 0, 2)
            });

            stack.Children.Add(new TextBlock
            {
                Text = command.Command,
                FontFamily = new FontFamily("Consolas, Courier New"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,   // wrapped, never trimmed
                Foreground = (Brush)FindResource("InkDim")
            });

            CommandList.Items.Add(new ListBoxItem { Content = stack, Tag = command });
        }
    }

    private AppHost.PendingCommand? SelectedCommand =>
        CommandList.SelectedItem is ListBoxItem { Tag: AppHost.PendingCommand c } ? c : null;

    private void OnApproveCommand(object sender, RoutedEventArgs e)
    {
        if (SelectedCommand is not { } command) { Status("Select a command first."); return; }
        if (command.Approved) { Status("That command is already allowed."); return; }

        // A second, explicit confirmation showing the command again. Selecting a row and
        // clicking a button is easy to do by accident; agreeing to run a specific command
        // line should not be.
        var answer = MessageBox.Show(
            $"Allow this command to run when the \"{command.ActionId}\" action fires?\n\n" +
            $"{command.Command}\n\n" +
            "It runs as you, with access to your files and network. Cutout will not ask " +
            "again for this exact command, and editing it withdraws this approval.",
            "Cutout — allow a command", MessageBoxButton.YesNo, MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes) { Status("Not allowed."); return; }

        _host.ApproveCommand(command);
        RefreshCommandList();
        RefreshInstalledWidgets();
        Status($"Allowed: {command.ActionId}");
    }

    private void OnRevokeCommand(object sender, RoutedEventArgs e)
    {
        if (SelectedCommand is not { } command) { Status("Select a command first."); return; }

        _host.RevokeCommand(command);
        RefreshCommandList();
        RefreshInstalledWidgets();
        Status($"Withdrawn: {command.ActionId}");
    }

    private void OnRefreshCommands(object sender, RoutedEventArgs e)
    {
        RefreshCommandList();
        RefreshInstalledWidgets();
        Status("Command list refreshed.");
    }

    private void OnReload(object sender, RoutedEventArgs e)
    {
        _host.ReloadNow();
        _activePanelId = _host.Config.Current.Panels.FirstOrDefault()?.Id ?? "";
        BuildPanelsTab();
        BuildAddressListAsync();
        RefreshWidgetList();
        RefreshCommandList();
        RefreshInstalledWidgets();
        Status("Reloaded from disk.");
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
