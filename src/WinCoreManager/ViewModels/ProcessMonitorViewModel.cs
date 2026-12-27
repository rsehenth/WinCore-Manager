using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.ProcessMonitor;

namespace WinCoreManager.ViewModels;

public sealed partial class ProcessRow : ObservableObject
{
    private FileMetadata? _file;
    private string? _displayName, _protection;
    private Identification? _identity;
    private bool? _guarded;
    private string? _appGroup;
    private ProcessIdentity _groupRoot;
    internal ProcessSample Sample { get; private set; }
    internal CpuWindow Window { get; } = new();
    internal FileMetadata? File
    {
        get => _file;
        set { _file = value; ResetCaches(keepDisplayName: true); }
    }
    public bool Exited { get; internal set; }
    public int Pid => Sample.Id.Pid;
    public string Executable => Sample.Executable;
    // Name, identity and protection are derived from catalogue lookups. They are cached per row and rebuilt only when
    // their inputs change, because sorting, filtering and every binding read would otherwise repeat the lookups.
    public string DisplayName => _displayName ??= ProcessKnowledge.Find(Executable) is { } profile &&
        ProcessKnowledge.MatchesPath(profile, Sample.Path) && Identity != Identification.Incompatible
        ? profile.Name : File?.Description ?? FriendlyExecutableName(Executable);
    private static string FriendlyExecutableName(string executable) =>
        executable.Length > 4 && executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? executable[..^4] : executable;
    internal Identification Identity => _identity ??= ProcessKnowledge.Identify(Executable, Sample.Path, File);
    [ObservableProperty] private ImageSource? _icon;
    internal bool IconAttempted { get; set; }
    public double? Cpu => Sample.Cpu;
    public double? Gpu => Sample.Gpu;
    public ulong? Ram => Sample.PrivateWorkingSet;
    public ulong? WorkingSet => Sample.WorkingSet;
    public double? Io => Sample.IoRate;
    public string CpuText => ProcessMonitorViewModel.Percent(Cpu);
    private string? _gpuStatus;
    public string GpuText => Gpu.HasValue ? ProcessMonitorViewModel.Percent(Gpu) : ProcessMonitorViewModel.L(_gpuStatus ?? "Metric.Waiting");
    public string RamText => ProcessMonitorViewModel.Bytes(Ram);
    public string WorkingSetText => ProcessMonitorViewModel.Bytes(WorkingSet);
    public string IoText => ProcessMonitorViewModel.Bytes(Io, true);
    public bool IsHung => !Exited && Sample.Responding == false;
    public string StateGlyph => Exited ? "\uE711" : IsHung ? "\uE7BA" : "";
    public string State => ProcessMonitorViewModel.L(Exited ? "Exited" : Sample.Responding switch
    {
        false => "Hung", true => "Responsive", _ => "Unavailable"
    });
    internal bool Guarded => _guarded ??= ProcessActions.ProtectedExecutable(Executable) ||
        ProcessKnowledge.IsWindowsPath(Sample.Path) || Sample.Protection != ProcessProtection.Candidate;
    public string ProtectionGlyph => Guarded ? "\uE72E" : "";
    public string Protection => _protection ??= ProcessMonitorViewModel.L("Protection." +
        (ProcessActions.ProtectedExecutable(Executable) || ProcessKnowledge.IsWindowsPath(Sample.Path)
            ? ProcessProtection.Protected : Sample.Protection));
    public string ProtectionExplanation => ProcessMonitorViewModel.L("Protection.Explain." +
        (ProcessActions.ProtectedExecutable(Executable) || ProcessKnowledge.IsWindowsPath(Sample.Path)
            ? ProcessProtection.Protected : Sample.Protection));
    public string AppGroup => _appGroup ??= Sample.Path is not null && Sample.Session is not null && GroupRoot != default
        ? $"{Executable} · PID {GroupRoot.Pid}"
        : $"{Executable} · PID {Pid}";
    internal ProcessIdentity GroupRoot
    {
        get => _groupRoot;
        set { _groupRoot = value; _appGroup = null; }
    }
    internal ProcessRow(ProcessSample sample) => Sample = sample;

    private void ResetCaches(bool keepDisplayName = false)
    {
        if (!keepDisplayName) _displayName = null;
        _protection = _appGroup = null;
        _identity = null;
        _guarded = null;
    }

    internal void Apply(ProcessSample sample, string? gpuStatus = null)
    {
        Window.Push(sample.Cpu);
        if (Sample == sample && !Exited) return;
        var old = Sample;
        Sample = sample;
        if (Exited || old.Responding != sample.Responding) { OnPropertyChanged(nameof(State)); OnPropertyChanged(nameof(IsHung)); OnPropertyChanged(nameof(StateGlyph)); }
        Exited = false;
        if (old.Path != sample.Path)
        {
            IconAttempted = false;
            Icon = null;
        }
        if (old.Path != sample.Path || old.Protection != sample.Protection)
        {
            ResetCaches();
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(Protection));
            OnPropertyChanged(nameof(ProtectionGlyph));
            OnPropertyChanged(nameof(ProtectionExplanation));
        }
        if (old.Cpu != sample.Cpu) { OnPropertyChanged(nameof(Cpu)); OnPropertyChanged(nameof(CpuText)); }
        if (old.Gpu != sample.Gpu) OnPropertyChanged(nameof(Gpu));
        if (old.Gpu != sample.Gpu || _gpuStatus != gpuStatus)
        {
            _gpuStatus = gpuStatus;
            OnPropertyChanged(nameof(GpuText));
        }
        if (old.PrivateWorkingSet != sample.PrivateWorkingSet) { OnPropertyChanged(nameof(Ram)); OnPropertyChanged(nameof(RamText)); }
        if (old.WorkingSet != sample.WorkingSet) { OnPropertyChanged(nameof(WorkingSet)); OnPropertyChanged(nameof(WorkingSetText)); }
        if (old.IoRate != sample.IoRate) { OnPropertyChanged(nameof(Io)); OnPropertyChanged(nameof(IoText)); }
    }

    internal void NotifyDisplay()
    {
        ResetCaches(keepDisplayName: true);
        OnPropertyChanged(string.Empty);
    }
}

