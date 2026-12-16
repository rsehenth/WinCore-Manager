using WinCoreManager.Localization;

namespace WinCoreManager.ViewModels;

public sealed class NetworkViewModel : ViewModelBase
{
    public NetworkViewModel(NetworkScannerViewModel scanner)
    {
        Scanner = scanner;
        Title = LocalizationService.Source("Network.Title");
        LocalizationService.Current.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LocalizationService.Culture))
                Title = LocalizationService.Source("Network.Title");
        };
    }

    public NetworkScannerViewModel Scanner { get; }
}
