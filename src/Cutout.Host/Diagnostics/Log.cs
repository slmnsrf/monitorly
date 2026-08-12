using Serilog;
using Serilog.Events;

namespace Cutout.Diagnostics;

/// <summary>
/// Thin facade over Serilog so call sites stay short and the AppBar log format
/// is enforced in one place.
///
/// Spec section 10: log every AppBar message with the before and after rect.
/// You will need this. The M1 flicker acceptance criterion is verified by
/// grepping these lines.
/// </summary>
public static class Log
{
    private static ILogger _log = Serilog.Log.Logger;
    private static bool _initialized;

    public static string LogDirectory { get; private set; } = "";

    public static void Initialize(string appDataDir, bool verbose)
    {
        if (_initialized) return;

        LogDirectory = Path.Combine(appDataDir, "logs");
        Directory.CreateDirectory(LogDirectory);

        var config = new LoggerConfiguration()
            .MinimumLevel.Is(verbose ? LogEventLevel.Verbose : LogEventLevel.Debug)
            .WriteTo.File(
                path: Path.Combine(LogDirectory, "cutout-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}",
                shared: true);

        if (ConsoleAttached)
            config = config.WriteTo.Console(
                outputTemplate: "{Timestamp:HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}");

        Serilog.Log.Logger = config.CreateLogger();
        _log = Serilog.Log.Logger;
        _initialized = true;

        Info($"Monitorly starting. Logs at {LogDirectory}");
    }

    /// <summary>Set by Program when a console is attached via --diagnostics or --console.</summary>
    public static bool ConsoleAttached { get; set; }

    public static void Trace(string message) => _log.Verbose(message);
    public static void Debug(string message) => _log.Debug(message);
    public static void Info(string message) => _log.Information(message);
    public static void Warn(string message) => _log.Warning(message);
    public static void Error(string message, Exception? ex = null) => _log.Error(ex, message);

    /// <summary>
    /// Uniform format for every SHAppBarMessage call. Grep "APPBAR" in the log to
    /// audit the reservation lifecycle and prove the absence of a reposition loop.
    /// </summary>
    public static void AppBar(string panelId, string message, string detail) =>
        _log.Information("APPBAR [{PanelId}] {Message} {Detail}", panelId, message, detail);

    public static void Shutdown() => Serilog.Log.CloseAndFlush();
}
