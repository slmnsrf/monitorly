using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Cutout.Settings;

/// <summary>
/// Asks where the weather should be for.
///
/// One window rather than a card on a settings page, because there are two ways in — the
/// weather card in Settings and a right-click on the cell itself — and two copies of a
/// search field would be two things to keep working.
///
/// It never guesses. The coordinates a fresh install ships with are a starting point, not
/// an attempt at where the user is, and resolving somebody's location over the network
/// without being asked is not a thing a system panel should do on its own.
/// </summary>
public sealed class LocationWindow : Window
{
    private readonly TextBox _query = new();
    private readonly ListBox _results = new();
    private readonly TextBlock _status;
    private readonly Button _find;

    private IReadOnlyList<Place> _found = [];
    private CancellationTokenSource? _inFlight;

    /// <summary>The place the user settled on, or null if they closed the window.</summary>
    public Place? Chosen { get; private set; }

    public LocationWindow(string? current, ResourceDictionary tokens)
    {
        Title = "Weather location";
        Width = 460;
        Height = 470;
        WindowStyle = WindowStyle.ToolWindow;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = tokens["Void"] as Brush;
        Resources = tokens;

        var root = new DockPanel { Margin = new Thickness(18) };

        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        head.Children.Add(new TextBlock
        {
            Text = "Where are you?",
            Style = tokens["Section"] as Style
        });
        head.Children.Add(new TextBlock
        {
            Style = tokens["Muted"] as Style,
            Text = current is null
                ? "Type a town or city and press Find. Nothing is looked up until you do."
                : $"Currently showing {current}. Type a town or city and press Find."
        });
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        // ---- the search row
        _find = new Button
        {
            Content = "Find",
            Width = 84,
            Margin = new Thickness(10, 0, 0, 0),
            Style = tokens["Primary"] as Style
        };
        _find.Click += (_, _) => _ = SearchAsync();

        var searchRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(_find, Dock.Right);
        searchRow.Children.Add(_find);

        _query.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            _ = SearchAsync();
        };

        searchRow.Children.Add(_query);
        DockPanel.SetDock(searchRow, Dock.Top);
        root.Children.Add(searchRow);

        // ---- the buttons, docked before the list so the list takes what is left
        var use = new Button { Content = "Use this place", Style = tokens["Primary"] as Style, Width = 132 };
        use.Click += (_, _) => Accept();

        var cancel = new Button { Content = "Cancel", Width = 92, Margin = new Thickness(8, 0, 0, 0) };
        cancel.Click += (_, _) => Close();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        buttons.Children.Add(use);
        buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        _status = new TextBlock
        {
            Style = tokens["Muted"] as Style,
            Margin = new Thickness(0, 8, 0, 0),
            Text = ""
        };
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(_status);

        _results.MouseDoubleClick += (_, _) => Accept();
        root.Children.Add(_results);

        Content = root;

        Loaded += (_, _) => { _query.Focus(); Keyboard.Focus(_query); };
        Closed += (_, _) => { _inFlight?.Cancel(); _inFlight?.Dispose(); };
    }

    private async Task SearchAsync()
    {
        var query = _query.Text.Trim();
        if (query.Length < 2)
        {
            _status.Text = "Type at least two letters.";
            return;
        }

        // A second Find while the first is still going abandons the first, so the slower
        // answer cannot arrive later and overwrite the newer one.
        _inFlight?.Cancel();
        _inFlight?.Dispose();
        _inFlight = new CancellationTokenSource();
        var ct = _inFlight.Token;

        _find.IsEnabled = false;
        _status.Text = "Looking…";
        _results.Items.Clear();

        try
        {
            _found = await Geocoder.SearchAsync(query, ct);

            if (ct.IsCancellationRequested) return;

            if (_found.Count == 0)
            {
                _status.Text = $"Nothing found for \"{query}\". Try the nearest larger town.";
                return;
            }

            foreach (var place in _found)
            {
                _results.Items.Add(new ListBoxItem
                {
                    Content = Row(place),
                    Tag = place
                });
            }

            _results.SelectedIndex = 0;
            _status.Text = _found.Count == 1
                ? "One match."
                : $"{_found.Count} matches. Pick the right one.";
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer search, or the window closed.
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
        finally
        {
            if (!ct.IsCancellationRequested) _find.IsEnabled = true;
        }
    }

    /// <summary>
    /// The place, and its coordinates underneath. The coordinates are shown because several
    /// towns share a name within one country, and they are then the only thing that tells
    /// two identical-looking rows apart.
    /// </summary>
    private UIElement Row(Place place)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = place.Full, FontSize = 13 });
        stack.Children.Add(new TextBlock
        {
            Text = $"{place.Latitude:0.###}, {place.Longitude:0.###}",
            Style = Resources["Mono"] as Style,
            FontSize = 10.5,
            Margin = new Thickness(0, 2, 0, 0)
        });

        return stack;
    }

    private void Accept()
    {
        if (_results.SelectedItem is not ListBoxItem { Tag: Place place })
        {
            _status.Text = _found.Count == 0 ? "Find a place first." : "Pick one of the matches.";
            return;
        }

        Chosen = place;
        DialogResult = true;
        Close();
    }
}
