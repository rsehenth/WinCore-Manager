using System.Windows;
using WinCoreManager.Helpers;
using WinCoreManager.Models;

namespace WinCoreManager.Views;

public partial class PostUninstallOfferDialog : Window
{
    public PostUninstallOfferDialog(PostUninstallOfferRequest request)
    {
        InitializeComponent();
        DataContext = request;
        MaxHeight = SystemParameters.WorkArea.Height;
        MaxWidth = SystemParameters.WorkArea.Width;
        SourceInitialized += (_, _) => WindowEffects.Apply(this);
    }

    public static bool Show(Window owner, PostUninstallOfferRequest request)
    {
        var dialog = new PostUninstallOfferDialog(request) { Owner = owner };
        if (owner.ActualHeight > 0) dialog.MaxHeight = Math.Min(dialog.MaxHeight, owner.ActualHeight);
        if (owner.ActualWidth > 0) dialog.Width = Math.Min(dialog.Width, owner.ActualWidth);
        return dialog.ShowDialog() == true;
    }

    private void OnScanClick(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnFinishClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
