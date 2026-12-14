using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.ViewModels;

internal sealed partial class DiskHealthViewModel(DiskHealthService service, ThermalSession? thermal = null) : ObservableObject
{
    private long _readGeneration;
    private int _refreshes;
    private readonly CancellationTokenSource _stopping = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle))]
    private string? _status = LocalizationService.Source("DiskHealth.Loading");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle), nameof(IsEmpty), nameof(Captured))]
    private IReadOnlyList<DiskHealthRow> _disks = [];

    public bool IsEmpty => Disks.Count == 0;

    // Sem discos na tela, o estado aparece no bloco vazio e o subtítulo continua descritivo.
    public string Subtitle => !IsEmpty && Status is { } status ? status : LocalizationService.Source("DiskHealth.Subtitle");

    public string? Captured => Disks.Count == 0 || Disks[0].Device.Fields.FirstOrDefault() is not { } reading
        ? null : LocalizationService.Source("DiskHealth.Captured", reading.Timestamp.ToLocalTime());

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync(true);

    internal void Stop()
    {
        ++_readGeneration;
        _stopping.Cancel();
    }

    internal async Task LoadAsync(bool refresh, CancellationToken cancellationToken = default)
    {
        if (_stopping.IsCancellationRequested || cancellationToken.IsCancellationRequested || (!refresh && _refreshes != 0)) return;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopping.Token);
        var generation = refresh ? ++_readGeneration : _readGeneration;
        if (refresh) _refreshes++;
        if (refresh || Disks.Count == 0)
            Status = LocalizationService.Source("DiskHealth.Loading");
        try
        {
            var report = await service.ReadAsync(refresh, linked.Token);
            if (linked.IsCancellationRequested || generation != _readGeneration) return;
            Disks = report.Disks.Select(disk => new DiskHealthRow(disk) { ThermalState = Classify(disk) }).ToArray();
            Status = Disks.Count != 0 ? null : report.State == ReadingState.NoReading
                ? LocalizationService.Source("DiskHealth.Empty") : HardwareReading.StateLabel(report.State);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or InvalidOperationException)
        {
            if (generation == _readGeneration) Status = LocalizationService.Source("DiskHealth.Timeout");
        }
        finally
        {
            if (refresh) _refreshes--;
        }
    }
}

internal sealed partial class DiskHealthViewModel
{
    private ThermalState? Classify(PhysicalDiskHealth disk)
    {
        if (thermal is null || disk.Thermal is not { } sensor || disk.Sample is not { Celsius: { } celsius, CollectedAt: { } at })
            return null;
        var reading = HardwareReading.Create(sensor.ComponentKey, LocalizationService.Source("Message.Temperature"),
            (double)celsius, disk.Sample.TemperatureSource ?? disk.Sample.Source, at, "°C") with { Thermal = sensor };
        return thermal.ObserveInventory(reading, disk.Device.Name);
    }
}

internal sealed record DiskFact(string Label, string Value, bool Flagged)
{
    public override string ToString() => Localization.PresentationText.Translate(Label, Localization.LocalizationService.Current.Culture) + ": " + Value;
}

internal sealed class DiskHealthRow(PhysicalDiskHealth disk)
{
    public override string ToString() => Model;

    // Contadores mostrados em Manutenção. A lista completa continua em "Mais detalhes".
    private static readonly string[] FactMetrics = ["Wear", "PowerHours", "DataWritten", "MediaErrors", "Reallocated", "Pending", "Uncorrectable"];

