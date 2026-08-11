using System.Windows;
using System.Windows.Media;
using Cutout.Diagnostics;
using Microsoft.Win32;

namespace Cutout.Theming;

/// <summary>
/// Projects <see cref="ThemeTokens"/> into a WPF <see cref="ResourceDictionary"/> and
/// swaps it live.
///
/// Every themed value in the panel is a DynamicResource against these keys, so changing
/// template or having Windows switch to light mode restyles in place with no window
/// rebuild — which matters because rebuilding a panel window churns its AppBar and
/// resizes every window on the desktop.
/// </summary>
public static class ThemeService
{
    public static class Keys
    {
        public const string Background = "Theme.Background";
        public const string Surface = "Theme.Surface";
        public const string SurfaceEdge = "Theme.SurfaceEdge";
        public const string Ink = "Theme.Ink";
        public const string InkDim = "Theme.InkDim";
        public const string Accent = "Theme.Accent";
        public const string Ok = "Theme.Ok";
        public const string Warn = "Theme.Warn";
        public const string Critical = "Theme.Critical";
        public const string MeterTrack = "Theme.MeterTrack";

        public const string FontFamily = "Theme.FontFamily";
        public const string NumericFontFamily = "Theme.NumericFontFamily";
        public const string LabelSize = "Theme.LabelSize";
        public const string ValueSize = "Theme.ValueSize";
        public const string UnitSize = "Theme.UnitSize";
        public const string LabelWeight = "Theme.LabelWeight";
        public const string ValueWeight = "Theme.ValueWeight";

        public const string CornerRadius = "Theme.CornerRadius";
        public const string CardPadding = "Theme.CardPadding";
        public const string CardMargin = "Theme.CardMargin";
        public const string MeterThickness = "Theme.MeterThickness";
        public const string BorderThickness = "Theme.BorderThickness";
        public const string PanelPadding = "Theme.PanelPadding";
    }

    /// <summary>Applies tokens into an existing dictionary, replacing prior values in place.</summary>
    public static void Apply(ResourceDictionary target, ThemeTokens t, bool horizontal)
    {
        target[Keys.Background] = Freeze(t.Background);
        target[Keys.Surface] = Freeze(t.Surface);
        target[Keys.SurfaceEdge] = Freeze(t.SurfaceEdge);
        target[Keys.Ink] = Freeze(t.Ink);
        target[Keys.InkDim] = Freeze(t.InkDim);
        target[Keys.Accent] = Freeze(t.Accent);
        target[Keys.Ok] = Freeze(t.Ok);
        target[Keys.Warn] = Freeze(t.Warn);
        target[Keys.Critical] = Freeze(t.Critical);
        target[Keys.MeterTrack] = Freeze(t.MeterTrack);

        target[Keys.FontFamily] = ResolveFont(t.FontFamily);
        target[Keys.NumericFontFamily] = ResolveFont(t.NumericFontFamily);
        target[Keys.LabelSize] = t.LabelSize;
        target[Keys.ValueSize] = t.ValueSize;
        target[Keys.UnitSize] = t.UnitSize;
        target[Keys.LabelWeight] = t.LabelWeight;
        target[Keys.ValueWeight] = t.ValueWeight;

        target[Keys.CornerRadius] = new CornerRadius(t.CornerRadius);
        target[Keys.CardPadding] = new Thickness(t.CardPadding, t.CardPadding * 0.85, t.CardPadding, t.CardPadding * 0.85);
        target[Keys.MeterThickness] = t.MeterThickness;
        target[Keys.BorderThickness] = new Thickness(t.ShowCardChrome ? t.BorderThickness : 0);

        // The gutter goes to the right when tiles sit in a row, below when stacked.
        target[Keys.CardMargin] = horizontal
            ? new Thickness(0, 0, t.Gap, 0)
            : new Thickness(0, 0, 0, t.Gap);

        target[Keys.PanelPadding] = new Thickness(t.Gap + 4, t.Gap, t.Gap + 4, t.Gap);
    }

    /// <summary>
    /// WPF has no font fallback list syntax in FontFamily the way CSS does — it accepts
    /// a comma-separated list, but silently uses the first that resolves. Verify at
    /// least one exists so a template that names Cascadia Mono on a machine without it
    /// does not fall back to an unpredictable default.
    /// </summary>
    private static FontFamily ResolveFont(string list)
    {
        foreach (var candidate in list.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var family = new FontFamily(candidate);
                if (family.GetTypefaces().Count > 0) return family;
            }
            catch (Exception ex)
            {
                Log.Trace($"Font '{candidate}' unavailable: {ex.Message}");
            }
        }
        return new FontFamily("Segoe UI");
    }

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    // ------------------------------------------------- live system theme tracking

    private static readonly List<Action> _systemThemeListeners = [];
    private static bool _hooked;

    /// <summary>
    /// Fluent tracks the user's light/dark setting and accent colour, so it must react
    /// when they change them rather than only at startup.
    ///
    /// Returns an unsubscribe handle, and callers must dispose it. The list is static, so
    /// a panel that registers and is then destroyed — which happens on every hot reload,
    /// monitor change and settings edit — would otherwise leave a closure capturing a
    /// closed window in it forever. On the next accent change every dead panel would be
    /// restyled, and the list would grow without bound across a normal session.
    /// </summary>
    public static IDisposable OnSystemThemeChanged(Action callback)
    {
        _systemThemeListeners.Add(callback);
        HookOnce();
        return new Unsubscriber(callback);
    }

    private sealed class Unsubscriber(Action callback) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _systemThemeListeners.Remove(callback);
        }
    }

    private static void HookOnce()
    {
        if (_hooked) return;
        _hooked = true;

        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color))
                return;

            Log.Info($"System personalisation changed ({e.Category}); restyling.");
            foreach (var listener in _systemThemeListeners.ToList())
            {
                try { listener(); }
                catch (Exception ex) { Log.Error("Theme listener threw", ex); }
            }
        };
    }
}
