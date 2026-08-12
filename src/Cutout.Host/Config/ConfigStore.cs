using System.Text.Json;
using System.Windows.Threading;
using Cutout.Diagnostics;

namespace Cutout.Config;

public sealed record ConfigLoadResult(CutoutConfig? Config, IReadOnlyList<string> Errors)
{
    public bool Ok => Config is not null && Errors.Count == 0;
}

/// <summary>
/// Loads, validates and hot-reloads %AppData%\Cutout\config.json.
///
/// Spec section 5: hot reload with a 500ms debounce; invalid config surfaces an
/// error in the tray rather than killing running panels. The last known good
/// config stays live when a reload fails.
/// </summary>
public sealed class ConfigStore : IDisposable
{
    private const int DebounceMs = 500;

    private readonly string _path;
    private readonly Dispatcher _dispatcher;
    private FileSystemWatcher? _watcher;
    private DispatcherTimer? _debounce;
    private bool _disposed;

    public string Path => _path;
    public CutoutConfig Current { get; private set; } = new();

    /// <summary>Raised on the UI thread when a reload produced a valid config.</summary>
    public event EventHandler<CutoutConfig>? Reloaded;

    /// <summary>Raised when a reload failed. The previous config remains live.</summary>
    public event EventHandler<IReadOnlyList<string>>? ReloadFailed;

    public ConfigStore(string path, Dispatcher dispatcher)
    {
        _path = path;
        _dispatcher = dispatcher;
    }

    // ------------------------------------------------------------------- loading

    /// <summary>Set once a valid config has been loaded, so a later delete cannot be mistaken for first run.</summary>
    private bool _hasLoadedOnce;

    /// <summary>True when this session wrote the config from scratch, i.e. genuine first run.</summary>
    public bool WasSeeded { get; private set; }

    public ConfigLoadResult Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                // Only seed a default on genuine first run. If the file vanishes while
                // running — deleted, or an editor's save-by-rename caught mid-flight —
                // regenerating would silently clobber the user's configuration with
                // defaults. Hold last-known-good instead.
                if (_hasLoadedOnce)
                    return new ConfigLoadResult(null,
                        [$"Config file disappeared: {_path}. Keeping the previously loaded configuration."]);

