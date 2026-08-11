using System.Windows.Threading;
using Cutout.Config;
using Cutout.Interop;
using Cutout.Shell;
using Cutout.Widgets;

namespace Cutout.Diagnostics;

/// <summary>
/// Does hiding the panel actually hide the widget overlay, and does it stay hidden?
///
/// This exists because the obvious fix is not sufficient. The overlay is a separate
/// top-level window that the panel merely <i>owns</i>, and hiding an owner does not hide
/// what it owns -- only minimising does. So the fullscreen, idle and pause policies hid the
/// panel and left a topmost widget band over whatever was running. Wiring SetPanelVisible
/// to the overlay fixes that, and a smoke test would stop there and pass.
///
/// It would still be broken. <c>Follow()</c> repositions the overlay with
/// <c>SWP_SHOWWINDOW</c>, which un-hides: a resolution change when a game starts, a
/// work-area change, a monitor arriving -- any of them put the band straight back on top.
/// Step 3 below is the one that matters, and step 5 is the control that proves the
/// instrument can see the failure at all.
/// </summary>
public static class OverlayVisibilitySpike
{
    public static async Task RunAsync(string appDataDir, Dispatcher dispatcher)
    {
        void Say(string s) { Console.Out.WriteLine(s); Console.Out.Flush(); }

        var pass = 0;
        var fail = 0;

        void Check(string what, bool ok, string detail = "")
        {
            if (ok) { pass++; Say($"  PASS  {what} {detail}"); }
            else { fail++; Say($"  FAIL  {what} {detail}"); }
        }

        Say("");
        Say("Overlay visibility spike");
        Say("========================");

        var registry = new WidgetRegistry(appDataDir);
        registry.InstallBundledWidgets();
        registry.Scan();
        if (registry.Widgets.Count == 0) { Say("No widgets installed."); return; }

        // Never the primary: the primary is the user's main display and this spike shows
        // and hides a band on whatever it picks.
        var monitors = MonitorResolver.Enumerate();
        var target = monitors.FirstOrDefault(m => !m.IsPrimary);
        if (target is null) { Say("No secondary monitor; refusing to run on the primary."); return; }

        Say($"Monitor  : {target.FriendlyName} {target.Bounds.Width}x{target.Bounds.Height}");

        var config = new PanelConfig
        {
            Id = "spike-visibility",
            Edge = "top",
            ThicknessDip = 120,
            Renderer = "widgets",
            Monitor = new MonitorRef { DevicePath = target.DevicePath },
            Widgets =
            {
                new WidgetInstance
                {
                    WidgetId = "gauge", InstanceId = "cpu",
                    Inputs = { ["value"] = "system:cpu.load" }
                },
            },
        };

        var rect = new RECT
        {
            Left = target.Bounds.Left + 40,
            Top = target.Bounds.Top + 240,
            Right = target.Bounds.Left + 40 + 600,
            Bottom = target.Bounds.Top + 240 + 120,
        };

        // A stand-in owner, so the spike exercises WidgetOverlay itself rather than the
        // whole PanelWindow -- the question is about the overlay's own window handling.
        var owner = NativeMethods.CreateWindowEx(
            (uint)(Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE),
            "Button", "CutoutVisibilitySpikeOwner",
            (uint)Win32.WS_POPUP,
            rect.Left, rect.Top, rect.Width, rect.Height, 0, 0, 0, 0);

        var overlay = new WidgetOverlay(config, registry, appDataDir, dispatcher);

        try
        {
            if (!await overlay.TryStartAsync(owner, rect, target, "{}"))
            {
                Say("Overlay failed to start; nothing to measure.");
                return;
            }

            var hwnd = overlay.WindowHandle;
            if (hwnd == 0) { Say("Overlay has no window handle; aborting."); return; }

            Say($"Overlay  : hwnd=0x{hwnd:X}");
            Say("");

            await Task.Delay(700);

            // 1. Baseline. If this fails the rest measures nothing.
            Check("1. visible after start", NativeMethods.IsWindowVisible(hwnd));

            // 2. The fix itself.
            overlay.SetVisible(false);
            await Task.Delay(150);
            Check("2. hidden after SetVisible(false)", !NativeMethods.IsWindowVisible(hwnd));

            // 3. The one a smoke test misses. Follow() used to carry SWP_SHOWWINDOW
            //    unconditionally, so any geometry change resurrected the hidden band.
            overlay.Follow(new RECT
            {
                Left = rect.Left + 10, Top = rect.Top + 10,
                Right = rect.Right + 10, Bottom = rect.Bottom + 10,
            });
            await Task.Delay(150);
            Check("3. still hidden after Follow() while hidden",
                  !NativeMethods.IsWindowVisible(hwnd),
                  "<- SWP_SHOWWINDOW regression guard");

            // 4. A hidden overlay must not be hit-testable either. WS_EX_TRANSPARENT is
            //    what actually decides whether clicks reach the desktop behind it.
            var ex = NativeMethods.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE);
            Check("4. click-through while hidden",
                  (ex & Win32.WS_EX_TRANSPARENT) != 0, $"ex=0x{ex:X}");

            // 5. Control. Force the window visible the way the old Follow() did. If this
            //    does not flip the reading, steps 2-3 prove nothing -- they would pass
            //    against a window that is never visible for some unrelated reason.
            NativeMethods.SetWindowPos(hwnd, Win32.HWND_TOPMOST,
                rect.Left, rect.Top, rect.Width, rect.Height,
                Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
            await Task.Delay(150);
            Check("5. CONTROL: SWP_SHOWWINDOW does un-hide",
                  NativeMethods.IsWindowVisible(hwnd),
                  "<- if this fails, steps 2-3 are meaningless");

            // 6. Back to the real API, from the state the control left behind.
            overlay.SetVisible(false);
            await Task.Delay(150);
            Check("6. hidden again after SetVisible(false)", !NativeMethods.IsWindowVisible(hwnd));

            overlay.SetVisible(true);
            await Task.Delay(150);
            Check("7. visible again after SetVisible(true)", NativeMethods.IsWindowVisible(hwnd));

            Say("");
            Say(fail == 0
                ? $"All {pass} checks passed."
                : $"{fail} of {pass + fail} checks FAILED.");
        }
        finally
        {
            await overlay.DisposeAsync();
            NativeMethods.DestroyWindow(owner);
        }
    }
}
