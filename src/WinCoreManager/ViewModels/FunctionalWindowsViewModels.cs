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

    private async Task ReadHistoryAsync(CancellationToken token = default)
    {
        if (_history is null) return;
        try
        {
            var history = await _history.QueryAsync(new() { Type = HistoryType.Privacy });
            token.ThrowIfCancellationRequested();
            HistoryRows = history;
            HistoryRead = true;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is SqliteException)
        { Error ??= "PrivacyHistoryReadFailed"; }
    }
}

public sealed record ServiceChangeRequest(string Name, ServiceStartMode Target);
public sealed record ServiceControlRequest(string Name, ServiceControl Action);

public sealed partial class DriversViewModel : ViewModelBase
{
    private readonly DriverUpdateService _service;
    private readonly Services.Sounds.ISoundService? _sounds;

    internal DriversViewModel(DriverUpdateService service, Services.Sounds.ISoundService? sounds = null)
    {
        _service = service;
        _sounds = sounds;
        Title = LocalizationService.Source("Functional.Drivers");
        Presentation = new(this);
    }

    public DriverPresentation Presentation { get; }
    public bool CanExport => _service.CanExport;
    public Func<IReadOnlyList<string>, bool>? ConfirmBackup { get; set; }
    internal Func<DriverInstallPlan, bool>? ConfirmInstall { get; set; }
    internal bool CanInstall => _service.InstallationAccess == OperationAccess.Available;
    internal bool CanElevateForInstall => _service.InstallationAccess == OperationAccess.RequiresElevation;
    internal bool SupportsInstallation => CanInstall || CanElevateForInstall;
    internal OperationAccess DownloadAccess => _service.DownloadAccess;
    private DriverInstallAttempt? _lastInstall;
    internal DriverInstallAttempt? LastInstall { get => _lastInstall; private set => SetProperty(ref _lastInstall, value); }
    [ObservableProperty] private IReadOnlyList<InstalledDriver> _installed = [];
    [ObservableProperty] private IReadOnlyList<DriverHistoryEntry> _history = [];
    [ObservableProperty] private DriverSearch? _search;
    [ObservableProperty] private DriverInstallPlan? _plan;
    [ObservableProperty] private DriverBackup? _lastBackup;
    [ObservableProperty] private string? _error;
    private bool _isChangingDrivers;
    public bool IsWorking => _isChangingDrivers || IsReadingInventory || IsSearchingUpdates;
    [ObservableProperty] private bool _isReadingInventory;
    [ObservableProperty] private bool _isSearchingUpdates;
    [ObservableProperty] private bool _inventoryFailed;
    [ObservableProperty] private bool _inventoryRead;
    [ObservableProperty] private bool _historyRead;
    [ObservableProperty] private bool _historyComplete;
    [ObservableProperty] private DateTimeOffset? _lastSearchAt;
    [ObservableProperty] private DriverInstallProgress? _installProgress;

    partial void OnIsReadingInventoryChanged(bool value) => OnPropertyChanged(nameof(IsWorking));
    partial void OnIsSearchingUpdatesChanged(bool value) => OnPropertyChanged(nameof(IsWorking));

    // Abrir a aba só lê o inventário local; o Windows Update é consultado apenas a pedido.
    internal void Open()
    {
        if (!InventoryRead && ReadInventoryCommand.CanExecute(null)) ReadInventoryCommand.Execute(null);
    }

