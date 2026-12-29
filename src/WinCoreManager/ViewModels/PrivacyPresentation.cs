using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using static WinCoreManager.ViewModels.FunctionalPresentation;

namespace WinCoreManager.ViewModels;

public sealed partial class PrivacyPresentation : FunctionalPresentation
{
    private const int PolicyTab = 1;
    private const int DataTab = 2;
    private readonly PrivacyViewModel _model;
    private IReadOnlyList<string>? _serviceStateFilters, _serviceStartFilters, _serviceManagementFilters;
    private IReadOnlyList<PrivacyServiceRow>? _services;
    private IReadOnlyList<PrivacyFinding>? _findings;
    private IReadOnlyList<PrivacySettingGroup>? _tracking, _permissions;
    private IReadOnlyList<PrivacyHistoryRow>? _history;
    private IReadOnlyList<PrivacyControlRow>? _personalControls, _deviceControls;
    private bool _deferBatch;
    private bool _dirtyOptions, _dirtyControls, _dirtyProtections, _dirtyHistory, _dirtyServices, _dirtyState, _dirtyMessage, _dirtyError;

    internal PrivacyPresentation(PrivacyViewModel model)
    {
        _model = model;
        model.PropertyChanged += (_, args) => OnModelPropertyChanged(args.PropertyName);
        model.RefreshCommand.PropertyChanged += (_, args) => OnRefreshCommandPropertyChanged(args.PropertyName);
        model.Page.Load.PropertyChanged += (_, args) => OnLoadProgressPropertyChanged(args.PropertyName);
    }

    protected override void OnLanguageChanged()
    {
        _serviceStateFilters = _serviceStartFilters = _serviceManagementFilters = null;
        InvalidateAllCollections();
        base.OnLanguageChanged();
    }

