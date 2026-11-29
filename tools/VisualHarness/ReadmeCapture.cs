using System.IO;
using System.Reflection;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using WinCore.SensorClient;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;

namespace VisualHarness;

// Public README screenshots: the real pages over synthetic data only, so nothing about this computer is published.
// Run with a settings file {"Language":"en-US","Theme":"Dark"} in <dir>\isolated-local, so no "language changed" banner shows:
// VisualHarness --readme 1 --nebula 1 --public 1 --size 1400x900 --scale 1.25 --out <dir>
internal static partial class Program
{
    private static void ConfigureReadmeCapture(IServiceCollection services)
    {
        services.AddSingleton<VisualAppCatalog>();
        services.AddSingleton(sp =>
        {
            var root = sp.GetRequiredService<ISettingsService>().DataDirectory;
            return new EssentialsViewModel(sp.GetRequiredService<IEssentialNavigation>(), new DemoDetection(),
                new AppCenter(sp.GetRequiredService<VisualAppCatalog>(), sp.GetRequiredService<IHistoryService>()),
                new AppKitStore(new FunctionalStateStore(Path.Combine(root, "AppKits"))),
                new AppCenterIcons(new FunctionalStateStore(Path.Combine(root, "AppIconCache"))));
        });
        services.AddSingleton(sp => new PrivacyViewModel(new PrivacyService(new DemoPrivacy(),
                new FunctionalStateStore(Path.Combine(Args["out"], "privacy-user")),
                new FunctionalStateStore(Path.Combine(Args["out"], "privacy-machine"))),
            _ => Task.FromResult<IReadOnlyList<ProtectionReading>>(
                new[] { "defender", "smartscreen", "uac", "firewall-domain", "firewall-private", "firewall-public" }
                    .Select(id => new ProtectionReading(id, ProtectionState.Enabled, "Demo data")).ToArray()),
            sp.GetRequiredService<IHistoryService>()));
        services.AddSingleton(_ => new DriversViewModel(new DriverUpdateService(new DemoDrivers(),
            Path.Combine(Args["out"], "driver-backups"))));
        services.AddSingleton(sp => new AdvancedSensors(new FunctionalStateStore(Path.GetFullPath(Path.Combine(Args["out"], "preferences"))),
            new DemoEndpoint(), sp.GetRequiredService<IAdvancedSetupProvider>()));
    }