                Log.Info($"No config at {_path}. Writing a default.");
                var seeded = DefaultConfig.Create();
                Save(seeded);
                Current = seeded;
                _hasLoadedOnce = true;
                WasSeeded = true;
                return new ConfigLoadResult(seeded, []);
            }

            // Read through a stream with sharing so an editor holding the file for
            // write does not make us throw during its save.
            string json;
            using (var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(fs))
                json = reader.ReadToEnd();

            var cfg = JsonSerializer.Deserialize<CutoutConfig>(json, CutoutConfig.JsonOptions);
            if (cfg is null)
                return new ConfigLoadResult(null, ["Config deserialised to null."]);

            // Before validation, not after: a migration that produced something unusable
            // has to be caught by the same rules everything else is held to, rather than
            // going live because it ran on the far side of the check.
            var migrated = ConfigMigrations.Apply(cfg);

            var errors = Validate(cfg);
            if (errors.Count > 0)
                return new ConfigLoadResult(null, errors);

            // Written back so the user's file says what the app is actually doing, and so
            // the next load has nothing to do. Nothing is written when nothing changed,
            // which is what stops the watcher from turning this into a loop.
            if (migrated)
            {
                try
                {
                    Save(cfg);
                }
                catch (Exception ex)
                {
                    // The migration is in memory and already correct, so a read-only or
                    // locked config costs nothing this session — it just runs again next
                    // time. Not worth refusing to start over.
                    Log.Warn($"Could not write the migrated config back to {_path}: {ex.Message}. " +
                             "Running with it applied in memory.");
                }
            }

            Current = cfg;

            // Also set here, not only on the seed path. Without this a config that loaded
            // normally and was then deleted still looked like first run, and the user's
            // configuration was silently replaced with defaults — which is the exact
            // failure the flag was added to prevent.
            _hasLoadedOnce = true;

            return new ConfigLoadResult(cfg, []);
        }
        catch (JsonException jx)
        {
            return new ConfigLoadResult(null, [$"JSON syntax error at line {jx.LineNumber}: {jx.Message}"]);
        }
        catch (Exception ex)
        {
            return new ConfigLoadResult(null, [$"Could not read config: {ex.Message}"]);
        }
    }

    public void Save(CutoutConfig config)
    {
        var dir = System.IO.Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        // Write via a temp file so a crash mid-write cannot truncate a good config.
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(config, CutoutConfig.JsonOptions));
        File.Move(tmp, _path, overwrite: true);
    }

    // ---------------------------------------------------------------- validation

    private static List<string> Validate(CutoutConfig cfg)
    {
        var errors = new List<string>();

        if (cfg.SchemaVersion is < 1 or > 1)
            errors.Add($"Unsupported schemaVersion {cfg.SchemaVersion}. This build understands version 1.");

        if (cfg.Panels.Count == 0)
            errors.Add("No panels defined. At least one panel is required.");

        var seenPanelIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var p in cfg.Panels)
        {
            if (string.IsNullOrWhiteSpace(p.Id))
                errors.Add("A panel has an empty id.");
            else if (!seenPanelIds.Add(p.Id))
                errors.Add($"Duplicate panel id '{p.Id}'.");

            if (p.Edge is not ("left" or "top" or "right" or "bottom"))
                errors.Add($"Panel '{p.Id}': edge must be left, top, right or bottom (got '{p.Edge}').");

            // A band thicker than half a typical display is almost always a typo and
            // would leave the desktop unusable, which is hard to recover from when
            // the config UI itself lives behind that desktop.
            if (p.ThicknessDip is < 24 or > 2000)
                errors.Add($"Panel '{p.Id}': thicknessDip {p.ThicknessDip} is outside the supported range 24-2000.");

            var seenInstanceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var w in p.Widgets)
            {
                if (string.IsNullOrWhiteSpace(w.WidgetId))
                    errors.Add($"Panel '{p.Id}': a widget has an empty widgetId.");

                if (!string.IsNullOrWhiteSpace(w.InstanceId) && !seenInstanceIds.Add(w.InstanceId))
                    errors.Add($"Panel '{p.Id}': duplicate widget instanceId '{w.InstanceId}'.");

                foreach (var (input, address) in w.Inputs)
                {
                    if (!address.Contains(':'))
                        errors.Add($"Panel '{p.Id}' widget '{w.InstanceId}': input '{input}' " +
                                   $"address '{address}' must be scheme:path, e.g. system:cpu.load.");
                }

                // Rejected at load rather than at fire time. An unusable binding that only
                // reveals itself when the user clicks is a trap, and rejecting the whole
                // config keeps the file the single source of truth about what can happen.
                foreach (var (actionId, bindingText) in w.Actions)
                {
                    if (!Widgets.ActionBinding.TryParse(bindingText, out _, out var why))
                        errors.Add($"Panel '{p.Id}' widget '{w.InstanceId}': action " +
                                   $"'{actionId}' cannot be bound because {why}.");
                }
            }
        }

        foreach (var (name, src) in cfg.Providers.Http.Sources)
        {
            if (!Uri.TryCreate(src.Url, UriKind.Absolute, out var uri))
                errors.Add($"http source '{name}': '{src.Url}' is not an absolute URL.");
            else if (uri.Scheme is not ("http" or "https"))
                errors.Add($"http source '{name}': scheme '{uri.Scheme}' is not allowed.");

            if (src.IntervalMs < 1000)
                errors.Add($"http source '{name}': intervalMs {src.IntervalMs} is below the 1000ms floor.");
        }

        if (cfg.Providers.System.IntervalMs < 200)
            errors.Add("system provider: intervalMs below the 200ms floor.");

        return errors;
    }

    // --------------------------------------------------------------- hot reload

    public void StartWatching()
    {
        if (_watcher is not null) return;

        var dir = System.IO.Path.GetDirectoryName(_path);
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);

        _debounce = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(DebounceMs)
        };
        _debounce.Tick += (_, _) =>
        {
            _debounce!.Stop();
            DoReload();
        };

        _watcher = new FileSystemWatcher(dir, System.IO.Path.GetFileName(_path))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            EnableRaisingEvents = true
        };

        // Editors save in wildly different ways: truncate-in-place, write-and-rename,
        // delete-and-recreate. Watch every event and let the debounce collapse them.
        _watcher.Changed += OnFileEvent;
        _watcher.Created += OnFileEvent;
        _watcher.Renamed += OnFileEvent;

        Log.Info($"Watching {_path} for changes.");
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        if (_disposed) return;
        // Marshal to the UI thread; the debounce timer is bound to that dispatcher.
        _dispatcher.BeginInvoke(() =>
        {
            _debounce?.Stop();
            _debounce?.Start();
        });
    }

    private void DoReload()
    {
        var result = Load();

        if (result.Ok)
        {
            Log.Info("Config reloaded.");
            Reloaded?.Invoke(this, result.Config!);
        }
        else
        {
            foreach (var err in result.Errors) Log.Warn($"Config invalid: {err}");
            Log.Warn("Keeping the previous config. Running panels are untouched.");
            ReloadFailed?.Invoke(this, result.Errors);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Changed -= OnFileEvent;
            _watcher.Created -= OnFileEvent;
            _watcher.Renamed -= OnFileEvent;
            _watcher.Dispose();
            _watcher = null;
        }

        _debounce?.Stop();
        _debounce = null;
    }
}
