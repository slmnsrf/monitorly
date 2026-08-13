using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Cutout.Diagnostics;
using Cutout.Interop;
using Cutout.Providers;
using Cutout.Theming;

namespace Cutout.Shell;

/// <summary>One entry in a popover's action list.</summary>
/// <param name="Detail">
/// One line under the label, for a list where the labels alone are not enough to choose
/// between. The eleven ambient presets are the case: "aurora / dunes / swirl" asks the user
/// to pick between eleven words and find out what they meant by trying each one on a band
/// they are already looking at.
/// </param>
public sealed record PopoverAction(
    string Label, string Glyph, Action Invoke, bool IsWidgetAuthored = false, string? Detail = null);

/// <summary>
/// Contextual UI for a clicked widget.
///
/// This exists as a separate window for a structural reason: a 140px band has no room
/// for a menu, and clipping contextual UI to the reserved region would make the feature
/// useless. Being a separate window also resolves the keyboard problem — the panel stays
/// permanently non-activating (clicking it never interrupts what you were doing), while
/// this window <i>is</i> activatable and can hold focus.
///
/// It is an owned window of the panel so the panel's fullscreen-policy ReassertTopmost
/// cannot reorder itself above its own popover.
/// </summary>
public partial class PopoverWindow : Window
{
    private readonly WidgetTile _tile;
    private ThemeTokens _theme;

