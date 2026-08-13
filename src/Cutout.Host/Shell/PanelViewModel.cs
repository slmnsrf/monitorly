using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using Cutout.Config;
using Cutout.Providers;
using Cutout.Theming;

namespace Cutout.Shell;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// One widget instance rendered by the native fallback renderer.
/// Mirrors what a WebView2-hosted widget receives over the bridge, so both
/// renderers are driven from the same resolved values.
/// </summary>
/// <summary>
/// How much of a widget is drawn. The layout picks the variant that fits the band's
/// cross axis, which is what lets one configuration work on a 360px vertical rail and a
/// 140px horizontal strip without the user rebuilding it.
/// </summary>
public enum TileVariant
{
    /// <summary>Label, value, unit and meter.</summary>
    Full,

    /// <summary>Label and value only. Used when the cross axis cannot fit a meter.</summary>
    Compact,

    /// <summary>Value only, no label. Used when the main axis is over-subscribed.</summary>
    Minimal
}

public sealed class WidgetTile : Observable
{
    private string _displayValue = "—";
    private double _fillFraction;
    private bool _stale;
    private bool _isHovered;
    private bool _isPressed;
    private ThemeTokens? _theme;
    private double? _lastNumber;

    public string InstanceId { get; }
    public string WidgetId { get; }
    public string Label { get; }
    public string Unit { get; }
    public string ValueAddress { get; }
    public double Min { get; }
    public double Max { get; }

    /// <summary>Meters draw a bar; readouts are text only.</summary>
    public bool IsMeter => WidgetId is "meter" or "gauge";

    private readonly ValueKind _kind;

    /// <summary>
    /// Explicit settings always win; anything omitted is filled from the bound
    /// address's metadata. Binding to sensor:gpu.gpu-core.temperature with no other
    /// settings yields "GPU Core", "°C" and a 20-95 range rather than four blank
    /// fields the user has to research and type.
    /// </summary>
    public WidgetTile(WidgetInstance instance, AddressInfo? info, bool catalogKnown = false)
    {
        InstanceId = instance.InstanceId;
        WidgetId = instance.WidgetId;
        instance.Inputs.TryGetValue("value", out var address);
        ValueAddress = address ?? "";

        _kind = info?.Kind ?? ValueKind.Number;

        Label = instance.GetString("label")
                ?? info?.DisplayName
                ?? instance.InstanceId;

        // A configured unit of "degC" is a JSON-safe spelling of the real symbol.
        var configuredUnit = instance.GetString("unit");
        Unit = NormaliseUnit(configuredUnit) ?? info?.Unit ?? "";

        var range = info?.Range;
        Min = instance.GetNumber("min") ?? range?.Min ?? 0;
        Max = instance.GetNumber("max") ?? range?.Max ?? 100;

        // Three states, not two. An address the catalog describes as unreadable is
        // unavailable — but so is an address the catalog has never heard of, which is what
        // a widget bound to hardware this machine does not have looks like. Treating only
        // the first as unavailable is what made GPU tiles render a bare dash on machines
        // without a discrete card: indistinguishable from a broken app.
        //
        // catalogKnown is false when the catalog has not been built yet, in which case
        // nothing is claimed either way and the tile is re-evaluated after re-seeding.
        if (info is not null)
        {
            Unavailable = !info.Available;
            UnavailableReason = info.UnavailableReason;
        }
        else if (catalogKnown && !string.IsNullOrEmpty(ValueAddress))
        {
            Unavailable = true;
            UnavailableReason =
                $"Nothing on this machine provides '{ValueAddress}'. " +
                "The hardware or data source may not be present.";
        }

        // Conditional colour, driven from config rather than requiring a custom widget.
        WarnAbove = instance.GetNumber("warnAbove");
        CriticalAbove = instance.GetNumber("criticalAbove");

        // A widget with nothing to drill into or act on should not advertise a click.
        Interactive = instance.Settings.TryGetValue("interactive", out var interactive)
            ? interactive.ValueKind is not System.Text.Json.JsonValueKind.False
            : true;
    }

