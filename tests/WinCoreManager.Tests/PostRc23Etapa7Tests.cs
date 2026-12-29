using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Windows.Threading;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed class PostRc23Etapa7Tests
{
    private sealed class TempFolder : IDisposable
    {
        public string Root { get; } = ResidueFileGuard.ResolveLocalDirectory(Directory.CreateTempSubdirectory("wincore-dism-").FullName)!;
        public void Dispose() => Directory.Delete(Root, recursive: true);
    }

    [Fact]
    public async Task Servicing_wait_stays_active_past_the_observation_limit_and_cancels_the_owned_console()
    {
        using var cancelled = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "PING.EXE"))
        {
            WorkingDirectory = Environment.SystemDirectory, ArgumentList = { "-n", "25", "127.0.0.1" },
        };
        var result = ProcessRunner.RunObservedAsync(start, null, null, cancelled.Token, terminateOnCancellation: true,
            onStarted: () => started.TrySetResult(), observation: ProcessObservationPolicy.Servicing with
            {
                MaximumWait = TimeSpan.FromMilliseconds(100),
            }, usePseudoConsole: true);
        try
        {
            await started.Task.WaitAsync(cancelled.Token);
            await Task.Delay(500);
            Assert.False(result.IsCompleted);
        }
        finally { await cancelled.CancelAsync(); }
        var observed = await result.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(observed.Cancelled && observed.HasExitCode);
        Assert.False(observed.Interrupted);
        Assert.Null(observed.HeldConsole);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Worker_keeps_ownership_after_observation_and_peer_disconnect_or_cancel(bool cancel)
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        using var parent = Process.GetCurrentProcess();
        var pipeName = $"WinCoreManager-{Guid.NewGuid():N}";
        var marker = $"WinCoreManager-completed-{Guid.NewGuid():N}";
        await using var output = new NamedPipeServerStream(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var control = new NamedPipeServerStream(pipeName + "-ctl", PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseConsole = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var args = new[]
        {
            ElevatedMaintenanceRunner.WorkerOption, parent.Id.ToString(CultureInfo.InvariantCulture),
            parent.StartTime.ToFileTimeUtc().ToString(CultureInfo.InvariantCulture), pipeName, marker, "sfc_verifyonly",
        };
        Assert.Equal(1, await ElevatedMaintenanceRunner.ServeWorkerCoreAsync(
            [args[0], args[1], "1", args[3], args[4], args[5]], (_, _, _, _, _) => throw new InvalidOperationException()));
        var worker = ElevatedMaintenanceRunner.ServeWorkerCoreAsync(args, async (tool, start, write, _, token) =>
        {
            Assert.Equal("sfc_verifyonly", tool.Key);
            Assert.Equal("/verifyonly", start.Arguments);
            write?.Invoke("worker started");
            using var registration = token.Register(() => cancelled.TrySetResult());
            started.TrySetResult();
            if (cancel) await cancelled.Task.WaitAsync(stop.Token);
            else await disconnected.Task.WaitAsync(stop.Token);
            return new() { HasExitCode = false, Interrupted = true, HeldConsole = releaseConsole.Task };
        });
        try
        {
            await Task.WhenAll(output.WaitForConnectionAsync(stop.Token), control.WaitForConnectionAsync(stop.Token));
            using var outputReader = new StreamReader(output, leaveOpen: true);
            var firstLine = outputReader.ReadLineAsync(stop.Token).AsTask();
            Assert.False(started.Task.IsCompleted);
            await control.WriteAsync(new byte[] { 1 }, stop.Token);
            await Task.WhenAny(started.Task, worker).WaitAsync(stop.Token);
            if (worker.IsCompleted) Assert.Fail($"Worker exited before launch with code {await worker}.");
            await started.Task;
            Assert.Equal("worker started", await firstLine);
            if (cancel)
            {
                await control.WriteAsync("cancel\r\n"u8.ToArray(), stop.Token);
                await cancelled.Task.WaitAsync(stop.Token);
            }
            else
            {
                await control.DisposeAsync();
                await output.DisposeAsync();
                disconnected.TrySetResult();
            }
            Assert.False(worker.IsCompleted);
            Assert.Equal(cancel, cancelled.Task.IsCompleted);
        }
        finally
        {
            releaseConsole.TrySetResult();
            disconnected.TrySetResult();
        }
        Assert.Equal(1, await worker.WaitAsync(stop.Token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Elevated_worker_checks_the_local_source_again_and_holds_it(bool compatible)
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        using var folder = new TempFolder();
        var wim = MaintenanceServiceTests.WriteSyntheticWim(Path.Combine(folder.Root, "install.wim"),
            compatible ? MaintenanceServiceTests.MatchingWimXml() : MaintenanceServiceTests.WimXml("5", "Professional", 26100));
        var source = $"/Online /Cleanup-Image /RestoreHealth /Source:WIM:{wim}:1";
        using var parent = Process.GetCurrentProcess();
        var pipeName = $"WinCoreManager-{Guid.NewGuid():N}";
        var marker = $"WinCoreManager-completed-{Guid.NewGuid():N}";
        await using var output = new NamedPipeServerStream(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var control = new NamedPipeServerStream(pipeName + "-ctl", PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var launched = new List<string>();
        var worker = ElevatedMaintenanceRunner.ServeWorkerCoreAsync(
            [ElevatedMaintenanceRunner.WorkerOption, parent.Id.ToString(CultureInfo.InvariantCulture),
                parent.StartTime.ToFileTimeUtc().ToString(CultureInfo.InvariantCulture), pipeName, marker,
                MaintenanceService.DismRestoreHealthLocalKey, source],
            (_, start, _, _, _) =>
            {
                launched.Add(start.Arguments);
                Assert.Throws<IOException>(() => File.Delete(wim));
                return Task.FromResult(new ProcessRunResult { ExitCode = 0 });
            });
        await Task.WhenAll(output.WaitForConnectionAsync(stop.Token), control.WaitForConnectionAsync(stop.Token));
        using var reader = new StreamReader(output, leaveOpen: true);
        var text = reader.ReadToEndAsync(stop.Token);
        await control.WriteAsync(new byte[] { 1 }, stop.Token);
        Assert.Equal(compatible ? 0 : 1, await worker.WaitAsync(stop.Token));
        Assert.Equal(compatible ? [source] : [], launched);
        Assert.Contains(marker, await text); // A refused source still ends conclusively instead of leaving a pending repair.
    }

    [Fact]
    public void Local_source_behind_a_junction_is_judged_by_its_real_location()
    {
        using var folder = new TempFolder();
        var root = folder.Root;
        var windows = Path.Combine(root, "Windows");
        var store = Path.Combine(windows, "WinSxS");
        Directory.CreateDirectory(Path.Combine(store, "Manifests"));
        var link = Path.Combine(root, "Media");
        using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{link}\" \"{windows}\"") { CreateNoWindow = true, UseShellExecute = false })!)
            mklink.WaitForExit();
        try
        {
            var target = new WindowsInstallationTarget("x64", 10, 0, 26100, 1, "Professional", "Windows 11 Pro");
            Assert.True(Directory.Exists(Path.Combine(link, "WinSxS")));
            Assert.Equal("SystemWinSxSNotAllowed", DismLocalSourceValidator.Inspect(link, null, target, "pt-BR", windows).StatusCode);
            // The same folder is a valid external source when Windows runs elsewhere, but only under its real path.
            var external = DismLocalSourceValidator.Inspect(link, null, target, "pt-BR", @"C:\Windows");
            Assert.Equal(store, external.CanonicalPath);
            var disguised = external.ToSelection(false)! with { CanonicalPath = Path.Combine(link, "WinSxS") };
            Assert.False(DismLocalSourceValidator.TryBuildRestoreHealthArguments(disguised, out _, @"C:\Windows"));
            Assert.True(DismLocalSourceValidator.TryBuildRestoreHealthArguments(external.ToSelection(false), out _, @"C:\Windows"));
        }
        finally { Directory.Delete(link); }
    }

    [Theory]
    [InlineData("10.0.404,10.0.405", "10.0.404,10.0.405", 0, UpdateRowStatus.Interrupted, 2)]
    [InlineData("10.0.404,10.0.404", "10.0.404,10.0.405", 0, UpdateRowStatus.Success, 2)]
    [InlineData("10.0.404", "10.0.404", 0, UpdateRowStatus.Interrupted, 4)]
    [InlineData("10.0.404", "stale", 0, UpdateRowStatus.Success, 3)]
    [InlineData(null, "10.0.404,10.0.405", 0, UpdateRowStatus.Interrupted, 2)]
    [InlineData("10.0.404,10.0.405", "10.0.404,10.0.405", 1603, UpdateRowStatus.Failed, 2)]
    public Task Controlled_queue_distinguishes_target_presence_from_an_observed_change(
        string? before, string after, int exitCode, UpdateRowStatus expected, int expectedReads) => WpfTestThread.Run(async () =>
    {
        const string sdk = "Microsoft.DotNet.SDK.10";
        const string next = "Test.Next";
        var launches = new List<string>();
        var sdkReads = 0;
        var nextReads = 0;
        var service = new WinGetService(() => @"C:\Fixture\winget.exe", (start, _, _, control, _) =>
        {
            var args = start.ArgumentList;
            var idIndex = args.IndexOf("--id");
            var id = idIndex >= 0 ? args[idIndex + 1] : null;
            ProcessRunResult result;
            if (args[0] == "--version") result = new() { Output = ["v1.12.470"] };
            else if (args[0] == "source") result = new() { Output =
            [
                args.Contains("winget")
                    ? """{"Name":"winget","Arg":"https://cdn.winget.microsoft.com/cache","Type":"Microsoft.PreIndexed.Package","Identifier":"Microsoft.Winget.Source_8wekyb3d8bbwe","Data":"Microsoft.Winget.Source_8wekyb3d8bbwe","TrustLevel":["Trusted","StoreOrigin"]}"""
                    : "{}",
            ] };
            else if (args[0] == "list")
            {
                var versions = id == sdk ? ++sdkReads switch
                {
                    1 => before,
                    2 when after == "stale" => "10.0.404",
                    _ => after == "stale" ? "10.0.404,10.0.405" : after,
                } : ++nextReads == 1 ? "1.0" : "2.0";
                result = versions is null ? new() { OutputIncomplete = true, Output = ListRows(sdk, "10.0.405") }
                    : new() { Output = ListRows(id!, versions) };
            }
            else if (id is not null)
            {
                launches.Add(id);
                control!.RootIdentity = new(int.MaxValue, 1);
                result = new() { ExitCode = id == sdk ? exitCode : 0, Observation = WinGetOperationFixture.Complete };
            }
            else
            {
                result = args.Contains("msstore") ? new() { ExitCode = unchecked((int)0x8A150014) } :
                    new() { Output =
                    [
                        $"{"Name",-22} {"Id",-27} {"Version",-12} {"Available",-12} Source",
                        new string('-', 83),
                        $"{"SDK",-22} {sdk,-27} {"10.0.404",-12} {"10.0.405",-12} winget",
                        $"{"Test Next",-22} {next,-27} {"1.0",-12} {"2.0",-12} winget",
                    ] };
            }
            return Task.FromResult(result);
        });
        var settings = new TestSettings();
        var store = WinGetOperationTests.ReviewStore(settings, () => WinGetOperationTests.BootBefore);
        var history = new FakeHistoryService();
        var vm = new UpdatesViewModel(service, history, settings, store)
        {
            ConfirmationDelays = [TimeSpan.Zero, TimeSpan.Zero],
            ReviewBatch = _ => true,
        };
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        await vm.UpdateSelectedCommand.ExecuteAsync(null);
        Assert.Equal([sdk, next], launches);
        Assert.Equal(expectedReads, sdkReads);
        Assert.Equal(expected, vm.Rows.Single(row => row.Id == sdk).Status);
        Assert.Equal(UpdateRowStatus.Success, vm.Rows.Single(row => row.Id == next).Status);
        Assert.Equal(2, history.Records.Count);
        Assert.False(store.HasReceipt);
    });

    private static List<string> ListRows(string id, string versions) =>
    [
        $"{"Name",-22} {"Id",-27} Version",
        new string('-', 62),
        .. versions.Split(',').Select(version => $"{"Package",-22} {id,-27} {version}"),
    ];

    [Fact]
    public Task Live_observed_delegate_during_inventory_keeps_receipt_and_stops_next_item() => WpfTestThread.Run(async () =>
    {
        using var owned = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "PING.EXE"))
        {
            CreateNoWindow = true, UseShellExecute = false, ArgumentList = { "-n", "25", "127.0.0.1" },
        })!;
        try
        {
            var identity = WinGetNative.CaptureIdentity(owned.SafeHandle, (uint)owned.Id)!;
            var settings = new TestSettings();
            var store = WinGetOperationTests.ReviewStore(settings, () => WinGetOperationTests.BootBefore);
            WinGetProcessControl? operation = null;
            var service = new WinGetOperationFixture(2)
            {
                Run = (_, control, _) =>
                {
                    operation = control;
                    control.RootIdentity = new(int.MaxValue, 1);
                    return Task.FromResult(new ProcessRunResult { Observation = WinGetOperationFixture.Complete });
                },
                BeforeVersion = () =>
                {
                    operation!.RememberJobMembers([identity]);
                    return Task.CompletedTask;
                },
            };
            var vm = new UpdatesViewModel(service, new FakeHistoryService(), settings, store) { ReviewBatch = _ => true };
            await vm.RefreshCommand.ExecuteAsync(null);
            vm.AllSelected = true;
            await vm.UpdateSelectedCommand.ExecuteAsync(null);
            Assert.Single(service.Launched);
            using var receipt = store.OpenForReview();
            Assert.Equal(WinGetPendingReason.Active, receipt.Outcome?.PendingReason);
            Assert.Contains(identity, receipt.Delegates);
            Assert.False(PackageChangeReview.CompletedWithSurvivors(receipt,
                PackageChangeReview.ObserveActivity(receipt, store.ReadBoot())));
        }
        finally
        {
            if (!owned.HasExited) owned.Kill();
            await owned.WaitForExitAsync();
        }
    });
}