    public PopoverWindow(WidgetTile tile, ThemeTokens theme, IReadOnlyList<PopoverAction> actions)
    {
        _tile = tile;
        _theme = theme;

        InitializeComponent();
        ApplyTheme(theme);
        Populate(actions);

        // Escape is the fast dismissal; click-outside is handled by the owner, because
        // a non-activating panel never generates the focus-loss event this window would
        // otherwise rely on.
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not Key.Escape) return;
            e.Handled = true;
            _closing = true;
            try { Close(); } catch (InvalidOperationException) { /* already closing */ }
        };

        // Deactivation cannot be the primary dismissal, and cannot be trusted
        // immediately.
        //
        // The owner panel is WS_EX_NOACTIVATE, so the click that opened this window
        // never moved focus anywhere. WPF therefore raises Deactivated during the very
        // Show() that creates the popover, and an unguarded handler closes it before it
        // is ever painted. Only honour deactivation once the window has genuinely been
        // activated and had time to settle.
        Activated += (_, _) =>
        {
            _activatedAt = DateTime.UtcNow;
            _hasActivated = true;
        };

        Deactivated += (_, _) => Dismiss();
    }

    private bool _hasActivated;
    private bool _closing;
    private DateTime _activatedAt;

    /// <summary>
    /// Idempotent close. Deactivated can fire again <i>during</i> teardown — WPF raises
    /// WM_ACTIVATE while the window is already closing — and calling Close() twice
    /// throws InvalidOperationException, which surfaced as an unhandled dispatcher
    /// exception on every dismissal.
    /// </summary>
    public void Dismiss()
    {
        if (_closing) return;
        if (!_hasActivated) return;
        if (DateTime.UtcNow - _activatedAt < TimeSpan.FromMilliseconds(350)) return;

        _closing = true;
        try { Close(); }
        catch (InvalidOperationException ex) { Log.Debug($"Popover already closing: {ex.Message}"); }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        base.OnClosing(e);
    }

    private void ApplyTheme(ThemeTokens theme)
    {
        ThemeService.Apply(Resources, theme, horizontal: false);

        // The popover is opaque chrome, so it wants a solid background even when the
        // template's card surface is transparent (Ambient).
        Resources["Theme.Background"] = new SolidColorBrush(theme.Background);
    }

    private void Populate(IReadOnlyList<PopoverAction> actions)
    {
        TitleText.Text = _theme.UppercaseLabels ? _tile.Label.ToUpperInvariant() : _tile.Label;
        ValueText.Text = _tile.DisplayValue;
        ValueText.Foreground = _tile.ValueBrush;
        UnitText.Text = _tile.Unit;
        StaleText.Visibility = _tile.Stale ? Visibility.Visible : Visibility.Collapsed;

        var age = DateTimeOffset.UtcNow - _tile.LastUpdated;
        SourceText.Text = _tile.LastUpdated == default
            ? _tile.SourceDescription
            : $"{_tile.SourceDescription} · {Describe(age)}";

        // A cell with no reading gets no reading panel.
        //
        // The ambient cell is the case: it plays an animation and reports no value at all,
        // so the number, the unit, the chart and the range read "—" and "collecting…" above
        // the list of animations that is the entire reason the menu opened. An empty chart is
        // not information about a widget that has nothing to chart.
        if (!_tile.HasReading)
        {
            ValueRow.Visibility = Visibility.Collapsed;
            SparkFrame.Visibility = Visibility.Collapsed;
            RangeRow.Visibility = Visibility.Collapsed;
            SourceText.Visibility = Visibility.Collapsed;
        }
        else
        {
            DrawSparkline();
        }

        foreach (var action in actions)
        {
            var button = new Button
            {
                Style = (Style)FindResource("ActionButton"),
                Content = BuildActionContent(action)
            };
            button.Click += (_, _) =>
            {
                Close();
                try { action.Invoke(); }
                catch (Exception ex) { Log.Error($"Popover action '{action.Label}' failed", ex); }
            };
            ActionsHost.Children.Add(button);
        }
    }

    /// <summary>
    /// Widget-authored actions are visually distinguished from host actions. Without
    /// that separation a widget could title its action "Open settings" and phish a
    /// click in host chrome.
    /// </summary>
    private UIElement BuildActionContent(PopoverAction action)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };

        // A detail line turns the row into two, with the label and the description sharing
        // the column the label alone would have used. Built by recursion rather than by a
        // branch through the whole method: the top row is exactly the row this builds
        // without a detail, and duplicating it to add a line under it is how the two drift.
        if (action.Detail is { Length: > 0 } detail)
        {
            var stacked = new StackPanel();
            stacked.Children.Add(BuildActionContent(action with { Detail = null }));
            stacked.Children.Add(new TextBlock
            {
                Text = detail,
                FontSize = 10.5,
                Margin = new Thickness(22, 1, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Opacity = 0.65,
                Foreground = new SolidColorBrush(_theme.InkDim)
            });
            return stacked;
        }

        row.Children.Add(new TextBlock
        {
            Text = action.Glyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 12,
            Width = 22,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(_theme.InkDim)
        });

        row.Children.Add(new TextBlock
        {
            Text = action.Label,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(_theme.Ink)
        });

        if (action.IsWidgetAuthored)
        {
            row.Children.Add(new TextBlock
            {
                Text = "widget",
                FontSize = 9,
                Margin = new Thickness(8, 1, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.6,
                Foreground = new SolidColorBrush(_theme.InkDim)
            });
        }

        return row;
    }

    private static string Describe(TimeSpan age) => age.TotalSeconds switch
    {
        < 2 => "just now",
        < 60 => $"{(int)age.TotalSeconds}s ago",
        < 3600 => $"{(int)age.TotalMinutes}m ago",
        _ => $"{(int)age.TotalHours}h ago"
    };

    /// <summary>
    /// Draws the value history. Scaled to the observed range rather than the widget's
    /// configured min/max: a CPU sitting between 4% and 9% would be a flat line against
    /// a 0-100 axis, which tells the user nothing.
    /// </summary>
    private void DrawSparkline()
    {
        var samples = _tile.History.ToArray();
        SparkCanvas.Children.Clear();

        if (samples.Length < 2)
        {
            MinText.Text = "collecting…";
            return;
        }

        var min = samples.Min();
        var max = samples.Max();
        if (Math.Abs(max - min) < 1e-9) { max = min + 1; }

        // A little headroom so the line never sits on the frame.
        var pad = (max - min) * 0.12;
        min -= pad;
        max += pad;

        MinText.Text = Units.Format(samples.Min(), ValueKindOf());
        MaxText.Text = $"peak {Units.Format(samples.Max(), ValueKindOf())} {_tile.Unit}";

        const double height = 56;
        var width = Width - 28 - 28;   // window width minus shadow margin and padding

        var points = new PointCollection(samples.Length);
        for (var i = 0; i < samples.Length; i++)
        {
            var x = width * i / (samples.Length - 1.0);
            var y = height - (samples[i] - min) / (max - min) * height;
            points.Add(new Point(x, y));
        }

        var stroke = _tile.MeterBrush;

        // Fill under the curve, then the curve itself.
        var areaPoints = new PointCollection(points) { new(width, height), new(0, height) };
        SparkCanvas.Children.Add(new Polygon
        {
            Points = areaPoints,
            Fill = new SolidColorBrush(((SolidColorBrush)stroke).Color) { Opacity = 0.16 }
        });

        SparkCanvas.Children.Add(new Polyline
        {
            Points = points,
            Stroke = stroke,
            StrokeThickness = 1.5,
            StrokeLineJoin = PenLineJoin.Round
        });

        // Head marker: where the series is right now.
        var last = points[^1];
        var dot = new Ellipse { Width = 5, Height = 5, Fill = stroke };
        Canvas.SetLeft(dot, last.X - 2.5);
        Canvas.SetTop(dot, last.Y - 2.5);
        SparkCanvas.Children.Add(dot);
    }

    private ValueKind ValueKindOf() => _tile.Unit switch
    {
        "%" => ValueKind.Percentage,
        "°C" => ValueKind.Temperature,
        "W" => ValueKind.Watts,
        "MB" => ValueKind.Megabytes,
        "GB" => ValueKind.Gigabytes,
        _ => ValueKind.Number
    };

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // Tool window so the popover never appears in Alt+Tab either.
        var hwnd = new WindowInteropHelper(this).Handle;
        var ex = NativeMethods.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE);
        ex |= Win32.WS_EX_TOOLWINDOW;
        ex &= ~Win32.WS_EX_APPWINDOW;
        NativeMethods.SetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE, ex);
    }

    /// <summary>
    /// Positions the popover adjacent to the clicked widget, flipping to stay on the
    /// same monitor's work area. Uses physical pixels converted to DIP because the
    /// panel and the popover can be on displays with different scale factors.
    /// </summary>
    public void PositionNear(RECT anchorPx, PanelEdge edge, MonitorInfo monitor)
    {
        UpdateLayout();
        var scale = monitor.Scale;
        var w = ActualWidth > 0 ? ActualWidth : Width;
        var h = ActualHeight > 0 ? ActualHeight : 220;

        var anchorDipX = anchorPx.Left / scale;
        var anchorDipY = anchorPx.Top / scale;
        var anchorW = anchorPx.Width / scale;
        var anchorH = anchorPx.Height / scale;

        double left, top;
        switch (edge)
        {
            case PanelEdge.Right:
                left = anchorDipX - w + 12;
                top = anchorDipY + anchorH / 2 - h / 2;
                break;
            case PanelEdge.Left:
                left = anchorDipX + anchorW - 12;
                top = anchorDipY + anchorH / 2 - h / 2;
                break;
            case PanelEdge.Bottom:
                left = anchorDipX + anchorW / 2 - w / 2;
                top = anchorDipY - h + 12;
                break;
            default:   // Top
                left = anchorDipX + anchorW / 2 - w / 2;
                top = anchorDipY + anchorH - 12;
                break;
        }

        // Clamp into the monitor's work area so the popover is never partly offscreen.
        var waLeft = monitor.WorkArea.Left / scale;
        var waTop = monitor.WorkArea.Top / scale;
        var waRight = monitor.WorkArea.Right / scale;
        var waBottom = monitor.WorkArea.Bottom / scale;

        Left = Math.Clamp(left, waLeft, Math.Max(waLeft, waRight - w));
        Top = Math.Clamp(top, waTop, Math.Max(waTop, waBottom - h));
    }
}