    private void InvalidateAllCollections()
    {
        _services = null;
        _findings = null;
        _tracking = _permissions = null;
        _history = null;
        _personalControls = _deviceControls = null;
    }

    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private string _serviceSearch = "";
    [ObservableProperty] private int _serviceStateFilter;
    [ObservableProperty] private int _serviceStartFilter;
    [ObservableProperty] private int _serviceManagementFilter;
    partial void OnServiceSearchChanged(string value) => RefreshServices();
    partial void OnServiceStateFilterChanged(int value) => RefreshServices();
    partial void OnServiceStartFilterChanged(int value) => RefreshServices();
    partial void OnServiceManagementFilterChanged(int value) => RefreshServices();
    private void RefreshServices() { _services = null; OnPropertyChanged(nameof(Services)); OnPropertyChanged(nameof(NoServices)); }
    public IReadOnlyList<string> ServiceStateFilters => _serviceStateFilters ??= [L("Privacy.Services.Filter.All"), L("Privacy.Services.Filter.Running"), L("Privacy.Services.Filter.Stopped")];
    public IReadOnlyList<string> ServiceStartFilters => _serviceStartFilters ??= [L("Privacy.Services.Filter.AllStart"), L("Privacy.ServiceTarget.Automatic"),
        L("Privacy.ServiceTarget.AutomaticDelayed"), L("Privacy.ServiceTarget.Manual"), L("Privacy.ServiceTarget.Disabled")];
    public IReadOnlyList<string> ServiceManagementFilters => _serviceManagementFilters ??= [L("Privacy.Services.Filter.AllManagement"), L("Privacy.Services.Filter.Manageable"),
        L("Privacy.Services.Filter.ReadOnly"), L("Privacy.Services.Filter.Changed")];
    // Detalhes abertos sobrevivem à releitura que segue cada ação.
    private readonly HashSet<string> _expanded = [];
    private IEnumerable<ServiceReading> VisibleServices => _model.ServicesRead
        .Where(service => !service.Name.Equals("WbioSrvc", StringComparison.OrdinalIgnoreCase));
    public IReadOnlyList<PrivacyServiceRow> Services => _services ??= VisibleServices
        .Where(x => MatchesFilter(x, ServiceStateFilter, ServiceStartFilter, ServiceManagementFilter) && MatchesSearch(x, ServiceSearch))
        .Select(x => new PrivacyServiceRow(x, _model.CanChangeServices && !EffectiveLoading, _model.CanControlServices && !EffectiveLoading, _expanded)).ToArray();
    internal static bool MatchesFilter(ServiceReading x, int state, int start = 0, int management = 0) =>
        state switch { 1 => x.State == ServiceRunState.Running, 2 => x.State == ServiceRunState.Stopped, _ => true } &&
        start switch
        {
            1 => x.StartMode == ServiceStartMode.Automatic, 2 => x.StartMode == ServiceStartMode.AutomaticDelayed,
            3 => x.StartMode == ServiceStartMode.Manual, 4 => x.StartMode == ServiceStartMode.Disabled, _ => true,
        } &&
        management switch
        {
            1 => x.Management == ServiceManagement.Manageable, 2 => x.Management != ServiceManagement.Manageable, 3 => x.Changed, _ => true,
        };
    private static bool MatchesSearch(ServiceReading x, string search) => string.IsNullOrWhiteSpace(search) ||
        x.Name.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) ||
        L($"Privacy.Service.{x.Name}.Name").Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase);

    public bool NoServices => !IsLoading && Services.Count == 0;
    public string ServicesFoundText => Count(x => x.State != ServiceRunState.Unavailable);
    public string ServicesRunningText => Count(x => x.State == ServiceRunState.Running);
    public string ServicesStoppedText => Count(x => x.State == ServiceRunState.Stopped);
    public string ServicesManageableText => Count(x => x.Management == ServiceManagement.Manageable);
    private string Count(Func<ServiceReading, bool> match) => _model.ServicesRead.Count == 0 ? "—" : VisibleServices.Count(match).ToString();

    public IAsyncRelayCommand RefreshCommand => _model.RefreshCommand;
    [RelayCommand]
    private void CancelRefresh() => _model.CancelReads();
    public bool IsRefreshing => _model.RefreshCommand.IsRunning || _model.ReadingServices;
    public bool IsReadingServices => _model.ReadingServices;
    public bool IsLoading => IsRefreshing || _model.IsChanging;
    private bool EffectiveRefreshing => Page.TracksSession ? Page.Load.Running || _model.ReadingServices : IsRefreshing;
    private bool EffectiveLoading => EffectiveRefreshing || _model.IsChanging;
    public string? Error => _model.Error is { } error ? L($"Functional.{error}") : null;
    [ObservableProperty] private string? _servicesOpenError;
    public string? Message => _model.LastChange is { } value ? L($"Functional.PrivacyResult.{value}")
        : _model.LastServiceChange is { } service ? L(PrivacyViewModel.ServiceResultKey(service, _model.LastServiceWasControl)) : null;
    public string ToReviewText => _model.Options.Count == 0 ? "—" : F("Functional.ReadCount", Findings.Count);
    public string ProtectionsText => _model.Protections.Count == 0 ? "—"
        : F("Privacy.ProtectionsOn", _model.Protections.Count(x => x.State == ProtectionState.Enabled), _model.Protections.Count);
    public IReadOnlyList<PrivacyProtectionRow> Protections => _model.Protections.Select(reading => new PrivacyProtectionRow(
        L($"Functional.Protection.{reading.Id}"),
        new(L($"Functional.ProtectionState.{reading.State}"), reading.State switch
        {
            ProtectionState.Enabled => "Success",
            ProtectionState.Disabled => "Warning",
            _ => "Neutral",
        }),
        F("Functional.ProtectionEvidence", reading.Evidence))).ToArray();
    public string ChangesText => _model.HistoryRead ? F("Functional.ReadCount", _model.HistoryRows.Count) : "—";
    public bool HasRead => _model.Options.Count != 0;
    public IReadOnlyList<PrivacyFinding> Findings => _findings ??= _model.Options
        .Where(row => row.CanApply || row.State == PrivacyPolicyState.PendingRecovery)
        .Select(row => new PrivacyFinding(new PrivacySetting(row, _model.IsChanging),
            IsData(row) ? DataTab : PolicyTab) { ControlId = row.Option.Id }).ToArray();
    public IReadOnlyList<PrivacySettingGroup> Tracking => _tracking ??= Groups(isData: false);
    public IReadOnlyList<PrivacySettingGroup> Permissions => _permissions ??= Groups(isData: true);
    public bool IsTrackingEmpty => !HasExpandedControls && !IsLoading && _model.Options.Count == 0;
    public bool IsPermissionsEmpty => IsTrackingEmpty;
    public bool IsHistoryEmpty => _model.HistoryRead && _model.HistoryRows.Count == 0;
    public bool HasHistory => _model.HistoryRows.Count > 0;

    public IReadOnlyList<PrivacyHistoryRow> History
    {
        get
        {
            if (_history is not null) return _history;
            var seen = new HashSet<string>();
            return _history = _model.HistoryRows.Select(row => new PrivacyHistoryRow(row,
                row.Status == Models.HistoryStatus.Success && seen.Add(row.Target) &&
                _model.Options.Any(option => option.CanUndo && option.Option.Id == row.Target))).ToArray();
        }
    }

    private bool IsData(PrivacyReading row) => HasExpandedControls
        ? row.Option.Id == "clipboard-sync" : row.Option.Id is "clipboard-sync" or "writing-personalization";

    private IReadOnlyList<PrivacySettingGroup> Groups(bool isData)
    {
        if (HasExpandedControls) return [];
        var settings = _model.Options.Where(row => IsData(row) == isData)
            .Select(row => new PrivacySetting(row, _model.IsChanging)).ToArray();
        return settings.Length == 0 ? [] : [new(L(isData ? "Functional.PrivacyData" : "Privacy.TabTracking"), settings)];
    }

    private bool CanChange(PrivacySetting? setting) => !IsLoading && setting?.CanChange == true && _model.ConfirmChange is not null;
    private bool CanUndo(PrivacySetting? setting) => !IsLoading && setting?.CanUndo == true && _model.ConfirmChange is not null;
    private bool CanUndoChange(PrivacyHistoryRow? row) => !IsLoading && row?.CanUndo == true && _model.ConfirmChange is not null;
    private bool CanToggle(PrivacySetting? setting) => setting?.IsRestricted == true ? CanUndo(setting) : CanChange(setting);

    [RelayCommand(CanExecute = nameof(CanToggle))]
    private Task ToggleAsync(PrivacySetting setting) => setting.IsRestricted
        ? _model.UndoCommand.ExecuteAsync(setting.Reading.Option.Id)
        : _model.RestrictCommand.ExecuteAsync(setting.Reading.Option.Id);

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private Task UndoAsync(PrivacySetting setting) => _model.UndoCommand.ExecuteAsync(setting.Reading.Option.Id);

    [RelayCommand(CanExecute = nameof(CanUndoChange))]
    private Task UndoChangeAsync(PrivacyHistoryRow row) => _model.UndoCommand.ExecuteAsync(row.Record.Target);

    private bool CanApplyService(PrivacyServiceRow? row) => row is { ShowApply: true, SelectedTarget: not null };
    private bool CanRestoreService(PrivacyServiceRow? row) => row?.ShowRestore == true;

    [RelayCommand(CanExecute = nameof(CanApplyService))]
    private Task ApplyServiceAsync(PrivacyServiceRow row) =>
        _model.ChangeServiceCommand.ExecuteAsync(new ServiceChangeRequest(row.TechnicalName, row.SelectedTarget!.Mode));

    [RelayCommand(CanExecute = nameof(CanRestoreService))]
    private Task RestoreServiceAsync(PrivacyServiceRow row) => _model.RestoreServiceCommand.ExecuteAsync(row.TechnicalName);

    [RelayCommand]
    private Task StartServiceAsync(PrivacyServiceRow row) => Control(row, ServiceControl.Start, row.CanStart);

    [RelayCommand]
    private Task StopServiceAsync(PrivacyServiceRow row) => Control(row, ServiceControl.Stop, row.CanStop);

    [RelayCommand]
    private Task RestartServiceAsync(PrivacyServiceRow row) => Control(row, ServiceControl.Restart, row.CanRestart);

    private Task Control(PrivacyServiceRow row, ServiceControl action, bool allowed) => allowed
        ? _model.ControlServiceCommand.ExecuteAsync(new ServiceControlRequest(row.TechnicalName, action)) : Task.CompletedTask;

    [RelayCommand]
    private void OpenWindowsServices()
    {
        var system = Environment.SystemDirectory;
        var info = new System.Diagnostics.ProcessStartInfo(System.IO.Path.Combine(system, "mmc.exe")) { UseShellExecute = false, WorkingDirectory = system };
        info.ArgumentList.Add(System.IO.Path.Combine(system, "services.msc"));
        var opened = WindowsExternalNavigation.Start(info);
        if (opened) _model.MarkServicesOpened();
        ServicesOpenError = opened ? null : L("Privacy.Services.OpenWindowsFailed");
    }

    [RelayCommand]
    private void OpenFinding(PrivacyFinding finding)
    {
        if (HasExpandedControls && PrivacyControls.Catalog.FirstOrDefault(control => control.Id == finding.ControlId) is { } control)
        {
            var index = Array.IndexOf(finding.TargetTab == DataTab ? DeviceCategories : PersonalCategories, control.Category);
            if (finding.TargetTab == DataTab) DeviceCategory = Math.Max(index, 0);
            else PersonalCategory = Math.Max(index, 0);
        }
        SelectedTab = finding.TargetTab;
    }

    private void OnLoadProgressPropertyChanged(string? propertyName)
    {
        if (propertyName != nameof(SettingsLoadProgress.Running) || !Page.TracksSession) return;
        if (Page.Load.Running)
        {
            _deferBatch = true;
            _dirtyState = true;
            _personalControls = _deviceControls = null;
            _services = null;
        }
        else if (_deferBatch)
        {
            _deferBatch = false;
            _dirtyState = true;
            _personalControls = _deviceControls = null;
            _services = null;
            FlushDeferred();
        }
    }

    private void OnRefreshCommandPropertyChanged(string? propertyName)
    {
        if (propertyName != nameof(IAsyncRelayCommand.IsRunning)) return;
        if (Page.TracksSession)
        {
            if (_model.RefreshCommand.IsRunning)
            {
                _deferBatch = true;
                _dirtyState = true;
                _personalControls = _deviceControls = null;
                _services = null;
                return;
            }
            if (_deferBatch)
            {
                _deferBatch = false;
                _dirtyState = true;
                _personalControls = _deviceControls = null;
                _services = null;
                FlushDeferred();
                return;
            }
            OnPropertyChanged(nameof(IsRefreshing));
            OnPropertyChanged(nameof(IsLoading));
            OnPropertyChanged(nameof(IsTrackingEmpty));
            OnPropertyChanged(nameof(IsPermissionsEmpty));
            OnPropertyChanged(nameof(NoServices));
            if (!_model.RefreshCommand.IsRunning && _services is not null)
            {
                _services = null;
                OnPropertyChanged(nameof(Services));
            }
            NotifyAllCommands();
            return;
        }
        _personalControls = _deviceControls = null;
        _services = null;
        NotifyLoadingStateChanged();
    }

    private void OnModelPropertyChanged(string? propertyName)
    {
        switch (propertyName)
        {
            case null or "":
                InvalidateAllCollections();
                RefreshPresentation();
                return;
            case nameof(PrivacyViewModel.Options):
                _findings = null;
                _tracking = _permissions = null;
                _history = null;
                _personalControls = _deviceControls = null;
                if (_deferBatch) { _dirtyOptions = true; return; }
                NotifyOptionsChanged();
                return;
            case nameof(PrivacyViewModel.ControlReadings):
                _personalControls = _deviceControls = null;
                if (_deferBatch) { _dirtyControls = true; return; }
                NotifyControlsChanged();
                return;
            case nameof(PrivacyViewModel.Protections):
                if (_deferBatch) { _dirtyProtections = true; return; }
                OnPropertyChanged(nameof(ProtectionsText));
                OnPropertyChanged(nameof(Protections));
                return;
            case nameof(PrivacyViewModel.HistoryRows):
            case nameof(PrivacyViewModel.HistoryRead):
                _history = null;
                if (_deferBatch) { _dirtyHistory = true; return; }
                NotifyHistoryChanged();
                return;
            case nameof(PrivacyViewModel.ServicesRead):
                _services = null;
                if (_deferBatch) { _dirtyServices = true; return; }
                NotifyServicesChanged();
                return;
            case nameof(PrivacyViewModel.ReadingServices):
                _services = null;
                _personalControls = _deviceControls = null;
                if (_deferBatch) { _dirtyState = true; _dirtyServices = true; return; }
                NotifyLoadingStateChanged();
                return;
            case nameof(PrivacyViewModel.IsChanging):
                _findings = null;
                _tracking = _permissions = null;
                _services = null;
                _personalControls = _deviceControls = null;
                if (_deferBatch) { _dirtyState = true; _dirtyOptions = true; return; }
                NotifyLoadingStateChanged();
                NotifyOptionsChanged();
                return;
            case nameof(PrivacyViewModel.Error):
                if (_deferBatch) { _dirtyError = true; return; }
                OnPropertyChanged(nameof(Error));
                return;
            case nameof(PrivacyViewModel.LastChange):
            case nameof(PrivacyViewModel.LastServiceChange):
            case nameof(PrivacyViewModel.LastServiceWasControl):
                if (_deferBatch) { _dirtyMessage = true; return; }
                OnPropertyChanged(nameof(Message));
                return;
            default:
                InvalidateAllCollections();
                RefreshPresentation();
                return;
        }
    }

    private void FlushDeferred()
    {
        var options = _dirtyOptions;
        var controls = _dirtyControls;
        var protections = _dirtyProtections;
        var history = _dirtyHistory;
        var services = _dirtyServices;
        var state = _dirtyState;
        var message = _dirtyMessage;
        var error = _dirtyError;
        _dirtyOptions = _dirtyControls = _dirtyProtections = _dirtyHistory = _dirtyServices = _dirtyState = _dirtyMessage = _dirtyError = false;

        if (error) OnPropertyChanged(nameof(Error));
        if (message) OnPropertyChanged(nameof(Message));
        if (protections)
        {
            OnPropertyChanged(nameof(ProtectionsText));
            OnPropertyChanged(nameof(Protections));
        }
        if (state)
        {
            OnPropertyChanged(nameof(IsRefreshing));
            OnPropertyChanged(nameof(IsReadingServices));
            OnPropertyChanged(nameof(IsLoading));
            OnPropertyChanged(nameof(IsTrackingEmpty));
            OnPropertyChanged(nameof(IsPermissionsEmpty));
            OnPropertyChanged(nameof(NoServices));
        }
        if (options)
        {
            OnPropertyChanged(nameof(HasRead));
            OnPropertyChanged(nameof(ToReviewText));
            OnPropertyChanged(nameof(Findings));
            if (!HasExpandedControls)
            {
                OnPropertyChanged(nameof(Tracking));
                OnPropertyChanged(nameof(Permissions));
            }
            if (!state)
            {
                OnPropertyChanged(nameof(IsTrackingEmpty));
                OnPropertyChanged(nameof(IsPermissionsEmpty));
            }
        }
        if (history || options)
        {
            OnPropertyChanged(nameof(ChangesText));
            OnPropertyChanged(nameof(IsHistoryEmpty));
            OnPropertyChanged(nameof(HasHistory));
            OnPropertyChanged(nameof(History));
        }
        if (controls || options || state) NotifyActiveControlCollections();
        if (services || state)
        {
            OnPropertyChanged(nameof(Services));
            if (!state) OnPropertyChanged(nameof(NoServices));
            OnPropertyChanged(nameof(ServicesFoundText));
            OnPropertyChanged(nameof(ServicesRunningText));
            OnPropertyChanged(nameof(ServicesStoppedText));
            OnPropertyChanged(nameof(ServicesManageableText));
        }
        NotifyAllCommands();
    }

    private void NotifyLoadingStateChanged()
    {
        OnPropertyChanged(nameof(IsRefreshing));
        OnPropertyChanged(nameof(IsReadingServices));
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsTrackingEmpty));
        OnPropertyChanged(nameof(IsPermissionsEmpty));
        OnPropertyChanged(nameof(NoServices));
        OnPropertyChanged(nameof(Services));
        NotifyActiveControlCollections();
        NotifyAllCommands();
    }

    private void NotifyOptionsChanged()
    {
        OnPropertyChanged(nameof(HasRead));
        OnPropertyChanged(nameof(ToReviewText));
        OnPropertyChanged(nameof(Findings));
        if (!HasExpandedControls)
        {
            OnPropertyChanged(nameof(Tracking));
            OnPropertyChanged(nameof(Permissions));
        }
        OnPropertyChanged(nameof(IsTrackingEmpty));
        OnPropertyChanged(nameof(IsPermissionsEmpty));
        OnPropertyChanged(nameof(History));
        NotifyActiveControlCollections();
        NotifyAllCommands();
    }

    private void NotifyControlsChanged()
    {
        NotifyActiveControlCollections();
        NotifyControlCommands();
    }

    private void NotifyActiveControlCollections()
    {
        OnPropertyChanged(nameof(ControlReadTime));
        if (SelectedTab == PolicyTab) OnPropertyChanged(nameof(PersonalControls));
        else if (SelectedTab == DataTab) OnPropertyChanged(nameof(DeviceControls));
    }

    private void NotifyHistoryChanged()
    {
        OnPropertyChanged(nameof(ChangesText));
        OnPropertyChanged(nameof(IsHistoryEmpty));
        OnPropertyChanged(nameof(HasHistory));
        OnPropertyChanged(nameof(History));
        UndoChangeCommand.NotifyCanExecuteChanged();
    }

    private void NotifyServicesChanged()
    {
        OnPropertyChanged(nameof(Services));
        OnPropertyChanged(nameof(NoServices));
        OnPropertyChanged(nameof(ServicesFoundText));
        OnPropertyChanged(nameof(ServicesRunningText));
        OnPropertyChanged(nameof(ServicesStoppedText));
        OnPropertyChanged(nameof(ServicesManageableText));
        ApplyServiceCommand.NotifyCanExecuteChanged();
        RestoreServiceCommand.NotifyCanExecuteChanged();
    }

    private void NotifyAllCommands()
    {
        ToggleCommand.NotifyCanExecuteChanged();
        UndoCommand.NotifyCanExecuteChanged();
        UndoChangeCommand.NotifyCanExecuteChanged();
        ApplyServiceCommand.NotifyCanExecuteChanged();
        RestoreServiceCommand.NotifyCanExecuteChanged();
        NotifyControlCommands();
    }

    private void RefreshPresentation()
    {
        OnPropertyChanged(string.Empty);
        NotifyAllCommands();
    }
}

