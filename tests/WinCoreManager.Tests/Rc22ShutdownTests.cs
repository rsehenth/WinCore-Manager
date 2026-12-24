using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

// RC.22 Etapa 3: one live close confirmation built from what each module really runs.
public sealed partial class StartupPresentationTests
{
    private static string L(string key) => LocalizationService.Current[key];

    private static TaskCompletionSource ClosedSignal(MainWindow window)
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        return closed;
    }

    [Fact]
    public Task Rc22_closing_without_operations_never_asks() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var closed = ClosedSignal(fixture.Window);
        fixture.Window.ChooseCloseAction = _ => throw new InvalidOperationException("No dialog expected.");
        Assert.Empty(fixture.Window.CollectShutdownPlan().Operations);
        fixture.Window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
    });

    [Fact]
    public Task Rc22_one_operation_names_its_module_and_closes_after_the_cancel_request() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.MaintenanceTool = "flushdns";
        var window = fixture.Window;
        var closed = ClosedSignal(window);
        ShutdownPlan? seen = null;
        window.ChooseCloseAction = plan => { seen = plan; return ShutdownPlan.CancelAndClose; };
        var verify = fixture.Start("maintenance");
        try
        {
            await fixture.WaitForAsync("maintenance");
            window.Close();
            Assert.NotNull(seen);
            var operation = Assert.Single(seen!.Operations);
            Assert.Equal(L("Message.Maintenance"), operation.Module);
            Assert.Contains(fixture.Tool("flushdns").DisplayName, operation.Description);
            Assert.Equal(ShutdownBehavior.CancelRequest, operation.Behavior);
            Assert.Equal(L("Shutdown.HeaderOne"), seen.Header);
            Assert.Equal(L("Shutdown.QuestionCancelOne"), seen.Question);
            Assert.Contains(L("Shutdown.NoteExternal"), seen.Notes);
            Assert.Equal([ShutdownPlan.Keep, ShutdownPlan.CancelAndClose], seen.Actions);
            Assert.True(fixture.Token("maintenance").IsCancellationRequested);
            Assert.True(window.ShutdownPending);
            Assert.False(closed.Task.IsCompleted); // A cancel request is not the end of the operation.
            fixture.Release("maintenance");
            await verify;
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            fixture.ReleaseAll();
            await verify;
        }
    });

    [Fact]
    public Task Rc22_several_operations_are_counted_once_and_keep_using_changes_nothing() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.MaintenanceTool = "flushdns";
        var window = fixture.Window;
        var closed = ClosedSignal(window);
        var update = fixture.Start("update");
        var verify = fixture.Start("maintenance");
        var inventory = fixture.Start("uninstall scan");
        var plans = new List<ShutdownPlan>();
        try
        {
            await Task.WhenAll(fixture.WaitForAsync("update"), fixture.WaitForAsync("maintenance"), fixture.WaitForAsync("uninstall scan"));
            window.ChooseCloseAction = plan => { plans.Add(plan); return ShutdownPlan.Keep; };
            window.Close();
            var plan = Assert.Single(plans);
            // The batch lease, the receipt and the winget child are one update operation.
            Assert.Equal(["updates.queue", "maintenance.tool", "uninstaller.inventory"], plan.Operations.Select(op => op.Id));
            Assert.Equal(LocalizationService.Current.Format("Shutdown.HeaderMany", 3), plan.Header);
            Assert.Equal(L("Shutdown.QuestionCancelMany"), plan.Question);
            Assert.Contains("RC20 Editor", plan.Lines[0]);
            Assert.False(fixture.Token("update").IsCancellationRequested || fixture.Token("maintenance").IsCancellationRequested ||
                fixture.Token("uninstall scan").IsCancellationRequested);
            Assert.False(window.ShutdownPending || closed.Task.IsCompleted);

            window.ChooseCloseAction = _ => ShutdownPlan.CancelAndClose;
            window.Close();
            Assert.True(fixture.Token("update").IsCancellationRequested && fixture.Token("maintenance").IsCancellationRequested &&
                fixture.Token("uninstall scan").IsCancellationRequested);
            fixture.Release("uninstall scan");
            fixture.Release("maintenance");
            await Task.WhenAll(verify, inventory);
            await Task.Delay(400);
            Assert.False(closed.Task.IsCompleted); // The update still runs its current item.
            fixture.Release("update");
            await update;
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            fixture.ReleaseAll();
            await Task.WhenAll(update, verify, inventory);
        }
        Assert.Contains(await fixture.History.RecentAsync(10), record => record.Type == HistoryType.Update);
    });

    [Fact]
    public Task Rc22_a_critical_repair_only_lets_the_person_keep_using_the_app() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.MaintenanceTool = "sfc_scannow";
        fixture.OwnMaintenanceProcess();
        var window = fixture.Window;
        var closed = ClosedSignal(window);
        ShutdownPlan? seen = null;
        window.ChooseCloseAction = plan => { seen = plan; return ShutdownPlan.CancelAndClose; }; // Not offered: ignored.
        var repair = fixture.Start("maintenance");
        try
        {
            await fixture.WaitForAsync("maintenance");
            window.Close();
            Assert.Equal(ShutdownBehavior.Critical, Assert.Single(seen!.Operations).Behavior);
            Assert.Equal([ShutdownPlan.Keep], seen.Actions);
            Assert.Null(seen.PrimaryAction);
            Assert.Equal(L("Shutdown.QuestionCritical"), seen.Question);
            Assert.DoesNotContain(L("Shutdown.NoteExternal"), seen.Notes);
            Assert.False(fixture.Token("maintenance").IsCancellationRequested);
            Assert.False(window.ShutdownPending);
        }
        finally
        {
            fixture.ReleaseAll();
            await repair;
        }
        Assert.False(closed.Task.IsCompleted);
        window.ChooseCloseAction = _ => throw new InvalidOperationException("Nothing is running any more.");
        window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
    });

    [Fact]
    public Task Rc22_an_uncertain_receipt_is_kept_and_does_not_hold_the_app_open() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.FaultUpdateAfterLaunch();
        await fixture.Start("update");
        Assert.True(fixture.Main.Updates.HasInterruptedUpdate);
        var closed = ClosedSignal(fixture.Window);
        fixture.Window.ChooseCloseAction = _ => throw new InvalidOperationException("A receipt is not a running operation.");
        fixture.Window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(fixture.Main.Updates.PackageChangesBlockedNow); // Recovery happens on the next start.
    });

    [Fact]
    public Task Rc22_work_started_during_the_wind_down_keeps_the_app_open() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.MaintenanceTool = "flushdns";
        var window = fixture.Window;
        var closed = ClosedSignal(window);
        window.ChooseCloseAction = _ => ShutdownPlan.CancelAndClose;
        var verify = fixture.Start("maintenance");
        Task update = Task.CompletedTask;
        try
        {
            await fixture.WaitForAsync("maintenance");
            window.Close();
            update = fixture.Start("update"); // The person starts new work after accepting.
            await fixture.WaitForAsync("update");
            fixture.Release("maintenance");
            await verify;
            await Task.Delay(400);
            Assert.False(closed.Task.IsCompleted);
            Assert.False(fixture.Token("update").IsCancellationRequested);
            Assert.False(window.ShutdownPending);
        }
        finally
        {
            fixture.ReleaseAll();
            await Task.WhenAll(verify, update);
        }
        await Task.Delay(400);
        Assert.False(closed.Task.IsCompleted); // Nothing closes the app behind the person's back.
    });

    [Fact]
    public Task Rc22_one_dialog_per_attempt_and_keep_using_cancels_a_pending_close() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.MaintenanceTool = "flushdns";
        var window = fixture.Window;
        window.ClosingSafelyGracePeriod = TimeSpan.Zero;
        var closed = ClosedSignal(window);
        var asked = 0;
        window.ChooseCloseAction = _ =>
        {
            asked++;
            // A second close while this one is being decided never opens another dialog (WPF may refuse it outright).
            try { window.Close(); } catch (InvalidOperationException) { }
            return ShutdownPlan.CancelAndClose;
        };
        var verify = fixture.Start("maintenance");
        try
        {
            await fixture.WaitForAsync("maintenance");
            window.Close();
            Assert.Equal(1, asked);
            Assert.True(window.ShutdownPending);
            // While it winds down, another close is refused without asking; the overlay is the way back.
            window.Close();
            Assert.Equal(1, asked);
            Assert.True(window.ShutdownPending);
            Assert.Equal(Visibility.Visible, Assert.IsType<StackPanel>(window.FindName("ClosingSafelyFallbackPanel")).Visibility);
            Assert.IsType<Button>(window.FindName("ClosingSafelyReturnButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(window.ShutdownPending);
            fixture.Release("maintenance");
            await verify;
            await Task.Delay(400);
            Assert.False(closed.Task.IsCompleted);
        }
        finally
        {
            fixture.ReleaseAll();
            await verify;
        }
    });

    [Fact]
    public Task Rc22_the_dialog_follows_operations_that_end_or_start_while_it_is_open() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.MaintenanceTool = "flushdns";
        var window = fixture.Window;
        var verify = fixture.Start("maintenance");
        Task inventory = Task.CompletedTask;
        try
        {
            await fixture.WaitForAsync("maintenance");
            var dialog = new ShutdownDialog(window, window.CollectShutdownPlan);
            var buttons = dialog.Actions.Children.OfType<Button>().ToArray();
            var keep = buttons[^1];
            Assert.True(keep.IsCancel && keep.IsDefault);
            Assert.Equal(L(ShutdownPlan.Keep), keep.Content);
            Assert.Equal(L(ShutdownPlan.CancelAndClose), buttons[0].Content);

            inventory = fixture.Start("uninstall scan");
            await fixture.WaitForAsync("uninstall scan");
            dialog.Refresh();
            Assert.Equal(2, dialog.Plan.Operations.Count);
            fixture.Release("maintenance");
            fixture.Release("uninstall scan");
            await Task.WhenAll(verify, inventory);
            dialog.Refresh();
            Assert.Empty(dialog.Plan.Operations);
            Assert.Equal(L("Shutdown.QuestionFinished"), dialog.Plan.Question);
            Assert.Equal([ShutdownPlan.Keep, ShutdownPlan.Close], dialog.Plan.Actions);

            // A stale button is re-checked against the live state before anything happens.
            string? selected = null;
            _ = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                dialog.Choose(ShutdownPlan.CancelAndClose);
                Assert.True(dialog.IsVisible);
                dialog.Choose(ShutdownPlan.Close);
            });
            dialog.ShowDialog();
            selected = dialog.Selected;
            Assert.Equal(ShutdownPlan.Close, selected);
        }
        finally
        {
            fixture.ReleaseAll();
            await Task.WhenAll(verify, inventory);
        }
    });

    [Fact]
    public Task Rc22_the_dialog_stops_sampling_after_close() => WpfTestThread.Run(async () =>
    {
        var tick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        var dialog = new ShutdownDialog(null, () =>
        {
            if (++reads > 1) tick.TrySetResult();
            return new ShutdownPlan([]);
        }) { ShowActivated = false };

        dialog.Show();
        try
        {
            await tick.Task.WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally
        {
            dialog.Close();
        }

        var readsAtClose = reads;
        await Task.Delay(1100);
        Assert.Equal(readsAtClose, reads);
    });

    [Fact]
    public void Rc22_plan_actions_match_each_kind_of_operation()
    {
        static ShutdownOperation Op(ShutdownBehavior behavior) =>
            new("x." + behavior, "Message.Maintenance", "x", behavior, () => true);
        var cancellable = new ShutdownPlan([Op(ShutdownBehavior.Cancellable)]);
        Assert.Equal(ShutdownPlan.CancelAndClose, cancellable.PrimaryAction);
        Assert.DoesNotContain(L("Shutdown.NoteExternal"), cancellable.Notes);
        var observation = new ShutdownPlan([Op(ShutdownBehavior.ObservationOnly)]);
        Assert.Equal(ShutdownPlan.CloseAnyway, observation.PrimaryAction);
        Assert.Equal(L("Shutdown.QuestionObservation"), observation.Question);
        Assert.Contains(L("Shutdown.NoteExternal"), observation.Notes);
        var mixed = new ShutdownPlan([Op(ShutdownBehavior.ObservationOnly), Op(ShutdownBehavior.CancelRequest)], canCloseWithoutWaiting: true);
        Assert.Equal([ShutdownPlan.Keep, ShutdownPlan.CancelAndClose, ShutdownPlan.CloseWithoutWaiting], mixed.Actions);
        var critical = new ShutdownPlan([Op(ShutdownBehavior.CancelRequest), Op(ShutdownBehavior.Critical)], canCloseWithoutWaiting: true);
        Assert.Equal([ShutdownPlan.Keep], critical.Actions);
        var queriesOnly = new ShutdownPlan([Op(ShutdownBehavior.Query)]);
        Assert.False(queriesOnly.RequiresConfirmation);
        Assert.Equal(ShutdownPlan.Close, queriesOnly.PrimaryAction);
    }

    [Fact]
    public Task Rc22_close_texts_exist_in_both_languages_with_correct_plurals() => WpfTestThread.Run(() =>
    {
        var previous = LocalizationService.Current.CultureName;
        try
        {
            foreach (var language in new[] { LocalizationService.Portuguese, LocalizationService.English })
            {
                LocalizationService.Current.Apply(language);
                var many = new ShutdownPlan(Enumerable.Range(0, 2).Select(index =>
                    new ShutdownOperation($"x{index}", "Message.Updates", "x", ShutdownBehavior.CancelRequest, () => true)).ToArray());
                var expected = language == LocalizationService.English
                    ? ("2 operations are running:", "Cancel and close", "Keep using WinCore", "Updates")
                    : ("Existem 2 operações em andamento:", "Cancelar e fechar", "Continuar usando", "Atualizações");
                Assert.Equal(expected.Item1, many.Header);
                Assert.Equal(expected.Item2, L(ShutdownPlan.CancelAndClose));
                Assert.Equal(expected.Item3, L(ShutdownPlan.Keep));
                Assert.StartsWith(expected.Item4, many.Lines[0]);
                foreach (var key in new[] { "Shutdown.HeaderOne", "Shutdown.QuestionCritical", "Shutdown.NoteExternal",
                             "Shutdown.CloseAnyway", "Shutdown.OpUpdateItem", "Shutdown.OpTool" })
                    Assert.NotEqual(key, L(key));
            }
        }
        finally
        {
            LocalizationService.Current.Apply(previous);
        }
        return Task.CompletedTask;
    });
}
