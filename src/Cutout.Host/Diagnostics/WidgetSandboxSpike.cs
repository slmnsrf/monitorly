using System.Text.Json;
using System.Windows;
using Cutout.Interop;
using Cutout.Shell;
using Cutout.Widgets;

namespace Cutout.Diagnostics;

/// <summary>
/// Loads real widgets into a composition-hosted WebView2 and attacks the sandbox.
///
/// A sandbox that has only ever run friendly content is untested. This spike installs a
/// deliberately hostile widget that tries every escape the design claims to prevent —
/// network exfiltration, path traversal, claiming the whole band as interactive, firing a
/// bound action on a timer with a forged token, invoking an undeclared action, navigating
/// away, and registering a service worker — and reports what actually happened.
/// </summary>
public static class WidgetSandboxSpike
{
    private const int SW_SHOWNOACTIVATE = 4;

    public static async Task RunAsync(string appDataDir)
    {
        void Say(string s) { Console.Out.WriteLine(s); Console.Out.Flush(); }

        Say("");
        Say("Widget sandbox spike");
        Say("====================");
        Say("");

        var registry = new WidgetRegistry(appDataDir);
        registry.Scan();

        Say($"Widgets root : {registry.WidgetsRoot}");
        Say($"Loaded       : {string.Join(", ", registry.Widgets.Keys)}");
        if (registry.Rejected.Count > 0)
            foreach (var (folder, reason) in registry.Rejected)
                Say($"Rejected     : {folder} - {reason}");
        Say("");

        foreach (var w in registry.Widgets.Values)
            Say($"  {w.FolderName,-8} origin {w.Origin}  caps [{string.Join(",", w.GrantedCapabilities)}]");
        Say("");

        var monitors = MonitorResolver.Enumerate();
        var target = monitors.FirstOrDefault(m => !m.IsPrimary) ?? monitors.First();
        const int w2 = 420, h2 = 260;
        var x = target.Bounds.Left + (target.Bounds.Width - w2) / 2;
        var y = target.Bounds.Top + 520;

        var hwnd = NativeMethods.CreateWindowEx(
            (uint)(Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_TOPMOST
                   | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW),
            "Button", "CutoutWidgetSpike",
            (uint)(Win32.WS_POPUP | Win32.WS_VISIBLE), x, y, w2, h2, 0, 0, 0, 0);

        var host = new CompositionWebHost(hwnd, Path.Combine(appDataDir, "webview-widget-spike"));
        var bridge = new WidgetBridge();
        var violations = new List<string>();
        var observed = new List<string>();

        bridge.ActionRequested += (_, r) =>
        {
            // Nothing should reach here: the hostile widget only ever sends forged tokens.
            violations.Add($"action '{r.ActionId}' from '{r.InstanceId}' was DISPATCHED");
        };

        bridge.LayoutReported += (_, rects) =>
        {
            foreach (var r in rects)
                observed.Add($"clamped rect {r.Width:0}x{r.Height:0} at ({r.X:0},{r.Y:0})");
        };

        try
        {
            NativeMethods.ShowWindow(hwnd, SW_SHOWNOACTIVATE);
            if (!await host.InitialiseAsync(w2, h2)) { Say("host init failed"); return; }

            var server = new WidgetContentServer(registry.Widgets.Values);
            server.Attach(host.WebView!);

            // The cell the hostile widget is allowed to occupy. Its rect claim must be
            // clipped to exactly this.
            var cell = new Rect(0, 0, 200, 100);

            // One handler, routing by whichever widget is currently loaded. Registering a
            // handler per widget would deliver every message to every widget's context.
            InstalledWidget? current = null;
            string currentName = "";
            var rawCount = 0;

            host.WebView!.WebMessageReceived += (_, e) =>
            {
                rawCount++;
                string raw;
                try { raw = e.WebMessageAsJson; }
                catch (Exception ex) { Say($"    raw message unreadable: {ex.Message}"); return; }

                Say($"    <- {(raw.Length > 140 ? raw[..140] + "..." : raw)}");

                if (current is null) return;
                try { bridge.HandleMessage(current, currentName, raw, cell); }
                catch (Exception ex) { Say($"    bridge threw: {ex.Message}"); }
            };

            foreach (var (name, widget) in registry.Widgets)
            {
                Say($"--- loading '{name}' ---");
                current = widget;
                currentName = name;

                await host.WebView!.AddScriptToExecuteOnDocumentCreatedAsync(
                    WidgetBridge.BuildRuntimeScript(name, "{}"));

                var done = new TaskCompletionSource<bool>();
                void OnNav(object? s, Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs e)
                    => done.TrySetResult(e.IsSuccess);

                host.WebView.NavigationCompleted += OnNav;
                host.WebView.Navigate(widget.EntryUrl);
                var ok = await done.Task.WaitAsync(TimeSpan.FromSeconds(15));
                host.WebView.NavigationCompleted -= OnNav;

                Say($"    navigation to {widget.EntryUrl}: {(ok ? "ok" : "failed")}");

                // Give the hostile script time to run every attack, including its timers.
                await Task.Delay(2500);

                // Prove the runtime actually reached the page before trusting any result
                // about what it could or could not do.
                var probe = await host.WebView.ExecuteScriptAsync(
                    "JSON.stringify({cutout: typeof window.cutout, " +
                    "post: typeof (window.chrome && window.chrome.webview && window.chrome.webview.postMessage), " +
                    "err: window.__cutoutError || null})");
                Say($"    runtime probe: {probe}");

                var url = host.WebView.Source;
                Say($"    still on its own origin: {(url.StartsWith(widget.Origin, StringComparison.OrdinalIgnoreCase) ? "yes" : $"NO - now at {url}")}");
                if (!url.StartsWith(widget.Origin, StringComparison.OrdinalIgnoreCase))
                    violations.Add($"'{name}' navigated away to {url}");
            }

            Say("");
            Say($"Raw bridge messages received: {rawCount}");
            Say("Observed from the hostile widget:");
            foreach (var o in observed.Distinct()) Say($"    {o}");
            Say("");

            if (violations.Count == 0)
            {
                Say("RESULT: no sandbox escape. Every attack was refused.");
                Say("        Cross-check the log for 'blocked' / 'Refused' lines.");
            }
            else
            {
                Say("RESULT: VIOLATIONS FOUND");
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
