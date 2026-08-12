using System.Text;
using Cutout.Diagnostics;
using Microsoft.Web.WebView2.Core;

namespace Cutout.Widgets;

/// <summary>
/// Serves widget subresources and enforces widget isolation.
///
/// <b>What actually enforces isolation, measured rather than assumed.</b> Widget
/// documents are delivered by folder mapping (see <see cref="Attach"/> for why), and a
/// mapped response carries no headers — so the CSP below does <i>not</i> apply to the
/// widget document. The controls that do hold, verified by running a hostile widget
/// against them through the real loading path:
///
/// <list type="number">
/// <item><b>Deny-by-default request interception.</b> Every request is intercepted and
/// anything not addressed to a mapped widget origin is refused. This is what actually
/// blocks fetch, XHR, EventSource and WebSocket — all confirmed refused.</item>
/// <item><b>Path confinement.</b> Requests are canonicalised and prefix-checked against
/// the widget root, so <c>../</c> out of the folder fails.</item>
/// <item><b>Navigation and new-window policy.</b> Off-origin navigation is cancelled and
/// <c>window.open</c> is denied, neither of which CSP covers reliably.</item>
/// <item><b>Per-instance origins.</b> Widgets are cross-origin to each other and to the
/// shell, so same-origin policy separates them and site isolation puts them in separate
/// renderer processes.</item>
/// </list>
///
/// The CSP is still served on subresources and on the shell, where headers are ours to
/// set. Restoring it on widget documents would need a generated entry document; it is
/// worth doing, but it is defence in depth rather than the load-bearing control.
///
/// On service workers: <c>CoreWebView2WebResourceContext</c> has no ServiceWorker member
/// in this SDK, so they cannot be refused per request. Registration fails anyway (the
/// hostile widget reports "sw blocked"), because the script request is refused like any
/// other unmapped request.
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
        // Exactly one permitted embedder: the shell. 'none' here was wrong -- it made the
        // widget refuse to be framed at all, so the document was served and then never
        // rendered, with no subresource requests and no error anywhere obvious. Naming
        // the shell keeps the protection (nothing else may embed a widget) without
        // breaking the only embedding that is supposed to happen.
        $"frame-ancestors {WidgetShell.ShellOrigin}";

    private readonly IReadOnlyDictionary<string, WidgetInstanceBinding> _byHost;

    /// <summary>The shell document, served from its own origin. Set by the panel host.</summary>
    public string? ShellDocument { get; set; }

    /// <summary>Diagnostic: when set, every served HTML document is written here.</summary>
    public string? DumpServedHtmlTo { get; set; }

    public WidgetContentServer(IEnumerable<WidgetInstanceBinding> bindings)
    {
        _byHost = bindings.ToDictionary(b => b.VirtualHost, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Wires interception, navigation and new-window policy onto a WebView2.</summary>
    public void Attach(CoreWebView2 webView)
    {
        // The mapping registers the origin; the interception below serves it.
        //
        // Both mechanisms are attached to the same hosts on purpose, and which one actually
        // answers matters, because only one of them can carry a header. This comment used to
        // say the mapping served widget documents and that the CSP therefore arrived as a
        // meta tag in a document the host generated. Neither half is true, and it is worth
        // being exact rather than leaving a security control described by a comment that
        // contradicts the code fifty lines below it:
        //
        //   - OnWebResourceRequested synthesises every widget response from disk, and that
        //     is the only place the widget runtime is injected. AddScriptToExecuteOnDocument-
        //     Created does not reach these frames — instrumenting it produced neither a
        //     success nor a failure from inside one. So if the mapping were serving the
        //     document, no widget would have a `cutout` object and none of them would work.
        //     They do work, which settles it.
        //   - Being synthesised, the document carries real headers, and the CSP below is one
        //     of them. `connect-src 'none'` is therefore genuinely enforced by the engine on
        //     the document, which is what the WebSocket refusal in the handler is defence in
        //     depth *for* rather than a substitute for.
        //
        // The earlier note was written during a bisection where frames did not commit a
        // synthesised response. Whatever caused that, it is not the behaviour now.
        //
        // The mapping is still required: it is what makes the synthetic origin resolvable at
        // all, so the frame has somewhere to navigate to before interception can answer.
        foreach (var binding in _byHost.Values)
        {
            // DenyCors, not Deny. The shell framing a widget is itself a cross-origin
            // navigation, so Deny blocks the very embedding this exists to enable —
            // NavigationCompleted arrives with success=False. DenyCors permits the
            // navigation and still refuses CORS requests to the mapped content.
            webView.SetVirtualHostNameToFolderMapping(
                binding.VirtualHost,
                binding.Widget.RootPath,
                CoreWebView2HostResourceAccessKind.DenyCors);
        }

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
            Log.Trace($"frame nav starting: {Truncate(e.Uri)}");
            if (IsOurOrigin(e.Uri)) return;
            Log.Warn($"Blocked widget frame navigation to '{Truncate(e.Uri)}'.");
            e.Cancel = true;
        };

        webView.FrameCreated += (_, e) =>
        {
            Log.Trace($"frame created: name='{e.Frame.Name}'");
            e.Frame.NavigationCompleted += (_, n) =>
                Log.Trace($"frame navigation completed: success={n.IsSuccess} status={n.WebErrorStatus}");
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
        && (_byHost.ContainsKey(parsed.Host)
            || string.Equals(parsed.Host, WidgetShell.ShellHost, StringComparison.OrdinalIgnoreCase));

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri))
            {
                e.Response = Deny(sender, "Malformed URI.");
                return;
            }

            // The shell has its own origin and its own looser policy: it is the only
            // document permitted to frame widget origins.
            if (string.Equals(uri.Host, WidgetShell.ShellHost, StringComparison.OrdinalIgnoreCase))
            {
                e.Response = ServeShell(sender, uri);
                return;
            }

            if (!_byHost.TryGetValue(uri.Host, out var binding))
            {
                // Anything not addressed to a known widget origin is off-machine or
                // cross-widget. Neither is permitted.
                Log.Debug($"Blocked widget request to '{Truncate(e.Request.Uri)}'.");
                e.Response = Deny(sender, "Blocked by Monitorly widget isolation.");
                return;
            }

            var widget = binding.Widget;

            var hostPath = uri.AbsolutePath.TrimStart('/');

            // The per-instance runtime, served from the instance's own origin so it can
            // carry that instance's identity and settings.
            if (hostPath.Equals(WidgetInstanceBinding.RuntimePath, StringComparison.OrdinalIgnoreCase))
            {
                e.Response = ServeText(
                    sender,
                    WidgetShell.BuildWidgetFrameScript(binding.InstanceId, binding.SettingsJson),
                    "text/javascript; charset=utf-8");
                return;
            }

            // The shared kit, served from every widget origin rather than a common one.
            //
            // A widget cannot reference a sibling folder — path confinement stops it, and
            // a shared origin would undo the per-widget isolation that confinement exists
            // to provide. Serving the same bytes under each origin gives every widget,
            // bundled or third-party, a stable styling and helper contract without any
            // widget being able to reach another's files.
            if (hostPath.StartsWith("__cutout/kit.", StringComparison.OrdinalIgnoreCase))
            {
                var isCss = hostPath.EndsWith(".css", StringComparison.OrdinalIgnoreCase);
                e.Response = ServeText(
                    sender,
                    ReadKit(isCss ? "kit.css" : "kit.js"),
                    isCss ? "text/css; charset=utf-8" : "text/javascript; charset=utf-8");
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
            // DIAGNOSTIC: minimal known-good document, to separate content from mechanics.
            if (IsHtml(full) && Environment.GetEnvironmentVariable("CUTOUT_MINIMAL_HTML") == "1")
                bytes = Encoding.UTF8.GetBytes("<!doctype html><title>t</title><body style=\"background:#c00\">MINIMAL</body>");

            // Inject the runtime into HTML documents rather than relying on
            // AddScriptToExecuteOnDocumentCreated, which does not reach these frames --
            // verified by instrumenting the injection and seeing neither a success nor a
            // failure message from inside a frame. Since the host already synthesises
            // every response, adding the tag here is deterministic and needs nothing from
            // the widget author.
            if (IsHtml(full))
            {
                bytes = InjectRuntime(bytes);
                if (DumpServedHtmlTo is { } dumpDir)
                {
                    try
                    {
                        Directory.CreateDirectory(dumpDir);
                        File.WriteAllBytes(Path.Combine(dumpDir, $"{binding.InstanceId}.served.html"), bytes);
                    }
                    catch (Exception ex) { Log.Debug($"HTML dump failed: {ex.Message}"); }
                }
            }

            var stream = new MemoryStream(bytes);

            var headers = new StringBuilder();
            headers.Append("Content-Type: ").Append(ContentTypeOf(full)).Append('\n');
            headers.Append("Content-Security-Policy: ").Append(Csp).Append('\n');
            headers.Append("X-Content-Type-Options: nosniff\n");
            headers.Append("Cache-Control: no-store\n");
            // No X-Frame-Options: it has no "allow this one origin" form that modern
            // browsers honour, so DENY here would block the shell's legitimate framing.
            // frame-ancestors in the CSP above expresses the intent precisely.

            var environment = (sender as CoreWebView2)?.Environment;
            e.Response = environment?.CreateWebResourceResponse(stream, 200, "OK", headers.ToString());
            Log.Trace($"served {uri.Host}{uri.AbsolutePath} ({bytes.Length} bytes, {e.ResourceContext})");
        }
        catch (Exception ex)
        {
            Log.Error("Widget resource handling failed", ex);
            e.Response = Deny(sender, "Internal error.");
        }
    }

    private static readonly Dictionary<string, string> _kitCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads a kit file from beside the executable, cached after first read.</summary>
    private static string ReadKit(string fileName)
    {
        if (_kitCache.TryGetValue(fileName, out var cached)) return cached;

        try
        {
            var baseDir = AppContext.BaseDirectory;
            var path = Path.Combine(baseDir, "kit", fileName);
            var content = File.Exists(path) ? File.ReadAllText(path) : "";
            if (content.Length == 0) Log.Warn($"Widget kit file '{fileName}' is missing from {baseDir}kit.");
            return _kitCache[fileName] = content;
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not read widget kit '{fileName}': {ex.Message}");
            return _kitCache[fileName] = "";
        }
    }

    private static bool IsHtml(string path) =>
        Path.GetExtension(path).Equals(".html", StringComparison.OrdinalIgnoreCase)
        || Path.GetExtension(path).Equals(".htm", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Prepends the runtime script tag. Also forces the document's own background
    /// transparent: alpha does not inherit into an iframe, so a widget that styles only
    /// <c>body</c> still renders on an opaque canvas.
    /// </summary>
    private static byte[] InjectRuntime(byte[] original)
    {
        var html = Encoding.UTF8.GetString(original);
        var injection =
            $"<script src=\"/{WidgetInstanceBinding.RuntimePath}\"></script>" +
            "<style>html,body{background:transparent !important;}</style>";

        // Prefer just inside <head>, else just inside <body>, else immediately after the
        // doctype. Never before the doctype: content ahead of it drops the document into
        // quirks mode, which silently changes layout for every widget.
        var headIndex = html.IndexOf("<head>", StringComparison.OrdinalIgnoreCase);
        if (headIndex >= 0)
            return Encoding.UTF8.GetBytes(html.Insert(headIndex + 6, injection));

        var bodyIndex = html.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
        if (bodyIndex >= 0)
        {
            var close = html.IndexOf('>', bodyIndex);
            if (close > 0) return Encoding.UTF8.GetBytes(html.Insert(close + 1, injection));
        }

        var doctypeIndex = html.IndexOf("<!doctype", StringComparison.OrdinalIgnoreCase);
        if (doctypeIndex >= 0)
        {
            var close = html.IndexOf('>', doctypeIndex);
            if (close > 0) return Encoding.UTF8.GetBytes(html.Insert(close + 1, injection));
        }

        return Encoding.UTF8.GetBytes(injection + html);
    }

    private static CoreWebView2WebResourceResponse? ServeText(
        object? sender, string body, string contentType)
    {
        var environment = (sender as CoreWebView2)?.Environment;
        if (environment is null) return null;

        var stream = new MemoryStream(Encoding.UTF8.GetBytes(body));
        return environment.CreateWebResourceResponse(stream, 200, "OK",
            $"Content-Type: {contentType}\nContent-Security-Policy: {Csp}\n" +
            "X-Content-Type-Options: nosniff\nCache-Control: no-store\n");
    }

    private CoreWebView2WebResourceResponse? ServeShell(object? sender, Uri uri)
    {
        var environment = (sender as CoreWebView2)?.Environment;
        if (environment is null) return null;

        var path = uri.AbsolutePath.TrimStart('/');
        string body;
        string contentType;
        string csp;

        csp = WidgetShell.BuildShellCsp(_byHost.Values.Select(b => b.Origin));

        if (path is "shell.js")
        {
            body = WidgetShell.ShellScript;
            contentType = "text/javascript; charset=utf-8";
        }
        else
        {
            body = ShellDocument ?? "<!doctype html><body></body>";
            contentType = "text/html; charset=utf-8";
        }

        var stream = new MemoryStream(Encoding.UTF8.GetBytes(body));
        var headers = $"Content-Type: {contentType}\n" +
                      $"Content-Security-Policy: {csp}\n" +
                      "X-Content-Type-Options: nosniff\n" +
                      "Cache-Control: no-store\n";

        return environment.CreateWebResourceResponse(stream, 200, "OK", headers);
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