public sealed partial class ProcessMetric(string label, string accent = "AccentBrush", string symbol = "gauge", bool hasPercentScale = true, bool shown = true) : ObservableObject
{
    public string Label => ProcessMonitorViewModel.L(label);
    // What a screen reader says for this card.
    public override string ToString() => $"{Label}: {Value}";
    public string Accent { get; } = accent;
    public string Symbol { get; } = symbol;
    public bool HasPercentScale { get; } = hasPercentScale;
    [ObservableProperty] private bool _shown = shown;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Number), nameof(Unit), nameof(Details))]
    private string _value = ProcessMonitorViewModel.L("Unavailable");
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Number), nameof(Unit))] private bool _available;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Details))] private string? _context;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Details))] private string? _summary;
    [ObservableProperty] private double?[] _samples = [];
    /// <summary>Second series of the card chart (bytes sent); empty for percent metrics.</summary>
    [ObservableProperty] private double?[] _sentSamples = [];
    /// <summary>Big value of the card when it differs from <see cref="Value"/> (memory in GB, receive rate).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Number), nameof(Unit))] private string? _headline;
    [ObservableProperty] private string? _caption;
    [ObservableProperty] private string? _aside1;
    [ObservableProperty] private string? _aside2;
    [ObservableProperty] private string? _footer;
    internal SampleHistory History { get; } = new();
    internal SampleHistory SentHistory { get; } = new();
    internal string? PeakText { get; private set; }
    public double ChartMaximum => HasPercentScale ? 100 : double.NaN;
    public string Number => Split().Number;
    public string Unit => Split().Unit;
    public string Details => string.Join(Environment.NewLine,
        new[] { Label, Value, Context, Summary, SeriesNote }.Where(line => !string.IsNullOrEmpty(line)));
    private (string Number, string Unit) Split()
    {
        var text = Available && Headline is { } headline ? headline : Value;
        return text.EndsWith('%') ? (text[..^1], "%") : Helpers.ReadingValue.Split(text);
    }
    private string? _deviceId;
    private string _missing = "Metric.Waiting";
    private bool _deviceChanged;
    public DateTimeOffset? FirstSampleAt { get; private set; }
    public DateTimeOffset? LastSampleAt { get; private set; }
    /// <summary>Accessible name of the expand button, e.g. "Expand CPU chart".</summary>
    public string? ExpandName => HasPercentScale ? ProcessMonitorViewModel.L("ExpandChart." + label) : null;
    /// <summary>Shown while the chart holds only the series started after the monitored device changed.</summary>
    public string? SeriesNote => _deviceChanged ? ProcessMonitorViewModel.L("ChartDeviceChanged") : null;
    internal void SetDevice(string? id)
    {
        if (id is null || id == _deviceId) return;
        // Never mix devices: a new device starts a new series, and the first assignment is not a change.
        SetDeviceChanged(_deviceId is not null);
        _deviceId = id;
        History.Reset();
        Samples = [];
        Summary = PeakText = null;
        FirstSampleAt = LastSampleAt = null;
        OnPropertyChanged(nameof(FirstSampleAt));
        OnPropertyChanged(nameof(LastSampleAt));
    }
    private void SetDeviceChanged(bool value)
    {
        if (_deviceChanged == value) return;
        _deviceChanged = value;
        OnPropertyChanged(nameof(SeriesNote));
    }
    internal void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(ExpandName));
        OnPropertyChanged(nameof(SeriesNote));
        OnPropertyChanged(nameof(Details));
        if (!HasPercentScale) return;
        Value = History.Current is { } current ? ProcessMonitorViewModel.Percent(current) : ProcessMonitorViewModel.L(_missing);
        var count = 0;
        double sum = 0, max = double.NegativeInfinity;
        foreach (var sample in Samples)
        {
            if (sample is not { } value) continue;
            count++;
            sum += value;
            max = Math.Max(max, value);
        }
        Summarize(count, sum, max);
    }

    private void Summarize(int count, double sum, double max)
    {
        Summary = count == 0 ? null : LocalizationService.Current.Format("ProcessMonitor.SampleSummary",
            count, ProcessMonitorViewModel.Percent(sum / count), ProcessMonitorViewModel.Percent(max));
        PeakText = count == 0 ? null : LocalizationService.Current.Format("ProcessMonitor.Card.AvgPeak",
            ProcessMonitorViewModel.Percent(sum / count), ProcessMonitorViewModel.Percent(max));
    }

    /// <summary>Network history: both series advance together, and a missing rate breaks the lines instead of becoming zero.</summary>
    internal void ApplyTraffic((double Received, double Sent)? rate, DateTimeOffset? at)
    {
        var changed = History.Record(rate?.Received, at);
        if (!SentHistory.Record(rate?.Sent, at) && !changed) return;
        Samples = Series(History);
        SentSamples = Series(SentHistory);

        static double?[] Series(SampleHistory history)
        {
            var samples = new double?[history.Count];
            for (var i = 0; i < samples.Length; i++) samples[i] = history[i];
            return samples;
        }
    }

    internal void Apply(double? number, DateTimeOffset? at, string missing = "Metric.Waiting")
    {
        _missing = missing;
        Value = number.HasValue ? ProcessMonitorViewModel.Percent(number) : ProcessMonitorViewModel.L(missing);
        Available = number.HasValue;
        // A stale card shows no side readings: they belong to the reading that is gone.
        if (!number.HasValue) Headline = Aside1 = Aside2 = null;
        if (History.Record(number, at))
        {
            var count = History.Count;
            var samples = new double?[count];
            var known = 0;
            double sum = 0, max = double.NegativeInfinity;
            DateTimeOffset? firstSample = null;
            for (var i = 0; i < count; i++)
            {
                var sample = History[i];
                samples[i] = sample;
                if (sample is { } val)
                {
                    firstSample ??= History.TimeAt(i);
                    known++;
                    sum += val;
                    if (val > max) max = val;
                }
            }
            Samples = samples;
            if (count >= SampleHistory.Capacity) SetDeviceChanged(false);
            // Some sensors stamp in UTC (GPU engine counters); the expanded chart shows wall-clock time.
            FirstSampleAt = firstSample?.ToLocalTime();
            LastSampleAt = History.LastSampleAt?.ToLocalTime();
            OnPropertyChanged(nameof(FirstSampleAt));
            OnPropertyChanged(nameof(LastSampleAt));
            Summarize(known, sum, max);
        }
    }
}

