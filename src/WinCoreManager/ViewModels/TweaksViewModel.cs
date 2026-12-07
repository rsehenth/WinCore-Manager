using WinCoreManager.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.ViewModels;

public partial class TweakRow : ObservableObject
{
    public override string ToString() => Localization.PresentationText.Translate(Label, Localization.LocalizationService.Current.Culture);

    public TweakReading Reading { get; }
    public string Label => Reading.Label;
    public IReadOnlyList<TweakChoice> Choices => Reading.Choices;
    public string CurrentText => Reading.Choices.FirstOrDefault(choice => choice.Value == Reading.Current)?.Label
        ?? (Reading.Current is null ? LocalizationService.Source("Message.Unavailable") : Reading.Current.Plan?.ToString() ?? $"{Reading.Current.Number} s");
    public string Details => Reading.Restriction is { } restriction ? $"{CurrentText} · {restriction}" : LocalizationService.Source("Message.Current0", CurrentText);
    public bool CanEdit => Reading.Current is not null && Reading.Restriction is null && Choices.Count > 1;
    public bool Changed => Choice is not null && Choice.Value != Reading.Current;

    [ObservableProperty] private TweakChoice? _choice;

    public TweakRow(TweakReading reading)
    {
        Reading = reading;
        _choice = reading.Choices.FirstOrDefault(choice => choice.Value == reading.Current);
    }
}

public partial class TweaksViewModel : ViewModelBase
{
    private readonly TweakService _service;
    private readonly RestorePointService _restore;
    private readonly IWindowsFeatureConfirmation _confirmation;
    private CancellationTokenSource _queries = new();
    private Task? _opening;
    private Task? _powerRead;
    private Task? _folderRead;
    private Task? _visualRead;
    private Task? _protectionRead;
    private Task? _restoreRead;
    private Task? _undoRead;
    private TweakChange? _undo;
    private TweakSetting? _changingSetting;
    private int _undoRevision;
    private bool _stopped;
    private bool _active = true;
    private bool _restoreQueryAvailable;

    [ObservableProperty] private IReadOnlyList<TweakRow> _power = [];
    [ObservableProperty] private IReadOnlyList<TweakRow> _folderOptions = [];
    [ObservableProperty] private string _powerStatus = "";
    [ObservableProperty] private string _folderStatus = "";
    [ObservableProperty] private LocalizedMessages _performanceStatus = new();
    [ObservableProperty] private LocalizedMessages _protectionStatus = new();
    [ObservableProperty] private LocalizedMessages _status = new();
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _restoreStatus = LocalizationService.Source("Message.WaitingForScan");
    [ObservableProperty] private string _restoreDescription = "";
    [ObservableProperty] private string _undoText = LocalizationService.Source("Message.NoChangeToUndo");

