using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class Etapa04BReliabilityAndWmiTests
{
    [Fact]
    public Task External_winpe_card_is_removed_and_disk_events_order_is_preserved() => WpfTestThread.Run(() =>
    {
        try
        {
            foreach (var language in new[] { "pt-BR", "en-US", "es-ES" })
            {
                LocalizationService.Current.Apply(language);
                var view = new MaintenancePage();
                var window = new Window { Content = view, Width = 840, Height = 420, ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };
                try
                {
                    window.Show();
                    window.UpdateLayout();
                    Assert.Null(view.FindName("AdvancedRecoveryCard"));
                    Assert.Null(view.FindName("RecoveryWebsiteButton"));
                    var disk = Assert.IsType<DiskHealthCard>(view.FindName("DiskSection"));
                    var events = Assert.IsType<Border>(view.FindName("WindowsEventsCard"));
                    var sections = Assert.IsType<WinCoreManager.Helpers.PageStack>(disk.Parent);
                    Assert.True(sections.Children.IndexOf(disk) < sections.Children.IndexOf(events));

                    var networkDiagButton = Assert.IsType<Button>(view.FindName("OpenNetworkDiagnosticsButton"));
                    Assert.Equal("OpenNetworkDiagnosticsCommand",
                        BindingOperations.GetBinding(networkDiagButton, Button.CommandProperty)?.Path.Path);
                }
                finally { window.Close(); }
            }
        }
        finally { LocalizationService.Current.Apply("pt-BR"); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task Network_diagnostics_shortcut_navigates_to_network_diagnostics_tab() => WpfTestThread.Run(() =>
    {
        var opened = 0;
        var model = new MaintenanceViewModel(new MaintenanceService(new FakeHistoryService()));
        Assert.False(model.HasNetworkDiagnosticsShortcut);
        Assert.False(model.OpenNetworkDiagnosticsCommand.CanExecute(null));

        model.OpenNetworkDiagnosticsRequested = () => opened++;
        Assert.True(model.HasNetworkDiagnosticsShortcut);
        Assert.True(model.OpenNetworkDiagnosticsCommand.CanExecute(null));
        model.OpenNetworkDiagnosticsCommand.Execute(null);
        Assert.Equal(1, opened);
        return Task.CompletedTask;
    });
}
