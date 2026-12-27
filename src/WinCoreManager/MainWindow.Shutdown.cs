using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager.Services.Network.Dns;
using WinCoreManager.Localization;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager;

public partial class MainWindow
{
    /// <summary>Test seam for the close dialog: receives the live plan and returns the chosen action key.</summary>
    internal Func<ShutdownPlan, string?>? ChooseCloseAction { get; set; }
    /// <summary>Raised once the person accepts closing, before any operation is asked to stop.</summary>
    internal event Action? ShutdownAccepted;
    private int _closeGeneration;
    internal TimeSpan ClosingSafelyGracePeriod { get; set; } = TimeSpan.FromSeconds(8);
    private bool _closingSafelyAllowBackground;
    private volatile bool _shutdownPending;
    internal bool ShutdownPending
    {
        get => _shutdownPending;
        private set => _shutdownPending = value;
    }

    internal ShutdownPlan CollectShutdownPlan()
    {
        if (DataContext is not MainViewModel vm) return new([]);
        var loc = LocalizationService.Current;
        string T(string source) => PresentationText.Translate(source, loc.Culture);
        var operations = new List<ShutdownOperation>();
        void Add(string id, string module, string description, ShutdownBehavior behavior, Func<bool> active,
            Action? stop = null, bool wait = true, string? criticalReason = null)
        {
            if (active()) operations.Add(new(id, module, description, behavior, active, stop, wait, criticalReason));
        }
        static void Run(System.Windows.Input.ICommand command)
        {
            if (command.CanExecute(null)) command.Execute(null);
        }

        var updates = vm.Updates;
        Add("updates.queue", "Message.Updates", updates.CurrentOperation.Length > 0
                ? loc.Format("Shutdown.OpUpdateItem", T(updates.CurrentOperation)) : loc["Shutdown.OpUpdateQueue"],
            ShutdownBehavior.CancelRequest, () => updates.IsUpdating, () => Run(updates.CancelUpdateCommand));
        Add("updates.search", "Message.Updates", loc["Shutdown.OpUpdateSearch"], ShutdownBehavior.Query,
            () => updates.IsScanning, () => Run(updates.CancelUpdateCommand));
        Add("updates.recovery", "Message.Updates", loc["Shutdown.OpRecovery"], ShutdownBehavior.Critical,
            () => updates.IsCheckingInterruption || updates.IsPreparingResume,
            criticalReason: loc["Shutdown.CriticalReason.UpdatesRecovery"]);

        var maintenance = vm.Maintenance;
        var tool = T(maintenance.ActiveToolName);
        Add("maintenance.native", "Message.Maintenance", loc.Format("Shutdown.OpNativeTool", tool), ShutdownBehavior.ObservationOnly,
            () => maintenance.ObservingNativeTool, maintenance.StopNativeObservation);
        Add("maintenance.repair", "Message.Maintenance", loc.Format("Shutdown.OpRepair", tool), ShutdownBehavior.Critical,
            () => maintenance.RunningRepair,
            criticalReason: loc["Shutdown.CriticalReason.MaintenanceRepair"]);
        // Read-only SFC/DISM checks are cooperatively cancellable without leaving the servicing stack inconsistent.
        Add("maintenance.servicing", "Message.Maintenance", loc.Format("Shutdown.OpTool", tool), ShutdownBehavior.CancelRequest,
            () => maintenance.RunningServicingDiagnostic, () => Run(maintenance.CancelCommand));
        Add("maintenance.tool", "Message.Maintenance", loc.Format("Shutdown.OpTool", tool), ShutdownBehavior.CancelRequest,
            () => maintenance.IsRunning && !maintenance.ObservingNativeTool && !maintenance.RunningRepair && !maintenance.RunningServicingDiagnostic,
            () => Run(maintenance.CancelCommand));
        Add("maintenance.explorer", "Message.Maintenance", loc["Maintenance.Native.Explorer.Title"], ShutdownBehavior.Critical,
            () => maintenance.IsRestartingExplorer,
            criticalReason: loc["Shutdown.CriticalReason.SystemTransaction"]);
        Add("maintenance.advanced-startup", "Message.Maintenance", loc["Maintenance.Native.AdvancedStartup.Title"], ShutdownBehavior.Critical,
            () => maintenance.IsAdvancedStartupPending,
            criticalReason: loc["Shutdown.CriticalReason.SystemTransaction"]);

        Add("fixmypc.analysis", "FixMyPc.Title", loc["Shutdown.OpFixMyPcAnalysis"], ShutdownBehavior.Query,
            () => vm.FixMyPc?.IsAnalyzing == true, () => vm.FixMyPc?.Cancel());
        Add("fixmypc.repair", "FixMyPc.Title", loc["Shutdown.OpFixMyPcRun"], ShutdownBehavior.Critical,
            () => vm.FixMyPc?.IsRepairing == true, () => vm.FixMyPc?.Cancel(),
            criticalReason: loc["Shutdown.CriticalReason.MaintenanceRepair"]);
        // Closing leaves out the steps that did not start and waits for the one in progress.
        Add("fixmypc.run", "FixMyPc.Title", loc["Shutdown.OpFixMyPcRun"], ShutdownBehavior.Cancellable,
            () => vm.FixMyPc is { IsRunning: true, IsRepairing: false }, () => vm.FixMyPc?.Cancel());

        var uninstallers = vm.Uninstallers;
        Add("uninstaller.run", "Message.Uninstaller", uninstallers.CurrentOperation.Length > 0
                ? T(uninstallers.CurrentOperation) : loc["Shutdown.OpUninstall"],
            ShutdownBehavior.CancelRequest, () => uninstallers.IsUninstalling, () => Run(uninstallers.CancelUninstallCommand));
        Add("uninstaller.residue-analysis", "Message.Uninstaller", loc["Shutdown.OpResidueAnalysis"], ShutdownBehavior.Cancellable,
            () => uninstallers.IsAnalyzingPostUninstall && !uninstallers.IsUninstalling, () => Run(uninstallers.CancelUninstallCommand));
        Add("uninstaller.inventory", "Message.Uninstaller", loc["Shutdown.OpInventory"], ShutdownBehavior.Query,
            () => uninstallers.IsScanning && !uninstallers.IsUninstalling && !uninstallers.IsAnalyzingPostUninstall,
            () => Run(uninstallers.CancelUninstallCommand));
        Add("windowsapps.remove", "Message.Uninstaller", loc["Shutdown.OpWindowsApps"], ShutdownBehavior.Critical,
            () => vm.WindowsApps?.IsRemoving == true,
            criticalReason: loc["Shutdown.CriticalReason.WindowsAppsRemove"]);
        Add("gamingboost.change", "GamingBoost.Title", loc["Shutdown.OpGamingBoost"], ShutdownBehavior.Critical,
            () => vm.GamingBoost?.IsChanging == true,
            criticalReason: loc["Shutdown.CriticalReason.SystemTransaction"]);
        // Closing waits for the settings to go back; the game itself stays open.
        Add("gamingboost.session", "GamingBoost.Title", loc["Shutdown.OpGamingSession"], ShutdownBehavior.Cancellable,
            () => vm.GamingBoost?.HasActiveSession == true, () => vm.GamingBoost?.EndSessions());

        var cleanup = vm.Cleanup;
        Add("cleanup.files", "Message.Cleanup", loc["Shutdown.OpCleanupEmpty"], ShutdownBehavior.Cancellable,
            () => cleanup.EmptyCommand.IsRunning, () => Run(cleanup.CancelCommand));
        Add("cleanup.recycle", "Message.Cleanup", loc["Shutdown.OpCleanupRecycle"], ShutdownBehavior.Critical,
            () => cleanup.EmptyNativeCommand.IsRunning,
            criticalReason: loc["Shutdown.CriticalReason.CleanupRecycle"]);
        Add("cleanup.analysis", "Message.Cleanup", loc["Shutdown.OpCleanupAnalysis"], ShutdownBehavior.Query,
            () => cleanup.IsAnalyzing && !cleanup.EmptyCommand.IsRunning && !cleanup.EmptyNativeCommand.IsRunning,
            () => Run(cleanup.CancelCommand), wait: false);
        foreach (var space in OwnedWindows.OfType<DiskSpaceWindow>())
            Add("space.analysis", "DiskSpace.Title", loc["Shutdown.OpSpaceAnalysis"], ShutdownBehavior.Query,
                () => space.IsAnalyzing, space.CancelAnalysis, wait: false);

        Add("startup.change", "Message.Startup", loc["Shutdown.OpApply"], ShutdownBehavior.Critical,
            () => vm.Startup.ApplyCommand.IsRunning,
            criticalReason: loc["Shutdown.CriticalReason.SystemTransaction"]);
        Add("tweaks.change", "Message.Tweaks", loc["Shutdown.OpApply"], ShutdownBehavior.Critical,
            () => vm.Tweaks.IsChanging,
            criticalReason: loc["Shutdown.CriticalReason.SystemTransaction"]);
        Add("privacy.change", "Functional.Privacy", loc["Shutdown.OpApply"], ShutdownBehavior.Critical,
            () => vm.Privacy?.IsChanging == true,
            criticalReason: loc["Shutdown.CriticalReason.SystemTransaction"]);
        Add("appcenter.install", "Message.Essentials",
            vm.Essentials.IsValidatingApps ? loc["Shutdown.OpAppValidate"] : loc["Shutdown.OpAppInstall"],
            vm.Essentials.IsValidatingApps ? ShutdownBehavior.Cancellable : ShutdownBehavior.CancelRequest,
            () => vm.Essentials.InstallSelectedAppsCommand.IsRunning,
            () => Run(vm.Essentials.InstallSelectedAppsCancelCommand));
        Add("appcenter.check", "Message.Essentials", loc["Shutdown.OpAppCenterCheck"], ShutdownBehavior.Query,
            () => vm.Essentials.RefreshAppCenterCommand.IsRunning,
            () => Run(vm.Essentials.RefreshAppCenterCancelCommand), wait: false);
        Add("settings.advanced", "Message.Settings", loc["Shutdown.OpApply"], ShutdownBehavior.Critical,
            () => vm.Settings.Advanced?.IsChanging == true,
            criticalReason: loc["Shutdown.CriticalReason.SystemTransaction"]);
        Add("settings.history", "Message.Settings", loc["Shutdown.OpClearHistory"], ShutdownBehavior.Critical,
            () => vm.Settings.ClearHistoryCommand.IsRunning,
            criticalReason: loc["Shutdown.CriticalReason.HistoryClear"]);
        if (vm.Benchmark is { } benchmark)
            Add("benchmark.run", "Benchmark.Title", loc["Shutdown.OpBenchmark"], ShutdownBehavior.Cancellable,
                () => benchmark.IsBusy, () => Run(benchmark.CancelCommand));
        if (vm.Network is { } network)
            Add("network.scan", "Navigation.NetworkInternet", loc["Shutdown.OpNetworkScan"], ShutdownBehavior.Cancellable,
                () => network.Scanner.IsScanning, () => Run(network.Scanner.CancelCommand));
        if (vm.Network?.DnsBenchmark is { } dnsViewModel)
            Add("network.dns", "Navigation.NetworkInternet", loc["Shutdown.OpDnsBenchmark"], ShutdownBehavior.Cancellable,
                () => dnsViewModel.IsRunning, () => Run(dnsViewModel.CancelCommand));
        else if (App.Services?.GetService<DnsBenchmarkEngine>() is { } dnsBenchmark)
            Add("network.dns", "Navigation.NetworkInternet", loc["Shutdown.OpDnsBenchmark"], ShutdownBehavior.Cancellable,
                () => dnsBenchmark.IsRunning, dnsBenchmark.Cancel);
        if (vm.Network?.Diagnostics is { } diagnostics)
            Add("network.diagnostics", "Navigation.NetworkInternet", loc["Shutdown.OpNetworkDiagnostics"],
                ShutdownBehavior.Cancellable, () => diagnostics.IsRunning, () => Run(diagnostics.CancelCommand));
        Add("selfupdate.apply", "Shutdown.ModuleSelfUpdate", loc["Shutdown.OpSelfUpdate"], ShutdownBehavior.Critical,
            () => vm.Settings.SelfUpdate.IsApplying,
            criticalReason: loc["Shutdown.CriticalReason.SelfUpdate"]);
        Add("process-monitor.action", "ProcessMonitor.Title", loc["ProcessMonitor.ConfirmingAction"], ShutdownBehavior.Critical,
            () => vm.ProcessMonitor.ActionInProgress,
            criticalReason: loc["Shutdown.CriticalReason.ProcessAction"]);

        Add("tools.files.change", "Tools.Title", loc["Shutdown.OpFileChange"], ShutdownBehavior.Critical,
            () => vm.Tools?.Files.IsChanging == true,
            criticalReason: loc["Shutdown.CriticalReason.SystemTransaction"]);
        Add("tools.files.check", "Tools.Title", loc["Shutdown.OpFileCheck"], ShutdownBehavior.Query,
            () => vm.Tools?.Files.IsAnalyzing == true, () => vm.Tools?.Files.Cancel(), wait: false);

        // A package reservation or local write no module above claims keeps the guarantee: wait for it.
        var hasClaimedPackageReservation = operations.Any(op =>
            op.Id is "updates.queue" or "updates.recovery" or "appcenter.install" or "uninstaller.run" or "maintenance.repair" or "windowsapps.remove" or "fixmypc.repair");
        if (!hasClaimedPackageReservation)
            Add("unknown.reservation", "Shutdown.ModuleApp", loc["Shutdown.OpUnknown"], ShutdownBehavior.Critical,
                () => updates.HasExternalReservation,
                criticalReason: loc["Shutdown.CriticalReason.ExternalReservation"]);
        if (!operations.Any(op => op.Behavior != ShutdownBehavior.Query))
            Add("unknown", "Shutdown.ModuleApp", loc["Shutdown.OpUnknown"], ShutdownBehavior.Critical,
                () => !LocalWritesIdle(vm),
                criticalReason: loc["Shutdown.CriticalReason.ExternalReservation"]);
        // After the check above: a schedule never hides an operation that nobody claims.
        if (vm.Tools?.Power is { } power)
            Add(PowerScheduleOperation, "Tools.Title", power.ShutdownText, ShutdownBehavior.Cancellable, () => power.IsActive, power.Cancel);

        return new(operations, ScheduledUninstallName(vm), updates.CanCloseWithoutWaiting);
    }

