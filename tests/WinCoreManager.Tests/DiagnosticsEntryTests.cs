using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class StartupPresentationTests
{
    [Fact]
    public Task Advanced_diagnostics_opens_from_the_dashboard_introduces_itself_once_and_analyzes_nothing() => WpfTestThread.Run(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCoreManager.Tests", Guid.NewGuid().ToString("N"));
        var settings = new SettingsService(Path.Combine(root, "app"), Path.Combine(root, "data"));
        var screens = new ScreenFixture();
        var vm = screens.CreateMain(viewSettings: new(settings, new FakeHistoryService(), new OfflineWinGet(), null, null,
            new SelfUpdateViewModel(settings, NoReleaseChecks, GitHubReleases.InstalledVersion, settings.DataDirectory)));
        var page = new FixMyPcViewModel(() => throw new InvalidOperationException("Nothing should be analyzed."), new(Path.Combine(root, "history.json")));
        vm.Attach(page);
        Assert.Equal([vm.Dashboard, page], vm.NavItems.Take(2).Select(item => item.ViewModel));

        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0, Width = 1280, Height = 900 };
        try
        {
            window.Show();
            await Idle(window);
            var dashboard = Assert.Single(Descendants<DashboardPage>(window));
            var card = Assert.IsType<Border>(dashboard.FindName("DiagnosticsCard"));
            var disks = Assert.Single(Descendants<DiskHealthCard>(dashboard));
            Assert.Same(disks.Parent, card.Parent);
            Assert.True(Top(disks) < Top(card));
            Assert.Empty(window.OwnedWindows);

            Assert.IsType<Button>(dashboard.FindName("OpenDiagnosticsButton")).Command.Execute("diagnostics");
            Assert.Same(page, vm.CurrentViewModel);
            var intro = await Intro();
            Assert.True(intro is { ContinueButton: { IsDefault: true, IsCancel: true } });
            Assert.DoesNotContain(intro.Points.Items.Cast<FixMyPcIntroWindow.Point>(), point => point.Text.Contains("FixMyPc.", StringComparison.Ordinal));
            intro.ContinueButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Idle(window);
            Assert.True(new SettingsService(Path.Combine(root, "app"), Path.Combine(root, "data")).Settings.DiagnosticsIntroShown);

            vm.NavItems[0].IsSelected = true;
            await Idle(window);
            vm.NavItems[1].IsSelected = true;
            await Idle(window);
            Assert.Empty(window.OwnedWindows);

            // The page can always bring it back.
            var again = Intro();
            Assert.Single(Descendants<FixMyPcPage>(window)).IntroButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.True(again.IsCompleted);

            double Top(UIElement element) => element.TranslatePoint(default, dashboard).Y;
            // It is modal: it closes itself in the second visit so that the click that opened it returns.
            async Task<FixMyPcIntroWindow> Intro()
            {
                var second = settings.Settings.DiagnosticsIntroShown;
                for (var wait = 0; wait < 100; wait++)
                {
                    if (window.OwnedWindows.OfType<FixMyPcIntroWindow>().SingleOrDefault() is { IsLoaded: true } shown && (second || settings.Settings.DiagnosticsIntroShown))
                    {
                        if (second) shown.Close();
                        return shown;
                    }
                    await Task.Delay(50);
                }
                throw new TimeoutException("The introduction did not open.");
            }
        }
        finally
        {
            window.Close();
            Directory.Delete(root, recursive: true);
        }
    });
}
