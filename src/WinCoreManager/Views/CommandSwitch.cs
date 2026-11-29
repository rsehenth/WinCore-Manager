using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace WinCoreManager.Views;

/// <summary>
/// A switch bound to a command. WPF runs a ToggleButton command only on click, so UI Automation's Toggle
/// (screen readers) would flip the visual state and do nothing; here Toggle performs the click.
/// </summary>
public sealed class CommandSwitch : CheckBox
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(CommandSwitch owner) : CheckBoxAutomationPeer(owner), IToggleProvider
    {
        void IToggleProvider.Toggle()
        {
            if (!IsEnabled()) throw new ElementNotEnabledException();
            // Posted like WPF's own Invoke: a modal dialog must not hold the automation caller.
            owner.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, owner.OnClick);
        }
    }
}
