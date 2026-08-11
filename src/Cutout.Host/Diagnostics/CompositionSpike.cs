using System.Windows.Threading;
using Cutout.Interop;
using Cutout.Shell;

namespace Cutout.Diagnostics;

/// <summary>
/// Phase A1 proper: does a WebView2 page composited into a DirectComposition visual on a
/// <c>WS_EX_NOREDIRECTIONBITMAP</c> window actually let the desktop show through?
///
/// The earlier <see cref="TransparencySpike"/> answered only the input half — that
/// <c>WS_EX_TRANSPARENT</c> composes with <c>WS_EX_NOREDIRECTIONBITMAP</c>. This answers
/// the rendering half, which is the assumption the whole renderer plan rests on and the
/// one ADR 0003 could not settle from documentation.
///
/// The window uses the predefined BUTTON class deliberately. A button paints itself
/// through GDI, and with no redirection surface that painting has nowhere to go — so if
/// anything appears at all, it came from the composition visual and nothing else.
/// </summary>
public static class CompositionSpike
{
    private const int SW_SHOWNOACTIVATE = 4;

    /// <summary>Transparent background, one opaque card, one translucent panel.</summary>
    private const string TestPage = """
        <!doctype html><html><head><meta charset="utf-8"><style>
          html,body { margin:0; height:100%; background:transparent; overflow:hidden;
                      font-family:'Segoe UI',sans-serif; }
          .card { position:absolute; left:24px; top:24px; width:260px; height:120px;
                  background:#0B0E14; border:1px solid #4C9AFF; border-radius:12px;
                  color:#E8EDF5; padding:16px; box-sizing:border-box; }
          .big  { font-size:34px; font-weight:200; }
          .dim  { font-size:12px; color:#7C8698; }
          .ghost{ position:absolute; right:24px; top:24px; width:150px; height:120px;
                  background:rgba(76,154,255,0.35); border-radius:12px; }
        </style></head><body>
          <div class="card"><div class="dim">COMPOSITION SPIKE</div>
            <div class="big">62.5 &deg;C</div>
            <div class="dim">opaque card over a transparent page</div></div>
          <div class="ghost"></div>
        </body></html>
        """;

    public static async Task<string> RunAsync()
    {
        var log = new System.Text.StringBuilder();
        void Say(string s) { log.AppendLine(s); Console.Out.WriteLine(s); Console.Out.Flush(); }

        Say("");
        Say("Composition host spike (A1)");
        Say("===========================");

        var monitors = MonitorResolver.Enumerate();
        var target = monitors.FirstOrDefault(m => !m.IsPrimary) ?? monitors.FirstOrDefault();
        if (target is null) return "No displays.";

        const int w = 460, h = 200;
        var x = target.Bounds.Left + (target.Bounds.Width - w) / 2;
        var y = target.Bounds.Top + 260;

        Say($"Display : {target.FriendlyName} ({(target.IsPrimary ? "PRIMARY" : "secondary")}) " +
            $"scale {target.Scale:P0}");
        Say($"Window  : ({x},{y}) {w}x{h}");
        Say("");

        var exStyle = (uint)(Win32.WS_EX_NOREDIRECTIONBITMAP | Win32.WS_EX_TOPMOST
                             | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW);

        var hwnd = NativeMethods.CreateWindowEx(
            exStyle, "Button", "CutoutCompositionSpike",
            (uint)(Win32.WS_POPUP | Win32.WS_VISIBLE),
            x, y, w, h, 0, 0, 0, 0);

        if (hwnd == 0)
        {
            Say($"CreateWindowEx failed: {Marshal.GetLastPInvokeError()}");
            return log.ToString();
        }

        var host = new CompositionWebHost(
            hwnd, Path.Combine(App.AppDataDirectory, "webview-spike"));

        try
        {
            NativeMethods.ShowWindow(hwnd, SW_SHOWNOACTIVATE);
            NativeMethods.SetWindowPos(hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0,
                Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);

            // Physical pixels: the controller's Bounds are device pixels, not DIPs.
            var pw = (int)Math.Round(w * target.Scale);
            var ph = (int)Math.Round(h * target.Scale);

            Say("Initialising composition host...");
            if (!await host.InitialiseAsync(pw, ph))
            {
                Say("RESULT: composition host FAILED to initialise. See the log for the reason.");
                return log.ToString();
            }

            Say($"  runtime      : ok");
            Say($"  root visual  : bound to RootVisualTarget");
            Say($"  background   : argb(0,0,0,0)");

            var navigated = new TaskCompletionSource<bool>();
            host.WebView!.NavigationCompleted += (_, e) => navigated.TrySetResult(e.IsSuccess);
            host.WebView.NavigateToString(TestPage);

            var ok = await navigated.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Say($"  navigation   : {(ok ? "completed" : "FAILED")}");

            // Let the compositor present a few frames before sampling.
            await Task.Delay(1200);

            var shot = ScreenCapture.Capture(x, y, w, h);
            var path = Path.Combine(App.AppDataDirectory, "composition-spike.png");
            shot.Save(path, System.Drawing.Imaging.ImageFormat.Png);

            // The decisive measurement. Sample a point inside the card (must be the card's
            // opaque colour) and a point in open space (must be whatever was already on the
            // desktop). If the page rendered but the background is opaque black, the second
            // sample gives it away.
            var cardPixel = shot.GetPixel((int)(60 * 1), (int)(70 * 1));
            var emptyPixel = shot.GetPixel(w / 2, h - 20);

            Say("");
            Say($"  pixel inside card  : {Describe(cardPixel)}");
            Say($"  pixel in open area : {Describe(emptyPixel)}");
            Say("");
            Say($"  screenshot: {path}");

            var cardLooksRight = Math.Abs(cardPixel.R - 0x0B) < 26
                                 && Math.Abs(cardPixel.G - 0x0E) < 26
                                 && Math.Abs(cardPixel.B - 0x14) < 26;

            Say(cardLooksRight
                ? "RESULT: the page rendered through the composition visual."
                : "RESULT: the card did not render as expected - inspect the screenshot.");
            Say("The open-area pixel shows whatever is behind the window. If it is not");
            Say("solid black, the desktop is visible through the page and alpha works.");
        }
        catch (Exception ex)
        {
            Say($"Spike threw: {ex.Message}");
        }
        finally
        {
            await host.DisposeAsync();
            NativeMethods.DestroyWindow(hwnd);
        }

        return log.ToString();
    }

    private static string Describe(System.Drawing.Color c) =>
        $"#{c.R:X2}{c.G:X2}{c.B:X2}" + (c.R == 0 && c.G == 0 && c.B == 0 ? "  (solid black)" : "");
}

file static class Marshal
{
    public static int GetLastPInvokeError() => System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
}

/// <summary>Screen capture for spikes. Kept here so diagnostics own their own tooling.</summary>
internal static class ScreenCapture
{
    public static System.Drawing.Bitmap Capture(int x, int y, int width, int height)
    {
        var bmp = new System.Drawing.Bitmap(width, height);
        using var g = System.Drawing.Graphics.FromImage(bmp);
        g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(width, height));
        return bmp;
    }
}
