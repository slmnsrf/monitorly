using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Cutout.Providers;

namespace Cutout.Settings;

/// <summary>What a cell can be.</summary>
public enum CellKind
{
    /// <summary>A reading from a provider, drawn by one of the presentation widgets.</summary>
    Value,

    /// <summary>One or more pictures. Several rotate on an interval.</summary>
    Images,

    /// <summary>An animated gif, looping.</summary>
    Gif,

    /// <summary>A video file, looping and silent.</summary>
    Video,

    /// <summary>One of the built-in ambient animations.</summary>
    Animation
}

/// <param name="Address">Set when <see cref="Kind"/> is <see cref="CellKind.Value"/>.</param>
/// <param name="Preset">Set when <see cref="Kind"/> is <see cref="CellKind.Animation"/>.</param>
public sealed record CellContent(
    CellKind Kind, string? Address = null, string? Preset = null, string? KitId = null);

/// <summary>
/// The "what does this cell show" control: a button that opens a two-stage popup.
///
/// The first stage is the kind — a value, pictures, a gif, a video, an animation — because
/// that is the question a person actually starts from, and four of the five answers have
/// nothing to do with sensors. Only picking <see cref="CellKind.Value"/> opens the second
/// stage.
///
/// The second stage is searchable rather than a drop-down. This machine offers 175
/// addresses across a dozen categories, a third of them unavailable with a reason worth
/// reading, and each carries a live value that is most of how you recognise the one you
/// meant. A list of 175 undifferentiated rows with no search is not a way to find
/// anything.
/// </summary>
public sealed class ValuePicker : Button
{
    private readonly Popup _popup = new();
    private readonly TextBox _search = new();
    private readonly ListBox _list = new();
    private readonly StackPanel _stageTwo = new();
    private readonly List<Row> _rows = [];
    private readonly List<Row> _presets = [];

    private readonly Func<string, ProviderValue?> _read;
    private readonly ResourceDictionary _tokens;

    private CellKind _kind = CellKind.Value;

    private sealed record Row(
        string Key, string Title, string Detail, string Search, bool Dimmed,
        bool IsKit = false, bool Enabled = true, bool IsHeader = false);

    /// <summary>
    /// Raised once the user has settled on something. For the three media kinds this fires
    /// as soon as the kind is chosen — the file dialog is the second stage, and the window
    /// owns it because it also owns copying the files in.
    /// </summary>
    public event EventHandler<CellContent>? Chosen;

    public ValuePicker(
        IReadOnlyCollection<AddressInfo> catalog,
        Func<string, ProviderValue?> read,
        IReadOnlyList<AmbientPreset> animationPresets,
        IReadOnlyList<(WidgetKit Kit, bool InUse)> kits,
        string face,
        string subtitle,
        ResourceDictionary tokens)
    {
        _read = read;
        _tokens = tokens;

        Style = tokens["Ghost"] as Style;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        Padding = new Thickness(11, 7, 11, 7);
        Content = BuildFace(face, subtitle, tokens);

        // Kits first, under their own heading. A newcomer opening a list of 200 sensor
        // addresses has no way to know that CPU load, Tctl temperature and % processor
        // performance are three parts of one answer.
        if (kits.Count > 0)
        {
            _rows.Add(new Row("", "READY-MADE CELLS", "", "cpu gpu memory weather kit ready",
                Dimmed: false, IsHeader: true));

            foreach (var (kit, inUse) in kits)
            {
                _rows.Add(new Row(
                    "kit:" + kit.Id,
                    kit.Name,
                    inUse ? "already on this panel" : kit.Summary,
                    $"{kit.Name} {kit.Summary}".ToLowerInvariant(),
                    Dimmed: inUse,
                    IsKit: true,
                    Enabled: !inUse));
            }

            _rows.Add(new Row("", "EVERY VALUE", "", "", Dimmed: false, IsHeader: true));
        }

        foreach (var info in catalog
                     .OrderBy(a => a.Category, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            _rows.Add(new Row(
                info.Address,
                $"{info.DisplayName}    ·    {info.Category}",
                info.Address,
                $"{info.DisplayName} {info.Category} {info.Address}".ToLowerInvariant(),
                !info.Available));
        }

        foreach (var preset in animationPresets)
            _presets.Add(new Row(preset.Id, preset.Name, preset.Detail, preset.Id, false));

        BuildPopup();

        Click += (_, _) =>
        {
            _popup.IsOpen = !_popup.IsOpen;
            if (_popup.IsOpen) ShowStageTwo();
        };
    }

    /// <summary>
    /// The name of what is in the cell, and a plain sentence about it.
    ///
    /// The second line used to be the raw address — <c>http:weather.temp</c> under the word
    /// "Temp" — which named the wiring rather than the cell. The address is still one
    /// hover away, on the tooltip; it is a debugging fact, not the answer to "what is this".
    /// </summary>
    private static UIElement BuildFace(string title, string subtitle, ResourceDictionary tokens)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13,
            Foreground = tokens["Ink"] as Brush,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        if (string.IsNullOrEmpty(subtitle)) return stack;

        stack.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontFamily = tokens["FontText"] as FontFamily,
            FontSize = 11,
            Foreground = tokens["InkDim"] as Brush,
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        return stack;
    }

