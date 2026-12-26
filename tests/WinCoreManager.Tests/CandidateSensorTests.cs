using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using static WinCoreManager.Tests.HardwareInventoryTests;

namespace WinCoreManager.Tests;

public sealed class CandidateSensorTests
{
    [Fact]
    public void Nvme_smart_supplies_temperature_and_physical_fallback_requires_an_unambiguous_match()
    {
        var wmi = new TestHardwareWmi();
        wmi.Add("MSFT_Disk",
            R(("Number", 7), ("Size", 1000UL), ("BusType", 17), ("SerialNumber", "INTERNAL-7"), ("HealthStatus", 0)) with { Path = "logical-7" },
            R(("Number", 8), ("Size", 1000UL), ("BusType", 11), ("SerialNumber", "INTERNAL-8"), ("HealthStatus", 0)) with { Path = "logical-8" });
        wmi.Add("MSFT_PhysicalDisk",
            R(("Size", 1000UL), ("SerialNumber", "INTERNAL-7")) with { Path = "physical-7" },
            R(("Size", 1000UL), ("SerialNumber", "INTERNAL-8")) with { Path = "physical-one" },
            R(("Size", 1000UL), ("SerialNumber", "INTERNAL-8")) with { Path = "physical-two" });
        wmi.Links["physical-7"] = new(ReadingState.Available, [R(("PowerOnHours", 43UL))]);
        wmi.Links["physical-one"] = new(ReadingState.Available, [R(("Temperature", 88))]);
        wmi.Add("Win32_PerfFormattedData_PerfDisk_PhysicalDisk",
            R(("Name", "7 C:"), ("PercentIdleTime", 25UL), ("DiskReadBytesPersec", 4096UL)));
        var probe = new NvmeProbe();
        using var provider = new StorageSensors(wmi, new MissingTemperature(), probe);
        var batch = provider.Read(default);

        var nvme = Assert.Single(batch.Groups, group => group.Id == "disk/7");
        Assert.Equal(7U, probe.Number);
        Assert.Equal("Attention", nvme.Condition);
        Assert.Contains(nvme.Readings, field => field.Unit == "°C" && Equals(field.Value, 46d) && field.Source == WindowsSmart.NvmeSource);
        Assert.Contains(nvme.Readings, field => field.Unit == "h" && Equals(field.Value, 43d));
        Assert.DoesNotContain(nvme.Readings, field => field.Source == WindowsSmart.NvmeSource && field.Unit == "h");
        Assert.Contains(nvme.Readings, field => field.Unit == "%" && Equals(field.Value, 75d));
        Assert.DoesNotContain(Assert.Single(batch.Groups, group => group.Id == "disk/8").Readings, field => field.Unit == "°C");
        Assert.Contains(batch.Notices, notice => notice.Category.EndsWith("8", StringComparison.Ordinal));
        Assert.DoesNotContain("INTERNAL-", System.Text.Json.JsonSerializer.Serialize(batch), StringComparison.Ordinal);
    }

