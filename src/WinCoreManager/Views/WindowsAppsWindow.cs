using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

internal sealed class WindowsAppsWindow : Window
{
    private readonly WindowsAppsViewModel _model;

    internal WindowsAppsWindow(Window owner, WindowsAppsViewModel model)
    {
        _model = model;
        Owner = owner;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Width = Math.Min(880, SystemParameters.WorkArea.Width);
        Height = Math.Min(720, SystemParameters.WorkArea.Height);
        MinWidth = Math.Min(440, Width);
        MinHeight = Math.Min(360, Height);
        SetBinding(TitleProperty, new Binding("[Functional.WindowsApps]") { Source = LocalizationService.Current });
        SetResourceReference(BackgroundProperty, "WindowBgBrush");
        SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
        SetResourceReference(FontFamilyProperty, "FontUi");
        Content = new WindowsAppsView { DataContext = model };
        SourceInitialized += (_, _) => WindowEffects.Apply(this);
        model.ConfirmRemoval = request => UninstallConfirmDialog.Show(this, request);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = _model.IsRemoving;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _model.ConfirmRemoval = null;
        base.OnClosed(e);
    }
}
