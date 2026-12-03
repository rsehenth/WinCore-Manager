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
    [ObservableProperty] private int _serviceFilter;
    partial void OnServiceFilterChanged(int value) { OnPropertyChanged(nameof(Services)); OnPropertyChanged(nameof(NoServices)); }
    public IReadOnlyList<string> ServiceFilters => [L("Privacy.Services.Filter.All"), L("Privacy.Services.Filter.Running"), L("Privacy.Services.Filter.Stopped"), L("Privacy.Services.Filter.Disabled"), L("Privacy.Services.Filter.Changed")];
    public IReadOnlyList<PrivacyServiceRow> Services => _model.ServicesRead.Where(x => MatchesFilter(x, ServiceFilter)).Select(x => new PrivacyServiceRow(x)).ToArray();
    internal static bool MatchesFilter(ServiceReading x, int filter) => filter switch
    { 1 => x.State == ServiceRunState.Running, 2 => x.State == ServiceRunState.Stopped, 3 => x.StartMode == ServiceStartMode.Disabled, 4 => false, _ => true };

    public bool NoServices => !IsLoading && Services.Count == 0;

    public IAsyncRelayCommand RefreshCommand => _model.RefreshCommand;
    public ICommand CancelRefreshCommand => _model.RefreshCancelCommand;
    public bool IsRefreshing => _model.RefreshCommand.IsRunning;
    public bool IsLoading => IsRefreshing || _model.IsChanging;
    public string? Error => _model.Error is { } error ? L($"Functional.{error}") : null;
    public string? Message => _model.LastChange is { } value ? L($"Functional.PrivacyResult.{value}") : null;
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

    [RelayCommand]
    private void OpenFinding(PrivacyFinding finding) => SelectedTab = finding.TargetTab;

    private void RefreshPresentation()
    {
        OnPropertyChanged(string.Empty);
        ToggleCommand.NotifyCanExecuteChanged();
        UndoCommand.NotifyCanExecuteChanged();
        UndoChangeCommand.NotifyCanExecuteChanged();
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
    public string Observed => L("Privacy.Observed.Unknown");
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
            OperationAccess.PolicyManaged => L("Privacy.AuthorityUnknown"),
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
    public string Setting => L($"Functional.PrivacyName.{Record.Target}");
    public string From => Translate(Record.VersionFrom);
    public string To => Translate(Record.VersionTo);
    public FeatureStatus Result => new(Translate(Record.Message), HistoryStatus(Record).Tone);
    private static string Translate(string value) => TextOrDash(PresentationText.Translate(value, LocalizationService.Current.Culture));
}

public sealed record PrivacyServiceRow(ServiceReading Reading)
{
    public string Name => L($"Privacy.Service.{Reading.Name}.Name");
    public string TechnicalName => Reading.Name;
    public string Description => L($"Privacy.Service.{Reading.Name}.Description");
    public string State => L($"Privacy.ServiceState.{Reading.State}");
    public string Start => L($"Privacy.ServiceStart.{Reading.StartMode}");
    public string ReadOnlyReason => L($"Privacy.Service.{Reading.Name}.ReadOnlyReason");
}
