using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using Cutout.Diagnostics;

namespace Cutout.Widgets;

/// <summary>A rect a widget reported, already clamped to its own cell.</summary>
public sealed record WidgetRect(string InstanceId, double X, double Y, double Width, double Height);

/// <summary>
/// One widget's complete set of interactive rects.
///
/// The instance id travels with the list rather than being inferred from the rects, so an
/// <b>empty</b> report still identifies who sent it. Without that, a widget could add
/// interactive regions but never remove them: a report with no rects grouped to nothing and
/// left the previous ones in place, so a button that disappeared went on capturing clicks.
/// </summary>
public sealed record WidgetLayoutReport(string InstanceId, IReadOnlyList<WidgetRect> Rects);

/// <summary>
/// The host side of the widget bridge: what a widget may say, and what the host does
/// about it.
///
/// The design rule that makes untrusted widgets safe is that <b>the widget never sends a
/// command</b>. It sends an action <i>id</i> plus a single-use token the host minted in
/// response to a real click the host itself injected. The host then looks that id up in
/// the <i>user's config</i> and runs whatever the user bound there.
///
/// This closes a hole that provenance checks alone leave open. Restricting a widget to
/// "actions the user bound" is necessary but not sufficient: without a gesture proof, a
/// widget could fire a bound `deploy` command from a setInterval, unattended and forever.
/// A token that only exists as a consequence of a host-injected click makes that
/// impossible by construction.
/// </summary>
public sealed class WidgetBridge
{
    private readonly Dictionary<string, PendingGesture> _tokens = new(StringComparer.Ordinal);
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromSeconds(10);

    private sealed record PendingGesture(string InstanceId, DateTime IssuedAt);

    /// <summary>Raised when a widget legitimately requests one of its declared actions.</summary>
    public event EventHandler<WidgetActionRequest>? ActionRequested;

    /// <summary>Raised when a widget reports its interactive rects, already clamped.</summary>
    public event EventHandler<WidgetLayoutReport>? LayoutReported;

    /// <summary>
    /// Mints a token for a click the host injected at a known point over a known widget.
    /// Cryptographically random rather than sequential: a guessable token would let a
    /// widget forge a gesture it never received.
    /// </summary>
    public string IssueGestureToken(string instanceId)
    {
        Prune();
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        _tokens[token] = new PendingGesture(instanceId, DateTime.UtcNow);
        return token;
    }

    private void Prune()
    {
        var cutoff = DateTime.UtcNow - TokenLifetime;
        foreach (var stale in _tokens.Where(kv => kv.Value.IssuedAt < cutoff).Select(kv => kv.Key).ToList())
            _tokens.Remove(stale);
    }

    /// <summary>
    /// Handles one message from a widget. <paramref name="instanceId"/> is the instance
    /// the host knows sent it, never something the message claims.
    /// </summary>
    public void HandleMessage(InstalledWidget widget, string instanceId, string json, Rect cellBounds)
    {
        BridgeMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<BridgeMessage>(json, WidgetManifest.JsonOptions);
        }
        catch (JsonException ex)
        {
            Log.Debug($"Widget '{instanceId}' sent malformed JSON: {ex.Message}");
            return;
        }

        if (message?.Kind is null) return;

