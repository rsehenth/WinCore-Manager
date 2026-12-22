using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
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
    private bool _syncInterval;
    private bool _changing;
    private readonly CancellationTokenSource _closing = new();
    private Task _check = Task.CompletedTask;

    internal AdvancedSensorsViewModel(AdvancedSensors advanced)
    {
        _advanced = advanced;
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
    [ObservableProperty] private bool _prefersAdvanced;
    public bool CanConfigure => _advanced.CanConfigure;
    public string SetupPlanKey => CanConfigure ? "Advanced.Plan" : "Advanced.SignatureRequired";
    public bool CanInteract => !IsBusy;

    /// <summary>True only while something is being changed or written; a read-only check never holds the close.</summary>
    internal bool IsChanging => _changing || _advanced.IsSaving;

    /// <summary>The app is closing: ends the check in flight and ignores later ones. Changes are not cancelled.</summary>
    internal Task StopCheckingAsync()
    {
        _closing.Cancel();
        return _check;
    }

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
        IsBusy = _changing = true;
        try
        {
            if (!await _advanced.SetIntervalAsync(milliseconds))
            {
                SyncInterval();
                LastError = new("Advanced.PreferenceSaveFailed");
            }
        }
        finally { IsBusy = _changing = false; }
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
    private Task CheckAsync() => IsBusy ? Task.CompletedTask : _check = RunAsync(null);

    private async Task RunAsync(AdvancedAction? action)
    {
        if (IsBusy) return;
        IsBusy = true;
        _changing = action is not null;
        try
        {
            if (action is { } requested) await _advanced.ChangeAsync(requested);
            else await _advanced.CheckAsync(_closing.Token);
            Update();
        }
        catch (OperationCanceledException) when (action is null && _closing.IsCancellationRequested) { }
        // Callers are fire-and-forget UI paths; an unexpected fault must end as a visible error, not a lost exception.
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Update();
            LastError = new("Advanced.SetupFailed");
        }
        finally { IsBusy = _changing = false; }
    }

    private void Update()
    {
        var status = _advanced.Current;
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