public sealed record PrivacySettingGroup(string Name, IReadOnlyList<PrivacySetting> Settings)
{
    public override string ToString() => Name;
}

public sealed record PrivacySetting(PrivacyReading Reading, bool IsChanging)
{
    public string Name => L($"Functional.PrivacyName.{Reading.Option.Id}");
    public string Description => L($"Functional.PrivacyDescription.{Reading.Option.Id}");
    public string Consequence => L($"Functional.PrivacyEffect.{Reading.Option.Id}");
    public string Observed => Reading.State == PrivacyPolicyState.Unavailable ? L("Privacy.Observed.Unknown")
        : Reading.PolicyValue == WindowsPrivacyPlatform.RestrictedValue(Reading.Option) ? L("Privacy.Observed.PolicyRestricted")
        : Reading.PolicyValue is not null ? L("Privacy.Observed.PolicyOther")
        : Reading.Origin == PrivacyOrigin.Mdm ? L("Privacy.Observed.Mdm")
        : L("Privacy.Observed.NotConfigured");
    // This describes the policy restriction, never the effective Windows feature state.
    public string RestrictionSummary => L(Reading.State is PrivacyPolicyState.Unavailable or PrivacyPolicyState.PendingRecovery || Reading.Origin == PrivacyOrigin.Mdm
        ? "Privacy.Summary.Unknown"
        : Reading.PolicyValue == WindowsPrivacyPlatform.RestrictedValue(Reading.Option)
            ? "Privacy.Summary.Applied" : "Privacy.Summary.NotApplied");
    public string PolicyValueText => F("Privacy.TechnicalValue", Reading.PolicyValue?.ToString() ?? "\u2014");
    public string? ShortReason => IsChanging || CanChange || CanUndo ? null
        : Reading.Access switch
        {
            OperationAccess.RequiresElevation => L("Privacy.Summary.Admin"),
            OperationAccess.PolicyManaged when Reading.Origin == PrivacyOrigin.Mdm || Reading.Authority == ManagementAuthority.Organization => L("Privacy.Summary.Managed"),
            _ => L("Privacy.Summary.Blocked"),
        };
    public string Origin => L(Reading.State == PrivacyPolicyState.Unavailable ? "Privacy.Origin.Unknown" : $"Privacy.Origin.{Reading.Origin}");
    public string Preference => L($"Privacy.Preference.{Reading.Preference}");
    public string Authority => L($"Privacy.Management.{Reading.Authority}");
    public string PolicyLabel => L("Privacy.PolicyLabel");
    public string Evidence => L(Reading.State == PrivacyPolicyState.Unavailable ? "Privacy.Evidence.Unavailable" : Reading.Option.DeviceScope ? "Privacy.Evidence.Device" : "Privacy.Evidence.User");
    public string Scope => L(Reading.Option.DeviceScope ? "Privacy.ScopeDevice" : "Privacy.ScopeUser");
    public bool CanChange => Reading.CanApply;
    public bool CanUndo => Reading.CanUndo;
    public bool ShowSwitch => CanChange || CanUndo && Reading.State == PrivacyPolicyState.Restricted;
    public bool ShowUndo => CanUndo && !ShowSwitch;
    public bool IsRestricted => Reading.State == PrivacyPolicyState.Restricted;
    public string SwitchLabel => L($"Privacy.Switch.{Reading.Option.Id}");
    public FeatureStatus State => new(L($"Functional.PrivacyState.{Reading.State}"), Reading.State switch
    {
        PrivacyPolicyState.Restricted => "Success",
        PrivacyPolicyState.Unconfigured => "Neutral",
        PrivacyPolicyState.PendingRecovery => "Warning",
        _ => "Locked",
    });
    public string? UnavailableReason => IsChanging || CanChange || CanUndo ? null
        : Reading.Origin == PrivacyOrigin.Mdm ? L("Privacy.Blocked.Mdm")
        : Reading.State == PrivacyPolicyState.PendingRecovery ? L("Privacy16.RecoveryRequired")
        : Reading.State is PrivacyPolicyState.Restricted or PrivacyPolicyState.ConfiguredExternally ? L("Functional.PrivacyManaged")
        : Reading.Access switch
        {
            OperationAccess.RequiresElevation => L("Functional.PrivacyNeedsElevation"),
            OperationAccess.PolicyManaged => L(Reading.Origin == PrivacyOrigin.Mdm ? "Privacy.Blocked.Mdm"
                : Reading.Authority == ManagementAuthority.Organization ? "Privacy.Blocked.Organization" : "Privacy.AuthorityUnknown"),
            OperationAccess.NotHomologated => L("Privacy.WritesNotValidated"),
            OperationAccess.WrongUser => L("Privacy.WrongUser"),
            _ => L("Functional.PrivacyUnavailable"),
        };
}

