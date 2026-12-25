using System.Runtime.CompilerServices;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed partial class WidgetTelemetryTests
{
    [Fact]
    public void History_wraps_and_places_a_gap_without_repeating_a_provider_sample()
    {
        var history = new SampleHistory();
        var start = DateTimeOffset.UtcNow;
        for (var i = 0; i < 65; i++)
            Assert.True(history.Record(i, start.AddSeconds(i)));
        Assert.Equal(60, history.Count);
        Assert.Equal(5d, history[0]);
        Assert.Equal(64d, history[59]);
        Assert.False(history.Record(64, start.AddSeconds(64)));
        Assert.True(history.Record(null, null));
        Assert.Null(history.Current);
        Assert.False(history.Record(null, null));
        Assert.True(history.Record(0, start.AddSeconds(80)));
        Assert.Null(history[58]);
        Assert.Equal(0d, history[59]);
    }

    [Fact]
    public void Widget_keeps_device_identity_and_ages_or_rejects_unreliable_measurements()
    {
        var now = DateTimeOffset.UtcNow;
        SensorGroup Gpu(string id, string key, double value, string unit) => new(id, "Same model",
            [HardwareReading.Create(id, LocalizationService.Source(key), value, "fixture", now, unit)]);
        var gpu1 = Gpu("gpu/1", "Message.GPUUtilization", 33, "%");
        var gpu2 = Gpu("gpu/2", "Message.GPUTemperature", 48, "°C");
        var cpu = new SensorGroup("cpu/system", "CPU",
            [new("cpu/system", LocalizationService.Source("Message.TotalUtilization"), double.NaN, "fixture", ReadingState.Available, "%", now)]);
        var unsupportedTemp = new SensorGroup("cpu/temperature/1", "CPU",
            [HardwareReading.Create("cpu/temperature/1", "CPU Package", 48d, "untrusted fixture", now, "°C")]);
        var data = new SensorSnapshot(now, [gpu2, cpu, gpu1, unsupportedTemp], [])
        {
            Memory = new(new MemorySample(100, 30, 70), now),
            WindowsVolume = new("D:\\", 1000, 300, now)
        };
        var telemetry = new WidgetTelemetry();
        telemetry.Apply(data, "Fixture CPU");
        Assert.Equal("Fixture CPU", telemetry.CpuName);
        Assert.Null(telemetry.CpuLoad.Current);
        Assert.Null(telemetry.CpuTemperature.Current);
        Assert.Equal(33d, telemetry.GpuLoad.Current);
        Assert.Null(telemetry.GpuTemperature.Current);
        Assert.Equal(70d, telemetry.RamLoad.Current);
        Assert.Equal(70d, telemetry.VolumeLoad.Current);
        Assert.Equal("D:\\", telemetry.VolumeName);

        telemetry.Expire(now.AddSeconds(36));
        Assert.Null(telemetry.GpuLoad.Current);
        Assert.Null(telemetry.VolumeLoad.Current);
        Assert.Null(telemetry.Memory);
        Assert.Null(telemetry.Volume);

        telemetry.Apply(new(now.AddSeconds(1), [gpu2], []), null);
        Assert.Null(telemetry.GpuLoad.Current);
        Assert.Equal(0, telemetry.GpuLoad.Count);
        Assert.Equal(48d, telemetry.GpuTemperature.Current);
    }

    [Theory]
    [InlineData("C:\\Windows", "C:\\")]
    [InlineData("E:\\System\\Windows", "E:\\")]
    [InlineData("\\\\share\\system\\Windows", null)]
    [InlineData("Windows", null)]
    public void Volume_uses_the_windows_directory(string path, string? expected) =>
        Assert.Equal(expected, WindowsVolumeSensor.FindRoot(path));

    [Fact]
    public void Position_clamps_a_disconnected_display_and_allows_negative_coordinates()
    {
        var left = new ScreenArea(-1920, 0, 0, 1040);
        Assert.Equal(new(-1750, 120), WindowPlacement.Clamp(new(-1750, 120), left, 310, 450));
        var primary = new ScreenArea(0, 0, 1366, 728);
        Assert.Equal(new(0, 278), WindowPlacement.Clamp(new(-1750, 950), primary, 310, 450));
        Assert.Equal(new(1056, 0), WindowPlacement.Clamp(new(int.MaxValue, int.MinValue), primary, 310, 450));
    }

    [Fact]
    public void Widget_preferences_round_trip_and_malformed_values_preserve_existing_preferences()
    {
        var temporary = new TestSettings().DataDirectory;
        Directory.CreateDirectory(temporary);
        try
        {
            File.WriteAllText(Path.Combine(temporary, "settings.json"),
                """{"PortableMode":true,"CheckUpdatesOnStartup":false,"Theme":"Dark","WidgetOpacity":200,"WidgetLayout":"Hologram","WidgetColor":7,"WidgetItems":48,"WidgetSize":900,"WidgetX":-200,"WidgetY":"invalid","WidgetAlwaysOnTop":"yes"}""");
            var settings = new SettingsService(temporary, Path.Combine(temporary, "local"));
            Assert.True(settings.Settings.PortableMode);
            Assert.False(settings.Settings.CheckUpdatesOnStartup);
            Assert.Equal("Dark", settings.Settings.Theme);
            Assert.Equal(90, settings.Settings.WidgetOpacity);
            Assert.Null(settings.Settings.WidgetX);
            Assert.Null(settings.Settings.WidgetY);
            Assert.False(settings.Settings.WidgetAlwaysOnTop);
            // An unknown look falls back to the known one, and a widget without any component is never opened.
            Assert.Equal(WinCoreManager.Models.WidgetLook.Default with { Size = 150 }, WinCoreManager.Models.WidgetLook.From(settings.Settings));
            (settings.Settings.WidgetX, settings.Settings.WidgetY) = (-300, 120);
            settings.Settings.WidgetOpacity = 70;
            settings.Settings.WidgetAlwaysOnTop = true;
            settings.Save();
            var loaded = new SettingsService(temporary, Path.Combine(temporary, "local")).Settings;
            Assert.Equal((-300, 120, 70, true), (loaded.WidgetX, loaded.WidgetY, loaded.WidgetOpacity, loaded.WidgetAlwaysOnTop));
        }
        finally
        {
            File.Delete(Path.Combine(temporary, "settings.json"));
            Directory.Delete(temporary, recursive: false);
        }
    }

    [Fact]
    public Task Main_and_widget_share_acquisition_until_the_last_consumer_leaves() => WpfTestThread.Run(async () =>
    {
        var scheduler = new PulsedSensors();
        var panel = new SensorPanelViewModel(scheduler);
        panel.SetActive(true);
        await scheduler.Subscribed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var outputs = new List<SensorSnapshot>();
        var widget = panel.SubscribeWidget(outputs.Add);
        try
        {
            await scheduler.NextAsync();
            Assert.Single(outputs);
            Assert.Single(panel.Groups);
            panel.SetActive(false);
            await scheduler.NextAsync();
            Assert.Equal(2, outputs.Count);
            Assert.Equal(1, scheduler.Sessions);
            Assert.False(scheduler.Finished.Task.IsCompleted);

            widget.Dispose();
            await scheduler.Finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(2, outputs.Count);
        }
        finally
        {
            widget.Dispose();
            await panel.CloseAsync();
        }
    });

    [Fact]
    public async Task Scheduler_skips_storage_queries_for_a_widget_only_consumer()
    {
        var common = new CountProvider(SensorDemand.Common);
        var full = new CountProvider(SensorDemand.Full);
        var widget = new CountProvider(SensorDemand.Widget);
        var scheduler = new SensorScheduler(new ProviderFactory([common, full, widget]), TimeProvider.System, TimeSpan.FromMilliseconds(10));
        var demand = SensorDemand.Common | SensorDemand.Widget;
        await using (var session = scheduler.ObserveAsync(CancellationToken.None, () => demand).GetAsyncEnumerator())
        {
            Assert.True(await session.MoveNextAsync());
            Assert.Equal((1, 0, 1), (common.Reads, full.Reads, widget.Reads));
            demand |= SensorDemand.Full;
            Assert.True(await session.MoveNextAsync());
            Assert.Equal((2, 1, 2), (common.Reads, full.Reads, widget.Reads));
            demand = SensorDemand.Common | SensorDemand.Full;
            Assert.True(await session.MoveNextAsync());
            Assert.Equal((3, 2, 2), (common.Reads, full.Reads, widget.Reads));
        }
        Assert.True(common.Disposed && full.Disposed && widget.Disposed);
    }

    private sealed class PulsedSensors : ISensorScheduler
    {
        internal TaskCompletionSource Subscribed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly SemaphoreSlim _pulse = new(0);
        private readonly SemaphoreSlim _delivered = new(0);
        internal int Sessions { get; private set; }

        internal async Task NextAsync()
        {
            _pulse.Release();
            Assert.True(await _delivered.WaitAsync(TimeSpan.FromSeconds(5)));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }

        public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([EnumeratorCancellation] CancellationToken token)
        {
            Sessions++;
            Subscribed.TrySetResult();
            try
            {
                while (true)
                {
                    await _pulse.WaitAsync(token);
                    yield return new(DateTimeOffset.Now, [new("cpu/system", "CPU", [])], []);
                    _delivered.Release();
                }
            }
            finally { Finished.TrySetResult(); }
        }
    }

    private sealed class CountProvider(SensorDemand demand) : ISensorProvider
    {
        public string Category => "fixture";
        public TimeSpan Interval => TimeSpan.Zero;
        public SensorDemand Demand => demand;
        internal int Reads { get; private set; }
        internal bool Disposed { get; private set; }
        public SensorBatch Read(CancellationToken token) { Reads++; return SensorBatch.Empty; }
        public void Dispose() => Disposed = true;
    }

    private sealed class ProviderFactory(ISensorProvider[] providers) : ISensorProviderFactory
    {
        public IReadOnlyList<ISensorProvider> Create() => providers;
    }
}
