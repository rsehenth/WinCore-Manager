using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Models;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>RC.22 Etapa 14: independent security, concurrency, tree-reporting, and telemetry audit tests.</summary>
public sealed class ProcessMonitorAuditTests
{
    [Fact]
    public void Tree_summarize_never_reports_already_exited_when_any_member_was_skipped()
    {
        var root = ProcessMonitorTests.Sample(10, 100);
        var child = ProcessMonitorTests.Sample(11, 110, 10);

        Assert.Equal(ProcessOutcome.Partial, ProcessMonitorViewModel.Summarize(
            [new(child, ProcessOutcome.AlreadyExited), new(root, ProcessOutcome.Skipped)], ProcessAction.Tree));
        Assert.Equal(ProcessOutcome.AlreadyExited, ProcessMonitorViewModel.Summarize(
            [new(child, ProcessOutcome.AlreadyExited), new(root, ProcessOutcome.AlreadyExited)], ProcessAction.Tree));
        // Every member is gone: nothing partial about it, so the person is not asked to repeat the action.
        Assert.Equal(ProcessOutcome.Terminated, ProcessMonitorViewModel.Summarize(
            [new(child, ProcessOutcome.Terminated), new(root, ProcessOutcome.AlreadyExited)], ProcessAction.Tree));
        Assert.Equal(ProcessOutcome.Terminated, ProcessMonitorViewModel.Summarize(
            [new(child, ProcessOutcome.Terminated), new(root, ProcessOutcome.Terminated)], ProcessAction.Tree));
        Assert.Equal(ProcessOutcome.AccessDenied, ProcessMonitorViewModel.Summarize(
            [new(child, ProcessOutcome.AccessDenied), new(root, ProcessOutcome.Skipped)], ProcessAction.Tree));
    }

    [Fact]
    public void Duplicate_pid_in_snapshot_blocks_action_conservatively_without_throwing()
    {
        var target = ProcessMonitorTests.Sample(4200, 100);
        var inventory = new FixedInventory(new(DateTimeOffset.UtcNow, 1, [target, target with { Id = new(4200, 200) }], true));
        var actions = new ProcessActions(inventory, new ProcessMetadata());

        var (plan, outcome) = actions.Prepare(target, ProcessAction.Terminate, CancellationToken.None);

        Assert.Null(plan);
        Assert.Equal(ProcessOutcome.Blocked, outcome);
    }

