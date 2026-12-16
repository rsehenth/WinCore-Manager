using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Localization;

namespace WinCoreManager.ViewModels;

public sealed partial class NetworkViewModel : ViewModelBase
{
    [ObservableProperty] private int _selectedTab;

    public NetworkViewModel(NetworkScannerViewModel scanner, DnsBenchmarkViewModel? dnsBenchmark = null,
        NetworkDiagnosticViewModel? diagnostics = null)
    {
        Scanner = scanner;
        DnsBenchmark = dnsBenchmark;
        Diagnostics = diagnostics;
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
}
