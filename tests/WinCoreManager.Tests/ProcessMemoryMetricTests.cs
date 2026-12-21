using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed class ProcessMemoryMetricTests
{
    private sealed class DormantSensors : ISensorScheduler
    {
        public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([EnumeratorCancellation] CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            yield break;
        }
    }

    private static ProcessMonitorViewModel CreateMonitor() =>
        new(new SensorPanelViewModel(new DormantSensors()), new FakeHistoryService());

    [Fact]
    public void ResolveMemory_prefers_EX2_and_returns_private_working_set_total_working_set_and_commit()
    {
        var fallbackCalls = 0;
        var reading = ProcessNative.ResolveMemory(
            TryReadMemoryEx2: (out ProcessNative.MemoryCountersEx2 ex2, out int error) =>
            {
                ex2 = new ProcessNative.MemoryCountersEx2
                {
                    Size = ProcessNative.MemoryEx2Size,
                    WorkingSet = (nuint)(800UL << 20),
                    PrivateWorkingSet = (nuint)(225UL << 20),
                    PrivateUsage = (nuint)(310UL << 20)
                };
                error = 0;
                return true;
            },
            TryReadMemoryEx: (out ProcessNative.MemoryCounters ex) => { ex = default; return false; },
            pid: 42,
            created: 123456789,
            fallbackPrivateWorkingSets: () => { fallbackCalls++; return null; });

        Assert.Equal(225UL << 20, reading.PrivateWorkingSet);
        Assert.Equal(800UL << 20, reading.WorkingSet);
        Assert.Equal(310UL << 20, reading.PrivateBytes);
        Assert.Equal(0, fallbackCalls);
    }

    [Theory]
    [InlineData(ProcessNative.ErrorBadLength)]
    [InlineData(ProcessNative.ErrorInvalidParameter)]
    public void ResolveMemory_falls_back_on_unsupported_EX2_and_matches_by_pid_and_creation_time(int win32Error)
    {
        var fallback = new Dictionary<ProcessIdentity, ulong>
        {
            [new(42, 1000)] = 180UL << 20
        };

        var matched = ProcessNative.ResolveMemory(
            TryReadMemoryEx2: (out ProcessNative.MemoryCountersEx2 ex2, out int error) => { ex2 = default; error = win32Error; return false; },
            TryReadMemoryEx: (out ProcessNative.MemoryCounters ex) =>
            {
                ex = new ProcessNative.MemoryCounters { WorkingSet = (nuint)(600UL << 20), PrivateUsage = (nuint)(240UL << 20) };
                return true;
            },
            pid: 42,
            created: 1000,
            fallbackPrivateWorkingSets: () => fallback);

        Assert.Equal(180UL << 20, matched.PrivateWorkingSet);
        Assert.Equal(600UL << 20, matched.WorkingSet);
        Assert.Equal(240UL << 20, matched.PrivateBytes);

        // PID reuse (different creation time) must NOT attach another process's Private Working Set or fall back to WorkingSet.
        var reusedPid = ProcessNative.ResolveMemory(
            TryReadMemoryEx2: (out ProcessNative.MemoryCountersEx2 ex2, out int error) => { ex2 = default; error = win32Error; return false; },
            TryReadMemoryEx: (out ProcessNative.MemoryCounters ex) =>
            {
                ex = new ProcessNative.MemoryCounters { WorkingSet = (nuint)(600UL << 20), PrivateUsage = (nuint)(240UL << 20) };
                return true;
            },
            pid: 42,
            created: 2000,
            fallbackPrivateWorkingSets: () => fallback);

        Assert.Null(reusedPid.PrivateWorkingSet);
        Assert.Equal(600UL << 20, reusedPid.WorkingSet);
        Assert.Equal(240UL << 20, reusedPid.PrivateBytes);
    }

    [Fact]
    public void ResolveMemory_returns_null_when_access_denied_or_process_exited()
    {
        var reading = ProcessNative.ResolveMemory(
            TryReadMemoryEx2: (out ProcessNative.MemoryCountersEx2 ex2, out int error) => { ex2 = default; error = 5; return false; },
            TryReadMemoryEx: (out ProcessNative.MemoryCounters ex) =>
            {
                ex = new ProcessNative.MemoryCounters { WorkingSet = (nuint)(500UL << 20), PrivateUsage = (nuint)(200UL << 20) };
                return true;
            },
            pid: 42,
            created: 1000,
            fallbackPrivateWorkingSets: () => new Dictionary<ProcessIdentity, ulong> { [new(42, 1000)] = 100UL << 20 });

        Assert.Null(reading.PrivateWorkingSet);
        Assert.Null(reading.WorkingSet);
        Assert.Null(reading.PrivateBytes);
    }

    [Fact]
    public void Live_inventory_reads_private_working_set_for_current_process_and_stays_within_total_working_set()
    {
        var inventory = new WindowsProcessInventory();
        var frame = inventory.Read(CancellationToken.None, includeWindows: false);
        Assert.True(frame.Complete);

        var self = Assert.Single(frame.Samples, sample => sample.Id.Pid == Environment.ProcessId);
        Assert.True(self.Id.Verified);
        Assert.True(self.PrivateWorkingSet is > 0);
        Assert.True(self.WorkingSet is > 0);
        Assert.True(self.PrivateBytes is > 0);
        Assert.True(self.PrivateWorkingSet <= self.WorkingSet);

        // Restricted/inaccessible processes must never fabricate 0 as a memory reading.
        foreach (var restricted in frame.Samples.Where(sample => !sample.Id.Verified))
        {
            Assert.Null(restricted.PrivateWorkingSet);
            Assert.Null(restricted.WorkingSet);
            Assert.Null(restricted.PrivateBytes);
        }
    }

    [Fact]
    public Task Primary_metric_uses_private_working_set_preserves_total_working_set_in_details_and_never_substitutes_unavailable() =>
        WpfTestThread.Run(async () =>
        {
            var monitor = CreateMonitor();
            try
            {
                var now = DateTimeOffset.UtcNow;
                var profile = ProcessKnowledge.Find("chrome.exe")!;
                var browser = ProcessMonitorTests.Sample(101, 1000) with
                {
                    Executable = "chrome.exe",
                    Path = profile.Locations[0],
                    WorkingSet = 900UL << 20,
                    PrivateWorkingSet = 300UL << 20,
                    PrivateBytes = 420UL << 20
                };
                var sharedHeavy = ProcessMonitorTests.Sample(102, 1001) with
                {
                    Executable = "shared.exe",
                    Path = @"C:\Lab\shared.exe",
                    WorkingSet = 1500UL << 20,
                    PrivateWorkingSet = 150UL << 20,
                    PrivateBytes = 200UL << 20
                };
                var inaccessible = ProcessMonitorTests.Sample(103, 0) with
                {
                    Executable = "restricted.exe",
                    Protection = ProcessProtection.Restricted,
                    WorkingSet = null,
                    PrivateWorkingSet = null,
                    PrivateBytes = null
                };
                var partialUnavailable = ProcessMonitorTests.Sample(104, 1004) with
                {
                    Executable = "legacy.exe",
                    WorkingSet = 500UL << 20,
                    PrivateWorkingSet = null,
                    PrivateBytes = 250UL << 20
                };

                monitor.ApplySensor(new(now, [], []) { Memory = new(new MemorySample(16UL << 30, 1UL << 30, 94), now) });
                monitor.Apply(new(now, 1, [browser, sharedHeavy, inaccessible, partialUnavailable], true));

                var byPid = monitor.CurrentRows.ToDictionary(row => row.Pid);

                // Table default sort ranks by PrivateWorkingSet (browser 300 MiB > sharedHeavy 150 MiB), not total WorkingSet.
                var ordered = monitor.Rows.Cast<ProcessRow>().Select(row => row.Pid).ToArray();
                Assert.Equal(101, ordered[0]);
                Assert.Equal(102, ordered[1]);

                // Unavailable PrivateWorkingSet must show Unavailable (never 0, never WorkingSet).
                Assert.Null(byPid[103].Ram);
                Assert.Equal(ProcessMonitorViewModel.L("Unavailable"), byPid[103].RamText);
                Assert.Null(byPid[104].Ram);
                Assert.Equal(ProcessMonitorViewModel.L("Unavailable"), byPid[104].RamText);
                Assert.Equal(ProcessMonitorViewModel.Bytes(500UL << 20), byPid[104].WorkingSetText);

                // Highlight leader uses PrivateWorkingSet (browser) rather than sharedHeavy.
                var memHighlight = Assert.Single(monitor.Highlights, h => h.Label == ProcessMonitorViewModel.L("ProcessMemory"));
                Assert.Equal(101, memHighlight.Row?.Pid);
                Assert.Equal(ProcessMonitorViewModel.Bytes(300UL << 20), memHighlight.Amount);

                // Browser recommendation cites the primary Memory metric (PrivateWorkingSet).
                var browserRow = byPid[101];
                browserRow.File = new FileMetadata("Google Chrome", profile.Company, profile.Publisher, SignatureState.Verified, null);
                monitor.Tab = 2;
                monitor.Apply(new(now.AddSeconds(1), 2, [browser, sharedHeavy, inaccessible, partialUnavailable], true));
                var browserRec = Assert.Single(monitor.Recommendations, rec => rec.Row?.Pid == 101);
                Assert.Contains(ProcessMonitorViewModel.L("ProcessMemory"), browserRec.Observed);
                Assert.Contains(browserRow.RamText, browserRec.Observed);

                // Details and Advanced technical details preserve all three metrics distinctly.
                monitor.Tab = 1;
                monitor.Selected = browserRow;
                Assert.Contains($"{ProcessMonitorViewModel.L("ProcessMemory")}: {browserRow.RamText}", monitor.Details);
                Assert.Contains($"{ProcessMonitorViewModel.L("WorkingSet")}: {browserRow.WorkingSetText}", monitor.Details);
                Assert.Contains($"{ProcessMonitorViewModel.L("Private")}: {ProcessMonitorViewModel.Bytes(420UL << 20)}", monitor.Details);
                Assert.Contains(monitor.Advanced, field => field.Label == ProcessMonitorViewModel.L("WorkingSet") && field.Value == browserRow.WorkingSetText);
                Assert.Contains(monitor.Advanced, field => field.Label == ProcessMonitorViewModel.L("Private") && field.Value == ProcessMonitorViewModel.Bytes(420UL << 20));

                // A process Windows refuses to inspect reports the denial, not a check that never ends.
                monitor.Selected = byPid[103];
                Assert.Equal(ProcessMonitorViewModel.L("Outcome.AccessDenied"), monitor.TerminateActionHelp);
                Assert.Equal(ProcessMonitorViewModel.L("Outcome.AccessDenied"), monitor.CloseActionHelp);
                Assert.False(monitor.MayAct);
            }
            finally { await monitor.CloseAsync(); }
        });

    [Fact]
    public Task Group_summary_sums_private_working_set_and_reports_unavailable_if_any_member_lacks_it() =>
        WpfTestThread.Run(async () =>
        {
            var monitor = CreateMonitor();
            try
            {
                var now = DateTimeOffset.UtcNow;
                var parent = ProcessMonitorTests.Sample(200, 1000) with
                {
                    Executable = "app.exe", Path = @"C:\Lab\app.exe", Session = 1, Owner = "S-1-5-21-1",
                    WorkingSet = 400UL << 20, PrivateWorkingSet = 100UL << 20, Cpu = 5
                };
                var child = ProcessMonitorTests.Sample(201, 1001, 200) with
                {
                    Executable = "app.exe", Path = @"C:\Lab\app.exe", Session = 1, Owner = "S-1-5-21-1",
                    WorkingSet = 300UL << 20, PrivateWorkingSet = 150UL << 20, Cpu = 7
                };
                monitor.Layout = 1;
                monitor.Apply(new(now, 1, [parent, child], true));
                var summary = Assert.Single(monitor.GroupSummaries).Value;
                Assert.Contains(ProcessMonitorViewModel.L("ProcessMemory"), summary);
                Assert.Contains(ProcessMonitorViewModel.Bytes(250UL << 20), summary);

                // Missing PrivateWorkingSet on one child must mark the group memory Unavailable instead of partial sum.
                monitor.Apply(new(now.AddSeconds(1), 2, [parent, child with { PrivateWorkingSet = null }], true));
                var incompleteSummary = Assert.Single(monitor.GroupSummaries).Value;
                Assert.Contains(ProcessMonitorViewModel.L("Unavailable"), incompleteSummary);
            }
            finally { await monitor.CloseAsync(); }
        });

    [Theory]
    [InlineData("pt-BR", "Memória", "Working Set total (RAM)")]
    [InlineData("en-US", "Memory", "Total Working Set (RAM)")]
    [InlineData("es-ES", "Memoria", "Conjunto de trabajo total (RAM)")]
    public Task Localization_and_column_header_match_in_all_three_languages(string language, string primaryHeader, string totalWorkingSetLabel) =>
        WpfTestThread.Run(async () =>
        {
            var previous = LocalizationService.Current.Culture.Name;
            try
            {
                LocalizationService.Current.Apply(language);
                var monitor = CreateMonitor();
                var page = new ProcessMonitorPage { DataContext = monitor };
                var grid = Assert.IsType<DataGrid>(page.FindName("Table"));
                var ramColumn = Assert.Single(grid.Columns, column => column.SortMemberPath == nameof(ProcessRow.Ram));
                Assert.Equal(primaryHeader, ramColumn.Header);
                Assert.Equal(primaryHeader, ProcessMonitorViewModel.L("ProcessMemory"));
                Assert.Equal(totalWorkingSetLabel, ProcessMonitorViewModel.L("WorkingSet"));
                Assert.False(string.IsNullOrWhiteSpace(ProcessMonitorViewModel.L("Tip.ProcessMemory")));
                Assert.False(string.IsNullOrWhiteSpace(ProcessMonitorViewModel.L("Highlight.Explain.ProcessMemory")));
                await monitor.CloseAsync();
            }
            finally { LocalizationService.Current.Apply(previous); }
        });
}
