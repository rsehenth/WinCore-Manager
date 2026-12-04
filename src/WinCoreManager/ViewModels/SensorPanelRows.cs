using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.ViewModels;

/// <summary>
/// Linha de leitura com identidade estável: o mesmo sensor atualiza esta linha a cada amostra, sem recriar o controle.
/// A chave vem do identificador do componente, do rótulo e da unidade, com a ocorrência para rótulos repetidos.
/// </summary>
public sealed partial class SensorRow : ObservableObject
{
    internal SensorRow(string key, HardwareReading reading) => (Key, _reading) = (key, reading);

    public string Key { get; }

    [ObservableProperty] private HardwareReading _reading;

    /// <summary>Grupo a que a linha pertence; usado só para escolher o foco quando o sensor desaparece.</summary>
    public SensorGroupRow? Group { get; internal set; }

    public override string ToString() => Reading.ToString();
}

/// <summary>
/// Cartão de sensores com a mesma identidade entre amostras: grupos e linhas são atualizados no lugar,
/// então o foco do teclado e o tooltip permanecem no mesmo controle.
/// </summary>
public sealed partial class SensorGroupRow : ObservableObject
{
    internal SensorGroupRow(SensorGroup group)
    {
        Id = group.Id;
        Name = group.Name;
        Readings.CollectionChanged += OnReadingsChanged;
        CpuCoreReadings.CollectionChanged += OnReadingsChanged;
        TechnicalReadings.CollectionChanged += OnReadingsChanged;
        Apply(group);
    }

    public string Id { get; }
    [ObservableProperty] private string _name;
    [ObservableProperty] private string _condition = "Unknown";
    [ObservableProperty] private string _conditionLabel = "";

    public ObservableCollection<SensorRow> Readings { get; } = [];
    public ObservableCollection<SensorRow> CpuCoreReadings { get; } = [];
    public ObservableCollection<SensorRow> TechnicalReadings { get; } = [];

    public bool HasCpuCoreReadings => CpuCoreReadings.Count > 0;
    public bool HasTechnicalReadings => TechnicalReadings.Count > 0;
    public int CpuCoreCount => CpuCoreReadings.Count;

    private void OnReadingsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasCpuCoreReadings));
        OnPropertyChanged(nameof(HasTechnicalReadings));
        OnPropertyChanged(nameof(CpuCoreCount));
    }

    /// <summary>Aplica a amostra atual sem trocar os objetos de grupo e de linha já exibidos.</summary>
    internal void Apply(SensorGroup group)
    {
        Name = group.Name;
        Condition = group.Condition;
        ConditionLabel = group.ConditionLabel;
        Reconcile(Readings, group.Readings, this);
        Reconcile(CpuCoreReadings, group.CpuCoreReadings, this);
        Reconcile(TechnicalReadings, group.TechnicalReadings, this);
    }

    /// <summary>Reaproveita as linhas existentes do mesmo sensor e atualiza só a leitura.</summary>
    internal static void Reconcile(ObservableCollection<SensorRow> rows, IReadOnlyList<HardwareReading> readings, SensorGroupRow group)
    {
        var available = new Dictionary<string, Queue<SensorRow>>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (!available.TryGetValue(row.Key, out var queue)) available[row.Key] = queue = new();
            queue.Enqueue(row);
        }

        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var next = new List<SensorRow>(readings.Count);
        foreach (var reading in readings)
        {
            var identity = $"{reading.ComponentId}\u001f{reading.Label}\u001f{reading.Unit}";
            var occurrence = seen.TryGetValue(identity, out var count) ? count : 0;
            seen[identity] = occurrence + 1;
            var key = $"{identity}\u001f{occurrence}";
            if (available.TryGetValue(key, out var queue) && queue.Count > 0)
            {
                var row = queue.Dequeue();
                row.Reading = reading;
                row.Group = group;
                next.Add(row);
            }
            else
            {
                next.Add(new SensorRow(key, reading) { Group = group });
            }
        }

        Merge(rows, next);
    }

    /// <summary>Mesmo cartão para o mesmo identificador; a ordem e a presença acompanham a amostra.</summary>
    internal static void Reconcile(ObservableCollection<SensorGroupRow> rows, IReadOnlyList<SensorGroup> groups)
    {
        var existing = new Dictionary<string, SensorGroupRow>(StringComparer.Ordinal);
        var ambiguous = groups.GroupBy(group => group.Id, StringComparer.Ordinal)
            .Where(group => group.Skip(1).Any()).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (!ambiguous.Contains(row.Id) && !existing.TryAdd(row.Id, row))
                ambiguous.Add(row.Id);
        }

        var next = new List<SensorGroupRow>(groups.Count);
        foreach (var group in groups)
        {
            if (!ambiguous.Contains(group.Id) && existing.TryGetValue(group.Id, out var row)) row.Apply(group);
            else row = new SensorGroupRow(group);
            next.Add(row);
        }

        Merge(rows, next);
    }

    /// <summary>Remove o que desapareceu e reordena o que ficou, sem recriar os controles.</summary>
    private static void Merge<T>(ObservableCollection<T> rows, List<T> next) where T : class
    {
        for (var i = rows.Count - 1; i >= 0; i--)
        {
            if (!next.Contains(rows[i])) rows.RemoveAt(i);
        }
        for (var i = 0; i < next.Count; i++)
        {
            if (i < rows.Count && ReferenceEquals(rows[i], next[i])) continue;
            var index = rows.IndexOf(next[i]);
            if (index < 0) rows.Insert(i, next[i]);
            else rows.Move(index, i);
        }
    }
}
