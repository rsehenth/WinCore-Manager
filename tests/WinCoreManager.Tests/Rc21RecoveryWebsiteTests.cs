using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed class Rc21RecoveryWebsiteTests
{
    [Fact]
    public void Recovery_link_uses_exact_approved_url_and_reports_failure()
    {
        ProcessStartInfo? observed = null;
        var navigation = new EssentialNavigation(info => { observed = info; return false; });
        Assert.False(navigation.OpenAdvancedRecoveryPage());
        Assert.NotNull(observed);
        Assert.Equal("https://sergeistrelec.name/", observed.FileName);
        Assert.True(observed.UseShellExecute);
        Assert.Empty(observed.Arguments);
        Assert.True(EssentialNavigation.RequiresStandardDesktop(observed.FileName));
        Assert.False(EssentialNavigation.RequiresStandardDesktop("https://sergeistrelec.name/?other=1"));
    }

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