    [Fact]
    public void Gpu_counter_groups_processes_for_the_same_engine_and_uses_the_busiest_linked_engine()
    {
        var wmi = new TestHardwareWmi();
        wmi.Add("Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine",
            R(("Name", "pid_70_luid_0x00000000_0x0000007b_phys_0_eng_0_engtype_3D"), ("UtilizationPercentage", 31UL)),
            R(("Name", "pid_80_luid_0x00000000_0x0000007b_phys_0_eng_0_engtype_3D"), ("UtilizationPercentage", 23UL)),
            R(("Name", "pid_90_luid_0x00000000_0x0000007b_phys_0_eng_1_engtype_Copy"), ("UtilizationPercentage", 40UL)),
            R(("Name", "pid_90_luid_0x00000000_0x0000007c_phys_0_eng_1_engtype_Copy"), ("UtilizationPercentage", 96UL)));
        wmi.Add("Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory",
            R(("Name", "pid_70_luid_0x00000000_0x0000007b_phys_0"), ("DedicatedUsage", 4096UL), ("SharedUsage", 64UL)),
            R(("Name", "pid_70_luid_0x00000000_0x0000007c_phys_0"), ("DedicatedUsage", 8192UL), ("SharedUsage", 128UL)),
            R(("Name", "pid_80_luid_0x00000000_0x0000007b_phys_0"), ("DedicatedUsage", 4096UL)),
            R(("Name", "pid_90_luid_0x00000000_0x0000007c_phys_0"), ("DedicatedUsage", 0UL), ("SharedUsage", 0UL)));
        var amd = new DxgiAdapter("Fixture GPU", new PciModel(0x1002, 2, 0), 0, 123, 0);
        var missing = amd with { Name = "Missing GPU", Luid = 125 };
        using var provider = new WindowsGpuEngineSensors(new TestGraphics([amd, missing]), wmi);

        var sample = provider.Read(default);
        Assert.Equal(54d, Assert.Single(Assert.Single(sample.Groups).Readings).Value);
        Assert.Equal(ReadingState.NoReading, Assert.Single(sample.Notices).State);
        Assert.Null(sample.ProcessGpu);
        var gpu = provider.Read(default, SensorDemand.Processes).ProcessGpu;
        var memory = Assert.IsAssignableFrom<IReadOnlyDictionary<int, ProcessGpuMemory>>(gpu?.Memory);
        Assert.Equal(new ProcessGpuMemory(12288, 192), memory[70]);
        Assert.Equal(new ProcessGpuMemory(0, 0), memory[90]);
        Assert.False(memory.ContainsKey(80));
        var processes = gpu?.Loads;
        Assert.NotNull(processes);
        Assert.Equal(31d, processes[70]);
        Assert.Equal(96d, processes[90]);
        Assert.False(processes.ContainsKey(100));
    }

    [Fact]
    public void Wddm_publishes_rows_beyond_the_general_cap_and_adapter_memory_uses_only_unambiguous_dedicated_usage()
    {
        var wmi = new TestHardwareWmi();
        var counters = Enumerable.Range(1, 590).Select(id =>
            R(("Name", $"pid_{id}_luid_0x00000000_0x0000007b_phys_0_eng_0_engtype_3D"),
              ("UtilizationPercentage", id > 512 ? 20UL : 0UL))).ToArray();
        wmi.Add(WindowsGpuEngineSensors.EngineClass, counters);
        wmi.Add("Win32_PerfFormattedData_GPUPerformanceCounters_GPUAdapterMemory",
            R(("Name", "luid_0x00000000_0x0000007b_phys_0"), ("DedicatedUsage", 4096UL), ("SharedUsage", 1024UL)),
            R(("Name", "luid_0x00000000_0x0000007c_phys_0"), ("DedicatedUsage", 500UL)),
            R(("Name", "luid_0x00000000_0x0000007c_phys_1"), ("DedicatedUsage", 500UL)));
        var amd = new DxgiAdapter("Fixture GPU", new PciModel(0x1002, 2, 0), 0, 123, 0);
        var second = amd with { Luid = 124 };
        using var provider = new WindowsGpuEngineSensors(new TestGraphics([amd, second]), wmi);
        var gpu = Assert.IsType<ProcessGpuSample>(provider.Read(default, SensorDemand.Processes).ProcessGpu);
        Assert.Equal(ReadingState.Available, gpu.EngineState);
        Assert.Equal(590, gpu.Loads.Count);
        Assert.Equal(20, gpu.Loads[590]);
        Assert.Equal(0, gpu.Loads[1]);
        Assert.Equal(4096UL, gpu.AdapterDedicated[amd.InventoryId]);
        Assert.False(gpu.AdapterDedicated.ContainsKey(second.InventoryId));
    }

