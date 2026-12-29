using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Threading;
using System.Windows.Data;
using WinCoreManager.ViewModels;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class Etapa04BReliabilityAndWmiTests
{
    [Fact]
    public void Recovery_link_uses_exact_approved_url_and_reports_failure()
    {
        ProcessStartInfo? observed = null;
        var navigation = new EssentialNavigation(info => { observed = info; return false; });
        Assert.False(navigation.OpenAdvancedRecoveryPage());
        Assert.NotNull(observed);
        Assert.Equal("https://filecr.com/windows/winpe-sergei-strelec/?id=707297448000", observed.FileName);
        Assert.True(observed.UseShellExecute);
        Assert.Empty(observed.Arguments);
        Assert.True(EssentialNavigation.RequiresStandardDesktop(observed.FileName));
        Assert.False(EssentialNavigation.RequiresStandardDesktop("https://filecr.com/windows/winpe-sergei-strelec/?id=1"));
    }

    [Fact]
    public void Recovery_opens_only_after_acceptance()
    {
        var opened = 0;
        var model = new MaintenanceViewModel(new MaintenanceService(new FakeHistoryService()))
        {
            RecoveryNavigation = new EssentialNavigation(_ => { opened++; return true; }),
            ConfirmRecoveryNavigation = () => false,
        };
        model.OpenAdvancedRecoveryPageCommand.Execute(null);
        Assert.Equal(0, opened);
        model.ConfirmRecoveryNavigation = () => true;
        model.OpenAdvancedRecoveryPageCommand.Execute(null);
        Assert.Equal(1, opened);
    }

    [Theory]
    [InlineData("pt-BR", true)]
    [InlineData("en-US", false)]
    [InlineData("en-US", null)]
    public Task External_modal_defaults_to_decline_and_launches_only_when_accepted(string language, bool? accept) => WpfTestThread.Run(() =>
    {
        LocalizationService.Current.Apply(language);
        var loc = LocalizationService.Current;
        var launches = 0;
        var model = new MaintenanceViewModel(new MaintenanceService(new FakeHistoryService()))
        {
            RecoveryNavigation = new EssentialNavigation(_ => { launches++; return true; }),
        };
        _ = Dispatcher.CurrentDispatcher.InvokeAsync(() =>
        {
            var dialog = Assert.Single(Application.Current.Windows.OfType<LocalizedDialog>());
            Assert.Equal(loc["Maintenance.AdvancedRecovery.ExternalTitle"], dialog.Title);
            Assert.Contains("FileCR", dialog.Message);
            var no = Assert.IsType<Button>(dialog.FindName("CancelButton"));
            Assert.True(no.IsDefault && no.IsCancel);
            Assert.Equal(loc["Message.No"], no.Content);
            Assert.Equal(0, launches);
            if (accept is null) dialog.Close();
            else
            {
                var button = accept.Value ? Assert.IsType<Button>(dialog.FindName("AcceptButton")) : no;
                var automation = new ButtonAutomationPeer(button);
                Assert.IsAssignableFrom<IInvokeProvider>(automation.GetPattern(PatternInterface.Invoke)).Invoke();
            }
        }, DispatcherPriority.ApplicationIdle);
        model.OpenAdvancedRecoveryPageCommand.Execute(null);
        Assert.Equal(accept == true ? 1 : 0, launches);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Button_is_localized_and_fits_the_maintenance_card() => WpfTestThread.Run(() =>
    {
        try
        {
            foreach (var (language, label) in new[] { ("pt-BR", "Acessar página"), ("en-US", "Visit website") })
            {
                LocalizationService.Current.Apply(language);
                var view = new MaintenancePage();
                var window = new Window { Content = view, Width = 840, Height = 420, ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };
                try
                {
                    window.Show(); window.UpdateLayout();
                    var button = Assert.IsType<Button>(view.FindName("RecoveryWebsiteButton"));
                    Assert.Equal(label, button.Content);
                    Assert.Equal("OpenAdvancedRecoveryPageCommand", BindingOperations.GetBinding(button, Button.CommandProperty)?.Path.Path);
                    Assert.True(button.DesiredSize.Width > 0);
                    var disk = Assert.IsType<DiskHealthCard>(view.FindName("DiskSection"));
                    var events = Assert.IsType<Border>(view.FindName("WindowsEventsCard"));
                    var sections = Assert.IsType<WinCoreManager.Helpers.PageStack>(disk.Parent);
                    Assert.True(sections.Children.IndexOf(disk) < sections.Children.IndexOf(events));
                    var card = Assert.IsType<Border>(view.FindName("AdvancedRecoveryCard"));
                    Assert.True(button.DesiredSize.Width <= card.ActualWidth);
                }
                finally { window.Close(); }
            }
        }
        finally { LocalizationService.Current.Apply("pt-BR"); }
        return Task.CompletedTask;
    });
}
