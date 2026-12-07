using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed class ProcessMonitorTests
{
    [Fact]
    public void Brave_and_signed_catalog_products_use_image_identity_and_block_incompatible_signers()
    {
        var braveProfile = ProcessKnowledge.Find("brave.exe")!;
        var brave = Sample(5200, 100) with { Executable = "brave.exe", Path = braveProfile.Locations[0] };
        var owner = ("S-1-5-21-1", (int?)1, (bool?)false);
        var signed = new FileMetadata("Brave", "Brave Software Inc.", "Brave Software, Inc.", SignatureState.Verified, null);
        Assert.Equal(ProcessOutcome.Ready, ProcessActions.Decide(brave, brave.Path, ProcessProtection.Candidate, owner, owner, true));
        Assert.True(ProcessKnowledge.IsDesktopApplication(brave, signed));
        Assert.False(ProcessKnowledge.IsDesktopApplication(brave, signed with { Publisher = "Other" }));

        var office = Sample(5201, 101) with { Executable = "archive.exe", Path = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Fixture\archive.exe") };
        var archive = new FileMetadata("Fixture archive", "win.rar GmbH", "win.rar GmbH", SignatureState.Verified, null)
            { Product = "WinRAR" };
        Assert.Equal(ProcessOutcome.Ready, ProcessActions.Decide(office, office.Path, ProcessProtection.Candidate, owner, owner, false));
        Assert.True(ProcessKnowledge.IsDesktopApplication(office, archive));
        Assert.False(ProcessKnowledge.IsDesktopApplication(office, archive with { Signature = SignatureState.NoEmbeddedSignature }));
    }

    [Fact]
    public void Rates_use_verified_identity_monotonic_time_and_machine_capacity()
    {
        var before = new ProcessFrame(DateTimeOffset.UtcNow, Stopwatch.Frequency,
            [Sample(10, 1) with { CpuTicks = 0, ReadBytes = 1, WriteBytes = 10 }, Sample(20, 2)], true);
        var after = new ProcessFrame(before.At.AddSeconds(2), 3 * Stopwatch.Frequency,
            [Sample(10, 1) with { CpuTicks = 20_000_000, ReadBytes = 101, WriteBytes = 5 }, Sample(20, 3)], true);
        var result = after.WithRates(before, 4);
        Assert.Equal(25, result.Samples[0].Cpu);
        Assert.Equal(50, result.Samples[0].ReadRate);
        Assert.Null(result.Samples[0].WriteRate);
        Assert.Null(result.Samples[0].IoRate);
        Assert.Null(result.Samples[1].Cpu);
        Assert.Null(result.Samples[0].Gpu);
        Assert.Null((after with { Stamp = before.Stamp }).WithRates(before, 4).Samples[0].Cpu);
        Assert.Null(ProcessFrame.Rate(1, 2, double.NaN));
    }

    [Fact]
    public void Hierarchy_rejects_inaccessible_descendant_and_ignores_older_parent_pid_reuse()
    {
        var root = Sample(10, 100);
        var child = Sample(11, 110, 10);
        var stale = Sample(12, 10, 10);
        Assert.Equal([child, root], new ProcessHierarchy([root, child, stale]).Plan(root, 4));
        Assert.Null(new ProcessHierarchy([root, child, Sample(13, 0, 11)]).Plan(root, 4));
        Assert.Null(new ProcessHierarchy([root, child]).Plan(root, 1));
        Assert.False(ProcessHierarchy.IsChild(root, stale));
    }

    [Fact]
    public void Adding_descendants_or_reusing_pid_invalidates_approval()
    {
        var root = Sample(10, 100);
        var child = Sample(11, 110, 10);
        var approved = new ProcessPlan(ProcessAction.Tree, root.Id, [child, root]);
        Assert.True(ProcessActions.SamePlan(approved, approved));
        Assert.False(ProcessActions.SamePlan(approved, approved with { Members = [Sample(11, 120, 10), root] }));
        Assert.False(ProcessActions.SamePlan(approved, approved with { Members = [Sample(12, 130, 11), child, root] }));
    }

    [Fact]
    public void Protection_policy_requires_positive_eligibility_in_addition_to_image_identity()
    {
        var profile = ProcessKnowledge.Find("chrome.exe")!;
        var row = Sample(4200, 100) with { Executable = "chrome.exe", Path = profile.Locations[0] };
        var own = ((string?)"S-1-5-21-1", (int?)1, (bool?)false);
        Assert.Equal(ProcessOutcome.Ready, Decide(row, ProcessProtection.Candidate, own, false));
        Assert.Equal(ProcessOutcome.Blocked, Decide(row, ProcessProtection.Critical, own, false));
        Assert.Equal(ProcessOutcome.Blocked, Decide(row, ProcessProtection.Protected, own, false));
        Assert.Equal(ProcessOutcome.AccessDenied, Decide(row, ProcessProtection.Restricted, own, false));
        Assert.Equal(ProcessOutcome.Blocked, Decide(row, ProcessProtection.Candidate, own with { Item1 = "S-1-5-21-2" }, false));
        Assert.Equal(ProcessOutcome.Blocked, Decide(row, ProcessProtection.Candidate, own with { Item2 = 2 }, false));
        Assert.Equal(ProcessOutcome.Blocked, Decide(row, ProcessProtection.Candidate, own with { Item3 = true }, false));
        Assert.Equal(ProcessOutcome.Blocked, Decide(row, ProcessProtection.Candidate, own, true));
        Assert.Equal(ProcessOutcome.Blocked, Decide(row, ProcessProtection.Candidate, own, null));
        foreach (var exe in new[] { "svchost.exe", "MsMpEng.exe", "SensorHost.exe", "WinCoreManager.exe", "other.exe" })
            Assert.Equal(ProcessOutcome.Blocked, Decide(row with { Executable = exe }, ProcessProtection.Candidate, own, false));

        ProcessOutcome Decide(ProcessSample sample, ProcessProtection protection,
            (string?, int?, bool?) identity, bool? job) => ProcessActions.Decide(sample, sample.Path, protection, own, identity, job);
    }

    [Fact]
    public void Identification_requires_path_metadata_and_the_verified_publisher()
    {
        var profile = ProcessKnowledge.Find("chrome.exe")!;
        var path = profile.Locations[0];
        var signed = new FileMetadata("Chrome", profile.Company, profile.Publisher, SignatureState.Verified, null);
        Assert.Equal(Identification.Application, ProcessKnowledge.Identify("chrome.exe", path, signed));
        Assert.Equal(Identification.Incompatible, ProcessKnowledge.Identify("chrome.exe", @"C:\Lab\chrome.exe", signed));
        Assert.Equal(Identification.Incompatible, ProcessKnowledge.Identify("chrome.exe", path, signed with { Publisher = "Other" }));
        Assert.Equal(Identification.Incompatible, ProcessKnowledge.Identify("chrome.exe", path, signed with { Signature = SignatureState.NotVerified }));
        Assert.Equal(Identification.Insufficient, ProcessKnowledge.Identify("chrome.exe", path, null));
        Assert.Equal(Identification.Metadata, ProcessKnowledge.Identify("unknown.exe", path, signed));
    }

    [Fact]
    public void Bounded_analysis_distinguishes_peak_persistence_and_missing_samples()
    {
        var window = new CpuWindow();
        for (var index = 0; index < 8; index++) window.Push(2);
        window.Push(99);
        Assert.Equal(CpuPattern.Insufficient, window.Pattern);
        window.Push(90);
        Assert.Equal(CpuPattern.Spike, window.Pattern);
        for (var index = 0; index < 20; index++) window.Push(25);
        Assert.Equal(CpuPattern.Persistent, window.Pattern);
        Assert.Equal(20, window.Copy().Length);
        for (var index = 0; index < 3; index++) window.Push(null);
        Assert.Equal(CpuPattern.Insufficient, window.Pattern);
    }

    [Fact]
    public void Tree_reports_partial_and_unconfirmed_separately()
    {
        var root = Sample(10, 100);
        var child = Sample(11, 110, 10);
        Assert.Equal(ProcessOutcome.Partial, ProcessMonitorViewModel.Summarize(
            [new(child, ProcessOutcome.Terminated), new(root, ProcessOutcome.Skipped)], ProcessAction.Tree));
        Assert.Equal(ProcessOutcome.Unconfirmed, ProcessMonitorViewModel.Summarize(
            [new(child, ProcessOutcome.Unconfirmed), new(root, ProcessOutcome.Failed)], ProcessAction.Tree));
    }

    [Fact]
    public async Task Stale_inventory_is_not_published_and_widget_can_keep_the_shared_session()
    {
        await WpfTestThread.Run(async () =>
        {
            var scheduler = new DormantSensors();
            var sensors = new SensorPanelViewModel(scheduler);
            var inventory = new WaitingInventory();
            var monitor = new ProcessMonitorViewModel(sensors, new FakeHistoryService(), inventory);
            using var widget = sensors.SubscribeWidget(_ => { });
            monitor.SetActive(true);
            await inventory.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await scheduler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            monitor.SetActive(false);
            await monitor.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Empty(monitor.Rows.Cast<object>());
            Assert.True(inventory.Cancelled);
            Assert.False(scheduler.Stopped);
            widget.Dispose();
            await sensors.CloseAsync();
            Assert.True(scheduler.Stopped);
        });
    }

    [Fact]
    public async Task Wpf_page_preserves_selected_row_and_exposes_filters_in_both_languages()
    {
        await WpfTestThread.Run(() =>
        {
            var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new DormantSensors()), new FakeHistoryService());
            var page = new WinCoreManager.Views.ProcessMonitorPage { DataContext = monitor };
            var grid = Assert.IsType<DataGrid>(page.FindName("Table"));
            var column = Assert.Single(grid.Columns.OfType<DataGridTemplateColumn>(), column => column.SortMemberPath == nameof(ProcessRow.Cpu));
            var cell = Assert.IsType<StackPanel>(column.CellTemplate.LoadContent());
            var bar = Assert.Single(cell.Children.OfType<ProgressBar>());
            var binding = Assert.IsType<Binding>(BindingOperations.GetBinding(bar, ProgressBar.ValueProperty));
            Assert.Equal(BindingMode.OneWay, binding.Mode);
            page.Measure(new System.Windows.Size(610, 345));
            page.Arrange(new System.Windows.Rect(0, 0, 610, 345));
            var first = Sample(14, 500);
            monitor.Apply(new(DateTimeOffset.UtcNow, 1, [first], true));
            var row = Assert.Single(monitor.Rows.Cast<ProcessRow>());
            monitor.Selected = row;
            monitor.Apply(new(DateTimeOffset.UtcNow, 2, [first with { Cpu = 23 }], true));
            BindingOperations.SetBinding(bar, ProgressBar.ValueProperty, new Binding
            {
                Path = binding.Path,
                Mode = binding.Mode,
                TargetNullValue = binding.TargetNullValue,
                Source = row
            });
            Assert.Equal(23d, bar.Value);
            Assert.Same(row, Assert.Single(monitor.Rows.Cast<ProcessRow>()));
            Assert.Same(row, monitor.Selected);
            monitor.Apply(new(DateTimeOffset.UtcNow, 3, [], true));
            Assert.True(row.Exited);
            monitor.Search = "nomatch";
            Assert.Empty(monitor.Rows.Cast<object>());
            WinCoreManager.Localization.LocalizationService.Current.Apply("en-US");
            Assert.Equal("Process Monitor", ProcessMonitorViewModel.L("Title"));
            Assert.Equal("Process Monitor", WinCoreManager.Localization.PresentationText.Translate(
                WinCoreManager.Localization.LocalizationService.Source("ProcessMonitor.Title"),
                WinCoreManager.Localization.LocalizationService.Current.Culture));
            return Task.CompletedTask;
        });
    }

    internal static ProcessSample Sample(int pid, long created, int parent = 0) =>
        new(new(pid, created), parent, $"fixture-{pid}.exe", null, 1, 2, 5, 512, 1024, 5, 4, 3, true, ProcessProtection.Candidate);

    private sealed class WaitingInventory : IProcessInventory
    {
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Cancelled { get; private set; }
        public ProcessFrame Read(CancellationToken token, bool includeWindows = true)
        {
            Started.TrySetResult();
            Cancelled = token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
            return new(DateTimeOffset.UtcNow, 0, [Sample(42, 42)], true);
        }
    }

    private sealed class DormantSensors : ISensorScheduler
    {
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Stopped { get; private set; }
        public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([EnumeratorCancellation] CancellationToken token)
        {
            Started.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { Stopped = true; }
            yield break;
        }
    }
}
