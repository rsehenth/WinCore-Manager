using System.Windows;
using System.Windows.Controls;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class HistoryPage : UserControl
{
    public HistoryPage()
    {
        InitializeComponent();
    }

    private async void OnShowResidueSnapshotClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is HistoryViewModel viewModel && Window.GetWindow(this) is { } owner)
            await viewModel.TriggerShowResidueSnapshot(owner);
    }

    private async void OnRecoverResiduesClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is HistoryViewModel viewModel && Window.GetWindow(this) is { } owner)
        {
            await viewModel.TriggerRecoverResidues(owner);
        }
    }

    private void OnOpenBackupsClick(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is { } owner)
            ResidueBackupWindow.Show(owner);
    }
}
