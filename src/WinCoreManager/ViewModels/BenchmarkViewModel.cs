using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.Network;

namespace WinCoreManager.ViewModels;

public sealed record BenchmarkComponentRow(string Id, string Name, string Score, double Fraction, string Delta, string Tone, string Detail,
    string Relative = "", bool Measured = false, string ReferenceTip = "", string ReferenceName = "");
public sealed record BenchmarkValueRow(string Name, string Value, string Note = "", double Fraction = 0);
public sealed record BenchmarkDiskRow(string Test, string Description, string Read, string Write, string Iops, string Latency,
    double ReadFraction = 0, double WriteFraction = 0);
public sealed record BenchmarkHistoryRow(string Id, string Date, string Kind, string Outcome, string Tone, string Summary, string Score,
    string Delta);
public sealed record BenchmarkOption<T>(T Value, string Name) { public override string ToString() => Name; }
public sealed record BenchmarkCoverageRow(string Name, string Status, bool Covered);
internal sealed record BenchmarkHardwareSnapshot(HardwareFingerprint Fingerprint, IReadOnlyList<PhysicalCore> Topology,
    string? MainGpu, BenchmarkMemoryProfile? Memory);

/// <summary>
/// Módulo Benchmark. Um teste por vez (exclusão mútua); cada teste tem cancelamento pelo usuário e tempo máximo próprio.
/// Os textos são montados na cultura atual e refeitos ao trocar o idioma. A visão geral identifica a origem da pontuação.
/// </summary>
public sealed partial class BenchmarkViewModel : ViewModelBase
{
    /// <summary>Pontos que enchem o anel ou uma barra (2,4× a referência).</summary>
    internal const double Scale = 2400;

    private readonly BenchmarkHistory _history;
    private readonly Func<IReadOnlyList<(string Name, ulong Dedicated)>> _adapters;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TimeProvider _time;
    private readonly Services.Sounds.ISoundService? _sounds;
    private CancellationTokenSource? _cancel;
    private IReadOnlyList<BenchmarkRun> _runs = [];
    private HardwareFingerprint? _hardware;
    private IReadOnlyList<PhysicalCore> _topology = [];
    private string? _mainGpu;
    private BenchmarkMemoryProfile? _memoryProfile;

    internal Func<HardwareSection>? ReadMemoryInventory { get; init; }
    internal Func<HardwareSection>? ReadStorageInventory { get; init; }
    internal Func<BenchmarkHardwareSnapshot>? ReadHardwareSnapshot { get; set; }
    internal Func<IReadOnlyList<DiskTarget>>? ReadDriveSnapshot { get; set; }
    internal IBenchmarkTelemetry? Telemetry { get; set; }
    /// <summary>Host gráfico da página (WebView2). Ausente quando a página não está aberta.</summary>
    internal IGpuBenchmarkHost? GpuHost { get; set; }
    /// <summary>Confirmação (título, mensagem, chave do botão). Definida pela página.</summary>
    internal Func<string, string, string, bool>? Confirm { get; set; }
    /// <summary>Confirmação do benchmark completo. Definida pela página; sem ela, o teste completo não começa.</summary>
    internal Func<bool>? ConfirmFull { get; set; }
    /// <summary>Escolha do arquivo de exportação (nome sugerido, filtro). Definida pela página.</summary>
    internal Func<string, string, string?>? PickSavePath { get; set; }
    /// <summary>Teste de rede injetável (endpoint de produção por padrão).</summary>
    internal Func<NetworkBenchmark> NetworkFactory { get; set; } = () => new NetworkBenchmark();
    // The built-in speed test stays unreachable until the provider's authorization is documented.
    internal bool NetworkTestAuthorized { get; init; } = InternetTestAuthorization.ProviderUseAuthorized;
    public bool IsNetworkTestAvailable => NetworkTestAuthorized;
    internal INetworkOperationGate? NetworkOperations { get; init; }
    /// <summary>Escala de duração dos testes (1 = metodologia WCS-1). Menor só nos testes automatizados.</summary>
    internal double DurationScale { get; set; } = 1;
    internal StressLimits Limits { get; set; } = StressLimits.Default;
    /// <summary>Tempo máximo por tipo de teste.</summary>
    internal Func<BenchmarkKind, TimeSpan> Timeout { get; set; } = TimeoutFor;
    private BenchmarkRun? _partial;

    /// <summary>Pasta de dados própria do WebView2 do teste gráfico (isolada do restante do sistema).</summary>
    internal string WebViewFolder { get; }

    /// <summary>O monitoramento de sensores precisa ficar ligado (teste em andamento).</summary>
    public event EventHandler? SensorsNeededChanged;

