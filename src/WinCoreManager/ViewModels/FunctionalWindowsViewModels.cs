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
    private readonly PrivacyServiceInventory? _services;
    private readonly Services.Sounds.ISoundService? _sounds;
    private readonly Func<CancellationToken, Task<IReadOnlyList<ProtectionReading>>> _readProtection;
    public Func<PrivacyOption, bool, bool>? ConfirmChange { get; set; }
    /// <summary>Confirmação humana; modo null = restaurar a inicialização original.</summary>
    public Func<ServiceReading, ServiceStartMode?, bool>? ConfirmServiceChange { get; set; }
    public PrivacyPresentation Presentation { get; }

    internal PrivacyViewModel(PrivacyService service, Func<CancellationToken, Task<IReadOnlyList<ProtectionReading>>>? readProtection = null,
        IHistoryService? history = null, PrivacyServiceInventory? services = null,
        Services.Sounds.ISoundService? sounds = null)
    {
        _service = service;
        _services = services;
        _history = history;
        _sounds = sounds;
        _readProtection = readProtection ?? WindowsProtectionInventory.ReadAsync;
        Title = LocalizationService.Source("Functional.Privacy");
        Page = new(RefreshCommand);
        Presentation = new(this);
    }

    [ObservableProperty] private IReadOnlyList<PrivacyReading> _options = [];
    [ObservableProperty] private IReadOnlyList<ServiceReading> _servicesRead = [];
    [ObservableProperty] private IReadOnlyList<ProtectionReading> _protections = [];
    [ObservableProperty] private IReadOnlyList<HistoryRecord> _historyRows = [];
    [ObservableProperty] private PrivacyChangeStatus? _lastChange;
    [ObservableProperty] private ServiceChangeStatus? _lastServiceChange;
    [ObservableProperty] private bool _lastServiceWasControl;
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
            if (Page.TracksSession)
            {
                if (!_reusePrivacyPhases)
                {
                    _privacyPhases.Clear();
                    _servicesSnapshot = false;
                    _controlsService?.InvalidateDelivery();
                }
                await LoadSessionAsync(token);
                if (!token.IsCancellationRequested) OpenServicesTab();
                return;
            }
            if (HasExpandedControls)
            {
                await Task.WhenAll(RefreshControlStateAsync(token), RefreshOverviewAsync(token));
                if (Presentation.SelectedTab == 3) await ReadServicesForTabAsync(token);
                return;
            }
            Options = await _service.ReadAsync(token);
            Protections = await _readProtection(token);
            ServicesRead = _services is null ? [] : await _services.ReadAsync(token);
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
        if (IsChanging || RefreshCommand.IsRunning || ReadingServices || ConfirmChange is not { } confirm) return;
        var previous = Options.FirstOrDefault(row => row.Option.Id == id);
        if (previous is null || !(undo ? previous.CanUndo : previous.CanApply)) return;
        IsChanging = true;
        var context = _privacyContext;
        Error = null;
        LastChange = null;
        try
        {
            LastChange = await _service.ChangeAsync(id, undo, confirm, token);
            if (LastChange is PrivacyChangeStatus.Applied or PrivacyChangeStatus.Undone)
                _sounds?.NotifyTaskCompleted();
            if (context != _privacyContext)
            {
                if (LastChange != PrivacyChangeStatus.Cancelled && _history is not null)
                    await RecordChangeAsync(id, previous.State, null, LastChange.Value);
                return;
            }
            try
            {
                var options = await _service.ReadAsync(CancellationToken.None);
                if (context != _privacyContext) return;
                Options = options;
                if (HasExpandedControls && _privacyOpen) await RefreshControlStateAsync(CancellationToken.None);
                else if (Page.TracksSession) _privacyPhases.Remove("SettingsPage.Phase.PrivacyControls");
            }
            catch (Exception ex) when (StartupErrors.Expected(ex) || ex is ManagementException or InvalidOperationException)
            {
                Options = [];
                _privacyPhases.Remove("SettingsPage.Phase.PrivacyPolicies");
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
        finally { IsChanging = false; ResumeAfterContextChange(context); }
    }

    /// <summary>Confirmação humana para iniciar, parar ou reiniciar.</summary>
    public Func<ServiceReading, ServiceControl, bool>? ConfirmServiceControl { get; set; }
    internal bool CanChangeServices => _services is not null && ConfirmServiceChange is not null;
    internal bool CanControlServices => _services is not null && ConfirmServiceControl is not null;

    [RelayCommand]
    private Task ChangeServiceAsync(ServiceChangeRequest request) => ChangeServiceCoreAsync(request.Name, request.Target);

    [RelayCommand]
    private Task RestoreServiceAsync(string name) => ChangeServiceCoreAsync(name, null);

    [RelayCommand]
    private Task ControlServiceAsync(ServiceControlRequest request) => ConfirmServiceControl is { } confirm
        ? RunServiceAsync(request.Name, () => _services!.ControlAsync(request.Name, request.Action, confirm, CancellationToken.None),
            row => $"Privacy.ServiceState.{row.State}", control: true)
        : Task.CompletedTask;

    private Task ChangeServiceCoreAsync(string name, ServiceStartMode? target) => ConfirmServiceChange is { } confirm
        ? RunServiceAsync(name, () => _services!.ChangeAsync(name, target, confirm, CancellationToken.None),
            row => $"Privacy.ServiceStart.{row.StartMode}", control: false)
        : Task.CompletedTask;

    /// <param name="describe">Chave do texto gravado no histórico como "de" e "para".</param>
    private async Task RunServiceAsync(string name, Func<Task<ServiceChangeStatus>> operation, Func<ServiceReading, string> describe, bool control)
    {
        if (IsChanging || RefreshCommand.IsRunning || ReadingServices || _services is null) return;
        var previous = ServicesRead.FirstOrDefault(row => row.Name == name);
        if (previous is null) return;
        IsChanging = true;
        var context = _privacyContext;
        Error = null;
        LastChange = null;
        LastServiceChange = null;
        LastServiceWasControl = control;
        try
        {
            LastServiceChange = await operation();
            if (LastServiceChange is ServiceChangeStatus.Applied or ServiceChangeStatus.Restored)
                _sounds?.NotifyTaskCompleted();
            if (context != _privacyContext) return;
            try
            {
                var services = await _services.ReadAsync(CancellationToken.None);
                if (context != _privacyContext) return;
                ServicesRead = services;
            }
            catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidOperationException)
            {
                ServicesRead = [];
                _servicesSnapshot = false;
                Error = "PrivacyReadFailed";
            }
            if (LastServiceChange != ServiceChangeStatus.Cancelled && _history is not null)
                await RecordServiceChangeAsync(previous, ServicesRead.FirstOrDefault(row => row.Name == name), LastServiceChange.Value, describe);
            await ReadHistoryAsync();
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidOperationException)
        { Error = "PrivacyResult.Failed"; }
        finally { IsChanging = false; ResumeAfterContextChange(context); }
    }

    private async Task RecordServiceChangeAsync(ServiceReading before, ServiceReading? after, ServiceChangeStatus status, Func<ServiceReading, string> describe)
    {
        try
        {
            await _history!.AddAsync(new()
            {
                Type = HistoryType.Privacy,
                Target = ServiceHistoryPrefix + before.Name,
                Details = LocalizationService.Source($"Privacy.Service.{before.Name}.Name"),
                VersionFrom = LocalizationService.Source(describe(before)),
                VersionTo = after is null ? "" : LocalizationService.Source(describe(after)),
                Message = LocalizationService.Source(ServiceResultKey(status, LastServiceWasControl)),
                Status = status switch
                {
                    ServiceChangeStatus.Applied or ServiceChangeStatus.Restored => HistoryStatus.Success,
                    ServiceChangeStatus.Unconfirmed => HistoryStatus.Interrupted,
                    ServiceChangeStatus.Unavailable => HistoryStatus.NotExecutable,
                    _ => HistoryStatus.Failure,
                },
            });
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is SqliteException)
        { Error ??= "PrivacyHistoryWriteFailed"; }
    }

    internal const string ServiceHistoryPrefix = "service-";

    // Aplicado e não confirmado falam de inicialização e backup; iniciar/parar têm texto próprio.
    internal static string ServiceResultKey(ServiceChangeStatus status, bool control) =>
        control && status is ServiceChangeStatus.Applied or ServiceChangeStatus.Unconfirmed
            ? $"Privacy.ServiceControlResult.{status}" : $"Privacy.ServiceResult.{status}";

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

    // The module reuses this list after a change made through the Windows settings section.
    internal Task ReloadHistoryAsync() => HistoryRead ? ReadHistoryAsync() : Task.CompletedTask;

    private async Task ReadHistoryAsync(CancellationToken token = default)
    {
        if (_history is null) return;
        try
        {
            // One list for the module: privacy/service records and Windows settings records, newest first.
            var privacy = await _history.QueryAsync(new() { Type = HistoryType.Privacy });
            var tweaks = await _history.QueryAsync(new() { Type = HistoryType.Tweak });
            token.ThrowIfCancellationRequested();
            HistoryRows = privacy.Concat(tweaks).OrderByDescending(record => record.Timestamp).ToArray();
            HistoryRead = true;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is SqliteException)
        { Error ??= "PrivacyHistoryReadFailed"; }
    }
}

