using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using WinCoreManager;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.ViewModels;

namespace VisualHarness;

internal static partial class Program
{
    private sealed record Phase(double Set, double Layout, double Idle, int Gen0, int Gen1, int Gen2, long AllocatedKiB);

    /// <summary>
    /// Profile of the Process Monitor page with synthetic inventories. Uses only members present in both the RC.22 Etapa 12
    /// baseline and the Etapa 13 candidate, so the same harness measures both builds. Main cycles keep the Etapa 12 method
    /// (property change + one yield to ApplicationIdle); the phase cycles split set / layout / idle and record GC and allocation.
    /// </summary>
    private static async Task ProfileProcessMonitorAsync(MainWindow window, MainViewModel vm, string directory, string tag, int count)
    {
        var model = vm.ProcessMonitor;
        var samples = FixtureProcessRows(count);
        string? diverseTemp = null;
        try
        {
        if (Args.ContainsKey("profile-diverse-icons"))
        {
            var distinct = int.Parse(Args.GetValueOrDefault("distinct-exes", "240"));
            var sourceExe = Path.Combine(AppContext.BaseDirectory, "WinCoreManager.exe");
            diverseTemp = Directory.CreateTempSubdirectory("wincore-diverse-icons-").FullName;
            var copies = new string[distinct];
            for (var d = 0; d < distinct; d++)
            {
                var target = Path.Combine(diverseTemp, $"exe_{d:D3}.exe");
                File.Copy(sourceExe, target);
                copies[d] = target;
            }
            samples = samples.Select((sample, idx) => sample with { Executable = $"exe_{idx % distinct:D3}.exe", Path = copies[idx % distinct] }).ToArray();
        }
        else if (Args.ContainsKey("profile-icons"))
            samples = samples.Select(sample => sample with { Path = Path.Combine(AppContext.BaseDirectory, "WinCoreManager.exe") }).ToArray();
        var cycles = int.Parse(Args.GetValueOrDefault("cycles", "30"));
        var phaseCycles = int.Parse(Args.GetValueOrDefault("phase-cycles", "12"));
        var restSeconds = int.Parse(Args.GetValueOrDefault("rest", "10"));
        using var process = Process.GetCurrentProcess();
        var measurements = new List<object>();
        var queue = new List<double>();
        var allocated = GC.GetTotalAllocatedBytes();
        var cpu = process.TotalProcessorTime;
        var before = Memory(0);

        void Navigate(ViewModelBase target) => vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, target)).IsSelected = true;

