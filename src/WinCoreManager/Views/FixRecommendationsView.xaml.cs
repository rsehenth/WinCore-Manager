using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace WinCoreManager.Views;

public partial class FixRecommendationsView : UserControl
{
    public FixRecommendationsView() => InitializeComponent();

    /// <summary>The button that brought the person here is gone, so the focus goes to the title of the new panel and the reading starts there.</summary>
    private void OnPanelShown(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true || sender is not FrameworkElement { Tag: FrameworkElement title }) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { title.BringIntoView(); title.Focus(); });
    }
}
