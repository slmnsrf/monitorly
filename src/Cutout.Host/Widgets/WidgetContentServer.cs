using System.Text;
using Cutout.Diagnostics;
using Microsoft.Web.WebView2.Core;

namespace Cutout.Widgets;

/// <summary>
/// Serves widget files, and is the point at which widget isolation is actually enforced.
///
/// Every response is synthesised by the host rather than read by the browser from a
/// mapped folder. That is the whole reason this class exists: a
/// <c>Content-Security-Policy</c> is only authoritative when it arrives as an HTTP
/// <i>response header</i>. A <c>&lt;meta&gt;</c> CSP lives in markup the widget author
/// wrote, so they can weaken or omit it — as a host control it is theatre.
///
/// Serving responses ourselves also lets us refuse any request whose path escapes the
/// widget root, which a folder mapping would happily resolve through the filesystem.
///
/// On service workers, honestly: <c>CoreWebView2WebResourceContext</c> has no
/// ServiceWorker member in this SDK, so they cannot be identified by request context and
/// refused individually. The control is <c>worker-src 'none'</c> in the policy below,
/// which blocks registration at the script URL, combined with the fact that no origin
/// other than the widget's own is served at all. Worth re-testing if the enum ever gains
/// that member.
/// </summary>
public sealed class WidgetContentServer
{
    /// <summary>
    /// The policy every widget document is served with.
    ///
    /// <c>connect-src 'none'</c> is the load-bearing directive: it is what actually stops
    /// fetch, XHR, EventSource and WebSocket. Filtering <c>WebResourceRequested</c> is
    /// defence in depth and does not reliably cover the WebSocket upgrade, so it is not
    /// relied on as the egress control.
    /// </summary>
    private const string Csp =
        "default-src 'none'; " +
        "script-src 'self'; " +
        "style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob:; " +
        "font-src 'self' data:; " +
        "media-src 'self'; " +
        "connect-src 'none'; " +
        "frame-src 'none'; " +
        "child-src 'none'; " +
        "worker-src 'none'; " +
        "object-src 'none'; " +
        "base-uri 'none'; " +
        "form-action 'none'; " +
        "frame-ancestors 'none'";

    private readonly IReadOnlyDictionary<string, InstalledWidget> _byHost;

    public WidgetContentServer(IEnumerable<InstalledWidget> widgets)
    {
        _byHost = widgets.ToDictionary(w => w.VirtualHost, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Wires interception, navigation and new-window policy onto a WebView2.</summary>
    public void Attach(CoreWebView2 webView)
    {
        // Intercept everything, then decide. A deny-by-default allowlist is the only
        // filter shape worth having here.
        webView.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        webView.WebResourceRequested += OnWebResourceRequested;

        // CSP cannot reliably stop top-level navigation, so the host does.
        webView.NavigationStarting += (_, e) =>
        {
            if (IsOurOrigin(e.Uri)) return;
            Log.Warn($"Blocked widget navigation to '{Truncate(e.Uri)}'.");
            e.Cancel = true;
        };

        webView.FrameNavigationStarting += (_, e) =>
        {
            if (IsOurOrigin(e.Uri)) return;
            Log.Warn($"Blocked widget frame navigation to '{Truncate(e.Uri)}'.");
            e.Cancel = true;
        };

        // window.open and <a target=_blank> are outside CSP's remit.
        webView.NewWindowRequested += (_, e) =>
        {
            Log.Warn($"Blocked widget window.open to '{Truncate(e.Uri)}'.");
            e.Handled = true;
        };

        // A widget has no business opening dialogs in a panel that never takes focus.
        webView.ScriptDialogOpening += (_, e) =>
        {
            Log.Warn("Suppressed a widget script dialog.");
            e.Accept();
        };

        webView.PermissionRequested += (_, e) =>
        {
            Log.Warn($"Denied widget permission request: {e.PermissionKind}");
            e.State = CoreWebView2PermissionState.Deny;
        };

        webView.DownloadStarting += (_, e) =>
        {
            Log.Warn("Blocked a widget download.");
            e.Cancel = true;
        };
    }

    private bool IsOurOrigin(string uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var parsed)
        && parsed.Scheme is "https"
        && _byHost.ContainsKey(parsed.Host);

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri))
            {
                e.Response = Deny(sender, "Malformed URI.");
                return;
            }

            if (!_byHost.TryGetValue(uri.Host, out var widget))
            {
                // Anything not addressed to a known widget origin is off-machine or
                // cross-widget. Neither is permitted.
                Log.Debug($"Blocked widget request to '{Truncate(e.Request.Uri)}'.");
                e.Response = Deny(sender, "Blocked by Cutout widget isolation.");
                return;
            }

            // WebSocket and EventSource are refused here as well as by CSP. Belt and
            // braces: connect-src 'none' is the control that actually holds, because
            // whether this event even fires on a WebSocket upgrade is version-dependent.
            if (e.ResourceContext is CoreWebView2WebResourceContext.Websocket
                                  or CoreWebView2WebResourceContext.EventSource)
            {
                Log.Warn($"Widget '{widget.FolderName}' attempted a {e.ResourceContext} connection; refused.");
                e.Response = Deny(sender, "Widgets have no network access.");
                return;
            }

            var relative = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
            if (string.IsNullOrEmpty(relative)) relative = widget.Manifest.Entry;

            var full = Path.GetFullPath(Path.Combine(widget.RootPath, relative));
            var root = widget.RootPath + Path.DirectorySeparatorChar;

            // Canonicalise then prefix-check: '..' and absolute paths both die here.
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                Log.Warn($"Widget '{widget.FolderName}' requested '{relative}', outside its folder.");
                e.Response = Deny(sender, "Path outside the widget folder.");
                return;
            }

            if (!File.Exists(full))
            {
                e.Response = Deny(sender, "Not found.", 404, "Not Found");
                return;
            }

            var bytes = File.ReadAllBytes(full);
            var stream = new MemoryStream(bytes);

            var headers = new StringBuilder();
            headers.Append("Content-Type: ").Append(ContentTypeOf(full)).Append('\n');
            headers.Append("Content-Security-Policy: ").Append(Csp).Append('\n');
            headers.Append("X-Content-Type-Options: nosniff\n");
            headers.Append("Cache-Control: no-store\n");
            // The widget origin is unique per widget; nothing may embed it.
            headers.Append("X-Frame-Options: DENY\n");

            var environment = (sender as CoreWebView2)?.Environment;
            e.Response = environment?.CreateWebResourceResponse(stream, 200, "OK", headers.ToString());
        }
        catch (Exception ex)
        {
            Log.Error("Widget resource handling failed", ex);
            e.Response = Deny(sender, "Internal error.");
        }
    }

    private static CoreWebView2WebResourceResponse? Deny(
        object? sender, string reason, int status = 403, string phrase = "Forbidden")
    {
        var environment = (sender as CoreWebView2)?.Environment;
        return environment?.CreateWebResourceResponse(
            null, status, phrase, "Content-Type: text/plain\nCache-Control: no-store\n");
    }

    private static string ContentTypeOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" or ".htm" => "text/html; charset=utf-8",
        ".js" or ".mjs" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        ".woff2" => "font/woff2",
        ".woff" => "font/woff",
        ".mp4" => "video/mp4",
        ".webm" => "video/webm",
        _ => "application/octet-stream"
    };

    private static string Truncate(string value) =>
        value.Length <= 120 ? value : value[..120] + "...";
}
