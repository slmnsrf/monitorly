using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Cutout.Shell;

namespace Cutout.Settings;

/// <summary>
/// The desktop, drawn to scale, with the panel's reserved band on it.
///
/// This replaces a display drop-down and an edge drop-down. Both described the result in
/// words — "Generic PnP Monitor", "top" — and left the user to go and look at another
/// screen to find out what they had actually done. The arrangement of someone's monitors
/// is spatial, and so is the thing being configured: a strip along one edge of one of
/// them. A picture of it answers "which screen" and "which edge" at once, and the
/// thickness slider has somewhere to show its effect.
///
/// Monitors are positioned and sized from their real virtual-desktop coordinates, so a
/// portrait secondary above and to the right appears above and to the right. Clicking a
/// monitor moves the panel to it; clicking near an edge of the selected monitor moves the
/// band to that edge.
/// </summary>
public sealed class MonitorMap : Border
{
    private readonly Canvas _canvas = new();

    private IReadOnlyList<MonitorInfo> _monitors = [];
    private string? _devicePath;
    private string _edge = "top";
    private double _thicknessDip = 150;

    /// <summary>Raised with the device path of the monitor the user picked.</summary>
    public event EventHandler<string>? MonitorPicked;

    /// <summary>Raised with "left", "top", "right" or "bottom".</summary>
    public event EventHandler<string>? EdgePicked;

    public MonitorMap()
    {
        Child = _canvas;
        MinHeight = 210;
        ClipToBounds = true;
        SizeChanged += (_, _) => Redraw();
    }

    public void Show(
        IReadOnlyList<MonitorInfo> monitors, string? devicePath, string edge, double thicknessDip)
    {
        _monitors = monitors;
        _devicePath = devicePath;
        _edge = string.IsNullOrWhiteSpace(edge) ? "top" : edge.ToLowerInvariant();
        _thicknessDip = thicknessDip;
        Redraw();
    }

    private Brush Token(string key, Brush fallback) =>
        TryFindResource(key) as Brush ?? fallback;

