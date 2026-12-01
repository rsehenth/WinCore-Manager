using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;
using static WinCoreManager.ViewModels.FunctionalPresentation;

namespace WinCoreManager.ViewModels;

public sealed partial class DriverPresentation : FunctionalPresentation
{
    private readonly DriversViewModel _model;
    private IReadOnlyList<DriverUpdateRow> _updates = [];
    private readonly List<DriverBackupRow> _backups = [];
    private DriverBackup? _seenBackup;
    private string? _folderError;

    internal DriverPresentation(DriversViewModel model)
    {
        _model = model;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.Search)) BuildRows();
            if (e.PropertyName == nameof(model.LastBackup) && model.LastBackup is { } backup && !ReferenceEquals(backup, _seenBackup))
            {
                _seenBackup = backup;
                _backups.Insert(0, new(backup, DateTimeOffset.Now));
            }
            if (e.PropertyName is nameof(model.IsWorking) or nameof(model.Installed) or nameof(model.InventoryRead))
                foreach (var row in _updates) row.NotifyAvailability();
            NotifyOperation();
        };
        foreach (var command in new[] { model.SearchUpdatesCommand, model.ReadInventoryCommand, model.ReadHistoryCommand })
            command.PropertyChanged += (_, _) => NotifyOperation();
        model.BackupCommand.PropertyChanged += (_, _) => NotifyOperation();
        model.InstallCommand.PropertyChanged += (_, _) => NotifyOperation();
        model.DownloadCommand.PropertyChanged += (_, _) =>
        {
            foreach (var row in _updates) row.NotifyAvailability();
            NotifyOperation();
        };
    }

    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private string _searchText = "";

    public bool IsSearching => _model.IsWorking;
    // A API do Windows Update não fornece porcentagem confiável para payloads de driver: ela
    // permanece 0 (ou -1) durante quase toda a operação. Barra determinada em 0% pareceria
    // travada; enquanto não houver percentual real (> 0), o indicador é indeterminado.
    public double WorkPercentage => _model.InstallProgress?.Percentage is { } percent and > 0 ? percent : 0;
    public bool IsWorkIndeterminate => _model.InstallProgress?.Percentage is null or 0;
    public string WorkText => _model.InstallProgress is { } progress
        ? F($"Functional.DriverPhase.{progress.Phase}", progress.Title) +
            (progress.Percentage is { } percent and > 0 ? " " + F("Functional.DriverPercent", percent) : "")
        : _model.InstallCommand.IsRunning ? L("Functional.DriverInstalling")
        : _model.IsReadingInventory ? L("Drivers.CheckingDevices")
        : _model.IsSearchingUpdates ? L("Drivers.Searching")
        : _model.BackupCommand.IsRunning ? L("Functional.DriverExporting") : L("Functional.DriverReading");
    public string? Error => _model.Error is { } error ? L($"Functional.DriverError.{error}") : _folderError;
    public string? Message => string.Join(" ", new[]
    {
        _model.Search?.Partial == true ? L("Functional.DriverPartial") : null,
        _model.Plan is { MayRequireRestart: true } ? L("Functional.DriverPlanRestart") : null,
        _model.Plan is { } plan ? F("Functional.DriverPlan", plan.Candidates.Count, plan.BackupEligibleInf.Count) : null,
        _model.LastInstall is { } attempt && _model.Plan is null ? F("Functional.DriverResultSummary",
            attempt.Items.Count(item => item.State == DriverInstallState.Succeeded),
            attempt.Items.Count(item => item.RestartRequired == true),
            attempt.Items.Count(item => item.State != DriverInstallState.Succeeded && item.RestartRequired != true)) : null,
        _model.LastInstall?.Items.FirstOrDefault(item => item.State != DriverInstallState.Succeeded && item.Detail is not null)
            ?.Detail is { } detail ? L($"Functional.DriverExecutionDetail.{detail}") : null,
    }.Where(value => value is not null));
    public bool ShowInstall => _model.SupportsInstallation && HasUpdates;
    public bool RestartRequired => _model.Search?.RestartPending == true ||
        _model.LastInstall?.Items.Any(item => item.RestartRequired == true) == true;
    public bool IsInstallationLocked => !_model.SupportsInstallation;
    public bool CanRetryInventory => _model.InventoryFailed;
    private string InventoryStatus => _model.IsReadingInventory ? L("Drivers.CheckingDevices")
        : _model.InventoryFailed ? L("Drivers.InventoryUnavailable") : "—";
    public string InstalledCount => _model.InventoryRead
        ? F("Functional.ReadCount", _model.Installed.Count(driver => !string.IsNullOrEmpty(driver.Inf))) : InventoryStatus;
    public string UpdateCount => _model.Search is { } search ? F("Functional.ReadCount", search.Candidates.Count) : "—";
    public string InstallableCount => _model.InventoryRead && _model.Search is not null
        ? F("Functional.ReadCount", _updates.Count(row => row.Eligible)) : InventoryStatus;
    public string ExportableCount => _model.InventoryRead ? F("Functional.ReadCount", ExportableInf.Count) : InventoryStatus;
    public string LastSearchText => _model.LastSearchAt is { } date ? Date(date) : "—";

    public IReadOnlyList<DriverUpdateRow> Updates => _updates;
    public bool HasUpdates => _updates.Count > 0;
    public bool IsUpToDate => _model.Search is { OfficialWindowsUpdate: true, Partial: false, Candidates.Count: 0 };
    public bool SearchPending => !_model.IsWorking && _model.Search is null;
    public string SelectionText => SelectedCount == 0 ? L("Drivers.NothingSelected") : F("Functional.DriverSelected", SelectedCount);
    private int SelectedCount => _updates.Count(row => row.IsSelected);
    private IEnumerable<DriverUpdateRow> Recommended => _updates.Where(row => row.CanSelect && !row.Candidate.Optional);
    public bool CanSelectAll => Recommended.Count() is > 0 and <= 100;
    public bool AllSelected
    {
        get => Recommended.Any() && Recommended.All(row => row.IsSelected);
        set
        {
            if (!CanSelectAll) return;
            foreach (var row in Recommended) row.SetSelected(value);
            SelectionChanged();
        }
    }

    public IEnumerable<DriverDeviceRow> Devices => _model.Installed
        .Where(row => string.IsNullOrWhiteSpace(SearchText) || new[] { row.Name, row.Manufacturer, row.Provider, row.Inf }
            .Any(value => value.Contains(SearchText.Trim(), StringComparison.CurrentCultureIgnoreCase)))
        .Select(row => new DriverDeviceRow(row));
    partial void OnSearchTextChanged(string value) => OnPropertyChanged(nameof(Devices));

    public IReadOnlyList<DriverHistoryRow> History => _model.History.Select(row => new DriverHistoryRow(row)).ToArray();
    public bool IsHistoryEmpty => _model.HistoryRead && _model.HistoryComplete && _model.History.Count == 0;
    public bool HasHistory => _model.History.Count > 0;
    public bool IsHistoryLoading => _model.ReadHistoryCommand.IsRunning;

    public IReadOnlyList<DriverBackupRow> Backups => _backups.ToArray();
    public bool IsBackupsEmpty => _backups.Count == 0;
    public bool HasPlan => _model.Plan is not null;
    public string? PlanLimit => _model.Plan is { ImpactVerified: false } ? L("Functional.DriverImpactUnverified") : null;
    public IReadOnlyList<DriverPlanRow> PlanRows => _model.Plan is { } plan
        ? plan.Candidates.Select(candidate => new DriverPlanRow(candidate,
            plan.MatchingDrivers.Where(driver => DriverUpdateService.Matches(candidate, driver)).ToArray())).ToArray() : [];
    private IReadOnlyList<string> ExportableInf => _model.Installed.Select(row => row.Inf).Where(DriverUpdateService.IsExportableInf)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    private IReadOnlyList<string> BackupInf => _model.Plan?.BackupEligibleInf ?? ExportableInf;
    public string BackupSelection => !_model.CanExport ? L(WindowsSessionCapabilities.IsAdministrator
        ? "Drivers.BackupUnavailable" : "Functional.DriverAdmin")
        : BackupInf.Count > 128 ? L("Functional.DriverBackupLimit")
        : _model.Plan is { } ? BackupInf.Count > 0 ? F("Functional.BackupPlanCount", BackupInf.Count) : L("Functional.BackupPlanEmpty")
        : BackupInf.Count > 0 ? F("Functional.BackupAllCount", BackupInf.Count) : L("Functional.BackupNoInf");
    internal Func<Task>? RequestAdministratorRestart { get; set; }
    internal Func<IReadOnlyList<DriverIdentity>, Task>? RequestAdministratorInstall { get; set; }
    public bool ShowBackupElevation => !_model.CanExport &&
        WindowsSessionCapabilities.AdministratorAccess == OperationAccess.RequiresElevation && BackupInf.Count is > 0 and <= 128;
    [RelayCommand]
    private Task ElevateForBackupAsync() => ShowBackupElevation && Idle()
        ? RequestAdministratorRestart?.Invoke() ?? Task.CompletedTask : Task.CompletedTask;
    private bool Idle() => !_model.IsWorking;
    // Download é pré-baixa no cache do Windows Update para uma instalação que a própria pessoa
    // vai confirmar: só faz sentido para ofertas elegíveis — dispositivo presente e compatível.
    // Dispositivo ausente mantém o motivo explícito na linha, sem botão de download inútil.
    internal OperationAccess DownloadAccess => _model.DownloadAccess;
    internal bool CanDownload(DriverCandidate candidate) => DownloadAccess != OperationAccess.Unsupported &&
        _model.Search is { OfficialWindowsUpdate: true } &&
        DriverUpdateService.IsEligible(candidate, _model.Installed) && DriverUpdateService.IsDownloadable(candidate);
    private bool CanDownloadRow(DriverUpdateRow? row) => row is { CanDownloadNow: true } && Idle();

    [RelayCommand(CanExecute = nameof(CanDownloadRow))]
    private Task DownloadAsync(DriverUpdateRow? row) =>
        row is { CanDownloadNow: true } && Idle()
            ? _model.DownloadCommand.ExecuteAsync(DriverIdentity.Of(row.Candidate))
            : Task.CompletedTask;

    internal void SetDownloading(DriverIdentity identity) => Row(identity)?._setDownloading(true);
    internal void ClearDownloading(DriverIdentity identity) => Row(identity)?._setDownloading(false);
    internal void RecordDownload(DriverDownloadResult result) =>
        Row(new DriverIdentity(result.Id, result.Revision))?._setDownloadOutcome(result);
    private DriverUpdateRow? Row(DriverIdentity identity) =>
        _updates.FirstOrDefault(row => DriverIdentity.Of(row.Candidate) == identity);

    private bool CanPrepare() => Idle() && _model.InventoryRead && SelectedCount is > 0 and <= 100;
    private bool CanBackup() => Idle() && _model.CanExport && _model.ConfirmBackup is not null && BackupInf.Count is > 0 and <= 128;
    private bool CanInstall() => CanPrepare() && _model.ConfirmInstall is not null &&
        (_model.CanInstall || _model.CanElevateForInstall && RequestAdministratorInstall is not null) &&
        _model.Search is { OfficialWindowsUpdate: true, Partial: false, RestartPending: false } &&
        _updates.Where(row => row.IsSelected).All(row => CanSelect(row.Candidate));

    private DriverIdentity[] Selection() =>
        _updates.Where(row => row.IsSelected).Select(row => DriverIdentity.Of(row.Candidate)).ToArray();

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallAsync()
    {
        if (!CanInstall()) return;
        var selection = Selection();
        _model.PrepareCommand.Execute(selection);
        if (_model.Plan is not { ExecutorEnabled: true } plan) return;
        if (_model.CanInstall) await _model.InstallCommand.ExecuteAsync(null);
        else if (_model.ConfirmInstall!(plan)) await RequestAdministratorInstall!(selection);
    }

    [RelayCommand(CanExecute = nameof(Idle))]
    private async Task SearchAsync()
    {
        SelectedTab = 0;
        await _model.SearchUpdatesCommand.ExecuteAsync(null);
    }

    private bool CanReadInventory() => _model.ReadInventoryCommand.CanExecute(null) &&
        (!_model.IsWorking || _model.IsSearchingUpdates && !_model.IsReadingInventory);

    [RelayCommand(CanExecute = nameof(CanReadInventory))]
    private Task ReadInventoryAsync() => _model.ReadInventoryCommand.ExecuteAsync(null);

    [RelayCommand(CanExecute = nameof(Idle))]
    private Task ReadHistoryAsync() => _model.ReadHistoryCommand.ExecuteAsync(null);

    partial void OnSelectedTabChanged(int value)
    {
        if (value == 3 && !_model.HistoryRead && ReadHistoryCommand.CanExecute(null)) ReadHistoryCommand.Execute(null);
    }

    [RelayCommand(CanExecute = nameof(CanPrepare))]
    private void Prepare()
    {
        _model.PrepareCommand.Execute(Selection());
        if (_model.Plan is not null) SelectedTab = 2;
    }

    [RelayCommand(CanExecute = nameof(CanBackup))]
    private Task BackupAsync() => _model.BackupCommand.ExecuteAsync(BackupInf);

    [RelayCommand]
    private void Cancel()
    {
        _model.SearchUpdatesCommand.Cancel();
        _model.ReadInventoryCommand.Cancel();
        _model.ReadHistoryCommand.Cancel();
        _model.BackupCommand.Cancel();
        _model.InstallCommand.Cancel();
        _model.DownloadCommand.Cancel();
    }

    [RelayCommand]
    private void OpenFolder(DriverBackupRow row)
    {
        _folderError = null;
        if (!StartupPaths.IsSafeDirectory(row.Path))
            _folderError = L("Functional.BackupOpenFailed");
        else
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
                { UseShellExecute = false };
            info.ArgumentList.Add(row.Path);
            if (!WindowsExternalNavigation.Start(info)) _folderError = L("Functional.BackupOpenFailed");
        }
        OnPropertyChanged(nameof(Error));
    }

    [RelayCommand(CanExecute = nameof(Idle))]
    private void OpenDeviceManager()
    {
        var system = Environment.SystemDirectory;
        var info = new ProcessStartInfo(Path.Combine(system, "mmc.exe")) { UseShellExecute = false, WorkingDirectory = system };
        info.ArgumentList.Add(Path.Combine(system, "devmgmt.msc"));
        _folderError = WindowsExternalNavigation.Start(info) ? null : L("Functional.DriverDeviceManagerFailed");
        OnPropertyChanged(nameof(Error));
    }

    private void BuildRows()
    {
        var candidates = _model.Search?.Candidates ?? [];
        // Selecting two revisions of one update would create a contradictory plan.
        var unique = candidates.GroupBy(candidate => candidate.Id).Where(group => group.Count() == 1)
            .Select(group => group.Key).ToHashSet();
        _updates = candidates.Select(candidate => new DriverUpdateRow(this, candidate,
            unique.Contains(candidate.Id) && DriverIdentity.Of(candidate).IsValid)).ToArray();
    }

    internal void SelectionChanged()
    {
        _model.Plan = null;
        OnPropertyChanged(nameof(AllSelected));
        OnPropertyChanged(nameof(SelectionText));
        PrepareCommand.NotifyCanExecuteChanged();
        InstallCommand.NotifyCanExecuteChanged();
    }

    private void NotifyOperation()
    {
        OnPropertyChanged(string.Empty);
        SearchCommand.NotifyCanExecuteChanged();
        ReadInventoryCommand.NotifyCanExecuteChanged();
        ReadHistoryCommand.NotifyCanExecuteChanged();
        PrepareCommand.NotifyCanExecuteChanged();
        BackupCommand.NotifyCanExecuteChanged();
        InstallCommand.NotifyCanExecuteChanged();
        DownloadCommand.NotifyCanExecuteChanged();
        OpenDeviceManagerCommand.NotifyCanExecuteChanged();
    }

    internal string[] InstalledVersions(DriverCandidate candidate) =>
        _model.Installed.Where(driver => DriverUpdateService.Matches(candidate, driver))
            .Select(driver => driver.Version).Where(version => !string.IsNullOrWhiteSpace(version)).Distinct().ToArray();

    internal bool CanSelect(DriverCandidate candidate) => _model.InventoryRead &&
        _model.Search is { Partial: false, RestartPending: false } &&
        DriverUpdateService.IsEligible(candidate, _model.Installed);

    /// <summary>Por que a oferta não pode ser selecionada — o bloqueio nunca é silencioso nem genérico:
    /// a restrição oficial da oferta vem primeiro, depois o estado do dispositivo correspondente.</summary>
    internal string? SelectionReason(DriverCandidate candidate)
    {
        if (!_model.InventoryRead) return L("Drivers.SelectionUnverified");
        if (DriverUpdateService.EligibilityRestriction(candidate, _model.Installed) is { } restriction)
            return L(restriction);
        if (_model.Search is not { Partial: false, RestartPending: false }) return L("Drivers.SelectionUnverified");
        return candidate.Optional ? L("Drivers.SelectionOptional") : null;
    }
}