    private const string PowerScheduleOperation = "power.schedule";

    /// <summary>What a scheduled power action has to wait for. Readings can be lost, and a game session puts its settings back when Windows ends.</summary>
    internal bool PowerActionWouldInterrupt() => CollectShutdownPlan().Operations.Any(operation =>
        operation.Behavior != ShutdownBehavior.Query && operation.Id is not (PowerScheduleOperation or "gamingboost.session"));

    // The scheduled uninstall (S1) is not an operation: it has not started and is discarded on close.
    private static string? ScheduledUninstallName(MainViewModel vm) => vm.Uninstallers.ScheduledUninstallName;

    private async Task<bool> AskAndCloseAsync(bool offerBackground)
    {
        var plan = CollectShutdownPlan();
        var vm = DataContext as MainViewModel;
        var settings = vm?.Settings;
        var askAboutBackground = offerBackground && (plan.RequiresConfirmation || settings?.AskBeforeClosing != false);
        string? action;
        var alwaysClose = false;
        if (askAboutBackground)
        {
            if (ChooseWindowCloseAction is { } chooseWindow) action = chooseWindow(plan);
            else (action, alwaysClose) = ShutdownDialog.AskWindow(this, CollectShutdownPlan, () => CanRunInBackground);
        }
        else action = !plan.RequiresConfirmation ? ShutdownPlan.Close
            : ChooseCloseAction is { } choose ? choose(plan) : ShutdownDialog.Ask(this, CollectShutdownPlan);
        var generation = ++_closeGeneration; // Any answer supersedes an earlier pending close.
        ShutdownPending = false;
        if (action == ShutdownPlan.RunInBackground)
        {
            SetClosingSafelyVisualState(active: false);
            return offerBackground && TryRunInBackground();
        }
        if (action is null or ShutdownPlan.Keep)
        {
            SetClosingSafelyVisualState(active: false);
            return false;
        }
        var live = CollectShutdownPlan();
        if (!live.Actions.Contains(action))
        {
            SetClosingSafelyVisualState(active: false);
            return false;
        }
        if (alwaysClose && settings is not null) settings.AskBeforeClosing = false;
        _closingSafelyAllowBackground = offerBackground;
        await WindDownAsync(live, action, generation);
        return true;
    }

