using WinCoreManager.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.Notifications;

namespace WinCoreManager.ViewModels;

internal delegate bool TryReserveOperation(PackageChangeKind kind, string target, out PackageChangeReservation? reservation);

public partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    private ViewModelBase? _currentViewModel;

    public IReadOnlyList<NavItem> NavItems { get; private set; }
    public NavItem AboutNavItem { get; }

    public DashboardViewModel Dashboard { get; }
    public UpdatesViewModel Updates { get; }
    public MaintenanceViewModel Maintenance { get; }
    internal WindowsServicingGate ServicingGate { get; } = new();
    public UninstallersViewModel Uninstallers { get; }
    public StartupViewModel Startup { get; }
    public CleanupViewModel Cleanup { get; }
    public TweaksViewModel Tweaks { get; }
    public WindowsSettingsViewModel WindowsSettings { get; }
    public HardwareViewModel Hardware { get; }
    public SensorPanelViewModel Sensors { get; }
    public ProcessMonitorViewModel ProcessMonitor { get; }
    public EssentialsViewModel Essentials { get; }
    public PrivacyViewModel? Privacy { get; }
    public WindowsAppsViewModel? WindowsApps { get; }
    public HistoryViewModel History { get; }
    public BenchmarkViewModel? Benchmark { get; }
    public NetworkViewModel? Network { get; }
    public GamingBoostViewModel? GamingBoost { get; }
    public SettingsViewModel Settings { get; }
    public IOperationNotificationService? Notifications { get; }
    public NotificationCenterViewModel NotificationCenter => Dashboard.NotificationCenter;

    public AboutViewModel About { get; }
    public string AppVersion => About.AppVersion;
    public bool IsDevelopmentBuild => AppVersion.Contains("-dev", StringComparison.OrdinalIgnoreCase);
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDevBuildNotice))]
    private bool _devBuildNoticeDismissed;
    public bool ShowDevBuildNotice => IsDevelopmentBuild && !DevBuildNoticeDismissed;
    public string DevBuildNoticeText => LocalizationService.Current.Format("Shell.DevBuildNotice", AppVersion);

    [RelayCommand]
    private void DismissDevBuildNotice() => DevBuildNoticeDismissed = true;
    public bool IsAdministrator => WindowsSessionCapabilities.IsAdministrator;

    /// <summary>"Continuar no modo padrão" esconde o cartão do Painel até o próximo início do aplicativo.</summary>
    [ObservableProperty]
    private bool _standardModeCardDismissed;

    [RelayCommand]
    private void DismissStandardModeCard() => StandardModeCardDismissed = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotificationNotice))]
    private string _notificationNoticeText = string.Empty;

    public bool HasNotificationNotice => !string.IsNullOrEmpty(NotificationNoticeText);

    [RelayCommand]
    private void DismissNotificationNotice() => NotificationNoticeText = string.Empty;

    [ObservableProperty]
    private bool _isClosingSafely;

    /// <summary>Somente layout: alternar não recria páginas nem ViewModels. A janela observa esta propriedade.</summary>
    [ObservableProperty]
    private bool _isSidebarCollapsed;

    partial void OnIsSidebarCollapsedChanged(bool value) => Settings.SaveSidebarCollapsed(value);

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

    public MainViewModel(
        DashboardViewModel dashboard,
        UpdatesViewModel updates,
        MaintenanceViewModel maintenance,
        UninstallersViewModel uninstallers,
        StartupViewModel startup,
        CleanupViewModel cleanup,
        TweaksViewModel tweaks,
        HardwareViewModel hardware,
        EssentialsViewModel essentials,
        HistoryViewModel history,
        SettingsViewModel settings,
        AboutViewModel about,
        PrivacyViewModel? privacy = null,
        WindowsAppsViewModel? windowsApps = null,
        BenchmarkViewModel? benchmark = null,
        NetworkViewModel? network = null,
        IOperationNotificationService? notifications = null,
        GamingBoostViewModel? gamingBoost = null)
    {
        Dashboard = dashboard;
        Updates = updates;
        Maintenance = maintenance;
        Uninstallers = uninstallers;
        Startup = startup;
        Cleanup = cleanup;
        Tweaks = tweaks;
        WindowsSettings = new(tweaks, privacy);
        Hardware = hardware;
        Sensors = hardware.CreateSensorPanel();
        Essentials = essentials;
        Privacy = privacy;
        WindowsApps = windowsApps;
        History = history;
        ProcessMonitor = new(Sensors, history.Storage);
        // Same cached inventory name the widget uses; nothing is queried for it.
        ProcessMonitor.InventoryCpuName = () => hardware.SummaryCards.SelectMany(section => section.Devices)
            .FirstOrDefault(device => device.Kind == HardwareKind.Cpu)?.Name;
        Settings = settings;
        Notifications = notifications;
        Sensors.Advanced = settings.Advanced;
        About = about;
        Network = network;
        GamingBoost = gamingBoost;
        if (gamingBoost is not null) gamingBoost.Performance.Captures.Sensors = new SensorPanelTelemetry(Sensors, System.Windows.Threading.Dispatcher.CurrentDispatcher);

        if (notifications is not null)
        {
            Updates.Notifications = notifications;
            Cleanup.Notifications = notifications;
            Uninstallers.Notifications = notifications;
            Maintenance.Notifications = notifications;
            if (benchmark is not null) benchmark.Notifications = notifications;
            if (network is not null)
            {
                network.Scanner.Notifications = notifications;
                if (network.DnsBenchmark is not null) network.DnsBenchmark.Notifications = notifications;
                if (network.Diagnostics is not null) network.Diagnostics.Notifications = notifications;
            }
            Essentials.Notifications = notifications;
            if (gamingBoost is not null) gamingBoost.Notifications = notifications;
            notifications.OpenNotificationRequested += NavigateToNotification;
            notifications.OpenPanelRequested += OpenNotificationPanel;
        }

        var navigation = new List<NavItem>
        {
            new(LocalizationService.Source("Message.Dashboard"), "Art.dashboard", Dashboard, true, OnNavSelected),
            new(LocalizationService.Source("Message.MyComputer"), "Art.my_computer", Hardware, false, OnNavSelected),
            new(LocalizationService.Source("Message.Updates"), "Art.updates", Updates, false, OnNavSelected),
            new(LocalizationService.Source("Message.Maintenance"), "Art.maintenance", Maintenance, false, OnNavSelected),
            new(LocalizationService.Source("Message.Uninstaller"), "Art.uninstaller", Uninstallers, false, OnNavSelected),
            new(LocalizationService.Source("Message.Startup"), "Art.startup", Startup, false, OnNavSelected),
            new(LocalizationService.Source("Message.Cleanup"), "Art.cleanup", Cleanup, false, OnNavSelected),
            new(LocalizationService.Source("WindowsSettings.Title"), "Art.tweaks", WindowsSettings, false, OnNavSelected),
            new(LocalizationService.Source("UI.Sensors"), "Art.sensors", Sensors, false, OnNavSelected),
            new(LocalizationService.Source("ProcessMonitor.Title"), "Art.performance_settings", ProcessMonitor, false, OnNavSelected),
            new(LocalizationService.Source("Message.Essentials"), "Art.central_apps", Essentials, false, OnNavSelected),
            new(LocalizationService.Source("Message.History"), "Art.history", History, false, OnNavSelected),
            new(LocalizationService.Source("Message.Settings"), "Art.settings_main", Settings, false, OnNavSelected),
        };
        if (benchmark is not null)
        {
            Benchmark = benchmark;
            benchmark.Telemetry = gamingBoost?.Performance.Captures.Sensors ?? new SensorPanelTelemetry(Sensors, System.Windows.Threading.Dispatcher.CurrentDispatcher);
            navigation.Insert(navigation.FindIndex(item => item.ViewModel == ProcessMonitor) + 1,
                new(LocalizationService.Source("Benchmark.Title"), "Art.performance_settings", benchmark, false, OnNavSelected));
        }
        if (gamingBoost is not null)
            navigation.Insert(navigation.FindIndex(item => item.ViewModel == Essentials),
                new(LocalizationService.Source("GamingBoost.Title"), "Art.gaming", gamingBoost, false, OnNavSelected));
        if (network is not null)
            navigation.Insert(navigation.FindIndex(item => item.ViewModel == Essentials),
                new(LocalizationService.Source("Navigation.NetworkInternet"), "Art.network", network, false, OnNavSelected));
        NavItems = navigation;
        AboutNavItem = new(LocalizationService.Source("Message.About"), "Art.about", About, false, OnNavSelected);

        CurrentViewModel = Dashboard;
        _isSidebarCollapsed = settings.SidebarCollapsed;
        Uninstallers.WindowsApps = windowsApps;
        Uninstallers.OpenHistoryRequested = () =>
        {
            History.SelectedType = History.TypeOptions.First(option => option.Value == Models.HistoryType.Uninstall);
            OnNavigateRequested(History);
        };
        History.ResidueRecoveryAvailable = Uninstallers.CanOpenManualResidue;
        Uninstallers.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UninstallersViewModel.CanOpenManualResidue))
                History.ResidueRecoveryAvailable = Uninstallers.CanOpenManualResidue;
        };
        History.ShowResidueSnapshotRequested = async (owner, record) =>
        {
            if (!Uninstallers.CanOpenManualResidue || record.ResidueSnapshotId is not { } id) return;
            var snapshot = await Uninstallers.LoadResidueSnapshotAsync(id);
            if (!Uninstallers.CanOpenManualResidue || !ReferenceEquals(record, History.SelectedRecord)) return;
            if (snapshot is not null && string.Equals(record.Target.Trim(), snapshot.Name, StringComparison.Ordinal))
            {
                string? limitation = null;
                if (Environment.IsPrivilegedProcess && snapshot.Machine &&
                    Views.LocalizedDialog.Confirm(owner, LocalizationService.Source("Uninstaller.Residue.HistoricalReviewTitle"),
                        LocalizationService.Source("Uninstaller.Residue.HistoricalReviewBody"), symbol: "folder+inspect"))
                {
                    var historical = await Uninstallers.ReviewHistoricalMachineAsync(snapshot);
                    if (!Uninstallers.CanOpenManualResidue || !ReferenceEquals(record, History.SelectedRecord)) return;
                    if (historical is not null && (historical.Items.Count + historical.NonEligibleItems.Count > 0 ||
                        historical.Investigation is not null))
                    {
                        Views.ResidueScanWindow.ShowPostUninstall(owner, historical, Uninstallers);
                        return;
                    }
                    limitation = historical?.Limitation ?? Services.Uninstaller.PostUninstallResidues.HistoricalEvidenceMissing;
                }
                else if (!snapshot.Machine &&
                    Views.LocalizedDialog.Confirm(owner, LocalizationService.Source("Uninstaller.Residue.HistoricalReviewTitle"),
                        LocalizationService.Source("Uninstaller.Residue.HistoricalReviewBody"), symbol: "folder+inspect"))
                {
                    var historical = await Uninstallers.ReviewHistoricalUserAsync(snapshot);
                    if (!Uninstallers.CanOpenManualResidue || !ReferenceEquals(record, History.SelectedRecord)) return;
                    if (historical is not null && (historical.Items.Count + historical.NonEligibleItems.Count > 0 ||
                        historical.Investigation is not null))
                    {
                        Views.ResidueScanWindow.ShowPostUninstall(owner, historical, Uninstallers);
                        return;
                    }
                    limitation = historical?.Limitation ?? Services.Uninstaller.PostUninstallResidues.HistoricalEvidenceMissing;
                }
                if (Uninstallers.CanOpenManualResidue && ReferenceEquals(record, History.SelectedRecord))
                    Views.ResidueScanWindow.ShowIdentitySnapshot(owner, snapshot, limitation);
            }
            else
                History.StatusText = LocalizationService.Source("History.ResidueSnapshotUnavailable");
        };
        History.ShowResidueRecoveryRequested = (owner, targetName) =>
        {
            if (Uninstallers.CanOpenManualResidue)
                Views.ResidueScanWindow.ShowSelectiveRecovery(owner, targetName, Uninstallers.TryReservePackageChange);
        };
        History.RecoverResiduesRequested = async (owner, targetName) =>
        {
            if (!Uninstallers.CanOpenManualResidue) return;
            var program = Views.ManualResidueDialog.Show(owner, targetName);
            if (program is null) return;
            if (Environment.IsPrivilegedProcess && (program.InstallLocation.Length > 0 || program.Name.Length > 0) &&
                Views.LocalizedDialog.Confirm(owner, LocalizationService.Source("Uninstaller.Residue.HistoricalReviewTitle"),
                    LocalizationService.Source("Uninstaller.Residue.HistoricalReviewBody"), symbol: "folder+inspect"))
            {
                var historical = await Uninstallers.ReviewHistoricalMachineAsync(program);
                if (!Uninstallers.CanOpenManualResidue) return;
                if (historical is not null && (historical.Items.Count + historical.NonEligibleItems.Count > 0 ||
                    historical.Investigation is not null))
                {
                    Views.ResidueScanWindow.ShowPostUninstall(owner, historical, Uninstallers);
                    return;
                }
                History.StatusText = LocalizationService.Source(historical?.Limitation ??
                    Services.Uninstaller.PostUninstallResidues.HistoricalEvidenceMissing);
            }
            else if (!Environment.IsPrivilegedProcess && program.InstallLocation.Length > 0 &&
                Views.LocalizedDialog.Confirm(owner, LocalizationService.Source("Uninstaller.Residue.HistoricalReviewTitle"),
                    LocalizationService.Source("Uninstaller.Residue.HistoricalReviewBody"), symbol: "folder+inspect"))
            {
                var historical = await Uninstallers.ReviewHistoricalUserAsync(program);
                if (!Uninstallers.CanOpenManualResidue) return;
                if (historical is not null && (historical.Items.Count + historical.NonEligibleItems.Count > 0 ||
                    historical.Investigation is not null))
                {
                    Views.ResidueScanWindow.ShowPostUninstall(owner, historical, Uninstallers);
                    return;
                }
            }
            Views.ResidueScanWindow.Show(owner, program, await Uninstallers.ProgramsForResidueAnalysisAsync());
        };
        if (windowsApps is not null)
            windowsApps.OpenHistory = () =>
            {
                History.SelectedType = History.TypeOptions.First(option => option.Value == Models.HistoryType.Uninstall);
                OnNavigateRequested(History);
            };
        Essentials.AppChangesBlocked = () => Updates.PackageChangesBlockedNow || Maintenance.PackageConflictRunning || Uninstallers.IsUninstalling;
        Uninstallers.PackageChangesBlocked = Maintenance.PackageChangesBlocked = () => Updates.PackageChangesBlockedNow;
        Uninstallers.PendingPackageChangeHint = Maintenance.PendingPackageChangeHint = () => Updates.PendingPackageChangeHint;
        Uninstallers.PackageActivityReason = () => Updates.PackageActivityReason;
        // S1: a scheduled uninstall waits for the queue's real outcome, never for a polled state.
        Uninstallers.UpdateQueueHoldsPackages = () => Updates.QueueIsOnlyPackageBlocker;
        Updates.BatchFinished += Uninstallers.OnUpdateQueueFinished;
        Maintenance.PackageActivityReason = () => Updates.PackageActivityReason ??
            (Uninstallers.IsUninstalling ? LocalizationService.Source("Message.PackageAction.UninstallRunning") : null);
        Essentials.HasPackageRecovery = () => Updates.HasInterruptedUpdate;
        Essentials.OpenAppPackageRecovery = Uninstallers.NavigateToPackageRecovery = () => OnNavigateRequested(Updates);
        Essentials.AttachPackageRecovery(Updates);
        Essentials.TryReservePackageChange = Uninstallers.TryReservePackageChange =
            Maintenance.TryReservePackageChange = Updates.TryReservePackageChange;
        // Operation-level compatibility: SFC/DISM share only the servicing stack with the few app
        // operations that call DISM; everything else coexists.
        Essentials.ServicingGate = Uninstallers.ServicingGate = Maintenance.ServicingGate = ServicingGate;
        Maintenance.UncertainPackageChange = () => Updates.HasInterruptedUpdate;
        Maintenance.TryReserveNativeWindow = Updates.TryReserveNativeWindow;
        Maintenance.SelfUpdateBusy = () => settings.SelfUpdate.IsApplying;
        Maintenance.NativeCriticalBusy = () => Startup.ApplyCommand.IsRunning || Cleanup.EmptyCommand.IsRunning ||
            Cleanup.EmptyNativeCommand.IsRunning || Tweaks.IsChanging ||
            Essentials.InstallSelectedAppsCommand.IsRunning || Privacy?.IsChanging == true || WindowsApps?.IsRemoving == true ||
            Settings.Advanced?.IsBusy == true || Settings.ClearHistoryCommand.IsRunning || Benchmark?.IsBusy == true ||
            GamingBoost?.IsChanging == true || FixMyPc?.IsRunning == true || Tools?.Files.IsChanging == true;
        ServicingGate.Changed += () =>
        {
            Maintenance.NotifyPackageChangeState();
            Essentials.AppHub?.UpdateAvailability();
        };
        Uninstallers.ApplicationBusy = Updates.PackageChangesBlockedNow;
        Maintenance.ApplicationUpdateRunning = Updates.PackageChangesBlockedNow;
        Dashboard.NavigateRequested += OnNavigateRequested;
        Dashboard.Attach(Sensors, Hardware);
        Dashboard.Activation.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(WindowsActivationViewModel.Snapshot) &&
                Dashboard.Activation.Snapshot is { State: not WindowsActivationState.Unknown } snapshot)
                Hardware.PatchActivation(snapshot);
        };
        Dashboard.OpenPageRequested = page => OnNavigateRequested(page switch
        {
            "cleanup" => Cleanup,
            "tweaks" => Tweaks,
            "hardware" => Hardware,
            "sensors" => Sensors,
            "diagnostics" => FixMyPcPage ?? (ViewModelBase)Dashboard,
            _ => Dashboard,
        });
        Maintenance.OpenHistoryRequested = () => OpenHistoryFiltered(Models.HistoryType.Maintenance);
        if (network is not null)
        {
            Maintenance.OpenNetworkDiagnosticsRequested = () =>
            {
                network.SelectedTab = 2;
                OnNavigateRequested(network);
            };
        }
        Maintenance.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MaintenanceViewModel.PackageConflictRunning))
            {
                Updates.MaintenanceRunning = Uninstallers.MaintenanceRunning = Maintenance.PackageConflictRunning;
                Essentials.AppHub?.UpdateAvailability();
            }
            if (args.PropertyName == nameof(MaintenanceViewModel.IsRunning))
            {
                RefreshDashboardIfVisible();
                if (!Maintenance.IsRunning && CurrentViewModel == History) History.Reload();
            }
        };
        Updates.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(UpdatesViewModel.BlocksPackageChanges) or nameof(UpdatesViewModel.PackageActivityReason))
            {
                Maintenance.ApplicationUpdateRunning = Uninstallers.ApplicationBusy = Updates.BlocksPackageChanges;
                Maintenance.NotifyPackageChangeState();
                Uninstallers.NotifyPackageChangeState();
                Essentials.AppHub?.UpdateAvailability();
            }

            if (args.PropertyName is nameof(UpdatesViewModel.PendingPackageChangeHint) or nameof(UpdatesViewModel.BlocksPackageChanges))
            {
                Uninstallers.NotifyPackageChangeState();
                Maintenance.NotifyPackageChangeState();
            }
            if (args.PropertyName == nameof(UpdatesViewModel.IsBusy) && !Updates.IsBusy)
            {
                RefreshDashboardIfVisible();
                if (CurrentViewModel == History) History.Reload();
            }
            if (args.PropertyName == nameof(UpdatesViewModel.IconActivity))
                NavItems.FirstOrDefault(item => ReferenceEquals(item.ViewModel, Updates))?.RefreshUpdateActivity();
        };
        Uninstallers.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(UninstallersViewModel.IsScanning) or nameof(UninstallersViewModel.IsUninstalling))
            {
                Updates.UninstallRunning = Uninstallers.IsUninstalling;
                Maintenance.ApplicationUninstallRunning = Uninstallers.IsUninstalling;
                Essentials.AppHub?.UpdateAvailability();
                RefreshDashboardIfVisible();
                if (args.PropertyName == nameof(UninstallersViewModel.IsUninstalling) &&
                    !Uninstallers.IsUninstalling && CurrentViewModel == History)
                    History.Reload();
            }
        };
    }

    internal void OpenSensors() => OnNavigateRequested(Sensors);

    internal void OpenDiskHealth()
    {
        Maintenance.DiskHealthRequested = true;
        OnNavigateRequested(Maintenance);
    }

    internal AdministratorPage AdministratorReturnPage => CurrentViewModel switch
    {
        DashboardViewModel => AdministratorPage.Dashboard,
        SensorPanelViewModel => AdministratorPage.Sensors,
        StartupViewModel => AdministratorPage.Startup,
        WindowsSettingsViewModel { Section: WindowsSettingsSection.System } => AdministratorPage.Tweaks,
        WindowsSettingsViewModel => AdministratorPage.Privacy,
        MaintenanceViewModel => AdministratorPage.Maintenance,
        UninstallersViewModel => AdministratorPage.Uninstaller,
        _ => AdministratorPage.Settings,
    };

    internal void OpenAdministratorPage(AdministratorPage page) => OnNavigateRequested((page switch
    {
        AdministratorPage.Dashboard => Dashboard,
        AdministratorPage.Sensors => (ViewModelBase?)Sensors,
        AdministratorPage.Startup => Startup,
        AdministratorPage.Privacy => Privacy,
        AdministratorPage.Tweaks => Tweaks,
        AdministratorPage.Maintenance => Maintenance,
        AdministratorPage.Uninstaller => Uninstallers,
        AdministratorPage.ResidueCleanup => Uninstallers,
        _ => Settings,
    }) ?? Settings);

    [RelayCommand]
    private void OpenSettings() => OnNavigateRequested(Settings);

    private bool _clearNoticeOnNavigation = true;
    private bool _preserveCleanupResultOnNavigation;

    internal void NavigateToNotification(OperationNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        NotificationNoticeText = string.Empty;
        var target = notification.Target;
        var resultAvailable = true;

        _clearNoticeOnNavigation = false;
        try
        {
            switch (target.Module)
            {
                case NotificationModule.Updates:
                    OnNavigateRequested(Updates);
                    resultAvailable = target.SubSection switch
                    {
                        "Recovery" => Updates.HasInterruptedUpdate,
                        "Batch" => Updates.HasOperation || Updates.Results.Count > 0,
                        _ => Updates.LastScanTime is not null,
                    };
                    if (!resultAvailable && target.FallbackHistoryType is { } updateHistory)
                    {
                        OpenHistoryFiltered(updateHistory);
                    }
                    break;

                case NotificationModule.Cleanup:
                    _preserveCleanupResultOnNavigation = !string.IsNullOrEmpty(Cleanup.Message) || Cleanup.HasResultDetails;
                    try { OnNavigateRequested(Cleanup); }
                    finally { _preserveCleanupResultOnNavigation = false; }
                    resultAvailable = target.SubSection == "Analysis"
                        ? Cleanup.Categories.Count > 0 || !string.IsNullOrEmpty(Cleanup.Message)
                        : !string.IsNullOrEmpty(Cleanup.Message) || Cleanup.HasResultDetails;
                    if (!resultAvailable && target.FallbackHistoryType is { } cleanupHistory)
                    {
                        OpenHistoryFiltered(cleanupHistory);
                    }
                    break;

                case NotificationModule.Uninstaller:
                    if (string.Equals(target.SubSection, "Quarantine", StringComparison.Ordinal))
                    {
                        OpenHistoryFiltered(target.FallbackHistoryType ?? Models.HistoryType.ResidueCleanup);
                        resultAvailable = true;
                        break;
                    }
                    OnNavigateRequested(Uninstallers);
                    resultAvailable = target.SubSection switch
                    {
                        "Summary" => Uninstallers.FinalSummary is not null,
                        "ResidueReview" => Uninstallers.PostUninstallResults.Count > 0 || Uninstallers.FinalSummary is not null,
                        _ => false,
                    };
                    if (!resultAvailable && target.FallbackHistoryType is { } uninstallHistory)
                    {
                        OpenHistoryFiltered(uninstallHistory);
                    }
                    break;

                case NotificationModule.Maintenance:
                    OnNavigateRequested(Maintenance);
                    resultAvailable = Maintenance.Summary.Diagnostic.Finding != Models.MaintenanceFinding.Empty;
                    if (!resultAvailable && target.FallbackHistoryType is { } maintenanceHistory)
                    {
                        OpenHistoryFiltered(maintenanceHistory);
                    }
                    break;

                case NotificationModule.Benchmark when Benchmark is not null:
                    Benchmark.SelectedTab = target.SubSection switch
                    {
                        "Cpu" => 1,
                        "Gpu" => 2,
                        "Memory" => 3,
                        "Disk" => 4,
                        "Stress" => 5,
                        "History" => 6,
                        _ => 0,
                    };
                    if (!string.IsNullOrEmpty(target.ResultId))
                    {
                        var historyMatch = Benchmark.HistoryRows.FirstOrDefault(r => string.Equals(r.Id, target.ResultId, StringComparison.Ordinal));
                        if (historyMatch is not null)
                            Benchmark.SelectedHistory = historyMatch;
                        else
                            resultAvailable = !string.IsNullOrEmpty(Benchmark.Message) || !string.IsNullOrEmpty(Benchmark.Error) || !string.IsNullOrEmpty(Benchmark.StressVerdict);
                    }
                    OnNavigateRequested(Benchmark);
                    break;

                case NotificationModule.Network when Network is not null:
                    Network.SelectedTab = target.SubSection switch
                    {
                        "Dns" => 1,
                        "Diagnostics" => 2,
                        _ => 0,
                    };
                    resultAvailable = target.SubSection switch
                    {
                        "Dns" => Network.DnsBenchmark?.HasRunDetails == true,
                        "Diagnostics" => Network.Diagnostics?.HasAnyResults == true,
                        _ => Network.Scanner.Rows.Count > 0 || Network.Scanner.EvaluatedCount > 0,
                    };
                    OnNavigateRequested(Network);
                    break;

                case NotificationModule.AppCenter:
                    OnNavigateRequested(Essentials);
                    resultAvailable = target.SubSection switch
                    {
                        "Check" => Essentials.AppCenterChecked || Essentials.AppCenterCheckStage != AppCenterCheckStage.Idle,
                        "Install" => Essentials.LastInstallReport is not null || Essentials.InstallationProgress.Count > 0,
                        _ => true,
                    };
                    if (!resultAvailable && target.FallbackHistoryType is { } appHistory)
                    {
                        OpenHistoryFiltered(appHistory);
                    }
                    break;

                case NotificationModule.GamingBoost when GamingBoost is not null:
                    OnNavigateRequested(GamingBoost);
                    break;

                default:
                    resultAvailable = false;
                    OnNavigateRequested(Dashboard);
                    break;
            }

            if (!resultAvailable)
                NotificationNoticeText = LocalizationService.Current["Notification.Navigation.ExpiredFallback"];
        }
        finally
        {
            _clearNoticeOnNavigation = true;
        }
    }

    internal void OpenNotificationPanel() => NotificationCenter.IsOpen = true;

    private void OpenHistoryFiltered(Models.HistoryType type)
    {
        var option = History.TypeOptions.FirstOrDefault(item => item.Value == type);
        if (option is not null) History.SelectedType = option;
        OnNavigateRequested(History);
    }

    internal void OpenWindowsSettings(WindowsSettingsSection section)
    {
        WindowsSettings.Section = section;
        OnNavigateRequested(WindowsSettings);
    }

    internal void OnNavigateRequested(ViewModelBase target)
    {
        // Links written for the former separate pages open the matching section of the module.
        if (target == Tweaks) { OpenWindowsSettings(WindowsSettingsSection.System); return; }
        if (Privacy is not null && target == Privacy) { OpenWindowsSettings(WindowsSettingsSection.Privacy); return; }
        var item = NavItems.FirstOrDefault(n => n.ViewModel == target);
        if (item is not null)
        {
            item.IsSelected = true;
        }
    }

    private void RefreshDashboardIfVisible()
    {
        if (CurrentViewModel == Dashboard)
        {
            Dashboard.Refresh();
        }
    }

    private void OnNavSelected(NavItem item)
    {
        if (_clearNoticeOnNavigation) NotificationNoticeText = string.Empty;
        if (CurrentViewModel == WindowsSettings && item.ViewModel != WindowsSettings) WindowsSettings.Deactivate();
        if (item.ViewModel == Updates) Updates.RefreshInterruptionState();
        foreach (var other in NavItems.Append(AboutNavItem))
            if (other != item) other.IsSelected = false;
        DiagnosticTrace.SetStage($"view.{item.ViewModel.GetType().Name}");
        CurrentViewModel = item.ViewModel;

        // DashboardPage.Loaded refreshes the dashboard when navigation presents it.
        if (item.ViewModel is HistoryViewModel history)
        {
            history.Reload();
        }
        else if (item.ViewModel is StartupViewModel startup && startup.RefreshCommand.CanExecute(null))
        {
            startup.RefreshCommand.Execute(null);
        }
        else if (item.ViewModel is CleanupViewModel cleanup)
        {
            if (!_preserveCleanupResultOnNavigation)
                cleanup.OpenFromNavigation();
        }
        else if (item.ViewModel is EssentialsViewModel { AppHub: not null } essentials &&
                 essentials.OpenAppCenterCommand.CanExecute(null))
        {
            essentials.OpenAppCenterCommand.Execute(null);
        }
        else if (item.ViewModel is WindowsSettingsViewModel windowsSettings)
        {
            windowsSettings.Activate();
        }
        else if (item.ViewModel is GamingBoostViewModel gamingBoost)
        {
            gamingBoost.Open();
        }
        else if (item.ViewModel is HardwareViewModel hardware)
        {
            if (hardware.Sections.Count == 0 && hardware.RefreshCommand.CanExecute(null))
            {
                hardware.RefreshCommand.Execute(null);
            }
            else
            {
                if (Dashboard.Activation.Snapshot is { State: not WindowsActivationState.Unknown } snapshot)
                    hardware.PatchActivation(snapshot);
                Dashboard.Activation.RefreshIfIdle();
            }
        }
    }
}