    /// <summary>
    /// True when the bound address will not produce a value: either it exists and cannot
    /// be read in this process, or nothing on this machine provides it at all.
    /// <see cref="UnavailableReason"/> says which, and is always set when this is true.
    /// </summary>
    public bool Unavailable { get; }
    public string? UnavailableReason { get; }

    private static string? NormaliseUnit(string? unit) => unit switch
    {
        null => null,
        "degC" or "C" or "celsius" => "°C",
        "degF" or "F" => "°F",
        "pct" or "percent" => "%",
        _ => unit
    };

    public string DisplayValue
    {
        get => _displayValue;
        private set { if (Set(ref _displayValue, value)) Raise(nameof(AccessibleName)); }
    }

    /// <summary>
    /// What a screen reader says for this tile.
    ///
    /// The visual tile splits label, number and unit across three elements and leans on
    /// position and colour to relate them; none of that survives being read aloud, so the
    /// whole reading is composed here as one sentence. Unavailable tiles say why rather
    /// than reading out a dash, and stale ones say so rather than presenting a frozen
    /// number as current — the same information the dimming conveys visually.
    ///
    /// Deliberately <b>not</b> a live region. These values change every second; announcing
    /// each one would make the desktop unusable with Narrator running. The tile is read
    /// when the user navigates to it, which is when they asked.
    /// </summary>
    public string AccessibleName
    {
        get
        {
            var label = string.IsNullOrWhiteSpace(Label) ? WidgetId : Label;

            if (Unavailable)
                return $"{label}, unavailable. {UnavailableReason}";

            // The em dash is the visual placeholder for "nothing yet". Spoken, it is read
            // as "dash" or dropped entirely, and "CPU Load, dash percent" is worse than
            // silence — so the no-reading case is worded, and carries no unit.
            var missing = string.IsNullOrWhiteSpace(DisplayValue)
                       || DisplayValue is "—" or "-";

            var reading = missing
                ? "no reading yet"
                : string.IsNullOrEmpty(Unit) ? DisplayValue : $"{DisplayValue} {SpokenUnit}";

            return Stale ? $"{label}, {reading}, not updating" : $"{label}, {reading}";
        }
    }

    /// <summary>
    /// Unit symbols spelled for speech. A screen reader reads "°C" as "degree C" at best
    /// and skips it at worst, and "%" mid-sentence is inconsistent across engines.
    /// </summary>
    private string SpokenUnit => Unit switch
    {
        "°C" => "degrees Celsius",
        "°F" => "degrees Fahrenheit",

        // A bare degree sign is a real configuration: widgets on a narrow band are often
        // set to "°" to save width. Found by reading the live automation tree, which was
        // announcing "GPU, 59.9 °" — a character most engines read as "degree sign" or
        // drop entirely.
        "°" => "degrees",

        "%" => "percent",
        "W" => "watts",
        "V" => "volts",
        "A" => "amps",
        "MB" => "megabytes",
        "GB" => "gigabytes",
        "MB/s" => "megabytes per second",
        "Mb/s" => "megabits per second",
        "KB/s" => "kilobytes per second",
        "RPM" => "RPM",
        _ => Unit
    };

    /// <summary>0..1, drives the meter's ScaleTransform.</summary>
    public double FillFraction
    {
        get => _fillFraction;
        private set => Set(ref _fillFraction, value);
    }

    public bool Stale
    {
        get => _stale;
        private set
        {
            if (!Set(ref _stale, value)) return;
            Raise(nameof(StaleVisibility));
            Raise(nameof(AccessibleName));
        }
    }

    private TileVariant _variant = TileVariant.Full;

    /// <summary>Chosen by the layout, not by the widget.</summary>
    public TileVariant Variant
    {
        get => _variant;
        set
        {
            if (!Set(ref _variant, value)) return;
            Raise(nameof(MeterVisibility));
            Raise(nameof(LabelVisibility));
        }
    }

    public Visibility StaleVisibility => Stale ? Visibility.Visible : Visibility.Collapsed;

    public Visibility MeterVisibility =>
        IsMeter && !Unavailable && Variant == TileVariant.Full
            ? Visibility.Visible : Visibility.Collapsed;

