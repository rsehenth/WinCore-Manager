using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

// Etapa 04A: Safe cooperative shutdown during operations, confirmation flow, critical protection, and session temp cleanup.
public sealed partial class StartupPresentationTests
{
    [Fact]
    public Task SafeShutdown_read_only_servicing_check_cancels_cooperatively_with_confirmation_and_disposes_tray() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.OwnMaintenanceProcess();
        fixture.MaintenanceTool = "sfc_verifyonly";
        var window = fixture.Window;
        var tray = new FakeTray();
        window.EnableBackground(() => tray);
        var closed = ClosedSignal(window);
        window.Show();

        var verify = fixture.Start("maintenance");
        try
        {
            await fixture.WaitForAsync("maintenance");

            // Read-only SFC VerifyOnly must be cancellable, NOT critical.
            var plan = window.CollectShutdownPlan();
            Assert.False(plan.HasCritical);
            Assert.Equal(ShutdownPlan.CancelAndClose, plan.PrimaryAction);
            var op = Assert.Single(plan.Operations);
            Assert.Equal("maintenance.servicing", op.Id);
            Assert.Equal(ShutdownBehavior.CancelRequest, op.Behavior);

            // Interactive 3-option modal requires explicit confirmation naming the interrupted operation.
            var dialog = new ShutdownDialog(window, window.CollectShutdownPlan, () => true);
            try
            {
                var buttons = dialog.Actions.Children.OfType<Button>().ToArray();
                Assert.Equal([L("Tray.RunInBackground"), L("Shutdown.CancelOperationsAndClose"), L("Shutdown.ReturnToApp")],
                    buttons.Select(button => (string)button.Content));
                Assert.All(buttons, button => Assert.True(button.IsEnabled));

                // First click enters confirmation state without closing immediately.
                dialog.ClickAction(ShutdownPlan.CancelAndClose);
                Assert.True(dialog.IsConfirmingCancellation);
                Assert.Null(dialog.Selected);
                Assert.Single(dialog.Plan.Operations);
                var confirmButtons = dialog.Actions.Children.OfType<Button>().ToArray();
                Assert.Equal([L("Shutdown.ConfirmCancelAction"), L("Shutdown.Back")],
                    confirmButtons.Select(button => (string)button.Content));
            }
            finally { dialog.Close(); }

            // Confirming cancellation through window close enters ClosingSafely, cancels cooperatively,
            // releases ServicingGate, preserves history, and disposes tray on exit.
            window.ChooseWindowCloseAction = _ => ShutdownPlan.CancelAndClose;
            window.Close();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

            Assert.True(window.ShutdownPending);
            Assert.True(fixture.Main.IsClosingSafely);
            Assert.True(fixture.Token("maintenance").IsCancellationRequested);
            Assert.False(closed.Task.IsCompleted);

            fixture.Release("maintenance");
            await verify;
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            fixture.ReleaseAll();
            await verify;
            if (window.IsVisible) CloseFixtureWindow(window);
        }

