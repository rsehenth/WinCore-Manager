using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class DashboardPage : UserControl
{
    private readonly MotionGate _performanceMotion;

    public DashboardPage()
    {
        InitializeComponent();
        _performanceMotion = new MotionGate(PerformanceViews, StopPerformanceFade);
        Loaded += (_, _) =>
        {
            if (DataContext is not DashboardViewModel dashboard) return;
            dashboard.Activation.RefreshIfIdle();
            dashboard.Refresh();
            dashboard.EnsureInventory();
        };
    }

    // O comando troca a visualização logo após o clique; a animação já começa sobre o conteúdo novo.
    private void FadePerformance(object sender, RoutedEventArgs e)
    {
        if (_performanceMotion.Allowed)
            PerformanceViews.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { FillBehavior = FillBehavior.Stop });
    }

    private void StopPerformanceFade()
    {
        if (!_performanceMotion.Allowed && PerformanceViews.HasAnimatedProperties)
            PerformanceViews.BeginAnimation(OpacityProperty, null);
    }

    private void OpenActivationRepository(object sender, RoutedEventArgs e)
    {
        if (DataContext is not DashboardViewModel dashboard) return;

        var language = LocalizationService.Current;
        dashboard.Activation.ActivateCommand.Execute(() =>
            LocalizedDialog.Confirm(Window.GetWindow(this), language["WindowsCard.Title"],
                language["WindowsCard.Confirm"], "WindowsCard.OpenRepository"));
    }

    private void OpenWindowsEvents(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.DashboardViewModel model && Window.GetWindow(this) is { } owner)
            WindowsEventsWindow.Open(owner, model.WindowsEvents, 1);
    }

    private void OnNotificationPopupOpened(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
        {
            if (NotificationCenterPopup.IsOpen)
                NotificationPopupRoot.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }));
    }

    private void OnNotificationPopupClosed(object? sender, EventArgs e)
    {
        if (DataContext is DashboardViewModel dashboard)
            dashboard.NotificationCenter.IsOpen = false;
    }

    private void OnNotificationPopupKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (DataContext is DashboardViewModel dashboard)
            dashboard.NotificationCenter.IsOpen = false;
        NotificationBellButton.Focus();
        e.Handled = true;
    }
}