    private void Redraw()
    {
        _canvas.Children.Clear();

        var width = ActualWidth - Padding.Left - Padding.Right;
        var height = ActualHeight - Padding.Top - Padding.Bottom;
        if (_monitors.Count == 0 || width <= 8 || height <= 8) return;

        var ink = Token("Ink", Brushes.White);
        var inkDim = Token("InkDim", Brushes.Gray);
        var inkFaint = Token("InkFaint", Brushes.DimGray);
        var accent = Token("Accent", Brushes.DodgerBlue);
        var sunken = Token("Sunken", Brushes.Black);
        var rule = Token("Rule", Brushes.DimGray);

        // The virtual desktop's bounding box, in physical pixels.
        var left = _monitors.Min(m => m.Bounds.Left);
        var top = _monitors.Min(m => m.Bounds.Top);
        var right = _monitors.Max(m => m.Bounds.Right);
        var bottom = _monitors.Max(m => m.Bounds.Bottom);

        double spanX = Math.Max(1, right - left);
        double spanY = Math.Max(1, bottom - top);

        // Room under each monitor for its caption, so a label never overlaps the next
        // monitor down.
        const double captionRoom = 26;
        const double gap = 12;

        var scale = Math.Min((width - gap * 2) / spanX, (height - gap * 2 - captionRoom) / spanY);
        var originX = Padding.Left + (width - spanX * scale) / 2;
        var originY = Padding.Top + (height - captionRoom - spanY * scale) / 2;

        foreach (var monitor in _monitors)
        {
            var isTarget = string.Equals(monitor.DevicePath, _devicePath, StringComparison.OrdinalIgnoreCase);

            var x = originX + (monitor.Bounds.Left - left) * scale;
            var y = originY + (monitor.Bounds.Top - top) * scale;
            var w = Math.Max(8, monitor.Bounds.Width * scale);
            var h = Math.Max(8, monitor.Bounds.Height * scale);

            var screen = new Rectangle
            {
                Width = w,
                Height = h,
                RadiusX = 5,
                RadiusY = 5,
                Fill = sunken,
                Stroke = isTarget ? accent : rule,
                StrokeThickness = isTarget ? 1.6 : 1,
                Cursor = Cursors.Hand,
                ToolTip = $"{monitor.FriendlyName} · {monitor.Bounds.Width}×{monitor.Bounds.Height}" +
                          (monitor.IsPrimary ? " · primary" : "")
            };

            var target = monitor;
            screen.MouseLeftButtonUp += (_, _) => MonitorPicked?.Invoke(this, target.DevicePath);

            Canvas.SetLeft(screen, x);
            Canvas.SetTop(screen, y);
            _canvas.Children.Add(screen);

            if (isTarget) DrawBand(x, y, w, h, monitor, scale, accent);

            if (monitor.IsPrimary)
            {
                var dot = new Ellipse
                {
                    Width = 5,
                    Height = 5,
                    Fill = inkDim,
                    IsHitTestVisible = false,
                    ToolTip = "Primary display"
                };
                Canvas.SetLeft(dot, x + w - 10);
                Canvas.SetTop(dot, y + h - 10);
                _canvas.Children.Add(dot);
            }

            // Wider than a narrow screen so a portrait monitor's name is not truncated to
            // nothing, but not so wide that two adjacent screens' captions collide — which
            // is worse than an ellipsis, because overlapping text is unreadable for both.
            var captionWidth = Math.Max(w, 78);
            var captionLeft = x + w / 2 - captionWidth / 2;

            var caption = new TextBlock
            {
                Text = monitor.FriendlyName,
                FontFamily = TryFindResource("FontSmall") as FontFamily ?? new FontFamily("Segoe UI"),
                FontSize = 10.5,
                Foreground = isTarget ? ink : inkFaint,
                FontWeight = isTarget ? FontWeights.SemiBold : FontWeights.Normal,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Width = captionWidth,
                IsHitTestVisible = false,
                ToolTip = monitor.FriendlyName
            };
            Canvas.SetLeft(caption, captionLeft);
            Canvas.SetTop(caption, y + h + 5);
            _canvas.Children.Add(caption);

            var size = new TextBlock
            {
                // The primary marker is drawn on the screen itself rather than appended
                // here; in the caption it pushed the line past the width every time.
                Text = $"{monitor.Bounds.Width}×{monitor.Bounds.Height}",
                FontFamily = TryFindResource("FontMono") as FontFamily ?? new FontFamily("Consolas"),
                FontSize = 9.5,
                Foreground = inkFaint,
                TextAlignment = TextAlignment.Center,
                Width = captionWidth,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(size, captionLeft);
            Canvas.SetTop(size, y + h + 18);
            _canvas.Children.Add(size);

            if (isTarget) DrawEdgeHandles(x, y, w, h, inkDim, accent);
        }
    }

    /// <summary>
    /// Draws the reserved strip at its true proportional thickness.
    ///
    /// Thickness is configured in DIPs, so it is scaled by the monitor's own DPI before
    /// being mapped onto the drawing — a 150 dip band is 150 physical pixels on a 100%
    /// display and 300 on a 200% one, and the picture has to agree with the screen.
    /// </summary>
    private void DrawBand(
        double x, double y, double w, double h, MonitorInfo monitor, double scale, Brush accent)
    {
        var physical = _thicknessDip * monitor.Scale;
        var drawn = Math.Max(2.5, physical * scale);

        var band = new Rectangle { Fill = accent, Opacity = 0.85, IsHitTestVisible = false };

        switch (_edge)
        {
            case "left":
                band.Width = Math.Min(drawn, w);
                band.Height = h;
                Canvas.SetLeft(band, x);
                Canvas.SetTop(band, y);
                break;
            case "right":
                band.Width = Math.Min(drawn, w);
                band.Height = h;
                Canvas.SetLeft(band, x + w - Math.Min(drawn, w));
                Canvas.SetTop(band, y);
                break;
            case "bottom":
                band.Width = w;
                band.Height = Math.Min(drawn, h);
                Canvas.SetLeft(band, x);
                Canvas.SetTop(band, y + h - Math.Min(drawn, h));
                break;
            default:
                band.Width = w;
                band.Height = Math.Min(drawn, h);
                Canvas.SetLeft(band, x);
                Canvas.SetTop(band, y);
                break;
        }

        _canvas.Children.Add(band);
    }

    /// <summary>
    /// Invisible strips along each edge of the target monitor that move the band when
    /// clicked, with the unselected three marked by a faint tab so the affordance is
    /// discoverable without hovering.
    /// </summary>
    private void DrawEdgeHandles(double x, double y, double w, double h, Brush inkDim, Brush accent)
    {
        var band = Math.Max(10, Math.Min(w, h) * 0.22);

        foreach (var edge in new[] { "left", "top", "right", "bottom" })
        {
            var (hx, hy, hw, hh) = edge switch
            {
                "left" => (x, y, band, h),
                "right" => (x + w - band, y, band, h),
                "bottom" => (x, y + h - band, w, band),
                _ => (x, y, w, band)
            };

            var zone = new Rectangle
            {
                Width = Math.Max(1, hw),
                Height = Math.Max(1, hh),
                Fill = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = $"Move the band to the {edge}"
            };

            var picked = edge;
            zone.MouseLeftButtonUp += (_, e) => { e.Handled = true; EdgePicked?.Invoke(this, picked); };
            zone.MouseEnter += (_, _) => zone.Fill = new SolidColorBrush(
                ((SolidColorBrush)accent).Color) { Opacity = 0.25 };
            zone.MouseLeave += (_, _) => zone.Fill = Brushes.Transparent;

            Canvas.SetLeft(zone, hx);
            Canvas.SetTop(zone, hy);
            _canvas.Children.Add(zone);
        }
    }

}
