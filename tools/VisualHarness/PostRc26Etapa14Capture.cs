using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.Startup;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// --post-rc26-etapa14: capturas das seções alteradas na Etapa 14, só com dados sintéticos.
internal static partial class Program
{
    private static readonly Etapa14StartupInventory Etapa14Startup = new();

    private static void ConfigurePostRc26Etapa14(IServiceCollection services)
    {
        services.AddSingleton<IStartupInventory>(Etapa14Startup);
        services.AddSingleton<IHardwareInventory>(new Etapa14Hardware());
    }

    private static async Task CapturePostRc26Etapa14Async(MainWindow window, MainViewModel main, string directory, string tag, double scale)
    {
        async Task Open(object viewModel)
        {
            main.NavItems.Single(item => ReferenceEquals(item.ViewModel, viewModel)).IsSelected = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await Settle(400);
        }

        async Task Capture(FrameworkElement card, string name)
        {
            card.BringIntoView();
            await Settle(250);
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-{name}.png"), scale);
        }

        await Open(main.Maintenance);
        var maintenance = Descendants<MaintenancePage>(window).Single();
        await Capture((FrameworkElement)maintenance.FindName("MemoryCard"), "maintenance-memory");
        await Capture((FrameworkElement)maintenance.FindName("DiskManagementCard"), "maintenance-devices-disks");
        await Capture((FrameworkElement)maintenance.FindName("ExplorerRestartCard"), "maintenance-explorer");

        await Open(main.Tweaks);
        var tweaks = Descendants<TweaksPage>(window).Single();
        await Capture((FrameworkElement)tweaks.FindName("NotificationsCard"), "tweaks-notifications");

        await Open(main.Startup);
        var refresh = main.Startup.RefreshCommand.ExecuteAsync(null);
        await Settle(400);
        window.UpdateLayout();
        Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-startup-progress.png"), scale);
        Etapa14Startup.Release.SetResult();
        await refresh;
        await Settle(300);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-startup-done.png"), scale);

        await Open(main.Hardware);
        await main.Hardware.RefreshCommand.ExecuteAsync(null);
        await Settle(400);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-computer-overview.png"), scale);
        main.Hardware.ShowCategoryViewCommand.Execute(null);
        await Settle(300);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-computer-categories.png"), scale);
        main.Hardware.ShowOverviewViewCommand.Execute(null);
    }

    private sealed class Etapa14StartupInventory : IStartupInventory
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<StartupInventoryResult> LoadAsync(CancellationToken token) => LoadAsync(new Progress<StartupScanProgress>(), token);

        public async Task<StartupInventoryResult> LoadAsync(IProgress<StartupScanProgress> progress, CancellationToken token)
        {
            progress.Report(new(9, 20));
            await Release.Task.WaitAsync(token);
            return new(
            [
                new("fixture-run", "Atlas Notes", "Atlas Labs", StartupSource.UserRun, StartupStatus.Enabled,
                    @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run", @"C:\Program Files\Atlas Notes\Atlas.exe", null, null),
                new("fixture-task", "Orchard Sync", "Orchard", StartupSource.ScheduledTask, StartupStatus.Disabled,
                    @"\Orchard\Sync", null, null, null),
            ], []);
        }
    }

    private sealed class Etapa14Hardware : IHardwareInventory
    {
        private const ulong Gib = 1UL << 30;

        public Task<IReadOnlyList<HardwareSection>> ReadAsync(CancellationToken token)
        {
            var now = DateTimeOffset.Now;
            string L(string key) => WinCoreManager.Localization.LocalizationService.Source(key);
            HardwareSection Section(string key, params HardwareDevice[] devices) => new(L(key), "", devices);
            var os = new InventoryDevice("windows", HardwareKind.Windows, "Windows 11 Pro", now)
                .Add(L("Message.Name"), "Windows 11 Pro", "demo").Add(L("Message.Version"), "25H2", "demo")
                .Add(L("Message.Build"), "26200.1234", "demo").Add(L("Message.SystemArchitecture"), "X64", "demo").Build();
            var board = new InventoryDevice("board/0", HardwareKind.Board, "Atlas B650", now)
                .Add(L("Message.Manufacturer"), "Atlas Systems", "demo").Add(L("Message.Model"), "Atlas B650-X Gaming WiFi", "demo")
                .Add(L("Message.Chipset"), "AMD B650", "demo").Build();
            var cpu = new InventoryDevice("cpu/0", HardwareKind.Cpu, "demo", now)
                .Add(L("Message.Manufacturer"), "AuthenticAMD", "demo").Add(L("Message.Model"), "AMD Ryzen 7 7700X 8-Core Processor", "demo")
                .Add(L("Message.PhysicalCores"), 8UL, "demo").Add(L("Message.LogicalProcessors"), 16UL, "demo").Build();
            var modules = Enumerable.Range(0, 2).Select(i => new InventoryDevice($"ram/{i}", HardwareKind.Ram, "m", now)
                .Add(L("Message.Capacity"), 16 * Gib, "demo", "B").Add(L("Message.Type"), "DDR5", "demo")
                .Add(L("Message.ConfiguredSpeed"), 5600UL, "demo", "MT/s").Build()).ToArray();
            var ram = new InventoryDevice("ram", HardwareKind.Ram, "32 GB", now).Add(L("Message.TotalInstalled"), 32 * Gib, "demo", "B").Build(modules);
            HardwareDevice Gpu(string id, string model, ulong? memory) => new InventoryDevice(id, HardwareKind.Gpu, model, now)
                .Add(L("Message.Manufacturer"), model.Split(' ')[0], "demo").Add(L("Message.Model"), model, "demo")
                .Add(L("Message.DedicatedVideoMemory"), memory, "demo", "B").Build();
            HardwareDevice Disk(int n, string model, string type, ulong bytes) => new InventoryDevice($"disk/{n}", HardwareKind.Disk, model, now)
                .Add(L("Message.Model"), model, "demo").Add(L("Message.Capacity"), bytes, "demo", "B").Add(L("Message.Type"), type, "demo").Build();
            IReadOnlyList<HardwareSection> sections =
            [
                Section("Message.OperatingSystem", os), Section("Message.MotherboardAndFirmware", board), Section("Message.Processor", cpu),
                Section("Message.MemoryRAM", ram),
                Section("Message.GraphicsCard", Gpu("gpu/0", "NVIDIA GeForce RTX 4070 SUPER", 12 * Gib), Gpu("gpu/1", "AMD Radeon(TM) Graphics", null)),
                Section("Message.Storage", Disk(0, "Demo NVMe SSD 1TB", "NVMe", 1_000_204_886_016), Disk(1, "Demo SATA SSD 500GB", "SSD SATA", 500_107_862_016),
                    Disk(2, "Demo HDD 2TB", "HDD", 2_000_398_934_016)),
            ];
            return Task.FromResult(sections);
        }
    }
}
