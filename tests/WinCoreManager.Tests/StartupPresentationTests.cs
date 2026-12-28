using WinCoreManager.Services.Functional;
using System.IO;
using System.Net.Http;
using System.Windows.Automation;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class StartupPresentationTests
{
    private static readonly HttpClient NoReleaseClient = new();
    internal static readonly GitHubReleases NoReleaseChecks = new(
        NoReleaseClient, null, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

    [Theory]
    [InlineData("pt-BR", "Um arquivo necessário está indisponível.", "Não foi possível consultar os programas instalados.", "Não foi possível atualizar a lista.")]
    [InlineData("en-US", "A required file is unavailable.", "Could not scan installed apps.", "Could not refresh the list.")]
    public Task First_inventory_failure_is_localized_and_reopening_retries(string language, string applicationError,
        string uninstallError, string startupError) => WpfTestThread.Run(async () =>
    {
        var locale = LocalizationService.Current;
        locale.Apply(language);
        var missing = new FileNotFoundException("Unable to find the specified file.", "fixture.exe");
        var state = new ScreenFixture();
        state.Inventory.Failure = missing;
        var programs = new TransientProgramInventory(missing);
        var model = state.CreateMain(inventory: programs);

        Assert.StartsWith(applicationError, App.UnexpectedErrorText(missing), StringComparison.Ordinal);
        await model.Uninstallers.LoadCommand.ExecuteAsync(null);
        Assert.True(model.Uninstallers.ScanFailed);
        Assert.StartsWith(uninstallError, PresentationText.Translate(model.Uninstallers.StatusText, locale.Culture), StringComparison.Ordinal);
        await model.Startup.RefreshCommand.ExecuteAsync(null);
        Assert.False(model.Startup.InventoryRead);
        Assert.Equal(startupError, PresentationText.Translate(model.Startup.Message, locale.Culture));

        state.Inventory.Failure = null;
        await model.Uninstallers.LoadCommand.ExecuteAsync(null);
        await model.Startup.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(2, programs.Loads);
        Assert.False(model.Uninstallers.ScanFailed);
        Assert.True(model.Startup.InventoryRead);
        Assert.NotEmpty(model.Startup.Rows);
    });

    [Fact]
    public async Task Pesquisa_por_nome_fabricante_e_caminho_combina_com_filtros()
    {
        var state = new ScreenFixture();
        await state.Startup.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("3 entradas encontradas", state.Startup.CountText);
        state.Startup.SearchText = "valve";
        Assert.Collection(state.Startup.Rows, row => Assert.Equal("Steam", row.Name));
        state.Startup.SearchText = "teams.EXE";
        Assert.Collection(state.Startup.Rows, row => Assert.Equal("Teams", row.Name));
        state.Startup.SearchText = "monitor";
        Assert.Collection(state.Startup.Rows, row => Assert.Equal("Monitor de segurança", row.Name));
        state.Startup.SearchText = "";
        state.Startup.SelectedStatus = state.Startup.StatusOptions.Single(option => option.Value == StartupFilter.Enabled);
        Assert.Equal(2, state.Startup.Rows.Count);
        state.Startup.SelectedStatus = state.Startup.StatusOptions.Single(option => option.Value == StartupFilter.Disabled);
        Assert.Collection(state.Startup.Rows, row => Assert.Equal("Teams", row.Name));
        state.Startup.SelectedStatus = state.Startup.StatusOptions.Single(option => option.Value == StartupFilter.Protected);
        Assert.Equal(2, state.Startup.Rows.Count);
        state.Startup.SelectedSource = state.Startup.SourceOptions.Single(option => option.Value == StartupSource.UserRun);
        Assert.Collection(state.Startup.Rows, row => Assert.Equal("Teams", row.Name));
        Assert.Equal("3 entradas encontradas · 1 na lista", state.Startup.CountText);
    }

    [Fact]
    public async Task Controle_protegido_fica_indisponivel_e_so_alteracao_confirmada_chega_ao_servico()
    {
        var sounds = new StableEtapa09eTests.CountingSounds();
        var state = new ScreenFixture(startupSounds: sounds);
        await state.Startup.RefreshCommand.ExecuteAsync(null);
        var command = state.Startup.StageChangeCommand;
        var protectedRow = state.Startup.Rows.Single(row => row.Name == "Teams");
        var userRow = state.Startup.Rows.Single(row => row.Name == "Steam");

        Assert.False(command.CanExecute(protectedRow));
        Assert.True(command.CanExecute(userRow));
        command.Execute(protectedRow);
        Assert.Empty(state.Confirmation.Requests);
        command.Execute(userRow);
        Assert.False(state.Startup.Rows.Single(row => row.Name == "Steam").SwitchEnabled);
        Assert.Equal(1, state.Startup.PendingCount);
        Assert.Equal(1, state.Inventory.Loads);
        Assert.Empty(state.Confirmation.Requests);
        Assert.Empty(state.Changes.Requests);

        await state.Startup.ApplyCommand.ExecuteAsync(null);
        Assert.Empty(state.Changes.Requests);
        Assert.Equal(0, sounds.Completions);
        Assert.Equal(1, state.Startup.PendingCount);

        state.Startup.DiscardCommand.Execute(null);
        Assert.True(state.Startup.Rows.Single(row => row.Name == "Steam").SwitchEnabled);
        Assert.Equal(0, state.Startup.PendingCount);
        Assert.Equal(1, state.Inventory.Loads);

        command.Execute(state.Startup.Rows.Single(row => row.Name == "Steam"));
        state.Confirmation.Approved = true;
        await state.Startup.ApplyCommand.ExecuteAsync(null);
        Assert.Equal(1, sounds.Completions);
        Assert.Equal((userRow.Entry, false), Assert.Single(state.Changes.Requests));
        Assert.Equal(2, state.Inventory.Loads);
        Assert.Equal("Desativado pelo WinCore", state.Startup.Rows.Single(row => row.Name == "Steam").Status);
        Assert.False(command.CanExecute(userRow));
    }

    [Fact]
    public async Task Dois_controles_pendentes_sao_aplicados_com_uma_releitura_e_independem_do_filtro()
    {
        var sounds = new StableEtapa09eTests.CountingSounds();
        var state = new ScreenFixture(startupSounds: sounds);
        state.Inventory.Entries[1] = state.Inventory.Entries[1] with { Protection = null, Fingerprint = "teams" };
        state.Confirmation.Approved = true;
        await state.Startup.RefreshCommand.ExecuteAsync(null);

        state.Startup.StageChangeCommand.Execute(state.Startup.Rows.Single(row => row.Name == "Steam"));
        state.Startup.SearchText = "Teams";
        state.Startup.StageChangeCommand.Execute(state.Startup.Rows.Single());
        Assert.Equal(2, state.Startup.PendingCount);
        Assert.Empty(state.Changes.Requests);
        Assert.Equal(1, state.Inventory.Loads);

        await state.Startup.ApplyCommand.ExecuteAsync(null);
        Assert.Equal(1, sounds.Completions);
        Assert.Collection(state.Changes.Requests,
            steam => Assert.Equal(("steam", false), (steam.Entry.Id, steam.Enabled)),
            teams => Assert.Equal(("teams", true), (teams.Entry.Id, teams.Enabled)));
        Assert.Equal(2, state.Inventory.Loads);
        Assert.Equal(0, state.Startup.PendingCount);
    }

    [Fact]
    public async Task Falha_ao_atualizar_inventario_retirar_acoes_e_permitir_nova_leitura()
    {
        var state = new ScreenFixture();
        await state.Startup.RefreshCommand.ExecuteAsync(null);
        var previous = state.Startup.Rows.Single(row => row.Name == "Steam");
        Assert.True(state.Startup.StageChangeCommand.CanExecute(previous));
        state.Inventory.Fail = true;
        await state.Startup.RefreshCommand.ExecuteAsync(null);
        Assert.Empty(state.Startup.Rows);
        Assert.False(state.Startup.StageChangeCommand.CanExecute(previous));
        Assert.True(state.Startup.RefreshCommand.CanExecute(null));
        state.Inventory.Fail = false;
        await state.Startup.RefreshCommand.ExecuteAsync(null);
        Assert.True(state.Startup.StageChangeCommand.CanExecute(state.Startup.Rows.Single(row => row.Name == "Steam")));
    }

    [Fact]
    public async Task A_new_reading_replaces_only_the_rows_that_changed()
    {
        var state = new ScreenFixture();
        await state.Startup.RefreshCommand.ExecuteAsync(null);
        var before = state.Startup.Rows.ToArray();
        var order = before.Select(row => row.Entry.Id).ToArray();
        state.Startup.SelectedRow = before.Single(row => row.Entry.Id == "steam");
        state.Inventory.Entries[0] = state.Inventory.Entries[0] with { Arguments = "-changed" };

        await state.Startup.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(order, state.Startup.Rows.Select(row => row.Entry.Id));
        foreach (var (old, current) in before.Zip(state.Startup.Rows))
            Assert.Equal(old.Entry.Id != "steam", ReferenceEquals(old, current));
        Assert.Equal("-changed", state.Startup.SelectedRow?.Entry.Arguments);

        // Narrowing and widening the search keeps the original order.
        state.Startup.SearchText = "Teams";
        Assert.Equal(["teams"], state.Startup.Rows.Select(row => row.Entry.Id));
        state.Startup.SearchText = "";
        Assert.Equal(order, state.Startup.Rows.Select(row => row.Entry.Id));
    }

    [Fact]
    public async Task Local_do_arquivo_so_abre_para_destino_identificado()
    {
        var state = new ScreenFixture();
        await state.Startup.RefreshCommand.ExecuteAsync(null);
        state.Startup.SelectedRow = state.Startup.Rows.Single(row => row.Name == "Monitor de segurança");
        Assert.False(state.Startup.OpenLocationCommand.CanExecute(null));
        state.Startup.SelectedRow = state.Startup.Rows.Single(row => row.Name == "Steam");
        Assert.True(state.Startup.OpenLocationCommand.CanExecute(null));
        state.Startup.OpenLocationCommand.Execute(null);
        Assert.Equal(state.Startup.SelectedRow.FilePath, Assert.Single(state.External.Files));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://github.com.evil.test/user/repo")]
    [InlineData("http://github.com/user/repo")]
    [InlineData("https://github.com@evil.test/user/repo")]
    [InlineData("https://github.com/user/repo#fragment")]
    [InlineData("https://github.com/user/repo/issues")]
    [InlineData("https://github.com:443/user/repo")]
    [InlineData("https://github.com/user/%2E%2E")]
    public void Preferencia_legada_nao_e_apagada_nem_abre_link_automaticamente(string? url)
    {
        var state = new ScreenFixture(url);
        Assert.Equal(url, state.Settings.Settings.OfficialRepositoryUrl);
        Assert.DoesNotContain(state.About.GetType().GetProperties(), property => property.Name == "OpenGitHubCommand");
        Assert.Empty(state.External.Urls);
    }

    [Fact]
    public void Sobre_e_sidebar_usam_versao_e_nome_dos_metadados()
    {
        var state = new ScreenFixture();
        var assembly = typeof(App).Assembly;
        Assert.Equal(WinCoreManager.Services.SelfUpdate.UpdateVersion.FromAssembly(assembly).ToString(), state.About.AppVersion);
        Assert.Equal(assembly.GetCustomAttribute<AssemblyProductAttribute>()!.Product, state.About.AppName);
    }

    [Fact]
    public Task JanelaPrincipalBloqueiaFechamentoDuranteDesinstalacaoEOuAtualizacao() => WpfTestThread.Run(() =>
    {
        var model = new ScreenFixture().CreateMain();
        var window = new MainWindow(model);
        try
        {
            Assert.True(window.CanCloseNormally);
            model.Uninstallers.IsUninstalling = true;
            Assert.False(window.CanCloseNormally);
            Assert.False(window.CanCloseForUpdate);
            model.Uninstallers.IsUninstalling = false;
            model.Settings.SelfUpdate.IsBusy = true;
            Assert.False(window.CanCloseNormally);
            Assert.True(window.CanCloseForUpdate);
        }
        finally
        {
            model.Uninstallers.IsUninstalling = false;
            model.Settings.SelfUpdate.IsBusy = false;
            window.Close();
        }
        return Task.CompletedTask;
    });

    [Fact]
    public Task Smoke_WPF_navegacao_layout_controle_protegido_e_link_com_dados_falsos() =>
        WpfTestThread.Run(async () =>
        {
            var state = new ScreenFixture();
            var vm = state.CreateMain();
            Assert.Equal(new[] { "Painel", "Meu Computador", "Atualizações", "Manutenção", "Desinstalador", "Inicializar", "Limpeza", "Ajustes do Windows", "Sensores", "Monitor de Processos", "Central de Apps", "Histórico", "Configurações" },
                vm.NavItems.Select(item => item.Title));
            var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
            window.Show();
            try
            {
                var footer = Assert.IsType<StackPanel>(window.FindName("FooterNav"));
                var about = Assert.IsType<RadioButton>(window.FindName("AboutNav"));
                Assert.Same(about, footer.Children[^3]);
                Assert.Same(window.FindName("VersionLabel"), footer.Children[^2]);
                Assert.Same(window.FindName("AdministratorModeLabel"), footer.Children[^1]);
                Assert.Null(window.FindName("GitHubLink"));
                Assert.Null(window.FindName("FixMyPcLink")); // o link do FixMyPC ficou só na página Sobre

                about.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, true);
                window.UpdateLayout();
                Assert.Equal(state.About, vm.CurrentViewModel);
                var aboutPage = Assert.Single(Descendants<AboutPage>(window));
                var version = Assert.IsType<TextBlock>(aboutPage.FindName("AboutVersion"));
                Assert.Contains(vm.AppVersion, version.Text);
                Assert.Contains("GPLv3 para o produto distribuído", Assert.IsType<TextBlock>(aboutPage.FindName("AboutLicense")).Text);
                Assert.DoesNotContain(Descendants<Button>(aboutPage), button => Equals(button.Content, "Experimente o FixMyPC"));
                Assert.Empty(state.External.Urls);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                var startupNav = Descendants<RadioButton>(window).Single(button => Equals(button.Content, "Inicializar"));
                startupNav.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, true);
                await state.Startup.RefreshCommand.ExecutionTask!;
                Assert.Equal(state.Startup, vm.CurrentViewModel);
                Assert.False(about.IsChecked);
                Assert.Single(vm.NavItems, item => item.IsSelected);
                Assert.Equal(1, state.Inventory.Loads);
                Assert.Empty(state.Changes.Requests);
                Assert.Empty(state.Confirmation.Requests);

                foreach (var size in new[] { new Size(1160, 760), new Size(840, 420), new Size(1500, 900) })
                {
                    window.Width = size.Width;
                    window.Height = size.Height;
                    window.UpdateLayout();
                    var page = Assert.Single(Descendants<StartupPage>(window));
                    var grid = Assert.IsType<DataGrid>(page.FindName("StartupGrid"));
                    Assert.Equal(3, grid.Items.Count);
                    Assert.True(grid.ActualHeight >= 56);
                    grid.ScrollIntoView(grid.Items[0], grid.Columns[^1]);
                    grid.UpdateLayout();
                    Assert.Contains(Descendants<CheckBox>(grid), toggle => toggle.IsVisible && toggle.IsEnabled &&
                        AutomationProperties.GetName(toggle) == "Steam" && toggle.IsChecked == true);
                    grid.ScrollIntoView(grid.Items[1], grid.Columns[^1]);
                    grid.UpdateLayout();
                    Assert.DoesNotContain(Descendants<CheckBox>(grid), toggle => toggle.IsVisible &&
                        AutomationProperties.GetName(toggle) == "Teams");
                    Assert.Contains(Descendants<TextBlock>(grid), text => text.IsVisible && text.Text == LocalizationService.Current["Startup.Protected"]);
                    grid.SelectedIndex = 1;
                    window.UpdateLayout();
                    Assert.True(Assert.IsType<Border>(page.FindName("EntryDetails")).IsVisible);
                    var search = Assert.IsType<TextBox>(page.FindName("StartupSearch"));
                    search.Text = "Valve";
                    window.UpdateLayout();
                    Assert.Single(grid.Items);
                    search.Text = "";
                    var status = Assert.IsType<ComboBox>(page.FindName("StatusFilter"));
                    status.SelectedIndex = (int)StartupFilter.Protected;
                    Assert.Equal(2, grid.Items.Count);
                    status.SelectedIndex = 0;
                }
                Assert.Empty(state.Changes.Requests);
                var cleanup = Descendants<RadioButton>(window).Single(button => Equals(button.Content, "Limpeza"));
                cleanup.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, true);
                await vm.Cleanup.RefreshCommand.ExecutionTask!;
                Assert.Same(vm.Cleanup, vm.CurrentViewModel);
                Assert.Single(Descendants<CleanupPage>(window));
                Assert.False(vm.Cleanup.EmptyCommand.CanExecute(null));
                vm.WindowsSettings.Section = WindowsSettingsSection.System;
                var tweaks = Descendants<RadioButton>(window).Single(button => Equals(button.Content, "Ajustes do Windows"));
                tweaks.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, true);
                await vm.Tweaks.OpenAsync();
                Assert.Same(vm.WindowsSettings, vm.CurrentViewModel);
                Assert.Single(Descendants<TweaksPage>(window));
                Assert.False(vm.Tweaks.UndoCommand.CanExecute(null));
                var hardware = Descendants<RadioButton>(window).Single(button => Equals(button.Content, "Meu Computador"));
                hardware.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, true);
                await vm.Hardware.RefreshCommand.ExecutionTask!;
                window.UpdateLayout();
                Assert.Same(vm.Hardware, vm.CurrentViewModel);
                Assert.Single(Descendants<HardwarePage>(window));
                Assert.Single(vm.NavItems, item => item.IsSelected);
            }
            finally { window.Close(); }
        });

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark)]
    [InlineData("en-US", AppTheme.Light)]
    public Task Navigation_reaches_all_pages_in_each_language_and_theme(string language, AppTheme theme) =>
        WpfTestThread.Run(async () =>
        {
            var locale = LocalizationService.Current;
            var previous = locale.CultureName;
            locale.Apply(language);
            ThemeResources.Install(Application.Current.Resources, theme);
            var screens = new ScreenFixture();
            var vm = screens.CreateMain(benchmark: new BenchmarkViewModel(new Services.Benchmark.BenchmarkHistory(
                Path.Combine(screens.Settings.DataDirectory, "benchmarks.json"))), gamingBoost: new GamingBoostViewModel(screens.Settings, new FakeHistoryService(), screens.External,
                new() { SteamRoots = () => [], OtherRecords = () => [] }, new FakeGamingSystem()));
            var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0, Width = 840, Height = 420 };
            try
            {
                window.Show();
                var layout = new[] { typeof(DashboardPage), typeof(HardwarePage), typeof(UpdatesPage), typeof(MaintenancePage),
                    typeof(UninstallersPage), typeof(StartupPage), typeof(CleanupPage), typeof(WindowsSettingsPage), typeof(SensorPanel), typeof(ProcessMonitorPage), typeof(BenchmarkPage), typeof(GamingBoostPage), typeof(EssentialsPage),
                    typeof(HistoryPage), typeof(SettingsPage), typeof(AboutPage) };
                var items = vm.NavItems.Append(vm.AboutNavItem).ToArray();
                Assert.Equal(layout.Length, items.Length);
                for (var index = 0; index < items.Length; index++)
                {
                    items[index].IsSelected = true;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    window.UpdateLayout();
                    Assert.Same(items[index].ViewModel, vm.CurrentViewModel);
                    var pageControl = Assert.Single(Descendants<UserControl>(window), control => control.GetType() == layout[index]);
                    if (pageControl is MaintenancePage maintenancePage)
                    {
                        var events = Assert.IsType<WindowsEventList>(maintenancePage.FindName("WindowsEventList"));
                        var item = Assert.IsType<WindowsEventItem>(Assert.Single(events.ItemsSource!.Cast<object>()));
                        Assert.Equal("Test event description", item.Message);
                        Assert.Empty(Descendants<Expander>(events));
                    }
                }

                var settings = Descendants<RadioButton>(window).Single(button => ReferenceEquals(button.DataContext, items[^2]));
                settings.BringIntoView();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var nav = Assert.IsType<ScrollViewer>(window.FindName("MainNavigationScroll"));
                Assert.True(nav.VerticalOffset > 0);
                Assert.True(settings.IsTabStop);
                Assert.True(Assert.IsType<RadioButton>(window.FindName("AboutNav")).IsVisible);

                items.Single(item => item.ViewModel == vm.Essentials).IsSelected = true;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var page = Assert.Single(Descendants<EssentialsPage>(window));
                var cards = Assert.IsType<ItemsControl>(page.FindName("AppCards"));
                Assert.Equal(106, cards.Items.Count);
                var search = Assert.IsType<TextBox>(page.FindName("EssentialsSearch"));
                var filter = Assert.IsType<ComboBox>(page.FindName("CategoryFilter"));
                Assert.Same(filter, search.PredictFocus(FocusNavigationDirection.Right));
                filter.SelectedValue = AppCategory.Drivers;
                search.Text = "nvidia";
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var result = Assert.IsType<EssentialAppCard>(Assert.Single(cards.Items));
                Assert.Equal(language == "en-US" ? "NVIDIA Drivers" : "Drivers NVIDIA", result.Name);
                var button = Assert.Single(Descendants<Button>(cards));
                Assert.True(button.IsTabStop);
                var invoke = Assert.IsAssignableFrom<IInvokeProvider>(new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke));
                invoke.Invoke();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.False(vm.Essentials.OpenFailed);
            }
            finally
            {
                window.Close();
                locale.Apply(previous);
                ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
            }
        });

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark)]
    [InlineData("en-US", AppTheme.Light)]
    public Task Etapa12g_navigates_and_closes_safely_while_WinGet_streams_output(string language, AppTheme theme) => WpfTestThread.Run(async () =>
    {
        var (stopAll, downloading, queuePosition) = language switch
        {
            "pt-BR" => ("Parar todas as atualizações", "Baixando…", "1 de 2"),
            "es-ES" => ("Detener todas las actualizaciones", "Descargando…", "1 de 2"),
            _ => ("Stop all updates", "Downloading…", "1 of 2"),
        };
        var locale = LocalizationService.Current;
        var previous = locale.CultureName;
        locale.Apply(language);
        ThemeResources.Install(Application.Current.Resources, theme);
        var service = new WinGetOperationFixture(2);
        WinGetProcessControl? control = null;
        ProcessRunResult? observation = null;
        service.Version = _ => "1.0";
        service.Run = async (_, operation, token) =>
        {
            control = operation;
            observation = await ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("flood-live"), service.Output,
                token, operation, false);
            return observation;
        };
        var inventoryReady = new TaskCompletionSource<IReadOnlyList<InstalledProgram>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var vm = new ScreenFixture().CreateMain(service, inventory: new PendingProgramInventory(inventoryReady.Task));
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0, Width = 840, Height = 520 };
        Task? run = null;
        try
        {
            window.Show();
            vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm.Updates)).IsSelected = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await vm.Updates.RefreshCommand.ExecuteAsync(null);
            vm.Updates.AllSelected = true;
            run = vm.Updates.UpdateSelectedCommand.ExecuteAsync(null);
            await WinGetCancellationTests.WaitUntilAsync(() => vm.Updates.OperationLastMessage.Length > 0);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var page = Assert.Single(Descendants<UpdatesPage>(window));
            var cancel = Assert.IsType<Button>(page.FindName("StopAllUpdatesButton"));
            Assert.Equal(stopAll, cancel.Content);
            Assert.True(cancel.IsEnabled && cancel.IsTabStop);
            var operationPanel = Assert.IsType<Border>(page.FindName("UpdateOperationPanel"));
            Assert.True(operationPanel.IsVisible && operationPanel.ActualHeight > 0);
            Assert.Equal(downloading, Assert.IsType<TextBlock>(page.FindName("UpdateOperationStatus")).Text);
            Assert.Contains(queuePosition, locale.Format("UpdateOperation.QueuePosition", "Fixture 1", 1, 2));

            NavItem Nav(ViewModelBase page) => vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, page));
            foreach (var (item, pageType) in new (NavItem, Type)[]
            {
                (Nav(vm.Dashboard), typeof(DashboardPage)), (Nav(vm.ProcessMonitor), typeof(ProcessMonitorPage)),
                (Nav(vm.Essentials), typeof(EssentialsPage)),
                (Nav(vm.Uninstallers), typeof(UninstallersPage)), (Nav(vm.Hardware), typeof(HardwarePage)),
                (Nav(vm.History), typeof(HistoryPage)), (Nav(vm.Settings), typeof(SettingsPage)),
                (vm.AboutNavItem, typeof(AboutPage)),
            })
            {
                var tab = ReferenceEquals(item, vm.AboutNavItem) ? Assert.IsType<RadioButton>(window.FindName("AboutNav")) :
                    Assert.Single(Descendants<RadioButton>(window), button => ReferenceEquals(button.DataContext, item));
                Assert.True(tab.IsEnabled);
                tab.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, true);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Same(item.ViewModel, vm.CurrentViewModel);
                var rendered = Assert.Single(Descendants<UserControl>(window), candidate => candidate.GetType() == pageType);
                Assert.False(run.IsCompleted);
                if (rendered is UninstallersPage)
                {
                    var load = Assert.IsAssignableFrom<Task>(vm.Uninstallers.LoadCommand.ExecutionTask);
                    Assert.True(vm.Uninstallers.IsScanning && vm.Uninstallers.IsBusy);
                    Assert.False(vm.Uninstallers.RefreshCommand.CanExecute(null));
                    inventoryReady.SetResult([UninstallerSelectionTests.SyntheticMsi("Synthetic application")]);
                    await load;
                    Assert.False(vm.Uninstallers.IsScanning || vm.Uninstallers.IsBusy);
                    Assert.False(run.IsCompleted);
                    Assert.True(vm.Uninstallers.RefreshCommand.CanExecute(null));
                    await vm.Uninstallers.RefreshCommand.ExecuteAsync(null);
                    vm.Uninstallers.AllSelected = true;
                    Assert.Equal(1, vm.Uninstallers.SelectedCount);
                    Assert.True(vm.Uninstallers.ApplicationBusy);
                    Assert.False(vm.Uninstallers.UninstallSelectedCommand.CanExecute(null));
                }
                if (rendered is HardwarePage hardware)
                {
                    var button = Assert.IsType<Button>(hardware.FindName("SensorsButton"));
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Same(vm.Sensors, vm.CurrentViewModel);
                    window.UpdateLayout();
                    Assert.Single(Descendants<SensorPanel>(window));
                }
            }

            Assert.True(vm.Maintenance.RunToolCommand.CanExecute(vm.Maintenance.Tools.Single(tool => tool.Key == "flushdns")));
            // RC.20 concurrency fix: a WinGet update never opens a servicing session, so DISM CheckHealth stays
            // available; only repairs, which can conflict with what the installer replaces, remain blocked.
            Assert.True(vm.Maintenance.RunToolCommand.CanExecute(vm.Maintenance.Tools.Single(tool => tool.Key == "dism_checkhealth")));
            Assert.False(vm.Maintenance.RunToolCommand.CanExecute(vm.Maintenance.Tools.Single(tool => tool.Key == "dism_restorehealth")));
            Assert.False(vm.Maintenance.RunToolCommand.CanExecute(vm.Maintenance.Tools.Single(tool => tool.Key == "sfc_scannow")));
            Assert.False(vm.Maintenance.RunFullRepairCommand.CanExecute(null));
            window.ChooseCloseAction = plan =>
            {
                // RC.22: one live plan; the queue accepts only a stop request, and Force stays on the Updates page.
                var queue = Assert.Single(plan.Relevant);
                Assert.Equal(ShutdownBehavior.CancelRequest, queue.Behavior);
                Assert.Equal([ShutdownPlan.Keep, ShutdownPlan.CancelAndClose], plan.Actions);
                return ShutdownPlan.Keep;
            };
            window.Close();
            Assert.True(window.IsVisible && !window.CanCloseNormally && !vm.Updates.IsCancelRequested);
            window.ChooseCloseAction = _ => ShutdownPlan.CancelAndClose;
            window.Close();
            await WinGetCancellationTests.WaitUntilAsync(() => vm.Updates.ShowForce);
            Assert.True(window.IsVisible && vm.Updates.IsCancelRequested);
            Assert.True(vm.Updates.CanCloseWithoutWaiting);

            Assert.Equal("A atualização pode estar instalando arquivos neste momento. Forçar o encerramento pode deixar o aplicativo parcialmente atualizado. Deseja continuar?",
                LocalizationService.Source("UpdateOperation.ForceWarning"));
            var confirmForce = Dispatcher.CurrentDispatcher.InvokeAsync(() =>
            {
                var dialog = Assert.Single(window.OwnedWindows.OfType<LocalizedDialog>());
                try { Assert.IsType<Button>(dialog.FindName("AcceptButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
                finally { if (dialog.IsVisible) dialog.DialogResult = false; }
            });
            var forceConfirmed = vm.Updates.ConfirmForce(window);
            await confirmForce.Task;
            Assert.True(forceConfirmed);
            await run;
            Assert.True(window.CanCloseNormally);
            var result = Assert.IsType<ProcessRunResult>(observation);
            Assert.True(result.HasExitCode, result.StartError);
            Assert.Equal(1223, result.ExitCode);
            Assert.Equal(ControlledProcessState.Exited, result.Observation.ControlledProcesses);
            if (result.Observation.Delegation == DelegatedProcessState.KnownActive)
            {
                // An observed process outside the Job can keep an inherited pipe open.
                Assert.True(vm.Updates.HasInterruptedUpdate && vm.Updates.OperationInterrupted);
                Assert.True(vm.Updates.PackageChangesBlockedNow);
            }
            else
            {
                Assert.True(result.Cancelled && !result.Interrupted,
                    $"{vm.Updates.OperationResult}\n{string.Join(Environment.NewLine, result.Errors.TakeLast(5))}");
                Assert.Equal(UpdateRowStatus.Cancelled, vm.Updates.Rows[0].Status);
                Assert.False(vm.Updates.HasInterruptedUpdate);
            }
            Assert.Equal(UpdateRowStatus.Idle, vm.Updates.Rows[1].Status);
        }
        finally
        {
            try
            {
                inventoryReady.TrySetResult([]);
                await (vm.Uninstallers.LoadCommand.ExecutionTask ?? Task.CompletedTask);
                if (run is { IsCompleted: false })
                {
                    vm.Updates.CancelUpdateCommand.Execute(null);
                    await WinGetCancellationTests.WaitUntilAsync(() => vm.Updates.ShowForce || run.IsCompleted);
                    if (!run.IsCompleted) control?.RequestForce();
                }
                await (run ?? Task.CompletedTask);
            }
            finally
            {
                if (PresentationSource.FromVisual(window) is not null) window.Close();
                locale.Apply(previous);
                ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
            }
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Closing_an_unconfirmed_update_offers_background_and_keeps_the_receipt(bool usePseudoConsole) => WpfTestThread.Run(async () =>
    {
        var service = new WinGetOperationFixture(1);
        var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Run = (_, control, token) => ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("never"), line =>
        {
            var clean = WinGetDownloadProgress.StripControls(line).Trim();
            if (clean.StartsWith("ready ", StringComparison.Ordinal) && int.TryParse(clean.AsSpan(6), out var pid))
                ready.TrySetResult(pid);
            service.Output!(line);
        }, token, control, usePseudoConsole: usePseudoConsole);
        var fixture = new ScreenFixture();
        var vm = fixture.CreateMain(service);
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        if (usePseudoConsole)
        {
            vm.Settings.AskBeforeClosing = false;
            window.EnableBackground(() => new FakeTray());
        }
        window.Show();
        await vm.Updates.RefreshCommand.ExecuteAsync(null);
        vm.Updates.AllSelected = true;
        var batch = vm.Updates.UpdateSelectedCommand.ExecuteAsync(null);
        using var child = System.Diagnostics.Process.GetProcessById(await ready.Task.WaitAsync(TimeSpan.FromSeconds(8)));
        var childPid = child.Id;
        var childExited = false;
        try
        {
            vm.Updates.CancelUpdateCommand.Execute(null);
            await WinGetCancellationTests.WaitUntilAsync(() => vm.Updates.CanCloseWithoutWaiting);
            var chooseExit = (ShutdownPlan plan) =>
            {
                // The detach warning is part of the single close dialog; no second confirmation.
                Assert.Contains(ShutdownPlan.CloseWithoutWaiting, plan.Actions);
                Assert.DoesNotContain("UpdateOperation.Force", plan.Actions);
                Assert.Contains(LocalizationService.Current["UpdateOperation.CloseWithoutWaitingWarning"], plan.Notes);
                return ShutdownPlan.CloseWithoutWaiting;
            };
            window.ChooseCloseAction = chooseExit;
            if (usePseudoConsole)
            {
                window.ChooseWindowCloseAction = _ => ShutdownPlan.RunInBackground;
                window.Close();
                await WinGetCancellationTests.WaitUntilAsync(() => window.IsInBackground);
                await Task.Delay(2500); // Beyond the automatic escalation window used with plain pipes.
                Assert.False(child.HasExited || batch.IsCompleted);
                Assert.True(vm.Updates.CanCloseWithoutWaiting);
                window.RestoreFromBackground();
                window.ChooseWindowCloseAction = chooseExit;
            }
            window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(8));
            await batch;
            if (usePseudoConsole) await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            else Assert.False(child.HasExited);
            Assert.True(vm.Updates.HasInterruptedUpdate);
            Assert.Equal(UpdateRowStatus.Interrupted, vm.Updates.Rows[0].Status);
            var reopened = fixture.CreateMain(service);
            Assert.True(reopened.Updates.HasInterruptedUpdate && reopened.Uninstallers.ApplicationBusy);
            Assert.True(reopened.Uninstallers.RefreshCommand.CanExecute(null));
            if (!usePseudoConsole)
            {
                await reopened.Updates.RecheckInterruptionAsync();
                Assert.True(reopened.Updates.HasInterruptedUpdate);
                Assert.Contains("processo original", reopened.Updates.InterruptionNote);
                child.Kill();
            }
            await child.WaitForExitAsync();
            childExited = true;
            child.Dispose();
            var marker = new WinGetInterruptionStore(fixture.Settings.DataDirectory);
            using (var receipt = marker.Open())
            {
                var identity = Assert.IsType<WinGetProcessIdentity>(receipt.Identity);
                Assert.True(receipt.Outcome?.Interrupted);
                Assert.False(receipt.Outcome?.CancellationConfirmed);
                Assert.Equal((uint)childPid, identity.Pid);
                await WinGetCancellationTests.WaitUntilAsync(() => !WinGetNative.OriginalProcessMayStillBeActive(identity, out _));
            }
            await reopened.Updates.RecheckInterruptionAsync();
            Assert.True(reopened.Updates.HasInterruptedUpdate, reopened.Updates.InterruptionNote);
            fixture.Boot = DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
            await reopened.Updates.RecheckInterruptionAsync();
            Assert.True(reopened.Updates.HasInterruptedUpdate && reopened.Updates.ShowInterruptionReview);
            await reopened.Updates.RecheckInterruptionAsync("2.0");
            Assert.False(reopened.Updates.HasInterruptedUpdate, reopened.Updates.InterruptionNote);
        }
        finally
        {
            if (!childExited && !child.HasExited) child.Kill();
            await batch;
            if (!closed.Task.IsCompleted) window.Close();
        }
    });

    internal static IEnumerable<T> Descendants<T>(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T result) yield return result;
            foreach (var resultChild in Descendants<T>(child)) yield return resultChild;
        }
    }

    private sealed class PendingProgramInventory(Task<IReadOnlyList<InstalledProgram>> ready) : IProgramInventoryService
    {
        public Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default) =>
            ready.WaitAsync(cancellationToken);
    }

    internal static MainViewModel IntegratedFixture(EssentialsViewModel essentials, PrivacyViewModel privacy,
        Func<UninstallersViewModel, WindowsAppsViewModel> windowsApps, IHistoryService history, IUninstallExecutor executor) =>
        new ScreenFixture().CreateMain(history: history, essentials: essentials, privacy: privacy,
            windowsApps: windowsApps, executor: executor);

    internal static MainViewModel CreateFixtureMain(SettingsViewModel? settings = null, CleanupViewModel? cleanup = null) =>
        new ScreenFixture().CreateMain(viewSettings: settings, cleanup: cleanup);

        [Fact]
    public Task Tweaks_keeps_navigation_available_and_keeps_its_session_reads_until_close() => WpfTestThread.Run(async () =>
    {
        using var platform = new TweaksResponsivenessTests.DelayedApps();
        using var restore = new TweaksResponsivenessTests.BlockingRestore();
        var state = new ScreenFixture();
        var history = new HistoryService(state.Settings);
        var tweaks = TweaksResponsivenessTests.CreateModel(platform, history: history, restore: restore);
        tweaks.ConfigureSession();
        var vm = state.CreateMain(history: history, tweaks: tweaks);
        var window = new MainWindow(vm) { Width = 840, Height = 420, ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        window.Show();
        vm.WindowsSettings.Section = WindowsSettingsSection.System;
        var item = vm.NavItems.Single(nav => nav.ViewModel == vm.WindowsSettings);
        item.IsSelected = true;
        var read = tweaks.OpenAsync();
        Task? reopened = null;
        try
        {
            await restore.Started.Task.WaitAsync(TimeSpan.FromSeconds(4));
            await window.Dispatcher.InvokeAsync(() =>
            {
                vm.NavItems.Single(nav => nav.ViewModel == vm.History).IsSelected = true;
                window.UpdateLayout();
                Assert.Same(vm.History, vm.CurrentViewModel);
                Assert.Single(Descendants<HistoryPage>(window));
                item.IsSelected = true;
                window.UpdateLayout();
                Assert.Single(Descendants<TweaksPage>(window));
            }, DispatcherPriority.Input).Task.WaitAsync(TimeSpan.FromSeconds(2));

            // The session keeps the in-flight read across navigation; it is neither cancelled nor duplicated.
            Assert.False(restore.Token.IsCancellationRequested);
            reopened = tweaks.OpenAsync();
            Assert.Same(read, reopened);
            Assert.True(window.CanCloseNormally);
            Assert.True(window.CanCloseForUpdate);
            window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(4));
            Assert.True(restore.Token.IsCancellationRequested);
        }
        finally
        {
            restore.Release.Set();
            await read.WaitAsync(TimeSpan.FromSeconds(5));
            if (reopened is not null) await reopened.WaitAsync(TimeSpan.FromSeconds(5));
            if (!closed.Task.IsCompleted) window.Close();
        }

        Assert.Equal(0, platform.PackageReads);
        Assert.False(tweaks.IsBusy);
    });





    private sealed class ScreenFixture
    {
        public FakeNavigation External { get; } = new();
        public FakeConfirmation Confirmation { get; } = new();
        public ScreenInventory Inventory { get; } = new();
        public FakeChanges Changes { get; }
        public StartupViewModel Startup { get; }
        public AboutViewModel About { get; }
        public TestSettings Settings { get; } = new();
        public string Boot { get; set; } = WinGetOperationTests.BootBefore;

        public ScreenFixture(string? url = null, Services.Sounds.ISoundService? startupSounds = null)
        {
            Settings.Settings.OfficialRepositoryUrl = url;
            Changes = new(Inventory);
            Startup = new(Inventory, Changes, Confirmation, External, sounds: startupSounds);
            About = new(External);
        }

        internal WindowsEventsResult EventsResult { get; set; } = new(
            new[] { new WindowsEvent("System", "TestProvider", 42, 2, DateTime.Now, "Test event description") },
            Array.Empty<string>(), false);

        public MainViewModel CreateMain(IWinGetService? service = null, IHistoryService? history = null,
            IProgramInventoryService? inventory = null, EssentialsViewModel? essentials = null,
            PrivacyViewModel? privacy = null,
            Func<UninstallersViewModel, WindowsAppsViewModel>? windowsApps = null, IUninstallExecutor? executor = null,
            SettingsViewModel? viewSettings = null, BenchmarkViewModel? benchmark = null, MaintenanceService? maintenanceService = null,
            TweaksViewModel? tweaks = null, CleanupViewModel? cleanup = null,
            Services.Sounds.ISoundService? sounds = null, NetworkViewModel? network = null, GamingBoostViewModel? gamingBoost = null)
        {
            history ??= new FakeHistoryService();
            var winGet = service ?? new OfflineWinGet();
            var updates = service is null ? new UpdatesViewModel(winGet, history) :
                new UpdatesViewModel(winGet, history, Settings, WinGetOperationTests.ReviewStore(Settings, () => Boot));
            // WPF navigation tests must never read the runner's real event logs.
            var events = new WindowsEventsViewModel(() => Task.FromResult(EventsResult));
            var maintenance = new MaintenanceViewModel(maintenanceService ?? new MaintenanceService(history), events);
            var historyPage = new HistoryViewModel(history);
            var essentialNavigation = new EssentialNavigation(_ => true);
            var activation = new WindowsActivationViewModel(new TestWindowsActivationService(), essentialNavigation);
            var dashboard = new DashboardViewModel(winGet, history, updates, maintenance, historyPage, activation);
            var planner = new UninstallPlanner();
            var uninstallers = new UninstallersViewModel(inventory ?? new FakeProgramInventory(), planner,
                new UninstallBatchRunner(planner, executor ?? new FakeUninstallExecutor(), history), new FakeResidueAnalysisService(),
                sounds: sounds);
            var features = new WindowsFeaturesFixture(history);
            var hardware = new HardwareViewModel(new HardwareTestInventory(), new HardwareTestScheduler());
            viewSettings ??= new SettingsViewModel(Settings, history, winGet, null, null,
                new SelfUpdateViewModel(Settings, NoReleaseChecks, GitHubReleases.InstalledVersion, Settings.DataDirectory));
            return new(dashboard, updates, maintenance, uninstallers, Startup, cleanup ?? features.CleanupPage, tweaks ?? features.TweaksPage, hardware, essentials ?? new(essentialNavigation), historyPage,
                viewSettings, About, privacy, windowsApps?.Invoke(uninstallers), benchmark, network, gamingBoost: gamingBoost);
        }
    }

    internal sealed class OfflineWinGet : IWinGetService
    {
        public string? ExecutablePath => null;
        public WinGetAvailability? LastDetection => null;
        public Task<WinGetAvailability> DetectAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new WinGetAvailability());
        public Task<WinGetScanResult> ListUpdatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new WinGetScanResult());
        public Task<ProcessRunResult> UpgradePackageAsync(WinGetPackage package, Action<string>? onOutputLine, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class ScreenInventory : IStartupInventory
    {
        public int Loads { get; private set; }
        public bool Fail { get; set; }
        public Exception? Failure { get; set; }
        public StartupEntry[] Entries { get; } =
        [
            new("steam", "Steam", "Valve", StartupSource.UserFolder, StartupStatus.Enabled,
                @"C:\Startup\Steam.lnk", @"C:\Apps\Steam.exe", "-silent", null, Fingerprint: "fixture"),
            new("teams", "Teams", "Microsoft", StartupSource.UserRun, StartupStatus.Disabled,
                @"HKCU\Run", @"C:\Apps\Teams.exe", null, null, Protection: "Somente leitura."),
            new("system", "Monitor de segurança", null, StartupSource.CommonFolder, StartupStatus.Enabled,
                @"C:\Shared\Monitor.lnk", null, null, "Indireto.", Protection: "Protegido."),
        ];

        public Task<StartupInventoryResult> LoadAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Loads++;
            if (Failure is { } failure) return Task.FromException<StartupInventoryResult>(failure);
            if (Fail) throw new System.IO.IOException();
            return Task.FromResult(new StartupInventoryResult(Entries.ToArray(), []));
        }
    }

    private sealed class TransientProgramInventory(FileNotFoundException failure) : IProgramInventoryService
    {
        public int Loads { get; private set; }
        public async Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            if (++Loads == 1) throw failure;
            return [];
        }
    }

    private sealed class FakeChanges(ScreenInventory inventory) : IStartupChanges
    {
        public List<(StartupEntry Entry, bool Enabled)> Requests { get; } = [];
        public Task<StartupChangeResult> SetEnabledAsync(StartupEntry expected, bool enabled, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Requests.Add((expected, enabled));
            var index = Array.IndexOf(inventory.Entries, expected);
            inventory.Entries[index] = expected with { Status = enabled ? StartupStatus.Enabled : StartupStatus.Disabled, Stored = !enabled };
            return Task.FromResult(new StartupChangeResult(StartupChangeStatus.Applied, "Aplicado."));
        }
    }

    private sealed class FakeConfirmation : IStartupConfirmation
    {
        public List<(string Name, bool Enabled)> Requests { get; } = [];
        public bool Approved { get; set; }
        public bool Confirm(string name, bool enable)
        {
            Requests.Add((name, enable));
            return Approved;
        }
    }

    private sealed class FakeNavigation : IExternalNavigation
    {
        public List<string> Urls { get; } = [];
        public List<string> Files { get; } = [];
        public bool OpenWeb(Uri uri) { Urls.Add(uri.AbsoluteUri); return true; }
        public bool OpenFileLocation(string path) { Files.Add(path); return true; }
    }
}
