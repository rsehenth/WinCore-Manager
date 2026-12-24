using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

// Etapa 19B: independent audit regression tests for P1/P2 fixes and post-homologation verification.
public sealed class Stage19BAuditTests
{
    [Fact]
    public async Task Splash_close_marks_host_unavailable_before_cancel_callback_runs()
    {
        var sawUnavailable = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        SplashHost? host = null;
        host = SplashHost.Start(() => new SplashWindow(AppTheme.Dark, "Tagline", "1.0.0-rc.22", "Starting", highContrast: false)
        {
            CancelStartupUpdate = () => sawUnavailable.TrySetResult(host is not null && !host.IsAvailable)
        });
        Assert.True(host.IsAvailable);

        // Simulate user closing splash (Alt+F4 / WM_CLOSE) directly on the splash window.
        host.Window!.Dispatcher.Invoke(() => host.Window.Close());
        Assert.True(await sawUnavailable.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(host.IsAvailable);
        Assert.True(host.WaitForExit(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void ProcessMetadata_icon_cache_is_thread_safe_and_uses_lru_eviction_above_capacity()
    {
        var sourceExe = Path.Combine(AppContext.BaseDirectory, "WinCoreManager.exe");
        Assert.True(File.Exists(sourceExe));
        // Real Shell extraction path verified once against the real executable.
        var realIcon = new ProcessMetadata().ReadProcessIcon(sourceExe, CancellationToken.None);
        Assert.NotNull(realIcon);
        Assert.True(realIcon!.IsFrozen);
        Assert.Equal(192, ProcessMetadata.DefaultIconCapacity);

        var temp = CreateTemp("icons-lru");
        try
        {
            const int capacity = 8;
            var files = new string[12];
            for (var i = 0; i < files.Length; i++)
            {
                var target = Path.Combine(temp, $"app_{i:D3}.bin");
                File.WriteAllText(target, $"fixture-{i}");
                files[i] = target;
            }

            static ImageSource FrozenTestIcon()
            {
                var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(
                    1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 0, 255 }, 4);
                bitmap.Freeze();
                return bitmap;
            }

            var metadata = new ProcessMetadata(iconCapacity: capacity, readIcon: _ => FrozenTestIcon());
            var firstIcon = metadata.ReadProcessIcon(files[0], CancellationToken.None);
            Assert.NotNull(firstIcon);
            Assert.True(firstIcon!.IsFrozen);
            var secondIcon = metadata.ReadProcessIcon(files[1], CancellationToken.None);
            Assert.NotNull(secondIcon);
            for (var i = 2; i < capacity; i++)
                Assert.NotNull(metadata.ReadProcessIcon(files[i], CancellationToken.None));

            // Promote files[0] as MRU before exceeding capacity.
            Assert.Same(firstIcon, metadata.ReadProcessIcon(files[0], CancellationToken.None));

            // Insert 4 more distinct files (8..11): LRU evicts 1..4, NOT 0 and NOT 8..11.
            var tailIcons = new ImageSource?[4];
            for (var i = 0; i < 4; i++)
                tailIcons[i] = metadata.ReadProcessIcon(files[capacity + i], CancellationToken.None);

            Assert.Same(firstIcon, metadata.ReadProcessIcon(files[0], CancellationToken.None));
            Assert.Same(tailIcons[0], metadata.ReadProcessIcon(files[capacity], CancellationToken.None));
            var reloadedSecond = metadata.ReadProcessIcon(files[1], CancellationToken.None);
            Assert.NotNull(reloadedSecond);
            Assert.NotSame(secondIcon, reloadedSecond);

            // Concurrent hammer across 8 threads with mixed distinct files and UNC paths.
            Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            {
                var path = i % 13 == 0 ? @"\\localhost\C$\Windows\System32\cmd.exe" : files[i % files.Length];
                var icon = metadata.ReadProcessIcon(path, CancellationToken.None);
                if (i % 13 == 0) Assert.Null(icon);
                else Assert.True(icon is { IsFrozen: true });
            });
        }
        finally { TryDelete(temp); }
    }

    [Fact]
    public Task ProcessMonitor_icons_handle_many_distinct_exes_rapid_switches_and_recommendations_reuse() => WpfTestThread.Run(async () =>
    {
        var sourceExe = Path.Combine(AppContext.BaseDirectory, "WinCoreManager.exe");
        Assert.True(File.Exists(sourceExe));
        var temp = CreateTemp("icons-vm");
        var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
        try
        {
            const int distinctCount = 24;
            var paths = new string[distinctCount];
            for (var i = 0; i < distinctCount; i++)
            {
                var copy = Path.Combine(temp, $"proc_{i:D3}.exe");
                File.Copy(sourceExe, copy);
                paths[i] = copy;
            }

            var now = DateTimeOffset.UtcNow;
            var samples = Enumerable.Range(0, distinctCount).Select(i =>
                ProcessMonitorTests.Sample(60000 + i, now.AddHours(-1).ToFileTime()) with
                {
                    Executable = $"proc_{i:D3}.exe",
                    Path = paths[i],
                    Cpu = i == 0 ? 92.0 : 1.0
                }).Append(ProcessMonitorTests.Sample(69999, now.AddHours(-1).ToFileTime()) with
                {
                    Executable = "remote.exe",
                    Path = @"\\server\share\remote.exe"
                }).ToArray();

            monitor.Paused = true;
            monitor.SetActive(true);
            monitor.Apply(new(now, 1, samples, true));

            // Rapidly cycle tabs, filters, and active state to stress cancellation + worker serialization.
            for (var cycle = 0; cycle < 5; cycle++)
            {
                monitor.Tab = 1;
                monitor.Filter = cycle % 2;
                monitor.Tab = 2;
                monitor.SetActive(false);
                monitor.SetActive(true);
            }

            monitor.Filter = 0;
            monitor.Tab = 1;
            await monitor.WaitForIconsAsync().WaitAsync(TimeSpan.FromSeconds(30));

            // All 205 distinct local executables got frozen icons without selecting any row; UNC kept null fallback.
            Assert.Null(monitor.Selected);
            var localRows = monitor.CurrentRows.Where(r => r.Pid < 69999).ToArray();
            Assert.Equal(distinctCount, localRows.Length);
            Assert.All(localRows, r => Assert.True(r.Icon is { IsFrozen: true }));
            var remoteRow = monitor.CurrentRows.Single(r => r.Pid == 69999);
            Assert.Null(remoteRow.Icon);

            // Push enough high CPU frames to trigger a recommendation on proc_000 and verify icon reuse on Tab 2.
            for (var f = 2; f <= 12; f++)
                monitor.Apply(new(now.AddSeconds(f), f, samples, true));
            monitor.Tab = 2;
            await monitor.WaitForIconsAsync().WaitAsync(TimeSpan.FromSeconds(10));
            var rec = Assert.Single(monitor.Recommendations, card => card.Row?.Pid == 60000);
            Assert.Same(localRows[0].Icon, rec.Icon);
        }
        finally
        {
            await monitor.CloseAsync();
            TryDelete(temp);
        }
    });

    [Fact]
    public void ProcessMonitor_kill_policy_validates_brave_catalog_apps_and_blocks_spoofing_or_wrong_context()
    {
        var braveProfile = ProcessKnowledge.Find("brave.exe")!;
        Assert.True(braveProfile.Locations.Length >= 2);
        var owner = ("S-1-5-21-100", (int?)1, (bool?)false);
        var braveMeta = new FileMetadata("Brave Browser", "Brave Software, Inc.", "Brave Software, Inc.", SignatureState.Verified, null);
        var braveMetaNoComma = braveMeta with { Company = "Brave Software Inc." };

        // Brave works in both Program Files and LocalAppData, including sandboxed job children.
        foreach (var location in braveProfile.Locations)
        {
            var sample = ProcessMonitorTests.Sample(7001, 100) with { Executable = "brave.exe", Path = location };
            Assert.Equal(ProcessOutcome.Ready, ProcessActions.Decide(sample, location, ProcessProtection.Candidate, owner, owner));
            Assert.True(ProcessKnowledge.HasExpectedDesktopPublisher(sample.Executable, braveMeta));
            Assert.True(ProcessKnowledge.HasExpectedDesktopPublisher(sample.Executable, braveMetaNoComma));
        }

        // A moved or spoofed image cannot substitute for the image observed in the inventory.
        var spoofBrave = ProcessMonitorTests.Sample(7002, 100) with { Executable = "brave.exe", Path = @"C:\Temp\brave.exe" };
        Assert.Equal(ProcessOutcome.Changed, ProcessActions.Decide(spoofBrave, braveProfile.Locations[0], ProcessProtection.Candidate, owner, owner));
        Assert.Equal(Identification.Incompatible, ProcessKnowledge.Identify(spoofBrave.Executable, spoofBrave.Path, braveMeta));
        Assert.False(ProcessKnowledge.HasExpectedDesktopPublisher(spoofBrave.Executable, braveMeta with { Publisher = "Unknown" }));

        // A per-user path may proceed to the pinned-image and security checks.
        var userInstaller = ProcessMonitorTests.Sample(7003, 100) with
        {
            Executable = "setup.exe",
            Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Temp\setup.exe")
        };
        Assert.Equal(ProcessOutcome.Ready, ProcessActions.Decide(userInstaller, userInstaller.Path, ProcessProtection.Candidate, owner, owner));

        // A security product remains protected even if its file is properly signed.
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var secSample = ProcessMonitorTests.Sample(7004, 100) with { Executable = "adw.exe", Path = Path.Combine(pf, @"Malwarebytes\adw.exe") };
        var secMeta = new FileMetadata("AdwCleaner", "Malwarebytes", "Malwarebytes", SignatureState.Verified, null) { Product = "Malwarebytes AdwCleaner" };
        Assert.True(ProcessSecurity.IsKnownSecurityProduct(secMeta));

        // A window is required for graceful close. Force termination also supports helpers.
        var appPath = Path.Combine(pf, @"WinRAR\WinRAR.exe");
        var appSample = ProcessMonitorTests.Sample(7010, 100) with { Executable = "WinRAR.exe", Path = appPath };
        var appMeta = new FileMetadata("WinRAR", "win.rar GmbH", "win.rar GmbH", SignatureState.Verified, null) { Product = "WinRAR" };
        var runtime = new AuditRuntime(appSample, appMeta) { WindowHandle = 0 };
        var actions = new ProcessActions(new FixedInventory(appSample), new ProcessMetadata(), runtime);
        Assert.Equal((ProcessOutcome.NoWindow, ProcessOutcome.Ready), actions.CheckTarget(appSample, CancellationToken.None));

        // With window present, eligible; wrong owner/session/elevated/integrity report exact outcomes.
        runtime.WindowHandle = 0x1234;
        Assert.Equal((ProcessOutcome.Ready, ProcessOutcome.Ready), actions.CheckTarget(appSample, CancellationToken.None));

        runtime.TargetIdentity = ("S-1-5-21-OTHER", 1, false);
        Assert.Equal(ProcessOutcome.DifferentOwner, actions.CheckTarget(appSample, CancellationToken.None).Terminate);

        // Session 0 hosts services; another interactive session of the same user is not a reason to refuse.
        runtime.TargetIdentity = ("S-1-5-21-100", 0, false);
        Assert.Equal(ProcessOutcome.DifferentSession, actions.CheckTarget(appSample, CancellationToken.None).Terminate);
        runtime.TargetIdentity = ("S-1-5-21-100", 2, false);
        Assert.Equal(ProcessOutcome.Ready, actions.CheckTarget(appSample, CancellationToken.None).Terminate);

        // A standard WinCore cannot end an elevated process and says so.
        runtime.TargetIdentity = ("S-1-5-21-100", 1, true);
        Assert.Equal(ProcessOutcome.ElevatedTarget, actions.CheckTarget(appSample, CancellationToken.None).Terminate);
        runtime.TargetIdentity = ("S-1-5-21-100", 1, false);
        runtime.TargetIntegrity = 0x3000;
        Assert.Equal(ProcessOutcome.IntegrityMismatch, actions.CheckTarget(appSample, CancellationToken.None).Terminate);

        // Run as administrator, an elevated app of the same user is a common target (close and end).
        runtime.CurrentIdentity = ("S-1-5-21-100", 1, true);
        runtime.CurrentIntegrity = 0x3000;
        runtime.TargetIdentity = ("S-1-5-21-100", 1, true);
        Assert.Equal((ProcessOutcome.Ready, ProcessOutcome.Ready), actions.CheckTarget(appSample, CancellationToken.None));
        // System integrity stays out of reach even for an administrator.
        runtime.TargetIntegrity = 0x4000;
        Assert.Equal(ProcessOutcome.IntegrityMismatch, actions.CheckTarget(appSample, CancellationToken.None).Terminate);
        runtime.TargetIntegrity = 0x3000;
        // A real denial from Windows is reported as access denied, not as a policy block.
        runtime.DenyOpenTerminate = true;
        Assert.Equal(ProcessOutcome.AccessDenied, actions.CheckTarget(appSample, CancellationToken.None).Terminate);
    }

    [Fact]
    public async Task ProcessMonitor_unsigned_portable_and_per_user_helpers_require_a_confirmed_image_and_security()
    {
        var root = ProcessMonitorTests.Sample(8400, 100) with
        {
            Executable = "portable-editor.exe", Path = @"D:\Portable\portable-editor.exe"
        };
        var child = ProcessMonitorTests.Sample(8401, 110, 8400) with
        {
            Executable = "editor-helper.exe", Path = @"C:\Users\Fixture\AppData\Local\Product\editor-helper.exe"
        };
        var unrelated = child with { Id = new(8402, 120), ParentPid = 9 };
        var inventory = new FixedInventory(root, child, unrelated);
        var runtime = new AuditRuntime([root, child, unrelated],
            new FileMetadata(null, null, null, SignatureState.NoEmbeddedSignature, null)
                { Stamp = new(1, 12, 99, 700) }) { WindowHandle = 0 };
        var actions = new ProcessActions(inventory, new ProcessMetadata(), runtime);
        Assert.Equal((ProcessOutcome.NoWindow, ProcessOutcome.Ready), actions.CheckTarget(child, default));

        // A security descendant is kept running; the ordinary root can still be ended on its own.
        var keepingRuntime = new AuditRuntime([root, child, unrelated], new FileMetadata(null, null, null,
            SignatureState.NoEmbeddedSignature, null) { Stamp = new(1, 12, 99, 700) })
        { SecurityDirectories = [@"C:\Users\Fixture\AppData\Local\Product"] };
        var keepingActions = new ProcessActions(inventory, new ProcessMetadata(), keepingRuntime);
        var keeping = keepingActions.Prepare(root, ProcessAction.Tree, default);
        Assert.Equal(ProcessOutcome.Ready, keeping.Outcome);
        var kept = Assert.Single(keeping.Plan!.Kept);
        Assert.Equal((child.Id, ProcessOutcome.SecurityComponent), (kept.Target.Id, kept.Outcome));
        var keptRun = await keepingActions.ExecuteAsync(keeping.Plan!, run => Task.FromResult(run()), () => true, default);
        Assert.Equal(ProcessOutcome.Terminated, Assert.Single(keptRun, r => r.Target.Id == root.Id).Outcome);
        Assert.Equal(ProcessOutcome.SecurityComponent, Assert.Single(keptRun, r => r.Target.Id == child.Id).Outcome);
        Assert.Equal([root.Id.Pid], keepingRuntime.TerminatedPids);
        // The security check still runs for the selected process itself.
        runtime.SecurityDirectories = [@"D:\Portable"];
        Assert.Equal(ProcessOutcome.SecurityComponent, actions.Prepare(root, ProcessAction.Tree, default).Outcome);
        runtime.SecurityDirectories = null;
        Assert.Equal(ProcessOutcome.SecurityUnverified, actions.CheckTarget(root, default).Terminate);
        runtime.SecurityDirectories = [];
        runtime.DenyOpenTerminate = true;
        Assert.Equal(ProcessOutcome.AccessDenied, actions.CheckTarget(root, default).Terminate);
        runtime.DenyOpenTerminate = false;

        var plan = Assert.IsType<ProcessPlan>(actions.Prepare(root, ProcessAction.Tree, default).Plan);
        Assert.Equal(new[] { child.Id, root.Id }, plan.Members.Select(member => member.Id));
        runtime.SecurityDirectories = [@"D:\Portable"];
        Assert.Equal(ProcessOutcome.SecurityComponent, Assert.Single(await Execute(plan)).Outcome);
        Assert.Empty(runtime.TerminatedPids);
        runtime.SecurityDirectories = [];
        runtime.ImageStamp = new(1, 13, 99, 700);
        var result = Assert.Single(await Execute(plan));
        Assert.Equal(ProcessOutcome.Changed, result.Outcome);
        Assert.Empty(runtime.TerminatedPids);

        runtime.ImageStamp = null;
        runtime.TargetIntegrity = 0x1000;
        Assert.Equal(ProcessOutcome.Changed, Assert.Single(await Execute(plan)).Outcome);
        Assert.Empty(runtime.TerminatedPids);
        runtime.TargetIntegrity = 0x2000;
        var completed = await Execute(plan);
        Assert.Equal(new[] { child.Id, root.Id }, completed.Select(result => result.Target.Id));
        Assert.All(completed, result => Assert.Equal(ProcessOutcome.Terminated, result.Outcome));
        Assert.DoesNotContain(unrelated.Id.Pid, runtime.TerminatedPids);

        Task<IReadOnlyList<ProcessActionResult>> Execute(ProcessPlan approved) =>
            actions.ExecuteAsync(approved, run => Task.FromResult(run()), () => true, default);
    }

    [Fact]
    public async Task ProcessMonitor_tree_enforces_limit_protected_descendant_mutation_and_sqlite_partial_history()
    {
        var temp = CreateTemp("pm-tree-sqlite");
        try
        {
            var braveProfile = ProcessKnowledge.Find("brave.exe")!;
            var bravePath = braveProfile.Locations[0];
            var braveMeta = new FileMetadata("Brave", "Brave Software, Inc.", "Brave Software, Inc.", SignatureState.Verified, null);
            var root = ProcessMonitorTests.Sample(8000, 100) with { Executable = "brave.exe", Path = bravePath };

            // 1) Tree exceeding 32 processes is refused conservatively.
            var tooMany = new List<ProcessSample> { root };
            for (var i = 1; i <= 32; i++)
                tooMany.Add(ProcessMonitorTests.Sample(8000 + i, 100 + i, 8000) with { Executable = "brave.exe", Path = bravePath });
            var rtLimit = new AuditRuntime(tooMany, braveMeta);
            var actLimit = new ProcessActions(new FixedInventory(tooMany), new ProcessMetadata(), rtLimit);
            Assert.Equal(ProcessOutcome.Blocked, actLimit.Prepare(root, ProcessAction.Tree, CancellationToken.None).Outcome);

            // 2) A protected descendant and everything below it keep running; only the eligible root is ended.
            var protectedChild = ProcessMonitorTests.Sample(8101, 110, 8000) with
            {
                Executable = "brave.exe",
                Path = bravePath,
                Protection = ProcessProtection.Protected
            };
            var belowProtected = ProcessMonitorTests.Sample(8102, 115, 8101) with { Executable = "brave.exe", Path = bravePath };
            var rtProt = new AuditRuntime([root, protectedChild, belowProtected], braveMeta);
            rtProt.ProtectionByPid[8101] = ProcessProtection.Protected;
            var actProt = new ProcessActions(new FixedInventory([root, protectedChild, belowProtected]), new ProcessMetadata(), rtProt);
            var protPlan = actProt.Prepare(root, ProcessAction.Tree, CancellationToken.None);
            Assert.Equal(ProcessOutcome.Ready, protPlan.Outcome);
            Assert.Equal(new[] { (8101, ProcessOutcome.Blocked), (8102, ProcessOutcome.Blocked) },
                protPlan.Plan!.Kept.Select(r => (r.Target.Id.Pid, r.Outcome)).OrderBy(r => r.Item1));
            var protResults = await actProt.ExecuteAsync(protPlan.Plan, cb => Task.FromResult(cb()), () => true, CancellationToken.None);
            Assert.Equal([8000], rtProt.TerminatedPids);
            Assert.Equal(ProcessOutcome.Partial, ProcessMonitorViewModel.Summarize(protResults, ProcessAction.Tree));
            // A protected selected process still refuses the action.
            var protRoot = new AuditRuntime([root], braveMeta);
            protRoot.ProtectionByPid[8000] = ProcessProtection.Protected;
            Assert.Equal(ProcessOutcome.Blocked, new ProcessActions(new FixedInventory([root]), new ProcessMetadata(), protRoot)
                .Prepare(root, ProcessAction.Tree, CancellationToken.None).Outcome);

            // 3) Tree mutation between Prepare and ExecuteAsync returns Changed without terminating anything.
            var child1 = ProcessMonitorTests.Sample(8201, 110, 8000) with { Executable = "brave.exe", Path = bravePath };
            var child2 = ProcessMonitorTests.Sample(8202, 120, 8000) with { Executable = "brave.exe", Path = bravePath };
            var foreign = child2 with { Executable = "other.exe", Path = @"D:\Other\other.exe" };
            var mutInv = new MutableInventory([root, child1]);
            var rtMut = new AuditRuntime([root, child1, child2], braveMeta);
            var actMut = new ProcessActions(mutInv, new ProcessMetadata(), rtMut);
            var prepared = actMut.Prepare(root, ProcessAction.Tree, CancellationToken.None);
            Assert.Equal(ProcessOutcome.Ready, prepared.Outcome);
            mutInv.Samples = [root, child1, foreign]; // Another program joined the tree during confirmation!
            var mutResults = await actMut.ExecuteAsync(prepared.Plan!, cb => Task.FromResult(cb()), () => true, CancellationToken.None);
            Assert.Equal(ProcessOutcome.Changed, Assert.Single(mutResults).Outcome);
            Assert.Empty(rtMut.TerminatedPids);

            // 4) Partial tree termination (child2 succeeds first in reversed plan, child1 denied -> root skipped) recorded in real SQLite HistoryService.
            var settings = new SettingsService(temp, temp);
            var history = new HistoryService(settings);
            var rtPartial = new AuditRuntime([root, child1, child2], braveMeta);
            rtPartial.TerminateErrorByPid[8201] = 5; // AccessDenied on second member in reversed plan ([8202, 8201, 8000])
            var invPartial = new FixedInventory([root, child1, child2]);
            await WpfTestThread.Run(async () =>
            {
                var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), history, invPartial, rtPartial)
                {
                    OperationsIdle = () => true
                };
                monitor.Apply(new(DateTimeOffset.UtcNow, 1, [root, child1, child2], true));
                monitor.Selected = monitor.CurrentRows.Single(r => r.Pid == 8000);
                monitor.SetActive(true);
                await monitor.ActAsync(ProcessAction.Tree, (_, _) => true);
                await monitor.CloseAsync();
            });

            var saved = await history.QueryAsync(new() { Type = HistoryType.ProcessMonitor, Limit = 20 });
            Assert.Contains(saved, r => r.Status == HistoryStatus.Interrupted && r.Message == LocalizationService.Source("ProcessMonitor.Outcome.Partial"));
            Assert.Contains(saved, r => r.Target.Contains("8202", StringComparison.Ordinal) && r.Status == HistoryStatus.Success);
            Assert.Contains(saved, r => r.Target.Contains("8201", StringComparison.Ordinal) && r.Status == HistoryStatus.Failure);
            Assert.Contains(saved, r => r.Target.Contains("8000", StringComparison.Ordinal) && r.Message == LocalizationService.Source("ProcessMonitor.Outcome.Skipped"));
            Assert.DoesNotContain(8000, rtPartial.TerminatedPids);
        }
        finally { TryDelete(temp); }
    }

