using System.IO;
using WinCoreManager.Localization;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

// All benchmark records, hardware and volumes are fixtures. Opening the page never calls the measurement engine.
public sealed partial class BenchmarkPresentationTests
{
    private static readonly HardwareFingerprint Hardware = new("AMD Ryzen 5 5600 6-Core Processor", 6, 12, false,
        16UL << 30, "NVIDIA GeForce RTX 3060", "Windows fixture") { RamConfiguration = "DDR4 fixture" };
    private static readonly BenchmarkMemoryProfile Memory = new(16UL << 30, "DDR4", 3200, "DDR4 fixture");
    private static readonly BenchmarkStorageProfile Storage = new("Samsung SSD 970 EVO Plus 1TB", "NVMe", "volume-fixture", "target-fixture");
    private static readonly DiskTarget Drive = new("C:", "Fixture", "NTFS", 1L << 40, 500L << 30, true) { Inventory = Storage };

    private static BenchmarkViewModel ViewModel(BenchmarkHistory history) => new(history)
    {
        ReadHardwareSnapshot = () => new(Hardware, [], Hardware.Gpu, Memory),
        ReadDriveSnapshot = () => [Drive],
    };

    [Theory]
    [InlineData("pt-BR", "Pontuação estimada", "Intermediário", "Confiança moderada")]
    [InlineData("en-US", "Estimated score", "Intermediate", "Moderate confidence")]
    public async Task First_open_uses_embedded_references_offline_and_never_creates_history(string culture, string title, string rating, string confidence)
    {
        var loc = LocalizationService.Current;
        var originalCulture = loc.CultureName;
        try
        {
            loc.Apply(culture);
            var history = History();
            var vm = ViewModel(history);
            await vm.LoadCommand.ExecuteAsync(null);

            Assert.True(vm.HasScore);
            Assert.Equal(1000.ToString("N0", loc.Culture), vm.ScoreText);
            Assert.Equal(title, vm.ScoreTitle);
            Assert.Contains(rating, vm.RatingText);
            Assert.StartsWith(confidence, vm.ConfidenceText);
            Assert.Equal(loc["Benchmark.Overview.Estimated"], vm.ScoreCaption);
            Assert.All(vm.OverviewCoverage, component => Assert.True(component.Covered));
            Assert.True(vm.CanStartMeasurement);
            Assert.True(vm.RunFullCommand.CanExecute(null));
            Assert.Empty(vm.ProvisionalNote);
            Assert.Empty(vm.Runs);
            Assert.False(File.Exists(history.Path));
        }
        finally { loc.Apply(originalCulture); }
    }

    [Fact]
    public async Task First_load_shows_a_loader_instead_of_placeholder_scores_and_a_failure_never_keeps_it()
    {
        var vm = ViewModel(History());
        using var gate = new ManualResetEventSlim();
        vm.ReadHardwareSnapshot = () => { gate.Wait(TimeSpan.FromSeconds(30)); return new(Hardware, [], Hardware.Gpu, Memory); };
        Assert.True(vm.ShowInitialLoading);
        var load = vm.LoadCommand.ExecuteAsync(null);
        Assert.True(vm.ShowInitialLoading);
        Assert.False(vm.ShowRefreshing);
        Assert.False(vm.CanStartMeasurement);
        gate.Set();
        await load;
        Assert.False(vm.ShowInitialLoading);
        Assert.True(vm.HasScore);
        Assert.True(vm.IsLoaded);

        var failing = ViewModel(History());
        failing.ReadHardwareSnapshot = () => throw new IOException("fixture");
        await failing.LoadCommand.ExecuteAsync(null);
        Assert.False(failing.ShowInitialLoading);
        Assert.False(failing.IsLoaded);
        Assert.NotEmpty(failing.Error);
    }

