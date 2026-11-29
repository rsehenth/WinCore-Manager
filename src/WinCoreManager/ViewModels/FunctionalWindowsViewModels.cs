using System.IO;
using System.Management;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Data.Sqlite;
using WinCoreManager.Services;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.ViewModels;

public sealed partial class PrivacyViewModel : ViewModelBase
{
    private readonly PrivacyService _service;
    private readonly IHistoryService? _history;
    private readonly Func<CancellationToken, Task<IReadOnlyList<ProtectionReading>>> _readProtection;
    public Func<PrivacyOption, bool, bool>? ConfirmChange { get; set; }
    public PrivacyPresentation Presentation { get; }

    internal PrivacyViewModel(PrivacyService service, Func<CancellationToken, Task<IReadOnlyList<ProtectionReading>>>? readProtection = null,
        IHistoryService? history = null)
    {
        _service = service;
        _history = history;
        _readProtection = readProtection ?? WindowsProtectionInventory.ReadAsync;
        Title = LocalizationService.Source("Functional.Privacy");
        Presentation = new(this);
    }

    [ObservableProperty] private IReadOnlyList<PrivacyReading> _options = [];
    [ObservableProperty] private IReadOnlyList<ProtectionReading> _protections = [];
    [ObservableProperty] private IReadOnlyList<HistoryRecord> _historyRows = [];
    [ObservableProperty] private PrivacyChangeStatus? _lastChange;
    [ObservableProperty] private bool _isChanging;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private bool _historyRead;

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task RefreshAsync(CancellationToken token)
    {
        if (IsChanging) return;
        Error = null;
        try
        {
            Options = [];
            Protections = [];
            Options = await _service.ReadAsync(token);
            Protections = await _readProtection(token);
            await ReadHistoryAsync();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is ManagementException or InvalidOperationException)
        { Error = "PrivacyReadFailed"; }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private Task RestrictAsync(string id, CancellationToken token) => ChangeAsync(id, undo: false, token);

    [RelayCommand(IncludeCancelCommand = true)]
    private Task UndoAsync(string id, CancellationToken token) => ChangeAsync(id, undo: true, token);

    private async Task ChangeAsync(string id, bool undo, CancellationToken token)
    {
        if (IsChanging || RefreshCommand.IsRunning || ConfirmChange is not { } confirm) return;
        var previous = Options.FirstOrDefault(row => row.Option.Id == id);
        if (previous is null || !(undo ? previous.CanUndo : previous.CanApply)) return;
        IsChanging = true;
        Error = null;
        LastChange = null;
        try
        {
            LastChange = await _service.ChangeAsync(id, undo, confirm, token);
            try { Options = await _service.ReadAsync(CancellationToken.None); }
            catch (Exception ex) when (StartupErrors.Expected(ex) || ex is ManagementException or InvalidOperationException)
            {
                Options = [];
                Error = "PrivacyReadFailed";
            }
            if (LastChange != PrivacyChangeStatus.Cancelled && _history is not null)
            {
                var current = Options.FirstOrDefault(row => row.Option.Id == id);
                await RecordChangeAsync(id, previous.State, current?.State, LastChange.Value);
            }
            await ReadHistoryAsync();
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidOperationException)
        { Error = "PrivacyResult.Failed"; }
        finally { IsChanging = false; }
    }

    private async Task RecordChangeAsync(string id, PrivacyPolicyState before, PrivacyPolicyState? after, PrivacyChangeStatus status)
    {
        try
        {
            await _history!.AddAsync(new()
            {
                Type = HistoryType.Privacy,
                Target = id,
                Details = LocalizationService.Source($"Functional.PrivacyName.{id}"),
                VersionFrom = LocalizationService.Source($"Functional.PrivacyState.{before}"),
                VersionTo = after is { } state ? LocalizationService.Source($"Functional.PrivacyState.{state}") : "",
                Message = LocalizationService.Source($"Functional.PrivacyResult.{status}"),
                Status = status switch
                {
                    PrivacyChangeStatus.Applied or PrivacyChangeStatus.Undone => HistoryStatus.Success,
                    PrivacyChangeStatus.Unconfirmed => HistoryStatus.Interrupted,
                    PrivacyChangeStatus.Unavailable => HistoryStatus.NotExecutable,
                    _ => HistoryStatus.Failure,
                },
            });
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is SqliteException)
        { Error ??= "PrivacyHistoryWriteFailed"; }
    }

    private async Task ReadHistoryAsync()
    {
        if (_history is null) return;
        try
        {
            HistoryRows = await _history.QueryAsync(new() { Type = HistoryType.Privacy });
            HistoryRead = true;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is SqliteException)
        { Error ??= "PrivacyHistoryReadFailed"; }
    }
}

public sealed partial class DriversViewModel : ViewModelBase
{
    private readonly DriverUpdateService _service;