    [Fact]
    public async Task ProcessMonitor_tree_ends_helpers_replaced_during_the_action_and_nothing_outside_the_approved_program()
    {
        const string path = @"D:\Editor\editor.exe";
        static ProcessSample App(int pid, long created, int parent = 0) =>
            ProcessMonitorTests.Sample(pid, created, parent) with { Executable = "editor.exe", Path = path };
        var root = App(8500, 100);
        var leaving = App(8501, 110, 8500);
        var orphaned = App(8502, 115, 8501);
        var falling = App(8503, 120, 8500);
        var replaced = App(8504, 130, 8500);
        var late = App(8505, 200, 8500);
        var lateChild = App(8506, 210, 8505);
        var link = App(8507, 220, 8500) with { Executable = "browser.exe", Path = @"D:\Browser\browser.exe" };
        var bystander = App(8508, 230);
        var inventory = new MutableInventory([root, leaving, orphaned, falling, replaced, bystander]);
        var runtime = new AuditRuntime([root, leaving, orphaned, falling, replaced, late, lateChild, link, bystander],
            new FileMetadata(null, null, null, SignatureState.NoEmbeddedSignature, null) { Stamp = new(1, 12, 99, 700) });
        var actions = new ProcessActions(inventory, new ProcessMetadata(), runtime);
        var plan = Assert.IsType<ProcessPlan>(actions.Prepare(root, ProcessAction.Tree, default).Plan);

        // While the person reads the confirmation one helper ends, leaving its own child behind.
        inventory.Samples = [root, orphaned, falling, replaced, bystander];
        runtime.Terminated = pid =>
        {
            // The app answers a lost helper with a new one, another helper goes down with it, and a link opens a browser.
            if (pid == replaced.Id.Pid) runtime.Exit(falling.Id.Pid);
            if (pid == root.Id.Pid) inventory.Samples = [late, lateChild, link, bystander];
        };
        var results = await actions.ExecuteAsync(plan, run => Task.FromResult(run()), () => true, default);

        Assert.Equal([8500, 8502, 8504, 8505, 8506], runtime.TerminatedPids.Order());
        Assert.Equal([8501, 8503], results.Where(result => result.Outcome == ProcessOutcome.AlreadyExited)
            .Select(result => result.Target.Id.Pid).Order());
        Assert.Equal(7, results.Count);
        Assert.Equal(ProcessOutcome.Terminated, ProcessMonitorViewModel.Summarize(results, ProcessAction.Tree));

        // A tree that never stops growing is abandoned after a fixed number of rounds, never chased forever.
        var next = 8600;
        var growing = new AuditRuntime([root, .. Enumerable.Range(8600, 50).Select(pid => App(pid, pid, 8500))],
            new FileMetadata(null, null, null, SignatureState.NoEmbeddedSignature, null) { Stamp = new(1, 12, 99, 700) });
        inventory.Samples = [root];
        growing.Terminated = _ => inventory.Samples = [App(next, next++, 8500)];
        actions = new ProcessActions(inventory, new ProcessMetadata(), growing);
        plan = Assert.IsType<ProcessPlan>(actions.Prepare(root, ProcessAction.Tree, default).Plan);
        Assert.Equal(4, (await actions.ExecuteAsync(plan, run => Task.FromResult(run()), () => true, default)).Count);
    }