    private void BuildPopup()
    {
        var body = new StackPanel { Margin = new Thickness(12) };

        body.Children.Add(new TextBlock
        {
            Text = "SHOW A",
            Style = _tokens["Eyebrow"] as Style,
            Margin = new Thickness(2, 0, 0, 7)
        });

        var kinds = new Border
        {
            Background = _tokens["Sunken"] as Brush,
            BorderBrush = _tokens["RuleSoft"] as Brush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(2),
            Margin = new Thickness(0, 0, 0, 10)
        };

        var row = new UniformGrid { Rows = 1 };
        var group = Guid.NewGuid().ToString("n");

        foreach (var (kind, label) in new[]
                 {
                     (CellKind.Value, "Value"),
                     (CellKind.Images, "Pictures"),
                     (CellKind.Gif, "GIF"),
                     (CellKind.Video, "Video"),
                     (CellKind.Animation, "Ambient")
                 })
        {
            var segment = new RadioButton
            {
                Content = label,
                Style = _tokens["Segment"] as Style,
                GroupName = group,
                IsChecked = kind == _kind
            };

            var picked = kind;
            segment.Checked += (_, _) =>
            {
                _kind = picked;

                // Pictures, gifs and videos have no second stage in here — the next thing
                // the user needs is a file dialog, and the window opens it.
                if (picked is CellKind.Images or CellKind.Gif or CellKind.Video)
                {
                    _popup.IsOpen = false;
                    Chosen?.Invoke(this, new CellContent(picked));
                    return;
                }

                ShowStageTwo();
            };

            row.Children.Add(segment);
        }

        kinds.Child = row;
        body.Children.Add(kinds);
        body.Children.Add(_stageTwo);

        BuildStageTwoControls();

        _popup.Child = new Border
        {
            Background = _tokens["Slab"] as Brush,
            BorderBrush = _tokens["Rule"] as Brush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Width = 440,
            Child = body
        };

        _popup.PlacementTarget = this;
        _popup.Placement = PlacementMode.Bottom;
        _popup.VerticalOffset = 4;
        _popup.AllowsTransparency = true;
        _popup.PopupAnimation = PopupAnimation.Fade;

        // Focusable plus StaysOpen=false is the pair that makes this behave: without
        // Focusable the search box can never take the caret, and without StaysOpen=false
        // the popup outlives the click that dismissed it.
        _popup.StaysOpen = false;
        _popup.Focusable = true;

        _popup.Opened += (_, _) =>
        {
            _search.Text = "";
            if (_kind != CellKind.Value) return;
            _search.Focus();
            Keyboard.Focus(_search);
        };
    }

