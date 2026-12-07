using System.IO;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

// RC.22 Etapa 1: an update batch keeps the package reservation through every WinGet phase, because one
// winget process moves from download to install without asking again. Only the explanation changed.
public sealed partial class StartupPresentationTests
{
    private static readonly WinGetPackage Rc22Player = new()
    {
        Id = "Fixture.Player", Name = "RC22 Player", Source = "winget", InstalledVersion = "1.0", AvailableVersion = "2.0",
    };

    private static string Rc22UpdateReason(string name, int position, int total) =>
        LocalizationService.Source("Message.Uninstaller.UpdateRunningItem",
            LocalizationService.Source("UpdateOperation.QueuePosition", name, position, total));

    [Fact]
    public void Rc22_the_update_reason_translates_the_queue_position_but_not_the_app_name()
    {
        var english = System.Globalization.CultureInfo.GetCultureInfo(LocalizationService.English);
        string En(string key) => LocalizationService.Resources.GetString(key, english)!;
        const string name = "Gerenciador de Arquivos 2.0. Os recursos";
        var expected = string.Format(english, En("Message.Uninstaller.UpdateRunningItem"),
            string.Format(english, En("UpdateOperation.QueuePosition"), name, 1, 3));
        Assert.Equal(expected, PresentationText.Translate(Rc22UpdateReason(name, 1, 3), english));
        Assert.Equal(En("Message.Uninstaller.UpdateRunning"),
            PresentationText.Translate(LocalizationService.Source("Message.Uninstaller.UpdateRunning"), english));
    }

    [Theory]
    [InlineData("Downloading https://example.invalid/editor.msi", "UpdateOperation.Downloading", false)]
    [InlineData("Successfully verified installer hash", "UpdateOperation.Verifying", false)]
    [InlineData("Starting package install...", "UpdateOperation.Installing", false)]
    [InlineData("Downloading https://example.invalid/player.exe", "UpdateOperation.Downloading", true)]
    [InlineData("Baixando https://example.invalid/player.exe", "UpdateOperation.Downloading", true)]
    [InlineData("Starting package install...", "UpdateOperation.Installing", true)]
    public Task Rc22_every_update_phase_keeps_app_changes_reserved_with_a_concrete_reason(string line, string phase,
        bool differentApplication) => WpfTestThread.Run(async () =>
    {
        Assert.Equal(phase, WinGetService.FindProgressPhase(line));
        var fixture = await ConcurrentModules.CreateAsync(differentApplication ? [Rc22Player] : null);
        var main = fixture.Main;
        var held = fixture.WinGet.Run;
        fixture.WinGet.Run = (package, control, token) =>
        {
            fixture.WinGet.Output!(line);
            return held(package, control, token);
        };
        var changes = 0;
        main.Uninstallers.UninstallSelectedCommand.CanExecuteChanged += (_, _) => changes++;
        var update = fixture.Start("update");
        Task inventory = Task.CompletedTask;
        try
        {
            await fixture.WaitForAsync("update");
            var reason = Rc22UpdateReason(differentApplication ? Rc22Player.Name : "RC20 Editor", 1, 1);
            Assert.Equal(reason, main.Uninstallers.UninstallSelectedDisabledReason);
            Assert.False(main.Uninstallers.UninstallSelectedCommand.CanExecute(null));
            Assert.True(changes > 0);
            // The service refuses as well, without leaving a reservation behind.
            Assert.False(main.Updates.TryReservePackageChange(PackageChangeKind.Uninstall, "RC20 Editor", out var refused));
            Assert.Null(refused);
            Assert.False(main.Updates.HasExternalReservation);
            // Repairs share the reservation and its reason; diagnostics stay available (RC.20).
            Assert.Equal(reason, main.Maintenance.ToolDisabledReason(fixture.Tool("sfc_scannow")));
            Assert.All(CompatibleMaintenance, key => Assert.True(main.Maintenance.RunToolCommand.CanExecute(fixture.Tool(key)), key));

            // Reading, searching, selecting and the read-only residue preview are independent of the reservation.
            fixture.Navigate("uninstall");
            main.Uninstallers.SearchText = "RC20";
            main.Uninstallers.SelectedRow = Assert.Single(main.Uninstallers.Catalog);
            main.Uninstallers.AllSelected = false;
            main.Uninstallers.AllSelected = true;
            Assert.Equal(1, main.Uninstallers.SelectedCount);
            Assert.True(main.Uninstallers.AnalyzeResiduesCommand.CanExecute(null));
            Assert.False(main.Uninstallers.CanOpenManualResidue); // The removal window still changes files.
            inventory = fixture.Start("uninstall scan");
            await fixture.WaitForAsync("uninstall scan");
            Assert.True(main.Updates.IsUpdating && main.Uninstallers.IsScanning);
            fixture.Release("uninstall scan");
            await inventory;
            Assert.True(main.Updates.IsUpdating);
            Assert.False(fixture.Token("update").IsCancellationRequested);
            Assert.False(main.Uninstallers.UninstallSelectedCommand.CanExecute(null));
            Assert.False(fixture.Window.CanCloseForUpdate);
        }
        finally
        {
            fixture.ReleaseAll();
            await Task.WhenAll(update, inventory);
        }

        Assert.False(main.Updates.BlocksPackageChanges);
        main.Uninstallers.AllSelected = true;
        Assert.Null(main.Uninstallers.UninstallSelectedDisabledReason);
        Assert.True(main.Uninstallers.UninstallSelectedCommand.CanExecute(null));
        await fixture.Start("uninstall");
        var history = await fixture.History.RecentAsync(10);
        Assert.Contains(history, record => record.Type == HistoryType.Update && record.Status == HistoryStatus.Success);
        Assert.Contains(history, record => record.Type == HistoryType.Uninstall && record.Status == HistoryStatus.Success);
        Assert.True(fixture.Window.CanCloseForUpdate);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Rc22_an_active_uninstall_refuses_update_batches_but_not_the_update_search(bool differentApplication) =>
        WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync(differentApplication ? [Rc22Player] : null);
        var main = fixture.Main;
        var uninstall = fixture.Start("uninstall");
        Task search = Task.CompletedTask;
        try
        {
            await fixture.WaitForAsync("uninstall");
            fixture.Navigate("update");
            Assert.Equal(LocalizationService.Source("Message.PackageAction.UninstallRunning"), main.Updates.UpdateSelectedDisabledReason);
            await main.Updates.UpdateSelectedCommand.ExecuteAsync(null);
            Assert.Empty(fixture.WinGet.Launched);
            search = fixture.Start("update scan");
            await fixture.WaitForAsync("update scan");
            Assert.True(main.Uninstallers.IsUninstalling && main.Updates.IsScanning);
            fixture.Release("update scan");
            await search;
            Assert.True(main.Uninstallers.IsUninstalling);
            Assert.False(fixture.Token("uninstall").IsCancellationRequested);
        }
        finally
        {
            fixture.ReleaseAll();
            await Task.WhenAll(uninstall, search);
        }
        main.Updates.AllSelected = true;
        Assert.True(main.Updates.UpdateSelectedCommand.CanExecute(null));
        await fixture.Start("update");
        Assert.Single(fixture.WinGet.Launched);
    });

