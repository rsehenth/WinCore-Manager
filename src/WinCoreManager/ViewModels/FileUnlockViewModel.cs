using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.Services.Tools;

namespace WinCoreManager.ViewModels;

/// <summary>A process that uses the item. Only a normal program can be asked to close.</summary>
internal sealed record LockingRow(LockingProcess Process, string Name, string Details, bool CanClose, string CloseName);

/// <summary>Shows what keeps a file or folder from being changed, and changes it after a confirmation. Nothing happens by itself.</summary>
public sealed partial class FileUnlockViewModel : ViewModelBase
{
    private readonly Lazy<FileUnlockService> _service;
    private readonly IHistoryService _history;
    private readonly Func<LockingProcess, CancellationToken, Task<ProcessOutcome?>> _close;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private CancellationTokenSource? _analysis;
    private FileInspection? _item;
    private bool _canRecycle;
    private Func<string>? _notice;

    internal FileUnlockViewModel(Func<FileUnlockService> service, IHistoryService history, Func<LockingProcess, CancellationToken, Task<ProcessOutcome?>>? close = null)
    {
        (_service, _history, _close) = (new(service), history, close ?? LockingProcessCloser.CloseAsync);
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
    }

    internal Func<string, string, string, bool>? Confirm { get; set; }
    internal Func<string?>? PickFile { get; set; }
    internal Func<string?>? PickFolder { get; set; }
    /// <summary>Folder where the item goes. Separate from the one that chooses what to check.</summary>
    internal Func<string?>? PickDestination { get; set; }
    /// <summary>Something else in the app does not allow a change now.</summary>
    internal Func<bool>? Busy { get; set; }

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(AnalyzeCommand))] private string _path = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(RenameCommand))] private string _newName = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle), nameof(WorkText)), NotifyCanExecuteChangedFor(nameof(CancelCommand))] private bool _isAnalyzing;

    /// <summary>A rename, move or deletion is in progress and has to end.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle), nameof(WorkText))] private bool _isChanging;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle), nameof(WorkText))] private bool _isClosing;

    public bool IsIdle => !IsAnalyzing && !IsChanging && !IsClosing;
    public string WorkText => IsIdle ? "" : IsClosing ? Text["ProcessMonitor.ConfirmingAction"] : Text[IsChanging ? "Tools.Files.Changing" : "Tools.Files.Working"];

    private static LocalizationService Text => LocalizationService.Current;

    public string Notice => _notice?.Invoke() ?? "";
    /// <summary>Success, Warning or nothing, the same tones of the badges.</summary>
    public string NoticeTone { get; private set; } = "";

    public bool HasItem => _item is not null;
    public string ItemPath => _item?.Path ?? "";
    public string ItemName => _item is { } item ? System.IO.Path.GetFileName(item.Path) is { Length: > 0 } name ? name : item.Path : "";
    public string ItemSize => _item is not { Fingerprint.Length: > 0 } item ? "" : item.IsFolder
        ? Text.Format("Tools.Files.Size.Folder", item.Entries, HardwareFormat((ulong)item.Bytes)) : Text.Format("Tools.Files.Size.File", HardwareFormat((ulong)item.Bytes));
    /// <summary>A protected item that nobody holds is explained by its protection alone.</summary>
    private bool IsOnlyProtected => _item is { Block: not FileBlock.None, State: FileAccessState.Free or FileAccessState.Unknown };
    public object? Badge => _item is not { } item ? null : IsOnlyProtected
        ? new FixBadge(Text["Tools.Files.State.Protected"], "Info")
        : new FixBadge(Text["Tools.Files.State." + item.State], item.State switch { FileAccessState.Free => "Success", FileAccessState.InUse => "Warning", FileAccessState.AccessDenied => "Danger", _ => "Info" });
    public string StateText => _item is not { } item || IsOnlyProtected ? ""
        : item is { IsFolder: true, State: FileAccessState.InUse, Held: > 0 } ? Text.Format("Tools.Files.StateText.InUseFolder", item.Held) : Text["Tools.Files.StateText." + item.State];
    public string BlockText => _item is { Block: not FileBlock.None } item && item.State != FileAccessState.Missing ? Text.Format("Tools.Files.Block." + item.Block, FileUnlockService.MaxEntries) : "";

    internal IReadOnlyList<LockingRow> Rows { get; private set; } = [];
    public object Processes => Rows;
    public bool ShowProcesses => _item?.State == FileAccessState.InUse;
    public string ProcessesNote => !ShowProcesses || Rows.Count > 0 ? "" : Text[_item!.ProcessesRead ? "Tools.Files.Processes.None" : "Tools.Files.Processes.Unread"];

    public bool CanChange => _item?.CanChange == true;
    public bool CanRemove => CanChange && (_canRecycle || !_item!.IsFolder);
    public string RemoveText => Text[_canRecycle ? "Tools.Files.Recycle" : "Tools.Files.Delete"];
    public string RemoveHint => !CanChange ? "" : Text[_canRecycle ? "Tools.Files.Recycle.Hint" : _item!.IsFolder ? "Tools.Files.Delete.Folder" : "Tools.Files.Delete.Hint"];
    public string LimitsText => Text.Format("Tools.Files.Limits.Text", FileUnlockService.MaxEntries);

    [RelayCommand] private Task ChooseFileAsync() => ChooseAsync(PickFile);
    [RelayCommand] private Task ChooseFolderAsync() => ChooseAsync(PickFolder);

    private async Task ChooseAsync(Func<string?>? pick)
    {
        if (!IsIdle || pick?.Invoke() is not { Length: > 0 } path) return;
        Path = path;
        await AnalyzeAsync();
    }

    // What was found belongs to the path that was checked, never to the one being typed.
    partial void OnPathChanged(string value)
    {
        if (IsIdle && _item is not null) { Say(null); Show(null); }
    }

    private bool CanAnalyze => !string.IsNullOrWhiteSpace(Path);

    [RelayCommand(CanExecute = nameof(CanAnalyze))]
    private async Task AnalyzeAsync()
    {
        if (!IsIdle) return;
        Say(null);
        await ReadAsync(Path);
    }

    private async Task ReadAsync(string path)
    {
        Show(null);
        using var source = _analysis = new();
        IsAnalyzing = true;
        try
        {
            var (item, recycle) = await Task.Run(() =>
            {
                var found = _service.Value.Inspect(path, source.Token);
                return (found, found.CanChange && _service.Value.CanRecycle(found.Path));
            });
            _canRecycle = recycle;
            Show(item);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Say(() => error.Message, "Warning");
        }
        finally
        {
            _analysis = null;
            IsAnalyzing = false;
        }
    }

    [RelayCommand(CanExecute = nameof(IsAnalyzing))]
    internal void Cancel() => _analysis?.Cancel();

    [RelayCommand]
    private async Task CloseProcessAsync(object? row)
    {
        if (!IsIdle || row is not LockingRow { CanClose: true } target || _item is not { } item) return;
        if (Confirm?.Invoke(Text.Format("Tools.Files.Close.Name", target.Name), Text.Format("Tools.Files.Close.Confirm", target.Name, target.Process.Id.Pid), "Tools.Files.Close") != true) return;
        IsClosing = true;
        ProcessOutcome? outcome;
        // The PID and the creation time are looked for again, so another process that got the same PID is never the one that closes.
        try { outcome = await _close(target.Process, CancellationToken.None); }
        finally { IsClosing = false; }
        Say(() => target.Name + ": " + (outcome is { } result ? Text["ProcessMonitor.Outcome." + result] : Text["Tools.Files.Close.Gone"]),
            outcome is null or ProcessOutcome.Closed or ProcessOutcome.AlreadyExited ? "Success" : "Warning");
        await ReadAsync(item.Path);
    }

    private bool CanRename => CanChange && !string.IsNullOrWhiteSpace(NewName) && NewName.Trim() != ItemName;

    [RelayCommand(CanExecute = nameof(CanRename))]
    private Task RenameAsync() => ChangeAsync(FileUnlockAction.Rename, NewName);

    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task MoveAsync()
    {
        if (IsIdle && PickDestination?.Invoke() is { Length: > 0 } folder) await ChangeAsync(FileUnlockAction.Move, folder);
    }

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private Task RemoveAsync() => ChangeAsync(_canRecycle ? FileUnlockAction.Recycle : FileUnlockAction.Delete, null);

    private async Task ChangeAsync(FileUnlockAction action, string? destination)
    {
        if (!IsIdle || _item is not { CanChange: true } item) return;
        if (Busy?.Invoke() == true) { Say(() => Text["Tools.Files.Outcome.Busy"], "Warning"); return; }
        var question = item.Path;
        if (action is FileUnlockAction.Rename or FileUnlockAction.Move)
        {
            var (problem, target) = await Task.Run(() => (_service.Value.Target(item, action, destination, out var wanted), wanted));
            if (problem is { } reason) { Say(() => Text["Tools.Files.Outcome." + reason], "Warning"); return; }
            question = Text.Format("Tools.Files.Confirm.Target", item.Path, target);
        }
        else question += Environment.NewLine + Environment.NewLine + RemoveHint;
        if (item.IsFolder) question += Environment.NewLine + ItemSize;
        // Another operation may have started while the question was open.
        if (Confirm?.Invoke(Text["Tools.Files.Confirm." + action], question + Environment.NewLine + Environment.NewLine + Text["Tools.Files.Confirm.Recheck"], "Tools.Files.Confirm.Do." + action) != true
            || !IsIdle || !ReferenceEquals(item, _item)) return;
        if (Busy?.Invoke() == true) { Say(() => Text["Tools.Files.Outcome.Busy"], "Warning"); return; }

        IsChanging = true;
        Say(null);
        FileUnlockResult result;
        try
        {
            result = await Task.Run(() => _service.Value.Change(item, action, destination));
            await RecordAsync(item, action, result);
        }
        finally { IsChanging = false; }

        var done = result.Outcome == FileUnlockOutcome.Done;
        Say(() => (done ? Text["Tools.History." + action] + "." : Text["Tools.Files.Outcome." + result.Outcome])
            + (result.Detail is { Length: > 0 } detail ? " " + PresentationText.Translate(detail, Text.Culture) : ""), done ? "Success" : "Warning");
        if (done && result.NewPath is { } moved)
        {
            // The new place becomes the item, without checking it again by itself.
            Show(null);
            Path = moved;
        }
        else if (done) { Show(null); Path = ""; }
        else await ReadAsync(item.Path);
    }

    private async Task RecordAsync(FileInspection item, FileUnlockAction action, FileUnlockResult result)
    {
        var done = result.Outcome == FileUnlockOutcome.Done;
        try
        {
            await _history.AddAsync(new()
            {
                Type = HistoryType.Tools, Target = item.Path, Status = done ? HistoryStatus.Success : HistoryStatus.Failure,
                Details = LocalizationService.Source(done ? "Tools.History." + action : "Tools.History.NotDone"),
                Message = result.NewPath is { } path ? LocalizationService.Source("Tools.History.NewPath", path) : result.Detail ?? "",
            });
        }
        // The change is already made. A history that cannot be written must not present it as a failure.
        catch (Exception error) when (error is not OutOfMemoryException) { DiagnosticTrace.Operation("tools.history", error, "the record could not be saved"); }
    }

    private void Show(FileInspection? item)
    {
        _item = item;
        NewName = item is null ? "" : ItemName;
        BuildRows();
        OnPropertyChanged(string.Empty);
        RenameCommand.NotifyCanExecuteChanged();
        MoveCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
    }

    private void BuildRows() => Rows = _item is null ? [] : [.. _item.Processes.Select(process =>
    {
        var self = process.Id.Pid == Environment.ProcessId;
        return new LockingRow(process, process.Name, Text.Format("Tools.Files.Kind." + (self ? "WinCore" : process.Kind), process.Id.Pid), !self && process.Kind == LockingKind.Application,
            Text.Format("Tools.Files.Close.Name", process.Name));
    })];

    private void Say(Func<string>? notice, string tone = "")
    {
        (_notice, NoticeTone) = (notice, tone);
        OnPropertyChanged(nameof(Notice));
        OnPropertyChanged(nameof(NoticeTone));
    }

    private static string HardwareFormat(ulong bytes) => HardwareReading.FormatBytes(bytes);

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_dispatcher.CheckAccess())
        {
            if (!_dispatcher.HasShutdownStarted) _dispatcher.BeginInvoke(() => OnLanguageChanged(sender, e));
            return;
        }
        BuildRows();
        OnPropertyChanged(string.Empty);
    }
}
