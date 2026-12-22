using WinCoreManager.Localization;
using System.Collections.ObjectModel;
using System.Globalization;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Services;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.Views;

namespace WinCoreManager.ViewModels;

public interface IStartupConfirmation
{
    bool Confirm(string name, bool enable);
    bool Confirm(StartupRow row, bool enable) => Confirm(row.Name, enable);
    bool ConfirmBatch(IReadOnlyList<StartupIntent> intents) =>
        intents.All(intent => Confirm(new StartupRow(intent.Entry), intent.Enabled));
}

internal sealed class WindowsStartupConfirmation : IStartupConfirmation
{
    public bool Confirm(string name, bool enable) => ConfirmMessage(name, enable, null, false);

    public bool Confirm(StartupRow row, bool enable) =>
        ConfirmMessage(row.Name, enable, row.Entry.ChangeNote, row.Entry.RequiresElevation && !Environment.IsPrivilegedProcess);

    public bool ConfirmBatch(IReadOnlyList<StartupIntent> intents)
    {
        if (intents is [var single]) return Confirm(new StartupRow(single.Entry), single.Enabled);
        var message = LocalizationService.Source("Startup.ConfirmBatch", intents.Count);
        if (!Environment.IsPrivilegedProcess && intents.Any(intent => intent.Entry.RequiresElevation))
            message += "\n\n" + LocalizationService.Source("Startup.ElevationRequiredNote");
        return LocalizedDialog.Confirm(System.Windows.Application.Current.MainWindow,
            LocalizationService.Source("Message.Startup"), message, symbol: "power");
    }

    private static bool ConfirmMessage(string name, bool enable, string? changeNote, bool requiresElevation)
    {
        var owner = System.Windows.Application.Current.MainWindow;
        var action = enable ? LocalizationService.Source("Message.Enable") : LocalizationService.Source("Message.Disable");
        var description = enable
            ? LocalizationService.Source("Message.TheOriginalSettingWillBeRestoredIfIt")
            : LocalizationService.Source("Message.TheSettingWillBeSavedSoYouCan");
        var message = LocalizationService.Source("Message.0StartupFor12TheChangeTakes", action, name, description);
        if (!string.IsNullOrWhiteSpace(changeNote))
            message += "\n\n" + changeNote;
        if (requiresElevation)
            message += "\n\n" + LocalizationService.Source("Startup.ElevationRequiredNote");
        return LocalizedDialog.Confirm(owner, LocalizationService.Source("Message.Startup"), message, symbol: "power");
    }
}

public enum StartupFilter { All, Enabled, Disabled, Protected }
public sealed record StartupStatusOption(string Label, StartupFilter Value)
{
    public override string ToString() => Localization.PresentationText.Translate(Label, Localization.LocalizationService.Current.Culture);
}
public sealed record StartupSourceOption(string Label, StartupSource? Value)
{
    public override string ToString() => Localization.PresentationText.Translate(Label, Localization.LocalizationService.Current.Culture);
}

public sealed record StartupRow(StartupEntry Entry) : INotifyPropertyChanged
{
    public override string ToString() => Name;