/// <summary>
/// One card of the Overview highlights or the Recommendations tab. <see cref="Fraction"/> exists only when the value has a
/// defined maximum (total CPU, installed RAM, one GPU engine); otherwise no bar is drawn.
/// </summary>
public sealed partial class ProcessHighlight(string label, string value, ProcessRow? row) : ObservableObject
{
    // What a screen reader says for this card.
    public override string ToString() => $"{Label}: {Value}";
    [ObservableProperty] private string _label = label;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Help))] private string _value = value;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasRow), nameof(Icon))] private ProcessRow? _row = row;
    [ObservableProperty] private string? _name;
    [ObservableProperty] private string? _amount;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Help))] private string? _explanation;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasFraction))] private double? _fraction;
    [ObservableProperty] private string? _denominator;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Help))] private string? _badge;
    [ObservableProperty] private string _accent = "AccentBrush";
    [ObservableProperty] private string _glyph = "\uE9D9";
    /// <summary>Hardware symbol of a highlight card; when null the card shows <see cref="Glyph"/>.</summary>
    [ObservableProperty] private string? _symbol;
    [ObservableProperty] private string? _kind;
    [ObservableProperty] private string? _observed;
    [ObservableProperty] private string? _why;
    [ObservableProperty] private string? _todo;
    [ObservableProperty] private string? _consequence;
    public bool HasRow => Row is not null;
    /// <summary>What the compact card leaves out of its face: value, why it leads and what the badge means.</summary>
    public string Help => string.Join(" ", new[] { Value, Explanation, Badge }.Where(text => !string.IsNullOrEmpty(text)));
    public bool HasFraction => Fraction.HasValue;
    public ImageSource? Icon => Row?.Icon;

    internal void CopyFrom(ProcessHighlight other)
    {
        Label = other.Label;
        Value = other.Value;
        var oldIcon = Icon;
        Row = other.Row;
        if (!ReferenceEquals(oldIcon, Icon)) OnPropertyChanged(nameof(Icon));
        Name = other.Name;
        Amount = other.Amount;
        Explanation = other.Explanation;
        Fraction = other.Fraction;
        Denominator = other.Denominator;
        Badge = other.Badge;
        Accent = other.Accent;
        Glyph = other.Glyph;
        Symbol = other.Symbol;
        Kind = other.Kind;
        Observed = other.Observed;
        Why = other.Why;
        Todo = other.Todo;
        Consequence = other.Consequence;
    }
}

public sealed partial class DetailField(string label, string value) : ObservableObject
{
    [ObservableProperty] private string _label = label;
    [ObservableProperty] private string _value = value;
}

/// <summary>One persisted action in the History tab. Category is text as well as a glyph, so state never depends on colour.</summary>
public sealed record ProcessHistoryEntry(string When, string Action, string Process, string Result, string Category, string Glyph, string Key)
{
    public override string ToString() => $"{When} · {Action} · {Process} · {Result}";
}
public sealed record ProcessChoice(string Key, int Id)
{
    public override string ToString() => ProcessMonitorViewModel.L(Key);
}

public sealed partial class ProcessMonitorViewModel : ViewModelBase
{
    private readonly SensorPanelViewModel _sensors;
    private readonly IHistoryService _history;
    private readonly IProcessInventory _inventory;
    private readonly ProcessMetadata _metadata = new();
    private readonly ProcessActions _actions;
    private readonly Dictionary<ProcessIdentity, ProcessRow> _rows = [];
    private readonly ObservableCollection<ProcessRow> _list = [];
    private readonly ObservableCollection<ProcessHighlight> _highlights = [];
    private readonly ObservableCollection<ProcessHighlight> _recommendations = [];
    private readonly ObservableCollection<DetailField> _essentials = [];
    private readonly ObservableCollection<DetailField> _advanced = [];
    private static readonly PropertyGroupDescription AppGroup = new(nameof(ProcessRow.AppGroup));
    private readonly HashSet<ProcessIdentity> _seen = [];
    private readonly Dictionary<int, ProcessSample> _pidIndex = [];
    private readonly WidgetTelemetry _global = new();
    private SensorSnapshot? _lastSensor;
    private IDisposable? _subscription;
    private CancellationTokenSource? _session, _detail, _manual, _actionCts;
    private Task _running = Task.CompletedTask, _readingDetail = Task.CompletedTask, _acting = Task.CompletedTask,
        _readingManual = Task.CompletedTask;
    private readonly SemaphoreSlim _refresh = new(0, 1);
    private bool _active, _closed;
    private ProcessIdentity _detailsId;
    private (string? User, int? Session, bool? Elevated) _identity;
    private HashSet<ProcessIdentity> _seenForGpu = [];
    private DateTimeOffset? _gpuAt;
    private DateTimeOffset? _diskAt;
    private string? _diskName;
    private double? _diskRead, _diskWrite, _vramUsed;
    private DateTimeOffset? _networkAt;
    private DateTimeOffset? _previousFrame;
    private bool _hasFrame, _initialInventoryComplete, _failed, _manualReading;
    private bool _windowsRead, _hasOpenedProcessList, _showGpuHighlight;
    [ObservableProperty] private bool _hasProcessGpu;
    [ObservableProperty] private string? _persistentCpuNote;
    [ObservableProperty] private string? _hungNote;
    [ObservableProperty] private string? _processGpuNote;
    private NetworkCounters? _networkCounters;
    private (double Received, double Sent)? _networkRate;

    public SettingsLoadProgress InitialLoad { get; } = new()
    {
        Heading = LocalizationService.Source("ProcessMonitor.Initial.Title"),
        Description = LocalizationService.Source("ProcessMonitor.Initial.Description")
    };

    internal Func<bool> OperationsIdle { get; set; } = () => false;
    internal Action? OpenSensors { get; set; }
    /// <summary>Processor name already known to the hardware inventory, for readings without a temperature package.</summary>
    internal Func<string?> InventoryCpuName { get; set; } = () => null;

