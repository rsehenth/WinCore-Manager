namespace WinCoreManager.Services;

internal enum ExplorerRestartStatus { Restored, Unverified, NotAvailable, TerminateFailed, StartFailed, Busy, Cancelled }

internal sealed record ExplorerRestartResult(ExplorerRestartStatus Status, bool StartedManually = false);

/// <summary>Shell of the current session: process identity plus whether its taskbar window exists.</summary>
internal sealed record ExplorerShellState(int? ProcessId, long StartTicks, bool TaskbarPresent);

/// <summary>Raised when the shell or the desktop identity cannot be proven to be the current user's.</summary>
internal sealed class ExplorerContextUnavailableException(string reason) : Exception(reason);

/// <summary>Everything the restart needs from Windows, so tests never touch the real Explorer.</summary>
internal interface IExplorerShellHost
{
    /// <summary>Shell owned by the current user and session; throws <see cref="ExplorerContextUnavailableException"/> otherwise.</summary>
    ExplorerShellState Probe();

    /// <summary>Standard-user launch context when WinCore is elevated (captured before the shell dies); null otherwise.</summary>
    IDisposable? PrepareLaunchContext();

    /// <summary>Terminates exactly this process instance and waits for it to exit.</summary>
    Task<bool> TerminateAsync(int processId, long startTicks, TimeSpan timeout);

    bool Start(IDisposable? launchContext);

    /// <summary>
    /// An <c>explorer.exe</c> of this user and session started at or after <paramref name="sinceTicks"/> already
    /// exists: Windows is bringing the shell back, even if its desktop window is not there yet (E15A-B06).
    /// </summary>
    bool IsShellStarting(long sinceTicks);
}

internal sealed record ExplorerRestartTimings(TimeSpan ExitTimeout, TimeSpan AutoRestartGrace, TimeSpan VerifyTimeout, TimeSpan Poll)
{
    // Exit: TerminateProcess is near-instant, 10 s covers a shell stuck in I/O teardown.
    // Grace: Windows relaunches the shell on its own (AutoRestartShell) in about 1-3 s; 8 s avoids launching a duplicate.
    // Verify: a cold shell on a slow disk can take several seconds to create the taskbar.
    internal static ExplorerRestartTimings Default { get; } =
        new(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(15), TimeSpan.FromMilliseconds(250));
}

/// <summary>
/// Restarts only the Explorer shell of the current user and session. Never touches the Registry,
/// scheduled tasks or UAC, and never claims the taskbar returned unless its window was observed.
/// </summary>
internal sealed class ExplorerRestartService(IExplorerShellHost host, ExplorerRestartTimings? timings = null,
    Func<TimeSpan, Task>? delay = null)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly ExplorerRestartTimings _timings = timings ?? ExplorerRestartTimings.Default;
    private readonly Func<TimeSpan, Task> _delay = delay ?? Task.Delay;

    internal static bool IsRunning => Gate.CurrentCount == 0;

    internal async Task<ExplorerRestartResult> RestartAsync(CancellationToken token)
    {
        if (!Gate.Wait(0)) return new(ExplorerRestartStatus.Busy);
        try
        {
            if (token.IsCancellationRequested) return new(ExplorerRestartStatus.Cancelled);
            ExplorerShellState before;
            IDisposable? launch;
            try
            {
                before = host.Probe();
                launch = host.PrepareLaunchContext();
            }
            catch (ExplorerContextUnavailableException) { return new(ExplorerRestartStatus.NotAvailable); }

            using (launch)
            {
                var since = DateTime.Now.Ticks;
                // Past this point the shell is gone or going: finish restoring it instead of honouring cancellation.
                if (before.ProcessId is { } pid &&
                    !await host.TerminateAsync(pid, before.StartTicks, _timings.ExitTimeout))
                    return new(ExplorerRestartStatus.TerminateFailed);

                var state = await WaitForShellAsync(before, _timings.AutoRestartGrace, needTaskbar: false);
                var manual = false;
                if (!IsNew(before, state))
                {
                    // Re-probe right before launching: a second Explorer would open a stray window.
                    state = SafeProbe(before);
                    // A shell process Windows started but whose window is not up yet would make a second Explorer
                    // open a stray folder window: wait for that one instead.
                    if (!IsNew(before, state) && !host.IsShellStarting(since))
                    {
                        if (!host.Start(launch)) return new(ExplorerRestartStatus.StartFailed);
                        manual = true;
                    }
                }
                state = await WaitForShellAsync(before, _timings.VerifyTimeout, needTaskbar: true);
                return new(IsNew(before, state) && state.TaskbarPresent ? ExplorerRestartStatus.Restored : ExplorerRestartStatus.Unverified, manual);
            }
        }
        finally { Gate.Release(); }
    }

    private static bool IsNew(ExplorerShellState before, ExplorerShellState now) =>
        now.ProcessId is not null && (before.ProcessId != now.ProcessId || before.StartTicks != now.StartTicks);

    private ExplorerShellState SafeProbe(ExplorerShellState fallback)
    {
        try { return host.Probe(); }
        catch (ExplorerContextUnavailableException) { return fallback; }
    }

    private async Task<ExplorerShellState> WaitForShellAsync(ExplorerShellState before, TimeSpan timeout, bool needTaskbar)
    {
        var attempts = Math.Max(1, (int)Math.Ceiling(timeout / _timings.Poll));
        var state = SafeProbe(before);
        for (var i = 0; i < attempts; i++)
        {
            state = SafeProbe(before);
            if (IsNew(before, state) && (!needTaskbar || state.TaskbarPresent)) return state;
            await _delay(_timings.Poll);
        }
        return SafeProbe(before);
    }
}