public sealed record PrivacyFinding(string Title, string Description, FeatureStatus Severity, int TargetTab)
{
    internal string? ControlId { get; init; }
    public override string ToString() => Localization.PresentationText.Translate(Title, Localization.LocalizationService.Current.Culture);

    public PrivacyFinding(PrivacySetting setting, int tab) : this(setting.Name, setting.Description, setting.State, tab) { }
    public string ActionLabel => L("Functional.Review");
}

public sealed record PrivacyProtectionRow(string Name, FeatureStatus State, string Evidence)
{
    public override string ToString() => $"{Name}: {State.Text}";
}

public sealed record PrivacyHistoryRow(HistoryRecord Record, bool CanUndo)
{
    public override string ToString() => Setting;

    public string WhenText => Date(Record.Timestamp);
    // Tweak records carry WinCore's own labels; privacy records carry option ids or service names.
    public string Setting => Record.Type == HistoryType.Tweak ? $"{Translate(Record.Target)} · {Translate(Record.Details)}"
        : Record.Target.StartsWith(PrivacyViewModel.ServiceHistoryPrefix, StringComparison.Ordinal)
            ? L($"Privacy.Service.{Record.Target[PrivacyViewModel.ServiceHistoryPrefix.Length..]}.Name")
            : L($"Functional.PrivacyName.{Record.Target}");
    public string From => Translate(Record.VersionFrom);
    public string To => Translate(Record.VersionTo);
    public FeatureStatus Result => new(Translate(Record.Message), HistoryStatus(Record).Tone);
    private static string Translate(string value) => TextOrDash(PresentationText.Translate(value, LocalizationService.Current.Culture));
}

