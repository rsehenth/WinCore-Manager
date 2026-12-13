using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class FunctionalRc4OperationsTests
{
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public Task App_center_sounds_once_only_for_a_fully_successful_requested_batch(bool failSecond, int expected) =>
        WpfTestThread.Run(async () =>
        {
            var apps = new Apps();
            if (failSecond) apps.ExitCodes["vscode"] = 5;
            var history = new History();
            var sounds = new StableEtapa09eTests.CountingSounds();
            var model = new EssentialsViewModel(new EssentialNavigation(_ => true), new EmptyLocalAppInventory(),
                new AppCenter(apps, history), new AppKitStore(new FunctionalStateStore(Path.Combine(_root, "kits-sound"))),
                new AppCenterIcons(new FunctionalStateStore(Path.Combine(_root, "icons-sound"))), sounds: sounds)
            {
                ConfirmInstallation = _ => false,
                TryReservePackageChange = Reserve(new WinGetInterruptionStore(Path.Combine(_root, "sound-receipts"))),
            };
            model.SetAppSelected("git", true);
            model.SetAppSelected("vscode", true);
            await model.InstallSelectedAppsCommand.ExecuteAsync(null);
            Assert.Equal(0, sounds.Completions);
            model.ConfirmInstallation = _ => true;
            await model.InstallSelectedAppsCommand.ExecuteAsync(null);
            Assert.Equal(expected, sounds.Completions);
            Assert.Equal(2, model.LastInstallReport!.Results.Count);
        });

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, 1.25, 1160)]
    [InlineData("en-US", AppTheme.Light, 2.0, 860)]
    [InlineData("pt-BR", AppTheme.Light, 1.0, 860)]
    [InlineData("en-US", AppTheme.Dark, 1.5, 1160)]
    public Task Functional_Nebula_routes_and_bindings_render(string language, AppTheme theme, double scale, double width) =>
        WpfTestThread.Run(async () =>
        {
            using var http = new HttpClient(new NoIcon());
            var model = Compose(http, new Apps(), new PrivacyPlatform(), new Drivers(), new FakeUninstallExecutor(), new HistoryService(new TestSettings()));
            LocalizationService.Current.Apply(language);
            var previous = ThemeResources.Current;
            ThemeResources.Install(Application.Current.Resources, theme);
            var window = new MainWindow(model) { Width = width, Height = 690, ShowInTaskbar = false };
            if (width > 1000) window.WindowState = WindowState.Maximized;
            var windowsApps = model.WindowsApps!;
            WindowsAppsWindow? modal = null;
            try
            {
                window.Show();
                async Task Visit(ViewModelBase destination, Func<Task?> waitFor)
                {
                    model.NavItems.Single(item => ReferenceEquals(item.ViewModel, destination)).IsSelected = true;
                    if (waitFor() is { } task) await task;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                }
                void Render(FrameworkElement element)
                {
                    element.UpdateLayout();
                    var visual = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * scale),
                        (int)Math.Ceiling(element.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                    visual.Render(element);
                    Assert.True(visual.PixelWidth > 0);
                }
                PrivacyView? privacyViewForCapture = null;
                void CapturePrivacy(string page)
                {
                    if (Environment.GetEnvironmentVariable("WINCORE_PRIVACY_REVIEW_DIR") is not { Length: > 0 } directory) return;
                    Directory.CreateDirectory(directory);
                    privacyViewForCapture!.UpdateLayout();
                    var bitmap = new RenderTargetBitmap((int)Math.Ceiling(privacyViewForCapture.ActualWidth * scale),
                        (int)Math.Ceiling(privacyViewForCapture.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                    bitmap.Render(privacyViewForCapture);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var stream = File.Create(Path.Combine(directory, $"{language}-{theme}-{page}.png"));
                    encoder.Save(stream);
                }

                await Visit(model.Dashboard, () => null);
                var dashboard = Assert.Single(Visuals<DashboardPage>(window));
                // Modo padrão: cartão explicativo (título + corpo + continuar); elevado: indicador discreto.
                Assert.Contains(Visuals<TextBlock>(dashboard), text => text.Text == LocalizationService.Current[
                    model.IsAdministrator ? "Administrator.DashboardActive" : "Administrator.CardTitle"]);
                Assert.Contains(Visuals<TextBlock>(dashboard), text => text.Text == LocalizationService.Current[
                    model.IsAdministrator ? "Administrator.DashboardActive" : "Administrator.CardBody"]);
                var restart = Assert.Single(Visuals<Button>(dashboard),
                    button => button.Command == model.Settings.RestartAsAdministratorFromDashboardCommand);
                Assert.Equal(!model.IsAdministrator, restart.IsVisible);
                Assert.Single(Visuals<Button>(dashboard), button => button.Command == model.DismissStandardModeCardCommand);

                var appHub = model.Essentials.AppHub!;
                await Visit(model.Essentials, () => appHub.RefreshCommand.ExecutionTask);
                var appView = Assert.Single(Visuals<AppHubView>(window));
                Assert.Same(appHub, appView.DataContext);
                var categories = Assert.IsType<ListBox>(appView.FindName("CategoryList"));
                Assert.True(categories.IsVisible);
                var catalog = Assert.IsType<ListBox>(appView.FindName("CatalogApps"));
                Assert.Equal(75, catalog.Items.Count);
                Assert.True(VirtualizingPanel.GetIsVirtualizing(catalog));
                Assert.Null(appView.FindName("CategoryCombo"));
                var selectedCard = appHub.CatalogCards.First(card => card.CanSelect);
                selectedCard.IsSelected = true;
                Assert.Contains(selectedCard, appHub.Selected);
                selectedCard.IsSelected = false;
                appHub.SelectedFilter = AppHubFilter.OfficialLinks;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.InRange(catalog.Items.Count, 1, 73);
                appHub.SelectedFilter = AppHubFilter.All;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Contains(Visuals<TextBlock>(appView), text => text.Text == LocalizationService.Current.Format("AppHub.SelectedCount", 0));
                Render(appView);

                var windowState = window.WindowState;
                window.WindowState = WindowState.Normal;
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(categories.IsVisible);
                var catalogScroll = Assert.Single(Visuals<ScrollViewer>(catalog));
                Assert.True(catalogScroll.ViewportHeight >= 100, $"Catalog viewport: {catalogScroll.ViewportHeight:F1} DIP");
                window.Width = width;
                window.Height = 690;
                window.WindowState = windowState;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                await Visit(model.Startup, () => model.Startup.RefreshCommand.ExecutionTask);
                var startup = Assert.Single(Visuals<StartupPage>(window));
                var grid = Assert.IsType<DataGrid>(startup.FindName("StartupGrid"));
                Assert.Equal(3, grid.Items.Count);
                Render(startup);

                var privacy = model.Privacy!;
                await Visit(privacy, () => privacy.RefreshCommand.ExecutionTask);
                var privacyView = Assert.Single(Visuals<PrivacyView>(window));
                privacyViewForCapture = privacyView;
                Assert.Equal(8, privacy.Presentation.Tracking.Concat(privacy.Presentation.Permissions).Sum(group => group.Settings.Count));
                var privacyTabs = Assert.IsType<TabControl>(privacyView.FindName("Tabs"));
                Assert.Equal(5, privacyTabs.Items.Count);
                Assert.Equal(LocalizationService.Current["Privacy.TabServices"],
                    Assert.IsType<TextBlock>(Assert.IsType<TabItem>(privacyTabs.Items[3]).Header).Text);
                Assert.Equal(LocalizationService.Current["Privacy.TabHistory"],
                    Assert.IsType<TextBlock>(Assert.IsType<TabItem>(privacyTabs.Items[4]).Header).Text);
                foreach (var tab in new[] { 1, 2 })
                {
                    privacy.Presentation.SelectedTab = tab;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var switches = Visuals<WinCoreManager.Components.ConfirmedSwitch>(privacyView).Where(toggle => toggle.IsVisible).ToArray();
                    Assert.Equal(tab == 1 ? 6 : 2, switches.Length);
                    foreach (var toggle in switches)
                    {
                        var label = Assert.Single(Visuals<TextBlock>(toggle));
                        Assert.Equal(toggle.Content, label.Text);
                        Assert.Equal(TextWrapping.Wrap, label.TextWrapping);
                        var bounds = label.TransformToAncestor(toggle).TransformBounds(new Rect(label.RenderSize));
                        Assert.True(bounds.Right <= toggle.ActualWidth + 1 && bounds.Bottom <= toggle.ActualHeight + 1);
                    }
                    var details = Visuals<Expander>(privacyView).Where(expander => expander.IsVisible && expander.DataContext is PrivacySetting).ToArray();
                    Assert.Equal(tab == 1 ? 6 : 2, details.Length);
                    Assert.All(details, expander => Assert.False(expander.IsExpanded));
                    Assert.All(details, expander => Assert.Equal(LocalizationService.Current["Privacy.TechnicalDetails"], expander.Header));
                    details[0].IsExpanded = true;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.Contains(Visuals<TextBlock>(details[0]), text => text.IsVisible && text.Text == ((PrivacySetting)details[0].DataContext).Observed);
                    details[0].IsExpanded = false;
                    Render(privacyView);
                    CapturePrivacy(tab == 1 ? "settings" : "data");
                }
                // Serviços: só os gerenciáveis comprovados exibem seletor e ação; os demais explicam o bloqueio.
                Assert.Equal(16, privacy.ServicesRead.Count);
                privacy.Presentation.SelectedTab = 3;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(3, privacyTabs.SelectedIndex);
                Render(privacyView);
                CapturePrivacy("services");
                Assert.Equal("15", privacy.Presentation.ServicesFoundText);
                Assert.DoesNotContain(privacy.Presentation.Services, service => service.TechnicalName == "WbioSrvc");
                privacy.Presentation.ServiceSearch = LocalizationService.Current["Privacy.Service.WbioSrvc.Name"];
                Assert.True(privacy.Presentation.NoServices);
                privacy.Presentation.ServiceSearch = "WbioSrvc";
                Assert.True(privacy.Presentation.NoServices);
                privacy.Presentation.ServiceSearch = "";
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var toggles = Visuals<System.Windows.Controls.Primitives.ToggleButton>(privacyView)
                    .Where(toggle => toggle.IsVisible && toggle.Name == "DetailsToggle").ToArray();
                Assert.Equal(15, toggles.Length);
                toggles[0].IsChecked = true;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                toggles[0].BringIntoView();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                CapturePrivacy("services-details");
                toggles[0].IsChecked = false;
                Assert.Contains(Visuals<Button>(privacyView), button => button.IsVisible &&
                    Equals(button.Content, LocalizationService.Current["Privacy.Services.OpenWindows"]));
                Assert.Equal(15, Visuals<Button>(privacyView).Count(button => button.IsVisible &&
                    Equals(button.Content, LocalizationService.Current["Privacy.Services.ApplyShort"])));
                Assert.All(Visuals<Button>(privacyView).Where(button => button.IsVisible &&
                    Equals(button.Content, LocalizationService.Current["Privacy.Services.ApplyShort"])), button => Assert.True(button.IsEnabled));
                Assert.DoesNotContain(Visuals<Button>(privacyView), button => button.IsVisible &&
                    Equals(button.Content, LocalizationService.Current["Privacy.Services.RestoreOriginal"]));
                Assert.DoesNotContain(Visuals<WinCoreManager.Components.ConfirmedSwitch>(privacyView), toggle => toggle.IsVisible);
                Assert.DoesNotContain(Visuals<CheckBox>(privacyView), check => check.IsVisible);

                privacy.Presentation.SelectedTab = 4;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(4, privacyTabs.SelectedIndex);
                Render(privacyView);
                Assert.DoesNotContain(Visuals<CheckBox>(privacyView), check => check.IsVisible);

                await Visit(model.Hardware, () => model.Hardware.RefreshCommand.ExecutionTask);
                var hardwareView = Assert.Single(Visuals<HardwarePage>(window));
                var sections = model.Hardware.Sections;
                var hardwareSections = Assert.IsType<ItemsControl>(hardwareView.FindName("HardwareSections"));
                var hardwareList = Assert.IsType<StackPanel>(VisualTreeHelper.GetParent(hardwareSections));
                Assert.IsType<DiskHealthCard>(hardwareList.Children[hardwareList.Children.Count - 1]);
                Assert.Same(hardwareSections, hardwareList.Children[hardwareList.Children.Count - 2]);
                // The overview is the first tab and the default; the category cards belong to the second.
                Assert.True(Assert.IsType<ItemsControl>(hardwareView.FindName("HardwareOverviewCards")).IsVisible);
                Assert.False(Assert.IsType<ItemsControl>(hardwareView.FindName("HardwareSummary")).IsVisible);
                model.Hardware.ShowCategoryViewCommand.Execute(null);
                hardwareView.UpdateLayout();
                Assert.True(Assert.IsType<ItemsControl>(hardwareView.FindName("HardwareSummary")).IsVisible);
                model.Hardware.ShowListViewCommand.Execute(null);
                hardwareView.UpdateLayout();
                Assert.False(Assert.IsType<ItemsControl>(hardwareView.FindName("HardwareSummary")).IsVisible);
                Assert.All(Visuals<Expander>(hardwareView), section => Assert.True(section.IsExpanded));
                Assert.Same(sections, model.Hardware.Sections);
                Assert.Contains(Visuals<TextBlock>(hardwareView), text => text.IsVisible && text.Text == "Teste");
                Render(hardwareView);

                var drivers = model.Drivers!;
                await Visit(drivers, () => drivers.ReadInventoryCommand.ExecutionTask);
                var driversView = Assert.Single(Visuals<DriversView>(window));
                await drivers.Presentation.SearchCommand.ExecuteAsync(null);
                Render(driversView);
                Assert.True(drivers.Presentation.IsInstallationLocked);
                Assert.Contains(Visuals<TextBlock>(driversView), text =>
                    text.IsVisible && text.Text == LocalizationService.Current["Drivers.InstallLocked"]);
                Assert.False(drivers.CanInstall);
                var install = Assert.Single(Visuals<Button>(driversView),
                    button => ReferenceEquals(button.Command, drivers.Presentation.InstallCommand));
                Assert.False(install.IsVisible);
                Assert.False(install.IsEnabled);

                await Visit(model.Uninstallers, () => model.Uninstallers.LoadCommand.ExecutionTask);
                var uninstallers = Assert.Single(Visuals<UninstallersPage>(window));
                var open = Visuals<Button>(uninstallers).Single(button => Equals(button.Content, LocalizationService.Current["Optional.Open"]));
                Invoke(open);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                modal = Assert.Single(Application.Current.Windows.OfType<WindowsAppsWindow>());
                await windowsApps.RefreshCommand.ExecutionTask!;
                var appx = Assert.IsType<WindowsAppsView>(modal.Content);
                var appList = Assert.IsType<ListBox>(appx.FindName("AppList"));
                Assert.Equal(2, appList.Items.Count);
                Assert.Contains(appList.Items.Cast<WindowsAppPresentation>(), row => !row.Eligible && row.ProtectionReason is not null);
                Render(appx);
                Assert.Contains(Visuals<AppIcon>(appx), icon => icon.Loader is not null);
                Invoke(Assert.IsType<Button>(appx.FindName("HistoryButton")));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Same(model.History, model.CurrentViewModel);
                Assert.Equal(HistoryType.Uninstall, model.History.SelectedType?.Value);
            }
            finally
            {
                modal?.Close();
                window.Close();
                ThemeResources.Install(Application.Current.Resources, previous);
            }
        });

    [Fact]
    public Task Functional_commands_route_to_supervised_services_and_shared_history() => WpfTestThread.Run(async () =>
    {
        using var http = new HttpClient(new NoIcon());
        var apps = new Apps { Installed = { "vscode" } };
        var platform = new PrivacyPlatform();
        var driver = new Drivers();
        var history = new HistoryService(new TestSettings());
        var executor = new FakeUninstallExecutor();
        var model = Compose(http, apps, platform, driver, executor, history);
        var essentials = model.Essentials;
        var appHub = essentials.AppHub!;
        var store = new WinGetInterruptionStore(Path.Combine(_root, "integration-receipts"));
        essentials.TryReservePackageChange = model.Uninstallers.TryReservePackageChange = Reserve(store);
        await appHub.RefreshCommand.ExecuteAsync(null);
        var entries = appHub.CatalogCards.ToArray();
        var git = entries.Single(app => app.Name == "Git");
        var installed = entries.Single(row => row.Key == "vscode");
        Assert.True(installed.Installed);
        Assert.False(installed.CanSelect);
        essentials.ConfirmInstallation = _ => true;
        installed.IsSelected = true;
        Assert.False(essentials.IsAppSelected("vscode"));
        Assert.False(appHub.InstallCommand.CanExecute(null));
        Assert.Null(appHub.InstallationHint);
        git.IsSelected = true;
        appHub.KitName = "Installed";
        await appHub.SaveKitCommand.ExecuteAsync(null);
        await appHub.DeleteKitCommand.ExecuteAsync(Assert.Single(appHub.Kits));
        appHub.SearchText = "Visual Studio";
        Assert.True(git.IsSelected);
        appHub.KitName = "Dev";
        await appHub.SaveKitCommand.ExecuteAsync(null);
        appHub.ClearSelectionCommand.Execute(null);
        appHub.SelectKitCommand.Execute(Assert.Single(appHub.Kits));
        Assert.Equal(["git"], essentials.SelectedAppIds);

        essentials.ConfirmInstallation = packages =>
        {
            Assert.Equal("Git.Git", Assert.Single(packages).Id);
            return false;
        };
        Assert.True(appHub.InstallCommand.CanExecute(null));
        await appHub.InstallCommand.ExecuteAsync(null);
        Assert.Empty(apps.Runs);
        essentials.ConfirmInstallation = _ => true;
        apps.BeforeStart = async () => await Task.Yield();
        apps.OnStart = control =>
        {
            Assert.True(appHub.CancelAllCommand.CanExecute(null));
            appHub.CancelAllCommand.Execute(null);
            Assert.True(control.BatchStopRequested);
        };
        await appHub.InstallCommand.ExecuteAsync(null);
        Assert.Equal(AppInstallState.Interrupted, Assert.Single(essentials.LastInstallReport!.Results).State);
        Assert.True(appHub.ShowPackageRecovery);
        Assert.True(store.HasReceipt);
        Assert.Single(appHub.History);

        var privacy = model.Privacy!;
        await privacy.RefreshCommand.ExecuteAsync(null);
        var policy = privacy.Presentation.Tracking.SelectMany(group => group.Settings)
            .Single(row => row.Reading.Option.Id == "tailored-experiences");
        privacy.ConfirmChange = (_, _) => false;
        await privacy.Presentation.ToggleCommand.ExecuteAsync(policy);
        Assert.Empty(platform.Values);
        Assert.Empty(privacy.HistoryRows);
        privacy.ConfirmChange = (_, _) => true;
        await privacy.Presentation.ToggleCommand.ExecuteAsync(policy);
        Assert.Equal(PrivacyChangeStatus.Applied, privacy.LastChange);
        var change = Assert.Single(privacy.Presentation.History);
        Assert.True(change.CanUndo);
        await privacy.Presentation.UndoChangeCommand.ExecuteAsync(change);
        Assert.Empty(platform.Values);
        Assert.Equal(2, privacy.HistoryRows.Count);
        Assert.All(privacy.HistoryRows, row => Assert.Equal(HistoryType.Privacy, row.Type));

        var drivers = model.Drivers!;
        drivers.ConfirmBackup = inf => Assert.Single(inf) == "oem42.inf";
        await drivers.Presentation.ReadInventoryCommand.ExecuteAsync(null);
        await drivers.Presentation.SearchCommand.ExecuteAsync(null);
        Assert.Single(drivers.Presentation.Updates).IsSelected = true;
        Assert.True(drivers.Presentation.PrepareCommand.CanExecute(null));
        drivers.Presentation.PrepareCommand.Execute(null);
        Assert.False(drivers.Plan!.ExecutorEnabled);
        await drivers.Presentation.BackupCommand.ExecuteAsync(null);
        Assert.Equal(["oem42.inf"], Assert.Single(drivers.Presentation.Backups).Backup.Exported);

        var appx = model.WindowsApps!;
        model.Uninstallers.TryReservePackageChange = Reserve(new WinGetInterruptionStore(Path.Combine(_root, "appx-receipts")));
        await appx.RefreshCommand.ExecuteAsync(null);
        var eligible = Assert.Single(appx.Apps, item => item.CanRemove);
        var blocked = Assert.Single(appx.Apps, item => !item.CanRemove);
        appx.ConfirmRemoval = _ => throw new InvalidOperationException("Protected target reached confirmation.");
        await appx.RemoveSelectedCommand.ExecuteAsync(new[] { blocked.FullName });
        Assert.Equal("SelectionUnavailable", appx.Error);
        appx.ConfirmRemoval = request => Assert.Single(request.Programs).OptionalPackageFullName == eligible.FullName;
        await appx.RemoveSelectedCommand.ExecuteAsync(new[] { eligible.FullName });
        Assert.Single(executor.ExecutedPrograms);
        Assert.Single(await history.QueryAsync(new() { Type = HistoryType.Uninstall }));
    });

    [Fact]
    public Task Windows_apps_batch_requires_consent_then_reports_each_result_and_refreshes_inventory() => WpfTestThread.Run(async () =>
    {
        using var http = new HttpClient(new NoIcon());
        var inventory = new[] { Rc3FunctionalTests.Package("Microsoft.WindowsCalculator"), Rc3FunctionalTests.Package("Microsoft.Paint") };
        var executor = new FakeUninstallExecutor(UninstallOutcome.Success, UninstallOutcome.Failure);
        var history = new HistoryService(new TestSettings());
        var reads = 0;
        var main = Compose(http, new Apps(), new PrivacyPlatform(), new Drivers(), executor, history, _ =>
        {
            reads++;
            return Task.FromResult<IReadOnlyList<OptionalPackage>?>(executor.ExecutedPrograms.Count == 0 ? inventory : [inventory[1]]);
        });
        main.Uninstallers.TryReservePackageChange = Reserve(new WinGetInterruptionStore(Path.Combine(_root, "windows-apps-batch")));
        var model = main.WindowsApps!;
        await model.RefreshCommand.ExecuteAsync(null);
        var selection = inventory.Select(package => package.FullName).ToArray();
        model.ConfirmRemoval = request =>
        {
            Assert.Equal(2, request.ItemCount);
            Assert.Equal(2, request.Programs.Count);
            Assert.Equal(LocalizationService.Source("Functional.AppxConfirm.CurrentUser"), request.Description);
            Assert.Equal(LocalizationService.Source("Optional.DataLoss"), request.Effects);
            return false;
        };
        await model.RemoveSelectedCommand.ExecuteAsync(selection);
        Assert.True(model.RemovalCancelled);
        Assert.Empty(executor.ExecutedPrograms);
        Assert.Empty(await history.QueryAsync(new() { Type = HistoryType.Uninstall }));

        model.ConfirmRemoval = _ => true;
        var started = new List<string>();
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(WindowsAppsViewModel.CurrentApp) && model.CurrentApp is { } name)
                started.Add(name);
        };
        var before = reads;
        await model.RemoveSelectedCommand.ExecuteAsync(selection);
        Assert.Equal(before + 2, reads);
        Assert.Equal(executor.ExecutedPrograms, started);
        Assert.Equal(2, model.Completed);
        Assert.Equal(1, model.LastReport!.SuccessCount);
        Assert.Equal(1, model.LastReport.FailureCount);
        Assert.Equal(inventory[1].FullName, Assert.Single(model.Apps).FullName);
        var records = await history.QueryAsync(new() { Type = HistoryType.Uninstall });
        Assert.Equal(2, records.Count);
        Assert.Contains(records, record => record.Status == HistoryStatus.Failure);
        Assert.Contains(records, record => record.Status == HistoryStatus.Success);
    });

    [Fact]
    public Task Windows_apps_discards_unverified_rows_after_refresh_failure() => WpfTestThread.Run(async () =>
    {
        using var http = new HttpClient(new NoIcon());
        var fail = false;
        var reads = 0;
        var definition = OptionalWindowsApps.Catalog[0];
        var family = definition.Family.Split('_');
        var program = new OptionalPackage(definition.Family, $"{family[0]}_1.0.0.0_x64__{family[1]}",
            "Microsoft", "1.0.0.0", true);
        var main = Compose(http, new Apps(), new PrivacyPlatform(), new Drivers(), new FakeUninstallExecutor(), new History(), _ =>
        {
            reads++;
            return fail ? throw new IOException() : Task.FromResult<IReadOnlyList<OptionalPackage>?>([program]);
        });
        var model = main.WindowsApps!;

        await model.RefreshCommand.ExecuteAsync(null);
        Assert.True(model.InventoryAvailable);
        Assert.NotEmpty(model.Apps);
        main.Uninstallers.PackageChangesBlocked = () => true;
        model.ConfirmRemoval = _ => throw new InvalidOperationException("Blocked application reached confirmation.");
        await model.RemoveSelectedCommand.ExecuteAsync(new[] { Assert.Single(model.Apps).FullName });
        Assert.Equal(1, reads);
        Assert.False(model.CanRemoveNow);
        fail = true;
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.False(model.InventoryAvailable);
        Assert.Empty(model.Apps);
        Assert.Equal("InventoryUnavailable", model.Error);
    });

    [Fact]
    public Task Maintenance_notifies_command_availability_when_recovery_state_changes() => WpfTestThread.Run(() =>
    {
        var blocked = false;
        var model = new MaintenanceViewModel(new MaintenanceService(new History())) { PackageChangesBlocked = () => blocked };
        var changeCount = 0;
        model.RunFullRepairCommand.CanExecuteChanged += (_, _) => changeCount++;
        Assert.True(model.RunFullRepairCommand.CanExecute(null));
        blocked = true;
        model.NotifyPackageChangeState();
        Assert.False(model.RunFullRepairCommand.CanExecute(null));
        Assert.Equal(1, changeCount);
        return Task.CompletedTask;
    });

    private MainViewModel Compose(HttpClient http, Apps apps, PrivacyPlatform privacy, Drivers drivers,
        IUninstallExecutor executor, IHistoryService history,
        Func<CancellationToken, Task<IReadOnlyList<OptionalPackage>?>>? read = null)
    {
        var essentials = new EssentialsViewModel(new EssentialNavigation(_ => true), new EmptyLocalAppInventory(),
            new AppCenter(apps, history), new AppKitStore(new FunctionalStateStore(Path.Combine(_root, "kits"))),
            new AppCenterIcons(new FunctionalStateStore(Path.Combine(_root, "icons")), http));
        var policy = new PrivacyViewModel(Privacy(privacy), _ => Task.FromResult<IReadOnlyList<ProtectionReading>>(
            [new("defender", ProtectionState.Enabled, "fixture")]), history,
            new PrivacyServiceInventory(new PrivacyServiceManagementTests.FakeServices(), new FunctionalStateStore(Path.Combine(_root, "services"))));
        var driver = new DriversViewModel(new DriverUpdateService(drivers, Path.Combine(_root, "driver-backups")));
        var definition = OptionalWindowsApps.Catalog[0];
        var family = definition.Family.Split('_');
        var app = new OptionalPackage(definition.Family, $"{family[0]}_1.0.0.0_x64__{family[1]}", "Microsoft", "1.0.0.0", true);
        var component = new OptionalPackage("Microsoft.Framework_abc", "Microsoft.Framework_1.0.0.0_x64__abc",
            "Microsoft", "1.0.0.0", false, false, "Framework");
        var protectedApp = Rc3FunctionalTests.Package("Microsoft.GetHelp", false);
        return StartupPresentationTests.IntegratedFixture(essentials, policy, driver, uninstallers =>
            new WindowsAppsViewModel(uninstallers, read ?? (_ => Task.FromResult<IReadOnlyList<OptionalPackage>?>([app, component, protectedApp]))),
            history, executor);
    }

    private static void Invoke(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();

    private static IEnumerable<T> Visuals<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var nested in Visuals<T>(child)) yield return nested;
        }
    }

    private sealed class NoIcon : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private sealed class EmptyLocalAppInventory : IEssentialInstallationService
    {
        public Task<IReadOnlyDictionary<string, EssentialDetection>> DetectAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyDictionary<string, EssentialDetection>>(new Dictionary<string, EssentialDetection>());
    }
}
