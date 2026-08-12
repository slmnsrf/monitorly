using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Cutout.Providers;

namespace Cutout.Settings;

/// <summary>
/// The strip along the top of Settings that says why some readings are missing.
///
/// It exists because "CPU temperature is blank" has four different causes with four
/// different remedies, and the app knew which one applied while the user did not — the
/// only signal was a greyed row in a list they had to go looking for. A permanently
/// visible line, on every destination rather than only on System, is the difference
/// between a missing sensor and a bug as far as anyone can tell from the outside.
///
/// It says nothing at all when everything works. A banner that is always present is
/// wallpaper, and the next one that matters gets read as wallpaper too.
///
/// Deliberately not a "run as administrator" prompt. Monitorly renders HTML and JavaScript
/// that the user or a widget author wrote, and that must never hold administrator rights;
/// the supported remedy is a one-time service install, and elevation is offered only as
/// the honest footnote that it does also work.
/// </summary>
public sealed class SensorBanner : Border
{
    private readonly ResourceDictionary _tokens;

    /// <summary>
    /// Whether the guidance is showing. The state lives here rather than on a control,
    /// because every element below is rebuilt from scratch on each <see cref="Show"/>.
    ///
    /// The first version kept the details panel and the chevron as fields and re-added them
    /// to a freshly built body each time, which throws on the second call: an element cannot
    /// be the logical child of two parents, and the old body still holds them at the moment
    /// the new one takes them.
    /// </summary>
    private bool _expanded;

    /// <summary>Kept so a click can redraw without the window handing the provider back.</summary>
    private SensorServiceProvider? _service;

    public SensorBanner(ResourceDictionary tokens)
    {
        _tokens = tokens;

        BorderThickness = new Thickness(0, 0, 0, 1);
        Padding = new Thickness(24, 11, 24, 11);
        Visibility = Visibility.Collapsed;
        Cursor = Cursors.Hand;

        MouseLeftButtonUp += (_, _) =>
        {
            _expanded = !_expanded;
            Show(_service);
        };
    }

    /// <summary>Reads the current tier and rewrites itself. Safe to call on every refresh.</summary>
    public void Show(SensorServiceProvider? service)
    {
        _service = service;

        var state = Assess(service);

        if (state is null)
        {
            Visibility = Visibility.Collapsed;
            Child = null;
            return;
        }

        var (headline, steps, footnote) = state.Value;

        Visibility = Visibility.Visible;
        Background = new SolidColorBrush(Color.FromArgb(0x1C, 0xF0, 0xA6, 0x3C));
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x38, 0xF0, 0xA6, 0x3C));

        var body = new StackPanel();
        var head = new DockPanel();

        var chevron = new TextBlock
        {
            // Segoe Fluent Icons: ChevronUp when open, ChevronDown when shut.
            Text = _expanded ? "" : "",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 11,
            Foreground = _tokens["InkDim"] as Brush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        };

        DockPanel.SetDock(chevron, Dock.Right);
        head.Children.Add(chevron);

        var summary = new TextBlock
        {
            Foreground = _tokens["Warn"] as Brush,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };

        summary.Inlines.Add(new Run(headline) { FontWeight = FontWeights.SemiBold });
        summary.Inlines.Add(new Run(_expanded ? "   Click to hide this." : "   Click for how to fix it.")
        {
            Foreground = _tokens["InkDim"] as Brush,
            FontWeight = FontWeights.Normal
        });

        head.Children.Add(summary);
        body.Children.Add(head);

        if (_expanded)
        {
            var details = new StackPanel { Margin = new Thickness(0, 13, 0, 3) };

            for (var i = 0; i < steps.Length; i++)
                details.Children.Add(Step(i + 1, steps[i]));

            details.Children.Add(new TextBlock
            {
                Style = _tokens["Muted"] as Style,
                Margin = new Thickness(0, 11, 0, 0),
                MaxWidth = 660,
                HorizontalAlignment = HorizontalAlignment.Left,
                Text = footnote
            });

            body.Children.Add(details);
        }

        Child = body;
    }

    /// <summary>
    /// A numbered instruction. Numbered because these genuinely are a sequence — each step
    /// only makes sense once the one before it has been done — which is the only thing that
    /// earns a number.
    /// </summary>
    private UIElement Step(int n, string text)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var index = new TextBlock
        {
            Text = n + ".",
            Foreground = _tokens["InkFaint"] as Brush,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Top
        };

        var body = new TextBlock
        {
            Text = text,
            Foreground = _tokens["Ink"] as Brush,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 620,
            HorizontalAlignment = HorizontalAlignment.Left,
            LineHeight = 18
        };

        Grid.SetColumn(index, 0);
        Grid.SetColumn(body, 1);
        row.Children.Add(index);
        row.Children.Add(body);
        return row;
    }

    /// <summary>
    /// Which of the four situations this machine is in, or null when there is nothing to
    /// report.
    /// </summary>
    private static (string Headline, string[] Steps, string Footnote)? Assess(
        SensorServiceProvider? service)
    {
        // Running elevated with the driver present. Not the recommended shape, but the
        // readings are all there, so there is nothing to warn about.
        if (SensorProvider.Ring0Usable) return null;

        // The service is answering, which is the whole point of it.
        if (service is { ServiceAvailable: true }) return null;

        const string Elevation =
            "Monitorly does not run as administrator on purpose: it renders HTML and " +
            "JavaScript that you or a widget author wrote, and that code must never hold " +
            "administrator rights. Starting it elevated does work, and it is your machine — " +
            "but the service is the safer way to the same readings, and it only asks for " +
            "administrator once.";

        var state = service?.State ?? SensorServiceState.NotInstalled;

        return state switch
        {
            SensorServiceState.NotPermitted => (
                "The sensor service is installed but will not let this account start it.",
                [
                    "Open PowerShell as administrator.",
                    "Run tools\\Install-SensorService.ps1 from the Monitorly folder again. " +
                    "It repairs the service's permissions, which is what is wrong here.",
                    "Come back and press Refresh on the System page."
                ],
                "This usually means the service was installed by hand, or by an older " +
                "version that did not widen its security descriptor to let you start it " +
                "without a prompt."),

            SensorServiceState.NotAnswering => (
                "The sensor service is installed but not responding.",
                [
                    "Open PowerShell as administrator.",
                    "Run: Restart-Service CutoutSensorService",
                    "If that fails, run tools\\Install-SensorService.ps1 again to reinstall it."
                ],
                "Monitorly starts the service on demand, so it not answering means it " +
                "stopped, crashed, or something else is using its pipe name. The log has " +
                "the exact error — System, then Open log folder."),

            // NotInstalled, and Unknown, which on this path means the same thing in practice.
            _ => (
                "CPU package temperature, fan RPM and voltages are unavailable.",
                [
                    "Open PowerShell as administrator in the Monitorly folder.",
                    "Run: .\\tools\\Install-SensorService.ps1",
                    "That is the only time administrator rights are needed. Monitorly starts " +
                    "the service by itself from then on, and never asks again."
                ],
                "Everything else already works without this: GPU temperature, load, VRAM, " +
                "fan and power, CPU load and clock, memory, disk, network and weather. " +
                Elevation)
        };
    }
}