    [Fact]
    public Task Rc22_an_update_search_leaves_uninstall_available_in_both_orders() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync([Rc22Player]);
        var main = fixture.Main;
        var search = fixture.Start("update scan");
        Task uninstall = Task.CompletedTask;
        try
        {
            await fixture.WaitForAsync("update scan");
            Assert.False(main.Updates.BlocksPackageChanges);
            Assert.Null(main.Uninstallers.UninstallSelectedDisabledReason);
            uninstall = fixture.Start("uninstall");
            await fixture.WaitForAsync("uninstall");
            Assert.True(main.Updates.IsScanning && main.Uninstallers.IsUninstalling);
            fixture.Release("uninstall");
            await uninstall;
            Assert.True(main.Updates.IsScanning);
            Assert.False(fixture.Token("update scan").IsCancellationRequested);
        }
        finally
        {
            fixture.ReleaseAll();
            await Task.WhenAll(search, uninstall);
        }
        Assert.Contains(await fixture.History.RecentAsync(10),
            record => record.Type == HistoryType.Uninstall && record.Status == HistoryStatus.Success);
    });

    [Fact]
    public Task Rc22_the_reason_follows_the_queue_and_reevaluates_the_uninstall_command() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync([new WinGetPackage
        {
            Id = "Fixture.Editor", Name = "RC20 Editor", Source = "winget", InstalledVersion = "1.0", AvailableVersion = "2.0",
        }, Rc22Player]);
        var main = fixture.Main;
        main.Updates.AllSelected = true;
        var gates = new[] { new HeldOperation(), new HeldOperation() };
        var names = new List<string>();
        fixture.WinGet.Run = (package, control, token) =>
        {
            control.RootIdentity = new(int.MaxValue, names.Count + 1);
            names.Add(package.Name);
            return gates[names.Count - 1].RunAsync(token);
        };
        var changes = 0;
        main.Uninstallers.UninstallSelectedCommand.CanExecuteChanged += (_, _) => changes++;
        var update = fixture.Start("update");
        try
        {
            await gates[0].Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
            Assert.Equal(Rc22UpdateReason(names[0], 1, 2), main.Uninstallers.UninstallSelectedDisabledReason);
            var before = changes;
            gates[0].Release.TrySetResult(false);
            await gates[1].Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
            Assert.Equal(Rc22UpdateReason(names[1], 2, 2), main.Uninstallers.UninstallSelectedDisabledReason);
            Assert.True(changes > before);
            Assert.False(main.Uninstallers.UninstallSelectedCommand.CanExecute(null));
            before = changes;
            gates[1].Release.TrySetResult(false);
            await update;
            Assert.True(changes > before);
        }
        finally
        {
            foreach (var gate in gates) gate.Release.TrySetResult(false);
            fixture.ReleaseAll();
            await update;
        }
        Assert.Equal(2, names.Distinct().Count());
        Assert.Null(main.Uninstallers.UninstallSelectedDisabledReason);
        Assert.True(main.Uninstallers.UninstallSelectedCommand.CanExecute(null));
    });

    [Fact]
    public Task Rc22_stopping_the_queue_keeps_the_reservation_until_the_running_item_returns() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync([Rc22Player]);
        var main = fixture.Main;
        var held = new HeldOperation();
        fixture.WinGet.Run = async (_, control, token) =>
        {
            control.RootIdentity = new(int.MaxValue, 1);
            await held.RunAsync(token);
            return new ProcessRunResult { Cancelled = true, ExitCode = 1602, Observation = WinGetOperationFixture.Complete };
        };
        var update = fixture.Start("update");
        try
        {
            var token = await held.Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
            main.Updates.CancelUpdateCommand.Execute(null);
            Assert.True(token.IsCancellationRequested);
            // A stop request is not a release: the installer may still be running.
            Assert.True(main.Updates.IsUpdating);
            Assert.False(main.Uninstallers.UninstallSelectedCommand.CanExecute(null));
            Assert.False(main.Updates.TryReservePackageChange(PackageChangeKind.Uninstall, "RC20 Editor", out var refused));
            Assert.Null(refused);
        }
        finally
        {
            held.Release.TrySetResult(false);
            fixture.ReleaseAll();
            await update;
        }
        Assert.False(main.Updates.HasInterruptedUpdate);
        Assert.Null(main.Uninstallers.UninstallSelectedDisabledReason);
        Assert.True(main.Uninstallers.UninstallSelectedCommand.CanExecute(null));
        Assert.Equal(HistoryStatus.Cancelled, Assert.Single(await fixture.History.RecentAsync(10)).Status);
    });

    [Fact]
    public Task Rc22_a_delegated_installer_still_running_keeps_the_uncertain_receipt() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync([Rc22Player]);
        var main = fixture.Main;
        fixture.WinGet.Run = (_, control, _) =>
        {
            control.RootIdentity = new(int.MaxValue, 1);
            return Task.FromResult(new ProcessRunResult
            {
                ExitCode = 0, Observation = new(ControlledProcessState.Exited, DelegatedProcessState.KnownActive),
            });
        };
        await fixture.Start("update");
        Assert.True(main.Updates.HasInterruptedUpdate);
        Assert.False(main.Updates.IsUpdating);
        Assert.NotNull(main.Uninstallers.PendingRecoveryNotice);
        Assert.StartsWith(main.Uninstallers.PendingRecoveryNotice!, main.Uninstallers.UninstallSelectedDisabledReason);
        Assert.False(main.Uninstallers.UninstallSelectedCommand.CanExecute(null));
        Assert.False(main.Updates.TryReservePackageChange(PackageChangeKind.Uninstall, "RC20 Editor", out var refused));
        Assert.Null(refused);
        Assert.True(main.Uninstallers.RefreshCommand.CanExecute(null));
        Assert.True(main.Updates.RefreshCommand.CanExecute(null));
        // The delegated process may be using DISM: servicing diagnostics wait, CHKDSK and Flush DNS do not (RC.20).
        Assert.False(main.Maintenance.RunToolCommand.CanExecute(fixture.Tool("sfc_verifyonly")));
        Assert.True(main.Maintenance.RunToolCommand.CanExecute(fixture.Tool("chkdsk_scan")));
        Assert.True(main.Maintenance.RunToolCommand.CanExecute(fixture.Tool("flushdns")));
        Assert.True(fixture.Window.CanCloseNormally);
    });

    [Fact]
    public async Task Rc22_update_batches_and_uninstall_receipts_race_for_a_single_reservation()
    {
        var settings = new TestSettings();
        var store = new WinGetInterruptionStore(settings.DataDirectory, () => null);
        for (var round = 0; round < 8; round++)
        {
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var attempts = Enumerable.Range(0, 16).Select(index => Task.Run(async () =>
            {
                await start.Task;
                try
                {
                    return index % 2 == 0 ? (IDisposable)store.BeginBatch() : store.BeginExternal(PackageChangeKind.Uninstall, "RC20 Editor");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
            })).ToArray();
            start.SetResult();
            var winner = Assert.Single(await Task.WhenAll(attempts), acquired => acquired is not null)!;
            Assert.Throws<IOException>(() => store.BeginBatch());
            if (winner is WinGetInterruptionStore.Receipt receipt) receipt.Clear();
            winner.Dispose();
            Assert.False(store.HasReceipt);
        }
        using var released = store.BeginBatch();
    }
}
