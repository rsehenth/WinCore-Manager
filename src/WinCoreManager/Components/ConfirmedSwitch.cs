using System.Windows.Controls;

namespace WinCoreManager.Components;

// The command requests consent. IsChecked changes only after a verified refresh.
public sealed class ConfirmedSwitch : CheckBox
{
    protected override void OnToggle() { }
}
