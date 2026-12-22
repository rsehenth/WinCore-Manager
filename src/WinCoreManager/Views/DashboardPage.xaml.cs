using System.Windows;
using System.Windows.Controls;
using WinCoreManager.Localization;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class DashboardPage : UserControl
{
    public DashboardPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (DataContext is not DashboardViewModel dashboard) return;
            dashboard.Activation.RefreshIfIdle();
            dashboard.Refresh();
            dashboard.EnsureInventory();
        };
    }

    private void OpenActivationRepository(object sender, RoutedEventArgs e)
    {
        if (DataContext is not DashboardViewModel dashboard) return;

        var language = LocalizationService.Current;
        dashboard.Activation.ActivateCommand.Execute(() =>
            LocalizedDialog.Confirm(Window.GetWindow(this), language["WindowsCard.Title"],
                language["WindowsCard.Confirm"], "WindowsCard.OpenRepository", symbol: "external"));
    }

    private void OpenWindowsEvents(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.DashboardViewModel model && Window.GetWindow(this) is { } owner)
            WindowsEventsWindow.Open(owner, model.WindowsEvents, 1);
    }
}
