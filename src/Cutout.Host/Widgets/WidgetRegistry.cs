using System.Text.Json;
using Cutout.Diagnostics;

namespace Cutout.Widgets;

/// <summary>A validated, installed widget.</summary>
public sealed record InstalledWidget(
    string FolderName,
    string RootPath,
    WidgetManifest Manifest,
    IReadOnlySet<string> GrantedCapabilities);

/// <summary>
/// One placed instance of a widget, and the origin its content is served from.
///
/// The origin is keyed on the <b>instance</b>, not the widget. Two copies of the same
/// widget on a panel are then cross-origin to each other as well as to everything else,
/// which buys two things: same-origin policy isolates them, and — since the host serves
/// every response — the runtime injected into each frame can carry that frame's own
/// identity. Keying on the widget id instead meant both copies shared an origin and the
/// second one's identity overwrote the first's.
///
/// <c>.invalid</c> is reserved by RFC 2606 and can never resolve publicly.
/// </summary>
public sealed record WidgetInstanceBinding(
    string InstanceId,
    InstalledWidget Widget,
    string SettingsJson)
{
    public string VirtualHost => $"w-{Sanitise(InstanceId)}.invalid";
    public string Origin => $"https://{VirtualHost}";
    public string EntryUrl => $"{Origin}/{Widget.Manifest.Entry.TrimStart('/')}";

    /// <summary>Host-served, per-instance. Injected into every HTML document we serve.</summary>
    public const string RuntimePath = "__cutout/runtime.js";

    private static string Sanitise(string value) =>
        new(value.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray());
}

/// <summary>
/// Discovers and validates widgets under <c>%AppData%\Cutout\widgets\</c>.
///
/// Everything here treats the widget folder as hostile input. The rules that matter:
///
/// <list type="bullet">
/// <item>The served folder is <b>the directory the host enumerated</b>. <c>manifest.id</c>
/// is compared against it, never used to build a path — otherwise a downloaded widget
/// would control a filesystem location via <c>..</c>, a UNC path, or a device name.</item>
/// <item>Folders containing reparse points are rejected. The virtual host mapping is a
/// filesystem-backed file server, so a junction inside a widget folder pointing at
/// <c>secrets.json</c> would happily serve it under the widget's origin.</item>
/// <item>Capabilities are intersected with the known set. An unknown permission is a
/// validation failure, not something to ignore.</item>
/// </list>
/// </summary>
public sealed class WidgetRegistry
{
    private readonly string _widgetsRoot;
    private readonly Dictionary<string, InstalledWidget> _widgets = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, InstalledWidget> Widgets => _widgets;
    public string WidgetsRoot => _widgetsRoot;

    /// <summary>Folders rejected during scanning, with the reason, for the settings UI.</summary>
    public IReadOnlyList<(string Folder, string Reason)> Rejected => _rejected;
    private readonly List<(string, string)> _rejected = [];

    public WidgetRegistry(string appDataDir)
    {
        _widgetsRoot = Path.Combine(appDataDir, "widgets");
        Directory.CreateDirectory(_widgetsRoot);
    }

