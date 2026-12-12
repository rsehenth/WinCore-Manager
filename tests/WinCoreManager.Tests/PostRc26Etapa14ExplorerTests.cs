using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

/// <summary>
/// Etapa 14: Explorer restart. Every test uses a scripted host, so the real Explorer is never touched.
/// One class on purpose: the service serializes runs with a process-wide gate.
/// </summary>
public sealed class PostRc26Etapa14ExplorerTests
{
    private static readonly ExplorerRestartTimings Fast =
        new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(100));

    internal static ExplorerRestartService Service(ScriptedShell host) => new(host, Fast, _ => Task.CompletedTask);

    [Fact]
    public void Detecting_a_starting_shell_disposes_all_process_candidates()
    {
        var first = new TrackedProcess();
        var unvisited = new TrackedProcess();
        Assert.True(WindowsExplorerShellHost.AnyShellStarting([first, unvisited], candidate =>
        {
            Assert.Same(first, candidate);
            return true;
        }));
        Assert.True(first.WasDisposed);
        Assert.True(unvisited.WasDisposed);
    }

    private sealed class TrackedProcess : System.Diagnostics.Process
    {
        internal bool WasDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            WasDisposed |= disposing;
            base.Dispose(disposing);
        }
    }

    [Fact]
    public async Task Windows_restarting_the_shell_by_itself_is_reported_without_a_second_launch()
    {
        var host = new ScriptedShell();
        var result = await Service(host).RestartAsync(CancellationToken.None);
        Assert.Equal(new ExplorerRestartResult(ExplorerRestartStatus.Restored), result);
        Assert.Equal([(100, 11L)], host.Terminated);
        Assert.Equal(0, host.Starts);
    }

    [Fact]
    public async Task Shell_that_does_not_come_back_is_started_once_and_verified()
    {
        var host = new ScriptedShell { AutoRestart = false };
        var result = await Service(host).RestartAsync(CancellationToken.None);
        Assert.Equal(new ExplorerRestartResult(ExplorerRestartStatus.Restored, StartedManually: true), result);
        Assert.Equal(1, host.Starts);
    }

    [Fact]
    public async Task Missing_explorer_is_restored_directly_without_terminating_anything()
    {
        var host = new ScriptedShell { Shell = new(null, 0, false), AutoRestart = false };
        var result = await Service(host).RestartAsync(CancellationToken.None);
        Assert.Equal(ExplorerRestartStatus.Restored, result.Status);
        Assert.Empty(host.Terminated);
        Assert.Equal(1, host.Starts);
    }

    [Fact]
    public async Task Missing_explorer_that_windows_is_already_relaunching_is_not_duplicated()
    {
        var host = new ScriptedShell { Shell = new(null, 0, false), Killed = true };
        var result = await Service(host).RestartAsync(CancellationToken.None);
        Assert.Equal(ExplorerRestartStatus.Restored, result.Status);
        Assert.Equal(0, host.Starts);
    }

    // E15A-B06: Windows started explorer.exe but its desktop window is not up yet; a second launch would open a stray window.
    [Fact]
    public async Task Shell_process_already_starting_is_awaited_instead_of_launched_again()
    {
        var host = new ScriptedShell { AutoRestart = false, ShellProcessStarting = true };
        var before = DateTime.Now.Ticks;
        var result = await Service(host).RestartAsync(CancellationToken.None);
        Assert.Equal(new ExplorerRestartResult(ExplorerRestartStatus.Restored), result);
        Assert.Equal(0, host.Starts);
        // Only processes started after the old shell was asked to exit count.
        Assert.True(Assert.Single(host.StartingQueries) >= before);
    }

    // E15A-B06: with no shell process on the way, the manual launch still happens once.
    [Fact]
    public async Task No_shell_process_on_the_way_launches_once()
    {
        var host = new ScriptedShell { AutoRestart = false, ShellProcessStarting = false };
        var result = await Service(host).RestartAsync(CancellationToken.None);
        Assert.Equal(new ExplorerRestartResult(ExplorerRestartStatus.Restored, StartedManually: true), result);
        Assert.Equal(1, host.Starts);
        Assert.Single(host.StartingQueries);
    }

    // E15A-B06: the block the new shell receives comes from the user's profile, not from WinCore's process.
    [Fact]
    public void Relaunched_shell_gets_the_profile_environment_without_the_process_variables()
    {
        const string name = "WINCORE_E15A_PROCESS_ONLY";
        Environment.SetEnvironmentVariable(name, "inherited");
        try
        {
            var variables = WindowsExplorerShellHost.UserEnvironment();
            Assert.False(variables.ContainsKey(name));
            Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), variables["USERPROFILE"], ignoreCase: true);
            Assert.True(variables.ContainsKey("SystemRoot"));
        }
        finally { Environment.SetEnvironmentVariable(name, null); }
    }

    [Fact]
    public async Task Termination_failure_stops_before_any_launch()
    {
        var host = new ScriptedShell { TerminateOk = false };
        var result = await Service(host).RestartAsync(CancellationToken.None);
        Assert.Equal(ExplorerRestartStatus.TerminateFailed, result.Status);
        Assert.Equal(0, host.Starts);
    }

    [Fact]
    public async Task Launch_failure_is_reported_as_failure()
    {
        var host = new ScriptedShell { AutoRestart = false, StartOk = false };
        Assert.Equal(ExplorerRestartStatus.StartFailed, (await Service(host).RestartAsync(CancellationToken.None)).Status);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Taskbar_is_never_claimed_without_its_window(bool autoRestart, bool startMakesShell)
    {
        var host = new ScriptedShell { AutoRestart = autoRestart, StartMakesShell = startMakesShell, TaskbarAfterRestart = false };
        var result = await Service(host).RestartAsync(CancellationToken.None);
        Assert.Equal(ExplorerRestartStatus.Unverified, result.Status);
    }

    [Fact]
    public async Task Different_user_or_session_terminates_nothing()
    {
        var host = new ScriptedShell { ProbeThrows = true };
        Assert.Equal(ExplorerRestartStatus.NotAvailable, (await Service(host).RestartAsync(CancellationToken.None)).Status);
        Assert.Empty(host.Terminated);
        Assert.Equal(0, host.Starts);
    }

    [Fact]
    public async Task Elevated_context_without_a_standard_desktop_token_terminates_nothing()
    {
        var host = new ScriptedShell { Elevated = true, ContextThrows = true };
        Assert.Equal(ExplorerRestartStatus.NotAvailable, (await Service(host).RestartAsync(CancellationToken.None)).Status);
        Assert.Empty(host.Terminated);
    }

    [Fact]
    public async Task Elevated_launch_uses_and_releases_the_standard_token()
    {
        var host = new ScriptedShell { Elevated = true, AutoRestart = false };
        var result = await Service(host).RestartAsync(CancellationToken.None);
        Assert.Equal(ExplorerRestartStatus.Restored, result.Status);
        Assert.NotNull(host.StartedWith);
        Assert.Equal(1, host.LeasesDisposed);
    }

    [Fact]
    public async Task Cancelled_before_start_terminates_nothing()
    {
        var host = new ScriptedShell();
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        Assert.Equal(ExplorerRestartStatus.Cancelled, (await Service(host).RestartAsync(cancel.Token)).Status);
        Assert.Empty(host.Terminated);
    }

    [Fact]
    public async Task Concurrent_requests_run_once()
    {
        var release = new TaskCompletionSource();
        var host = new ScriptedShell { TerminateGate = release.Task };
        var first = Service(host).RestartAsync(CancellationToken.None);
        while (host.Terminated.Count == 0) await Task.Yield();
        Assert.True(ExplorerRestartService.IsRunning);
        Assert.Equal(ExplorerRestartStatus.Busy, (await Service(new ScriptedShell()).RestartAsync(CancellationToken.None)).Status);
        release.SetResult();
        Assert.Equal(ExplorerRestartStatus.Restored, (await first).Status);
        Assert.False(ExplorerRestartService.IsRunning);
        Assert.Single(host.Terminated);
    }

    [Fact]
    public async Task Declining_the_confirmation_does_not_touch_the_shell()
    {
        var host = new ScriptedShell();
        var model = Model(host, out var history, confirm: false);
        await model.RestartExplorerCommand.ExecuteAsync(null);
        Assert.Equal(0, host.Probes);
        Assert.Empty(host.Terminated);
        Assert.Empty(history.Records);
    }

    [Fact]
    public async Task Confirmed_restart_reports_the_evidence_and_records_history()
    {
        var host = new ScriptedShell();
        var model = Model(host, out var history, confirm: true);
        await model.RestartExplorerCommand.ExecuteAsync(null);
        Assert.Equal(LocalizationService.Source("Maintenance.Explorer.Status.Restored"), model.ExplorerResultText);
        var record = Assert.Single(history.Records);
        Assert.Equal(HistoryStatus.Success, record.Status);
        Assert.Equal(LocalizationService.Source("Maintenance.Native.Explorer.Title"), record.Target);
        Assert.False(model.IsRestartingExplorer);
    }

    [Fact]
    public async Task Unconfirmed_taskbar_is_not_recorded_as_success()
    {
        var host = new ScriptedShell { TaskbarAfterRestart = false };
        var model = Model(host, out var history, confirm: true);
        await model.RestartExplorerCommand.ExecuteAsync(null);
        Assert.Equal(LocalizationService.Source("Maintenance.Explorer.Status.Unverified"), model.ExplorerResultText);
        Assert.Equal(HistoryStatus.Interrupted, Assert.Single(history.Records).Status);
    }

    [Fact]
    public async Task Command_is_disabled_while_a_restart_is_running()
    {
        var release = new TaskCompletionSource();
        var host = new ScriptedShell { TerminateGate = release.Task };
        var model = Model(host, out _, confirm: true);
        var running = model.RestartExplorerCommand.ExecuteAsync(null);
        while (host.Terminated.Count == 0) await Task.Yield();
        Assert.False(model.RestartExplorerCommand.CanExecute(null));
        model.RestartExplorerCommand.Execute(null);
        Assert.Single(host.Terminated);
        release.SetResult();
        await running;
        Assert.True(model.RestartExplorerCommand.CanExecute(null));
    }

    [Theory]
    [InlineData("devices", WindowsTool.DeviceManager, "devmgmt.msc")]
    [InlineData("disks", WindowsTool.DiskManagement, "diskmgmt.msc")]
    public async Task Native_shortcuts_open_only_the_matching_windows_tool(string parameter, WindowsTool expected, string executable)
    {
        var tools = new WindowsFeaturesFixture.FakeWindowsTools();
        var history = new FakeHistoryService();
        var model = new MaintenanceViewModel(new MaintenanceService(history)) { ShellTools = tools };
        await model.OpenShellToolCommand.ExecuteAsync(parameter);
        Assert.Equal([(expected, (string?)null)], tools.Calls);
        var record = Assert.Single(history.Records);
        Assert.Equal(executable, record.Details);
        Assert.Equal(HistoryStatus.Success, record.Status);
        await model.OpenShellToolCommand.ExecuteAsync("format");
        Assert.Single(tools.Calls);
    }

    [Fact]
    public async Task Native_shortcut_failure_is_reported_and_recorded()
    {
        var tools = new WindowsFeaturesFixture.FakeWindowsTools { AllowOpen = false };
        var history = new FakeHistoryService();
        var model = new MaintenanceViewModel(new MaintenanceService(history)) { ShellTools = tools };
        await model.OpenShellToolCommand.ExecuteAsync("disks");
        Assert.Equal("Elevação cancelada.", model.StatusText);
        Assert.Equal(HistoryStatus.Failure, Assert.Single(history.Records).Status);
    }

    [Fact]
    public async Task Notifications_shortcut_opens_the_windows_page_and_changes_nothing()
    {
        var fixture = new WindowsFeaturesFixture();
        await fixture.TweaksPage.OpenNotificationsCommand.ExecuteAsync(null);
        Assert.Equal([(WindowsTool.Notifications, (string?)null)], fixture.Tools.Calls);
        Assert.False(fixture.Tweaks.OpenTool(WindowsTool.DeviceManager).Success);
    }

    [Fact]
    public void Real_tools_resolve_the_expected_native_targets()
    {
        var tools = new WindowsTools();
        Assert.True(tools.IsAvailable(WindowsTool.DeviceManager));
        Assert.True(tools.IsAvailable(WindowsTool.DiskManagement));
        Assert.True(tools.IsAvailable(WindowsTool.Notifications));
    }

    private static MaintenanceViewModel Model(ScriptedShell host, out FakeHistoryService history, bool confirm)
    {
        history = new FakeHistoryService();
        return new MaintenanceViewModel(new MaintenanceService(history))
        {
            ExplorerRestart = Service(host),
            ConfirmExplorerRestart = () => confirm,
        };
    }

    internal sealed class ScriptedShell : IExplorerShellHost
    {
        private int _probesAfterKill;

        public ExplorerShellState Shell { get; set; } = new(100, 11, true);
        public bool AutoRestart { get; set; } = true;
        public bool TaskbarAfterRestart { get; set; } = true;
        public bool StartMakesShell { get; set; } = true;
        public bool TerminateOk { get; set; } = true;
        public bool StartOk { get; set; } = true;
        public bool ProbeThrows { get; set; }
        public bool ContextThrows { get; set; }
        public bool Elevated { get; set; }
        public bool Killed { get; set; }
        public bool ShellProcessStarting { get; set; }
        public List<long> StartingQueries { get; } = [];
        public Task? TerminateGate { get; set; }
        public List<(int Id, long Ticks)> Terminated { get; } = [];
        public int Probes { get; private set; }
        public int Starts { get; private set; }
        public int LeasesDisposed { get; private set; }
        public object? StartedWith { get; private set; }

        public ExplorerShellState Probe()
        {
            Probes++;
            if (ProbeThrows) throw new ExplorerContextUnavailableException("user");
            if (Killed && Shell.ProcessId is null && AutoRestart && ++_probesAfterKill >= 2)
                Shell = new(200, 22, TaskbarAfterRestart);
            return Shell;
        }

        public IDisposable? PrepareLaunchContext()
        {
            if (ContextThrows) throw new ExplorerContextUnavailableException("token");
            return Elevated ? new Lease(this) : null;
        }

        public async Task<bool> TerminateAsync(int processId, long startTicks, TimeSpan timeout)
        {
            Terminated.Add((processId, startTicks));
            if (TerminateGate is not null) await TerminateGate;
            if (!TerminateOk) return false;
            Shell = new(null, 0, false);
            Killed = true;
            return true;
        }

        public bool Start(IDisposable? launchContext)
        {
            Starts++;
            StartedWith = launchContext;
            if (!StartOk) return false;
            if (StartMakesShell) Shell = new(300, 33, TaskbarAfterRestart);
            return true;
        }

        public bool IsShellStarting(long sinceTicks)
        {
            StartingQueries.Add(sinceTicks);
            // Windows already started explorer.exe; its desktop window appears on the next probe.
            if (ShellProcessStarting) Shell = new(400, 44, TaskbarAfterRestart);
            return ShellProcessStarting;
        }

        private sealed class Lease(ScriptedShell owner) : IDisposable
        {
            public void Dispose() => owner.LeasesDisposed++;
        }
    }
}
