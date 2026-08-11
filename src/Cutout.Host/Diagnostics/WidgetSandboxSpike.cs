using Cutout.Config;
using Cutout.Interop;
using Cutout.Shell;
using Cutout.Widgets;

namespace Cutout.Diagnostics;

/// <summary>
/// Attacks the sandbox through the <b>real</b> loading path.
///
/// An earlier version of this spike drove WebView2 directly, and after the runtime moved
/// to folder mapping it silently stopped injecting anything — so the hostile widget never
/// ran and the spike reported a clean pass twice. It now goes through
/// <see cref="WidgetPanelHost"/>, exactly as the product does, so a change to the loading
/// path cannot quietly disarm the test again.
///
/// Requires a widget folder named 'evil' containing the attack script.
/// </summary>
public static class WidgetSandboxSpike
{
    private const int SW_SHOWNOACTIVATE = 4;

    public static async Task RunAsync(string appDataDir)
    {
        void Say(string s) { Console.Out.WriteLine(s); Console.Out.Flush(); }

        Say("");
        Say("Widget sandbox spike (via the real panel host)");
        Say("=============================================");

        var registry = new WidgetRegistry(appDataDir);
        registry.Scan();

        foreach (var (folder, reason) in registry.Rejected)
            Say($"rejected: {folder} - {reason}");

        if (!registry.Widgets.ContainsKey("evil"))
        {
            Say("No 'evil' widget installed; nothing to attack with.");
            return;
        }

        var monitors = MonitorResolver.Enumerate();
        var target = monitors.FirstOrDefault(m => !m.IsPrimary) ?? monitors.First();
        const int w = 460, h = 160;
        var x = target.Bounds.Left + (target.Bounds.Width - w) / 2;
        var y = target.Bounds.Top + 700;

        var hwnd = NativeMethods.CreateWindowEx(
            (uint)(Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_TOPMOST
                   | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW),
            "Button", "CutoutSandboxSpike",
            (uint)(Win32.WS_POPUP | Win32.WS_VISIBLE), x, y, w, h, 0, 0, 0, 0);

        NativeMethods.ShowWindow(hwnd, SW_SHOWNOACTIVATE);

        var host = new WidgetPanelHost(hwnd, appDataDir, registry);
        var violations = new List<string>();

        // Nothing should ever reach here: the hostile widget only sends forged tokens.
        host.Bridge.ActionRequested += (_, r) =>
            violations.Add($"action '{r.ActionId}' from '{r.InstanceId}' was DISPATCHED");

        try
        {
            var instances = new List<WidgetInstance>
            {
                new() { WidgetId = "evil", InstanceId = "evil" }
            };

            if (!await host.InitialiseAsync(instances, horizontal: true, w, h, "{}"))
            {
                Say("panel host failed to initialise");
                return;
            }

            // Long enough for every timer-based attack to fire repeatedly.
            await Task.Delay(6000);

            Say("");
            Say($"Interactive rects accepted: {host.InteractiveRects.Count}");
            foreach (var r in host.InteractiveRects)
                Say($"    {r.InstanceId}: {r.Width:0}x{r.Height:0} at ({r.X:0},{r.Y:0})  <- clamped to its cell");

            Say("");
            if (violations.Count == 0)
            {
                Say("RESULT: no sandbox escape.");
                Say("        The widget's own reports are in the log as [widget evil] lines;");
                Say("        each should read 'ok: ... blocked'. Any 'VIOLATION:' line is a failure.");
            }
            else
            {
                Say("RESULT: VIOLATIONS");
                foreach (var v in violations) Say($"    !! {v}");
            }
        }
        finally
        {
            await host.DisposeAsync();
            NativeMethods.DestroyWindow(hwnd);
        }
    }
}
