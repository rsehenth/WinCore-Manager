using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace WinCoreManager.Views;

public partial class StartupPage : UserControl
{
    public StartupPage()
    {
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            SummaryCards.Visibility = e.NewSize.Height < 700 || e.NewSize.Width < 720 ? Visibility.Collapsed : Visibility.Visible;
            SourceColumn.Visibility = e.NewSize.Width < 800 ? Visibility.Collapsed : Visibility.Visible;
            ImpactColumn.Visibility = e.NewSize.Width < 700 ? Visibility.Collapsed : Visibility.Visible;
        };
    }

    // Reaplica o estado do ViewModel antes de o comando alterar a intenção pendente.
    private void OnSwitchClick(object sender, RoutedEventArgs e) =>
        ((CheckBox)sender).GetBindingExpression(ToggleButton.IsCheckedProperty)?.UpdateTarget();
}
