using System.Windows;
using System.Windows.Media;
using Cutout.Diagnostics;
using Microsoft.Win32;

namespace Cutout.Theming;

/// <summary>
/// A template is a theme plus layout intent. Applied once; the user owns the result
/// afterwards. Switching a <i>theme</i> recolours live and never touches layout.
/// </summary>
public sealed record Template
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required ThemeTokens Tokens { get; init; }

    /// <summary>Preferred widget presentation when the band is thick enough.</summary>
    public string PreferredVariant { get; init; } = "full";

    /// <summary>Addresses a fresh panel from this template shows by default.</summary>
    public IReadOnlyList<string> DefaultAddresses { get; init; } = [];
}

public static class Templates
{
    /// <summary>
    /// Windows-native look. Default deliberately: Cutout draws a permanent band beside
    /// the taskbar, and looking native there is the difference between "part of my
    /// system" and "a mod I installed". Follows the user's accent colour and their
    /// light/dark setting rather than imposing a palette.
    /// </summary>
    public static Template Fluent(bool dark, Color accent) => new()
    {
        Id = "fluent",
        Name = "Fluent",
        Description = "Follows your Windows accent colour and light/dark setting.",
        DefaultAddresses =
        [
            "system:cpu.load", "system:memory.usedPercent",
            "sensor:gpu.gpu-core.load", "sensor:gpu.gpu-core.temperature",
            "system:net.downMbps", "system:disk.system.usedPercent"
        ],
        Tokens = new ThemeTokens
        {
            Id = "fluent",
            Name = "Fluent",
            Background = dark ? FluentDark : FluentLight,
            Surface = FluentCard(dark),
            SurfaceEdge = dark ? Argb(0x2E, 0xFF, 0xFF, 0xFF) : Argb(0x2E, 0x00, 0x00, 0x00),
            Ink = dark ? Rgb(0xFF, 0xFF, 0xFF) : Rgb(0x1A, 0x1A, 0x1A),
            InkDim = dark ? Argb(0xC5, 0xFF, 0xFF, 0xFF) : Argb(0xAC, 0x00, 0x00, 0x00),

            // Whatever Windows is set to, moved only as far as it takes to be read here.
            Accent = Contrast.Readable(
                accent, Contrast.Over(FluentCard(dark), dark ? FluentDark : FluentLight), 4.5),

            // Windows keeps two sets of these for the same reason: a gold that warns on dark
            // grey is not there at all on white.
            Ok = dark ? Rgb(0x6C, 0xCB, 0x5F) : Rgb(0x0F, 0x7B, 0x0F),
            Warn = dark ? Rgb(0xFF, 0xB9, 0x00) : Rgb(0x8F, 0x53, 0x00),
            Critical = dark ? Rgb(0xFF, 0x7A, 0x80) : Rgb(0xC4, 0x2B, 0x1C),
            MeterTrack = dark ? Argb(0x2E, 0xFF, 0xFF, 0xFF) : Argb(0x2E, 0x00, 0x00, 0x00),
            FontFamily = "Segoe UI Variable Text, Segoe UI",
            NumericFontFamily = "Segoe UI Variable Display, Segoe UI",
            LabelSize = 11,
            ValueSize = 26,
            // Segoe UI Variable's SemiLight. WPF's FontWeights has no named constant
            // for 350, but the OpenType weight resolves correctly on a variable font.
            ValueWeight = FontWeight.FromOpenTypeWeight(350),
            WidgetValueWeight = 350,
            UppercaseLabels = false,
            CornerRadius = 8,
            CardPadding = 12,
            Gap = 8,
            MeterThickness = 3,
            ValueTransition = TimeSpan.FromMilliseconds(220)
        }
    };

    // Windows' own window and card colours.
    private static readonly Color FluentDark = Rgb(0x20, 0x20, 0x20);
    private static readonly Color FluentLight = Rgb(0xF3, 0xF3, 0xF3);
    private static Color FluentCard(bool dark) =>
        dark ? Argb(0x0D, 0xFF, 0xFF, 0xFF) : Argb(0xB3, 0xFF, 0xFF, 0xFF);