    private void SetClosingSafelyVisualState(bool active)
    {
        if (DataContext is MainViewModel vm)
            vm.IsClosingSafely = active;
        SidebarPanel.IsEnabled = !active;
        MainContentPanel.IsEnabled = !active;
        if (!active)
        {
            (DataContext as MainViewModel)?.Updates.ResumeInterruptionPolling();
            ClosingSafelyStatusText.Text = string.Empty;
            ClosingSafelyStatusText.Visibility = Visibility.Collapsed;
            ClosingSafelyFallbackPanel.Visibility = Visibility.Collapsed;
            ClosingSafelyBackgroundButton.Visibility = Visibility.Collapsed;
            ClosingSafelyDetachButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            ClosingSafelyOverlay.Focus();
        }
    }

    private void OnClosingSafelyReturnClick(object sender, RoutedEventArgs e)
    {
        ++_closeGeneration;
        ShutdownPending = false;
        SetClosingSafelyVisualState(active: false);
    }

    private void OnClosingSafelyBackgroundClick(object sender, RoutedEventArgs e)
    {
        ++_closeGeneration;
        ShutdownPending = false;
        SetClosingSafelyVisualState(active: false);
        _ = TryRunInBackground();
    }

    private void OnClosingSafelyDetachClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
            _ = vm.Updates.DetachForClose();
    }

    private async Task WindDownAsync(ShutdownPlan plan, string action, int generation)
    {
        ShutdownAccepted?.Invoke();
        ShutdownPending = true;
        var vm = DataContext as MainViewModel;
        if (vm is not null) vm.NotificationCenter.IsOpen = false;
        SetClosingSafelyVisualState(active: true);
        var startedAt = DateTime.UtcNow;
        var fallbackShown = false;
        try
        {
            if (action == ShutdownPlan.CloseWithoutWaiting && vm is not null) _ = vm.Updates.DetachForClose();
            foreach (var operation in plan.Operations) operation.Stop?.Invoke();
            // Bounded to this wind-down: it ends when the operations it asked to stop are gone,
            // and exposes safe non-destructive escape options if stopping takes longer than expected.
            while (generation == _closeGeneration)
            {
                var remaining = plan.Operations.Where(operation => operation.Wait && operation.IsActive()).ToArray();
                if (remaining.Length == 0) break;

                var loc = LocalizationService.Current;
                var names = string.Join(", ", remaining.Select(op => op.Description).Distinct());
                ClosingSafelyStatusText.Text = loc.Format("Shutdown.ClosingSafelyWaiting", names);
                ClosingSafelyStatusText.Visibility = Visibility.Visible;

                var canDetach = vm?.Updates.CanCloseWithoutWaiting == true;
                var canBackground = _closingSafelyAllowBackground && _createTray is not null &&
                    !UpdateSessionPending && vm?.Benchmark?.IsBusy != true &&
                    !OwnedWindows.OfType<Window>().Any(w => w.IsVisible && w is not ShutdownDialog);
                if (canDetach || DateTime.UtcNow - startedAt >= ClosingSafelyGracePeriod)
                {
                    ClosingSafelyBackgroundButton.Visibility = canBackground ? Visibility.Visible : Visibility.Collapsed;
                    ClosingSafelyDetachButton.Visibility = canDetach ? Visibility.Visible : Visibility.Collapsed;
                    if (!fallbackShown)
                    {
                        fallbackShown = true;
                        ClosingSafelyFallbackPanel.Visibility = Visibility.Visible;
                        ClosingSafelyReturnButton.Focus();
                    }
                }
                await Task.Delay(200);
            }
        }
        finally
        {
            if (generation == _closeGeneration) ShutdownPending = false;
        }
        // Anything started meanwhile is the person's new work: leave the app open for it.
        if (generation == _closeGeneration)
            await Dispatcher.InvokeAsync(() =>
            {
                if (generation == _closeGeneration && CanCloseNormally && !CollectShutdownPlan().RequiresConfirmation)
                    CloseWithReason(WindowCloseReason.WindDown);
                else if (generation == _closeGeneration)
                    SetClosingSafelyVisualState(active: false);
            });
    }
}
