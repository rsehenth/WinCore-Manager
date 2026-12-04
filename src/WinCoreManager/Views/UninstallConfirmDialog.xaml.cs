using System.Windows;
using System.Windows.Media;
using WinCoreManager.Helpers;
using WinCoreManager.Models;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Views;

public partial class UninstallConfirmDialog : Window
{
    public UninstallConfirmDialog(UninstallConfirmationRequest request)
    {
        InitializeComponent();
        DataContext = request;
        MaxHeight = SystemParameters.WorkArea.Height;
        SourceInitialized += (_, _) => WindowEffects.Apply(this);
        if (request.Programs is [var program])
            Loaded += (_, _) => LoadIconAsync(program);
    }

    public static bool Show(Window owner, UninstallConfirmationRequest request)
    {
        var dialog = new UninstallConfirmDialog(request) { Owner = owner };
        if (owner.ActualHeight > 0) dialog.MaxHeight = Math.Min(dialog.MaxHeight, owner.ActualHeight);
        if (owner.ActualWidth > 0) dialog.Width = Math.Min(dialog.Width, owner.ActualWidth);
        return dialog.ShowDialog() == true;
    }

    private async void LoadIconAsync(InstalledProgram program)
    {
        using var cancellation = new CancellationTokenSource();
        void Cancel(object? sender, EventArgs args) => cancellation.Cancel();
        Closed += Cancel;
        try
        {
            if (await ProgramIconService.ForProgramAsync(program, cancellation.Token) is ImageSource icon &&
                !cancellation.IsCancellationRequested)
            {
                ProgramIcon.Source = icon;
                ProgramIcon.Visibility = Visibility.Visible;
                DefaultIcon.Visibility = Visibility.Collapsed;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) when (MachineUninstallPolicy.IsValidationError(ex) || ex is InvalidOperationException)
        {
            System.Diagnostics.Debug.WriteLine(ex.GetType().Name);
        }
        finally { Closed -= Cancel; }
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
