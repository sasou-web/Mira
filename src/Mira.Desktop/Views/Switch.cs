using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace Mira.Desktop.Views;

/// <summary>
/// Mira's switch: a CheckBox that a screen reader or a voice command presses as the mouse and Space do. WPF's own changes
/// what is drawn and never raises Click, so a choice made in Narrator's scan mode showed as made and was not saved
/// (Dell, 2026-12-22).
/// </summary>
public sealed class Switch : CheckBox
{
    public Switch() => SetResourceReference(StyleProperty, typeof(CheckBox));
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(Switch owner) : CheckBoxAutomationPeer(owner), IToggleProvider
    {
        void IToggleProvider.Toggle()
        {
            if (!IsEnabled()) throw new ElementNotEnabledException();
            ((Switch)Owner).OnClick();
        }
    }
}

/// <summary>One choice among several, pressed by a screen reader as by the mouse: see <see cref="Switch"/>.</summary>
public sealed class ChoiceButton : RadioButton
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(ChoiceButton owner) : RadioButtonAutomationPeer(owner), ISelectionItemProvider
    {
        void ISelectionItemProvider.Select()
        {
            if (!IsEnabled()) throw new ElementNotEnabledException();
            ((ChoiceButton)Owner).OnClick();
        }
    }
}