    [Fact]
    public void Pdh_gpu_rows_match_the_wmi_contract_and_other_classes_still_use_wmi()
    {
        const string engine = "pid_70_luid_0x00000000_0x0000007b_phys_0_eng_0_engtype_3D";
        var rows = PdhGpuCounters.Rows([("UtilizationPercentage", engine, 30.6), ("UtilizationPercentage", engine + "#1", 4),
            ("UtilizationPercentage", "pid_80_luid_0x00000000_0x0000007b_phys_0_eng_0_engtype_3D", null)]);
        Assert.Equal(ReadingState.Available, rows.State);
        Assert.Equal([engine, engine], rows.Rows.Take(2).Select(row => row.Text("Name")));
        Assert.Equal([31UL, 4UL, null], rows.Rows.Select(row => row.Number("UtilizationPercentage")));
        var memory = Assert.Single(PdhGpuCounters.Rows([("DedicatedUsage", "pid_70_luid_0x00000000_0x0000007b_phys_0", 8192),
            ("SharedUsage", "pid_70_luid_0x00000000_0x0000007b_phys_0", 0)]).Rows);
        Assert.Equal((8192UL, 0UL), (memory.Number("DedicatedUsage"), memory.Number("SharedUsage")));
        Assert.Equal(ReadingState.NoReading, PdhGpuCounters.Rows([]).State);

        var wmi = new TestHardwareWmi();
        wmi.Add("Win32_VideoController", R(("Name", "Fixture GPU")));
        using var counters = new PdhGpuCounters(wmi);
        Assert.Equal("Fixture GPU", Assert.Single(counters.Read(HardwareWmi.Cim, "Win32_VideoController", "Name", default).Rows).Text("Name"));
    }

    [Theory]
    [InlineData("pt-BR", AppTheme.Light, 1.25)]
    [InlineData("en-US", AppTheme.Dark, 2)]
    public Task Sensor_cards_and_unavailable_notices_render_with_localized_app_center(string language, AppTheme theme, double scale) =>
        WpfTestThread.Run(() =>
        {
            var original = ThemeResources.Current;
            ThemeResources.Install(Application.Current.Resources, theme);
            LocalizationService.Current.Apply(language);
            try
            {
                var vm = new SensorPanelViewModel(new HardwareTestScheduler())
                {
                    Groups = [new("disk", "NVMe", [HardwareReading.Create("disk", "Temperature", 39d, "SMART", DateTimeOffset.Now, "°C")])],
                    Notices = [new("GPU", ReadingState.Unsupported, LocalizationService.Source("Sensors.GpuUsageMissing"))]
                };
                var panel = new SensorPanel { DataContext = vm };
                VisualTreeHelper.SetRootDpi(panel, new DpiScale(scale, scale));
                var viewport = new Size(540, 430);
                panel.Measure(viewport);
                panel.Arrange(new Rect(viewport));
                panel.UpdateLayout();
                var bitmap = new RenderTargetBitmap((int)(viewport.Width * scale), (int)(viewport.Height * scale),
                    96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bitmap.Render(panel);
                Assert.Single(Assert.IsType<ItemsControl>(panel.FindName("SensorGroups")).Items);
                Assert.Equal(1, vm.AvailableComponentCount);
                // Pós-RC.22: a seção expansível de diagnóstico avançado e seu conteúdo exclusivo saíram da página.
                Assert.Null(panel.FindName("AdvancedSection"));
                Assert.Null(panel.FindName("SensorDetailsButton"));
                Assert.Null(panel.FindName("SensorNotices"));
                Assert.Empty(StartupPresentationTests.Descendants<Expander>(panel));
                Assert.False(vm.ShowDetails);
                // A coleta de indisponibilidades continua no modelo; apenas a exibição na página foi removida.
                Assert.Single(vm.Notices);
                Assert.Equal(0, Assert.IsType<ScrollViewer>(panel.FindName("SensorScroll")).ScrollableWidth);
                var text = LocalizationService.Current;
                Assert.Equal(language == "en-US" ? "App Center" : "Central de Apps", text["Message.Essentials"]);
                Assert.Equal(language == "en-US" ? "Essential Apps Center" : "Central de Aplicativos Essenciais", text["Essentials.Title"]);
            }
            finally { ThemeResources.Install(Application.Current.Resources, original); }
            return Task.CompletedTask;
        });

    private sealed class MissingTemperature : IDiskTemperatures
    {
        public DiskTemperatureResult Read(uint number, string? privateSerial) => new(ReadingState.Unsupported, []);
    }

    private sealed class NvmeProbe : IDiskHealthProbe
    {
        public uint? Number { get; private set; }

        public DiskHealthSample Read(uint number, string? privateSerial, uint? bus, bool mechanical)
        {
            if (bus != 17) return new(ReadingState.Unsupported, DiskHealthState.Unknown, "", []);
            Number = number;
            return new(ReadingState.Available, DiskHealthState.Attention, WindowsSmart.NvmeSource,
                [new("PowerHours", "999 h"), new("Wear", "9%")], 46, 91);
        }
    }
}