    internal DriversViewModel(DriverUpdateService service)
    {
        _service = service;
        Title = LocalizationService.Source("Functional.Drivers");
        Presentation = new(this);
    }

    public DriverPresentation Presentation { get; }
    public bool CanExport => _service.CanExport;
    public bool InstallationEnabled => DriverUpdateService.InstallationEnabled;
    public Func<IReadOnlyList<string>, bool>? ConfirmBackup { get; set; }
    [ObservableProperty] private IReadOnlyList<InstalledDriver> _installed = [];
    [ObservableProperty] private IReadOnlyList<DriverHistoryEntry> _history = [];
    [ObservableProperty] private DriverSearch? _search;
    [ObservableProperty] private DriverInstallPlan? _plan;
    [ObservableProperty] private DriverBackup? _lastBackup;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private bool _isWorking;
    [ObservableProperty] private bool _inventoryRead;
    [ObservableProperty] private bool _historyRead;
    [ObservableProperty] private bool _historyComplete;
    [ObservableProperty] private DateTimeOffset? _lastSearchAt;

    [RelayCommand(IncludeCancelCommand = true)]
    private Task ReadInventoryAsync(CancellationToken token) => RunAsync("InventoryFailed", async () =>
    {
        Plan = null;
        InventoryRead = false;
        Installed = [];
        Installed = await _service.InventoryAsync(token);
        InventoryRead = true;
    }, token);

    [RelayCommand(IncludeCancelCommand = true)]
    private Task SearchUpdatesAsync(CancellationToken token) => RunAsync("SearchFailed", async () =>
    {
        Plan = null;
        Search = null;
        LastSearchAt = null;
        Search = await _service.SearchAsync(token);
        LastSearchAt = DateTimeOffset.Now;
    }, token);

    [RelayCommand(IncludeCancelCommand = true)]
    private Task ReadHistoryAsync(CancellationToken token) => RunAsync("HistoryFailed", async () =>
    {
        HistoryRead = false;
        HistoryComplete = false;
        History = [];
        var snapshot = await _service.ReadHistorySnapshotAsync(token);
        History = snapshot.Entries;
        HistoryComplete = snapshot.Complete;
        HistoryRead = true;
        if (!snapshot.Complete) Error = "HistoryFailed";
    }, token);

    [RelayCommand]
    private void Prepare(IReadOnlyList<DriverIdentity> selection)
    {
        if (Search is null || IsWorking || !InventoryRead || selection is null) return;
        Error = null;
        Plan = null;
        try { Plan = DriverUpdateService.PrepareExact(Search, selection, Installed); }
        catch (ArgumentException) { Error = "InvalidSelection"; }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private Task BackupAsync(IReadOnlyList<string> inf, CancellationToken token) =>
        ConfirmBackup is { } confirm && inf is { Count: > 0 }
            ? RunAsync("BackupFailed", async () =>
            {
                var confirmationRequested = false;
                var accepted = false;
                LastBackup = await _service.BackupAsync(inf, names =>
                {
                    confirmationRequested = true;
                    return accepted = confirm(names);
                }, token);
                if (LastBackup is null)
                    Error = token.IsCancellationRequested || confirmationRequested && !accepted ? "DriverCancelled" : "BackupUnavailable";
            }, token)
            : Task.CompletedTask;

    private async Task RunAsync(string error, Func<Task> operation, CancellationToken token)
    {
        if (IsWorking) return;
        IsWorking = true;
        Error = null;
        try { await operation(); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { Error = "DriverCancelled"; }
        catch (Exception ex) when (DriverInstallExecutor.Expected(ex))
        { Error = error; }
        finally { IsWorking = false; }
    }
}

public sealed partial class WindowsAppsViewModel : ViewModelBase
{
    private readonly UninstallersViewModel _uninstallers;
    private readonly Func<CancellationToken, Task<IReadOnlyList<OptionalPackage>?>> _read;
    public Func<UninstallConfirmationRequest, bool>? ConfirmRemoval { get; set; }
    internal bool CanRemoveNow => _uninstallers.CanStartWindowsAppRemoval;
    internal Action? OpenHistory { get; set; }

    internal WindowsAppsViewModel(UninstallersViewModel uninstallers,
        Func<CancellationToken, Task<IReadOnlyList<OptionalPackage>?>>? read = null)
    {
        _uninstallers = uninstallers;
        _read = read ?? OfficialAppx.ReadAsync;
        Title = LocalizationService.Source("Functional.WindowsApps");
        _uninstallers.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName is nameof(UninstallersViewModel.IsBusy) or nameof(UninstallersViewModel.ApplicationBusy)
                or nameof(UninstallersViewModel.PendingRecoveryNotice))
                OnPropertyChanged(nameof(CanRemoveNow));
        };
    }