public sealed class PrivacyServiceRow
{
    private readonly HashSet<string> _expanded;

    /// <param name="canControl">Iniciar/parar; quando omitido segue <paramref name="canChange"/>.</param>
    internal PrivacyServiceRow(ServiceReading reading, bool canChange, bool? canControl = null, HashSet<string>? expanded = null)
    {
        Reading = reading;
        _expanded = expanded ?? [];
        // Com backup pendente só a restauração é oferecida, para não empilhar alterações.
        Targets = canChange && reading.Management == ServiceManagement.Manageable && !reading.Changed
            ? reading.Targets.Select(mode => new ServiceTargetOption(mode)).ToArray()
            : [];
        SelectedTarget = Targets.FirstOrDefault();
        ShowRestore = canChange && reading.CanRestore;
        var controls = canControl ?? canChange ? reading.Controls : [];
        CanStart = controls.Contains(ServiceControl.Start);
        CanStop = controls.Contains(ServiceControl.Stop);
        CanRestart = controls.Contains(ServiceControl.Restart);
    }

    public bool IsExpanded
    {
        get => _expanded.Contains(Reading.Name);
        set { if (value) _expanded.Add(Reading.Name); else _expanded.Remove(Reading.Name); }
    }

    public bool CanStart { get; }
    public bool CanStop { get; }
    public bool CanRestart { get; }

