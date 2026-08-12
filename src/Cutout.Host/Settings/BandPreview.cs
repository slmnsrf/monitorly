using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cutout.Config;
using Cutout.Widgets;

namespace Cutout.Settings;

/// <summary>
/// The band, drawn to its own proportions.
///
/// A column of percentages is a description of a picture, and the picture is small enough
/// to just draw — so the numbers stop needing a heading to explain them. It also shows the
/// three things the numbers cannot: which cell is which, where the slack ends up when the
/// shares do not reach a hundred, and what happens when they go past it.
///
/// Always laid out left to right, whichever edge the band is on, with the caption naming
/// the direction. The monitor map sitting directly above already says which way the band
/// runs; a second, taller, eight-row-deep version of that here bought nothing and left
/// every label too cramped to read.
/// </summary>
public sealed class BandPreview : Border
{
    private readonly Grid _track = new();

    public BandPreview()
    {
        Background = null;
        Child = _track;
        SnapsToDevicePixels = true;
    }

    /// <param name="faces">One short name per cell, in config order.</param>
    public void Show(PanelConfig panel, IReadOnlyList<string> faces, ResourceDictionary tokens)
    {
        _track.ColumnDefinitions.Clear();
        _track.Children.Clear();

        var shares = BandShares.Effective([.. panel.Widgets.Select(w => w.Percent)], panel.Align);
        if (shares.Length == 0) return;

        var bare = Math.Max(0, 100 - shares.Sum());

        // Where the slack sits is the whole point of the alignment control, so the preview
        // has to put it where the band will: before the cells, split around them, or after.
        var (leading, trailing) = (panel.Align ?? "start").ToLowerInvariant() switch
        {
            "center" => (bare / 2, bare / 2),
            "end" => (bare, 0d),
            _ => (0d, bare)
        };

        if (leading > 0.01) AddBare(leading, tokens);

        for (var i = 0; i < shares.Length; i++)
        {
            // A cell squeezed below about a fiftieth of the band has no room for a name, so
            // it gets its ordinal alone rather than a name clipped to one letter.
            AddCell(i + 1, i < faces.Count ? faces[i] : "", shares[i], tokens);
        }

        if (trailing > 0.01) AddBare(trailing, tokens);
    }

    private void AddCell(int ordinal, string face, double share, ResourceDictionary tokens)
    {
        var body = new StackPanel { Margin = new Thickness(7, 6, 5, 6) };

        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(Chip(ordinal, tokens));
        head.Children.Add(new TextBlock
        {
            Text = face,
            FontSize = 11.5,
            Foreground = tokens["Ink"] as Brush,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        body.Children.Add(head);
        body.Children.Add(new TextBlock
        {
            Text = Percent(share),
            Style = tokens["Mono"] as Style,
            FontSize = 11,
            Margin = new Thickness(0, 4, 0, 0),
            Foreground = tokens["InkDim"] as Brush
        });

        Add(new Border
        {
            Background = tokens["Sunken"] as Brush,
            BorderBrush = tokens["Rule"] as Brush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            ClipToBounds = true,
            Child = body
        }, share);
    }

    /// <summary>The part of the band no cell claims. Named, not left as an unexplained gap.</summary>
    private void AddBare(double share, ResourceDictionary tokens)
    {
        var label = new TextBlock
        {
            Text = Percent(share),
            Style = tokens["Mono"] as Style,
            FontSize = 10.5,
            Foreground = tokens["InkFaint"] as Brush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        Add(new Border
        {
            BorderBrush = tokens["RuleSoft"] as Brush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            ClipToBounds = true,
            ToolTip = "Band left bare. Raise the shares to fill it.",
            Child = label
        }, share);
    }

    private void Add(UIElement segment, double share)
    {
        // Star widths are proportions, which is exactly what a share is — so the preview
        // is laid out by the same quantity it is describing rather than by a pixel sum
        // that would need recomputing on every resize.
        _track.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(Math.Max(0.4, share), GridUnitType.Star)
        });

        if (segment is FrameworkElement fe && _track.ColumnDefinitions.Count > 1)
            fe.Margin = new Thickness(4, 0, 0, 0);

        Grid.SetColumn(segment, _track.ColumnDefinitions.Count - 1);
        _track.Children.Add(segment);
    }

    /// <summary>
    /// A cell's number. Shared with the rows beneath the preview so a segment and its row
    /// are recognisably the same cell — the only thing tying the two halves together.
    /// </summary>
    public static Border Chip(int ordinal, ResourceDictionary tokens) => new()
    {
        Background = tokens["AccentDim"] as Brush,
        CornerRadius = new CornerRadius(4),
        Width = 16,
        Height = 16,
        Child = new TextBlock
        {
            Text = ordinal.ToString(),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = tokens["Accent"] as Brush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        }
    };

    /// <summary>Whole numbers stay whole: "20 %" reads as a share, "20.0 %" as a measurement.</summary>
    public static string Percent(double share) => $"{share:0.#} %";
}
