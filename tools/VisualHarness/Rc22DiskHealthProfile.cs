using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;

namespace VisualHarness;

// RC.22, Etapa 4: mesmo percurso no baseline da Etapa 3 e no candidato (só usa APIs presentes nos dois).
// Hardware real, somente leitura; nenhum modelo, serial ou volume é gravado.
internal static partial class Program
{
    private static readonly CountingDiskProbe DiskProbe = new();

    private sealed class CountingDiskProbe : IDiskHealthProbe
    {
        private readonly Lazy<WindowsSmart> smart = new(() => new WindowsSmart());
        private readonly HashSet<DiskHealthSample> acquired = new(ReferenceEqualityComparer.Instance);
        private int requests;
        private int uncached;

        public DiskHealthSample Read(uint number, string? privateSerial, uint? bus, bool mechanical)
        {
            var sample = smart.Value.Read(number, privateSerial, bus, mechanical);
            lock (acquired)
            {
                requests++;
                // O cache de WindowsSmart devolve a mesma instância; sem CollectedAt a leitura parou antes do cache.
                if (sample.CollectedAt is null) uncached++;
                else acquired.Add(sample);
            }
            return sample;
        }

        internal (int Requests, int Queries, int Uncached) Counts
        {
            get { lock (acquired) return (requests, acquired.Count, uncached); }
        }
    }

    private static async Task ProfileRc22DiskHealthAsync(MainViewModel main, string directory, string tag)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var disks = App.Services!.GetRequiredService<DiskHealthViewModel>();
        var process = Process.GetCurrentProcess();
        var latencies = new List<double>();
        void Navigate(object page) => main.NavItems.Single(item => ReferenceEquals(item.ViewModel, page)).IsSelected = true;

        async Task<double> Enter(object page)
        {
            var watch = Stopwatch.StartNew();
            Navigate(page);
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            return watch.Elapsed.TotalMilliseconds;
        }
        static async Task<double?> Until(Func<bool> ready)
        {
            var watch = Stopwatch.StartNew();
            while (!ready())
            {
                if (watch.Elapsed > TimeSpan.FromSeconds(20)) return null;
                await Task.Delay(20);
            }
            return watch.Elapsed.TotalMilliseconds;
        }

        await Settle(4000);
        var startup = DiskProbe.Counts;
        using var stop = new CancellationTokenSource();
        var pulse = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                var watch = Stopwatch.StartNew();
                try { dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input, stop.Token).Task.Wait(stop.Token); }
                catch (OperationCanceledException) { return; }
                latencies.Add(watch.Elapsed.TotalMilliseconds);
                Thread.Sleep(20);
            }
        });
        process.Refresh();
        var cpu = process.TotalProcessorTime;
        var allocated = GC.GetTotalAllocatedBytes(true);

        double sensorsEntry, maintenanceEntry, sensorsReturn, maintenanceReturn;
        double? sensorsData, diskData;
        sensorsEntry = await Enter(main.Sensors);
        using (main.Sensors.HoldMonitoring())
        {
            sensorsData = await Until(() => main.Sensors.Groups.Any(group => group.Id.StartsWith("disk/", StringComparison.Ordinal)));
            await Settle(5000);
        }
        maintenanceEntry = await Enter(main.Maintenance);
        diskData = await Until(() => disks.Disks.Count != 0);
        await Settle(4000);
        sensorsReturn = await Enter(main.Sensors);
        using (main.Sensors.HoldMonitoring()) await Settle(4000);
        maintenanceReturn = await Enter(main.Maintenance);
        await Settle(4000);

        stop.Cancel();
        await pulse;
        process.Refresh();
        var journeyCpu = (process.TotalProcessorTime - cpu).TotalMilliseconds;
        var journeyAllocated = GC.GetTotalAllocatedBytes(true) - allocated;
        var privateBytes = process.PrivateMemorySize64;
        var journey = DiskProbe.Counts;

        await Enter(main.History);
        await Settle(2000);
        process.Refresh();
        cpu = process.TotalProcessorTime;
        allocated = GC.GetTotalAllocatedBytes(true);
        var idle = DiskProbe.Counts;
        await Settle(10000);
        process.Refresh();
        var residual = DiskProbe.Counts;

        latencies.Sort();
        double Percentile(double value) => latencies[(int)Math.Ceiling(value * latencies.Count) - 1];
        var result = new
        {
            tag,
            disks = disks.Disks.Count,
            sensorsEntryMs = sensorsEntry,
            maintenanceEntryMs = maintenanceEntry,
            sensorsReturnMs = sensorsReturn,
            maintenanceReturnMs = maintenanceReturn,
            sensorsDiskDataMs = sensorsData,
            diskHealthDataMs = diskData,
            dispatcherSamples = latencies.Count,
            dispatcherP95Ms = Percentile(0.95),
            dispatcherP99Ms = Percentile(0.99),
            dispatcherMaxMs = latencies[^1],
            journeyCpuMs = journeyCpu,
            journeyAllocatedMb = journeyAllocated / 1048576d,
            privateMb = privateBytes / 1048576d,
            startupRequests = startup.Requests,
            startupQueries = startup.Queries,
            journeyRequests = journey.Requests - startup.Requests,
            journeyQueries = journey.Queries - startup.Queries,
            uncachedFailures = journey.Uncached,
            residualCpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds,
            residualAllocatedMb = (GC.GetTotalAllocatedBytes(true) - allocated) / 1048576d,
            residualRequests = residual.Requests - idle.Requests,
        };
        await File.WriteAllTextAsync(Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"{tag}.json")),
            JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
    }
}
