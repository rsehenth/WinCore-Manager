using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.GamingBoost;

namespace WinCoreManager.ViewModels;

/// <summary>A choice of a drop-down list whose text follows the display language.</summary>
public sealed class CaptureChoice(Func<string> text) : ObservableObject
{
    internal TimeSpan? Time { get; init; }
    internal RunningApp? Program { get; init; }
    public string Name => text();
    public override string ToString() => Name;
    internal void RefreshText() => OnPropertyChanged(string.Empty);
}

/// <summary>One live number. The object stays while its value changes, so the page does not rebuild anything.</summary>
public sealed partial class LiveValue(string key) : ObservableObject
{
    public string Name => CaptureText.Text(key);
    [ObservableProperty] private string _value = CaptureText.Missing;
    internal void RefreshText() => OnPropertyChanged(nameof(Name));
}

/// <summary>One component on the dashboard. Share fills its bar; unknown values stay a dash and an empty bar.</summary>
public sealed partial class HardwareTile(string key, string art) : ObservableObject
{
    public string Name => CaptureText.Text(key);
    public string Art { get; } = art;
    [ObservableProperty] private string _value = CaptureText.Missing;
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private double _share;
    internal void Show(double? share, string value, string detail) => (Share, Value, Detail) = (share is { } part ? Math.Clamp(part, 0, 1) : 0, value, detail);
    internal void RefreshText() => OnPropertyChanged(nameof(Name));
}

/// <summary>A stored capture on the page.</summary>
public sealed partial class CaptureRow : ObservableObject
{
    private readonly GamePerformanceViewModel _page;
    internal CaptureRow(CaptureRecord record, GamePerformanceViewModel page) => (Record, _page) = (record, page);

    internal CaptureRecord Record { get; }
    public string Name => $"{Record.Game} · {CaptureText.When(Record.Started)}";
    public string Summary => Record.Metrics is not { } metrics ? CaptureText.StateOf(Record) : string.Join(" · ", new[]
    {
        CaptureText.Fps(metrics.AverageFps), metrics.LowOnePercent is { } low ? $"{CaptureText.Text("GamingBoost.Metric.LowOnePercent")} {CaptureText.Fps(low)}" : "",
        CaptureText.Seconds(metrics.Seconds), CaptureText.ProfileOf(Record), Record.Conditions.Scenario,
    }.Where(part => part.Length > 0));
    public string StateText => CaptureText.StateOf(Record);
    public string Tone => Record.State switch { CaptureState.Completed => "Success", CaptureState.Failed => "Danger", _ => "Warning" };
    public bool CanCompare => Record.Metrics is not null;
    public string AccessibleName => $"{Name}, {StateText}, {Summary}";
    public override string ToString() => $"{Name} · {CaptureText.Fps(Record.Metrics?.AverageFps)}";

    /// <summary>Side of the comparison. A capture is on one side at most.</summary>
    [ObservableProperty] private bool _isBefore;
    [ObservableProperty] private bool _isAfter;
    partial void OnIsBeforeChanged(bool value) { if (value) IsAfter = false; _page.RefreshComparison(); }
    partial void OnIsAfterChanged(bool value) { if (value) IsBefore = false; _page.RefreshComparison(); }

    internal void RefreshText() => OnPropertyChanged(string.Empty);
}

/// <summary>One line of the comparison. The verdict is written out, so it never depends on the color alone.</summary>
public sealed record ComparisonLine(string Name, string Before, string After, string Difference, string Verdict, string Tone, string Tip)
{
    public string AccessibleName => $"{Name}: {Before}, {After}, {Difference}. {Verdict}";
}

public sealed record SavedComparisonRow(string Name, string Details)
{
    internal ComparisonRecord Record { get; init; } = null!;
}

/// <summary>A finding with everything needed to judge it: evidence, interval, grade, meaning, suggestion and limits.</summary>
/// <summary>A possible limitation. <paramref name="Confidence"/> is 3 for consistent evidence, 2 for indications and 1 for insufficient data.</summary>
public sealed record FindingRow(string Title, string Grade, string Tone, string Interval, IReadOnlyList<string> Evidence, string Body, string Suggestion, string Limit,
    string Art, int Confidence);

/// <summary>One headline measure, before and after. The shares draw both bars on the same scale.</summary>
public sealed record ComparisonHighlight(string Name, string Direction, string Before, string After, double BeforeShare, double AfterShare,
    string Change, string Verdict, string Glyph, string Tone)
{
    public string AccessibleName => $"{Name}: {Before}, {After}, {Change}. {Verdict}";
}

/// <summary>How many headline measures ended in the same kind of verdict.</summary>
public sealed record ComparisonTally(string Name, int Count, string Glyph, string Tone)
{
    public string AccessibleName => $"{Name}: {Count}";
}

/// <summary>
/// The Performance, Comparison and Bottleneck tabs of Gaming Boost. It shows what the capture manager and the store publish and
/// reads frame data from nowhere else. While hidden it draws nothing.
/// </summary>
public sealed partial class GamePerformanceViewModel : ObservableObject
{
    private readonly GamingBoostViewModel _page;
    private readonly CaptureManager _captures;
    private readonly IHistoryService _history;
    private SynchronizationContext? _ui;
    private DispatcherTimer? _refresh;
    private IReadOnlyList<double>? _shown;
    private bool _visible, _comparing;
    private string? _notice;
    private object?[] _noticeValues = [];
    private List<ComparisonRecord> _saved = [];

