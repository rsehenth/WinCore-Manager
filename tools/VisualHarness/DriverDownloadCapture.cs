using System.IO;
using System.Windows;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    // Captura a aba Atualizador de Drivers com ofertas SIMULADAS (nenhuma consulta real ao Windows Update,
    // nenhum driver real): cenário do hotfix — oferta para dispositivo desconectado com download separado
    // da instalação, oferta instalável e oferta já baixada para o cache gerenciado.
    private static async Task CaptureDriverDownload(string outDir, string tag, double scale)
    {
        var model = new DriversViewModel(new DriverUpdateService(new DownloadFixturePlatform(), ""));
        model.Installed = DownloadFixturePlatform.Devices;
        model.InventoryRead = true;
        model.Search = DownloadFixturePlatform.Scan;
        model.Presentation.RecordDownload(new(DownloadFixturePlatform.Downloaded.Id, DownloadFixturePlatform.Downloaded.Revision,
            DownloadFixturePlatform.Downloaded.Title, DriverDownloadOutcome.Succeeded));
        foreach (var theme in new[] { "Dark", "Light" })
        {
            ApplyTheme(theme);
            var window = new Window
            {
                Content = new DriversView { DataContext = model.Presentation },
                Width = 1180, Height = 760, ShowInTaskbar = false, Title = $"WinCore Manager — Drivers ({theme}, dados fictícios)",
            };
            window.Show();
            await Settle(700);
            Shot((FrameworkElement)window.Content, Path.Combine(outDir, $"{tag}-drivers-download-{theme.ToLowerInvariant()}.png"), scale);
            window.Close();
        }
    }

    private sealed class DownloadFixturePlatform : IDriverPlatform, IDriverDownload
    {
        private static readonly InstalledDriver AbsentDevice =
            new("USB\\VID_0E8D&PID_0003", "MediaTek USB Port", "MediaTek Inc.", "MediaTek", "3.0.1511.0", "oem12.inf",
                "USB\\VID_0E8D&PID_0003", true, "MediaTek Inc.", Present: false,
                PnpHardwareIds: "USB\\VID_0E8D&PID_0003\nUSB\\CLASS_FF", DeviceClass: "Ports");
        private static readonly InstalledDriver PresentDisplay =
            new("PCI\\VEN_10DE&DEV_2D04&SUBSYS_368B1458", "NVIDIA GeForce RTX", "NVIDIA", "NVIDIA", "566.36", "oem7.inf",
                "PCI\\VEN_10DE&DEV_2D04&SUBSYS_368B1458", true, "NVIDIA", Present: true,
                PnpHardwareIds: "PCI\\VEN_10DE&DEV_2D04&SUBSYS_368B1458\nPCI\\VEN_10DE&DEV_2D04", DeviceClass: "Display");
        private static readonly InstalledDriver PresentBluetooth =
            new("USB\\VID_8087&PID_0032", "Intel(R) Wireless Bluetooth(R)", "Intel Corporation", "Intel", "23.20.0.3",
                "oem9.inf", "USB\\VID_8087&PID_0032", true, "Intel Corporation", Present: true,
                PnpHardwareIds: "USB\\VID_8087&PID_0032", DeviceClass: "Bluetooth");

        internal static readonly DriverCandidate Disconnected = new(
            Guid.NewGuid(), 7, "MediaTek Inc. — Ports — 3.0.1511.0", "MediaTek Inc.", "MediaTek",
            "USB\\VID_0E8D&PID_0003", "3.0.1511.0", new(2025, 3, 1), DriverRebootBehavior.MayRequire, DeviceClass: "Ports");
        internal static readonly DriverCandidate Installable = new(
            Guid.NewGuid(), 3, "NVIDIA — Display — 572.16", "NVIDIA", "NVIDIA",
            "PCI\\VEN_10DE&DEV_2D04", "572.16", new(2025, 10, 14), DriverRebootBehavior.MayRequire, DeviceClass: "Display");
        internal static readonly DriverCandidate Downloaded = new(
            Guid.NewGuid(), 9, "Intel Corporation — Bluetooth — 23.20.0.4", "Intel Corporation", "Intel",
            "USB\\VID_8087&PID_0032", "23.20.0.4", new(2025, 6, 2), DriverRebootBehavior.Never, DeviceClass: "Bluetooth");

        internal static DriverSearch Scan => new([Disconnected, Installable, Downloaded], false, false,
            OfficialWindowsUpdate: true);
        internal static IReadOnlyList<InstalledDriver> Devices => [AbsentDevice, PresentDisplay, PresentBluetooth];

        public bool CanExport => true;
        public OperationAccess DownloadAccess => OperationAccess.Available;
        public IReadOnlyList<InstalledDriver> Inventory(CancellationToken token) => Devices;
        public DriverSearch Search(CancellationToken token) => Scan;
        public IReadOnlyList<DriverHistoryEntry> History(CancellationToken token) => [];
        public Task<bool> ExportAsync(string inf, string directory, CancellationToken token) => Task.FromResult(false);

        public DriverDownloadResult DownloadOfficial(DriverCandidate candidate, IProgress<DriverInstallProgress>? progress,
            CancellationToken token) =>
            new(candidate.Id, candidate.Revision, candidate.Title, DriverDownloadOutcome.Succeeded);
    }
}