    public BenchmarkViewModel(BenchmarkHistory history, Func<IReadOnlyList<(string Name, ulong Dedicated)>>? adapters = null,
        TimeProvider? time = null, Services.Sounds.ISoundService? sounds = null)
    {
        _history = history;
        _adapters = adapters ?? (() => []);
        _time = time ?? TimeProvider.System;
        _sounds = sounds;
        Title = LocalizationService.Source("Benchmark.Title");
        WebViewFolder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(history.Path))!, "BenchmarkWebView");
        LocalizationService.Current.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(LocalizationService.Culture)) return;
            var size = SelectedSize?.Value;
            OnPropertyChanged(nameof(SizeOptions));
            SelectedSize = SizeOptions.FirstOrDefault(option => option.Value == size);
            RefreshOptions();
            Render();
        };
        Drives = [];
        SelectedSize = SizeOptions[2];
        Render();
    }

    // ------------------------------------------------------------------ estado geral
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle)), NotifyPropertyChangedFor(nameof(CanStartMeasurement))] private bool _isBusy;
    public bool IsIdle => !IsBusy;
    public bool CanStartMeasurement => !IsBusy && !IsLoading;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private string _runningLabel = "";
    [ObservableProperty] private string _phaseText = "";
    [ObservableProperty] private string _liveText = "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _gpuStageVisible;
    [ObservableProperty] private string _liveTelemetry = "";
    private BenchmarkKind? _runningKind;

    // ------------------------------------------------------------------ visão geral
    [ObservableProperty] private bool _hasScore;
    [ObservableProperty] private string _scoreText = "—";
    [ObservableProperty] private double _scoreFraction;
    [ObservableProperty] private string _scoreCaption = "";
    [ObservableProperty] private string _scoreTitle = "";
    [ObservableProperty] private string _scoreMethod = "";
    [ObservableProperty] private string _confidenceText = "";
    [ObservableProperty] private IReadOnlyList<BenchmarkCoverageRow> _overviewCoverage = [];
    [ObservableProperty] private string _ratingText = "";
    [ObservableProperty] private string _provisionalNote = "";
    [ObservableProperty] private string _lastRunText = "";
    [ObservableProperty] private string _comparisonText = "";
    [ObservableProperty] private IReadOnlyList<BenchmarkComponentRow> _components = [];
    [ObservableProperty] private IReadOnlyList<string> _explanation = [];
    [ObservableProperty] private IReadOnlyList<BenchmarkValueRow> _hardwareRows = [];

    // ------------------------------------------------------------------ resumo para o Painel (preenchido junto da visão geral)
    [ObservableProperty] private BenchmarkGaugeSummary? _estimateSummary;
    [ObservableProperty] private BenchmarkGaugeSummary? _measuredSummary;
    internal bool IsLoaded => _hardware is not null;

    // ------------------------------------------------------------------ componentes
    [ObservableProperty] private IReadOnlyList<BenchmarkKernelRow> _cpuKernels = [];
    [ObservableProperty] private IReadOnlyList<BenchmarkTile> _cpuScores = [];
    [ObservableProperty] private string _cpuTopologyText = "";
    [ObservableProperty] private IReadOnlyList<BenchmarkCore> _cpuPerformanceCores = [];
    [ObservableProperty] private IReadOnlyList<BenchmarkCore> _cpuEfficiencyCores = [];
    [ObservableProperty] private IReadOnlyList<BenchmarkCore> _cpuUniformCores = [];
    [ObservableProperty] private IReadOnlyList<BenchmarkTile> _gpuTiles = [];
    [ObservableProperty] private string _gpuAdapter = "";
    [ObservableProperty] private string _gpuAdapterNote = "";
    [ObservableProperty] private bool _gpuSoftware;
    [ObservableProperty] private string _gpuWarning = "";
    [ObservableProperty] private IReadOnlyList<BenchmarkTile> _memoryTiles = [];
    [ObservableProperty] private IReadOnlyList<BenchmarkTile> _memoryBars = [];
    [ObservableProperty] private string _memorySetup = "";
    [ObservableProperty] private IReadOnlyList<BenchmarkDiskRow> _diskRows = [];
    [ObservableProperty] private IReadOnlyList<BenchmarkTile> _diskTiles = [];
    [ObservableProperty] private IReadOnlyList<BenchmarkTile> _networkTiles = [];
    [ObservableProperty] private IReadOnlyList<BenchmarkValueRow> _networkRows = [];
    [ObservableProperty] private string _networkCap = "";
    [ObservableProperty] private IReadOnlyList<double?> _cpuTrend = [];
    [ObservableProperty] private IReadOnlyList<double?> _gpuTrend = [];
    [ObservableProperty] private IReadOnlyList<double?> _memoryTrend = [];
    [ObservableProperty] private IReadOnlyList<double?> _diskTrend = [];
    [ObservableProperty] private string _cpuEmpty = "";
    [ObservableProperty] private string _gpuEmpty = "";
    [ObservableProperty] private string _memoryEmpty = "";
    [ObservableProperty] private string _diskEmpty = "";
    [ObservableProperty] private string _networkEmpty = "";
    public string NetworkHost => NetworkBenchmark.DefaultEndpoint.Host;

    public ObservableCollection<DiskTarget> Drives { get; }
    [ObservableProperty] private DiskTarget? _selectedDrive;
    public IReadOnlyList<BenchmarkOption<int>> SizeOptions => DiskBenchmark.SizesMb.Select(size =>
        new BenchmarkOption<int>(size, StorageSize.Format((long)size * StorageSize.Mebibyte, Culture))).ToArray();
    [ObservableProperty] private BenchmarkOption<int>? _selectedSize;
    [ObservableProperty] private string _diskNote = "";

    private static LocalizationService Loc => LocalizationService.Current;
    private static CultureInfo Culture => Loc.Culture;
    internal static string L(string key) => Loc[key];
    internal static string L(string key, params object?[] args) => Loc.Format(key, args);
    internal static string N(double? value, int decimals = 0) =>
        value is { } v && double.IsFinite(v) ? v.ToString("N" + decimals, Culture) : "—";
    /// <summary>Taxas: inteiro a partir de 100, uma casa abaixo disso.</summary>
    internal static string R(double? value) => N(value, value >= 100 ? 0 : 1);
    private string Date(DateTimeOffset at) => at.ToLocalTime().ToString("g", Culture);

    /// <summary>Carrega histórico, hardware e discos. Chamado quando a página abre.</summary>
    [RelayCommand]
    private async Task LoadAsync()
    {
        if (IsLoading || IsBusy) return;
        IsLoading = true;
        try
        {
            var history = ReadHistoryAsync();
            var hardware = Task.Run(ReadHardwareSnapshot ?? ReadHardware);
            var drives = Task.Run(ReadDriveSnapshot ?? ReadDrives);
            await Task.WhenAll(history, hardware, drives);
            (_hardware, _topology, _mainGpu, _memoryProfile) = hardware.Result;
            ApplyDrives(drives.Result);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error = L("Benchmark.Error.History", e.Message);
        }
        finally { IsLoading = false; }
        Render();
    }

    private async Task ReadHistoryAsync()
    {
        try { _runs = await Task.Run(_history.Load); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error = L("Benchmark.Error.History", e.Message);
        }
    }

    [RelayCommand]
    private async Task RefreshDrivesAsync()
    {
        if (IsLoading || IsBusy) return;
        IsLoading = true;
        try { ApplyDrives(await Task.Run(ReadDriveSnapshot ?? ReadDrives)); }
        finally { IsLoading = false; }
        Render();
    }

    private IReadOnlyList<DiskTarget> ReadDrives()
    {
        var storage = ReadStorageInventory?.Invoke();
        return DiskBenchmark.Drives().Select(drive => BenchmarkInventory.AttachStorage(drive, storage, BenchmarkInventory.VolumePath(drive))).ToArray();
    }

    private void ApplyDrives(IReadOnlyList<DiskTarget> drives)
    {
        var current = SelectedDrive?.Letter;
        Drives.Clear();
        foreach (var drive in drives) Drives.Add(drive);
        SelectedDrive = Drives.FirstOrDefault(d => d.Letter == current) ?? Drives.FirstOrDefault();
    }

    partial void OnSelectedDriveChanged(DiskTarget? value)
    {
        RenderDiskNote();
        if (!IsLoading) RenderOverview();
    }
    partial void OnSelectedSizeChanged(BenchmarkOption<int>? value) => RenderDiskNote();

    private void RenderDiskNote()
    {
        if (SelectedDrive is not { } d || SelectedSize is not { } s) { DiskNote = ""; return; }
        var required = DiskBenchmark.RequiredFree((long)s.Value << 20, d.Total);
        DiskNote = d.Free < required
            ? L("Benchmark.Disk.NotEnough", d.Letter, StorageSize.Gigabytes(required).ToString("N2", Culture))
            : L("Benchmark.Disk.WriteBudget", StorageSize.Format((long)s.Value * StorageSize.Mebibyte * 5, Culture), d.Letter);
    }

    private BenchmarkHardwareSnapshot ReadHardware()
    {
        var topology = CpuTopology.Read();
        string cpu;
        using (var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
            cpu = (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? RuntimeInformation.ProcessArchitecture.ToString();
        string os;
        using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            os = $"{key?.GetValue("ProductName")} {key?.GetValue("DisplayVersion")} ({Environment.OSVersion.Version.Build})".Trim();
        IReadOnlyList<(string Name, ulong Dedicated)> adapters;
        try { adapters = _adapters(); } catch (Exception e) when (e is COMException or InvalidOperationException) { adapters = []; }
        var gpu = string.Join(" · ", adapters.Select(a => a.Name).Where(n => !string.IsNullOrWhiteSpace(n)));
        var primary = adapters.Where(adapter => !string.IsNullOrWhiteSpace(adapter.Name) && !GpuBenchmark.IsSoftware(adapter.Name))
            .OrderByDescending(adapter => adapter.Dedicated).FirstOrDefault().Name;
        var memory = BenchmarkInventory.Memory(ReadMemoryInventory?.Invoke());
        var fingerprint = new HardwareFingerprint(cpu, topology.Count, topology.Sum(c => c.Processors.Count),
            topology.Select(c => c.EfficiencyClass).Distinct().Count() > 1, MemoryBenchmark.TotalPhysical(), gpu, os)
            { RamConfiguration = memory?.Configuration };
        return new(fingerprint, topology, primary, memory);
    }

    // ------------------------------------------------------------------ execução
    [RelayCommand]
    private void Cancel()
    {
        _cancel?.Cancel();
        if (IsBusy) PhaseText = L("Benchmark.Cancelling");
    }

    /// <summary>Cancela o que estiver rodando e espera terminar (fechamento do aplicativo).</summary>
    internal async Task ShutdownAsync()
    {
        _cancel?.Cancel();
        if (await _gate.WaitAsync(TimeSpan.FromSeconds(15))) _gate.Release();
    }

    [RelayCommand] private Task RunFullAsync() => Run(BenchmarkKind.Full);
    [RelayCommand] private Task RunCpuAsync() => Run(BenchmarkKind.Cpu);
    [RelayCommand] private Task RunGpuAsync() => Run(BenchmarkKind.Gpu);
    [RelayCommand] private Task RunMemoryAsync() => Run(BenchmarkKind.Memory);
    [RelayCommand] private Task RunDiskAsync() => Run(BenchmarkKind.Disk);
    [RelayCommand] private Task RunNetworkAsync() => Run(BenchmarkKind.Network);

    [RelayCommand]
    private Task RunComponentAsync(string? id) => id switch
    {
        "cpu" => Run(BenchmarkKind.Cpu),
        "gpu" => Run(BenchmarkKind.Gpu),
        "memory" => Run(BenchmarkKind.Memory),
        "disk" => Run(BenchmarkKind.Disk),
        _ => Task.CompletedTask,
    };

    internal static TimeSpan TimeoutFor(BenchmarkKind kind) => kind switch
    {
        BenchmarkKind.Cpu => TimeSpan.FromMinutes(2),
        BenchmarkKind.Memory => TimeSpan.FromMinutes(3),
        BenchmarkKind.Disk => TimeSpan.FromMinutes(15),
        BenchmarkKind.Gpu => TimeSpan.FromMinutes(2),
        BenchmarkKind.Network => TimeSpan.FromMinutes(2),
        BenchmarkKind.Full => TimeSpan.FromMinutes(25),
        _ => TimeSpan.FromMinutes(25),
    };

    /// <summary>Executa um teste com exclusão mútua, cancelamento e tempo máximo; salva o resultado (inclusive falha e cancelamento).</summary>
    internal async Task Run(BenchmarkKind kind)
    {
        if (IsLoading || kind == BenchmarkKind.Network && !NetworkTestAuthorized) return;
        if (!await _gate.WaitAsync(0))
        {
            Message = L("Benchmark.Busy");
            return;
        }
        Error = "";
        Message = "";
        // dentro do semáforo: um segundo pedido com a janela aberta é recusado como "teste em andamento"
        var declined = (kind == BenchmarkKind.Full && ConfirmFull?.Invoke() != true) ||
            (kind == BenchmarkKind.Network && Confirm?.Invoke(L("Benchmark.Network.Title"),
                L("Benchmark.Network.Confirm", NetworkBenchmark.DefaultEndpoint.Host, N(NetworkBenchmark.DefaultCapBytes * 2 / 1e6)),
                "Benchmark.Network.Run") != true);
        if (declined)
        {
            _gate.Release();
            return;
        }
        using var networkLease = kind == BenchmarkKind.Network ? NetworkOperations?.TryAcquire("benchmark") : null;
        if (kind == BenchmarkKind.Network && NetworkOperations is not null && networkLease is null)
        {
            Message = L("Network.Error.Busy");
            _gate.Release();
            return;
        }
        using var soundHold = await SuspendSoundsAsync();
        using var cancel = new CancellationTokenSource();
        using var timeout = new CancellationTokenSource(Timeout(kind));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token, timeout.Token);
        _cancel = cancel;
        _runningKind = kind;
        IsBusy = true;
        Progress = 0;
        RunningLabel = KindName(kind);
        PhaseText = L("Benchmark.Starting");
        LiveText = "";
        using var hold = Telemetry?.Hold();
        SensorsNeededChanged?.Invoke(this, EventArgs.Empty);
        var started = _time.GetTimestamp();
        var progress = new Progress<BenchmarkProgress>(OnProgress);
        var run = new BenchmarkRun { Kind = kind, At = _time.GetLocalNow(), Hardware = _hardware };
        var save = true;
        _partial = null;
        ResetSession(kind);
        var completed = false;
        try
        {
            try
            {
                run = await Execute(kind, run, progress, linked.Token);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                run = (_partial ?? run) with { Outcome = BenchmarkOutcome.Cancelled, Score = null };
                Message = L("Benchmark.Cancelled");
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                run = (_partial ?? run) with { Outcome = BenchmarkOutcome.TimedOut, Score = null, Error = "timeout" };
                Error = L("Benchmark.Error.Timeout");
            }
            catch (BenchmarkUnavailableException e)
            {
                Error = L(e.Key, e.Arguments);
                run = (_partial ?? run) with { Outcome = BenchmarkOutcome.Failed, Error = e.Key };
                save = HasResult(run); // nada foi medido (pré-condição recusada): não vai para o histórico
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OutOfMemoryException or InvalidOperationException
                                           or System.Net.Http.HttpRequestException or System.Net.Sockets.SocketException or COMException)
            {
                Error = L("Benchmark.Error.Failed", e.Message);
                run = (_partial ?? run) with { Outcome = BenchmarkOutcome.Failed, Error = e.GetType().Name };
            }
            run = run with { Seconds = Math.Round(_time.GetElapsedTime(started).TotalSeconds, 1) };
            run = run with { Provisional = BenchmarkScoring.IsProvisional(run) };
            try
            {
                if (save)
                {
                    _history.Save(run);
                    _runs = _history.Load();
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Error = L("Benchmark.Error.History", e.Message);
            }
            completed = run.Outcome == BenchmarkOutcome.Completed;
            // Only a complete measurement earns the effect; partial and failed runs stay silent.
            if (completed) _sounds?.NotifyTaskCompleted();
            if (run.Outcome is BenchmarkOutcome.Completed or BenchmarkOutcome.Partial) Message = L("Benchmark.Done", KindName(kind));
        }
        finally
        {
            _cancel = null;
            _runningKind = null;
            _partial = null;
            GpuStageVisible = false;
            IsBusy = false;
            Progress = completed ? 1 : 0;
            PhaseText = "";
            LiveText = "";
            _gate.Release();
            SensorsNeededChanged?.Invoke(this, EventArgs.Empty);
        }
        Render();
    }

    private async Task<IDisposable?> SuspendSoundsAsync()
    {
        try { return _sounds is null ? null : await _sounds.SuspendForMeasurementAsync(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("sound.measurement", error, "benchmark continues without audio coordination");
            return null;
        }
    }

    private static bool HasResult(BenchmarkRun r) => r.Cpu is not null || r.Gpu is not null || r.Memory is not null || r.Disk is not null
        || r.Network is not null || r.Stress is not null;

    private async Task<BenchmarkRun> Execute(BenchmarkKind kind, BenchmarkRun run, IProgress<BenchmarkProgress> progress,
        CancellationToken token)
    {
        var scale = DurationScale;
        switch (kind)
        {
            case BenchmarkKind.Cpu:
                run = run with { Cpu = await Background(() => CpuBenchmark.Run(progress, token, scale, Topology())) };
                return run with { Outcome = BenchmarkOutcome.Completed, Score = run.Cpu.Score };
            case BenchmarkKind.Memory:
                run = run with { Memory = await Background(() => MemoryBenchmark.Run(progress, token, scale)) };
                return run with { Outcome = BenchmarkOutcome.Completed, Score = run.Memory.Score };
            case BenchmarkKind.Disk:
                var disk = await RunDisk(progress, token, scale);
                return run with { Disk = disk, Outcome = BenchmarkOutcome.Completed, Score = disk.Score };
            case BenchmarkKind.Gpu:
                var gpu = await RunGpu(progress, token);
                return run with { Gpu = gpu, Outcome = BenchmarkOutcome.Completed, Score = gpu.Score };
            case BenchmarkKind.Network:
                var network = await NetworkFactory().RunAsync(progress, token, scale);
                return run with { Network = network, Outcome = BenchmarkOutcome.Completed };
            case BenchmarkKind.Full:
                return await RunFull(run, progress, token, scale);
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private IReadOnlyList<PhysicalCore>? Topology() => _topology.Count > 0 ? _topology : null;

    private static Task<T> Background<T>(Func<T> work) => Task.Factory.StartNew(work, CancellationToken.None,
        TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private Task<DiskResult> RunDisk(IProgress<BenchmarkProgress> progress, CancellationToken token, double scale)
    {
        if (SelectedDrive is not { } drive) throw new BenchmarkUnavailableException("Benchmark.Error.NoDrive");
        var size = SelectedSize?.Value ?? 1024;
        return Background(() =>
        {
            var target = drive.Inventory;
            bool SameVolume() => target?.VolumePath is { } path &&
                string.Equals(BenchmarkInventory.VolumePath(drive), path, StringComparison.OrdinalIgnoreCase);
            var verified = SameVolume();
            var result = DiskBenchmark.Run(drive, size, progress, token, scale);
            return verified && SameVolume() ? result with { TargetFingerprint = target!.Fingerprint } : result;
        });
    }

    private async Task<GpuResult> RunGpu(IProgress<BenchmarkProgress> progress, CancellationToken token)
    {
        if (GpuHost is not { } host) throw new BenchmarkUnavailableException("Benchmark.Gpu.HostUnavailable");
        GpuStageVisible = true;
        try
        {
            var measurement = await host.MeasureAsync(progress, token);
            token.ThrowIfCancellationRequested();
            var adapters = await Task.Run(() => { try { return _adapters(); } catch (COMException) { return []; } });
            return GpuBenchmark.Evaluate(measurement, adapters);
        }
        finally { GpuStageVisible = false; }
    }

    /// <summary>CPU → memória → disco → gráficos. Uma parte indisponível não interrompe as outras; a pontuação fica parcial.</summary>
    private async Task<BenchmarkRun> RunFull(BenchmarkRun run, IProgress<BenchmarkProgress> progress, CancellationToken token, double scale)
    {
        var failures = new List<string>();
        IProgress<BenchmarkProgress> Part(int index) => new Inline(p => progress.Report(p with { Fraction = (index + p.Fraction) / 4 }));
        async Task<T?> Try<T>(Func<Task<T>> work) where T : class
        {
            try { return await work(); }
            catch (BenchmarkUnavailableException e) { failures.Add(L(e.Key, e.Arguments)); return null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                failures.Add(L("Benchmark.Error.Failed", e.Message));
                return null;
            }
        }
        _partial = run = run with { Cpu = await Try(() => Background(() => CpuBenchmark.Run(Part(0), token, scale, Topology()))) };
        token.ThrowIfCancellationRequested();
        _partial = run = run with { Memory = await Try(() => Background(() => MemoryBenchmark.Run(Part(1), token, scale))) };
        token.ThrowIfCancellationRequested();
        _partial = run = run with { Disk = await Try(() => RunDisk(Part(2), token, scale)) };
        token.ThrowIfCancellationRequested();
        _partial = run = run with { Gpu = await Try(() => RunGpu(Part(3), token)) };
        token.ThrowIfCancellationRequested();
        var scores = BenchmarkScoring.Components.ToDictionary(c => c, run.ComponentScore);
        var score = BenchmarkScoring.Overall(scores, out var missing);
        if (failures.Count > 0) Error = string.Join(" ", failures);
        return run with
        {
            Score = score, Missing = missing, Partial = missing.Count > 0,
            Outcome = missing.Count == 0 ? BenchmarkOutcome.Completed : score is null ? BenchmarkOutcome.Failed : BenchmarkOutcome.Partial,
        };
    }

    private sealed class Inline(Action<BenchmarkProgress> report) : IProgress<BenchmarkProgress>
    {
        public void Report(BenchmarkProgress value) => report(value);
    }

    private void OnProgress(BenchmarkProgress p)
    {
        if (!IsBusy) return;
        Progress = Math.Clamp(p.Fraction, 0, 1);
        PhaseText = PhaseName(p.Phase);
        var value = p.Value ?? p.Rate;
        if (value is { } cpuRate && p.Unit == "MB/s" && p.Phase.StartsWith("cpu.", StringComparison.Ordinal))
            value = StorageSize.BinaryMegabytesToDecimal(cpuRate);
        LiveText = value is { } v && p.Unit is { } unit ? $"{N(v, v < 100 ? 1 : 0)} {unit}" : "";
        LiveTelemetry = TelemetryLine(Telemetry?.Latest);
        RecordSession(p.Phase, Telemetry?.Latest);
    }

    internal string TelemetryLine(TelemetrySample? s)
    {
        if (s is null || _time.GetLocalNow() - s.At > Limits.Stale) return L("Benchmark.Telemetry.None");
        var parts = new List<string>();
        if (s.CpuTemp is { } ct) parts.Add(L("Benchmark.Telemetry.CpuTemp", N(ct)));
        if (s.CpuClock is { } cc) parts.Add(L("Benchmark.Telemetry.CpuClock", N(cc / 1000, 2)));
        if (s.CpuLoad is { } cl) parts.Add(L("Benchmark.Telemetry.CpuLoad", N(cl)));
        if (s.GpuTemp is { } gt) parts.Add(L("Benchmark.Telemetry.GpuTemp", N(gt)));
        if (s.GpuClock is { } gc) parts.Add(L("Benchmark.Telemetry.GpuClock", N(gc)));
        if (s.GpuLoad is { } gl) parts.Add(L("Benchmark.Telemetry.GpuLoad", N(gl)));
        if (s.GpuPower is { } gp) parts.Add(L("Benchmark.Telemetry.GpuPower", N(gp)));
        if (s.GpuMemoryUsed is { } vram) parts.Add(L("Benchmark.Telemetry.Vram", N(vram / StorageSize.Gigabyte, 2)));
        return parts.Count == 0 ? L("Benchmark.Telemetry.None") : string.Join("  ·  ", parts);
    }

    // ------------------------------------------------------------------ textos
    internal static string KindName(BenchmarkKind kind) => L("Benchmark.Kind." + kind);

    internal static string KernelName(string kernel) => kernel switch
    {
        "sha256" => "SHA-256",
        "blake2b" => "BLAKE2b",
        "zlib_c" => L("Benchmark.Cpu.ZlibCompress"),
        "zlib_d" => L("Benchmark.Cpu.ZlibDecompress"),
        _ => kernel,
    };

    internal static string DiskTestName(string test) => test switch
    {
        "seq_q8" => "SEQ1M Q8T1",
        "seq_q1" => "SEQ1M Q1T1",
        "rnd_q32" => "RND4K Q32T1",
        "rnd_q1" => "RND4K Q1T1",
        _ => test,
    };

    internal static string PhaseName(string phase)
    {
        var p = phase.Split('.');
        return p switch
        {
            ["cpu", "single", var k] => L("Benchmark.Phase.CpuSingle", KernelName(k)),
            ["cpu", "multi", var k] => L("Benchmark.Phase.CpuMulti", KernelName(k)),
            ["memory", var m] => L("Benchmark.Phase.Memory." + m),
            ["disk", "prepare"] => L("Benchmark.Phase.DiskPrepare"),
            ["disk", var t, var rw] => L("Benchmark.Phase.Disk", DiskTestName(t), L("Benchmark.Disk." + rw)),
            ["gpu", var scene] => L("Benchmark.Phase.Gpu." + scene),
            ["network", var n] => L("Benchmark.Phase.Network." + n),
            _ => phase,
        };
    }

    private static readonly (string Id, string Key)[] ComponentKeys =
        [("cpu", "Benchmark.Component.Cpu"), ("gpu", "Benchmark.Component.Gpu"), ("memory", "Benchmark.Component.Memory"), ("disk", "Benchmark.Component.Disk")];

    /// <summary>Último resultado de um componente (de um teste individual ou completo), da mesma metodologia.</summary>
    internal BenchmarkRun? Latest(string component, BenchmarkRun? skip = null) => _runs.FirstOrDefault(r => r != skip &&
        r.Methodology == BenchmarkScoring.Methodology && r.ComponentScore(component) is not null && r.Kind != BenchmarkKind.Stress);

    private void Render()
    {
        RenderOverview();
        RenderCpu();
        RenderGpu();
        RenderMemory();
        RenderDisk();
        RenderNetwork();
        RenderStress();
        RenderHistory();
        RenderDiskNote();
    }

    private void RenderOverview()
    {
        var full = BenchmarkOverview.Complete(_runs, _hardware, SelectedDrive);
        var composed = full is null ? BenchmarkOverview.Compose(_runs, _hardware, SelectedDrive) : null;
        var hardwareEstimate = BenchmarkEstimator.Estimate(_hardware, _mainGpu, _memoryProfile, SelectedDrive?.Inventory);
        var estimate = full is null && composed is null ? hardwareEstimate : null;
        var score = full?.Score ?? composed?.Score ?? estimate?.Score;
        HasScore = score is > 0;
        ScoreText = N(score);
        ScoreFraction = score is { } value ? Math.Min(1, value / Scale) : 0;
        ScoreTitle = full is not null ? L("Benchmark.ScoreName")
            : composed is not null ? L("Benchmark.Overview.ComposedTitle")
            : estimate?.Score is not null ? L("Benchmark.Overview.EstimatedTitle")
            : L("Benchmark.Overview.UnavailableTitle");
        ScoreIsEstimated = estimate?.Score is not null;
        ScoreMethod = estimate?.Score is not null ? L("Benchmark.Overview.EstimatedMethod")
            : HasScore ? L("Benchmark.Methodology") : "";
        ScoreCaption = full is not null ? L("Benchmark.Overview.MeasuredOn", SelectedDrive?.Letter)
            : composed is not null ? L("Benchmark.Overview.Composed", SelectedDrive?.Letter)
            : estimate?.Score is not null ? L("Benchmark.Overview.Estimated")
            : L("Benchmark.Overview.Unavailable");
        ConfidenceText = Confidence(estimate);
        var tier = estimate is not null ? estimate.Tier : BenchmarkScoring.Tier(score);
        RatingText = tier is { } rating ? L("Benchmark.Rating.Label", TierName(rating)) : "";
        ProvisionalNote = (full is not null && (full.Provisional || BenchmarkScoring.IsProvisional(full))) ||
            (composed is not null && BenchmarkScoring.CpuReferencesProvisional) ? L("Benchmark.Provisional.Note") : "";
        LastRunText = full is null ? "" : L("Benchmark.Overview.LastRun", Date(full.At), N(full.Seconds));
        var previous = full is null ? null : BenchmarkOverview.CompatibleComplete(_runs, _hardware, SelectedDrive)
            .Where(run => run.At < full.At && Compatible(full, run, "score")).MaxBy(run => run.At);
        ComparisonText = full is null ? ""
            : previous is null ? L("Benchmark.Compare.None")
            : L("Benchmark.Overview.Compared", Date(previous.At), N(previous.Score), Percent(full.Score, previous.Score));
        OverviewCoverage = ComponentKeys.Select(component =>
        {
            var covered = estimate is null || estimate.Available.Contains(component.Id);
            var status = estimate is null ? "" : L(covered ? "Benchmark.Coverage.Reference" : "Benchmark.Coverage.Unavailable");
            return new BenchmarkCoverageRow(L(component.Key), status, covered);
        }).ToArray();

        Components = ComponentKeys.Select(c =>
        {
            var latest = full ?? composed?.Components[c.Id] ?? Latest(c.Id);
            var value = latest?.ComponentScore(c.Id);
            var before = latest is null ? null : Previous(latest, c.Id)?.ComponentScore(c.Id);
            var detail = latest is null ? L("Benchmark.Component.NotTested") : L("Benchmark.Component.Measured", Date(latest.At));
            if (c.Id == "gpu" && latest?.Gpu is { } g) detail = g.Renderer;
            if (c.Id == "cpu" && latest is not null && BenchmarkScoring.IsProvisional(latest))
                detail = L("Benchmark.Provisional.Short") + " · " + detail;
            if (c.Id == "gpu" && latest is null && _runs.FirstOrDefault(r => r.Gpu?.Software == true) is not null)
                detail = L("Benchmark.Gpu.Software");
            return new BenchmarkComponentRow(c.Id, L(c.Key), N(value), value is { } v ? v / Scale : double.NaN,
                before is null || value is null ? "" : Percent(value, before), Tone(value, before), detail,
                OfReference(value), value is not null, ReferenceTip(c.Id, value, latest), ReferenceName(c.Id));
        }).ToArray();

        HardwareRows = _hardware is not { } h ? [] :
        [
            new(L("Benchmark.Hw.Cpu"), h.Cpu),
            new(L("Benchmark.Hw.Topology"), L(h.Hybrid ? "Benchmark.Hw.TopologyHybrid" : "Benchmark.Hw.TopologyPlain", h.Cores, h.Threads,
                _topology.SelectMany(c => c.Processors).Select(p => p.Group).Distinct().Count())),
            new(L("Benchmark.Hw.Ram"), MemoryInventoryText(h)),
            new(L("Benchmark.Hw.Gpu"), string.IsNullOrEmpty(h.Gpu) ? "—" : h.Gpu),
            new(L("Benchmark.Hw.Disks"), Drives.Count == 0 ? "—" : string.Join(" · ", Drives.Select(DiskInventoryText))),
            new(L("Benchmark.Hw.Os"), h.Os),
        ];
        Explanation = full is not null ? Explain(full)
            : composed is not null ? [L("Benchmark.Explain.Method", BenchmarkScoring.Methodology)]
            : estimate?.Score is not null ? [L("Benchmark.Overview.EstimatedSources", estimate.Gpu)]
            : [L("Benchmark.Overview.EstimatedRequired")];
        if (full is null && composed is null && _runs.Any(run => run.Disk is { Score: > 0, TargetFingerprint: null }))
            Explanation = [.. Explanation, L("Benchmark.Overview.LegacyDisk")];

        RenderSummaries(hardwareEstimate, full, composed);
    }

    private static string Confidence(BenchmarkEstimate? estimate) => estimate?.Score is null ? "" : L(estimate.FullCoverage
        ? "Benchmark.Overview.ConfidenceModerate" : "Benchmark.Overview.ConfidenceLimited");

    private static string Rating(BenchmarkTier? tier) => tier is { } rating ? L("Benchmark.Rating.Label", TierName(rating)) : "";

    private static double Fill(int? score) => score is { } value ? Math.Min(1, value / Scale) : 0;

    private void RenderSummaries(BenchmarkEstimate estimate, BenchmarkRun? full, BenchmarkComposition? composed)
    {
        var estimated = estimate.Score is > 0;
        EstimateSummary = new(estimated, N(estimate.Score), Fill(estimate.Score),
            L(estimated ? "Benchmark.Overview.EstimatedTitle" : "Benchmark.Overview.UnavailableTitle"),
            L("Benchmark.Overview.EstimatedMethod"), Rating(estimate.Tier), Confidence(estimate),
            L(!IsLoaded ? "Dashboard.Carousel.Loading" : estimated ? "Dashboard.Carousel.EstimateNote" : "Benchmark.Overview.EstimatedRequired"))
            { Estimated = true };

        var score = full?.Score ?? composed?.Score;
        var measured = score is > 0;
        var detail = full is not null ? L("Dashboard.Carousel.MeasuredAt", Date(full.At))
            : composed is not null ? L("Dashboard.Carousel.LatestComponent", Date(composed.Components.Values.Max(run => run.At))) : "";
        var provisional = ProvisionalNote.Length > 0;
        MeasuredSummary = new(measured, N(score), Fill(score),
            L(full is not null ? "Benchmark.ScoreName" : composed is not null ? "Benchmark.Overview.ComposedTitle" : "Benchmark.Overview.UnavailableTitle"),
            measured ? L("Benchmark.Methodology") : "", Rating(BenchmarkScoring.Tier(score)), detail,
            !IsLoaded ? L("Dashboard.Carousel.Loading") : !measured ? L("Dashboard.Carousel.NoMeasurement")
                : provisional ? L("Dashboard.Carousel.Provisional") : "",
            ProvisionalNote);
    }

    private string MemoryInventoryText(HardwareFingerprint hardware)
    {
        var bytes = _memoryProfile?.InstalledBytes ?? hardware.RamBytes;
        var capacity = bytes > 0 ? StorageSize.Format(bytes, Culture) : "—";
        return string.Join(" · ", new[] { capacity, _memoryProfile?.Type,
            _memoryProfile?.Speed is { } speed ? $"{N(speed)} MT/s" : null }.Where(part => !string.IsNullOrEmpty(part)));
    }

    private static string DiskInventoryText(DiskTarget drive) =>
        string.Join(' ', new[] { drive.Letter, drive.Inventory?.Model, drive.Inventory?.Technology, drive.FileSystem,
            StorageSize.Format(drive.Total, Culture) }.Where(part => !string.IsNullOrEmpty(part)));

    private static string ComponentName(string id) => L(ComponentKeys.First(c => c.Id == id).Key);

    internal static string TierName(BenchmarkTier tier) => L(tier switch
    {
        BenchmarkTier.Basic => "Benchmark.Rating.Basic",
        BenchmarkTier.Intermediate => "Benchmark.Rating.Intermediate",
        BenchmarkTier.HighPerformance => "Benchmark.Rating.High",
        _ => "Benchmark.Rating.Enthusiast",
    });

    private static string Percent(double? now, double? before) => now is { } a && before is { } b && b > 0
        ? (a >= b ? "+" : "−") + Math.Abs((a - b) / b).ToString("P1", Culture) : "";

    private static string Tone(double? now, double? before) => now is { } a && before is { } b && b > 0
        ? (a - b) / b >= 0.03 ? "Success" : (a - b) / b <= -0.03 ? "Warning" : "Neutral" : "Neutral";

    /// <summary>Explicações estritamente derivadas das medições; sem gargalos ou jogos — a classificação é só a faixa da pontuação.</summary>
    private IReadOnlyList<string> Explain(BenchmarkRun? full)
    {
        var lines = new List<string>();
        if (full is null) return [L("Benchmark.Explain.Empty")];
        foreach (var c in BenchmarkScoring.Components)
            if (full.ComponentScore(c) is { } v)
                lines.Add(L("Benchmark.Explain.Relative", ComponentName(c), N(v / 10d)));
        if (full.Score is { } s && BenchmarkScoring.Tier(s) is { } tier)
            lines.Add(L("Benchmark.Explain.Rating", L(TierName(tier))));
        if (full.Cpu is { } cpu && cpu.Scaling is { } scaling)
            lines.Add(L("Benchmark.Explain.Scaling", N(scaling, 2), cpu.Threads));
        if (full.Cpu is { Hybrid: true }) lines.Add(L("Benchmark.Explain.Hybrid"));
        if (full.Disk?.Tests.TryGetValue("rnd_q1", out var q1) == true && q1.Read is { } r)
            lines.Add(L("Benchmark.Explain.DiskQ1", N(r, 1), full.Disk.Drive));
        if (full.Memory?.Latency is { } latency) lines.Add(L("Benchmark.Explain.Latency", N(latency, 1)));
        if (full.Gpu is { AdapterWarning: { } warning }) lines.Add(L(warning));
        if (full.Partial) lines.Add(L("Benchmark.Explain.Partial"));
        lines.Add(L("Benchmark.Explain.Method", BenchmarkScoring.Methodology));
        return lines;
    }

    private IReadOnlyList<double?> Trend(string component) =>
        _runs.Where(r => r.Methodology == BenchmarkScoring.Methodology && r.ComponentScore(component) is not null)
            .Reverse().Select(r => (double?)r.ComponentScore(component)).TakeLast(40).ToArray();

    private void RenderCpu()
    {
        var run = Latest("cpu");
        CpuTrend = Trend("cpu");
        CpuEmpty = run is null ? L("Benchmark.Cpu.Empty") : "";
        CpuComparison = Comparison(run, "cpu");
        if (run?.Cpu is not { } c)
        {
            CpuKernels = []; CpuScores = []; CpuTopologyText = "";
            CpuPerformanceCores = []; CpuEfficiencyCores = []; CpuUniformCores = [];
            return;
        }
        // barra do algoritmo: todas as threads, relativa à própria referência e ao melhor dos quatro
        double Ratio(string k) => c.Multi.GetValueOrDefault(k) / BenchmarkScoring.CpuMultiRef[k];
        var fastest = CpuBenchmark.Kernels.Max(Ratio);
        CpuKernels = CpuBenchmark.Kernels.Select(k => new BenchmarkKernelRow(KernelName(k),
            R(StorageSize.BinaryMegabytesToDecimal(c.Single.GetValueOrDefault(k))),
            R(StorageSize.BinaryMegabytesToDecimal(c.Multi.GetValueOrDefault(k))),
            c.Single.GetValueOrDefault(k) > 0 ? N(c.Multi.GetValueOrDefault(k) / c.Single[k], 2) + "×" : "—",
            fastest > 0 && c.Multi.ContainsKey(k) ? Ratio(k) / fastest : double.NaN)).ToArray();

        BenchmarkTile Score(string label, int? value, string note) =>
            new(label, N(value), "", note, (value ?? double.NaN) / Scale, value is > 0 ? ReferenceMark : 0);
        CpuScores =
        [
            Score(L("Benchmark.Cpu.ScoreSingle"), c.ScoreSingle, OfReference(c.ScoreSingle)),
            Score(L("Benchmark.Cpu.ScoreMulti"), c.ScoreMulti, OfReference(c.ScoreMulti)),
            Score(L("Benchmark.Cpu.Score"), c.Score, L("Benchmark.Component.Measured", Date(run.At)) +
                (BenchmarkScoring.IsProvisional(run) ? ", " + L("Benchmark.Provisional.Short") : "")),
        ];
        CpuTopologyText = L("Benchmark.Cpu.ThreadsValue", c.Threads, c.Cores, c.Groups) +
            (c.Hybrid ? ". " + L("Benchmark.Cpu.HybridNote") : c.Smt ? ". " + L("Benchmark.Cpu.SmtNote") : "");

        // P-cores e E-cores só são nomeados quando a medição trouxe mais de uma classe de eficiência
        var classes = c.PerCore.Select(p => p.EfficiencyClass).Distinct().OrderDescending().ToArray();
        var top = c.PerCore.Count == 0 ? 0 : c.PerCore.Max(p => p.Relative);
        var cores = c.PerCore.Select((p, i) => (p.EfficiencyClass, Core: new BenchmarkCore(
            L("Benchmark.Cpu.Core", i, "").Trim(),
            N(p.Relative, 2), string.Join(" / ", p.Threads.Select(t => N(t, 2))), top > 0 ? p.Relative / top : double.NaN))).ToArray();
        CpuPerformanceCores = classes.Length > 1 ? cores.Where(x => x.EfficiencyClass == classes[0]).Select(x => x.Core).ToArray() : [];
        CpuEfficiencyCores = classes.Length > 1 ? cores.Where(x => x.EfficiencyClass != classes[0]).Select(x => x.Core).ToArray() : [];
        CpuUniformCores = classes.Length > 1 ? [] : cores.Select(x => x.Core).ToArray();
    }

    private void RenderGpu()
    {
        var run = _runs.FirstOrDefault(r => r.Gpu is not null && r.Methodology == BenchmarkScoring.Methodology);
        GpuTrend = Trend("gpu");
        GpuEmpty = run is null ? L("Benchmark.Gpu.Empty") : "";
        GpuWarning = run?.Gpu?.AdapterWarning is { } w ? L(w) : "";
        GpuComparison = Comparison(run, "gpu");
        GpuSoftware = run?.Gpu?.Software == true;
        if (run?.Gpu is not { } g) { GpuTiles = []; GpuAdapter = ""; GpuAdapterNote = ""; return; }
        GpuAdapter = g.Renderer;
        GpuAdapterNote = g.Software ? L("Benchmark.Gpu.Software") : L("Benchmark.Component.Measured", Date(run.At));

        BenchmarkTile Scene(string label, double? fps, double reference, string note) => new(label, R(fps), "fps", note,
            (fps ?? double.NaN) / (reference * 2.4), fps is > 0 ? ReferenceMark : 0);
        GpuTiles =
        [
            new(L("Benchmark.Gpu.Score"), g.Software ? "—" : N(g.Score), "",
                g.Software ? L("Benchmark.Gpu.NoScore") : OfReference(g.Score), g.Software ? double.NaN : (g.Score ?? double.NaN) / Scale,
                g.Software ? 0 : ReferenceMark),
            Scene(L("Benchmark.Gpu.Fill"), g.Fill, BenchmarkScoring.GpuRef.Fill, L("Benchmark.Gpu.FillNote")),
            Scene(L("Benchmark.Gpu.Geometry"), g.Geometry, BenchmarkScoring.GpuRef.Geometry, L("Benchmark.Gpu.GeometryNote")),
            new(L("Benchmark.Gpu.Resolution"), g.Resolution, "", L("Benchmark.Gpu.ResolutionNote")),
        ];
    }

    private void RenderMemory()
    {
        var run = Latest("memory");
        MemoryTrend = Trend("memory");
        MemoryEmpty = run is null ? L("Benchmark.Memory.Empty") : "";
        MemoryComparison = Comparison(run, "memory");
        if (run?.Memory is not { } m) { MemoryTiles = []; MemoryBars = []; MemorySetup = ""; return; }
        var r = BenchmarkScoring.MemoryRef;
        MemoryTiles =
        [
            new(L("Benchmark.Memory.Score"), N(m.Score), "", OfReference(m.Score), (m.Score ?? double.NaN) / Scale,
                m.Score is > 0 ? ReferenceMark : 0),
            new(L("Benchmark.Memory.Latency"), N(m.Latency, 1), "ns", L("Benchmark.Memory.LatencyNote")),
        ];
        // as três larguras de banda na mesma escala, cada uma com a própria referência marcada
        var scale = new[] { m.Read ?? 0, m.Write ?? 0, m.Copy ?? 0, r.Read, r.Write, r.Copy }.Max() * 1.05;
        BenchmarkTile Bar(string label, double? value, double reference, string note = "") => new(label, R(value), "GB/s", note,
            (value ?? double.NaN) / scale, value is > 0 ? reference / scale : 0);
        MemoryBars =
        [
            Bar(L("Benchmark.Memory.Read"), m.Read, r.Read, L("Benchmark.Memory.ReadNote")),
            Bar(L("Benchmark.Memory.Write"), m.Write, r.Write),
            Bar(L("Benchmark.Memory.Copy"), m.Copy, r.Copy),
        ];
        MemorySetup = L("Benchmark.Memory.SetupValue", StorageSize.Format((long)m.SizeMb * StorageSize.Mebibyte, Culture), m.Threads) + ". " + L("Benchmark.Component.Measured", Date(run.At));
    }

    private void RenderDisk()
    {
        var run = Latest("disk");
        DiskTrend = Trend("disk");
        DiskEmpty = run is null ? L("Benchmark.Disk.Empty") : "";
        DiskComparison = Comparison(run, "disk");
        if (run?.Disk is not { } d) { DiskRows = []; DiskTiles = []; return; }
        var fastest = d.Tests.Values.Select(x => Math.Max(x.Read ?? 0, x.Write ?? 0)).DefaultIfEmpty(0).Max();
        DiskRows = DiskBenchmark.Tests.Select(t =>
        {
            d.Tests.TryGetValue(t.Key, out var x);
            return new BenchmarkDiskRow(DiskTestName(t.Key), L("Benchmark.Disk.Test." + t.Key), R(x?.Read), R(x?.Write),
                x?.ReadIops is null ? "—" : $"{N(x.ReadIops)} / {N(x.WriteIops)}",
                x?.ReadLatencyUs is null ? "—" : $"{N(x.ReadLatencyUs, 1)} / {N(x.WriteLatencyUs, 1)}",
                fastest > 0 ? (x?.Read ?? double.NaN) / fastest : double.NaN, fastest > 0 ? (x?.Write ?? double.NaN) / fastest : double.NaN);
        }).ToArray();
        DiskTiles =
        [
            new(L("Benchmark.Disk.Score"), N(d.Score), "", OfReference(d.Score), (d.Score ?? double.NaN) / Scale,
                d.Score is > 0 ? ReferenceMark : 0),
            new(L("Benchmark.Disk.Drive"), d.Drive, "", L("Benchmark.Disk.FileSize", StorageSize.Format((long)d.SizeMb * StorageSize.Mebibyte, Culture)) + ". " +
                L("Benchmark.Component.Measured", Date(run.At))),
            new(L("Benchmark.Disk.Written"), StorageSize.Megabytes(d.BytesWritten).ToString("N1", Culture), "MB", L("Benchmark.Disk.WrittenNote")),
        ];
    }

    private void RenderNetwork()
    {
        var run = InternetTestResults.LatestCompatible(_runs);
        NetworkEmpty = run is not null ? "" : L(NetworkTestAuthorized ? "Benchmark.Network.Empty" : "Benchmark.Network.UseExternal");
        NetworkCap = L("Benchmark.Network.Cap", N(NetworkBenchmark.DefaultCapBytes * 2 / 1e6));
        var n = run?.Network;
        NetworkTiles =
        [
            new(L("Benchmark.Network.Down"), R(n?.Down), "Mbps"),
            new(L("Benchmark.Network.Up"), R(n?.Up), "Mbps"),
            new(L("Benchmark.Network.Latency"), N(n?.Latency, 1), "ms", n is null ? "" : L("Benchmark.Network.Jitter", N(n.Jitter, 1))),
        ];
        if (n is null) { NetworkRows = []; return; }
        NetworkRows =
        [
            new(L("Benchmark.Network.Endpoint"), n.Colo is null ? n.Host : $"{n.Host} ({n.Colo})", L("Benchmark.Component.Measured", Date(run!.At))),
            new(L("Benchmark.Network.Downloaded"), $"{N(n.DownBytes / 1e6)} MB"),
            new(L("Benchmark.Network.Uploaded"), $"{N(n.UpBytes / 1e6)} MB"),
            new(L("Benchmark.Network.Data"), $"{N((n.DownBytes + n.UpBytes) / 1e6)} MB"),
        ];
    }

    internal IReadOnlyList<BenchmarkRun> Runs => _runs;
}
