using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text.Json;
using System.Windows;
using WinCoreManager;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// --bench-real 1 [--runs 3] [--cooldown 180] [--tag execucao] [--size 1024]
// Coleta empírica: executa o benchmark REAL completo do WinCore (processador, memória, disco e gráficos) pelo motor do
// produto, uma execução por iteração, na pasta de dados isolada do harness. Porte térmico contínuo (CPU via LibreHardware
// Monitor/PawnIO elevado, GPU via NVML e NVMe via armazenamento do Windows) com cancelamento imediato da execução em
// andamento ao atingir um limite ou perder uma leitura que já existia. Sem rede, sem estresse e sem alterar configurações
// do Windows. A temperatura da CPU é porte de início: sem leitura confiável, nenhum benchmark inicia e a sonda grava o
// motivo em <tag>-precheck.json.
internal static partial class Program
{
    private const double CpuAbortCelsius = 95, GpuAbortCelsius = 85, NvmeAbortCelsius = 75;

    private static async Task RunRealBenchmark(MainWindow window, MainViewModel vm, string outDir)
    {
        var runs = int.Parse(Args.GetValueOrDefault("runs", "3"));
        var cooldown = int.Parse(Args.GetValueOrDefault("cooldown", "180"));
        var sizeMb = int.Parse(Args.GetValueOrDefault("size", "1024"));
        var tag = Args.GetValueOrDefault("tag", "execucao");
        var kind = Enum.TryParse<BenchmarkKind>(Args.GetValueOrDefault("kind", "Full"), true, out var parsed) ? parsed : BenchmarkKind.Full;
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new InvalidOperationException("A coleta exige elevação (temperatura da CPU via PawnIO). Relance elevado.");

        var settings = App.Services.GetService(typeof(ISettingsService)) as ISettingsService
            ?? throw new InvalidOperationException("SettingsService não registrado");
        var historyPath = Path.Combine(settings.DataDirectory, "benchmarks.json");
        var bench = vm.Benchmark ?? throw new InvalidOperationException("Benchmark não registrado");

        // a sessão de sensores começa no Painel e fica presa durante toda a coleta (inclusive resfriamentos)
        vm.OpenSensors();
        await Settle(2500);
        using var hold = bench.Telemetry?.Hold() ?? throw new InvalidOperationException("Telemetria indisponível");
        using var monitor = new ThermalMonitor(bench, outDir);

        var gate = await WaitCpuGpu(bench, monitor, TimeSpan.FromSeconds(40));
        if (gate is not null)
        {
            File.WriteAllText(Path.Combine(outDir, $"{tag}-precheck.json"),
                JsonSerializer.Serialize(new { elevado = true, porte = gate, estado = monitor.Snapshot("repouso") }, JsonOpts));
            return; // porte respeitado: nenhum benchmark inicia
        }

        var page = vm.NavItems.Single(item => item.ViewModel is BenchmarkViewModel);
        // o teste gráfico para sem quadros quando a janela fica totalmente coberta (oclusão nativa do WebView2):
        // durante a coleta a janela fica em primeiro plano e não pode ser coberta nem minimizada
        window.WindowState = WindowState.Normal;
        window.Topmost = true;
        window.Activate();
        vm.NavItems[0].IsSelected = true;
        await Settle(300);
        page.IsSelected = true;
        await Settle(900);
        if (bench.LoadCommand.ExecutionTask is { } load) await load;
        bench.SelectedDrive = bench.Drives.FirstOrDefault(d => d.System) ?? bench.Drives.FirstOrDefault()
            ?? throw new InvalidOperationException("Nenhum volume fixo disponível");
        monitor.TargetDisk(bench.SelectedDrive!.Letter);
        bench.SelectedSize = bench.SizeOptions.FirstOrDefault(o => o.Value == sizeMb)
            ?? throw new InvalidOperationException("Tamanho de disco indisponível: " + sizeMb);

        var summary = new List<object>();
        for (var i = 1; i <= runs; i++)
        {
            window.WindowState = WindowState.Normal;
            window.Activate();
            monitor.ResetLoss();
            var before = monitor.Snapshot("início da execução " + i);
            await bench.Run(kind);
            var run = new BenchmarkHistory(historyPath).Load().FirstOrDefault()
                ?? throw new InvalidOperationException("A execução não foi registrada no histórico");
            if (run.Outcome != BenchmarkOutcome.Completed)
                throw new InvalidOperationException(
                    $"Execução {i} terminou como {run.Outcome} (run.Error={run.Error}; vm.Error={bench.Error})");
            if (kind == BenchmarkKind.Full && (run.Cpu is null || run.Memory is null || run.Disk is null || run.Gpu is null))
                throw new InvalidOperationException($"Execução {i} incompleta (componente ausente)");
            if (kind == BenchmarkKind.Cpu && run.Cpu is null)
                throw new InvalidOperationException($"Execução {i} sem medida de processador");
            if (run.Gpu?.Software == true)
                throw new InvalidOperationException("Renderização por software: medida de gráficos inválida");
            File.WriteAllText(Path.Combine(outDir, $"{tag}-{i}.json"), BenchmarkHistory.ExportJson([run]));
            var after = monitor.Snapshot("fim da execução " + i);
            summary.Add(new { run = i, outcome = run.Outcome.ToString(), seconds = run.Seconds, score = run.Score,
                provisional = run.Provisional, antes = before, depois = after });
            monitor.Write(Path.Combine(outDir, $"{tag}-termico.json"));
            if (i < runs) await CoolDown(monitor, cooldown, i);
        }
        File.WriteAllText(Path.Combine(outDir, $"{tag}-resumo.json"), JsonSerializer.Serialize(summary, JsonOpts));
    }

