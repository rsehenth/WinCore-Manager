using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using WinCore.SensorClient;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// Public README screenshots: the real pages over synthetic data only, so nothing about this computer is published.
// The widget comes from --rc22-widget. Run once per language:
// VisualHarness --readme 1 --nebula 1 --public 1 --language en-US --theme Dark --size 1280x820 --out <dir>
// Add --only dashboard,splash for the second theme.
internal static partial class Program
{
    private static bool English => Args.GetValueOrDefault("language") == "en-US";

    private static string Demo(string english, string portuguese) => English ? english : portuguese;

    private static void ConfigureReadmeCapture(IServiceCollection services)
    {
        ConfigureEtapa15Capture(services);
        services.AddSingleton<ISettingsService>(_ =>
        {
            var root = Path.GetFullPath(Args["out"]);
            var settings = new SettingsService(Path.Combine(root, "isolated-settings"), Path.Combine(root, "isolated-local"));
            settings.Settings.CheckUpdatesOnStartup = false;
            settings.Settings.Language = Args["language"];
            settings.Settings.Theme = Args["theme"];
            return settings;
        });
        services.AddSingleton<IHardwareInventory>(_ =>
        {
            var inventory = new Rc20HardwareFixture();
            inventory.Ready.SetResult();
            return inventory;
        });
        services.AddSingleton<IProgramInventoryService, GalleryPrograms>();
        services.AddSingleton<IStartupInventory, GalleryStartup>();
        services.AddSingleton<VisualAppCatalog>();
        services.AddSingleton(sp =>
        {
            var root = sp.GetRequiredService<ISettingsService>().DataDirectory;
            return new EssentialsViewModel(sp.GetRequiredService<IEssentialNavigation>(), new DemoDetection(),
                new AppCenter(sp.GetRequiredService<VisualAppCatalog>(), sp.GetRequiredService<IHistoryService>()),
                new AppKitStore(new FunctionalStateStore(Path.Combine(root, "AppKits"))),
                new AppCenterIcons(new FunctionalStateStore(Path.Combine(root, "AppIconCache"))));
        });
        services.AddSingleton(sp =>
        {
            var root = Path.GetFullPath(Args["out"]);
            var controls = new Etapa16Fixture();
            var policy = new PrivacyService(controls, new FunctionalStateStore(Path.Combine(root, "privacy-user")),
                new FunctionalStateStore(Path.Combine(root, "privacy-machine")));
            var page = new PrivacyViewModel(policy,
                _ => Task.FromResult<IReadOnlyList<ProtectionReading>>(
                    new[] { "defender", "smartscreen", "uac", "firewall-domain", "firewall-private", "firewall-public" }
                        .Select(id => new ProtectionReading(id, ProtectionState.Enabled, Demo("Demo data", "Dados de demonstração")))
                        .ToArray()),
                sp.GetRequiredService<IHistoryService>(),
                services: new PrivacyServiceInventory(new GalleryServices())).WithControls(new(controls, new(controls)));
            page.ConfigureSession();
            return page;
        });
        services.AddSingleton(sp => new MaintenanceViewModel(sp.GetRequiredService<MaintenanceService>(),
            new WindowsEventsViewModel(() => Task.FromResult(new WindowsEventsResult(GalleryEvents(), [], false)))));
        services.AddSingleton(_ => new DriversViewModel(new DriverUpdateService(new DemoDrivers(),
            Path.Combine(Args["out"], "driver-backups"))));
        services.AddSingleton(sp => new AdvancedSensors(new FunctionalStateStore(Path.GetFullPath(Path.Combine(Args["out"], "preferences"))),
            new DemoEndpoint(), sp.GetRequiredService<IAdvancedSetupProvider>()));
    }

