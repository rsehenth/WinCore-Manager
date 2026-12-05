using System.Diagnostics;
using WinCoreManager.Models;
using WinCoreManager.Services;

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

    private sealed class CallbackLease(Action release) : IDisposable
    {
        public void Dispose() => release();
    }
}
