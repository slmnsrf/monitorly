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
    /// <summary>
    /// A grid of pixels from a screen region, for comparing one moment against another.
    ///
    /// Deliberately not a colour count. The first version of this counted distinct colours
    /// and asserted "several", which an unpainted overlay passes easily by letting the
    /// desktop show through — it passed against the exact bug it was written for. Counting
    /// the other way is no better: a wallpaper has more colours than a flat dark panel, so
    /// "fewer colours means painted" is just as wrong. What distinguishes a painting
    /// overlay from an invisible one is that the region <i>changes</i> when it is hidden.
    /// </summary>
    private static int[] SampleRegion(RECT area)
    {
        try
        {
            using var shot = ScreenCapture.Capture(area.Left, area.Top, area.Width, area.Height);
            var pixels = new List<int>();

            for (var x = 2; x < shot.Width; x += 6)
            for (var y = 2; y < shot.Height; y += 6)
                pixels.Add(shot.GetPixel(x, y).ToArgb());

            return [.. pixels];
        }
        catch (Exception ex)
        {
            Log.Debug($"Screen sample failed: {ex.Message}");
            return [];
        }
    }

    /// <summary>Fraction of sampled pixels that differ between two captures, 0..1.</summary>
    private static double FractionDifferent(int[] a, int[] b)
    {
        if (a.Length == 0 || a.Length != b.Length) return 0;

        var differing = 0;
        for (var i = 0; i < a.Length; i++) if (a[i] != b[i]) differing++;
        return (double)differing / a.Length;
    }

    public static async Task RunAsync(string appDataDir, Dispatcher dispatcher, int monitorIndex = 0)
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

        // A private WebView2 user-data folder, so this can run while Cutout is running.
        //
        // Sharing one is unsupported, and it does not fail loudly: the second browser comes
        // up, loads the shell, and then reports no layout at all. Six of the checks below
        // failed that way once and the cause was the harness, not the code — an instrument
        // that reports failures it invented is as bad as one that misses real ones.
        var hostData = Path.Combine(Path.GetTempPath(), "cutout-visibility-spike",
                                    Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(hostData);

        // Never the primary: the primary is the user's main display and this spike shows
        // and hides a band on whatever it picks.
        var monitors = MonitorResolver.Enumerate();
        var secondaries = monitors.Where(m => !m.IsPrimary).ToList();
        if (secondaries.Count == 0) { Say("No secondary monitor; refusing to run on the primary."); return; }

        // Index selects among the non-primary displays only, so no argument can ever put
        // this on the primary.
        var target = secondaries[Math.Clamp(monitorIndex, 0, secondaries.Count - 1)];

        Say($"Monitor  : {target.FriendlyName} {target.Bounds.Width}x{target.Bounds.Height} " +
            $"at {target.Scale:P0} ({(monitorIndex < secondaries.Count ? monitorIndex : 0)} of " +
            $"{secondaries.Count} secondaries)");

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
        // Visible and opaque, like the real panel. An invisible owner would make step 1b
        // meaningless: the whole failure is that the panel's own background covers the
        // overlay when the owner is raised, and an owner that paints nothing cannot cover
        // anything. A stand-in that cannot reproduce the failure is not a stand-in.
        var owner = NativeMethods.CreateWindowEx(
            (uint)(Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOPMOST),
            "Button", "CutoutVisibilitySpikeOwner",
            (uint)(Win32.WS_POPUP | Win32.WS_VISIBLE),
            rect.Left, rect.Top, rect.Width, rect.Height, 0, 0, 0, 0);

        NativeMethods.ShowWindow(owner, Win32.SW_SHOWNOACTIVATE);

        var overlay = new WidgetOverlay(config, registry, hostData, dispatcher);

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

            await Task.Delay(1500);

            // 0. Does anything actually appear on screen?
            //
            //    This check exists because its absence cost the whole feature. Every other
            //    check here passed for hours against an overlay that rendered NOTHING: the
            //    widgets loaded, reported layout, tracked the cursor and toggled
            //    click-through, all inside a window carrying WS_EX_LAYERED, which Windows
            //    does not display until something supplies its content through
            //    SetLayeredWindowAttributes or UpdateLayeredWindow. DirectComposition does
            //    neither. IsWindowVisible reports a style bit and says nothing about paint;
            //    reported rects come from the page's own layout and are equally happy in an
            //    invisible window. Only pixels can tell.
            //    Captured here, compared at step 2b against the same region with the
            //    overlay hidden. One capture on its own proves nothing whichever way it is
            //    read — see SampleRegion.
            var shown = SampleRegion(rect);
            Check("0. the band could be sampled", shown.Length > 0, $"{shown.Length} pixels");

            // 1. Baseline. If this fails the rest measures nothing.
            Check("1. visible after start", NativeMethods.IsWindowVisible(hwnd));

            // 1b. Does the overlay survive the owner being re-raised?
            //
            //     This is the bug that reached the user. Being an owned window is not
            //     enough: an explicit SetWindowPos(owner, HWND_TOPMOST) lifts the owner to
            //     the top of the topmost band and leaves the overlay beneath it, where the
            //     opaque panel covers it completely. The fullscreen watcher does exactly
            //     that on every state change, so the band went blank within minutes on a
            //     machine that games — with every widget still running, no error logged,
            //     and every other check here passing.
            NativeMethods.SetWindowPos(owner, Win32.HWND_TOPMOST, 0, 0, 0, 0,
                Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);
            overlay.ReassertAbovePanel();
            await Task.Delay(400);

            var afterRaise = SampleRegion(rect);
            Check("1b. still painting after the owner re-asserts topmost",
                  FractionDifferent(shown, afterRaise) < 0.35,
                  $"{FractionDifferent(shown, afterRaise):P0} of pixels changed " +
                  "<- a large change means the owner covered the overlay");

            // 2. The fix itself.
            overlay.SetVisible(false);
            await Task.Delay(400);
            Check("2. hidden after SetVisible(false)", !NativeMethods.IsWindowVisible(hwnd));

            // 2b. Does the overlay actually put anything on the screen?
            //
            //     Whatever is behind it is now the whole picture, so comparing the two
            //     captures answers the question directly: if hiding the overlay changes
            //     almost nothing, it was never drawing anything. This is the check whose
            //     absence let the real bug survive — the overlay carried WS_EX_LAYERED,
            //     which Windows will not display without SetLayeredWindowAttributes or
            //     UpdateLayeredWindow, and DirectComposition supplies neither. Everything
            //     else here passed: the widgets loaded, reported layout, tracked the cursor
            //     and toggled click-through, all inside a window that was never shown.
            var hidden = SampleRegion(rect);
            var changed = FractionDifferent(shown, hidden);

            Check("2b. hiding the overlay changes the screen",
                  changed > 0.20,
                  $"{changed:P0} of sampled pixels differ " +
                  "<- near zero means the overlay was never painting");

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
            await Task.Delay(400);
            Check("7. visible again after SetVisible(true)", NativeMethods.IsWindowVisible(hwnd));

            // 7b. The resume path, which is where the z-order bug reappears by a different
            //     route. SetPanelVisible(true) shows the panel and re-asserts its topmost
            //     position, and if the overlay is still marked hidden at that moment its
            //     own re-raise is skipped — so the band comes back covered by its panel
            //     after every idle, pause or fullscreen hide. Step 7 alone cannot see this:
            //     the window is visible, it is just underneath something.
            NativeMethods.SetWindowPos(owner, Win32.HWND_TOPMOST, 0, 0, 0, 0,
                Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);
            overlay.ReassertAbovePanel();
            await Task.Delay(400);

            var afterResume = SampleRegion(rect);
            Check("7b. still painting after show + owner re-assert",
                  FractionDifferent(shown, afterResume) < 0.35,
                  $"{FractionDifferent(shown, afterResume):P0} of pixels changed " +
                  "<- the resume path lost the overlay behind its panel");

            // 8. Visible is not the same as usable. Geometry changes while hidden bump the
            //    version, and the overlay refuses to hit-test until a report arrives
            //    against the current one. That report comes from the shell's
            //    ResizeObserver -- inside a browser whose host window was hidden, and
            //    Chromium throttles background work. If the report never lands, the band
            //    comes back visible and permanently click-through: every widget dead,
            //    nothing in the log, and it takes a hide plus a geometry change to
            //    reproduce. That is the pause or idle path on a machine that changes
            //    resolution for a game.
            Say("");
            Say("  Hidden geometry change, then restore:");

            var widthBefore = overlay.InteractiveRects.FirstOrDefault()?.Width ?? 0;

            // Narrower by a wide margin, so a rect measured against the new size cannot be
            // confused with one measured against the old.
            const int narrowed = 380;

            overlay.SetVisible(false);
            await Task.Delay(120);
            overlay.Follow(new RECT
            {
                Left = rect.Left + 30, Top = rect.Top + 30,
                Right = rect.Left + 30 + narrowed, Bottom = rect.Top + 30 + 120,
            });
            await Task.Delay(120);
            overlay.SetVisible(true);

            // Generous: the point is whether the report ever arrives, not how fast.
            for (var i = 0; i < 40 && !overlay.GeometryFresh; i++) await Task.Delay(100);

            Check("8. geometry fresh after hide -> move -> show",
                  overlay.GeometryFresh,
                  "<- false means every widget is dead but the band looks fine");

            // Freshness alone is not enough to trust. _rectsVersion is stamped with
            // whatever version is current when a report lands, so a report already in
            // flight from before the move would mark the new geometry fresh while
            // describing the old layout. Measuring the width closes that: it can only
            // have shrunk if the shell re-laid out after the resize.
            var widthAfter = overlay.InteractiveRects.FirstOrDefault()?.Width ?? 0;

            Check("9. rects were re-measured, not merely re-stamped",
                  overlay.InteractiveRects.Count > 0 && widthAfter < widthBefore,
                  $"width {widthBefore:0} -> {widthAfter:0} for a {narrowed}px band");

            // 10. Popover anchoring. Right-click in widget mode resolves the widget's
            //     position through the overlay, because the panel's own native tiles are
            //     Collapsed and WPF does not lay out collapsed elements — every container
            //     reports zero size at the window origin. Getting this wrong puts a
            //     contextual popover somewhere the user did not click, and the failure mode
            //     worth guarding is a fallback to screen (0,0), which is the primary
            //     display. This machine's primary is the one the user games on.
            Say("");
            Say("  Popover anchoring:");

            var anchor = overlay.ScreenRectOf("cpu");

            Check("10. the overlay can locate a widget on screen",
                  anchor is { Width: > 0, Height: > 0 },
                  anchor is { } a ? $"({a.Left},{a.Top}) {a.Width}x{a.Height}" : "null");

            if (anchor is { } rect2)
            {
                var b = target.Bounds;
                Check("11. the anchor is on the panel's own monitor",
                      rect2.Left >= b.Left && rect2.Top >= b.Top &&
                      rect2.Right <= b.Right && rect2.Bottom <= b.Bottom,
                      $"monitor ({b.Left},{b.Top})-({b.Right},{b.Bottom})");

                var primary = monitors.FirstOrDefault(m => m.IsPrimary);
                Check("12. the anchor is NOT on the primary display",
                      primary is null ||
                      rect2.Right <= primary.Bounds.Left || rect2.Left >= primary.Bounds.Right ||
                      rect2.Bottom <= primary.Bounds.Top || rect2.Top >= primary.Bounds.Bottom,
                      "<- a zero anchor would land here");
            }
            else
            {
                // Not skipped. A check that quietly does not run reads as a check that
                // passed, and these two are the ones guarding the primary display.
                Check("11. the anchor is on the panel's own monitor", false, "(no anchor)");
                Check("12. the anchor is NOT on the primary display", false, "(no anchor)");
            }

            // 13. Coordinate scale. The page measures with getBoundingClientRect, which
            //     returns CSS pixels; the overlay hit-tests against client coordinates from
            //     ScreenToClient, which are physical pixels. WebView2 sets RasterizationScale
            //     from the monitor's DPI by default, so on a 125% display one CSS pixel is
            //     1.25 physical and every reported rect is 80% of its true size. At 100%
            //     the two units coincide and nothing shows — which is exactly why this has
            //     to run on a scaled display to mean anything.
            Say("");
            Say($"  Coordinate scale at {target.Scale:P0}:");

            // Back to a known width first; earlier steps left the band at 380.
            overlay.Follow(new RECT
            {
                Left = rect.Left, Top = rect.Top,
                Right = rect.Left + 600, Bottom = rect.Top + 120,
            });
            for (var i = 0; i < 40 && !overlay.GeometryFresh; i++) await Task.Delay(100);

            var measured = overlay.InteractiveRects.FirstOrDefault();
            if (measured is null)
            {
                Check("13. a rect was reported to measure", false);
            }
            else
            {
                // The bundled gauge fills its cell bar a small margin, so anything within
                // 15% of the band width is right and a DPI mismatch (20% short at 125%,
                // 33% at 150%) is not.
                var ratio = measured.Width / 600.0;
                Check("13. reported rect width matches the physical band width",
                      ratio is > 0.85 and <= 1.02,
                      $"{measured.Width:0}px of 600px = {ratio:P0} " +
                      $"(a CSS/physical mismatch would read ~{1 / target.Scale:P0})");
            }

            // The other half of the coordinate question -- which space SendMouseInput
            // expects -- needs a widget that can report what it saw, because the frames are
            // cross-origin and cannot be read from the top document. It lives in
            // --spike-pointer, which builds exactly that.

            Say("");
            Say(fail == 0
                ? $"All {pass} checks passed."
                : $"{fail} of {pass + fail} checks FAILED.");
        }
        finally
        {
            await overlay.DisposeAsync();
            NativeMethods.DestroyWindow(owner);
            try { Directory.Delete(hostData, recursive: true); } catch { /* temp */ }
        }
    }
}
