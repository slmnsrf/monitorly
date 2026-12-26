using System.Windows.Media;

namespace Cutout.Theming;

/// <summary>How far one opaque colour stands out from another, as WCAG 2 measures it.</summary>
public static class Contrast
{
    /// <summary>1 for the same colour, 21 for black on white. Text wants 4.5 or more.</summary>
    public static double Ratio(Color a, Color b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>
    /// Black or white, whichever reads better on a fill.
    ///
    /// An accent can be anything: fluent takes whatever Windows is set to. White was written
    /// on all of them, which on instrument's cyan is a ratio of 1.95. Pure black rather than
    /// a softer one, because only the two extremes together clear 4.5 on every possible fill.
    /// </summary>
    public static Color InkOn(Color fill) =>
        Ratio(Colors.White, fill) >= Ratio(Colors.Black, fill) ? Colors.White : Colors.Black;

    /// <summary>A translucent colour as it looks on an opaque one.</summary>
    public static Color Over(Color top, Color bottom)
    {
        byte Mix(byte t, byte b) => (byte)Math.Round((t * top.A + b * (255 - top.A)) / 255.0);
        return Color.FromRgb(Mix(top.R, bottom.R), Mix(top.G, bottom.G), Mix(top.B, bottom.B));
    }

    /// <summary>
    /// The colour itself where it stands out enough, or the nearest tint or shade of it
    /// that does. For a colour the user picked for something other than this band.
    /// </summary>
    public static Color Readable(Color colour, Color on, double atLeast)
    {
        var towards = InkOn(on);
        for (var step = 0; step <= 20; step++)
        {
            var candidate = Over(Color.FromArgb((byte)(step * 255 / 20), towards.R, towards.G, towards.B), colour);
            if (Ratio(candidate, on) >= atLeast) return candidate;
        }

        return towards;
    }

    private static double Luminance(Color c)
    {
        static double Linear(byte channel)
        {
            var v = channel / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
    }
}
