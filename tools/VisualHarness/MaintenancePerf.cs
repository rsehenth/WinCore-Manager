using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// Ensaio de carga de Manutenção: um processo de fixture emite saída no formato de SFC/DISM e o
// fluxo real do aplicativo (ProcessRunner → ViewModel → página) a consome. Nenhum reparo é executado.
internal static partial class Program
{
    // --maintenance-emit <linhasPorSegundo> <segundos>: processo filho do ensaio.
    private static int EmitMaintenanceOutput(int perSecond, int seconds)
    {
        using var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = false };
        var clock = Stopwatch.StartNew();
        var total = perSecond * seconds;
        for (var i = 0; i < total; i++)
        {
            var percent = i * 100 / total;
            // Barras transitórias (como DISM/SFC redesenham com CR) intercaladas com linhas permanentes.
            stdout.Write($"[=====                    {percent}.0%                          ]\r");
            stdout.Write($"Component store operation {i:D6}: verifying package Microsoft-Windows-Foundation-{i % 97}\r\n");
            if (i % Math.Max(1, perSecond / 20) != 0) continue;
            stdout.Flush();
            var due = TimeSpan.FromSeconds((double)i / perSecond);
            if (due > clock.Elapsed) Thread.Sleep(due - clock.Elapsed);
        }
        stdout.WriteLine("The operation completed successfully.");
        stdout.Flush();
        return 0;
    }

    private static MaintenanceViewModel? _perfViewModel;
    private static (int Rate, int Seconds, int Cbs) _perfLoad;

    private static void ConfigureMaintenancePerf(IServiceCollection services)
    {
        services.AddSingleton(sp => new MaintenanceService(sp.GetRequiredService<IHistoryService>())
        {
            ExecutorOverride = RunPerfFixtureAsync,
        });
        services.AddSingleton(sp => new MaintenanceViewModel(sp.GetRequiredService<MaintenanceService>(),
            new WindowsEventsViewModel(() => Task.FromResult(new WindowsEventsResult([], [], false)))));
    }

    private static async Task<ProcessRunResult> RunPerfFixtureAsync(string executable, string arguments, CancellationToken token)
    {
        var (rate, seconds, cbs) = _perfLoad;
        var type = typeof(MaintenanceViewModel);
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var output = type.GetMethod("OnToolOutput", hidden)!.CreateDelegate<Action<string>>(_perfViewModel!);
        var onCbs = type.GetMethod("OnCbsActivity", hidden)!.CreateDelegate<Action<CbsProgressMonitor.CbsActivity>>(_perfViewModel!);

        // Rajadas de CBS.log a cada 2 s, como o monitor real faz durante o SFC.
        using var cbsDone = CancellationTokenSource.CreateLinkedTokenSource(token);
        var cbsFeed = Task.Run(async () =>
        {
            var batches = Math.Max(1, seconds / 2);
            for (var batch = 0; batch < batches && cbs > 0; batch++)
            {
                for (var i = 0; i < cbs / batches; i++)
                    onCbs(new($"2026-12-23 10:00:00, Info                  CSI    {batch:x8} [SR] Verifying 100 components ({i})", false));
                try { await Task.Delay(2000, cbsDone.Token); }
                catch (OperationCanceledException) { return; }
            }
        });

        ProcessRunResult result;
        if (rate == 0)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(seconds), token); }
            catch (OperationCanceledException) { return new ProcessRunResult { Cancelled = true }; }
            result = new ProcessRunResult();
        }
        else
        {
            result = await ProcessRunner.RunObservedAsync(new ProcessStartInfo
            {
                FileName = Environment.ProcessPath!,
                Arguments = $"--maintenance-emit {rate} --seconds {seconds}",
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            }, output, output, token, terminateOnCancellation: true, observation: ProcessObservationPolicy.Maintenance);
        }
        await cbsFeed;
        // As linhas já chegaram ao vivo: devolver só o veredito evita que o serviço as repita.
        return new ProcessRunResult
        {
            ExitCode = result.ExitCode, Cancelled = result.Cancelled,
            Output = ["Windows Resource Protection did not find any integrity violations."],
        };
    }

    private static async Task RunMaintenancePerfAsync(MainWindow window, MainViewModel main, string directory, string tag)
    {
        var maintenance = main.Maintenance;
        _perfViewModel = maintenance;
        main.NavItems.Single(item => ReferenceEquals(item.ViewModel, maintenance)).IsSelected = true;
        await Settle(1500);
        var page = Descendants<MaintenancePage>(window).Single();
        maintenance.ConfirmHandler = _ => Task.FromResult(true);
        // Mesma condição do "antes", em que o Registro ficava visível por padrão.
        maintenance.IsLogExpanded = !Args.ContainsKey("log-collapsed");
        await Settle(300);

        var report = new StringBuilder();
        report.AppendLine("scenario;wall_s;cpu_s;ui_busy_ms;ui_max_block_ms;ui_blocks_over_50ms;alloc_MB;private_MB;handles;log_events;log_lines;visuals");

        async Task MeasureAsync(string name, Func<Task> run)
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            var process = Process.GetCurrentProcess();
            var events = 0;
            NotifyCollectionChangedEventHandler count = (_, _) => events++;
            maintenance.LogLines.CollectionChanged += count;

            var busy = new Stopwatch();
            var depth = 0;
            double max = 0;
            var blocks = 0;
            var hooks = Dispatcher.CurrentDispatcher.Hooks;
            DispatcherHookEventHandler started = (_, _) => { if (depth++ == 0) busy.Start(); };
            DispatcherHookEventHandler ended = (_, _) => { if (--depth <= 0) { busy.Stop(); depth = 0; } };
            hooks.OperationStarted += started;
            hooks.OperationCompleted += ended;

            // Batimento na prioridade de entrada: o atraso mede quanto um clique esperaria.
            using var stop = new CancellationTokenSource();
            var dispatcher = Dispatcher.CurrentDispatcher;
            var heartbeat = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    var sent = Stopwatch.GetTimestamp();
                    try { await dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input, stop.Token); }
                    catch (OperationCanceledException) { break; }
                    var delay = Stopwatch.GetElapsedTime(sent).TotalMilliseconds;
                    max = Math.Max(max, delay);
                    if (delay > 50) blocks++;
                    await Task.Delay(30);
                }
            });

            var cpu = process.TotalProcessorTime;
            var allocated = GC.GetTotalAllocatedBytes(precise: true);
            var wall = Stopwatch.StartNew();
            await run();
            await Settle(400);
            wall.Stop();
            process.Refresh();
            var cpuUsed = (process.TotalProcessorTime - cpu).TotalSeconds;
            var allocatedMb = (GC.GetTotalAllocatedBytes(precise: true) - allocated) / 1048576d;
            stop.Cancel();
            await heartbeat;
            hooks.OperationStarted -= started;
            hooks.OperationCompleted -= ended;
            maintenance.LogLines.CollectionChanged -= count;
            report.AppendLine(FormattableString.Invariant(
                $"{name};{wall.Elapsed.TotalSeconds:F1};{cpuUsed:F2};{busy.Elapsed.TotalMilliseconds:F0};{max:F0};{blocks};{allocatedMb:F1};{process.PrivateMemorySize64 / 1048576d:F0};{process.HandleCount};{events};{maintenance.LogLines.Count};{Descendants<System.Windows.DependencyObject>(page).Count()}"));
            File.WriteAllText(Path.Combine(directory, $"{tag}-perf.csv"), report.ToString());
        }

        async Task RunToolAsync(string key, int rate, int seconds, int cbs)
        {
            _perfLoad = (rate, seconds, cbs);
            // A página reinstala o diálogo real a cada Loaded (navegação): o ensaio confirma sozinho.
            maintenance.ConfirmHandler = _ => Task.FromResult(true);
            await maintenance.RunToolCommand.ExecuteAsync(maintenance.Tools.Single(tool => tool.Key == key));
        }

        await MeasureAsync("idle", () => Task.Delay(10_000));
        await MeasureAsync("silent_sfc", () => RunToolAsync("sfc_scannow", 0, 10, 0));
        await MeasureAsync("sfc_cbs_1500", () => RunToolAsync("sfc_scannow", 2, 20, 1500));
        await MeasureAsync("intense_6000", () => RunToolAsync("dism_restorehealth", 400, 15, 0));
        await MeasureAsync("quick", () => RunToolAsync("dism_checkhealth", 100, 1, 0));
        await MeasureAsync("intense_navigating", async () =>
        {
            var run = RunToolAsync("sfc_scannow", 200, 10, 600);
            var others = main.NavItems.Where(item => !ReferenceEquals(item.ViewModel, maintenance)).Take(2).ToArray();
            var home = main.NavItems.Single(item => ReferenceEquals(item.ViewModel, maintenance));
            foreach (var target in new[] { others[0], home, others[1], home })
            {
                await Task.Delay(2000);
                target.IsSelected = true;
            }
            await run;
        });
        page = Descendants<MaintenancePage>(window).Single();
        await MeasureAsync("cancelled", async () =>
        {
            var run = RunToolAsync("sfc_verifyonly", 200, 30, 0);
            await Task.Delay(2000);
            await maintenance.CancelCommand.ExecuteAsync(null);
            await run;
        });
        await MeasureAsync("idle_after", () => Task.Delay(10_000));
    }
}