    private static async Task CaptureReadme(MainWindow window, MainViewModel model, string output, double scale)
    {
        var only = Args.TryGetValue("only", out var list) ? list.Split(',').ToHashSet() : null;
        var root = (FrameworkElement)window.Content;
        window.UpdateLayout();
        window.Width += 1280 - root.ActualWidth;
        window.Height += 820 - root.ActualHeight;
        model.Dashboard.SystemVolume = () => (999_200_000_000, 618_400_000_000, "C:");

        bool Wanted(string name) => only is null || only.Contains(name);
        void Save(string name) => Shot(root, Path.Combine(output, name + ".png"), scale);
        void Go(ViewModelBase page) => model.NavItems.Append(model.AboutNavItem)
            .Single(item => ReferenceEquals(item.ViewModel, page)).IsSelected = true;

        async Task Page(ViewModelBase page, string name, Func<Task>? prepare = null)
        {
            if (!Wanted(name)) return;
            Go(page);
            await Settle(500);
            if (prepare is not null) await prepare();
            await Settle(1500);
            Save(name);
        }

        // Before any page loads: the benchmark page (and the dashboard estimate) must never read this machine.
        PrepareReadmeBenchmark(model.Benchmark!);
        await model.Updates.RefreshCommand.ExecuteAsync(null);
        window.Height += 240; // the standard-mode card pushes the gauges below 820
        await Page(model.Dashboard, "dashboard", () => { model.Sensors.SetActive(true); return Task.CompletedTask; });
        window.Height -= 240;
        // Etapa 04: the collapsed rail. The state is saved only in the isolated settings of this capture.
        await Page(model.Dashboard, "sidebar-collapsed", () => { model.IsSidebarCollapsed = true; return Task.CompletedTask; });
        model.IsSidebarCollapsed = false;

        // Stable 1.0.0: the first-start window with the three languages. Its constructor is internal, so it is created by reflection.
        if (Wanted("first-run-language"))
        {
            var picker = (Window)Activator.CreateInstance(typeof(InitialLanguageWindow),
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null,
                new object[] { new Func<string, bool>(_ => true), "en-US" }, null)!;
            picker.Show();
            await Settle(800);
            Shot((FrameworkElement)picker.Content, Path.Combine(output, "first-run-language.png"), scale);
            picker.Close();
        }

        if (Wanted("splash"))
        {
            var loc = LocalizationService.Current;
            var splash = new SplashWindow(Args["theme"] == "Light" ? AppTheme.Light : AppTheme.Dark, loc["Shell.Tagline"],
                "1.0.0", loc["Splash.Dashboard"]) { ShowActivated = false };
            var content = (FrameworkElement)splash.Content;
            var frame = new Grid { Width = splash.Width, Height = splash.Height };
            splash.Content = null;
            content.Resources = splash.Resources;
            frame.Children.Add(content);
            frame.Measure(new Size(frame.Width, frame.Height));
            frame.Arrange(new Rect(new Size(frame.Width, frame.Height)));
            Shot(frame, Path.Combine(output, "splash.png"), scale * 1.5);
            splash.Close();
        }

        await Page(model.Updates, "updates", () => { model.Updates.AllSelected = true; return Task.CompletedTask; });
        await Page(model.Drivers!, "drivers", async () =>
        {
            await model.Drivers!.ReadInventoryCommand.ExecuteAsync(null);
            await model.Drivers.Presentation.SearchCommand.ExecuteAsync(null);
            model.Drivers.Presentation.SelectedTab = 1;
        });
        await Page(model.Maintenance, "maintenance", () =>
        {
            // Show the Windows Events card and its View all action in the gallery.
            var scroll = Find<ScrollViewer>(window, item => item.Name == "PageScroll")!;
            var card = Find<Border>(window, item => item.Name == "WindowsEventsCard")!;
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + card.TranslatePoint(default, scroll).Y - 12);
            return Task.CompletedTask;
        });
        await Page(model.Maintenance, "disk-health", () =>
        {
            Find<DiskHealthCard>(window, _ => true)!.BringIntoView();
            var scroll = Find<ScrollViewer>(window, item => item.Name == "PageScroll")!;
            var card = Find<DiskHealthCard>(window, _ => true)!;
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + card.TranslatePoint(default, scroll).Y - 12);
            return Task.CompletedTask;
        });
        await Page(model.Uninstallers, "uninstaller");
        await Page(model.Startup, "startup");
        await Page(model.Cleanup, "cleanup", async () =>
        {
            if (model.Cleanup.RefreshCommand.ExecutionTask is { } scan) await scan;
            foreach (var row in model.Cleanup.DirectCategories.Where(row => row.Selectable)) row.IsSelected = true;
        });
        if (Wanted("space-analysis"))
        {
            Go(model.Cleanup);
            Args["disk-width"] = "1280";
            Args["disk-height"] = "820";
            await CaptureDiskSpace(window, Directory.CreateDirectory(Path.Combine(output, "disk-space")).FullName, "demo", scale);
        }
        await Page(model.Tweaks, "tweaks", async () =>
        {
            await model.Tweaks.OpenAsync().WaitAsync(TimeSpan.FromSeconds(15));
            await model.Tweaks.AdvancedRead.WaitAsync(TimeSpan.FromSeconds(15));
            await Settle(500);
        });
        // Stable 1.0.0: the menu delay card, rendered from the corrected SPI codes (MenuShowDelay defect fixed).
        if (Wanted("tweaks-menu-delay"))
        {
            Go(model.Tweaks);
            await Settle(400);
            await Page(model.Tweaks, "tweaks-menu-delay", () => ScrollToDescription(window, "MenuDelay.Description", 120));
        }
        if (Wanted("tweaks-settings"))
        {
            Go(model.Tweaks);
            await Settle(400);
            await Page(model.Tweaks, "tweaks-settings", async () =>
            {
                var scroll = Find<ScrollViewer>(window, item => item.Name == "TweaksScroll")!;
                var first = Find<ItemsControl>(window, item => item.Name == "OptimizationOptions")!;
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + first.TranslatePoint(default, scroll).Y - 8);
                await Settle(300);
            });
        }
        await Page(model.Privacy!, "privacy", async () =>
        {
            if (model.Privacy!.RefreshCommand.ExecutionTask is { } read) await read;
            model.Privacy.Presentation.SelectedTab = 1;
            model.Privacy.Presentation.PersonalCategory = 1;
        });
        await Page(model.Privacy!, "services", async () =>
        {
            if (model.Privacy!.RefreshCommand.ExecutionTask is { } read) await read;
            model.Privacy.Presentation.SelectedTab = 3;
            await Settle(800);
            var detail = Find<ToggleButton>(window, item => item.Name == "DetailsToggle" &&
                item.DataContext is PrivacyServiceRow { TechnicalName: "DiagTrack" })!;
            detail.IsChecked = true;
            await Settle(300);
            DependencyObject card = detail;
            while (card is not Border) card = VisualTreeHelper.GetParent(card);
            ((Border)card).BringIntoView();
            await Settle(200);
            DependencyObject parent = card;
            while (parent is not ScrollViewer { ScrollableHeight: > 0 }) parent = VisualTreeHelper.GetParent(parent);
            var scroll = (ScrollViewer)parent;
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + ((Border)card).TranslatePoint(default, scroll).Y - 8);
        });
        await Page(model.Hardware, "my-computer", async () =>
        {
            if (model.Hardware.RefreshCommand.ExecutionTask is { } read) await read;
        });
        await Page(model.Sensors, "sensors", () => { model.Sensors.SetActive(true); return Task.CompletedTask; });
        await CaptureReadmeProcesses(model, Page, Wanted, Save);
        await Page(model.Benchmark!, "benchmark", async () =>
        {
            if (model.Benchmark!.LoadCommand.ExecutionTask is { } load) await load;
            if (!model.Benchmark.Drives.Any(drive => drive.Inventory?.Model == "Example NVMe 1 TB"))
                throw new InvalidOperationException("The benchmark page did not use the demo hardware.");
        });
        await Page(model.Essentials, "app-center", async () =>
        {
            await model.Essentials.AppHub!.RefreshCommand.ExecuteAsync(null);
            // Demonstrate the installed badge with synthetic inventory data.
            await model.Essentials.RefreshCommand.ExecuteAsync(null);
        });
        await Page(model.History, "history");
        await Page(model.AboutNavItem.ViewModel, "about");
        await Page(model.Settings, "settings", async () =>
        {
            await model.Settings.Advanced!.CheckCommand.ExecuteAsync(null);
            // The update card depends on GitHub and this machine's rate limit; show its neutral state.
            var update = model.Settings.SelfUpdate;
            if (update.CheckCommand.ExecutionTask is { } check) await check;
            update.CheckOnStartup = true;
            typeof(SelfUpdateViewModel).GetProperty("State", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(update, UpdateState.Idle);
            await Settle(300);
            var text = LocalizationService.Current["Updater.CheckOnStartupDescription"];
            var description = Find<TextBlock>(window, item => item.Text == text)!;
            description.BringIntoView(new Rect(0, 0, 1, description.ActualHeight + 140));
        });
        // Stable 1.0.0: the administrator preference (Etapa 05), the sound settings (Etapa 09E) and the language selector.
        await Page(model.Settings, "settings-preferences", () => ScrollToDescription(window, "Settings.AlwaysRunAsAdministratorDescription", 160));
        await Page(model.Settings, "settings-sounds", () => ScrollToDescription(window, "Settings.SoundsDescription"));
    }

    private static Task ScrollToDescription(MainWindow window, string key, double lead = 0)
    {
        var text = LocalizationService.Current[key];
        var description = Find<TextBlock>(window, item => item.Text == text)
            ?? throw new InvalidOperationException($"The capture page does not show {key}.");
        description.BringIntoView(new Rect(0, -lead, 1, description.ActualHeight + lead + 140));
        return Task.CompletedTask;
    }

    private static async Task CaptureReadmeProcesses(MainViewModel model,
        Func<ViewModelBase, string, Func<Task>?, Task> page, Func<string, bool> wanted, Action<string> save)
    {
        if (!wanted("process-overview")) return;
        var monitor = model.ProcessMonitor;
        monitor.Paused = true;
        string[] apps = ["Atlas Notes", "Atlas Notes", "Atlas Notes", "Atlas Notes", "Security Service", "Northwind Browser",
            "Orchard Sync", "Fabrikam Player", "Contoso Studio", "Tailspin Chat", "Litware Backup", "Proseware Mail"];
        var samples = FixtureProcessRows(36).Select((row, index) =>
        {
            var app = apps[index % apps.Length];
            return row with
            {
                Executable = app + ".exe", Path = $@"C:\Program Files\{app}\{app}.exe", Owner = "demo",
                Gpu = index == 0 ? 22 : index == 5 ? 9 : 0, Responding = index != 9,
            };
        }).ToArray();
        await page(monitor, "process-overview", () =>
        {
            var now = DateTimeOffset.UtcNow;
            for (var i = 59; i >= 0; i--)
            {
                var at = now.AddSeconds(-i);
                SensorGroup[] groups =
                [
                    new("cpu/system", "CPU", [Read("cpu/system", "Message.TotalUtilization", 24 + i % 9 * 3, "%", at)]),
                    new("gpu/demo", "Example GPU 12 GB",
                        [Read("gpu/demo", "Message.GPUUtilization", 18 + i % 7 * 4, "%", at),
                         Read("gpu/demo", "Message.ReportedVRAMUsage", 2300d * 1024 * 1024, "B", at)]),
                    new("disk/demo", "Example NVMe 1 TB", [Read("disk/demo", "Sensors.DiskActive", 8 + i % 5 * 6, "%", at)]),
                ];
                monitor.ApplySensor(new(at, groups, [])
                {
                    Memory = new(new(32UL << 30, 18UL << 30, 44), at),
                    ProcessGpu = new(at, new Dictionary<int, double> { [samples[0].Id.Pid] = 22, [samples[5].Id.Pid] = 9 },
                        new Dictionary<int, ProcessGpuMemory> { [samples[0].Id.Pid] = new(224UL << 20, 32UL << 20) }),
                });
                monitor.Apply(new(at, 60 - i, samples, true));
            }
            // Global traffic comes from adapter counters, which would be this machine's; show a demo rate.
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(ProcessMonitorViewModel).GetField("_networkRate", hidden)!
                .SetValue(monitor, ((double, double)?)(2_450_000d, 318_000d));
            typeof(ProcessMonitorViewModel).GetMethod("ApplyNetwork", hidden)!.Invoke(monitor, null);
            ShowAsLive(monitor);
            return Task.CompletedTask;
        });
        monitor.Paused = true;
        monitor.Tab = 1;
        await monitor.WaitForIconsAsync().WaitAsync(TimeSpan.FromSeconds(10));
        await Settle(600);
        ShowAsLive(monitor);
        save("process-list");
        monitor.Tab = 2;
        await Settle(600);
        ShowAsLive(monitor);
        save("process-recommendations");
        monitor.Paused = true;
    }

    // Paused keeps this machine's processes out. For the still image the header shows the normal running state,
    // set on the field so no sampling session starts.
    private static void ShowAsLive(ProcessMonitorViewModel monitor)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(ProcessMonitorViewModel).GetField("_paused", hidden)!.SetValue(monitor, false);
        typeof(CommunityToolkit.Mvvm.ComponentModel.ObservableObject)
            .GetMethod("OnPropertyChanged", hidden, [typeof(string)])!.Invoke(monitor, ["Paused"]);
        monitor.MonitorState = 0;
    }

    private static void PrepareReadmeBenchmark(BenchmarkViewModel bench)
    {
        var data = App.Services.GetRequiredService<ISettingsService>().DataDirectory;
        if (!Path.GetFullPath(data).StartsWith(Path.GetFullPath(Args["out"]), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The capture needs an isolated data folder: " + data);
        var cores = Enumerable.Range(0, 14).Select(i => new PhysicalCore((byte)(i < 6 ? 1 : 0), i < 6,
            i < 6 ? [new(0, (byte)(i * 2)), new(0, (byte)(i * 2 + 1))] : [new(0, (byte)(i + 6))])).ToArray();
        var hardware = new HardwareFingerprint("Example CPU 14-core", 14, 20, true, 32UL << 30,
            "Example GPU 12 GB", "Windows 11 Pro 25H2 (26200)") { RamConfiguration = "fixture DDR5" };
        bench.ReadHardwareSnapshot = () => new(hardware, cores, hardware.Gpu, new(32UL << 30, "DDR5", 5600, "fixture DDR5"));
        bench.ReadDriveSnapshot = () =>
        [
            new DiskTarget("C:", Demo("System", "Sistema"), "NTFS", 1000L << 30, 412L << 30, true)
                { Inventory = new("Example NVMe 1 TB", "NVMe", "fixture-volume", "fixture-system-disk") },
        ];
        bench.Telemetry = new FixtureTelemetry(null);
        var history = new BenchmarkHistory(Path.Combine(data, "benchmarks.json"));
        foreach (var run in FixtureRuns(hardware))
            history.Save(run.Gpu is { } gpu ? run with { Gpu = gpu with { Renderer = hardware.Gpu } } : run);
    }

    private static WindowsEvent[] GalleryEvents()
    {
        var now = DateTime.Now;
        return
        [
            new("System", "Service Control Manager", 7031, 2, now.AddHours(-2),
                "The Orchard Sync service terminated unexpectedly.", ["Orchard Sync"]),
            new("System", "Microsoft-Windows-WindowsUpdateClient", 20, 2, now.AddHours(-20),
                "Installation Failure: Windows failed to install an update.", ["0x80070643", "Example update"]),
            new("Application", "Application Error", 1000, 2, now.AddDays(-2),
                "Faulting application name: AtlasNotes.exe", ["AtlasNotes.exe"]),
            new("System", "Microsoft-Windows-Kernel-Power", 41, 1, now.AddDays(-5),
                "The system has rebooted without cleanly shutting down first."),
        ];
    }

    private sealed class GalleryPrograms : IProgramInventoryService
    {
        public Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<InstalledProgram>>(new[]
            {
                ("Atlas Notes", "Atlas Labs", "2.5.1", 23), ("Contoso Studio", "Contoso", "11.2.0", 40),
                ("Fabrikam Player", "Fabrikam", "4.8.2", 61), ("Litware Backup", "Litware", "7.0.4", 12),
                ("Northwind Browser", "Northwind", "145.0.1", 3), ("Orchard Sync", "Orchard", "3.0.0", 290),
                ("Proseware Mail", "Proseware", "9.1.3", 118), ("Tailspin Chat", "Tailspin Toys", "5.6.0", 75),
            }.Select(item => new InstalledProgram
            {
                Name = item.Item1, Publisher = item.Item2, DisplayVersion = item.Item3,
                InstallDate = DateTime.Today.AddDays(-item.Item4), Kind = ProgramKind.Executable,
                UninstallString = $@"C:\Program Files\{item.Item1}\uninstall.exe",
            }).ToArray());
    }

    private sealed class GalleryStartup : IStartupInventory
    {
        public Task<StartupInventoryResult> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new StartupInventoryResult(
            [
                new("demo-1", "Atlas Notes", "Atlas Labs", StartupSource.UserRun, StartupStatus.Enabled,
                    @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run", @"C:\Program Files\Atlas Notes\Atlas.exe", null, null, Fingerprint: "demo") { Impact = new(StartupImpactLevel.High, 1930.6, 19800000, 4) },
                new("demo-2", "Orchard Sync", "Orchard", StartupSource.ScheduledTask, StartupStatus.Disabled,
                    @"\Orchard\Sync", null, null, null, Fingerprint: "demo") { Impact = new(StartupImpactLevel.Medium, 110.7, 579300, 4) },
                new("demo-3", "Tailspin Chat", "Tailspin Toys", StartupSource.UserRun, StartupStatus.Enabled,
                    @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run", @"C:\Program Files\Tailspin Chat\Chat.exe", null, null, Fingerprint: "demo") { Impact = new(StartupImpactLevel.Low, 64.8, 109000, 4) },
                new("demo-4", "Litware Backup", "Litware", StartupSource.ScheduledTask, StartupStatus.Enabled,
                    @"\Litware\Backup", @"C:\Program Files\Litware Backup\Backup.exe", null, null, Fingerprint: "demo"),
            ], []));
    }

    // Standard-mode view of the eligible services: present, with the expected Windows image, needing elevation.
    private sealed class GalleryServices : IServiceInventoryPlatform
    {
        public ServiceReading Read(string name) => new(name,
            name is "DiagTrack" or "Spooler" or "WSearch" or "SysMain" ? ServiceRunState.Running : ServiceRunState.Stopped,
            name is "DiagTrack" or "Spooler" or "SysMain" ? ServiceStartMode.Automatic : ServiceStartMode.Manual);
        public ServiceSnapshot? Query(string name) => new(0x20, Path.Combine(Environment.SystemDirectory, name switch
        {
            "Spooler" => "spoolsv.exe", "WSearch" => "SearchIndexer.exe", _ => "svchost.exe",
        }) + " -k demo", name is "DiagTrack" or "Spooler" or "SysMain" ? 2u : 3u, false, false);
        public ManagementAuthority ReadAuthority() => ManagementAuthority.Local;
        public bool? LocalServicePolicy(string name) => false;
        public OperationAccess ChangeAccess(string name) => OperationAccess.RequiresElevation;
    }

    private sealed class DemoDetection : IEssentialInstallationService
    {
        public Task<IReadOnlyDictionary<string, EssentialDetection>> DetectAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyDictionary<string, EssentialDetection>>(new Dictionary<string, EssentialDetection>
            {
                ["directx"] = new(EssentialState.Installed),
            });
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
