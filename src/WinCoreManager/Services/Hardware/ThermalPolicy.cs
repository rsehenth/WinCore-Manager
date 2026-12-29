using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.Hardware;

public enum ThermalLevel { Unknown, Low, Normal, Elevated, Critical }
public enum ThermalPart { Cpu, Gpu, Storage }
public enum StorageMedia { Unknown, Ssd, Hdd }

/// <summary>
/// Sensor de temperatura absoluta que o WinCore sabe classificar, com as faixas já resolvidas pelo provedor.
/// Leitura sem este descritor fica neutra: não há base para classificá-la.
/// </summary>
public sealed record ThermalSensor(string ComponentKey, string Key, ThermalPart Part, double ElevatedAt, double CriticalAt)
{
    /// <summary>Limit the component itself reported. Null when the bands above are only the WinCore defaults.</summary>
    internal double? DeviceLimit { get; init; }
}

/// <summary>Alertas preventivos do WinCore. Não são limites de desligamento nem do benchmark.</summary>
internal static class ThermalPolicy
{
    private const double LowBelow = 20;
    private const double Hysteresis = 2;
    private const double Band = 10;

    internal static ThermalSensor Cpu(string componentKey, string label, double? tjMax) =>
        Create(componentKey, $"{componentKey}|{label}", ThermalPart.Cpu,
            tjMax is >= 60 and <= 125 ? Math.Min(90, tjMax.Value - 5) : 90) with { DeviceLimit = tjMax is >= 60 and <= 125 ? tjMax : null };

    internal static ThermalSensor Gpu(string componentKey, string label, int? maxOperating, int? slowdown) =>
        Create(componentKey, $"{componentKey}|{label}", ThermalPart.Gpu,
            maxOperating is >= 60 and <= 125 ? maxOperating.Value - 3 : slowdown is >= 60 and <= 125 ? slowdown.Value - 5 : 90)
            with { DeviceLimit = maxOperating is >= 60 and <= 125 ? maxOperating : slowdown is >= 60 and <= 125 ? slowdown : null };

    internal static ThermalSensor? Storage(string componentKey, string sensorKey, StorageMedia media, int? warning, int? critical)
    {
        double? at = warning is >= 40 and <= 125 ? warning : critical is >= 45 and <= 125 ? critical - 5
            : media switch { StorageMedia.Ssd => 70, StorageMedia.Hdd => 60, _ => null };
        return at is { } value ? Create(componentKey, sensorKey, ThermalPart.Storage, value)
            with { DeviceLimit = warning is >= 40 and <= 125 ? warning : critical is >= 45 and <= 125 ? critical : null } : null;
    }

    internal static ThermalSensor? Disk(string? serial, uint number, StorageMedia media, DiskTemperatureResult? native)
    {
        var key = DiskKey(serial, number);
        return Storage(key, key + "|0", media, native?.WarningLimit, native?.CriticalLimit);
    }

    /// <summary>Identidade da unidade só em memória: o número de série não é guardado.</summary>
    internal static string DiskKey(string? serial, uint number) => serial is null
        ? $"disk/n{number}" : $"disk/{serial.GetHashCode(StringComparison.OrdinalIgnoreCase):x8}";

    /// <summary>Sobe de faixa na hora; só desce após recuar <see cref="Hysteresis"/> graus.</summary>
    internal static ThermalLevel Classify(ThermalSensor sensor, double celsius, ThermalLevel previous)
    {
        // Zero, negativos e preenchimentos (127, 255) não são temperaturas absolutas confiáveis.
        if (!(celsius is > 0 and <= 125)) return ThermalLevel.Unknown;
        bool Reaches(double at, ThermalLevel level) => celsius >= at || (previous >= level && celsius > at - Hysteresis);
        return Reaches(sensor.CriticalAt, ThermalLevel.Critical) ? ThermalLevel.Critical
            : Reaches(sensor.ElevatedAt, ThermalLevel.Elevated) ? ThermalLevel.Elevated
            : celsius < LowBelow ? ThermalLevel.Low : ThermalLevel.Normal;
    }

    private static ThermalSensor Create(string componentKey, string key, ThermalPart part, double criticalAt) =>
        new(componentKey, key, part, criticalAt - Band, criticalAt);
}

/// <summary>Condição atual de uma leitura e o alerta já registrado para o mesmo sensor.</summary>
public sealed record ThermalState(ThermalLevel Level, ThermalAlert? Alert)
{
    public bool HasAlert => Alert is not null;
    public LocalizedMessages Label => new(Level is ThermalLevel.Unknown or ThermalLevel.Normal ? "" : $"Sensors.Thermal.{Level}");
    public LocalizedMessages Tip => new(
        Level == ThermalLevel.Unknown ? "Sensors.Thermal.Unclassified" : $"Sensors.Thermal.{Level}",
        Alert is null ? "" : Level == ThermalLevel.Critical ? "Sensors.Thermal.NowCritical" : "Sensors.Thermal.Past",
        Alert is null ? "" : $"Sensors.Thermal.Guide.{Alert.Part}");
}

/// <summary>Um alerta por componente, atualizado no lugar para não perder o foco da interface.</summary>
public sealed partial class ThermalAlert : ObservableObject
{
    internal ThermalAlert(string componentKey, string component, ThermalPart part) =>
        (ComponentKey, Component, Part) = (componentKey, component, part);

    public string ComponentKey { get; }
    public string Component { get; }
    public ThermalPart Part { get; }
    internal Dictionary<string, string> Sensors { get; } = [];
    internal string PeakSensor { get; set; } = "";
    public string SensorNames => string.Join(" · ", Sensors.Values.Distinct());
    public LocalizedMessages Status => new(ActiveNow ? "Sensors.Thermal.NowCritical" : "Sensors.Thermal.Past");
    public LocalizedMessages Guidance => new($"Sensors.Thermal.Guide.{Part}");
    public LocalizedMessages Help => new(ActiveNow ? "Sensors.Thermal.NowCritical" : "Sensors.Thermal.Past",
        $"Sensors.Thermal.Guide.{Part}");
    public bool HasCurrent => Current.HasValue;