    [Fact]
    public async Task Incomplete_inventory_keeps_supported_estimate_and_reports_unavailable_components()
    {
        var vm = ViewModel(History());
        vm.ReadHardwareSnapshot = () => new(Hardware, [], Hardware.Gpu, null);
        vm.ReadDriveSnapshot = () => [Drive with { Inventory = Storage with { Model = "Unknown NVMe 1TB" } }];
        await vm.LoadCommand.ExecuteAsync(null);

        Assert.True(vm.HasScore);
        Assert.Equal(LocalizationService.Current["Benchmark.Overview.ConfidenceLimited"], vm.ConfidenceText);
        Assert.Equal([true, true, false, false], vm.OverviewCoverage.Select(component => component.Covered));
    }

    [Theory]
    [InlineData("Unlisted CPU 5600", 6, 12, "NVIDIA GeForce RTX 3060")]
    [InlineData("AMD Ryzen 5 5600 6-Core Processor", 8, 16, "NVIDIA GeForce RTX 3060")]
    [InlineData("AMD Ryzen 5 5600 6-Core Processor", 6, 0, "NVIDIA GeForce RTX 3060")]
    [InlineData("AMD Ryzen 5 5600 6-Core Processor", 6, 12, "NVIDIA GeForce RTX 3060 Unknown")]
    public void Unknown_or_inconsistent_cpu_or_gpu_cannot_produce_an_overall_estimate(string cpu, int cores, int threads, string gpu)
    {
        var hardware = Hardware with { Cpu = cpu, Cores = cores, Threads = threads, Gpu = gpu };
        var estimate = BenchmarkEstimator.Estimate(hardware, gpu, Memory, Storage);

        Assert.Null(estimate.Score);
        Assert.Null(estimate.Tier);
    }

    [Theory]
    [InlineData("Samsung SSD 970 EVO Plus 1TB", "NVMe", 3500)]
    [InlineData("Samsung SSD 970 EVO Plus 1TB", "SSD SATA", null)]
    [InlineData("Samsung SSD 970 EVO 1TB", "NVMe", null)]
    [InlineData("WD_BLACK SN850X 2000GB", "NVMe", 7300)]
    [InlineData("WD_BLACK SN850X 8000GB", "NVMe", 7200)]
    [InlineData("WD_BLACK SN850X", "NVMe", null)]
    [InlineData("Samsung SSD 870 EVO 1TB", "SSD SATA", 560)]
    [InlineData("ST2000DM008-2FR102", "HDD", 220)]
    [InlineData("Unknown 1TB", "NVMe", null)]
    public void Disk_estimate_requires_a_sourced_model_and_matching_technology(string model, string technology, int? score) =>
        Assert.Equal(score, BenchmarkEstimator.SequentialRead(Storage with { Model = model, Technology = technology }));

    [Fact]
    public void Inventory_associates_a_disk_by_volume_path_and_fingerprints_each_volume_and_disk()
    {
        var now = DateTimeOffset.UtcNow;
        var volume = new HardwareDevice("disk/0/part/1/volume/C:", HardwareKind.Disk, "Volume C:", []) { StorageIdentity = "fixture-volume" };
        var part = new HardwareDevice("disk/0/part/1", HardwareKind.Disk, "Fixture partition", [], [volume]);
        var disk = new HardwareDevice("disk/0", HardwareKind.Disk, Storage.Model!,
        [
            HardwareReading.Create("disk/0", LocalizationService.Source("Message.Model"), Storage.Model, "WMI fixture", now),
            HardwareReading.Create("disk/0", LocalizationService.Source("Message.Type"), Storage.Technology, "WMI fixture", now),
        ], [part]) { StorageIdentity = "fixture-disk" };
        var current = BenchmarkInventory.AttachStorage(Drive, new("Storage", "", [disk]), "fixture-volume").Inventory!;
        var replacement = BenchmarkInventory.AttachStorage(Drive,
            new("Storage", "", [disk with { StorageIdentity = "fixture-replacement" }]), "fixture-volume").Inventory!;
        var otherVolume = BenchmarkInventory.AttachStorage(Drive, new("Storage", "", [disk]), "other-volume").Inventory!;
        var ambiguous = BenchmarkInventory.AttachStorage(Drive, new("Storage", "", [disk, disk with { Id = "disk/1" }]), "fixture-volume").Inventory!;

        Assert.Equal(Storage.Model, current.Model);
        Assert.Equal(Storage.Technology, current.Technology);
        Assert.NotEqual(current.Fingerprint, replacement.Fingerprint);
        Assert.NotEqual(current.Fingerprint, otherVolume.Fingerprint);
        Assert.Null(otherVolume.Model);
        Assert.Null(ambiguous.Model);
    }

