using System.Windows;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager;

public partial class MainWindow : Window
{
    private static readonly DependencyPropertyKey IsUpdateBannerCompactPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsUpdateBannerCompact), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsUpdateBannerCompactProperty = IsUpdateBannerCompactPropertyKey.DependencyProperty;
    public bool IsUpdateBannerCompact => (bool)GetValue(IsUpdateBannerCompactProperty);

    internal bool CanCloseForUpdate => _shutdownCleanup is null && OperationsIdle && DataContext is MainViewModel viewModel &&
        !viewModel.Updates.PackageChangesBlockedNow;

    private bool OperationsIdle => DataContext is MainViewModel viewModel &&
        OtherOperationsIdle(viewModel) && !viewModel.Updates.IsBusy && !viewModel.Updates.IsCheckingInterruption &&
        !viewModel.Updates.IsPreparingResume;

    private static bool OtherOperationsIdle(MainViewModel viewModel) =>
        !viewModel.Maintenance.IsRunning && !viewModel.Uninstallers.IsRunning &&
        !viewModel.Updates.HasExternalReservation && LocalWritesIdle(viewModel);

    private static bool LocalWritesIdle(MainViewModel viewModel) =>
        !viewModel.Startup.ChangeCommand.IsRunning && !viewModel.Cleanup.EmptyCommand.IsRunning && !viewModel.Cleanup.EmptyNativeCommand.IsRunning &&
        viewModel.Settings.Advanced?.IsBusy != true &&
        !viewModel.Tweaks.IsChanging && viewModel.Tweaks.BackgroundApps?.IsChanging != true && viewModel.Benchmark?.IsBusy != true &&
        !viewModel.Settings.ClearHistoryCommand.IsRunning && !viewModel.Essentials.InstallSelectedAppsCommand.IsRunning &&
        viewModel.Privacy?.IsChanging != true && viewModel.WindowsApps?.IsRemoving != true &&
        viewModel.Drivers?.BackupCommand.IsRunning != true && viewModel.Drivers?.InstallCommand.IsRunning != true;

    internal bool CanCloseNormally => OperationsIdle
        && DataContext is MainViewModel viewModel && !viewModel.Settings.SelfUpdate.IsApplying;

    internal Func<IReadOnlyList<string>, string?>? ChooseUpdateCloseAction { get; set; }
    internal Func<bool>? ConfirmObservationClose { get; set; }
    internal event Action? ShutdownStarted;
    private readonly TaskCompletionSource _windowClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _shutdownCleanup;

    internal Task CloseForUpdateAsync()
    {
        Close();
        return _shutdownCleanup is null ? Task.CompletedTask : _windowClosed.Task;
    }
    private bool _askingAboutClose;
    private bool _restartingAsAdministrator;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.Settings.RequestAdministratorRestart = () => RestartAsAdministratorAsync(viewModel);
        viewModel.Settings.RequestAdministratorRestartFromDashboard = () => RestartAsAdministratorAsync(viewModel, skipConfirmation: true);
        viewModel.Sensors.RequestAdministratorRestart = viewModel.Settings.RequestAdministratorRestart;
        viewModel.Startup.RequestAdministratorRestart = viewModel.Settings.RequestAdministratorRestart;
        viewModel.Maintenance.CancelConfirmHandler ??= (title, message) => Task.FromResult(
            LocalizedDialog.Confirm(this, title, message, "Maintenance.CancelTerminate"));
        var loc = LocalizationService.Current;
        viewModel.Essentials.ConfirmInstallation = packages => LocalizedDialog.Confirm(this, loc["Functional.AppConfirmTitle"],
            loc["Functional.AppConfirm"] + Environment.NewLine + Environment.NewLine +
            string.Join(Environment.NewLine, packages.Select(package => package.Source switch
            {
                CuratedAppInstallation.FeatureSource => $"{package.Name} · {loc["AppHub.MethodFeature"]}",
                CuratedAppInstallation.OfficialSource => $"{package.Name} {package.AvailableVersion} · {loc["AppHub.MethodOfficial"]}",
                _ => $"{package.Name} ({package.Id} · {package.Source})",
            })), "AppHub.Install");
        viewModel.Essentials.AppHub?.UpdateAvailability();
        if (viewModel.Privacy is { } privacy)
        {
            privacy.ConfirmChange = (option, undo) => LocalizedDialog.Confirm(this,
                loc[$"Functional.PrivacyName.{option.Id}"], string.Join(Environment.NewLine + Environment.NewLine,
                    undo ? loc["Functional.PrivacyUndoConfirm"] : loc[$"Functional.PrivacyEffect.{option.Id}"],
                    loc[option.DeviceScope ? "Functional.ScopeDevice" : "Functional.ScopeUser"],
                    loc["Functional.PrivacyVerifyNote"]), undo ? "Common.Undo" : "Functional.ApplyPrivacy");
            privacy.ConfirmServiceChange = (service, target) => LocalizedDialog.Confirm(this,
                $"{loc[$"Privacy.Service.{service.Name}.Name"]} ({service.Name})", string.Join(Environment.NewLine + Environment.NewLine,
                    loc[$"Privacy.ServiceStart.{service.StartMode}"] + " → " +
                        (target is { } mode ? loc[$"Privacy.ServiceStart.{mode}"] : loc["Privacy.Services.RestoreOriginal"]),
                    loc[$"Privacy.Service.{service.Name}.Effect"], loc["Privacy.Services.ConfirmNote"]),
                target is null ? "Common.Undo" : "Privacy.Services.Apply");
            privacy.ConfirmServiceControl = (service, action) => LocalizedDialog.Confirm(this,
                $"{loc[$"Privacy.Service.{service.Name}.Name"]} ({service.Name})", string.Join(Environment.NewLine + Environment.NewLine,
                    loc[$"Privacy.ServiceControlConfirm.{action}"], loc[$"Privacy.Service.{service.Name}.Effect"], loc["Privacy.Services.ControlNote"]),
                $"Privacy.ServiceControl.{action}");
        }
        if (viewModel.Drivers is { } drivers)
        {
            drivers.Presentation.RequestAdministratorRestart = viewModel.Settings.RequestAdministratorRestart;
            drivers.Presentation.RequestAdministratorInstall = selection => RestartAsAdministratorAsync(viewModel, selection);
            drivers.ConfirmBackup = inf => LocalizedDialog.Confirm(this, loc["Drivers.TabBackup"],
                loc["Functional.DriverBackupConfirm"] + Environment.NewLine + Environment.NewLine + string.Join(", ", inf),
                "Drivers.BackupNow");
            drivers.ConfirmInstall = plan => LocalizedDialog.Confirm(this, loc["Drivers.Install"],
                loc.Format("Functional.DriverInstallConfirm", plan.Candidates.Count) + Environment.NewLine + Environment.NewLine +
                string.Join(Environment.NewLine, plan.Candidates.Select(candidate => $"• {candidate.Title}")) +
                (plan.Candidates.Any(candidate => candidate.Optional) ?
                    Environment.NewLine + Environment.NewLine + loc["Drivers.OptionalConsent"] : ""), "Drivers.Install");
        }
        var workArea = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, workArea.Width);
        MinHeight = Math.Min(MinHeight, workArea.Height);
        Width = Math.Min(Width, workArea.Width);
        Height = Math.Min(Height, workArea.Height);

        // Painel e Sensores compartilham a mesma sessão de monitoramento; nas demais telas ela é liberada.
        // O Benchmark mantém a sessão ligada por conta própria (HoldMonitoring) enquanto um teste roda.
        void UpdateSensors() => viewModel.Sensors.SetActive(IsActive && WindowState != WindowState.Minimized
            && (viewModel.CurrentViewModel == viewModel.Sensors || viewModel.CurrentViewModel == viewModel.Dashboard
                || (viewModel.Benchmark is not null && viewModel.CurrentViewModel == viewModel.Benchmark)));
        void OnNavigationChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.CurrentViewModel))
                UpdateSensors();
        }

        viewModel.PropertyChanged += OnNavigationChanged;
        Deactivated += (_, _) => viewModel.Sensors.SetActive(false);
        StateChanged += (_, _) => UpdateSensors();
        Closed += (_, _) =>
        {
            viewModel.PropertyChanged -= OnNavigationChanged;
            _shutdownCleanup ??= StopMonitoringAsync(viewModel);
            _windowClosed.TrySetResult();
        };

        // Em janelas baixas a navegação rola: o destino ativo nunca fica escondido atrás do rodapé.
        // Loaded: no Checked a lista ainda não tem layout quando a seleção vem do código.
        MainNavigationScroll.AddHandler(System.Windows.Controls.Primitives.ToggleButton.CheckedEvent,
            new RoutedEventHandler((_, e) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                new Action(() => ((FrameworkElement)e.OriginalSource).BringIntoView()))));

        // Sidebar acompanha a largura; a arte só aparece quando sobra altura para a navegação inteira.
        SizeChanged += (_, e) =>
        {
            SidebarColumn.Width = new GridLength(e.NewSize.Width < 1000 ? 212 : e.NewSize.Width < 1440 ? 248 : 280);
            SetValue(IsUpdateBannerCompactPropertyKey, e.NewSize.Width < 1080);
            SidebarArt.Visibility = e.NewSize.Height < 940 ? Visibility.Collapsed : Visibility.Visible;
            BrandTagline.Visibility = e.NewSize.Height < 640 ? Visibility.Collapsed : Visibility.Visible;
        };

        SourceInitialized += (_, _) => WindowEffects.Apply(this);
        Activated += (_, _) =>
        {
            UpdateSensors();
            viewModel.Dashboard.Activation.RefreshOnReturn();
            viewModel.Updates.RefreshInterruptionState();
        };
        Closing += async (_, e) =>
        {
            if (_restartingAsAdministrator) { e.Cancel = true; return; }
            if (_shutdownCleanup is { } cleanup)
            {
                e.Cancel = !cleanup.IsCompleted;
                return;
            }
            if (CanCloseNormally)
            {
                ShutdownStarted?.Invoke();
                _shutdownCleanup = StopMonitoringAsync(viewModel);
                if (_shutdownCleanup.IsCompleted) return;
                e.Cancel = true;
                IsEnabled = false;
                await _shutdownCleanup;
                await Dispatcher.InvokeAsync(Close);
                return;
            }
            e.Cancel = true;
            if (_askingAboutClose) return;
            _askingAboutClose = true;
            try
            {
                if (LocalWritesIdle(viewModel) && !viewModel.Updates.IsBusy && !viewModel.Updates.IsCheckingInterruption &&
                    !viewModel.Settings.SelfUpdate.IsApplying &&
                    (viewModel.Maintenance.IsRunning || viewModel.Uninstallers.IsUninstalling))
                {
                    var maintenance = viewModel.Maintenance;
                    var uninstallers = viewModel.Uninstallers;
                    Task?[] pending = [maintenance.RunFullRepairCommand.ExecutionTask,
                        maintenance.RunToolCommand.ExecutionTask, maintenance.OpenNativeToolCommand.ExecutionTask,
                        uninstallers.UninstallSelectedCommand.ExecutionTask];
                    var active = pending.OfType<Task>().Where(task => !task.IsCompleted).ToArray();
                    if (active.Length > 0 && (ConfirmObservationClose?.Invoke() ?? LocalizedDialog.Confirm(this, Title,
                            LocalizationService.Source("Message.CloseAfterObservationWarning"), "Message.CloseAfterObservation")))
                    {
                        if (maintenance.IsRunning && maintenance.CancelCommand.CanExecute(null)) maintenance.CancelCommand.Execute(null);
                        maintenance.StopNativeObservation();
                        if (uninstallers.IsUninstalling && uninstallers.CancelUninstallCommand.CanExecute(null)) uninstallers.CancelUninstallCommand.Execute(null);
                        try { await Task.WhenAll(active); }
                        catch (Exception error) when (error is not OutOfMemoryException)
                        {
                            DiagnosticTrace.Operation("shutdown.observation", error, "an observed operation ended with an error");
                        }
                        if (CanCloseNormally) await Dispatcher.InvokeAsync(Close);
                    }
                    return;
                }

                if (!OtherOperationsIdle(viewModel) || viewModel.Settings.SelfUpdate.IsApplying || !viewModel.Updates.IsUpdating)
                {
                    LocalizedDialog.Inform(this, Title, LocalizationService.Source("Message.WaitForTheOperationBeforeClosing"));
                    return;
                }

                var updates = viewModel.Updates;
                var choices = new List<string>();
                if (updates.CanCancelQueueForClose) choices.Add("UpdateOperation.CancelQueue");
                if (updates.CanForceForClose) choices.Add("UpdateOperation.Force");
                if (updates.CanCloseWithoutWaiting) choices.Add("UpdateOperation.CloseWithoutWaiting");
                var selected = ChooseUpdateCloseAction is { } choose ? choose(choices) :
                    LocalizedDialog.Choose(this, Title, LocalizationService.Source("UpdateOperation.CloseWarning"), "UpdateOperation.KeepWaiting", choices);

                switch (selected)
                {
                    case "UpdateOperation.CancelQueue":
                        updates.CancelUpdateCommand.Execute(null);
                        break;
                    case "UpdateOperation.Force":
                        if (updates.ConfirmForce(this)) updates.CancelUpdateCommand.Execute(null);
                        break;
                    case "UpdateOperation.CloseWithoutWaiting":
                        if (LocalizedDialog.Confirm(this, Title, LocalizationService.Source("UpdateOperation.CloseWithoutWaitingWarning"),
                                "UpdateOperation.CloseWithoutWaiting") && updates.DetachForClose() is { } completion)
                        {
                            await completion;
                            if (CanCloseNormally) await Dispatcher.InvokeAsync(Close);
                        }
                        break;
                }
            }
            finally { _askingAboutClose = false; }
        };
    }

    private static async Task StopMonitoringAsync(MainViewModel viewModel)
    {
        viewModel.Tweaks.StopQueries();
        try
        {
            await Task.WhenAll(viewModel.Benchmark?.ShutdownAsync() ?? Task.CompletedTask,
                viewModel.Sensors.CloseAsync()).WaitAsync(TimeSpan.FromSeconds(15));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("shutdown.monitoring", error, "monitoring shutdown could not complete");
        }
    }

    private async Task RestartAsAdministratorAsync(MainViewModel viewModel, IReadOnlyList<DriverIdentity>? selection = null,
        bool skipConfirmation = false)
    {
        if (_restartingAsAdministrator || viewModel.IsAdministrator) return;
        var loc = LocalizationService.Current;
        bool CanRestart() => CanCloseForUpdate && CanCloseNormally;
        if (!CanRestart())
        {
            LocalizedDialog.Inform(this, loc["Administrator.Required"], loc["Message.WaitForTheOperationBeforeClosing"]);
            return;
        }
        if (!skipConfirmation && selection is null && LocalizedDialog.Choose(this, loc["Administrator.Required"], loc["Administrator.Explanation"],
                "Common.Cancel", ["Administrator.Restart", "Administrator.Continue"]) != "Administrator.Restart") return;

        _restartingAsAdministrator = true;
        IsEnabled = false;
        AdministratorRestartResult result;
        try { result = await AdministratorRestart.RequestAsync(
            selection is null ? viewModel.AdministratorReturnPage : AdministratorPage.Drivers, CanRestart, selection); }
        finally { IsEnabled = true; _restartingAsAdministrator = false; }

        if (result == AdministratorRestartResult.Transferred) Close();
        else if (result == AdministratorRestartResult.Failed)
            LocalizedDialog.Inform(this, loc["Administrator.Required"], loc["Administrator.RestartFailed"]);
    }
}
