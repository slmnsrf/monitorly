using System.Windows;
using System.Windows.Controls;
using Cutout.Config;
using Cutout.Diagnostics;
using Cutout.Providers;
using Cutout.Shell;
using Cutout.Theming;

namespace Cutout.Settings;

/// <summary>
/// First run.
///
/// The default first run — silently write a config and reserve part of the screen — reads
/// as malware: an app the user just launched resized every window on their desktop with
/// no explanation and no visible undo. This window explains what happened, offers the
/// three decisions worth making immediately, and gives a one-click full undo.
///
/// It is a normal resizable window on purpose. Maximizing it demonstrates the product's
/// entire point in one gesture: it stops at the band instead of going under it, which is
/// the thing competing tools cannot do.
/// </summary>
public partial class FirstRunWindow : Window
{
    private readonly AppHost _host;
    private readonly PanelConfig _panel;
    private IReadOnlyList<MonitorInfo> _monitors = [];
    private bool _loaded;

    public FirstRunWindow(AppHost host, PanelConfig panel)
    {
        _host = host;
        _panel = panel;

        InitializeComponent();

        BuildMonitors();
        BuildEdges();
        BuildTemplates();
        BuildThickness();
        DescribeSensors();

        _loaded = true;
    }

    private void BuildMonitors()
    {
        _monitors = MonitorResolver.Enumerate();
        foreach (var m in _monitors)
            MonitorBox.Items.Add($"{m.FriendlyName}   ·   {m.Bounds.Width}×{m.Bounds.Height}   ·   {m.Scale:P0}"
                                 + (m.IsPrimary ? "   ·   primary" : ""));

        var index = _monitors.ToList().FindIndex(m =>
            string.Equals(m.DevicePath, _panel.Monitor?.DevicePath, StringComparison.OrdinalIgnoreCase));
        MonitorBox.SelectedIndex = index >= 0 ? index : 0;
    }

    private void BuildEdges()
    {
        string[] edges = ["left", "top", "right", "bottom"];
        foreach (var e in edges) EdgeBox.Items.Add(e);
        EdgeBox.SelectedIndex = Math.Max(0, Array.IndexOf(edges, _panel.Edge));
    }

    private void BuildTemplates()
    {
        var templates = Templates.All();
        foreach (var t in templates) TemplateBox.Items.Add($"{t.Name} — {t.Description}");
        TemplateBox.SelectedIndex = Math.Max(0, templates.ToList()
            .FindIndex(t => string.Equals(t.Id, _panel.Template, StringComparison.OrdinalIgnoreCase)));
    }

    private void BuildThickness()
    {
        ThicknessSlider.Value = _panel.ThicknessDip;
        ThicknessText.Text = $"{_panel.ThicknessDip:0} dip";

        ThicknessSlider.ValueChanged += (_, e) => ThicknessText.Text = $"{e.NewValue:0} dip";

        // Applied on release, not per tick: every change re-registers the AppBar, which
        // resizes every window on the desktop.
        ThicknessSlider.PreviewMouseUp += (_, _) =>
        {
            if (!_loaded) return;
            _panel.ThicknessDip = Math.Round(ThicknessSlider.Value);
            Apply();
        };
    }

    /// <summary>
    /// Says what the user actually gets on this machine. The driverless tier is
    /// surprisingly good, and saying so is the difference between "it shows CPU load"
    /// and "it shows my GPU temperature with no driver".
    /// </summary>
    /// <remarks>
    /// Built off the UI thread, and the generic sentence is shown until it finishes. This
    /// is the very first window a user sees, so it is the worst possible place to block on
    /// walking the hardware tree — and the specific line is a nicety, not information the
    /// user is waiting for.
    /// </remarks>
    private async void DescribeSensors()
    {
        SensorLine.Text =
            "It is already reading live CPU, memory, network and disk data with no driver and no " +
            "administrator rights.";

        if (_host.Hub is not { } hub) return;

        IReadOnlyDictionary<string, AddressInfo> catalog;
        try { catalog = hub.CatalogIfBuilt ?? await hub.BuildCatalogAsync(); }
        catch (Exception ex) { Log.Debug($"Sensor summary unavailable: {ex.Message}"); return; }

        if (!IsLoaded) return;

        var gpuTemp = catalog.Values.FirstOrDefault(v =>
            v.Available && v.Address.StartsWith("sensor:gpu", StringComparison.OrdinalIgnoreCase)
            && v.Kind == ValueKind.Temperature);

        if (gpuTemp is not null)
            SensorLine.Text =
                $"It is already reading live hardware — including {gpuTemp.DisplayName} — with no driver " +
                "and no administrator rights.";
    }

    private void OnMonitorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || MonitorBox.SelectedIndex < 0 || MonitorBox.SelectedIndex >= _monitors.Count) return;

        var monitor = _monitors[MonitorBox.SelectedIndex];
        _panel.Monitor ??= new MonitorRef();
        _panel.Monitor.DevicePath = monitor.DevicePath;
        _panel.Monitor.FriendlyName = monitor.FriendlyName;
        Apply();
    }

    private void OnEdgeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || EdgeBox.SelectedItem is not string edge) return;
        _panel.Edge = edge;

        // A horizontal band wants far less thickness than a vertical rail; carrying a
        // 360 dip rail onto the top edge would eat a third of the screen.
        var horizontal = edge is "top" or "bottom";
        _panel.ThicknessDip = horizontal ? 140 : DefaultConfig.DefaultThicknessFor(
            _monitors.ElementAtOrDefault(Math.Max(0, MonitorBox.SelectedIndex)));

        ThicknessSlider.Value = _panel.ThicknessDip;
        ThicknessText.Text = $"{_panel.ThicknessDip:0} dip";
        Apply();
    }

    private void OnTemplateChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || TemplateBox.SelectedIndex < 0) return;
        _panel.Template = Templates.All()[TemplateBox.SelectedIndex].Id;

        // Templates restyle in place, so this needs no panel rebuild and no AppBar churn.
        if (_host.Panels.TryGetValue(_panel.Id, out var live)) live.ApplyTemplate(_panel.Template);
        _host.Config.Save(_host.Config.Current);
    }

    private void Apply()
    {
        try
        {
            _host.Config.Save(_host.Config.Current);
            _host.ReloadNow();
        }
        catch (Exception ex)
        {
            Log.Error("First run apply failed", ex);
        }
    }

    private void OnKeep(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// Full undo. Releases the reservation so the desktop is exactly as it was, and
    /// leaves the config marked so first run does not fire again on the next launch.
    /// </summary>
    private void OnRemove(object sender, RoutedEventArgs e)
    {
        _panel.ReserveWorkArea = false;
        _panel.Widgets.Clear();
        Apply();

        MessageBox.Show(
            "The band is gone and your screen space is back.\n\n" +
            "Monitorly is still in your system tray — open Settings there whenever you want it back.",
            "Monitorly", MessageBoxButton.OK, MessageBoxImage.Information);

        Close();
    }
}