    public ICollectionView Rows { get; }
    public ProcessMetric[] Metrics { get; } = [new("Cpu", "WidgetCpuBrush", "cpu"), new("Memory", "WidgetRamBrush", "memory"),
        new("Gpu", "WidgetGpuBrush", "gpu"), new("Disk", "WidgetDiskBrush", "drive"), new("GlobalNetwork", "WidgetNetBrush", "traffic", hasPercentScale: false)];
    public ProcessChoice[] Filters { get; } = [new("All", 0), new("Apps", 1), new("Background", 2),
        new("Windows", 3), new("Protected", 4), new("Unknown", 5)];
    public ProcessChoice[] Layouts { get; } = [new("Flat", 0), new("ByApp", 1), new("TreeView", 2)];
    [ObservableProperty] private int _filter;
    [ObservableProperty] private int _layout;
    [ObservableProperty] private int _tab;
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private bool _paused;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanAct), nameof(CanClose))] private bool _actionInProgress;
    [ObservableProperty] private ProcessRow? _selected;
    [ObservableProperty] private string _details = "";
    [ObservableProperty] private double?[] _detailHistory = [];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanAct))] private bool _mayAct;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanClose))] private bool _mayClose;
    public bool CanAct => MayAct && !ActionInProgress;
    public bool CanClose => MayClose && !ActionInProgress;
    [ObservableProperty] private string _actionStatus = "";
    [ObservableProperty] private string _actionDetail = "";
    [ObservableProperty] private string _actionGlyph = "";
    [ObservableProperty] private string _actionHint = "";
    [ObservableProperty] private int _monitorState = 2;
    [ObservableProperty] private string _purpose = "";
    public IReadOnlyList<DetailField> Essentials => _essentials;
    public IReadOnlyList<DetailField> Advanced => _advanced;
    [ObservableProperty] private IReadOnlyList<ProcessHistoryEntry> _historyItems = [];
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _uptime = "";
    public IReadOnlyList<ProcessHighlight> Highlights => _highlights;
    public IReadOnlyList<ProcessHighlight> Recommendations => _recommendations;
    [ObservableProperty] private IReadOnlyList<string> _records = [];
    [ObservableProperty] private IReadOnlyDictionary<string, string> _groupSummaries = new Dictionary<string, string>();
    public string StateText => L("State." + (MonitorState switch { 0 => "Live", 1 => "Paused", 3 => "Unavailable", _ => "Updating" }));
    public string TotalRamUsageText => LocalizationService.Current.Format("ProcessMonitor.TotalRamUsage",
        _global.Memory is { } ram ? Bytes(ram.Total - ram.Available) : L("Unavailable"));
    internal event Action? TopologyChanged;
    internal IEnumerable<ProcessRow> CurrentRows => _rows.Values.Where(row => !row.Exited);
    internal IReadOnlyList<HistoryRecord> HistoryRecords { get; private set; } = [];
    internal HashSet<ProcessIdentity> ExpandedNodes { get; } = [];
    internal HashSet<string> CollapsedGroups { get; } = [];
    internal HashSet<int> HiddenColumns { get; } = [];
    internal bool DetailsExpanded { get; set; }
    internal double ListOffset { get; set; }
    internal double ListHorizontalOffset { get; set; }

    // Live while frames arrive, Paused when the user paused, Updating before the first frame or during a manual read, and
    // Unavailable after a failed or incomplete capture. Routine 1.5 s collections do not flip the state.
    private void RefreshState()
    {
        MonitorState = _failed ? 3 : _manualReading || (!_hasFrame && !Paused) ? 2 : Paused ? 1 : 0;
    }

    public bool IsLive => MonitorState == 0;
    public string StateGlyph => MonitorState switch { 1 => "\uE769", 2 => "\uE72C", 3 => "\uE7BA", _ => "" };
    public string StateAccent => MonitorState switch { 0 => "SuccessBrush", 1 => "TextSecondaryBrush", 2 => "AccentTextBrush", _ => "WarningBrush" };

    partial void OnMonitorStateChanged(int value)
    {
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(IsLive));
        OnPropertyChanged(nameof(StateGlyph));
        OnPropertyChanged(nameof(StateAccent));
    }

    internal void RefreshLanguage()
    {
        OnPropertyChanged(nameof(StateText));
        foreach (var row in _rows.Values) row.NotifyDisplay();
        foreach (var metric in Metrics) metric.OnLanguageChanged();
        if (Selected is { } selected) UpdateDetails(selected);
        UpdateGroupSummaries();
        if (!_hasFrame && _initialInventoryComplete && !_failed) Status = L("PreviousInventory");
        ApplyCards();
        ApplyNetwork();
        OnPropertyChanged(nameof(TotalRamUsageText));
        if (Tab == 3) _ = ReloadHistoryAsync();
    }

    internal ProcessMonitorViewModel(SensorPanelViewModel sensors, IHistoryService history,
        IProcessInventory? inventory = null, IProcessActionRuntime? actionRuntime = null, IExternalNavigation? navigation = null)
    {
        _navigation = navigation ?? new WindowsExternalNavigation();
        _sensors = sensors;
        _history = history;
        _inventory = inventory ?? new WindowsProcessInventory();
        _actions = new(_inventory, _metadata, actionRuntime);
        Title = LocalizationService.Source("ProcessMonitor.Title");
        Rows = CollectionViewSource.GetDefaultView(_list);
        Rows.Filter = value => value is ProcessRow row && Matches(row);
        Rows.SortDescriptions.Add(new(nameof(ProcessRow.Ram), ListSortDirection.Descending));
    }

    internal static string L(string key) => LocalizationService.Current[$"ProcessMonitor.{key}"];
    internal static string Percent(double? value) => value is { } n ? n.ToString("0.0", LocalizationService.Current.Culture) + "%" : L("Unavailable");
    internal static string Bytes(double? value, bool rate = false, CultureInfo? culture = null)
    {
        if (value is not { } number || !double.IsFinite(number) || number < 0 || number >= (double)decimal.MaxValue)
            return L("Unavailable");
        var displayCulture = culture ?? LocalizationService.Current.Culture;
        // Without a rate the value is always memory here: RAM or video memory.
        return rate ? StorageSize.FormatRate((decimal)number, displayCulture) : StorageSize.FormatMemory((decimal)number, displayCulture);
    }

    internal bool Matches(ProcessRow row) =>
        (string.IsNullOrWhiteSpace(Search) || row.Pid.ToString(CultureInfo.InvariantCulture).Contains(Search.Trim(), StringComparison.Ordinal)
         || row.DisplayName.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase) ||
         row.Executable.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase)) &&
        Filter switch
        {
            1 => row.Sample.Responding.HasValue,
            2 => !row.Sample.Responding.HasValue && !ProcessKnowledge.IsWindowsPath(row.Sample.Path),
            3 => ProcessKnowledge.IsWindowsPath(row.Sample.Path),
            4 => row.Guarded,
            5 => row.Identity is not (Identification.Application or Identification.Windows or Identification.WinCore),
            _ => true
        };

    partial void OnFilterChanged(int value) { Rows.Refresh(); TopologyChanged?.Invoke(); }
    partial void OnSearchChanged(string value) { Rows.Refresh(); TopologyChanged?.Invoke(); }
    partial void OnLayoutChanged(int value)
    {
        if (value == 1) UpdateGroupSummaries();
        using (Rows.DeferRefresh())
        {
            Rows.GroupDescriptions.Clear();
            if (value == 1) Rows.GroupDescriptions.Add(AppGroup);
        }
        TopologyChanged?.Invoke();
    }
    partial void OnSelectedChanged(ProcessRow? value)
    {
        LoadDetails(value);
    }
    partial void OnPausedChanged(bool value) { UpdateSession(); RefreshState(); }
    partial void OnTabChanged(int value)
    {
        if (value != 0) ClearNetwork();
        if (value is 0 or 2 && _active && _hasFrame) ApplyInsights();
        if (value == 3 && _active) _ = ReloadHistoryAsync();
        if (value != 1) _detail?.Cancel();
        else
        {
            if (_hasFrame && !_hasOpenedProcessList)
            {
                // Working sets can change while Overview is open. Refresh once before displaying the list.
                Rows.Refresh();
                _hasOpenedProcessList = true;
            }
            LoadDetails(Selected);
        }
        UpdateIconDemand();
    }

    internal void SetActive(bool active)
    {
        if (_closed || _active == active) return;
        _active = active;
        if (!active)
        {
            _hasFrame = false;
            if (_initialInventoryComplete) Status = L("PreviousInventory");
            _highlights.Clear();
            _seen.Clear();
            _pidIndex.Clear();
            _seen.TrimExcess(256);
            _pidIndex.TrimExcess(256);
            PersistentCpuNote = HungNote = ProcessGpuNote = null;
        }
        UpdateSession();
        UpdateIconDemand();
        RefreshState();
        if (active && Tab == 3) _ = ReloadHistoryAsync();
    }

    private void UpdateSession()
    {
        if (_active && !Paused)
        {
            _manual?.Cancel();
            _subscription ??= _sensors.SubscribeProcessMonitor(ApplySensor);
            if (_session is not null) return;
            var session = new CancellationTokenSource();
            _session = session;
            _running = CollectAsync(Task.WhenAll(_running, _readingManual), session);
            if (Tab == 1) LoadDetails(Selected);
        }
        else
        {
            _subscription?.Dispose();
            _subscription = null;
            _lastSensor = null;
            ClearNetwork();
            _gpuAt = null;
            _seenForGpu.Clear();
            _global.CpuLoad.Record(null, null);
            _global.RamLoad.Record(null, null);
            _global.GpuLoad.Record(null, null);
            if (!_active)
            {
                _manual?.Cancel();
                foreach (var metric in Metrics)
                    if (metric.HasPercentScale) metric.Apply(null, null, "Metric.Stale");
            }
            var session = _session;
            _session = null;
            session?.Cancel();
            InitialLoad.Running = false;
            _actionCts?.Cancel();
            if (!_active) _detail?.Cancel();
            MayAct = MayClose = false;
        }
    }

    internal Task CloseAsync()
    {
        SetActive(false);
        _closed = true;
        return Task.WhenAll(_running, _readingDetail, _readingManual, _acting, _readingIcons);
    }

    internal void ApplySensor(SensorSnapshot snapshot) => _lastSensor = snapshot;

    internal void Refresh()
    {
        if (_active && !Paused && _session is null) UpdateSession();
        else if (_active && !Paused && _refresh.CurrentCount == 0) _refresh.Release();
        else if (_active && Paused && _manual is null)
        {
            var manual = new CancellationTokenSource();
            _manual = manual;
            _manualReading = true;
            RefreshState();
            _readingManual = ReadOnceAsync(manual);
        }
    }

    private async Task ReadOnceAsync(CancellationTokenSource manual)
    {
        var token = manual.Token;
        try
        {
            await _running;
            var sample = await Task.Run(() => _inventory.Read(token), token);
            if (token.IsCancellationRequested || !_active || !Paused) return;
            if (sample.Complete) Apply(sample);
            else Fail("Incomplete");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Win32Exception)
        {
            if (!token.IsCancellationRequested) Fail("CaptureFailed");
        }
        finally
        {
            if (ReferenceEquals(_manual, manual)) _manual = null;
            _manualReading = false;
            RefreshState();
            manual.Dispose();
        }
    }

    private async Task CollectAsync(Task previous, CancellationTokenSource session)
    {
        var token = session.Token;
        try
        {
            await previous;
            ProcessFrame? last = null;
            var processorCount = ProcessNative.GetActiveProcessorCount(ushort.MaxValue);
            while (!token.IsCancellationRequested)
            {
                var old = last;
                var progress = !_initialInventoryComplete ? BeginInitialLoad(token) : null;
                var readNetwork = progress is null && Tab == 0;
                var (frame, network) = await Task.Run(() =>
                {
                    var capture = progress is null ? _inventory.Read(token) : _inventory.ReadInitial(token, progress);
                    return (capture.WithRates(old, processorCount),
                        readNetwork && capture.Complete && !token.IsCancellationRequested ? ProcessNetwork.Read() : null);
                }, token);
                if (token.IsCancellationRequested) break;
                if (Tab == 0 && network is not null)
                {
                    _networkRate = network.RateFrom(_networkCounters);
                    _networkCounters = network;
                    _networkAt = frame.At;
                }
                if (frame.Complete) Apply(frame);
                else
                {
                    InitialLoad.Running = false;
                    Fail("Incomplete");
                }
                last = frame.Complete ? frame : null;
                await _refresh.WaitAsync(TimeSpan.FromMilliseconds(1500), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Win32Exception)
        {
            if (!token.IsCancellationRequested) Fail("CaptureFailed");
        }
        finally
        {
            if (ReferenceEquals(_session, session))
            {
                _session = null;
                InitialLoad.Running = false;
            }
            session.Dispose();
        }
    }

    private IProgress<ProcessInventoryProgress> BeginInitialLoad(CancellationToken token)
    {
        _failed = false;
        RefreshState();
        InitialLoad.Indeterminate = true;
        InitialLoad.Percent = 0;
        InitialLoad.Activity = LocalizationService.Source("ProcessMonitor.Initial.Identify");
        InitialLoad.Steps = "";
        InitialLoad.Running = true;
        return new Progress<ProcessInventoryProgress>(value =>
        {
            if (token.IsCancellationRequested || !InitialLoad.Running || value.Identified < 0) return;
            InitialLoad.Indeterminate = false;
            InitialLoad.Percent = value.Identified == 0 ? 100 : 100 * value.Examined / value.Identified;
            InitialLoad.Activity = LocalizationService.Source("ProcessMonitor.Initial.Examine");
            InitialLoad.Steps = LocalizationService.Source("ProcessMonitor.Initial.Counts", value.Identified, value.Examined);
        });
    }

    private void Fail(string key)
    {
        Status = L(key);
        _hasFrame = false;
        _highlights.Clear();
        ClearNetwork();
        PersistentCpuNote = ProcessGpuNote = L("Metric.Stale");
        HungNote = L("Highlight.HungUnknown");
        _failed = true;
        RefreshState();
    }

    internal void Apply(ProcessFrame frame)
    {
        _hasFrame = true;
        _initialInventoryComplete = true;
        _windowsRead = frame.WindowsRead;
        InitialLoad.Running = false;
        _failed = false;
        if (frame.At - _previousFrame > TimeSpan.FromSeconds(10))
            foreach (var row in _rows.Values) row.Window.Reset();
        _previousFrame = frame.At;
        _seen.Clear();
        _pidIndex.Clear();
        _seen.EnsureCapacity(frame.Samples.Count);
        _pidIndex.EnsureCapacity(frame.Samples.Count);
        foreach (var sample in frame.Samples) _pidIndex.TryAdd(sample.Id.Pid, sample);
        var gpu = _lastSensor?.ProcessGpu;
        if (gpu is not null && gpu.At != _gpuAt)
        {
            _gpuAt = gpu.At;
            var cutoff = gpu.At.AddSeconds(-12).ToFileTime();
            _seenForGpu.Clear();
            foreach (var s in frame.Samples)
                if (s.Id.Verified && s.Id.Created < cutoff) _seenForGpu.Add(s.Id);
        }
        var gpuStatus = gpu is null || frame.At < gpu.At ? "Metric.Waiting"
            : frame.At - gpu.At >= TimeSpan.FromSeconds(20) ? "Metric.Stale"
            : gpu.EngineState switch
            {
                ReadingState.Unsupported => "Metric.Unsupported",
                ReadingState.Error or ReadingState.Restricted or ReadingState.TimedOut => "Metric.ReadFailed",
                _ => "Metric.NoEngine"
            };
        var gpuFresh = gpu is not null && frame.At >= gpu.At && frame.At - gpu.At < TimeSpan.FromSeconds(20);
        var foundGpu = false;
        var topology = false;
        var filterChanged = false;
        List<ProcessRow>? added = null;
        var visibleCount = 0;
        foreach (var p in frame.Samples)
        {
            if (p.IsMemoryCompression) continue;
            visibleCount++;
            var sample = p;
            if (gpuFresh && _seenForGpu.Contains(p.Id))
            {
                if (gpu!.Loads.TryGetValue(p.Id.Pid, out var load))
                {
                    sample = sample with { Gpu = load };
                }
                if (gpu.Memory?.TryGetValue(p.Id.Pid, out var memory) == true) sample = sample with { GpuMemory = memory };
            }
            foundGpu |= sample.Gpu.HasValue;
            _seen.Add(sample.Id);
            var appRoot = sample;
            while (_pidIndex.TryGetValue(appRoot.ParentPid, out var parent) && ProcessHierarchy.IsChild(parent, appRoot) &&
                appRoot.Session is > 0 && parent.Session == appRoot.Session && appRoot.Owner is not null &&
                appRoot.Owner == parent.Owner && appRoot.Path is not null &&
                string.Equals(parent.Path, appRoot.Path, StringComparison.OrdinalIgnoreCase))
                appRoot = parent;
            if (!_rows.TryGetValue(sample.Id, out var row))
            {
                row = new(sample) { GroupRoot = appRoot.Id };
                _rows.Add(sample.Id, row);
                (added ??= []).Add(row);
                topology = true;
            }
            else if (row.GroupRoot != appRoot.Id)
            {
                row.GroupRoot = appRoot.Id;
                row.NotifyDisplay();
                topology = true;
            }
            filterChanged |= Filter != 0 && (row.Sample.Responding.HasValue != sample.Responding.HasValue ||
                row.Sample.Protection != sample.Protection);
            topology |= row.Sample.ParentPid != sample.ParentPid || row.Exited;
            row.Apply(sample, gpuStatus);
        }
        if (foundGpu) HasProcessGpu = true;
        List<ProcessIdentity>? exited = null;
        foreach (var id in _rows.Keys)
            if (!_seen.Contains(id)) (exited ??= []).Add(id);

        if (added is not null)
            foreach (var row in added) _list.Add(row);
        if (exited is not null)
            ApplyExited(exited, ref topology);
        if (filterChanged || (topology && Layout == 1)) Rows.Refresh();
        if (frame.Samples.Count < 256)
        {
            _seen.TrimExcess(256);
            _pidIndex.TrimExcess(256);
        }
        if (Tab == 1 && !_hasOpenedProcessList)
        {
            Rows.Refresh();
            _hasOpenedProcessList = true;
        }
        if (topology) TopologyChanged?.Invoke();
        UpdateGroupSummaries();
        Status = LocalizationService.Current.Format("ProcessMonitor.ProcessCount", visibleCount);
        Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64).ToString(@"d\.hh\:mm\:ss", CultureInfo.InvariantCulture);
        ApplyGlobal(frame.At);
        RefreshState();
        if (Tab is 0 or 2) ApplyInsights();
        if (Selected is { } current && Tab == 1) UpdateDetails(current);
        RequestIcons();
    }

    private void UpdateGroupSummaries()
    {
        if (Layout != 1) return;
        var next = new Dictionary<string, string>();
        foreach (var group in CurrentRows.GroupBy(row => row.AppGroup))
        {
            var count = 0;
            var allCpu = true;
            var allRam = true;
            double cpuSum = 0, ramSum = 0;
            foreach (var row in group)
            {
                count++;
                if (row.Cpu is { } c) cpuSum += c;
                else allCpu = false;
                if (row.Ram is { } ram) ramSum += ram;
                else allRam = false;
            }
            if (count < 2) continue;
            var cpu = allCpu ? Math.Min(100, cpuSum) : (double?)null;
            var memory = allRam ? ramSum : (double?)null;
            next[group.Key] = $" · CPU {Percent(cpu)} · {L("ProcessMemory")} {Bytes(memory)}";
        }
        if (next.Count == GroupSummaries.Count && next.All(pair => GroupSummaries.TryGetValue(pair.Key, out var existing) && existing == pair.Value))
            return;
        GroupSummaries = next;
    }

    private void ClearNetwork()
    {
        _networkCounters = null;
        _networkRate = null;
        _networkAt = null;
        ApplyNetwork();
    }

    private void ApplyNetwork()
    {
        var network = Metrics[4];
        network.Context = L("GlobalNetworkNote");
        network.Available = _networkRate.HasValue;
        network.Value = _networkRate is { } rate
            ? LocalizationService.Current.Format("ProcessMonitor.NetworkReceive", Bytes(rate.Received, true))
            : L(_networkCounters?.State switch
            {
                ReadingState.Unsupported => "Metric.Unsupported",
                ReadingState.Error => "Metric.ReadFailed",
                _ => "Metric.Waiting"
            });
        network.Summary = _networkRate is { } traffic
            ? LocalizationService.Current.Format("ProcessMonitor.NetworkSend", Bytes(traffic.Sent, true)) : null;
        network.Caption = L("Card.Received");
        network.Footer = L("Card.NetworkLegend");
        network.Headline = _networkRate is { } received ? Bytes(received.Received, true) : null;
        network.Aside1 = _networkRate is { } sent ? CardText("Sent", Bytes(sent.Sent, true)) : null;
        network.Aside2 = _networkRate is { } total ? CardText("Total", Bytes(total.Received + total.Sent, true)) : null;
        network.ApplyTraffic(_networkRate, _networkAt);
    }

    private static string CardText(string key, string value) => LocalizationService.Current.Format("ProcessMonitor.Card." + key, value);

    /// <summary>Compact secondary readings of the cards, only from data the shared engine already delivers.</summary>
    private void ApplyCards()
    {
        var (cpu, memory, gpu, disk) = (Metrics[0], Metrics[1], Metrics[2], Metrics[3]);
        cpu.Caption = _global.CpuName;
        cpu.Aside1 = cpu.Available ? Temperature(_global.CpuTemperature.Current) : null;
        cpu.Footer = cpu.PeakText;
        var ram = memory.Available ? _global.Memory : null;
        memory.Caption = L("Card.MemoryUsed");
        memory.Headline = ram is null ? null : Bytes(ram.Total - ram.Available);
        memory.Aside1 = ram is null ? null : Percent(ram.Load);
        memory.Aside2 = ram is null ? null : CardText("MemoryOf", Bytes(ram.Total));
        memory.Footer = ram is null ? memory.PeakText : CardText("MemoryFree", Bytes(ram.Available));
        gpu.Caption = _global.GpuName;
        gpu.Aside1 = gpu.Available ? Temperature(_global.GpuTemperature.Current) : null;
        gpu.Aside2 = _vramUsed is { } vram ? CardText("Vram", Bytes(vram)) : null;
        gpu.Footer = gpu.PeakText;
        disk.Caption = _diskName;
        disk.Aside1 = disk.Available && _diskRead is { } read ? CardText("Read", Bytes(read, true)) : null;
        disk.Aside2 = disk.Available && _diskWrite is { } write ? CardText("Write", Bytes(write, true)) : null;
        disk.Footer = disk.PeakText;

        static string? Temperature(double? celsius) =>
            celsius is { } value ? value.ToString("0", LocalizationService.Current.Culture) + " °C" : null;
    }

    private void ApplyGlobal(DateTimeOffset now)
    {
        if (Paused && _lastSensor is null) return;
        if (_lastSensor is { } sensor)
        {
            _global.Apply(sensor, InventoryCpuName());
            _global.Expire(now);
            var storage = FreshReadings(sensor, "Sensors.DiskActive", now, "%", 55)
                .Where(reading => reading.Value is double value && value is >= 0 and <= 100)
                .MaxBy(reading => (double)reading.Value!);
            _diskAt = storage?.Timestamp;
            Metrics[3].SetDevice(storage?.ComponentId);
            if (storage is not null)
                _diskName = sensor.Groups.FirstOrDefault(group => group.Id == storage.ComponentId)?.Name ?? storage.ComponentId;
            // Rates only of the same device and the same sample as the activity shown.
            _diskRead = Rate("Sensors.DiskRead");
            _diskWrite = Rate("Sensors.DiskWrite");
            double? Rate(string key) => storage is null ? null : FreshReadings(sensor, key, now, "B/s", 55)
                .FirstOrDefault(reading => reading.ComponentId == storage.ComponentId && reading.Timestamp == storage.Timestamp)?.Value as double?;
            Metrics[3].Apply(storage?.Value as double?, _diskAt);
            var vram = FreshReadings(sensor, "Message.ReportedVRAMUsage", now, "B", 20)
                .FirstOrDefault(reading => reading.ComponentId == _global.GpuId);
            double? used = vram?.Value as double?;
            if (used is null && _global.GpuId is { } id && sensor.ProcessGpu is { } sample && sample.At <= now &&
                now - sample.At < TimeSpan.FromSeconds(20) && sample.AdapterDedicated.TryGetValue(id, out var bytes))
                used = bytes;
            _vramUsed = used;
            Metrics[2].Context = used is { } vramBytes
                ? LocalizationService.Current.Format("ProcessMonitor.DedicatedGpuUsed", _global.GpuName, Bytes(vramBytes))
                : _global.GpuName;
        }
        else Metrics[3].Apply(null, null); // waits like the others, in the language of now and not of the start
        Metrics[0].Apply(_global.CpuLoad.Current, _global.CpuLoad.LastSampleAt);
        Metrics[0].Context = _global.CpuName;
        Metrics[1].Apply(_global.RamLoad.Current, _global.RamLoad.LastSampleAt);
        Metrics[2].SetDevice(_global.GpuId);
        // The GPU card stays visible; with no reading for this adapter it says Unavailable, never 0%.
        Metrics[2].Apply(_global.GpuLoad.Current, _global.GpuLoad.LastSampleAt,
            Metrics[2].History.LastSampleAt is null ? "Unavailable" : "Metric.Stale");
        Metrics[1].Context = _global.Memory is { } ram
            ? LocalizationService.Current.Format("ProcessMonitor.MemoryTotals", Bytes(ram.Total - ram.Available), Bytes(ram.Available), Bytes(ram.Total)) : null;
        Metrics[3].Context = _diskName is { } name ? $"{name} · {L("DiskNote")}" : L("DiskNote");
        ApplyCards();
        ApplyNetwork();
        OnPropertyChanged(nameof(TotalRamUsageText));

    }

    private static IEnumerable<HardwareReading> FreshReadings(SensorSnapshot sensor, string key, DateTimeOffset now,
        string unit, int seconds) => sensor.Groups.SelectMany(g => g.Readings).Where(r => r.Label == LocalizationService.Source(key) &&
            r.Unit == unit && r.State == ReadingState.Available && now >= r.Timestamp && now - r.Timestamp <= TimeSpan.FromSeconds(seconds));

    private void ApplyExited(List<ProcessIdentity> exited, ref bool topology)
    {
        foreach (var id in exited)
        {
            var row = _rows[id];
            if (row.Exited && Selected == row) continue;
            topology = true;
            if (Selected == row)
            {
                row.Exited = true;
                OpenExecutableLocationCommand.NotifyCanExecuteChanged();
                row.NotifyDisplay();
                MayAct = MayClose = false;
            }
            else
            {
                _list.Remove(row);
                _rows.Remove(id);
            }
        }
    }

    private void ApplyInsights()
    {
        var installed = _global.Memory is { Total: > 0 } memory ? (double?)memory.Total : null;
        ProcessRow? cpuNowRow = null, cpuSustRow = null, ramRow = null, gpuRow = null, ioRow = null, firstHung = null, browserRow = null;
        double? cpuNowMax = null, cpuSustMax = null, ramMax = null, gpuMax = null, ioMax = null;
        ulong browserRamMax = 0;
        var hungCount = 0;
        var hasCpuWindow = false;
        var highRam = _global.Memory is { Load: >= 90 };
        List<ProcessRow>? cpuCandidates = null;
        foreach (var row in _rows.Values)
        {
            if (row.Exited) continue;
            hasCpuWindow |= row.Window.Average.HasValue;
            if (row.Cpu is { } cpu && (cpuNowMax is null || cpu > cpuNowMax)) { cpuNowMax = cpu; cpuNowRow = row; }
            if (row.Window.Pattern == CpuPattern.Persistent && (cpuSustMax is null || row.Window.Average > cpuSustMax))
            { cpuSustMax = row.Window.Average; cpuSustRow = row; }
            if (row.Ram is { } ram && (ramMax is null || ram > ramMax)) { ramMax = ram; ramRow = row; }
            if (row.Gpu is { } gpu && (gpuMax is null || gpu > gpuMax)) { gpuMax = gpu; gpuRow = row; }
            if (row.Io is { } io && (ioMax is null || io > ioMax)) { ioMax = io; ioRow = row; }
            if (row.Sample.Responding == false) { hungCount++; firstHung ??= row; }
            if (highRam && row.Ram is { } bRam && bRam > browserRamMax &&
                ProcessKnowledge.Find(row.Executable)?.Kind == "Browser" && row.Identity == Identification.Application)
            { browserRamMax = bRam; browserRow = row; }
            if (row.Window.Pattern is CpuPattern.Persistent or CpuPattern.Spike)
                (cpuCandidates ??= []).Add(row);
        }

        var nextHighlights = new List<ProcessHighlight>(6)
        {
            BuildPeak("CpuNow", "WidgetCpuBrush", "cpu", cpuNowRow, cpuNowMax, Percent, value => value / 100, "OfTotalCpu"),
            BuildPeak("ProcessMemory", "WidgetRamBrush", "memory", ramRow, ramMax, x => Bytes(x), value => installed is { } total ? value / total : null, "OfInstalledRam"),
            BuildPeak("Io", "TextSecondaryBrush", "io", ioRow, ioMax, x => Bytes(x, true), null, null)
        };
        PersistentCpuNote = cpuSustRow is not null ? null : L(hasCpuWindow ? "Highlight.NoPersistent" : "Highlight.CpuSampling");
        if (cpuSustRow is not null)
            nextHighlights.Add(BuildPeak("CpuSustained", "WidgetCpuBrush", "cpu", cpuSustRow, cpuSustMax, Percent,
                value => value / 100, "OfTotalCpu", "Highlight.Persistent"));
        var hasGpuLeader = gpuMax is > 0;
        _showGpuHighlight |= hasGpuLeader;
        var gpuNote = hasGpuLeader ? null : gpuMax == 0 ? L("Highlight.GpuIdle") : _lastSensor?.ProcessGpu is { } gpuSample
            ? L(_previousFrame - gpuSample.At >= TimeSpan.FromSeconds(20) ? "Metric.Stale" : gpuSample.EngineState switch
            {
                ReadingState.Unsupported => "Highlight.GpuUnsupported",
                ReadingState.Error or ReadingState.Restricted or ReadingState.TimedOut => "Highlight.GpuReadFailed",
                _ => "Highlight.GpuNoMatch"
            }) : L("Highlight.GpuWaiting");
        ProcessGpuNote = _showGpuHighlight ? null : gpuNote;
        if (hasGpuLeader)
            nextHighlights.Add(BuildPeak("Gpu", "WidgetGpuBrush", "gpu", gpuRow, gpuMax, Percent, value => value / 100, "OfGpuEngine"));
        else if (_showGpuHighlight)
            nextHighlights.Add(new(L("Gpu"), gpuNote!, null)
            {
                Name = gpuMax == 0 ? L("Highlight.NoActiveGpu") : L("Highlight.NoCurrentGpu"),
                Amount = gpuMax == 0 ? "0%" : null, Explanation = gpuNote,
                Accent = "WidgetGpuBrush", Symbol = "gpu"
            });
        HungNote = hungCount > 0 ? null : L(_windowsRead ? "Highlight.NoneHung" : "Highlight.HungUnknown");
        if (firstHung is not null)
        {
            var count = hungCount.ToString(LocalizationService.Current.Culture);
            nextHighlights.Add(new(L("Hung"), count, firstHung)
            {
                Name = firstHung.DisplayName, Amount = count, Explanation = L("Highlight.Explain.Hung"),
                Accent = "TextSecondaryBrush", Glyph = "\uE7BA"
            });
        }
        SyncHighlights(_highlights, nextHighlights);
        var recommendations = new List<ProcessHighlight>();
        if (highRam && _global.Memory is { } ramSample)
        {
            recommendations.Add(Card("Recommendation", L("Memory"), null, LocalizationService.Current.Format("ProcessMonitor.Rec.ObservedMemory",
                ramSample.Load.ToString("0", LocalizationService.Current.Culture)), L("Rec.Why.Memory"), L("Advice.Memory"), L("Rec.Cons.Memory"), "WidgetRamBrush", "\uE964"));
            if (browserRow is not null)
                recommendations.Add(Card("Recommendation", browserRow.DisplayName, browserRow, $"{L("ProcessMemory")}: {browserRow.RamText}.",
                    L("Rec.Why.Browser"), L("Advice.Browser"), L("Rec.Cons.Close"), "WidgetRamBrush", "\uE774"));
        }
        if (cpuCandidates is not null)
        {
            cpuCandidates.Sort((a, b) => Nullable.Compare(b.Window.Average, a.Window.Average));
            var limit = Math.Min(8, cpuCandidates.Count);
            for (var i = 0; i < limit; i++)
            {
                var row = cpuCandidates[i];
                var kind = row.Identity is Identification.Windows or Identification.Application ? ProcessKnowledge.Find(row.Executable)?.Kind : null;
                var persistent = row.Window.Pattern == CpuPattern.Persistent;
                var advice = kind is "Sync" or "Steam" or "Defender" or "Update" ? L("Advice." + kind) : L("Advice.Check");
                var observed = persistent
                    ? LocalizationService.Current.Format("ProcessMonitor.Rec.ObservedPersistent", Percent(row.Window.Average), row.Window.Count)
                    : LocalizationService.Current.Format("ProcessMonitor.Rec.ObservedSpike", row.CpuText);
                recommendations.Add(Card("Recommendation", row.DisplayName, row, observed,
                    L(persistent ? "Advice.Persistent" : "Advice.Spike"), advice, L("Rec.Cons.Close"), "WidgetCpuBrush", "\uE950"));
            }
        }
        if (Selected is { Exited: false } selected && selected.Identity
            is Identification.Unidentified or Identification.Incompatible or Identification.Insufficient)
            recommendations.Add(Card("Observation", selected.DisplayName, selected, L("Rec.ObservedUnknown"), L("Rec.Why.Unknown"),
                L("Advice.Unknown"), L("Rec.Cons.Unknown"), "AccentBrush", "\uE9CE"));
        if (recommendations.Count == 0)
            recommendations.Add(Card("Limitation", L("Recommendations"), null, L("Advice.Insufficient"), null, null, L("Rec.Cons.None"), "AccentBrush", "\uE946"));
        SyncHighlights(_recommendations, recommendations);

        static ProcessHighlight BuildPeak(string label, string accent, string symbol, ProcessRow? leader, double? value,
            Func<double?, string> format, Func<double, double?>? fraction, string? denominator, string? badge = null)
        {
            var found = leader is not null && value is not null;
            return new(L(label), found ? leader!.DisplayName + " · " + format(value) : L("Unavailable"), found ? leader : null)
            {
                Name = found ? leader!.DisplayName : L("Metric.Waiting"),
                Amount = found ? format(value) : L("Metric.Waiting"),
                Explanation = L("Highlight.Explain." + label),
                Fraction = found && fraction is not null ? fraction(value!.Value) is { } part ? Math.Clamp(part, 0, 1) : null : null,
                Denominator = found && denominator is not null ? L(denominator) : null,
                Badge = found ? L(badge ?? "Highlight.Relative") : null,
                Accent = accent, Symbol = symbol
            };
        }

        static ProcessHighlight Card(string kind, string title, ProcessRow? row, string observed, string? why, string? todo,
            string consequence, string accent, string glyph) => new(title, observed, row)
        {
            Kind = L("Kind." + kind), Observed = observed, Why = why, Todo = todo, Consequence = consequence, Accent = accent, Glyph = glyph
        };
    }
}
