using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class StartupPresentationTests
{
    [Fact]
    public Task Page_column_starts_at_the_menu_and_its_cards_wrap_to_one_column_in_a_narrow_window() => WpfTestThread.Run(() =>
    {
        var cards = new TileGrid { MinItemWidth = 560, Masonry = true, KeepColumns = true };
        cards.Children.Add(new Border { Height = 10 });
        cards.Children.Add(new Border { Height = 10 });
        var page = new PageStack { MaxWidth = 1760 };
        page.Children.Add(cards);
        var host = new Grid();
        host.Children.Add(page);
        foreach (var (window, column, second) in new[] { (2300d, 1760d, new Point(1760d / 3, 0)), (1200d, 1200d, new Point(600, 0)), (580d, 580d, new Point(0, 10)) })
        {
            host.Measure(new Size(window, 400));
            host.Arrange(new Rect(0, 0, window, 400));
            Assert.Equal((0d, column), (page.TranslatePoint(new Point(), host).X, page.ActualWidth));
            Assert.Equal(second.X, cards.Children[1].TranslatePoint(new Point(), host).X, 3);
            Assert.Equal(second.Y, cards.Children[1].TranslatePoint(new Point(), host).Y, 3);
        }
        return Task.CompletedTask;
    });

    [Fact]
    public Task App_center_history_refresh_preserves_catalog_containers() => WpfTestThread.Run(async () =>
    {
        var model = CreateAppHub(new ScreenFixture(), new AppHubSimulation());
        var hub = model.AppHub!;
        var view = new AppHubView { DataContext = hub };
        var window = new Window { Content = view, Width = 1080, Height = 720, Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await SettleAppHub(window);
            var card = Descendants<CheckBox>(view).First(item => item.IsVisible && item.DataContext is AppHubCard);
            var changed = new List<string?>();
            hub.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

            model.AppInstallationHistory = [new HistoryRecord { Status = HistoryStatus.Success }];
            await SettleAppHub(window);

            Assert.Single(hub.History);
            Assert.False(hub.IsHistoryEmpty);
            Assert.Equal(new[] { nameof(hub.History), nameof(hub.IsHistoryEmpty) }, changed);
            Assert.Contains(card, Descendants<CheckBox>(view));
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, true)]
    [InlineData("en-US", AppTheme.Light, false)]
    public Task App_center_and_about_render_at_both_window_sizes(string language, AppTheme theme, bool minimum) =>
        WpfTestThread.Run(async () =>
        {
            var locale = LocalizationService.Current;
            locale.Apply(language);
            ThemeResources.Install(Application.Current.Resources, theme);
            var screens = new ScreenFixture();
            var winGet = new AppHubSimulation();
            var model = CreateAppHub(screens, winGet);
            var vm = screens.CreateMain(essentials: model);
            var hub = model.AppHub!;
            var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
            if (minimum)
            {
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
            }

            try
            {
                window.Show();
                Assert.Equal(Math.Min(minimum ? 840 : 1280, SystemParameters.WorkArea.Width), window.ActualWidth);
                Assert.Equal(Math.Min(minimum ? 420 : 820, SystemParameters.WorkArea.Height), window.ActualHeight);
                vm.NavItems.Single(item => item.ViewModel == model).IsSelected = true;
                await model.OpenAppCenterCommand.ExecutionTask!;
                await SettleAppHub(window);
                Assert.Equal(0, winGet.InventoryCalls);
                Assert.Equal(0, winGet.InstallCalls);
                var view = Assert.Single(Descendants<AppHubView>(window));
                var check = Assert.IsType<Button>(view.FindName("CheckInstalledButton"));
                var loader = Assert.IsType<ProgressBar>(view.FindName("CheckInstalledProgress"));
                Assert.Same(hub.RefreshCommand, check.Command);
                Assert.Same(view.FindResource("PrimaryButton"), check.Style.BasedOn);
                Assert.Equal(locale["AppHub.Check"], AutomationProperties.GetName(check));
                Assert.True(check.IsEnabled && check.IsVisible);
                Assert.False(loader.IsVisible);

                hub.SelectedCategory = AppCategory.Browser;
                model.SetAppSelected("chrome", true);
                var tabs = Assert.Single(Descendants<TabControl>(view));
                for (var index = 0; index < tabs.Items.Count; index++)
                {
                    tabs.SelectedIndex = index;
                    await SettleAppHub(window);
                    Assert.Equal(index, hub.SelectedTab);
                    Assert.Equal(AppCategory.Browser, hub.SelectedCategory);
                    Assert.Equal("chrome", Assert.Single(model.SelectedAppIds));
                }

                tabs.SelectedIndex = 0;
                await SettleAppHub(window);
                var catalog = Assert.IsAssignableFrom<FrameworkElement>(tabs.SelectedContent);
                var card = Descendants<CheckBox>(catalog).First(item => item.IsVisible && item.DataContext is AppHubCard { Key: "chrome" });
                Assert.True(card.IsEnabled && card.IsChecked == true);

                hub.SelectedCategory = AppCategory.All;
                await SettleAppHub(window);
                tabs.SelectedIndex = 1;
                await SettleAppHub(window);

                vm.AboutNavItem.IsSelected = true;
                await SettleAppHub(window);
                var about = Assert.Single(Descendants<AboutPage>(window));
                var grid = Assert.IsType<TileGrid>(about.FindName("FeatureGrid"));
                var modules = grid.Children.Cast<HeaderedContentControl>().ToArray();
                Assert.Equal(19, modules.Length);
                Assert.Equal(locale["About.FeatureDashboard"], modules[0].Header);
                Assert.Equal(locale["DriverInfo.Title"], modules[2].Header);
                Assert.Equal(locale["UI.Tweaks"], modules[8].Header);
                AssertModule("ProcessMonitor.Title", locale["About.FeatureProcessMonitorDetails"]);
                AssertModule("Widget.Title", locale["About.FeatureWidgetDetails"]);
                AssertModule("About.FeatureEssentials",
                    locale.Format("About.FeatureEssentialsDetails", EssentialAppCatalog.Apps.Count));
                Assert.All(modules, module =>
                {
                    Assert.IsAssignableFrom<Geometry>(module.Tag);
                    Assert.False(string.IsNullOrWhiteSpace(Assert.IsType<TextBlock>(module.Content).Text));
                    Assert.Equal(module.Header, Descendants<TextBlock>(module).First().Text);
                    Assert.True(module.ActualWidth > 0);
                });
                var texts = Descendants<TextBlock>(about).Select(block => block.Text).ToArray();
                Assert.Contains(locale["About.OperationsNotice"], texts);
                Assert.Contains(locale["About.ThirdPartyNoticesOnGitHub"], texts);
                Assert.Contains("Lucas Sehnem", texts);
                Assert.Contains(texts, value => value.Contains(screens.About.AppVersion, StringComparison.Ordinal));
                var scroll = Assert.Single(Descendants<ScrollViewer>(about));
                Assert.Equal(0, scroll.ScrollableWidth);

                void AssertModule(string headerKey, string expectedDescription)
                {
                    var module = Assert.Single(modules, module => Equals(module.Header, locale[headerKey]));
                    Assert.Equal(expectedDescription, Assert.IsType<TextBlock>(module.Content).Text);
                }
            }
            finally
            {
                window.Close();
                ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
            }
        });

    [Theory]
    [InlineData(AppInstallState.Installed, "pt-BR", AppTheme.Dark, false)]
    [InlineData(AppInstallState.Cancelled, "en-US", AppTheme.Dark, false)]
    [InlineData(AppInstallState.Failed, "pt-BR", AppTheme.Light, true)]
    public Task App_center_check_and_queue_show_simulated_operation_states(
        AppInstallState outcome, string language, AppTheme theme, bool minimum) =>
        WpfTestThread.Run(async () =>
        {
            var locale = LocalizationService.Current;
            locale.Apply(language);
            ThemeResources.Install(Application.Current.Resources, theme);
            var screens = new ScreenFixture();
            var winGet = new AppHubSimulation();
            var model = CreateAppHub(screens, winGet);
            var vm = screens.CreateMain(essentials: model);
            var hub = model.AppHub!;
            var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
            if (minimum)
            {
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
            }
            model.ConfirmInstallation = packages => Assert.Single(packages).Id == "Google.Chrome";
            var receipts = new WinGetInterruptionStore(screens.Settings.DataDirectory);
            model.TryReservePackageChange = (PackageChangeKind kind, string target, out PackageChangeReservation? reservation) =>
            {
                reservation = new(receipts.BeginExternal(kind, target), () => { });
                return true;
            };

            try
            {
                window.Show();
                vm.NavItems.Single(item => item.ViewModel == model).IsSelected = true;
                await model.OpenAppCenterCommand.ExecutionTask!;
                await SettleAppHub(window);
                var page = Assert.Single(Descendants<AppHubView>(window));
                var check = Assert.IsType<Button>(page.FindName("CheckInstalledButton"));
                var loader = Assert.IsType<ProgressBar>(page.FindName("CheckInstalledProgress"));
                var refresh = hub.RefreshCommand.ExecuteAsync(null);
                await SettleAppHub(window);
                Assert.True(hub.IsLoading);
                Assert.False(check.IsEnabled);
                Assert.Equal(locale["AppHub.Checking"], AutomationProperties.GetName(check));
                Assert.True(loader.IsVisible && loader.IsIndeterminate);
                var progressPanel = Assert.IsType<Border>(page.FindName("CheckProgressPanel"));
                Assert.True(progressPanel.IsVisible);
                Assert.Contains(Descendants<TextBlock>(progressPanel), text => text.IsVisible && text.Text == hub.CheckPhaseText);
                if (outcome == AppInstallState.Cancelled)
                {
                    Assert.True(hub.CancelRefreshCommand.CanExecute(null));
                    hub.CancelRefreshCommand.Execute(null);
                    await refresh;
                    Assert.False(model.AppCenterChecked);
                    Assert.True(check.IsEnabled);
                    Assert.False(loader.IsVisible);
                    refresh = hub.RefreshCommand.ExecuteAsync(null);
                }
                winGet.InventoryReady.SetResult();
                await refresh;
                Assert.True(model.AppCenterChecked);
                Assert.True(check.IsEnabled);
                Assert.False(loader.IsVisible);
                Assert.True(progressPanel.IsVisible);
                Assert.Contains(Descendants<TextBlock>(progressPanel), text => text.IsVisible && text.Text == hub.CheckSummaryTitle);

                hub.SelectedCategory = AppCategory.Browser;
                model.SetAppSelected("chrome", true);
                Assert.True(hub.InstallCommand.CanExecute(null));
                var installation = hub.InstallCommand.ExecuteAsync(null);
                await SettleAppHub(window);
                Assert.Equal(1, winGet.InstallCalls);
                Assert.False(check.IsEnabled);
                Assert.False(loader.IsVisible);
                var tabs = Assert.Single(Descendants<TabControl>(page));
                Assert.Equal(2, tabs.SelectedIndex);
                Assert.Equal(AppInstallState.Installing, Assert.Single(hub.Queue).Progress.State);
                Assert.Equal(42, Assert.Single(hub.Queue).Progress.Percent);

                tabs.SelectedIndex = 0;
                await SettleAppHub(window);
                var card = Descendants<CheckBox>((FrameworkElement)tabs.SelectedContent)
                    .First(item => item.IsVisible && item.DataContext is AppHubCard { Key: "chrome" });
                Assert.False(card.IsEnabled);
                tabs.SelectedIndex = 2;
                await SettleAppHub(window);

                if (outcome == AppInstallState.Cancelled)
                    hub.CancelAllCommand.Execute(null);
                winGet.InstallReady.SetResult(outcome);
                await installation;
                await SettleAppHub(window);
                Assert.Equal(outcome, Assert.Single(hub.Queue).Progress.State);
                Assert.True(check.IsEnabled);
                Assert.Equal(AppCategory.Browser, hub.SelectedCategory);
                Assert.Equal("chrome", Assert.Single(model.SelectedAppIds));

                tabs.SelectedIndex = 3;
                await SettleAppHub(window);
                Assert.Single(hub.History);
                var history = Assert.Single(Descendants<DataGrid>((FrameworkElement)tabs.SelectedContent));
                Assert.Single(Descendants<DataGridRow>(history));
            }
            finally
            {
                winGet.InventoryReady.TrySetResult();
                winGet.InstallReady.TrySetResult(AppInstallState.Failed);
                if (hub.RefreshCommand.ExecutionTask is { } refresh) await refresh;
                if (hub.InstallCommand.ExecutionTask is { } install) await install;
                window.Close();
                ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
            }
        });

    private static EssentialsViewModel CreateAppHub(ScreenFixture screens, AppHubSimulation winGet)
    {
        var store = new FunctionalStateStore(screens.Settings.DataDirectory);
        var kits = new AppKitStore(store);
        kits.Save("Navegação / Browsing", ["chrome", "firefox"]);
        return new(new EssentialNavigation(_ => false), winGet, new AppCenter(winGet, new HistoryService(screens.Settings)),
            kits, new AppCenterIcons(store));
    }

    private static async Task SettleAppHub(Window window)
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    private sealed class AppHubSimulation : IAppWinGet, IEssentialInstallationService
    {
        private bool _installed;
        public int InventoryCalls { get; private set; }
        public int InstallCalls { get; private set; }
        public TaskCompletionSource InventoryReady { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<AppInstallState> InstallReady { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IReadOnlyDictionary<string, EssentialDetection>> DetectAsync(CancellationToken token)
        {
            InventoryCalls++;
            await InventoryReady.Task.WaitAsync(token);
            return new Dictionary<string, EssentialDetection>();
        }

        public Task<EssentialDetection> DetectAppAsync(string id, CancellationToken token) =>
            Task.FromResult(_installed && id == "chrome"
                ? new EssentialDetection(EssentialState.Installed, "2.0") : new EssentialDetection(EssentialState.NotInstalled));

        public async Task<ProcessRunResult> InstallAppAsync(string id, Action<string, double?> stage,
            WinGetProcessControl control, CancellationToken token)
        {
            InstallCalls++;
            stage("UpdateOperation.Downloading", 42);
            var outcome = await InstallReady.Task;
            if (outcome == AppInstallState.Cancelled)
            {
                Assert.True(token.IsCancellationRequested);
                return new() { StartFailed = true, Cancelled = true, HasExitCode = false };
            }
            control.PersistLaunchIntent?.Invoke();
            control.RootIdentity = new(900_000, 1234L);
            _installed = outcome == AppInstallState.Installed;
            return new()
            {
                HasExitCode = true,
                ExitCode = _installed ? 0 : 1,
                Observation = new(ControlledProcessState.Exited, DelegatedProcessState.Possible),
            };
        }
    }
}
