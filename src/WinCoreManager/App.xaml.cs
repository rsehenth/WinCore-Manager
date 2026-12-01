using System.IO;
using System.ComponentModel;
using System.Diagnostics;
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
    private WinCoreInstanceLease? _instanceLease;
    private readonly Action<IServiceCollection>? _configureServices;
    private SplashHost? _splash;
    private Window? _cloaked;
    public App() { }

    internal App(Action<IServiceCollection> configureServices)
    {
        _configureServices = configureServices;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.FirstOrDefault() == StandardWinGetWorker.Option)
        {
            Shutdown(StandardWinGetWorker.ServeAsync(e.Args).GetAwaiter().GetResult());
            return;
        }
        DiagnosticTrace.EnableFromEnvironment();

        if (e.Args is ["--verify-wincore-package", var expectedVersion])
        {
            VerifyUpdatedPackage(expectedVersion);
            return;
        }
        if (e.Args is ["--verify-wincore-release", var archive, var proof])
        {
            VerifyReleaseArchive(archive, proof);
            return;
        }

        var handoff = AdministratorHandoff.Parse(e.Args);
        if (e.Args.FirstOrDefault() == AdministratorHandoff.Option && (handoff is null || !Environment.IsPrivilegedProcess))
        {
            Shutdown(1);
            return;
        }
        using var transition = _configureServices is null
            ? WinCoreInstanceLease.TryAcquire(AppContext.BaseDirectory, transition: true) : null;
        if (_configureServices is null && (transition is null || handoff is null && !AcquireInstance()))
        {
            Shutdown(1);
            return;
        }

        try
        {
            StartInterface(e, handoff);
        }
        catch (Exception error) when (_configureServices is null && MainWindow is not { IsVisible: true } &&
            error is not OutOfMemoryException)
        {
            // Sem isto a falha ficaria escondida atrás da splash, com um processo vivo e sem janela.
            ShowFatalError("startup", error);
            Shutdown(1);
        }
    }

    private void StartInterface(StartupEventArgs e, AdministratorHandoff? handoff)
    {
        // Preferências lidas antes de tudo: a splash já nasce no tema e no idioma do usuário.
        SettingsService? savedSettings = null;
        if (_configureServices is null)
        {
            savedSettings = new SettingsService();
            LocalizationService.Current.Apply(savedSettings.Settings.Language);
            var theme = ThemeService.Parse(savedSettings.Settings.Theme);
            var tagline = LocalizationService.Current["Shell.Tagline"];
            var status = LocalizationService.Current["Splash.Services"];
            var version = GitHubReleases.InstalledVersion.ToString();
            _splashStartedUtcTicks = DateTime.UtcNow.Ticks;
            _splash = SplashHost.Start(() => new SplashWindow(theme, tagline, version, status));
        }

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        var services = new ServiceCollection();

        services.AddSingleton<ISettingsService>(_ => savedSettings ?? new SettingsService());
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
        services.AddSingleton<IProgramInventoryService>(sp =>
            new RegistryProgramScanner(sp.GetRequiredService<IUninstallRegistryView>(), includeWindowsInstaller: true));
        services.AddSingleton<IUninstallPlanner, UninstallPlanner>();
        services.AddSingleton<IUninstallExecutor, ProcessUninstallExecutor>();
        services.AddSingleton<OptionalAppInventory>();
        services.AddSingleton<IResidueAnalysisService, ResidueAnalysisService>();
        // Keep machine residues read-only until the privileged store and restore paths can be trusted.
        services.AddSingleton<IResidueQuarantineService>(sp => new ResidueQuarantineService(
            Path.Combine(sp.GetRequiredService<ISettingsService>().DataDirectory, "Quarantine"),
            sp.GetRequiredService<IResidueRegistryReader>(),
            sp.GetRequiredService<IResidueRegistryWriter>(),
            sp.GetRequiredService<ResiduePathRules>(),
            Environment.IsPrivilegedProcess,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinCoreManager", "Quarantine")));
        // Rota supervisionada de ProgramData: envio à Lixeira por IFileOperation, sem exclusão permanente.
        services.AddSingleton<IResidueRecycleRemover, WindowsRecycleRemover>();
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
        services.AddSingleton(sp =>
        {
            var backupRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "WinCoreManager.PrivacyBackups");
            return new PrivacyViewModel(new PrivacyService(new WindowsPrivacyPlatform(),
                new FunctionalStateStore(Path.Combine(backupRoot, WindowsSessionCapabilities.CurrentUserSid()), machineScoped: true),
                new FunctionalStateStore(backupRoot, machineScoped: true)), history: sp.GetRequiredService<IHistoryService>());
        });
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
                ? new EssentialsViewModel(navigation, detection, new AppCenter(winGet, sp.GetRequiredService<IHistoryService>(),
                    new CuratedAppInstallation(detection)),
                    new AppKitStore(new FunctionalStateStore(Path.Combine(sp.GetRequiredService<ISettingsService>().DataDirectory, "AppKits"))),
                    new AppCenterIcons(new FunctionalStateStore(Path.Combine(sp.GetRequiredService<ISettingsService>().DataDirectory, "AppIconCache"))),
                    sp.GetRequiredService<IProgramInventoryService>())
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
        ProgramIconCache.Initialize(Path.Combine(
            Services.GetRequiredService<ISettingsService>().DataDirectory, "IconCache"));
        LocalizationService.Current.Apply(Services.GetRequiredService<ISettingsService>().Settings.Language);
        if (handoff is null && !AcquirePortableLease())
        {
            Shutdown(1);
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        _splash?.Report(LocalizationService.Current["Splash.Interface"]);
        WindowEffects.Initialize();
        Services.GetRequiredService<ThemeService>().Initialize();
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;

        var mainWindow = Services.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;
        if (handoff is not null)
        {
            if (!AdministratorRestart.Accept(handoff) || !AcquireInstance() || !AcquirePortableLease())
            {
                Shutdown(1);
                return;
            }
            ((MainViewModel)mainWindow.DataContext).OpenAdministratorPage(handoff.Page);
            if (handoff.ResidueSelection is { } residueSelection && handoff.Page == AdministratorPage.ResidueCleanup)
            {
                // Sessão elevada: reabre a análise de resíduos do programa; a janela revalida tudo
                // e só oferece remoção para itens que o próprio pipeline classificar como elegíveis.
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        var programs = await Services.GetRequiredService<IProgramInventoryService>()
                            .GetInstalledProgramsAsync(CancellationToken.None);
                        ResidueScanWindow.Show(mainWindow, residueSelection.ToProgram(), programs.ToList());
                    }
                    catch (Exception error)
                    {
                        DiagnosticTrace.Operation("residue.handoff", error, "residue window not opened");
                    }
                }, DispatcherPriority.ApplicationIdle);
            }
        }
        if (_splash is not null)
        {
            _splash.Report(LocalizationService.Current["Splash.Dashboard"]);
            // A janela principal monta e desenha invisível; só aparece quando a primeira passagem termina.
            if (WindowEffects.SetCloaked(mainWindow, true)) _cloaked = mainWindow;
        }
        mainWindow.Show();
        if (_splash is not null)
        {
            _ = Dispatcher.InvokeAsync(() => EndSplash(), DispatcherPriority.Background);
        }
        if (handoff?.DriverSelection is { } driverSelection &&
            ((MainViewModel)mainWindow.DataContext).Drivers is { } driverPage)
            _ = Dispatcher.InvokeAsync(() => driverPage.ResumeInstallAsync(driverSelection), DispatcherPriority.ApplicationIdle);
        var selfUpdate = ((MainViewModel)mainWindow.DataContext).Settings.SelfUpdate;
        if (e.Args is ["--updated-from", var previousVersion] &&
            UpdateVersion.TryParse(previousVersion, out var updatedFrom) &&
            updatedFrom.CompareTo(GitHubReleases.InstalledVersion) < 0)
        {
            selfUpdate.NotifyUpdatedFrom(updatedFrom);
        }
        _ = Dispatcher.InvokeAsync(selfUpdate.CheckOnStartupIfEnabled, DispatcherPriority.ApplicationIdle);
        if (Services.GetRequiredService<ISettingsService>() is SettingsService { LoadProblem: { } problem })
        {
            EndSplash(immediate: true);
            MessageBox.Show(mainWindow, PresentationText.Translate(problem, LocalizationService.Current.Culture),
                "WinCore Manager", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        var advanced = Services.GetRequiredService<AdvancedSensorsViewModel>();
        _ = Dispatcher.InvokeAsync(() => advanced.CheckCommand.ExecuteAsync(null), DispatcherPriority.ApplicationIdle);
        _ = InitializeDashboardAsync();
    }

    /// <summary>
    /// Duração mínima da splash de boot: a animação de abertura tem sempre pelo menos 3 segundos.
    /// PCs mais lentos apenas estendem a duração naturalmente — a splash nunca fecha antes de a
    /// interface real terminar de carregar.
    /// </summary>
    internal static readonly TimeSpan SplashMinimumDuration = TimeSpan.FromSeconds(3);

    /// <summary>Quanto tempo a splash ainda precisa ficar aberta para respeitar a duração mínima.</summary>
    internal static TimeSpan SplashRemaining(long startedUtcTicks, DateTime nowUtc, bool immediate)
    {
        if (immediate || startedUtcTicks <= 0) return TimeSpan.Zero;
        var remaining = SplashMinimumDuration - (nowUtc - new DateTime(startedUtcTicks, DateTimeKind.Utc));
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    private long _splashStartedUtcTicks;

    /// <summary>Revela a janela principal, se já existir, e encerra a splash. Pode ser chamado mais de uma vez.
    /// O caminho normal respeita a duração mínima; caminhos de erro e encerramento revelam na hora.</summary>
    private void EndSplash(bool immediate = false)
    {
        if (_splash is not { } splash) return;
        _splash = null;
        if (_cloaked is null)
        {
            splash.Close();
            return;
        }

        var remaining = SplashRemaining(_splashStartedUtcTicks, DateTime.UtcNow, immediate);
        if (remaining > TimeSpan.Zero)
        {
            // A espera roda no dispatcher — a UI segue fluida e a animação vive no thread da splash.
            var reveal = new DispatcherTimer(remaining, DispatcherPriority.Background, (sender, _) =>
            {
                if (sender is DispatcherTimer timer) timer.Stop();
                RevealMainWindow(splash);
            }, Dispatcher.CurrentDispatcher);
            reveal.Start();
            return;
        }

        RevealMainWindow(splash);
    }

    private void RevealMainWindow(SplashHost splash)
    {
        if (_cloaked is not { } window)
        {
            splash.Close();
            return;
        }

        _cloaked = null;
        splash.Report(LocalizationService.Current["Splash.Ready"]);
        splash.BringToFront();
        WindowEffects.SetCloaked(window, false);
        window.Activate();
        splash.Close();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        EndSplash(immediate: true);
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        _portableLease?.Dispose();
        _instanceLease?.Dispose();
        base.OnExit(e);
    }

    private bool AcquireInstance()
    {
        _instanceLease = WinCoreInstanceLease.TryAcquire(AppContext.BaseDirectory, transition: false);
        return _instanceLease is not null;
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
            DiagnosticTrace.Operation("startup.portable-lease", e, "startup stopped");
        }

        _portableLease?.Dispose();
        _portableLease = null;
        EndSplash(immediate: true);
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
            if (ReleaseTrust.PublisherPublicKey is { } publisher)
                PortablePackage.ReadSignedManifest(AppContext.BaseDirectory, publisher);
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

    private void VerifyReleaseArchive(string archive, string proof)
    {
        var preview = Path.Combine(Path.GetTempPath(), "wincore-release-verify-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var input = File.OpenRead(archive))
            using (var signature = File.OpenRead(proof))
            {
                ReleaseTrust.Verify(input, signature, ReleaseTrust.PublisherPublicKey);
            }
            PortablePackage.Extract(archive, preview, CancellationToken.None);
            PortablePackage.ReadSignedManifest(preview, ReleaseTrust.PublisherPublicKey!);
            PortablePackage.VerifyLayout(preview, GitHubReleases.InstalledVersion);
            Shutdown();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UpdateException or
            ArgumentException or InvalidDataException)
        {
            Shutdown(2);
        }
        finally
        {
            try { if (Directory.Exists(preview)) Directory.Delete(preview, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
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
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Limpeza de retenção não deve bloquear a inicialização.
            DiagnosticTrace.Operation("startup.history-retention", error, "application remains open");
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ShowFatalError("dispatcher", e.Exception);
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            ShowFatalError("domain", ex);
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        DiagnosticTrace.Unhandled("task", e.Exception);
        e.SetObserved();
    }

    private static void ShowFatalError(string source, Exception ex)
    {
        DiagnosticTrace.Unhandled(source, ex);
        if (Current is App app && app.Dispatcher.CheckAccess()) app.EndSplash(immediate: true);
        MessageBox.Show(
            UnexpectedErrorText(ex),
            "WinCore Manager",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    internal static string UnexpectedErrorText(Exception ex) =>
        ex is FileNotFoundException or DirectoryNotFoundException or Win32Exception { NativeErrorCode: 2 or 3 }
            ? LocalizationService.Current["Message.RequiredFileUnavailable"]
            : LocalizationService.Current.Format("Message.UnexpectedError", DiagnosticTrace.SafeReason(ex));
}
