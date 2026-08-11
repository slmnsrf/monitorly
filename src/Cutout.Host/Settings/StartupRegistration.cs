using Cutout.Diagnostics;
using Microsoft.Win32;

namespace Cutout.Settings;

/// <summary>
/// "Start with Windows", via the per-user Run key.
///
/// Per-user (HKCU) rather than machine-wide deliberately: it needs no elevation, which
/// matters because the UI host must never run elevated (ADR 0002), and a monitoring
/// panel is a per-user preference rather than a machine policy.
///
/// The Run key launches after Explorer in the normal case, but not reliably — an app
/// started before the shell gets no AppBar. That is survivable because AppBarManager
/// re-registers on TaskbarCreated.
/// </summary>
public static class StartupRegistration
{
    private const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Cutout";

    private static string ExecutablePath =>
        Environment.ProcessPath
        ?? System.Reflection.Assembly.GetEntryAssembly()?.Location
        ?? "";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is string s && s.Contains("Cutout", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                Log.Debug($"Could not read the Run key: {ex.Message}");
                return false;
            }
        }
    }

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key is null) return false;

            if (enabled)
            {
                var path = ExecutablePath;
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    Log.Warn("Cannot enable startup: the executable path could not be resolved.");
                    return false;
                }

                // Quoted because Program Files contains a space.
                key.SetValue(ValueName, $"\"{path}\"");
                Log.Info($"Startup enabled: {path}");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                Log.Info("Startup disabled.");
            }

            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Could not update the startup registration", ex);
            return false;
        }
    }
}
