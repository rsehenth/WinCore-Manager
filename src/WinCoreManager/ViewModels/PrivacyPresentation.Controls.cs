using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using static WinCoreManager.ViewModels.FunctionalPresentation;

namespace WinCoreManager.ViewModels;

public sealed partial class PrivacyPresentation
{
    private static readonly PrivacyCategory[] PersonalCategories =
        [PrivacyCategory.Diagnostics, PrivacyCategory.Personalization, PrivacyCategory.SearchAndHistory];
    private static readonly PrivacyCategory[] DeviceCategories =
        [PrivacyCategory.AppPermissions, PrivacyCategory.Clipboard, PrivacyCategory.Recall, PrivacyCategory.Network];

    public bool HasExpandedControls => _model.HasExpandedControls;
    public SettingsPageState Page => _model.Page;
    public string PersonalTabLabel => L(HasExpandedControls ? "Privacy16.PersonalTab" : "Privacy.TabTracking");
    public string DeviceTabLabel => L(HasExpandedControls ? "Privacy16.DeviceTab" : "Functional.PrivacyData");
    public IReadOnlyList<PrivacyControlRow> PersonalControls => _personalControls ??= Rows(PersonalCategories, PersonalCategory, PolicyTab);
    public IReadOnlyList<PrivacyControlRow> DeviceControls => _deviceControls ??= Rows(DeviceCategories, DeviceCategory, DataTab);
    public string? ControlReadTime => SelectedTab is PolicyTab or DataTab && _model.ControlReadAt is { } read
        ? F("Privacy16.ReadAt", read.ToString("T", LocalizationService.Current.Culture)) : null;
    public Func<Task>? RequestAdministratorRestart { private get; set; }

    [ObservableProperty] private int _personalCategory;
    [ObservableProperty] private int _deviceCategory;
    [ObservableProperty] private string? _controlOpenError;
    [ObservableProperty] private string _controlSearch = "";
    public bool IsSearchingControls => !string.IsNullOrWhiteSpace(ControlSearch);
    public bool NoControlMatches => IsSearchingControls && (SelectedTab == PolicyTab ? PersonalControls : DeviceControls).Count == 0;

    // A search looks through every category at once, so the category picker steps aside while it is used.
    partial void OnControlSearchChanged(string value)
    {
        _personalControls = _deviceControls = null;
        ChangeCategory(SelectedTab == DataTab ? nameof(DeviceControls) : nameof(PersonalControls));
        OnPropertyChanged(nameof(IsSearchingControls));
        OnPropertyChanged(nameof(NoControlMatches));
    }

    partial void OnPersonalCategoryChanged(int value)
    {
        _personalControls = null;
        ChangeCategory(nameof(PersonalControls));
    }
    partial void OnDeviceCategoryChanged(int value)
    {
        _deviceControls = null;
        ChangeCategory(nameof(DeviceControls));
    }
    partial void OnSelectedTabChanged(int oldValue, int newValue)
    {
        RefreshDetailCommand.Cancel();
        ControlOpenError = null;
        if (oldValue == PolicyTab || newValue == PolicyTab)
        {
            _personalControls = null;
            OnPropertyChanged(nameof(PersonalControls));
        }
        if (oldValue == DataTab || newValue == DataTab)
        {
            _deviceControls = null;
            OnPropertyChanged(nameof(DeviceControls));
        }
        if (oldValue is PolicyTab or DataTab || newValue is PolicyTab or DataTab)
            OnPropertyChanged(nameof(ControlReadTime));
        if (oldValue == 3) _model.LeaveServicesTab();
        if (newValue == 3) _model.OpenServicesTab();
    }

    private void ChangeCategory(string property)
    {
        RefreshDetailCommand.Cancel();
        ControlOpenError = null;
        OnPropertyChanged(property);
    }

    private IReadOnlyList<PrivacyControlRow> Rows(PrivacyCategory[] categories, int index, int tab)
    {
        if (!HasExpandedControls || SelectedTab != tab) return [];
        if (IsSearchingControls)
            return PrivacyControls.Catalog.Select(CreateRow)
                .Where(row => TextMatches(row.Name, ControlSearch) || TextMatches(row.Description, ControlSearch)).ToArray();
        if (index < 0 || index >= categories.Length) return [];
        return PrivacyControls.Catalog.Where(control => control.Category == categories[index])
            .OrderByDescending(control => control.Id == "windows-tips").Select(CreateRow).ToArray();
    }

    private PrivacyControlRow CreateRow(PrivacyControl control)
    {
        var environment = _model.PrivacyEnvironment;
        var refreshing = EffectiveRefreshing;
        var loading = EffectiveLoading;
        var observation = _model.ControlReadings.FirstOrDefault(row => row.Control == control) ??
            new(control, refreshing ? PrivacySignal.Unknown : PrivacySignal.Unavailable, CanOpen: false);
        var policy = _model.Options.FirstOrDefault(row => row.Option.Id == control.Id);
        var setting = policy is null ? null : new PrivacySetting(policy, loading);
        return new PrivacyControlRow(observation, setting, environment?.Build ?? 0, this, environment is null && refreshing,
            environment?.AdministrativePoliciesSupported == true);
    }