    /// <summary>Espera leituras frescas de CPU e GPU. Retorna o motivo da indisponibilidade ou null quando liberado.</summary>
    private static async Task<string?> WaitCpuGpu(BenchmarkViewModel bench, ThermalMonitor monitor, TimeSpan limit)
    {
        var clock = Stopwatch.StartNew();
        var reason = "sem leitura de CPU e GPU";
        while (clock.Elapsed < limit)
        {
            var sample = bench.Telemetry?.Latest;
            var missing = (sample?.CpuTemp is null, sample?.GpuTemp is null) switch
            {
                (true, true) => "sem leitura de CPU e GPU", (true, false) => "sem leitura de CPU",
                (false, true) => "sem leitura de GPU", _ => null,
            };
            if (missing is null)
            {
                monitor.Start();
                return null;
            }
            reason = missing;
            await Settle(1000);
        }
        return reason + " após " + (int)limit.TotalSeconds + " s (porte térmico)";
    }

    /// <summary>Resfriamento entre execuções: mínimo de 90 s e, depois, CPU ≤ 55 °C (a fase multi-thread opera no limite
    /// térmico desta máquina) e GPU ≤ repouso + 2 °C por três amostras seguidas, com teto do limite informado.</summary>
    private static async Task CoolDown(ThermalMonitor monitor, int limitSeconds, int index)
    {
        var baseline = monitor.LastGpuCelsius;
        var stable = 0;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < limitSeconds)
        {
            await Settle(5000);
            stable = monitor.LastCpuCelsius is > 0 and <= 55 && monitor.LastGpuCelsius <= baseline + 2 ? stable + 1 : 0;
            if (clock.Elapsed.TotalSeconds >= 90 && stable >= 3) break;
        }
        monitor.Snapshot($"resfriamento {index}: {clock.Elapsed.TotalSeconds:N0} s");
    }

    internal static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    /// <summary>
    /// Amostragem térmica em segundo plano. CPU e GPU vêm da telemetria do próprio benchmark; o NVMe do volume alvo vem
    /// do armazenamento do Windows (mesmo caminho do Painel). Cancela a execução em andamento ao atingir um limite ou ao
    /// perder por mais de 10 s uma leitura que já existia.
    /// </summary>
    private sealed class ThermalMonitor(BenchmarkViewModel bench, string outDir) : IDisposable
    {
        private readonly List<object> _samples = [];
        private readonly object _lock = new();
        private readonly Stopwatch _fresh = Stopwatch.StartNew();
        private CancellationTokenSource? _cancel;
        private Task? _loop;
        private string _diskId = "";
        private double _lastGpu, _lastCpu, _lastNvme;
        private bool _cpuSeen, _gpuSeen, _nvmeSeen;

        public double LastGpuCelsius => _lastGpu;
        public double LastCpuCelsius => _lastCpu;

        public void TargetDisk(string letter)
        {
            // o grupo de armazenamento é identificado pelo mesmo Id do serviço de saúde (disk/N); Letter já vem com ":"
            var health = new DiskHealthService(new WindowsStorageProvider(new HardwareWmi()), new WindowsSmart())
                .ReadAsync(true).GetAwaiter().GetResult();
            _diskId = health.Disks.FirstOrDefault(d => new DiskHealthRow(d).Volumes?.Contains(letter) == true)
                ?.Device.Id ?? throw new InvalidOperationException("Volume " + letter + " não encontrado no inventário de discos");
        }

        public void Start()
        {
            _cancel = new CancellationTokenSource();
            _loop = Task.Run(() => Loop(_cancel.Token));
        }

        public void ResetLoss()
        {
            _fresh.Restart();
            _cpuSeen = _gpuSeen = _nvmeSeen = false;
        }

        public void Dispose() { _cancel?.Cancel(); try { _loop?.Wait(3000); } catch (AggregateException) { } _cancel?.Dispose(); }

        public object Snapshot(string stage) => new
        {
            stage, at = DateTimeOffset.Now, cpu = Round(_lastCpu), gpu = Round(_lastGpu), nvme = Round(_lastNvme),
        };

        public void Write(string path)
        {
            lock (_lock) File.WriteAllText(path, JsonSerializer.Serialize(_samples, JsonOpts));
        }

        private async void Loop(CancellationToken token)
        {
            var wmi = new HardwareWmi(); // não é IDisposable; a sessão WMI vive enquanto o monitor vive
            using var storage = new StorageSensors(wmi, new WindowsDiskTemperatures(), new WindowsSmart());
            var nextStorage = 0L;
            while (!token.IsCancellationRequested)
            {
                var sample = bench.Telemetry?.Latest;
                if (sample is { } s && DateTimeOffset.Now - s.At <= TimeSpan.FromSeconds(8))
                {
                    _fresh.Restart();
                    if (s.CpuTemp is { } cpu) { _lastCpu = cpu; _cpuSeen = true; }
                    if (s.GpuTemp is { } gpu) { _lastGpu = gpu; _gpuSeen = true; }
                }
                if (Stopwatch.GetTimestamp() >= nextStorage)
                {
                    nextStorage = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 5;
                    try
                    {
                        var temp = storage.Read(token).Groups.FirstOrDefault(g => g.Id == _diskId)?.Readings
                            .FirstOrDefault(r => r.Unit == "°C" && r.State == ReadingState.Available)?.Value;
                        if (temp != null) { _lastNvme = Convert.ToDouble(temp, System.Globalization.CultureInfo.InvariantCulture); _nvmeSeen = true; }
                    }
                    catch (Exception e) when (e is IOException or InvalidOperationException) { } // amostra seguinte tenta de novo
                }
                lock (_lock) _samples.Add(new { at = DateTimeOffset.Now, cpu = Round(_lastCpu), gpu = Round(_lastGpu), nvme = Round(_lastNvme) });
                var stale = _fresh.Elapsed.TotalSeconds > 10;
                var lost = stale && ((_cpuSeen && _lastCpu <= 0) || (_gpuSeen && _lastGpu <= 0) || (_nvmeSeen && _lastNvme <= 0));
                if (_lastCpu >= CpuAbortCelsius || _lastGpu >= GpuAbortCelsius || _lastNvme >= NvmeAbortCelsius || lost)
                {
                    bench.CancelCommand.Execute(null);
                    var why = _lastCpu >= CpuAbortCelsius ? $"CPU {_lastCpu:N0} °C ≥ {CpuAbortCelsius}"
                        : _lastGpu >= GpuAbortCelsius ? $"GPU {_lastGpu:N0} °C ≥ {GpuAbortCelsius}"
                        : _lastNvme >= NvmeAbortCelsius ? $"NVMe {_lastNvme:N0} °C ≥ {NvmeAbortCelsius}"
                        : "leitura térmica perdida por mais de 10 s";
                    File.WriteAllText(Path.Combine(outDir, "aborta-termico.txt"), why);
                    return;
                }
                try { await Task.Delay(2000, token); } catch (TaskCanceledException) { return; }
            }
        }

        private static double Round(double value) => Math.Round(value, 1);
    }
}