    internal GamePerformanceViewModel(GamingBoostViewModel page, CaptureManager captures, IHistoryService history)
    {
        (_page, _captures, _history) = (page, captures, history);
        captures.Changed += OnCaptureChanged;
        captures.MonitoringChanged += OnMonitoringChanged;
        Durations = [.. new int?[] { 30, 60, 120, 300, null }.Select(seconds => new CaptureChoice(() => seconds is { } value ? CaptureText.Seconds(value) : CaptureText.Text("GamingBoost.Capture.Manual"))
            { Time = seconds is { } time ? TimeSpan.FromSeconds(time) : null })];
        Delays = [.. new[] { 0, 5, 10, 20 }.Select(seconds => new CaptureChoice(() => CaptureText.Seconds(seconds)) { Time = TimeSpan.FromSeconds(seconds) })];
        (_duration, _delay) = (Durations[1], Delays[1]);
        _program = _sessionProgram = new(SessionProgramText);
        Programs.Add(_sessionProgram);
        ShowDelayTip = captures.Source.NeedsApproval;
    }

    internal CaptureManager Captures => _captures;
    internal Task? Loading { get; private set; }

    // ------------------------------------------------------------------ new capture

    private readonly CaptureChoice _sessionProgram;
    public IReadOnlyList<CaptureChoice> Durations { get; }
    public IReadOnlyList<CaptureChoice> Delays { get; }
    /// <summary>The program of the session, and the open programs once the user asks for them.</summary>
    public ObservableCollection<CaptureChoice> Programs { get; } = [];
    /// <summary>Sessions whose game is running. There is a choice only when several games are open.</summary>
    public ObservableCollection<GameSessionRow> RunningSessions { get; } = [];

