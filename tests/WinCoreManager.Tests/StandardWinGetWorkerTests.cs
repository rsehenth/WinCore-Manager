using System.Diagnostics;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Tests;

public sealed partial class WinGetComponentMaintenanceTests
{
    [Fact]
    public async Task Registered_App_Installer_version_can_be_read_when_explicitly_enabled()
    {
        if (Environment.GetEnvironmentVariable("WINCORE_PROBE_FUNCTIONAL_READS") != "1") return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var result = await new WinGetService().DetectAsync(deadline.Token);
        Assert.True(result.IsInstalled, result.Error);
        Assert.StartsWith("v", result.Version);
    }

    [Fact]
    public async Task Desktop_worker_carries_detection_updates_catalog_and_verified_inventory_over_the_same_transport()
    {
        if (WindowsSessionCapabilities.IsAdministrator) return; // The serving end deliberately refuses elevated tokens.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var workers = new List<Task<int>>();
        var calls = new List<string>();
        var service = new WinGetService(() => StandardWinGetWorker.AliasMarker,
            (start, output, token, control, external) => StandardWinGetWorker.RunCoreAsync(
                start, output, token, control, external, (_, command) =>
                {
                    workers.Add(StandardWinGetWorker.ServeAsync(command.Split(' '), Execute));
                    return Process.GetCurrentProcess();
                }));

        Assert.True((await service.DetectAsync(deadline.Token)).IsInstalled);
        Assert.Null(await ((IAppWinGet)service).CheckAppInstallationAsync(deadline.Token));
        Assert.False((await service.ListUpdatesAsync(deadline.Token)).Failed);
        var catalog = await ((IAppCatalogSource)service).QueryAsync(new("Git", "winget", Exact: false), deadline.Token);
        Assert.Equal(AppCatalogState.NoResults, catalog.State);
        Assert.Equal("1.0", await ((IControlledWinGetService)service).ReadInstalledVersionAsync(
            new WinGetPackage { Name = "Fixture", Id = "Fixture.App", Source = "winget" }));
        Assert.Equal(Enumerable.Repeat(0, workers.Count), await Task.WhenAll(workers).WaitAsync(deadline.Token));
        Assert.Contains("upgrade", calls);
        Assert.Contains("search", calls);

        Task<ProcessRunResult> Execute(string[] args, Action<string>? _, CancellationToken token, WinGetProcessControl? control, bool external)
        {
            token.ThrowIfCancellationRequested();
            Assert.False(external);
            Assert.Null(control);
            calls.Add(args[0]);
            return Task.FromResult(args[0] switch
            {
                "--version" => new ProcessRunResult { Output = ["v1.12.470"] },
                "source" when args[3] == "winget" => new ProcessRunResult { Output = [WingetSource] },
                "source" => new ProcessRunResult { Output = [StoreSource] },
                "list" => new ProcessRunResult { Output =
                    ["Name         Id           Version", "----------------------------------", "Fixture      Fixture.App  1.0"] },
                _ => new ProcessRunResult { ExitCode = unchecked((int)0x8A150014) },
            });
        }
    }

    [Fact]
    public async Task Component_cancellation_through_the_worker_returns_without_ending_the_client()
    {
        if (WindowsSessionCapabilities.IsAdministrator) return;
        using var cancel = new CancellationTokenSource();
        var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var control = new WinGetProcessControl { DetachOnCancellation = true };
        Task<int>? worker = null;
        var run = StandardWinGetWorker.RunCoreAsync(WinGetComponentCommands.Upgrade(StandardWinGetWorker.AliasMarker),
            line =>
            {
                if (line.StartsWith("ready ", StringComparison.Ordinal)) ready.TrySetResult(int.Parse(line[6..]));
            }, cancel.Token, control, true, (_, command) =>
            {
                worker = StandardWinGetWorker.ServeAsync(command.Split(' '), (_, output, token, workerControl, external) =>
                {
                    Assert.True(workerControl?.DetachOnCancellation);
                    return ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("never"), output,
                        token, workerControl, external, usePseudoConsole: true);
                });
                return Process.GetCurrentProcess();
            });