    [ObservableProperty] private double _peak;
    [ObservableProperty] private DateTime _peakAt;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCurrent))] private double? _current;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Status), nameof(Help))] private bool _activeNow;

    internal void AddSensor(string key, string label)
    {
        if (Sensors.TryAdd(key, label)) OnPropertyChanged(nameof(SensorNames));
    }
}

/// <summary>
/// Memória da sessão do aplicativo: sobrevive à página, ao ViewModel e à coleta, e termina com o processo.
/// Usada somente na thread da interface. Apenas informa; nenhuma ação no Windows ou no hardware.
/// </summary>
public sealed class ThermalSession
{
    // Disco é relido a cada 45 s; acima disso a leitura não descreve o momento atual.
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(2);
    private Dictionary<string, (ThermalLevel Level, double Value)> _current = [];

    private readonly Dictionary<string, (ThermalLevel Level, double Value)> _inventory = [];

    public ObservableCollection<ThermalAlert> Alerts { get; } = [];

    public IReadOnlyList<SensorGroup> Annotate(IReadOnlyList<SensorGroup> groups, DateTimeOffset now)
    {
        var previous = _current;
        _current = [];
        var ambiguousComponents = groups.GroupBy(group => group.Id, StringComparer.Ordinal)
            .Where(duplicates => duplicates.Skip(1).Any())
            .SelectMany(duplicates => duplicates.SelectMany(group =>
                group.Readings.Concat(group.CpuCoreReadings).Concat(group.TechnicalReadings)
                    .Select(reading => reading.Thermal?.ComponentKey).OfType<string>().Distinct(StringComparer.Ordinal))
                .GroupBy(component => component, StringComparer.Ordinal)
                .Where(component => component.Skip(1).Any()).Select(component => component.Key))
            .ToHashSet(StringComparer.Ordinal);
        var result = groups.Select(group =>
        {
            IReadOnlyList<HardwareReading> Map(IReadOnlyList<HardwareReading> readings) => readings.Select(reading =>
                reading.Thermal is { } sensor && ambiguousComponents.Contains(sensor.ComponentKey)
                    ? reading with { ThermalState = new(ThermalLevel.Unknown, null) }
                    : Observe(reading, group.Name, now, previous)).ToArray();
            return group with
            {
                Readings = Map(group.Readings),
                CpuCoreReadings = Map(group.CpuCoreReadings),
                TechnicalReadings = Map(group.TechnicalReadings)
            };
        }).ToArray();
        Refresh();
        return result;
    }

    /// <summary>Leitura avulsa, como a do cartão de saúde dos discos, na mesma identidade de sensor.</summary>
    internal ThermalState? ObserveInventory(HardwareReading reading, string component)
    {
        var observed = Observe(reading, component, reading.Timestamp, _inventory, _inventory);
        Refresh();
        return observed.ThermalState;
    }

    internal ThermalState? Observe(HardwareReading reading, string component, DateTimeOffset now)
    {
        var observed = Observe(reading, component, now, _current);
        Refresh();
        return observed.ThermalState;
    }

    /// <summary>Monitoramento parado: não há temperatura atual, os registros continuam.</summary>
    internal void Interrupt()
    {
        _current = [];
        Refresh();
    }

    private HardwareReading Observe(HardwareReading reading, string component, DateTimeOffset now,
        Dictionary<string, (ThermalLevel Level, double Value)> previous,
        Dictionary<string, (ThermalLevel Level, double Value)>? inventory = null)
    {
        if (reading.Unit != "°C") return reading;
        // Temperatura sem descritor continua neutra, mas a interface informa que não há classificação.
        if (reading.Thermal is not { } sensor) return reading with { ThermalState = new(ThermalLevel.Unknown, null) };
        var alert = Alerts.FirstOrDefault(entry => entry.ComponentKey == sensor.ComponentKey);
        var level = ThermalLevel.Unknown;
        if (reading is { State: ReadingState.Available, Value: double celsius } && now - reading.Timestamp <= MaxAge)
        {
            level = ThermalPolicy.Classify(sensor, celsius, previous.GetValueOrDefault(sensor.Key).Level);
            if (level != ThermalLevel.Unknown)
            {
                (inventory ?? _current)[sensor.Key] = (level, celsius);
                // A histerese mantém a cor, mas só um valor que atinge o limite abre o alerta.
                if (alert is null && celsius >= sensor.CriticalAt)
                    Alerts.Add(alert = new(sensor.ComponentKey, component, sensor.Part));
                if (alert is not null && (celsius >= sensor.CriticalAt || alert.Sensors.ContainsKey(sensor.Key)))
                {
                    alert.AddSensor(sensor.Key, reading.Label);
                    if (celsius > alert.Peak)
                    {
                        alert.Peak = celsius;
                        alert.PeakAt = reading.Timestamp.LocalDateTime;
                        alert.PeakSensor = sensor.Key;
                    }
                }
            }
        }
        return reading with { ThermalState = new(level, alert?.Sensors.ContainsKey(sensor.Key) == true ? alert : null) };
    }

    private void Refresh()
    {
        foreach (var alert in Alerts)
        {
            alert.Current = _current.TryGetValue(alert.PeakSensor, out var entry) ? entry.Value : null;
            alert.ActiveNow = alert.Sensors.Keys.Any(key => _current.GetValueOrDefault(key).Level == ThermalLevel.Critical);
        }
    }
}