    [Fact]
    public void Wddm_gpu_memory_sums_multiple_adapters_and_rejects_duplicates_overflow_or_unsupported_driver()
    {
        var wmi = new StubGpuWmi
        {
            MemoryResult = new(ReadingState.Available,
            [
                // PID 100 across two distinct adapters -> summed cleanly (dedicated and shared separate).
                Row("pid_100_luid_0x00000000_0x00010001_phys_0", 1024UL, 256UL),
                Row("pid_100_luid_0x00000000_0x00010002_phys_0", 2048UL, 512UL),
                // PID 200 has duplicate instance -> rejected (no double counting).
                Row("pid_200_luid_0x00000000_0x00010001_phys_0", 4096UL, 128UL),
                Row("pid_200_luid_0x00000000_0x00010001_phys_0", 4096UL, 128UL),
                // PID 300 has ulong overflow -> rejected (never wraps around).
                Row("pid_300_luid_0x00000000_0x00010001_phys_0", ulong.MaxValue - 10, 0UL),
                Row("pid_300_luid_0x00000000_0x00010002_phys_0", 100UL, 0UL),
                // PID 400 has missing SharedUsage -> rejected (never reported as 0).
                new("p400", new Dictionary<string, object?> { ["Name"] = "pid_400_luid_0x00000000_0x00010001_phys_0", ["DedicatedUsage"] = 512UL, ["SharedUsage"] = null }),
            ])
        };

        var sensor = new WindowsGpuEngineSensors(new EmptyGraphics(), wmi);
        var batch = sensor.Read(CancellationToken.None, SensorDemand.Processes);
        Assert.NotNull(batch.ProcessGpu?.Memory);
        var mem = batch.ProcessGpu!.Memory!;
        Assert.Equal(new ProcessGpuMemory(3072UL, 768UL), mem[100]);
        Assert.False(mem.ContainsKey(200));
        Assert.False(mem.ContainsKey(300));
        Assert.False(mem.ContainsKey(400));

        // Unsupported driver / missing WMI class returns null memory gracefully without throwing.
        wmi.MemoryResult = new(ReadingState.Unsupported, []);
        var unsupported = sensor.Read(CancellationToken.None, SensorDemand.Processes);
        Assert.Null(unsupported.ProcessGpu?.Memory);

        static WmiRow Row(string name, ulong ded, ulong shr) => new(name, new Dictionary<string, object?>
        {
            ["Name"] = name,
            ["DedicatedUsage"] = ded,
            ["SharedUsage"] = shr
        });
    }