    [Fact]
    public void Memory_inventory_verifies_installed_capacity_and_uses_the_slowest_reported_rate()
    {
        var now = DateTimeOffset.UtcNow;
        HardwareReading Field(string key, object value) => HardwareReading.Create("ram", LocalizationService.Source("Message." + key),
            value, "SMBIOS fixture", now);
        HardwareDevice Module(int slot, ulong speed) => new($"ram/{slot}", HardwareKind.Ram, "RAM",
            [Field("Capacity", 8UL << 30), Field("ConfiguredSpeed", speed), Field("Type", "DDR4")]);
        var ram = new HardwareDevice("ram", HardwareKind.Ram, "RAM", [Field("TotalInstalled", 16UL << 30)],
            [Module(1, 3200), Module(2, 2933)]);

        var profile = BenchmarkInventory.Memory(new("Memory", "", [ram]));
        Assert.NotNull(profile);
        Assert.Equal(16UL << 30, profile.InstalledBytes);
        Assert.Equal(2933UL, profile.Speed);
        Assert.Null(BenchmarkInventory.Memory(new("Memory", "", [ram with { Children = [Module(1, 3200)] }])));
    }

    [Fact]
    public async Task Compatible_individual_runs_replace_the_estimate_without_creating_a_session_or_changing_history()
    {
        var history = History();
        foreach (var run in Individual()) history.Save(run);
        var original = File.ReadAllText(history.Path);
        var vm = ViewModel(history);
        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(LocalizationService.Current["Benchmark.Overview.ComposedTitle"], vm.ScoreTitle);
        Assert.Equal(1200.ToString("N0", LocalizationService.Current.Culture), vm.ScoreText);
        Assert.Equal(LocalizationService.Current["Benchmark.Provisional.Note"], vm.ProvisionalNote);
        Assert.Empty(vm.ConfidenceText);
        Assert.Empty(vm.LastRunText);
        Assert.Empty(vm.ComparisonText);
        Assert.Equal(4, vm.HistoryRows.Count);
        Assert.Equal(original, File.ReadAllText(history.Path));
        Assert.Contains("targetFingerprint", original);
        Assert.Contains("ramConfiguration", original);
        var exported = BenchmarkHistory.ExportJson(history.Load());
        Assert.DoesNotContain("targetFingerprint", exported);
        Assert.DoesNotContain("ramConfiguration", exported);
    }

    [Theory]
    [InlineData("method")]
    [InlineData("engine")]
    [InlineData("hardware")]
    [InlineData("ram")]
    [InlineData("disk")]
    [InlineData("legacy")]
    [InlineData("gpu")]
    [InlineData("resolution")]
    [InlineData("failed")]
    [InlineData("zero")]
    public async Task Incompatible_individual_runs_fall_back_to_estimation(string mismatch)
    {
        var history = History();
        var runs = Individual();
        switch (mismatch)
        {
            case "method": runs[0] = runs[0] with { Methodology = BenchmarkMethodology.Wcs2 }; break;
            case "engine": runs[0] = runs[0] with { EngineVersion = "another engine" }; break;
            case "hardware": runs[0] = runs[0] with { Hardware = Hardware with { Cpu = "Other CPU" } }; break;
            case "ram": runs[2] = runs[2] with { Hardware = Hardware with { RamConfiguration = "Other modules" } }; break;
            case "disk": runs[3] = runs[3] with { Disk = runs[3].Disk! with { TargetFingerprint = "New disk, same letter" } }; break;
            case "legacy": runs[3] = runs[3] with { Disk = runs[3].Disk! with { TargetFingerprint = null } }; break;
            case "gpu": runs[1] = runs[1] with { Gpu = runs[1].Gpu! with { Renderer = "Different GPU" } }; break;
            case "resolution": runs[1] = runs[1] with { Gpu = runs[1].Gpu! with { Resolution = "1280 × 720" } }; break;
            case "failed": runs[0] = runs[0] with { Outcome = BenchmarkOutcome.Cancelled }; break;
            case "zero": runs[0] = runs[0] with { Cpu = runs[0].Cpu! with { Score = 0 } }; break;
        }
        foreach (var run in runs) history.Save(run);
        var vm = ViewModel(history);
        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(LocalizationService.Current["Benchmark.Overview.EstimatedTitle"], vm.ScoreTitle);
        Assert.Equal(4, vm.HistoryRows.Count);
    }

