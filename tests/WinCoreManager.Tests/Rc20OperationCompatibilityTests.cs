using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

// Post-homologation fix: compatibility is decided per operation and per resource, never by "Maintenance is busy".
public sealed partial class StartupPresentationTests
{
    private static readonly string[] CompatibleMaintenance = ["sfc_verifyonly", "dism_checkhealth", "dism_scanhealth", "dism_analyzecomponentstore", "chkdsk_scan", "flushdns", "winsock_reset"];
    private static readonly string[] ServicingDiagnostics = ["sfc_verifyonly", "dism_checkhealth", "dism_scanhealth", "dism_analyzecomponentstore"];

    public static TheoryData<string, string, bool> Rc20CompatiblePairs() => new()
    {
        // Representative pairs covering both resource classes (servicing-stack vs independent) in both orders.
        { "sfc_verifyonly", "uninstall", true },
        { "sfc_verifyonly", "update", true },
        { "sfc_verifyonly", "uninstall scan", true },
        { "sfc_verifyonly", "update scan", true },
        { "sfc_verifyonly", "residue scan", true },
        { "sfc_verifyonly", "uninstall", false },
        { "sfc_verifyonly", "update", false },
        { "chkdsk_scan", "uninstall", true },
        { "chkdsk_scan", "update", false },
        { "flushdns", "update scan", false },
    };

    [Theory]
    [InlineData("sfc_verifyonly", true, false)]
    [InlineData("dism_checkhealth", true, false)]
    [InlineData("dism_scanhealth", true, false)]
    [InlineData("dism_analyzecomponentstore", true, false)]
    [InlineData("sfc_scannow", true, true)]
    [InlineData("dism_restorehealth", true, true)]
    [InlineData("dism_restorehealth_local", true, true)]
    [InlineData("dism_startcomponentcleanup", true, true)]
    [InlineData("chkdsk_scan", false, false)]
    [InlineData("flushdns", false, false)]
    [InlineData("winsock_reset", false, false)]
    [InlineData("wmi_verifyrepository", false, false)]
    public void Rc20_each_maintenance_tool_declares_the_resources_it_really_uses(string key, bool servicing, bool packages)
    {
        Assert.Equal(12, MaintenanceService.Tools.Count);
        var tool = MaintenanceService.Tools.Single(item => item.Key == key);
        Assert.Equal(servicing, tool.UsesServicingStack);
        Assert.Equal(packages, tool.SharesPackageChangeResources);
    }

