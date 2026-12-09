using System.Diagnostics;
using System.IO;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Tests;

public sealed class PostRc23Etapa7bTests
{
    [Fact]
    public void Viber_official_icon_source_uses_direct_first_party_https_favicon()
    {
        Assert.Equal("https://account.viber.com/favicon.ico", AppCenterIcons.OfficialSources["viber"]);
    }

    [Fact]
    public async Task Short_lived_job_child_spawning_breakaway_grandchild_is_tracked_as_known_active()
    {
        var root = Directory.CreateTempSubdirectory("WinCore.Etapa7b.").FullName;
        var marker = Path.Combine(root, "grandchild.pid");
        var release = Path.Combine(root, "grandchild.release");
        Process? grandchild = null;
        try
        {
            var start = WinGetCancellationTests.Fixture("brief-relay");
            start.ArgumentList.Add(marker);
            start.ArgumentList.Add(release);
            var delegates = Array.Empty<WinGetProcessIdentity>();
            var control = new WinGetProcessControl
            {
                DelegateSettleWindow = TimeSpan.FromMilliseconds(400),
                PersistRoot = _ => { },
                PersistDelegates = items => delegates = items,
            };

            var run = await ProcessRunner.RunWinGetAsync(start, null, CancellationToken.None, control, externalInstallerPossible: true);
            var pid = int.Parse(WinGetCancellationTests.ReadFixtureFile(marker));
            grandchild = Process.GetProcessById(pid);

            Assert.True(run.HasExitCode);
            Assert.Equal(0, run.ExitCode);
            Assert.False(grandchild.HasExited);
            Assert.Equal(DelegatedProcessState.KnownActive, run.Observation.Delegation);
            Assert.Contains(delegates, item => item.Pid == (uint)pid);
            Assert.True(control.HasActivityAtRelease());

            File.WriteAllText(release, "go");
            await grandchild.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(control.HasActivityAtRelease());
        }
        finally
        {
            try { File.WriteAllText(release, "go"); } catch { }
            if (grandchild is not null)
            {
                try
                {
                    if (!grandchild.HasExited) grandchild.Kill();
                    await grandchild.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
                catch { }
                grandchild.Dispose();
            }
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task AppCenter_live_delegate_during_post_install_detection_keeps_receipt_and_stops_next_app()
    {
        var root = Directory.CreateTempSubdirectory("WinCore.AppCenter7b.").FullName;
        using var owned = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "PING.EXE"))
        {
            CreateNoWindow = true, UseShellExecute = false, ArgumentList = { "-n", "25", "127.0.0.1" },
        })!;
        try
        {
            var identity = WinGetNative.CaptureIdentity(owned.SafeHandle, (uint)owned.Id)!;
            var store = new WinGetInterruptionStore(root, () => WinGetOperationTests.BootBefore);
            var history = new FakeHistoryService();
            var winGet = new DelegateDuringDetectionWinGet(identity);
            var center = new AppCenter(winGet, history);

            var report = await center.RunAsync(["git", "7zip"], _ => true,
                (PackageChangeKind kind, string target, out PackageChangeReservation? reservation) =>
                {
                    reservation = new PackageChangeReservation(store.BeginExternal(kind, target), () => { });
                    return true;
                },
                _ => { }, CancellationToken.None);

            Assert.True(report.QueueBlocked);
            Assert.Equal(["git"], winGet.Installed);
            Assert.Equal(AppInstallState.Interrupted, report.Results[0].State);
            Assert.Equal(AppInstallState.Waiting, report.Results[1].State);
            Assert.True(store.HasReceipt);
            using var receipt = store.OpenForReview();
            Assert.Equal(WinGetPendingReason.Active, receipt.Outcome?.PendingReason);
            Assert.Contains(identity, receipt.Delegates);
        }
        finally
        {
            if (!owned.HasExited) owned.Kill();
            await owned.WaitForExitAsync();
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private sealed class DelegateDuringDetectionWinGet(WinGetProcessIdentity liveDelegate) : IAppWinGet
    {
        private WinGetProcessControl? _control;
        private bool _installed;
        internal List<string> Installed { get; } = [];

        public Task<EssentialDetection> DetectAppAsync(string id, CancellationToken token)
        {
            if (id == "git" && _installed)
            {
                _control!.RememberJobMembers([liveDelegate]);
                return Task.FromResult(new EssentialDetection(EssentialState.Installed, "2.50.0"));
            }
            return Task.FromResult(new EssentialDetection(EssentialState.NotInstalled));
        }

        public Task<ProcessRunResult> InstallAppAsync(string id, Action<string, double?> stage,
            WinGetProcessControl control, CancellationToken token)
        {
            _control = control;
            Installed.Add(id);
            control.PersistLaunchIntent?.Invoke();
            control.RootIdentity = new(int.MaxValue, 1);
            _installed = true;
            return Task.FromResult(new ProcessRunResult { HasExitCode = true, ExitCode = 0, Observation = WinGetOperationFixture.Complete });
        }

        public Task<(WinGetPackage? Package, AppCatalogState State)> VerifyAppAsync(WinGetPackage package, CancellationToken token) =>
            Task.FromResult<(WinGetPackage?, AppCatalogState)>((package, AppCatalogState.Ready));
    }
}