    private void BuildStageTwoControls()
    {
        _search.Margin = new Thickness(0, 0, 0, 8);
        _search.TextChanged += (_, _) => Refilter();

        // Enter takes the highlighted row, Escape gives up, and the arrows move the
        // selection without leaving the search field — otherwise every keystroke costs a
        // Tab, and the search field is the only place anyone wants their hands.
        _search.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Down:
                    _list.SelectedIndex = Math.Min(_list.Items.Count - 1, _list.SelectedIndex + 1);
                    _list.ScrollIntoView(_list.SelectedItem);
                    e.Handled = true;
                    break;
                case Key.Up:
                    _list.SelectedIndex = Math.Max(0, _list.SelectedIndex - 1);
                    _list.ScrollIntoView(_list.SelectedItem);
                    e.Handled = true;
                    break;
                case Key.Enter:
                    Take();
                    e.Handled = true;
                    break;
                case Key.Escape:
                    _popup.IsOpen = false;
                    e.Handled = true;
                    break;
            }
        };

        _list.MaxHeight = 290;
        _list.BorderThickness = new Thickness(0);
        _list.Background = Brushes.Transparent;
        _list.MouseLeftButtonUp += (_, _) => Take();
    }

    private void ShowStageTwo()
    {
        _stageTwo.Children.Clear();

        if (_kind is CellKind.Images or CellKind.Gif or CellKind.Video) return;

        if (_kind == CellKind.Value)
        {
            _stageTwo.Children.Add(_search);
            _stageTwo.Children.Add(_list);
            Refilter();

            _search.Focus();
            Keyboard.Focus(_search);
            return;
        }

        _stageTwo.Children.Add(_list);
        _list.Items.Clear();
        foreach (var preset in _presets) _list.Items.Add(BuildItem(preset));
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }

    private void Refilter()
    {
        var terms = (_search.Text ?? "").ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);

        _list.Items.Clear();

        var shown = 0;
        foreach (var row in _rows)
        {
            if (terms.Length > 0 && !terms.All(t => row.Search.Contains(t))) continue;
            if (++shown > 300) break;

            _list.Items.Add(BuildItem(row));
        }

        SelectFirstSelectable();
    }

    /// <summary>Headings and already-used kits are in the list but are not choices.</summary>
    private void SelectFirstSelectable()
    {
        for (var i = 0; i < _list.Items.Count; i++)
        {
            if (_list.Items[i] is not ListBoxItem { IsEnabled: true }) continue;
            _list.SelectedIndex = i;
            return;
        }
    }

    private ListBoxItem BuildItem(Row row)
    {
        var stack = new StackPanel { Opacity = row.Dimmed ? 0.5 : 1.0 };
        stack.Children.Add(new TextBlock { Text = row.Title, FontSize = 12.5 });

        // The live reading is most of how someone recognises the address they meant, so it
        // is read as the list is built rather than left as a static hint.
        var reading = _kind == CellKind.Value && !row.IsKit && !row.IsHeader
            ? _read(row.Key) : null;
        var detail = reading is null ? row.Detail : $"{row.Detail}   =   {reading.AsText}";

        if (!string.IsNullOrEmpty(detail))
        {
            stack.Children.Add(new TextBlock
            {
                Text = detail,
                Style = _tokens["Mono"] as Style,
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }

        var item = new ListBoxItem { Content = stack, Tag = row.Key };

        if (row.IsHeader)
        {
            item.Content = new TextBlock
            {
                Text = row.Title,
                Style = _tokens["Eyebrow"] as Style,
                Margin = new Thickness(0, 6, 0, 2)
            };
            item.IsEnabled = false;
            item.Focusable = false;
        }
        else if (!row.Enabled)
        {
            item.IsEnabled = false;
        }

        return item;
    }

    private void Take()
    {
        if (_list.SelectedItem is not ListBoxItem { Tag: string key }) return;

        if (string.IsNullOrEmpty(key)) return;

        _popup.IsOpen = false;

        if (key.StartsWith("kit:", StringComparison.Ordinal))
        {
            Chosen?.Invoke(this, new CellContent(CellKind.Value, KitId: key[4..]));
            return;
        }

        Chosen?.Invoke(this, _kind == CellKind.Value
            ? new CellContent(CellKind.Value, Address: key)
            : new CellContent(CellKind.Animation, Preset: key));
    }
}
