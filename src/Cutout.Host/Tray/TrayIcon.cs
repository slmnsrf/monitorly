using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using Cutout.Diagnostics;
using Cutout.Providers;
using Cutout.Shell;
using Application = System.Windows.Application;

namespace Cutout.Tray;

/// <summary>
/// Tray icon and menu. Owns the exit path, which matters more than it looks:
/// exiting through here is what guarantees every AppBar issues ABM_REMOVE and the
/// user's work area is restored.
///
/// Config errors surface here rather than crashing running panels (spec section 5).
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly AppHost _host;
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _statusItem;
    private bool _hasError;
    private bool _disposed;

    public TrayIcon(AppHost host)
    {
        _host = host;

        _statusItem = new ToolStripMenuItem("Running") { Enabled = false };
        _pauseItem = new ToolStripMenuItem("Pause", null, (_, _) => TogglePause());

        var menu = new ContextMenuStrip();
        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_pauseItem);
        menu.Items.Add(new ToolStripMenuItem("Reload config", null, (_, _) => _host.ReloadNow()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Settings…", null, (_, _) => _host.OpenSettings()));
        menu.Items.Add(new ToolStripMenuItem("Edit config file…", null, (_, _) => _host.OpenConfigInEditor()));
        menu.Items.Add(new ToolStripMenuItem("Open log folder", null, (_, _) => _host.OpenLogFolder()));
        menu.Items.Add(new ToolStripMenuItem("Panel diagnostics…", null, (_, _) => ShowDiagnostics()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Exit", null, (_, _) => Exit()));

        _icon = new NotifyIcon
        {
            Icon = BuildIcon(),
            Text = "Monitorly",
            ContextMenuStrip = menu,
            Visible = false
        };

        _icon.DoubleClick += (_, _) => _host.OpenSettings();
    }

    public void Show() => _icon.Visible = true;

    private void TogglePause()
    {
        var paused = !_host.IsPaused;
        _host.SetPaused(paused);
        _pauseItem.Text = paused ? "Resume" : "Pause";
        _statusItem.Text = paused ? "Paused" : "Running";
        _icon.Text = paused ? "Monitorly (paused)" : "Monitorly";
    }

    public void ShowConfigError(IReadOnlyList<string> errors)
    {
        _hasError = true;
        _statusItem.Text = "Config invalid — previous config still running";
        _icon.Text = "Monitorly — config error";

        var summary = string.Join(Environment.NewLine, errors.Take(4));
        if (errors.Count > 4) summary += $"{Environment.NewLine}(+{errors.Count - 4} more)";

        _icon.ShowBalloonTip(6000, "Monitorly: config not applied", summary, ToolTipIcon.Warning);
    }

    /// <summary>
    /// Schemes currently failing, so the tooltip can name them all and, more importantly,
    /// stop naming one that has come back.
    /// </summary>
    private readonly SortedSet<string> _degradedSchemes = new(StringComparer.OrdinalIgnoreCase);

    public void ShowProviderFault(ProviderFault fault)
    {
        if (!_degradedSchemes.Add(fault.Scheme) && fault.ConsecutiveFailures != 1) return;

        RefreshTooltip();
        Log.Debug($"Tray notified of fault in '{fault.Scheme}'.");
    }

    /// <summary>
    /// A provider started answering again.
    ///
    /// Without this the tooltip kept saying "sensor provider degraded" for the rest of the
    /// session — through the recovery, through hours of live readings on the band beside
    /// it, until the app was restarted. A status that can only get worse tells the user
    /// nothing, and it trains them to ignore the one place the app has to report trouble.
    /// </summary>
    public void ClearProviderFault(string scheme)
    {
        if (!_degradedSchemes.Remove(scheme)) return;

        RefreshTooltip();
        Log.Debug($"Tray notified that '{scheme}' recovered.");
    }

    private void RefreshTooltip()
    {
        // A config error outranks a provider fault: the panel is running something other
        // than what is on disk, which is the more surprising of the two.
        if (_hasError) return;

        // NotifyIcon.Text is capped at 63 characters and throws past it, so the tooltip
        // counts schemes rather than listing them once there are several.
        _icon.Text = _degradedSchemes.Count switch
        {
            0 => "Monitorly",
            1 => $"Monitorly — {_degradedSchemes.Min} provider degraded",
            var n => $"Monitorly — {n} providers degraded"
        };
    }

    /// <summary>
    /// A one-off notice the user needs to see. Used when a command binding is refused for
    /// want of approval: a click that silently does nothing is indistinguishable from a
    /// broken widget, and the user cannot find the review UI without being told it exists.
    /// </summary>
    public void ShowMessage(string title, string body) =>
        _icon.ShowBalloonTip(8000, $"Monitorly: {title}", body, ToolTipIcon.Info);

    public void ClearError()
    {
        if (!_hasError) return;
        _hasError = false;
        _statusItem.Text = _host.IsPaused ? "Paused" : "Running";

        // Back to whatever the providers are doing, which may still be a fault. Assigning
        // the plain name here dropped a live provider fault off the tooltip on any config
        // reload.
        RefreshTooltip();
    }

    private void ShowDiagnostics()
    {
        var report = _host.FlickerReport();
        System.Windows.MessageBox.Show(
            $"{report}{Environment.NewLine}{Environment.NewLine}" +
            $"Config: {_host.Config.Path}{Environment.NewLine}" +
            $"Logs:   {Log.LogDirectory}",
            "Monitorly diagnostics",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private static void Exit() => Application.Current.Shutdown();

    /// <summary>
    /// The app's own icon, at whatever size this machine's notification area asks for.
    ///
    /// Read from the multi-resolution .ico rather than drawn here. The tray used to draw
    /// its own version of the mark, which meant the mark existed twice and only one of the
    /// two would get updated. Asking for <see cref="SystemInformation.SmallIconSize"/>
    /// picks the frame that matches the user's DPI, so this stays sharp at 150% and 200%
    /// instead of being a 32px bitmap scaled by the shell.
    ///
    /// Falls back to the old drawing if the resource cannot be read: a tray icon is how the
    /// app is reachable at all, and no icon means no way to open settings or quit.
    /// </summary>
    private static Icon BuildIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/monitorly.ico", UriKind.Absolute);
            using var stream = Application.GetResourceStream(uri)?.Stream;

            if (stream is not null) return new Icon(stream, SystemInformation.SmallIconSize);
            Log.Warn("The tray icon resource is missing; drawing a plain one.");
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not load the tray icon ({ex.Message}); drawing a plain one.");
        }

        return DrawFallbackIcon();
    }

    /// <summary>A screen with a strip cut out of its edge, in the fewest possible shapes.</summary>
    private static Icon DrawFallbackIcon()
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var frame = new Pen(Color.FromArgb(220, 232, 237, 245), 2.5f);
            g.DrawRectangle(frame, 4, 5, 23, 22);

            using var fill = new SolidBrush(Color.FromArgb(255, 76, 154, 255));
            g.FillRectangle(fill, 19, 7, 7, 18);
        }

        return Icon.FromHandle(bitmap.GetHicon());
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _icon.Visible = false;
        _icon.Dispose();
    }
}
