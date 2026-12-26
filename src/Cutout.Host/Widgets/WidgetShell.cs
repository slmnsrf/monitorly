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
    /// Config is hand-editable, so an unrecognised alignment falls back rather than
    /// emitting a class nothing styles and silently losing the layout.
    /// </summary>
    private static string NormaliseAlign(string? align) => align?.ToLowerInvariant() switch
    {
        "center" or "centre" => "center",
        "end" => "end",
        "stretch" => "stretch",
        _ => "start"
    };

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

    /// <summary>
    /// One cell on the band: which widget fills it, and how much of the band it gets.
    /// </summary>
    /// <param name="Percent">
    /// Share of the band's long axis. Null takes an equal cut of whatever the sized cells
    /// left over, which is what every panel did before layouts existed.
    /// </param>
    /// <param name="Framed">
    /// Whether the cell draws its own outline and background. A cell without one is content
    /// cut out of the band rather than content sitting in a box, so it is allowed to paint
    /// over the gutter around it — see the <c>bare</c> rule in the stylesheet.
    /// </param>
    public sealed record Placement(
        WidgetInstanceBinding Binding, int Order, double? Percent = null, bool Framed = true)
    {
        public string InstanceId => Binding.InstanceId;
    }

    /// <summary>Space between cells, in CSS pixels. Written into the track's own style.</summary>
    private const double GapPx = 8;

    private static readonly System.Globalization.CultureInfo Invariant =
        System.Globalization.CultureInfo.InvariantCulture;

    public static string BuildDocument(
        IReadOnlyList<Placement> placements,
        bool horizontal,
        string align = "start")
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
              /* Nothing here is a document. Without the last rule a drag that starts between
                 two cells selects them like words, and the browser lays its selection grey over
                 every one of them until something else is selected, which nothing ever is. */
              html,body { margin:0; height:100%; background:transparent; overflow:hidden;
                          user-select:none; }
              /* The gap is set inline from GapPx rather than here, because each cell's
                 basis has to subtract its share of it and the two must be the same number. */
              #track { display:flex; height:100%; box-sizing:border-box; padding:8px; }
              #track.h { flex-direction:row; }
              #track.v { flex-direction:column; }
              /* Where cells sit when their shares leave slack. */
              #track.a-start   { justify-content:flex-start; }
              #track.a-center  { justify-content:center; }
              #track.a-end     { justify-content:flex-end; }
              #track.a-stretch { justify-content:flex-start; }
              /* z-index so a bleeding cell below can be put underneath its neighbours. */
              .cell { flex:1 1 0; min-width:0; min-height:0; position:relative; z-index:1; }
              /* A sized cell holds its share instead of taking an equal cut. The basis is
                 set inline per cell; growing is off so a short row stays short.

                 Shrinking is left on. Shares are hand-editable and adding up past a
                 hundred is easy to do, and with shrinking off the overflow ran off the end
                 of the band and was clipped by the body — so the cell you were editing
                 vanished rather than got tighter. Flexbox shrinks in proportion to each
                 basis, which is the same layout scaled down. */
              #track:not(.a-stretch) .cell.sized { flex-grow:0; }
              .cell > iframe { position:absolute; inset:0; width:100%; height:100%;
                               border:0; background:transparent; overflow:hidden;
                               scrollbar-width:none; }

              /* A cell with no frame paints into the gutter around it.

                 The track keeps 8px of padding and 8px between cells so framed tiles have
                 somewhere to breathe, and that is right for a tile — but an unframed cell
                 is content cut out of the band, and content that stops 8px short of the
                 band's edge has a visible seam exactly where it should have none. An
                 ambient animation showed it worst: a rectangle of moving light with a hard
                 border of nothing around it.

                 The iframe overflows its cell; the cell's own box is untouched, so none of
                 the share arithmetic above changes. Widgets that bleed are expected to fade
                 their own edges (see the ambient animation's mask) — without that this
                 would move the seam rather than remove it. Underneath its neighbours, so
                 that an unframed cell reaching sideways can never draw over a framed one. */
              .cell.bare { overflow:visible; z-index:0; }
              .cell.bare > iframe { inset:-8px; width:calc(100% + 16px); height:calc(100% + 16px); }
            </style></head><body>
            """);

        sb.Append("<div id=\"track\" style=\"gap:")
          .Append(GapPx.ToString("0.##", Invariant))
          .Append("px\" class=\"")
          .Append(horizontal ? "h" : "v")
          .Append(" a-").Append(NormaliseAlign(align))
          .Append("\">");

        foreach (var p in placements)
        {
            sb.Append("<div class=\"cell");
            if (p.Percent is not null) sb.Append(" sized");
            if (!p.Framed) sb.Append(" bare");
            sb.Append("\" data-instance=\"")
              .Append(System.Net.WebUtility.HtmlEncode(p.InstanceId))
              .Append('"');

            if (p.Percent is { } share)
            {
                // Clamped because config is hand-editable and a negative or absurd
                // percentage would otherwise collapse or overflow the whole row.
                var clamped = Math.Clamp(share, 1, 100);

                // Each cell pays for its part of the gaps between them.
                //
                // Gaps are added to the total by flexbox, not taken out of it, so five
                // cells at twenty percent asked for the whole track *plus* four gaps and
                // overran the band by thirty-two pixels. Deducting each cell's share of
                // the gap total makes a hundred mean the whole band, which is what the
                // settings window promises and what "distribute evenly" writes.
                var owed = clamped / 100 * GapPx * Math.Max(0, placements.Count - 1);

                sb.Append(" style=\"flex-basis:calc(")
                  .Append(clamped.ToString("0.###", Invariant))
                  .Append("% - ")
                  .Append(owed.ToString("0.##", Invariant))
                  .Append("px)\"");
            }

            sb.Append('>');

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
          //
          // The frame's rect, not the cell's. A widget reports its interactive rects in its
          // own document's coordinates, and that document's origin is the frame's top-left
          // — which for an unframed cell is eight pixels outside the cell, because the frame
          // bleeds into the gutter. Measuring the cell would put every click region on those
          // cells eight pixels out in both axes, and clip the same amount off the far edge
          // when the host clamps. Media cells are unframed and clickable, so this is not a
          // hypothetical. For a framed cell the two rects are identical.
          const reportCells = () => {
            const rects = getCells().map(c => {
              const r = (c.querySelector('iframe') || c).getBoundingClientRect();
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
    /// How often the band draws. Nothing on it moves fast enough to need more, and it is on
    /// screen all day, so every frame past this one is paid for and not seen.
    /// </summary>
    public const int FramesPerSecond = 30;

    /// <summary>
    /// Holds a widget frame to <see cref="FramesPerSecond"/>.
    ///
    /// Composition-hosted WebView2 ticks at the primary display's refresh rate, not at the
    /// rate of the monitor the band is on. Beside a 360 Hz main screen the band drew 360
    /// frames a second onto a 75 Hz one and held 1.2 CPU cores doing it (measured). There is
    /// no browser setting for this, so the frame is paced from inside.
    ///
    /// Two things drive frames and both have to be covered, because one animation left at
    /// the display's rate makes the whole band composite at that rate:
    ///
    /// Scripted animation goes through <c>requestAnimationFrame</c>, which is replaced.
    ///
    /// Stylesheet animations and transitions have no such call to replace, so they are
    /// paused and moved along by hand. A CSS <c>animation-play-state</c> stops applying to an
    /// animation once script has paused it, which is why it is read back here: the weather
    /// cell uses it to hold still when its data is stale.
    ///
    /// Host-enforced like the background and border rules below, so it holds for a
    /// third-party widget that never loads the kit.
    /// </summary>
    private static readonly string FramePacerScript = $$"""
        (() => {
          // This script reaches a frame by two routes. A paced clock pacing a paced clock
          // would halve the rate.
          if (window.__cutoutPaced) return;
          Object.defineProperty(window, '__cutoutPaced', { value: true });

          const INTERVAL = 1000 / {{FramesPerSecond}};

          // A timer that fires a hair after a refresh waits for the whole next one, which on
          // a 60 Hz display turns 30 frames a second into 20. Aiming early avoids it.
          const EARLY = 4;

          // Every cell keeps the same beat, counted on the wall clock because each runs in a
          // process of its own. Six cells drawing thirty times a second at six different
          // moments have the band composited a hundred and eighty times.
          const beat = (t) => {
            const origin = performance.timeOrigin;
            return Math.ceil((t + origin) / INTERVAL) * INTERVAL - origin;
          };

          const nativeFrame = window.requestAnimationFrame.bind(window);
          let queued = new Map(), running = new Map();
          let nextId = 1, last = 0, timer = null, armed = false;

          window.requestAnimationFrame = (cb) => {
            queued.set(nextId, cb);
            arm();
            return nextId++;
          };
          window.cancelAnimationFrame = (id) => { queued.delete(id); running.delete(id); };

          const arm = () => {
            if (armed) return;
            armed = true;
            clearTimeout(timer);
            const now = performance.now();
            const wait = beat(Math.max(now, last + INTERVAL / 2)) - EARLY - now;
            if (wait > 1) timer = setTimeout(() => nativeFrame(tick), wait);
            else nativeFrame(tick);
          };

          const tick = (now) => {
            armed = false;

            // Capped, so a band that was hidden picks up where it left off, not mid-leap.
            const elapsed = Math.min(100, now - last);
            last = now;

            running = queued;
            queued = new Map();
            for (const [id, cb] of running) {
              if (!running.has(id)) continue;
              try { cb(now); } catch (err) { window.cutout.log('frame error: ' + err); }
            }

            const state = advance(elapsed);
            if (state === 'moving' || queued.size) arm();
            // Nothing announces a held animation being released, so look now and then.
            else if (state === 'held') timer = setTimeout(arm, 500);
          };

          const taken = new WeakSet();

          const heldByStylesheet = (animation) => {
            if (!animation.animationName) return false;
            const style = getComputedStyle(animation.effect.target, animation.effect.pseudoElement);
            const states = style.animationPlayState.split(', ');
            const at = style.animationName.split(', ').indexOf(animation.animationName);
            return states[Math.max(0, at) % states.length] === 'paused';
          };

          const advance = (elapsed) => {
            let state = 'still';
            for (const animation of document.getAnimations()) {
              if (!animation.effect) continue;

              if (animation.playState === 'running') {
                const from = animation.currentTime ?? 0;
                animation.pause();
                animation.currentTime = from;
                taken.add(animation);
                // Moved on from the next frame. The time since the last one is not this
                // animation's if the frame was idle until it started.
                state = 'moving';
                continue;
              }
              if (animation.playState !== 'paused') continue;

              if (heldByStylesheet(animation)) {
                if (state === 'still') state = 'held';
                continue;
              }
              // Paused by the widget itself, which is the widget's business.
              if (!taken.has(animation)) continue;

              const next = animation.currentTime + elapsed * animation.playbackRate;
              if (next >= animation.effect.getComputedTiming().endTime) {
                taken.delete(animation);
                animation.finish();
              } else {
                animation.currentTime = next;
              }
              // After a finish as well: its end event is delivered with the next frame, and
              // a frame with nothing left to draw never comes by itself.
              state = 'moving';
            }
            return state;
          };

          for (const started of ['animationstart', 'transitionrun'])
            document.addEventListener(started, arm, true);
        })();
        """;

    /// <summary>
    /// Injected into each widget frame. Bridges the widget's <c>cutout.*</c> calls to the
    /// shell via postMessage, since a sandboxed cross-origin frame has no direct access to
    /// <c>chrome.webview</c>.
    /// </summary>
    public static string BuildWidgetFrameScript(string instanceId, string settingsJson) => $$"""
        {{FramePacerScript}}
        (() => {
          const config = {{settingsJson}};

          // Enforced by the host, not left to the widget author. A scrollbar inside a
          // panel is always wrong, and transparency does not inherit into a frame, so a
          // widget that styles only <body> would otherwise sit on an opaque canvas.
          //
          // The border rule is here rather than in the kit for the same reason: it has to
          // hold for a third-party widget that never loads the kit, and "this cell has no
          // frame" is a property of the layout that a widget gets no say in.
          let sheet = null;

          const enforce = () => {
            if (!sheet) {
              sheet = document.createElement('style');
              (document.head || document.documentElement).appendChild(sheet);
            }
            sheet.textContent =
              'html,body{background:transparent !important;overflow:hidden !important;' +
              'scrollbar-width:none !important;user-select:none !important;}' +
              '::-webkit-scrollbar{display:none !important;}' +
              (config.border === false
                ? '.card{border-color:transparent !important;background:transparent !important;}'
                : '');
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
            settings: config,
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

            // The frame's own rules are derived from settings, so they have to be redrawn
            // when settings change — turning a cell's border off in the settings window
            // otherwise did nothing until the panel was rebuilt.
            if (p.channel === 'settings' && p.value) { config.border = p.value.border; enforce(); }

            const list = { data, stale, settings, theme, gesture }[p.channel];
            if (!list) return;
            for (const cb of list) { try { cb(p.value); } catch (err) { window.cutout.log('handler error: ' + err); } }
          });
        })();
        """;
}