    internal async Task ResumeInstallAsync(IReadOnlyList<DriverIdentity> selection)
    {
        if (!CanInstall) return;
        if (ReadInventoryCommand.ExecutionTask is { } pending) await pending;
        if (!InventoryRead) await ReadInventoryCommand.ExecuteAsync(null);
        if (!InventoryRead) return;
        await SearchUpdatesCommand.ExecuteAsync(null);
        if (Search is null) return;
        Prepare(selection);
        if (Plan is not { ExecutorEnabled: true })
        {
            Error = "SelectionChanged";
            return;
        }
        await InstallCommand.ExecuteAsync(null);
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ReadInventoryAsync(CancellationToken token)
    {
        if (_isChangingDrivers) return;
        IsReadingInventory = true;
        InventoryFailed = false;
        Plan = null;
        InventoryRead = false;
        Installed = [];
        try
        {
            Installed = await _service.InventoryAsync(token);
            token.ThrowIfCancellationRequested();
            InventoryRead = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (DriverInstallExecutor.Expected(ex)) { InventoryFailed = true; }
        finally { IsReadingInventory = false; }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task SearchUpdatesAsync(CancellationToken token)
    {
        if (_isChangingDrivers) return;
        IsSearchingUpdates = true;
        Error = null;
        Plan = null;
        Search = null;
        LastSearchAt = null;
        LastInstall = null;
        try
        {
            Search = await _service.SearchAsync(token);
            if (Search.ManagedPolicy) Error = "ManagedPolicy";
            LastSearchAt = DateTimeOffset.Now;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { Error = "DriverCancelled"; }
        catch (Exception ex) when (DriverInstallExecutor.Expected(ex)) { Error = "SearchFailed"; }
        finally { IsSearchingUpdates = false; }
    }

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
                else if (!LastBackup.Cancelled && LastBackup.Failed.Count == 0 && LastBackup.Exported.Count == inf.Count)
                    _sounds?.NotifyTaskCompleted();
            }, token)
            : Task.CompletedTask;

    // Download sem instalação: busca novamente a oferta exata no Windows Update, confirma a identidade e baixa
    // para o cache gerenciado. Não prepara plano, não prepara backup e nunca habilita a instalação.
    [RelayCommand(IncludeCancelCommand = true)]
    private Task DownloadAsync(DriverIdentity identity, CancellationToken token) =>
        identity.IsValid && Search is { OfficialWindowsUpdate: true }
            ? RunAsync("DownloadFailed", async () =>
            {
                var candidate = Search!.Candidates.FirstOrDefault(item => DriverIdentity.Of(item) == identity);
                if (candidate is null || !DriverUpdateService.IsDownloadable(candidate)) { Error = "InvalidSelection"; return; }
                Presentation.SetDownloading(identity);
                DriverDownloadResult result;
                var progress = new Progress<DriverInstallProgress>(value => { if (IsWorking) InstallProgress = value; });
                try { result = await _service.DownloadAsync(candidate, token, progress); }
                finally { InstallProgress = null; Presentation.ClearDownloading(identity); }
                Presentation.RecordDownload(result);
                if (result.Outcome is DriverDownloadOutcome.Failed) Error = "DownloadFailed";
                else if (result.Outcome is DriverDownloadOutcome.PolicyBlocked) Error = "ManagedPolicy";
                else if (result.Outcome is DriverDownloadOutcome.Cancelled) Error = "DriverCancelled";
                else if (result.Outcome is DriverDownloadOutcome.Succeeded) _sounds?.NotifyTaskCompleted();
            }, token)
            : Task.CompletedTask;

    [RelayCommand(IncludeCancelCommand = true)]
    private Task InstallAsync(CancellationToken token) =>
        Plan is { ExecutorEnabled: true } plan && ConfirmInstall is { } confirm && CanInstall
            ? RunAsync("InstallFailed", async () =>
            {
                LastInstall = null;
                var progress = new Progress<DriverInstallProgress>(value => { if (IsWorking) InstallProgress = value; });
                var backups = new Progress<DriverBackup>(value => LastBackup = value);
                try
                {
                    LastInstall = await _service.InstallAsync(plan, confirm, token, progress, ((IProgress<DriverBackup>)backups).Report);
                }
                finally { InstallProgress = null; }
                if (LastInstall is null)
                {
                    Error = "DriverCancelled";
                    return;
                }
                if (LastInstall.Items.Length == plan.Candidates.Count && LastInstall.Items.Length > 0 &&
                    LastInstall.Items.All(item => item.State == DriverInstallState.Succeeded))
                    _sounds?.NotifyTaskCompleted();
                // The plan is spent; reread what Windows now reports so the next plan starts from the real state.
                Plan = null;
                Search = null;
                InventoryRead = false;
                Installed = [];
                Installed = await _service.InventoryAsync(CancellationToken.None);
                InventoryRead = true;
                var snapshot = await _service.ReadHistorySnapshotAsync(CancellationToken.None);
                (History, HistoryComplete, HistoryRead) = (snapshot.Entries, snapshot.Complete, true);
                if (!snapshot.Complete) Error = "HistoryFailed";
            }, token)
            : Task.CompletedTask;

    private async Task RunAsync(string error, Func<Task> operation, CancellationToken token)
    {
        if (IsWorking) return;
        _isChangingDrivers = true;
        OnPropertyChanged(nameof(IsWorking));
        Error = null;
        try { await operation(); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { Error = "DriverCancelled"; }
        catch (Exception ex) when (DriverInstallExecutor.Expected(ex))
        { Error = error; }
        finally
        {
            _isChangingDrivers = false;
            OnPropertyChanged(nameof(IsWorking));
        }
    }
}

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
