using System.Text;
using System.Text.Json;

namespace Cutout.Widgets;

/// <summary>
/// Builds the shell document: the page that lays widgets out and frames each one.
///
/// Every widget lives in its own iframe on its own origin. That is what makes them
/// mutually untrusted rather than merely individually sandboxed — same-origin policy
/// keeps one widget out of another's DOM and JS, and because site isolation is on by
/// default, distinct origins also land in separate renderer processes. Cross-widget
/// process isolation for free, without paying ~100 MB per widget for separate WebView2
/// environments.
///
/// The shell has its own origin and its own, looser policy: it must be allowed to frame
/// widget origins, which the widgets' own policy forbids for themselves.
/// </summary>
public static class WidgetShell
{
    public const string ShellHost = "cutout-shell.invalid";
    public const string ShellOrigin = $"https://{ShellHost}";

    /// <summary>
    /// The shell may frame exactly the origins currently placed on it, and nothing else.
    /// It still cannot reach the network: <c>connect-src 'none'</c> applies here too.
    ///
    /// An explicit list rather than a <c>*.invalid</c> wildcard: it is tighter, and the
    /// wildcard's matching behaviour against these synthetic hosts is not worth relying on.
    /// </summary>
    public static string BuildShellCsp(IEnumerable<string> frameOrigins)
    {
        var frames = string.Join(' ', frameOrigins.Distinct(StringComparer.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(frames)) frames = "'none'";

        return "default-src 'none'; " +
               "script-src 'self'; " +
               "style-src 'self' 'unsafe-inline'; " +
               "img-src 'self' data:; " +
               "connect-src 'none'; " +
               $"frame-src {frames}; " +
               "object-src 'none'; " +
               "base-uri 'none'; " +
               "form-action 'none'";
    }

    public sealed record Placement(WidgetInstanceBinding Binding, int Order)
    {
        public string InstanceId => Binding.InstanceId;
    }

    public static string BuildDocument(
        IReadOnlyList<Placement> placements,
        bool horizontal)
    {
        var sb = new StringBuilder();

        // Bootstrap and shell.js go in <head>, ahead of the iframes, so the relay's
        // message listener exists before any frame can post to it.
        sb.Append("<!doctype html><html><head><meta charset=\"utf-8\">");
        // Property names spelled out explicitly. An anonymous object serialises
        // PascalCase by default, so `new { p.InstanceId, ... }` produced "InstanceId"
        // while the script read "instanceId" — the lookup silently returned undefined and
        // every widget message was dropped at a bare `return` with nothing logged.
        // No theme here. It used to be embedded and shell.js never read it — a widget frame
        // is cross-origin and cannot inherit the shell's CSS variables anyway, so the theme
        // has to arrive as a message on the 'theme' channel like every other push. The host
        // sends one as soon as the renderer is ready. Leaving the dead field in the
        // bootstrap would just be a second place that looks like it delivers the theme.
        sb.Append("<script id=\"bootstrap\" type=\"application/json\">")
          .Append(JsonSerializer.Serialize(new
          {
              placements = placements.Select(p => new
              {
                  instanceId = p.InstanceId,
                  origin = p.Binding.Origin
              })
          }))
          .Append("</script>");
        sb.Append("<script src=\"shell.js\"></script>");

        sb.Append("""
            <style>
              html,body { margin:0; height:100%; background:transparent; overflow:hidden; }
              #track { display:flex; height:100%; box-sizing:border-box; padding:8px; gap:8px; }
              #track.h { flex-direction:row; }
              #track.v { flex-direction:column; }
              .cell { flex:1 1 0; min-width:0; min-height:0; position:relative; }
              .cell > iframe { position:absolute; inset:0; width:100%; height:100%;
                               border:0; background:transparent; overflow:hidden;
                               scrollbar-width:none; }
            </style></head><body>
            """);

        sb.Append("<div id=\"track\" class=\"").Append(horizontal ? "h" : "v").Append("\">");

        foreach (var p in placements)
        {
            sb.Append("<div class=\"cell\" data-instance=\"")
              .Append(System.Net.WebUtility.HtmlEncode(p.InstanceId))
              .Append("\">");

            // allow-same-origin is required, not a weakening.
            //
            // Without it the frame gets an opaque origin, and 'self' in the widget's own
            // CSP then matches nothing — so its scripts and stylesheets are refused and
            // the widget renders as an empty grey box. The isolation here comes from each
            // widget having a *distinct* origin, which keeps it cross-origin to the shell
            // and to every other widget regardless of this attribute. allow-scripts plus
            // allow-same-origin is only dangerous when the frame shares the parent's
            // origin, which by construction it never does.
            sb.Append("<iframe src=\"")
              .Append(System.Net.WebUtility.HtmlEncode(p.Binding.EntryUrl))
              .Append("\" referrerpolicy=\"no-referrer\"></iframe>");

            sb.Append("</div>");
        }

        sb.Append("</div></body></html>");

        return sb.ToString();
    }

    /// <summary>
    /// The shell's script. It relays host messages down to the right widget frame and
    /// widget messages up to the host, stamping the sender's instance id from the frame
    /// it actually arrived from rather than from anything the message claims.
    /// </summary>
    public const string ShellScript = """
        (() => {
          const boot = JSON.parse(document.getElementById('bootstrap').textContent);

          // Cells are resolved lazily, not captured at load.
          //
          // This script runs in <head>, before the iframes exist, because the message
          // listener must be attached before any frame can post. Capturing the cell list
          // eagerly here would capture an empty list; running the whole script after the
          // frames instead loses every message a widget sends while booting, which is
          // exactly what happened — no relay hits at all, and no way to tell from the
          // host side that anything had been dropped.
          const getCells = () => [...document.querySelectorAll('.cell')];

          const frameFor = (instanceId) => {
            const cell = getCells().find(c => c.dataset.instance === instanceId);
            return cell ? cell.querySelector('iframe') : null;
          };

          // Host -> widget. The host addresses a specific instance; the shell finds its
          // frame and posts to that frame's origin only.
          window.__cutoutToWidget = (instanceId, payload) => {
            const frame = frameFor(instanceId);
            const entry = boot.placements.find(p => p.instanceId === instanceId);
            if (!frame || !entry) return;
            frame.contentWindow.postMessage({ __cutout: true, payload }, entry.origin);
          };

          // Widget -> host. The sender is identified by matching event.source against the
          // known frames, never by trusting an id inside the message.
          window.addEventListener('message', (e) => {

            const cell = getCells().find(c => c.querySelector('iframe').contentWindow === e.source);
            if (!cell) {
              window.chrome.webview.postMessage({
                kind: 'relayMiss', reason: 'unknown source', origin: e.origin });
              return;
            }
            const entry = boot.placements.find(p => p.instanceId === cell.dataset.instance);
            if (!entry) return;
            if (e.origin !== entry.origin) {
              window.chrome.webview.postMessage({
                kind: 'relayMiss', reason: 'origin mismatch',
                origin: e.origin, expected: entry.origin });
              return;
            }

            window.chrome.webview.postMessage({
              kind: 'fromWidget',
              instanceId: cell.dataset.instance,
              message: e.data
            });
          });

          // Report each cell's rect so the host can clamp interactive regions and anchor
          // popovers against real geometry rather than assumptions.
          const reportCells = () => {
            const rects = getCells().map(c => {
              const r = c.getBoundingClientRect();
              return { instanceId: c.dataset.instance, x: r.x, y: r.y, width: r.width, height: r.height };
            });
            if (rects.length) window.chrome.webview.postMessage({ kind: 'cellLayout', rects });
          };

          // DOM-dependent work waits for the document; the listener above does not.
          const start = () => {
            const track = document.getElementById('track');
            if (track) new ResizeObserver(reportCells).observe(track);
            reportCells();
          };

          if (document.readyState === 'loading')
            document.addEventListener('DOMContentLoaded', start);
          else
            start();
        })();
        """;

    /// <summary>
    /// Injected into each widget frame. Bridges the widget's <c>cutout.*</c> calls to the
    /// shell via postMessage, since a sandboxed cross-origin frame has no direct access to
    /// <c>chrome.webview</c>.
    /// </summary>
    public static string BuildWidgetFrameScript(string instanceId, string settingsJson) => $$"""
        (() => {
          // Enforced by the host, not left to the widget author. A scrollbar inside a
          // panel is always wrong, and transparency does not inherit into a frame, so a
          // widget that styles only <body> would otherwise sit on an opaque canvas.
          const enforce = () => {
            const s = document.createElement('style');
            s.textContent =
              'html,body{background:transparent !important;overflow:hidden !important;' +
              'scrollbar-width:none !important;}' +
              '::-webkit-scrollbar{display:none !important;}';
            (document.head || document.documentElement).appendChild(s);
          };
          if (document.head) enforce();
          else document.addEventListener('DOMContentLoaded', enforce);

          const post = (m) => parent.postMessage(m, '*');
          const data = [], stale = [], settings = [], theme = [], gesture = [];

          // The most recent gesture token the host offered, and the only way an action
          // can be invoked. It is single-use and short-lived; a widget cannot mint one.
          let pendingToken = null;

          window.cutout = {
            instanceId: {{JsonSerializer.Serialize(instanceId)}},
            settings: {{settingsJson}},
            onData: (cb) => data.push(cb),
            onStale: (cb) => stale.push(cb),
            onSettingsChange: (cb) => settings.push(cb),
            onThemeChange: (cb) => theme.push(cb),
            reportLayout: (rects) => post({ kind: 'reportLayout', rects }),

            // Fires when the user actually clicks this widget. Callers get the token
            // implicitly; passing one explicitly is supported but unnecessary.
            onGesture: (cb) => gesture.push(cb),

            invokeAction: (actionId, token) =>
              post({ kind: 'invokeAction', actionId, token: token ?? pendingToken }),

            log: (...a) => post({ kind: 'log', text: a.map(String).join(' ') })
          };

          window.addEventListener('message', (e) => {
            const p = e.data && e.data.__cutout ? e.data.payload : null;
            if (!p) return;

            if (p.channel === 'gesture') pendingToken = p.value.token;

            const list = { data, stale, settings, theme, gesture }[p.channel];
            if (!list) return;
            for (const cb of list) { try { cb(p.value); } catch (err) { window.cutout.log('handler error: ' + err); } }
          });
        })();
        """;
}
