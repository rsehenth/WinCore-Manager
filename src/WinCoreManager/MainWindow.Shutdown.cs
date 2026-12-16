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
            Action? stop = null, bool wait = true)
        {
            if (active()) operations.Add(new(id, module, description, behavior, active, stop, wait));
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
            () => updates.IsCheckingInterruption || updates.IsPreparingResume);

        var maintenance = vm.Maintenance;
        var tool = T(maintenance.ActiveToolName);
        Add("maintenance.native", "Message.Maintenance", loc.Format("Shutdown.OpNativeTool", tool), ShutdownBehavior.ObservationOnly,
            () => maintenance.ObservingNativeTool, maintenance.StopNativeObservation);
        Add("maintenance.repair", "Message.Maintenance", loc.Format("Shutdown.OpRepair", tool), ShutdownBehavior.Critical,
            () => maintenance.RunningRepair);
        Add("maintenance.servicing", "Message.Maintenance", loc.Format("Shutdown.OpTool", tool), ShutdownBehavior.Critical,
            () => maintenance.RunningServicingDiagnostic);
        Add("maintenance.tool", "Message.Maintenance", loc.Format("Shutdown.OpTool", tool), ShutdownBehavior.CancelRequest,
            () => maintenance.IsRunning && !maintenance.ObservingNativeTool && !maintenance.RunningRepair && !maintenance.RunningServicingDiagnostic,
            () => Run(maintenance.CancelCommand));

        var uninstallers = vm.Uninstallers;
        Add("uninstaller.run", "Message.Uninstaller", uninstallers.CurrentOperation.Length > 0
                ? T(uninstallers.CurrentOperation) : loc["Shutdown.OpUninstall"],
            ShutdownBehavior.CancelRequest, () => uninstallers.IsUninstalling, () => Run(uninstallers.CancelUninstallCommand));
        Add("uninstaller.inventory", "Message.Uninstaller", loc["Shutdown.OpInventory"], ShutdownBehavior.Query,
            () => uninstallers.IsScanning && !uninstallers.IsUninstalling, () => Run(uninstallers.CancelUninstallCommand));
        Add("windowsapps.remove", "Message.Uninstaller", loc["Shutdown.OpWindowsApps"], ShutdownBehavior.Critical,
            () => vm.WindowsApps?.IsRemoving == true);

        var cleanup = vm.Cleanup;
        Add("cleanup.empty", "Message.Cleanup", loc["Shutdown.OpCleanupEmpty"], ShutdownBehavior.Critical,
            () => cleanup.EmptyCommand.IsRunning || cleanup.EmptyNativeCommand.IsRunning);
        Add("cleanup.analysis", "Message.Cleanup", loc["Shutdown.OpCleanupAnalysis"], ShutdownBehavior.Query,
            () => cleanup.IsAnalyzing && !cleanup.EmptyCommand.IsRunning && !cleanup.EmptyNativeCommand.IsRunning,
            () => Run(cleanup.CancelCommand), wait: false);
        foreach (var space in OwnedWindows.OfType<DiskSpaceWindow>())
            Add("space.analysis", "DiskSpace.Title", loc["Shutdown.OpSpaceAnalysis"], ShutdownBehavior.Query,
                () => space.IsAnalyzing, space.CancelAnalysis, wait: false);

        Add("startup.change", "Message.Startup", loc["Shutdown.OpApply"], ShutdownBehavior.Critical,
            () => vm.Startup.ApplyCommand.IsRunning);
        Add("tweaks.change", "Message.Tweaks", loc["Shutdown.OpApply"], ShutdownBehavior.Critical,
            () => vm.Tweaks.IsChanging);
        Add("privacy.change", "Functional.Privacy", loc["Shutdown.OpApply"], ShutdownBehavior.Critical,
            () => vm.Privacy?.IsChanging == true);
        Add("drivers.backup", "Functional.Drivers", loc["Shutdown.OpDriverBackup"], ShutdownBehavior.Critical,
            () => vm.Drivers?.BackupCommand.IsRunning == true);
        Add("drivers.install", "Functional.Drivers", loc["Shutdown.OpDriverInstall"], ShutdownBehavior.Critical,
            () => vm.Drivers?.InstallCommand.IsRunning == true);
        Add("appcenter.install", "Message.Essentials", loc["Shutdown.OpAppInstall"], ShutdownBehavior.Critical,
            () => vm.Essentials.InstallSelectedAppsCommand.IsRunning);
        Add("settings.advanced", "Message.Settings", loc["Shutdown.OpApply"], ShutdownBehavior.Critical,
            () => vm.Settings.Advanced?.IsBusy == true);
        Add("settings.history", "Message.Settings", loc["Shutdown.OpClearHistory"], ShutdownBehavior.Critical,
            () => vm.Settings.ClearHistoryCommand.IsRunning);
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
        Add("selfupdate.apply", "Shutdown.ModuleSelfUpdate", loc["Shutdown.OpSelfUpdate"], ShutdownBehavior.Critical,
            () => vm.Settings.SelfUpdate.IsApplying);
        Add("process-monitor.action", "ProcessMonitor.Title", loc["ProcessMonitor.ConfirmingAction"], ShutdownBehavior.Critical,
            () => vm.ProcessMonitor.ActionInProgress);

        // A package reservation no module above claims keeps the old guarantee: wait for it.
        if (!operations.Any(op => op.Behavior != ShutdownBehavior.Query))
            Add("unknown", "Shutdown.ModuleApp", loc["Shutdown.OpUnknown"], ShutdownBehavior.Critical,
                () => updates.HasExternalReservation || !LocalWritesIdle(vm));

        return new(operations, ScheduledUninstallName(vm), updates.CanCloseWithoutWaiting);
    }

    // The scheduled uninstall (S1) is not an operation: it has not started and is discarded on close.
    private static string? ScheduledUninstallName(MainViewModel vm) => vm.Uninstallers.ScheduledUninstallName;

    private async Task<bool> AskAndCloseAsync(bool offerBackground)
    {
        var plan = CollectShutdownPlan();
        var settings = (DataContext as MainViewModel)?.Settings;
        var askAboutBackground = offerBackground && (plan.OffersCloseWithoutWaiting || plan.HasCritical || settings?.AskBeforeClosing != false);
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
        if (action == ShutdownPlan.RunInBackground) return offerBackground && TryRunInBackground();
        if (action is null or ShutdownPlan.Keep) return false;
        var live = CollectShutdownPlan();
        if (!live.Actions.Contains(action)) return false;
        if (alwaysClose && settings is not null) settings.AskBeforeClosing = false;
        await WindDownAsync(live, action, generation);
        return true;
    }

    private async Task WindDownAsync(ShutdownPlan plan, string action, int generation)
    {
        ShutdownAccepted?.Invoke();
        ShutdownPending = true;
        try
        {
            if (action == ShutdownPlan.CloseWithoutWaiting && DataContext is MainViewModel vm) _ = vm.Updates.DetachForClose();
            foreach (var operation in plan.Operations) operation.Stop?.Invoke();
            // Bounded to this wind-down: it ends when the operations it asked to stop are gone.
            while (generation == _closeGeneration &&
                   plan.Operations.Any(operation => operation.Wait && operation.IsActive()))
                await Task.Delay(200);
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
            });
    }
}
