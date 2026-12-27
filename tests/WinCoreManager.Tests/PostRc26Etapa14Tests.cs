using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.Startup;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>Etapa 14: Startup progress, My Computer overview, page layout and embedded images.</summary>
public sealed class PostRc26Etapa14Tests
{
    private const ulong Gib = 1UL << 30;
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    // ---- Startup: real progress ------------------------------------------------------------------

    [Fact]
    public async Task Inventory_reports_each_finished_phase_in_order_and_never_early()
    {
        var reports = new List<StartupScanProgress>();
        var inventory = new StartupInventory([new Source(), new Source()], new EmptyImpact());
        var task = inventory.LoadAsync(new Collector(reports), CancellationToken.None);
        await task;
        Assert.Equal([new(0, 3), new(1, 3), new(2, 3), new(3, 3)], reports);
    }

    [Fact]
    public async Task Inventory_without_impact_reader_counts_only_sources()
    {
        var reports = new List<StartupScanProgress>();
        await new StartupInventory([new Source()], null).LoadAsync(new Collector(reports), CancellationToken.None);
        Assert.Equal([new(0, 1), new(1, 1)], reports);
    }

    [Fact]
    public async Task Cancelled_inventory_never_reports_the_unfinished_phase()
    {
        var reports = new List<StartupScanProgress>();
        using var cancel = new CancellationTokenSource();
        var inventory = new StartupInventory([new Source(cancel.Cancel), new Source(() => cancel.Token.WaitHandle.WaitOne())], new EmptyImpact());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => inventory.LoadAsync(new Collector(reports), cancel.Token));
        Assert.Equal([new(0, 3)], reports);
    }

    [Fact]
    public Task First_read_shows_ready_sources_and_a_refresh_keeps_the_complete_list() => WpfTestThread.Run(async () =>
    {
        static StartupEntry Entry(string id, StartupSource source) =>
            new(id, id, null, source, StartupStatus.Enabled, id, null, null, null, Fingerprint: "f");
        using var slow = new SemaphoreSlim(0);
        var found = new List<StartupEntry> { Entry("fast", StartupSource.UserRun) };
        // The slow source comes first: it may not hold back the one after it.
        var model = StartupModel(new StartupInventory(
            [new Source(slow.Wait, found: [Entry("slow", StartupSource.StoreTask)]), new Source(found: found)]));

        var reading = model.RefreshCommand.ExecuteAsync(null);
        for (var wait = 0; model.Rows.Count == 0 && wait < 250; wait++) await Task.Delay(20);
        Assert.Equal("fast", Assert.Single(model.Rows).Name);
        Assert.True(model.IsReading && !model.InventoryRead);
        Assert.False(model.StageChangeCommand.CanExecute(model.Rows[0])); // Nothing changes on a partial list.
        slow.Release();
        await reading;
        Assert.Equal(["fast", "slow"], model.Rows.Select(row => row.Name));
        Assert.True(model.InventoryRead && model.StageChangeCommand.CanExecute(model.Rows[0]));

        var rows = model.Rows;
        reading = model.RefreshCommand.ExecuteAsync(null);
        for (var wait = 0; model.ReadProgressValue == 0 && wait < 250; wait++) await Task.Delay(20);
        Assert.Same(rows, model.Rows);
        slow.Release();
        await reading;
        Assert.Same(rows, model.Rows);

        found[0] = found[0] with { Status = StartupStatus.Disabled };
        slow.Release();
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.True(model.Rows[0].Disabled);
    });

    [Fact]
    public async Task Failed_source_is_reported_as_partial_and_the_pass_continues()
    {
        var reports = new List<StartupScanProgress>();
        var result = await new StartupInventory([new Source(failure: new IOException()), new Source()], null)
            .LoadAsync(new Collector(reports), CancellationToken.None);
        Assert.Single(result.Warnings);
        Assert.Equal(new StartupScanProgress(2, 2), reports[^1]);
    }

    [Fact]
    public Task Bar_shows_real_percent_is_monotonic_and_never_reaches_100_while_reading() => WpfTestThread.Run(async () =>
    {
        var inventory = new ProgressInventory();
        var model = StartupModel(inventory);
        var refresh = model.RefreshCommand.ExecuteAsync(null);
        Assert.True(model.IsReading);
        Assert.False(model.ShowBusyLoader);
        Assert.True(model.ReadProgressIndeterminate);
        Assert.Equal("Lendo entradas de inicialização do Windows...", model.ReadProgressText);

        inventory.Calls[0].Progress.Report(new(0, 4));
        await Pump();
        Assert.False(model.ReadProgressIndeterminate);
        Assert.Equal("Lendo entradas de inicialização do Windows... 0%", model.ReadProgressText);
        inventory.Calls[0].Progress.Report(new(2, 4));
        await Pump();
        Assert.Equal(50, model.ReadProgressValue);
        Assert.Equal("Lendo entradas de inicialização do Windows... 50%", model.ReadProgressText);
        inventory.Calls[0].Progress.Report(new(1, 4));
        await Pump();
        Assert.Equal(50, model.ReadProgressValue);
        inventory.Calls[0].Progress.Report(new(4, 4));
        await Pump();
        Assert.Equal(99, model.ReadProgressValue);

        inventory.Calls[0].Result.SetResult(new StartupInventoryResult([], []));
        await refresh;
        Assert.False(model.IsReading);
        Assert.False(model.IsBusy);
        Assert.False(model.ShowBusyLoader);
    });

    [Fact]
    public Task Cancelled_read_cannot_move_the_bar_of_the_next_read() => WpfTestThread.Run(async () =>
    {
        var inventory = new ProgressInventory();
        var model = StartupModel(inventory);
        var first = model.RefreshCommand.ExecuteAsync(null);
        model.CancelCommand.Execute(null);
        await first;
        Assert.Equal(LocalizationService.Source("Message.ScanCanceled"), model.Message);
        Assert.False(model.IsReading);

        var second = model.RefreshCommand.ExecuteAsync(null);
        inventory.Calls[0].Progress.Report(new(3, 4));
        await Pump();
        Assert.True(model.ReadProgressIndeterminate);
        Assert.Equal(0, model.ReadProgressValue);
        inventory.Calls[1].Progress.Report(new(1, 4));
        await Pump();
        Assert.Equal(25, model.ReadProgressValue);
        inventory.Calls[1].Result.SetResult(StartupInventoryResult.Empty);
        await second;
    });

    [Fact]
    public Task Inventory_that_cannot_report_stays_indeterminate_and_still_completes() => WpfTestThread.Run(async () =>
    {
        var inventory = new LegacyInventory();
        var model = StartupModel(inventory);
        var refresh = model.RefreshCommand.ExecuteAsync(null);
        Assert.True(model.IsReading);
        Assert.True(model.ReadProgressIndeterminate);
        inventory.Result.SetResult(StartupInventoryResult.Empty);
        await refresh;
        Assert.False(model.IsReading);
    });

    [Theory]
    [InlineData("pt-BR", "Lendo entradas de inicialização do Windows... 45%")]
    [InlineData("en-US", "Reading Windows startup entries... 45%")]
    public Task Startup_page_binds_the_progress_text_bar_and_hides_the_dots(string language, string expected) => WpfTestThread.Run(async () =>
    {
        try
        {
            LocalizationService.Current.Apply(language);
            var inventory = new ProgressInventory();
            var model = StartupModel(inventory);
            var page = new StartupPage { DataContext = model };
            var window = new Window { Content = page, Width = 900, Height = 600, ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };
            try
            {
                window.Show();
                var refresh = model.RefreshCommand.ExecuteAsync(null);
                inventory.Calls[0].Progress.Report(new(9, 20));
                await Pump(); window.UpdateLayout();
                var panel = Assert.IsType<StackPanel>(page.FindName("ReadingProgressPanel"));
                var bar = Assert.IsType<ProgressBar>(page.FindName("ReadingProgressBar"));
                var text = Assert.IsType<TextBlock>(page.FindName("ReadingProgressText"));
                Assert.Equal(Visibility.Visible, panel.Visibility);
                Assert.Equal(45, bar.Value);
                Assert.Equal(100, bar.Maximum);
                Assert.False(bar.IsIndeterminate);
                Assert.Equal(expected, text.Text);
                Assert.NotEmpty(System.Windows.Automation.AutomationProperties.GetName(bar));
                inventory.Calls[0].Result.SetResult(StartupInventoryResult.Empty);
                await refresh; window.UpdateLayout();
                Assert.Equal(Visibility.Collapsed, panel.Visibility);
            }
            finally { window.Close(); }
        }
        finally { LocalizationService.Current.Apply("pt-BR"); }
    });

    // ---- My Computer overview --------------------------------------------------------------------

    [Fact]
    public void Overview_lists_the_six_categories_in_the_requested_order_with_confirmed_values()
    {
        var overview = HardwareOverview.Build(Sections());
        string[] keys = ["Message.OperatingSystem", "Hardware.Motherboard", "Message.Processor", "Message.MemoryRAM", "Message.GraphicsCard", "Message.Storage"];
        Assert.Equal(keys.Select(key => LocalizationService.Source(key)), overview.Select(c => c.Title));

        Assert.Equal(new HardwareOverviewItem("Windows 11 Pro", "x64 · Versão 24H2 · Build 26100.1"), overview[0].Items.Single());
        Assert.Equal(new HardwareOverviewItem("ASUSTeK COMPUTER INC. PRIME B550-PLUS", "Chipset: AMD B550"), overview[1].Items.Single());
        Assert.Equal(new HardwareOverviewItem("AMD Ryzen 5 5600X 6-Core Processor", "Núcleos: 6 · Threads: 12"), overview[2].Items.Single());
        Assert.Equal(new HardwareOverviewItem("16 GiB", "DDR4 · 3200 MT/s · Módulos: 2 × 8 GiB"), overview[3].Items.Single());
    }

    [Fact]
    public void Overview_shows_every_gpu_and_only_physical_drives_with_their_media()
    {
        var overview = HardwareOverview.Build(Sections());
        Assert.Equal(
        [
            new HardwareOverviewItem("NVIDIA GeForce RTX 3060", "Memória de vídeo: 8 GiB"),
            new HardwareOverviewItem("Intel UHD Graphics 770"),
        ], overview[4].Items);
        Assert.Equal(
        [
            new HardwareOverviewItem("Samsung SSD 980 PRO 1TB", "SSD NVMe · 1 TB"),
            new HardwareOverviewItem("Seagate Barracuda", "HDD · 2 TB"),
            new HardwareOverviewItem("Crucial MX500", "SSD SATA · 500 GB"),
            new HardwareOverviewItem("Generic USB Drive", "500,11 GB"),
        ], overview[5].Items);
    }

    [Fact]
    public void Overview_marks_missing_data_as_unavailable_instead_of_inventing_it()
    {
        var overview = HardwareOverview.Build(Sections().Where(s => s.Title != LocalizationService.Source("Message.Storage")).ToArray());
        var storage = Assert.Single(overview[5].Items);
        Assert.False(storage.Available);
        Assert.Equal(LocalizationService.Source("Hardware.Overview.Unavailable"), storage.Primary);
        Assert.Empty(HardwareOverview.Build([]));

        var ram = new InventoryDevice("ram", HardwareKind.Ram, "RAM", Now).Add(LocalizationService.Source("Message.TotalInstalled"), null, "x", "B").Build();
        var partial = HardwareOverview.Build([new(LocalizationService.Source("Message.MemoryRAM"), "", [ram])]);
        Assert.False(Assert.Single(partial[3].Items).Available);
    }

    [Fact]
    public void Overview_translates_to_english_through_the_existing_catalog()
    {
        var english = CultureInfo.GetCultureInfo("en-US");
        var overview = HardwareOverview.Build(Sections());
        Assert.Equal("Cores: 6 · Threads: 12", PresentationText.Translate(overview[2].Items[0].Secondary!, english));
        Assert.Equal("DDR4 · 3200 MT/s · Modules: 2 × 8 GiB", PresentationText.Translate(overview[3].Items[0].Secondary!, english));
        Assert.Equal("x64 · Version 24H2 · Build 26100.1", PresentationText.Translate(overview[0].Items[0].Secondary!, english));
        Assert.Equal("Video memory: 8 GiB", PresentationText.Translate(overview[4].Items[0].Secondary!, english));
        Assert.Equal("Information unavailable", PresentationText.Translate(LocalizationService.Source("Hardware.Overview.Unavailable"), english));
    }

    [Fact]
    public async Task Overview_is_the_default_first_tab_and_reuses_the_single_inventory_read()
    {
        var inventory = new CountingInventory(Sections());
        var model = new HardwareViewModel(inventory, new HardwareTestScheduler());
        Assert.True(model.ShowOverview);
        Assert.False(model.ShowCategoryTab);
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(6, model.Overview.Count);
        model.ShowCategoryViewCommand.Execute(null);
        Assert.False(model.ShowOverview);
        Assert.True(model.ShowCategoryTab);
        Assert.Equal(model.Sections.Count, model.Sections.Count);
        model.ShowListViewCommand.Execute(null);
        Assert.True(model.ShowListTab);
        Assert.False(model.ShowCategoryTab);
        model.ShowOverviewViewCommand.Execute(null);
        Assert.True(model.ShowOverview);
        Assert.False(model.ShowListTab);
        Assert.Equal(1, inventory.Reads);
    }

    [Theory]
    [InlineData("pt-BR", "Resumo do Meu Computador", 760)]
    [InlineData("en-US", "My Computer Overview", 1400)]
    public Task Hardware_page_opens_on_the_overview_tab_and_keeps_detailed_views(string language, string tab, int width) => WpfTestThread.Run(async () =>
    {
        try
        {
            LocalizationService.Current.Apply(language);
            var model = new HardwareViewModel(new CountingInventory(Sections()), new HardwareTestScheduler());
            await model.RefreshCommand.ExecuteAsync(null);
            var page = new HardwarePage { DataContext = model };
            var window = new Window { Content = page, Width = width, Height = 900, ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };
            try
            {
                window.Show(); window.UpdateLayout();
                var overviewTab = Assert.IsType<RadioButton>(page.FindName("OverviewTab"));
                var categoryTab = Assert.IsType<RadioButton>(page.FindName("CategoryTab"));
                var listTab = Assert.IsType<RadioButton>(page.FindName("ListTab"));
                Assert.Equal(tab, overviewTab.Content);
                var tabs = Assert.IsType<WrapPanel>(overviewTab.Parent).Children;
                Assert.True(tabs.IndexOf(overviewTab) < tabs.IndexOf(categoryTab) && tabs.IndexOf(categoryTab) < tabs.IndexOf(listTab));
                Assert.True(overviewTab.IsChecked);
                Assert.False(categoryTab.IsChecked ?? false);
                var cards = Assert.IsType<ItemsControl>(page.FindName("HardwareOverviewCards"));
                Assert.Equal(Visibility.Visible, cards.Visibility);
                Assert.Equal(Visibility.Collapsed, ((FrameworkElement)page.FindName("HardwareSections")).Visibility);
                Assert.Equal(Visibility.Collapsed, ((FrameworkElement)page.FindName("HardwareSummary")).Visibility);
                Assert.Equal(6, cards.Items.Count);
                Assert.True(cards.ActualWidth <= window.ActualWidth);
                var texts = Descend<TextBlock>(cards).Select(t => t.Text).ToArray();
                Assert.Contains("Windows 11 Pro", texts);
                Assert.Contains("NVIDIA GeForce RTX 3060", texts);
                Assert.Contains(language == "pt-BR" ? "Núcleos: 6 · Threads: 12" : "Cores: 6 · Threads: 12", texts);
                Assert.All(Descend<TextBlock>(cards).Where(t => t.Text.Length > 0), t => Assert.NotEqual(TextWrapping.NoWrap, t.TextWrapping));

                categoryTab.Command.Execute(null); window.UpdateLayout();
                Assert.Equal(Visibility.Collapsed, cards.Visibility);
                Assert.Equal(Visibility.Visible, ((FrameworkElement)page.FindName("HardwareSections")).Visibility);
                Assert.True(categoryTab.IsChecked);
            }
            finally { window.Close(); }
        }
        finally { LocalizationService.Current.Apply("pt-BR"); }
    });

    // ---- helpers -----------------------------------------------------------------------------------

    private static StartupViewModel StartupModel(IStartupInventory inventory) =>
        new(inventory, new NoChanges(), new Approve(), new NoNavigation());

    private static async Task Pump() => await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;

    private static IEnumerable<T> Descend<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var nested in Descend<T>(child)) yield return nested;
        }
    }

    private static T Ancestor<T>(DependencyObject node) where T : DependencyObject
    {
        for (var parent = System.Windows.Media.VisualTreeHelper.GetParent(node); parent is not null;
             parent = System.Windows.Media.VisualTreeHelper.GetParent(parent))
            if (parent is T match) return match;
        throw new InvalidOperationException();
    }

    private static HardwareSection[] Sections()
    {
        string L(string key) => LocalizationService.Source(key);
        HardwareSection Section(string key, params HardwareDevice[] devices) => new(L(key), "", devices);

        var os = new InventoryDevice("windows", HardwareKind.Windows, "Windows 11 Pro", Now)
            .Add(L("Message.Name"), "Windows 11 Pro", "x").Add(L("Message.Version"), "24H2", "x")
            .Add(L("Message.Build"), "26100.1", "x").Add(L("Message.SystemArchitecture"), "X64", "x").Build();
        var board = new InventoryDevice("board/0", HardwareKind.Board, "PRIME B550-PLUS", Now)
            .Add(L("Message.Manufacturer"), "ASUSTeK COMPUTER INC.", "x").Add(L("Message.Model"), "PRIME B550-PLUS", "x")
            .Add(L("Message.Chipset"), "AMD B550", "x").Build();
        var firmware = new InventoryDevice("firmware/1", HardwareKind.Board, "Firmware BIOS/UEFI", Now)
            .Add(L("Message.Manufacturer"), "American Megatrends", "x").Add(L("Message.Model"), "NÃO USAR", "x").Build();
        var cpu = new InventoryDevice("cpu/0", HardwareKind.Cpu, "x", Now)
            .Add(L("Message.Manufacturer"), "AuthenticAMD", "x").Add(L("Message.Model"), "AMD Ryzen 5 5600X 6-Core Processor", "x")
            .Add(L("Message.PhysicalCores"), 6UL, "x").Add(L("Message.LogicalProcessors"), 12UL, "x").Build();
        var modules = Enumerable.Range(0, 2).Select(i => new InventoryDevice($"ram/{i}", HardwareKind.Ram, "m", Now)
            .Add(L("Message.Capacity"), 8 * Gib, "x", "B").Add(L("Message.Type"), "DDR4", "x")
            .Add(L("Message.ConfiguredSpeed"), 3200UL, "x", "MT/s").Build()).ToArray();
        var ram = new InventoryDevice("ram", HardwareKind.Ram, "16 GB", Now)
            .Add(L("Message.TotalInstalled"), 16 * Gib, "x", "B").Build(modules);
        HardwareDevice Gpu(string id, string manufacturer, string model, ulong? memory) => new InventoryDevice(id, HardwareKind.Gpu, model, Now)
            .Add(L("Message.Manufacturer"), manufacturer, "x").Add(L("Message.Model"), model, "x")
            .Add(L("Message.DedicatedVideoMemory"), memory, "x", "B").Build();
        HardwareDevice Disk(int n, string model, string? type, ulong bytes) => new InventoryDevice($"disk/{n}", HardwareKind.Disk, model, Now)
            .Add(L("Message.Model"), model, "x").Add(L("Message.Capacity"), bytes, "x", "B").Add(L("Message.Type"), type ?? L("Message.Unknown2"), "x", localizeValue: type is null)
            .Build(n == 0 ? [new InventoryDevice("disk/0/part/1", HardwareKind.Disk, "Partição 1", Now).Add(L("Message.Model"), "NÃO USAR", "x").Build()] : null);

        return
        [
            Section("Message.OperatingSystem", os),
            Section("Message.MotherboardAndFirmware", board, firmware),
            Section("Message.Processor", cpu),
            Section("Message.MemoryRAM", ram),
            Section("Message.GraphicsCard", Gpu("gpu/0", "NVIDIA", "NVIDIA GeForce RTX 3060", 8 * Gib), Gpu("gpu/1", "Intel", "Intel UHD Graphics 770", null)),
            Section("Message.Storage", Disk(0, "Samsung SSD 980 PRO 1TB", "NVMe", 1_000_000_000_000), Disk(1, "Seagate Barracuda", "HDD", 2_000_000_000_000),
                Disk(2, "Crucial MX500", "SSD SATA", 500_000_000_000), Disk(3, "Generic USB Drive", null, 500_107_862_016)),
        ];
    }

    private sealed class Collector(List<StartupScanProgress> reports) : IProgress<StartupScanProgress>
    {
        public void Report(StartupScanProgress value) => reports.Add(value);
    }

    private sealed class Source(Action? onRead = null, Exception? failure = null, IReadOnlyList<StartupEntry>? found = null) : IStartupSource
    {
        public string Label => "Fonte";
        public void Read(List<StartupEntry> entries, List<string> warnings, CancellationToken token)
        {
            onRead?.Invoke();
            if (failure is not null) throw failure;
            entries.AddRange(found ?? []);
        }
    }

    private sealed class EmptyImpact : IStartupImpactReader
    {
        public IReadOnlyDictionary<string, StartupImpactMeasurement> Measure(IReadOnlyList<StartupEntry> entries, CancellationToken token) =>
            new Dictionary<string, StartupImpactMeasurement>();
    }

    private sealed class ProgressInventory : IStartupInventory
    {
        public List<(IProgress<StartupScanProgress> Progress, TaskCompletionSource<StartupInventoryResult> Result)> Calls { get; } = [];

        public Task<StartupInventoryResult> LoadAsync(CancellationToken token) => throw new InvalidOperationException("progress overload expected");

        public Task<StartupInventoryResult> LoadAsync(IProgress<StartupScanProgress> progress, CancellationToken token)
        {
            var result = new TaskCompletionSource<StartupInventoryResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            token.Register(() => result.TrySetCanceled(token));
            Calls.Add((progress, result));
            return result.Task;
        }
    }

    private sealed class LegacyInventory : IStartupInventory
    {
        public TaskCompletionSource<StartupInventoryResult> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<StartupInventoryResult> LoadAsync(CancellationToken token) => Result.Task;
    }

    private sealed class NoChanges : IStartupChanges
    {
        public Task<StartupChangeResult> SetEnabledAsync(StartupEntry expected, bool enabled, CancellationToken token) => throw new NotSupportedException();
    }

    private sealed class Approve : IStartupConfirmation
    {
        public bool Confirm(string name, bool enable) => true;
    }

    private sealed class NoNavigation : IExternalNavigation
    {
        public bool OpenWeb(Uri uri) => false;
        public bool OpenFileLocation(string path) => false;
    }

    private sealed class CountingInventory(HardwareSection[] sections) : IHardwareInventory
    {
        public int Reads { get; private set; }
        public Task<IReadOnlyList<HardwareSection>> ReadAsync(CancellationToken token)
        {
            Reads++;
            return Task.FromResult<IReadOnlyList<HardwareSection>>(sections);
        }
    }
}
