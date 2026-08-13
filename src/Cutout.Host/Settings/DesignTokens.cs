using System.Windows;

namespace Cutout.Settings;

/// <summary>
/// The design tokens, for a window opened without the settings window behind it.
///
/// Every dialog here is styled from <c>Design.xaml</c>, which the settings window gets for
/// free by merging it in XAML and passing its own <c>Resources</c> down. That stops working
/// the moment a dialog can be opened from somewhere else — the weather location picker is
/// now reachable by right-clicking the cell on the band, with no settings window anywhere —
/// and a dialog handed a dictionary with none of these keys in it comes up with a
/// transparent background and unstyled text.
/// </summary>
public static class DesignTokens
{
    /// <summary>
    /// A fresh dictionary each time rather than one shared instance. It is assigned to a
    /// window's <see cref="FrameworkElement.Resources"/>, two of these windows can be open
    /// at once, and the parse costs less than the dialog it is about to style.
    /// </summary>
    public static ResourceDictionary Load() => new()
    {
        Source = new Uri("pack://application:,,,/Settings/Design.xaml", UriKind.Absolute)
    };
}
