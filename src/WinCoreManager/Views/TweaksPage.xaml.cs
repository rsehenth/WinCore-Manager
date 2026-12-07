using System.Windows;
using System.Windows.Controls;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class TweaksPage : UserControl
{
    public TweaksPage() => InitializeComponent();

    private void OnOptimizationGroupExpanded(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, e.OriginalSource) || sender is not Expander { DataContext: OptimizationGroup group } ||
            DataContext is not TweaksViewModel model || !model.Page.Advanced) return;
        if (group.Rows.Any(row => row.Reading.Definition == OptimizationCatalog.DeliveryOptimization &&
            row.Reading.Observation.State == OptimizationState.Pending) && model.RefreshDeliveryCommand.CanExecute(null))
            model.RefreshDeliveryCommand.Execute(null);
    }
}

