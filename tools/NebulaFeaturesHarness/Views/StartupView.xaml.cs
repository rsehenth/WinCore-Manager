using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace NebulaFeatures.Views;

public partial class StartupView : UserControl
{
    public StartupView()
    {
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            SummaryCards.Visibility = e.NewSize.Height < 700 || e.NewSize.Width < 720 ? Visibility.Collapsed : Visibility.Visible;
            SourceColumn.Visibility = e.NewSize.Width < 800 ? Visibility.Collapsed : Visibility.Visible;
            ImpactColumn.Visibility = e.NewSize.Width < 700 ? Visibility.Collapsed : Visibility.Visible;
        };
    }

    // Reaplica a intenção do ViewModel antes de o comando alternar o pendente.
    private void OnSwitchClick(object sender, RoutedEventArgs e) =>
        ((CheckBox)sender).GetBindingExpression(ToggleButton.IsCheckedProperty)?.UpdateTarget();
}