    public string Name => Entry.DisplayName ?? Entry.Name;
    public bool? PendingEnabled { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;

    internal StartupRow WithPending(bool? enabled)
    {
        if (PendingEnabled == enabled) return this;
        PendingEnabled = enabled;
        PropertyChanged?.Invoke(this, new(nameof(PendingEnabled)));
        PropertyChanged?.Invoke(this, new(nameof(SwitchEnabled)));
        PropertyChanged?.Invoke(this, new(nameof(Status)));
        PropertyChanged?.Invoke(this, new(nameof(Action)));
        return this;
    }
    public bool SwitchEnabled => PendingEnabled ?? Enabled;
    public string Publisher => Entry.Publisher ?? "—";
    public string Source => Entry.Source.Label();
    public StartupImpactLevel ImpactLevel => Entry.Impact?.Level ?? StartupImpactLevel.NotMeasured;
    public int ImpactSortOrder => (int)ImpactLevel;
    public string Impact => ImpactLevel switch
    {
        StartupImpactLevel.High => LocalizationService.Source("Startup.ImpactHigh"),
        StartupImpactLevel.Medium => LocalizationService.Source("Startup.ImpactMedium"),
        StartupImpactLevel.Low => LocalizationService.Source("Startup.ImpactLow"),
        _ => LocalizationService.Source("Startup.ImpactUnknown"),
    };
    public string ImpactTooltip
    {
        get
        {
            if (Entry.Impact is not { Level: not StartupImpactLevel.NotMeasured } impact || impact.SampleCount <= 0)
                return LocalizationService.Source("Startup.ImpactTooltipUnknown");

            var cpuMs = Math.Max(0, Math.Round(impact.AverageCpuMs, MidpointRounding.AwayFromZero));
            var disk = StorageSize.Format(Math.Max(0L, impact.AverageDiskBytes), LocalizationService.SourceCulture, decimals: 1);
            return impact.SampleCount == 1
                ? LocalizationService.Source("Startup.ImpactTooltipMeasuredOne", cpuMs, disk)
                : LocalizationService.Source("Startup.ImpactTooltipMeasuredMany", cpuMs, disk, impact.SampleCount);
        }
    }
    public string Status => PendingEnabled is { } enabled
        ? LocalizationService.Source(enabled ? "Startup.PendingEnable" : "Startup.PendingDisable")
        : Entry.Status switch
    {
        StartupStatus.Enabled => LocalizationService.Source("Message.Enabled"),
        StartupStatus.Disabled => Entry.Stored ? LocalizationService.Source("Message.DisabledByWinCore") : LocalizationService.Source("Message.DisabledInWindows"),
        _ => LocalizationService.Source("Message.Unknown2"),
    };
    public bool Enabled => Entry.Status == StartupStatus.Enabled;
    public bool Disabled => Entry.Status == StartupStatus.Disabled;
    public bool CanRestartForEntry => !Environment.IsPrivilegedProcess &&
        Entry.Source is StartupSource.MachineRun32 or StartupSource.MachineRun64 or StartupSource.CommonFolder or StartupSource.ScheduledTask &&
        (Entry.Protection == LocalizationService.Source("Startup.MachineWriteRequired") ||
         Entry.Protection == LocalizationService.Source("Startup.ElevationUnavailable"));
    public string FilePath => Entry.FilePath ?? LocalizationService.Source("Message.Unknown");
    public string? PackageIconRoot => Entry.PackageIconRoot;
    public string? PackageFamilyName => Entry.Source == StartupSource.StoreTask ? Entry.Location : null;
    public string? PackageApplicationId => Entry.Source == StartupSource.StoreTask &&
        Entry.Id.StartsWith("store:", StringComparison.Ordinal) &&
        Entry.Id[6..].Split('!', ':') is [_, var applicationId, ..] ? applicationId : null;
    /// <summary>Fonte de ícone da linha: o alvo direto quando resolvido.</summary>
    public string? IconRegistration => Entry.FilePath;
    public string? IconFallback => Entry.IconLocation;
    public string? IconLauncher => Entry.IconLauncher;
    public string? IconArguments => Entry.Arguments;
    public string Location => Entry.Location;
    public string Arguments => Entry.Arguments ?? "—";
    public string OriginalCommand => Entry.OriginalCommand is { } command
        ? LocalizationService.Source("Message.OriginalCommand") + (command.Length <= 4096 ? command : command[..4096] + "…") : "";
    public string Details
    {
        get
        {
            if (Entry.Protection is not null)
                return Entry.Resolution is null ? Entry.Protection : $"{Entry.Protection}\n{Entry.Resolution}";

            List<string> lines = [];
            if (!string.IsNullOrWhiteSpace(Entry.Resolution)) lines.Add(Entry.Resolution);
            if (!string.IsNullOrWhiteSpace(Entry.ChangeNote)) lines.Add(Entry.ChangeNote);
            if (Entry.RequiresElevation && !Environment.IsPrivilegedProcess)
                lines.Add(LocalizationService.Source("Startup.ElevationRequiredNote"));
            if (lines.Count == 0 || Entry.Resolution is null)
                lines.Add(LocalizationService.Source("Message.ChangesTakeEffectAtTheNextSignIn"));
            return string.Join("\n", lines);
        }
    }
    public bool CanManageInWindows => !Entry.CanChange &&
        (Entry.Source == StartupSource.StoreTask ||
         Entry.Protection == LocalizationService.Source("Startup.MachineWriteRequired") ||
         Entry.Protection == LocalizationService.Source("Startup.ElevationUnavailable") ||
         Entry.Protection == LocalizationService.Source("Startup.ApprovalStateUnsupported") ||
         Entry.Protection == LocalizationService.Source("Startup.CommonShortcutUnverifiable") ||
         Entry.Protection == LocalizationService.Source("Startup.TaskSystemPathProtected") ||
         Entry.Protection == LocalizationService.Source("Startup.TaskBootTriggerProtected") ||
         Entry.Protection == LocalizationService.Source("Startup.TaskLogonTriggerInactive") ||
         Entry.Protection == LocalizationService.Source("Startup.TaskIndirectActionProtected") ||
         Entry.Protection == LocalizationService.Source("Startup.TaskPrincipalUnsupported") ||
         Entry.Protection == LocalizationService.Source("Startup.TaskSignatureRequired") ||
         Entry.Protection == LocalizationService.Source("Message.RegistryEntriesAreReadOnly") ||
         Entry.Protection == LocalizationService.Source("Message.StartupEntriesForAllUsersAreReadOnly") ||
         Entry.Protection == LocalizationService.Source("Message.ScheduledTasksAreReadOnly") ||
         Entry.Protection == LocalizationService.Source("Message.WindowsManagesThisSettingOutsideTheApp") ||
         Entry.Protection == LocalizationService.Source("Message.StartupIsDisabledInWindowsOrItsStatus") &&
            Entry.Status == StartupStatus.Disabled && !Entry.Stored);
    public string Action => Entry.CanChange
        ? SwitchEnabled ? LocalizationService.Source("Message.Disable") : LocalizationService.Source("Message.Enable")
        : CanManageInWindows ? LocalizationService.Source("Message.StartupManagedInWindows")
        : LocalizationService.Source("Message.Protected");
}

public partial class StartupViewModel : ViewModelBase
{
    internal Func<Task>? RequestAdministratorRestart { get; set; }

