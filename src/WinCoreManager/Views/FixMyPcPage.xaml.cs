using System.Windows;
using System.Windows.Controls;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class FixMyPcPage : UserControl
{
    public FixMyPcPage() => InitializeComponent();

    private void OpenIntro(object sender, RoutedEventArgs e) => FixMyPcIntroWindow.Open(Window.GetWindow(this));

    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        // The event also bubbles from the lists inside the tabs.
        if (e.OriginalSource != Tabs || Tabs.SelectedItem is not TabItem { Content: null } tab) return;
        tab.Content = (FixTab)Tabs.SelectedIndex switch
        {
            FixTab.Hardware => new FixHardwareView(),
            FixTab.System => new FixSystemView(),
            FixTab.Recommendations => new FixRecommendationsView(),
            FixTab.History => new FixHistoryView(),
            _ => new FixOverviewView(),
        };
    }
}
