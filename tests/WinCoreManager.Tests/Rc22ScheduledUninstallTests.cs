using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

// RC.22 Etapa 3 / S1: an uninstall confirmed during the update queue starts only after a completed queue,
// through the normal path, under its own reservation. It never runs beside an update.
public sealed partial class StartupPresentationTests
{
    private static string EditorName => UninstallConfirmationRequest.DisplayName(ConcurrentModules.EditorProgram);
    private static string S(string key, params object?[] args) => LocalizationService.Source(key, args);

    private static async Task<(ConcurrentModules Fixture, Task Update)> Rc22QueueWithScheduleAsync(
        Func<UninstallConfirmationRequest, Task<bool>>? confirm = null, Services.Sounds.ISoundService? sounds = null)
    {
        var fixture = await ConcurrentModules.CreateAsync([Rc22Player], sounds);
        var update = fixture.Start("update");
        await fixture.WaitForAsync("update");
        fixture.Navigate("uninstall");
        if (confirm is not null) fixture.Main.Uninstallers.ConfirmHandler = confirm;
        await fixture.Main.Uninstallers.ScheduleUninstallAfterUpdatesCommand.ExecuteAsync(null);
        return (fixture, update);
    }

    [Fact]
    public Task Sound_is_played_for_manual_uninstall_but_not_for_a_scheduled_uninstall() => WpfTestThread.Run(async () =>
    {
        var manualSound = new StableEtapa09eTests.CountingSounds();
        var manual = await ConcurrentModules.CreateAsync(sounds: manualSound);
        var run = manual.Start("uninstall");
        try
        {
            await manual.WaitForAsync("uninstall");
            manual.Release("uninstall");
            await run;
            Assert.Equal(1, manualSound.Completions);
        }
        finally { manual.ReleaseAll(); await run; }

        var scheduledSound = new StableEtapa09eTests.CountingSounds();
        var (scheduled, update) = await Rc22QueueWithScheduleAsync(_ => Task.FromResult(true), scheduledSound);
        try
        {
            scheduled.Release("update");
            await update;
            await scheduled.WaitForAsync("uninstall");
            scheduled.Release("uninstall");
            await scheduled.Main.Uninstallers.ScheduledStart;
            Assert.Equal(0, scheduledSound.Completions);
        }
        finally { scheduled.ReleaseAll(); await update; await scheduled.Main.Uninstallers.ScheduledStart; }
    });

