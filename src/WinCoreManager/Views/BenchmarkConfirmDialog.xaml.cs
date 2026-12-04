using System.Windows;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;

namespace WinCoreManager.Views;

/// <summary>Confirmação do benchmark completo. Cancelar e Esc devolvem falso; só "Iniciar benchmark" devolve verdadeiro.</summary>
internal partial class BenchmarkConfirmDialog : Window
{
    internal BenchmarkConfirmDialog(Window? owner, string? drive)
    {
        InitializeComponent();
        if (owner?.IsVisible == true) Owner = owner;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        MaxHeight = Math.Min(MaxHeight, SystemParameters.WorkArea.Height - 32);
        DiskStep.Text = drive is null ? LocalizationService.Current["Benchmark.FullConfirm.DiskNoDrive"]
            : LocalizationService.Current.Format("Benchmark.FullConfirm.Disk", drive);
        SourceInitialized += (_, _) => WindowEffects.Apply(this);
    }

    private void Start(object sender, RoutedEventArgs e) => DialogResult = true;
}