    [Fact]
    public async Task Action_uses_dedicated_cancellation_and_records_cancelled_on_deactivation()
    {
        await WpfTestThread.Run(async () =>
        {
            var history = new FakeHistoryService();
            var blockingInventory = new BlockingActionInventory();
            var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), history, blockingInventory)
            {
                OperationsIdle = () => true
            };
            var sample = ProcessMonitorTests.Sample(4200, 100);
            monitor.Apply(new(DateTimeOffset.UtcNow, 1, [sample], true));
            monitor.Selected = monitor.CurrentRows.Single();
            monitor.SetActive(true);
            await blockingInventory.FirstReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var acting = monitor.ActAsync(ProcessAction.Terminate, (_, _) => true);
            await blockingInventory.ActionReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Deactivating cancels both _session (which CollectAsync disposes) and the dedicated action CTS.
            monitor.SetActive(false);
            await acting.WaitAsync(TimeSpan.FromSeconds(5));
            await monitor.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));

            var recorded = Assert.Single(history.Records, r => r.Type == HistoryType.ProcessMonitor);
            Assert.Equal(HistoryStatus.Cancelled, recorded.Status);
            Assert.Equal(WinCoreManager.Localization.LocalizationService.Source("ProcessMonitor.Outcome.Cancelled"), recorded.Message);
        });
    }

    [Fact]
    public async Task Operations_busy_blocks_action_before_confirmation_and_records_history()
    {
        await WpfTestThread.Run(async () =>
        {
            var history = new FakeHistoryService();
            var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), history, new FailingInventory())
            {
                OperationsIdle = () => false
            };
            var sample = ProcessMonitorTests.Sample(4200, 100);
            monitor.Apply(new(DateTimeOffset.UtcNow, 1, [sample], true));
            monitor.Selected = monitor.CurrentRows.Single();
            monitor.SetActive(true);

            var confirmed = false;
            await monitor.ActAsync(ProcessAction.Terminate, (_, _) => { confirmed = true; return true; });
            await monitor.CloseAsync();

            Assert.False(confirmed);
            var recorded = Assert.Single(history.Records, r => r.Type == HistoryType.ProcessMonitor);
            Assert.Equal(WinCoreManager.Localization.LocalizationService.Source("ProcessMonitor.Outcome.Busy"), recorded.Message);
        });
    }

    [Fact]
    public void Windows_disposable_system_process_and_self_are_protected()
    {
        using var lab = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 30 127.0.0.1 >nul")
        {
            CreateNoWindow = true,
            UseShellExecute = false
        })!;
        try
        {
            Thread.Sleep(250);
            var inventory = new WindowsProcessInventory();
            var frame = inventory.Read(CancellationToken.None, includeWindows: false);
            Assert.True(frame.Complete);

            var actions = new ProcessActions(inventory, new ProcessMetadata());
            var self = Assert.Single(frame.Samples, s => s.Id.Pid == Environment.ProcessId);
            var (selfPlan, selfOutcome) = actions.Prepare(self, ProcessAction.Terminate, CancellationToken.None);
            Assert.Null(selfPlan);
            // Elevated or not, the own process is refused by policy.
            Assert.Equal(ProcessOutcome.Blocked, selfOutcome);

            var labSample = Assert.Single(frame.Samples, s => s.Id.Pid == lab.Id);
            Assert.True(labSample.Id.Verified);
            var (labPlan, labOutcome) = actions.Prepare(labSample, ProcessAction.Terminate, CancellationToken.None);
            Assert.Null(labPlan);
            Assert.Equal(ProcessOutcome.Blocked, labOutcome);

            // Real tree reconstruction places child before parent and protects Windows system images.
            var hierarchy = new ProcessHierarchy(frame.Samples);
            var treePlan = hierarchy.Plan(labSample, ProcessActions.MaximumTree);
            Assert.NotNull(treePlan);
            Assert.Equal(labSample.Id, treePlan![^1].Id);
            var (preparedTree, treeOutcome) = actions.Prepare(labSample, ProcessAction.Tree, CancellationToken.None);
            Assert.Null(preparedTree);
            Assert.Equal(ProcessOutcome.Blocked, treeOutcome);
            Assert.False(lab.HasExited);
        }
        finally
        {
            try { lab.Kill(entireProcessTree: true); } catch { }
            try { lab.WaitForExit(3000); } catch { }
        }
    }

    [Fact]
    public async Task Tree_of_a_console_app_ends_the_app_and_keeps_its_protected_console_host()
    {
        // A console app outside the Windows directory gets a conhost.exe child, which stays protected.
        var directory = Path.Combine(Path.GetTempPath(), "WinCoreTreeFixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var image = Path.Combine(directory, "fixture cli é.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), image);
        // A short-lived launcher makes the fixture an orphan: children of the own process are always protected.
        using var launcher = Process.Start(new ProcessStartInfo("powershell.exe",
            $"-NoProfile -NonInteractive -Command \"(Start-Process -FilePath '{image}' -ArgumentList '-n 60 127.0.0.1' -WindowStyle Hidden -PassThru).Id\"")
        { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        var launched = int.Parse(launcher.StandardOutput.ReadToEnd().Trim(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(launcher.WaitForExit(30_000));
        using var lab = Process.GetProcessById(launched);
        try
        {
            var inventory = new WindowsProcessInventory();
            ProcessFrame frame = default!;
            ProcessSample? host = null;
            for (var attempt = 0; attempt < 50 && host is null; attempt++)
            {
                if (attempt > 0) Thread.Sleep(100);
                frame = inventory.Read(CancellationToken.None, includeWindows: false);
                host = frame.Samples.FirstOrDefault(s => s.ParentPid == lab.Id &&
                    s.Executable.Equals("conhost.exe", StringComparison.OrdinalIgnoreCase));
            }
            Assert.NotNull(host);
            var app = Assert.Single(frame.Samples, s => s.Id.Pid == lab.Id);
            var actions = new ProcessActions(inventory, new ProcessMetadata());

            // An elevated test host starts an elevated fixture of the same user, which is now ended like any other.
            // No window rules out only a normal close; the process itself can still be ended.
            Assert.Equal(ProcessOutcome.NoWindow, actions.Prepare(app, ProcessAction.Close, CancellationToken.None).Outcome);
            Assert.Equal(ProcessOutcome.Ready, actions.Prepare(app, ProcessAction.Terminate, CancellationToken.None).Outcome);
            var prepared = actions.Prepare(app, ProcessAction.Tree, CancellationToken.None);
            Assert.Equal(ProcessOutcome.Ready, prepared.Outcome);
            var plan = prepared.Plan!;
            var kept = Assert.Single(plan.Kept);
            Assert.Equal(host!.Id, kept.Target.Id);
            Assert.Equal(ProcessOutcome.Blocked, kept.Outcome);
            var confirmation = ProcessMonitorViewModel.ConfirmationText(plan);
            Assert.Contains(ProcessMonitorViewModel.L("Confirm.CountOne"), confirmation);
            Assert.Contains($"conhost.exe (PID {host.Id.Pid})", confirmation);
            Assert.DoesNotContain(ProcessMonitorViewModel.L("Confirm.NoProtected"), confirmation);

            var results = await actions.ExecuteAsync(plan, request => Task.FromResult(request()), () => true, CancellationToken.None);
            Assert.Equal(ProcessOutcome.Terminated, Assert.Single(results, r => r.Target.Id == app.Id).Outcome);
            Assert.Equal(ProcessOutcome.Blocked, Assert.Single(results, r => r.Target.Id == host.Id).Outcome);
            Assert.Equal(ProcessOutcome.Partial, ProcessMonitorViewModel.Summarize(results, ProcessAction.Tree));
            Assert.True(lab.WaitForExit(5000));
        }
        finally
        {
            try { lab.Kill(entireProcessTree: true); } catch { }
            try { lab.WaitForExit(3000); } catch { }
            for (var attempt = 0; attempt < 20 && Directory.Exists(directory); attempt++)
            {
                try { Directory.Delete(directory, recursive: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
            }
        }
    }

    [Fact]
    public async Task Tree_of_an_app_that_keeps_replacing_its_helpers_ends_completely_in_one_action()
    {
        // Shaped like an Electron app: every helper is started again when it ends, and one ends on its own all the time.
        const string source = """
            using System; using System.Diagnostics; using System.Threading;
            static class Lab
            {
                static void Keep(string role)
                {
                    var thread = new Thread(delegate() { while (true) {
                        var start = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, role) { UseShellExecute = false };
                        using (var helper = Process.Start(start)) helper.WaitForExit(); } });
                    thread.IsBackground = true;
                    thread.Start();
                }
                static void Main(string[] args)
                {
                    var role = args.Length == 0 ? "root" : args[0];
                    if (role == "brief") { Thread.Sleep(400); return; }
                    if (role == "root") { Keep("nested"); Keep("plain"); Keep("plain"); Keep("brief"); }
                    if (role == "nested") Keep("plain");
                    Thread.Sleep(60000);
                }
            }
            """;
        var name = "treelab" + Guid.NewGuid().ToString("N")[..8];
        var directory = Path.Combine(Path.GetTempPath(), "WinCoreTreeFixture-" + name);
        Directory.CreateDirectory(directory);
        var image = Path.Combine(directory, name + ".exe");
        try
        {
            var code = Path.Combine(directory, "lab.cs");
            File.WriteAllText(code, source);
            var compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
            using (var csc = Process.Start(new ProcessStartInfo(compiler, $"/nologo /target:winexe /out:\"{image}\" \"{code}\"")
                { CreateNoWindow = true, UseShellExecute = false })!)
            {
                Assert.True(csc.WaitForExit(30_000));
                Assert.Equal(0, csc.ExitCode);
            }
            // A short-lived launcher makes the fixture an orphan: children of the own process are always protected.
            using var launcher = Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -NonInteractive -Command \"(Start-Process -FilePath '{image}' -PassThru).Id; (Start-Process -FilePath '{image}' -ArgumentList plain -PassThru).Id\"")
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
            var launchedIds = launcher.StandardOutput.ReadToEnd().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Select(id => int.Parse(id, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            // The second instance runs the same file but belongs to no tree: ending the first must not touch it.
            var (launched, unrelated) = (launchedIds[0], launchedIds[1]);
            Assert.True(launcher.WaitForExit(30_000));

            var inventory = new WindowsProcessInventory();
            ProcessSample[] tree = [];
            for (var attempt = 0; attempt < 100 && tree.Length < 7; attempt++)
            {
                await Task.Delay(100);
                tree = inventory.Read(CancellationToken.None, includeWindows: false).Samples
                    .Where(sample => sample.Executable == name + ".exe").ToArray();
            }
            var actions = new ProcessActions(inventory, new ProcessMetadata());
            var prepared = actions.Prepare(Assert.Single(tree, sample => sample.Id.Pid == launched), ProcessAction.Tree, CancellationToken.None);
            Assert.Equal(ProcessOutcome.Ready, prepared.Outcome);
            await Task.Delay(1000); // The person reads the confirmation while the brief helper is replaced.

            var results = await actions.ExecuteAsync(prepared.Plan!, request => Task.FromResult(request()), () => true, CancellationToken.None);
            Assert.Equal(ProcessOutcome.Terminated, ProcessMonitorViewModel.Summarize(results, ProcessAction.Tree));
            await Task.Delay(500);
            Assert.Equal(unrelated, Assert.Single(Process.GetProcessesByName(name)).Id);
        }
        finally
        {
            // The root starts helpers again until it ends, so one pass may not be enough; each also ends by itself in a minute.
            foreach (var pass in Enumerable.Range(0, 3))
                foreach (var left in Process.GetProcessesByName(name))
                    try { left.Kill(); left.WaitForExit(2000); } catch { }
            for (var attempt = 0; attempt < 20 && Directory.Exists(directory); attempt++)
            {
                try { Directory.Delete(directory, recursive: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
            }
        }
    }

    [Fact]
    public void LocalImage_rejects_unc_non_canonical_ads_forward_slash_and_junctions()
    {
        Assert.Null(ProcessMetadata.LocalImage.Open(@"\\localhost\C$\Windows\System32\cmd.exe", CancellationToken.None));
        Assert.Null(ProcessMetadata.LocalImage.Open("C:/Windows/System32/cmd.exe", CancellationToken.None));
        Assert.Null(ProcessMetadata.LocalImage.Open(@"C:\Windows\System32\..\System32\cmd.exe", CancellationToken.None));
        Assert.Null(ProcessMetadata.LocalImage.Open(@"C:\Windows\System32\cmd.exe:stream", CancellationToken.None));

        var root = Path.Combine(Path.GetTempPath(), "wincore-audit-localimage-" + Guid.NewGuid().ToString("N"));
        var targetDir = Path.Combine(root, "real");
        var junctionDir = Path.Combine(root, "link");
        var file = Path.Combine(targetDir, "sample.bin");
        Directory.CreateDirectory(targetDir);
        File.WriteAllText(file, "audit");
        try
        {
            using (var direct = ProcessMetadata.LocalImage.Open(file, CancellationToken.None))
                Assert.NotNull(direct);

            using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionDir}\" \"{targetDir}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            })!;
            mklink.WaitForExit(5000);
            Assert.Equal(0, mklink.ExitCode);

            using var viaJunction = ProcessMetadata.LocalImage.Open(Path.Combine(junctionDir, "sample.bin"), CancellationToken.None);
            Assert.Null(viaJunction);
        }
        finally
        {
            if (Directory.Exists(junctionDir)) Directory.Delete(junctionDir);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(100)]
    [InlineData(1000)]
    [InlineData(3000)]
    public Task Opening_the_processes_tab_loads_shared_icons_without_selecting_rows(int count) => WpfTestThread.Run(async () =>
    {
        var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
        var path = Path.Combine(AppContext.BaseDirectory, "WinCoreManager.exe");
        Assert.True(File.Exists(path));
        var now = DateTimeOffset.UtcNow;
        var samples = Enumerable.Range(1, count).Select(i => ProcessMonitorTests.Sample(50000 + i, now.AddHours(-1).ToFileTime())
            with { Path = path }).ToArray();
        monitor.Paused = true;
        monitor.SetActive(true);
        try
        {
            monitor.Apply(new(now, 1, samples, true));
            Assert.All(monitor.CurrentRows, row => Assert.Null(row.Icon));
            monitor.Tab = 1;
            await monitor.WaitForIconsAsync().WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Null(monitor.Selected);
            var icon = Assert.IsAssignableFrom<System.Windows.Media.ImageSource>(monitor.CurrentRows.First().Icon);
            Assert.True(icon.IsFrozen);
            Assert.All(monitor.CurrentRows, row => Assert.Same(icon, row.Icon));
        }
        finally { await monitor.CloseAsync(); }
    });

    [Fact]
    public Task Overview_highlights_load_only_their_icons_update_cards_and_do_not_reload_on_metrics() => WpfTestThread.Run(async () =>
    {
        var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
        var path = Path.Combine(AppContext.BaseDirectory, "WinCoreManager.exe");
        Assert.True(File.Exists(path));
        var now = DateTimeOffset.UtcNow;
        var samples = Enumerable.Range(1, 40).Select(i => ProcessMonitorTests.Sample(52500 + i, now.AddHours(-1).ToFileTime()) with
        {
            Path = path,
            Cpu = i == 7 ? 80 : 1,
            PrivateWorkingSet = i == 8 ? 512UL << 20 : 256UL
        }).ToArray();
        monitor.Paused = true;
        monitor.SetActive(true);
        try
        {
            monitor.Apply(new(now, 1, samples, true));
            Assert.Equal(0, monitor.Tab);
            Assert.All(monitor.CurrentRows, row => Assert.Null(row.Icon));
            var cards = monitor.Highlights.Where(card => card.Row is not null).ToArray();
            Assert.NotEmpty(cards);
            var image = LoadHighlightIcon(cards[0]);
            var fallback = image.Source;
            Assert.NotNull(fallback);

            await monitor.WaitForIconsAsync().WaitAsync(TimeSpan.FromSeconds(15));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var icon = Assert.IsAssignableFrom<System.Windows.Media.ImageSource>(image.Source);
            Assert.NotSame(fallback, icon);
            Assert.True(icon.IsFrozen);
            var highlighted = cards.Select(card => card.Row!).Distinct().ToHashSet();
            Assert.All(highlighted, row => Assert.Same(icon, row.Icon));
            Assert.All(monitor.CurrentRows.Except(highlighted), row => Assert.Null(row.Icon));

            for (var frame = 2; frame <= 5; frame++)
                monitor.Apply(new(now.AddSeconds(frame), frame, samples, true));
            await monitor.WaitForIconsAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Same(icon, image.Source);
            Assert.All(monitor.CurrentRows.Except(highlighted), row => Assert.Null(row.Icon));
        }
        finally { await monitor.CloseAsync(); }
    });

    [Fact]
    public Task Overview_highlight_change_and_pid_reuse_load_the_new_process_icon() => WpfTestThread.Run(async () =>
    {
        var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
        var path = Path.Combine(AppContext.BaseDirectory, "WinCoreManager.exe");
        Assert.True(File.Exists(path));
        var now = DateTimeOffset.UtcNow;
        monitor.Paused = true;
        monitor.SetActive(true);
        try
        {
            var original = ProcessMonitorTests.Sample(53100, now.AddHours(-1).ToFileTime()) with { Path = path, Cpu = 90 };
            var other = ProcessMonitorTests.Sample(53101, now.AddHours(-1).ToFileTime()) with { Path = null, Cpu = 1 };
            monitor.Apply(new(now, 1, [original, other], true));
            await monitor.WaitForIconsAsync().WaitAsync(TimeSpan.FromSeconds(15));
            var card = monitor.Highlights.First(item => item.Label == ProcessMonitorViewModel.L("CpuNow"));
            Assert.Equal(original.Id, card.Row?.Sample.Id);
            var image = LoadHighlightIcon(card);
            Assert.NotNull(card.Row!.Icon);
            Assert.Same(card.Row.Icon, image.Source);

            var replacement = ProcessMonitorTests.Sample(53100, now.AddSeconds(-30).ToFileTime()) with { Path = path, Cpu = 95 };
            monitor.Apply(new(now.AddSeconds(1), 2, [replacement, other], true));
            var cpuCard = monitor.Highlights.First(item => item.Label == ProcessMonitorViewModel.L("CpuNow"));
            Assert.Same(card, cpuCard);
            Assert.Equal(replacement.Id, cpuCard.Row?.Sample.Id);
            Assert.Null(cpuCard.Row!.Icon);
            Assert.NotNull(image.Source);
            await monitor.WaitForIconsAsync().WaitAsync(TimeSpan.FromSeconds(15));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.NotNull(cpuCard.Row.Icon);
            Assert.Same(cpuCard.Row.Icon, image.Source);
            Assert.DoesNotContain(monitor.CurrentRows, row => row.Pid == 53100 && row.Sample.Id != replacement.Id);
        }
        finally { await monitor.CloseAsync(); }
    });

    private static Image LoadHighlightIcon(ProcessHighlight card)
    {
        var page = new ProcessMonitorPage();
        var template = Assert.IsType<DataTemplate>(page.Resources["ProcessIconSlot"]);
        var presenter = new ContentPresenter { Content = card, ContentTemplate = template };
        presenter.ApplyTemplate();
        return Assert.IsType<Image>(VisualTreeHelper.GetChild(presenter, 0));
    }

    [Fact]
    public async Task First_frame_gpu_attribution_applies_to_existing_processes_and_ignores_recent_pid_reuse()
    {
        await WpfTestThread.Run(() =>
        {
            var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
            var now = DateTimeOffset.UtcNow;
            var gpuSample = new ProcessGpuSample(now.AddSeconds(-1), new Dictionary<int, double> { [100] = 42, [200] = 77 },
                new Dictionary<int, ProcessGpuMemory> { [100] = new(4096, 1024), [200] = new(65536, 4) });
            monitor.ApplySensor(new(now, [], []) { ProcessGpu = gpuSample });

            var established = ProcessMonitorTests.Sample(100, now.AddMinutes(-5).ToFileTime());
            var recent = ProcessMonitorTests.Sample(200, now.AddSeconds(-3).ToFileTime());
            monitor.Apply(new(now, 1, [established, recent], true));

            var byPid = monitor.CurrentRows.ToDictionary(r => r.Pid);
            Assert.Equal(42d, byPid[100].Gpu);
            Assert.Null(byPid[200].Gpu);
            Assert.Equal(new ProcessGpuMemory(4096, 1024), byPid[100].Sample.GpuMemory);
            Assert.Null(byPid[200].Sample.GpuMemory);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Network_rate_scale_uses_rounded_decimal_steps()
    {
        Assert.Equal(10_000, ProcessChart.Ceiling(0));
        Assert.Equal(200_000, ProcessChart.Ceiling(120_000));
        Assert.Equal(2_000_000, ProcessChart.Ceiling(1_500_000));
    }

    [Fact]
    public async Task Disk_card_shows_rates_only_from_the_device_and_sample_of_its_activity()
    {
        await WpfTestThread.Run(() =>
        {
            var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
            var now = DateTimeOffset.UtcNow;
            HardwareReading Reading(string device, string key, double value, string unit, DateTimeOffset at) =>
                new(device, WinCoreManager.Localization.LocalizationService.Source(key), value, "test", ReadingState.Available, unit, at);
            monitor.ApplySensor(new(now,
            [
                new("busy", "Busy disk",
                [
                    Reading("busy", "Sensors.DiskActive", 40, "%", now), Reading("busy", "Sensors.DiskRead", 5e6, "B/s", now),
                    Reading("busy", "Sensors.DiskWrite", 1e6, "B/s", now.AddSeconds(-5)), // older sample
                ]),
                new("idle", "Idle disk",
                    [Reading("idle", "Sensors.DiskActive", 2, "%", now), Reading("idle", "Sensors.DiskWrite", 9e6, "B/s", now)]),
            ], []));
            monitor.Apply(new(now, 1, [], true)); // the cards are filled when a process frame arrives

            var disk = monitor.Metrics[3];
            Assert.Equal("Busy disk", disk.Caption);
            Assert.Contains("5", disk.Aside1);
            Assert.Null(disk.Aside2); // neither the stale write nor the other disk's write
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Cpu_rate_clamps_small_sampling_jitter_near_100_and_rejects_anomalous_jumps()
    {
        var before = new ProcessFrame(DateTimeOffset.UtcNow, Stopwatch.Frequency,
            [ProcessMonitorTests.Sample(10, 1) with { CpuTicks = 0 }, ProcessMonitorTests.Sample(20, 2) with { CpuTicks = 0 }], true);
        // 4 processors * 2s = 80,000,000 ticks = 100%. 81,600,000 = 102% (jitter -> 100). 96,000,000 = 120% (invalid -> null).
        var after = new ProcessFrame(before.At.AddSeconds(2), 3 * Stopwatch.Frequency,
            [ProcessMonitorTests.Sample(10, 1) with { CpuTicks = 81_600_000 }, ProcessMonitorTests.Sample(20, 2) with { CpuTicks = 96_000_000 }], true);

        var result = after.WithRates(before, 4);
        Assert.Equal(100d, result.Samples[0].Cpu);
        Assert.Null(result.Samples[1].Cpu);
    }

    [Fact]
    public async Task Action_buttons_disable_while_action_is_in_progress()
    {
        await WpfTestThread.Run(() =>
        {
            var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
            monitor.MayAct = true;
            monitor.MayClose = true;
            Assert.True(monitor.CanAct);
            Assert.True(monitor.CanClose);
            monitor.ActionInProgress = true;
            Assert.False(monitor.CanAct);
            Assert.False(monitor.CanClose);
            monitor.ActionInProgress = false;
            Assert.True(monitor.CanAct);
            Assert.True(monitor.CanClose);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task First_inventory_retries_after_cancellation_and_does_not_repeat_after_success() => WpfTestThread.Run(async () =>
    {
        var inventory = new GatedInventory();
        var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService(), inventory);
        try
        {
            monitor.SetActive(true);
            Assert.True(monitor.InitialLoad.Running);
            await WaitUntil(() => monitor.InitialLoad.Percent == 50);
            monitor.SetActive(false);
            Assert.False(monitor.InitialLoad.Running);

            monitor.SetActive(true);
            await WaitUntil(() => inventory.InitialReads == 2 && monitor.InitialLoad.Percent == 50);
            inventory.AllowCompletion.Set();
            await WaitUntil(() => !monitor.InitialLoad.Running && monitor.IsLive);
            monitor.SetActive(false);
            monitor.SetActive(true);
            monitor.Tab = 1;
            monitor.Refresh();
            await WaitUntil(() => inventory.RegularReads > 0);
            Assert.False(monitor.InitialLoad.Running);
            Assert.Equal(2, inventory.InitialReads);
        }
        finally { await monitor.CloseAsync(); }
    });

    [Fact]
    public Task Private_working_set_is_sorted_numerically_and_the_user_sort_survives_updates() => WpfTestThread.Run(async () =>
    {
        var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
        // Higher total WorkingSet must not outrank higher PrivateWorkingSet in the default memory sort.
        var small = ProcessMonitorTests.Sample(10, 1) with { WorkingSet = 2UL << 30, PrivateWorkingSet = 900UL << 20 };
        var large = ProcessMonitorTests.Sample(20, 2) with { WorkingSet = 1200UL << 20, PrivateWorkingSet = 1UL << 30 };
        var now = DateTimeOffset.UtcNow;
        monitor.Apply(new(now, 1, [small, large], true));
        Assert.Equal(new[] { 20, 10 }, monitor.Rows.Cast<ProcessRow>().Select(row => row.Pid));

        monitor.Selected = monitor.CurrentRows.Single(row => row.Pid == 20);
        monitor.Rows.SortDescriptions.Clear();
        monitor.Rows.SortDescriptions.Add(new(nameof(ProcessRow.Pid), ListSortDirection.Ascending));
        monitor.Apply(new(now.AddSeconds(1), 2, [small, large with { PrivateWorkingSet = 2UL << 30 }], true));
        Assert.Equal(new[] { 10, 20 }, monitor.Rows.Cast<ProcessRow>().Select(row => row.Pid));
        Assert.Same(monitor.Selected, monitor.Rows.Cast<ProcessRow>().Last());
        await monitor.CloseAsync();
    });

    [Fact]
    public Task Highlights_distinguish_cpu_sampling_and_absence_and_window_zero_and_unknown() => WpfTestThread.Run(async () =>
    {
        var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
        var app = ProcessMonitorTests.Sample(40, 1);
        var now = DateTimeOffset.UtcNow;
        monitor.Apply(new(now, 1, [app], true));
        Assert.Equal(ProcessMonitorViewModel.L("Highlight.CpuSampling"), monitor.PersistentCpuNote);
        Assert.Equal(ProcessMonitorViewModel.L("Highlight.HungUnknown"), monitor.HungNote);
        for (var i = 1; i <= 10; i++)
            monitor.Apply(new(now.AddSeconds(i), i + 1, [app with { Cpu = 0, Responding = true }], true) { WindowsRead = true });
        Assert.Equal(ProcessMonitorViewModel.L("Highlight.NoPersistent"), monitor.PersistentCpuNote);
        Assert.Equal(ProcessMonitorViewModel.L("Highlight.NoneHung"), monitor.HungNote);
        Assert.DoesNotContain(monitor.Highlights, row => row.Label == ProcessMonitorViewModel.L("Hung"));

        for (var i = 11; i <= 31; i++)
            monitor.Apply(new(now.AddSeconds(i), i + 1, [app with { Cpu = 50, Responding = false }], true) { WindowsRead = true });
        Assert.Null(monitor.PersistentCpuNote);
        Assert.Null(monitor.HungNote);
        Assert.Contains(monitor.Highlights, row => row.Label == ProcessMonitorViewModel.L("CpuSustained") && row.Row?.Pid == 40);
        Assert.Contains(monitor.Highlights, row => row.Label == ProcessMonitorViewModel.L("Hung") && row.Amount == "1");
        await monitor.CloseAsync();
    });

    [Fact]
    public void Network_rates_use_interface_deltas_and_invalidate_resets_and_adapter_changes()
    {
        var first = new NetworkCounters(Stopwatch.Frequency, ReadingState.Available,
            new() { [1] = new(100, 200), [2] = new(1000, 2000) });
        var second = first with
        {
            Stamp = 3 * Stopwatch.Frequency, Interfaces = new() { [1] = new(120, 200), [2] = new(1020, 2000) }
        };
        Assert.Equal((20d, 0d), second.RateFrom(first));
        Assert.Null(second.RateFrom(null));
        Assert.Null((second with { Interfaces = new() { [1] = new(120, 200) } }).RateFrom(first));
        Assert.Null((second with { Interfaces = new() { [1] = new(0, 0), [2] = new(1020, 2000) } }).RateFrom(first));
        Assert.Null((second with { State = ReadingState.Error }).RateFrom(first));
    }

    private static async Task WaitUntil(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!predicate()) await Task.Delay(10, timeout.Token);
    }

    private sealed class GatedInventory : IProcessInventory
    {
        internal int InitialReads, RegularReads;
        internal ManualResetEventSlim AllowCompletion { get; } = new();
        public ProcessFrame ReadInitial(CancellationToken token, IProgress<ProcessInventoryProgress> progress)
        {
            Interlocked.Increment(ref InitialReads);
            progress.Report(new(2, 1));
            AllowCompletion.Wait(token);
            progress.Report(new(2, 2));
            return new(DateTimeOffset.UtcNow, Stopwatch.GetTimestamp(), [], true);
        }

        public ProcessFrame Read(CancellationToken token, bool includeWindows = true)
        {
            Interlocked.Increment(ref RegularReads);
            return new(DateTimeOffset.UtcNow, Stopwatch.GetTimestamp(), [], true);
        }
    }

    private sealed class FixedInventory(ProcessFrame frame) : IProcessInventory
    {
        public ProcessFrame Read(CancellationToken token, bool includeWindows = true) => frame;
    }

    private sealed class FailingInventory : IProcessInventory
    {
        public ProcessFrame Read(CancellationToken token, bool includeWindows = true) => throw new Win32Exception(5);
    }

    private sealed class BlockingActionInventory : IProcessInventory
    {
        internal TaskCompletionSource FirstReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ActionReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ProcessFrame Read(CancellationToken token, bool includeWindows = true)
        {
            if (includeWindows)
            {
                FirstReadStarted.TrySetResult();
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
                token.ThrowIfCancellationRequested();
                return new(DateTimeOffset.UtcNow, 0, [], true);
            }
            ActionReadStarted.TrySetResult();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
            token.ThrowIfCancellationRequested();
            return new(DateTimeOffset.UtcNow, 0, [], true);
        }
    }

    private sealed class NullSensors : ISensorScheduler
    {
        public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([EnumeratorCancellation] CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            yield break;
        }
    }
}