        for (var i = 1; i <= cycles; i++)
        {
            var entry = await Timed(() => Navigate(model));
            var first = await Timed(() => model.Apply(new(DateTimeOffset.UtcNow, i, samples, true)));
            var g0 = GC.CollectionCount(0);
            var g2 = GC.CollectionCount(2);
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var iconStart = Stopwatch.GetTimestamp();
            var tab = await Timed(() => model.Tab = 1);
            double? iconsMs = null;
            if (Args.ContainsKey("profile-icons") || Args.ContainsKey("profile-diverse-icons"))
            {
                await model.WaitForIconsAsync().WaitAsync(TimeSpan.FromSeconds(30));
                iconsMs = Stopwatch.GetElapsedTime(iconStart).TotalMilliseconds;
                if (model.CurrentRows.Count(row => row.Icon is not null) != count)
                    throw new InvalidOperationException("Process icons did not finish loading.");
            }
            var tabAllocKiB = (GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024;
            var tabGen0 = GC.CollectionCount(0) - g0;
            var tabGen2 = GC.CollectionCount(2) - g2;
            var realized = CountRows(window);
            var search = await Timed(() => model.Search = "Studio");
            var sort = await Timed(() =>
            {
                model.Rows.SortDescriptions.Clear();
                model.Rows.SortDescriptions.Add(new(nameof(ProcessRow.Cpu), System.ComponentModel.ListSortDirection.Descending));
            });
            var tree = await Timed(() =>
            {
                model.ExpandedNodes.Add(samples[0].Id);
                model.Layout = 2;
            });
            var details = await Timed(() => model.Selected = model.CurrentRows.First());
            var exit = await Timed(() => Navigate(vm.Settings));
            measurements.Add(new { i, entry, first, tab, iconsMs, tabAllocKiB, tabGen0, tabGen2, realized, search, sort, tree, details, exit, memory = Memory(i) });
            model.Search = "";
            model.Layout = 0;
            model.Tab = 0;
            model.Selected = null;
        }

        // Phase cycles: where does the first open of the Processes tab spend its time?
        var phases = new List<object>();
        for (var i = 1; i <= phaseCycles; i++)
        {
            Navigate(model);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            model.Apply(new(DateTimeOffset.UtcNow, 1000 + i, samples, true));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var open = await Step(() => model.Tab = 1);
            var warm = await Step(() => { model.Tab = 0; });
            var reopen = await Step(() => model.Tab = 1);
            var group = await Step(() => model.Layout = 1);
            var flat = await Step(() => model.Layout = 0);
            var recommendations = await Step(() => model.Tab = 2);
            var history = await Step(() => model.Tab = 3);
            var overview = await Step(() => model.Tab = 0);
            var leave = await Step(() => Navigate(vm.Settings));
            phases.Add(new { i, open, warm, reopen, group, flat, recommendations, history, overview, leave });
            model.Tab = 0;
        }

        // Diagnostic experiments (opt-in): which part of the first open of the Processes tab is the fixed cost?
        var experiments = new List<object>();
        if (Args.ContainsKey("experiments"))
        {
            foreach (var (name, hidden, search) in new (string, int[], string)[]
            {
                ("allColumns", [], ""), ("hiddenCpuBar", [3], ""), ("nameAndPidOnly", [1, 3, 4, 5, 6, 7, 8], ""),
                ("emptyList", [], "zzzz-no-match")
            })
            {
                var runs = new List<Phase>();
                for (var i = 1; i <= 10; i++)
                {
                    model.HiddenColumns.Clear();
                    foreach (var column in hidden) model.HiddenColumns.Add(column);
                    model.Search = search;
                    Navigate(model);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    model.Apply(new(DateTimeOffset.UtcNow, 2000 + i, samples, true));
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    runs.Add(await Step(() => model.Tab = 1));
                    model.Tab = 0;
                    Navigate(vm.Settings);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                }
                model.HiddenColumns.Clear();
                model.Search = "";
                experiments.Add(new { name, layoutMs = Median(runs.Select(x => x.Layout)), setMs = Median(runs.Select(x => x.Set)),
                    idleMs = Median(runs.Select(x => x.Idle)), allocKiB = Median(runs.Select(x => (double)x.AllocatedKiB)) });
            }
        }

        // Opt-in: which types does the first open of the Processes tab allocate? Uses the runtime's own allocation ticks
        // (one event per ~100 KiB), so it needs no external profiler and does not change what the page does.
        object? allocationTop = null;
        if (Args.ContainsKey("alloc-trace"))
        {
            using var listener = new AllocationListener();
            for (var i = 1; i <= 8; i++)
            {
                Navigate(model);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                model.Apply(new(DateTimeOffset.UtcNow, 3000 + i, samples, true));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                listener.Enabled = true;
                await Step(() => model.Tab = 1);
                listener.Enabled = false;
                model.Tab = 0;
                Navigate(vm.Settings);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            }
            allocationTop = listener.Totals.OrderByDescending(pair => pair.Value).Take(25).Select(pair => new { type = pair.Key, kib = pair.Value / 8 / 1024 });
        }

        var real = new WindowsProcessInventory();
        var readOnly = new List<object>();
        ProcessFrame? previous = null;
        for (var i = 0; i < 5; i++)
        {
            var watch = Stopwatch.StartNew();
            var snapshot = await Task.Run(() => real.Read(CancellationToken.None).WithRates(previous, Environment.ProcessorCount));
            previous = snapshot;
            readOnly.Add(new { ms = watch.Elapsed.TotalMilliseconds, count = snapshot.Samples.Count, snapshot.Complete,
                cpu = snapshot.Samples.Count(p => p.Cpu is not null), memory = snapshot.Samples.Count(p => p.WorkingSet is not null) });
            await Task.Delay(1500);
        }

        // Stabilised rest, still without forcing a collection: does memory settle once the page is left?
        var cpuAfter = process.TotalProcessorTime;
        var rest = new List<object>();
        for (var i = 1; i <= restSeconds; i++)
        {
            await Task.Delay(1000);
            rest.Add(Memory(cycles + i));
        }
        process.Refresh();
        var restCpu = (process.TotalProcessorTime - cpuAfter).TotalMilliseconds;
        var main = Memory(cycles + 1);

        // Diagnostic only (never part of the main measurement): what is still reachable once a full collection has run.
        var forced = new { managedAfterForcedCollect = GC.GetTotalMemory(true), note = "diagnostic: forced GC" };
        File.WriteAllText(Path.Combine(directory, tag + "-profile.json"), JsonSerializer.Serialize(new
        {
            count, cycles, before, measurements, phases, experiments, allocationTop, readOnly, rest, after = main, forced,
            allocated = GC.GetTotalAllocatedBytes() - allocated,
            cpuMs = (cpuAfter - cpu).TotalMilliseconds, idleCpuMs = restCpu,
            dispatcher = new { p50 = Percentile(.5), p95 = Percentile(.95), p99 = Percentile(.99), max = queue.Max() }
        }, new JsonSerializerOptions { WriteIndented = true }));

        object Memory(int cycle)
        {
            process.Refresh();
            return new { cycle, workingSet = process.WorkingSet64, privateBytes = process.PrivateMemorySize64, handles = process.HandleCount,
                threads = process.Threads.Count, managed = GC.GetTotalMemory(false), gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1),
                gen2 = GC.CollectionCount(2), heap = GC.GetGCMemoryInfo().HeapSizeBytes };
        }