    [Fact]
    public Task Close_preference_never_bypasses_critical_operations_and_hides_always_close_when_op_starts() => WpfTestThread.Run(() =>
    {
        var criticalActive = false;
        var criticalOp = new ShutdownOperation("maintenance.repair", "Message.Maintenance", "Repair", ShutdownBehavior.Critical, () => criticalActive);
        var dialog = new ShutdownDialog(null, () => criticalActive ? new([criticalOp]) : new([]), () => true);
        try
        {
            Assert.Equal(Visibility.Visible, dialog.AlwaysClose.Visibility);
            dialog.AlwaysClose.IsChecked = true;

            // Concurrent critical operation starts while dialog is open -> Refresh hides & unchecks AlwaysClose.
            criticalActive = true;
            dialog.Refresh();
            Assert.Equal(Visibility.Collapsed, dialog.AlwaysClose.Visibility);
            Assert.False(dialog.AlwaysClose.IsChecked);
            Assert.False(dialog.AlwaysCloseSelected);
        }
        finally { dialog.Close(); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task Tweaks_real_wpf_page_presents_every_setting_without_mode_or_windows_writes() => WpfTestThread.Run(async () =>
    {
        var temp = CreateTemp("tweaks-wpf");
        try
        {
            var history = new FakeHistoryService();
            var fixture = new WindowsFeaturesFixture(history);
            var guardedPlatform = new WriteCountingTweakPlatform(fixture.System);
            var tweakService = new TweakService(guardedPlatform, fixture.Journal, history, fixture.Tools);
            var optPlatform = new StubOptimizationPlatform();
            var optService = new OptimizationService(optPlatform, sessionCaching: true);
            var model = new TweaksViewModel(tweakService, fixture.Restore, fixture.Confirmation);
            model.AttachOptimization(optService);
            model.ConfigureSession();

            var page = new TweaksPage { DataContext = model };
            var window = new Window { Content = page, Width = 1280, Height = 820, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
            window.Show();
            try
            {
                await model.OpenAsync().WaitAsync(TimeSpan.FromSeconds(5));
                await model.AdvancedRead.WaitAsync(TimeSpan.FromSeconds(5));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();

                // One unified page: no mode selector, no expander, and every setting visible as its own card.
                var toolbar = Assert.Single(StartupPresentationTests.Descendants<SettingsPageToolbar>(page));
                Assert.Empty(StartupPresentationTests.Descendants<RadioButton>(toolbar));
                Assert.Null(page.FindName("OptimizationExpansion"));
                Assert.NotEmpty(model.OptimizationRows);
                var options = Assert.IsType<ItemsControl>(page.FindName("OptimizationOptions"));
                Assert.Equal(model.OptimizationRows.Count, options.Items.Count);
                Assert.All(StartupPresentationTests.Descendants<Border>(options)
                        .Where(card => card.Style == (Style)Application.Current.FindResource("CardBorder")),
                    card => Assert.True(card.IsVisible));

                // The archived background section is gone from the page.
                Assert.Null(page.FindName("BackgroundAppsCard"));
                Assert.Null(page.FindName("BackgroundAppsList"));
                Assert.Null(page.FindName("BackgroundSearch"));

                // Nothing in the interface writes to the registry, and the legacy mode key is not rewritten.
                Assert.Null(new SettingsService(temp, temp).Settings.TweaksMode);
                Assert.Equal(0, guardedPlatform.Writes);
            }
            finally
            {
                model.StopQueries();
                window.Close();
            }
        }
        finally { TryDelete(temp); }
    });

    [Theory]
    [InlineData("pt-BR", "FileCR", "terceiros", "não oficial")]
    [InlineData("en-US", "FileCR", "third-party", "unofficial")]
    public Task Maintenance_winpe_modal_identifies_third_party_source_and_requires_standard_desktop(string lang, string host, string thirdParty, string unofficial) => WpfTestThread.Run(() =>
    {
        var loc = LocalizationService.Current;
        var previous = loc.Culture.Name;
        try
        {
            loc.Apply(lang);
            var msg = loc["Maintenance.AdvancedRecovery.ExternalMessage"];
            Assert.Contains(host, msg, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(thirdParty, msg, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(unofficial, msg, StringComparison.OrdinalIgnoreCase);
            Assert.True(EssentialNavigation.RequiresStandardDesktop(EssentialNavigation.AdvancedRecoveryPage));
            Assert.Equal("https://filecr.com/windows/winpe-sergei-strelec/?id=707297448000", EssentialNavigation.AdvancedRecoveryPage);
        }
        finally { loc.Apply(previous); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task Privacy_unified_catalog_hides_mode_selector_and_distinguishes_notification_uris() => WpfTestThread.Run(async () =>
    {
        var temp = CreateTemp("priv-unified");
        try
        {
            var openedUris = new List<string>();
            var controlsPlatform = new RecordingPrivacyControlsPlatform(openedUris);
            var optService = new OptimizationService(new StubOptimizationPlatform(), sessionCaching: true);
            var model = new PrivacyViewModel(
                new PrivacyService(new MinimalPrivacyPlatform(), new(Path.Combine(temp, "u")), new(Path.Combine(temp, "d"))),
                _ => Task.FromResult<IReadOnlyList<ProtectionReading>>([]))
                .WithControls(new PrivacyControlsService(controlsPlatform, optService));
            model.ConfigureSession();

            Assert.True(model.Page.TracksSession);
            Assert.Equal(19, PrivacyControls.Catalog.Count);

            model.Open();
            await model.RefreshCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(5));

            var tips = PrivacyControls.Catalog.Single(c => c.Id == "windows-tips");
            var appNotif = PrivacyControls.Catalog.Single(c => c.Id == "notifications");
            Assert.True(model.OpenControl(tips, PrivacyDestination.Notifications));
            Assert.True(model.OpenControl(appNotif, PrivacyDestination.AppNotifications));
            Assert.Equal(["ms-settings:notifications", "ms-settings:privacy-notifications"], openedUris);

            var view = new PrivacyView { DataContext = model.Presentation };
            var window = new Window { Content = view, Width = 1060, Height = 620, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
            window.Show();
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
                var toolbar = Assert.Single(StartupPresentationTests.Descendants<SettingsPageToolbar>(view));
                Assert.Empty(StartupPresentationTests.Descendants<RadioButton>(toolbar));
                Assert.Contains(StartupPresentationTests.Descendants<Button>(toolbar), button => Equals(button.Content, LocalizationService.Current["UI.Refresh"]));
            }
            finally
            {
                model.StopReads();
                window.Close();
            }
        }
        finally { TryDelete(temp); }
    });

    private static string CreateTemp(string tag) =>
        Directory.CreateTempSubdirectory($"wincore-stage19b-{tag}-").FullName;

    private static void TryDelete(string path)
    {
        for (var i = 0; i < 5; i++)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); return; }
            catch (Exception) when (i < 4) { Thread.Sleep(50); }
            catch (Exception) { return; }
        }
    }

    private sealed class FixedInventory(params IReadOnlyList<ProcessSample> samples) : IProcessInventory
    {
        public ProcessFrame Read(CancellationToken token, bool includeWindows = true) =>
            new(DateTimeOffset.UtcNow, 1, samples, true);
    }

    private sealed class MutableInventory(IReadOnlyList<ProcessSample> initial) : IProcessInventory
    {
        public IReadOnlyList<ProcessSample> Samples { get; set; } = initial;
        public ProcessFrame Read(CancellationToken token, bool includeWindows = true) =>
            new(DateTimeOffset.UtcNow, 1, Samples, true);
    }

    private sealed class AuditRuntime : IProcessActionRuntime
    {
        private readonly Dictionary<int, ProcessSample> _samples;
        private readonly FileMetadata _meta;
        public (string? Owner, int? Session, bool? Elevated) CurrentIdentity { get; set; } = ("S-1-5-21-100", 1, false);
        public (string? Owner, int? Session, bool? Elevated) TargetIdentity { get; set; } = ("S-1-5-21-100", 1, false);
        public uint? CurrentIntegrity { get; set; } = 0x2000;
        public uint? TargetIntegrity { get; set; } = 0x2000;
        public nint WindowHandle { get; set; } = 0x1000;
        public IReadOnlyCollection<string>? SecurityDirectories { get; set; } = [];
        public ProcessImageStamp? ImageStamp { get; set; }
        public bool DenyOpenTerminate { get; set; }
        public Dictionary<int, ProcessProtection> ProtectionByPid { get; } = [];
        public Dictionary<int, int> TerminateErrorByPid { get; } = [];
        public HashSet<int> TerminatedPids { get; } = [];
        private readonly HashSet<int> _exited = [];
        public Action<int>? Terminated { get; set; }
        public void Exit(int pid) => _exited.Add(pid);

        public AuditRuntime(ProcessSample single, FileMetadata meta) : this([single], meta) { }
        public AuditRuntime(IReadOnlyList<ProcessSample> samples, FileMetadata meta)
        {
            _samples = samples.ToDictionary(s => s.Id.Pid);
            _meta = meta;
        }

        private sealed class Handle(int pid) : IProcessTargetHandle { public int Pid => pid; public void Dispose() { } }
        private sealed class Pin : IDisposable { public void Dispose() { } }

        public (IProcessTargetHandle? Handle, int ErrorCode) OpenProcess(uint rights, int pid) =>
            DenyOpenTerminate && (rights & ProcessNative.TerminateRight) != 0 ? (null, 5) :
                _samples.ContainsKey(pid) ? (new Handle(pid), 0) : (null, 87);
        public uint WaitExited(IProcessTargetHandle handle, uint milliseconds) =>
            _exited.Contains(((Handle)handle).Pid) ? 0u : ProcessNative.Pending;
        public bool TryReadCreated(IProcessTargetHandle handle, out long created)
        {
            var ok = _samples.TryGetValue(((Handle)handle).Pid, out var s);
            created = ok ? s!.Id.Created : 0;
            return ok;
        }
        public string? ReadImagePath(IProcessTargetHandle handle) => _samples[((Handle)handle).Pid].Path;
        public ProcessProtection ReadProtection(IProcessTargetHandle handle) =>
            ProtectionByPid.GetValueOrDefault(((Handle)handle).Pid, ProcessProtection.Candidate);
        public (string? Owner, int? Session, bool? Elevated) ReadCurrentIdentity() => CurrentIdentity;
        public (string? Owner, int? Session, bool? Elevated) ReadTargetIdentity(IProcessTargetHandle handle) => TargetIdentity;
        public (uint? Current, uint? Target) ReadIntegrity(IProcessTargetHandle handle) => (CurrentIntegrity, TargetIntegrity);
        public IReadOnlyCollection<string>? ReadSecurityDirectories(CancellationToken token) => SecurityDirectories;
        public (IDisposable? ImagePin, FileMetadata? Metadata) OpenAndIdentifyImage(IProcessTargetHandle handle, ProcessIdentity id, string path,
            ProcessMetadata metadata, CancellationToken token) => (new Pin(), _meta with { Stamp = ImageStamp ?? _meta.Stamp });
        public nint FindWindow(int pid, CancellationToken token) => WindowHandle;
        public bool IsWindowAliveForPid(nint window, int pid) => window != 0 && window == WindowHandle;
        public bool IsWindowHung(nint window) => false;
        public bool RequestClose(nint window, out int errorCode) { errorCode = 0; return true; }
        public bool Terminate(IProcessTargetHandle handle, out int errorCode)
        {
            var pid = ((Handle)handle).Pid;
            if (TerminateErrorByPid.TryGetValue(pid, out errorCode)) return false;
            errorCode = 0;
            TerminatedPids.Add(pid);
            _exited.Add(pid);
            Terminated?.Invoke(pid);
            return true;
        }
    }

    private sealed class EmptyGraphics : IGraphicsAdapters
    {
        public IReadOnlyList<DxgiAdapter> Read(CancellationToken token) => [];
    }

    private sealed class StubGpuWmi : IHardwareWmi
    {
        public WmiResult MemoryResult { get; set; } = new(ReadingState.NoReading, []);
        public WmiResult Read(string scope, string className, string columns, CancellationToken token, string? filter = null) =>
            className.EndsWith("GPUProcessMemory", StringComparison.Ordinal) ? MemoryResult : new(ReadingState.NoReading, []);
        public WmiResult Associated(string scope, string path, string association, string resultClass, string columns, CancellationToken token) =>
            new(ReadingState.NoReading, []);
    }

    private sealed class NullSensors : ISensorScheduler
    {
        public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([EnumeratorCancellation] CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            yield break;
        }
    }

    private sealed class WriteCountingTweakPlatform(ITweakPlatform inner) : ITweakPlatform
    {
        public int Writes { get; private set; }
        public Guid ReadActivePlan() => inner.ReadActivePlan();
        public bool HasBattery() => inner.HasBattery();
        public TweakReading Read(TweakAddress address) => inner.Read(address);
        public void Write(TweakAddress address, TweakValue before, TweakValue value)
        {
            Writes++;
            inner.Write(address, before, value);
        }
    }

    private sealed class StubOptimizationPlatform : IOptimizationPlatform
    {
        public OptimizationEnvironment Environment() => new(26100, true, true, true);
        public OptimizationObservation Read(OptimizationDefinition definition, OptimizationEnvironment environment) => OptimizationObservation.Unknown;
        public bool Open(string destination) => true;
        public Task<OptimizationObservation> ReadDeliveryAsync(CancellationToken token) => Task.FromResult(OptimizationObservation.Unknown);
    }

    private sealed class MinimalPrivacyPlatform : IPrivacyPlatform
    {
        public bool CanWrite(PrivacyOption option) => true;
        public ManagementAuthority ReadAuthority() => ManagementAuthority.Local;
        public OperationAccess Access(PrivacyOption option) => OperationAccess.Available;
        public bool MdmConfigured(PrivacyOption option) => false;
        public int? Read(PrivacyOption option) => null;
        public PrivacyPreference ReadPreference(PrivacyOption option) => PrivacyPreference.Unknown;
        public bool CompareExchange(PrivacyOption option, int? expected, int? desired) => true;
    }

    private sealed class RecordingPrivacyControlsPlatform(List<string> opened) : IPrivacyControlsPlatform
    {
        public OptimizationEnvironment Environment() => new(26100, true, true, true);
        public Task<IReadOnlyList<PrivacyControlReading>> ReadAsync(OptimizationEnvironment environment, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<PrivacyControlReading>>(PrivacyControls.Catalog
                .Select(c => new PrivacyControlReading(c, PrivacySignal.NotConfigured, CanOpen: true)).ToArray());
        public PrivacyControlReading ReadRecall(PrivacyControl control, OptimizationEnvironment environment, CancellationToken token) =>
            new(control, PrivacySignal.NotConfigured, CanOpen: true);
        public bool Open(string uri) { opened.Add(uri); return true; }
    }
}