        switch (message.Kind)
        {
            case "reportLayout":
                HandleLayout(widget, instanceId, message, cellBounds);
                break;

            case "invokeAction":
                HandleAction(widget, instanceId, message);
                break;

            case "log":
                // Widgets get a console that reaches somewhere useful, but it is theirs,
                // clearly attributed, and length-capped.
                var text = message.Text ?? "";
                Log.Debug($"[widget {instanceId}] {(text.Length > 500 ? text[..500] + "..." : text)}");
                break;

            default:
                Log.Debug($"Widget '{instanceId}' sent unknown message kind '{message.Kind}'.");
                break;
        }
    }

    private void HandleLayout(InstalledWidget widget, string instanceId, BridgeMessage message, Rect cell)
    {
        if (!widget.GrantedCapabilities.Contains(WidgetCapabilities.Interactive))
        {
            Log.Debug($"Widget '{instanceId}' reported layout without the interactive capability; ignored.");
            return;
        }

        // A missing array and an empty one both mean "I have no interactive regions".
        // Treating null as "ignore this message" would make cutout.reportLayout() -- the
        // obvious way to say a widget is no longer clickable -- do nothing at all.
        var reported = message.Rects ?? [];

        var clamped = new List<WidgetRect>(reported.Count);
        foreach (var r in reported)
        {
            // Clamp to the widget's own cell. Unclamped, a widget could claim the whole
            // band -- making a strip of desktop permanently unclickable -- or overlay an
            // invisible interactive region on a real button to harvest clicks.
            var x = Math.Max(cell.Left, cell.Left + r.X);
            var y = Math.Max(cell.Top, cell.Top + r.Y);
            var right = Math.Min(cell.Right, x + Math.Max(0, r.Width));
            var bottom = Math.Min(cell.Bottom, y + Math.Max(0, r.Height));

            if (right <= x || bottom <= y) continue;
            clamped.Add(new WidgetRect(instanceId, x, y, right - x, bottom - y));
        }

        if (clamped.Count != reported.Count)
            Log.Debug($"Widget '{instanceId}' reported rects outside its cell; they were clipped.");

        LayoutReported?.Invoke(this, new WidgetLayoutReport(instanceId, clamped));
    }

    private void HandleAction(InstalledWidget widget, string instanceId, BridgeMessage message)
    {
        if (!widget.GrantedCapabilities.Contains(WidgetCapabilities.Actions))
        {
            Log.Warn($"Widget '{instanceId}' requested an action without the actions capability.");
            return;
        }

        if (string.IsNullOrEmpty(message.ActionId) || string.IsNullOrEmpty(message.Token)) return;

        Prune();

        // Single use: consumed whether or not it validates, so a leaked token cannot be
        // replayed.
        if (!_tokens.Remove(message.Token, out var gesture))
        {
            Log.Warn($"Widget '{instanceId}' invoked action '{message.ActionId}' with an " +
                     "unknown or expired gesture token. Refused.");
            return;
        }

        if (!string.Equals(gesture.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase))
        {
            Log.Warn($"Widget '{instanceId}' used a token minted for '{gesture.InstanceId}'. Refused.");
            return;
        }

        // The id must be one the manifest declared, so a widget cannot invent action ids
        // hoping the user bound something interesting to a name it guessed.
        if (!widget.Manifest.Actions.Any(a =>
                string.Equals(a.Id, message.ActionId, StringComparison.OrdinalIgnoreCase)))
        {
            Log.Warn($"Widget '{instanceId}' invoked undeclared action '{message.ActionId}'. Refused.");
            return;
        }

        ActionRequested?.Invoke(this, new WidgetActionRequest(instanceId, message.ActionId));
    }

    /// <summary>
    /// The script injected into every widget document. Deliberately small: it is the
    /// entire API surface a widget sees, and every capability it exposes is re-checked
    /// host-side, so nothing here is load-bearing for security.
    /// </summary>
    public static string BuildRuntimeScript(string instanceId, string settingsJson) => $$"""
        (() => {
          // Post the object, not a string. postMessage(JSON.stringify(m)) arrives on the
          // host as WebMessageAsJson containing a quoted *string*, which then fails to
          // deserialise into a message -- silently, so every widget looks mute.
          const post = (m) => window.chrome.webview.postMessage(m);
          const dataHandlers = [], staleHandlers = [], settingsHandlers = [], themeHandlers = [];

          window.cutout = {
            instanceId: {{JsonSerializer.Serialize(instanceId)}},
            settings: {{settingsJson}},

            onData:            (cb) => dataHandlers.push(cb),
            onStale:           (cb) => staleHandlers.push(cb),
            onSettingsChange:  (cb) => settingsHandlers.push(cb),
            onThemeChange:     (cb) => themeHandlers.push(cb),

            // Positions are relative to the widget's own box; the host clamps them to
            // its cell regardless of what is sent.
            reportLayout: (rects) => post({ kind: 'reportLayout', rects }),

            // The host mints the token from a real click it injected. A widget cannot
            // manufacture one, so an action cannot fire without a user gesture.
            invokeAction: (actionId, token) => post({ kind: 'invokeAction', actionId, token }),

            log: (...args) => post({ kind: 'log', text: args.map(String).join(' ') })
          };

          window.__cutoutDispatch = (payload) => {
            const handlers = { data: dataHandlers, stale: staleHandlers,
                               settings: settingsHandlers, theme: themeHandlers }[payload.channel];
            if (!handlers) return;
            for (const h of handlers) { try { h(payload.value); } catch (e) { window.cutout.log('handler error: ' + e); } }
          };
        })();
        """;
}

public sealed record WidgetActionRequest(string InstanceId, string ActionId);

internal sealed class BridgeMessage
{
    [JsonPropertyName("kind")] public string? Kind { get; set; }
    [JsonPropertyName("rects")] public List<ReportedRect>? Rects { get; set; }
    [JsonPropertyName("actionId")] public string? ActionId { get; set; }
    [JsonPropertyName("token")] public string? Token { get; set; }
    [JsonPropertyName("text")] public string? Text { get; set; }
}

internal sealed class ReportedRect
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}
