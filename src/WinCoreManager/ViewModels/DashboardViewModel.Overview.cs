using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.ViewModels;

/// <summary>Medidor do painel. <see cref="Percent"/> = NaN quando não há leitura: nunca um número inventado.</summary>
public sealed record DashboardGauge(string Label, string IconKey, double Percent, string Value, string Detail)
{
    public override string ToString() => Localization.PresentationText.Translate(Label, Localization.LocalizationService.Current.Culture) + ": " + Localization.PresentationText.Translate(Value, Localization.LocalizationService.Current.Culture);
}

// Visão geral: reaproveita a sessão de Sensores e o inventário de Meu Computador, sem coletores próprios.
public partial class DashboardViewModel
{
    public SensorPanelViewModel? Sensors { get; private set; }
    public HardwareViewModel? Hardware { get; private set; }

    internal Action<string>? OpenPageRequested { get; set; }

    internal Func<(long Total, long Free, string Root)?> SystemVolume { get; set; } = ReadSystemVolume;

    private readonly ObservableCollection<DashboardGauge> _gaugeItems = [];
    [ObservableProperty] private IReadOnlyList<DashboardGauge> _gauges = [];

    internal void Attach(SensorPanelViewModel sensors, HardwareViewModel hardware)
    {
        Sensors = sensors;
        Hardware = hardware;
        sensors.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SensorPanelViewModel.Groups)) UpdateGauges();
        };
        UpdateGauges();
    }

    /// <summary>Lê o inventário uma única vez; Meu Computador usa o mesmo resultado.</summary>
    internal void EnsureInventory()
    {
        if (Hardware is { IsReading: false } hardware && hardware.Sections.Count == 0 && hardware.RefreshCommand.CanExecute(null))
            hardware.RefreshCommand.Execute(null);
    }

    [RelayCommand]
    private void OpenPage(string page) => OpenPageRequested?.Invoke(page);

    // Carrossel manual do card de desempenho: 0 = tempo real, 1 = estimativa, 2 = último benchmark.
    public BenchmarkViewModel? Benchmark { get; internal set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(PerformancePageText))] private int _performancePage;

    public string PerformancePageText => $"{PerformancePage + 1}/3";

    [RelayCommand]
    private void PreviousPerformance() => PerformancePage = (PerformancePage + 2) % 3;

    [RelayCommand]
    private void NextPerformance() => PerformancePage = (PerformancePage + 1) % 3;

    // Só leitura local (histórico, hardware e volumes), uma vez; nenhum teste é iniciado.
    partial void OnPerformancePageChanged(int value)
    {
        if (value > 0 && Benchmark is { IsLoaded: false } benchmark && benchmark.LoadCommand.CanExecute(null))
            benchmark.LoadCommand.Execute(null);
    }

    private void UpdateGauges()
    {
        var groups = Sensors?.Groups ?? [];
        var cpu = groups.FirstOrDefault(group => group.Id == "cpu/system");
        var package = groups.Where(group => group.Id.StartsWith("cpu/temperature", StringComparison.Ordinal))
            .SelectMany(group => group.Readings).FirstOrDefault(reading => reading.Unit == "°C");
        var ram = groups.FirstOrDefault(group => group.Id == "ram");
        var graphics = groups.Where(group => group.Id != "cpu/system" && group.Id != "ram"
            && !group.Id.StartsWith("cpu/", StringComparison.Ordinal) && !group.Id.StartsWith("disk/", StringComparison.Ordinal)).ToArray();
        var gpu = graphics.FirstOrDefault(group => group.Readings.Any(reading => reading.Percentage.HasValue)) ?? graphics.FirstOrDefault();
        var gpuTemperature = gpu?.Readings.FirstOrDefault(reading => reading.Unit == "°C");

        UpdateGauge(0, Gauge("CPU", "Icon.Cpu", Load(cpu), Temperature(package)));
        UpdateGauge(1, Gauge("RAM", "Icon.Ram", Load(ram), ram?.Readings.FirstOrDefault(reading => reading.Unit == "B") is { Value: ulong free }
            ? LocalizationService.Source("Dashboard.Free", HardwareReading.FormatBytes(free, LocalizationService.SourceCulture)) : ""));
        UpdateGauge(2, Gauge("GPU", "Icon.Gpu", Load(gpu), Temperature(gpuTemperature)));
        UpdateGauge(3, DiskGauge());
        Gauges = _gaugeItems;

        // Rotulado para "Acesso restrito" não parecer referir-se ao uso mostrado no medidor.
        static string Temperature(HardwareReading? reading) =>
            reading is null ? "" : LocalizationService.Source("Dashboard.Temperature", reading.Display);

        static double Load(SensorGroup? group) =>
            group?.Readings.FirstOrDefault(reading => reading.Percentage.HasValue)?.Percentage ?? double.NaN;
    }

    // Item replacement lets WPF reuse the presenter and keeps the accessible name from DashboardGauge.
    private void UpdateGauge(int index, DashboardGauge gauge)
    {
        if (_gaugeItems.Count == index)
            _gaugeItems.Add(gauge);
        else if (_gaugeItems[index] != gauge)
            _gaugeItems[index] = gauge;
    }

    private static DashboardGauge Gauge(string label, string icon, double percent, string detail) =>
        new(label, icon, percent, double.IsNaN(percent) ? "—" : string.Create(LocalizationService.Current.Culture, $"{percent:0}%"),
            detail.Length == 0 && double.IsNaN(percent) ? LocalizationService.Source("Message.NoReading") : detail);

    // Espaço ocupado do volume do Windows; não confundir com a vida útil do SSD.
    private DashboardGauge DiskGauge()
    {
        var volume = SystemVolume();
        if (volume is not { Total: > 0 } info)
            return Gauge(LocalizationService.Source("Dashboard.Disk"), "Icon.Disk", double.NaN, "");
        var used = info.Total - info.Free;
        return Gauge(LocalizationService.Source("Dashboard.DiskUsed", info.Root), "Icon.Disk", 100d * used / info.Total,
            LocalizationService.Source("Dashboard.DiskSpace", Size(used), Size(info.Total)));

        static string Size(long bytes) => HardwareReading.FormatBytes((ulong)bytes, LocalizationService.SourceCulture);
    }

    private static (long, long, string)? ReadSystemVolume()
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
            return (drive.TotalSize, drive.TotalFreeSpace, drive.Name.TrimEnd('\\'));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}
