using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCore.SensorClient;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Views;

namespace WinCoreManager.ViewModels;

public sealed record SensorPollOption(int Milliseconds)
{
    public override string ToString() => $"{Seconds} s";

    public double Seconds => Milliseconds / 1000d;
}

public sealed partial class AdvancedSensorsViewModel : ObservableObject
{
    private readonly AdvancedSensors _advanced;
    private readonly IExternalNavigation _navigation;
    private bool _syncInterval;

    internal AdvancedSensorsViewModel(AdvancedSensors advanced, IExternalNavigation navigation)
    {
        (_advanced, _navigation) = (advanced, navigation);
        int[] intervals = [1000, 1500, 1750, 2000, 3000, 5000, advanced.Preference.PollInterval];
        IntervalOptions = intervals.Distinct().Order().Select(ms => new SensorPollOption(ms)).ToArray();
        Update();
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        _advanced.StatusChanged += (_, _) =>
        {
            if (dispatcher.CheckAccess()) Update();
            else if (!dispatcher.HasShutdownStarted) _ = dispatcher.InvokeAsync(Update);
        };
    }

    internal bool NeedsOnboarding => _advanced.NeedsOnboarding;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanInteract))] private bool _isBusy;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanChangeMode))] private bool _prefersAdvanced;
    [ObservableProperty] private bool _canRepair;
    [ObservableProperty] private bool _needsPawnHelp;
    [ObservableProperty] private bool _canDisable;
    public bool CanConfigure => _advanced.CanConfigure;
    public bool ShowSetupGuide => NeedsOnboarding && CanConfigure;
    public bool CannotConfigure => !CanConfigure;
    public bool CanChangeMode => CanConfigure || PrefersAdvanced;
    public string SetupPlanKey => CanConfigure ? "Advanced.Plan" : "Advanced.SignatureRequired";
    private static string RemovalPlanKey => CandidateAdvancedSetupProvider.AdministrativeInstallationEnabled
        ? "Advanced.DisableDetails" : "Advanced.DisableCandidate";
    public bool CanInteract => !IsBusy;
    // With the administrative gate closed, this action only switches to limited mode; the label must not promise removal.
    public LocalizedMessages DisableLabel { get; } = new(CandidateAdvancedSetupProvider.AdministrativeInstallationEnabled
        ? "Advanced.Disable" : "Advanced.DisableLimitedOnly");

    [ObservableProperty] private LocalizedMessages _setup = new();
    [ObservableProperty] private LocalizedMessages _host = new();
    [ObservableProperty] private LocalizedMessages _pawnIo = new();
    [ObservableProperty] private LocalizedMessages _available = new();
    [ObservableProperty] private LocalizedMessages _lastError = new();
    [ObservableProperty] private string _hostVersion = "—";
    [ObservableProperty] private string _pawnIoVersion = "—";
    public IReadOnlyList<SensorPollOption> IntervalOptions { get; }
    [ObservableProperty] private SensorPollOption? _selectedInterval;

    partial void OnSelectedIntervalChanged(SensorPollOption? value)
    {
        if (!_syncInterval && !IsBusy && value is not null)
            _ = SaveIntervalAsync(value.Milliseconds);
    }

    private async Task SaveIntervalAsync(int milliseconds)
    {
        IsBusy = true;
        try
        {
            if (!await _advanced.SetIntervalAsync(milliseconds))
            {
                SyncInterval();
                LastError = new("Advanced.PreferenceSaveFailed");
            }
        }
        finally { IsBusy = false; }
    }

    internal async Task RunFirstUseAsync(Window owner, bool showOutcome = true)
    {
        if (!NeedsOnboarding || IsBusy) return;
        var plan = CanConfigure && !_advanced.Current.RuntimeAvailable ? "Advanced.RuntimeMissing" : SetupPlanKey;
        var window = new AdvancedOnboardingWindow(owner, plan, () => RunAsync(AdvancedAction.Prepare),
            CanConfigure && _advanced.Current.RuntimeAvailable);
        window.ShowDialog();
        var advanced = window.Activation is not null;
        if (advanced) await window.Activation!;
        else await RunAsync(AdvancedAction.RestoreLimited);

        if (advanced && showOutcome && owner.IsVisible)
        {
            var status = _advanced.Current;
            var title = LocalizationService.Current["Advanced.Title"];
            var message = new LocalizedMessages(SetupKey(status.Setup),
                status.ErrorKey ?? (_advanced.Current.Setup == AdvancedSetupState.Ready
                    ? "Advanced.AvailableReady" : "Advanced.PreparedExplanation"));
            LocalizedDialog.Inform(owner, title, message.Render(LocalizationService.Current.Culture));
        }
    }

    [RelayCommand]
    private Task OpenSetupGuideAsync() => ShowSetupGuide && Application.Current?.MainWindow is { } owner
        ? RunFirstUseAsync(owner) : Task.CompletedTask;

    [RelayCommand]
    private Task CheckAsync() => RunAsync(null);

    [RelayCommand]
    private async Task ToggleAsync()
    {
        if (!CanChangeMode) return;
        try
        {
            await (PrefersAdvanced
                ? ConfirmAndRunAsync(AdvancedAction.RestoreLimited, "Advanced.RestoreLimited", "Advanced.LimitedDetails")
                : ConfirmAndRunAsync(AdvancedAction.Prepare, "Advanced.Activate", SetupPlanKey));
        }
        // The click already flipped the switch; re-reading the stored choice snaps it back after a cancel or a failed save.
        finally { OnPropertyChanged(nameof(PrefersAdvanced)); }
    }

    [RelayCommand]
    private Task RepairAsync() => CanRepair
        ? ConfirmAndRunAsync(AdvancedAction.Repair, "Advanced.Repair", SetupPlanKey) : Task.CompletedTask;

    [RelayCommand]
    private Task DisableAsync() => ConfirmAndRunAsync(AdvancedAction.Disable, "Advanced.Disable", RemovalPlanKey);

    [RelayCommand]
    private void OpenPawnIo()
    {
        if (!_navigation.OpenWeb(WindowsExternalNavigation.PawnIoSite))
            LastError = new("Advanced.PawnLinkFailed");
    }

    private async Task ConfirmAndRunAsync(AdvancedAction action, string label, string detail)
    {
        if (IsBusy) return;
        if (action is AdvancedAction.Prepare or AdvancedAction.Repair && !_advanced.Current.RuntimeAvailable)
        {
            await RunAsync(null);
            if (!_advanced.Current.RuntimeAvailable)
            {
                LocalizedDialog.Inform(Application.Current?.MainWindow, LocalizationService.Current[label],
                    LocalizationService.Current["Advanced.RuntimeMissing"]);
                return;
            }
        }
        if (!LocalizedDialog.Confirm(Application.Current?.MainWindow,
            LocalizationService.Current[label], LocalizationService.Current[detail], label))
            return;

        await RunAsync(action);
    }

    private async Task RunAsync(AdvancedAction? action)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            if (action is { } requested) await _advanced.ChangeAsync(requested);
            else await _advanced.CheckAsync();
            Update();
        }
        // Callers are fire-and-forget UI paths; an unexpected fault must end as a visible error, not a lost exception.
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Update();
            LastError = new("Advanced.SetupFailed");
        }
        finally { IsBusy = false; }
    }

    private void Update()
    {
        var status = _advanced.Current;
        OnPropertyChanged(nameof(ShowSetupGuide));
        Setup = new(SetupKey(status.Setup));
        Host = new(HostTemperatures.StatusKey(status.Host));
        PawnIo = new(status.PawnIo switch
        {
            PawnIoAvailability.Missing => "Advanced.PawnMissing",
            PawnIoAvailability.Incompatible => "Advanced.PawnIncompatible",
            PawnIoAvailability.Detected => "Advanced.PawnDetected",
            PawnIoAvailability.Ready => "Advanced.PawnReady",
            PawnIoAvailability.Restricted => "Advanced.PawnRestricted",
            PawnIoAvailability.Unavailable => "Advanced.PawnUnavailable",
            _ => "Advanced.Checking"
        });
        HostVersion = status.HostVersion ?? "—";
        PawnIoVersion = status.PawnIoVersion ?? "—";
        Available = new(status.Setup == AdvancedSetupState.Ready ? "Advanced.AvailableReady" : "Advanced.AvailableLimited");
        LastError = new(status.ErrorKey ?? "Advanced.NoError");
        PrefersAdvanced = _advanced.Preference.Choice == AdvancedChoice.Advanced;
        CanRepair = CanConfigure && PrefersAdvanced && status.Setup != AdvancedSetupState.Ready &&
            (status.Setup != AdvancedSetupState.Pending || status.ErrorKey != "Advanced.PawnMissing");
        CanDisable = PrefersAdvanced || _advanced.Preference.RemovalPending || _advanced.Preference.InstalledFor is not null ||
            status.Host is SensorConnection.Stopped or SensorConnection.Incompatible;
        NeedsPawnHelp = status.PawnIo is PawnIoAvailability.Missing or PawnIoAvailability.Incompatible;
        SyncInterval();
    }

    private void SyncInterval()
    {
        _syncInterval = true;
        SelectedInterval = IntervalOptions.First(option => option.Milliseconds == _advanced.Preference.PollInterval);
        _syncInterval = false;
    }

    private static string SetupKey(AdvancedSetupState state) => state switch
    {
        AdvancedSetupState.Limited => "Advanced.Limited",
        AdvancedSetupState.Pending => "Advanced.Pending",
        AdvancedSetupState.Prepared => "Advanced.Prepared",
        AdvancedSetupState.Activating => "Advanced.Activating",
        AdvancedSetupState.Incompatible => "Advanced.Incompatible",
        AdvancedSetupState.Ready => "Advanced.Ready",
        AdvancedSetupState.RepairRequired => "Advanced.RepairRequired",
        _ => "Advanced.NotConfigured"
    };
}