    [Fact]
    public async Task Newest_compatible_component_is_used_even_if_a_newer_incompatible_result_exists()
    {
        var history = History();
        var runs = Individual();
        foreach (var run in runs) history.Save(run);
        history.Save(runs[3] with { At = runs[3].At.AddMinutes(1), Disk = runs[3].Disk! with { TargetFingerprint = "another target", Score = 1 } });
        var vm = ViewModel(history);
        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(LocalizationService.Current["Benchmark.Overview.ComposedTitle"], vm.ScoreTitle);
        Assert.Equal(1200.ToString("N0", LocalizationService.Current.Culture), vm.ScoreText);
        Assert.Equal(vm.ScoreText, Assert.Single(vm.Components, component => component.Id == "disk").Score);
    }

    [Fact]
    public async Task An_existing_complete_score_has_priority_and_hardware_or_volume_change_removes_it()
    {
        var history = History();
        var runs = Individual();
        foreach (var run in runs) history.Save(run);
        var full = runs[0] with
        {
            Kind = BenchmarkKind.Full, Gpu = runs[1].Gpu, Memory = runs[2].Memory, Disk = runs[3].Disk,
            Score = 1724, At = runs[3].At.AddDays(-1), Seconds = 200,
        };
        history.Save(full);
        history.Save(full with { At = full.At.AddDays(2), Partial = true, Outcome = BenchmarkOutcome.Partial, Score = 999 });
        var vm = ViewModel(history);
        var differentDrive = Drive with { Letter = "D:", Inventory = Storage with { Fingerprint = "Different volume" } };
        vm.ReadDriveSnapshot = () => [Drive, differentDrive];
        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(LocalizationService.Current["Benchmark.ScoreName"], vm.ScoreTitle);
        Assert.Equal(1724.ToString("N0", LocalizationService.Current.Culture), vm.ScoreText);
        var tier = BenchmarkViewModel.TierName(BenchmarkTier.HighPerformance);
        Assert.Equal(LocalizationService.Current.Format("Benchmark.Rating.Label", tier), vm.RatingText);
        Assert.Equal(LocalizationService.Current["Benchmark.Provisional.Note"], vm.ProvisionalNote);
        Assert.Single(vm.Explanation, line => line.Contains(tier, StringComparison.Ordinal));
        Assert.NotEmpty(vm.LastRunText);
        vm.SelectedDrive = differentDrive;
        Assert.Equal(LocalizationService.Current["Benchmark.Overview.EstimatedTitle"], vm.ScoreTitle);
        vm.SelectedDrive = Drive;
        vm.ReadHardwareSnapshot = () => new(Hardware with { Gpu = "Unknown GPU" }, [], "Unknown GPU", Memory);
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Equal(LocalizationService.Current["Benchmark.Overview.UnavailableTitle"], vm.ScoreTitle);
        Assert.Equal(6, vm.HistoryRows.Count);
        Assert.Contains(history.Load(), run => run.Score == 1724 && run.Outcome == BenchmarkOutcome.Completed);
    }

