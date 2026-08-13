using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Cutout.Diagnostics;

namespace Cutout.Settings;

/// <summary>
/// Removing Monitorly, from inside Monitorly.
///
/// Worth having in the app rather than leaving to Apps &amp; Features, because this app is
/// harder to get rid of than most: it reserves part of the screen, it puts itself in the
/// per-user Run key on first launch, and it can have registered a LocalSystem service. Two
/// of those three outlive the folder a portable copy was deleted from, and nothing on the
/// machine would tell you they were still there.
///
/// It never deletes anything itself. It finds the real uninstaller and hands over, or — for
/// a copy running from a folder, where there is no uninstaller to find — removes exactly the
/// two things that would otherwise be orphaned and says plainly what is left to delete.
/// </summary>
public static class Uninstall
{
    /// <summary>
    /// Matches <c>UpgradeCode</c> in installer/Cutout.wxs. Stable across versions, which is
    /// the whole point of an upgrade code: it identifies the product rather than the build.
    /// </summary>
    private const string UpgradeCode = "{6F3C1A94-2B7E-4D51-9A0C-8E5D7B1F4C33}";

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern int MsiEnumRelatedProducts(
        string upgradeCode, int reserved, int index, StringBuilder productCode);

    private const int ErrorNoMoreItems = 259;

    /// <summary>
    /// The product code of an installed Monitorly, or null when this copy was not installed
    /// by the MSI.
    ///
    /// Asked of Windows Installer rather than inferred from where the exe happens to be
    /// sitting. A portable copy unzipped into Program Files would pass a path test and have
    /// no uninstaller behind it; an MSI install that someone relocated would fail one and
    /// have a perfectly good uninstaller. Only the installer database actually knows.
    /// </summary>
    public static string? ProductCode()
    {
        try
        {
            var buffer = new StringBuilder(39);
            return MsiEnumRelatedProducts(UpgradeCode, 0, 0, buffer) == 0
                ? buffer.ToString()
                : null;
        }
        catch (Exception ex)
        {
            // A machine with no msi.dll is not a machine this was installed on.
            Log.Debug($"Looking up the installed product failed: {ex.Message}");
            return null;
        }
    }

    public static bool IsInstalled => ProductCode() is not null;

    /// <summary>
    /// Hands over to Windows Installer, which owns the removal and the elevation for it.
    ///
    /// Monitorly is deliberately left running. Windows Installer notices its own files are
    /// in use and offers to close it, which is the standard experience — whereas quitting
    /// first would leave someone who then cancels the uninstall with no band and no obvious
    /// way back.
    /// </summary>
    public static bool Start()
    {
        if (ProductCode() is not { } product) return false;

        try
        {
            Process.Start(new ProcessStartInfo("msiexec.exe", $"/x {product}")
            {
                UseShellExecute = true
            });

            Log.Info($"Handed over to the uninstaller for {product}.");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Starting the uninstaller failed", ex);
            return false;
        }
    }

    /// <summary>Where a portable copy lives, which is what the user has to delete by hand.</summary>
    public static string Folder => AppContext.BaseDirectory.TrimEnd('\\');
}
