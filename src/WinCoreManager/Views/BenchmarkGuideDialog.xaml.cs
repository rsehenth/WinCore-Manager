using System.Windows;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Services;

namespace WinCoreManager.Views;

/// <summary>Explicação da pontuação do Benchmark (texto fiel a docs/BENCHMARK.md).</summary>
internal partial class BenchmarkGuideDialog : Window
{
    private readonly IExternalNavigation _external;

    internal BenchmarkGuideDialog(Window? owner, IExternalNavigation external)
    {
        InitializeComponent();
        _external = external;
        if (owner?.IsVisible == true) Owner = owner;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        MaxHeight = Math.Min(MaxHeight, SystemParameters.WorkArea.Height - 32);
        SourceInitialized += (_, _) => WindowEffects.Apply(this);
    }

    private void Learn(object sender, RoutedEventArgs e)
    {
        var opened = _external.OpenWeb(WindowsExternalNavigation.BenchmarkGuide);
        LinkError.Text = opened ? "" : LocalizationService.Current["Message.CouldNotOpenTheDefaultBrowser"];
        LinkError.Visibility = opened ? Visibility.Collapsed : Visibility.Visible;
    }
}