public sealed record DriverPlanRow(DriverCandidate Candidate, IReadOnlyList<InstalledDriver> Matches)
{
    public override string ToString() => Title;

    public string Title => Candidate.Title;
    public string Identity => F("Functional.DriverPlanIdentity", Candidate.Id.ToString("D"), Candidate.Revision);
    public string Impact => Matches.Count == 0 ? L("Functional.DriverPlanNoMatch") :
        string.Join(Environment.NewLine, Matches.Select(driver => F("Functional.DriverPlanDevice",
            TextOrDash(driver.Name), driver.DeviceId, TextOrDash(driver.Version))));
}

public sealed class DriverUpdateRow(DriverPresentation page, DriverCandidate candidate, bool unique) : ObservableObject
{
    public override string ToString() => Device;

    private bool _isSelected;
    internal DriverCandidate Candidate => candidate;
    public string Device => candidate.Title;
    public string Manufacturer => TextOrDash(candidate.Manufacturer);
    public string Provider => TextOrDash(candidate.Provider);
    public string InstalledVersion => TextOrDash(string.Join(", ", page.InstalledVersions(candidate)));
    public string AvailableVersion => TextOrDash(candidate.Version);
    public string? VersionComparison
    {
        get
        {
            if (page.InstalledVersions(candidate) is not [var installed] ||
                !Version.TryParse(installed, out var current) || !Version.TryParse(candidate.Version, out var offered)) return null;
            return L(offered.CompareTo(current) switch
            {
                > 0 => "Drivers.VersionHigher",
                < 0 => "Drivers.VersionLower",
                _ => "Drivers.VersionEqual",
            });
        }
    }
    public string Source => L("Functional.WindowsUpdate");
    // WinCore verifies the offer's source (the official Windows Update catalog, official search); Windows itself
    // validates the driver payload's signature when staging it. The label must say exactly that — never
    // "not verified" for a cataloged offer, nor "signed" as if WinCore had checked the binary.
    public FeatureStatus Signature => candidate.SignatureVerified is false
        ? DriverDeviceRow.SignatureFor(false)
        : new(L("Functional.WuSignatureCatalog"), "Info");
    public bool? RequiresRestart => candidate.Restart switch { DriverRebootBehavior.Always => true, DriverRebootBehavior.Never => false, _ => null };
    public string RestartText => L($"Functional.DriverReboot.{candidate.Restart}");
    internal bool Eligible => unique && page.CanSelect(candidate);
    public bool CanSelect => !page.IsSearching && Eligible;
    public string? SelectionReason => unique ? page.SelectionReason(candidate) : L("Functional.DriverError.InvalidSelection");
    public bool IsSelected
    {
        get => _isSelected;
        set { if (SetSelected(value)) page.SelectionChanged(); }
    }

