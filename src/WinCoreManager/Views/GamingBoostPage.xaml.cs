using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

/// <summary>Gaming Boost page. All state lives in the view model.</summary>
public partial class GamingBoostPage : UserControl
{
    public GamingBoostPage() => InitializeComponent();

    private GamingBoostViewModel? Page => DataContext as GamingBoostViewModel;

    private void OnNameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ((TextBox)sender).GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    }

    // The open programs are listed only when the user asks to see them.
    private async void OnAppsOpened(object sender, EventArgs e)
    {
        if (Page is { } page) await page.ListAppsAsync();
    }

    private void OnProcessPicked(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: RunningAppRow app, DataContext: GameSessionRow session }) Page?.PickProcess(session, app);
    }

    private void OnConfigureProfile(object sender, RoutedEventArgs e)
    {
        if (Page is { } page) page.SelectedTab = GamingBoostViewModel.ProfilesTab;
    }
}
