using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cutout.Diagnostics;

namespace Cutout.Widgets;

/// <summary>One binding the user has explicitly allowed to run.</summary>
public sealed record Approval(string Id, string Scope, string Command, DateTimeOffset ApprovedAt);

/// <summary>
/// Which command bindings the user has actually agreed to run.
///
/// <para><b>Why this exists.</b> A URL binding opens a browser; a shell binding runs a
/// program. The difference is not one of degree, and config is a file people copy from the
/// internet — a template with a helpful-looking <c>"restart-service": "shell:..."</c> in it
/// would otherwise become arbitrary code execution the moment someone clicked a widget.
/// PLAN §2 requires that shell and script bindings arrive <b>disabled</b>, are listed for
/// review, and are enabled one at a time by an explicit act. This is that list.</para>
///
/// <para><b>What approval is bound to.</b> The exact command text, together with the panel,
/// widget instance and action id it was approved for. Editing any of them produces a
/// different id, so approval does not carry over — which is the point. Approving
/// <c>git pull</c> must not silently approve whatever that line is changed to tomorrow,
/// and a command approved for one widget is not approved for another.</para>
///
/// <para><b>What this does not defend against.</b> Anything that can write
/// <c>approvals.json</c> can approve its own binding. That is not the threat: an attacker
/// with write access to the user's roaming profile has better options than this. The threat
/// is a config the user adopted without reading, and against that a separate, deliberate,
/// per-item action is exactly the right barrier.</para>
/// </summary>
public sealed class ApprovalStore
{
    private readonly string _path;
    private Dictionary<string, Approval> _approved = new(StringComparer.Ordinal);

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public ApprovalStore(string appDataDir)
    {
        _path = Path.Combine(appDataDir, "approvals.json");
        Load();
    }

    /// <summary>
    /// A stable id for one binding in one place. SHA-256 over the scope and the exact
    /// command, so any edit to either invalidates the approval rather than inheriting it.
    /// </summary>
    public static string IdFor(string panelId, string instanceId, string actionId, string command)
    {
        var material = string.Join('',
            panelId.ToLowerInvariant(),
            instanceId.ToLowerInvariant(),
            actionId.ToLowerInvariant(),
            command);   // NOT lowercased: a command's case is part of what it does

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material)))[..32];
    }

    public bool IsApproved(string id) => _approved.ContainsKey(id);

    public IReadOnlyCollection<Approval> All => _approved.Values;

    public void Approve(string id, string scope, string command)
    {
        _approved[id] = new Approval(id, scope, command, DateTimeOffset.UtcNow);
        Save();
        Log.Info($"Command binding approved for {scope}: {Summarise(command)}");
    }

    public void Revoke(string id)
    {
        if (!_approved.Remove(id)) return;
        Save();
        Log.Info($"Command binding approval revoked ({id}).");
    }

    /// <summary>
    /// Drops approvals whose binding no longer exists in config, so the list does not
    /// accumulate permissions for things the user deleted months ago.
    /// </summary>
    public void PruneTo(IReadOnlySet<string> liveIds)
    {
        var stale = _approved.Keys.Where(k => !liveIds.Contains(k)).ToList();
        if (stale.Count == 0) return;

        foreach (var id in stale) _approved.Remove(id);
        Save();
        Log.Debug($"Pruned {stale.Count} approval(s) for bindings no longer in config.");
    }

    /// <summary>A command shortened for a log line, never for a consent prompt.</summary>
    public static string Summarise(string command) =>
        command.Length <= 120 ? command : command[..120] + "…";

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;

            var list = JsonSerializer.Deserialize<List<Approval>>(File.ReadAllText(_path), Json);
            _approved = list?.Where(a => !string.IsNullOrEmpty(a.Id))
                             .ToDictionary(a => a.Id, StringComparer.Ordinal)
                        ?? new(StringComparer.Ordinal);

            Log.Debug($"Loaded {_approved.Count} command approval(s).");
        }
        catch (Exception ex)
        {
            // Fail closed. An unreadable approvals file means nothing is approved, which
            // costs the user a re-approval; guessing the other way runs code they did not
            // agree to.
            Log.Warn($"Approvals file could not be read; treating everything as unapproved: {ex.Message}");
            _approved = new(StringComparer.Ordinal);
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

            // Write-and-rename, so an interrupted save cannot leave a half-written file
            // that reads as "nothing is approved" or, worse, parses into something else.
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_approved.Values.ToList(), Json));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Error("Could not save command approvals.", ex);
        }
    }
}
