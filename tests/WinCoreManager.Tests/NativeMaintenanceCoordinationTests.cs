using System.Diagnostics;
using System.IO;
using System.Windows.Controls;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class StartupPresentationTests
{
    [Fact]
    public Task NativeWindowBlocksConflictsAndDoesNotInventResults() => WpfTestThread.Run(async () =>
    {
        var history = new FakeHistoryService();
        var main = new ScreenFixture().CreateMain(history: history);
        var vm = main.Maintenance;
        var released = false;
        vm.TryReserveNativeWindow = (out IDisposable? lease) => { lease = new CallbackLease(() => released = true); return true; };
        vm.SelfUpdateBusy = () => false;
        var launches = 0;
        vm.NativeLauncher = new NativeMaintenanceLauncher
        {
            Exists = _ => true,
            Start = _ => { launches++; return Process.GetCurrentProcess(); },
        };
        var running = vm.OpenNativeToolCommand.ExecuteAsync("memory");
        Assert.True(vm.IsRunning);
        Assert.True(vm.PackageConflictRunning);
        Assert.NotNull(main.ServicingGate.Owner);
        Assert.False(vm.OpenNativeToolCommand.CanExecute("memory"));
        Assert.False(vm.RunFullRepairCommand.CanExecute(null));
        Assert.Equal(1, launches);
        Assert.Equal(MaintenanceFinding.Inconclusive, vm.Summary.Diagnostic.Finding);
        vm.StopNativeObservation();
        await running;
        Assert.True(released);
        Assert.Null(main.ServicingGate.Owner);
        Assert.False(vm.IsRunning);
        var record = Assert.Single(history.Records);
        Assert.Equal(HistoryStatus.Interrupted, record.Status);
        Assert.Null(record.ExitCode);
    });

    [Fact]
    public Task NativeWindowRefusesBusyUpdaterAndFailedReservation() => WpfTestThread.Run(async () =>
    {
        var vm = new ScreenFixture().CreateMain().Maintenance;
        var launches = 0;
        vm.NativeLauncher = new NativeMaintenanceLauncher { Exists = _ => true, Start = _ => { launches++; return null; } };
        vm.SelfUpdateBusy = () => true;
        vm.TryReserveNativeWindow = (out IDisposable? lease) => { lease = null; return true; };
        await vm.OpenNativeToolCommand.ExecuteAsync("memory");
        vm.SelfUpdateBusy = () => false;
        vm.TryReserveNativeWindow = (out IDisposable? lease) => { lease = null; return false; };
        await vm.OpenNativeToolCommand.ExecuteAsync("memory");
        Assert.Equal(0, launches);
        Assert.False(vm.IsRunning);
    });

    [Fact]
    public Task NativeWindowRechecksUpdaterAfterAcquiringReservation() => WpfTestThread.Run(async () =>
    {
        var vm = new ScreenFixture().CreateMain().Maintenance;
        var busy = false;
        var released = false;
        var launches = 0;
        vm.SelfUpdateBusy = () => busy;
        vm.TryReserveNativeWindow = (out IDisposable? lease) =>
        {
            busy = true;
            lease = new CallbackLease(() => released = true);
            return true;
        };
        vm.NativeLauncher = new NativeMaintenanceLauncher { Exists = _ => true, Start = _ => { launches++; return null; } };
        await vm.OpenNativeToolCommand.ExecuteAsync("memory");
        Assert.True(released);
        Assert.Equal(0, launches);
    });

    [Fact]
    public Task MemoryRefusesCriticalLocalOperations() => WpfTestThread.Run(async () =>
    {
        var vm = new ScreenFixture().CreateMain().Maintenance;
        var launches = 0;
        vm.NativeCriticalBusy = () => true;
        vm.TryReserveNativeWindow = (out IDisposable? lease) => { lease = null; return true; };
        vm.NativeLauncher = new NativeMaintenanceLauncher { Exists = _ => true, Start = _ => { launches++; return null; } };
        await vm.OpenNativeToolCommand.ExecuteAsync("memory");
        Assert.Equal(0, launches);
    });

    [Fact]
    public Task NativeReservationFailsClosedWithoutReceiptStore() => WpfTestThread.Run(() =>
    {
        var updates = new ScreenFixture().CreateMain().Updates;
        Assert.False(updates.TryReserveNativeWindow(out var lease));
        Assert.Null(lease);
        return Task.CompletedTask;
    });

    [Fact]
    public Task NativeWindowRespectsExistingServicingLease() => WpfTestThread.Run(async () =>
    {
        var main = new ScreenFixture().CreateMain();
        var vm = main.Maintenance;
        var launches = 0;
        vm.NativeLauncher = new NativeMaintenanceLauncher { Exists = _ => true, Start = _ => { launches++; return null; } };
        Assert.True(main.ServicingGate.TryEnter("test", out var lease));
        using (lease) await vm.OpenNativeToolCommand.ExecuteAsync("memory");
        Assert.Equal(0, launches);
    });

    [Fact]
    public Task NativeReservationSharesPackageLockAndRejectsPendingReceipt() => WpfTestThread.Run(() =>
    {
        var settings = new TestSettings();
        var store = new WinGetInterruptionStore(settings.DataDirectory);
        var contender = new WinGetInterruptionStore(settings.DataDirectory);
        var updates = new WinCoreManager.ViewModels.UpdatesViewModel(new WinGetOperationFixture(0), new FakeHistoryService(), settings, store);
        Assert.True(updates.TryReserveNativeWindow(out var lease));
        using (lease)
            Assert.Throws<IOException>(() => contender.BeginBatch());
        using (var receipt = store.BeginExternal(PackageChangeKind.Maintenance, "fixture"))
        {
            Assert.False(updates.TryReserveNativeWindow(out _));
            receipt.ClearOwned();
        }
        return Task.CompletedTask;
    });

    [Fact]
    public Task Advanced_startup_requests_exact_system_command_only_after_confirmation() => WpfTestThread.Run(async () =>
    {
        var history = new FakeHistoryService();
        var vm = new ScreenFixture().CreateMain(history: history).Maintenance;
        var released = false;
        vm.TryReserveNativeWindow = (out IDisposable? lease) => { lease = new CallbackLease(() => released = true); return true; };
        vm.SelfUpdateBusy = () => false;
        vm.NativeCriticalBusy = () => false;
        ProcessStartInfo? started = null;
        var launches = 0;
        vm.AdvancedStartup = new AdvancedStartupLauncher
        {
            Exists = _ => true,
            Execute = info => { started = info; launches++; return 0; },
        };
        MaintenanceConfirmationRequest? request = null;
        vm.ConfirmHandler = value => { request = value; return Task.FromResult(true); };
        var deadline = new TaskCompletionSource();
        vm.AdvancedStartupDeadline = () => deadline.Task;

        await vm.RestartAdvancedStartupCommand.ExecuteAsync(null);

        Assert.NotNull(request);
        var loc = LocalizationService.Current;
        Assert.Equal(loc["Maintenance.AdvancedStartup.Title"], request!.Title);
        Assert.Equal(loc["Maintenance.AdvancedStartup.ConfirmDescription"], request.Description);
        Assert.Contains("BitLocker", request.Description);
        Assert.Equal("shutdown.exe /r /o /t 0", request.CommandText);
        Assert.False(request.RequiresElevation);
        Assert.Equal("Maintenance.AdvancedStartup.ConfirmAction", request.ConfirmLabelKey);
        Assert.Equal("Maintenance.AdvancedStartup.Action", request.WindowTitleKey);
        Assert.Equal(1, launches);
        Assert.NotNull(started);
        Assert.Equal(AdvancedStartupLauncher.Resolve(), started!.FileName);
        Assert.True(Path.IsPathFullyQualified(started.FileName));
        Assert.Equal("shutdown.exe", Path.GetFileName(started.FileName));
        Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + Path.DirectorySeparatorChar,
            started.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.False(started.UseShellExecute);
        Assert.Equal(new[] { "/r", "/o", "/t", "0" }, started.ArgumentList.ToArray());
        Assert.DoesNotContain("/f", started.ArgumentList);
        Assert.Equal(new[] { "/r", "/o", "/t", "0" }, AdvancedStartupLauncher.Arguments);
        Assert.True(released);
        Assert.Equal(LocalizationService.Source("Maintenance.AdvancedStartup.Status.Requested"), vm.StatusText);
        var record = Assert.Single(history.Records);
        Assert.Equal("shutdown.exe", record.Details);
        Assert.Equal(HistoryStatus.Success, record.Status);

        Assert.False(vm.RestartAdvancedStartupCommand.CanExecute(null));
        await vm.RestartAdvancedStartupCommand.ExecuteAsync(null);
        Assert.Equal(1, launches);
        Assert.Single(history.Records);

        // Another program stopped the restart: the window must be able to close again.
        Assert.True(vm.IsAdvancedStartupPending);
        deadline.SetResult();
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        Assert.False(vm.IsAdvancedStartupPending);
        Assert.Equal(LocalizationService.Source("Maintenance.AdvancedStartup.Status.NotRestarted"), vm.StatusText);
        Assert.True(vm.RestartAdvancedStartupCommand.CanExecute(null));
    });

    [Fact]
    public Task Advanced_startup_cancel_and_critical_operations_never_run_command() => WpfTestThread.Run(async () =>
    {
        var history = new FakeHistoryService();
        var vm = new ScreenFixture().CreateMain(history: history).Maintenance;
        var launches = 0;
        vm.TryReserveNativeWindow = (out IDisposable? lease) => { lease = null; return true; };
        vm.SelfUpdateBusy = () => false;
        vm.NativeCriticalBusy = () => false;
        vm.AdvancedStartup = new AdvancedStartupLauncher { Exists = _ => true, Execute = _ => { launches++; return 0; } };
        var confirmations = 0;
        vm.ConfirmHandler = _ => { confirmations++; return Task.FromResult(false); };

        await vm.RestartAdvancedStartupCommand.ExecuteAsync(null);
        Assert.Equal(1, confirmations);
        Assert.Equal(0, launches);
        Assert.True(vm.RestartAdvancedStartupCommand.CanExecute(null));
        Assert.Empty(history.Records);

        confirmations = 0;
        vm.ConfirmHandler = _ => { confirmations++; return Task.FromResult(true); };
        vm.NativeCriticalBusy = () => true;
        await vm.RestartAdvancedStartupCommand.ExecuteAsync(null);
        Assert.Equal(0, confirmations);
        Assert.Equal(0, launches);
        Assert.Equal(LocalizationService.Source("Maintenance.AdvancedStartup.Status.Conflict"), vm.StatusText);

        vm.NativeCriticalBusy = () => false;
        vm.ApplicationUpdateRunning = true;
        await vm.RestartAdvancedStartupCommand.ExecuteAsync(null);
        Assert.Equal(0, confirmations);
        Assert.Equal(0, launches);

        vm.ApplicationUpdateRunning = false;
        vm.TryReserveNativeWindow = (out IDisposable? lease) => { lease = null; return false; };
        await vm.RestartAdvancedStartupCommand.ExecuteAsync(null);
        Assert.Equal(1, confirmations);
        Assert.Equal(0, launches);
        Assert.Equal(LocalizationService.Source("Maintenance.AdvancedStartup.Status.Conflict"), vm.StatusText);
        Assert.True(vm.RestartAdvancedStartupCommand.CanExecute(null));
    });

    [Fact]
    public Task Advanced_startup_reports_missing_denied_and_failed_without_fallback() => WpfTestThread.Run(async () =>
    {
        var history = new FakeHistoryService();
        var vm = new ScreenFixture().CreateMain(history: history).Maintenance;
        vm.TryReserveNativeWindow = (out IDisposable? lease) => { lease = null; return true; };
        vm.SelfUpdateBusy = () => false;
        vm.NativeCriticalBusy = () => false;
        vm.ConfirmHandler = _ => Task.FromResult(true);
        var calls = 0;
        vm.AdvancedStartup = new AdvancedStartupLauncher { Exists = _ => false, Execute = _ => { calls++; return 0; } };

        await vm.RestartAdvancedStartupCommand.ExecuteAsync(null);
        Assert.Equal(0, calls);
        Assert.Equal(LocalizationService.Source("Maintenance.AdvancedStartup.Status.Missing"), vm.StatusText);
        Assert.True(vm.RestartAdvancedStartupCommand.CanExecute(null));

        foreach (var (code, key) in new[]
                 {
                     (5, "Maintenance.AdvancedStartup.Status.Denied"),
                     (1314, "Maintenance.AdvancedStartup.Status.Denied"),
                     (1, "Maintenance.AdvancedStartup.Status.Failed"),
                 })
        {
            vm.AdvancedStartup = new AdvancedStartupLauncher { Exists = _ => true, Execute = _ => { calls++; return code; } };
            await vm.RestartAdvancedStartupCommand.ExecuteAsync(null);
            Assert.Equal(LocalizationService.Source(key), vm.StatusText);
            Assert.True(vm.RestartAdvancedStartupCommand.CanExecute(null));
        }

        Assert.Equal(3, calls);
        Assert.Empty(history.Records);
    });

    [Fact]
    public Task Advanced_startup_modal_defaults_to_cancel_and_names_restart_action() => WpfTestThread.Run(() =>
    {
        var request = new MaintenanceConfirmationRequest
        {
            Title = "Advanced startup",
            Description = "BitLocker",
            CommandText = "shutdown.exe /r /o /t 0",
            Effects = "",
            TypicalDuration = "",
            WindowTitleKey = "Maintenance.AdvancedStartup.Action",
            ConfirmLabelKey = "Maintenance.AdvancedStartup.ConfirmAction",
        };
        var dialog = new MaintenanceConfirmDialog(request) { ShowInTaskbar = false, ShowActivated = false };
        try
        {
            var cancel = Assert.IsType<Button>(dialog.FindName("CancelButton"));
            var confirm = Assert.IsType<Button>(dialog.FindName("ConfirmButton"));
            Assert.True(cancel.IsCancel);
            Assert.True(cancel.IsDefault);
            Assert.False(confirm.IsDefault);
            Assert.Equal(LocalizationService.Source("Maintenance.AdvancedStartup.ConfirmAction"), confirm.Content);
            Assert.Equal(LocalizationService.Source("Maintenance.AdvancedStartup.Action"), dialog.Title);
        }
        finally { dialog.Close(); }
        return Task.CompletedTask;
    });

    private sealed class CallbackLease(Action release) : IDisposable
    {
        public void Dispose() => release();
    }
}
