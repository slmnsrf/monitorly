using Cutout.Config;
using Cutout.Interop;
using Cutout.Providers;
using Cutout.Shell;
using Cutout.Widgets;

namespace Cutout.Diagnostics;

/// <summary>
/// The full stack, end to end: composition-hosted WebView2, a shell framing two widgets
/// on separate origins, and live provider values pushed into them.
///
/// This is the integration the earlier spikes each tested a slice of. If a widget shows a
/// real sensor reading over a transparent background here, every layer works together.
/// </summary>
public static class WidgetPanelSpike
{
    private const int SW_SHOWNOACTIVATE = 4;

    public static async Task RunAsync(string appDataDir)
    {
        void Say(string s) { Console.Out.WriteLine(s); Console.Out.Flush(); }

        Say("");
        Say("Widget panel integration spike");
        Say("==============================");

        var registry = new WidgetRegistry(appDataDir);
        registry.Scan();
        if (registry.Widgets.Count == 0) { Say("No widgets installed."); return; }

        var monitors = MonitorResolver.Enumerate();
        var target = monitors.FirstOrDefault(m => !m.IsPrimary) ?? monitors.First();
        const int w = 620, h = 150;
        var x = target.Bounds.Left + (target.Bounds.Width - w) / 2;
        var y = target.Bounds.Top + 300;

        var hwnd = NativeMethods.CreateWindowEx(
            (uint)(Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_TOPMOST
                   | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW),
            "Button", "CutoutWidgetPanel",
            (uint)(Win32.WS_POPUP | Win32.WS_VISIBLE), x, y, w, h, 0, 0, 0, 0);

        NativeMethods.ShowWindow(hwnd, SW_SHOWNOACTIVATE);
        NativeMethods.SetWindowPos(hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0,
            Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);

        // Real providers, so what appears is genuine hardware data rather than a fixture.
        await using var hub = new ProviderHub();
        hub.Register(new SystemProvider(1000));
        try { hub.Register(new SensorProvider(1000, includeRing0Hardware: true)); }
        catch (Exception ex) { Say($"sensor provider unavailable: {ex.Message}"); }
        hub.Start();

        var instances = new List<WidgetInstance>
        {
            new() { WidgetId = "gauge", InstanceId = "cpu", Inputs = { ["value"] = "system:cpu.load" } },
            new() { WidgetId = "gauge", InstanceId = "gpu", Inputs = { ["value"] = "sensor:gpu.gpu-core.temperature" } },
        }.Where(i => registry.Widgets.ContainsKey(i.WidgetId)).ToList();

        Say($"Widgets  : {string.Join(", ", instances.Select(i => $"{i.InstanceId}={i.Inputs["value"]}"))}");

        var host = new WidgetPanelHost(hwnd, appDataDir, registry)
        {
            DumpServedHtmlTo = Path.Combine(appDataDir, "served")
        };

        try
        {
            var ok = await host.InitialiseAsync(instances, horizontal: true, w, h, "{}");

            await host.EnableConsoleCaptureAsync(text =>
            {
                var trimmed = text.Length > 260 ? text[..260] + "..." : text;
                Say($"    [console] {trimmed}");
            });
            // Reload so console capture sees the frames load.
            await host.ReloadAsync();
            Say($"Shell    : {(ok ? "loaded" : "FAILED")}");
            if (!ok) return;

            // Let providers produce a value, then push several rounds so the widgets
            // visibly update rather than showing a single frozen sample.
            for (var round = 0; round < 6; round++)
            {
                await Task.Delay(1000);
                var snapshot = hub.Snapshot().Values.ToList();
                await host.PushValuesAsync(snapshot);
            }

            // Ask the shell what it actually built before trusting any conclusion about
            // why nothing rendered.
            var probe = await host.ProbeShellAsync();
            Say($"Shell probe: {probe}");

            Say($"Cells    : {host.InteractiveRects.Count} interactive rect(s) reported");
            foreach (var r in host.InteractiveRects)
                Say($"           {r.InstanceId}: {r.Width:0}x{r.Height:0} at ({r.X:0},{r.Y:0})");

            var shot = ScreenCapture.Capture(x, y, w, h);
            var path = Path.Combine(appDataDir, "widget-panel-spike.png");
            shot.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            Say($"Screenshot: {path}");

            var background = shot.GetPixel(w / 2, h - 6);
            Say($"Background pixel: #{background.R:X2}{background.G:X2}{background.B:X2}" +
                (background is { R: 0, G: 0, B: 0 } ? "  (black - alpha may not be working)" : "  (desktop shows through)"));
        }
        finally
        {
            await host.DisposeAsync();
            NativeMethods.DestroyWindow(hwnd);
        }
    }
}