    [ObservableProperty] private CaptureChoice? _duration;
    [ObservableProperty] private CaptureChoice? _delay;
    [ObservableProperty] private CaptureChoice? _program;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(StartCaptureCommand))] private GameSessionRow? _runningSession;
    [ObservableProperty] private string _scenario = "";
    [ObservableProperty] private string _resolution = "";
    [ObservableProperty] private string _graphicsSettings = "";
    [ObservableProperty] private string _fpsLimit = "";
    [ObservableProperty] private int _vSyncIndex;

    /// <summary>Windows will ask for approval at every capture; the page explains why and how to avoid it.</summary>
    public bool ShowDelayTip { get; }
    public bool HasRunningSession => RunningSessions.Count > 0;
    public bool HasSeveralSessions => RunningSessions.Count > 1;

    private string SessionProgramText() => RunningSession?.Session.Process is { } process
        ? LocalizationService.Current.Format("GamingBoost.Capture.SessionProgram", process.Executable) : CaptureText.Text("GamingBoost.Capture.SessionProgramNone");

    partial void OnRunningSessionChanged(GameSessionRow? value) => _sessionProgram.RefreshText();

    internal void RefreshSessions(IEnumerable<GameSessionRow> sessions)
    {
        var running = sessions.Where(row => row.Session.State == SessionState.Running).ToArray();
        foreach (var gone in RunningSessions.Except(running).ToArray()) RunningSessions.Remove(gone);
        foreach (var added in running.Except(RunningSessions).ToArray()) RunningSessions.Add(added);
        if (RunningSession is null || !RunningSessions.Contains(RunningSession)) RunningSession = RunningSessions.FirstOrDefault();
        _sessionProgram.RefreshText();
        OnPropertyChanged(nameof(HasRunningSession));
        OnPropertyChanged(nameof(ShowNeedsSession));
        OnPropertyChanged(nameof(HasSeveralSessions));
        StartCaptureCommand.NotifyCanExecuteChanged();
        ToggleMonitoringCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Lists the open programs, for a game that draws in another process than the one the session follows.</summary>
    internal async Task ListProgramsAsync()
    {
        await _page.ListAppsAsync();
        var chosen = Program?.Program;
        for (var index = Programs.Count - 1; index > 0; index--) if (Programs[index] != Program) Programs.RemoveAt(index);
        foreach (var app in _page.RunningApps.Where(app => app.App != chosen)) Programs.Add(new(app.ToString) { Program = app.App });
    }

    private bool CanStart => RunningSession?.Session.Process is not null && _captures.Current?.IsActive != true;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private void StartCapture()
    {
        if ((Program?.Program ?? RunningSession?.Session.Process) is not { } process) return;
        _ui = SynchronizationContext.Current;
        ShowNotice(null);
        double? limit = double.TryParse(FpsLimit, NumberStyles.AllowDecimalPoint, LocalizationService.Current.Culture, out var typed) && typed is > 0 and < 10000 ? typed : null;
        _stream = 0;
        var capture = _captures.Start(RunningSession!.Session, new(process.Id, process.Path, Duration?.Time, Delay?.Time ?? TimeSpan.Zero, new()
        {
            Scenario = Scenario.Trim(), Resolution = Resolution.Trim(), GraphicsSettings = GraphicsSettings.Trim(), FpsLimit = limit, VSync = (VSyncSetting)Math.Clamp(VSyncIndex, 0, 2),
        }));
        if (capture is not null) RefreshCapture();
    }

    // ------------------------------------------------------------------ live monitoring

    /// <summary>Live numbers for the overlay and this page until the session ends. Nothing is stored.</summary>
    internal void Monitor(GameSession session)
    {
        _ui ??= SynchronizationContext.Current;
        _captures.Monitor(session);
    }

    public bool IsMonitoring => _captures.Monitored is not null;
    public bool IsLive => IsCapturing || IsMonitoring;
    public string MonitorButtonText => CaptureText.Text(IsMonitoring ? "GamingBoost.Monitor.Stop" : "GamingBoost.Monitor.Start");
    public string MonitorStateText => _captures.Monitored is { } session ? LocalizationService.Current.Format("GamingBoost.Monitor.On", session.Game.Name)
        : _monitorEnd is { } reason ? $"{CaptureText.Text("GamingBoost.Monitor.Ended")} {CaptureText.Text(reason)}" : CaptureText.Text("GamingBoost.Monitor.Off");
    private string? _monitorEnd;
    private bool CanMonitor => IsMonitoring || RunningSession?.Session.Process is not null;

    [RelayCommand(CanExecute = nameof(CanMonitor))]
    private void ToggleMonitoring()
    {
        if (IsMonitoring) _captures.StopMonitoring();
        else if (RunningSession is { } row) Monitor(row.Session);
    }

    private void OnMonitoringChanged(string? reason)
    {
        _monitorEnd = reason;
        if (_ui is { } ui) ui.Post(_ => RefreshCapture(), null);
        else RefreshCapture();
    }

    private bool CanStop => _captures.Current is { State: CaptureState.WaitingForFrames or CaptureState.Capturing, Stopping.IsCancellationRequested: false };
    private bool CanCancel => _captures.Current is { State: CaptureState.Preparing or CaptureState.WaitingForFrames or CaptureState.Capturing, Discarded: false };

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void StopCapture() => End(discard: false);

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void CancelCapture() => End(discard: true);

    private void End(bool discard)
    {
        if (_captures.Current is not { } capture) return;
        _ = CaptureManager.StopAsync(capture, discard);
        RefreshCapture();
    }

    // ------------------------------------------------------------------ live

    public bool IsCapturing => _captures.Current?.IsActive == true;
    public string CaptureStateText => CaptureText.Text($"GamingBoost.Capture.State.{_captures.Current?.State ?? CaptureState.Inactive}");
    public string CaptureTone => _captures.Current?.State switch
    {
        CaptureState.Completed => "Success",
        CaptureState.Interrupted or CaptureState.Incomplete or CaptureState.Unavailable => "Warning",
        CaptureState.Failed => "Danger",
        null or CaptureState.Inactive => "Neutral",
        _ => "Info",
    };
    public string CaptureReason => _captures.Current is not { } capture ? "" : capture.NoFramesYet && capture.IsActive ? CaptureText.Text("GamingBoost.Capture.NoFramesYet")
        : capture.ReasonKey is { } reason ? CaptureText.Text(reason) : "";
    [ObservableProperty] private string _progressText = "";
    public IReadOnlyList<LiveValue> Live { get; } =
    [
        .. new[] { "Metric.Fps", "Metric.FrameTime", "Metric.AverageFps", "Metric.LowOnePercent", "Live.Gpu", "Live.GpuMemory", "Live.Cpu", "Live.BusiestCore", "Live.Memory", "Live.Disk" }
            .Select(key => new LiveValue("GamingBoost." + key)),
    ];
    public IReadOnlyList<HardwareTile> Hardware { get; } =
    [
        new("GamingBoost.Live.Cpu", "cpu"), new("GamingBoost.Live.Gpu", "gpu"), new("GamingBoost.Live.Memory", "memory"),
        new("GamingBoost.Live.GpuMemory", "gpu"), new("GamingBoost.Live.Disk", "drive"),
    ];
    [ObservableProperty] private string _stabilityText = CaptureText.Missing;
    [ObservableProperty] private string _stuttersText = "";
    /// <summary>The big number of the dashboard: the card names the unit, so only the value is shown.</summary>
    [ObservableProperty] private string _fpsNumber = CaptureText.Missing;
    [ObservableProperty] private string _monitorTimeText = CaptureText.Missing;
    private DateTimeOffset? _liveSince;
    public bool ShowNeedsSession => !HasRunningSession && !IsLive;
    public string LiveStateText => CaptureText.Text(IsCapturing ? "GamingBoost.Dashboard.State.Recording" : IsMonitoring ? "GamingBoost.Dashboard.State.Watching" : "GamingBoost.Dashboard.State.Idle");
    [ObservableProperty] private IReadOnlyList<object?> _liveFps = [];
    [ObservableProperty] private IReadOnlyList<object?> _liveFrameTimes = [];

    /// <summary>The numbers on screen follow their own clock, twice per second, and only while someone can see them.</summary>
    private void ShowLive()
    {
        if (_liveSince is { } since) MonitorTimeText = (DateTimeOffset.Now - since).ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture);
        if (_captures.Latest is not { } now) return;
        var system = now.System;
        ShowHardware(system, now.GpuMemoryTotal);
        FpsNumber = now.Fps is { } rate ? rate.ToString("N0", LocalizationService.Current.Culture) : CaptureText.Missing;
        StabilityText = now.LowOnePercent is { } low && now.AverageFps is > 0 and var mean ? (low / mean).ToString("P0", LocalizationService.Current.Culture) : CaptureText.Missing;
        StuttersText = now.Frames > 0 ? LocalizationService.Current.Format("GamingBoost.Dashboard.Stutters", now.Stutters) : "";
        string[] values =
        [
            CaptureText.Fps(now.Fps), CaptureText.Ms(now.FrameTime), CaptureText.Fps(now.AverageFps), now.LowOnePercent is null && now.Frames > 0 ? CaptureText.Text("GamingBoost.Metric.TooFew") : CaptureText.Fps(now.LowOnePercent),
            Join(CaptureText.Percent(system.GpuLoad), CaptureText.Unit(system.GpuTemperature, "°C"), CaptureText.Unit(system.GpuClock, "MHz"), CaptureText.Unit(system.GpuPower, "W")),
            system.GpuMemoryUsed is not null && now.GpuMemoryTotal is > 0 ? $"{CaptureText.Memory(system.GpuMemoryUsed)} / {CaptureText.Memory(now.GpuMemoryTotal)}" : CaptureText.Memory(system.GpuMemoryUsed),
            Join(CaptureText.Percent(system.CpuLoad), CaptureText.Unit(system.CpuTemperature, "°C"), CaptureText.Unit(system.CpuClock, "MHz")),
            CaptureText.Percent(system.BusiestCore),
            CaptureText.Percent(system.MemoryLoad),
            Join(CaptureText.Percent(system.DiskActive), system.DiskRate is null ? CaptureText.Missing : CaptureText.Bytes(system.DiskRate) + "/s"),
        ];
        for (var index = 0; index < values.Length; index++) Live[index].Value = values[index];
        ProgressText = _captures.Current is not { State: CaptureState.Capturing } capture ? "" : LocalizationService.Current.Format("GamingBoost.Capture.Progress", CaptureText.Seconds(now.Elapsed.TotalSeconds),
            capture.Request.Duration is { } duration ? CaptureText.Seconds(duration.TotalSeconds) : CaptureText.Seconds(CaptureLimits.Longest.TotalSeconds), now.Frames.ToString("N0", LocalizationService.Current.Culture));
        if (!ReferenceEquals(_shown, now.FpsHistory))
        {
            _shown = now.FpsHistory;
            (LiveFps, LiveFrameTimes) = ([.. now.FpsHistory.Cast<object?>()], [.. now.FrameTimeHistory.Cast<object?>()]);
        }

        static string Join(params string[] parts) => string.Join(" · ", parts.Where(part => part != CaptureText.Missing)) is { Length: > 0 } text ? text : CaptureText.Missing;
    }

    private void ShowHardware(SystemReading system, double? videoTotal)
    {
        static string Join(params string[] parts) => string.Join(" · ", parts.Where(part => part != CaptureText.Missing));
        Hardware[0].Show(system.CpuLoad / 100, CaptureText.Percent(system.CpuLoad),
            Join(CaptureText.Unit(system.CpuTemperature, "°C"), CaptureText.Unit(system.CpuClock, "MHz"),
                system.BusiestCore is { } core ? $"{CaptureText.Text("GamingBoost.Live.BusiestCore")} {CaptureText.Percent(core)}" : CaptureText.Missing));
        Hardware[1].Show(system.GpuLoad / 100, CaptureText.Percent(system.GpuLoad),
            Join(CaptureText.Unit(system.GpuTemperature, "°C"), CaptureText.Unit(system.GpuClock, "MHz"), CaptureText.Unit(system.GpuPower, "W")));
        Hardware[2].Show(system.MemoryLoad / 100, CaptureText.Percent(system.MemoryLoad), "");
        Hardware[3].Show(videoTotal is > 0 ? system.GpuMemoryUsed / videoTotal : null, CaptureText.Memory(system.GpuMemoryUsed),
            videoTotal is > 0 ? $"/ {CaptureText.Memory(videoTotal)}" : "");
        Hardware[4].Show(system.DiskActive / 100, CaptureText.Percent(system.DiskActive), system.DiskRate is null ? "" : CaptureText.Bytes(system.DiskRate) + "/s");
    }

    // Nothing measured means dashes: the dashboard never keeps the last numbers of a game that is gone.
    private void ClearLive()
    {
        foreach (var value in Live) value.Value = CaptureText.Missing;
        foreach (var tile in Hardware) tile.Show(null, CaptureText.Missing, "");
        (FpsNumber, StabilityText, StuttersText, MonitorTimeText, _shown) = (CaptureText.Missing, CaptureText.Missing, "", CaptureText.Missing, null);
        (LiveFps, LiveFrameTimes) = ([], []);
    }

    internal void SetActive(bool visible)
    {
        _visible = visible;
        UpdateClock();
    }

    internal bool IsRefreshing => _refresh?.IsEnabled == true;

    private void UpdateClock()
    {
        if (IsLive) _liveSince ??= DateTimeOffset.Now;
        else
        {
            _liveSince = null;
            ClearLive();
        }
        OnPropertyChanged(nameof(ShowNeedsSession));
        if (!_visible || !IsLive) { _refresh?.Stop(); return; }
        if (_refresh is null)
        {
            _refresh = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
            _refresh.Tick += (_, _) => ShowLive();
        }
        _refresh.Start();
        ShowLive();
    }

    private void OnCaptureChanged(GameCapture capture)
    {
        if (_ui is { } ui) ui.Post(_ => Changed(), null);
        else Changed();

        void Changed()
        {
            if (!capture.IsActive && capture.Record is { } record && _all.All(item => item.Id != record.Id)) Insert(record);
            RefreshCapture();
        }
    }

    private void RefreshCapture()
    {
        foreach (var name in new[] { nameof(IsCapturing), nameof(CaptureStateText), nameof(CaptureTone), nameof(CaptureReason), nameof(StreamOptions), nameof(HasStreams),
                     nameof(IsMonitoring), nameof(IsLive), nameof(MonitorButtonText), nameof(MonitorStateText), nameof(LiveStateText) }) OnPropertyChanged(name);
        if (_captures.Current is { NotSaved: true, IsActive: false }) ShowNotice("GamingBoost.Capture.NotSaved");
        StartCaptureCommand.NotifyCanExecuteChanged();
        StopCaptureCommand.NotifyCanExecuteChanged();
        CancelCaptureCommand.NotifyCanExecuteChanged();
        ToggleMonitoringCommand.NotifyCanExecuteChanged();
        UpdateClock();
    }

    // ------------------------------------------------------------------ stored captures

    private List<CaptureRecord> _all = [];
    public ObservableCollection<CaptureRow> Rows { get; } = [];
    public ObservableCollection<string> Games { get; } = [];

    [ObservableProperty] private string? _gameFilter;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCapture), nameof(Metrics), nameof(Conditions), nameof(Notes), nameof(FpsHistory), nameof(FrameTimeHistory), nameof(LongestHistory), nameof(DistributionBars),
        nameof(DistributionText), nameof(StreamOptions), nameof(HasStreams), nameof(SelectedStream), nameof(Findings), nameof(Cautions), nameof(NotAssessed),
        nameof(PrimaryFinding), nameof(OtherFindings), nameof(HasOtherFindings))]
    [NotifyCanExecuteChangedFor(nameof(ExportReportCommand), nameof(ExportMetricsCommand), nameof(ExportSamplesCommand), nameof(ExportJsonCommand), nameof(DeleteCaptureCommand), nameof(UseConditionsCommand))]
    private CaptureRow? _selectedCapture;

    public bool HasCapture => SelectedCapture is not null;
    public bool IsEmpty => _all.Count == 0;
    [ObservableProperty] private string _storageText = "";
    public string Notice => _notice is null ? "" : LocalizationService.Current.Format(_notice, _noticeValues);

    private CaptureRecord? Selected => SelectedCapture?.Record;
    public IReadOnlyList<CaptureLine> Metrics => Selected is { } capture ? CaptureText.Metrics(capture) : [];
    public IReadOnlyList<CaptureLine> Conditions => Selected is { } capture ? CaptureText.Conditions(capture) : [];
    public IReadOnlyList<string> Notes => Selected is { } capture ? CaptureText.Notes(capture) : [];
    // A second without frames is a real zero for FPS and a hole for the frame time.
    public IReadOnlyList<object?> FpsHistory => Whole(second => second.Frames);
    public IReadOnlyList<object?> FrameTimeHistory => Whole(second => second.FrameTime);
    public IReadOnlyList<object?> LongestHistory => Whole(second => second.LongestFrame);
    // The scale starts at zero; the empty steps before the fastest frame are left out of the drawing.
    private DistributionBin[] Bins => Selected?.Distribution.SkipWhile(bin => bin.Frames == 0).ToArray() ?? [];
    public IReadOnlyList<object?> DistributionBars => [.. Bins.Select(bin => (object?)bin.Frames)];
    public string DistributionText => Selected?.Metrics is { } metrics && Bins is [var first, ..] bins && bins.MaxBy(bin => bin.Frames) is { } most ? LocalizationService.Current.Format(
        "GamingBoost.Capture.DistributionText", CaptureText.Ms(first.From), CaptureText.Ms(bins[^1].From), CaptureText.Ms(most.From), CaptureText.Ms(most.To ?? metrics.LongestFrame), CaptureText.Ms(metrics.LongestFrame)) : "";

    private object?[] Whole(Func<CaptureSecond, double?> read)
    {
        var seconds = Selected?.Seconds ?? [];
        // The last second is almost never complete and would look like a drop.
        return [.. seconds.Take(seconds.Count > 2 ? seconds.Count - 1 : seconds.Count).Select(second => (object?)read(second))];
    }

    /// <summary>Reads the stored captures once, when one of the tabs is first opened.</summary>
    internal Task OpenAsync() => Loading ??= LoadAsync();
    /// <summary>Reads the store again, for tools that write captures into it directly.</summary>
    internal Task ReloadAsync() => Loading = LoadAsync();

    private async Task LoadAsync()
    {
        try
        {
            var (records, saved) = await Task.Run(() => (_captures.Store.Load(), _captures.Store.Comparisons()));
            _all = [.. records.UnionBy(_all, record => record.Id).OrderByDescending(record => record.Started)];
            _saved = [.. saved];
            if (_captures.Store.Unreadable is > 0 and var unreadable) ShowNotice("GamingBoost.Capture.Unreadable", unreadable);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("gamingboost.capture.load", error, "captures not listed");
            ShowNotice("GamingBoost.Capture.LoadFailed");
        }
        ShowCaptures(null);
    }

    private void Insert(CaptureRecord record)
    {
        _all.Insert(0, record);
        ShowCaptures(record.Id);
    }

    private void ShowCaptures(Guid? select)
    {
        var chosen = select ?? Selected?.Id;
        var filter = GameFilter;
        Games.Clear();
        foreach (var game in _all.Select(record => record.Game).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)) Games.Add(game);
        if (select is not null) filter = _all.First(record => record.Id == select).Game;
        GameFilter = filter is not null && Games.Contains(filter) ? filter : _all.FirstOrDefault()?.Game;
        ShowRows(chosen);
        OnPropertyChanged(nameof(IsEmpty));
        _ = MeasureStorageAsync();
    }

    partial void OnGameFilterChanged(string? value) => ShowRows(Selected?.Id);

    private void ShowRows(Guid? select)
    {
        var (before, after) = (Rows.Where(row => row.IsBefore).Select(row => row.Record.Id).ToHashSet(), Rows.Where(row => row.IsAfter).Select(row => row.Record.Id).ToHashSet());
        _comparing = true;
        Rows.Clear();
        foreach (var record in _all.Where(record => record.Game == GameFilter))
            Rows.Add(new(record, this) { IsBefore = before.Contains(record.Id), IsAfter = after.Contains(record.Id) });
        _comparing = false;
        SelectedCapture = Rows.FirstOrDefault(row => row.Record.Id == select) ?? Rows.FirstOrDefault();
        RefreshComparison();
        ShowSaved();
        _page.RefreshOverview();
    }

    /// <summary>The latest stored result of a game, for the overview.</summary>
    internal CaptureRecord? LastResult(string gameId) => _all.FirstOrDefault(record => record.GameId == gameId && record.Metrics is not null);

    private async Task MeasureStorageAsync()
    {
        try
        {
            var used = await Task.Run(_captures.Store.SampleBytes);
            StorageText = LocalizationService.Current.Format("GamingBoost.Capture.Storage", _all.Count, CaptureText.Bytes(used), CaptureText.Bytes(_captures.Store.SampleBudget));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { StorageText = ""; }
    }

    [RelayCommand(CanExecute = nameof(HasCapture))]
    private void DeleteCapture()
    {
        if (Selected is not { } capture || _page.Confirm?.Invoke(CaptureText.Text("GamingBoost.Capture.DeleteTitle"),
                LocalizationService.Current.Format("GamingBoost.Capture.DeleteBody", capture.Game, CaptureText.When(capture.Started)), "GamingBoost.Capture.Delete") != true) return;
        try { _captures.Store.Delete(capture.Id); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("gamingboost.capture.delete", error, "capture still there");
            ShowNotice("GamingBoost.Capture.DeleteFailed");
            return;
        }
        _all.RemoveAll(record => record.Id == capture.Id);
        ShowCaptures(null);
    }

    /// <summary>Copies the conditions of a capture to the form, so the next one is described the same way.</summary>
    [RelayCommand(CanExecute = nameof(HasCapture))]
    private void UseConditions()
    {
        if (Selected?.Conditions is not { } conditions) return;
        (Scenario, Resolution, GraphicsSettings, VSyncIndex) = (conditions.Scenario, conditions.Resolution, conditions.GraphicsSettings, (int)conditions.VSync);
        FpsLimit = conditions.FpsLimit?.ToString(LocalizationService.Current.Culture) ?? "";
        Duration = Durations.FirstOrDefault(choice => choice.Time?.TotalSeconds == Selected.RequestedSeconds) ?? Duration;
        ShowNotice("GamingBoost.Capture.ConditionsCopied");
    }

    // Another image of the same process can be chosen while the samples of all of them are still in memory.
    private GameCapture? LastOf(CaptureRecord? record) => _captures.Current is { IsActive: false, Streams.Count: > 1 } last && last.Id == record?.Id ? last : null;
    public bool HasStreams => LastOf(Selected) is not null;
    public IReadOnlyList<string> StreamOptions => LastOf(Selected)?.Streams.Select((stream, index) =>
        LocalizationService.Current.Format("GamingBoost.Capture.Stream", index + 1, CaptureText.RuntimeOf(stream.Runtime), stream.Frames.Count.ToString("N0", LocalizationService.Current.Culture))).ToArray() ?? [];
    private int _stream;
    public int SelectedStream
    {
        get => LastOf(Selected) is null ? -1 : _stream;
        set
        {
            if (value < 0 || value == _stream || LastOf(Selected) is not { } capture || value >= capture.Streams.Count) return;
            _stream = value;
            _captures.Keep(capture, capture.Streams[value], capture.Record!);
            _all[_all.FindIndex(record => record.Id == capture.Id)] = capture.Record!;
            ShowCaptures(capture.Id);
        }
    }

    // ------------------------------------------------------------------ comparison

    [ObservableProperty] private IReadOnlyList<ComparisonLine> _comparison = [];
    [ObservableProperty] private IReadOnlyList<ComparisonHighlight> _highlights = [];
    [ObservableProperty] private IReadOnlyList<ComparisonTally> _tallies = [];
    [ObservableProperty] private IReadOnlyList<string> _comparisonDifferences = [];
    [ObservableProperty] private IReadOnlyList<string> _comparisonWarnings = [];
    [ObservableProperty] private string _comparisonMissing = "";
    [ObservableProperty] private string _comparisonSides = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SaveComparisonCommand), nameof(ExportComparisonCommand))]
    [NotifyPropertyChangedFor(nameof(HasNoComparison))] private bool _hasComparison;
    public bool HasNoComparison => !HasComparison;
    public ObservableCollection<SavedComparisonRow> SavedComparisons { get; } = [];
    public bool HasSaved => SavedComparisons.Count > 0;

    private IReadOnlyList<CaptureRecord> Side(bool before) => [.. Rows.Where(row => before ? row.IsBefore : row.IsAfter).Select(row => row.Record)];

    internal void RefreshComparison()
    {
        if (_comparing) return;
        var (before, after) = (Side(true), Side(false));
        HasComparison = CaptureComparison.CanCompare(before, after);
        if (!HasComparison)
        {
            (Comparison, ComparisonDifferences, ComparisonWarnings, ComparisonMissing, ComparisonSides) = ([], [], [], "", "");
            (Highlights, Tallies) = ([], []);
            return;
        }
        var result = CaptureComparison.Compare(before, after);
        Comparison = [.. result.Rows.Select(row => new ComparisonLine(CaptureText.NameOf(row.Metric), CaptureText.SideOf(row.Metric, row.Before), CaptureText.SideOf(row.Metric, row.After),
            CaptureText.DifferenceOf(row), CaptureText.VerdictOf(row.Verdict), row.Verdict switch
            {
                ComparisonVerdict.Improvement => "Success",
                ComparisonVerdict.Regression => "Danger",
                ComparisonVerdict.ObservedRegression => "Warning",
                _ => "Neutral",
            }, CaptureText.Text($"GamingBoost.Metric.{row.Metric}.Tip")))];
        ComparisonDifferences = result.Differences.Count == 0 ? [CaptureText.Text("GamingBoost.Compare.NoDifferences")] : [.. result.Differences.Select(CaptureText.DifferenceText)];
        ComparisonWarnings = [.. result.WarningKeys.Append("GamingBoost.Compare.Warning.Cause").Select(CaptureText.Text)];
        ComparisonMissing = CaptureText.MissingText(result);
        ComparisonSides = SidesText(before, after);
        Highlights = [.. new[] { ComparedMetric.AverageFps, ComparedMetric.LowOnePercent, ComparedMetric.MedianFrameTime, ComparedMetric.Pacing }
            .Select(metric => Highlight(result.Rows.First(row => row.Metric == metric)))];
        Tallies =
        [
            Tally("Gains", "▲", "Success", "▲", "↗"), Tally("Regressions", "▼", "Danger", "▼", "↘"),
            Tally("Unchanged", "=", "Neutral", "="), Tally("Inconclusive", "?", "Neutral", "?"),
        ];
    }

    private ComparisonTally Tally(string key, string glyph, string tone, params string[] counted) =>
        new(CaptureText.Text("GamingBoost.Compare.Tally." + key), Highlights.Count(line => counted.Contains(line.Glyph)), glyph, tone);

    // The bars only draw the two values the table already shows; the verdict comes from the comparison, unchanged.
    private static ComparisonHighlight Highlight(ComparedRow row)
    {
        var (before, after) = (row.Before.Value ?? 0, row.After.Value ?? 0);
        var largest = Math.Max(before, after);
        var (glyph, tone) = row.Verdict switch
        {
            ComparisonVerdict.Improvement => ("▲", "Success"),
            ComparisonVerdict.ObservedImprovement => ("↗", "Success"),
            ComparisonVerdict.Regression => ("▼", "Danger"),
            ComparisonVerdict.ObservedRegression => ("↘", "Warning"),
            ComparisonVerdict.NoRelevantChange => ("=", "Neutral"),
            ComparisonVerdict.Inconclusive => ("?", "Neutral"),
            _ => ("–", "Neutral"),
        };
        return new(CaptureText.NameOf(row.Metric), CaptureText.Text(CaptureComparison.HigherIsBetter(row.Metric) ? "GamingBoost.Compare.HigherIsBetter" : "GamingBoost.Compare.LowerIsBetter"),
            CaptureText.SideOf(row.Metric, row.Before), CaptureText.SideOf(row.Metric, row.After), largest > 0 ? before / largest : 0, largest > 0 ? after / largest : 0,
            CaptureText.DifferenceOf(row), CaptureText.VerdictOf(row.Verdict), glyph, tone);
    }

    private static string SidesText(IReadOnlyList<CaptureRecord> before, IReadOnlyList<CaptureRecord> after) => LocalizationService.Current.Format("GamingBoost.Compare.Sides",
        before.Count, CaptureText.Seconds(before.Sum(record => record.Metrics!.Seconds)), before.Sum(record => record.Metrics!.Frames).ToString("N0", LocalizationService.Current.Culture),
        after.Count, CaptureText.Seconds(after.Sum(record => record.Metrics!.Seconds)), after.Sum(record => record.Metrics!.Frames).ToString("N0", LocalizationService.Current.Culture));

    [RelayCommand(CanExecute = nameof(HasComparison))]
    private async Task SaveComparisonAsync()
    {
        var (before, after) = (Side(true), Side(false));
        var record = new ComparisonRecord(Guid.NewGuid(), before[0].GameId, before[0].Game, DateTimeOffset.Now, [.. before.Select(item => item.Id)], [.. after.Select(item => item.Id)]);
        if (!StoreComparisons([record, .. _saved])) return;
        ShowNotice("GamingBoost.Compare.Saved");
        var rows = CaptureComparison.Compare(before, after).Rows.Take(3).Where(row => row.Verdict != ComparisonVerdict.NotAvailable);
        await _history.AddAsync(new Models.HistoryRecord
        {
            Timestamp = record.At, Type = Models.HistoryType.GamingBoost, Status = Models.HistoryStatus.Success, Target = record.Game, Details = LocalizationService.Source("GamingBoost.History.Comparison"),
            Message = string.Join('\n', rows.Select(row => LocalizationService.Source("GamingBoost.History.ComparisonLine", LocalizationService.Source($"GamingBoost.Metric.{row.Metric}"),
                Whole(row.Before.Value), Whole(row.After.Value), LocalizationService.Source($"GamingBoost.Verdict.{row.Verdict}")))),
        });
        await _page.RefreshHistoryAsync();
        static string Whole(double? value) => Math.Round(value ?? 0).ToString(CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    private void OpenComparison(SavedComparisonRow? row)
    {
        if (row is null) return;
        _comparing = true;
        foreach (var capture in Rows) (capture.IsBefore, capture.IsAfter) = (row.Record.Before.Contains(capture.Record.Id), row.Record.After.Contains(capture.Record.Id));
        _comparing = false;
        RefreshComparison();
        var found = Side(true).Count + Side(false).Count;
        ShowNotice(found < row.Record.Before.Count + row.Record.After.Count ? "GamingBoost.Compare.CapturesGone" : null);
    }

    /// <summary>Removes only the saved choice. The captures stay.</summary>
    [RelayCommand]
    private void DeleteComparison(SavedComparisonRow? row)
    {
        if (row is not null) StoreComparisons([.. _saved.Where(item => item.Id != row.Record.Id)]);
    }

    private bool StoreComparisons(List<ComparisonRecord> comparisons)
    {
        try { _captures.Store.SaveComparisons(comparisons); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("gamingboost.compare.save", error, "comparisons unchanged");
            ShowNotice("GamingBoost.Capture.NotSaved");
            return false;
        }
        _saved = comparisons;
        ShowSaved();
        return true;
    }

    private void ShowSaved()
    {
        SavedComparisons.Clear();
        foreach (var record in _saved.Where(item => item.Game == GameFilter))
            SavedComparisons.Add(new($"{record.Game} · {CaptureText.When(record.At)}", LocalizationService.Current.Format("GamingBoost.Compare.SavedDetails", record.Before.Count, record.After.Count)) { Record = record });
        OnPropertyChanged(nameof(HasSaved));
    }

    // ------------------------------------------------------------------ findings

    // The page reads it through six properties at every choice; one analysis serves them all.
    private (CaptureRecord Capture, Diagnosis Result)? _diagnosed;
    private Diagnosis? Diagnosed => Selected is not { } capture ? null
        : (_diagnosed is { } last && ReferenceEquals(last.Capture, capture) ? last : (_diagnosed = (capture, BottleneckAnalysis.Analyze(capture))).Value).Result;

    public IReadOnlyList<FindingRow> Findings => Diagnosed?.Findings.Select(finding =>
    {
        var key = $"GamingBoost.Finding.{finding.Kind}";
        return new FindingRow(CaptureText.Text(key), CaptureText.GradeOf(finding.Grade),
            finding.Grade == FindingGrade.Consistent && finding.Kind is not (FindingKind.GpuLimit or FindingKind.FrameRateCap) ? "Warning" : "Neutral", // a card in full use and a cap are not defects
             CaptureText.IntervalOf(finding),
            [.. finding.Evidence.Select(CaptureText.EvidenceOf)], CaptureText.Text(key + ".Body"), CaptureText.Text(key + ".Tip"), CaptureText.Text(key + ".Limit"),
            finding.Kind switch
            {
                FindingKind.CpuLimit => "cpu", FindingKind.GpuLimit or FindingKind.VideoMemoryPressure => "gpu", FindingKind.MemoryPressure => "memory",
                FindingKind.StorageStutter => "drive", FindingKind.FrameRateCap or FindingKind.ThermalLimit => "perf", _ => "diagnosis",
            },
            finding.Grade switch { FindingGrade.Consistent => 3, FindingGrade.Indications => 2, _ => 1 });
    }).OrderByDescending(finding => finding.Confidence).ToArray() ?? [];
    // One possible limitation leads; the others are not presented as simultaneous problems.
    public FindingRow? PrimaryFinding => Findings.FirstOrDefault();
    public IReadOnlyList<FindingRow> OtherFindings => [.. Findings.Skip(1)];
    public bool HasOtherFindings => OtherFindings.Count > 0;
    public IReadOnlyList<string> Cautions => Diagnosed?.CautionKeys.Select(CaptureText.Text).ToArray() ?? [];
    public string NotAssessed => Diagnosed is { NotAssessed.Count: > 0 } diagnosis ? LocalizationService.Current.Format("GamingBoost.Diagnosis.NotAssessed",
        string.Join(", ", diagnosis.NotAssessed.Select(kind => CaptureText.Text($"GamingBoost.Finding.{kind}")))) : "";

    // ------------------------------------------------------------------ history

    /// <summary>Waits for the capture of a session that ended and describes all of them for the history, in the source language it stores.</summary>
    internal async Task<IReadOnlyList<string>> HistoryLinesAsync(GameSession session)
    {
        if (_captures.Current is { } current && current.Session == session) await current.Completion;
        await OpenAsync();
        var lines = new List<string>();
        foreach (var capture in _all.Where(record => record.Session == session.Id && record.Metrics is not null).Reverse())
        {
            var metrics = capture.Metrics!;
            lines.Add(LocalizationService.Source(metrics.LowOnePercent is null ? "GamingBoost.History.CaptureNoLow" : "GamingBoost.History.Capture",
                Whole(metrics.Seconds), Whole(metrics.AverageFps), Whole(metrics.LowOnePercent), Whole(metrics.StuttersPerMinute)));
            if (BottleneckAnalysis.Analyze(capture).Findings.FirstOrDefault(finding => finding.Kind != FindingKind.Inconclusive) is { } finding)
                lines.Add(LocalizationService.Source("GamingBoost.History.Finding", LocalizationService.Source($"GamingBoost.Finding.{finding.Kind}"), LocalizationService.Source($"GamingBoost.Grade.{finding.Grade}")));
        }
        return lines;
        static string Whole(double? value) => Math.Round(value ?? 0).ToString(CultureInfo.InvariantCulture);
    }

    // ------------------------------------------------------------------ export

    [RelayCommand(CanExecute = nameof(HasCapture))]
    private Task ExportReportAsync() => ExportAsync("GamingBoost.Export.Report", ".txt", CaptureExporter.Report);
    [RelayCommand(CanExecute = nameof(HasCapture))]
    private Task ExportMetricsAsync() => ExportAsync("GamingBoost.Export.Metrics", ".csv", _ => CaptureExporter.MetricsCsv([.. Rows.Select(row => row.Record)]));
    [RelayCommand(CanExecute = nameof(HasCapture))]
    private Task ExportJsonAsync() => ExportAsync("GamingBoost.Export.Data", ".json", CaptureExporter.Json);

    private bool HasSamples => Selected?.SamplesKept == true;

    [RelayCommand(CanExecute = nameof(HasSamples))]
    private async Task ExportSamplesAsync()
    {
        if (Selected is not { } capture || Pick(capture, "GamingBoost.Export.Samples", ".csv") is not { } path) return;
        await FinishExportAsync(path, async () =>
        {
            await using var samples = _captures.Store.OpenSamples(capture.Id) ?? throw new FileNotFoundException();
            using var reader = new StreamReader(samples);
            await CaptureExporter.WriteAsync(path, await reader.ReadToEndAsync());
        });
    }

    [RelayCommand(CanExecute = nameof(HasComparison))]
    private async Task ExportComparisonAsync()
    {
        var (before, after) = (Side(true), Side(false));
        if (Pick(after[0], "GamingBoost.History.Comparison", ".txt") is { } path) await FinishExportAsync(path, () => CaptureExporter.WriteAsync(path, CaptureExporter.Report(before, after)));
    }

    private async Task ExportAsync(string name, string extension, Func<CaptureRecord, string> write)
    {
        if (Selected is { } capture && Pick(capture, name, extension) is { } path) await FinishExportAsync(path, () => CaptureExporter.WriteAsync(path, write(capture)));
    }

    private string? Pick(CaptureRecord capture, string name, string extension) => _page.PickExportFile?.Invoke(CaptureExporter.SuggestedName(capture, CaptureText.Text(name)) + extension);

    private async Task FinishExportAsync(string path, Func<Task> write)
    {
        try
        {
            await write();
            ShowNotice("GamingBoost.Export.Done", Path.GetFileName(path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            DiagnosticTrace.Operation("gamingboost.capture.export", error, "file not written");
            ShowNotice("GamingBoost.Export.Failed");
        }
    }

    private void ShowNotice(string? key, params object?[] values)
    {
        (_notice, _noticeValues) = (key, values);
        OnPropertyChanged(nameof(Notice));
    }

    internal void RefreshText()
    {
        foreach (var choice in Durations.Concat(Delays).Concat(Programs)) choice.RefreshText();
        foreach (var value in Live) value.RefreshText();
        foreach (var row in Rows) row.RefreshText();
        OnPropertyChanged(string.Empty);
        RefreshComparison();
        ShowSaved();
        _ = MeasureStorageAsync();
    }
}
