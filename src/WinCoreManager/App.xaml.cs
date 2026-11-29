using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;
    private PortableUpdateLease? _portableLease;
    private readonly Action<IServiceCollection>? _configureServices;
    private readonly bool _showOnboarding = true;

    public App() { }

    internal App(Action<IServiceCollection> configureServices, bool showOnboarding = false)
    {
        _configureServices = configureServices;
        _showOnboarding = showOnboarding;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args is ["--verify-wincore-package", var expectedVersion])
        {
            VerifyUpdatedPackage(expectedVersion);
            return;
        }

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        var services = new ServiceCollection();

        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton(sp => new ThemeService(sp.GetRequiredService<ISettingsService>(), this));
        services.AddSingleton<IThemeService>(sp => sp.GetRequiredService<ThemeService>());
        services.AddSingleton<IHistoryService, HistoryService>();
        services.AddSingleton(sp => new WinGetInterruptionStore(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinCoreManager"),
            () => WinGetInterruptionStore.ReadWindowsBoot(sp.GetRequiredService<IHardwareWmi>())));
        services.AddSingleton<IWinGetService>(sp => new WinGetService(sp.GetRequiredService<WinGetInterruptionStore>()));
        services.AddSingleton<MaintenanceService>();

        services.AddSingleton<IUninstallRegistryView, WindowsUninstallRegistryView>();
        services.AddSingleton<ResiduePathRules>(sp => ResiduePathRules.ForEnvironment(sp.GetRequiredService<ISettingsService>().DataDirectory));
        services.AddSingleton(sp => new WindowsResidueRegistry(sp.GetRequiredService<ResiduePathRules>()));
        services.AddSingleton<IResidueRegistryReader>(sp => sp.GetRequiredService<WindowsResidueRegistry>());
        services.AddSingleton<IResidueRegistryWriter>(sp => sp.GetRequiredService<WindowsResidueRegistry>());
        services.AddSingleton<IProgramInventoryService, RegistryProgramScanner>();
        services.AddSingleton<IUninstallPlanner, UninstallPlanner>();
        services.AddSingleton<IUninstallExecutor, ProcessUninstallExecutor>();
        services.AddSingleton<OptionalAppInventory>();
        services.AddSingleton<IResidueAnalysisService, ResidueAnalysisService>();
        services.AddSingleton<IResidueQuarantineService>(sp => new ResidueQuarantineService(
            Path.Combine(sp.GetRequiredService<ISettingsService>().DataDirectory, "Quarantine"),
            sp.GetRequiredService<IResidueRegistryReader>(),
            sp.GetRequiredService<IResidueRegistryWriter>(),
            sp.GetRequiredService<ResiduePathRules>(),
            Environment.IsPrivilegedProcess,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinCoreManager", "Quarantine")));
        services.AddSingleton<ResidueCleanupPlanner>();
        services.AddSingleton<ResidueCleanupExecutor>();
        services.AddSingleton<UninstallBatchRunner>();
        services.AddSingleton<UninstallersViewModel>();

        services.AddSingleton<IExternalNavigation, WindowsExternalNavigation>();
        services.AddSingleton<IEssentialNavigation, EssentialNavigation>();
        services.AddSingleton<IStartupConfirmation, WindowsStartupConfirmation>();
        services.AddSingleton<IStartupRegistry, WindowsStartupRegistry>();
        services.AddSingleton<IStartupRunRegistry, WindowsStartupRunRegistry>();
        services.AddSingleton(_ => new StartupRunBackups(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinCoreManager", "StartupRunBackups")));
        services.AddSingleton<StartupRunSource>();
        services.AddSingleton<IStartupProductReader, WindowsStartupProductReader>();
        services.AddSingleton<IStartupShortcutReader, WindowsStartupShortcutReader>();
        services.AddSingleton<StartupPolicy>();
        services.AddSingleton(sp =>
        {
            StartupRunSource MachineRun(StartupSource scope) => new(new WindowsStartupRunRegistry(scope),
                sp.GetRequiredService<IStartupRegistry>(), sp.GetRequiredService<IStartupProductReader>(),
                sp.GetRequiredService<StartupPolicy>(), new StartupRunBackups(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "WinCoreManager.StartupBackups", scope.ToString()), machineScoped: true), scope);
            return new MachineStartupSources(MachineRun(StartupSource.MachineRun64), MachineRun(StartupSource.MachineRun32));
        });
        services.AddSingleton(_ => new StartupBackupStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinCoreManager", "StartupBackups")));
        services.AddSingleton(sp => new StartupFolderSource(
            Environment.GetFolderPath(Environment.SpecialFolder.Startup, Environment.SpecialFolderOption.DoNotVerify),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup, Environment.SpecialFolderOption.DoNotVerify),
            sp.GetRequiredService<IStartupRegistry>(), sp.GetRequiredService<IStartupShortcutReader>(),
            sp.GetRequiredService<IStartupProductReader>(), sp.GetRequiredService<StartupPolicy>(),
            sp.GetRequiredService<StartupBackupStore>()));
        services.AddSingleton<IStartupSource>(sp => sp.GetRequiredService<StartupFolderSource>());
        services.AddSingleton<IStartupSource, StartupRegistrySource>();
        static string FunctionalDirectory(string feature) => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinCoreManager", feature);
        services.AddSingleton(sp => new StartupTaskSource(sp.GetRequiredService<IStartupProductReader>(),
            sp.GetRequiredService<StartupPolicy>(), new FunctionalStateStore(FunctionalDirectory("StartupTaskBackups"))));
        services.AddSingleton<IStartupSource>(sp => sp.GetRequiredService<StartupTaskSource>());
        services.AddSingleton<IStartupSource, StartupStoreTaskSource>();
        services.AddSingleton(sp => new PrivacyViewModel(new PrivacyService(new WindowsPrivacyPlatform(),
            new FunctionalStateStore(FunctionalDirectory("PrivacyBackups")),
            new FunctionalStateStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "WinCoreManager.PrivacyBackups"), machineScoped: true)), history: sp.GetRequiredService<IHistoryService>()));
        services.AddSingleton(_ => new DriversViewModel(new DriverUpdateService(new WindowsDriverPlatform(),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinCoreManager.DriverBackups"),
            machineScoped: true)));
        services.AddSingleton(sp => new WindowsAppsViewModel(sp.GetRequiredService<UninstallersViewModel>()));
        services.AddSingleton<IStartupInventory, StartupInventory>();
        services.AddSingleton<IStartupFileMove, WindowsStartupFileMove>();
        services.AddSingleton<IStartupChanges, StartupChanges>();
        services.AddSingleton<StartupViewModel>();
        services.AddSingleton<IWindowsTools, WindowsTools>();
        services.AddSingleton<IWindowsFeatureConfirmation, WindowsFeatureConfirmation>();
        services.AddSingleton<ICleanupPlatform, WindowsCleanupPlatform>();
        services.AddSingleton(sp => new CleanupService(sp.GetRequiredService<ICleanupPlatform>(),
            sp.GetRequiredService<IWindowsTools>(), sp.GetRequiredService<IHistoryService>())
        {
            DirectFiles = CleanupFiles.ForCurrentUser(),
        });
        services.AddSingleton<CleanupViewModel>();
        services.AddSingleton<ITweakPlatform, WindowsTweakPlatform>();
        services.AddSingleton<ITweakJournal>(_ => new WindowsTweakJournal(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinCoreManager", "Tweaks")));
        services.AddSingleton<TweakService>();
        services.AddSingleton<IRestorePointReader, WindowsRestorePointReader>();
        services.AddSingleton<RestorePointService>();
        services.AddSingleton<TweaksViewModel>();
        services.AddSingleton<IHardwareWmi, HardwareWmi>();
        services.AddSingleton<IWindowsFacts, WindowsFacts>();
        services.AddSingleton<IMemoryFacts, WindowsMemoryFacts>();
        services.AddSingleton<IGraphicsAdapters, DxgiGraphicsAdapters>();
        services.AddSingleton<IGpuMemoryCapacity, NvidiaMemoryCapacity>();
        services.AddSingleton<IDesktopDisplays, WindowsDesktopDisplays>();
        services.AddSingleton<WindowsLicensingProvider>();
        services.AddSingleton<ILicensingProvider>(provider => provider.GetRequiredService<WindowsLicensingProvider>());
        services.AddSingleton<WindowsOsProvider>();
        services.AddSingleton<IOperatingSystemProvider>(provider => provider.GetRequiredService<WindowsOsProvider>());
        services.AddSingleton<IWindowsActivationService, WindowsActivationService>();
        services.AddSingleton<IBoardProvider, WindowsBoardProvider>();
        services.AddSingleton<ICpuProvider, WindowsCpuProvider>();
        services.AddSingleton<IGpuProvider, WindowsGpuProvider>();
        services.AddSingleton<IRamProvider, WindowsRamProvider>();
        services.AddSingleton<WindowsStorageProvider>();
        services.AddSingleton<IStorageProvider>(sp => sp.GetRequiredService<WindowsStorageProvider>());
        services.AddSingleton<IDiskHealthProbe, WindowsSmart>();
        services.AddSingleton<DiskHealthService>();
        services.AddSingleton<DiskHealthViewModel>();
        services.AddSingleton<IComplementaryProvider, WindowsComplementaryProvider>();
        services.AddSingleton<IHardwareInventory, HardwareInventory>();
        services.AddSingleton<IAdvancedSensorEndpoint, WindowsAdvancedSensorEndpoint>();
        services.AddSingleton<IAdvancedSetupProvider, CandidateAdvancedSetupProvider>();
        services.AddSingleton(sp => new AdvancedSensors(new FunctionalStateStore(FunctionalDirectory("AdvancedSensors")),
            sp.GetRequiredService<IAdvancedSensorEndpoint>(), sp.GetRequiredService<IAdvancedSetupProvider>()));
        services.AddSingleton(sp => new AdvancedSensorsViewModel(sp.GetRequiredService<AdvancedSensors>(),
            sp.GetRequiredService<IExternalNavigation>()));
        services.AddSingleton<ISensorProviderFactory, WindowsSensorFactory>();
        services.AddSingleton<ISensorScheduler>(sp =>
        {
            var advanced = sp.GetRequiredService<AdvancedSensors>();
            return new SensorScheduler(sp.GetRequiredService<ISensorProviderFactory>(), TimeProvider.System,
                TimeSpan.FromSeconds(2), () => TimeSpan.FromMilliseconds(advanced.Preference.PollInterval));
        });
        services.AddSingleton<HardwareViewModel>();
        services.AddSingleton<AboutViewModel>();

        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<WindowsActivationViewModel>();
        services.AddSingleton<IEssentialInstallationService, EssentialInstallationService>();
        services.AddSingleton(sp =>
        {
            var navigation = sp.GetRequiredService<IEssentialNavigation>();
            var detection = sp.GetRequiredService<IEssentialInstallationService>();
            return sp.GetRequiredService<IWinGetService>() is IAppWinGet winGet
                ? new EssentialsViewModel(navigation, detection, new AppCenter(winGet, sp.GetRequiredService<IHistoryService>()),
                    new AppKitStore(new FunctionalStateStore(Path.Combine(sp.GetRequiredService<ISettingsService>().DataDirectory, "AppKits"))),
                    new AppCenterIcons(new FunctionalStateStore(Path.Combine(sp.GetRequiredService<ISettingsService>().DataDirectory, "AppIconCache"))))
                : new EssentialsViewModel(navigation, detection);
        });
        services.AddSingleton(sp => new UpdatesViewModel(sp.GetRequiredService<IWinGetService>(),
            sp.GetRequiredService<IHistoryService>(), sp.GetRequiredService<ISettingsService>(),
            sp.GetRequiredService<WinGetInterruptionStore>()) { ReviewBatch = UpdatesViewModel.ShowBatchReview });
        services.AddSingleton<MaintenanceViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainViewModel>();

        services.AddSingleton<MainWindow>();
        _configureServices?.Invoke(services);

        Services = services.BuildServiceProvider();
        LocalizationService.Current.Apply(Services.GetRequiredService<ISettingsService>().Settings.Language);
        if (!AcquirePortableLease())
        {
            Shutdown(1);
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        WindowEffects.Initialize();
        Services.GetRequiredService<ThemeService>().Initialize();
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;

        var mainWindow = Services.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;
        mainWindow.Show();
        _ = Dispatcher.InvokeAsync(() => ((MainViewModel)mainWindow.DataContext).Settings.SelfUpdate.CheckIfStale(),
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        if (Services.GetRequiredService<ISettingsService>() is SettingsService { LoadProblem: { } problem })
        {
            MessageBox.Show(mainWindow, PresentationText.Translate(problem, LocalizationService.Current.Culture),
                "WinCore Manager", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        var advanced = Services.GetRequiredService<AdvancedSensorsViewModel>();
        _ = Dispatcher.InvokeAsync(async () =>
        {
            if (_showOnboarding && advanced.NeedsOnboarding) await advanced.RunFirstUseAsync(mainWindow);
            else await advanced.CheckCommand.ExecuteAsync(null);
        }, DispatcherPriority.ApplicationIdle);
        _ = InitializeDashboardAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        _portableLease?.Dispose();
        base.OnExit(e);
    }

    private void OnSystemParametersChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.HighContrast))
        {
            Dispatcher.InvokeAsync(() =>
            {
                var theme = Services.GetRequiredService<ThemeService>();
                theme.Apply(theme.Current);
            });
        }
    }

    private bool AcquirePortableLease()
    {
        var root = AppContext.BaseDirectory;
        if (!File.Exists(Path.Combine(root, PortablePackage.Manifest)) &&
            !Directory.Exists(Path.Combine(root, PortablePackage.WorkDirectory)))
        {
            return true;
        }

        var needsRecovery = false;
        try
        {
            var canonicalRoot = ResidueFileGuard.ResolveLocalDirectory(root) ?? throw new UpdateException(UpdateState.CannotWrite);
            _portableLease = PortableUpdateLease.TryAcquire(canonicalRoot);
            if (_portableLease is not null)
            {
                PortablePackage.CheckPath(Path.Combine(canonicalRoot, PortablePackage.Manifest), canonicalRoot);
                var pending = PortableUpdateCoordinator.FindPending(canonicalRoot, includeRootAncestors: false);
                if (pending.Count == 0) return true;

                needsRecovery = true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or UpdateException or
            InvalidDataException or InvalidOperationException or BadImageFormatException or System.ComponentModel.Win32Exception)
        {
        }

        _portableLease?.Dispose();
        _portableLease = null;
        MessageBox.Show(LocalizationService.Current[needsRecovery ? "Updater.RecoveryBlocked" : "Updater.PackageBusy"],
            "WinCore Manager", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private void VerifyUpdatedPackage(string expectedVersion)
    {
        try
        {
            if (!UpdateVersion.TryParse(expectedVersion, out var expected) ||
                GitHubReleases.InstalledVersion.CompareTo(expected) != 0)
            {
                Shutdown(2);
                return;
            }

            PortablePackage.VerifyLayout(AppContext.BaseDirectory, expected);
            var hostDigests = WindowsAdvancedSensorEndpoint.ExpectedDigests;
            if (hostDigests.Count != 0)
            {
                if (hostDigests.Count != 3) throw new InvalidDataException("Incomplete SensorHost payload.");
                var hostPath = PortablePackage.PayloadPath(AppContext.BaseDirectory,
                    PortablePackage.SensorHostDirectory + WinCore.SensorContracts.SensorProtocol.HostExecutable);
                PortablePackage.VerifyExecutable(hostPath);
                PortablePackage.VerifyFiles(AppContext.BaseDirectory, hostDigests.ToDictionary(
                    entry => PortablePackage.SensorHostDirectory + entry.Key, entry => entry.Value));
            }
            if (CandidateAdvancedSetupProvider.ExpectedSetupDigest is { } setupDigest)
            {
                const string setup = WinCore.SensorClient.SensorServiceLayout.SetupExecutable;
                PortablePackage.VerifyExecutable(PortablePackage.PayloadPath(AppContext.BaseDirectory, setup));
                PortablePackage.VerifyFiles(AppContext.BaseDirectory, new Dictionary<string, string> { [setup] = setupDigest });
            }
            var culture = System.Globalization.CultureInfo.GetCultureInfo(LocalizationService.English);
            if (LocalizationService.Resources.GetResourceSet(culture, true, false) is null)
            {
                Shutdown(2);
                return;
            }

            var themes = new ThemeService(new SettingsService(), this);
            themes.Apply(Models.AppTheme.Light);
            themes.Apply(Models.AppTheme.Dark);
            Shutdown();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or UpdateException or
            InvalidDataException or InvalidOperationException or BadImageFormatException or FormatException)
        {
            Shutdown(2);
        }
    }

    private async Task InitializeDashboardAsync()
    {
        await ApplyRetentionAsync();
        var viewModel = Services.GetRequiredService<MainViewModel>();
        if (viewModel.CurrentViewModel == viewModel.Dashboard)
        {
            viewModel.Dashboard.Refresh();
        }
    }

    private async Task ApplyRetentionAsync()
    {
        try
        {
            var history = Services.GetRequiredService<IHistoryService>();
            var settings = Services.GetRequiredService<ISettingsService>();
            if (settings.Settings.HistoryRetentionDays > 0)
            {
                await history.DeleteOlderThanAsync(DateTimeOffset.Now.AddDays(-settings.Settings.HistoryRetentionDays));
            }
        }
        catch
        {
            // Limpeza de retenção não deve bloquear a inicialização.
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ShowFatalError(e.Exception);
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            ShowFatalError(ex);
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
    }

    private static void ShowFatalError(Exception ex)
    {
        MessageBox.Show(
            LocalizationService.Current.Format("Message.UnexpectedError", ex.Message),
            "WinCore Manager",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }
}