    /// <summary>Seção de aplicativos em segundo plano; null apenas em contextos sem o serviço.</summary>
    public BackgroundAppsViewModel? BackgroundApps { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    [NotifyPropertyChangedFor(nameof(CanEditPower))]
    private bool _isPowerLoading;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    [NotifyPropertyChangedFor(nameof(CanEditFolders))]
    private bool _isFolderLoading;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenPerformanceCommand))]
    private bool _isPerformanceLoading;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenPerformanceCommand))]
    private bool _performanceAvailable;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenProtectionCommand))]
    private bool _isProtectionLoading;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenProtectionCommand))]
    private bool _protectionAvailable;

    [ObservableProperty] private bool _isRestoreLoading;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    private bool _isUndoLoading;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenPerformanceCommand))]
    [NotifyPropertyChangedFor(nameof(CanEditPower))]
    [NotifyPropertyChangedFor(nameof(CanEditFolders))]
    private bool _isChanging;

    public bool CanEditPower => !_stopped && !IsPowerLoading && !IsChanging;
    public bool CanEditFolders => !_stopped && !IsFolderLoading && !IsChanging;
    public bool IsBusy => IsPowerLoading || IsFolderLoading || IsPerformanceLoading || IsProtectionLoading || IsRestoreLoading
        || IsUndoLoading || IsChanging || IsOptimizationLoading || IsAnimationLoading || IsHibernationLoading
        || BackgroundApps?.IsBusy == true;

    public TweaksViewModel(TweakService service, RestorePointService restore, IWindowsFeatureConfirmation confirmation,
        BackgroundAppsViewModel? backgroundApps = null)
    {
        Title = LocalizationService.Source("Message.Tweaks");
        _service = service;
        _restore = restore;
        _confirmation = confirmation;
        BackgroundApps = backgroundApps;
        Page = new(RefreshCommand);
    }

    private static bool IsPower(TweakSetting setting) => setting <= TweakSetting.SleepDc;
    private static bool IsFolderOption(TweakSetting setting) => setting >= TweakSetting.FileExtensions;

    private bool CanApply(TweakRow? row) => row is { CanEdit: true, Changed: true } &&
        (IsPower(row.Reading.Address.Setting) ? CanEditPower && Power.Contains(row) : CanEditFolders && FolderOptions.Contains(row));

    private bool CanUndo() => !_stopped && !IsChanging && !IsUndoLoading && _undo is { Address.Setting: var setting } &&
        (IsPower(setting) ? !IsPowerLoading : !IsFolderOption(setting) || !IsFolderLoading);

    private bool CanOpenPerformance() => !_stopped && !IsPerformanceLoading && PerformanceAvailable &&
        (!IsChanging || _changingSetting is <= TweakSetting.SleepDc or >= TweakSetting.FileExtensions);

    private bool CanOpenProtection() => !_stopped && !IsProtectionLoading && ProtectionAvailable;

    internal Task OpenAsync()
    {
        _active = true;
        if (Page.ShowSelector)
        {
            BackgroundApps?.ResumeSessionQueries();
            _ = LoadAdvancedIfNeededAsync();
            return OpenSessionAsync();
        }
        return _opening is { IsCompleted: false } ? _opening : _opening = RefreshPageAsync(force: false);
    }

    internal void SuspendQueries(bool immediate = false)
    {
        if (!_active || _stopped) return;
        _active = false;
        if (Page.ShowSelector)
        {
            BackgroundApps?.SuspendSessionQueries(immediate);
            CancelDelivery();
            return;
        }
        BackgroundApps?.SuspendQueries();
        _queries.Cancel();
        _queries.Dispose();
        _queries = new();
        _opening = _powerRead = _folderRead = _visualRead = _protectionRead = _restoreRead = _undoRead = null;
        _optimizationRead = _animationRead = _hibernationRead = null;
        IsPowerLoading = IsFolderLoading = IsPerformanceLoading = IsProtectionLoading = IsRestoreLoading
            = IsUndoLoading = IsOptimizationLoading = IsAnimationLoading = IsHibernationLoading = false;
    }

    internal void StopQueries()
    {
        if (_stopped) return;
        _stopped = true;
        CancelDelivery();
        BackgroundApps?.StopQueries();
        _queries.Cancel();
        _queries.Dispose();
        _completed.Clear();
    }

    [RelayCommand]
    private Task RefreshAsync()
    {
        Message = "";
        if (!Page.ShowSelector) return RefreshPageAsync(force: true);
        if (_opening is { IsCompleted: false }) return _opening;
        if (!_active || _stopped || IsChanging) return Task.CompletedTask;
        _completed.Clear();
        _advancedLoaded = false;
        _optimization?.InvalidateDelivery();
        return Task.WhenAll(_opening = LoadSessionAsync(force: true), LoadAdvancedIfNeededAsync());
    }

    private Task RefreshPageAsync(bool force)
    {
        if (_stopped) return Task.CompletedTask;
        var settings = IsChanging ? Task.CompletedTask : Task.WhenAll(
            ReadOnce(ref _powerRead, LoadPowerAsync), ReadOnce(ref _folderRead, LoadFoldersAsync), ReadOnce(ref _undoRead, LoadUndoAsync));
        return Task.WhenAll(settings,
            ReadOnce(ref _visualRead, LoadVisualToolAsync), ReadOnce(ref _protectionRead, LoadProtectionToolAsync),
            ReadOnce(ref _restoreRead, LoadRestoreAsync),
            RefreshOptimizationAsync(force),
            (force ? BackgroundApps?.RefreshAsync() : BackgroundApps?.RefreshIfStaleAsync()) ?? Task.CompletedTask);
    }

    private static Task ReadOnce(ref Task? running, Func<Task> read) => running is { IsCompleted: false } ? running : running = read();

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync(TweakRow? row)
    {
        if (!CanApply(row) || row?.Choice is not { } choice) return;
        await ChangeAsync(row.Reading.Address.Setting, LocalizationService.Source("Message.ApplyChange"),
            LocalizationService.Source("Message.0Current1New2", row.Label, row.CurrentText, choice.Label),
            () => _service.ApplyAsync(row.Reading, choice.Value, confirmed: true));
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task UndoAsync()
    {
        if (!CanUndo() || _undo is not { } undo) return;
        var row = Rows().FirstOrDefault(item => item.Reading.Address == undo.Address);
        var previous = row?.Choices.FirstOrDefault(choice => choice.Value == undo.Before)?.Label
            ?? LocalizationService.Source("Message.PreviousStateSaved");
        await ChangeAsync(undo.Address.Setting, LocalizationService.Source("Message.UndoChange"),
            LocalizationService.Source("Message.0Restore1", TweakService.Label(undo.Address.Setting), previous),
            () => _service.UndoAsync(undo, confirmed: true));
    }

    private async Task ChangeAsync(TweakSetting setting, string title, string prompt, Func<Task<WindowsActionResult>> change)
    {
        _changingSetting = setting;
        IsChanging = true;
        try
        {
            if (!_confirmation.Confirm(title, prompt) || _stopped) return;
            _undoRevision++;
            PublishUndo(null, "");
            var result = await change();
            var affected = IsPower(setting)
                ? _powerRead = ReloadPhaseAsync("SettingsPage.Phase.Power", LoadPowerAsync, () => Power.Any(row => row.Reading.Current is not null))
                : IsFolderOption(setting)
                    ? _folderRead = ReloadPhaseAsync("SettingsPage.Phase.Folders", LoadFoldersAsync, () => FolderOptions.Any(row => row.Reading.Current is not null))
                    : Task.CompletedTask;
            await Task.WhenAll(affected, _undoRead = ReloadPhaseAsync("SettingsPage.Phase.Recovery", LoadUndoAsync, () => !Status.Keys.Any()));
            Message = result.Message;
        }
        finally { IsChanging = false; _changingSetting = null; }
    }

    [RelayCommand(CanExecute = nameof(CanOpenPerformance))]
    private Task OpenPerformanceAsync() => OpenToolAsync(WindowsTool.Performance);

    [RelayCommand(CanExecute = nameof(CanOpenProtection))]
    private Task OpenProtectionAsync() => OpenToolAsync(WindowsTool.SystemProtection);

    private async Task OpenToolAsync(WindowsTool tool)
    {
        var result = await Task.Run(() => _service.OpenTool(tool));
        if (result.Success && Page.ShowSelector)
        {
            _nativeSettingsOpened = true;
            InvalidatePhase(tool == WindowsTool.Performance ? "SettingsPage.Phase.Animation" : "SettingsPage.Phase.RestorePoints");
        }
        if (!_stopped) Message = result.Message;
    }

    private Task LoadPowerAsync() => LoadAsync(_service.ReadPowerAsync, readings =>
    {
        Power = ReplaceRows(Power, readings);
        PowerStatus = "";
    }, () =>
    {
        Power = ReplaceRows(Power, []);
        PowerStatus = LocalizationService.Source("Tweaks.CategoryReadFailed");
    }, loading => IsPowerLoading = loading);

    private Task LoadFoldersAsync() => LoadAsync(_service.ReadFolderOptionsAsync, readings =>
    {
        FolderOptions = ReplaceRows(FolderOptions, readings);
        FolderStatus = "";
    }, () =>
    {
        FolderOptions = ReplaceRows(FolderOptions, []);
        FolderStatus = LocalizationService.Source("Tweaks.CategoryReadFailed");
    }, loading => IsFolderLoading = loading);

    private Task LoadVisualToolAsync() => LoadAsync(token => _service.IsToolAvailableAsync(WindowsTool.Performance, token), ShowVisual,
        () => ShowVisual(false), loading => IsPerformanceLoading = loading);

    private Task LoadProtectionToolAsync() => LoadAsync(token => _service.IsToolAvailableAsync(WindowsTool.SystemProtection, token), ShowProtection,
        () => ShowProtection(false), loading => IsProtectionLoading = loading);

    private Task LoadRestoreAsync() => LoadAsync(_restore.ReadAsync, ShowRestore, () => ShowRestore(new(RestoreQueryState.Unavailable)), loading =>
    {
        IsRestoreLoading = loading;
        if (!loading) return;
        RestoreStatus = LocalizationService.Source("Message.CheckingRestorePoints");
        RestoreDescription = "";
    });

    private Task LoadUndoAsync()
    {
        var revision = ++_undoRevision;
        return LoadAsync(_service.ReadUndoAsync, result =>
        {
            if (revision == _undoRevision) PublishUndo(result.Change, result.StatusKey);
        }, () =>
        {
            if (revision == _undoRevision) PublishUndo(null, "Message.TheRecoveryRecordIsUnavailableChangesThatRequire");
        }, loading =>
        {
            if (revision == _undoRevision) IsUndoLoading = loading;
        });
    }

    private void PublishUndo(TweakChange? undo, string statusKey)
    {
        _undo = undo;
        Status = new(statusKey);
        UndoText = undo is null ? LocalizationService.Source("Message.NoChangeToUndo") : TweakService.Label(undo.Address.Setting);
        UndoCommand.NotifyCanExecuteChanged();
    }

    private void ShowVisual(bool available)
    {
        PerformanceAvailable = available;
        PerformanceStatus = available ? new() : new("Message.PerformanceOptionsUnavailable");
    }

    private void ShowProtection(bool available)
    {
        ProtectionAvailable = available;
        ProtectionStatus = available ? new() : new("Message.SystemProtectionUnavailable");
    }

    private async Task LoadAsync<T>(Func<CancellationToken, Task<T>> read, Action<T> publish, Action fail,
        Action<bool>? busy = null, [System.Runtime.CompilerServices.CallerMemberName] string category = "")
    {
        if (_stopped || !_active) return;
        var queries = _queries;
        var token = queries.Token;
        busy?.Invoke(true);
        try
        {
            var result = await read(token);
            token.ThrowIfCancellationRequested();
            publish(result);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("tweaks." + category, error, "Windows settings query failed");
            if (!token.IsCancellationRequested) fail();
        }
        finally { if (ReferenceEquals(queries, _queries)) busy?.Invoke(false); }
    }

    private IReadOnlyList<TweakRow> ReplaceRows(IReadOnlyList<TweakRow> previous, IReadOnlyList<TweakReading> readings)
    {
        if (previous.Count == readings.Count && previous.Zip(readings).All(pair => MatchesReading(pair.First, pair.Second)))
            return previous;

        foreach (var row in previous) row.PropertyChanged -= OnChoiceChanged;
        var rows = readings.Select(reading => new TweakRow(reading)).ToArray();
        foreach (var row in rows) row.PropertyChanged += OnChoiceChanged;
        return rows;
    }

    private static bool MatchesReading(TweakRow row, TweakReading reading)
    {
        var previous = row.Reading;
        return previous.Address == reading.Address && previous.Label == reading.Label && previous.Current == reading.Current
            && previous.Restriction == reading.Restriction && previous.Choices.SequenceEqual(reading.Choices)
            && row.Choice == previous.Choices.FirstOrDefault(choice => choice.Value == reading.Current);
    }

    private IEnumerable<TweakRow> Rows() => Power.Concat(FolderOptions);

    private void OnChoiceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(TweakRow.Choice)) ApplyCommand.NotifyCanExecuteChanged();
    }

    private void ShowRestore(RestorePointInfo info)
    {
        _restoreQueryAvailable = info.State is RestoreQueryState.Found or RestoreQueryState.Empty or RestoreQueryState.Disabled;
        var protection = LocalizationService.Source("Message.CheckTheProtectionStatusOfEachVolumeIn");
        RestoreStatus = info.State switch
        {
            RestoreQueryState.Found when info.HasInvalidDates => LocalizationService.Source("Message.LatestVerifiedDate0GSomeRestorePoints", info.Created!.Value.ToLocalTime()),
            RestoreQueryState.Found => LocalizationService.Source("Message.LatestRestorePoint0G", info.Created!.Value.ToLocalTime()),
            RestoreQueryState.Empty => LocalizationService.Source("Message.NoRestorePointsFound0", protection),
            RestoreQueryState.Disabled => LocalizationService.Source("Message.SystemRestoreIsDisabledByPolicy"),
            RestoreQueryState.AccessDenied => LocalizationService.Source("Message.YouDoNotHavePermissionToCheckRestore"),
            RestoreQueryState.InvalidDate => LocalizationService.Source("Message.WindowsReturnedRestorePointsWithAnInvalidDate"),
            _ => LocalizationService.Source("Message.CouldNotCheckRestorePoints0", protection),
        };
        RestoreDescription = info.Description ?? "";
    }
}

