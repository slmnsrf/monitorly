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
    /// <summary>
    /// This instance's own origin. Isolation between widgets rests entirely on these being
    /// distinct, so the readable part is followed by a hash of the id it came from.
    ///
    /// Sanitising alone was not enough: every character that is not a letter or a digit
    /// becomes a hyphen, so <c>cell_1</c> and <c>cell-1</c> and <c>cell 1</c> all produced
    /// the same host. Two cells sharing an origin are same-origin to each other, which is
    /// the one property the whole widget sandbox is built on.
    /// </summary>
    public string VirtualHost => $"w-{Sanitise(InstanceId)}-{Discriminator(InstanceId)}.invalid";
    public string Origin => $"https://{VirtualHost}";
    public string EntryUrl => $"{Origin}/{Widget.Manifest.Entry.TrimStart('/')}";

    /// <summary>Host-served, per-instance. Injected into every HTML document we serve.</summary>
    public const string RuntimePath = "__cutout/runtime.js";

    private static string Sanitise(string value) =>
        new(value.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray());

    /// <summary>
    /// Six hex characters of SHA-256 over the exact instance id.
    ///
    /// Not <c>string.GetHashCode</c>, which is randomised per process in .NET Core — the
    /// origin would then differ between runs, and the widget's own storage and permissions
    /// are keyed to it.
    /// </summary>
    private static string Discriminator(string value)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(value));

        return Convert.ToHexString(hash)[..6].ToLowerInvariant();
    }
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
    /// Where the hashes of the files this app last wrote are kept, one entry per widget.
    ///
    /// Held in one file at the root rather than one per widget folder so widget folders
    /// contain only widget content — anything inside a folder is reachable by that widget's
    /// own scripts, and bookkeeping has no business being served to a widget.
    /// </summary>
    private const string ProvenanceFile = ".shipped.json";

    /// <summary>
    /// Brings the user's widgets folder up to date with the bundled ones, without ever
    /// overwriting something they changed.
    ///
    /// Widgets live in %AppData% rather than being served from Program Files so a user can
    /// edit them, which is most of the point of them being HTML. The first version of this
    /// protected those edits with one line — skip the folder if it exists — and that turned
    /// out to be a trap with a long fuse. A fix to <c>widgets/usage/widget.js</c> was
    /// written, committed, and never ran: the folder existed, so nothing was copied, and
    /// the bug it fixed kept reproducing against a source file that no longer contained it.
    /// It cost most of a day. Worse, the shared kit is refreshed on every scan, so the two
    /// halves of a widget had different deployment rules and nothing said so.
    ///
    /// So provenance is tracked instead of assumed. A file is updated when its current
    /// contents are exactly what this app last wrote there, which means nobody has touched
    /// it; otherwise it is left alone and logged. A file with no recorded hash is treated as
    /// the user's and never overwritten — except when it is byte-identical to what is
    /// bundled, which makes it ours by definition and is what bootstraps folders installed
    /// before any of this existed.
    ///
    /// One case is knowingly given up. With no record, a file holding an older shipped
    /// version looks exactly like one the user rewrote — both just differ from what is
    /// bundled now — so it is kept and the log says which file and how to take the bundled
    /// one back. That costs a folder predating the record one update; guessing the other way
    /// would cost somebody their customised widget, and only one of those is recoverable.
    /// </summary>
    /// <remarks>
    /// Called by the application before scanning. Deliberately not part of
    /// <see cref="Scan"/>: installing content is an app concern, discovery is not, and
    /// folding them together meant every test that scanned a temp folder silently
    /// received the bundled widgets too — which turned "this bad widget is rejected, so
    /// nothing loaded" assertions into failures.
    /// </remarks>
    /// <param name="bundledRoot">
    /// Where the shipped widgets are. Defaults to the folder beside the exe; a test passes
    /// its own so it can ship a second version and assert what happened to the first.
    /// </param>
    public void InstallBundledWidgets(string? bundledRoot = null)
    {
        var bundled = bundledRoot ?? Path.Combine(AppContext.BaseDirectory, "widgets");
        if (!Directory.Exists(bundled)) return;

        var provenance = ReadProvenance();
        var dirty = false;

        foreach (var source in Directory.EnumerateDirectories(bundled))
        {
            var name = Path.GetFileName(source);
            var destination = Path.Combine(_widgetsRoot, name);
            var isNew = !Directory.Exists(destination);

            // Never write into a folder Scan is about to refuse.
            //
            // Scan rejects a widget folder containing a symlink or junction, and this runs
            // before Scan does. Without the check a link in place of a bundled widget's
            // folder — or of one file inside it — took these copies wherever it pointed: a
            // new file in this release lands there because the target does not exist, and a
            // file whose hash still matches the record is overwritten through the link. The
            // rejection a moment later is too late to matter. Same ordering rule Scan itself
            // now follows for the kit files.
            if (!isNew && ContainsReparsePoint(destination, out _))
            {
                Log.Warn($"Widget folder '{name}' contains a link; leaving it alone. " +
                         "It will be rejected when the folder is scanned.");
                continue;
            }

            if (!provenance.TryGetValue(name, out var ours))
                provenance[name] = ours = [];

            var written = 0;
            var yours = new List<string>();

            try
            {
                Directory.CreateDirectory(destination);

                foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                {
                    // Forward slashes so the record reads the same whoever wrote it, and so a
                    // folder copied between machines keeps matching.
                    var relative = Path.GetRelativePath(source, file).Replace('\\', '/');
                    var target = Path.Combine(destination, relative);
                    var shipped = Hash(file);

                    if (File.Exists(target))
                    {
                        var current = Hash(target);

                        if (current == shipped)
                        {
                            // Already the bundled contents, whatever the record says. Claiming
                            // it here is what lets a folder installed before this existed start
                            // receiving updates.
                            if (!ours.TryGetValue(relative, out var known) || known != shipped)
                            {
                                ours[relative] = shipped;
                                dirty = true;
                            }
                            continue;
                        }

                        if (!ours.TryGetValue(relative, out var lastWritten) || current != lastWritten)
                        {
                            yours.Add(relative);
                            continue;
                        }
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file, target, overwrite: true);
                    ours[relative] = shipped;
                    dirty = true;
                    written++;
                }

                if (isNew) Log.Info($"Installed bundled widget '{name}'.");
                else if (written > 0)
                    Log.Info($"Updated {written} file{(written == 1 ? "" : "s")} in widget '{name}'.");

                // Said out loud, every time. A widget that quietly stops receiving updates
                // because of an edit somebody forgot about is the same trap in a new place.
                if (yours.Count > 0)
                {
                    Log.Info($"Widget '{name}': kept your version of {string.Join(", ", yours)}. " +
                             "Delete the file to take the bundled one again.");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"Could not install bundled widget '{name}': {ex.Message}");
            }
        }

        if (dirty) WriteProvenance(provenance);
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }

    private Dictionary<string, Dictionary<string, string>> ReadProvenance()
    {
        var path = Path.Combine(_widgetsRoot, ProvenanceFile);

        try
        {
            if (File.Exists(path))
            {
                var read = System.Text.Json.JsonSerializer
                    .Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(path));
                if (read is not null) return read;
            }
        }
        catch (Exception ex)
        {
            // An unreadable record is not a reason to refuse to start, and it is not a
            // reason to overwrite anything either: an empty record means every existing
            // file is treated as the user's until it proves identical to the bundled one.
            Log.Warn($"Could not read {ProvenanceFile} ({ex.Message}); treating every widget file as yours.");
        }

        return [];
    }

    private void WriteProvenance(Dictionary<string, Dictionary<string, string>> provenance)
    {
        try
        {
            File.WriteAllText(
                Path.Combine(_widgetsRoot, ProvenanceFile),
                System.Text.Json.JsonSerializer.Serialize(provenance,
                    new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not write {ProvenanceFile}: {ex.Message}");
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
                if (TryLoad(directory, folderName, out var widget, out var reason))
                {
                    // Every widget gets the kit, third-party ones included, so they can rely
                    // on the same styling and helper contract as the bundled set.
                    //
                    // After TryLoad, never before it. TryLoad is where a folder containing a
                    // symlink or junction is rejected, and syncing first wrote the kit files
                    // through any link named like one — the trusted bytes landing wherever
                    // the link pointed, in a folder the check was about to refuse.
                    SyncKitInto(directory);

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