public sealed partial class StartupPresentationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PostRc23_servicing_keeps_gate_and_disallows_exit_via_window_and_tray(bool fullRepair) => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        fixture.OwnMaintenanceProcess();
        fixture.MaintenanceTool = "sfc_scannow";
        var window = fixture.Window;
        var closed = ClosedSignal(window);
        window.EnableBackground(() => new FakeTray());
        fixture.Main.Settings.AskBeforeClosing = false;
        window.Show();
        var work = fullRepair ? fixture.Main.Maintenance.RunFullRepairCommand.ExecuteAsync(null) : fixture.Start("maintenance");
        try
        {
            await fixture.WaitForAsync("maintenance");
            window.ChooseWindowCloseAction = plan =>
            {
                Assert.True(plan.HasCritical);
                Assert.Null(plan.PrimaryAction);
                Assert.False(plan.ExternalMayContinue);
                return ShutdownPlan.RunInBackground;
            };
            window.Close();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(window.IsInBackground);
            Assert.NotNull(fixture.Main.Maintenance.ServicingGate?.Owner);
            Assert.False(fixture.Main.Maintenance.ServicingGate!.TryEnter("another tool", out _));
            window.ChooseCloseAction = plan =>
            {
                Assert.Equal([ShutdownPlan.Keep], plan.Actions);
                return ShutdownPlan.CloseAnyway;
            };
            window.ExecuteTrayCommand(TrayCommand.Exit);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.False(window.IsInBackground || closed.Task.IsCompleted);
            Assert.False(fixture.Token("maintenance").IsCancellationRequested);
            fixture.Main.Maintenance.CancelConfirmHandler = (_, _) => Task.FromResult(true);
            await fixture.Main.Maintenance.CancelCommand.ExecuteAsync(null);
            Assert.True(fixture.Token("maintenance").IsCancellationRequested);
        }
        finally
        {
            fixture.ReleaseAll();
            await work;
            window.ChooseWindowCloseAction = _ => ShutdownPlan.Close;
            window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.Null(fixture.Main.Maintenance.ServicingGate!.Owner);
    });
}