    [ObservableProperty] private IReadOnlyList<WindowsAppRow> _apps = [];
    [ObservableProperty] private bool _inventoryAvailable;
    [ObservableProperty] private UninstallExecutionResult? _latestResult;
    [ObservableProperty] private int _completed;
    [ObservableProperty] private bool _removalCancelled;
    [ObservableProperty] private UninstallBatchReport? _lastReport;
    [ObservableProperty] private bool _isRemoving;
    [ObservableProperty] private string? _error;

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task RefreshAsync(CancellationToken token)
    {
        if (IsRemoving) return;
        Error = null;
        try { await ReadAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidOperationException) { InventoryUnavailable(); }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task RemoveSelectedAsync(IReadOnlyList<string> packageFullNames, CancellationToken token)
    {
        if (ConfirmRemoval is not { } confirm || packageFullNames is not { Count: > 0 and <= 32 } ||
            IsRemoving || RefreshCommand.IsRunning) return;
        Error = null;
        if (!CanRemoveNow) { Error = "SelectionUnavailable"; return; }
        LatestResult = null;
        Completed = 0;
        RemovalCancelled = false;
        LastReport = null;
        IsRemoving = true;
        try
        {
            var requested = packageFullNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var shown = Apps.Where(row => row.CanRemove && requested.Contains(row.FullName)).ToArray();
            if (!InventoryAvailable || shown.Length != requested.Count) { Error = "SelectionUnavailable"; return; }
            IReadOnlyList<OptionalPackage>? latest;
            try { latest = await _read(token); }
            catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidOperationException)
            { InventoryUnavailable(); return; }
            if (latest is null) { InventoryUnavailable(); return; }
            var choices = OptionalWindowsApps.Describe(latest)
                .Where(row => row.CanRemove && requested.Contains(row.FullName)).ToArray();
            if (choices.Length != requested.Count)
            {
                SetInventory(await Task.Run(() => OptionalWindowsApps.WithManifestNames(latest), CancellationToken.None));
                Error = "SelectionChanged";
                return;
            }
            var apps = choices.Select(row => new OptionalApp(
                OptionalWindowsApps.Catalog.Single(def => def.Family.Equals(row.Family, StringComparison.OrdinalIgnoreCase)),
                OptionalAppState.Available, new InstalledProgram
                {
                    Name = row.Name, Publisher = row.Publisher, DisplayVersion = row.Version,
                    Origin = row.FullName, Kind = ProgramKind.StoreApp, OptionalPackageFamily = row.Family,
                    OptionalPackageFullName = row.FullName,
                })).ToArray();
            LastReport = await _uninstallers.RemoveOptionalAppsAsync(apps, request =>
            {
                var accepted = confirm(request);
                RemovalCancelled = !accepted;
                return accepted;
            }, result =>
            {
                LatestResult = result;
                Completed++;
            }, token);
            if (LastReport is null && LatestResult is null && !RemovalCancelled) Error = "SelectionUnavailable";
            try { await ReadAsync(CancellationToken.None); }
            catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidOperationException) { InventoryUnavailable(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { RemovalCancelled = true; }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidOperationException)
        { Error = "RemovalFailed"; }
        finally { IsRemoving = false; }
    }

    private async Task ReadAsync(CancellationToken token)
    {
        var packages = await _read(token);
        if (packages is null) InventoryUnavailable();
        else SetInventory(await Task.Run(() => OptionalWindowsApps.WithManifestNames(packages), token));
    }

    private void SetInventory(IReadOnlyList<OptionalPackage> packages)
    {
        var rows = OptionalWindowsApps.Describe(packages);
        InventoryAvailable = true;
        Apps = rows;
    }

    private void InventoryUnavailable()
    {
        InventoryAvailable = false;
        Apps = [];
        Error = "InventoryUnavailable";
    }
}
