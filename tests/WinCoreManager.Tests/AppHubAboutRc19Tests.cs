using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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

    [Fact]
    public Task App_center_tab_content_does_not_use_the_tab_header_cursor() => WpfTestThread.Run(() =>
    {
        var view = new AppHubView();
        var window = new Window { Content = view, Width = 1000, Height = 620, Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            var tabs = Assert.Single(Descendants<TabControl>(view));
            for (var index = 0; index < tabs.Items.Count; index++)
            {
                tabs.SelectedIndex = index;
                window.UpdateLayout();
                Assert.Equal(Cursors.Hand, CursorOver((TabItem)tabs.Items[index]));
                Assert.Equal(Cursors.Arrow, CursorOver((FrameworkElement)tabs.SelectedContent));
            }
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, false)]
    [InlineData("pt-BR", AppTheme.Dark, true)]
    [InlineData("pt-BR", AppTheme.Light, false)]
    [InlineData("pt-BR", AppTheme.Light, true)]
    [InlineData("en-US", AppTheme.Dark, false)]
    [InlineData("en-US", AppTheme.Dark, true)]
    [InlineData("en-US", AppTheme.Light, false)]
    [InlineData("en-US", AppTheme.Light, true)]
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
                var background = Assert.IsType<LinearGradientBrush>(check.Background);
                var foreground = Assert.IsType<SolidColorBrush>(check.Foreground);
                Assert.Equal(Colors.White, foreground.Color);
                Assert.All(background.GradientStops, stop =>
                {
                    var color = stop.Color;
                    Assert.True(color.B > color.R && color.B > color.G);
                    var luminance = 0.2126 * color.ScR + 0.7152 * color.ScG + 0.0722 * color.ScB;
                    Assert.True(1.05 / (luminance + 0.05) >= 4.5);
                });

                hub.SelectedCategory = AppCategory.Browser;
                model.SetAppSelected("chrome", true);
                var tabs = Assert.Single(Descendants<TabControl>(view));
                for (var index = 0; index < tabs.Items.Count; index++)
                {
                    tabs.SelectedIndex = index;
                    await SettleAppHub(window);
                    Assert.Equal(index, hub.SelectedTab);
                    var content = Assert.IsAssignableFrom<FrameworkElement>(tabs.SelectedContent);
                    Assert.Equal(Cursors.Arrow, CursorOver(content));
                    Assert.Equal(Cursors.Hand, CursorOver((TabItem)tabs.Items[index]));
                    foreach (var button in Descendants<Button>(content).Where(button => button.IsVisible && button.IsEnabled))
                        Assert.Equal(Cursors.Hand, CursorOver(button));
                    if (index is 0 or 1)
                    {
                        var textBox = Descendants<TextBox>(content).First(box => box.IsVisible);
                        Assert.Equal(Cursors.IBeam, CursorOver(textBox));
                    }
                    Assert.Equal(AppCategory.Browser, hub.SelectedCategory);
                    Assert.Equal("chrome", Assert.Single(model.SelectedAppIds));
                }

                tabs.SelectedIndex = 0;
                await SettleAppHub(window);
                var catalog = Assert.IsAssignableFrom<FrameworkElement>(tabs.SelectedContent);
                var card = Descendants<CheckBox>(catalog).First(item => item.IsVisible && item.DataContext is AppHubCard { Key: "chrome" });
                Assert.True(card.IsEnabled && card.IsChecked == true);
                Assert.Equal(Cursors.Hand, CursorOver(card));

                var prefix = $"{language}-{theme}-{(minimum ? "min" : "padrao")}";
                hub.SelectedCategory = AppCategory.All;
                await SettleAppHub(window);
                await CaptureRc19((FrameworkElement)window.Content, $"{prefix}-central-catalogo");
                tabs.SelectedIndex = 1;
                await SettleAppHub(window);
                await CaptureRc19((FrameworkElement)window.Content, $"{prefix}-central-kits");

                vm.AboutNavItem.IsSelected = true;
                await SettleAppHub(window);
                var about = Assert.Single(Descendants<AboutPage>(window));
                var grid = Assert.IsType<TileGrid>(about.FindName("FeatureGrid"));
                var modules = grid.Children.Cast<HeaderedContentControl>().ToArray();
                Assert.Equal(19, modules.Length);
                Assert.Equal(locale["About.FeatureDashboard"], modules[0].Header);
                Assert.Equal(locale["Functional.Drivers"], modules[2].Header);
                Assert.Equal(locale["Functional.Privacy"], modules[9].Header);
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
                await CaptureRc19((FrameworkElement)window.Content, $"{prefix}-sobre");
                await CaptureRc19((FrameworkElement)scroll.Content, $"{prefix}-sobre-inteiro");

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
    [InlineData(AppInstallState.Installed, "en-US", AppTheme.Light, true)]
    [InlineData(AppInstallState.Cancelled, "en-US", AppTheme.Dark, false)]
    [InlineData(AppInstallState.Failed, "pt-BR", AppTheme.Light, true)]
    public Task App_center_check_and_queue_show_simulated_operation_states(
        AppInstallState outcome, string language, AppTheme theme, bool minimum) =>
        WpfTestThread.Run(async () =>
        {
            var locale = LocalizationService.Current;
            locale.Apply(language);
            ThemeResources.Install(Application.Current.Resources, theme);
            var prefix = $"{language}-{theme}-{(minimum ? "min" : "padrao")}";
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
                Assert.Equal(Cursors.Arrow, CursorOver(check));
                Assert.Equal(locale["AppHub.Checking"], AutomationProperties.GetName(check));
                Assert.True(loader.IsVisible && loader.IsIndeterminate);
                var progressPanel = Assert.IsType<Border>(page.FindName("CheckProgressPanel"));
                Assert.True(progressPanel.IsVisible);
                Assert.Contains(Descendants<TextBlock>(progressPanel), text => text.IsVisible && text.Text == hub.CheckPhaseText);
                await CaptureRc19((FrameworkElement)window.Content, $"{prefix}-central-verificando");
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
                await CaptureRc19((FrameworkElement)window.Content, $"{prefix}-central-concluida");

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
                var queue = Assert.IsAssignableFrom<FrameworkElement>(tabs.SelectedContent);
                Assert.Equal(AppInstallState.Installing, Assert.Single(hub.Queue).Progress.State);
                Assert.Equal(42, Assert.Single(hub.Queue).Progress.Percent);
                AssertQueueCursor(queue, Cursors.Hand);
                await CaptureRc19((FrameworkElement)window.Content, $"{prefix}-central-fila-em-andamento");

                tabs.SelectedIndex = 0;
                await SettleAppHub(window);
                var card = Descendants<CheckBox>((FrameworkElement)tabs.SelectedContent)
                    .First(item => item.IsVisible && item.DataContext is AppHubCard { Key: "chrome" });
                Assert.False(card.IsEnabled);
                Assert.Equal(Cursors.Arrow, CursorOver(card));
                tabs.SelectedIndex = 2;
                await SettleAppHub(window);

                if (outcome == AppInstallState.Cancelled)
                    hub.CancelAllCommand.Execute(null);
                winGet.InstallReady.SetResult(outcome);
                await installation;
                await SettleAppHub(window);
                Assert.Equal(outcome, Assert.Single(hub.Queue).Progress.State);
                AssertQueueCursor(queue, Cursors.Arrow);
                Assert.True(check.IsEnabled);
                Assert.Equal(AppCategory.Browser, hub.SelectedCategory);
                Assert.Equal("chrome", Assert.Single(model.SelectedAppIds));
                await CaptureRc19((FrameworkElement)window.Content, $"{prefix}-central-fila-{outcome}");

                tabs.SelectedIndex = 3;
                await SettleAppHub(window);
                Assert.Single(hub.History);
                var history = Assert.Single(Descendants<DataGrid>((FrameworkElement)tabs.SelectedContent));
                Assert.Equal(Cursors.Arrow, CursorOver(Assert.Single(Descendants<DataGridRow>(history))));
                await CaptureRc19((FrameworkElement)window.Content, $"{prefix}-central-historico");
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

    private static void AssertQueueCursor(FrameworkElement queue, Cursor cancelCursor)
    {
        var row = Descendants<Border>(queue).First(border => border.DataContext is AppHubQueueRow);
        Assert.Equal(Cursors.Arrow, CursorOver(row));
        var title = Descendants<TextBlock>(row).First(block => block.Text == "Google Chrome");
        Assert.Equal(Cursors.Arrow, CursorOver(title));
        var cancel = Descendants<Button>(queue).First(button => button.Content is string text &&
            text == LocalizationService.Current["AppHub.CancelPending"]);
        var overCancel = cancel.IsEnabled ? cancel : InputAtCenter(queue, cancel);
        Assert.Equal(cancelCursor, CursorOver(overCancel));
    }

    private static UIElement InputAtCenter(FrameworkElement root, FrameworkElement element) =>
        Assert.IsAssignableFrom<UIElement>(root.InputHitTest(element.TranslatePoint(
            new Point(element.ActualWidth / 2, element.ActualHeight / 2), root)));

    private static async Task CaptureRc19(FrameworkElement element, string name)
    {
        if (Environment.GetEnvironmentVariable("WINCORE_ETAPA4_SCREENSHOTS") is not { Length: > 0 } directory) return;
        await Task.Delay(180); // Aguarda as transições do tema na captura.
        Directory.CreateDirectory(directory);
        var bounds = new Rect(element.RenderSize);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle((Brush)Application.Current.FindResource("WindowBgBrush"), null, bounds);
            drawing.DrawRectangle(new VisualBrush(element) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds }, null, bounds);
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width), (int)Math.Ceiling(bounds.Height),
            96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(directory, name + ".png"));
        encoder.Save(output);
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

    private static Cursor? CursorOver(UIElement element)
    {
        var args = (QueryCursorEventArgs)Activator.CreateInstance(typeof(QueryCursorEventArgs),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [Mouse.PrimaryDevice, 0], null)!;
        args.RoutedEvent = Mouse.QueryCursorEvent;
        element.RaiseEvent(args);
        return args.Cursor;
    }
}
