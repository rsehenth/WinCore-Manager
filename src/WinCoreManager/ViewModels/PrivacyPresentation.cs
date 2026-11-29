using System.Windows.Input;
using System.Diagnostics;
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
    private const int SecurityTab = 3;
    private readonly PrivacyViewModel _model;
    private string? _navigationError;

    internal PrivacyPresentation(PrivacyViewModel model)
    {
        _model = model;
        model.PropertyChanged += (_, _) => RefreshPresentation();
        model.RefreshCommand.PropertyChanged += (_, _) => RefreshPresentation();
    }

    [ObservableProperty] private int _selectedTab;

    public IAsyncRelayCommand RefreshCommand => _model.RefreshCommand;
    public ICommand CancelRefreshCommand => _model.RefreshCancelCommand;
    public bool IsRefreshing => _model.RefreshCommand.IsRunning;
    public bool IsLoading => IsRefreshing || _model.IsChanging;
    public string? Error => _model.Error is { } error ? L($"Functional.{error}") : _navigationError is { } nav ? L(nav) : null;
    public string? Message => _model.LastChange is { } value ? L($"Functional.PrivacyResult.{value}") : null;
    public string ToReviewText => _model.Options.Count == 0 ? "—" : F("Functional.ReadCount", Findings.Count);
    public string ProtectionsText => _model.Protections.Count == 0 ? "—"
        : F("Privacy.ProtectionsOn", _model.Protections.Count(x => x.State == ProtectionState.Enabled), _model.Protections.Count);
    public string ChangesText => _model.HistoryRead ? F("Functional.ReadCount", _model.HistoryRows.Count) : "—";
    public bool HasRead => _model.Options.Count != 0 && _model.Protections.Count != 0;
    public IReadOnlyList<PrivacyFinding> Findings => _model.Options
        .Where(row => row.CanApply || row.State == PrivacyPolicyState.PendingRecovery)
        .Select(row => new PrivacyFinding(new PrivacySetting(row, _model.IsChanging), IsData(row) ? DataTab : PolicyTab))
        .Concat(_model.Protections.Where(row => row.State == ProtectionState.Disabled)
            .Select(row => new PrivacyFinding(new PrivacyProtection(row), SecurityTab))).ToArray();
    public IReadOnlyList<PrivacySettingGroup> Tracking => Groups(isData: false);
    public IReadOnlyList<PrivacySettingGroup> Permissions => Groups(isData: true);
    public bool IsTrackingEmpty => !IsLoading && _model.Options.Count == 0;
    public bool IsPermissionsEmpty => IsTrackingEmpty;
    public IReadOnlyList<PrivacyProtection> Security => _model.Protections.Select(row => new PrivacyProtection(row)).ToArray();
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

    [RelayCommand(CanExecute = nameof(CanChange))]
    private Task ChangeAsync(PrivacySetting setting) => _model.RestrictCommand.ExecuteAsync(setting.Reading.Option.Id);

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private Task UndoAsync(PrivacySetting setting) => _model.UndoCommand.ExecuteAsync(setting.Reading.Option.Id);

    [RelayCommand(CanExecute = nameof(CanUndoChange))]
    private Task UndoChangeAsync(PrivacyHistoryRow row) => _model.UndoCommand.ExecuteAsync(row.Record.Target);

    [RelayCommand]
    private void OpenFinding(PrivacyFinding finding) => SelectedTab = finding.TargetTab;

    [RelayCommand]
    private void OpenOfficial(PrivacyProtection protection)
    {
        var link = protection.Link;
        _navigationError = link.Length > 0 && WindowsExternalNavigation.Start(new ProcessStartInfo(link) { UseShellExecute = true })
            ? null : "Functional.OfficialLinkFailed";
        OnPropertyChanged(nameof(Error));
    }

    private void RefreshPresentation()
    {
        OnPropertyChanged(string.Empty);
        ChangeCommand.NotifyCanExecuteChanged();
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
    public bool RequiresAdmin => true; // Every option is a policy value, writable only by administrators.
    public bool CanChange => Reading.CanApply;
    public bool CanUndo => Reading.CanUndo;
    public string ChangeLabel => L("Functional.ApplyPrivacy");
    public FeatureStatus State => new(L($"Functional.PrivacyState.{Reading.State}"), Reading.State switch
    {
        PrivacyPolicyState.Restricted => "Success",
        PrivacyPolicyState.Unconfigured => "Neutral",
        PrivacyPolicyState.PendingRecovery => "Warning",
        _ => "Locked",
    });
    public string? UnavailableReason => IsChanging || CanChange || CanUndo ? null
        : Reading.State is PrivacyPolicyState.Restricted or PrivacyPolicyState.ConfiguredExternally ? L("Functional.PrivacyManaged")
        : RequiresAdmin && !Environment.IsPrivilegedProcess ? L("Functional.PrivacyNeedsElevation")
        : L("Functional.PrivacyUnavailable");
}

public sealed record PrivacyProtection(ProtectionReading Reading)
{
    public string Name => L($"Functional.Protection.{Reading.Id}");
    public string Description => F("Functional.ProtectionEvidence", Reading.Evidence);
    public string Guidance => L("Functional.ProtectionScope");
    public string LinkLabel => L("Functional.OpenWindows");
    public string Link => Reading.Id switch
    {
        "defender" => "windowsdefender://threatsettings/",
        "firewall-domain" or "firewall-private" or "firewall-public" => "windowsdefender://network/",
        "smartscreen" => "windowsdefender://appbrowser/",
        "uac" => "ms-settings:windowsdefender",
        "memory-integrity" => "windowsdefender://devicesecurity/",
        _ => "",
    };
    public FeatureStatus State => new(L($"Functional.ProtectionState.{Reading.State}"), Reading.State switch
    {
        ProtectionState.Enabled => "Success",
        ProtectionState.Disabled => "Warning",
        _ => "Neutral",
    });
}

public sealed record PrivacyFinding(string Title, string Description, FeatureStatus Severity, int TargetTab)
{
    public override string ToString() => Localization.PresentationText.Translate(Title, Localization.LocalizationService.Current.Culture);

    public PrivacyFinding(PrivacySetting setting, int tab) : this(setting.Name, setting.Description, setting.State, tab) { }
    public PrivacyFinding(PrivacyProtection item, int tab) : this(item.Name, item.Description, item.State, tab) { }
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
