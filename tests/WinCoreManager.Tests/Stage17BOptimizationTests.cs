using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

// Etapa 17B: regression coverage for resource deduplication, Privacy caching/batching,
// Tweaks concurrent reads & lazy materialization, Process Monitor single-pass insights, and Widget expiry.
public sealed partial class MemoryOptimizationTests : IDisposable
{
    private readonly List<string> _tempDirs = [];

    public void Dispose()
    {
        foreach (var dir in _tempDirs)
        {
            if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, recursive: true);
        }
    }
    [Fact]
    public Task ThemeResources_installs_FeatureStyles_once_and_pages_do_not_remerge_Controls() => WpfTestThread.Run(() =>
    {
        var resources = Application.Current.Resources;
        ThemeResources.Install(resources, AppTheme.Dark);
        ThemeResources.Install(resources, AppTheme.Light);
        ThemeResources.Install(resources, AppTheme.Dark);

        Assert.Equal(1, resources.MergedDictionaries.Count(d => d.Source?.OriginalString.EndsWith("/Controls.xaml", StringComparison.Ordinal) == true));
        Assert.Equal(1, resources.MergedDictionaries.Count(d => d.Source?.OriginalString.EndsWith("/FeatureStyles.xaml", StringComparison.Ordinal) == true));

        var privacy = new PrivacyView();
        Assert.Empty(privacy.Resources.MergedDictionaries);
        Assert.NotNull(privacy.TryFindResource("StatusBadge"));
        Assert.NotNull(privacy.TryFindResource("Show"));
        return Task.CompletedTask;
    });

    [Fact]
    public void PrivacyPresentation_caches_collections_and_limits_notifications_to_changed_domain()
    {
        var fixture = new FakePrivacyPlatform();
        var service = new PrivacyService(fixture, new(TestTemp("priv-u")), new(TestTemp("priv-d")));
        var controls = new PrivacyControlsService(new FakePrivacyControlsPlatform(), new OptimizationService(new FakeOptimizationPlatform()));
        var model = new PrivacyViewModel(service, _ => Task.FromResult<IReadOnlyList<ProtectionReading>>([new("defender", ProtectionState.Enabled, "Test")]))
            .WithControls(controls);
        var pres = model.Presentation;
        pres.SelectedTab = 1;

        var firstControls = pres.PersonalControls;
        Assert.Same(firstControls, pres.PersonalControls);
        var firstFilters = pres.ServiceStateFilters;
        Assert.Same(firstFilters, pres.ServiceStateFilters);

        var notified = new List<string?>();
        pres.PropertyChanged += (_, args) => notified.Add(args.PropertyName);

        model.Protections = [new("defender", ProtectionState.Enabled, "Test")];
        Assert.Contains(nameof(PrivacyPresentation.ProtectionsText), notified);
        Assert.DoesNotContain(nameof(PrivacyPresentation.PersonalControls), notified);
        Assert.DoesNotContain(nameof(PrivacyPresentation.DeviceControls), notified);
        Assert.DoesNotContain(nameof(PrivacyPresentation.Services), notified);
        Assert.DoesNotContain(nameof(PrivacyPresentation.History), notified);
        Assert.Same(firstControls, pres.PersonalControls);

        notified.Clear();
        model.HistoryRows = [new HistoryRecord { Type = HistoryType.Privacy, Target = "advertising-id", Details = "Test", Message = "OK", Status = HistoryStatus.Success }];
        Assert.Contains(nameof(PrivacyPresentation.History), notified);
        Assert.DoesNotContain(nameof(PrivacyPresentation.PersonalControls), notified);
        Assert.DoesNotContain(nameof(PrivacyPresentation.DeviceControls), notified);
    }

    [Fact]
    public Task PrivacyPresentation_invalidates_cached_collections_on_language_change() => WpfTestThread.Run(() =>
    {
        var fixture = new FakePrivacyPlatform();
        var service = new PrivacyService(fixture, new(TestTemp("lang-u")), new(TestTemp("lang-d")));
        var model = new PrivacyViewModel(service);
        var pres = model.Presentation;
        LocalizationService.Current.Apply("pt-BR");
        var pt = pres.ServiceStateFilters;
        LocalizationService.Current.Apply("en-US");
        var en = pres.ServiceStateFilters;
        Assert.NotSame(pt, en);
        Assert.NotEqual(pt[0], en[0]);
        return Task.CompletedTask;
    });

    [Fact]
    public async Task PrivacyPresentation_batches_session_load_notifications_and_flushes_on_cancel()
    {
        var gate = new TaskCompletionSource();
        var fixture = new FakePrivacyPlatform();
        var service = new PrivacyService(fixture, new(TestTemp("batch-u")), new(TestTemp("batch-d")));
        var controls = new PrivacyControlsService(new DelayedPrivacyControlsPlatform(gate.Task), new OptimizationService(new FakeOptimizationPlatform()));
        var model = new PrivacyViewModel(service, async token =>
        {
            await gate.Task.WaitAsync(token);
            return [new("defender", ProtectionState.Enabled, "Test")];
        }).WithControls(controls);
        model.ConfigureSession();
        model.Presentation.SelectedTab = 1;

        var personalNotifications = 0;
        model.Presentation.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(PrivacyPresentation.PersonalControls)) personalNotifications++;
        };

        var policiesRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(PrivacyViewModel.Options) && model.Options.Count > 0)
                policiesRead.TrySetResult();
        };
        var refresh = model.RefreshCommand.ExecuteAsync(null);
        await policiesRead.Task.WaitAsync(TimeSpan.FromSeconds(5));
        // Options completed while session load is still running: cache is fresh on direct read, UI burst deferred.
        Assert.NotEmpty(model.Options);
        Assert.Equal(0, personalNotifications);

        gate.SetResult();
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));
        var deadline = Environment.TickCount64 + 2000;
        while (model.RefreshCommand.IsRunning && Environment.TickCount64 < deadline) await Task.Yield();
        Assert.False(model.RefreshCommand.IsRunning);
        Assert.Equal(1, personalNotifications);
        Assert.NotEmpty(model.Presentation.PersonalControls);
    }

    [Fact]
    public async Task BackgroundAppsService_reads_policy_and_packaged_apps_concurrently()
    {
        var policyEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appxEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var platform = new BarrierBackgroundPlatform(policyEntered, appxEntered);
        var service = new BackgroundAppsService(platform, new WindowsBackgroundAppsJournal(TestTemp("bg-j")), new NoopHistory());

        // If ReadPolicy and ReadPackagedAppsAsync ran sequentially, each waiting on the other would time out.
        var snapshot = await service.ReadAsync(default).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(snapshot.IsComplete);
        Assert.True(policyEntered.Task.IsCompletedSuccessfully);
        Assert.True(appxEntered.Task.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task BackgroundAppsService_cancellation_during_concurrent_read_cancels_cleanly()
    {
        using var cts = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var platform = new CancellableBackgroundPlatform(started);
        var service = new BackgroundAppsService(platform, new WindowsBackgroundAppsJournal(TestTemp("bg-c")), new NoopHistory());

        var read = service.ReadAsync(cts.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void OfficialAppx_background_script_validates_families_and_omits_icon_and_dism_overhead()
    {
        var script = OfficialAppx.BuildCurrentBackgroundAppsScript(BackgroundAppsService.BackgroundAppFamilies);
        var body = script[OfficialAppx.PackagePolicy.Length..];
        Assert.Contains("Get-ExternalDependencies", body);
        Assert.Contains("Get-Protection", body);
        Assert.DoesNotContain("Get-IconIdentity", body);
        Assert.DoesNotContain("Get-ProvisionedPackages", body);
        Assert.DoesNotContain("Dism.psd1", body);
        Assert.Throws<ArgumentException>(() => OfficialAppx.BuildCurrentBackgroundAppsScript(["bad'; Write-Host 'pwn"]));
    }

    [Fact]
    public void WindowsBackgroundAppsPlatform_ReadRunningState_finds_current_process_via_Win32()
    {
        var platform = new WindowsBackgroundAppsPlatform();
        var state = platform.ReadRunningState();
        var currentPath = Environment.ProcessPath;
        Assert.False(string.IsNullOrEmpty(currentPath));
        var expectedName = System.IO.Path.GetFileName(currentPath);
        Assert.Contains(state.Processes, p => string.Equals(p.FileName, expectedName, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public Task TweaksPage_materializes_animation_options_together_with_the_unified_page() => WpfTestThread.Run(() =>
    {
        var fixture = new WindowsFeaturesFixture();
        var model = fixture.TweaksPage;
        model.HasOptimization = true;
        model.ConfigureSession();
        var page = new TweaksPage { DataContext = model };
        var window = new Window { Width = 1280, Height = 820, ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Content = page };
        try
        {
            window.Show();
            window.UpdateLayout();
            var animBorder = Assert.IsType<Border>(page.FindName("AnimationOptions"));
            Assert.Single(Descendants<ComboBox>(animBorder));
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task PrivacyView_lazy_materializes_optional_card_actions_and_service_details() => WpfTestThread.Run(async () =>
    {
        var fixture = new FakePrivacyPlatform();
        var service = new PrivacyService(fixture, new(TestTemp("pv-u")), new(TestTemp("pv-d")));
        var controls = new PrivacyControlsService(new FakePrivacyControlsPlatform(), new OptimizationService(new FakeOptimizationPlatform()));
        var model = new PrivacyViewModel(service, _ => Task.FromResult<IReadOnlyList<ProtectionReading>>([]))
            .WithControls(controls);
        model.ConfigureSession();
        await model.RefreshCommand.ExecuteAsync(null);
        model.Presentation.SelectedTab = 1;

        var view = new PrivacyView { DataContext = model.Presentation };
        var window = new Window { Width = 1280, Height = 820, ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Content = view };
        try
        {
            window.Show();
            window.UpdateLayout();
            // The diagnostics category has no controls with optional detail reads.
            var readDetailLabel = LocalizationService.Current["Privacy16.ReadDetail"];
            Assert.DoesNotContain(Descendants<Button>(view), b => Equals(b.Content, readDetailLabel));
            // The only selector is the category picker.
            Assert.Single(Descendants<ComboBox>(view));
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task ArcGauge_renders_across_values_and_brush_changes() => WpfTestThread.Run(() =>
    {
        var gauge = new ArcGauge { Width = 92, Height = 92, Track = Brushes.Gray, Stroke = Brushes.DeepSkyBlue };
        var window = new Window { Width = 120, Height = 120, ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Content = gauge };
        try
        {
            window.Show();
            foreach (var v in new[] { double.NaN, 0.0, 44.0, 100.0 })
            {
                gauge.Value = v;
                window.UpdateLayout();
            }
            gauge.Stroke = Brushes.Orange;
            gauge.Track = Brushes.LightGray;
            window.UpdateLayout();
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Fact]
    public void WidgetTelemetry_Expire_returns_false_when_fresh_and_true_when_expired()
    {
        var telemetry = new WidgetTelemetry();
        var now = DateTimeOffset.UtcNow;
        var cpu = HardwareReading.Create("cpu/system", LocalizationService.Source("Message.TotalUtilization"), 42.0, "test", now, "%");
        var snap = new SensorSnapshot(now, [new SensorGroup("cpu/system", "CPU", [cpu])], [])
        { Memory = new TimedMemorySample(new(16_000, 8_000, 50), now) };
        telemetry.Apply(snap, "Test CPU");

        Assert.False(telemetry.Expire(now.AddSeconds(2)));
        Assert.True(telemetry.Expire(now.AddSeconds(15)));
        Assert.False(telemetry.Expire(now.AddSeconds(16)));
    }

    [Fact]
    public Task ProcessMonitor_single_pass_insights_identifies_leaders_and_hung_count() => WpfTestThread.Run(() =>
    {
        var sensors = new SensorPanelViewModel(new HardwareTestScheduler());
        var vm = new ProcessMonitorViewModel(sensors, new NoopHistory());
        var now = DateTimeOffset.UtcNow;
        var created = now.AddMinutes(-5).ToFileTime();
        var s1 = new ProcessSample(new(1001, created), 0, "Alpha.exe", null, 1, 4, 20, 100UL << 20, 50UL << 20, null, null, null, true, ProcessProtection.Candidate) { Cpu = 12.5, ReadRate = 1000, WriteRate = 0, PrivateWorkingSet = 40UL << 20 };
        var s2 = new ProcessSample(new(1002, created + 1), 0, "Beta.exe", null, 1, 8, 40, 500UL << 20, 200UL << 20, null, null, null, false, ProcessProtection.Candidate) { Cpu = 65.0, Gpu = 30.0, ReadRate = 9000, WriteRate = 0, PrivateWorkingSet = 180UL << 20 };
        vm.Apply(new ProcessFrame(now, 1, [s1, s2], true));

        var highlights = vm.Highlights.ToDictionary(card => card.Label);
        Assert.Equal(5, highlights.Count);
        // RC.25 (d572bb3): leaders show the friendly name without the ".exe" extension.
        foreach (var key in new[] { "CpuNow", "ProcessMemory", "Gpu", "Io" })
            Assert.Equal("Beta", highlights[ProcessMonitorViewModel.L(key)].Name);
        Assert.Equal("1", highlights[ProcessMonitorViewModel.L("Hung")].Amount);
        Assert.DoesNotContain(ProcessMonitorViewModel.L("CpuSustained"), highlights.Keys);
        Assert.Equal(ProcessMonitorViewModel.L("Highlight.CpuSampling"), vm.PersistentCpuNote);
        return Task.CompletedTask;
    });

    private string TestTemp(string tag)
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wincore-17b-" + tag + "-" + Guid.NewGuid().ToString("N")[..8]);
        System.IO.Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private sealed class InMemorySettings : ISettingsService
    {
        public AppSettings Settings { get; } = new();
        public string DataDirectory => System.IO.Path.GetTempPath();
        public string HistoryDatabasePath => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "h.db");
        public void Save() { }
    }

    private sealed class NoopHistory : IHistoryService
    {
        public Task InitializeAsync() => Task.CompletedTask;
        public Task AddAsync(HistoryRecord record) => Task.CompletedTask;
        public Task<IReadOnlyList<HistoryRecord>> QueryAsync(HistoryFilter filter) => Task.FromResult<IReadOnlyList<HistoryRecord>>([]);
        public Task<IReadOnlyList<HistoryRecord>> RecentAsync(int limit = 200) => Task.FromResult<IReadOnlyList<HistoryRecord>>([]);
        public Task<int> ClearAsync() => Task.FromResult(0);
        public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff) => Task.FromResult(0);
    }

    private sealed class FakePrivacyPlatform : IPrivacyPlatform
    {
        public bool CanWrite(PrivacyOption option) => true;
        public ManagementAuthority ReadAuthority() => ManagementAuthority.Local;
        public OperationAccess Access(PrivacyOption option) => OperationAccess.Available;
        public bool MdmConfigured(PrivacyOption option) => false;
        public int? Read(PrivacyOption option) => null;
        public PrivacyPreference ReadPreference(PrivacyOption option) => PrivacyPreference.Unknown;
        public bool CompareExchange(PrivacyOption option, int? expected, int? desired) => true;
    }

    private sealed class FakeOptimizationPlatform : IOptimizationPlatform
    {
        public OptimizationEnvironment Environment() => new(26100, true, true, true);
        public OptimizationObservation Read(OptimizationDefinition definition, OptimizationEnvironment environment) => OptimizationObservation.Unknown;
        public bool Open(string destination) => true;
        public Task<OptimizationObservation> ReadDeliveryAsync(CancellationToken token) => Task.FromResult(OptimizationObservation.Unknown);
    }

    private sealed class FakePrivacyControlsPlatform : IPrivacyControlsPlatform
    {
        public OptimizationEnvironment Environment() => new(26100, true, true, true);
        public Task<IReadOnlyList<PrivacyControlReading>> ReadAsync(OptimizationEnvironment environment, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<PrivacyControlReading>>(PrivacyControls.Catalog.Select(c => new PrivacyControlReading(c, PrivacySignal.Unknown)).ToArray());
        public PrivacyControlReading ReadRecall(PrivacyControl control, OptimizationEnvironment environment, CancellationToken token) => new(control, PrivacySignal.Unknown);
        public bool Open(string uri) => true;
    }

    private sealed class DelayedPrivacyControlsPlatform(Task gate) : IPrivacyControlsPlatform
    {
        public OptimizationEnvironment Environment() => new(26100, true, true, true);
        public async Task<IReadOnlyList<PrivacyControlReading>> ReadAsync(OptimizationEnvironment environment, CancellationToken token)
        {
            await gate.WaitAsync(token);
            return PrivacyControls.Catalog.Select(c => new PrivacyControlReading(c, PrivacySignal.On)).ToArray();
        }
        public PrivacyControlReading ReadRecall(PrivacyControl control, OptimizationEnvironment environment, CancellationToken token) => new(control, PrivacySignal.Unknown);
        public bool Open(string uri) => true;
    }

    private sealed class BarrierBackgroundPlatform(TaskCompletionSource policyEntered, TaskCompletionSource appxEntered) : IBackgroundAppsPlatform
    {
        public async Task<IReadOnlyList<PackagedBackgroundApp>?> ReadPackagedAppsAsync(CancellationToken token)
        {
            appxEntered.TrySetResult();
            await policyEntered.Task.WaitAsync(TimeSpan.FromSeconds(2), token);
            return [];
        }
        public BackgroundRunningState ReadRunningState() => BackgroundRunningState.Empty;
        public BackgroundAppsPolicy ReadPolicy(CancellationToken token = default)
        {
            policyEntered.TrySetResult();
            appxEntered.Task.Wait(TimeSpan.FromSeconds(2), token);
            return BackgroundAppsPolicy.Default;
        }
        public BackgroundAppPermission? ReadPermission(string family) => null;
        public bool WritePermission(string family, BackgroundAppPermission permission) => false;
    }

    private sealed class CancellableBackgroundPlatform(TaskCompletionSource started) : IBackgroundAppsPlatform
    {
        public async Task<IReadOnlyList<PackagedBackgroundApp>?> ReadPackagedAppsAsync(CancellationToken token)
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return [];
        }
        public BackgroundRunningState ReadRunningState() => BackgroundRunningState.Empty;
        public BackgroundAppsPolicy ReadPolicy(CancellationToken token = default)
        {
            started.TrySetResult();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
            token.ThrowIfCancellationRequested();
            return BackgroundAppsPolicy.Default;
        }
        public BackgroundAppPermission? ReadPermission(string family) => null;
        public bool WritePermission(string family, BackgroundAppPermission permission) => false;
    }
}
