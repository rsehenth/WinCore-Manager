using System.Management;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.ViewModels;

public sealed partial class PrivacyViewModel
{
    private const int PrivacyPhaseCount = 4;
    private readonly Dictionary<string, bool> _privacyPhases = new(StringComparer.Ordinal);
    private bool _reusePrivacyPhases;
    private bool _servicesSnapshot;
    private bool _servicesOpenedNatively;
    private int _privacyContext;

    public SettingsPageState Page { get; }

    partial void OnIsChangingChanged(bool value) => Page.Writing = value;

    internal void MarkServicesOpened()
    {
        if (!Page.TracksSession) return;
        _servicesOpenedNatively = true;
    }

    internal void ConfigureSession()
    {
        Page.EnableSession();
        Page.CancelCommand = Presentation.CancelRefreshCommand;
    }

    private void OpenSession()
    {
        if (!RefreshCommand.CanExecute(null) || IsChanging) return;
        _reusePrivacyPhases = true;
        try { RefreshCommand.Execute(null); }
        finally { _reusePrivacyPhases = false; }
    }

    private async Task LoadSessionAsync(CancellationToken token)
    {
        await Page.Load.RunAsync(
        [
            Phase("SettingsPage.Phase.PrivacyPolicies", async () =>
            {
                var options = await _service.ReadAsync(token);
                token.ThrowIfCancellationRequested();
                Options = options;
                return Options.All(option => option.State != PrivacyPolicyState.Unavailable);
            }),
            Phase("SettingsPage.Phase.PrivacyControls", async () =>
            {
                await RefreshControlStateAsync(token);
                return ControlReadings.All(row => row.State != PrivacySignal.Unavailable);
            }),
            Phase("SettingsPage.Phase.PrivacyProtection", async () =>
            {
                var protections = await _readProtection(token);
                token.ThrowIfCancellationRequested();
                Protections = protections;
                return Protections.All(row => row.State != ProtectionState.Unknown);
            }),
            Phase("SettingsPage.Phase.PrivacyHistory", async () =>
            {
                await ReadHistoryAsync(token);
                return _history is null || HistoryRead && Error != "PrivacyHistoryReadFailed";
            })
        ], token);
        if (_privacyPhases.Count == PrivacyPhaseCount) Page.Stale = false;

        (string, Func<Task<bool?>>) Phase(string key, Func<Task<bool>> read) => (key, async () =>
        {
            if (_privacyPhases.TryGetValue(key, out var observed)) return observed;
            try
            {
                var available = await read();
                if (token.IsCancellationRequested) return null;
                return _privacyPhases[key] = available;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
            catch (Exception error) when (StartupErrors.Expected(error) || error is ManagementException or InvalidOperationException)
            {
                DiagnosticTrace.Operation("privacy." + key, error, "privacy state query failed");
                if (token.IsCancellationRequested) return null;
                Error = "PrivacyReadFailed";
                return _privacyPhases[key] = false;
            }
        });
    }

    internal async void InvalidateSessionContext()
    {
        if (!Page.TracksSession) return;
        var context = ++_privacyContext;
        CancelReads();
        Presentation.RefreshDetailCommand.Cancel();
        Page.Stale = true;
        Options = [];
        Protections = [];
        ServicesRead = [];
        HistoryRows = [];
        HistoryRead = false;
        ControlReadAt = null;
        PrivacyEnvironment = null;
        ControlReadings = [];
        OnPropertyChanged(nameof(ControlReadings));
        _privacyPhases.Clear();
        _servicesSnapshot = false;
        if (RefreshCommand.ExecutionTask is { IsCompleted: false } pending) await pending;
        if (_privacyContext == context && _privacyOpen) OpenSession();
    }

    private void ResumeAfterContextChange(int context)
    {
        if (context != _privacyContext && _privacyOpen) OpenSession();
    }
}
