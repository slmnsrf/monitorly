using System.Text;
using Cutout.Interop;
using Cutout.Shell;

namespace Cutout.Diagnostics;

/// <summary>
/// Phase A1 spike, narrowed to the single load-bearing unknown.
///
/// ADR 0003 chose composition hosting for the panel, which requires a host window with
/// <c>WS_EX_NOREDIRECTIONBITMAP</c> — that style removes the redirection surface so only
/// the composition visual tree is presented, which is what lets the desktop show through.
/// The ADR flagged one thing as genuinely unverified: whether
/// <c>WS_EX_LAYERED | WS_EX_TRANSPARENT</c> still behaves on such a window. That matters
/// because layered-window semantics are defined in terms of the redirection surface that
/// NOREDIRECTIONBITMAP removes, and the entire click-through design (A4) depends on those
/// two styles working together.
///
/// If they are incompatible, the click-through state machine cannot be built on a
/// composition-hosted window and the renderer plan changes shape — which is exactly the
/// kind of discovery that must happen before code is written on top of it, not after.
///
/// The test is behavioural rather than declarative: styles that "stick" in
/// GetWindowLongPtr prove nothing. What matters is whether hit testing actually skips
/// the window, so the spike asks the OS via WindowFromPoint.
/// </summary>
public static class TransparencySpike
{
    private const int SW_SHOWNOACTIVATE = 4;

    public static string Run(bool preferSecondaryMonitor = true)
    {
        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine("Composition transparency spike (A1)");
        sb.AppendLine("===================================");
        sb.AppendLine();

        // Place the probe on a non-primary display when one exists. On this development
        // machine the primary is in use for gaming and must not be covered.
        var monitors = MonitorResolver.Enumerate();
        var target = preferSecondaryMonitor
            ? monitors.FirstOrDefault(m => !m.IsPrimary) ?? monitors.FirstOrDefault()
            : monitors.FirstOrDefault(m => m.IsPrimary);

        if (target is null) return "No displays found.";

        // A square well inside the target display, away from its edges.
        var w = 300;
        var h = 200;
        var x = target.Bounds.Left + (target.Bounds.Width - w) / 2;
        var y = target.Bounds.Top + (target.Bounds.Height - h) / 2;

        sb.AppendLine($"Probe display : {target.FriendlyName} ({(target.IsPrimary ? "PRIMARY" : "secondary")})");
        sb.AppendLine($"Probe rect    : ({x},{y}) {w}x{h}");
        sb.AppendLine();

        // Class choice is load-bearing and got this spike wrong twice.
        //
        // "Static" was the obvious pick, being a predefined class needing no registration.
        // But STATIC's window procedure returns HTTRANSPARENT from WM_NCHITTEST, so
        // WindowFromPoint skips it no matter what ex-styles it carries — every row came
        // back "click-through YES", including the baseline, which is impossible.
        //
        // "Button" is also predefined but hit-tests normally (HTCLIENT), so the baseline
        // can fail as a control must for the measurement to mean anything.
        var results = new List<(string Label, uint ExStyle)>
        {
            ("baseline: TOPMOST|NOACTIVATE",
                (uint)(Win32.WS_EX_TOPMOST | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW)),

            ("LAYERED|TRANSPARENT (today's click-through)",
                (uint)(Win32.WS_EX_TOPMOST | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW
                       | Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT)),

            ("NOREDIRECTIONBITMAP alone",
                (uint)(Win32.WS_EX_TOPMOST | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW
                       | Win32.WS_EX_NOREDIRECTIONBITMAP)),

            // The combination the whole renderer plan rests on.
            ("NOREDIRECTIONBITMAP|LAYERED|TRANSPARENT",
                (uint)(Win32.WS_EX_TOPMOST | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW
                       | Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT)),
        };

        var centre = new POINT(x + w / 2, y + h / 2);
        var beneath = DescribeWindowAt(centre);
        sb.AppendLine($"Window at probe centre before any probe: {beneath}");
        sb.AppendLine();

        foreach (var (label, exStyle) in results)
        {
            sb.AppendLine($"  {label}");
            var hwnd = NativeMethods.CreateWindowEx(
                exStyle, "Button", "CutoutSpike",
                (uint)(Win32.WS_POPUP | Win32.WS_VISIBLE),
                x, y, w, h, 0, 0, 0, 0);

            if (hwnd == 0)
            {
                var err = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
                sb.AppendLine($"    CreateWindowEx FAILED, win32 error {err}");
                sb.AppendLine();
                continue;
            }

            try
            {
                // A layered window is invisible until it is given content or an alpha.
                if ((exStyle & (uint)Win32.WS_EX_LAYERED) != 0)
                    NativeMethods.SetLayeredWindowAttributes(hwnd, 0, 200, 0x00000002 /* LWA_ALPHA */);

                NativeMethods.ShowWindow(hwnd, SW_SHOWNOACTIVATE);
                NativeMethods.SetWindowPos(hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0,
                    Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
                NativeMethods.UpdateWindow(hwnd);

                // A window is not fully realised until its messages have been pumped.
                // Without this the first run of this spike reported the *baseline* as
                // click-through, which is impossible and exposed the test as invalid.
                PumpFor(TimeSpan.FromMilliseconds(350));

                var applied = (uint)NativeMethods.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE);
                var visible = NativeMethods.IsWindowVisible(hwnd);
                var hit = NativeMethods.WindowFromPoint(centre);
                var isOurs = hit == hwnd;

                sb.AppendLine($"    created            : yes (hwnd 0x{hwnd:X})");
                sb.AppendLine($"    visible            : {visible}");
                sb.AppendLine($"    ex-style requested : 0x{exStyle:X8}");
                sb.AppendLine($"    ex-style applied   : 0x{applied:X8}" +
                              (applied == exStyle ? "  (identical)" : "  <-- DIFFERS"));
                sb.AppendLine($"    hit test at centre : {(isOurs ? "the probe window" : DescribeWindowAt(centre))}");
                sb.AppendLine($"    click-through      : {(isOurs ? "NO - it swallows clicks" : "YES - clicks pass through")}");
            }
            finally
            {
                NativeMethods.DestroyWindow(hwnd);
                Thread.Sleep(80);
            }

            sb.AppendLine();
        }

        sb.AppendLine("Reading this: the fourth row is the one the renderer plan depends on.");
        sb.AppendLine("If it reports click-through YES and an identical applied ex-style, then");
        sb.AppendLine("WS_EX_TRANSPARENT and WS_EX_NOREDIRECTIONBITMAP compose, and the A4");
        sb.AppendLine("click-through state machine can be built on a composition-hosted window.");
        return sb.ToString();
    }

    /// <summary>Runs a message pump for a fixed period so probe windows fully realise.</summary>
    private static void PumpFor(TimeSpan duration)
    {
        var deadline = DateTime.UtcNow + duration;
        while (DateTime.UtcNow < deadline)
        {
            while (NativeMethods.PeekMessage(out var msg, 0, 0, 0, 1 /* PM_REMOVE */))
                NativeMethods.DispatchMessage(in msg);
            Thread.Sleep(10);
        }
    }

    private static string DescribeWindowAt(POINT point)
    {
        var hwnd = NativeMethods.WindowFromPoint(point);
        if (hwnd == 0) return "<none>";

        var buffer = new char[256];
        var length = NativeMethods.GetClassName(hwnd, buffer, buffer.Length);
        var className = length > 0 ? new string(buffer, 0, length) : "?";
        return $"0x{hwnd:X} class '{className}'";
    }
}