    [RelayCommand]
    private Task ElevateForEntryAsync(StartupRow? row) => !IsBusy && row?.CanRestartForEntry == true && Rows.Contains(row)
        ? RequestAdministratorRestart?.Invoke() ?? Task.CompletedTask : Task.CompletedTask;
    private readonly IStartupInventory _inventory;
    private readonly IStartupChanges _changes;
    private readonly IStartupConfirmation _confirmation;
    private readonly IExternalNavigation _external;
    private readonly IWindowsTools? _tools;
    private readonly Services.Sounds.ISoundService? _sounds;
    private StartupInventoryResult _current = StartupInventoryResult.Empty;
    private readonly Dictionary<string, StartupIntent> _pending = new(StringComparer.Ordinal);
    public int PendingCount => _pending.Count;
    public string PendingText => _pending.Count == 0 ? "" : LocalizationService.Source("Startup.PendingCount", _pending.Count);

    public IReadOnlyList<StartupStatusOption> StatusOptions { get; } =
    [
        new(LocalizationService.Source("Message.All"), StartupFilter.All), new(LocalizationService.Source("Message.Enabled2"), StartupFilter.Enabled),
        new(LocalizationService.Source("Message.Disabled2"), StartupFilter.Disabled), new(LocalizationService.Source("Message.Protected2"), StartupFilter.Protected),
    ];