    internal bool SetSelected(bool selected) => CanSelect && SetProperty(ref _isSelected, selected, nameof(IsSelected));
    internal void NotifyAvailability()
    {
        if (!Eligible) SetProperty(ref _isSelected, false, nameof(IsSelected));
        OnPropertyChanged(string.Empty);
    }

    private DriverDownloadOutcome? _downloadOutcome;
    private int _downloadHResult;
    private bool _downloading;

    // Download e instalação são controles independentes: um download bem-sucedido nunca torna a oferta instalável.
    public bool ShowDownloadAction => unique && page.CanDownload(candidate) &&
        _downloadOutcome is null or DriverDownloadOutcome.Failed or DriverDownloadOutcome.Cancelled;
    public bool CanDownloadNow => ShowDownloadAction && page.DownloadAccess == OperationAccess.Available
        && !page.IsSearching && !_downloading;
    public string? DownloadText => _downloading ? L("Drivers.Downloading") : _downloadOutcome switch
    {
        DriverDownloadOutcome.Succeeded => L("Drivers.DownloadCached"),
        DriverDownloadOutcome.Failed => _downloadHResult is 0 ? L("Drivers.DownloadFailed")
            : F("Drivers.DownloadFailedCode", L("Drivers.DownloadFailed"), _downloadHResult.ToString("X8", System.Globalization.CultureInfo.InvariantCulture)),
        DriverDownloadOutcome.Cancelled => L("Drivers.DownloadCancelled"),
        DriverDownloadOutcome.IdentityMismatch => L("Drivers.DownloadChanged"),
        DriverDownloadOutcome.NotApplicable => L("Drivers.DownloadRestricted"),
        DriverDownloadOutcome.PolicyBlocked => L("Drivers.DownloadPolicy"),
        DriverDownloadOutcome.AccessDenied => L("Drivers.DownloadAccessDenied"),
        DriverDownloadOutcome.EulaRequired => L("Drivers.DownloadEulaRequired"),
        _ when ShowDownloadAction && page.DownloadAccess == OperationAccess.RequiresElevation => L("Drivers.DownloadAccessDenied"),
        _ when ShowDownloadAction => L("Drivers.DownloadHint"),
        _ => null,
    };

