using System.Windows;
using System.Windows.Controls;
using WinCoreManager.Helpers;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class UpdateFailureWindow : Window
{
    internal UpdateFailureWindow(UpdateFailureViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        MaxWidth = SystemParameters.WorkArea.Width;
        MaxHeight = SystemParameters.WorkArea.Height;
        SourceInitialized += (_, _) => WindowEffects.Apply(this);
        Loaded += (_, _) => CloseButton.Focus();
    }

    internal static bool Open(Window owner, UpdatePackageResult attempt, Button opener, bool canRetry)
    {
        var dialog = new UpdateFailureWindow(new UpdateFailureViewModel(attempt)) { Owner = owner };
        dialog.RetryButton.Visibility = canRetry ? Visibility.Visible : Visibility.Collapsed;
        try { return dialog.ShowDialog() == true; }
        finally
        {
            if (opener.IsVisible) opener.Focus();
        }
    }

    private void RetryClick(object sender, RoutedEventArgs args) => DialogResult = true;
}