    /// <summary>Por que algum tipo de inicialização não é oferecido a um serviço gerenciável.</summary>
    public string? Limit => Reading.Management != ServiceManagement.Manageable ? null
        : Reading.InUse != false ? L("Privacy.Services.LimitPrinters")
        : Reading.HasDependents != false ? L("Privacy.Services.LimitDependents")
        : PrivacyServiceInventory.Policies.Any(policy => policy.Name == Reading.Name && policy.Targets.Length < 4) ? L("Privacy.Services.LimitPolicy")
        : null;

    public FeatureStatus Protection => Reading.Management == ServiceManagement.Manageable && Limit is not null
        ? new(L("Privacy.Services.Protection.Limited"), "Neutral")
        : Management;

    public ServiceReading Reading { get; }
    public string Name => L($"Privacy.Service.{Reading.Name}.Name");
    public string TechnicalName => Reading.Name;
    public string Description => L($"Privacy.Service.{Reading.Name}.Description");
    public string Summary => L($"Privacy.Service.{Reading.Name}.Summary");
    public string Enabled => L($"Privacy.Service.{Reading.Name}.Enabled");
    public string Disabled => L($"Privacy.Service.{Reading.Name}.Disabled");
    public string Guidance => L($"Privacy.Service.{Reading.Name}.Guidance");
    // A disabled start type leaves a running service alone, and one service is not all of the telemetry.
    public string? StateNote
    {
        get
        {
            string?[] notes =
            [
                Reading is { State: ServiceRunState.Running, StartMode: ServiceStartMode.Disabled } ? L("WindowsSettings.Services.DisabledButRunning") : null,
                Reading.Name == "DiagTrack" ? L("WindowsSettings.Services.TelemetryScope") : null,
            ];
            var text = string.Join(" ", notes.Where(note => note is not null));
            return text.Length > 0 ? text : null;
        }
    }
    public string State => L($"Privacy.ServiceState.{Reading.State}");
    public string Start => L($"Privacy.ServiceStart.{Reading.StartMode}");
    public string StateShort => L($"Privacy.ServiceRun.{Reading.State}");
    public string StartShort => L($"Privacy.ServiceTarget.{Reading.StartMode}");
    public FeatureStatus Management => new(L($"Privacy.ServiceManagement.{Reading.Management}"), Reading.Management switch
    {
        ServiceManagement.Manageable => "Success",
        ServiceManagement.RequiresAdministrator => "Warning",
        ServiceManagement.Unavailable => "Neutral",
        _ => "Locked",
    });
    public bool IsManageableService => PrivacyServiceInventory.Manageable.Contains(Reading.Name);
    public string? Effect => IsManageableService ? L($"Privacy.Service.{Reading.Name}.Effect") : null;
    public string? ReadOnlyReason => Reading.Management == ServiceManagement.Manageable ? null
        : IsManageableService ? L($"Privacy.ServiceReason.{Reading.Management}")
        : L($"Privacy.Service.{Reading.Name}.ReadOnlyReason");
    public string? ChangedNote => Reading.Changed ? L(Reading.CanRestore ? "Privacy.Services.ChangedByWinCore" : "Privacy.Services.ChangedBlocked") : null;
    public IReadOnlyList<ServiceTargetOption> Targets { get; }
    public ServiceTargetOption? SelectedTarget { get; set; }
    public bool ShowApply => Targets.Count > 0;
    public bool ShowRestore { get; }
}

public sealed record ServiceTargetOption(ServiceStartMode Mode)
{
    public string Label => L($"Privacy.ServiceTarget.{Mode}");
    public override string ToString() => Label;
}