    public Visibility LabelVisibility =>
        Variant == TileVariant.Minimal ? Visibility.Collapsed : Visibility.Visible;
    public Visibility UnavailableVisibility => Unavailable ? Visibility.Visible : Visibility.Collapsed;
    public Visibility InteractiveVisibility => Interactive ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// Per-instance interactivity. Passive widgets stay click-through so the desktop
    /// underneath remains reachable; only interactive ones capture the pointer.
    /// </summary>
    public bool Interactive { get; set; } = true;

    /// <summary>
    /// Host-confirmed hover, never a WPF/CSS pseudo-state. The affordance and the
    /// click-through decision must share one source of truth, otherwise a tile can
    /// highlight while the window swallows the click, or look dead while accepting it.
    /// </summary>
    public bool IsHovered
    {
        get => _isHovered;
        set { if (Set(ref _isHovered, value)) Raise(nameof(AffordanceOpacity)); }
    }

    public bool IsPressed
    {
        get => _isPressed;
        set => Set(ref _isPressed, value);
    }

    /// <summary>Nothing at rest: the panel is furniture, not a toolbar.</summary>
    public double AffordanceOpacity => IsHovered ? 0.9 : 0.0;

    /// <summary>
    /// Threshold colouring. Conditional colour is the most requested customization in
    /// every monitoring tool ever shipped, so it is a first-class token lookup rather
    /// than something a user has to write JavaScript for.
    /// </summary>
    public double? WarnAbove { get; init; }
    public double? CriticalAbove { get; init; }

    /// <summary>
    /// Value text colour. Ink by default — deliberately NOT the accent. The accent
    /// tracks the user's Windows personalisation, which is frequently red or orange,
    /// and accent-coloured numerals would make an idle panel read as all-critical.
    /// Colour here means something: warning or critical, and nothing else.
    /// </summary>
    public Brush ValueBrush
    {
        get
        {
            var theme = _theme;
            if (theme is null) return Brushes.White;
            if (Unavailable) return Frozen(theme.InkDim);
            if (Stale) return Frozen(theme.Warn);
            return Frozen(ThresholdColour(theme) ?? theme.Ink);
        }
    }

    /// <summary>Meter fill carries the accent, where a brand colour is decorative.</summary>
    public Brush MeterBrush
    {
        get
        {
            var theme = _theme;
            if (theme is null) return Brushes.Gray;
            if (Stale || Unavailable) return Frozen(theme.InkDim);
            return Frozen(ThresholdColour(theme) ?? theme.Accent);
        }
    }

    private Color? ThresholdColour(ThemeTokens theme)
    {
        if (_lastNumber is not { } n) return null;
        if (CriticalAbove is { } crit && n >= crit) return theme.Critical;
        if (WarnAbove is { } warn && n >= warn) return theme.Warn;
        return null;
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private const int HistoryCapacity = 180;
    private readonly Queue<double> _history = new(HistoryCapacity);

    /// <summary>
    /// Recent values, oldest first. Kept per tile rather than centrally because a
    /// drill-down only ever needs the series behind the widget that was clicked, and
    /// three minutes at 1s is cheap.
    /// </summary>
    public IReadOnlyCollection<double> History => _history;

    private void Record(double value)
    {
        if (_history.Count >= HistoryCapacity) _history.Dequeue();
        _history.Enqueue(value);
    }

    /// <summary>The address this tile reads, shown in the drill-down so the number is traceable.</summary>
    public string SourceDescription => string.IsNullOrEmpty(ValueAddress) ? "unbound" : ValueAddress;

    /// <summary>
    /// Whether this cell reads anything at all.
    ///
    /// False for the cells that are their own picture — an ambient animation, an image, a
    /// video. They have no number, no history and no source, so the popover's whole reading
    /// panel is four ways of saying nothing about them.
    /// </summary>
    public bool HasReading => !string.IsNullOrEmpty(ValueAddress);

    public DateTimeOffset LastUpdated { get; private set; }

    /// <summary>Labels are cased by the template, not hard-coded in config.</summary>
    public string DisplayLabel => _theme?.UppercaseLabels == true ? Label.ToUpperInvariant() : Label;

    public void ApplyTheme(ThemeTokens theme)
    {
        _theme = theme;
        Raise(nameof(ValueBrush));
        Raise(nameof(MeterBrush));
        Raise(nameof(DisplayLabel));
    }

    public void Apply(ProviderValue value)
    {
        Stale = value.Stale;

        var number = value.AsNumber;
        _lastNumber = number;
        LastUpdated = value.UpdatedAt;

        if (number is not null)
        {
            Record(number.Value);
            // Kind-aware formatting keeps digit counts stable, so an always-visible
            // panel does not reflow every time a value crosses a power of ten.
            DisplayValue = Units.Format(number.Value, _kind);

            var span = Max - Min;
            FillFraction = span > 0
                ? Math.Clamp((number.Value - Min) / span, 0, 1)
                : 0;
        }
        else
        {
            DisplayValue = value.AsText;
        }

        Raise(nameof(ValueBrush));
        Raise(nameof(MeterBrush));
    }
}

public sealed class PanelViewModel : Observable
{
    private string _panelTitle = "Monitorly";
    private string _clock = "";
    private string _statusLine = "";
    private bool _isHorizontal;

