using System.ComponentModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Tools;

namespace WinCoreManager.ViewModels;

/// <summary>An action that can be scheduled, with the reason when this computer does not offer it.</summary>
public sealed partial class PowerOption : ObservableObject
{
    private readonly PowerScheduleViewModel _owner;
    internal PowerOption(PowerScheduleViewModel owner, PowerAction action) => (_owner, Action) = (owner, action);

    internal PowerAction Action { get; }
    internal PowerSupport Support { get; set; }
    public string Name => LocalizationService.Current[$"Tools.Power.Action.{Action}"];
    public string About => LocalizationService.Current[IsAvailable ? $"Tools.Power.About.{Action}" : $"Tools.Power.Support.{Support}"];
    public bool IsAvailable => Support == PowerSupport.Available;
    public string Symbol => Action switch { PowerAction.Lock => "locked", PowerAction.Restart => "update", PowerAction.SignOut => "external", _ => "power" };

    public bool IsSelected
    {
        get => _owner.Selected == Action;
        set { if (value) _owner.Select(Action); }
    }

    internal void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>Schedules one power action. The clock only runs while there is a schedule, and the schedule only lives in this process.</summary>
public sealed partial class PowerScheduleViewModel : ViewModelBase
{
    private readonly IPowerSystem _system;
    private readonly IHistoryService _history;
    private readonly PowerSchedule _schedule;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _clock;
    private PowerStage _stage;
    private Func<string>? _notice;

    internal PowerScheduleViewModel(IPowerSystem system, IHistoryService history)
    {
        (_system, _history) = (system, history);
        _schedule = new(system, () => Busy?.Invoke() == true);
        _schedule.Changed += OnScheduleChanged;
        _clock = new(DispatcherPriority.Normal, _dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += async (_, _) => await TickAsync();
        Options = [.. Enum.GetValues<PowerAction>().Select(action => new PowerOption(this, action))];
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
    }

    private static LocalizationService Text => LocalizationService.Current;

    internal Func<string, string, string, bool>? Confirm { get; set; }
    /// <summary>An operation of WinCore that the action would interrupt.</summary>
    internal Func<bool>? Busy { get; set; }
    /// <summary>Raised when the warning before the action has to appear.</summary>
    internal event Action? WarningStarted;

    public IReadOnlyList<PowerOption> Options { get; }
    public IReadOnlyList<int> HourChoices { get; } = [.. Enumerable.Range(0, 25)];
    public IReadOnlyList<string> ClockHours { get; } = [.. Enumerable.Range(0, 24).Select(hour => hour.ToString("00"))];
    public IReadOnlyList<int> MinuteChoices { get; } = [.. Enumerable.Range(0, 60)];
    public IReadOnlyList<string> ClockMinutes { get; } = [.. Enumerable.Range(0, 60).Select(minute => minute.ToString("00"))];

    internal PowerAction Selected { get; private set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsClockTime))] private bool _isDuration = true;
    public bool IsClockTime { get => !IsDuration; set => IsDuration = !value; }
    [ObservableProperty] private int _hours = 1;
    [ObservableProperty] private int _minutes;
    [ObservableProperty] private int _clockHour = 23;
    [ObservableProperty] private int _clockMinute;