    public IReadOnlyList<StartupSourceOption> SourceOptions { get; } = new[] { new StartupSourceOption(LocalizationService.Source("Message.AllSources"), null) }
        .Concat(Enum.GetValues<StartupSource>().Select(source => new StartupSourceOption(source.Label(), source))).ToArray();

    public ObservableCollection<StartupRow> Rows { get; } = [];
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private StartupStatusOption _selectedStatus;
    [ObservableProperty] private StartupSourceOption _selectedSource;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private StartupRow? _selectedRow;
    [ObservableProperty] private int _totalCount;
    [ObservableProperty] private int _enabledCount;
    [ObservableProperty] private int _disabledCount;
    [ObservableProperty] private string _countText = LocalizationService.Source("Message.NoEntriesChecked");
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _warning = "";
    [ObservableProperty] private string _batchDetails = "";
    [ObservableProperty] private bool _inventoryRead;

    private int _readSession;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBusyLoader))]
    private bool _isReading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReadProgressIndeterminate))]
    [NotifyPropertyChangedFor(nameof(ReadProgressText))]
    private bool _readProgressDeterminate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReadProgressText))]
    private int _readProgressValue;

    public bool ReadProgressIndeterminate => !ReadProgressDeterminate;
    public bool ShowBusyLoader => IsBusy && !IsReading;
    public string ReadProgressText => LocalizationService.Source(ReadProgressDeterminate
        ? "Startup.ReadingProgress" : "Startup.ReadingProgressIndeterminate", ReadProgressValue);
    public bool HasSelection => SelectedRow is not null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(StageChangeCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    [NotifyCanExecuteChangedFor(nameof(DiscardCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(ShowBusyLoader))]
    private bool _isBusy;

    public StartupViewModel(IStartupInventory inventory, IStartupChanges changes,
        IStartupConfirmation confirmation, IExternalNavigation external, IWindowsTools? tools = null,
        Services.Sounds.ISoundService? sounds = null)
    {
        Title = LocalizationService.Source("Message.Startup");
        _inventory = inventory;
        _changes = changes;
        _confirmation = confirmation;
        _external = external;
        _tools = tools;
        _sounds = sounds;
        _selectedStatus = StatusOptions[0];
        _selectedSource = SourceOptions[0];
    }

    partial void OnSearchTextChanged(string value) => Filter();
    partial void OnSelectedStatusChanged(StartupStatusOption value) => Filter();
    partial void OnSelectedSourceChanged(StartupSourceOption value) => Filter();
    partial void OnSelectedRowChanged(StartupRow? value) => OpenLocationCommand.NotifyCanExecuteChanged();

    private bool CanRefresh() => !IsBusy && _pending.Count == 0;

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task RefreshAsync(CancellationToken token)
    {
        IsBusy = true;
        Message = LocalizationService.Source("Message.ScanningStartupEntries");
        BatchDetails = "";
        try
        {
            await ReadAsync(token);
            Message = Rows.Count == 0 ? LocalizationService.Source("Message.NoEntriesMatchTheSearch") : "";
        }
        catch (OperationCanceledException) { Message = LocalizationService.Source("Message.ScanCanceled"); }
        catch (Exception ex) when (StartupErrors.Expected(ex))
        {
            InvalidateInventory();
            Message = LocalizationService.Source("Message.CouldNotRefreshTheList");
        }
        finally { IsBusy = false; }
    }

    private bool CanChange(StartupRow? row) => !IsBusy && row?.Entry.CanChange == true
        && _current.Entries.Contains(row.Entry);

    [RelayCommand(CanExecute = nameof(CanChange))]
    private void StageChange(StartupRow? row)
    {
        if (row is null || !CanChange(row)) return;
        if (!_pending.Remove(row.Entry.Id))
            _pending.Add(row.Entry.Id, new(row.Entry, !row.Enabled));
        Rows.FirstOrDefault(item => item.Entry.Id == row.Entry.Id)
            ?.WithPending(_pending.GetValueOrDefault(row.Entry.Id)?.Enabled);
        PendingChanged();
    }

    private bool CanApply() => !IsBusy && _pending.Count > 0;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Discard()
    {
        if (!CanApply()) return;
        _pending.Clear();
        PendingChanged();
        foreach (var row in Rows) row.WithPending(null);
    }

    private void PendingChanged()
    {
        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(PendingText));
        RefreshCommand.NotifyCanExecuteChanged();
        ApplyCommand.NotifyCanExecuteChanged();
        DiscardCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync(CancellationToken token)
    {
        if (!CanApply()) return;
        var intents = _pending.Values.ToArray();
        if (!_confirmation.ConfirmBatch(intents)) return;
        IsBusy = true;
        Message = LocalizationService.Source("Message.VerifyingTheChange");
        BatchDetails = "";
        try
        {
            var outcomes = await _changes.ApplyBatchAsync(intents, token);
            _pending.Clear();
            PendingChanged();
            if (outcomes.Any(outcome => outcome.Result.Status is not (StartupChangeStatus.Cancelled or StartupChangeStatus.Unchanged)))
                await ReadAsync(CancellationToken.None);
            else
                Filter();
            if (intents.Length == 1)
                Message = outcomes[0].Result.Message;
            else
            {
                var applied = outcomes.Count(outcome => outcome.Result.Status == StartupChangeStatus.Applied);
                Message = LocalizationService.Source("Startup.BatchResult", applied, outcomes.Count);
                BatchDetails = string.Join(Environment.NewLine, outcomes.Select(outcome =>
                    $"{outcome.Intent.Entry.DisplayName ?? outcome.Intent.Entry.Name} · {outcome.Result.Message}"));
            }
            // One effect per applied batch, and only when nothing was refused, cancelled or unchanged.
            var changed = outcomes.Count(outcome => outcome.Result.Status == StartupChangeStatus.Applied);
            if (changed > 0 && outcomes.All(outcome => outcome.Result.Status == StartupChangeStatus.Applied))
                _sounds?.NotifyTaskCompleted();
        }
        catch (OperationCanceledException) { Message = LocalizationService.Source("Message.ChangeCanceled"); }
        catch (Exception ex) when (StartupErrors.Expected(ex))
        {
            _pending.Clear();
            PendingChanged();
            InvalidateInventory();
            Message = LocalizationService.Source("Message.CouldNotRefreshTheListCheckHistoryAnd");
        }
        finally { IsBusy = false; }
    }

    private bool CanCancel() => IsBusy;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        RefreshCommand.Cancel();
        ApplyCommand.Cancel();
    }

    private bool CanOpenLocation() => SelectedRow?.Entry.FilePath is { } path
        && (SelectedRow.Entry.Resolution is null || path == SelectedRow.Entry.Location);

    [RelayCommand(CanExecute = nameof(CanOpenLocation))]
    private void OpenLocation()
    {
        if (SelectedRow?.Entry.FilePath is { } path && !_external.OpenFileLocation(path))
            Message = LocalizationService.Source("Message.CouldNotOpenTheFileLocationRefreshThe");
    }

    private static WindowsTool NativeTool(StartupRow row) => row.Entry.Source == StartupSource.ScheduledTask
        ? WindowsTool.TaskScheduler : WindowsTool.StartupApps;

    private bool CanOpenNative(StartupRow? row) => row?.CanManageInWindows == true &&
        _tools?.IsAvailable(NativeTool(row)) == true;

    [RelayCommand(CanExecute = nameof(CanOpenNative))]
    private void OpenNative(StartupRow? row)
    {
        if (row is not null && CanOpenNative(row)) Message = _tools!.Open(NativeTool(row)).Message;
    }

    private async Task ReadAsync(CancellationToken token)
    {
        // The bar belongs to this pass only: late reports from an older or finished pass are dropped,
        // and the value never goes backwards. 100% is never shown while reading; the bar hides on completion.
        var session = ++_readSession;
        ReadProgressValue = 0;
        ReadProgressDeterminate = false;
        IsReading = true;
        var progress = new Progress<StartupScanProgress>(report =>
        {
            if (session != _readSession || !IsReading || report.Total <= 0) return;
            ReadProgressValue = Math.Max(ReadProgressValue, Math.Clamp(report.Completed * 100 / report.Total, 0, 99));
            ReadProgressDeterminate = true;
            // Only the first read shows sources as they finish; a refresh keeps the complete list until the new one is ready.
            if (InventoryRead || report.Found is not { Count: > 0 } found) return;
            _current = new(found, []);
            Filter();
        });
        try
        {
            _current = await _inventory.LoadAsync(progress, token);
            Warning = string.Join(" ", _current.Warnings);
            InventoryRead = true;
            Filter();
            StageChangeCommand.NotifyCanExecuteChanged();
        }
        finally { if (session == _readSession) IsReading = false; }
    }

    private void InvalidateInventory()
    {
        _current = StartupInventoryResult.Empty;
        InventoryRead = false;
        Warning = "";
        Filter();
    }

    /// <summary>Touches only the rows that changed. Replacing the list made the table rebuild every visible row, icons
    /// included, once per source during the first read.</summary>
    private void ShowRows(StartupEntry[] shown)
    {
        var kept = shown.ToHashSet();
        for (var i = Rows.Count - 1; i >= 0; i--)
            if (!kept.Contains(Rows[i].Entry)) Rows.RemoveAt(i);
        for (var i = 0; i < shown.Length; i++)
        {
            var at = i;
            while (at < Rows.Count && Rows[at].Entry != shown[i]) at++;
            if (at == Rows.Count) Rows.Insert(i, new StartupRow(shown[i]));
            else if (at != i) Rows.Move(at, i);
        }
        while (Rows.Count > shown.Length) Rows.RemoveAt(Rows.Count - 1);
    }

    private void Filter()
    {
        var selectedId = SelectedRow?.Entry.Id;
        var search = SearchText.Trim();
        var compare = LocalizationService.Current.Culture.CompareInfo;
        var shown = _current.Entries.Where(entry =>
            (SelectedSource.Value is null || SelectedSource.Value == entry.Source)
            && (SelectedStatus.Value switch
            {
                StartupFilter.Enabled => entry.Status == StartupStatus.Enabled,
                StartupFilter.Disabled => entry.Status == StartupStatus.Disabled,
                StartupFilter.Protected => !entry.CanChange,
                _ => true,
            })
            && (search.Length == 0 || Matches(entry.Name) || Matches(entry.DisplayName) || Matches(entry.Publisher)
                || Matches(entry.FilePath) || Matches(entry.Location))).ToArray();
        ShowRows(shown);
        foreach (var row in Rows) row.WithPending(_pending.GetValueOrDefault(row.Entry.Id)?.Enabled);
        SelectedRow = Rows.FirstOrDefault(row => row.Entry.Id == selectedId);
        var total = _current.Entries.Count;
        TotalCount = total;
        EnabledCount = _current.Entries.Count(entry => entry.Status == StartupStatus.Enabled);
        DisabledCount = _current.Entries.Count(entry => entry.Status == StartupStatus.Disabled);
        CountText = !InventoryRead && total == 0 ? LocalizationService.Source("Message.NoEntriesChecked")
            : total == 1 ? LocalizationService.Source("Message.1EntryFound") : LocalizationService.Source("Message.0EntriesFound", total);
        if (Rows.Count != total) CountText += LocalizationService.Source("Message.0Shown", Rows.Count);

        bool Matches(string? value) => value is not null
            && compare.IndexOf(value, search, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }
}
