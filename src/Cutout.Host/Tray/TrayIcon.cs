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

    public void ShowProviderFault(ProviderFault fault)
    {
        // Only the first failure is worth a balloon; after that the log is the record.
        if (fault.ConsecutiveFailures != 1) return;

        _icon.Text = $"Monitorly — {fault.Scheme} provider degraded";
        Log.Debug($"Tray notified of fault in '{fault.Scheme}'.");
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
        _icon.Text = "Monitorly";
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
    /// Drawn rather than shipped as a .ico so the build has no binary asset to keep
    /// in sync. A filled bracket, echoing a slice cut out of the screen edge.
    /// </summary>
    private static Icon BuildIcon()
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