    /// <summary>Dense and technical. Hairlines, tabular figures, no wasted space.</summary>
    public static Template Instrument() => new()
    {
        Id = "instrument",
        Name = "Instrument",
        Description = "Dense technical readout. Hairline rules, tabular figures.",
        DefaultAddresses =
        [
            "system:cpu.load", "sensor:gpu.gpu-core.load", "sensor:gpu.gpu-core.temperature",
            "sensor:gpu.gpu-package.power", "sensor:gpu.gpu-memory-used.smalldata",
            "system:memory.usedPercent", "system:net.downMbps", "system:net.upMbps"
        ],
        Tokens = new ThemeTokens
        {
            Id = "instrument",
            Name = "Instrument",
            Background = Rgb(0x0A, 0x0C, 0x10),
            Surface = Rgb(0x10, 0x13, 0x19),
            SurfaceEdge = Rgb(0x3A, 0x45, 0x58),
            Ink = Rgb(0xDF, 0xE7, 0xF2),
            InkDim = Rgb(0xA3, 0xB0, 0xC2),
            Accent = Rgb(0x54, 0xC7, 0xEC),
            Ok = Rgb(0x4C, 0xC3, 0x8A),
            Warn = Rgb(0xE0, 0xA0, 0x30),
            Critical = Rgb(0xFF, 0x70, 0x70),
            MeterTrack = Rgb(0x2F, 0x3A, 0x4A),
            FontFamily = "Consolas, Cascadia Mono, Segoe UI",
            NumericFontFamily = "Consolas, Cascadia Mono",
            LabelSize = 10,
            ValueSize = 22,
            UnitSize = 10,
            ValueWeight = FontWeights.Normal,
            WidgetValueWeight = 350,
            UppercaseLabels = true,
            CornerRadius = 2,
            CardPadding = 9,
            Gap = 5,
            MeterThickness = 2,
            BorderThickness = 1,
            ValueTransition = TimeSpan.FromMilliseconds(90)
        }
    };

    /// <summary>Monochrome phosphor. Values snap rather than tween, by identity.</summary>
    public static Template Terminal() => new()
    {
        Id = "terminal",
        Name = "Terminal",
        Description = "Monochrome phosphor. Values snap, nothing eases.",
        DefaultAddresses =
        [
            "system:cpu.load", "system:memory.usedPercent",
            "sensor:gpu.gpu-core.load", "system:net.downMbps", "system:uptime.text"
        ],
        Tokens = new ThemeTokens
        {
            Id = "terminal",
            Name = "Terminal",
            Background = Rgb(0x00, 0x0A, 0x00),
            Surface = Rgb(0x00, 0x14, 0x00),
            SurfaceEdge = Rgb(0x0F, 0x36, 0x0F),
            Ink = Rgb(0x5B, 0xF5, 0x70),
            InkDim = Rgb(0x2C, 0x8A, 0x38),
            Accent = Rgb(0x5B, 0xF5, 0x70),
            Ok = Rgb(0x5B, 0xF5, 0x70),
            Warn = Rgb(0xE5, 0xE3, 0x50),
            Critical = Rgb(0xFF, 0x5F, 0x5F),
            MeterTrack = Rgb(0x0C, 0x2A, 0x0C),
            FontFamily = "Cascadia Mono, Consolas",
            NumericFontFamily = "Cascadia Mono, Consolas",
            LabelSize = 10,
            ValueSize = 20,
            UnitSize = 10,
            ValueWeight = FontWeights.Normal,
            UppercaseLabels = true,
            CornerRadius = 0,
            CardPadding = 8,
            Gap = 4,
            MeterThickness = 8,
            ValueTransition = TimeSpan.Zero,   // snaps, by identity
            HoverFadeIn = TimeSpan.Zero
        }
    };