    [Fact]
    public Task Rc22_scheduling_is_offered_only_while_the_update_queue_is_the_blocker() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync([Rc22Player]);
        var uninstallers = fixture.Main.Uninstallers;
        Assert.False(uninstallers.ShowScheduleUninstall);
        Assert.False(uninstallers.ScheduleUninstallAfterUpdatesCommand.CanExecute(null));
        var update = fixture.Start("update");
        try
        {
            await fixture.WaitForAsync("update");
            Assert.True(uninstallers.ShowScheduleUninstall);
            Assert.Null(uninstallers.ScheduleDisabledReason);
            Assert.True(uninstallers.ScheduleUninstallAfterUpdatesCommand.CanExecute(null));
            // The normal action keeps the Etapa 1 reason and stays blocked.
            Assert.Equal(Rc22UpdateReason(Rc22Player.Name, 1, 1), uninstallers.UninstallSelectedDisabledReason);
            Assert.False(uninstallers.UninstallSelectedCommand.CanExecute(null));
            uninstallers.AllSelected = false;
            Assert.Equal(S("Message.Uninstaller.NoSelection"), uninstallers.ScheduleDisabledReason); // Selection is never consent.
            Assert.False(uninstallers.ScheduleUninstallAfterUpdatesCommand.CanExecute(null));
            uninstallers.AllSelected = true;
            Assert.True(ViewModels.UninstallersViewModel.HasReliableIdentity(ConcurrentModules.EditorProgram));
            Assert.False(ViewModels.UninstallersViewModel.HasReliableIdentity(new InstalledProgram { Name = "Nameless" }));
        }
        finally
        {
            fixture.ReleaseAll();
            await update;
        }
        Assert.False(uninstallers.ShowScheduleUninstall);
        Assert.Null(uninstallers.UninstallSelectedDisabledReason);
    });

    [Fact]
    public Task Rc22_an_uncertain_receipt_never_offers_scheduling() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync([Rc22Player]);
        fixture.FaultUpdateAfterLaunch();
        await fixture.Start("update");
        Assert.True(fixture.Main.Updates.HasInterruptedUpdate);
        Assert.False(fixture.Main.Uninstallers.ShowScheduleUninstall);
        Assert.NotNull(fixture.Main.Uninstallers.ScheduleDisabledReason);
    });

    [Fact]
    public Task Rc22_a_confirmed_schedule_starts_after_a_completed_queue_through_the_normal_path() => WpfTestThread.Run(async () =>
    {
        UninstallConfirmationRequest? request = null;
        var (fixture, update) = await Rc22QueueWithScheduleAsync(shown => { request = shown; return Task.FromResult(true); });
        var main = fixture.Main;
        var uninstallers = main.Uninstallers;
        try
        {
            Assert.Equal(S("Message.Uninstaller.ScheduleQuestion", EditorName), request!.Title);
            Assert.Equal(S("Message.Uninstaller.ScheduleNotice"), request.Description);
            Assert.Equal(LocalizationService.Current["Uninstaller.ScheduleConfirm"], request.ConfirmButtonText);
            Assert.True(uninstallers.HasScheduledUninstall);
            Assert.Equal(S("Message.Uninstaller.ScheduledWaitingUpdates", EditorName), uninstallers.ScheduledUninstallText);
            Assert.False(uninstallers.ShowScheduleUninstall);
            Assert.Equal(S("Message.Uninstaller.ScheduleExists"), uninstallers.ScheduleDisabledReason);
            Assert.False(uninstallers.IsUninstalling || fixture.Entered("uninstall"));
            // Waiting is not running: the close plan lists the queue and mentions the schedule apart.
            var plan = fixture.Window.CollectShutdownPlan();
            Assert.Equal(["updates.queue"], plan.Operations.Select(op => op.Id));
            Assert.Equal(EditorName, plan.ScheduledUninstall);
            Assert.Contains(LocalizationService.Current.Format("Shutdown.NoteScheduled", EditorName), plan.Notes);

            fixture.Release("update");
            await update;
            await uninstallers.ScheduledStart;
            await fixture.WaitForAsync("uninstall");
            Assert.False(main.Updates.IsUpdating); // Never two package changes at once.
            Assert.True(uninstallers.IsUninstalling && main.Updates.HasExternalReservation);
            Assert.False(uninstallers.HasScheduledUninstall);
            fixture.Release("uninstall");
            await uninstallers.ScheduledStart;
        }
        finally
        {
            fixture.ReleaseAll();
            await update;
            await uninstallers.ScheduledStart;
        }
        Assert.False(main.Updates.HasExternalReservation);
        var history = await fixture.History.RecentAsync(10);
        Assert.Contains(history, record => record.Type == HistoryType.Update && record.Status == HistoryStatus.Success);
        Assert.Contains(history, record => record.Type == HistoryType.Uninstall && record.Status == HistoryStatus.Success);
    });

    [Fact]
    public Task Rc22_declining_or_a_state_change_during_confirmation_registers_nothing() => WpfTestThread.Run(async () =>
    {
        var (fixture, update) = await Rc22QueueWithScheduleAsync(_ => Task.FromResult(false));
        var uninstallers = fixture.Main.Uninstallers;
        try
        {
            Assert.False(uninstallers.HasScheduledUninstall);
            Assert.Contains(S("Message.Uninstaller.ScheduleDeclined"), uninstallers.LogLines);
            // The queue ends while the dialog is open: confirming afterwards must not schedule anything.
            uninstallers.ConfirmHandler = async _ =>
            {
                fixture.Release("update");
                await update;
                return true;
            };
            await uninstallers.ScheduleUninstallAfterUpdatesCommand.ExecuteAsync(null);
            Assert.False(uninstallers.HasScheduledUninstall);
            Assert.Equal(S("Message.Uninstaller.ScheduleNotRegistered"), uninstallers.ScheduleNotice);
        }
        finally
        {
            fixture.ReleaseAll();
            await update;
        }
        Assert.False(fixture.Entered("uninstall"));
    });

    [Theory]
    [InlineData("manual")]
    [InlineData("selection")]
    [InlineData("refresh")]
    public Task Rc22_cancelling_or_changing_the_selection_discards_the_schedule_with_a_reason(string how) => WpfTestThread.Run(async () =>
    {
        var (fixture, update) = await Rc22QueueWithScheduleAsync();
        var uninstallers = fixture.Main.Uninstallers;
        Task refresh = Task.CompletedTask;
        try
        {
            Assert.True(uninstallers.HasScheduledUninstall);
            if (how == "manual") uninstallers.CancelScheduledUninstallCommand.Execute(null);
            if (how == "selection") uninstallers.AllSelected = false;
            if (how == "refresh") { refresh = fixture.Start("uninstall scan"); fixture.Release("uninstall scan"); await refresh; }
            Assert.False(uninstallers.HasScheduledUninstall);
            Assert.Equal(S(how == "manual" ? "Message.Uninstaller.ScheduleCancelled" : "Message.Uninstaller.ScheduleSelectionChanged",
                EditorName), uninstallers.ScheduleNotice);
            uninstallers.AllSelected = true;
            Assert.True(uninstallers.ShowScheduleUninstall); // A new, explicit request is possible again.
            fixture.Release("update");
            await update;
            await uninstallers.ScheduledStart;
        }
        finally
        {
            fixture.ReleaseAll();
            await Task.WhenAll(update, refresh);
        }
        Assert.False(fixture.Entered("uninstall"));
    });

    [Theory]
    [InlineData("failed", "Message.Uninstaller.ScheduleQueueFailed")]
    [InlineData("stopped", "Message.Uninstaller.ScheduleQueueStopped")]
    [InlineData("uncertain", "Message.Uninstaller.ScheduleQueueUncertain")]
    public Task Rc22_a_queue_that_did_not_complete_discards_the_schedule(string outcome, string reason) => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync([Rc22Player]);
        var held = new HeldOperation();
        fixture.WinGet.Version = _ => outcome == "failed" ? "1.0" : "2.0";
        fixture.WinGet.Run = async (_, control, token) =>
        {
            control.RootIdentity = new(int.MaxValue, 1);
            await held.RunAsync(token);
            if (outcome == "uncertain") throw new IOException("Observation failed after process creation.");
            return outcome == "failed"
                ? new ProcessRunResult { ExitCode = 1, Observation = WinGetOperationFixture.Complete }
                : new ProcessRunResult { Cancelled = true, ExitCode = 1602, Observation = WinGetOperationFixture.Complete };
        };
        var update = fixture.Start("update");
        var uninstallers = fixture.Main.Uninstallers;
        try
        {
            await held.Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
            fixture.Navigate("uninstall");
            await uninstallers.ScheduleUninstallAfterUpdatesCommand.ExecuteAsync(null);
            Assert.True(uninstallers.HasScheduledUninstall);
            if (outcome == "stopped") fixture.Main.Updates.CancelUpdateCommand.Execute(null);
            held.Release.TrySetResult(false);
            await update;
        }
        finally
        {
            held.Release.TrySetResult(false);
            fixture.ReleaseAll();
            await update;
        }
        Assert.False(uninstallers.HasScheduledUninstall);
        Assert.Equal(S(reason, EditorName), uninstallers.ScheduleNotice);
        Assert.False(fixture.Entered("uninstall") || uninstallers.IsUninstalling);
    });

    [Theory]
    [InlineData("missing", "Message.Uninstaller.ScheduleMissing")]
    [InlineData("version", "Message.Uninstaller.ScheduleChanged")]
    [InlineData("command", "Message.Uninstaller.ScheduleChanged")]
    public Task Rc22_revalidation_never_runs_a_removed_or_changed_app(string change, string reason) => WpfTestThread.Run(async () =>
    {
        var (fixture, update) = await Rc22QueueWithScheduleAsync();
        var uninstallers = fixture.Main.Uninstallers;
        var original = ConcurrentModules.EditorProgram;
        // Same visible name in every case: identity is checked on the registry key and ProductCode.
        fixture.Programs = change switch
        {
            "missing" => [UninstallerSelectionTests.SyntheticMsi(original.Name, "HKCU")],
            "version" => [new InstalledProgram { Name = original.Name, Publisher = original.Publisher, Kind = original.Kind,
                MsiProductCode = original.MsiProductCode, RegistryPath = original.RegistryPath, DisplayVersion = "2.0" }],
            _ => [new InstalledProgram { Name = original.Name, Publisher = original.Publisher, Kind = original.Kind,
                MsiProductCode = original.MsiProductCode, RegistryPath = original.RegistryPath, DisplayVersion = original.DisplayVersion,
                UninstallString = @"C:\Changed\uninstall.exe" }],
        };
        try
        {
            fixture.Release("update");
            await update;
            await uninstallers.ScheduledStart;
        }
        finally
        {
            fixture.ReleaseAll();
            await update;
        }
        Assert.False(uninstallers.HasScheduledUninstall);
        Assert.Equal(S(reason, EditorName), uninstallers.ScheduleNotice);
        Assert.False(fixture.Entered("uninstall") || uninstallers.IsUninstalling);
        Assert.False(fixture.Main.Updates.HasExternalReservation);
    });

    [Fact]
    public Task Rc22_a_schedule_waits_for_another_holder_and_then_reserves_atomically() => WpfTestThread.Run(async () =>
    {
        var (fixture, update) = await Rc22QueueWithScheduleAsync();
        var main = fixture.Main;
        var uninstallers = main.Uninstallers;
        PackageChangeReservation? install = null;
        // Another package change takes the reservation while the scheduled app is being re-read.
        main.Updates.BatchFinished += _ =>
            Assert.True(main.Updates.TryReservePackageChange(PackageChangeKind.AppInstall, "Other app", out install));
        try
        {
            fixture.Release("update");
            await update;
            await uninstallers.ScheduledStart;
            Assert.True(uninstallers.HasScheduledUninstall);
            Assert.Equal(ScheduledUninstallState.WaitingForResources, uninstallers.ScheduleState);
            Assert.Equal(S("Message.Uninstaller.ScheduledWaitingResources", EditorName), uninstallers.ScheduledUninstallText);
            Assert.False(fixture.Entered("uninstall"));
            await install!.CompleteAsync();
            install.Dispose(); // The release notification, not a timer, resumes the request.
            await fixture.WaitForAsync("uninstall");
            Assert.True(uninstallers.IsUninstalling && !uninstallers.HasScheduledUninstall);
            Assert.False(main.Updates.TryReservePackageChange(PackageChangeKind.AppInstall, "Other app", out var refused));
            Assert.Null(refused);
        }
        finally
        {
            fixture.ReleaseAll();
            install?.Dispose();
            await update;
            await uninstallers.ScheduledStart;
        }
        Assert.False(main.Updates.HasExternalReservation);
    });

    [Theory]
    [InlineData("waiting")]
    [InlineData("revalidating")]
    [InlineData("resources")]
    public Task Rc22_accepting_the_close_discards_the_schedule_before_it_can_start(string when) => WpfTestThread.Run(async () =>
    {
        var (fixture, update) = await Rc22QueueWithScheduleAsync();
        var main = fixture.Main;
        var uninstallers = main.Uninstallers;
        var window = fixture.Window;
        var closed = ClosedSignal(window);
        ShutdownPlan? seen = null;
        window.ChooseCloseAction = plan => { seen = plan; return plan.PrimaryAction; };
        PackageChangeReservation? install = null;
        if (when == "revalidating")
            main.Updates.BatchFinished += _ => window.Close(); // The last update completes and the close lands at once.
        if (when == "resources")
            main.Updates.BatchFinished += _ =>
                Assert.True(main.Updates.TryReservePackageChange(PackageChangeKind.AppInstall, "Other app", out install));
        try
        {
            if (when == "waiting") window.Close();
            fixture.Release("update");
            await update;
            await uninstallers.ScheduledStart;
            if (when == "resources")
            {
                Assert.Equal(ScheduledUninstallState.WaitingForResources, uninstallers.ScheduleState);
                window.Close();
                Assert.Null(seen!.PrimaryAction);
                Assert.True(uninstallers.HasScheduledUninstall); // Keep using preserves the request.
                await install!.CompleteAsync();
                install.Dispose();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                await fixture.WaitForAsync("uninstall"); // Released resources start it normally.
                fixture.Release("uninstall");
                await uninstallers.ScheduledStart;
                return;
            }
            Assert.Equal(EditorName, seen!.ScheduledUninstall);
            Assert.False(uninstallers.HasScheduledUninstall);
            Assert.Equal(S("Message.Uninstaller.ScheduleShutdown", EditorName), uninstallers.ScheduleNotice);
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.False(fixture.Entered("uninstall") || uninstallers.IsUninstalling);
        }
        finally
        {
            fixture.ReleaseAll();
            install?.Dispose();
            await update;
            await uninstallers.ScheduledStart;
        }
    });

    [Fact]
    public Task Rc22_a_schedule_revalidates_again_after_waiting_for_resources() => WpfTestThread.Run(async () =>
    {
        var (fixture, update) = await Rc22QueueWithScheduleAsync();
        var main = fixture.Main;
        var uninstallers = main.Uninstallers;
        PackageChangeReservation? install = null;
        main.Updates.BatchFinished += _ =>
            Assert.True(main.Updates.TryReservePackageChange(PackageChangeKind.AppInstall, "Other app", out install));

        try
        {
            fixture.Release("update");
            await update;
            await uninstallers.ScheduledStart;
            Assert.Equal(ScheduledUninstallState.WaitingForResources, uninstallers.ScheduleState);

            var original = ConcurrentModules.EditorProgram;
            fixture.Programs = [new InstalledProgram
            {
                Name = original.Name, Publisher = original.Publisher, Kind = original.Kind,
                MsiProductCode = original.MsiProductCode, RegistryPath = original.RegistryPath, DisplayVersion = "2.0"
            }];
            await install!.CompleteAsync();
            install.Dispose();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            fixture.Release("uninstall");
            await uninstallers.ScheduledStart;

            Assert.False(fixture.Entered("uninstall"));
            Assert.False(uninstallers.HasScheduledUninstall);
            Assert.Equal(S("Message.Uninstaller.ScheduleChanged", EditorName), uninstallers.ScheduleNotice);
        }
        finally
        {
            fixture.ReleaseAll();
            install?.Dispose();
            await update;
            await uninstallers.ScheduledStart;
        }
    });

    [Fact]
    public Task Rc22_keep_using_preserves_the_schedule_and_it_is_never_persisted() => WpfTestThread.Run(async () =>
    {
        var (fixture, update) = await Rc22QueueWithScheduleAsync();
        var uninstallers = fixture.Main.Uninstallers;
        try
        {
            fixture.Window.ChooseCloseAction = plan =>
            {
                Assert.Equal(ShutdownPlan.CancelAndClose, plan.PrimaryAction);
                return ShutdownPlan.Keep;
            };
            fixture.Window.Close();
            Assert.True(uninstallers.HasScheduledUninstall);
            Assert.False(fixture.Window.ShutdownPending);
            // A new session on the same data directory starts with no request.
            var reopened = fixture.Shell.CreateMain(fixture.WinGet, fixture.History, fixture, executor: fixture);
            Assert.False(reopened.Uninstallers.HasScheduledUninstall);
            Assert.Null(reopened.Uninstallers.ScheduledUninstallName);
            foreach (var file in Directory.EnumerateFiles(fixture.Shell.Settings.DataDirectory, "*", SearchOption.AllDirectories)
                         .Where(file => !file.Contains(".db", StringComparison.OrdinalIgnoreCase) &&
                             !file.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)))
                Assert.DoesNotContain(EditorName, File.ReadAllText(file));
        }
        finally
        {
            fixture.ReleaseAll();
            await update;
            await uninstallers.ScheduledStart;
        }
    });

    [Fact]
    public Task Rc22_schedule_controls_are_localized_and_reachable_by_keyboard() => WpfTestThread.Run(async () =>
    {
        var (fixture, update) = await Rc22QueueWithScheduleAsync();
        var uninstallers = fixture.Main.Uninstallers;
        var page = new UninstallersPage { DataContext = uninstallers };
        var host = new Window { Content = page, Width = 840, Height = 420, ShowInTaskbar = false, ShowActivated = false };
        var previous = LocalizationService.Current.CultureName;
        try
        {
            host.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var panel = Assert.IsType<Border>(page.FindName("ScheduledUninstallPanel"));
            Assert.Equal(Visibility.Visible, panel.Visibility);
            var cancel = Assert.Single(Descendants<Button>(panel));
            Assert.True(cancel.IsEnabled && cancel.Focusable && cancel.IsTabStop);
            Assert.Equal(LocalizationService.Current["Uninstaller.CancelSchedule"], AutomationProperties.GetName(cancel));
            Assert.Equal(Visibility.Collapsed, Assert.IsType<Button>(page.FindName("ScheduleUninstallButton")).Visibility);
            LocalizationService.Current.Apply(LocalizationService.English);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal($"Scheduled uninstall: {EditorName}. Waiting for the updates to finish.",
                Assert.Single(Descendants<TextBlock>(panel), text => text.Text.StartsWith("Scheduled", StringComparison.Ordinal)).Text);
            Assert.Equal("Cancel schedule", cancel.Content);
            // Invoke through UI Automation, the path keyboard and screen readers use.
            ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(cancel)
                .GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(Visibility.Collapsed, panel.Visibility);
            Assert.Equal(Visibility.Visible, Assert.IsType<TextBlock>(page.FindName("ScheduleNoticeText")).Visibility);
            var schedule = Assert.IsType<Button>(page.FindName("ScheduleUninstallButton"));
            Assert.Equal(Visibility.Visible, schedule.Visibility);
            Assert.True(uninstallers.ScheduleUninstallAfterUpdatesCommand.CanExecute(null), uninstallers.ScheduleDisabledReason);
            Assert.True(schedule.IsEnabled); // A cancelled request can be made again at once.
        }
        finally
        {
            LocalizationService.Current.Apply(previous);
            host.Close();
            fixture.ReleaseAll();
            await update;
        }
    });
}
