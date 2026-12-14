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

    internal static void Open(Window owner, UpdatePackageResult attempt, Button opener)
    {
        var dialog = new UpdateFailureWindow(new UpdateFailureViewModel(attempt)) { Owner = owner };
        try { dialog.ShowDialog(); }
        finally
        {
            if (opener.IsVisible) opener.Focus();
        }
    }
}
