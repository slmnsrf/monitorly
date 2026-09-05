using System.Runtime.InteropServices;
using Cutout.Config;
using Cutout.Diagnostics;
using Cutout.Interop;

namespace Cutout.Display;

/// <summary>What happened when a display mode was applied.</summary>
public sealed record DisplayModeOutcome(bool Applied, string Reason);

/// <summary>
/// Applies named display modes, and reads back which one the monitor is actually in.
///
/// <para>This is an <b>actuator</b>, not a provider. Providers are polled, cached, and
/// arranged around the idea that reading is free and repeatable; none of that holds here.
/// A DDC/CI exchange is I2C over the display cable at roughly 20-50ms a code, it can wake a
/// sleeping panel, and on the monitor somebody is gaming on it is traffic worth not
/// generating. So nothing in this class runs on a timer. It reads when the user has just
/// caused a change and at startup, and otherwise says nothing.</para>
///
/// <para><b>Failure is normal and never fatal.</b> DDC/CI is disabled by default in the OSD
/// of a good number of monitors, absent entirely over some KVMs and USB-C docks, and
/// unreliable on a panel that is asleep. Every method here reports what happened rather
/// than throwing, because a monitor that will not answer is a thing the user needs telling
/// about — not a crash in a status band.</para>
/// </summary>
public static class MonitorControl
{
    /// <summary>
    /// Runs <paramref name="work"/> against every physical monitor whose description
    /// contains <paramref name="match"/>, and destroys the handles afterwards.
    ///
    /// The handles are always destroyed, including when the work throws. They are a
    /// per-monitor kernel resource, and a UI host that leaks one per click leaks for as
    /// long as the user is signed in.
    /// </summary>
    private static int ForEachMonitor(string? match, Action<nint, string> work)
    {
        var hmonitors = new List<nint>();

        Dxva2.EnumDisplayMonitors(0, 0,
            (nint h, nint _, ref Dxva2.Rect _, nint _) => { hmonitors.Add(h); return true; }, 0);

        var touched = 0;

        foreach (var hmonitor in hmonitors)
        {
            uint count = 0;
            if (!Dxva2.GetNumberOfPhysicalMonitorsFromHMONITOR(hmonitor, ref count) || count == 0)
                continue;

            var monitors = new Dxva2.PhysicalMonitor[count];
            if (!Dxva2.GetPhysicalMonitorsFromHMONITOR(hmonitor, count, monitors))
                continue;

            try
            {
                foreach (var monitor in monitors)
                {
                    if (!string.IsNullOrWhiteSpace(match) &&
                        monitor.Description.IndexOf(match, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    work(monitor.Handle, monitor.Description);
                    touched++;
                }
            }
            finally
            {
                Dxva2.DestroyPhysicalMonitors(count, monitors);
            }
        }

        return touched;
    }

    /// <summary>
    /// Parses a VCP code written the way monitor documentation writes them: "0xDC", "DC",
    /// or a plain decimal "220". Anything outside a single byte is not a VCP code.
    /// </summary>
    public static bool TryParseCode(string text, out byte code)
    {
        code = 0;
        var trimmed = text.Trim();

        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return byte.TryParse(trimmed[2..], System.Globalization.NumberStyles.HexNumber, null, out code);

        // Two hex digits with no prefix is how a capabilities string lists them, and is
        // unambiguous. Longer strings are read as decimal so "220" still works.
        if (trimmed.Length is 1 or 2 &&
            byte.TryParse(trimmed, System.Globalization.NumberStyles.HexNumber, null, out code))
            return true;

        return byte.TryParse(trimmed, out code);
    }

    /// <summary>Every monitor description currently attached, for diagnostics and settings.</summary>
    public static IReadOnlyList<string> Descriptions()
    {
        var names = new List<string>();
        ForEachMonitor(null, (_, description) => names.Add(description));
        return names;
    }

    /// <summary>
    /// Turns Windows' HDR output on or off for the displays whose name contains
    /// <paramref name="match"/>. Returns how many were changed.
    ///
    /// <para>The name matched here is the <i>Windows</i> friendly name, which is not always
    /// the string DDC/CI reports — "XG27ACDNG" from both on one machine, "Generic PnP
    /// Monitor" from DDC and "PHL24E1N5300" from here on another. A mode therefore matches
    /// each with whatever substring fits; they are separate lookups on purpose.</para>
    /// </summary>
    public static int SetHdr(string? match, bool on)
    {
        var changed = 0;

        foreach (var path in ActivePaths())
        {
            var name = NameOf(path);

            if (!string.IsNullOrWhiteSpace(match) &&
                name.IndexOf(match, StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            var state = new Interop.DisplayConfig.AdvancedColorState
            {
                Header = HeaderFor(path, Interop.DisplayConfig.SetAdvancedColorState,
                                   Marshal.SizeOf<Interop.DisplayConfig.AdvancedColorState>()),
                Value = on ? 1u : 0u
            };

            if (Interop.DisplayConfig.SetAdvancedColor(ref state) == 0) changed++;
            else Log.Warn($"Setting HDR {(on ? "on" : "off")} on '{name}' was refused.");
        }

        return changed;
    }

    /// <summary>
    /// Waits for a display to come back after an HDR change, if one actually happened.
    ///
    /// Switching HDR renegotiates the display link: the panel drops out and returns a
    /// second or two later, and until it does it answers DDC/CI with whatever its old mode
    /// said — which for a panel leaving HDR means still reporting its settings as locked
    /// and quietly discarding the writes aimed at them. The delay is what makes "HDR off,
    /// then set the preset" a sequence rather than two things racing.
    ///
    /// Blocking is fine and deliberate: this runs on a task, never the UI thread, and the
    /// whole point is not to proceed until the display is listening.
    /// </summary>
    private static void SettleAfterHdr(int changed)
    {
        if (changed > 0) Thread.Sleep(HdrSettle);
    }

    /// <summary>
    /// How long a display takes to come back after an HDR switch.
    ///
    /// Measured rather than guessed: 2.5 seconds is comfortably past what the panel this
    /// was built against needed, and it is only paid on a mode change that actually moves
    /// HDR — never on a preset-only switch, and never at startup.
    /// </summary>
    private static readonly TimeSpan HdrSettle = TimeSpan.FromMilliseconds(2500);

    private static Interop.DisplayConfig.DeviceInfoHeader HeaderFor(
        Interop.DisplayConfig.PathInfo path, int type, int size) => new()
        {
            Type = type,
            Size = size,
            AdapterId = path.Target.AdapterId,
            Id = path.Target.Id
        };

    private static string NameOf(Interop.DisplayConfig.PathInfo path)
    {
        var name = new Interop.DisplayConfig.TargetDeviceName
        {
            Header = HeaderFor(path, Interop.DisplayConfig.GetTargetName,
                               Marshal.SizeOf<Interop.DisplayConfig.TargetDeviceName>())
        };

        return Interop.DisplayConfig.GetName(ref name) == 0 ? name.FriendlyName : "";
    }

    private static Interop.DisplayConfig.PathInfo[] ActivePaths()
    {
        if (Interop.DisplayConfig.GetDisplayConfigBufferSizes(
                Interop.DisplayConfig.QdcOnlyActivePaths, out var pathCount, out var modeCount) != 0)
            return [];

        var paths = new Interop.DisplayConfig.PathInfo[pathCount];
        var modes = new Interop.DisplayConfig.ModeInfo[modeCount];

        if (Interop.DisplayConfig.QueryDisplayConfig(
                Interop.DisplayConfig.QdcOnlyActivePaths,
                ref pathCount, paths, ref modeCount, modes, 0) != 0)
            return [];

        Array.Resize(ref paths, (int)pathCount);
        return paths;
    }

    /// <summary>Reads one VCP code from the first matching monitor, or null if it will not answer.</summary>
    public static uint? Read(string? match, byte code)
    {
        uint? result = null;

        // The description parameter is named rather than discarded: with it called `_`, the
        // `out _` arguments below bind to that string instead of being discards, and the
        // call stops compiling for a reason that reads like an interop mistake.
        ForEachMonitor(match, (handle, description) =>
        {
            if (result is not null) return;
            if (Dxva2.GetVCPFeatureAndVCPFeatureReply(handle, code, out _, out var current, out _))
                result = current;
        });

        return result;
    }

    /// <summary>
    /// Applies a mode: every write in it, to every monitor whose description matches.
    ///
    /// A mode that matched no monitor is reported as a failure rather than a quiet success.
    /// Unplugging the display a mode names, or renaming it in config, otherwise turns the
    /// cell into a button that does nothing without ever saying why.
    /// </summary>
    public static DisplayModeOutcome Apply(string name, DisplayMode mode)
    {
        if (mode.Writes.Count == 0 && mode.Hdr is null)
            return new DisplayModeOutcome(false, $"display mode '{name}' does nothing");

        var codes = new List<(byte Code, uint Value)>();

        foreach (var (key, value) in mode.Writes)
        {
            if (!TryParseCode(key, out var code))
                return new DisplayModeOutcome(false, $"display mode '{name}': '{key}' is not a VCP code");

            if (value is < 0 or > ushort.MaxValue)
                return new DisplayModeOutcome(false, $"display mode '{name}': {value} is out of range for '{key}'");

            codes.Add((code, (uint)value));
        }

        // HDR before the writes when switching it off, after them when switching it on.
        //
        // This ordering is not cosmetic. A display receiving HDR locks the settings its HDR
        // picture mode owns and silently ignores writes to them — the panel this was built
        // against reports 254, "not applicable", for shadow boost and refuses a preset
        // change outright. So leaving HDR first opens the lock and the writes land; turning
        // it on last lets the writes land before the lock closes.
        if (mode.Hdr is false) SettleAfterHdr(SetHdr(mode.HdrMonitor ?? mode.Monitor, on: false));

        var refused = new List<string>();

        var matched = ForEachMonitor(mode.Monitor, (handle, description) =>
        {
            foreach (var (code, value) in codes)
            {
                if (!Dxva2.SetVCPFeature(handle, code, value))
                    refused.Add($"0x{code:X2} on {description}");
            }
        });

        if (mode.Hdr is true) SetHdr(mode.HdrMonitor ?? mode.Monitor, on: true);

        // Only a complaint when the mode had writes to deliver. A mode that exists purely
        // to switch HDR has nothing to say about DDC/CI matching.
        if (matched == 0 && codes.Count > 0)
        {
            var wanted = string.IsNullOrWhiteSpace(mode.Monitor) ? "any monitor" : $"'{mode.Monitor}'";
            return new DisplayModeOutcome(false, $"no display matching {wanted} is attached");
        }

        if (refused.Count > 0)
        {
            // Almost always DDC/CI switched off in the monitor's own menu. Worth naming,
            // because the setting is buried and nothing else explains the symptom.
            var reason =
                $"the monitor refused {string.Join(", ", refused)}. " +
                "Check DDC/CI is enabled in its on-screen menu.";

            Log.Warn($"Display mode '{name}': {reason}");
            return new DisplayModeOutcome(false, reason);
        }

        Log.Info($"Display mode '{name}' applied to {matched} monitor(s).");
        return new DisplayModeOutcome(true, "applied");
    }

    /// <summary>
    /// <see cref="Active"/>, but nothing waits on it for longer than <paramref name="limit"/>.
    ///
    /// <para>A DDC/CI exchange is a synchronous call into the display driver, and there are
    /// states in which it does not come back quickly: a monitor still negotiating its link
    /// after a cold boot, one asleep behind a KVM, one whose driver is mid-reset. The call
    /// cannot be cancelled — this abandons the <i>wait</i>, not the work, so a thread may
    /// still be parked in the driver until it returns — but the caller is freed, which is
    /// the part that decides whether the rest of the application keeps running.</para>
    /// </summary>
    public static string? ActiveWithin(IReadOnlyDictionary<string, DisplayMode> modes, TimeSpan limit)
    {
        string? answer = null;

        var work = Task.Run(() =>
        {
            try { answer = Active(modes); }
            catch (Exception ex) { Log.Debug($"Reading the active display mode failed: {ex.Message}"); }
        });

        if (work.Wait(limit)) return answer;

        Log.Warn($"The display did not answer within {limit.TotalSeconds:N0}s; " +
                 "leaving the active mode unknown for now.");
        return null;
    }

    /// <summary>
    /// Which of <paramref name="modes"/> the monitor is currently in, or null if none of
    /// them match and the display cannot say.
    ///
    /// A mode is "active" when every code it writes already reads back as the value it
    /// writes. That is what makes the toggle honest about a change the user made in the
    /// monitor's own menu instead of here, and it needs no extra state: the mode
    /// definitions already say what to look at.
    /// </summary>
    public static string? Active(IReadOnlyDictionary<string, DisplayMode> modes)
    {
        // Read each code once even when several modes name it. Every entry here is a
        // round trip on the display cable, and two modes differing only in value is the
        // normal shape of a toggle.
        var cache = new Dictionary<(string?, byte), uint?>();

        foreach (var (name, mode) in modes)
        {
            if (mode.Writes.Count == 0) continue;

            var matches = true;

            foreach (var (key, expected) in mode.Writes)
            {
                if (!TryParseCode(key, out var code)) { matches = false; break; }

                var slot = (mode.Monitor, code);
                if (!cache.TryGetValue(slot, out var actual))
                    cache[slot] = actual = Read(mode.Monitor, code);

                if (actual is null || actual != (uint)expected) { matches = false; break; }
            }

            if (matches) return name;
        }

        return null;
    }
}