    internal void _setDownloading(bool value)
    {
        if (!SetProperty(ref _downloading, value, nameof(CanDownloadNow))) return;
        OnPropertyChanged(nameof(DownloadText));
        OnPropertyChanged(nameof(ShowDownloadAction));
    }

    internal void _setDownloadOutcome(DriverDownloadResult result)
    {
        _downloading = false;
        _downloadOutcome = result.Outcome;
        _downloadHResult = result.HResult;
        OnPropertyChanged(string.Empty);
    }
}

public sealed record DriverDeviceRow(InstalledDriver Driver)
{
    public override string ToString() => Device;

    public string Device => TextOrDash(Driver.Name);
    public string Manufacturer => TextOrDash(Driver.Manufacturer);
    public string Provider => TextOrDash(Driver.Provider);
    public string Version => TextOrDash(Driver.Version);
    public string Inf => TextOrDash(Driver.Inf);
    public FeatureStatus Signature => SignatureFor(Driver.IsSigned);
    public string? Signer => Driver.Signer;
    public FeatureStatus State => DriverUpdateService.IsExportableInf(Driver.Inf) ? new(L("Functional.Exportable"), "Info")
        : new(L("Functional.NonExportable"), "Neutral");

    internal static FeatureStatus SignatureFor(bool? signed) => signed switch
    {
        true => new(L("Functional.Signed"), "Success"),
        false => new(L("Functional.Unsigned"), "Warning"),
        _ => new(L("Functional.SignatureUnknown"), "Neutral"),
    };
}