    [Theory]
    [MemberData(nameof(Rc20CompatiblePairs))]
    public Task Rc20_diagnostics_and_application_work_stay_active_together_in_both_orders(string tool, string other,
        bool maintenanceFirst) => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.MaintenanceTool = tool;
        var main = fixture.Main;
        var definition = fixture.Tool(tool);
        var first = maintenanceFirst ? "maintenance" : other;
        var second = maintenanceFirst ? other : "maintenance";
        var primary = fixture.Start(first);
        Task secondary = Task.CompletedTask;
        try
        {
            await fixture.WaitForAsync(first);
            if (maintenanceFirst)
            {
                // The homologation scenario: nothing in the other modules reports Maintenance as a blocker.
                Assert.False(main.Uninstallers.MaintenanceRunning);
                Assert.False(main.Updates.MaintenanceRunning);
                Assert.False(main.Updates.HasExternalReservation);
                Assert.False(main.Uninstallers.ApplicationBusy);
                Assert.Equal(definition.UsesServicingStack ? definition.DisplayName : null, main.ServicingGate.Owner);
                if (other == "uninstall")
                {
                    Assert.Null(main.Uninstallers.UninstallSelectedDisabledReason);
                    Assert.True(main.Uninstallers.UninstallSelectedCommand.CanExecute(null));
                }
                if (other == "update") Assert.Null(main.Updates.UpdateSelectedDisabledReason);
                if (other == "residue scan") Assert.True(main.Uninstallers.CanOpenManualResidue);
            }
            else
            {
                Assert.Null(main.Maintenance.ToolDisabledReason(definition));
                Assert.True(main.Maintenance.RunToolCommand.CanExecute(definition));
            }

            secondary = fixture.Start(second);
            await fixture.WaitForAsync(second);
            Assert.False(primary.IsCompleted);
            Assert.False(secondary.IsCompleted);
            Assert.True(fixture.IsActive(first));
            Assert.True(fixture.IsActive(second));
            Assert.False(fixture.Token(first).IsCancellationRequested);
            Assert.False(fixture.Token(second).IsCancellationRequested);

            fixture.Release(second);
            await secondary;
            Assert.True(fixture.IsActive(first));
            Assert.False(fixture.Token(first).IsCancellationRequested);
        }
        finally
        {
            fixture.ReleaseAll();
            await Task.WhenAll(primary, secondary);
        }
        Assert.Null(main.ServicingGate.Owner);
        Assert.False(main.Updates.HasExternalReservation);
        Assert.False(main.Updates.HasInterruptedUpdate);
        var history = await fixture.History.RecentAsync(10);
        Assert.Contains(history, record => record.Type == HistoryType.Maintenance && record.Status == HistoryStatus.Success);
        if (other is "uninstall" or "update")
            Assert.Contains(history, record => record.Type != HistoryType.Maintenance && record.Status == HistoryStatus.Success);
        Assert.True(fixture.Window.CanCloseNormally);
    });

    [Theory]
    [InlineData("sfc_scannow")]
    [InlineData("dism_restorehealth")]
    public Task Rc20_repairs_block_only_package_changes_and_name_the_repair(string tool) => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.MaintenanceTool = tool;
        fixture.OwnMaintenanceProcess();
        var main = fixture.Main;
        var repair = fixture.Start("maintenance");
        Task inventory = Task.CompletedTask, search = Task.CompletedTask;
        try
        {
            await fixture.WaitForAsync("maintenance");
            var reason = LocalizationService.Source("Message.PackageAction.Maintenance");
            Assert.NotEqual("Aguarde a conclusão da operação de manutenção.", reason);
            Assert.Equal(reason, main.Uninstallers.UninstallSelectedDisabledReason);
            Assert.Equal(reason, main.Updates.UpdateSelectedDisabledReason);
            Assert.False(main.Uninstallers.UninstallSelectedCommand.CanExecute(null));
            Assert.False(main.Updates.UpdateSelectedCommand.CanExecute(null));
            // The service layer refuses too, not only the buttons.
            Assert.False(main.Updates.TryReservePackageChange(PackageChangeKind.Uninstall, "Unity", out var refused));
            Assert.Null(refused);
            Assert.Equal(fixture.Tool(tool).DisplayName, main.ServicingGate.Owner);

            inventory = fixture.Start("uninstall scan");
            search = fixture.Start("update scan");
            await Task.WhenAll(fixture.WaitForAsync("uninstall scan"), fixture.WaitForAsync("update scan"));
            Assert.True(fixture.IsActive("maintenance") && fixture.IsActive("uninstall scan") && fixture.IsActive("update scan"));
            fixture.Release("uninstall scan");
            fixture.Release("update scan");
            await Task.WhenAll(inventory, search);
            Assert.True(fixture.IsActive("maintenance"));
        }
        finally
        {
            fixture.ReleaseAll();
            await Task.WhenAll(repair, inventory, search);
        }
        main.Uninstallers.AllSelected = true;
        main.Updates.AllSelected = true;
        Assert.False(main.Uninstallers.MaintenanceRunning);
        Assert.Null(main.ServicingGate.Owner);
        Assert.True(main.Uninstallers.UninstallSelectedCommand.CanExecute(null));
        Assert.True(main.Updates.UpdateSelectedCommand.CanExecute(null));
    });

    [Fact]
    public Task Rc20_an_active_uninstall_blocks_repairs_but_not_diagnostics() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var uninstall = fixture.Start("uninstall");
        try
        {
            await fixture.WaitForAsync("uninstall");
            var maintenance = fixture.Main.Maintenance;
            foreach (var key in new[] { "sfc_scannow", "dism_restorehealth" })
            {
                Assert.False(maintenance.RunToolCommand.CanExecute(fixture.Tool(key)));
                Assert.Equal(LocalizationService.Source("Message.PackageAction.UninstallRunning"), maintenance.ToolDisabledReason(fixture.Tool(key)));
            }
            Assert.False(maintenance.RunFullRepairCommand.CanExecute(null));
            Assert.All(CompatibleMaintenance, key => Assert.True(maintenance.RunToolCommand.CanExecute(fixture.Tool(key)), key));
        }
        finally
        {
            fixture.ReleaseAll();
            await uninstall;
        }
    });

    [Theory]
    [InlineData("sfc_verifyonly")]
    [InlineData("dism_checkhealth")]
    [InlineData("dism_scanhealth")]
    public Task Rc20_servicing_diagnostics_exclude_only_application_work_that_runs_dism(string tool) => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.MaintenanceTool = tool;
        var main = fixture.Main;
        var framework = main.ServicingGate.Around(main.Updates.TryReservePackageChange, ".NET Framework 3.5");
        var diagnostic = fixture.Start("maintenance");
        try
        {
            await fixture.WaitForAsync("maintenance");
            Assert.False(framework(PackageChangeKind.AppInstall, "NetFx3", out var refused));
            Assert.Null(refused);
            var appx = main.Uninstallers.ReserveFor([Plan(UninstallMethod.CurrentUserAppx)], "Calculator", main.Updates.TryReservePackageChange)!;
            Assert.False(appx(PackageChangeKind.Uninstall, "Calculator", out refused));
            Assert.Null(refused);
            Assert.False(main.Updates.HasExternalReservation);
            Assert.Equal(fixture.Tool(tool).DisplayName, main.ServicingGate.Owner);

            // An ordinary uninstaller never takes the servicing gate.
            var win32 = main.Uninstallers.ReserveFor([Plan(UninstallMethod.Executable)], "Unity", main.Updates.TryReservePackageChange)!;
            Assert.True(win32(PackageChangeKind.Uninstall, "Unity", out var lease));
            Assert.NotNull(lease);
            await lease!.CompleteAsync();
            lease.Dispose();
            Assert.True(fixture.IsActive("maintenance"));
            Assert.Equal(fixture.Tool(tool).DisplayName, main.ServicingGate.Owner);
        }
        finally
        {
            fixture.ReleaseAll();
            await diagnostic;
        }
        Assert.Null(main.ServicingGate.Owner);
        Assert.True(framework(PackageChangeKind.AppInstall, "NetFx3", out var granted));
        Assert.Equal(".NET Framework 3.5", main.ServicingGate.Owner);
        await granted!.CompleteAsync();
        granted.Dispose();
        Assert.Null(main.ServicingGate.Owner);
        Assert.False(main.Updates.HasExternalReservation);
    });

    [Fact]
    public Task Rc20_application_work_using_dism_holds_servicing_diagnostics_with_a_specific_reason() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var main = fixture.Main;
        var maintenance = main.Maintenance;
        var reserve = main.ServicingGate.Around(main.Updates.TryReservePackageChange, ".NET Framework 3.5");
        Assert.True(reserve(PackageChangeKind.AppInstall, "NetFx3", out var lease));
        var changes = 0;
        maintenance.RunToolCommand.CanExecuteChanged += (_, _) => changes++;
        try
        {
            foreach (var key in ServicingDiagnostics)
            {
                Assert.False(maintenance.RunToolCommand.CanExecute(fixture.Tool(key)), key);
                Assert.Equal(LocalizationService.Source("Message.Servicing.Busy", ".NET Framework 3.5"),
                    maintenance.ToolDisabledReason(fixture.Tool(key)));
            }
            Assert.False(maintenance.RunToolCommand.CanExecute(fixture.Tool("sfc_scannow")));
            fixture.MaintenanceTool = "chkdsk_scan";
            var volume = fixture.Start("maintenance");
            await fixture.WaitForAsync("maintenance");
            Assert.True(maintenance.IsRunning && main.Updates.HasExternalReservation);
            fixture.Release("maintenance");
            await volume;
        }
        finally
        {
            await lease!.CompleteAsync();
            lease.Dispose();
        }
        Assert.True(changes > 0);
        Assert.Null(main.ServicingGate.Owner);
        Assert.All(ServicingDiagnostics, key => Assert.True(maintenance.RunToolCommand.CanExecute(fixture.Tool(key)), key));
    });

    [Fact]
    public async Task Rc20_servicing_gate_is_atomic_and_a_stale_or_refused_owner_holds_nothing()
    {
        var gate = new WindowsServicingGate();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = Enumerable.Range(0, 32).Select(number => Task.Run(async () =>
        {
            await start.Task;
            return gate.TryEnter($"Operation {number}", out var lease) ? lease : null;
        })).ToArray();
        start.SetResult();
        var winner = Assert.Single(await Task.WhenAll(attempts), lease => lease is not null)!;
        winner.Dispose();
        Assert.Null(gate.Owner);
        Assert.True(gate.TryEnter("Successor", out var successor));
        winner.Dispose();
        Assert.Equal("Successor", gate.Owner);
        successor!.Dispose();

        TryReserveOperation refuse = (PackageChangeKind _, string _, out PackageChangeReservation? lease) => { lease = null; return false; };
        Assert.False(gate.Around(refuse, "Refused")(PackageChangeKind.AppInstall, "NetFx3", out _));
        Assert.Null(gate.Owner);
    }

    [Fact]
    public Task Rc20_uncertain_outcome_holds_servicing_diagnostics_but_not_volume_or_network_tools() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var maintenance = fixture.Main.Maintenance;
        fixture.FaultUpdateAfterLaunch();
        await fixture.Start("update");
        Assert.True(fixture.Main.Updates.HasInterruptedUpdate);
        foreach (var key in ServicingDiagnostics)
        {
            Assert.False(maintenance.RunToolCommand.CanExecute(fixture.Tool(key)), key);
            Assert.Equal(maintenance.ServicingOperationDisabledReason, maintenance.ToolDisabledReason(fixture.Tool(key)));
        }
        Assert.NotNull(maintenance.ServicingOperationDisabledReason);
        Assert.True(maintenance.RunToolCommand.CanExecute(fixture.Tool("flushdns")));
        fixture.MaintenanceTool = "chkdsk_scan";
        Assert.True(maintenance.RunToolCommand.CanExecute(fixture.Tool("chkdsk_scan")));
        var volume = fixture.Start("maintenance");
        await fixture.WaitForAsync("maintenance");
        fixture.Release("maintenance");
        await volume;
        Assert.True(fixture.Main.Updates.HasInterruptedUpdate);
    });

    [Fact]
    public Task Rc20_interrupted_repair_keeps_its_receipt_and_blocks_only_conflicting_work() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.MaintenanceTool = "sfc_scannow";
        var repair = fixture.Start("maintenance");
        await fixture.WaitForAsync("maintenance");
        fixture.Release("maintenance");
        await repair;
        var main = fixture.Main;
        // No root identity was persisted: the outcome stays uncertain and the receipt survives for recovery.
        Assert.True(main.Updates.HasInterruptedUpdate);
        Assert.Null(main.ServicingGate.Owner);
        Assert.False(main.Uninstallers.UninstallSelectedCommand.CanExecute(null));
        Assert.False(main.Maintenance.RunToolCommand.CanExecute(fixture.Tool("sfc_verifyonly")));
        Assert.True(main.Maintenance.RunToolCommand.CanExecute(fixture.Tool("chkdsk_scan")));
        Assert.True(main.Uninstallers.RefreshCommand.CanExecute(null));
        Assert.True(main.Updates.RefreshCommand.CanExecute(null));
        Assert.Equal(HistoryStatus.Interrupted, Assert.Single(await fixture.History.RecentAsync(10)).Status);
    });

    [Fact]
    public Task Rc20_sfc_verifyonly_and_application_work_cancel_and_fail_independently() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.MaintenanceTool = "sfc_verifyonly";
        var verify = fixture.Start("maintenance");
        var uninstall = fixture.Start("uninstall");
        var search = fixture.Start("update scan");
        try
        {
            await Task.WhenAll(fixture.WaitForAsync("maintenance"), fixture.WaitForAsync("uninstall"), fixture.WaitForAsync("update scan"));
            await fixture.Main.Maintenance.CancelCommand.ExecuteAsync(null);
            Assert.True(fixture.Token("maintenance").IsCancellationRequested);
            Assert.False(fixture.Token("uninstall").IsCancellationRequested);
            Assert.False(fixture.Token("update scan").IsCancellationRequested);
            fixture.Release("maintenance", failure: true);
            await verify;
            Assert.Null(fixture.Main.ServicingGate.Owner);
            Assert.True(fixture.Main.Uninstallers.IsUninstalling && fixture.Main.Updates.IsScanning);

            fixture.Main.Uninstallers.CancelUninstallCommand.Execute(null);
            Assert.True(fixture.Token("uninstall").IsCancellationRequested);
            Assert.False(fixture.Token("update scan").IsCancellationRequested);
            fixture.Release("uninstall", failure: true);
            await uninstall;
            Assert.True(fixture.Main.Updates.IsScanning);
        }
        finally
        {
            fixture.ReleaseAll();
            await Task.WhenAll(verify, uninstall, search);
        }
        var history = await fixture.History.RecentAsync(10);
        Assert.Contains(history, record => record.Type == HistoryType.Maintenance && record.Status == HistoryStatus.Failure);
        Assert.Contains(history, record => record.Type == HistoryType.Uninstall);
        Assert.True(fixture.Window.CanCloseNormally);
    });

    [Fact]
    public Task Rc20_close_is_refused_while_sfc_verifyonly_and_concurrent_uninstall_run() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.MaintenanceTool = "sfc_verifyonly";
        var window = fixture.Window;
        window.ChooseCloseAction = plan =>
        {
            // Since 1.1.5 a read-only check is cancellable: closing is offered, and declining it keeps both running.
            Assert.False(plan.HasCritical);
            Assert.Equal(ShutdownPlan.CancelAndClose, plan.PrimaryAction);
            return ShutdownPlan.Keep;
        };
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        var verify = fixture.Start("maintenance");
        var uninstall = fixture.Start("uninstall");
        try
        {
            await Task.WhenAll(fixture.WaitForAsync("maintenance"), fixture.WaitForAsync("uninstall"));
            window.Close();
            Assert.False(closed.Task.IsCompleted);
            fixture.Release("uninstall");
            await uninstall;
            await System.Windows.Threading.Dispatcher.Yield();
            Assert.False(closed.Task.IsCompleted);
            fixture.Release("maintenance");
            await verify;
            Assert.False(closed.Task.IsCompleted);
            window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            fixture.ReleaseAll();
            await Task.WhenAll(verify, uninstall);
            if (!closed.Task.IsCompleted) window.Close();
        }
    });

    private static UninstallPlan Plan(UninstallMethod method) =>
        new() { Program = UninstallerSelectionTests.SyntheticMsi("RC20 Plan"), Method = method };
}