    private static async Task CaptureReadme(Window window, MainViewModel model, string output, double scale)
    {
        model.Dashboard.SystemVolume = () => (999_200_000_000, 172_900_000_000, "C:");

        async Task Save(ViewModelBase page, string name, Func<Task>? prepare = null)
        {
            model.NavItems.Single(item => ReferenceEquals(item.ViewModel, page)).IsSelected = true;
            await Settle(400);
            if (prepare is not null) await prepare();
            await Settle(1500);
            Shot((FrameworkElement)window.Content, Path.Combine(output, name + ".png"), scale);
        }

        await model.Updates.RefreshCommand.ExecuteAsync(null);
        window.Height = 1120;
        await Save(model.Dashboard, "dashboard", () => { model.Sensors.SetActive(true); return Task.CompletedTask; });
        window.Height = 900;
        await Save(model.Sensors, "sensors", () => { model.Sensors.SetActive(true); return Task.CompletedTask; });
        await Save(model.Essentials, "app-center", async () =>
        {
            var hub = model.Essentials.AppHub!;
            if (hub.RefreshCommand.ExecutionTask is { } refresh) await refresh;
            hub.SearchText = "video";
            await hub.SearchTask;
            hub.SearchRows[0].IsSelected = true;
            hub.SearchRows[2].IsSelected = true;
        });
        await Save(model.Hardware, "my-computer", async () =>
        {
            if (model.Hardware.RefreshCommand.ExecutionTask is { } read) await read;
        });
        await Save(model.Drivers!, "drivers", async () =>
        {
            await model.Drivers!.ReadInventoryCommand.ExecuteAsync(null);
            await model.Drivers.Presentation.SearchCommand.ExecuteAsync(null);
            model.Drivers.Presentation.SelectedTab = 1;
        });
        await Save(model.Privacy!, "privacy-security", async () =>
        {
            await model.Privacy!.RefreshCommand.ExecuteAsync(null);
            model.Privacy.Presentation.SelectedTab = 1;
        });
        await Save(model.Settings, "advanced-features", async () =>
        {
            await model.Settings.Advanced!.CheckCommand.ExecuteAsync(null);
            // The update card below depends on GitHub and this machine's rate limit; show its neutral state.
            var update = model.Settings.SelfUpdate;
            if (update.CheckCommand.ExecutionTask is { } check) await check;
            typeof(SelfUpdateViewModel).GetProperty("State", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(update, UpdateState.Idle);
        });
    }

    private sealed class DemoDetection : IEssentialInstallationService
    {
        public Task<IReadOnlyDictionary<string, EssentialDetection>> DetectAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyDictionary<string, EssentialDetection>>(new Dictionary<string, EssentialDetection>());
    }

    private sealed class DemoPrivacy : IPrivacyPlatform
    {
        public bool CanWrite(PrivacyOption option) => false;
        public int? Read(PrivacyOption option) => null;
        public bool CompareExchange(PrivacyOption option, int? expected, int? desired) => false;
    }

    private sealed class DemoEndpoint : IAdvancedSensorEndpoint
    {
        public (PawnIoAvailability, string?) DetectPawnIo() => (PawnIoAvailability.Missing, null);
        public Task<SensorHostResult> InspectAsync(CancellationToken token) =>
            Task.FromResult(new SensorHostResult(SensorConnection.Unavailable));
        public Task<SensorHostResult> ReadAsync(CancellationToken token) => InspectAsync(token);
    }

    private sealed class DemoDrivers : IDriverPlatform
    {
        public bool CanExport => false;

        public IReadOnlyList<InstalledDriver> Inventory(CancellationToken token) =>
        [
            Driver("Example Display Adapter", "Contoso Graphics", "32.0.15.100", "oem4.inf"),
            Driver("Example Audio Device", "Fabrikam Audio", "6.0.9500.1", "oem7.inf"),
            Driver("Example 2.5 GbE Controller", "Northwind Networks", "10.68.815.2", "oem9.inf"),
            Driver("Example NVMe Controller", "Contoso Storage", "3.4.0.12", "oem11.inf"),
            Driver("Example Chipset Interface", "Fabrikam Silicon", "10.1.52.9", "oem13.inf"),
            Driver("Example Bluetooth Adapter", "Northwind Networks", "23.90.0.4", "oem15.inf"),
        ];

        private static InstalledDriver Driver(string name, string maker, string version, string inf) =>
            new("DEMO\\" + inf, name, maker, maker, version, inf, "DEMO\\VEN_0000", true, "Demo signer");

        public DriverSearch Search(CancellationToken token) => new(
        [
            new(Guid.Parse("11111111-1111-1111-1111-111111111111"), 200, "Contoso Graphics - Display - 32.0.15.200",
                "Contoso Graphics", "Contoso Graphics", "DEMO\\VEN_0000", "32.0.15.200", new DateTime(2026, 10, 14), DriverRebootBehavior.MayRequire),
            new(Guid.Parse("22222222-2222-2222-2222-222222222222"), 101, "Northwind Networks - Net - 10.70.1.0",
                "Northwind Networks", "Northwind Networks", "DEMO\\VEN_0000", "10.70.1.0", new DateTime(2026, 9, 2), DriverRebootBehavior.Never),
        ], Partial: false, RestartPending: false);

        public IReadOnlyList<DriverHistoryEntry> History(CancellationToken token) => [];
        public Task<bool> ExportAsync(string inf, string directory, CancellationToken token) => Task.FromResult(false);
    }
}