    /// <summary>Address to the tiles bound to it, so updates are O(changed), not O(tiles).</summary>
    private readonly Dictionary<string, List<WidgetTile>> _byAddress = new(StringComparer.OrdinalIgnoreCase);

    public ObservableCollection<WidgetTile> Tiles { get; } = [];

    public string PanelTitle { get => _panelTitle; set => Set(ref _panelTitle, value); }
    public string Clock { get => _clock; set => Set(ref _clock, value); }
    public string StatusLine { get => _statusLine; set => Set(ref _statusLine, value); }

    /// <summary>True for top and bottom edges, where tiles lay out in a single row.</summary>
    public bool IsHorizontal
    {
        get => _isHorizontal;
        set { if (Set(ref _isHorizontal, value)) Raise(nameof(TileMargin)); }
    }

    /// <summary>Gutter between tiles: to the right when in a row, below when stacked.</summary>
    public Thickness TileMargin => IsHorizontal
        ? new Thickness(0, 0, 8, 0)
        : new Thickness(0, 0, 0, 8);

    public void LoadWidgets(
        IEnumerable<WidgetInstance> instances,
        IReadOnlyDictionary<string, AddressInfo>? catalog = null)
    {
        Tiles.Clear();
        _byAddress.Clear();

        foreach (var instance in instances)
        {
            instance.Inputs.TryGetValue("value", out var boundAddress);
            AddressInfo? info = null;
            if (boundAddress is not null)
                catalog?.TryGetValue(boundAddress, out info);

            // catalog != null means the catalog has been built, so an address missing from
            // it genuinely does not exist on this machine rather than merely being unknown
            // yet.
            var tile = new WidgetTile(instance, info, catalogKnown: catalog is not null);
            Tiles.Add(tile);

            if (string.IsNullOrEmpty(tile.ValueAddress)) continue;

            if (!_byAddress.TryGetValue(tile.ValueAddress, out var list))
                _byAddress[tile.ValueAddress] = list = [];
            list.Add(tile);
        }
    }

    /// <summary>
    /// Applies changed values. Called on the UI thread; the caller marshals.
    /// Only addresses actually bound to a tile do any work.
    /// </summary>
    public void ApplyValues(IReadOnlyList<ProviderValue> changed)
    {
        foreach (var value in changed)
        {
            if (_byAddress.TryGetValue(value.Address, out var tiles))
                foreach (var tile in tiles)
                    tile.Apply(value);

            if (value.Address == "system:clock.time")
                Clock = value.AsText;
        }
    }

    /// <summary>Addresses this panel actually needs. Lets the host skip unbound work.</summary>
    public IReadOnlyCollection<string> BoundAddresses => _byAddress.Keys;

    /// <summary>Pushes the active theme into every tile so brushes and casing update live.</summary>
    public void ApplyTheme(ThemeTokens theme)
    {
        foreach (var tile in Tiles) tile.ApplyTheme(theme);
    }

    /// <summary>Resolves which tile, if any, contains a point in panel-local DIP coordinates.</summary>
    public WidgetTile? HitTest(Func<WidgetTile, Rect> boundsOf, Point point) =>
        Tiles.FirstOrDefault(t => t.Interactive && boundsOf(t).Contains(point));
}