public sealed record ServiceChangeRequest(string Name, ServiceStartMode Target);
public sealed record ServiceControlRequest(string Name, ServiceControl Action);

public sealed partial class WindowsAppsViewModel : ViewModelBase
{
    private readonly UninstallersViewModel _uninstallers;
    private readonly Func<CancellationToken, Task<IReadOnlyList<OptionalPackage>?>> _read;
    public Func<UninstallConfirmationRequest, bool>? ConfirmRemoval { get; set; }
    internal bool CanRemoveNow => _uninstallers.CanStartWindowsAppRemoval;
    internal WindowsAppScope Scope { get; set; }
    internal bool IsAdministrator => WindowsSessionCapabilities.IsAdministrator;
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
                or nameof(UninstallersViewModel.MaintenanceRunning) or nameof(UninstallersViewModel.PendingRecoveryNotice))
                OnPropertyChanged(nameof(CanRemoveNow));
        };
    }

    [ObservableProperty] private IReadOnlyList<WindowsAppRow> _apps = [];
    [ObservableProperty] private bool _inventoryAvailable;
    [ObservableProperty] private UninstallExecutionResult? _latestResult;
    [ObservableProperty] private int _completed;
    [ObservableProperty] private string? _currentApp;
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
        var scope = Scope;
        if (scope != WindowsAppScope.CurrentUser && !IsAdministrator) { Error = "Permission"; return; }
        LatestResult = null;
        Completed = 0;
        CurrentApp = null;
        RemovalCancelled = false;
        LastReport = null;
        IsRemoving = true;
        try
        {
            var requested = packageFullNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var shown = Apps.Where(row => row.CanRemoveIn(scope) && requested.Contains(row.FullName)).ToArray();
            if (!InventoryAvailable || shown.Length != requested.Count) { Error = "SelectionUnavailable"; return; }
            IReadOnlyList<OptionalPackage>? latest;
            try { latest = await _read(token); }
            catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidOperationException)
            { InventoryUnavailable(); return; }
            if (latest is null) { InventoryUnavailable(); return; }
            var choices = OptionalWindowsApps.Describe(latest)
                .Where(row => row.CanRemoveIn(scope) && requested.Contains(row.FullName)).ToArray();
            string[] Targets(WindowsAppRow row) => scope == WindowsAppScope.Provisioning ? row.ProvisionedNames : row.RegisteredNames;
            var approved = choices.ToDictionary(row => row.FullName, Targets, StringComparer.OrdinalIgnoreCase);
            if (choices.Length != requested.Count || scope != WindowsAppScope.CurrentUser && shown.Any(row =>
                    !Targets(row).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(approved[row.FullName])))
            {
                SetInventory(await Task.Run(() => OptionalWindowsApps.WithManifestNames(latest), CancellationToken.None));
                Error = "SelectionChanged";
                return;
            }
            var apps = shown.Select(row => new OptionalApp(
                OptionalWindowsApps.Find(row.Family)!,
                OptionalAppState.Available, new InstalledProgram
                {
                    Name = row.Name, Publisher = row.Publisher, DisplayVersion = row.Version,
                    InstallLocation = row.InstallLocation ?? string.Empty,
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
            }, token, scope: scope, appxTargets: approved, onItemStarted: program => CurrentApp = program.Name);
            if (LastReport is null && LatestResult is null && !RemovalCancelled) Error = "SelectionUnavailable";
            try { await ReadAsync(CancellationToken.None); }
            catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidOperationException) { InventoryUnavailable(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { RemovalCancelled = true; }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidOperationException)
        { Error = "RemovalFailed"; }
        finally { CurrentApp = null; IsRemoving = false; }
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
