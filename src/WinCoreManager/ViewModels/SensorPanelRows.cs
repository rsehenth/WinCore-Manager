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
    internal SensorRow(string key, HardwareReading reading) => (Key, _reading, _shown) = (key, reading, reading);

    public string Key { get; }

    [ObservableProperty] private HardwareReading _reading;

    /// <summary>
    /// A leitura que a tela desenha: só muda quando algo além do horário muda, então uma amostra igual não refaz o
    /// texto, as cores nem o medidor. <see cref="Reading"/> continua sempre a mais recente.
    /// </summary>
    [ObservableProperty] private HardwareReading _shown;

    partial void OnReadingChanged(HardwareReading value)
    {
        if (value with { Timestamp = Shown.Timestamp } != Shown) Shown = value;
    }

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
    // What a screen reader says for this card.
    public override string ToString() => Localization.PresentationText.Translate(Name, Localization.LocalizationService.Current.Culture);
    /// <summary>Chave da arte 3D do componente, resolvida por tema.</summary>
    public string Art => "SensorArt." + (Id.StartsWith("cpu/", StringComparison.Ordinal) ? "cpu"
        : Id.StartsWith("board/", StringComparison.Ordinal) ? "board"
        : Id == "ram" ? "ram"
        : Id.StartsWith("disk/", StringComparison.Ordinal) ? "disk" : "gpu");

    /// <summary>Ordem na página: os indicadores mais consultados primeiro; a placa-mãe por último.</summary>
    internal static int Rank(SensorGroup group) => group.Id switch
    {
        var id when id.StartsWith("cpu/temperature", StringComparison.Ordinal) => 0,
        var id when id.StartsWith("cpu", StringComparison.Ordinal) => 1,
        var id when id.StartsWith("gpu", StringComparison.Ordinal) => 2,
        "ram" => 3,
        var id when id.StartsWith("disk", StringComparison.Ordinal) => 4,
        _ => 5
    };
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
