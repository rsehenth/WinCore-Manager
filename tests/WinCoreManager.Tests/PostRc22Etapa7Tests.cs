using System.Diagnostics;
using Microsoft.Win32;
using WinCoreManager.Services;

namespace WinCoreManager.Tests;

public partial class WinGetCancellationTests
{
    private static ProcessStartInfo DisposableWaiter() => new()
    {
        FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
        ArgumentList = { "/d", "/c", "ping -n 30 127.0.0.1 >nul" },
        WorkingDirectory = Environment.SystemDirectory,
    };

    [DesktopFact]
    public void ClosingThePseudoConsoleTerminatesItsAttachedClient()
    {
        // Platform evidence: a detached WinGet cannot outlive the ConPTY session that hosts it.
        Assert.True(WinGetNative.TryStartPseudoConsole(DisposableWaiter(), out var handle, out _, out _, out var session));
        using (handle)
        {
            session!.Resume();
            Assert.False(WinGetNative.HasExited(handle!, out _));
            session.Dispose();
            var deadline = Stopwatch.StartNew();
            while (!WinGetNative.HasExited(handle!, out _) && deadline.Elapsed < TimeSpan.FromSeconds(5))
                Thread.Sleep(50);
            Assert.True(WinGetNative.HasExited(handle!, out _));
        }
    }

    [Fact]
    public async Task ConPty_keeps_the_installer_under_observation_when_forcing_is_unsafe()
    {
        using var cancel = new CancellationTokenSource();
        var observed = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var forceBlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var control = new WinGetProcessControl();
        var start = WinGetCancellationTests.Fixture("child");
        start.ArgumentList.Add("attached");
        var run = ProcessRunner.RunWinGetAsync(start, line =>
        {
            var clean = WinGetDownloadProgress.StripControls(line).Trim();
            if (clean.StartsWith("child ", StringComparison.Ordinal) && int.TryParse(clean.AsSpan(6), out var pid))
                observed.TrySetResult(pid);
            if (line == Localization.LocalizationService.Source("UpdateOperation.ForceInstallerActive")) forceBlocked.TrySetResult();
        }, cancel.Token, control, usePseudoConsole: true);

        using var installer = Process.GetProcessById(await observed.Task.WaitAsync(TimeSpan.FromSeconds(8)));
        var root = Assert.IsType<WinGetProcessIdentity>(control.RootIdentity);
        using var client = Process.GetProcessById((int)root.Pid);
        try
        {
            control.RequestBatchStop();
            cancel.Cancel();
            await WinGetCancellationTests.WaitUntilAsync(() => control.State == WinGetControlState.NeedsDecision);
            Assert.True(control.RequestForce());
            await forceBlocked.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(run.IsCompleted || client.HasExited || installer.HasExited);
            await WinGetCancellationTests.WaitUntilAsync(() => control.State == WinGetControlState.NeedsDecision);
            Assert.True(control.RequestDetach());
            Assert.True((await run.WaitAsync(TimeSpan.FromSeconds(8))).Interrupted);
            await client.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await installer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            if (!installer.HasExited) installer.Kill();
            if (!client.HasExited) client.Kill();
        }
    }

    [Fact]
    public async Task DetachableOperationKeepsWinGetAliveAfterTheRunnerReturns()
    {
        var control = new WinGetProcessControl { DetachOnCancellation = true, DelegateSettleWindow = TimeSpan.Zero };
        using var cancel = new CancellationTokenSource();
        var run = ProcessRunner.RunWinGetAsync(DisposableWaiter(), _ => { }, cancel.Token, control,
            externalInstallerPossible: true, usePseudoConsole: true);
        var started = Stopwatch.StartNew();
        while (control.RootIdentity is null && started.Elapsed < TimeSpan.FromSeconds(10))
            await Task.Delay(25);
        var root = Assert.IsType<WinGetProcessIdentity>(control.RootIdentity);
        cancel.Cancel();
        var result = await run.WaitAsync(TimeSpan.FromSeconds(10));

        using var process = Process.GetProcessById((int)root.Pid);
        try
        {
            Assert.True(result.Interrupted);
            await Task.Delay(500);
            Assert.False(process.HasExited);
        }
        finally
        {
            if (!process.HasExited && process.StartTime.ToFileTimeUtc() == root.Created)
                process.Kill(entireProcessTree: true);
        }
    }
}

// The platform evidence documents the desktop ConPTY behavior from Etapa 7B. Windows Server runners
// keep the attached client alive after ClosePseudoConsole, outside the desktop support matrix.
internal sealed class DesktopFactAttribute : FactAttribute
{
    public DesktopFactAttribute()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        if (key?.GetValue("ProductName") is string product &&
            product.Contains("Server", StringComparison.OrdinalIgnoreCase))
            Skip = "The ConPTY client-termination scenario requires a Windows 10 or 11 desktop.";
    }
}