public sealed record DriverBackupRow(DriverBackup Backup, DateTimeOffset Time)
{
    public override string ToString() => Path;

    public string WhenText => Date(Time);
    public string Path => Backup.Directory;
    public string Contents => F("Functional.BackupResult", Backup.Exported.Count, Backup.Failed.Count)
        + (Backup.Cancelled ? " · " + L("Message.Canceled") : "");
    public string Details => string.Join(", ", Backup.Exported) + (Backup.Failed.Count == 0 ? ""
        : Environment.NewLine + F("Functional.BackupFailedInf", string.Join(", ", Backup.Failed)));
}

public sealed record DriverHistoryRow(DriverHistoryEntry Entry)
{
    public override string ToString() => Device;

    public string WhenText => Date(Entry.Date);
    public string Device => Entry.Title;
    public string Change => Entry.Operation switch
    {
        1 => L("Functional.DriverHistoryInstall"),
        2 => L("Functional.DriverHistoryRemove"),
        _ => F("Functional.DriverHistoryOperation", Entry.Operation),
    };
    public FeatureStatus Result => Entry.ExecutionState switch
    {
        { } state => new(L($"Functional.DriverExecution.{state}"),
            state switch
            {
                DriverInstallState.Succeeded => "Success",
                DriverInstallState.TrustRejected or DriverInstallState.Failed => "Danger",
                DriverInstallState.NotStarted => "Neutral",
                _ => "Warning",
            }),
        _ => new(L($"Functional.DriverHistoryResult.{(Entry.Result is >= 0 and <= 5 ? Entry.Result.ToString() : "Unknown")}"),
            Entry.Result switch { 2 => "Success", 3 or 5 => "Warning", 4 => "Danger", _ => "Neutral" }),
    };
    public string Detail => string.Join(" · ", new[]
    {
        Entry.ExecutionState is null || Entry.HResult != 0 ? $"HRESULT 0x{unchecked((uint)Entry.HResult):X8}" : null,
        Entry.Detail is { } detail ? L($"Functional.DriverExecutionDetail.{detail}") : null,
        Entry.RestartRequired == true ? L("Functional.DriverReboot.Always") : null,
        Entry.RestoreRequested is { } requested ? L(requested ? "Functional.DriverRestoreRequested" : "Functional.DriverRestoreUnavailable") : null,
        Entry.ExecutionState is DriverInstallState.Succeeded or DriverInstallState.Partial && Entry.RestartRequired is null
            ? L("Functional.DriverReboot.Unknown") : null,
    }.Where(value => value is not null));
}
