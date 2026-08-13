using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Cutout.Diagnostics;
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

        var (headline, steps, footnote, _) = state.Value;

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

            // The button first, because it is the answer. The numbered steps below it are
            // the fallback for a machine where UAC is blocked by policy or where someone
            // would rather read the command before running it — which is a preference worth
            // serving, not the default path.
            var canInstall = state.Value.OffersInstall && SensorInstall.ServicePresent;

            if (canInstall) details.Children.Add(InstallRow());

            // The steps say "press the button above", so when there is no button they would
            // point at nothing. That is not hypothetical: a source tree run without
            // publishing the service, or an install someone has pruned, both land here.
            if (state.Value.OffersInstall && !SensorInstall.ServicePresent)
            {
                details.Children.Add(Step(1,
                    "Cutout.SensorService.exe is not in this folder, so there is nothing to " +
                    $"install. Expected it at {SensorInstall.ServicePath}"));
            }
            else
            {
                for (var i = 0; i < steps.Length; i++)
                    details.Children.Add(Step(i + 1, steps[i]));
            }

            if (canInstall) details.Children.Add(CommandRow());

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
    /// Raised once an install has finished <i>and</i> the app has had a chance to notice it,
    /// so anything else on the page re-reads a state that has actually settled.
    /// </summary>
    public event EventHandler? InstallCompleted;

    /// <summary>
    /// What the last install attempt did, kept on the banner rather than on a control.
    ///
    /// Everything below <see cref="Show"/> is rebuilt on every call, so a message written
    /// onto a TextBlock is destroyed by the next redraw — which the install itself triggers.
    /// Holding it here is what lets it survive.
    /// </summary>
    private string? _notice;

    /// <summary>True while waiting for the provider to notice a service that now exists.</summary>
    private bool _settling;

    /// <summary>
    /// The one-click path: a button that raises a single UAC prompt and registers the
    /// service. It replaced three numbered steps that began "open PowerShell as
    /// administrator" and ended with a path that was wrong on every installed machine.
    /// </summary>
    private UIElement InstallRow()
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 13)
        };

        var install = new Button
        {
            Content = _settling ? "Installing…" : "Install sensor service",
            IsEnabled = !_settling,
            Style = _tokens["Primary"] as Style,
            MinWidth = 168
        };

        var note = new TextBlock
        {
            Style = _tokens["Muted"] as Style,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            MaxWidth = 420,
            TextWrapping = TextWrapping.Wrap,
            Text = _notice ?? "Windows asks for administrator once."
        };

        install.Click += async (_, _) =>
        {
            if (_settling) return;

            _settling = true;
            install.IsEnabled = false;
            install.Content = "Installing…";

            var outcome = await SensorInstall.RegisterAsync();

            _notice = outcome switch
            {
                SensorInstallOutcome.Installed => "Installed. Waiting for the first reading…",
                SensorInstallOutcome.Declined =>
                    "Cancelled at the Windows prompt. Nothing was changed.",
                SensorInstallOutcome.Missing =>
                    "Cutout.SensorService.exe is not in this folder.",
                _ => "That did not work. See the log — System, then Open log folder."
            };

            if (outcome != SensorInstallOutcome.Installed)
            {
                _settling = false;
                Show(_service);
                return;
            }

            await SettleAsync();
        };

        row.Children.Add(install);
        row.Children.Add(note);
        return row;
    }

    /// <summary>
    /// Waits for the running app to notice the service that has just appeared, then redraws.
    ///
    /// Redrawing the instant the installer exits was worse than not redrawing at all. The
    /// provider polls on its own schedule and has to get through a pipe connect before it
    /// knows anything, so at that moment its state is still "not installed" — the banner
    /// re-rendered the identical warning the user had just fixed, and, because nothing
    /// redraws again on its own, kept it there. Granting administrator and being told
    /// nothing happened is a worse outcome than the errand this button replaced.
    /// </summary>
    private async Task SettleAsync()
    {
        Show(_service);   // shows "Installing…" and the notice while this runs

        // About eight seconds: the client's own retry is a second apart, and the pipe connect
        // and demand-start behind it are each allowed longer than that. Bounded rather than
        // open-ended, because a service that was installed and still cannot answer is a real
        // state with its own advice, and the banner should get around to giving it.
        for (var i = 0; i < 16 && _service is { ServiceAvailable: false }; i++)
            await Task.Delay(500);

        _settling = false;

        // Cleared on success: the banner is about to either vanish or change to the PawnIO
        // advice, and in both cases it now says something truer than the notice would.
        if (_service is { ServiceAvailable: true }) _notice = null;
        else _notice = "Installed, but the service is not answering yet.";

        Show(_service);
        InstallCompleted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The same operation as a command, selectable and with a copy button.
    ///
    /// The path is built from where this executable actually is, which is the fix for the
    /// old text: it named <c>tools\Install-SensorService.ps1</c>, a relative path that
    /// resolved against whatever folder the user's prompt happened to be in and that does
    /// not exist in either distribution — the publish script copies that file to the install
    /// root, and the MSI puts it in Program Files.
    /// </summary>
    private UIElement CommandRow()
    {
        var row = new DockPanel { Margin = new Thickness(0, 9, 0, 0), MaxWidth = 660 };

        var copy = new Button
        {
            Content = "Copy",
            Style = _tokens["Ghost"] as Style,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };

        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(SensorInstall.ManualCommand);
                copy.Content = "Copied";
            }
            catch (Exception ex)
            {
                Log.Debug($"Clipboard set failed: {ex.Message}");
                copy.Content = "Copy failed";
            }
        };

        DockPanel.SetDock(copy, Dock.Right);
        row.Children.Add(copy);

        // Read-only rather than a TextBlock: selectable text is the difference between a
        // command a user can take away and a picture of one.
        row.Children.Add(new TextBox
        {
            Text = SensorInstall.ManualCommand,
            IsReadOnly = true,
            IsReadOnlyCaretVisible = true,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"),
            FontSize = 11.5,
            Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = _tokens["InkDim"] as Brush,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap
        });

        return row;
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
    private static (string Headline, string[] Steps, string Footnote, bool OffersInstall)? Assess(
        SensorServiceProvider? service)
    {
        // Running elevated with the driver present. Not the recommended shape, but the
        // readings are all there, so there is nothing to warn about.
        if (SensorProvider.Ring0Usable) return null;

        const string Elevation =
            "Monitorly does not run as administrator on purpose: it renders HTML and " +
            "JavaScript that you or a widget author wrote, and that code must never hold " +
            "administrator rights. The service holds them instead, it is the only part that " +
            "needs them, and it asks exactly once.";

        // The service answers but cannot reach ring0, which on a normal machine means the
        // kernel driver is missing.
        //
        // This state said nothing at all before, and saying nothing was the worst possible
        // answer: the old code returned null the moment the service was available, so a user
        // who installed it and had no PawnIO saw the warning disappear and their CPU
        // temperature stay blank. The banner going quiet reads as "fixed". It became far
        // more likely to happen the moment installing the service was one button rather than
        // a script whose output said this in yellow.
        if (service is { ServiceAvailable: true })
        {
            return service.Ring0Usable
                ? null
                : ("The sensor service is running, but the kernel driver it reads through is not installed.",
                    [
                        "Download PawnIO 2.2.0 or newer from https://pawnio.eu and install it.",
                        "Come back and press Refresh on the System page."
                    ],
                    "PawnIO is a separate, shared kernel driver — LibreHardwareMonitor and " +
                    "FanControl install the same one — so Monitorly deliberately does not " +
                    "bundle it. Do not install 2.1.0: that build is reported to boot-loop " +
                    "Windows 10 1809 (LibreHardwareMonitor issue #2483).",
                    false);
        }

        var state = service?.State ?? SensorServiceState.NotInstalled;

        return state switch
        {
            SensorServiceState.NotPermitted => (
                "The sensor service is installed but will not let this account start it.",
                [
                    "Press Install sensor service above. It repairs the service's " +
                    "permissions, which is what is wrong here.",
                    "Come back and press Refresh on the System page."
                ],
                "This usually means the service was installed by hand, or by an older " +
                "version that did not widen its security descriptor to let you start it " +
                "without a prompt.",
                true),

            SensorServiceState.NotAnswering => (
                "The sensor service is installed but not responding.",
                [
                    "Press Install sensor service above, which re-registers and restarts it."
                ],
                "Monitorly starts the service on demand, so it not answering means it " +
                "stopped, crashed, or something else is using its pipe name. The log has " +
                "the exact error — System, then Open log folder.",
                true),

            // NotInstalled, and Unknown, which on this path means the same thing in practice.
            _ => (
                "CPU package temperature, fan RPM and voltages are unavailable.",
                [
                    "Press Install sensor service above. Windows asks for administrator " +
                    "once, and never again — Monitorly starts the service by itself from " +
                    "then on."
                ],
                "Everything else already works without this: GPU temperature, load, VRAM, " +
                "fan and power, CPU load and clock, memory, disk, network and weather. " +
                Elevation,
                true)
        };
    }
}
