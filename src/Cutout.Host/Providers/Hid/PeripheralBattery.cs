namespace Cutout.Providers.Hid;

/// <summary>What one peripheral last said about itself.</summary>
/// <param name="Percent">Charge remaining, or null when the device did not answer.</param>
/// <param name="Charging">True while on the cable or dock; null when the device cannot say.</param>
/// <param name="Online">False for a wireless device that is powered down or out of range.</param>
public sealed record BatteryReading(double? Percent, bool? Charging, bool Online);

/// <summary>
/// Reads battery from the wireless peripherals whose protocols are known.
///
/// Each vendor speaks its own language over HID and there is no common standard to lean on
/// — the HID battery usage page exists but neither of these devices populates it. The
/// protocols here are the documented, widely used ones: Razer's is the report OpenRazer and
/// razer-cli send, and the Arctis exchange is the one HeadsetControl performs.
///
/// Every exchange is a <b>read</b>. Nothing here sets a setting on anyone's hardware, which
/// matters more than usual: the same channel that reports a headset's charge also carries
/// its sidetone and equaliser, and a wrong byte would silently reconfigure the device.
/// </summary>
public static class PeripheralBattery
{
    public const ushort RazerVendor = 0x1532;
    public const ushort SteelSeriesVendor = 0x1038;

    // ------------------------------------------------------------------------ Razer

    /// <summary>
    /// Razer's report: 90 bytes plus a leading report id, with an XOR checksum over the
    /// body. Command class 0x07 is power; 0x80 asks for the level and 0x84 for whether it
    /// is charging.
    ///
    /// The control interface is identified by its feature report length rather than by a
    /// hardcoded path or interface number, because those differ per model while the report
    /// size is what the protocol itself fixes.
    /// </summary>
    private const int RazerReportLength = 91;

    public static BatteryReading? ReadRazer(IReadOnlyList<HidInterface> interfaces, ushort pid)
    {
        var control = interfaces.FirstOrDefault(i =>
            i.Vid == RazerVendor && i.Pid == pid && i.FeatureLength == RazerReportLength);

        if (control is null) return null;

        var level = RazerQuery(control.Path, 0x07, 0x80);
        if (level is null) return null;

        var charging = RazerQuery(control.Path, 0x07, 0x84);

        // Scaled from 0-255. This is the convention every open implementation of this
        // protocol uses; the device reports a byte, not a percentage.
        return new BatteryReading(
            Percent: Math.Round(level.Value / 255.0 * 100, 1),
            Charging: charging is { } c ? c > 0 : null,
            Online: true);
    }

    /// <summary>The one argument byte a power query returns, or null if it did not answer.</summary>
    private static byte? RazerQuery(string path, byte commandClass, byte command)
    {
        var request = new byte[RazerReportLength];

        // 0x3f is the transaction id wireless models answer on. A wrong one is refused
        // rather than misread — the device replies with a failure status.
        request[2] = 0x3f;
        request[6] = 0x02;          // argument bytes that follow
        request[7] = commandClass;
        request[8] = command;

        byte crc = 0;
        for (var i = 3; i <= 88; i++) crc ^= request[i];
        request[89] = crc;

        var reply = HidDevices.Feature(path, request, RazerReportLength);
        if (reply is null) return null;

        // The reply echoes the class and command it is answering, so a response left over
        // from a different query is not mistaken for this one's.
        if (reply[1] != 0x02 || reply[7] != commandClass || reply[8] != command) return null;

        return reply[10];
    }

    // ------------------------------------------------------------------ SteelSeries

    /// <summary>
    /// The Arctis exchange: ask whether the headset is online, then ask for its level.
    ///
    /// The level is a 0-4 scale rather than a percentage — the device reports what it shows
    /// as four bars — so it is mapped up. That is genuinely all the precision there is, and
    /// presenting it as a percentage is what the vendor's own software does too.
    ///
    /// The status handshake is not skippable: a headset that is switched off still leaves
    /// its base station enumerated, and the base answers the battery question with a stale
    /// number. Asking first is the difference between "off" and "flat".
    /// </summary>
    private const byte HeadsetOnline = 0x04;
    private const byte HeadsetOffline = 0x02;

    public static BatteryReading? ReadArctis(IReadOnlyList<HidInterface> interfaces, ushort pid)
    {
        // The vendor-defined page, which is the control channel. The audio interfaces on
        // the same device answer nothing.
        var control = interfaces.FirstOrDefault(i =>
            i.Vid == SteelSeriesVendor && i.Pid == pid &&
            i.UsagePage == 0xFF00 && i.OutputLength > 0 && i.InputLength > 0);

        if (control is null) return null;

        var status = Exchange(control, [0x41, 0xAA]);
        if (status is null) return null;
        if (status == HeadsetOffline) return new BatteryReading(null, null, Online: false);
        if (status != HeadsetOnline) return null;

        var level = Exchange(control, [0x40, 0xAA]);
        if (level is null || level > 4) return null;

        return new BatteryReading(
            Percent: level.Value * 100.0 / 4,
            Charging: null,     // the base station does not report this
            Online: true);
    }

    private static byte? Exchange(HidInterface control, byte[] request)
    {
        var reply = HidDevices.Interrupt(
            control.Path, request, control.InputLength, control.OutputLength, ArctisTimeoutMs);

        // Byte 0 is the report id; the answer is the first byte of the payload.
        return reply is null ? null : reply[1];
    }

    private const int ArctisTimeoutMs = 900;
}