    [Fact]
    public async Task Dashboard_summaries_never_mix_the_estimate_with_a_measurement()
    {
        var loc = LocalizationService.Current;
        var history = History();
        var vm = ViewModel(history);
        Assert.NotNull(vm.EstimateSummary);
        Assert.Equal(loc["Dashboard.Carousel.Loading"], vm.EstimateSummary.Note);
        await vm.LoadCommand.ExecuteAsync(null);

        Assert.True(vm.EstimateSummary.HasScore);
        Assert.Equal(1000.ToString("N0", loc.Culture), vm.EstimateSummary.Score);
        Assert.Equal(loc["Benchmark.Overview.EstimatedMethod"], vm.EstimateSummary.Method);
        Assert.Equal(loc["Benchmark.Overview.ConfidenceModerate"], vm.EstimateSummary.Detail);
        Assert.Equal(loc["Dashboard.Carousel.EstimateNote"], vm.EstimateSummary.Note);
        Assert.NotNull(vm.MeasuredSummary);
        Assert.False(vm.MeasuredSummary.HasScore);
        Assert.Equal("—", vm.MeasuredSummary.Score);
        Assert.Equal(0, vm.MeasuredSummary.Fraction);
        Assert.Equal(loc["Dashboard.Carousel.NoMeasurement"], vm.MeasuredSummary.Note);
        Assert.False(File.Exists(history.Path));

        var runs = Individual();
        runs[3] = runs[3] with { At = runs[3].At.AddDays(2) };
        foreach (var run in runs) history.Save(run);
        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(1000.ToString("N0", loc.Culture), vm.EstimateSummary.Score);
        Assert.Equal(1200.ToString("N0", loc.Culture), vm.MeasuredSummary.Score);
        Assert.Equal(loc["Benchmark.Overview.ComposedTitle"], vm.MeasuredSummary.Title);
        Assert.Equal(loc.Format("Dashboard.Carousel.LatestComponent", runs[3].At.ToLocalTime().ToString("g", loc.Culture)), vm.MeasuredSummary.Detail);
        Assert.Equal(loc["Dashboard.Carousel.Provisional"], vm.MeasuredSummary.Note);
        Assert.Equal(loc["Benchmark.Provisional.Note"], vm.MeasuredSummary.Hint);

        var full = runs[0] with
        {
            Kind = BenchmarkKind.Full, Gpu = runs[1].Gpu, Memory = runs[2].Memory, Disk = runs[3].Disk,
            Score = 1724, At = runs[3].At.AddDays(1),
        };
        history.Save(full);
        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(1724.ToString("N0", loc.Culture), vm.MeasuredSummary.Score);
        Assert.Equal(loc["Benchmark.ScoreName"], vm.MeasuredSummary.Title);
        Assert.Equal(loc["Benchmark.Methodology"], vm.MeasuredSummary.Method);
        Assert.Equal(loc.Format("Benchmark.Rating.Label", BenchmarkViewModel.TierName(BenchmarkTier.HighPerformance)), vm.MeasuredSummary.Rating);
        Assert.Equal(loc.Format("Dashboard.Carousel.MeasuredAt", full.At.ToLocalTime().ToString("g", loc.Culture)), vm.MeasuredSummary.Detail);
        Assert.Equal(1000.ToString("N0", loc.Culture), vm.EstimateSummary.Score);
    }

    private static BenchmarkRun[] Individual()
    {
        var run = new BenchmarkRun { Hardware = Hardware, Outcome = BenchmarkOutcome.Completed, Score = 1200,
            At = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero) };
        return
        [
            run with { Kind = BenchmarkKind.Cpu, Cpu = new CpuResult(new Dictionary<string, double>(), new Dictionary<string, double>(),
                1200, 1200, 1200, 12, 6, false, 1, true, null, [], 1) },
            run with { Kind = BenchmarkKind.Gpu, Gpu = new GpuResult(143, 383, 1200, Hardware.Gpu, GpuBenchmark.Resolution, false, null, 1) },
            run with { Kind = BenchmarkKind.Memory, Memory = new MemoryResult(24, 52, 31, 78, 1024, 12, 1200, 1) },
            run with { Kind = BenchmarkKind.Disk, Disk = new DiskResult("C:", 1024, new Dictionary<string, DiskTestResult>(), 1200, 1, 0)
                { TargetFingerprint = Storage.Fingerprint } },
        ];
    }
}
