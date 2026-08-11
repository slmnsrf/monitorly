using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Cutout.Shell;

/// <summary>
/// The card a widget tile is drawn on, presented to accessibility clients as a single
/// element rather than as the pile of TextBlocks it is made of.
///
/// <para>Without this a screen reader walks into the tile and reads its parts as unrelated
/// items — "CPU", then "42", then "%", then a private-use character from the Segoe MDL2
/// affordance glyph, which comes out as garbage or silence depending on the engine. The
/// visual design relates those parts by position, size and colour, and none of that
/// survives being spoken.</para>
///
/// <para>WPF has no equivalent of WinUI's <c>AccessibilityView="Raw"</c>, so the subtree is
/// collapsed by returning an automation peer with no children. The reading comes from
/// <c>AutomationProperties.Name</c>, which the view model composes as one sentence.</para>
/// </summary>
public sealed class TileSurface : Border
{
    protected override AutomationPeer OnCreateAutomationPeer() => new TilePeer(this);

    private sealed class TilePeer(TileSurface owner) : FrameworkElementAutomationPeer(owner)
    {
        /// <summary>A tile is a readout, not a container. Text is the closest UIA control type.</summary>
        protected override AutomationControlType GetAutomationControlTypeCore() =>
            AutomationControlType.Text;

        /// <summary>Collapses the subtree: the whole reading is on this element's Name.</summary>
        protected override List<AutomationPeer> GetChildrenCore() => [];

        protected override string GetClassNameCore() => nameof(TileSurface);

        /// <summary>
        /// Falls back to the bound name explicitly. FrameworkElementAutomationPeer reads
        /// AutomationProperties.Name already, but a Border with no Name and no children
        /// would otherwise surface as an unnamed element with nothing to announce.
        /// </summary>
        protected override string GetNameCore()
        {
            var name = AutomationProperties.GetName(owner);
            return string.IsNullOrWhiteSpace(name) ? base.GetNameCore() : name;
        }

        /// <summary>
        /// A tile is not focusable and never in the tab order — the panel is
        /// WS_EX_NOACTIVATE — so saying otherwise would advertise navigation that cannot
        /// happen.
        /// </summary>
        protected override bool IsKeyboardFocusableCore() => false;
    }
}
