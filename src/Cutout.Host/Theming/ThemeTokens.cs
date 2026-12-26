using System.Windows;
using System.Windows.Media;

namespace Cutout.Theming;

/// <summary>
/// The complete visual vocabulary of a panel, as data.
///
/// A <b>theme</b> is these token values — a live binding. Changing it recolours and
/// retypes everything and never touches layout.
///
/// A <b>template</b> is a theme plus a default layout, a default widget selection,
/// per-widget presentation variants and a motion identity — a starting point applied
/// once, after which the user owns the result. See <see cref="Template"/>.
///
/// Keeping this as a record rather than a pile of XAML resources is what lets templates
/// be authored, serialised, user-edited and diffed.
/// </summary>
public sealed record ThemeTokens
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Description { get; init; } = "";

    // ---------------------------------------------------------------- colour

    public Color Background { get; init; }
    public Color Surface { get; init; }
    public Color SurfaceEdge { get; init; }
    public Color Ink { get; init; }
    public Color InkDim { get; init; }
    public Color Accent { get; init; }

    /// <summary>Threshold colours. Conditional colour is the most requested
    /// customization in every monitoring tool; it must be a token, not a widget hack.</summary>
    public Color Ok { get; init; }
    public Color Warn { get; init; }
    public Color Critical { get; init; }

    /// <summary>Track behind a meter fill.</summary>
    public Color MeterTrack { get; init; }

    // ------------------------------------------------------------ typography

    public string FontFamily { get; init; } = "Segoe UI Variable Text, Segoe UI";
    public string NumericFontFamily { get; init; } = "Segoe UI Variable Display, Segoe UI";
    public double LabelSize { get; init; } = 11;
    public double ValueSize { get; init; } = 26;
    public double UnitSize { get; init; } = 12;
    public FontWeight LabelWeight { get; init; } = FontWeights.SemiBold;
    public FontWeight ValueWeight { get; init; } = FontWeights.Light;

    /// <summary>
    /// Weight of the big number in an HTML widget. Apart from <see cref="ValueWeight"/>,
    /// which is the native tiles' and is as thin as 100: thin strokes lose contrast that the
    /// colours alone would have had.
    /// </summary>
    public int WidgetValueWeight { get; init; } = 200;

    /// <summary>Labels rendered in caps. Instrument and Terminal do; Ambient does not.</summary>
    public bool UppercaseLabels { get; init; } = true;

    /// <summary>
    /// Tabular (fixed-width) figures. Without this every changing digit reflows the
    /// number, which on an always-visible panel reads as jitter.
    /// </summary>
    public bool TabularFigures { get; init; } = true;

    // --------------------------------------------------------------- metrics

    public double CornerRadius { get; init; } = 10;
    public double CardPadding { get; init; } = 12;
    public double Gap { get; init; } = 8;
    public double MeterThickness { get; init; } = 4;
    public double BorderThickness { get; init; } = 1;

    /// <summary>Card fill and border drawn at all. Ambient is chromeless.</summary>
    public bool ShowCardChrome { get; init; } = true;

    // ---------------------------------------------------------------- motion

    /// <summary>
    /// Value transition duration. Terminal snaps (zero) by identity; Fluent tweens.
    /// Motion identity is one of the things separating a template from a recolour.
    /// </summary>
    public TimeSpan ValueTransition { get; init; } = TimeSpan.FromMilliseconds(220);

    public TimeSpan HoverFadeIn { get; init; } = TimeSpan.FromMilliseconds(120);

    /// <summary>
    /// Delay before hover affordances appear. Without it the panel shimmers every time
    /// the cursor merely transits it on the way to the desktop.
    /// </summary>
    public TimeSpan HoverDelay { get; init; } = TimeSpan.FromMilliseconds(150);

    public SolidColorBrush BrushOf(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
