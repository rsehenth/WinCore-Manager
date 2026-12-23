using System.Windows.Controls;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class GamingOverviewView : UserControl
{
    public GamingOverviewView() => InitializeComponent();

    private GamingBoostViewModel? Page => DataContext as GamingBoostViewModel;

    private async void OnAppsOpened(object? sender, EventArgs e)
    {
        if (Page is { } page) await page.ListAppsAsync();
    }

    private void OnProcessPicked(object sender, SelectionChangedEventArgs e)
    {
        if (Page is { } page && sender is ComboBox { DataContext: GameSessionRow row, SelectedItem: RunningAppRow app }) page.PickProcess(row, app);
    }
}