        using var client = Process.GetProcessById(await ready.Task.WaitAsync(TimeSpan.FromSeconds(8)));
        try
        {
            cancel.Cancel();
            var result = await run.WaitAsync(TimeSpan.FromSeconds(8));
            Assert.True(result.Interrupted);
            Assert.False(result.HasExitCode || client.HasExited);
            Assert.Equal((uint)client.Id, control.RootIdentity?.Pid);
            Assert.Equal(0, await worker!.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            if (!client.HasExited) client.Kill();
            await client.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task Invalid_transport_data_before_dispatch_is_a_start_failure()
    {
        var start = new ProcessStartInfo(StandardWinGetWorker.AliasMarker);
        start.ArgumentList.Add("--version");
        var result = await StandardWinGetWorker.RunCoreAsync(start, null, default, null, false,
            (_, _) => throw new System.IO.InvalidDataException());
        Assert.True(result.StartFailed);
        Assert.False(result.HasExitCode || result.Interrupted || result.Cancelled);
    }

    [Fact]
    public async Task Invalid_transport_data_after_dispatch_is_an_interruption()
    {
        if (WindowsSessionCapabilities.IsAdministrator) return;
        var start = new ProcessStartInfo(StandardWinGetWorker.AliasMarker);
        start.ArgumentList.Add("--version");
        Task<int>? worker = null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await StandardWinGetWorker.RunCoreAsync(start, null, timeout.Token, null, false, (_, command) =>
        {
            worker = StandardWinGetWorker.ServeAsync(command.Split(' '), (_, _, _, _, _) =>
                Task.FromException<ProcessRunResult>(new System.IO.InvalidDataException()));
            return Process.GetCurrentProcess();
        });

        Assert.Equal(1, await worker!.WaitAsync(timeout.Token));
        Assert.True(result.Interrupted);
        Assert.False(result.HasExitCode || result.StartFailed || result.Cancelled);
    }

    [Theory]
    [InlineData("uninstall", "--all")]
    [InlineData("source", "reset")]
    [InlineData("install", "--manifest")]
    [InlineData("upgrade", "--all")]
    [InlineData("search", "--source", "custom")]
    public void Worker_rejects_unapproved_commands(params string[] arguments)
    {
        Assert.False(StandardWinGetWorker.IsAllowed(arguments, externalInstaller: false));
        Assert.False(StandardWinGetWorker.IsAllowed(arguments, externalInstaller: true));
    }

    [Theory]
    [InlineData(@"C:\Apps\Ollama\ollama app.exe", true)]
    [InlineData(@"C:\Apps\Ollama\ollama.exe", true)]
    [InlineData(@"C:\Apps\Ollama\unins000.exe", false)]
    [InlineData(@"C:\Downloads\ollama app.exe", false)]
    public void Only_application_images_within_the_registered_directory_can_be_left_running(string image, bool allowed) =>
        Assert.Equal(allowed, WinGetPostInstallApp.IsInstalledImage(@"C:\Apps\Ollama", image));

    private const string WingetSource = """
        {"Name":"winget","Arg":"https://cdn.winget.microsoft.com/cache","Type":"Microsoft.PreIndexed.Package","Identifier":"Microsoft.Winget.Source_8wekyb3d8bbwe","Data":"Microsoft.Winget.Source_8wekyb3d8bbwe","TrustLevel":["Trusted","StoreOrigin"]}
        """;
    private const string StoreSource = """
        {"Name":"msstore","Arg":"https://storeedgefd.dsx.mp.microsoft.com/v9.0","Type":"Microsoft.Rest","Identifier":"StoreEdgeFD","TrustLevel":["Trusted"]}
        """;
}
