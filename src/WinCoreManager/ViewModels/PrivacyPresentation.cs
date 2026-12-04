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

    internal PrivacyPresentation(PrivacyViewModel model)
    {
        _model = model;
        model.PropertyChanged += (_, _) => RefreshPresentation();
        model.RefreshCommand.PropertyChanged += (_, _) => RefreshPresentation();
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
    private void RefreshServices() { OnPropertyChanged(nameof(Services)); OnPropertyChanged(nameof(NoServices)); }
    public IReadOnlyList<string> ServiceStateFilters => [L("Privacy.Services.Filter.All"), L("Privacy.Services.Filter.Running"), L("Privacy.Services.Filter.Stopped")];
    public IReadOnlyList<string> ServiceStartFilters => [L("Privacy.Services.Filter.AllStart"), L("Privacy.ServiceTarget.Automatic"),
        L("Privacy.ServiceTarget.AutomaticDelayed"), L("Privacy.ServiceTarget.Manual"), L("Privacy.ServiceTarget.Disabled")];
    public IReadOnlyList<string> ServiceManagementFilters => [L("Privacy.Services.Filter.AllManagement"), L("Privacy.Services.Filter.Manageable"),
        L("Privacy.Services.Filter.ReadOnly"), L("Privacy.Services.Filter.Changed")];
    // Detalhes abertos sobrevivem à releitura que segue cada ação.
    private readonly HashSet<string> _expanded = [];
    private IEnumerable<ServiceReading> VisibleServices => _model.ServicesRead
        .Where(service => !service.Name.Equals("WbioSrvc", StringComparison.OrdinalIgnoreCase));
    public IReadOnlyList<PrivacyServiceRow> Services => VisibleServices
        .Where(x => MatchesFilter(x, ServiceStateFilter, ServiceStartFilter, ServiceManagementFilter) && MatchesSearch(x, ServiceSearch))
        .Select(x => new PrivacyServiceRow(x, _model.CanChangeServices && !IsLoading, _model.CanControlServices && !IsLoading, _expanded)).ToArray();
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
    public ICommand CancelRefreshCommand => _model.RefreshCancelCommand;
    public bool IsRefreshing => _model.RefreshCommand.IsRunning;
    public bool IsLoading => IsRefreshing || _model.IsChanging;
    public string? Error => _model.Error is { } error ? L($"Functional.{error}") : null;
    [ObservableProperty] private string? _servicesOpenError;
    public string? Message => _model.LastChange is { } value ? L($"Functional.PrivacyResult.{value}")
        : _model.LastServiceChange is { } service ? L(PrivacyViewModel.ServiceResultKey(service, _model.LastServiceWasControl)) : null;
    public string ToReviewText => _model.Options.Count == 0 ? "—" : F("Functional.ReadCount", Findings.Count);
    public string ProtectionsText => _model.Protections.Count == 0 ? "—"
        : F("Privacy.ProtectionsOn", _model.Protections.Count(x => x.State == ProtectionState.Enabled), _model.Protections.Count);
    public string ChangesText => _model.HistoryRead ? F("Functional.ReadCount", _model.HistoryRows.Count) : "—";
    public bool HasRead => _model.Options.Count != 0;
    public IReadOnlyList<PrivacyFinding> Findings => _model.Options
        .Where(row => row.CanApply || row.State == PrivacyPolicyState.PendingRecovery)
        .Select(row => new PrivacyFinding(new PrivacySetting(row, _model.IsChanging), IsData(row) ? DataTab : PolicyTab)).ToArray();
    public IReadOnlyList<PrivacySettingGroup> Tracking => Groups(isData: false);
    public IReadOnlyList<PrivacySettingGroup> Permissions => Groups(isData: true);
    public bool IsTrackingEmpty => !IsLoading && _model.Options.Count == 0;
    public bool IsPermissionsEmpty => IsTrackingEmpty;
    public bool IsHistoryEmpty => _model.HistoryRead && _model.HistoryRows.Count == 0;
    public bool HasHistory => _model.HistoryRows.Count > 0;

    public IReadOnlyList<PrivacyHistoryRow> History
    {
        get
        {
            var seen = new HashSet<string>();
            return _model.HistoryRows.Select(row => new PrivacyHistoryRow(row,
                row.Status == Models.HistoryStatus.Success && seen.Add(row.Target) &&
                _model.Options.Any(option => option.CanUndo && option.Option.Id == row.Target))).ToArray();
        }
    }

    private static bool IsData(PrivacyReading row) => row.Option.Id is "clipboard-sync" or "writing-personalization";

    private IReadOnlyList<PrivacySettingGroup> Groups(bool isData)
    {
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
        ServicesOpenError = WindowsExternalNavigation.Start(info) ? null : L("Privacy.Services.OpenWindowsFailed");
    }

    [RelayCommand]
    private void OpenFinding(PrivacyFinding finding) => SelectedTab = finding.TargetTab;

    private void RefreshPresentation()
    {
        OnPropertyChanged(string.Empty);
        ToggleCommand.NotifyCanExecuteChanged();
        UndoCommand.NotifyCanExecuteChanged();
        UndoChangeCommand.NotifyCanExecuteChanged();
        ApplyServiceCommand.NotifyCanExecuteChanged();
        RestoreServiceCommand.NotifyCanExecuteChanged();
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
    public override string ToString() => Localization.PresentationText.Translate(Title, Localization.LocalizationService.Current.Culture);

    public PrivacyFinding(PrivacySetting setting, int tab) : this(setting.Name, setting.Description, setting.State, tab) { }
    public string ActionLabel => L("Functional.Review");
}

public sealed record PrivacyHistoryRow(HistoryRecord Record, bool CanUndo)
{
    public override string ToString() => Setting;

    public string WhenText => Date(Record.Timestamp);
    public string Setting => Record.Target.StartsWith(PrivacyViewModel.ServiceHistoryPrefix, StringComparison.Ordinal)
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
