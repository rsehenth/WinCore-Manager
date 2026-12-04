using System.Buffers.Binary;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using HostSnapshot = WinCore.SensorContracts.SensorSnapshot;

namespace WinCoreManager.Tests;

public sealed class ThermalAlertsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 4, 14, 0, 0, TimeSpan.Zero);

    private static ThermalSensor Cpu(string label = "CPU Package", double? tjMax = null, string component = "cpu/temperature/intelcpu/0") =>
        ThermalPolicy.Cpu(component, label, tjMax);

    private static HardwareReading Reading(ThermalSensor? sensor, double? celsius, DateTimeOffset time, string label = "CPU Package") =>
        HardwareReading.Create(sensor?.ComponentKey ?? "x", label, celsius, "fixture", time, "°C") with { Thermal = sensor };

    private static SensorGroup Group(string id, params HardwareReading[] readings) => new(id, "Componente " + id, readings);

    private static HardwareReading Observe(ThermalSession session, ThermalSensor? sensor, double? celsius, int second = 0)
    {
        var time = Start.AddSeconds(second);
        var group = Group(sensor?.ComponentKey ?? "x", Reading(sensor, celsius, time));
        return session.Annotate([group], time)[0].Readings[0];
    }

    [Theory]
    [InlineData(8, ThermalLevel.Low)]
    [InlineData(19.9, ThermalLevel.Low)]
    [InlineData(20, ThermalLevel.Normal)]
    [InlineData(45, ThermalLevel.Normal)]
    [InlineData(79.9, ThermalLevel.Normal)]
    [InlineData(80, ThermalLevel.Elevated)]
    [InlineData(89.9, ThermalLevel.Elevated)]
    [InlineData(90, ThermalLevel.Critical)]
    [InlineData(100, ThermalLevel.Critical)]
    [InlineData(125, ThermalLevel.Critical)]
    [InlineData(0, ThermalLevel.Unknown)]
    [InlineData(-12, ThermalLevel.Unknown)]
    [InlineData(127, ThermalLevel.Unknown)]
    [InlineData(255, ThermalLevel.Unknown)]
    [InlineData(double.NaN, ThermalLevel.Unknown)]
    public void CpuBandsAndInvalidValues(double celsius, ThermalLevel expected) =>
        Assert.Equal(expected, ThermalPolicy.Classify(Cpu(tjMax: 100), celsius, ThermalLevel.Unknown));

    [Theory]
    [InlineData(null, 90)]
    [InlineData(100d, 90)]
    [InlineData(105d, 90)]
    [InlineData(95d, 90)]
    [InlineData(90d, 85)]
    [InlineData(85d, 80)]
    [InlineData(5d, 90)]
    public void CpuAlertIsNinetyUnlessTheDeclaredLimitIsCloser(double? tjMax, double critical)
    {
        var sensor = Cpu(tjMax: tjMax);
        Assert.Equal(critical, sensor.CriticalAt);
        Assert.Equal(critical - 10, sensor.ElevatedAt);
    }

    [Theory]
    [InlineData(93, 95, 90)]
    [InlineData(90, null, 87)]
    [InlineData(null, 95, 90)]
    [InlineData(null, null, 90)]
    [InlineData(0, 200, 90)]
    public void GpuUsesDeclaredLimitsAndFallsBack(int? maxOperating, int? slowdown, double critical) =>
        Assert.Equal(critical, ThermalPolicy.Gpu("gpu/0", "GPU 0", maxOperating, slowdown).CriticalAt);

    [Theory]
    [InlineData(StorageMedia.Ssd, null, null, 70d, 60d)]
    [InlineData(StorageMedia.Hdd, null, null, 60d, 50d)]
    [InlineData(StorageMedia.Ssd, 82, 85, 82d, 72d)]
    [InlineData(StorageMedia.Ssd, null, 85, 80d, 70d)]
    [InlineData(StorageMedia.Unknown, 70, null, 70d, 60d)]
    [InlineData(StorageMedia.Hdd, -1, 0, 60d, 50d)]
    public void StorageLimitsFollowDeviceThenMedia(StorageMedia media, int? warning, int? critical, double at, double elevated)
    {
        var sensor = ThermalPolicy.Storage("disk/x", "disk/x|0", media, warning, critical)!;
        Assert.Equal((at, elevated), (sensor.CriticalAt, sensor.ElevatedAt));
    }

    [Fact]
    public void UnknownStorageWithoutDeviceLimitsStaysNeutral()
    {
        Assert.Null(ThermalPolicy.Storage("disk/x", "disk/x|0", StorageMedia.Unknown, null, null));
        var reading = Observe(new ThermalSession(), null, 99);
        Assert.Equal((ThermalLevel.Unknown, false), (reading.ThermalState!.Level, reading.ThermalState.HasAlert));
        Assert.Equal(99d, reading.Value);
    }

    [Fact]
    public void TheSameTemperatureDependsOnTheComponent()
    {
        var hdd = ThermalPolicy.Storage("disk/h", "disk/h|0", StorageMedia.Hdd, null, null)!;
        Assert.Equal(ThermalLevel.Critical, ThermalPolicy.Classify(hdd, 65, ThermalLevel.Unknown));
        Assert.Equal(ThermalLevel.Normal, ThermalPolicy.Classify(Cpu(), 65, ThermalLevel.Unknown));
    }

    [Fact]
    public void HysteresisSmoothsOnlyTheWayDown()
    {
        var session = new ThermalSession();
        var sensor = Cpu();
        ThermalLevel Level(double value, int second) => Observe(session, sensor, value, second).ThermalState!.Level;
        Assert.Equal(ThermalLevel.Elevated, Level(89, 1));
        Assert.Equal(ThermalLevel.Critical, Level(90, 2));
        Assert.Equal(ThermalLevel.Critical, Level(88.5, 3));
        Assert.Equal(ThermalLevel.Elevated, Level(88, 4));
        Assert.Equal(ThermalLevel.Elevated, Level(78.5, 5));
        Assert.Equal(ThermalLevel.Normal, Level(78, 6));
    }

    [Fact]
    public void AlertSurvivesNormalizationAndKeepsThePeak()
    {
        var session = new ThermalSession();
        var sensor = Cpu();
        Assert.Null(Observe(session, sensor, 70).ThermalState!.Alert);
        Assert.Empty(session.Alerts);
        Observe(session, sensor, 91, 2);
        Observe(session, sensor, 94, 4);
        var cooled = Observe(session, sensor, 45, 6);
        Assert.Equal(ThermalLevel.Normal, cooled.ThermalState!.Level);
        Assert.Equal(45d, cooled.Value);
        var alert = Assert.Single(session.Alerts);
        Assert.Same(alert, cooled.ThermalState.Alert);
        Assert.Equal((94d, 45d, false), (alert.Peak, alert.Current, alert.ActiveNow));
        Assert.Equal(Start.AddSeconds(4).LocalDateTime, alert.PeakAt);

        Observe(session, sensor, 92, 8);
        Assert.True(alert.ActiveNow);
        Assert.Equal(94d, alert.Peak);
        Observe(session, sensor, 97, 10);
        Assert.Equal(97d, alert.Peak);
        Assert.Equal(Start.AddSeconds(10).LocalDateTime, alert.PeakAt);
        Assert.Single(session.Alerts);
    }

    [Fact]
    public void MissingInvalidAndStaleReadingsNeverAlertNorClassifyAsCold()
    {
        var session = new ThermalSession();
        var sensor = Cpu();
        foreach (var value in new double?[] { null, 0, -40, 255 })
        {
            var reading = Observe(session, sensor, value);
            Assert.Equal(ThermalLevel.Unknown, reading.ThermalState!.Level);
        }
        var old = Group(sensor.ComponentKey, Reading(sensor, 99, Start));
        Assert.Equal(ThermalLevel.Unknown, session.Annotate([old], Start.AddMinutes(3))[0].Readings[0].ThermalState!.Level);
        var failed = Group(sensor.ComponentKey, Reading(sensor, 99, Start) with { State = ReadingState.Error });
        Assert.Equal(ThermalLevel.Unknown, session.Annotate([failed], Start)[0].Readings[0].ThermalState!.Level);
        Assert.Empty(session.Alerts);
    }

    [Fact]
    public void InterruptionKeepsTheAlertAndDropsTheCurrentValue()
    {
        var session = new ThermalSession();
        Observe(session, Cpu(), 93);
        var alert = Assert.Single(session.Alerts);
        session.Annotate([], Start.AddSeconds(2));
        Assert.Same(alert, Assert.Single(session.Alerts));
        Assert.Equal((93d, (double?)null, false), (alert.Peak, alert.Current, alert.ActiveNow));
        var unavailable = Observe(session, Cpu(), null, 4);
        Assert.Same(alert, unavailable.ThermalState!.Alert);
    }

    [Fact]
    public void ComponentsAreIndependentAndSensorsOfOneComponentShareOneEntry()
    {
        var session = new ThermalSession();
        var first = ThermalPolicy.Gpu("gpu/0", "gpu/0", null, null);
        var second = ThermalPolicy.Gpu("gpu/1", "gpu/1", null, null);
        var cores = new[] { Cpu("P-Core #1"), Cpu("P-Core #2") };
        var cpu = new SensorGroup("cpu/temperature/intelcpu/0", "CPU", [Reading(Cpu(), 91, Start)])
        {
            CpuCoreReadings = cores.Select((sensor, i) => Reading(sensor, 92 + i, Start, sensor.Key.Split('|')[1])).ToArray()
        };
        SensorGroup[] groups = [cpu, Group("gpu/0", Reading(first, 95, Start)), Group("gpu/1", Reading(second, 50, Start))];
        var annotated = session.Annotate(groups, Start);
        session.Annotate(groups, Start.AddSeconds(2));

        Assert.Equal(["cpu/temperature/intelcpu/0", "gpu/0"], session.Alerts.Select(alert => alert.ComponentKey));
        var processor = session.Alerts[0];
        Assert.Equal(93d, processor.Peak);
        Assert.Equal("CPU Package · P-Core #1 · P-Core #2", processor.SensorNames);
        Assert.NotNull(annotated[0].CpuCoreReadings[0].ThermalState!.Alert);
        Assert.Null(annotated[2].Readings[0].ThermalState!.Alert);
    }

    [Fact]
    public void ANewSessionStartsWithoutAlerts()
    {
        var session = new ThermalSession();
        Observe(session, Cpu(), 99);
        Assert.Empty(new ThermalSession().Alerts);
    }

    [Fact]
    public async Task RecreatedPageKeepsTheAlertThroughPauseLanguageAndThemeIndependentState()
    {
        var session = new ThermalSession();
        var scheduler = new HotThenCoolScheduler();
        var first = new SensorPanelViewModel(scheduler, session);
        first.SetActive(true);
        await Until(() => first.Groups.Count > 0);
        Assert.Equal(ThermalLevel.Critical, first.CpuThermalLevel);
        Assert.NotNull(first.CpuAlert);
        Assert.True(first.CpuAlert.ActiveNow);
        first.TogglePauseCommand.Execute(null);
        Assert.False(first.CpuAlert.ActiveNow);
        await first.CloseAsync();

        scheduler.Celsius = 45;
        var culture = LocalizationService.Current.CultureName;
        try
        {
            LocalizationService.Current.Apply("en-US");
            var second = new SensorPanelViewModel(scheduler, session);
            Assert.NotNull(second.CpuAlert);
            second.SetActive(true);
            await Until(() => second.Groups.Count > 0);
            Assert.Equal(ThermalLevel.Normal, second.CpuThermalLevel);
            Assert.Equal((99d, 45d), (second.CpuAlert!.Peak, second.CpuAlert.Current));
            Assert.Single(second.ThermalAlerts);
            await second.CloseAsync();
        }
        finally { LocalizationService.Current.Apply(culture); }
    }

    [Fact]
    public void ProvidersDeclareSensorsWithoutChangingValues()
    {
        using var provider = new CpuTemperatureSensors(() => new CpuSession());
        var group = Assert.Single(provider.Read(default).Groups);
        Assert.Equal(75d, group.Readings[0].Thermal!.ElevatedAt);
        Assert.Equal(group.Id + "|P-Core #1", group.CpuCoreReadings[0].Thermal!.Key);
        Assert.Equal(85d, group.CpuCoreReadings[0].Thermal!.CriticalAt);
        Assert.Equal(61d, group.Readings[0].Value);

        var snapshot = new HostSnapshot(Start, "1", true, "2.2", WinCore.SensorContracts.SensorState.Ok,
        [
            new("a", WinCore.SensorContracts.SensorArea.Cpu, "CPU Package", 92, WinCore.SensorContracts.SensorState.Ok, null, "/intelcpu/0", "CPU"),
            new("b", WinCore.SensorContracts.SensorArea.Motherboard, "Temperature #1", 110, WinCore.SensorContracts.SensorState.Ok, null, "/board", "Board")
        ], null);
        var groups = HostTemperatures.Project(snapshot, Start).Groups;
        Assert.Equal("cpu/temperature/intelcpu/0|CPU Package", groups[0].Readings[0].Thermal!.Key);
        Assert.All(groups[1].TechnicalReadings, reading => Assert.Null(reading.Thermal));
    }

    [Fact]
    public void DiskTemperatureDescriptorCarriesDeclaredLimits()
    {
        var bytes = new byte[40];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 40);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(8), 85);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(10), 82);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(26), 41);
        var result = WindowsDiskTemperatures.ParseTemperatures(bytes);
        Assert.Equal((82, 85), (result.WarningLimit, result.CriticalLimit));
        Assert.Equal((short)41, Assert.Single(result.Values).Celsius);
    }

    [Fact]
    public async Task DiskCardAndPeriodicReadingShareOneAlert()
    {
        var now = DateTimeOffset.Now;
        var sensor = ThermalPolicy.Disk("SERIAL-1", 0, StorageMedia.Ssd, null)!;
        Assert.DoesNotContain("SERIAL-1", sensor.Key);
        var device = new HardwareDevice("disk/0", HardwareKind.Disk, "SSD de teste", []);
        var sample = new DiskHealthSample(ReadingState.Available, DiskHealthState.Healthy, "fixture", [], 76) { CollectedAt = now };
        var session = new ThermalSession();
        var model = new DiskHealthViewModel(new DiskHealthService(
            _ => new(ReadingState.Available, [new(device, sample) { Thermal = sensor }]), TimeProvider.System), session);
        await model.LoadAsync(false);

        var row = Assert.Single(model.Disks);
        Assert.Equal(ThermalLevel.Critical, row.ThermalState!.Level);
        Assert.Equal("76 °C", row.Temperature);
        var periodic = HardwareReading.Create("disk/0", "Temperatura", 78d, "fixture", now, "°C") with { Thermal = sensor };
        session.Annotate([new("disk/0", "Unidade 0", [periodic])], now);
        Assert.Equal((78d, ThermalPart.Storage), (Assert.Single(session.Alerts).Peak, session.Alerts[0].Part));
    }

    [Fact]
    public async Task Cached_disk_sample_keeps_its_color_without_becoming_current_telemetry()
    {
        var sensor = ThermalPolicy.Disk("held-fixture", 0, StorageMedia.Ssd, null)!;
        var device = new HardwareDevice("disk/0", HardwareKind.Disk, "Fixture SSD", []);
        var sample = new DiskHealthSample(ReadingState.Available, DiskHealthState.Healthy, "fixture", [], 76)
            { CollectedAt = DateTimeOffset.Now.AddHours(-1) };
        var session = new ThermalSession();
        var model = new DiskHealthViewModel(new DiskHealthService(
            _ => new(ReadingState.Available, [new(device, sample) { Thermal = sensor }]), TimeProvider.System), session);
        await model.LoadAsync(false);
        await model.LoadAsync(false);

        Assert.Equal(ThermalLevel.Critical, Assert.Single(model.Disks).ThermalState!.Level);
        var alert = Assert.Single(session.Alerts);
        Assert.False(alert.ActiveNow);
        Assert.Null(alert.Current);
        Assert.Equal(sample.CollectedAt!.Value.LocalDateTime, alert.PeakAt);
    }

    [Theory]
    [InlineData("Sensors.Thermal.Low")]
    [InlineData("Sensors.Thermal.Normal")]
    [InlineData("Sensors.Thermal.Elevated")]
    [InlineData("Sensors.Thermal.Critical")]
    [InlineData("Sensors.Thermal.Unclassified")]
    [InlineData("Sensors.Thermal.NowCritical")]
    [InlineData("Sensors.Thermal.Past")]
    [InlineData("Sensors.Thermal.Section")]
    [InlineData("Sensors.Thermal.Notice")]
    [InlineData("Sensors.Thermal.Peak")]
    [InlineData("Sensors.Thermal.PeakAt")]
    [InlineData("Sensors.Thermal.Current")]
    [InlineData("Sensors.Thermal.CurrentMissing")]
    [InlineData("Sensors.Thermal.Sensors")]
    [InlineData("Sensors.Thermal.CpuLabel")]
    [InlineData("Sensors.Thermal.Guide.Cpu")]
    [InlineData("Sensors.Thermal.Guide.Gpu")]
    [InlineData("Sensors.Thermal.Guide.Storage")]
    public void StringsExistInBothLanguages(string key)
    {
        var source = LocalizationService.Resources.GetString(key, LocalizationService.SourceCulture);
        var english = LocalizationService.Resources.GetString(key, System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        Assert.False(string.IsNullOrWhiteSpace(source));
        Assert.False(string.IsNullOrWhiteSpace(english));
        Assert.NotEqual(source, english);
    }

    [Fact]
    public void OnlyTheCpuGuidanceMentionsThermalPaste()
    {
        foreach (var part in new[] { ThermalPart.Gpu, ThermalPart.Storage })
            Assert.DoesNotContain("pasta térmica", LocalizationService.Source($"Sensors.Thermal.Guide.{part}"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("pasta térmica", LocalizationService.Source("Sensors.Thermal.Guide.Cpu"), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    private sealed class HotThenCoolScheduler : ISensorScheduler
    {
        public double Celsius { get; set; } = 99;

        public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
        {
            var now = DateTimeOffset.Now;
            var id = "cpu/temperature/intelcpu/0";
            var reading = HardwareReading.Create(id, "CPU Package", Celsius, CpuTemperatureSensors.Source, now, "°C")
                with { Thermal = ThermalPolicy.Cpu(id, "CPU Package", null) };
            yield return new(now, [new(id, "CPU", [reading])], []);
            await Task.Delay(Timeout.Infinite, token);
        }
    }

    private sealed class CpuSession : ICpuTemperatureSession
    {
        public IReadOnlyList<CpuPackageSample> Read(CancellationToken token) =>
            [new("/intelcpu/0", "CPU", 61, [("P-Core #1", 60)], 90)];
        public void Dispose() { }
    }
}
