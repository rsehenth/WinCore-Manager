using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static void ConfigureRc20Hardware(IServiceCollection services)
    {
        services.AddSingleton<Rc20HardwareFixture>();
        services.AddSingleton<IHardwareInventory>(provider => provider.GetRequiredService<Rc20HardwareFixture>());
        services.AddSingleton<ISensorScheduler, NebulaSensors>();
        services.AddSingleton<IWindowsActivationService, NebulaActivation>();
    }

    private static async Task CaptureRc20HardwareAsync(MainWindow shell, MainViewModel main, string directory, string tag, double scale)
    {
        var fixture = App.Services.GetRequiredService<Rc20HardwareFixture>();
        var vm = main.Hardware;
        var root = (FrameworkElement)shell.Content;
        var loc = LocalizationService.Current;
        var log = new List<string> { $"{loc.CultureName}, {shell.Width}x{shell.Height} DIPs. Synthetic inventory." };
        var validation = Path.GetFullPath(Args.GetValueOrDefault("validation-out", directory));
        Directory.CreateDirectory(validation);

        main.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm)).IsSelected = true;
        await Settle(200);
        var page = Descendant<HardwarePage>(shell);
        var save = (Button)page.FindName("SaveReportButton");
        var sensors = (Button)page.FindName("SensorsButton");
        var title = (TextBlock)page.FindName("HardwareTitle");
        var scroll = (ScrollViewer)page.FindName("HardwareScroll");
        var liveStatus = (TextBlock)page.FindName("ReportStatus");

        async Task Capture(string name, FrameworkElement? target = null)
        {
            if (target is null) scroll.ScrollToTop();
            else target.BringIntoView();
            await Settle(150);
            Shot(root, Path.Combine(directory, $"{tag}-{name}.png"), scale);
            log.Add(name);
        }

        if (save.IsEnabled || save.Cursor != Cursors.Arrow || !vm.IsReading)
            throw new InvalidOperationException("Save should be unavailable during the read.");
        await Capture("01-carregando");
        fixture.Ready.TrySetResult();
        if (vm.RefreshCommand.ExecutionTask is { } pending) await pending;
        await Settle(180);
        var saveBounds = save.TransformToAncestor(page).TransformBounds(new Rect(save.RenderSize));
        var sensorsBounds = sensors.TransformToAncestor(page).TransformBounds(new Rect(sensors.RenderSize));
        if (!save.IsEnabled || !save.Focusable || save.Cursor != Cursors.Hand ||
            saveBounds.Left < 0 || saveBounds.Right > sensorsBounds.Left || sensorsBounds.Right > page.ActualWidth ||
            !Equals(save.ToolTip, loc["Hardware.ReportHint"]) || !ToolTipService.GetShowOnDisabled(save))
            throw new InvalidOperationException("Header actions are clipped, out of order, or missing accessibility affordances.");
        var label = Descendant<TextBlock>(save);
        if (label.ActualWidth < label.DesiredSize.Width - 1 || label.ActualHeight < label.DesiredSize.Height - 1 ||
            title.ActualHeight > title.FontSize * 1.65)
            throw new InvalidOperationException("The header title or export caption does not fit.");
        var foreground = ((SolidColorBrush)save.Foreground).Color;
        var background = ((SolidColorBrush)save.Background).Color;
        var contrast = Contrast(foreground, background);
        if (contrast < 4.5) throw new InvalidOperationException($"Export text contrast is {contrast:F2}:1.");
        if (!save.Focus() || !save.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) || Keyboard.FocusedElement != sensors)
            throw new InvalidOperationException("Tab from Save did not focus Sensors.");
        log.Add(FormattableString.Invariant($"header: export {saveBounds.Width:F0} DIPs, contrast {contrast:F2}:1, Tab Export -> Sensors"));
        await Capture("02-categorias");

        var board = Descendants<Expander>(page).Single(item => item.IsVisible && item.DataContext is HardwareSection section &&
            section.Title == LocalizationService.Source("Message.MotherboardAndFirmware"));
        await Capture("02b-ordem-categorias", Expand("Message.Storage"));
        board.IsExpanded = true;
        await Capture("03-placa-completa", board);

        vm.ShowListViewCommand.Execute(null);
        await Settle(160);
        var list = (ItemsControl)page.FindName("HardwareFullList");
        var titles = list.Items.Cast<HardwareSection>().Select(section => section.Title).ToArray();
        if (titles.Distinct().Count() != titles.Length ||
            Array.IndexOf(titles, LocalizationService.Source("Hardware.Motherboard")) >=
            Array.IndexOf(titles, LocalizationService.Source("Message.GraphicsCard")) ||
            AutomationProperties.GetName(Expand("Hardware.Motherboard")) != loc["Hardware.Motherboard"])
            throw new InvalidOperationException("Unexpected full inventory order.");
        await Capture("04-lista-completa");
        var gpu = Expand("Message.GraphicsCard");
        await Capture("05-multiplas-gpus", gpu);
        await Capture("06-multiplas-unidades", Expand("Message.Storage"));

        fixture.Partial = true;
        await vm.RefreshCommand.ExecuteAsync(null);
        await Settle(160);
        var partial = Expand("Hardware.Motherboard");
        if (!Descendants<TextBlock>(partial).Any(text => Equals(text.ToolTip, loc["Hardware.ChipsetUnidentified"])))
            throw new InvalidOperationException("The missing chipset tooltip did not use the interface language.");
        await Capture("07-placa-parcial", partial);

        var sample = Path.Combine(validation, $"{tag}-inventario-sintetico.txt");
        await vm.ExportAsync((_, _) => new(sample, File.Exists(sample)));
        if (vm.ExportStatus != LocalizationService.Source("Hardware.ReportSaved") || !File.Exists(sample))
            throw new InvalidOperationException("The export did not write its fixture.");
        await Capture("08-exportacao-concluida");
        if (liveStatus.Text != loc["Hardware.ReportSaved"]) throw new InvalidOperationException("The save status did not use the interface language.");
        await vm.ExportAsync((_, _) => new(Path.Combine(validation, "missing-fixture-parent", "not-written.txt"), false));
        if (vm.ExportStatus != LocalizationService.Source("Hardware.ReportWriteFailed") || fixture.ReadCount != 2)
            throw new InvalidOperationException("The write error started a scan or was not reported.");
        await Capture("09-falha-exportacao");
        if (liveStatus.Text != loc["Hardware.ReportWriteFailed"]) throw new InvalidOperationException("The error status did not use the interface language.");

        ((IInvokeProvider)new ButtonAutomationPeer(sensors).GetPattern(PatternInterface.Invoke)).Invoke();
        await Settle(220);
        if (!main.NavItems.Single(item => ReferenceEquals(item.ViewModel, main.Sensors)).IsSelected)
            throw new InvalidOperationException("The Sensors action did not navigate.");
        main.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm)).IsSelected = true;
        await Settle(180);
        if (fixture.ReadCount != 2 || !vm.ShowFullList) throw new InvalidOperationException("Navigation lost the current inventory view.");
        log.Add("Sensors navigation and return preserved the inventory and selected view.");
        await File.WriteAllLinesAsync(Path.Combine(validation, $"{tag}-visual.log"), log);

        // Category and full list keep their own cards; only the visible view counts.
        Expander Expand(string key) => Descendants<Expander>(page).Single(item => item.IsVisible &&
            item.DataContext is HardwareSection section && section.Title == LocalizationService.Source(key));
    }

    private static async Task<int> ProbeRc20HardwareAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        var wmi = new HardwareWmi();
        var adapters = new DxgiGraphicsAdapters();
        var inventory = new HardwareInventory(new WindowsOsProvider(wmi, new WindowsLicensingProvider(wmi), new WindowsFacts()),
            new WindowsBoardProvider(wmi, new WindowsSmbios()), new WindowsCpuProvider(wmi),
            new WindowsGpuProvider(wmi, adapters, new NvidiaMemoryCapacity(adapters)),
            new WindowsRamProvider(wmi, new WindowsMemoryFacts()), new WindowsStorageProvider(wmi),
            new WindowsComplementaryProvider(wmi, new WindowsDesktopDisplays()));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var sections = HardwareViewModel.ExpandSections(await inventory.ReadAsync(timeout.Token));
        var culture = CultureInfo.GetCultureInfo(Args.GetValueOrDefault("language", "pt-BR"));
        var path = Path.Combine(directory, $"inventario-real-{culture.Name}.txt");
        var report = HardwareReport.Render(sections, culture);
        await HardwareReport.SaveAsync(new(path, File.Exists(path)), report);
        var boardFields = sections.Where(section => section.Title == LocalizationService.Source("Hardware.Motherboard") ||
            section.Title == LocalizationService.Source("Hardware.Firmware"))
            .SelectMany(section => section.Devices.SelectMany(device => device.Fields.Select(field =>
                $"{section.Title} | {field.Label} | {field.Render(culture)} | {field.Source}")));
        await File.WriteAllLinesAsync(Path.Combine(directory, "inventario-real-fontes.log"), boardFields);
        return 0;
    }

    private sealed class Rc20HardwareFixture : IHardwareInventory
    {
        internal readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Partial { get; set; }
        internal int ReadCount { get; private set; }

        public async Task<IReadOnlyList<HardwareSection>> ReadAsync(CancellationToken token)
        {
            ReadCount++;
            await Ready.Task.WaitAsync(token);
            var os = Device("windows", HardwareKind.Windows, "Windows 11 Pro", ("Message.Name", "Windows 11 Pro", ""),
                ("Message.Version", "25H2", ""), ("Message.SystemArchitecture", "x64", ""), ("Message.BootMode", "UEFI", ""));
            var cpu = Device("cpu/0", HardwareKind.Cpu, "CPU A", ("Message.Model", "CPU A", ""), ("Message.PhysicalCores", 12UL, ""),
                ("Message.LogicalProcessors", 20UL, ""));
            var board = Device("board/0", HardwareKind.Board, "Orchard Atlas-640",
                ("Message.Manufacturer", "Orchard", ""), ("Message.Model", "Atlas-640", ""),
                ("Message.BoardVersion", Partial ? null : "Rev. 2.1", ""), ("Message.Chipset", Partial ? null : "Intel Z690", ""));
            var firmware = Device("firmware/0", HardwareKind.Board, "Firmware BIOS/UEFI",
                ("Message.Manufacturer", "Orchard Firmware", ""), ("Message.FirmwareVersion", "2.24", ""),
                ("Message.FirmwareDate", new DateTime(2025, 4, 18), ""));
            var gpu0 = Device("gpu/0", HardwareKind.Gpu, "GPU Atlas", ("Message.Model", "GPU Atlas", ""), ("Message.DedicatedVideoMemory", 12_500_000_000UL, "B"));
            var gpu1 = Device("gpu/1", HardwareKind.Gpu, "GPU Érable", ("Message.Model", "GPU Érable", ""), ("Message.DedicatedVideoMemory", 512_500_000UL, "B"));
            var ram = Device("ram", HardwareKind.Ram, "32 GB DDR5", ("Message.TotalInstalled", 32_000_000_000UL, "B"),
                ("Message.ModulesDetected", 2, ""), ("Message.ReportedTypes", "DDR5", "")) with
            {
                Children = Enumerable.Range(1, 2).Select(index => Device($"ram/{index}", HardwareKind.Ram, $"DIMM {index}",
                    ("Message.Capacity", 16_000_000_000UL, "B"), ("Message.Type", "DDR5", ""))).ToArray()
            };
            var disk0 = Device("disk/0", HardwareKind.Disk, "SSD Orchard", ("Message.Model", "SSD Orchard", ""),
                ("Message.Capacity", 1_000_204_886_016UL, "B"), ("Message.Type", "NVMe", ""));
            var disk1 = Device("disk/1", HardwareKind.Disk, "HDD Atlas", ("Message.Model", "HDD Atlas", ""),
                ("Message.Capacity", 750_156_374_016UL, "B"), ("Message.Type", "HDD", ""));
            return [Section("Message.OperatingSystem", os), Section("Message.Processor", cpu),
                Section("Message.MotherboardAndFirmware", board, firmware), Section("Message.GraphicsCard", gpu0, gpu1),
                Section("Message.MemoryRAM", ram), Section("Message.Storage", disk0, disk1)];
        }

        private static HardwareDevice Device(string id, HardwareKind kind, string name, params (string Key, object? Value, string Unit)[] fields)
        {
            var device = new InventoryDevice(id, kind, PublicName(name), DateTimeOffset.Now);
            foreach (var (key, value, unit) in fields)
            {
                var source = key == "Message.Chipset" && value is null
                    ? LocalizationService.Source("Hardware.ChipsetUnidentified") : "Fixture";
                device.Add(LocalizationService.Source(key), value is string text ? PublicName(text) : value,
                    Args.ContainsKey("readme") && source == "Fixture" ? "Demo" : source, unit);
            }
            return device.Build();
        }

        // README screenshots only: neutral product names instead of the layout-test ones.
        private static string PublicName(string name) => !Args.ContainsKey("readme") ? name : name switch
        {
            "CPU A" => "Example CPU 12-core", "GPU Atlas" => "Example GPU 12 GB", "GPU Érable" => "Example integrated GPU",
            "SSD Orchard" => "Example NVMe 1 TB", "HDD Atlas" => "Example HDD 750 GB", "Orchard Atlas-640" => "Example Z690 board",
            "Atlas-640" => "Example Z690 board", "Orchard" => "Contoso", "Orchard Firmware" => "Contoso Firmware", _ => name,
        };

        private static HardwareSection Section(string key, params HardwareDevice[] devices) =>
            InventoryText.Section(LocalizationService.Source(key), devices, ReadingState.Available);
    }
}
