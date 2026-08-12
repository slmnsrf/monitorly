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

    /// <summary>Where the "we have already applied the default once" mark lives.</summary>
    private const string SettingsKey = @"Software\Cutout";
    private const string DefaultedValue = "startupDefaulted";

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

    /// <summary>
    /// Turns startup on the first time Monitorly runs, and never again.
    ///
    /// On by default because of what this app is: a band that Windows treats as part of the
    /// desktop furniture is not much use if it is only there on the days you remember to
    /// launch it, and every comparable panel — the taskbar it borrows its mechanism from
    /// included — is simply present after you sign in.
    ///
    /// <para>
    /// The mark is a separate value rather than the presence of the Run entry itself,
    /// because those two states are not the same: a user who turned startup <b>off</b> has
    /// no Run entry, and so does a user who has never been asked. Without somewhere to
    /// record that the default has been applied, deleting config.json — which is what makes
    /// a run count as first — would put the app back into startup against a decision the
    /// user had already made.
    /// </para>
    /// </summary>
    public static void ApplyDefault()
    {
        try
        {
            using var settings = Registry.CurrentUser.CreateSubKey(SettingsKey);
            if (settings is null || settings.GetValue(DefaultedValue) is not null) return;

            settings.SetValue(DefaultedValue, 1, RegistryValueKind.DWord);
        }
        catch (Exception ex)
        {
            // A machine whose HKCU cannot be written is a machine where startup was never
            // going to work. Say so once and carry on; the switch on System still works.
            Log.Debug($"Could not record the startup default: {ex.Message}");
            return;
        }

        if (IsEnabled) return;
        SetEnabled(true);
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