        Assert.Null(fixture.Main.Maintenance.ServicingGate!.Owner);
        Assert.Contains(await fixture.History.RecentAsync(10), record => record.Type == HistoryType.Maintenance);
    });

    [Fact]
    public Task SafeShutdown_tray_exit_cancels_simultaneous_operations_and_disposes_tray() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.MaintenanceTool = "sfc_verifyonly";
        var window = fixture.Window;
        var tray = new FakeTray();
        window.EnableBackground(() => tray);
        var closed = ClosedSignal(window);
        window.Show();

        var update = fixture.Start("update");
        var verify = fixture.Start("maintenance");
        var inventory = fixture.Start("uninstall scan");
        try
        {
            await Task.WhenAll(fixture.WaitForAsync("update"), fixture.WaitForAsync("maintenance"), fixture.WaitForAsync("uninstall scan"));

            // Put app in background first, then exit from tray.
            window.ChooseWindowCloseAction = _ => ShutdownPlan.RunInBackground;
            window.Close();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(window.IsInBackground);
            Assert.Equal(1, tray.Registrations);

            ShutdownPlan? trayPlan = null;
            window.ChooseCloseAction = plan => { trayPlan = plan; return ShutdownPlan.CancelAndClose; };
            window.ExecuteTrayCommand(TrayCommand.Exit);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

            Assert.NotNull(trayPlan);
            Assert.False(trayPlan!.HasCritical);
            Assert.Equal(["updates.queue", "maintenance.servicing", "uninstaller.inventory"],
                trayPlan.Operations.Select(o => o.Id));
            Assert.True(window.ShutdownPending);
            Assert.True(fixture.Main.IsClosingSafely);
            Assert.True(fixture.Token("update").IsCancellationRequested);
            Assert.True(fixture.Token("maintenance").IsCancellationRequested);
            Assert.True(fixture.Token("uninstall scan").IsCancellationRequested);

            fixture.Release("uninstall scan");
            fixture.Release("maintenance");
            fixture.Release("update");
            await Task.WhenAll(update, verify, inventory);
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            fixture.ReleaseAll();
            await Task.WhenAll(update, verify, inventory);
            if (window.IsVisible) CloseFixtureWindow(window);
        }

        Assert.Equal(1, tray.Disposals);
        Assert.Contains(await fixture.History.RecentAsync(10), record => record.Type == HistoryType.Update);
    });

    [Fact]
    public Task SafeShutdown_read_only_analysis_closes_without_blocking() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var window = fixture.Window;
        var tray = new FakeTray();
        window.EnableBackground(() => tray);
        fixture.Main.Settings.AskBeforeClosing = false;
        var closed = ClosedSignal(window);
        window.Show();

        var inventory = fixture.Start("uninstall scan");
        try
        {
            await fixture.WaitForAsync("uninstall scan");
            var plan = window.CollectShutdownPlan();
            Assert.False(plan.HasCritical);
            Assert.False(plan.RequiresConfirmation);
            Assert.Equal(ShutdownPlan.Close, plan.PrimaryAction);

            window.ChooseWindowCloseAction = _ => throw new InvalidOperationException("Read-only analysis should not block closing.");
            window.Close();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(fixture.Token("uninstall scan").IsCancellationRequested);

            fixture.Release("uninstall scan");
            await inventory;
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            fixture.ReleaseAll();
            await inventory;
            if (window.IsVisible) CloseFixtureWindow(window);
        }
    });

    [Fact]
    public Task SafeShutdown_critical_repair_exposes_specific_reason_and_offers_background() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.OwnMaintenanceProcess();
        fixture.MaintenanceTool = "sfc_scannow";
        var window = fixture.Window;
        window.EnableBackground(() => new FakeTray());
        window.Show();

        var repair = fixture.Start("maintenance");
        try
        {
            await fixture.WaitForAsync("maintenance");
            var plan = window.CollectShutdownPlan();
            Assert.True(plan.HasCritical);
            Assert.Null(plan.PrimaryAction);
            Assert.Contains(L("Shutdown.CriticalReason.MaintenanceRepair"), plan.Notes);

            var dialog = new ShutdownDialog(window, window.CollectShutdownPlan, () => true);
            try
            {
                var buttons = dialog.Actions.Children.OfType<Button>().ToArray();
                Assert.True(buttons[0].IsEnabled);   // Run in background
                Assert.False(buttons[1].IsEnabled);  // Exit completely disabled while critical repair runs
                Assert.True(buttons[2].IsEnabled);   // Return to app
            }
            finally { dialog.Close(); }
        }
        finally
        {
            fixture.ReleaseAll();
            await repair;
            CloseFixtureWindow(window);
        }
    });

    [Fact]
    public void SafeShutdown_session_temp_cleanup_removes_only_unused_current_session_temps_and_preserves_data()
    {
        var root = Path.Combine(Path.GetTempPath(), "wincore-safe-shutdown-" + Guid.NewGuid().ToString("N"));
        var dataDir = Path.Combine(root, "data");
        var tempRoot = Path.Combine(root, "temp");
        var benchDir = Path.Combine(tempRoot, DiskBenchmark.FolderName);
        var quarantineDir = Path.Combine(dataDir, "Quarantine");
        var backupDir = Path.Combine(dataDir, "StartupBackups");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(benchDir);
        Directory.CreateDirectory(quarantineDir);
        Directory.CreateDirectory(backupDir);

        const int currentPid = 424242;
        const int otherPid = 999999;

        try
        {
            // Disposable files owned by current session
            var unusedBenchTemp = Path.Combine(benchDir, $"{DiskBenchmark.FilePrefix}{currentPid}-{Guid.NewGuid():N}.tmp");
            var lockedBenchTemp = Path.Combine(benchDir, $"{DiskBenchmark.FilePrefix}{currentPid}-{Guid.NewGuid():N}.tmp");
            var unusedDataTemp = Path.Combine(dataDir, $"benchmarks.json.{currentPid}.{Guid.NewGuid():N}.tmp");

            // Files that MUST NEVER be deleted
            var otherPidBenchTemp = Path.Combine(benchDir, $"{DiskBenchmark.FilePrefix}{otherPid}-{Guid.NewGuid():N}.tmp");
            var otherPidDataTemp = Path.Combine(dataDir, $"benchmarks.json.{otherPid}.{Guid.NewGuid():N}.tmp");
            var settingsFile = Path.Combine(dataDir, "settings.json");
            var historyDb = Path.Combine(dataDir, "history.db");
            var historyWal = Path.Combine(dataDir, "history.db-wal");
            var receiptFile = Path.Combine(dataDir, "winget-interruption.json");
            var quarantineFile = Path.Combine(quarantineDir, "manifest.json");
            var backupFile = Path.Combine(backupDir, "backup.json");

            foreach (var file in new[]
            {
                unusedBenchTemp, lockedBenchTemp, unusedDataTemp,
                otherPidBenchTemp, otherPidDataTemp,
                settingsFile, historyDb, historyWal, receiptFile, quarantineFile, backupFile,
            })
            {
                File.WriteAllText(file, "fixture");
            }

            SessionTempCleanupResult result;
            using (new FileStream(lockedBenchTemp, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                result = SessionTempCleanup.CleanCurrentSession(dataDir, tempRoot, currentPid);
            }

            Assert.Equal(2, result.RemovedCount);
            Assert.Equal(1, result.SkippedInUseCount);

            Assert.False(File.Exists(unusedBenchTemp));
            Assert.False(File.Exists(unusedDataTemp));
            Assert.True(File.Exists(lockedBenchTemp));

            Assert.True(File.Exists(otherPidBenchTemp));
            Assert.True(File.Exists(otherPidDataTemp));
            Assert.True(File.Exists(settingsFile));
            Assert.True(File.Exists(historyDb));
            Assert.True(File.Exists(historyWal));
            Assert.True(File.Exists(receiptFile));
            Assert.True(File.Exists(quarantineFile));
            Assert.True(File.Exists(backupFile));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public Task SafeShutdown_confirmation_resets_if_critical_operation_starts_before_confirming() => WpfTestThread.Run(() =>
    {
        var criticalStarted = false;
        var cancelOp = new ShutdownOperation("cleanup.files", "Message.Cleanup", L("Shutdown.OpCleanupEmpty"),
            ShutdownBehavior.Cancellable, () => true);
        var criticalOp = new ShutdownOperation("cleanup.recycle", "Message.Cleanup", L("Shutdown.OpCleanupRecycle"),
            ShutdownBehavior.Critical, () => criticalStarted, CriticalReason: L("Shutdown.CriticalReason.CleanupRecycle"));

        var dialog = new ShutdownDialog(null,
            () => criticalStarted ? new([cancelOp, criticalOp]) : new([cancelOp]),
            () => true);
        try
        {
            dialog.ClickAction(ShutdownPlan.CancelAndClose);
            Assert.True(dialog.IsConfirmingCancellation);

            // A critical transaction starts while the user is reading the confirmation prompt:
            // Refresh must exit confirmation mode, disable exit, and display the specific critical reason.
            criticalStarted = true;
            dialog.Refresh();

            Assert.False(dialog.IsConfirmingCancellation);
            Assert.True(dialog.Plan.HasCritical);
            Assert.Contains(L("Shutdown.CriticalReason.CleanupRecycle"), dialog.Plan.Notes);
            var buttons = dialog.Actions.Children.OfType<Button>().ToArray();
            Assert.True(buttons[0].IsEnabled);   // Run in background
            Assert.False(buttons[1].IsEnabled);  // Exit disabled while critical op runs
        }
        finally { dialog.Close(); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task ClosingSafelyOverlay_exposes_safe_return_and_blocks_reentrant_close_when_cancel_stalls() => WpfTestThread.Run(async () =>
    {
        var screens = new ScreenFixture();
        var vm = screens.CreateMain();
        var window = new MainWindow(vm)
        {
            ShowActivated = false,
            ShowInTaskbar = false,
            Opacity = 0,
            ClosingSafelyGracePeriod = TimeSpan.FromMilliseconds(150),
        };
        var dialogCalls = 0;
        window.ChooseWindowCloseAction = _ =>
        {
            dialogCalls++;
            return ShutdownPlan.CancelAndClose;
        };
        window.ChooseCloseAction = _ =>
        {
            dialogCalls++;
            return ShutdownPlan.CancelAndClose;
        };

        try
        {
            window.Show();
            // Simulate a cancellable scan that does not finish immediately.
            vm.Cleanup.IsBusy = true;
            vm.Cleanup.EmptyCommand.NotifyCanExecuteChanged();
            // Trigger close via ShutdownPlan using Cleanup analyzing/busy or Maintenance tool.
            // Use Cleanup.IsAnalyzing? Wait=false; use Benchmark or Network? Let's use Maintenance IsRunning without Cancel ending immediately.
            vm.Maintenance.IsRunning = true;
            window.Close();

            for (var i = 0; i < 40 && !vm.IsClosingSafely; i++)
                await Task.Delay(25);
            Assert.True(vm.IsClosingSafely);
            Assert.True(window.ShutdownPending);
            Assert.Equal(1, dialogCalls);
            Assert.True(vm.Updates.InterruptionPollingStopped);

            // Re-entrant close while wind-down is active must NOT open a second dialog.
            window.Close();
            await Task.Delay(50);
            Assert.Equal(1, dialogCalls);

            // Shell panels behind overlay must be disabled to block keyboard activation.
            Assert.False(Assert.IsType<Border>(window.FindName("SidebarPanel")).IsEnabled);
            Assert.False(Assert.IsType<Border>(window.FindName("MainContentPanel")).IsEnabled);

            // After grace period, fallback panel appears with Return to App escape.
            var fallback = Assert.IsType<StackPanel>(window.FindName("ClosingSafelyFallbackPanel"));
            for (var i = 0; i < 40 && fallback.Visibility != Visibility.Visible; i++)
                await Task.Delay(50);
            Assert.Equal(Visibility.Visible, fallback.Visibility);

            var returnBtn = Assert.IsType<Button>(window.FindName("ClosingSafelyReturnButton"));
            returnBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(50);

            Assert.False(vm.IsClosingSafely);
            Assert.False(window.ShutdownPending);
            // Back in the app, an interrupted update must reconcile on its own again.
            Assert.False(vm.Updates.InterruptionPollingStopped);
            Assert.True(Assert.IsType<Border>(window.FindName("SidebarPanel")).IsEnabled);
            Assert.True(Assert.IsType<Border>(window.FindName("MainContentPanel")).IsEnabled);
        }
        finally
        {
            vm.Maintenance.IsRunning = false;
            vm.Cleanup.IsBusy = false;
            window.Close();
        }
    });
}