    internal PowerStage Stage => _schedule.Stage;
    public bool IsActive => _schedule.IsActive;
    public bool IsIdle => !IsActive;
    public bool IsWarning => Stage == PowerStage.Warning;
    public string ActionText => Text["Tools.Power.Action." + _schedule.Action];
    public string ExpectedText => Stage is PowerStage.Waiting or PowerStage.Warning ? Text.Format("Tools.Power.Expected", When()) : "";
    // The last second is shown until it ends.
    public string RemainingText => TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(_schedule.Remaining.TotalSeconds))) is var left && left.TotalHours >= 1
        ? $"{(int)left.TotalHours}:{left.Minutes:00}:{left.Seconds:00}" : $"{left.Minutes:00}:{left.Seconds:00}";
    public string StageText => IsActive ? Text["Tools.Power.Stage." + Stage] : "";
    public string ShutdownText => Text.Format("Shutdown.OpPowerSchedule", ActionText);
    public string Notice => _notice?.Invoke() ?? "";

    private string When()
    {
        var expected = _schedule.Expected;
        var today = TimeZoneInfo.ConvertTime(_system.UtcNow, _system.Zone).Date;
        return expected.Date == today ? expected.ToString("t", Text.Culture) : $"{expected.ToString("dddd", Text.Culture)}, {expected.ToString("t", Text.Culture)}";
    }

    /// <summary>Asks Windows what this computer can do. Called when the tab opens, because hibernation can be turned on meanwhile.</summary>
    internal void Refresh()
    {
        foreach (var option in Options)
        {
            option.Support = _system.Support(option.Action);
            option.Refresh();
        }
        if (Options.First(option => option.Action == Selected) is { IsAvailable: false } && Options.FirstOrDefault(option => option.IsAvailable) is { } first) Select(first.Action);
    }

    internal void Select(PowerAction action)
    {
        Selected = action;
        foreach (var option in Options) option.Refresh();
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void Start()
    {
        Say(null);
        var duration = new TimeSpan(Hours, Minutes, 0);
        var time = new TimeOnly(ClockHour, ClockMinute);
        var expected = IsDuration ? _system.UtcNow + duration : PowerSchedule.Next(time, _system.UtcNow, _system.Zone);
        if (IsDuration && (duration < PowerSchedule.Shortest || duration > PowerSchedule.Longest)) { Say(() => Text["Tools.Power.BadDuration"]); return; }
        if (expected is not { } moment) { Say(() => Text["Tools.Power.BadTime"]); return; }
        if (_system.Support(Selected) != PowerSupport.Available) { Refresh(); Say(() => Text["Tools.Power.Unavailable"]); return; }

        var local = TimeZoneInfo.ConvertTime(moment, _system.Zone);
        var lines = new List<string> { Text.Format("Tools.Power.Confirm.Text", $"{local.ToString("dddd", Text.Culture)}, {local.ToString("t", Text.Culture)}") };
        if (Selected is PowerAction.ShutDown or PowerAction.Restart or PowerAction.SignOut) lines.Add(Text["Tools.Power.Confirm.Save"]);
        lines.Add(Text["Tools.Power.Confirm.Visibility"]);
        lines.Add(Text["Tools.Power.Confirm.Open"]);
        if (Confirm?.Invoke(Text.Format("Tools.Power.Confirm.Title", Text["Tools.Power.Action." + Selected]), string.Join(Environment.NewLine + Environment.NewLine, lines), "Tools.Power.Confirm.Do") != true) return;
        // A duration counts from the confirmation, and a time of day is calculated again.
        if (!(IsDuration ? _schedule.Start(Selected, duration) : _schedule.Start(Selected, time))) Say(() => Text["Tools.Power.Unavailable"]);
    }

    [RelayCommand(CanExecute = nameof(IsActive))]
    internal void Cancel() => _schedule.Cancel();

    internal async Task TickAsync()
    {
        await _schedule.Tick();
        OnPropertyChanged(nameof(RemainingText));
        // A clock that was changed moves what is left and not the time that was chosen, and the other way around for a duration.
        OnPropertyChanged(nameof(ExpectedText));
    }

    private void OnScheduleChanged()
    {
        var before = _stage;
        _stage = Stage;
        _clock.IsEnabled = IsActive;
        OnPropertyChanged(string.Empty);
        StartCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        if (_stage == PowerStage.Warning && before != PowerStage.Warning) WarningStarted?.Invoke();
        if (_stage != PowerStage.Idle) return;
        var (action, end, error) = (_schedule.Action, _schedule.End, _schedule.Error);
        Say(() => Text["Tools.Power.Action." + action] + ": " + Text.Format("Tools.History.End." + end, error));
        _ = RecordAsync(action, end, error);
    }

    private async Task RecordAsync(PowerAction action, PowerEnd end, int error)
    {
        try
        {
            await _history.AddAsync(new()
            {
                Type = HistoryType.Tools, Target = LocalizationService.Source($"Tools.History.Power.{action}"),
                Details = LocalizationService.Source($"Tools.History.End.{end}", error),
                Status = end switch { PowerEnd.Requested => HistoryStatus.Success, PowerEnd.Cancelled => HistoryStatus.Cancelled, PowerEnd.Failed => HistoryStatus.Failure, _ => HistoryStatus.NotExecutable },
                ExitCode = end == PowerEnd.Failed ? error : null,
            });
        }
        catch (Exception failure) when (failure is not OutOfMemoryException) { DiagnosticTrace.Operation("tools.history", failure, "the record could not be saved"); }
    }

    private void Say(Func<string>? notice)
    {
        _notice = notice;
        OnPropertyChanged(nameof(Notice));
    }

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_dispatcher.CheckAccess())
        {
            if (!_dispatcher.HasShutdownStarted) _dispatcher.BeginInvoke(() => OnLanguageChanged(sender, e));
            return;
        }
        foreach (var option in Options) option.Refresh();
        OnPropertyChanged(string.Empty);
    }
}