        static double Median(IEnumerable<double> values) => values.Order().ElementAt(values.Count() / 2);

        double Percentile(double quantile) => queue.Order().ElementAt((int)Math.Ceiling(queue.Count * quantile) - 1);

        async Task<double> Timed(Action action)
        {
            var stopwatch = Stopwatch.StartNew();
            action();
            var queued = Stopwatch.StartNew();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            queue.Add(queued.Elapsed.TotalMilliseconds);
            return stopwatch.Elapsed.TotalMilliseconds;
        }

        async Task<Phase> Step(Action action)
        {
            var (a0, a1, a2) = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            action();
            var set = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            window.UpdateLayout();
            var layout = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var idle = watch.Elapsed.TotalMilliseconds;
            return new(set, layout, idle, GC.CollectionCount(0) - a0, GC.CollectionCount(1) - a1, GC.CollectionCount(2) - a2,
                (GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024);
        }
        }
        finally
        {
            if (diverseTemp is not null)
            {
                try { if (Directory.Exists(diverseTemp)) Directory.Delete(diverseTemp, recursive: true); }
                catch { }
            }
        }
    }

    private sealed class AllocationListener : EventListener
    {
        private EventSource? _runtime;
        private bool _enabled;
        internal Dictionary<string, long> Totals { get; } = [];

        internal bool Enabled
        {
            get => _enabled;
            set => _enabled = value;
        }

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name != "Microsoft-Windows-DotNETRuntime") return;
            _runtime = source;
            EnableEvents(source, EventLevel.Verbose, (EventKeywords)0x1);
        }

        protected override void OnEventWritten(EventWrittenEventArgs data)
        {
            if (!_enabled || data.EventName?.StartsWith("GCAllocationTick", StringComparison.Ordinal) != true || data.Payload is null) return;
            var names = data.PayloadNames;
            var type = names is null ? null : data.Payload[names.IndexOf("TypeName")] as string;
            var amount = names is null ? 0 : Convert.ToInt64(data.Payload[names.IndexOf("AllocationAmount64")], System.Globalization.CultureInfo.InvariantCulture);
            lock (Totals) Totals[type ?? "?"] = Totals.GetValueOrDefault(type ?? "?") + amount;
        }
    }
}