    [RelayCommand]
    private void OpenNative(PrivacyNativeAction action)
    {
        ControlOpenError = _model.OpenControl(action.Control, action.Destination) ? null : L("Privacy16.OpenFailed");
    }

    private bool CanRefreshDetail(PrivacyControlRow? row) => !IsLoading && row?.CanReadDetail == true;

    [RelayCommand(CanExecute = nameof(CanRefreshDetail), IncludeCancelCommand = true)]
    private Task RefreshDetailAsync(PrivacyControlRow row, CancellationToken token) => _model.ReadControlDetailAsync(row.Control, token);

    [RelayCommand(CanExecute = nameof(CanChange))]
    private Task ApplyPolicyAsync(PrivacySetting setting) => _model.RestrictCommand.ExecuteAsync(setting.Reading.Option.Id);

    [RelayCommand]
    private Task ElevatePolicyAsync() => RequestAdministratorRestart?.Invoke() ?? Task.CompletedTask;

    private void NotifyControlCommands()
    {
        RefreshDetailCommand.NotifyCanExecuteChanged();
        ApplyPolicyCommand.NotifyCanExecuteChanged();
    }
}

public sealed class PrivacyNativeAction
{
    internal PrivacyNativeAction(PrivacyControl control, PrivacyDestination destination, ICommand command)
    { Control = control; Destination = destination; Command = command; }

    internal PrivacyControl Control { get; }
    internal PrivacyDestination Destination { get; }
    public ICommand Command { get; }
    public string Label => L("Privacy16.Native." + Destination);
    public string Help => L("Privacy16.Name." + Control.Id);
}

public sealed class PrivacyControlRow
{
    private readonly PrivacyControlReading _reading;
    private readonly bool _loading;
    private readonly bool _policiesSupported;
    private readonly int _build;
    internal PrivacyControl Control => _reading.Control;
    public PrivacySetting? Policy { get; }
    public IReadOnlyList<PrivacyNativeAction> NativeActions { get; }

    internal PrivacyControlRow(PrivacyControlReading reading, PrivacySetting? policy, int build, PrivacyPresentation owner,
        bool loading, bool policiesSupported)
    {
        _reading = reading;
        _loading = loading;
        _policiesSupported = policiesSupported;
        _build = build;
        Policy = policy;
        NativeActions = reading.CanOpen ? Control.Destinations.Where(destination => PrivacyControls.Destination(destination, build) is not null)
            .Select(destination => new PrivacyNativeAction(Control, destination, owner.OpenNativeCommand)).ToArray() : [];
    }

    public bool IsWindowsNotifications => Control.Id == "windows-tips";
    public string Name => L(IsWindowsNotifications ? "Privacy16.WindowsNotifications" : "Privacy16.Name." + Control.Id);
    public string Description => L(IsWindowsNotifications ? "Privacy16.WindowsNotificationsDescription" : "Privacy16.Description." + Control.Id);
    public string PolicySection => L(IsWindowsNotifications ? "Privacy16.Name.windows-tips" : "Privacy16.AdministrativePolicy");
    public string Impact => L("Privacy16.Impact." + Control.Id);
    public string? Detail => _reading.DetailKey is { } key ? L("Privacy16." + key) +
        (_reading.AdditionalDetailKey is { } extra ? " " + L("Privacy16." + extra) : "")
        : _reading.Detail is { } detail ? Translate(detail) : null;

    private static string Translate(string text) => PresentationText.Translate(text, LocalizationService.Current.Culture);
    public bool CanReadDetail => _reading.CanOpen && Control.Category is PrivacyCategory.Recall or PrivacyCategory.Network;
    public bool HasPolicy => !_loading && _policiesSupported && Policy is not null;
    public bool ShowApply => HasPolicy && Policy is { IsChanging: false, CanChange: true };
    public bool ShowRestore => HasPolicy && Policy is { IsChanging: false, CanUndo: true };
    public bool ShowElevation => HasPolicy && Policy is { IsChanging: false } && Policy.Reading.Access == OperationAccess.RequiresElevation &&
        (Policy.Reading.HasReceipt || WindowsPrivacyPlatform.CanApplyOnBuild(Policy.Reading.Option, _build));

    private PrivacySignal Signal => _reading.State == PrivacySignal.Unknown && Policy?.Reading is { } policy &&
        policy.Access is not (OperationAccess.WrongUser or OperationAccess.Unsupported) &&
        policy.State is PrivacyPolicyState.ConfiguredExternally or PrivacyPolicyState.Restricted
            ? PrivacySignal.Managed : _reading.State;

    public FeatureStatus State => new(L(_loading ? "Privacy16.Reading" : "Privacy16.State." + Signal), Signal switch
    {
        // On or off is the person's preference, so neither is painted as good or bad; only a lock or a gap gets a tone.
        PrivacySignal.On or PrivacySignal.Off => "Info",
        PrivacySignal.Managed => "Locked",
        PrivacySignal.Partial => "Warning",
        _ => "Neutral",
    });

    public bool HasNativeActions => NativeActions.Count > 0;
}