    /// <summary>
    /// Copies bundled widgets into the user's widgets folder if they are not already
    /// there.
    ///
    /// They live in %AppData% rather than being served from Program Files so a user can
    /// edit them — which is most of the point of widgets being HTML — and so an update
    /// cannot silently overwrite changes they made. A widget folder that already exists
    /// is never touched, for the same reason.
    /// </summary>
    /// <summary>
    /// Called by the application before scanning. Deliberately not part of
    /// <see cref="Scan"/>: installing content is an app concern, discovery is not, and
    /// folding them together meant every test that scanned a temp folder silently
    /// received the six bundled widgets too — which turned "this bad widget is rejected,
    /// so nothing loaded" assertions into failures.
    /// </summary>
    public void InstallBundledWidgets()
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "widgets");
        if (!Directory.Exists(bundled)) return;

        foreach (var source in Directory.EnumerateDirectories(bundled))
        {
            var name = Path.GetFileName(source);
            var destination = Path.Combine(_widgetsRoot, name);
            if (Directory.Exists(destination)) continue;

            try
            {
                Directory.CreateDirectory(destination);
                foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(source, file);
                    var target = Path.Combine(destination, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file, target, overwrite: false);
                }

                Log.Info($"Installed bundled widget '{name}'.");
            }
            catch (Exception ex)
            {
                Log.Warn($"Could not install bundled widget '{name}': {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Copies the shared kit into every widget folder.
    ///
    /// It cannot be served by the host from a virtual path: widget documents are
    /// delivered by folder mapping, and <b>a mapped host bypasses
    /// WebResourceRequested entirely</b> — not just for documents but for every
    /// subresource. A host-served <c>/__cutout/kit.js</c> was therefore never requested
    /// and every widget failed with "CutoutKit is not defined". Physical files inside
    /// each widget's own folder are what the mapping can actually serve, and they keep
    /// path confinement intact because no widget reaches outside itself.
    ///
    /// Overwritten every scan so an app update refreshes the kit, unlike widget content
    /// which is never touched once installed.
    /// </summary>
    private void SyncKitInto(string widgetFolder)
    {
        var kit = Path.Combine(AppContext.BaseDirectory, "kit");
        if (!Directory.Exists(kit)) return;

        foreach (var file in Directory.EnumerateFiles(kit))
        {
            try
            {
                File.Copy(file, Path.Combine(widgetFolder, Path.GetFileName(file)), overwrite: true);
            }
            catch (Exception ex)
            {
                Log.Debug($"Could not sync kit file into '{widgetFolder}': {ex.Message}");
            }
        }
    }

    public void Scan()
    {
        _widgets.Clear();
        _rejected.Clear();

        foreach (var directory in Directory.EnumerateDirectories(_widgetsRoot))
        {
            var folderName = Path.GetFileName(directory);
            try
            {
                // Every widget gets the kit, third-party ones included, so they can rely
                // on the same styling and helper contract as the bundled set.
                SyncKitInto(directory);
                if (TryLoad(directory, folderName, out var widget, out var reason))
                {
                    _widgets[folderName] = widget!;
                    Log.Info($"Widget '{folderName}' loaded " +
                             $"({widget!.GrantedCapabilities.Count} capability/ies granted).");
                }
                else
                {
                    _rejected.Add((folderName, reason!));
                    Log.Warn($"Widget '{folderName}' rejected: {reason}");
                }
            }
            catch (Exception ex)
            {
                _rejected.Add((folderName, ex.Message));
                Log.Warn($"Widget '{folderName}' failed to load: {ex.Message}");
            }
        }

        Log.Info($"Widget scan complete: {_widgets.Count} loaded, {_rejected.Count} rejected.");
    }

    private bool TryLoad(string directory, string folderName, out InstalledWidget? widget, out string? reason)
    {
        widget = null;
        reason = null;

        if (!IsSafeFolderName(folderName))
        {
            reason = "The folder name must be lowercase letters, digits, dot, dash or underscore.";
            return false;
        }

        if (ContainsReparsePoint(directory, out var offending))
        {
            reason = $"Contains a symlink or junction ('{offending}'), which could serve files " +
                     "from outside the widget folder under the widget's origin.";
            return false;
        }

        var manifestPath = Path.Combine(directory, "widget.json");
        if (!File.Exists(manifestPath)) { reason = "No widget.json."; return false; }

        WidgetManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<WidgetManifest>(
                File.ReadAllText(manifestPath), WidgetManifest.JsonOptions);
        }
        catch (JsonException ex)
        {
            reason = $"widget.json is not valid JSON: {ex.Message}";
            return false;
        }

        if (manifest is null) { reason = "widget.json was empty."; return false; }

        if (!string.Equals(manifest.Id, folderName, StringComparison.OrdinalIgnoreCase))
        {
            reason = $"widget.json declares id '{manifest.Id}' but the folder is '{folderName}'. " +
                     "The folder name is authoritative.";
            return false;
        }

        // The entry must resolve inside the widget folder. Checked by canonicalising both
        // and comparing prefixes, so '../', absolute paths and tricks all fail here.
        var entryFull = Path.GetFullPath(Path.Combine(directory, manifest.Entry));
        var rootFull = Path.GetFullPath(directory) + Path.DirectorySeparatorChar;
        if (!entryFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
        {
            reason = $"entry '{manifest.Entry}' resolves outside the widget folder.";
            return false;
        }
        if (!File.Exists(entryFull)) { reason = $"entry '{manifest.Entry}' does not exist."; return false; }

        var unknown = manifest.Permissions
            .Where(p => !WidgetCapabilities.All.Contains(p))
            .ToList();
        if (unknown.Count > 0)
        {
            reason = $"Requests unknown capability/ies: {string.Join(", ", unknown)}.";
            return false;
        }

        foreach (var action in manifest.Actions)
        {
            if (string.IsNullOrWhiteSpace(action.Id) || !IsSafeIdentifier(action.Id))
            {
                reason = $"Action id '{action.Id}' is not a simple identifier.";
                return false;
            }
        }

        // Both capabilities in the closed set are granted by the widget being present in
        // the widgets folder. This comment previously claimed a first-run consent flow
        // granted them; there is no such flow, and a false comment on a security boundary
        // is worse than none, so here is what actually happens and why it is defensible.
        //
        // Neither capability does anything on its own:
        //
        //   interactive — lets the widget receive pointer events and report rects, every
        //     one of them clamped host-side to the widget's own cell (WidgetBridge
        //     HandleLayout). The worst it buys is making its own cell clickable. It cannot
        //     claim band area it was not given, and it grants no data access at all.
        //
        //   actions — lets the widget ask for one of its own declared action ids to be
        //     dispatched, and only with a single-use token the host mints from a click the
        //     host itself injected. What that id *does* lives solely in the user's config
        //     (ActionBinding), so a widget with this capability and no matching entry in
        //     config can cause exactly nothing. Binding the id is the consent, and it is
        //     an explicit act in the user's own file.
        //
        // A capability that could act before that second step -- network, filesystem,
        // shell, clipboard -- must not be added here without a real consent surface. That
        // is why WidgetCapabilities is a closed set with an enforcement point per entry
        // rather than a list of strings.
        widget = new InstalledWidget(
            folderName,
            Path.GetFullPath(directory),
            manifest,
            manifest.Permissions.ToHashSet(StringComparer.Ordinal));

        return true;
    }

    /// <summary>
    /// Reparse points anywhere under the folder are disqualifying. The mapping resolves
    /// through the filesystem, not through WebView2, so the browser would never see the
    /// redirection.
    /// </summary>
    private static bool ContainsReparsePoint(string directory, out string? offending)
    {
        offending = null;
        try
        {
            var root = new DirectoryInfo(directory);
            if (root.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                offending = root.Name;
                return true;
            }

            foreach (var entry in root.EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
            {
                if (!entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                offending = entry.Name;
                return true;
            }
        }
        catch (Exception ex)
        {
            // Unreadable means unverifiable, and unverifiable means untrusted.
            offending = ex.Message;
            return true;
        }

        return false;
    }

    private static bool IsSafeFolderName(string name) =>
        name.Length is > 0 and <= 64
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
        && !name.StartsWith('.')
        && !name.Contains("..")
        && !IsReservedDeviceName(name);

    private static bool IsSafeIdentifier(string value) =>
        value.Length is > 0 and <= 48
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static bool IsReservedDeviceName(string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name).ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL"
            || (stem.Length == 4 && stem[..3] is "COM" or "LPT" && char.IsAsciiDigit(stem[3]));
    }
}