    /// <summary>
    /// Calm surface, not a perf HUD. Large type, generous space, no card chrome, and a
    /// deliberately different widget selection — Ambient with a per-core CPU grid would
    /// just be Fluent with a bigger font.
    /// </summary>
    public static Template Ambient() => new()
    {
        Id = "ambient",
        Name = "Ambient",
        Description = "Calm and spacious. Clock-led, minimal meters, slow motion.",
        PreferredVariant = "full",
        DefaultAddresses = ["system:clock.time", "system:clock.date", "system:uptime.text"],
        Tokens = new ThemeTokens
        {
            Id = "ambient",
            Name = "Ambient",
            Background = Rgb(0x12, 0x10, 0x18),
            Surface = Argb(0x00, 0x00, 0x00, 0x00),
            SurfaceEdge = Argb(0x00, 0x00, 0x00, 0x00),
            Ink = Rgb(0xEC, 0xE6, 0xF2),
            InkDim = Argb(0x77, 0xEC, 0xE6, 0xF2),
            Accent = Rgb(0xB9, 0x9C, 0xE8),
            Ok = Rgb(0x8F, 0xD1, 0xA8),
            Warn = Rgb(0xE8, 0xC4, 0x8F),
            Critical = Rgb(0xE8, 0x92, 0x92),
            MeterTrack = Argb(0x22, 0xFF, 0xFF, 0xFF),
            FontFamily = "Segoe UI Variable Display, Segoe UI",
            NumericFontFamily = "Segoe UI Variable Display, Segoe UI",
            LabelSize = 11,
            ValueSize = 34,
            UnitSize = 13,
            LabelWeight = FontWeights.Normal,
            ValueWeight = FontWeights.Thin,
            UppercaseLabels = false,
            CornerRadius = 14,
            CardPadding = 16,
            Gap = 14,
            MeterThickness = 2,
            BorderThickness = 0,
            ShowCardChrome = false,
            ValueTransition = TimeSpan.FromMilliseconds(600),
            HoverFadeIn = TimeSpan.FromMilliseconds(220)
        }
    };

    public static IReadOnlyList<Template> All() =>
    [
        Fluent(SystemTheme.IsDark(), SystemTheme.AccentShade(SystemTheme.IsDark())),
        Instrument(),
        Terminal(),
        Ambient()
    ];

    public static Template ById(string? id) =>
        All().FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? Fluent(SystemTheme.IsDark(), SystemTheme.AccentShade(SystemTheme.IsDark()));

    private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);
    private static Color Argb(byte a, byte r, byte g, byte b) => Color.FromArgb(a, r, g, b);
}

/// <summary>
/// Reads the user's actual Windows personalisation. Fluent is only worth having if it
/// genuinely tracks the system, so these are read from the live settings rather than
/// approximated.
/// </summary>
public static class SystemTheme
{
    private const string PersonalizeKey =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static bool IsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            // AppsUseLightTheme: 0 = dark, 1 = light. Absent means light.
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch (Exception ex)
        {
            Log.Debug($"Could not read the system theme: {ex.Message}");
            return true;
        }
    }

    /// <summary>
    /// The accent as Windows' own apps draw it: two steps lighter on dark, one darker on
    /// light. The colour picked in Settings is meant for large fills and is often too deep to
    /// be read on either.
    /// </summary>
    public static Color AccentShade(bool dark)
    {
        try
        {
            // Eight RGBA entries, lightest first, with the picked colour fourth.
            using var key = Registry.CurrentUser.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Accent");
            if (key?.GetValue("AccentPalette") is byte[] { Length: >= 32 } palette)
            {
                var at = (dark ? 1 : 4) * 4;
                return Color.FromRgb(palette[at], palette[at + 1], palette[at + 2]);
            }
        }
        catch (Exception ex)
        {
            Log.Debug($"Could not read the accent palette: {ex.Message}");
        }

        return AccentColor();
    }

    public static Color AccentColor()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\DWM");
            if (key?.GetValue("AccentColor") is int raw)
            {
                // DWM stores AABBGGRR, not AARRGGBB.
                var bytes = BitConverter.GetBytes(raw);
                return Color.FromRgb(bytes[0], bytes[1], bytes[2]);
            }
        }
        catch (Exception ex)
        {
            Log.Debug($"Could not read the accent colour: {ex.Message}");
        }

        return Color.FromRgb(0x4C, 0x9A, 0xFF);
    }
}
