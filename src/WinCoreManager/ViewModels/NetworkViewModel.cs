using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Localization;

namespace WinCoreManager.ViewModels;

public sealed partial class NetworkViewModel : ViewModelBase, IModuleActivitySource
{
    [ObservableProperty] private int _selectedTab;

    private readonly ModuleActivityRun _activity = new(ModuleIcon.Network);

    public NetworkViewModel(NetworkScannerViewModel scanner, DnsBenchmarkViewModel? dnsBenchmark = null,
        NetworkDiagnosticViewModel? diagnostics = null)
    {
        Scanner = scanner;
        DnsBenchmark = dnsBenchmark;
        Diagnostics = diagnostics;
        // Varreduras, DNS e diagnósticos agregados num só sinal; trocar de aba não encerra a atividade.
        scanner.PropertyChanged += (_, _) => SyncActivity();
        if (dnsBenchmark is not null) dnsBenchmark.PropertyChanged += (_, _) => SyncActivity();
        if (diagnostics is not null) diagnostics.PropertyChanged += (_, _) => SyncActivity();
        Title = LocalizationService.Source("Network.Title");
        LocalizationService.Current.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LocalizationService.Culture))
                Title = LocalizationService.Source("Network.Title");
        };
    }

    public NetworkScannerViewModel Scanner { get; }
    public DnsBenchmarkViewModel? DnsBenchmark { get; }
    public NetworkDiagnosticViewModel? Diagnostics { get; }
    public bool HasDnsBenchmark => DnsBenchmark is not null;
    public bool HasDiagnostics => Diagnostics is not null;

    public ModuleActivityTracker Activity => _activity.Tracker;

    private void SyncActivity() => _activity.Sync(Scanner.IsScanning || DnsBenchmark?.IsRunning == true ||
        Diagnostics is { } diagnostics && (diagnostics.IsConnectivityRunning || diagnostics.IsMonitorRunning || diagnostics.IsTracerouteRunning));
}
