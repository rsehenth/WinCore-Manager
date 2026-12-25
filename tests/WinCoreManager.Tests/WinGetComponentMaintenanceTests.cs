using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Tests;

public sealed partial class WinGetComponentMaintenanceTests : IDisposable
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wincore-winget-components-" + Guid.NewGuid().ToString("N"));
    private readonly ManualClock _clock = new();
    private long _uptime = (long)TimeSpan.FromDays(3).TotalMilliseconds;
    private string? _boot = "boot-1";
    private WinGetInterruptionStore Store => new(_root, () => _boot);
    private WinGetComponentState State => new(Store.ComponentStatePath);

    [Fact]
    public async Task Current_stable_client_only_needs_local_detection()
    {
        var maintenance = Create(_ => Task.FromResult(Available("v1.12.470")));
        Assert.Equal(WinGetComponentOutcome.Current, await maintenance.RunAsync(_ => { }, default));
        Assert.Null(State.ReadAttempt());
    }

    [Theory]
    [InlineData(0x8A15002Bu, "v1.12.470", (int)WinGetComponentOutcome.Current)]
    [InlineData(0u, "v1.29.0", (int)WinGetComponentOutcome.Updated)]
    [InlineData(0x80072EE7u, "v1.12.470", (int)WinGetComponentOutcome.Offline)]
    public async Task First_visit_looks_for_an_update_of_a_client_that_already_works(uint code, string after, int expected)
    {
        var version = "v1.12.470";
        var calls = 0;
        var asked = new List<long?>();
        Func<long?, Task<bool>> Answer(bool accept) => size => { asked.Add(size); return Task.FromResult(accept); };
        var maintenance = Create(_ => Task.FromResult(Available(version)), (register, _, control, _) =>
        {
            Assert.False(register);
            calls++;
            version = after;
            return Task.FromResult(Completed(control, code));
        });
        Assert.Equal(WinGetComponentOutcome.Cancelled, await maintenance.RunAsync(_ => { }, default, Answer(false)));
        Assert.Equal(0, calls);
        Assert.Equal((WinGetComponentOutcome)expected, await maintenance.RunAsync(_ => { }, default, Answer(true)));
        Assert.Equal(1, calls);
        // The Store does not publish the size: the notice must not receive a number.
        Assert.Equal([null, null], asked);
        Assert.False(Store.HasReceipt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData((int)WinGetComponentOutcome.Cancelled)]
    public async Task Startup_never_downloads_an_update_before_a_completed_preparation(int? preparation)
    {
        State.WritePreparation(preparation is { } outcome ? new((WinGetComponentOutcome)outcome) : null);
        Assert.Equal(WinGetComponentOutcome.Deferred, await Create(OldClient).RunAsync(_ => { }, default));
        Assert.Null(State.ReadAttempt());

        var registered = false;
        var missing = Create(_ => Task.FromResult(registered ? Available("v1.10.390") : new()), (register, _, control, _) =>
        {
            Assert.True(register);
            registered = true;
            return Task.FromResult(Completed(control));
        });
        Assert.Equal(WinGetComponentOutcome.Registered, await missing.RunAsync(_ => { }, default));
    }

    [Fact]
    public async Task Update_publishes_the_new_version_to_App_center_and_Updates()
    {
        var version = "v1.10.390";
        var winGet = new WinGetService(() => @"C:\fixture\winget.exe", (start, _, _, _, _) =>
        {
            var items = start.ArgumentList;
            if (items[0] == "--version") return Task.FromResult(new ProcessRunResult { Output = [version] });
            if (items[0] == "source")
            {
                var official = items[3] == "msstore" ? """
                    {"Name":"msstore","Arg":"https://storeedgefd.dsx.mp.microsoft.com/v9.0","Type":"Microsoft.Rest","Identifier":"StoreEdgeFD","TrustLevel":["Trusted"]}
                    """ : """
                    {"Name":"winget","Arg":"https://cdn.winget.microsoft.com/cache","Type":"Microsoft.PreIndexed.Package","Identifier":"Microsoft.Winget.Source_8wekyb3d8bbwe","Data":"Microsoft.Winget.Source_8wekyb3d8bbwe","TrustLevel":["Trusted","StoreOrigin"]}
                    """;
                return Task.FromResult(new ProcessRunResult { Output = [official] });
            }

            return Task.FromResult(items[2] == "winget" && version == "v1.12.470" ? new ProcessRunResult
            {
                Output =
                [
                    "Name         Id           Version   Available Source",
                    "----------------------------------------------------",
                    "Fixture App  Fixture.App  1.0       1.1       winget",
                ],
            } : new ProcessRunResult { ExitCode = unchecked((int)0x8A15002B) });
        });
        Assert.Equal("WinGetVersionUnsupported", await ((IAppWinGet)winGet).CheckAppInstallationAsync(default));
        var progress = new List<WinGetComponentProgress>();
        var maintenance = Create(winGet.DetectAsync, (register, output, control, _) =>
        {
            Assert.False(register);
            Assert.True(Store.HasReceipt);
            version = "v1.12.470";
            output?.Invoke("5 MB / 10 MB");
            output?.Invoke(" 45,5%");
            return Task.FromResult(Completed(control));
        });
        Assert.Equal(WinGetComponentOutcome.Updated, await maintenance.RunAsync(progress.Add, default));
        Assert.Null(await ((IAppWinGet)winGet).CheckAppInstallationAsync(default));
        Assert.Equal(version, (await winGet.DetectAsync()).Version);
        Assert.Equal(version, winGet.LastDetection?.Version);
        var updates = await winGet.ListUpdatesAsync();
        Assert.False(updates.Failed);
        Assert.Equal("Fixture.App", Assert.Single(updates.Packages).Id);
        Assert.Contains(new WinGetComponentProgress(true, .5), progress);
        Assert.Contains(new WinGetComponentProgress(true, .455), progress);
        Assert.False(Store.HasReceipt);
        Assert.Equal(_clock.GetUtcNow(), State.ReadAttempt()?.LastSuccessfulUpdateUtc);
    }

    [Theory]
    [InlineData("v1.12.470", 1, (int)WinGetComponentOutcome.Registered)]
    [InlineData("v1.10.390", 2, (int)WinGetComponentOutcome.Updated)]
    [InlineData(null, 1, (int)WinGetComponentOutcome.RegistrationUnavailable)]
    public async Task Missing_alias_uses_registration_then_checks_the_result(string? registeredVersion, int expectedCalls,
        int expected)
    {
        string? version = null;
        var calls = new List<bool>();
        var maintenance = Create(_ => Task.FromResult(version is null ? new() : Available(version)), (register, _, control, _) =>
        {
            calls.Add(register);
            version = register ? registeredVersion : "v1.12.470";
            return Task.FromResult(Completed(control, version is null ? 0x80073CF1u : 0));
        });
        Assert.Equal((WinGetComponentOutcome)expected, await maintenance.RunAsync(_ => { }, default));
        Assert.Equal(expectedCalls, calls.Count);
        Assert.True(calls[0]);
        Assert.False(Store.HasReceipt);
    }

    [Theory]
    [InlineData("ok", (int)WinGetComponentOutcome.Registered, 1)]
    [InlineData("startup", (int)WinGetComponentOutcome.RegistrationUnavailable, 0)]
    [InlineData("declined", (int)WinGetComponentOutcome.Cancelled, 0)]
    [InlineData("cancelled-notice", (int)WinGetComponentOutcome.Cancelled, 0)]
    [InlineData("offline", (int)WinGetComponentOutcome.Offline, 0)]
    [InlineData("cancelled", (int)WinGetComponentOutcome.Cancelled, 0)]
    [InlineData("altered", (int)WinGetComponentOutcome.VerificationFailed, 0)]
    [InlineData("redirect", (int)WinGetComponentOutcome.VerificationFailed, 0)]
    [InlineData("unsigned", (int)WinGetComponentOutcome.VerificationFailed, 0)]
    [InlineData("refused", (int)WinGetComponentOutcome.RegistrationUnavailable, 1)]
    [InlineData("sideload-policy", (int)WinGetComponentOutcome.PolicyBlocked, 1)]
    public async Task Windows_without_App_Installer_gets_only_the_verified_official_package(string scenario, int expected, int installs)
    {
        const string repository = "https://github.com/microsoft/winget-cli/releases/download/v1.30.320/";
        const string dependency = "Microsoft.VCLibs.140.00_14.0.33519.0_x64.appx";
        var bundle = new byte[300_000];
        Random.Shared.NextBytes(bundle);
        using var archive = new MemoryStream();
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var name in new[] { "x64/" + dependency, "x86/Microsoft.VCLibs.140.00_14.0.33519.0_x86.appx", "x64/../../escape_1_x64.appx" })
                zip.CreateEntry(name).Open().Dispose();
        var files = new Dictionary<string, byte[]>
        {
            [AppInstallerPackage.BundleName] = bundle, ["DesktopAppInstaller_Dependencies.zip"] = archive.ToArray(),
        };
        var assets = string.Join(',', files.Select(file => $$"""
            {"name":"{{file.Key}}","size":{{file.Value.Length}},"digest":"sha256:{{Convert.ToHexString(SHA256.HashData(file.Value))}}","browser_download_url":"{{repository}}{{file.Key}}"}
            """));
        using var stop = new CancellationTokenSource();
        var accepted = false;
        Task<bool> Confirm(long? size)
        {
            Assert.Equal(files.Values.Sum(file => (long)file.Length), size);
            if (scenario == "cancelled-notice")
            {
                stop.Cancel();
                return new TaskCompletionSource<bool>().Task;
            }
            accepted = scenario != "declined";
            return Task.FromResult(accepted);
        }
        using var http = new HttpClient(new Responder(request =>
        {
            var url = request.RequestUri!.AbsoluteUri;
            if (scenario == "offline") throw new HttpRequestException("offline");
            if (url == "https://api.github.com/repos/microsoft/winget-cli/releases/latest")
                return new() { Content = new StringContent($$"""{"tag_name":"v1.30.320","draft":false,"prerelease":false,"assets":[{{assets}}]}""") };
            Assert.StartsWith(repository, url);
            Assert.True(accepted);
            if (scenario == "cancelled") stop.Cancel();
            if (scenario == "redirect") return new(HttpStatusCode.Found) { Headers = { Location = new("https://example.com/package") } };
            var content = (byte[])files[Path.GetFileName(request.RequestUri.LocalPath)].Clone();
            if (scenario == "altered") content[0] ^= 1;
            return new() { Content = new ByteArrayContent(content) };
        }));
        string? version = null;
        var installed = 0;
        var folder = Path.Combine(_root, "package");
        // Left by an app that ended during a download: every attempt clears it, including the one at startup.
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "partial"), "");
        var package = new AppInstallerPackage(folder, (source, _, control, _) =>
        {
            installed++;
            Assert.Equal(["Microsoft.DesktopAppInstaller_8wekyb3d8bbwe.msixbundle", dependency],
                Directory.GetFiles(source).Select(file => Path.GetFileName(file)!).Order(StringComparer.Ordinal));
            Assert.Equal($"-Path '{Path.Combine(source, AppInstallerPackage.BundleName)}' -DependencyPath '{Path.Combine(source, dependency)}'",
                WinGetComponentCommands.PackageArguments(source));
            var code = scenario switch { "refused" => 0x80073CF3u, "sideload-policy" => 0x80073CFFu, _ => 0u };
            if (code == 0) version = "v1.30.320";
            return Task.FromResult(Completed(control, code));
        }, http, _ => scenario != "unsigned");
        var progress = new List<WinGetComponentProgress>();
        // The code that Windows really returns when there is no package to register.
        var maintenance = Create(_ => Task.FromResult(version is null ? new() : Available(version)),
            (_, _, control, _) => Task.FromResult(Completed(control, 0x80073CF9u)), package: package);

        Assert.Equal((WinGetComponentOutcome)expected,
            await maintenance.RunAsync(progress.Add, stop.Token, scenario == "startup" ? null : Confirm));
        Assert.Equal(installs, installed);
        Assert.False(Directory.Exists(folder));
        Assert.False(Store.HasReceipt);
        if (installs == 1) Assert.Contains(new WinGetComponentProgress(true, 1, Downloading: true), progress);
    }

    private sealed class Responder(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(respond(request));
    }

    [Theory]
    [InlineData(0x80072EE7u, (int)WinGetComponentOutcome.Offline)]
    [InlineData(0x8A15010Fu, (int)WinGetComponentOutcome.PolicyBlocked)]
    [InlineData(0x8A150046u, (int)WinGetComponentOutcome.ConsentRequired)]
    [InlineData(0x8A15002Bu, (int)WinGetComponentOutcome.UpdateUnavailable)]
    [InlineData(5u, (int)WinGetComponentOutcome.Failed)]
    [InlineData(0u, (int)WinGetComponentOutcome.Unverified)]
    public async Task Results_include_the_real_exit_code_and_zero_requires_revalidation(uint code, int expected)
    {
        var maintenance = Create(OldClient, (_, _, control, _) => Task.FromResult(Completed(control, code)));
        Assert.Equal((WinGetComponentOutcome)expected, await maintenance.RunAsync(_ => { }, default));
        var attempt = State.ReadAttempt()!;
        Assert.Equal((WinGetComponentOutcome)expected, attempt.Outcome);
        Assert.Equal(unchecked((int)code), attempt.ExitCode);
        Assert.Null(attempt.LastSuccessfulUpdateUtc);
        Assert.Equal(code == 0, Store.HasReceipt);
    }

    [Fact]
    public async Task Policy_and_wrong_interactive_session_never_launch_changes()
    {
        var blocked = Create(OldClient, policy: _ => true);
        Assert.Equal(WinGetComponentOutcome.PolicyBlocked, await blocked.RunAsync(_ => { }, default));
        Assert.Equal(WinGetComponentOutcome.PolicyBlocked, State.ReadAttempt()?.Outcome);
        var wrongUser = Create(_ => throw new InvalidOperationException(), desktop: () => false);
        Assert.Equal(WinGetComponentOutcome.SessionUnavailable, await wrongUser.RunAsync(_ => { }, default));
    }

    [Fact]
    public async Task Failure_is_shared_by_portable_copies_and_both_clocks_must_reach_24_hours()
    {
        var changes = 0;
        Task<ProcessRunResult> Fail(bool _, Action<string>? output, WinGetProcessControl control, CancellationToken token)
        {
            Interlocked.Increment(ref changes);
            return Task.FromResult(Completed(control, 0x80072EE7));
        }

        Assert.Equal(WinGetComponentOutcome.Offline, await Create(OldClient, Fail).RunAsync(_ => { }, default));
        Assert.Equal(WinGetComponentOutcome.Deferred, await Create(OldClient, Fail).RunAsync(_ => { }, default));
        _clock.Now += TimeSpan.FromDays(5);
        Assert.Equal(WinGetComponentOutcome.Deferred, await Create(OldClient, Fail).RunAsync(_ => { }, default));
        _uptime += (long)TimeSpan.FromDays(1).TotalMilliseconds;
        _clock.Now -= TimeSpan.FromDays(6);
        Assert.Equal(WinGetComponentOutcome.Deferred, await Create(OldClient, Fail).RunAsync(_ => { }, default));
        _clock.Now += TimeSpan.FromDays(2);
        Assert.Equal(WinGetComponentOutcome.Offline, await Create(OldClient, Fail).RunAsync(_ => { }, default));
        Assert.Equal(2, changes);
    }

    [Theory]
    [InlineData("boot-2", 72)]
    [InlineData("boot-2", 0.5)]
    [InlineData(null, 72)]
    public async Task Failed_attempt_counts_time_offline_and_through_reboots(string? nextBoot, double initialUptimeHours)
    {
        _uptime = (long)TimeSpan.FromHours(initialUptimeHours).TotalMilliseconds;
        var changes = 0;
        var initial = _clock.Now;
        var maintenance = Create(OldClient, (_, _, control, _) =>
        {
            changes++;
            return Task.FromResult(Completed(control, 5));
        });

        Assert.Equal(WinGetComponentOutcome.Failed, await maintenance.RunAsync(_ => { }, default));
        _boot = nextBoot;
        _uptime = (long)TimeSpan.FromHours(1).TotalMilliseconds;
        _clock.Now = initial.AddHours(24).AddMilliseconds(-1);
        Assert.Equal(WinGetComponentOutcome.Deferred, await maintenance.RunAsync(_ => { }, default));

        _boot = nextBoot is null ? null : "boot-3";
        _clock.Now = initial.AddHours(24);
        Assert.Equal(WinGetComponentOutcome.Failed, await maintenance.RunAsync(_ => { }, default));
        _boot = nextBoot is null ? null : "boot-4";
        _clock.Now = initial.AddHours(48);
        Assert.Equal(WinGetComponentOutcome.Failed, await maintenance.RunAsync(_ => { }, default));
        Assert.Equal(3, changes);
    }

    [Fact]
    public async Task Backward_clock_starts_a_persisted_cooldown_without_rewriting_the_attempt()
    {
        var initial = _clock.Now;
        var maintenance = Create(OldClient, (_, _, control, _) => Task.FromResult(Completed(control, 5)));
        Assert.Equal(WinGetComponentOutcome.Failed, await maintenance.RunAsync(_ => { }, default));

        _boot = "boot-2";
        _uptime = 1000;
        _clock.Now = initial.AddYears(-1);
        Assert.Equal(WinGetComponentOutcome.Deferred, await maintenance.RunAsync(_ => { }, default));
        Assert.Equal(initial, State.ReadAttempt()?.AttemptUtc);

        _boot = "boot-3";
        _clock.Now = _clock.Now.AddHours(23);
        Assert.Equal(WinGetComponentOutcome.Deferred, await maintenance.RunAsync(_ => { }, default));
        _clock.Now = _clock.Now.AddHours(1);
        Assert.Equal(WinGetComponentOutcome.Failed, await maintenance.RunAsync(_ => { }, default));
    }

    [Fact]
    public async Task Restoring_the_clock_across_boots_respects_the_original_window()
    {
        var initial = _clock.Now;
        var maintenance = Create(OldClient, (_, _, control, _) => Task.FromResult(Completed(control, 5)));
        Assert.Equal(WinGetComponentOutcome.Failed, await maintenance.RunAsync(_ => { }, default));
        _boot = "boot-2";
        _uptime = 1000;
        _clock.Now = initial.AddHours(-3);
        Assert.Equal(WinGetComponentOutcome.Deferred, await maintenance.RunAsync(_ => { }, default));
        _clock.Now = initial.AddHours(22);
        Assert.Equal(WinGetComponentOutcome.Deferred, await maintenance.RunAsync(_ => { }, default));
        _clock.Now = initial.AddHours(24);
        Assert.Equal(WinGetComponentOutcome.Failed, await maintenance.RunAsync(_ => { }, default));
    }

    [Fact]
    public async Task Legacy_attempt_without_boot_marker_uses_the_persisted_utc_window()
    {
        var initial = _clock.Now;
        using (Store.BeginBatch())
            State.WriteAttempt(new(initial, _uptime, initial, WinGetComponentOutcome.Failed, null));
        _clock.Now = initial.AddHours(24);
        _uptime = 1000;
        var maintenance = Create(OldClient, (_, _, control, _) => Task.FromResult(Completed(control, 5)));
        Assert.Equal(WinGetComponentOutcome.Failed, await maintenance.RunAsync(_ => { }, default));
    }

    [Fact]
    public async Task Concurrent_attempt_and_existing_package_lease_exclude_maintenance()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = Create(OldClient, async (_, _, control, _) =>
        {
            started.SetResult();
            await finish.Task;
            return Completed(control, 5);
        }).RunAsync(_ => { }, default);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            Assert.Equal(WinGetComponentOutcome.Busy, await Create(OldClient).RunAsync(_ => { }, default));
            Assert.Throws<IOException>(() => Store.BeginBatch());
            Assert.Throws<IOException>(() => Store.AcquireComponentRead());
        }
        finally { finish.SetResult(); }
        Assert.Equal(WinGetComponentOutcome.Failed, await first);
        using var reader = Store.AcquireComponentRead();
        using var secondReader = Store.AcquireComponentRead();
        Assert.Equal(WinGetComponentOutcome.Busy, await Create(OldClient).RunAsync(_ => { }, default));
    }

    [Fact]
    public async Task Fixture_timing_distinguishes_current_client_from_a_delayed_Store_update()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var version = "v1.12.470";
        Task<WinGetAvailability> Detect(CancellationToken _) => Task.FromResult(Available(version));
        Assert.Equal(WinGetComponentOutcome.Current, await Create(Detect).RunAsync(_ => { }, default));
        var current = watch.Elapsed.TotalMilliseconds;

        version = "v1.10.390";
        watch.Restart();
        var maintenance = Create(Detect, async (_, _, control, token) =>
        {
            await Task.Delay(250, token);
            version = "v1.12.470";
            return Completed(control);
        });
        Assert.Equal(WinGetComponentOutcome.Updated, await maintenance.RunAsync(_ => { }, default));
        _output.WriteLine(FormattableString.Invariant(
            $"Current client: {current:F1} ms. Store fixture with 250 ms delay: {watch.Elapsed.TotalMilliseconds:F1} ms."));
    }

    [Fact]
    public async Task Portable_updater_helper_identity_blocks_maintenance_after_parent_releases_its_lease()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        using (Store.BeginBatch())
            State.MarkPortableUpdater(WinGetNative.CaptureIdentity(process.SafeHandle, (uint)process.Id)!);
        Assert.Equal(WinGetComponentOutcome.Busy, await Create(OldClient).RunAsync(_ => { }, default));
        Assert.Null(State.ReadAttempt());
    }

    [Fact]
    public async Task Crash_leaves_a_daily_attempt_and_the_existing_receipt_guard()
    {
        using (Store.BeginBatch(requireNoReceipt: false))
            State.WriteAttempt(new(_clock.Now, _uptime, _clock.Now, WinGetComponentOutcome.Running, null));
        using (Store.BeginExternal(PackageChangeKind.AppInstall, WinGetComponentCommands.Target)) { }
        Assert.Equal(WinGetComponentOutcome.Busy, await Create(OldClient).RunAsync(_ => { }, default));
        Assert.Equal(WinGetComponentOutcome.Interrupted, State.ReadAttempt()?.Outcome);
        Assert.True(Store.HasReceipt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancellation_or_timeout_detaches_without_terminating_the_deployment(bool cancel)
    {
        using var source = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var processId = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var maintenance = Create(OldClient, (_, _, control, token) =>
            ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("never"), line =>
            {
                if (!line.StartsWith("ready ", StringComparison.Ordinal)) return;
                processId.TrySetResult(int.Parse(line[6..]));
                started.TrySetResult();
            }, token, control, usePseudoConsole: true), timeout: cancel ? null : TimeSpan.FromSeconds(2));
        var run = maintenance.RunAsync(_ => { }, source.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(8));
        using var process = System.Diagnostics.Process.GetProcessById(await processId.Task);
        try
        {
            if (cancel) source.Cancel();
            var expected = cancel ? WinGetComponentOutcome.Cancelled : WinGetComponentOutcome.TimedOut;
            Assert.Equal(expected, await run.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(expected, State.ReadAttempt()?.Outcome);
            Assert.False(process.HasExited);
            using var receipt = Store.OpenForReview();
            Assert.True(receipt.Outcome?.Interrupted);
            Assert.Equal((uint)process.Id, receipt.Identity?.Pid);
        }
        finally
        {
            if (!process.HasExited) process.Kill();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public void Worker_allowlist_only_adds_the_exact_Store_product_and_registration()
    {
        var upgrade = WinGetComponentCommands.Upgrade(StandardWinGetWorker.AliasMarker).ArgumentList.ToArray();
        Assert.True(StandardWinGetWorker.IsAllowed(upgrade, true));
        Assert.False(StandardWinGetWorker.IsAllowed(upgrade, false));
        Assert.False(StandardWinGetWorker.IsAllowed([..upgrade, "--accept-source-agreements"], true));
        Assert.False(StandardWinGetWorker.IsAllowed([..upgrade, "--all"], true));
        upgrade[2] = "9OTHERAPP0";
        Assert.False(StandardWinGetWorker.IsAllowed(upgrade, true));
        var register = WinGetComponentCommands.Registration().ArgumentList.ToArray();
        Assert.True(StandardWinGetWorker.IsAllowed(register, true));
        Assert.False(StandardWinGetWorker.IsAllowed([..register, "other-account"], true));
    }

    public WinGetComponentMaintenanceTests(Xunit.Abstractions.ITestOutputHelper output)
    {
        _output = output;
        // Startup updates an unsupported client only for someone who already completed the preparation.
        State.WritePreparation(new(WinGetComponentOutcome.Updated));
    }

    private WinGetComponentMaintenance Create(Func<CancellationToken, Task<WinGetAvailability>> detect,
        Func<bool, Action<string>?, WinGetProcessControl, CancellationToken, Task<ProcessRunResult>>? change = null,
        Func<bool, bool>? policy = null, Func<bool>? desktop = null, TimeSpan? timeout = null,
        AppInstallerPackage? package = null) =>
        new(Store, detect, change ?? ((_, _, _, _) => throw new InvalidOperationException("Unexpected change")),
            policy ?? (_ => false), desktop ?? (() => true), _clock, () => _uptime, timeout, package);

    private static Task<WinGetAvailability> OldClient(CancellationToken _) => Task.FromResult(Available("v1.10.390"));

    private static WinGetAvailability Available(string version) => new()
        { IsInstalled = true, Version = version, ExecutablePath = "winget.exe" };

    private static ProcessRunResult Completed(WinGetProcessControl control, uint exitCode = 0)
    {
        control.PersistLaunchIntent?.Invoke();
        control.RootIdentity = new(123, 456);
        return new()
        {
            HasExitCode = true, ExitCode = unchecked((int)exitCode),
            Observation = new(ControlledProcessState.Exited, DelegatedProcessState.Possible),
        };
    }

    public void Dispose()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(_root, recursive: true);
                return;
            }
            catch (DirectoryNotFoundException) { return; }
            catch (IOException error) when (attempt < 4 && (error.HResult & 0xFFFF) is 32 or 33)
            {
                // A transient sharing violation can follow the fixture's atomic receipt replacement.
                Thread.Sleep(TimeSpan.FromMilliseconds(50 * (attempt + 1)));
            }
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        internal DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
