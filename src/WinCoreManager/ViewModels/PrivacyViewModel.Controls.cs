using System.Management;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.ViewModels;

public sealed partial class PrivacyViewModel
{
    private PrivacyControlsService? _controlsService;
    private bool _privacyOpen;
    private bool _refreshAfterNativeSettings;
    private Task? _servicesReadTask;
    private CancellationTokenSource? _servicesReadLifetime;
    internal bool HasExpandedControls => _controlsService is not null;
    internal OptimizationEnvironment? PrivacyEnvironment { get; private set; }
    internal IReadOnlyList<PrivacyControlReading> ControlReadings { get; private set; } = [];
    internal DateTimeOffset? ControlReadAt { get; private set; }
    [ObservableProperty] private bool _readingServices;

    internal PrivacyViewModel WithControls(PrivacyControlsService controls)
    {
        _controlsService = controls;
        return this;
    }

    internal void Open()
    {
        _privacyOpen = true;
        if (Page.TracksSession)
        {
            if (_privacyPhases.Count < PrivacyPhaseCount) OpenSession();
            else OpenServicesTab();
            return;
        }
        if (RefreshCommand.CanExecute(null)) RefreshCommand.Execute(null);
    }

    internal void Leave()
    {
        _privacyOpen = false;
        _refreshAfterNativeSettings = false;
        // A single bounded snapshot already running is reusable on a quick return.
        // Slow, optional operations are cancelled independently.
        Presentation.RefreshDetailCommand.Cancel();
        _servicesReadLifetime?.Cancel();
    }

    internal void StopReads()
    {
        Leave();
        RefreshCommand.Cancel();
        _privacyContext++;
        _privacyPhases.Clear();
        ControlReadings = [];
        Options = [];
        ServicesRead = [];
        Protections = [];
        HistoryRows = [];
    }

    internal void CancelReads()
    {
        RefreshCommand.Cancel();
        _servicesReadLifetime?.Cancel();
    }

    internal void RefreshAfterNativeSettings()
    {
        if (_privacyOpen && _servicesOpenedNatively && !IsChanging)
        {
            _servicesOpenedNatively = false;
            _servicesSnapshot = false;
            OpenServicesTab();
        }
        if (!_privacyOpen || !_refreshAfterNativeSettings || !RefreshCommand.CanExecute(null) || IsChanging) return;
        _refreshAfterNativeSettings = false;
        if (Page.TracksSession)
        {
            _privacyPhases.Remove("SettingsPage.Phase.PrivacyControls");
            _privacyPhases.Remove("SettingsPage.Phase.PrivacyPolicies");
            _controlsService?.InvalidateDelivery();
            OpenSession();
        }
        else RefreshCommand.Execute(null);
    }

    internal void OpenServicesTab()
    {
        if (_privacyOpen && HasExpandedControls && (!RefreshCommand.IsRunning || Page.TracksSession && !Page.Load.Running))
            _ = ReadServicesForTabAsync(CancellationToken.None);
    }

    internal void LeaveServicesTab() => _servicesReadLifetime?.Cancel();

    private async Task RefreshOverviewAsync(CancellationToken token)
    {
        var policy = await _service.ReadAsync(token);
        token.ThrowIfCancellationRequested();
        Options = policy;
        var protections = await _readProtection(token);
        token.ThrowIfCancellationRequested();
        Protections = protections;
        await ReadHistoryAsync();
    }

    private async Task ReadServicesForTabAsync(CancellationToken token)
    {
        if (_services is null || !_privacyOpen || IsChanging || Presentation.SelectedTab != 3 || _servicesSnapshot) return;
        if (_servicesReadTask is { IsCompleted: false } running)
        {
            await running;
            if (token.IsCancellationRequested || !_privacyOpen || _servicesSnapshot || _servicesReadLifetime is not null
                || Presentation.SelectedTab != 3) return;
        }
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        _servicesReadLifetime = lifetime;
        _servicesReadTask = ReadServicesCoreAsync(lifetime.Token);
        try { await _servicesReadTask; }
        finally
        {
            if (ReferenceEquals(_servicesReadLifetime, lifetime)) _servicesReadLifetime = null;
        }
    }

    private async Task ReadServicesCoreAsync(CancellationToken token)
    {
        ReadingServices = true;
        if (!Page.TracksSession) ServicesRead = [];
        try
        {
            var result = await _services!.ReadAsync(token);
            if (!token.IsCancellationRequested)
            {
                _servicesSnapshot = Page.TracksSession;
                ServicesRead = result;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is ManagementException or InvalidOperationException)
        { Error = "PrivacyReadFailed"; }
        finally { ReadingServices = false; }
    }

    private async Task RefreshControlStateAsync(CancellationToken token)
    {
        var context = _privacyContext;
        Presentation.RefreshDetailCommand.Cancel();
        if (!Page.TracksSession)
        {
            PrivacyEnvironment = null;
            ControlReadAt = null;
            ControlReadings = [];
            OnPropertyChanged(nameof(ControlReadings));
        }
        var snapshot = await _controlsService!.ReadAsync(token);
        token.ThrowIfCancellationRequested();
        if (context != _privacyContext) return;
        PrivacyEnvironment = snapshot.Environment;
        ControlReadAt = DateTimeOffset.Now;
        ControlReadings = snapshot.Readings;
        OnPropertyChanged(nameof(ControlReadings));
    }

    internal async Task ReadControlDetailAsync(PrivacyControl control, CancellationToken token)
    {
        if (_controlsService is null || RefreshCommand.IsRunning || !_privacyOpen || IsChanging) return;
        var origin = ControlReadings;
        try
        {
            var detail = await _controlsService.ReadDetailAsync(control, token);
            if (_privacyOpen && !token.IsCancellationRequested && ReferenceEquals(origin, ControlReadings))
            {
                ControlReadings = ControlReadings.Select(row => row.Control == control ? detail : row).ToArray();
                OnPropertyChanged(nameof(ControlReadings));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is ManagementException or InvalidOperationException)
        { Error = "PrivacyReadFailed"; }
    }

    internal bool OpenControl(PrivacyControl control, PrivacyDestination destination)
    {
        try
        {
            if (!_privacyOpen || _controlsService?.Open(control, destination) != true) return false;
            _refreshAfterNativeSettings = true;
            if (Page.TracksSession) Page.Stale = true;
            return true;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidOperationException) { return false; }
    }
}
