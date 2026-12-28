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
using WinCoreManager.Services.FixMyPc;
using WinCoreManager.Services.GamingBoost;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.HardwareDiagnosis;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Scanner;
using WinCoreManager.Services.Network.Dns;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Sounds;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;
    internal static Action<string> SingleInstanceNoticeDialog = text =>
        MessageBox.Show(text, "WinCore Manager", MessageBoxButton.OK, MessageBoxImage.Information);
    private PortableUpdateLease? _portableLease;
    private FileStream? _installedLease;
    private WinCoreInstanceLease? _instanceLease;
    private SingleInstanceChannel.SingleInstanceServer? _activationServer;
    private InitialLanguageWindow? _initialLanguageWindow;
    private MainWindow? _mainWindow;
    private bool _pendingActivation;
    private readonly Action<IServiceCollection>? _configureServices;
    private SplashHost? _splash;
    private Window? _cloaked;
    private volatile bool _shuttingDown;
    private bool _startupReady;
    // A abertura manual também pode terminar numa instância administrativa após transferência validada.
    private bool _startupSoundAllowed;
    private bool _asksInstalledUpdate;
    private CancellationTokenSource? _startupUpdateCancellation;
    private (WinGetComponentMaintenance Maintenance, Task<WinGetComponentOutcome> Run)? _winGetStartup;
    private WinGetComponentProgress _winGetProgress;
    // After the interface is ready. A late answer from GitHub becomes the usual offer inside the window.
    private static readonly TimeSpan UpdateAnswerLimit = TimeSpan.FromSeconds(1);
    private bool CanContinueStartup => !_shuttingDown && !Dispatcher.HasShutdownStarted;
    // F2: set only for the instance the update helper launched; cleared once it confirms or abandons the session.
    private UpdateReadiness.Session? _updateSession;
    private string? _updateJob;
    public App() { }

    internal App(Action<IServiceCollection> configureServices)
    {
        _configureServices = configureServices;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DiagnosticTrace.SetStage("startup.begin");
        // Installed copies restrict DLL search before any mode, including the workers below.
        if (_configureServices is null && SetupInstallation.IsInstalled(AppContext.BaseDirectory))
        {
            try { SetupInstallation.RestrictDllSearch(); }
            catch (System.ComponentModel.Win32Exception ex)
            {
                DiagnosticTrace.Operation("startup.dll-search", ex, "installation unavailable");
                ShutdownApplication(1);
                return;
            }
        }
        if (e.Args.FirstOrDefault() == StandardWinGetWorker.Option)
        {
            ShutdownApplication(StandardWinGetWorker.ServeAsync(e.Args).GetAwaiter().GetResult());
            return;
        }
        if (e.Args.FirstOrDefault() == ElevatedMaintenanceRunner.WorkerOption)
        {
            ShutdownApplication(ElevatedMaintenanceRunner.ServeWorkerAsync(e.Args).GetAwaiter().GetResult());
            return;
        }
        if (e.Args.FirstOrDefault() == ElevatedStartupRunner.WorkerOption)
        {
            ShutdownApplication(ElevatedStartupRunner.ServeWorkerAsync(e.Args).GetAwaiter().GetResult());
            return;
        }
        if (e.Args.FirstOrDefault() == PresentMonSource.WorkerOption)
        {
            ShutdownApplication(PresentMonSource.ServeWorkerAsync(e.Args).GetAwaiter().GetResult());
            return;
        }
        DiagnosticTrace.EnableFromEnvironment();

        if (e.Args is ["--verify-wincore-package", var expectedVersion, .. var contract] && contract.Length <= 1)
        {
            VerifyUpdatedPackage(expectedVersion, contract.FirstOrDefault());
            return;
        }
        if (e.Args is ["--verify-wincore-release", var archive, var proof])
        {
            VerifyReleaseArchive(archive, proof);
            return;
        }

        if (e.Args is [SetupInstallation.FinishArgument or SetupInstallation.AdministratorArgument])
        {
            var argument = e.Args[0];
            var saving = argument == SetupInstallation.AdministratorArgument;
            var finish = SetupFinisher.Open(Environment.IsPrivilegedProcess, WindowsSessionCapabilities.IsDesktopAlwaysPrivileged,
                () =>
                {
                    using var child = WindowsSessionCapabilities.LaunchStandardProcess(Environment.ProcessPath!, argument, AppContext.BaseDirectory);
                    // Setup opens the app only after the preference is on disk.
                    if (saving) child.WaitForExit();
                });
            if (finish != SetupFinish.OpenHere)
            {
                // This process can belong to another administrator account: say it without reading or creating a profile.
                if (finish == SetupFinish.OpenFromStart)
                {
                    LocalizationService.Current.Apply(System.Globalization.CultureInfo.CurrentUICulture.Name);
                    SingleInstanceNoticeDialog(LocalizationService.Current[saving ? "Administrator.SetupNotSaved" : "Updater.Installed.OpenFromStart"]);
                }
                ShutdownApplication(finish == SetupFinish.HandedOver ? 0 : 1);
                return;
            }
            if (saving)
            {
                ShutdownApplication(SaveAdministratorChoice() ? 0 : 1);
                return;
            }
        }

        if (_configureServices is null && SetupInstallation.IsInstalled(AppContext.BaseDirectory))
        {
            try
            {
                _installedLease = SetupInstallation.AcquireRunLease(AppContext.BaseDirectory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UpdateException or
                System.ComponentModel.Win32Exception)
            {
                DiagnosticTrace.Operation("startup.installed-lease", ex, "installation unavailable");
                LocalizationService.Current.Apply(new SettingsService().Settings.Language);
                SingleInstanceNoticeDialog(LocalizationService.Current["Message.Updater.InstalledRecovery"]);
                ShutdownApplication(1);
                return;
            }
        }

        var handoff = AdministratorHandoff.Parse(e.Args);
        var differentAccount = false;
        if (AdministratorHandoff.IsOption(e.Args.FirstOrDefault()) &&
            (handoff is null || !Environment.IsPrivilegedProcess ||
                (handoff.IsStartup && !SingleInstanceChannel.IsCurrentUserInSession(handoff.ParentPid, out differentAccount))))
        {
            // The standard instance only uses this code to stop asking; the SID check above still refuses the handoff.
            ShutdownApplication(differentAccount ? AdministratorHandoff.DifferentAccountExitCode : 1);
            return;
        }
        _startupSoundAllowed = SoundStartupPolicy.IsManualLaunch(e.Args, handoff is { IsStartup: true });
        _asksInstalledUpdate = AsksInstalledUpdateOnSplash(e.Args);
        WinCoreInstanceLease? transition = null;
        if (_configureServices is null)
        {
            var isWindowsStartup = e.Args is [SingleInstanceChannel.WindowsStartupArgument];
            var (acquiredTransition, transitionFailure) = WinCoreInstanceLease.TryAcquireDetailed(
                AppContext.BaseDirectory, transition: true, TimeSpan.FromSeconds(2));
            transition = acquiredTransition;
            if (transition is null)
            {
                var exitCode = HandleSecondaryInstance(isWindowsStartup, transitionFailure, allowReacquire: false);
                ShutdownApplication(exitCode ?? 1);
                return;
            }
            if (handoff is null)
            {
                var instanceFailure = AcquireInstanceDetailed();
                if (instanceFailure != InstanceAcquireFailure.None)
                {
                    transition.Dispose();
                    transition = null;
                    var exitCode = HandleSecondaryInstance(isWindowsStartup, instanceFailure, allowReacquire: true);
                    if (exitCode is { } code)
                    {
                        ShutdownApplication(code);
                        return;
                    }
                }
                else
                {
                    StartActivationServer();
                    transition.Dispose();
                    transition = null;
                }
            }
        }

        try
        {
            await StartInterfaceAsync(e, handoff, transition);
        }
        catch (Exception error) when (_configureServices is null && MainWindow is not { IsVisible: true } &&
            error is not OutOfMemoryException)
        {
            // Sem isto a falha ficaria escondida atrás da splash, com um processo vivo e sem janela.
            ShowFatalError("startup", error);
            ShutdownApplication(1);
        }
        finally
        {
            transition?.Dispose();
        }
    }

    /// <summary>
    /// Administrator Protection elevates into another account, so the per-account preference can never succeed here.
    /// Turn it off for this account and say why once, instead of showing a futile prompt at every manual launch.
    /// </summary>
    internal static void StopAdministratorStartup(SettingsService settings)
    {
        if (AdministratorStartupPreference.CurrentAccountKey() is { } account &&
            settings.Settings.AdministratorStartupAccounts.Remove(account))
        {
            try { settings.Save(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                settings.Settings.AdministratorStartupAccounts.Add(account);
                DiagnosticTrace.Operation("startup.administrator", ex, "preference kept after a different-account elevation");
            }
        }
        SingleInstanceNoticeDialog(LocalizationService.Current[AdministratorProtection.IsEnabled()
            ? "Administrator.ProtectionStartupNotice" : "Administrator.DifferentAccountNotice"]);
    }

    /// <summary>Setup's administrator option, already running as the desktop user: saves the preference of this account and ends.</summary>
    private static bool SaveAdministratorChoice()
    {
        // A running app would write its own copy of the settings over this change.
        using var instance = WinCoreInstanceLease.TryAcquire(AppContext.BaseDirectory, transition: false);
        var settings = new SettingsService();
        LocalizationService.Current.Apply(settings.Settings.Language ?? System.Globalization.CultureInfo.CurrentUICulture.Name);
        var problem = SetupFinisher.EnableAdministratorStartup(settings, settings.IsInstalled && instance is not null,
            WindowsSessionCapabilities.CanElevateThisAccount(), AdministratorStartupPreference.CurrentAccountKey());
        if (problem is not null) SingleInstanceNoticeDialog(LocalizationService.Current[problem]);
        return problem is null;
    }

    private async Task StartInterfaceAsync(StartupEventArgs e, AdministratorHandoff? handoff, WinCoreInstanceLease? transition)
    {
        // O idioma existente também vale para avisos de recuperação anteriores à splash.
        SettingsService? savedSettings = null;
        if (_configureServices is null)
        {
            DiagnosticTrace.SetStage("startup.settings");
            savedSettings = new SettingsService();
            DiagnosticTrace.ConfigureCrashDirectory(Path.Combine(savedSettings.DataDirectory, "Diagnostics"));
            LocalizationService.Current.Apply(savedSettings.Settings.Language);
        }

        DiagnosticTrace.SetStage("startup.portable-lease");
        if (handoff is null && !(e.Args is [UpdateReadiness.Option, var sessionPipe, var sessionJob, _]
                ? JoinUpdateSession(sessionPipe, sessionJob) : AcquirePortableLease()))
        {
            ShutdownApplication(1);
            return;
        }

        if (savedSettings is not null)
        {
            if (AdministratorStartupPreference.ShouldRequest(e.Args, Environment.IsPrivilegedProcess,
                    savedSettings.Settings, AdministratorStartupPreference.CurrentAccountKey()))
            {
                DiagnosticTrace.SetStage("startup.administrator");
                var result = AdministratorProtection.IsEnabled() ? AdministratorRestartResult.DifferentAccount
                    : await AdministratorRestart.RequestAtStartupAsync(() => CanContinueStartup);
                if (!CanContinueStartup) return;
                if (result == AdministratorRestartResult.Transferred)
                {
                    ShutdownApplication();
                    return;
                }
                if (result == AdministratorRestartResult.DifferentAccount) StopAdministratorStartup(savedSettings);
            }

            var theme = ThemeService.Parse(savedSettings.Settings.Theme);
            if (StartupUpdateAllowed(e.Args) && savedSettings.NeedsInitialLanguageSelection)
            {
                DiagnosticTrace.SetStage("startup.language");
                if (!ChooseInitialLanguage(savedSettings, theme))
                {
                    ShutdownApplication();
                    return;
                }
                LocalizationService.Current.Apply(savedSettings.Settings.Language);
            }
            var tagline = LocalizationService.Current["Shell.Tagline"];
            var status = LocalizationService.Current["Splash.Services"];
            var version = GitHubReleases.InstalledVersion.ToString();
            DiagnosticTrace.SetStage("startup.splash");
            _splash = SplashHost.Start(() => new SplashWindow(theme, tagline, version, status)
            {
                CancelStartupUpdate = () => Dispatcher.BeginInvoke(() => _startupUpdateCancellation?.Cancel()),
            }, wait: false);
        }

        DiagnosticTrace.SetStage("startup.services");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        var services = new ServiceCollection();

        services.AddSingleton<ISettingsService>(_ => savedSettings ?? new SettingsService());
        services.AddSingleton<ISoundService>(sp => new SoundService(sp.GetRequiredService<ISettingsService>()));
        services.AddSingleton<Services.Notifications.IOperationNotificationService>(sp =>
            new Services.Notifications.OperationNotificationService(sp.GetRequiredService<ISettingsService>()));
        services.AddSingleton(sp => new ThemeService(sp.GetRequiredService<ISettingsService>(), this));
        services.AddSingleton<IThemeService>(sp => sp.GetRequiredService<ThemeService>());
        services.AddSingleton<IHistoryService, HistoryService>();
        services.AddSingleton(sp => new WinGetInterruptionStore(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinCoreManager"),
            () => WinGetInterruptionStore.ReadWindowsBoot(sp.GetRequiredService<IHardwareWmi>())));
        services.AddSingleton<IWinGetService>(sp => new WinGetService(sp.GetRequiredService<WinGetInterruptionStore>()));
        services.AddSingleton<WinGetPreparer>(sp => sp.GetRequiredService<IWinGetService>() is WinGetService winGet
            ? WinGetPreparer.ForWindows(winGet, sp.GetRequiredService<WinGetInterruptionStore>()) : null!);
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
        services.AddSingleton<IResidueAnalysisService>(sp => new ResidueAnalysisService(
            sp.GetRequiredService<IUninstallRegistryView>(), sp.GetRequiredService<IResidueRegistryReader>(),
            sp.GetRequiredService<ResiduePathRules>(), sp.GetRequiredService<IResidueQuarantineService>(),
            new ResidueIdentitySnapshotStore(Path.Combine(sp.GetRequiredService<ISettingsService>().DataDirectory, "ResidueSnapshots"),
                machineEvidence: SelectiveResidueExecution.MachineEvidence(sp.GetRequiredService<ResiduePathRules>())),
            [sp.GetRequiredService<StartupTaskSource>()]));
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
        services.AddSingleton(sp => new ResidueBackupInventory(
            sp.GetRequiredService<IResidueQuarantineService>(),
            sp.GetRequiredService<ISettingsService>(),
            sp.GetRequiredService<ResiduePathRules>()));
        services.AddSingleton(sp => SelectiveResidueExecution.ForEnvironment(
            sp.GetRequiredService<ISettingsService>(), sp.GetRequiredService<ResiduePathRules>(), sp.GetRequiredService<IHistoryService>()));
        services.AddSingleton<UninstallBatchRunner>();
        services.AddSingleton<UninstallersViewModel>();

        services.AddSingleton<IExternalNavigation, WindowsExternalNavigation>();
        services.AddSingleton<IEssentialNavigation, EssentialNavigation>();
        services.AddSingleton<IStartupConfirmation, WindowsStartupConfirmation>();
        services.AddSingleton<IStartupRegistry, WindowsStartupRegistry>();
        services.AddSingleton<IStartupApprovalStore, WindowsStartupApprovalStore>();
        services.AddSingleton<IElevatedStartupExecutor, ElevatedStartupRunner>();
        services.AddSingleton<IStartupRunRegistry, WindowsStartupRunRegistry>();
        services.AddSingleton(_ => new StartupRunBackups(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinCoreManager", "StartupRunBackups")));
        services.AddSingleton<StartupRunSource>();
        services.AddSingleton<IStartupProductReader, WindowsStartupProductReader>();
        services.AddSingleton<IStartupShortcutReader, WindowsStartupShortcutReader>();
        services.AddSingleton<StartupPolicy>();
        static string FunctionalDirectory(string feature) => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinCoreManager", feature);
        var startupMachineBackupsRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinCoreManager.StartupBackups");
        services.AddSingleton(sp =>
        {
            StartupRunSource MachineRun(StartupSource scope) => new(new WindowsStartupRunRegistry(scope),
                sp.GetRequiredService<IStartupRegistry>(), sp.GetRequiredService<IStartupProductReader>(),
                sp.GetRequiredService<StartupPolicy>(), new StartupRunBackups(Path.Combine(
                    startupMachineBackupsRoot, scope.ToString()), machineScoped: true), scope,
                new StartupRunBackups(Path.Combine(FunctionalDirectory("StartupRunBackups"), scope.ToString())));
            return new MachineStartupSources(MachineRun(StartupSource.MachineRun64), MachineRun(StartupSource.MachineRun32));
        });
        services.AddSingleton(_ => new StartupBackupStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinCoreManager", "StartupBackups")));
        services.AddSingleton(sp => new StartupFolderSource(
            Environment.GetFolderPath(Environment.SpecialFolder.Startup, Environment.SpecialFolderOption.DoNotVerify),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup, Environment.SpecialFolderOption.DoNotVerify),
            sp.GetRequiredService<IStartupRegistry>(), sp.GetRequiredService<IStartupShortcutReader>(),
            sp.GetRequiredService<IStartupProductReader>(), sp.GetRequiredService<StartupPolicy>(),
            sp.GetRequiredService<StartupBackupStore>(), sp.GetRequiredService<IStartupApprovalStore>(),
            new FunctionalStateStore(FunctionalDirectory("StartupFolderApproval")),
            new FunctionalStateStore(Path.Combine(startupMachineBackupsRoot, "CommonFolderApproval"), machineScoped: true)));
        services.AddSingleton<IStartupSource>(sp => sp.GetRequiredService<StartupFolderSource>());
        services.AddSingleton<IStartupSource, StartupRegistrySource>();
        services.AddSingleton(sp => new StartupTaskSource(sp.GetRequiredService<IStartupProductReader>(),
            sp.GetRequiredService<StartupPolicy>(), new FunctionalStateStore(FunctionalDirectory("StartupTaskBackups")),
            new FunctionalStateStore(Path.Combine(startupMachineBackupsRoot, "Tasks"), machineScoped: true)));
        services.AddSingleton<IStartupSource>(sp => sp.GetRequiredService<StartupTaskSource>());
        services.AddSingleton<IStartupSource, StartupStoreTaskSource>();
        services.AddSingleton(sp =>
        {
            var backupRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "WinCoreManager.PrivacyBackups");
            var model = new PrivacyViewModel(new PrivacyService(new WindowsPrivacyPlatform(),
                new FunctionalStateStore(Path.Combine(backupRoot, WindowsSessionCapabilities.CurrentUserSid()), machineScoped: true),
                new FunctionalStateStore(backupRoot, machineScoped: true)), history: sp.GetRequiredService<IHistoryService>(),
                services: new PrivacyServiceInventory(new WindowsServiceInventory(),
                    new FunctionalStateStore(Path.Combine(backupRoot, "Services"), machineScoped: true)),
                sounds: sp.GetRequiredService<ISoundService>())
                .WithControls(new PrivacyControlsService(new WindowsPrivacyControls(sp.GetRequiredService<IOptimizationPlatform>()),
                    sp.GetRequiredService<OptimizationService>(), shareEnvironment: true));
            model.ConfigureSession();
            return model;
        });
        services.AddSingleton(sp => new WindowsAppsViewModel(sp.GetRequiredService<UninstallersViewModel>()));
        services.AddSingleton<IStartupImpactReader, WindowsStartupImpactReader>();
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
        services.AddSingleton<IMenuShowDelayPlatform, WindowsMenuShowDelayPlatform>();
        services.AddSingleton<IMenuShowDelayStore>(_ => new WindowsMenuShowDelayStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinCoreManager", "Tweaks")));
        services.AddSingleton(sp => new MenuShowDelayService(sp.GetRequiredService<IMenuShowDelayPlatform>(),
            sp.GetRequiredService<IMenuShowDelayStore>()));
        services.AddSingleton<IPrintScreenSnippingPlatform>(_ => new WindowsPrintScreenSnippingPlatform());
        services.AddSingleton<IPrintScreenSnippingStore>(_ => new WindowsPrintScreenSnippingStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinCoreManager", "Tweaks")));
        services.AddSingleton(sp => new PrintScreenSnippingService(sp.GetRequiredService<IPrintScreenSnippingPlatform>(),
            sp.GetRequiredService<IPrintScreenSnippingStore>(), sp.GetRequiredService<IHistoryService>()));
        services.AddSingleton<IBackgroundAppsPlatform, WindowsBackgroundAppsPlatform>();
        services.AddSingleton<IBackgroundAppsJournal>(_ => new WindowsBackgroundAppsJournal(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinCoreManager", "BackgroundApps")));
        services.AddSingleton<BackgroundAppsService>();
        services.AddSingleton<BackgroundAppsViewModel>();
        services.AddSingleton<IRestorePointReader, WindowsRestorePointReader>();
        services.AddSingleton<RestorePointService>();
        services.AddSingleton<IOptimizationPlatform, WindowsOptimizationPlatform>();
        services.AddSingleton(sp => new OptimizationService(sp.GetRequiredService<IOptimizationPlatform>(), sessionCaching: true));
        services.AddSingleton<IHibernationPlatform, WindowsHibernationPlatform>();
        services.AddSingleton(sp => new HibernationService(sp.GetRequiredService<IHibernationPlatform>(),
            new FunctionalStateStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "WinCoreManager.TweakBackups"), machineScoped: true), sp.GetRequiredService<IHistoryService>()));
        services.AddSingleton(sp =>
        {
            var model = new TweaksViewModel(sp.GetRequiredService<TweakService>(), sp.GetRequiredService<RestorePointService>(),
                sp.GetRequiredService<IWindowsFeatureConfirmation>(), sp.GetRequiredService<BackgroundAppsViewModel>(),
                sp.GetRequiredService<MenuShowDelayService>(), sp.GetRequiredService<ISoundService>());
            model.AttachOptimization(sp.GetRequiredService<OptimizationService>(), sp.GetRequiredService<HibernationService>());
            model.AttachPrintScreen(sp.GetRequiredService<PrintScreenSnippingService>());
            model.ConfigureSession();
            return model;
        });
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
        services.AddSingleton<ISmbiosReader, WindowsSmbios>();
        services.AddSingleton<IBoardProvider, WindowsBoardProvider>();
        services.AddSingleton<ICpuProvider, WindowsCpuProvider>();
        services.AddSingleton<IGpuProvider, WindowsGpuProvider>();
        services.AddSingleton<IRamProvider, WindowsRamProvider>();
        services.AddSingleton<WindowsStorageProvider>();
        services.AddSingleton<IStorageProvider>(sp => sp.GetRequiredService<WindowsStorageProvider>());
        services.AddSingleton<IDiskHealthProbe, WindowsSmart>();
        services.AddSingleton<DiskHealthService>();
        services.AddSingleton<ThermalSession>();
        services.AddSingleton<DiskHealthViewModel>();
        services.AddSingleton<IComplementaryProvider, WindowsComplementaryProvider>();
        services.AddSingleton<IHardwareInventory, HardwareInventory>();
        services.AddSingleton<IAdvancedSensorEndpoint, WindowsAdvancedSensorEndpoint>();
        services.AddSingleton<IAdvancedSetupProvider, CandidateAdvancedSetupProvider>();
        services.AddSingleton(sp => new AdvancedSensors(new FunctionalStateStore(FunctionalDirectory("AdvancedSensors")),
            sp.GetRequiredService<IAdvancedSensorEndpoint>(), sp.GetRequiredService<IAdvancedSetupProvider>()));
        services.AddSingleton(sp => new AdvancedSensorsViewModel(sp.GetRequiredService<AdvancedSensors>()));
        services.AddSingleton<ISensorProviderFactory, WindowsSensorFactory>();
        services.AddSingleton<ISensorScheduler>(sp =>
        {
            var advanced = sp.GetRequiredService<AdvancedSensors>();
            return new SensorScheduler(sp.GetRequiredService<ISensorProviderFactory>(), TimeProvider.System,
                TimeSpan.FromSeconds(2), () => TimeSpan.FromMilliseconds(advanced.Preference.PollInterval));
        });
        // Nothing runs until someone asks for a diagnosis. The sensors are the ones of the open window, whose session has one reader.
        services.AddSingleton(sp => new HardwareDiagnosisService(sp.GetRequiredService<ICpuProvider>(), sp.GetRequiredService<IGpuProvider>(),
            sp.GetRequiredService<IRamProvider>(), sp.GetRequiredService<IBoardProvider>(), sp.GetRequiredService<DiskHealthService>(),
            sp.GetRequiredService<IHardwareWmi>(), HardwareDiagnosisService.ReadEvents,
            () => new SensorPanelDiagnosis(sp.GetRequiredService<MainViewModel>().Sensors, Current.Dispatcher)));
        services.AddSingleton(sp => new HardwareViewModel(
            sp.GetRequiredService<IHardwareInventory>(),
            sp.GetRequiredService<ISensorScheduler>(),
            sp.GetService<ISettingsService>(),
            sp.GetRequiredService<ThermalSession>(),
            sp.GetRequiredService<ISoundService>())
        {
            WindowsTools = sp.GetRequiredService<IWindowsTools>(),
        });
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
                    AppCenterIcons.CreateOnline(new FunctionalStateStore(Path.Combine(sp.GetRequiredService<ISettingsService>().DataDirectory, "AppIconCache"))),
                    sp.GetRequiredService<IProgramInventoryService>(), sp.GetRequiredService<ISoundService>())
                    {
                        WinGetPreparer = sp.GetService<WinGetPreparer>(),
                        QueueStore = sp.GetService<WinGetInterruptionStore>(),
                    }
                : new EssentialsViewModel(navigation, detection);
        });
        services.AddSingleton(sp => new UpdatesViewModel(sp.GetRequiredService<IWinGetService>(),
            sp.GetRequiredService<IHistoryService>(), sp.GetRequiredService<ISettingsService>(),
            sp.GetRequiredService<WinGetInterruptionStore>(), sp.GetRequiredService<ISoundService>())
            {
                ReviewBatch = UpdatesViewModel.ShowBatchReview,
                OpenWeb = sp.GetRequiredService<IExternalNavigation>().OpenWeb,
                Preparer = sp.GetService<WinGetPreparer>(),
            });
        services.AddSingleton<MaintenanceViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<IWindowsStartupRegistration, WindowsStartupRegistration>();
        services.AddSingleton(sp => new SelfUpdateViewModel(sp.GetRequiredService<ISettingsService>())
        {
            PackageChangeStore = sp.GetRequiredService<WinGetInterruptionStore>(),
        });
        services.AddSingleton(sp => new SettingsViewModel(
            sp.GetRequiredService<ISettingsService>(),
            sp.GetRequiredService<IHistoryService>(),
            sp.GetRequiredService<IWinGetService>(),
            sp.GetService<IThemeService>(),
            sp.GetService<AdvancedSensorsViewModel>(),
            sp.GetRequiredService<SelfUpdateViewModel>(),
            sp.GetRequiredService<IWindowsStartupRegistration>(),
            sp.GetRequiredService<IWindowsTools>()));
        services.AddSingleton(sp => new BenchmarkHistory(
            Path.Combine(sp.GetRequiredService<ISettingsService>().DataDirectory, "benchmarks.json")));
        services.AddSingleton(sp => new BenchmarkViewModel(
            sp.GetRequiredService<BenchmarkHistory>(),
            () => sp.GetRequiredService<IGraphicsAdapters>().Read(CancellationToken.None)
                .Select(adapter => (adapter.Name ?? "", adapter.DedicatedBytes)).ToArray(),
            sounds: sp.GetRequiredService<ISoundService>())
        {
            ReadMemoryInventory = () => sp.GetRequiredService<IRamProvider>().Read(CancellationToken.None),
            ReadStorageInventory = () => sp.GetRequiredService<IStorageProvider>().Read(CancellationToken.None),
        });
        services.AddSingleton<INetworkAdapterProvider, SystemNetworkAdapterProvider>();
        services.AddSingleton<NetworkAdapterCatalogService>();
        services.AddSingleton<NetworkOperationGate>();
        services.AddSingleton<INetworkOperationGate>(sp => sp.GetRequiredService<NetworkOperationGate>());
        services.AddSingleton(_ => new NetworkSocketGate(NetworkScanOptions.MaxSocketOperations));
        services.AddSingleton<INeighborNativeApi, WindowsNeighborNativeApi>();
        services.AddSingleton<INeighborProvider, NeighborTableService>();
        services.AddSingleton<IHostPingProbe, SystemHostPingProbe>();
        services.AddSingleton<ITcpProbe, SystemTcpProbe>();
        services.AddSingleton<ILocalHostnameResolver>(_ => new LocalHostnameResolver());
        services.AddSingleton<INetworkChangeWatcher, SystemNetworkChangeWatcher>();
        services.AddSingleton<DnsCatalog>();
        services.AddSingleton<DnsBenchmarkPlanner>();
        services.AddSingleton<DnsBenchmarkReportStore>();
        services.AddSingleton(sp => new DnsBenchmarkEngine(
            sp.GetRequiredService<INetworkOperationGate>(),
            sp.GetRequiredService<NetworkSocketGate>(),
            new DnsTransportFactory(),
            sp.GetRequiredService<INetworkChangeWatcher>()));
        services.AddSingleton(_ => OuiVendorDatabase.CreateDefault());
        services.AddSingleton(sp => new NetworkDiscoveryService(
            sp.GetRequiredService<INeighborProvider>(),
            sp.GetRequiredService<IHostPingProbe>(),
            sp.GetRequiredService<ITcpProbe>(),
            sp.GetRequiredService<ILocalHostnameResolver>(),
            sp.GetRequiredService<OuiVendorDatabase>(),
            sp.GetRequiredService<NetworkSocketGate>(),
            sp.GetRequiredService<INetworkChangeWatcher>()));
        services.AddSingleton(sp => new NetworkHistoryStore(
            Path.Combine(sp.GetRequiredService<ISettingsService>().DataDirectory, "network-scans.json")));
        services.AddSingleton(sp => new DnsBenchmarkHistoryStore(
            Path.Combine(sp.GetRequiredService<ISettingsService>().DataDirectory, "dns-benchmark-history.json")));
        services.AddSingleton(sp => new NetworkScannerViewModel(
            sp.GetRequiredService<NetworkAdapterCatalogService>(),
            sp.GetRequiredService<NetworkDiscoveryService>(),
            sp.GetRequiredService<INeighborProvider>(),
            sp.GetRequiredService<NetworkOperationGate>(),
            sp.GetRequiredService<NetworkHistoryStore>()));
        services.AddSingleton(sp => new DnsBenchmarkViewModel(
            sp.GetRequiredService<DnsCatalog>(),
            sp.GetRequiredService<DnsBenchmarkPlanner>(),
            sp.GetRequiredService<DnsBenchmarkEngine>(),
            sp.GetRequiredService<NetworkAdapterCatalogService>(),
            sp.GetRequiredService<INetworkOperationGate>(),
            sp.GetRequiredService<DnsBenchmarkHistoryStore>(),
            sp.GetRequiredService<DnsBenchmarkReportStore>()));
        services.AddSingleton<WinCoreManager.Services.Network.Diagnostics.INetworkAdapterDetailProvider,
            WinCoreManager.Services.Network.Diagnostics.SystemNetworkAdapterDetailProvider>();
        services.AddSingleton<WinCoreManager.Services.Network.Diagnostics.IDiagnosticClock>(
            _ => WinCoreManager.Services.Network.Diagnostics.SystemDiagnosticClock.Instance);
        services.AddSingleton<WinCoreManager.Services.Network.Diagnostics.IExternalHttpsProbe,
            WinCoreManager.Services.Network.Diagnostics.SystemExternalHttpsProbe>();
        services.AddSingleton<WinCoreManager.Services.Network.Diagnostics.IDnsResolutionProbe,
            WinCoreManager.Services.Network.Diagnostics.SystemDnsResolutionProbe>();
        services.AddSingleton<WinCoreManager.Services.Network.Diagnostics.ITracerouteProbe,
            WinCoreManager.Services.Network.Diagnostics.SystemTracerouteProbe>();
        services.AddSingleton<WinCoreManager.Services.Network.Diagnostics.ITracerouteTargetResolver,
            WinCoreManager.Services.Network.Diagnostics.SystemTracerouteTargetResolver>();
        services.AddSingleton(sp => new WinCoreManager.Services.Network.Diagnostics.ConnectivityDiagnosticEngine(
            sp.GetRequiredService<INetworkOperationGate>(),
            sp.GetRequiredService<IHostPingProbe>(),
            sp.GetRequiredService<ITcpProbe>(),
            sp.GetRequiredService<WinCoreManager.Services.Network.Diagnostics.IExternalHttpsProbe>(),
            sp.GetRequiredService<WinCoreManager.Services.Network.Diagnostics.IDnsResolutionProbe>(),
            sp.GetRequiredService<INetworkChangeWatcher>(),
            sp.GetRequiredService<NetworkSocketGate>(),
            sp.GetRequiredService<WinCoreManager.Services.Network.Diagnostics.IDiagnosticClock>()));
        services.AddSingleton(sp => new WinCoreManager.Services.Network.Diagnostics.StabilityMonitorEngine(
            sp.GetRequiredService<INetworkOperationGate>(),
            sp.GetRequiredService<IHostPingProbe>(),
            sp.GetRequiredService<INetworkChangeWatcher>(),
            sp.GetRequiredService<NetworkSocketGate>(),
            sp.GetRequiredService<WinCoreManager.Services.Network.Diagnostics.IDiagnosticClock>()));
        services.AddSingleton(sp => new WinCoreManager.Services.Network.Diagnostics.TracerouteEngine(
            sp.GetRequiredService<INetworkOperationGate>(),
            sp.GetRequiredService<WinCoreManager.Services.Network.Diagnostics.ITracerouteProbe>(),
            sp.GetRequiredService<WinCoreManager.Services.Network.Diagnostics.ITracerouteTargetResolver>(),
            sp.GetRequiredService<WinCoreManager.Services.Network.Diagnostics.IDiagnosticClock>()));
        services.AddSingleton(sp => new WinCoreManager.Services.Network.Diagnostics.NetworkDiagnosticHistoryStore(
            Path.Combine(sp.GetRequiredService<ISettingsService>().DataDirectory, "network-diagnostics-history.json")));
        services.AddSingleton(sp => new NetworkDiagnosticViewModel(
            sp.GetRequiredService<NetworkAdapterCatalogService>(),
            sp.GetRequiredService<WinCoreManager.Services.Network.Diagnostics.INetworkAdapterDetailProvider>(),
            sp.GetRequiredService<WinCoreManager.Services.Network.Diagnostics.ConnectivityDiagnosticEngine>(),
            sp.GetRequiredService<WinCoreManager.Services.Network.Diagnostics.StabilityMonitorEngine>(),
            sp.GetRequiredService<WinCoreManager.Services.Network.Diagnostics.TracerouteEngine>(),
            sp.GetRequiredService<WinCoreManager.Services.Network.Diagnostics.NetworkDiagnosticHistoryStore>(),
            sp.GetRequiredService<INetworkOperationGate>()));
        services.AddSingleton(sp => new NetworkViewModel(
            sp.GetRequiredService<NetworkScannerViewModel>(),
            sp.GetRequiredService<DnsBenchmarkViewModel>(),
            sp.GetRequiredService<NetworkDiagnosticViewModel>()));
        services.AddSingleton(sp => new GamingBoostViewModel(sp.GetRequiredService<ISettingsService>(),
            sp.GetRequiredService<IHistoryService>(), sp.GetRequiredService<IExternalNavigation>()));
        // The page asks for the assistant on the first analysis, because the assistant needs the locks of the other pages.
        services.AddSingleton(sp => new FixMyPcViewModel(sp.GetRequiredService<FixMyPcEngine>, new FixMyPcHistoryStore(
            Path.Combine(sp.GetRequiredService<ISettingsService>().DataDirectory, "fixmypc-history.json"))));
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<MainViewModel>(sp).Attach(sp.GetRequiredService<FixMyPcViewModel>()).Attach(sp.GetRequiredService<ToolsViewModel>()));
        services.AddSingleton<Services.Tools.IPowerSystem, Services.Tools.WindowsPowerSystem>();
        services.AddSingleton(sp => new ToolsViewModel(new(() => new(ResiduePathRules.ForEnvironment(sp.GetRequiredService<ISettingsService>().DataDirectory)),
            sp.GetRequiredService<IHistoryService>()), new(sp.GetRequiredService<Services.Tools.IPowerSystem>(), sp.GetRequiredService<IHistoryService>())));
        // Built only when the assistant is opened. Every source and every action is a service registered above.
        services.AddSingleton(sp => sp.GetRequiredService<MainViewModel>().Attach(new FixMyPcEngine(new()
        {
            Hardware = sp.GetRequiredService<HardwareDiagnosisService>().RunAsync,
            Cleanup = (categories, budget, token) => sp.GetRequiredService<CleanupService>().ReadAsync(token, null, only: categories, budget: budget),
            Startup = sp.GetRequiredService<IStartupInventory>().LoadAsync,
            WinGet = sp.GetRequiredService<IWinGetService>(),
            UpdateHistory = () => sp.GetRequiredService<IHistoryService>().QueryAsync(new() { Type = Models.HistoryType.Update }),
            Adapters = sp.GetRequiredService<NetworkAdapterCatalogService>().GetAdapters,
            Connectivity = (adapter, token) => sp.GetRequiredService<WinCoreManager.Services.Network.Diagnostics.ConnectivityDiagnosticEngine>().RunAsync(adapter, cancellationToken: token),
            Protections = WindowsProtectionInventory.ReadAsync,
            Privacy = async token => (await new PrivacyControlsService(new WindowsPrivacyControls(sp.GetRequiredService<IOptimizationPlatform>()),
                sp.GetRequiredService<OptimizationService>(), shareEnvironment: true).ReadAsync(token).ConfigureAwait(false)).Readings,
            FolderOptions = sp.GetRequiredService<TweakService>().ReadFolderOptionsAsync,
            RestorePoint = sp.GetRequiredService<RestorePointService>().ReadAsync,
            Processes = new Services.ProcessMonitor.WindowsProcessInventory(),
            Programs = sp.GetRequiredService<IProgramInventoryService>().GetInstalledProgramsAsync,
        }, new(sp.GetRequiredService<MaintenanceService>(), sp.GetRequiredService<CleanupService>(), sp.GetRequiredService<IStartupInventory>(),
            sp.GetRequiredService<IStartupChanges>(), sp.GetRequiredService<TweakService>()))));

        services.AddSingleton<MainWindow>();
        _configureServices?.Invoke(services);

        DiagnosticTrace.SetStage("startup.build-provider");
        Services = services.BuildServiceProvider();
        DiagnosticTrace.SetStage("startup.icon-cache");
        ProgramIconCache.Initialize(Path.Combine(
            Services.GetRequiredService<ISettingsService>().DataDirectory, "IconCache"));
        // Correlação de ícones de inicialização com o inventário de programas instalados.
        WinCoreManager.Services.Uninstaller.ProgramIconService.DefaultInventory =
            Services.GetRequiredService<IProgramInventoryService>();
        LocalizationService.Current.Apply(Services.GetRequiredService<ISettingsService>().Settings.Language);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        var startupChecks = (handoff is null or { IsStartup: true }) && StartupUpdateAllowed(e.Args);
        if (_splash is not null)
        {
            // The splash is still loading its own XAML and images: until it appears, do only the work that needs neither.
            DiagnosticTrace.SetStage("startup.view-models");
            if (startupChecks)
            {
                _startupUpdateCancellation = new();
                Services.GetRequiredService<SelfUpdateViewModel>().BeginStartupCheck();
            }
            Services.GetRequiredService<MainViewModel>();
            // WinGet maintenance can change packages: after a handoff it waits until this process owns the instance.
            if (startupChecks && handoff is null) BeginWinGetMaintenance(_splash, _startupUpdateCancellation!.Token);
            _splash.WaitUntilShown();
        }

        DiagnosticTrace.SetStage("startup.theme");
        _splash?.Report(LocalizationService.Current["Splash.Interface"]);
        WindowEffects.Initialize();
        Services.GetRequiredService<ThemeService>().Initialize();
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;

        DiagnosticTrace.SetStage("startup.main-window");
        var mainWindow = Services.GetRequiredService<MainWindow>();
        mainWindow.UpdateSessionPending = _updateSession is not null;
        _mainWindow = mainWindow;
        MainWindow = mainWindow;
        mainWindow.EnableBackground();
        mainWindow.ShutdownStarted += StopStartup;
        mainWindow.Closed += (_, _) => StopStartup();
        if (handoff is not null)
        {
            if (!AdministratorRestart.Accept(handoff) || !AcquireInstance() || !AcquirePortableLease())
            {
                ShutdownApplication(1);
                return;
            }
            StartActivationServer();
            transition?.Dispose();
            if (startupChecks && _splash is { } splash) BeginWinGetMaintenance(splash, _startupUpdateCancellation!.Token);
            ((MainViewModel)mainWindow.DataContext).OpenAdministratorPage(handoff.Page);
            if (handoff.ResidueSelection is { } residueSelection && handoff.Page == AdministratorPage.ResidueCleanup)
            {
                // Sessão elevada: reabre a análise de resíduos do programa; a janela revalida tudo
                // e só oferece remoção para itens que o próprio pipeline classificar como elegíveis.
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    if (!CanContinueStartup) return;
                    try
                    {
                        var programs = await Services.GetRequiredService<IProgramInventoryService>()
                            .GetInstalledProgramsAsync(CancellationToken.None);
                        if (CanContinueStartup)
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
        DiagnosticTrace.SetStage("startup.show");
        mainWindow.Show();
        var selfUpdate = ((MainViewModel)mainWindow.DataContext).Settings.SelfUpdate;
        var previousVersion = e.Args switch
        {
            ["--updated-from", var version] => version,
            [UpdateReadiness.Option, _, _, var version] => version,
            _ => null,
        };
        var updatedFrom = ParsePreviousVersion(previousVersion);
        if (Services.GetRequiredService<ISettingsService>() is SettingsService { LoadProblem: { } problem })
        {
            EndSplash();
            MessageBox.Show(mainWindow, PresentationText.Translate(problem, LocalizationService.Current.Culture),
                "WinCore Manager", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        DiagnosticTrace.SetStage("startup.dashboard");
        var startupUpdate = startupChecks ? selfUpdate : null;
        _ = Dispatcher.InvokeAsync(() => FinishStartupAsync(startupUpdate, selfUpdate, updatedFrom), DispatcherPriority.Background);
    }

    private bool ChooseInitialLanguage(SettingsService settings, Models.AppTheme theme)
    {
        var previousShutdownMode = ShutdownMode;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            ThemeResources.Install(Resources, theme);
            WindowEffects.Initialize();
            var dialog = new InitialLanguageWindow(settings.TrySaveInitialLanguage,
                System.Globalization.CultureInfo.CurrentUICulture.Name);
            _initialLanguageWindow = dialog;
            try { return dialog.ShowDialog() == true; }
            finally
            {
                _initialLanguageWindow = null;
                if (ReferenceEquals(MainWindow, dialog)) MainWindow = null;
            }
        }
        finally { ShutdownMode = previousShutdownMode; }
    }

    private static UpdateVersion? ParsePreviousVersion(string? previous) =>
        UpdateVersion.TryParse(previous, out var version) && version.CompareTo(GitHubReleases.InstalledVersion) < 0
            ? version : null;

    internal static bool StartupUpdateAllowed(string[] args) => args.FirstOrDefault() is not
        (UpdateReadiness.Option or UpdateReadiness.ResumePreviousOption or "--updated-from" or
            AdministratorHandoff.Option or ElevatedMaintenanceRunner.WorkerOption);

    // A Windows logon launch keeps an installed-edition offer in the Panel; only a manual launch asks on the Splash.
    internal static bool AsksInstalledUpdateOnSplash(string[] args) => args is not [SingleInstanceChannel.WindowsStartupArgument];

    private async Task FinishStartupAsync(SelfUpdateViewModel? startupUpdate, SelfUpdateViewModel selfUpdate, UpdateVersion? updatedFrom)
    {
        if (!CanContinueStartup) return;
        var offerLater = false;
        try
        {
            await InitializeDashboardAsync();
            if (CanContinueStartup && startupUpdate is not null && _cloaked is not null &&
                _splash is { IsAvailable: true } splash)
            {
                using var cancel = _startupUpdateCancellation ??= new();
                if (!splash.IsAvailable) cancel.Cancel();
                try
                {
                    await MaintainWinGetOnStartupAsync(splash, cancel.Token);
                    if (CanContinueStartup && !cancel.IsCancellationRequested && startupUpdate.CheckOnStartup)
                    {
                        if (await startupUpdate.WaitForStartupCheckAsync(splash.ReportUpdate, UpdateAnswerLimit, cancel.Token))
                            await startupUpdate.UpdateOnStartupAsync(splash.ReportUpdate, cancel.Token,
                                _asksInstalledUpdate ? splash.ConfirmInstalledUpdateAsync : null);
                        else offerLater = true;
                    }
                }
                finally { _startupUpdateCancellation = null; }
            }
            else _startupUpdateCancellation?.Cancel();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("startup.dashboard", error, "dashboard initialization failed");
            if (!CanContinueStartup) return;
            if (_updateSession is not null)
            {
                StopStartup();
                ShutdownApplication(1);
                return;
            }
            EndSplash();
            return;
        }
        if (!CanContinueStartup) return;
        _startupReady = true;
        EndSplash();
        if (offerLater) _ = startupUpdate!.UpdateOnStartupAsync(static _ => { }, CancellationToken.None, offerOnly: true);
        // A interface já está pronta; a reprodução é assíncrona e nunca atrasa a abertura.
        if (_startupSoundAllowed && MainWindow is { IsVisible: true })
            Services.GetRequiredService<ISoundService>().PlayStartup();
        if (_updateSession is null)
        {
            StartOptionalSensorCheck();
            OfferOpeningBoard(updatedFrom);
        }
        else ConfirmUpdateSession(selfUpdate, updatedFrom);
    }

    /// <summary>After the window is revealed. A hidden or minimized window keeps the offer until the person brings it back.</summary>
    private void OfferOpeningBoard(UpdateVersion? updatedFrom)
    {
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!CanContinueStartup || MainWindow is not { } window) return;
            if (window is { IsVisible: true, WindowState: not WindowState.Minimized })
            {
                if (Services.GetRequiredService<ISettingsService>() is SettingsService settings)
                    settings.OfferOpeningBoard(GitHubReleases.InstalledVersion, updatedFrom, () => WelcomeBoardWindow.Open(window),
                        () => WhatsNewWindow.Open(window, settings.Settings.UpdatedFromVersion));
            }
            else window.Activated += OfferOnReturn;
        }, DispatcherPriority.ApplicationIdle);

        void OfferOnReturn(object? sender, EventArgs e)
        {
            ((Window)sender!).Activated -= OfferOnReturn;
            OfferOpeningBoard(updatedFrom);
        }
    }

    private void BeginWinGetMaintenance(SplashHost splash, CancellationToken token)
    {
        if (_winGetStartup is not null || Services.GetRequiredService<IWinGetService>() is not WinGetService winGet) return;
        var maintenance = WinGetComponentMaintenance.ForWindows(winGet, Services.GetRequiredService<WinGetInterruptionStore>());
        _winGetStartup = (maintenance, Task.Run(() => maintenance.RunAsync(step =>
        {
            _winGetProgress = step;
            splash.ReportComponents(step);
        }, token)));
    }

    private async Task MaintainWinGetOnStartupAsync(SplashHost splash, CancellationToken token)
    {
        BeginWinGetMaintenance(splash, token);
        if (Services.GetRequiredService<IWinGetService>() is not WinGetService winGet || _winGetStartup is not var (maintenance, run)) return;
        DiagnosticTrace.SetStage("startup.winget");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var store = Services.GetRequiredService<WinGetInterruptionStore>();
        // The stages of the window replaced the text of the work that is still running.
        if (!run.IsCompleted) splash.ReportComponents(_winGetProgress);
        try
        {
            var result = await run.WaitAsync(WinGetComponentMaintenance.StartupLimit + TimeSpan.FromSeconds(2), token);
            winGet.ComponentLimitationKey = WinGetComponentMaintenance.LimitationKey(
                result == WinGetComponentOutcome.Deferred ? maintenance.PreviousOutcome : result);
            System.Diagnostics.Trace.TraceInformation("WinGet startup maintenance: {0}, {1} ms", result, watch.ElapsedMilliseconds);
            // An interrupted deployment can outlive the Splash. Keep the portable updater
            // out of this startup and let the package receipt guard manual updates.
            if (store.HasReceipt || result is WinGetComponentOutcome.TimedOut or WinGetComponentOutcome.Interrupted or WinGetComponentOutcome.Busy)
                _startupUpdateCancellation?.Cancel();
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            _startupUpdateCancellation?.Cancel();
            _ = run.ContinueWith(fault => DiagnosticTrace.Operation("startup.winget", fault.Exception!, "maintenance observation ended"),
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            System.Diagnostics.Trace.TraceInformation("WinGet startup maintenance wait ended after {0} ms", watch.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("startup.winget", ex, "maintenance deferred");
        }
        if (CanContinueStartup)
            ((MainViewModel)_mainWindow!.DataContext).Updates.RefreshInterruptionState();
    }

    private void StartOptionalSensorCheck()
    {

        // The optional sensor check can adopt a pre-existing installation and write a preference.
        // Keep that operation out of the splash interval so its close guard cannot strand the window.
        _ = Dispatcher.InvokeAsync(() => CanContinueStartup
            ? Services.GetRequiredService<AdvancedSensorsViewModel>().CheckCommand.ExecuteAsync(null)
            : Task.CompletedTask, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Revela a janela principal assim que a interface está pronta e encerra a splash.</summary>
    private void EndSplash()
    {
        if (!CanContinueStartup || _splash is not { } splash) return;
        _splash = null;
        RevealMainWindow(splash);
        DiagnosticTrace.SetStage("ready");
    }

    private void RevealMainWindow(SplashHost splash)
    {
        if (_cloaked is not { } window)
        {
            splash.Close();
            return;
        }

        try
        {
            if (WindowEffects.SetCloaked(window, false))
            {
                _cloaked = null;
                if (_pendingActivation && window is MainWindow mainWindow)
                {
                    _pendingActivation = false;
                    mainWindow.RestoreFromBackground();
                }
                else
                {
                    _pendingActivation = false;
                    window.Activate();
                }
            }
        }
        finally { splash.Close(); }
    }

    // F2: admits this provisional instance only for the single pending job whose helper serves the session pipe.
    // The helper keeps the portable lease, so no other instance, update or recovery can start meanwhile.
    private bool JoinUpdateSession(string pipeName, string job)
    {
        try
        {
            var root = PortableFileSystem.ResolveRoot(AppContext.BaseDirectory);
            var expectedJob = Path.Combine(root, PortablePackage.WorkDirectory, job);
            if (PortableUpdateCoordinator.FindPending(root, includeRootAncestors: false) is [var pending] &&
                string.Equals(pending, expectedJob, StringComparison.OrdinalIgnoreCase))
            {
                _updateSession = UpdateReadiness.JoinAsync(pipeName, Path.Combine(expectedJob, PortablePackage.Helper), job,
                    GitHubReleases.InstalledVersion, TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
                _updateJob = expectedJob;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or UpdateException or InvalidOperationException)
        {
            DiagnosticTrace.Operation("startup.update-session", e, "provisional start refused");
        }
        // Refused quietly: the helper sees the closed channel, rolls back and reports.
        return _updateSession is not null;
    }

    // Confirms after the main window was revealed, once the dispatcher is idle again; never for a hidden window.
    private void ConfirmUpdateSession(SelfUpdateViewModel selfUpdate, UpdateVersion? updatedFrom)
    {
        if (_updateSession is null) return;
        _ = Dispatcher.InvokeAsync(async () =>
        {
            if (!CanContinueStartup || !_startupReady || _updateSession is not { } session) return;
            bool committed;
            try
            {
                committed = MainWindow is { IsVisible: true, IsLoaded: true } && _cloaked is null &&
                    await session.ConfirmAsync(TimeSpan.FromSeconds(30));
            }
            finally
            {
                if (ReferenceEquals(_updateSession, session)) AbandonUpdateSession();
            }
            if (!CanContinueStartup) return;
            if (!committed && !UpdateCommittedOnDisk())
            {
                // Unconfirmed: the helper is stopping this instance and restoring the previous version.
                ShutdownApplication(1);
                return;
            }
            await AdoptPortableLeaseAsync();
            if (CanContinueStartup && _portableLease is not null && MainWindow is MainWindow window)
            {
                window.UpdateSessionPending = false;
                if (updatedFrom is { } previous) selfUpdate.NotifyUpdatedFrom(previous);
                StartOptionalSensorCheck();
                OfferOpeningBoard(updatedFrom);
            }
        }, DispatcherPriority.ContextIdle);
    }

    private bool UpdateCommittedOnDisk()
    {
        try { return PortableUpdateTransaction.HasMarker(_updateJob!, PortableUpdateTransaction.CompleteFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or UpdateException) { return false; }
    }

    // The helper releases the lease right after acknowledging; take it over before an update or recovery can.
    private async Task AdoptPortableLeaseAsync()
    {
        for (var attempt = 0; attempt < 100 && _portableLease is null && CanContinueStartup; attempt++)
        {
            try { _portableLease = PortableUpdateLease.TryAcquire(PortableFileSystem.ResolveRoot(AppContext.BaseDirectory)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or UpdateException) { break; }
            if (_portableLease is null) await Task.Delay(100);
        }
        if (CanContinueStartup && _portableLease is null && !AcquirePortableLease()) ShutdownApplication(1);
    }

    private void AbandonUpdateSession()
    {
        var session = _updateSession;
        _updateSession = null;
        session?.Dispose();
    }

    private void StopStartup()
    {
        _shuttingDown = true;
        _startupUpdateCancellation?.Cancel();
        _cloaked = null;
        var splash = _splash;
        _splash = null;
        try { AbandonUpdateSession(); }
        finally { splash?.Close(); }
    }

    internal void ShutdownApplication(int exitCode = 0)
    {
        (MainWindow as MainWindow)?.PrepareApplicationShutdown(WindowCloseReason.Application);
        Shutdown(exitCode);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (e.Cancel) return;
        // Windows allows about five seconds here. What does not fit stays in the session file and is offered on the next start.
        Services?.GetService<GamingBoostViewModel>()?.RestoreBeforeWindowsEnds(TimeSpan.FromSeconds(3));
        (MainWindow as MainWindow)?.PrepareApplicationShutdown(WindowCloseReason.WindowsSession);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { StopStartup(); }
        finally
        {
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
            DispatcherUnhandledException -= OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
            TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
            Services?.GetService<WinCoreManager.Services.Notifications.IOperationNotificationService>()?.Dispose();
            Services?.GetService<ISoundService>()?.Dispose();
            Services?.GetService<OptimizationService>()?.Dispose();
            SessionTempCleanup.CleanCurrentSession(Services?.GetService<ISettingsService>()?.DataDirectory);
            try
            {
                if (Services?.GetService<IHistoryService>() is HistoryService history)
                    history.CompletePendingOperations();
            }
            finally
            {
                try { _activationServer?.Dispose(); _activationServer = null; }
                finally
                {
                    try { _portableLease?.Dispose(); }
                    finally
                    {
                        try { _instanceLease?.Dispose(); _installedLease?.Dispose(); }
                        finally { base.OnExit(e); }
                    }
                }
            }
        }
    }

    private bool AcquireInstance() => AcquireInstanceDetailed() == InstanceAcquireFailure.None;

    private bool ReacquireInstance(TimeSpan timeout)
    {
        _instanceLease = WinCoreInstanceLease.TryReacquire(AppContext.BaseDirectory, timeout);
        if (_instanceLease is null) return false;
        StartActivationServer();
        return true;
    }

    private InstanceAcquireFailure AcquireInstanceDetailed()
    {
        var (lease, failure) = WinCoreInstanceLease.TryAcquireDetailed(AppContext.BaseDirectory, transition: false, TimeSpan.Zero);
        _instanceLease = lease;
        return failure;
    }

    private void StartActivationServer()
    {
        if (_activationServer is not null) return;
        var identity = InstanceIdentity.ForCurrentProcess(AppContext.BaseDirectory);
        try
        {
            _activationServer = SingleInstanceChannel.StartServer(
                identity.PipeName,
                () => _ = Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(ActivateExistingInterface)),
                () => _shuttingDown || Dispatcher.HasShutdownStarted || (_mainWindow?.ShutdownPending == true));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("single-instance.pipe", ex, "cannot start activation pipe");
        }
    }

    private void ActivateExistingInterface()
    {
        if (_shuttingDown || Dispatcher.HasShutdownStarted || _mainWindow?.ShutdownPending == true) return;
        if (_initialLanguageWindow is { } languageWindow)
        {
            WindowPlacement.RestoreWindow(languageWindow, WindowState.Normal);
            WindowPlacement.BringToForeground(languageWindow);
            return;
        }
        if (_splash is not null || _cloaked is not null)
        {
            _pendingActivation = true;
            _splash?.BringToForeground();
            return;
        }
        if (MainWindow is MainWindow window)
        {
            window.RestoreFromBackground();
        }
    }

    private int? HandleSecondaryInstance(bool isWindowsStartup, InstanceAcquireFailure failure, bool allowReacquire)
    {
        if (isWindowsStartup)
        {
            DiagnosticTrace.Operation("startup.single-instance",
                new InvalidOperationException("Instance already running."),
                "windows startup launch exited without activating");
            return 0;
        }

        var identity = InstanceIdentity.ForCurrentProcess(AppContext.BaseDirectory);
        var result = ActivationSendResult.TimeoutOrUnavailable;
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromMilliseconds(2500))
        {
            result = SingleInstanceChannel.SendActivationAsync(identity.PipeName, TimeSpan.FromMilliseconds(1000))
                .GetAwaiter().GetResult();
            if (result != ActivationSendResult.TimeoutOrUnavailable) break;
            if (allowReacquire && ReacquireInstance(TimeSpan.Zero)) return null;
            Thread.Sleep(50);
        }

        switch (result)
        {
            case ActivationSendResult.Activated:
                return 0;
            case ActivationSendResult.AccessDenied:
                DiagnosticTrace.Operation("startup.single-instance",
                    new UnauthorizedAccessException("Activation pipe access denied."),
                    "elevated instance running");
                NotifySingleInstance("SingleInstance.ElevatedRunning");
                return 1;
            case ActivationSendResult.ShuttingDown:
                if (allowReacquire && ReacquireInstance(TimeSpan.FromSeconds(2))) return null;
                DiagnosticTrace.Operation("startup.single-instance",
                    new InvalidOperationException("Primary instance is shutting down."),
                    "secondary launch exited during shutdown");
                NotifySingleInstance("SingleInstance.ShuttingDown");
                return 1;
            default:
                if (allowReacquire && ReacquireInstance(TimeSpan.Zero)) return null;
                DiagnosticTrace.Operation("startup.single-instance",
                    new TimeoutException("Existing instance activation did not complete."),
                    "secondary launch exited without duplicating");
                if (failure == InstanceAcquireFailure.AccessDenied)
                    NotifySingleInstance("SingleInstance.ElevatedRunning");
                return 1;
        }
    }

    private static void NotifySingleInstance(string resourceKey)
    {
        try
        {
            var settings = new SettingsService();
            LocalizationService.Current.Apply(settings.Settings.Language);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        SingleInstanceNoticeDialog(LocalizationService.Current[resourceKey]);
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
        if (_installedLease is not null) return true;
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
        EndSplash();
        // S4: direct the user to the local recoverer only when its signed declaration verifies.
        var message = !needsRecovery ? "Updater.PackageBusy"
            : RecoveryDeclaration.IsTrusted(root, ReleaseTrust.PublisherPublicKey) || ReleaseTrust.PublisherPublicKey is null
                ? "Updater.RecoveryBlocked" : "Updater.RecoveryUntrusted";
        MessageBox.Show(LocalizationService.Current[message],
            "WinCore Manager", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private void VerifyUpdatedPackage(string expectedVersion, string? dataContract)
    {
        try
        {
            // F2: the updating helper states its data contract; another one would migrate data a rollback cannot read.
            if (!UpdateVersion.TryParse(expectedVersion, out var expected) ||
                GitHubReleases.InstalledVersion.CompareTo(expected) != 0 ||
                (dataContract is not null && dataContract != PortableUpdateTransaction.DataContract.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            {
                ShutdownApplication(2);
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
            if (LocalizationService.Resources.GetResourceSet(culture, true, false) is null ||
                LocalizationService.Resources.GetResourceSet(
                    System.Globalization.CultureInfo.GetCultureInfo("es"), true, false) is null)
            {
                ShutdownApplication(2);
                return;
            }

            var themes = new ThemeService(new SettingsService(), this);
            themes.Apply(Models.AppTheme.Light);
            themes.Apply(Models.AppTheme.Dark);
            ShutdownApplication();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or UpdateException or
            InvalidDataException or InvalidOperationException or BadImageFormatException or FormatException)
        {
            ShutdownApplication(2);
        }
    }

    private void VerifyReleaseArchive(string archive, string proof)
    {
        var preview = Path.Combine(Path.GetTempPath(), "wincore-release-verify-" + Guid.NewGuid().ToString("N"));
        try
        {
            // S3: keep the verified archive open (read sharing only) while Extract reopens it, so
            // the bytes extracted are the bytes this signature check authenticated. This mirrors
            // the protection the update helper already applies to the same archive.
            using (var input = File.OpenRead(archive))
            using (var signature = File.OpenRead(proof))
            {
                ReleaseTrust.Verify(input, signature, ReleaseTrust.PublisherPublicKey);
                PortablePackage.Extract(archive, preview, CancellationToken.None);
                PortablePackage.ReadSignedManifest(preview, ReleaseTrust.PublisherPublicKey!);
                PortablePackage.VerifyLayout(preview, GitHubReleases.InstalledVersion);
                input.Position = 0;
                using var release = new System.IO.Compression.ZipArchive(input, System.IO.Compression.ZipArchiveMode.Read, leaveOpen: true);
                RecoveryDeclaration.VerifyArchive(release, ReleaseTrust.PublisherPublicKey!);
            }
            ShutdownApplication();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UpdateException or
            ArgumentException or InvalidDataException)
        {
            ShutdownApplication(2);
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
        if (!CanContinueStartup) return;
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
        // A failure that keeps recurring would reopen the dialog forever; close after the user has seen it once.
        if (ShowFatalError("dispatcher", e.Exception)) ShutdownApplication(1);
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

    internal static Action<string> FatalDialog = text =>
        MessageBox.Show(text, "WinCore Manager", MessageBoxButton.OK, MessageBoxImage.Error);

    [ThreadStatic] private static bool t_fatalDialogOpen;
    [ThreadStatic] private static bool t_fatalErrorRepeated;

    /// <summary>Shows the error once; returns true when the failure kept recurring while the dialog was open.</summary>
    internal static bool ShowFatalError(string source, Exception ex)
    {
        DiagnosticTrace.Unhandled(source, ex);
        // DFC-01: the dialog's modal loop re-runs a failed layout pass; nesting a dialog per failure overflowed the stack.
        if (t_fatalDialogOpen)
        {
            t_fatalErrorRepeated = true;
            return false;
        }
        if (Current is App app && app.Dispatcher.CheckAccess())
        {
            // F2: a failed provisional start must never confirm the update, even if its window is revealed below.
            app.AbandonUpdateSession();
            app.EndSplash();
        }
        t_fatalDialogOpen = true;
        t_fatalErrorRepeated = false;
        try { FatalDialog(UnexpectedErrorText(ex)); }
        finally { t_fatalDialogOpen = false; }
        return t_fatalErrorRepeated;
    }

    internal static string UnexpectedErrorText(Exception ex) =>
        ex is FileNotFoundException or DirectoryNotFoundException or Win32Exception { NativeErrorCode: 2 or 3 }
            ? LocalizationService.Current["Message.RequiredFileUnavailable"]
            : LocalizationService.Current.Format("Message.UnexpectedError", DiagnosticTrace.SafeReason(ex));
}
