using System.Windows.Threading;
using Cutout.Config;
using Cutout.Interop;
using Cutout.Shell;
using Cutout.Widgets;

namespace Cutout.Diagnostics;

/// <summary>
/// Which coordinate space does <c>SendMouseInput</c> want — physical pixels or CSS pixels?
///
/// <para>The documentation says only that the point is "in the client coordinate space of
/// the WebView", which does not distinguish the two, and on a 100% display they are the same
/// number so nothing can. It matters because the host sends physical client coordinates: if
/// WebView2 wants CSS, then on a 125% display every click arrives 25% further right and down
/// than the user aimed, and on a 150% display half the band is unreachable. Hit testing
/// would be correct and the click would still land on the wrong element.</para>
///
/// <para><b>How it discriminates.</b> A widget reports where it saw the pointer. The host
/// sends a move to a physical point deliberately chosen to be <i>outside</i> the viewport
/// under the CSS reading: in a 600px physical band at 125% the page is 480 CSS px wide, so
/// physical x=560 is CSS 448 (inside) but raw 560 (outside). Under the physical reading the
/// widget reports a position; under the CSS reading it reports nothing at all. The two
/// answers cannot be confused, and a third outcome — no reading for an unrelated reason —
/// is reported as an inconclusive run rather than as a pass.</para>
///
/// <para>Uses a purpose-built widget in a temporary root, so the user's own widgets folder
/// is neither read nor written.</para>
/// </summary>
public static class PointerSpaceSpike
{
    public static async Task RunAsync(Dispatcher dispatcher, int monitorIndex = 0)
    {
        void Say(string s) { Console.Out.WriteLine(s); Console.Out.Flush(); }

        Say("");
        Say("Pointer coordinate space spike");
        Say("==============================");

        var monitors = MonitorResolver.Enumerate();
        var secondaries = monitors.Where(m => !m.IsPrimary).ToList();
        if (secondaries.Count == 0) { Say("No secondary monitor; refusing to run on the primary."); return; }

        var target = secondaries[Math.Clamp(monitorIndex, 0, secondaries.Count - 1)];
        Say($"Monitor  : {target.FriendlyName} at {target.Scale:P0}");

        if (target.Scale is > 0.99 and < 1.01)
        {
            Say("");
            Say("INCONCLUSIVE: this display is at 100%, where CSS and physical pixels are the");
            Say("same number. Run against a scaled display, e.g. --spike-pointer 1.");
            return;
        }

        // A temporary root, so the user's widgets folder is untouched.
        var root = Path.Combine(Path.GetTempPath(), "cutout-pointer-spike", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);

        try
        {
            WriteProbeWidget(Path.Combine(root, "widgets", "probe"));

            var registry = new WidgetRegistry(root);
            registry.Scan();
            if (!registry.Widgets.ContainsKey("probe"))
            {
                Say("Probe widget was rejected: " +
                    string.Join("; ", registry.Rejected.Select(r => $"{r.Folder}: {r.Reason}")));
                return;
            }

            const int bandW = 600, bandH = 120;
            var rect = new RECT
            {
                Left = target.Bounds.Left + 40,
                Top = target.Bounds.Top + 240,
                Right = target.Bounds.Left + 40 + bandW,
                Bottom = target.Bounds.Top + 240 + bandH,
            };

            var config = new PanelConfig
            {
                Id = "spike-pointer",
                Edge = "top",
                Renderer = "widgets",
                Monitor = new MonitorRef { DevicePath = target.DevicePath },
                Widgets = { new WidgetInstance { WidgetId = "probe", InstanceId = "probe" } },
            };

            var owner = NativeMethods.CreateWindowEx(
                (uint)(Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE),
                "Button", "CutoutPointerSpikeOwner", (uint)Win32.WS_POPUP,
                rect.Left, rect.Top, bandW, bandH, 0, 0, 0, 0);

            var overlay = new WidgetOverlay(config, registry, root, dispatcher);

            // The widget frame is cross-origin, so its state cannot be read with a script
            // on the top document. cutout.log is the channel that does cross that boundary.
            (double X, double Y)? lastSeen = null;
            overlay.WidgetLogged += (_, entry) =>
            {
                if (!entry.Text.StartsWith("pointer ", StringComparison.Ordinal)) return;
                var parts = entry.Text[8..].Split(',');
                if (parts.Length == 2
                    && double.TryParse(parts[0], out var x)
                    && double.TryParse(parts[1], out var y))
                {
                    lastSeen = (x, y);
                }
            };

            try
            {
                if (!await overlay.TryStartAsync(owner, rect, target, "{}"))
                {
                    Say("Overlay failed to start; nothing to measure.");
                    return;
                }

                await Task.Delay(1200);

                // Physical x chosen so the two readings disagree about whether it is even
                // on the page: at 125% the viewport is 480 CSS wide, so 560 physical is
                // 448 CSS (inside) and 560 CSS (outside).
                const int probeX = 560, probeY = 60;

                // The widget reports e.clientX relative to its own frame, not to the band,
                // and the shell insets each cell. Its reported rect is in physical pixels
                // and gives that origin, so the expected reading can be computed exactly
                // rather than assumed to start at zero -- which is what made the first run
                // of this spike land 8px off and read "inconclusive".
                var cell = overlay.InteractiveRects.FirstOrDefault();
                if (cell is null) { Say("  INCONCLUSIVE: the probe widget reported no rect."); return; }

                var expectPhysical = (probeX - cell.X) / target.Scale;
                var expectCss = probeX - cell.X / target.Scale;

                Say("");
                Say($"  band     : {bandW}x{bandH} physical = " +
                    $"{bandW / target.Scale:0}x{bandH / target.Scale:0} css");
                Say($"  cell     : origin x={cell.X:0} physical (shell inset)");
                Say($"  sending  : physical ({probeX},{probeY})");
                Say($"  if physical -> frame should report x ~= {expectPhysical:0} css");
                Say($"  if css      -> {probeX} is off the {bandW / target.Scale:0}px page " +
                    $"(would report ~{expectCss:0}, or nothing at all)");
                Say("");

                lastSeen = null;
                await overlay.SendSyntheticMoveAsync(probeX, probeY);
                await Task.Delay(800);

                if (lastSeen is not { } p)
                {
                    // Distinguish "the page rejected an off-page point" from "the probe
                    // never worked" by sending one that is unambiguously inside under
                    // either reading. If that reports nothing either, the instrument is
                    // broken and this run means nothing.
                    await overlay.SendSyntheticMoveAsync(120, 60);
                    await Task.Delay(800);

                    Say(lastSeen is null
                        ? "  INCONCLUSIVE: the probe reported nothing even for a point inside the\n" +
                          "  page under either reading. The instrument is broken, not the\n" +
                          "  coordinate space. Do not conclude anything from this run."
                        : "  RESULT: SendMouseInput expects CSS pixels.\n" +
                          "  The host sends physical and must divide by RasterizationScale.");
                    return;
                }

                var physicalReading = Math.Abs(p.X - expectPhysical) < 4;
                var cssReading = Math.Abs(p.X - expectCss) < 4;

                Say($"  frame saw: x={p.X:0}, y={p.Y:0} css");
                Say("");
                Say(physicalReading
                        ? "  RESULT: SendMouseInput expects PHYSICAL pixels, which is what the host\n" +
                          "  already sends. No conversion needed."
                    : cssReading
                        ? "  RESULT: SendMouseInput expects CSS pixels. The host must divide by\n" +
                          "  RasterizationScale before sending."
                        : "  INCONCLUSIVE: the reading matches neither hypothesis.");
            }
            finally
            {
                await overlay.DisposeAsync();
                NativeMethods.DestroyWindow(owner);
            }
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* temp */ }
        }
    }

    /// <summary>
    /// A widget that fills its cell and records every pointer position it sees, on
    /// <c>window</c> so the reading exists whatever element is under the cursor.
    /// </summary>
    private static void WriteProbeWidget(string dir)
    {
        Directory.CreateDirectory(dir);

        File.WriteAllText(Path.Combine(dir, "widget.json"), """
            {
              "id": "probe",
              "name": "Pointer probe",
              "version": "1.0.0",
              "entry": "index.html",
              "permissions": ["interactive"]
            }
            """);

        File.WriteAllText(Path.Combine(dir, "index.html"), """
            <!doctype html>
            <meta charset="utf-8">
            <style>
              html, body { margin: 0; height: 100%; }
              #card { width: 100%; height: 100%; background: rgba(255,255,255,.06); }
            </style>
            <div id="card"></div>
            <script src="widget.js"></script>
            """);

        // The reading is written into the frame's own window, and read back by the host
        // through the same relay the runtime already uses.
        File.WriteAllText(Path.Combine(dir, "widget.js"), """
            (() => {
              const card = document.getElementById('card');

              const report = () => {
                const r = card.getBoundingClientRect();
                cutout.reportLayout([{ x: r.x, y: r.y, width: r.width, height: r.height }]);
              };
              new ResizeObserver(report).observe(document.body);
              report();

              window.addEventListener('mousemove', (e) => {
                window.__cutoutLastPointer = JSON.stringify({ x: e.clientX, y: e.clientY });
                cutout.log(`pointer ${Math.round(e.clientX)},${Math.round(e.clientY)}`);
              }, true);
            })();
            """);
    }
}
