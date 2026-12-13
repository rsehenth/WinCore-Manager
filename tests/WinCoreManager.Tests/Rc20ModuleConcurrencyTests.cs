using System.IO;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed partial class StartupPresentationTests
{
    [Theory]
    [InlineData("maintenance", "uninstall")]
    [InlineData("maintenance", "update")]
    [InlineData("uninstall", "maintenance")]
    [InlineData("uninstall", "update scan")]
    [InlineData("update", "maintenance")]
    [InlineData("update", "uninstall scan")]
    public Task Rc20_each_direction_can_navigate_and_start_compatible_work(string first, string second) =>
        WpfTestThread.Run(async () =>
        {
            var fixture = await ConcurrentModules.CreateAsync();
            var primary = fixture.Start(first);
            try
            {
                await fixture.WaitForAsync(first);
                var other = fixture.Start(second);
                await fixture.WaitForAsync(second);
                Assert.False(primary.IsCompleted);
                Assert.False(other.IsCompleted);
                Assert.True(fixture.IsActive(first));
                Assert.True(fixture.IsActive(second));
                fixture.Navigate(first);
                fixture.Navigate(second);
                Assert.False(fixture.Token(first).IsCancellationRequested);
                Assert.False(fixture.Token(second).IsCancellationRequested);
                Assert.False(fixture.Window.CanCloseForUpdate);
                fixture.Release(second);
                await other;
                Assert.False(fixture.IsActive(second));
                Assert.True(fixture.IsActive(first));
                Assert.False(fixture.Window.CanCloseNormally);
            }
            finally
            {
                fixture.ReleaseAll();
                await primary;
            }
            Assert.True(fixture.Window.CanCloseNormally);
            Assert.True(fixture.Window.CanCloseForUpdate);
        });

    [Fact]
    public Task Rc20_close_waits_for_both_observed_operations() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var window = fixture.Window;
        window.ChooseCloseAction = _ => ShutdownPlan.CancelAndClose;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        var maintenance = fixture.Start("maintenance");
        var uninstall = fixture.Start("uninstall");
        try
        {
            await Task.WhenAll(fixture.WaitForAsync("maintenance"), fixture.WaitForAsync("uninstall"));
            window.Close();
            Assert.False(closed.Task.IsCompleted);
            fixture.Release("maintenance");
            await maintenance;
            await System.Windows.Threading.Dispatcher.Yield();
            Assert.False(closed.Task.IsCompleted);
            fixture.Release("uninstall");
            await uninstall;
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            fixture.ReleaseAll();
            await Task.WhenAll(maintenance, uninstall);
            if (!closed.Task.IsCompleted) window.Close();
        }
    });

    [Fact]
    public Task Rc20_three_modules_cancel_independently_and_persist_failure_and_success() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var maintenance = fixture.Start("maintenance");
        var update = fixture.Start("update");
        var inventory = fixture.Start("uninstall scan");
        try
        {
            await Task.WhenAll(fixture.WaitForAsync("maintenance"), fixture.WaitForAsync("update"),
                fixture.WaitForAsync("uninstall scan"));
            var token = fixture.Token("maintenance");
            await fixture.Main.Maintenance.CancelCommand.ExecuteAsync(null);
            Assert.True(token.IsCancellationRequested);
            Assert.False(fixture.Token("update").IsCancellationRequested);
            Assert.False(fixture.Token("uninstall scan").IsCancellationRequested);
            Assert.True(fixture.Main.Maintenance.IsRunning);
            fixture.Release("maintenance", failure: true);
            await maintenance;
            Assert.True(fixture.Main.Updates.IsUpdating);
            Assert.True(fixture.Main.Uninstallers.IsScanning);
            Assert.False(fixture.Window.CanCloseForUpdate);
        }
        finally
        {
            fixture.ReleaseAll();
            await Task.WhenAll(maintenance, update, inventory);
        }
        var history = await fixture.History.RecentAsync(10);
        Assert.Contains(history, record => record.Type == HistoryType.Maintenance && record.Status == HistoryStatus.Failure);
        Assert.Contains(history, record => record.Type == HistoryType.Update && record.Status == HistoryStatus.Success);
        Assert.True(fixture.Window.CanCloseForUpdate);
    });

    [Fact]
    public Task Rc20_equivalent_msi_and_winget_targets_conflict_and_need_a_new_command() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var uninstall = fixture.Start("uninstall");
        try
        {
            await fixture.WaitForAsync("uninstall");
            fixture.Navigate("update");
            Assert.Equal(1, fixture.Main.Updates.SelectedCount);
            Assert.True(fixture.Main.Updates.RefreshCommand.CanExecute(null));
            Assert.Equal(LocalizationService.Source("Message.PackageAction.UninstallRunning"),
                fixture.Main.Updates.UpdateSelectedDisabledReason);
            await fixture.Main.Updates.UpdateSelectedCommand.ExecuteAsync(null);
            Assert.False(fixture.Entered("update"));
            Assert.False(fixture.Main.Maintenance.RunFullRepairCommand.CanExecute(null));
            Assert.NotNull(fixture.Main.Maintenance.PackageOperationDisabledReason);
            fixture.Main.Uninstallers.CancelUninstallCommand.Execute(null);
            Assert.True(fixture.Token("uninstall").IsCancellationRequested);
            Assert.False(fixture.Main.Updates.UpdateSelectedCommand.CanExecute(null));
        }
        finally
        {
            fixture.ReleaseAll();
            await uninstall;
        }
        Assert.False(fixture.Entered("update"));
        Assert.True(fixture.Main.Updates.UpdateSelectedCommand.CanExecute(null));
        await fixture.Start("update");
        Assert.True(fixture.Entered("update"));
        Assert.Equal(2, (await fixture.History.RecentAsync(10)).Count);
    });

    [Fact]
    public Task Rc20_cancelling_an_update_scan_leaves_maintenance_and_uninstall_active() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var maintenance = fixture.Start("maintenance");
        var uninstall = fixture.Start("uninstall");
        var scan = fixture.Start("update scan");
        try
        {
            await Task.WhenAll(fixture.WaitForAsync("maintenance"), fixture.WaitForAsync("uninstall"),
                fixture.WaitForAsync("update scan"));
            fixture.Main.Updates.CancelUpdateCommand.Execute(null);
            Assert.True(fixture.Token("update scan").IsCancellationRequested);
            Assert.False(fixture.Token("maintenance").IsCancellationRequested);
            Assert.False(fixture.Token("uninstall").IsCancellationRequested);
            fixture.Release("update scan");
            await scan;
            Assert.True(fixture.Main.Maintenance.IsRunning && fixture.Main.Uninstallers.IsUninstalling);
            Assert.False(fixture.Main.Updates.IsBusy);
        }
        finally
        {
            fixture.ReleaseAll();
            await Task.WhenAll(maintenance, uninstall, scan);
        }
    });

    [Fact]
    public Task Rc20_uncertain_update_failure_retains_only_the_conflicting_resource() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.FaultUpdateAfterLaunch();
        await fixture.Start("update");
        Assert.True(fixture.Main.Updates.HasInterruptedUpdate);
        Assert.False(fixture.Main.Uninstallers.UninstallSelectedCommand.CanExecute(null));
        Assert.True(fixture.Main.Uninstallers.RefreshCommand.CanExecute(null));
        Assert.True(fixture.Main.Updates.RefreshCommand.CanExecute(null));
        Assert.False(fixture.Main.Maintenance.RunFullRepairCommand.CanExecute(null));
        Assert.True(fixture.Window.CanCloseNormally);
        Assert.False(fixture.Window.CanCloseForUpdate);
        Assert.Equal(HistoryStatus.Interrupted, Assert.Single(await fixture.History.RecentAsync(10)).Status);
        fixture.Release("maintenance");
        await fixture.Start("maintenance");
        Assert.True(fixture.Entered("maintenance"));
    });

    [Fact]
    public Task Rc20_full_repair_owns_the_lock_through_both_phases_and_cancellation() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var dism = new HeldOperation();
        var sfc = new HeldOperation();
        PackageChangeReservation? reservation = null;
        var reserve = fixture.Main.Maintenance.TryReservePackageChange!;
        fixture.Main.Maintenance.TryReservePackageChange = (PackageChangeKind kind, string target, out PackageChangeReservation? lease) =>
        {
            var allowed = reserve(kind, target, out lease);
            reservation = lease;
            return allowed;
        };
        fixture.Maintenance.ExecutorOverride = (_, arguments, token) =>
        {
            var first = arguments.Contains("/RestoreHealth", StringComparison.Ordinal);
            reservation!.Control.RootIdentity = new(int.MaxValue, first ? 1 : 2);
            return (first ? dism : sfc).RunAsync(token);
        };
        fixture.Main.Maintenance.CancelConfirmHandler = (_, _) => Task.FromResult(true);
        var run = fixture.Main.Maintenance.RunFullRepairCommand.ExecuteAsync(null);
        try
        {
            var dismToken = await dism.Started.Task;
            var other = fixture.Start("uninstall scan");
            await fixture.WaitForAsync("uninstall scan");
            Assert.True(fixture.Main.Updates.RefreshCommand.CanExecute(null));
            Assert.False(fixture.Main.Updates.UpdateSelectedCommand.CanExecute(null));
            Assert.False(fixture.Main.Maintenance.RunToolCommand.CanExecute(MaintenanceService.Tools.First()));
            fixture.Release("uninstall scan");
            await other;
            dism.Release.TrySetResult(false);
            var sfcToken = await sfc.Started.Task;
            Assert.Equal(dismToken, sfcToken);
            Assert.False(fixture.Main.Uninstallers.UninstallSelectedCommand.CanExecute(null));
            Assert.False(fixture.Main.Updates.UpdateSelectedCommand.CanExecute(null));
            Assert.False(fixture.Main.Updates.TryReservePackageChange(out _));
            await fixture.Main.Maintenance.CancelCommand.ExecuteAsync(null);
            Assert.True(sfcToken.IsCancellationRequested);
            Assert.False(fixture.Main.Updates.TryReservePackageChange(out _));
        }
        finally
        {
            dism.Release.TrySetResult(false);
            sfc.Release.TrySetResult(false);
            fixture.ReleaseAll();
            await run;
        }
        Assert.True(fixture.Main.Updates.UpdateSelectedCommand.CanExecute(null));
        Assert.True(fixture.Window.CanCloseForUpdate);
        Assert.Equal(2, (await fixture.History.RecentAsync(10)).Count(record => record.Type == HistoryType.Maintenance));
    });

    [Fact]
    public Task Rc20_summary_reports_confirmed_restart_without_advancing_the_repair() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var maintenance = fixture.Main.Maintenance;
        PackageChangeReservation? reservation = null;
        var reserve = maintenance.TryReservePackageChange!;
        maintenance.TryReservePackageChange = (PackageChangeKind kind, string target, out PackageChangeReservation? lease) =>
        {
            var allowed = reserve(kind, target, out lease);
            reservation = lease;
            return allowed;
        };
        var calls = 0;
        fixture.Maintenance.ExecutorOverride = (_, _, _) =>
        {
            ++calls;
            reservation!.Control.RootIdentity = new(int.MaxValue, 1);
            return Task.FromResult(new ProcessRunResult
            {
                ExitCode = 3010,
                Observation = new(ControlledProcessState.Exited, DelegatedProcessState.Possible),
                Output = ["The restore operation completed successfully."],
            });
        };

        await maintenance.RunFullRepairCommand.ExecuteAsync(null);

        Assert.Equal(1, calls);
        Assert.True(maintenance.Summary.Diagnostic.RestartRequired);
        Assert.Equal(maintenance.SummaryDisplay.Status.Keys, Assert.IsType<LocalizedMessages>(maintenance.StatusPresentation).Keys);
        Assert.Collection(maintenance.Summary.Phases,
            phase => Assert.Equal(MaintenanceFinding.DismRestored, phase.Diagnostic.Finding),
            phase => Assert.Equal(MaintenanceFinding.NotRun, phase.Diagnostic.Finding));
        var record = Assert.Single(await fixture.History.RecentAsync(10));
        Assert.Equal(HistoryStatus.Interrupted, record.Status);
        Assert.Equal(3010, record.ExitCode);
    });

    [Fact]
    public async Task Rc20_history_writes_concurrently_without_mixing_modules()
    {
        var history = new HistoryService(new TestSettings());
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var types = new[] { HistoryType.Maintenance, HistoryType.Uninstall, HistoryType.Update };
        var pending = Enumerable.Range(0, 60).Select(async number =>
        {
            await start.Task;
            var kind = types[number % types.Length];
            await history.AddAsync(new HistoryRecord { Type = kind, Target = $"Item {number}", Message = kind.ToString() });
        }).ToArray();
        start.SetResult();
        await Task.WhenAll(pending);
        var entries = await history.RecentAsync(60);
        Assert.Equal(60, entries.Count);
        Assert.Equal(60, entries.Select(x => x.Target).Distinct().Count());
        Assert.All(entries, record => Assert.Equal(record.Type.ToString(), record.Message));
        Assert.All(types, type => Assert.Equal(20, entries.Count(record => record.Type == type)));
    }

    [Fact]
    public async Task Rc20_an_acquisition_failure_or_old_owner_cannot_hold_or_release_a_successor()
    {
        var settings = new TestSettings();
        var store = new WinGetInterruptionStore(settings.DataDirectory, () => throw new IOException("Before launch"));
        Assert.Throws<IOException>(() => store.BeginExternal(PackageChangeKind.Uninstall, "MSI"));
        var healthy = new WinGetInterruptionStore(settings.DataDirectory);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var winner = new TaskCompletionSource<WinGetInterruptionStore.BatchLease>(TaskCreationOptions.RunContinuationsAsynchronously);
        var results = Enumerable.Range(0, 16).Select(async _ =>
        {
            await start.Task;
            try
            {
                var acquired = healthy.BeginBatch();
                if (winner.TrySetResult(acquired)) return true;
                acquired.Dispose();
                return false;
            }
            catch (IOException) { return false; }
        }).ToArray();
        start.SetResult();
        Assert.Single(await Task.WhenAll(results), acquired => acquired);
        var batch = await winner.Task;
        batch.Dispose();
        using var next = healthy.BeginBatch();
        batch.Dispose();
        Assert.Throws<IOException>(() => healthy.AcquireLease());
        Assert.Throws<InvalidOperationException>(() => healthy.Open(batch));
    }

    private sealed class HeldOperation
    {
        public TaskCompletionSource<CancellationToken> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ProcessRunResult> RunAsync(CancellationToken token)
        {
            Started.TrySetResult(token);
            return new ProcessRunResult
            {
                ExitCode = await Release.Task ? 7 : 0,
                Observation = WinGetOperationFixture.Complete,
            };
        }
    }

    private sealed class ConcurrentModules : IProgramInventoryService, IUninstallExecutor
    {
        private static readonly string[] Operations = ["maintenance", "uninstall", "uninstall scan", "update", "update scan", "residue scan"];
        private static readonly InstalledProgram Msi = UninstallerSelectionTests.SyntheticMsi("RC20 Editor");
        private readonly Dictionary<string, HeldOperation> _gates = Operations.ToDictionary(key => key, _ => new HeldOperation());
        private bool _holdInventory;

        private ConcurrentModules(Services.Sounds.ISoundService? sounds = null)
        {
            var shell = Shell = new ScreenFixture();
            History = new HistoryService(shell.Settings);
            Maintenance = new MaintenanceService(History) { ExecutorOverride = (_, _, token) => _gates["maintenance"].RunAsync(token) };
            WinGet = new WinGetOperationFixture(1)
            {
                Packages = [new WinGetPackage { Id = "Fixture.Editor", Name = Msi.Name, Source = "winget", InstalledVersion = "1.0", AvailableVersion = "2.0" }],
                Run = async (_, control, token) =>
                {
                    control.RootIdentity = new(int.MaxValue, 1);
                    return await _gates["update"].RunAsync(token);
                },
            };
            Main = shell.CreateMain(WinGet, History, this, executor: this, maintenanceService: Maintenance, sounds: sounds);
            Window = new MainWindow(Main);
        }

        public MainViewModel Main { get; }
        public ScreenFixture Shell { get; }
        public static InstalledProgram EditorProgram => Msi;
        /// <summary>Replaces the inventory the next scans read (version changes, external removal).</summary>
        public IReadOnlyList<InstalledProgram>? Programs { get; set; }
        public MainWindow Window { get; }
        public MaintenanceService Maintenance { get; }
        public HistoryService History { get; }
        public WinGetOperationFixture WinGet { get; }

        // Etapa 3 used only Flush DNS here, the one tool that never reserved anything, which hid the SFC/DISM/CHKDSK block.
        public string MaintenanceTool { get; set; } = "flushdns";
        public MaintenanceToolDef Tool(string key) => MaintenanceService.Tools.Single(tool => tool.Key == key);

        // A repair that reserves packages advances only after its root identity is persisted, as in production.
        public void OwnMaintenanceProcess()
        {
            PackageChangeReservation? reservation = null;
            var reserve = Main.Maintenance.TryReservePackageChange!;
            Main.Maintenance.TryReservePackageChange = (PackageChangeKind kind, string target, out PackageChangeReservation? lease) =>
            {
                var allowed = reserve(kind, target, out lease);
                reservation = lease;
                return allowed;
            };
            Maintenance.ExecutorOverride = (_, _, token) =>
            {
                if (reservation is not null) reservation.Control.RootIdentity = new(int.MaxValue, 1);
                return _gates["maintenance"].RunAsync(token);
            };
        }

        public static async Task<ConcurrentModules> CreateAsync(IReadOnlyList<WinGetPackage>? updates = null,
            Services.Sounds.ISoundService? sounds = null)
        {
            var fixture = new ConcurrentModules(sounds);
            if (updates is not null) fixture.WinGet.Packages = updates;
            await fixture.Main.Uninstallers.LoadCommand.ExecuteAsync(null);
            await fixture.Main.Updates.LoadCommand.ExecuteAsync(null);
            fixture.Main.Uninstallers.AllSelected = true;
            fixture.Main.Updates.AllSelected = true;
            fixture.Main.Maintenance.ConfirmHandler = _ => Task.FromResult(true);
            fixture.Main.Uninstallers.ConfirmHandler = _ => Task.FromResult(true);
            fixture.Main.Updates.ReviewBatch = _ => true;
            return fixture;
        }

        public void Navigate(string operation)
        {
            var target = operation.StartsWith("uninstall", StringComparison.Ordinal) || operation == "residue scan" ? (ViewModelBase)Main.Uninstallers
                : operation.StartsWith("update", StringComparison.Ordinal) ? Main.Updates : Main.Maintenance;
            Main.NavItems.Single(item => ReferenceEquals(item.ViewModel, target)).IsSelected = true;
            Assert.Same(target, Main.CurrentViewModel);
        }

        public Task Start(string operation)
        {
            Navigate(operation);
            switch (operation)
            {
                case "maintenance": return Main.Maintenance.RunToolCommand.ExecuteAsync(Tool(MaintenanceTool));
                case "uninstall": return Main.Uninstallers.UninstallSelectedCommand.ExecuteAsync(null);
                case "update": return Main.Updates.UpdateSelectedCommand.ExecuteAsync(null);
                case "uninstall scan":
                    _holdInventory = true;
                    return Main.Uninstallers.RefreshCommand.ExecuteAsync(null);
                case "update scan":
                    WinGet.ObserveListUpdates = async token => { await _gates["update scan"].RunAsync(token); };
                    return Main.Updates.RefreshCommand.ExecuteAsync(null);
                case "residue scan":
                    Main.Uninstallers.SelectedRow = Main.Uninstallers.Catalog.First();
                    Main.Uninstallers.ShowResidueScanHandler = async _ => await _gates["residue scan"].RunAsync(CancellationToken.None);
                    return Main.Uninstallers.OpenResidueScanCommand.ExecuteAsync(null);
                default: throw new ArgumentException(operation);
            }
        }

        public bool IsActive(string operation) => operation switch
        {
            "maintenance" => Main.Maintenance.IsRunning,
            "uninstall" => Main.Uninstallers.IsUninstalling,
            "update" => Main.Updates.IsUpdating,
            "uninstall scan" => Main.Uninstallers.IsScanning,
            "update scan" => Main.Updates.IsScanning,
            "residue scan" => Entered(operation) && !_gates[operation].Release.Task.IsCompleted,
            _ => throw new ArgumentException(operation),
        };

        public Task WaitForAsync(string operation) => _gates[operation].Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
        public bool Entered(string operation) => _gates[operation].Started.Task.IsCompleted;
        public CancellationToken Token(string operation) => _gates[operation].Started.Task.Result;
        public void Release(string operation, bool failure = false) => _gates[operation].Release.TrySetResult(failure);
        public void ReleaseAll() { foreach (var operation in Operations) Release(operation); }

        public void FaultUpdateAfterLaunch() => WinGet.Run = (_, control, _) =>
        {
            control.RootIdentity = new(int.MaxValue, 1);
            return Task.FromException<ProcessRunResult>(new IOException("Observation failed after process creation."));
        };

        public async Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default)
        {
            if (_holdInventory) await _gates["uninstall scan"].RunAsync(cancellationToken);
            return Programs ?? [Msi];
        }

        public async Task<UninstallExecutionResult> ExecuteAsync(UninstallPlan plan, Action<string>? onOutputLine,
            CancellationToken cancellationToken)
        {
            var run = await _gates["uninstall"].RunAsync(cancellationToken);
            return new UninstallExecutionResult { Program = plan.Program, Outcome = UninstallOutcome.Success, ExitCode = run.ExitCode };
        }
    }
}