    internal HardwareDevice Device => disk.Device;
    internal DiskHealthSample Sample => disk.Sample;
    public string Model => disk.Device.Name;
    public DiskHealthState HealthState => Sample.Health;
    public string Health => StateLabel(HealthState);
    public string BadgeText => !ReadingAvailable && HealthState == DiskHealthState.Unknown
        ? LocalizationService.Source("DiskHealth.Badge.NoData") : Health;
    public string Temperature => Sample.Celsius is { } value ? $"{value} °C" : LocalizationService.Source("DiskHealth.Unavailable");
    public string? TemperatureTooltip => Sample.Celsius.HasValue
        ? string.Join(Environment.NewLine, new[] { Sample.TemperatureSource, Sample.CollectedAt is { } at
            ? LocalizationService.Source("DiskHealth.Captured", at.ToLocalTime()) : null }.OfType<string>())
        : UnavailableReason(Sample.TemperatureState, "Message.TheDeviceDidNotReturnATemperature");
    public string WearTooltip => HasRemaining ? LocalizationService.Source(LifeExplanationKey) : IsMechanical
        ? LocalizationService.Source("DiskHealth.LifeNotReportedHddTip")
        : UnavailableReason(Sample.WearState, "DiskHealth.Note.NoWear");
    public string Remaining => Sample.RemainingLife is { } value ? $"{value}%" : LocalizationService.Source("DiskHealth.LifeNotReported");
    internal string LifeExplanationKey => Sample.WearSource switch
    {
        WindowsSmart.NvmeSource => "DiskHealth.NvmeExplanation",
        WindowsSmart.AtaEnduranceSource => "DiskHealth.AtaExplanation",
        _ => "DiskHealth.Limits",
    };
    public bool IsMechanical => TypeLabel == "HDD";
    public bool ShowsWearMeter => !IsMechanical || HasRemaining;
    public bool ShowsHddLifeNote => IsMechanical && HasNoRemaining;
    public bool HasTemperature => Sample.Celsius.HasValue;
    public ThermalState? ThermalState { get; init; }
    public bool HasNoTemperature => !HasTemperature;
    public bool HasRemaining => Sample.RemainingLife.HasValue;
    public bool HasNoRemaining => !HasRemaining;
    public int RemainingValue => Sample.RemainingLife ?? 0;
    public string Caption => string.Join(" · ", new[] { Field("Message.Type"), Field("Message.Capacity") });
    public string? TypeLabel => Find("Message.Type")?.Value is string type && type is "NVMe" or "SSD SATA" or "SSD" or "HDD" ? type : null;
    public bool HasUnknownType => TypeLabel is null;
    public HardwareReading? Capacity => Find("Message.Capacity") is { State: ReadingState.Available } reading ? reading : null;
    public bool ReadingAvailable => Sample.State == ReadingState.Available;
    public string ReadState => ReadingAvailable
        ? LocalizationService.Source("DiskHealth.ReadingAvailable") : HardwareReading.StateLabel(Sample.State);
    public string? PredictionStatus => Sample.FailurePrediction is { } prediction
        ? LocalizationService.Source(prediction switch
        {
            { State: ReadingState.Available, PredictsFailure: true } => "DiskHealth.Prediction.Failure",
            { State: ReadingState.Available, PredictsFailure: false } => "DiskHealth.Prediction.NoFailure",
            { State: ReadingState.Unsupported } => "DiskHealth.Prediction.Unsupported",
            { State: ReadingState.Error } => "DiskHealth.Prediction.Error",
            { State: ReadingState.Restricted or ReadingState.TimedOut } => "DiskHealth.Prediction.Error",
            _ => "DiskHealth.Prediction.Unavailable",
        })
        : null;

    public string? Volumes
    {
        get
        {
            var letters = (Device.Children ?? []).SelectMany(part => part.Children ?? [])
                .Where(volume => volume.Name.StartsWith("Volume ", StringComparison.Ordinal))
                .Select(volume => volume.Name["Volume ".Length..]).Where(letter => letter.Length == 2)
                .Distinct().ToArray();
            return letters.Length == 0 ? null : LocalizationService.Source("DiskHealth.Volumes", string.Join(", ", letters));
        }
    }

    public string? Note => HealthState is DiskHealthState.Attention or DiskHealthState.Critical
        ? LocalizationService.Source("DiskHealth.Note.Backup")
        : Sample.UnavailableReason is { } reason ? LocalizationService.Source(reason)
        : !ReadingAvailable ? ReadState
        : PredictionStatus is { } prediction && Sample.FailurePrediction?.State != ReadingState.Available ? prediction
        : null;
    public bool HasNote => Note is not null;
    // Contador ausente aparece como "Indisponível": ausência de leitura nunca vira disco saudável.
    public bool HasNoPowerHours => Sample.Metrics.All(metric => metric.Label != "PowerHours" || metric.Raw == "—" ||
        metric.Raw.StartsWith("0x", StringComparison.Ordinal));

    public IReadOnlyList<DiskFact> Facts
    {
        get
        {
            var facts = new List<DiskFact>();
            // Só quando acrescenta algo à plaqueta de tipo (ex.: HDD em USB; não "NVMe" duas vezes).
            if (Find("Interface") is { State: ReadingState.Available } bus && TypeLabel?.Contains(bus.Display, StringComparison.Ordinal) != true)
                facts.Add(new(LocalizationService.Source("DiskHealth.Interface"), bus.Display, false));
            foreach (var key in FactMetrics.Where(key => key != "Wear" || Sample.WearSource == WindowsSmart.AtaEnduranceSource))
            {
                // Valores ausentes ("—") e contadores ATA sem interpretação confirmada (hexadecimal) ficam só nos detalhes.
                if (Sample.Metrics.FirstOrDefault(metric => metric.Label == key) is { } metric &&
                    metric.Raw != "—" && !metric.Raw.StartsWith("0x", StringComparison.Ordinal))
                    facts.Add(new(LocalizationService.Source($"DiskHealth.Metric.{key}"), metric.Raw,
                        metric.Condition is DiskHealthState.Attention or DiskHealthState.Critical));
            }
            return facts;
        }
    }

    internal string Field(string key) => Find(key)?.Display ?? LocalizationService.Source("DiskHealth.Unavailable");

    private HardwareReading? Find(string key) => Device.Fields
        .FirstOrDefault(field => field.Label == LocalizationService.Source(key));

    internal static string StateLabel(DiskHealthState state) => LocalizationService.Source($"DiskHealth.State.{state}");

    private static string UnavailableReason(ReadingState state, string noValueKey) => state switch
    {
        ReadingState.Restricted or ReadingState.Error or ReadingState.TimedOut => HardwareReading.StateLabel(state),
        _ => LocalizationService.Source(noValueKey)
    };
}
