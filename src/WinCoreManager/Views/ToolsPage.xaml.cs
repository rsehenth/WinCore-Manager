using System.Windows.Controls;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class ToolsPage : UserControl
{
    public ToolsPage() => InitializeComponent();

    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        // The event also bubbles from the lists inside the tabs.
        if (e.OriginalSource != Tabs || Tabs.SelectedItem is not TabItem tab) return;
        if ((ToolsTab)Tabs.SelectedIndex == ToolsTab.Power) (DataContext as ToolsViewModel)?.Power.Refresh();
        tab.Content ??= (ToolsTab)Tabs.SelectedIndex switch
        {
            ToolsTab.Files => Bound(new FileUnlockView(), nameof(ToolsViewModel.Files)),
            ToolsTab.Power => Bound(new PowerScheduleView(), nameof(ToolsViewModel.Power)),
            _ => new ToolsOverviewView(),
        };

        static UserControl Bound(UserControl view, string part)
        {
            view.SetBinding(DataContextProperty, part);
            return view;
        }
    }
}
