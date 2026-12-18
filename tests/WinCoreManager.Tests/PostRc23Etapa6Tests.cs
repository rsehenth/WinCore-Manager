using System.Diagnostics;
using WinCoreManager.Services;

namespace WinCoreManager.Tests;

/// <summary>Post-RC.23 Etapa 6 audit: regressions found in the shared ProcessRunner.</summary>
public partial class ProcessRunnerTests
{
    // F-01: ending the observation (time limit) must not close the ConPTY, because closing it terminates the tool
    // while the result says the tool may still be running.
    [Fact]
    public async Task ConPty_observation_limit_leaves_the_tool_running()
    {
        var control = new WinGetProcessControl();
        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            ArgumentList = { "/d", "/c", "ping -n 30 127.0.0.1 >nul" },
            WorkingDirectory = Environment.SystemDirectory,
        };

        var result = await ProcessRunner.RunObservedAsync(start, null, null, CancellationToken.None,
            terminateOnCancellation: true, observation: new ProcessObservationPolicy(TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(200)),
            control: control, usePseudoConsole: true).WaitAsync(TimeSpan.FromSeconds(20));

        var root = Assert.IsType<WinGetProcessIdentity>(control.RootIdentity);
        Assert.True(result.Interrupted);
        Assert.False(result.HasExitCode);
        await Task.Delay(250);
        Process? tool = null;
        try { tool = Process.GetProcessById((int)root.Pid); }
        catch (ArgumentException) { }
        try
        {
            Assert.True(tool is { HasExited: false }, "The ConPTY was closed and terminated the tool that was reported as still running.");
        }
        finally
        {
            if (tool is { HasExited: false } && tool.StartTime.ToFileTimeUtc() == root.Created)
                tool.Kill(entireProcessTree: true);
            tool?.Dispose();
            await Assert.IsAssignableFrom<Task>(result.HeldConsole).WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    // F-02: a line longer than the read limit is cut; the result must say the output is incomplete.
    [Fact]
    public async Task Line_over_the_read_limit_marks_the_output_incomplete()
    {
        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", "[Console]::Out.Write('x' * 1100000); [Console]::Out.WriteLine(); 'ok'" },
            WorkingDirectory = Environment.SystemDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        var result = await ProcessRunner.RunObservedAsync(start, null, null, CancellationToken.None,
            terminateOnCancellation: true).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.True(result.HasExitCode);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(1_048_576, result.Output[0].Length);
        Assert.Contains("ok", result.Output);
        Assert.True(result.OutputIncomplete);
    }
}
