using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using Xunit;

namespace WinCoreManager.Tests;

public sealed class AppCenterQueueReliabilityTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WinCore.AppCenterRel." + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Repro_OpenCode_exit0_with_launched_post_install_app_must_confirm_and_advance_queue()
    {
        var store = new WinGetInterruptionStore(_root, () => "100");
        var history = new RecordingHistory();
        var childPid = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lab = new ProcessAppLab
        {
            OnInstall = (package, output, control, token) =>
            {
                if (package.Id == "Anomaly.OpenCode.Desktop")
                {
                    control.DelegateSettleWindow = TimeSpan.FromMilliseconds(500);
                    return ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("orphan"), line =>
                    {
                        output?.Invoke(line);
                        if (line.StartsWith("child ", StringComparison.Ordinal) && int.TryParse(line[6..], out var pid))
                            childPid.TrySetResult(pid);
                    }, token, control, externalInstallerPossible: true);
                }
                return ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("supervised-success"), output, token, control, externalInstallerPossible: true);
            },
            InstalledAfterLaunch = _ => true,
        };

        var appCenter = new AppCenter(lab.Service, history)
        {
            PostInstallCheckDelay = TimeSpan.FromMilliseconds(100),
            VerificationDelays = [TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10)],
            // The launched process is the executable the product registered as its own.
            PostInstallSurvivorCheck = (_, active) => WinGetPostInstallApp.AreRegisteredApplication(active,
                [WinGetCancellationTests.Fixture("never").FileName]),
        };
        var report = await appCenter.RunAsync(["opencode", "git"], _ => true, Reserve(store), _ => { }, default);

        try
        {
            Assert.False(report.QueueBlocked, "Queue must not block when exit code is 0, no installer is running, and package is confirmed installed.");
            Assert.Equal([AppInstallState.Installed, AppInstallState.Installed], report.Results.Select(r => r.State));
            Assert.False(store.HasReceipt);
            // Launched app process must NEVER be force-killed.
            if (childPid.Task.IsCompletedSuccessfully)
            {
                using var child = Process.GetProcessById(await childPid.Task);
                Assert.False(child.HasExited);
            }
        }
        finally
        {
            if (childPid.Task.IsCompletedSuccessfully)
            {
                var pid = await childPid.Task;
                try { using var p = Process.GetProcessById(pid); if (!p.HasExited) p.Kill(); }
                catch { }
            }
        }
    }

    [Fact]
    public async Task Repro_Firefox_exit0_with_delayed_inventory_registration_must_confirm_and_not_fail()
    {
        var store = new WinGetInterruptionStore(_root, () => "100");
        var history = new RecordingHistory();
        var listCalls = 0;
        var stages = new List<AppInstallState>();
        var lab = new ProcessAppLab
        {
            OnInstall = (_, output, control, token) =>
                ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("supervised-success"), output, token, control, externalInstallerPossible: true),
            InstalledAfterLaunch = id =>
            {
                if (id != "Mozilla.Firefox") return true;
                listCalls++;
                return listCalls >= 2;
            },
        };

        var appCenter = new AppCenter(lab.Service, history)
        {
            VerificationDelays = [TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10)],
        };
        var report = await appCenter.RunAsync(["firefox", "git"], _ => true, Reserve(store), p => stages.Add(p.State), default);

        Assert.False(report.QueueBlocked);
        Assert.Equal([AppInstallState.Installed, AppInstallState.Installed], report.Results.Select(r => r.State));
        Assert.Contains(AppInstallState.Verifying, stages);
        Assert.False(store.HasReceipt);
    }

    [Fact]
    public async Task Repro_Firefox_exit0_with_short_lived_breakaway_helper_must_wait_and_confirm()
    {
        var store = new WinGetInterruptionStore(_root, () => "100");
        var history = new RecordingHistory();
        Directory.CreateDirectory(_root);
        var marker = Path.Combine(_root, "helper-started");
        var release = Path.Combine(_root, "helper-release");
        var lab = new ProcessAppLab
        {
            OnInstall = (package, output, control, token) =>
            {
                if (package.Id == "Mozilla.Firefox")
                {
                    control.DelegateSettleWindow = TimeSpan.FromSeconds(5);
                    var start = WinGetCancellationTests.Fixture("quiet-delegate");
                    start.ArgumentList.Add(marker);
                    start.ArgumentList.Add(release);
                    _ = Task.Run(async () =>
                    {
                        await WinGetCancellationTests.WaitUntilAsync(() => File.Exists(marker));
                        await Task.Delay(250);
                        File.WriteAllText(release, "done");
                    });
                    return ProcessRunner.RunWinGetAsync(start, output, token, control, externalInstallerPossible: true);
                }
                return ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("supervised-success"), output, token, control, externalInstallerPossible: true);
            },
            InstalledAfterLaunch = _ => File.Exists(release),
        };

        var appCenter = new AppCenter(lab.Service, history)
        {
            VerificationDelays = [TimeSpan.FromMilliseconds(10)],
        };
        var report = await appCenter.RunAsync(["firefox", "git"], _ => true, Reserve(store), _ => { }, default);

        Assert.False(report.QueueBlocked);
        Assert.Equal([AppInstallState.Installed, AppInstallState.Installed], report.Results.Select(r => r.State));
        Assert.False(store.HasReceipt);
    }

    [Fact]
    public async Task Exit0_without_inventory_confirmation_reports_unconfirmed_without_inventing_failure_or_blocking_queue()
    {
        var store = new WinGetInterruptionStore(_root, () => "100");
        var history = new RecordingHistory();
        var lab = new ProcessAppLab
        {
            OnInstall = (_, output, control, token) =>
                ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("supervised-success"), output, token, control, externalInstallerPossible: true),
            InstalledAfterLaunch = id => id != "Mozilla.Firefox",
        };

        var appCenter = new AppCenter(lab.Service, history)
        {
            VerificationDelays = [TimeSpan.Zero, TimeSpan.Zero],
        };
        var report = await appCenter.RunAsync(["firefox", "git"], _ => true, Reserve(store), _ => { }, default);

        Assert.False(report.QueueBlocked);
        Assert.Equal([AppInstallState.Unconfirmed, AppInstallState.Installed], report.Results.Select(r => r.State));
        Assert.Equal("Functional.AppError.InventoryNotConfirmed", report.Results[0].Stage);
        Assert.Equal(0, report.Results[0].ExitCode);
        Assert.False(store.HasReceipt);
    }

    [Fact]
    public async Task Clean_installer_failure_preserves_and_continues_remaining_items()
    {
        var store = new WinGetInterruptionStore(_root, () => "100");
        var history = new RecordingHistory();
        var lab = new ProcessAppLab
        {
            OnInstall = (package, output, control, token) =>
            {
                if (package.Id == "Mozilla.Firefox")
                {
                    var start = WinGetCancellationTests.Fixture("supervised-exit-code");
                    start.ArgumentList.Add("1603");
                    return ProcessRunner.RunWinGetAsync(start, output, token, control, externalInstallerPossible: true);
                }
                return ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("supervised-success"), output, token, control, externalInstallerPossible: true);
            },
            InstalledAfterLaunch = id => id != "Mozilla.Firefox",
        };

        var appCenter = new AppCenter(lab.Service, history) { VerificationDelays = [TimeSpan.Zero] };
        var report = await appCenter.RunAsync(["firefox", "git"], _ => true, Reserve(store), _ => { }, default);

        Assert.False(report.QueueBlocked);
        Assert.Equal([AppInstallState.Failed, AppInstallState.Installed], report.Results.Select(r => r.State));
        Assert.Equal(1603, report.Results[0].ExitCode);
        Assert.False(store.HasReceipt);
    }

    [Theory]
    [InlineData(1223, AppInstallState.Cancelled, false)]
    [InlineData(3010, AppInstallState.RestartRequired, true)]
    [InlineData(1618, AppInstallState.Interrupted, true)]
    public async Task Elevation_declined_restart_required_and_winget_busy_are_classified_accurately(
        int exitCode, AppInstallState expectedState, bool expectedBlocked)
    {
        var store = new WinGetInterruptionStore(_root, () => "100");
        var history = new RecordingHistory();
        var lab = new ProcessAppLab
        {
            OnInstall = (package, output, control, token) =>
            {
                if (package.Id == "Mozilla.Firefox")
                {
                    var start = WinGetCancellationTests.Fixture("supervised-exit-code");
                    start.ArgumentList.Add(exitCode.ToString(CultureInfo.InvariantCulture));
                    return ProcessRunner.RunWinGetAsync(start, output, token, control, externalInstallerPossible: true);
                }
                return ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("supervised-success"), output, token, control, externalInstallerPossible: true);
            },
            InstalledAfterLaunch = id => id != "Mozilla.Firefox",
        };

        var appCenter = new AppCenter(lab.Service, history) { VerificationDelays = [TimeSpan.Zero] };
        var report = await appCenter.RunAsync(["firefox", "git"], _ => true, Reserve(store), _ => { }, default);

        Assert.Equal(expectedBlocked, report.QueueBlocked);
        Assert.Equal(expectedBlocked, store.HasReceipt);
        Assert.Equal(expectedState, report.Results[0].State);
        Assert.Equal(expectedBlocked ? AppInstallState.Waiting : AppInstallState.Installed, report.Results[1].State);
    }

    [Fact]
    public async Task Already_installed_via_precheck_or_winget_code_does_not_reinstall_or_fail()
    {
        var store = new WinGetInterruptionStore(_root, () => "100");
        var history = new RecordingHistory();
        var lab = new ProcessAppLab
        {
            PreInstalled = { "Git.Git" },
            OnInstall = (package, output, control, token) =>
            {
                var start = WinGetCancellationTests.Fixture("supervised-exit-code");
                start.ArgumentList.Add(unchecked((int)0x8A150061).ToString(CultureInfo.InvariantCulture));
                return ProcessRunner.RunWinGetAsync(start, output, token, control, externalInstallerPossible: true);
            },
            InstalledAfterLaunch = _ => true,
        };

        var appCenter = new AppCenter(lab.Service, history) { VerificationDelays = [TimeSpan.Zero] };
        var report = await appCenter.RunAsync(["git", "firefox"], _ => true, Reserve(store), _ => { }, default);

        Assert.False(report.QueueBlocked);
        Assert.Equal([AppInstallState.AlreadyInstalled, AppInstallState.AlreadyInstalled], report.Results.Select(r => r.State));
        Assert.DoesNotContain("Git.Git", lab.Launched);
        Assert.False(store.HasReceipt);
    }

    [Fact]
    public async Task Active_installer_child_in_temp_keeps_receipt_and_pauses_queue()
    {
        var store = new WinGetInterruptionStore(_root, () => "100");
        var history = new RecordingHistory();
        var childPid = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lab = new ProcessAppLab
        {
            OnInstall = (package, output, control, token) =>
            {
                control.DelegateSettleWindow = TimeSpan.FromMilliseconds(250);
                return ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("orphan"), line =>
                {
                    output?.Invoke(line);
                    if (line.StartsWith("child ", StringComparison.Ordinal) && int.TryParse(line[6..], out var pid))
                        childPid.TrySetResult(pid);
                }, token, control, externalInstallerPossible: true);
            },
            InstalledAfterLaunch = _ => false,
        };

        var appCenter = new AppCenter(lab.Service, history)
        {
            PostInstallCheckDelay = TimeSpan.FromMilliseconds(80),
            // Treat survivor as an installer (not an installed app).
            PostInstallSurvivorCheck = (_, _) => false,
        };
        var report = await appCenter.RunAsync(["firefox", "git"], _ => true, Reserve(store), _ => { }, default);

        try
        {
            Assert.True(report.QueueBlocked);
            Assert.Equal([AppInstallState.Interrupted, AppInstallState.Waiting], report.Results.Select(r => r.State));
            Assert.True(store.HasReceipt);
        }
        finally
        {
            if (childPid.Task.IsCompletedSuccessfully)
            {
                var pid = await childPid.Task;
                try { using var p = Process.GetProcessById(pid); if (!p.HasExited) p.Kill(); }
                catch { }
            }
        }
    }

    [Fact]
    public Task Live_queue_allows_removing_pending_item_and_cancelling_pending_without_stopping_active_install() =>
        WpfTestThread.Run(async () =>
        {
            var store = new WinGetInterruptionStore(_root, () => "100");
            var history = new RecordingHistory();
            var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var lab = new ProcessAppLab
            {
                OnInstall = async (package, output, control, token) =>
                {
                    if (package.Id == "Mozilla.Firefox")
                    {
                        firstStarted.TrySetResult();
                        await releaseFirst.Task;
                        Assert.False(token.IsCancellationRequested, "Cancelling pending items must NOT cancel the active installation.");
                        Assert.False(control.BatchStopRequested, "Cancelling pending items must NOT signal BatchStop on the active installation.");
                    }
                    return await ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("supervised-success"), output, token, control, externalInstallerPossible: true);
                },
                InstalledAfterLaunch = _ => true,
            };

            var appCenter = new AppCenter(lab.Service, history) { VerificationDelays = [TimeSpan.Zero] };
            var model = new EssentialsViewModel(new EssentialNavigation(_ => false), new EssentialInstallationService(),
                appCenter, new AppKitStore(new FunctionalStateStore(Path.Combine(_root, "kits"))),
                new AppCenterIcons(new FunctionalStateStore(Path.Combine(_root, "icons"))))
            {
                QueueStore = store,
                ConfirmInstallation = _ => true,
                ConfirmCancelPending = _ => true,
                TryReservePackageChange = Reserve(store),
            };
            await model.OpenAppCenterCommand.ExecuteAsync(null);
            model.SetAppSelected("firefox", true);
            model.SetAppSelected("git", true);
            model.SetAppSelected("7zip", true);

            var run = model.InstallSelectedAppsCommand.ExecuteAsync(null);
            await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

            // Closing now must not lose what is still waiting.
            Assert.Equal(["firefox", "git", "7zip"], store.LoadAppQueue()!.Items.Select(item => item.AppId));

            // Remove "git" while "firefox" is actively installing.
            Assert.True(model.TryRemovePendingFromQueue("git"));
            Assert.DoesNotContain(model.InstallationProgress, row => row.AppId == "git");

            // Cancel remaining pending item ("7zip") while "firefox" finishes cleanly.
            Assert.True(model.CancelPendingQueueItems());
            Assert.True(model.AppHub!.ShowPendingCancelledNotice);
            releaseFirst.SetResult();
            await run.WaitAsync(TimeSpan.FromSeconds(8));

            Assert.Equal(["Mozilla.Firefox"], lab.Launched);
            Assert.Equal(AppInstallState.Installed, model.InstallationProgress.Single(r => r.AppId == "firefox").State);
            Assert.Equal(AppInstallState.Cancelled, model.InstallationProgress.Single(r => r.AppId == "7zip").State);
            Assert.DoesNotContain(model.InstallationProgress, r => r.AppId == "git");
            Assert.False(store.HasReceipt);
        });

    [Fact]
    public Task Reopening_app_revalidates_saved_queue_and_resumes_without_duplicating_completed_apps() =>
        WpfTestThread.Run(async () =>
        {
            var store = new WinGetInterruptionStore(_root, () => "100");
            store.SaveAppQueue(new WinGetInterruptionStore.SavedAppInstallQueue(
            [
                new("firefox", AppInstallState.Installed, InstalledVersion: "162.0.2"),
                new("git", AppInstallState.Waiting),
                new("7zip", AppInstallState.Waiting),
            ], QueueBlocked: false, DateTime.UtcNow.Ticks));

            var history = new RecordingHistory();
            var lab = new ProcessAppLab
            {
                // Suppose "git" was already installed outside WinCore before reopen.
                PreInstalled = { "Mozilla.Firefox", "Git.Git" },
                OnInstall = (_, output, control, token) =>
                    ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("supervised-success"), output, token, control, externalInstallerPossible: true),
                InstalledAfterLaunch = _ => true,
            };

            var appCenter = new AppCenter(lab.Service, history) { VerificationDelays = [TimeSpan.Zero] };
            var model = new EssentialsViewModel(new EssentialNavigation(_ => false), new EssentialInstallationService(),
                appCenter, new AppKitStore(new FunctionalStateStore(Path.Combine(_root, "kits"))),
                new AppCenterIcons(new FunctionalStateStore(Path.Combine(_root, "icons"))))
            {
                QueueStore = store,
                ConfirmInstallation = _ => true,
                TryReservePackageChange = Reserve(store),
            };

            await model.OpenAppCenterCommand.ExecuteAsync(null);
            Assert.True(model.HasRestoredQueue);
            Assert.Empty(lab.Launched); // Never auto-starts on reopen.
            Assert.Equal(AppInstallState.Installed, model.InstallationProgress.Single(r => r.AppId == "firefox").State);
            Assert.Equal(AppInstallState.AlreadyInstalled, model.InstallationProgress.Single(r => r.AppId == "git").State);
            Assert.Equal(AppInstallState.Waiting, model.InstallationProgress.Single(r => r.AppId == "7zip").State);

            await model.AppHub!.ResumeQueueCommand.ExecuteAsync(null);
            Assert.Equal(["7zip.7zip"], lab.Launched); // Only the remaining uninstalled item runs!
            Assert.Equal(AppInstallState.Installed, model.InstallationProgress.Single(r => r.AppId == "7zip").State);
            Assert.Null(store.LoadAppQueue());
        });

    // A resumed queue ran outside the install command: a removed item was installed anyway and nothing could cancel or wait for it.
    [Fact]
    public Task Resumed_queue_honours_removal_cancellation_and_items_already_started() => WpfTestThread.Run(async () =>
    {
        var store = new WinGetInterruptionStore(_root, () => "100");
        store.SaveAppQueue(new WinGetInterruptionStore.SavedAppInstallQueue(
            [.. new[] { "firefox", "git", "7zip", "vscodium" }.Select(id => new WinGetInterruptionStore.SavedAppQueueItem(id, AppInstallState.Waiting))],
            QueueBlocked: false, DateTime.UtcNow.Ticks));
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCheck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lab = new ProcessAppLab
        {
            OnInstall = async (package, output, control, token) =>
            {
                if (package.Id == "Mozilla.Firefox")
                {
                    firstStarted.TrySetResult();
                    await releaseFirst.Task;
                }
                return await ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("supervised-success"), output, token, control, externalInstallerPossible: true);
            },
            InstalledAfterLaunch = _ => true,
            BeforeList = async id =>
            {
                if (id != "7zip.7zip" || !releaseFirst.Task.IsCompleted) return;
                checking.TrySetResult();
                await releaseCheck.Task;
            },
        };
        var model = Model(store, lab);
        await model.OpenAppCenterCommand.ExecuteAsync(null);
        var run = model.AppHub!.ResumeQueueCommand.ExecuteAsync(null);
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        Assert.True(model.InstallSelectedAppsCommand.IsRunning); // Shutdown, elevation and row actions all ask this command.
        Assert.True(model.AppHub.CancelAllCommand.CanExecute(null));
        Assert.True(model.TryRemovePendingFromQueue("git"));
        releaseFirst.SetResult();

        // 7-Zip still reads "Waiting" while its inventory check runs, but the queue already started it.
        await checking.Task.WaitAsync(TimeSpan.FromSeconds(8));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.True(model.CancelPendingQueueItems());
        Assert.NotEqual(AppInstallState.Cancelled, model.InstallationProgress.Single(row => row.AppId == "7zip").State);
        Assert.Equal(AppInstallState.Cancelled, model.InstallationProgress.Single(row => row.AppId == "vscodium").State);
        releaseCheck.SetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(8));

        Assert.Equal(["Mozilla.Firefox", "7zip.7zip"], lab.Launched);
        Assert.False(store.HasReceipt);
    });

    [Fact]
    public Task Restoring_a_saved_queue_never_replaces_an_installation_started_meanwhile() => WpfTestThread.Run(async () =>
    {
        var store = new WinGetInterruptionStore(_root, () => "100");
        store.SaveAppQueue(new WinGetInterruptionStore.SavedAppInstallQueue(
            [new("firefox", AppInstallState.Waiting)], QueueBlocked: false, DateTime.UtcNow.Ticks));
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCheck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lab = new ProcessAppLab
        {
            OnInstall = (_, output, control, token) =>
                ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("supervised-success"), output, token, control, externalInstallerPossible: true),
            InstalledAfterLaunch = _ => true,
            BeforeList = async id =>
            {
                if (id != "Mozilla.Firefox") return;
                checking.TrySetResult();
                await releaseCheck.Task;
            },
        };
        var model = Model(store, lab);
        var opening = model.OpenAppCenterCommand.ExecuteAsync(null);
        await checking.Task.WaitAsync(TimeSpan.FromSeconds(5));
        model.SetAppSelected("git", true);
        await model.InstallSelectedAppsCommand.ExecuteAsync(null);
        releaseCheck.SetResult();
        await opening.WaitAsync(TimeSpan.FromSeconds(8));

        Assert.Equal("git", Assert.Single(model.InstallationProgress).AppId);
        Assert.False(model.HasRestoredQueue);
    });

    private EssentialsViewModel Model(WinGetInterruptionStore store, ProcessAppLab lab) =>
        new(new EssentialNavigation(_ => false), new EssentialInstallationService(),
            new AppCenter(lab.Service, new RecordingHistory()) { VerificationDelays = [TimeSpan.Zero] },
            new AppKitStore(new FunctionalStateStore(Path.Combine(_root, "kits"))),
            new AppCenterIcons(new FunctionalStateStore(Path.Combine(_root, "icons"))))
        {
            QueueStore = store,
            ConfirmInstallation = _ => true,
            ConfirmCancelPending = _ => true,
            TryReservePackageChange = Reserve(store),
        };

    [Fact]
    public Task Pending_receipt_resolves_inside_app_center_and_unblocks_resume_while_sharing_updates_lock() =>
        WpfTestThread.Run(async () =>
        {
            var settings = new TestSettings();
            var boot = WinGetOperationTests.BootBefore;
            var store = new WinGetInterruptionStore(settings.DataDirectory, () => boot);
            var history = new RecordingHistory();
            var lab = new ProcessAppLab
            {
                PreInstalled = { "Mozilla.Firefox" },
                OnInstall = (_, output, control, token) =>
                    ProcessRunner.RunWinGetAsync(WinGetCancellationTests.Fixture("supervised-success"), output, token, control, externalInstallerPossible: true),
                InstalledAfterLaunch = _ => true,
            };

            // Simulate a pending AppInstall receipt whose process has now exited cleanly and Firefox is installed.
            using (var receipt = store.BeginExternal(PackageChangeKind.AppInstall, "Mozilla.Firefox"))
            {
                receipt.MarkAppInstallLaunchPending("Mozilla.Firefox");
                receipt.RememberRoot(new(int.MaxValue, 1));
                receipt.RecordOutcome(new ProcessRunResult
                {
                    HasExitCode = true,
                    ExitCode = 0,
                    Observation = new(ControlledProcessState.Exited, DelegatedProcessState.Possible),
                }, WinGetPendingReason.Active);
            }

            var updates = new UpdatesViewModel(lab.Service, history, settings, store);
            var appCenter = new AppCenter(lab.Service, history) { VerificationDelays = [TimeSpan.Zero] };
            var model = new EssentialsViewModel(new EssentialNavigation(_ => false), new EssentialInstallationService(),
                appCenter, new AppKitStore(new FunctionalStateStore(Path.Combine(_root, "kits"))),
                new AppCenterIcons(new FunctionalStateStore(Path.Combine(_root, "icons"))))
            {
                QueueStore = store,
                ConfirmInstallation = _ => true,
                TryReservePackageChange = updates.TryReservePackageChange,
                AppChangesBlocked = () => updates.PackageChangesBlockedNow,
                HasPackageRecovery = () => updates.HasInterruptedUpdate,
            };
            model.AttachPackageRecovery(updates);
            await model.OpenAppCenterCommand.ExecuteAsync(null);

            // Conflict check: App Center cannot start a new install while shared Updates lock holds a receipt.
            Assert.True(model.AppHub!.ShowPackageRecovery);
            Assert.True(updates.PackageChangesBlockedNow);
            Assert.False(model.TryReservePackageChange(PackageChangeKind.AppInstall, "Git.Git", out _));

            // Resolve directly from App Center (reusing shared Updates recovery service) without leaving App Center!
            await model.AppHub.RecheckRecoveryCommand.ExecuteAsync(null);

            Assert.False(store.HasReceipt);
            Assert.False(updates.HasInterruptedUpdate);
            Assert.False(model.AppHub.ShowPackageRecovery);
            Assert.Contains(history.Records, r => r.Status == HistoryStatus.Success);
        });

    [Fact]
    public void Only_the_registered_executable_and_its_folder_count_as_the_opened_application()
    {
        // Not under %TEMP%: anything there is treated as installer work.
        var root = Path.Combine(AppContext.BaseDirectory, "survivor-" + Guid.NewGuid().ToString("N"));
        var other = root + "-other";
        try
        {
            string File_(string path) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, ""); return path; }
            var app = File_(Path.Combine(root, "product.exe"));
            var sidecar = File_(Path.Combine(root, "resources", "product-cli.exe"));
            var helper = File_(Path.Combine(root, "uninstall", "helper.exe"));
            var redistributable = File_(Path.Combine(other, "vc_redist.x64.exe"));
            bool Check(params string[] images) => WinGetPostInstallApp.AreRegisteredApplication(
                images.Select((_, index) => new WinGetProcessIdentity((uint)index + 1, 1)).ToArray(), [app],
                identity => images[identity.Pid - 1]);

            Assert.True(Check(app));
            Assert.True(Check(app, sidecar));
            Assert.False(Check(helper)); // Installer helper alone, without the application running.
            Assert.False(Check(redistributable));
            Assert.False(Check(app, redistributable));
            Assert.False(Check());
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            if (Directory.Exists(other)) Directory.Delete(other, recursive: true);
        }
    }

    [Fact]
    public Task Inventory_alone_never_marks_an_interrupted_item_installed_while_its_receipt_is_held() =>
        WpfTestThread.Run(async () =>
        {
            var settings = new TestSettings();
            var store = new WinGetInterruptionStore(settings.DataDirectory, () => WinGetOperationTests.BootBefore);
            var history = new RecordingHistory();
            var lab = new ProcessAppLab
            {
                PreInstalled = { "Mozilla.Firefox" },
                OnInstall = (_, _, _, _) => throw new InvalidOperationException("Nothing may be installed."),
                InstalledAfterLaunch = _ => true,
            };
            using (var self = Process.GetCurrentProcess())
            using (var receipt = store.BeginExternal(PackageChangeKind.AppInstall, "Mozilla.Firefox"))
            {
                receipt.MarkAppInstallLaunchPending("Mozilla.Firefox");
                // A process that is certainly still running stands in for the installer.
                receipt.RememberRoot(new((uint)self.Id, self.StartTime.ToFileTimeUtc()));
            }
            store.SaveAppQueue(new WinGetInterruptionStore.SavedAppInstallQueue(
                [new("firefox", AppInstallState.Interrupted), new("git", AppInstallState.Waiting)],
                QueueBlocked: true, DateTime.UtcNow.Ticks));

            var updates = new UpdatesViewModel(lab.Service, history, settings, store);
            var appCenter = new AppCenter(lab.Service, history) { VerificationDelays = [TimeSpan.Zero] };
            var model = new EssentialsViewModel(new EssentialNavigation(_ => false), new EssentialInstallationService(),
                appCenter, new AppKitStore(new FunctionalStateStore(Path.Combine(_root, "kits"))),
                new AppCenterIcons(new FunctionalStateStore(Path.Combine(_root, "icons"))))
            {
                QueueStore = store,
                TryReservePackageChange = updates.TryReservePackageChange,
                AppChangesBlocked = () => updates.PackageChangesBlockedNow,
                HasPackageRecovery = () => updates.HasInterruptedUpdate,
            };
            model.AttachPackageRecovery(updates);
            await model.OpenAppCenterCommand.ExecuteAsync(null);
            AppInstallState State() => model.InstallationProgress.Single(row => row.AppId == "firefox").State;

            Assert.Equal(AppInstallState.Interrupted, State());
            await model.RecheckQueueItemAsync("firefox");
            Assert.Equal(AppInstallState.Interrupted, State());
            Assert.True(store.HasReceipt);
        });

    [Fact]
    public void Catalog_contains_corrected_ArtCraft_Launcher_Lightshot_and_Media_Creation_Tools()
    {
        var artcraft = EssentialAppCatalog.Apps.Single(a => a.Id == "artcraft");
        Assert.Equal("ArtCraft Launcher", artcraft.ProductName);
        Assert.Equal("https://github.com/storytold/craft-launcher", artcraft.Page.AbsoluteUri);
        Assert.Equal("ArtCraft.CraftLauncher", AppCenterCatalog.PackageFor("artcraft")?.Id);
        Assert.False(artcraft.UnsignedInstaller);
        Assert.Contains("storytold/craft-launcher", AppCenterIcons.OfficialSources["artcraft"]);

        var lightshot = EssentialAppCatalog.Apps.Single(a => a.Id == "lightshot");
        Assert.Equal("Lightshot", lightshot.ProductName);
        Assert.Equal("https://app.prntscr.com/pt-br/index.html", lightshot.Page.AbsoluteUri);
        Assert.Equal("Skillbrains.Lightshot", AppCenterCatalog.PackageFor("lightshot")?.Id);
        Assert.False(lightshot.UnsignedInstaller);
        Assert.Equal("https://app.prntscr.com/favicon.ico", AppCenterIcons.OfficialSources["lightshot"]);

        var win11 = EssentialAppCatalog.Apps.Single(a => a.Id == "windows11-mct");
        var win10 = EssentialAppCatalog.Apps.Single(a => a.Id == "windows10-mct");
        Assert.Null(AppCenterCatalog.PackageFor("windows11-mct"));
        Assert.Null(AppCenterCatalog.PackageFor("windows10-mct"));
        Assert.Equal("https://www.microsoft.com/software-download/windows11", win11.Page.AbsoluteUri);
        Assert.Equal("https://www.microsoft.com/software-download/windows10", win10.Page.AbsoluteUri);
        Assert.Equal(AppNote.Unsupported, win10.Note);

        foreach (var culture in new[] { "pt-BR", "en-US", "es-ES" })
        {
            var info = CultureInfo.GetCultureInfo(culture);
            Assert.False(string.IsNullOrWhiteSpace(LocalizationService.Resources.GetString("Essentials.App.artcraft", info)));
            Assert.False(string.IsNullOrWhiteSpace(LocalizationService.Resources.GetString("Essentials.App.lightshot", info)));
            var w11Text = LocalizationService.Resources.GetString("Essentials.App.windows11-mct", info)!;
            var w10Text = LocalizationService.Resources.GetString("Essentials.App.windows10-mct", info)!;
            Assert.Contains("USB", w11Text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("USB", w10Text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("2025", w10Text, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static TryReserveOperation Reserve(WinGetInterruptionStore store) =>
        (PackageChangeKind kind, string target, out PackageChangeReservation? reservation) =>
        {
            reservation = new(store.BeginExternal(kind, target), () => { });
            return true;
        };

    public void Dispose()
    {
        for (var i = 0; Directory.Exists(_root); i++)
        {
            try { Directory.Delete(_root, recursive: true); }
            catch (IOException) when (i < 5) { Thread.Sleep(50); }
        }
    }

    private sealed class ProcessAppLab
    {
        private const string OfficialWinget = """
            {"Name":"winget","Arg":"https://cdn.winget.microsoft.com/cache","Type":"Microsoft.PreIndexed.Package","Data":"Microsoft.Winget.Source_8wekyb3d8bbwe","Identifier":"Microsoft.Winget.Source_8wekyb3d8bbwe","TrustLevel":["Trusted","StoreOrigin"]}
            """;

        public List<string> Launched { get; } = [];
        public HashSet<string> PreInstalled { get; } = new(StringComparer.OrdinalIgnoreCase);
        public required Func<WinGetPackage, Action<string>?, WinGetProcessControl, CancellationToken, Task<ProcessRunResult>> OnInstall { get; init; }
        public required Func<string, bool> InstalledAfterLaunch { get; init; }
        public Func<string, Task>? BeforeList { get; init; }

        public WinGetService Service => new(() => @"C:\Fixture\winget.exe", RunAsync);

        private async Task<ProcessRunResult> RunAsync(ProcessStartInfo start, Action<string>? output,
            CancellationToken token, WinGetProcessControl? control, bool externalInstallerPossible)
        {
            var args = start.ArgumentList.ToArray();
            string Arg(string name) => args[Array.IndexOf(args, name) + 1];
            if (args[0] == "list" && BeforeList is { } gate) await gate(Arg("--id"));
            return args[0] switch
            {
                "--version" => new ProcessRunResult { Output = ["v1.30.320"] },
                "source" => new ProcessRunResult { Output = [OfficialWinget] },
                "show" => new ProcessRunResult { Output = [$"Found App [{Arg("--id")}]", "Version: 2.0", "Publisher: Fixture"] },
                "list" => ListPackage(Arg("--id")),
                "install" => await RunInstallAsync(Arg("--id"), output, control!, token),
                _ => throw new InvalidOperationException("Unexpected command: " + args[0]),
            };
        }

        private ProcessRunResult ListPackage(string id)
        {
            var installed = PreInstalled.Contains(id) || (Launched.Contains(id) && InstalledAfterLaunch(id));
            if (!installed)
                return new ProcessRunResult { ExitCode = unchecked((int)0x8A150014) };
            return new ProcessRunResult
            {
                Output = [$"{"Name",-14}{"Id",-30}Version", new string('-', 58), $"{"App",-14}{id,-30}2.0"]
            };
        }

        private Task<ProcessRunResult> RunInstallAsync(string id, Action<string>? output, WinGetProcessControl control, CancellationToken token)
        {
            Launched.Add(id);
            var pkg = new WinGetPackage { Id = id, Name = id, Source = "winget" };
            return OnInstall(pkg, output, control, token);
        }
    }

    private sealed class RecordingHistory : IHistoryService
    {
        public List<HistoryRecord> Records { get; } = [];
        public Task AddAsync(HistoryRecord record) { Records.Add(record); return Task.CompletedTask; }
        public Task<IReadOnlyList<HistoryRecord>> QueryAsync(HistoryFilter filter) => Task.FromResult<IReadOnlyList<HistoryRecord>>(Records);
        public Task<IReadOnlyList<HistoryRecord>> RecentAsync(int count) => throw new NotSupportedException();
        public Task<int> ClearAsync() => throw new NotSupportedException();
        public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff) => throw new NotSupportedException();
    }
}
