using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Controls;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed class HardwareReportTests
{
    [Fact]
    public void Presentation_translates_report_feedback_and_chipset_values_in_english()
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        foreach (var key in new[] { "Hardware.Motherboard", "Hardware.ChipsetUnidentified", "Hardware.ChipsetAmdPromontory21",
            "Hardware.ReportSaved", "Hardware.ReportAccessDenied", "Hardware.ReportWriteFailed" })
            Assert.Equal(LocalizationService.Resources.GetString(key, culture),
                PresentationText.Translate(LocalizationService.Source(key), culture));
    }

    [Fact]
    public Task Inventory_order_is_shared_by_category_and_expanded_list() => WpfTestThread.Run(async () =>
    {
        var vm = new HardwareViewModel(new HardwareInventory(new OrderedProvider("Message.OperatingSystem"),
            new OrderedProvider("Message.MotherboardAndFirmware"), new OrderedProvider("Message.Processor"),
            new OrderedProvider("Message.GraphicsCard"), new OrderedProvider("Message.MemoryRAM"),
            new OrderedProvider("Message.Storage"), new Complementary()), new HardwareTestScheduler());
        var page = new HardwarePage { DataContext = vm };
        // Shown: the full list receives its items when first displayed.
        var window = new System.Windows.Window { Content = page, Width = 1000, Height = 800, ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };
        window.Show();
        try
        {
        await vm.RefreshCommand.ExecuteAsync(null);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var sections = Assert.IsType<ItemsControl>(page.FindName("HardwareSections"));
        var fullList = Assert.IsType<ItemsControl>(page.FindName("HardwareFullList"));
        var categoryOrder = new[] { "Sistema Operacional", "Processador", "Placa-mãe e firmware",
            "Placa de vídeo", "Memória RAM", "Armazenamento", "Rede", "Monitores", "Áudio", "Bateria" };
        static string[] Titles(ItemsControl view) => view.Items.Cast<HardwareSection>().Select(section => section.Title).ToArray();

        Assert.Equal(categoryOrder, Titles(sections));
        Assert.Empty(fullList.Items);
        vm.ShowListViewCommand.Execute(null);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal([..categoryOrder[..2], "Placa-mãe", "BIOS/UEFI", ..categoryOrder[3..]], Titles(fullList));
        Assert.Equal(Titles(fullList).Length, Titles(fullList).Distinct().Count());
        vm.ShowCategoryViewCommand.Execute(null);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal(categoryOrder, Titles(sections));
        Assert.True(Assert.IsType<Button>(page.FindName("SensorsButton")).IsEnabled);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData("pt-BR", "Placa-mãe", "Placa de vídeo", "11,64 GiB", "488,76 MiB", "Sem leitura", "Acesso restrito", "Módulo 2", "Unidade 2")]
    [InlineData("en-US", "Motherboard", "Graphics card", "11.64 GiB", "488.76 MiB", "No reading", "Restricted access", "Module 2", "Drive 2")]
    public void Export_formats_the_allowlist_and_handles_partial_inventory(
        string language, string board, string gpu, string gigabytes, string megabytes, string unknown, string restricted, string module, string drive)
    {
        var vm = new HardwareViewModel(new CountingInventory(), new HardwareTestScheduler()) { Sections = Fixture() };
        var text = HardwareReport.Render(vm.FullListSections, CultureInfo.GetCultureInfo(language));

        Assert.Contains("WinCore Manager", text);
        var version = typeof(HardwareReport).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
        Assert.NotNull(version);
        Assert.Contains(version.InformationalVersion.Split('+')[0], text);
        Assert.True(text.IndexOf(board, StringComparison.Ordinal) >= 0);
        Assert.True(text.IndexOf(board, StringComparison.Ordinal) < text.IndexOf(gpu, StringComparison.Ordinal));
        Assert.Contains(gigabytes, text);
        Assert.Contains(megabytes, text);
        Assert.Contains(unknown, text);
        Assert.Contains(restricted, text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(module, text);
        Assert.Contains(drive, text);
        Assert.Contains("GPU Fixture β", text);
        Assert.Contains("Drive Fixture æ", text);
        Assert.Contains("1.2.3.4", text);
        Assert.All(new[] { "SERIAL-LOCAL", "PRODUCT-KEY", "LICENSE-LOCAL", "USER-LOCAL", "HOST-LOCAL", "SECRET-TOKEN",
            "00:11:22:33:44:55", "192.0.2.81", "12345678-1234-1234-1234-123456789abc", "PRIVATE-PATH",
            "PCI-ID-PRIVATE", "INSTANCE-ID", "HIDDEN-SUMMARY", "Message.", "Hardware.", "ReadingState.", "Activation", "Ativação" },
            candidate => Assert.DoesNotContain(candidate, text, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public Task Export_uses_one_snapshot_and_never_picks_a_path_while_loading() => WpfTestThread.Run(async () =>
    {
        var inventory = new CountingInventory { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var vm = new HardwareViewModel(inventory, new HardwareTestScheduler());
        var load = vm.RefreshCommand.ExecuteAsync(null);
        Assert.True(vm.IsReading);
        Assert.False(vm.CanExport);
        var openedWhileLoading = false;
        await vm.ExportAsync((_, _) => { openedWhileLoading = true; return null; });
        Assert.False(openedWhileLoading);
        inventory.Gate.SetResult();
        await load;
        Assert.True(vm.CanExport);
        var pickerCalls = 0;
        await vm.ExportAsync((name, filter) =>
        {
            pickerCalls++;
            Assert.Equal("WinCoreManager-Hardware.txt", name);
            Assert.Contains("*.txt", filter);
            var dialog = HardwarePage.CreateReportDialog(name, filter);
            Assert.True(dialog.OverwritePrompt);
            Assert.True(dialog.AddExtension);
            Assert.True(dialog.CheckPathExists);
            Assert.Equal("txt", dialog.DefaultExt);
            Assert.False(vm.CanExport);
            return null;
        });
        Assert.Equal(1, pickerCalls);
        Assert.Equal(1, inventory.ReadCount);
        Assert.True(vm.CanExport);
        Assert.Null(vm.ExportStatus);
    });

    [Fact]
    public Task Writes_utf8_unicode_and_protects_existing_files() => WpfTestThread.Run(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("wincore-report-fixture-");
        var path = Path.Combine(directory.FullName, "Inventário – revisão.txt");
        var locked = Path.Combine(directory.FullName, "arquivo-em-uso.txt");
        try
        {
            var inventory = new CountingInventory();
            var sounds = new StableEtapa09eTests.CountingSounds();
            var vm = new HardwareViewModel(inventory, new HardwareTestScheduler(), sounds: sounds);
            await vm.RefreshCommand.ExecuteAsync(null);
            File.WriteAllText(path, "fixture anterior");
            await vm.ExportAsync((_, _) => null); // Native dialog rejected or cancelled.
            Assert.Null(vm.ExportStatus);
            Assert.Equal("fixture anterior", File.ReadAllText(path));
            await vm.ExportAsync((_, _) => new(path, false)); // File appeared before the commit of the report.
            Assert.Equal(LocalizationService.Source("Hardware.ReportWriteFailed"), vm.ExportStatus);
            Assert.Equal(0, sounds.Completions);
            Assert.Equal("fixture anterior", File.ReadAllText(path));
            var displayed = vm.Sections;
            await vm.ExportAsync((_, _) =>
            {
                vm.Sections = [];
                LocalizationService.Current.Apply(LocalizationService.English);
                return new(path, true);
            });
            var saved = File.ReadAllBytes(path);
            Assert.False(saved.AsSpan().StartsWith(Encoding.UTF8.Preamble));
            var content = new UTF8Encoding(false, true).GetString(saved);
            Assert.Contains("Informações de hardware", content);
            Assert.Contains("Revisão provisória", content);
            Assert.Equal(LocalizationService.Source("Hardware.ReportSaved"), vm.ExportStatus);
            Assert.Equal(1, sounds.Completions);
            vm.Sections = displayed;
            LocalizationService.Current.Apply(LocalizationService.Portuguese);

            await vm.ExportAsync((_, _) => new(Path.Combine(directory.FullName, "inexistente", "teste.txt"), false));
            Assert.Equal(LocalizationService.Source("Hardware.ReportWriteFailed"), vm.ExportStatus);
            using (var handle = new FileStream(locked, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                handle.WriteByte(42);
                await vm.ExportAsync((_, _) => new(locked, true));
                Assert.Contains(vm.ExportStatus, new[] { LocalizationService.Source("Hardware.ReportWriteFailed"),
                    LocalizationService.Source("Hardware.ReportAccessDenied") });
            }
            Assert.Equal(new byte[] { 42 }, File.ReadAllBytes(locked));
            File.WriteAllText(path, "fixture protegido");
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                await vm.ExportAsync((_, _) => new(path, true));
                Assert.Equal(LocalizationService.Source("Hardware.ReportAccessDenied"), vm.ExportStatus);
                Assert.Equal("fixture protegido", File.ReadAllText(path));
            }
            finally { File.SetAttributes(path, FileAttributes.Normal); }
            await vm.ExportAsync((_, _) => throw new UnauthorizedAccessException("PRIVATE-PATH"));
            Assert.Equal(LocalizationService.Source("Hardware.ReportAccessDenied"), vm.ExportStatus);
            Assert.Equal(1, sounds.Completions);
            Assert.Empty(directory.EnumerateFiles("*.tmp"));
            Assert.Equal(1, inventory.ReadCount);
        }
        finally
        {
            File.Delete(path);
            File.Delete(locked);
            directory.Delete();
        }
    });

    private static IReadOnlyList<HardwareSection> Fixture()
    {
        HardwareDevice Make(string id, HardwareKind kind, (string Key, object? Value, string Unit)[] fields, HardwareDevice[]? children = null)
        {
            var device = new InventoryDevice(id + "/INSTANCE-ID", kind, "HOST-LOCAL", default);
            foreach (var (key, value, unit) in fields) device.Add(LocalizationService.Source(key), value, "PRIVATE-PATH", unit,
                key == "Message.FirmwareDate" ? ReadingState.Restricted : ReadingState.NoReading);
            return device.Build(children) with { StorageIdentity = "SERIAL-LOCAL" };
        }
        return
        [
            Section("Message.OperatingSystem",
                Make("os", HardwareKind.Windows, [("Message.Name", "Windows fixture", ""), ("Message.Activation", "LICENSE-LOCAL", ""),
                    ("Serial Number", "SERIAL-LOCAL", ""), ("Host Name", "HOST-LOCAL", ""), ("User", "USER-LOCAL", ""), ("Product Key", "PRODUCT-KEY", "")])),
            Section("Message.Processor", Make("cpu", HardwareKind.Cpu, [("Message.Model", "CPU fixture", ""), ("Message.PhysicalCores", 12UL, "")]),
                Make("cpu2", HardwareKind.Cpu, [("Message.Model", "CPU fixture β", "")])),
            Section("Message.MotherboardAndFirmware",
                Make("board", HardwareKind.Board, [("Message.Manufacturer", "192.0.2.81", ""), ("Message.Model", "Revisão provisória", ""),
                    ("Message.Chipset", null, ""), ("Device UUID", "12345678-1234-1234-1234-123456789abc", "")]),
                Make("firmware", HardwareKind.Board, [("Message.FirmwareVersion", "1.2.3.4", ""), ("Message.Manufacturer", "00:11:22:33:44:55", ""),
                    ("Message.FirmwareDate", null, "")])),
            Section("Message.GraphicsCard",
                Make("gpu", HardwareKind.Gpu, [("Message.Model", "GPU Fixture α", ""), ("Message.DedicatedVideoMemory", 12_500_000_000UL, "B"),
                    ("Message.PciDevice", "PCI-ID-PRIVATE", "")]),
                Make("gpu/2", HardwareKind.Gpu, [("Message.Model", "GPU Fixture β", ""), ("Message.DedicatedVideoMemory", 512_500_000UL, "B")])),
            Section("Message.MemoryRAM",
                Make("ram", HardwareKind.Ram, [("Message.TotalInstalled", 24_000_000_000UL, "B")],
                    [Make("ram1", HardwareKind.Ram, [("Message.Capacity", 12_000_000_000UL, "B")]),
                     Make("ram2", HardwareKind.Ram, [("Message.Capacity", 12_000_000_000UL, "B"), ("Slot", "SECRET-TOKEN", "")])])),
            Section("Message.Storage",
                Make("disk", HardwareKind.Disk, [("Message.Model", "Drive Fixture α", ""), ("Message.Capacity", 1_000_000_000_000UL, "B")],
                    [Make("partition", HardwareKind.Disk, [("Message.Model", "USER-LOCAL", "")])]),
                Make("disk2", HardwareKind.Disk, [("Message.Model", "Drive Fixture æ", ""), ("Message.Type", "SSD", ""),
                    ("Interface", @"C:\PRIVATE-PATH", "")])),
            new(LocalizationService.Source("Message.Network"), "192.0.2.81", [Make("network", HardwareKind.Network, [("Message.Model", "SECRET-TOKEN", "")])])
        ];
    }

    private static HardwareSection Section(string title, params HardwareDevice[] devices) =>
        new(LocalizationService.Source(title), "HIDDEN-SUMMARY", devices);

    private sealed class CountingInventory : IHardwareInventory
    {
        internal int ReadCount { get; private set; }
        internal TaskCompletionSource? Gate { get; init; }
        public async Task<IReadOnlyList<HardwareSection>> ReadAsync(CancellationToken token)
        {
            ReadCount++;
            if (Gate is not null) await Gate.Task.WaitAsync(token);
            return Fixture();
        }
    }

    private sealed class OrderedProvider(string title) : IOperatingSystemProvider, IBoardProvider, ICpuProvider,
        IGpuProvider, IRamProvider, IStorageProvider
    {
        public HardwareSection Read(CancellationToken token) => Section(title);
    }

    private sealed class Complementary : IComplementaryProvider
    {
        public IEnumerable<HardwareSection> Read(CancellationToken token) =>
            new[] { "Message.Network", "Message.Displays", "Message.Audio", "Message.Battery" }.Select(key => Section(key));
    }
}
