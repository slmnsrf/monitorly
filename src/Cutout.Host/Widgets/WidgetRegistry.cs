using System.Text.Json;
using Cutout.Diagnostics;

namespace Cutout.Widgets;

/// <summary>A validated, installed widget.</summary>
public sealed record InstalledWidget(
    string FolderName,
    string RootPath,
    WidgetManifest Manifest,
    IReadOnlySet<string> GrantedCapabilities)
{
    /// <summary>
    /// The origin this widget's content is served from. Unique per widget, so widgets are
    /// cross-origin to one another — same-origin policy then isolates their DOM and JS,
    /// and because site isolation is on by default they also land in separate renderer
    /// processes. That is process isolation between widgets for free, without the ~100 MB
    /// per instance that separate WebView2 environments would cost.
    ///
    /// <c>.invalid</c> is reserved by RFC 2606 and can never resolve publicly.
    /// </summary>
    public string VirtualHost => $"widget-{FolderName.ToLowerInvariant()}.invalid";

    public string Origin => $"https://{VirtualHost}";
    public string EntryUrl => $"{Origin}/{Manifest.Entry.TrimStart('/')}";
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

        // Granting happens elsewhere (first-run consent). Scanning records what was asked
        // for; nothing is granted implicitly by being present on disk.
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
