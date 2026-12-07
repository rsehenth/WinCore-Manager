using System.IO;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

// Etapa 18: regression coverage for P1/P2 audit fixes and deterministic authorized Process Monitor action paths.
public sealed class Stage18AuditTests
{
    [Fact]
    public Task PrivacyPresentation_services_remain_actionable_when_session_load_finishes_on_services_tab() => WpfTestThread.Run(async () =>
    {
        var temp = CreateTemp("priv-svc");
        try
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var privPlatform = new MinimalPrivacyPlatform();
            var controlsPlatform = new GatedPrivacyControlsPlatform(gate.Task);
            var serviceInventory = new PrivacyServiceInventory(new ManageableServicePlatform(), new FunctionalStateStore(Path.Combine(temp, "svc")));
            var model = new PrivacyViewModel(
                new PrivacyService(privPlatform, new(Path.Combine(temp, "u")), new(Path.Combine(temp, "d"))),
                _ => Task.FromResult<IReadOnlyList<ProtectionReading>>([]),
                services: serviceInventory)
                .WithControls(new PrivacyControlsService(controlsPlatform, new OptimizationService(new StubOptimizationPlatform())));
            model.ConfirmServiceChange = (_, _) => true;
            model.ConfirmServiceControl = (_, _) => true;
            model.ConfigureSession();

            // First full load + Services snapshot
            model.Open();
            gate.SetResult();
            await model.RefreshCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(5));
            model.Presentation.SelectedTab = 3;
            await WaitUntilAsync(() => !model.ReadingServices && model.ServicesRead.Count > 0);
            Assert.True(model.Presentation.Services.Single(s => s.TechnicalName == "DiagTrack").ShowApply);

            // Simulate returning from native settings while staying on Services tab (_servicesSnapshot is still true,
            // so only controls/policies reload via Page.Load.RunAsync and FlushDeferred runs while RefreshCommand.IsRunning is true).
            var secondGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            controlsPlatform.Gate = secondGate.Task;
            Assert.True(model.OpenControl(PrivacyControls.Catalog[0], PrivacyControls.Catalog[0].Destinations[0]));
            model.RefreshAfterNativeSettings();
            await Task.Delay(25);
            secondGate.SetResult();
            await model.RefreshCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitUntilAsync(() => !model.RefreshCommand.IsRunning);

            var row = model.Presentation.Services.Single(s => s.TechnicalName == "DiagTrack");
            Assert.True(row.ShowApply);
            Assert.NotEmpty(row.Targets);
            Assert.True(row.CanStop);
            model.StopReads();
        }
        finally { TryDelete(temp); }
    });

    [Fact]
    public Task PrivacyPresentation_batching_flushes_cleanly_on_cancel() => WpfTestThread.Run(async () =>
    {
        var temp = CreateTemp("priv-cancel");
        try
        {
            var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var controlsPlatform = new GatedPrivacyControlsPlatform(never.Task);
            var model = new PrivacyViewModel(
                new PrivacyService(new MinimalPrivacyPlatform(), new(Path.Combine(temp, "u")), new(Path.Combine(temp, "d"))),
                async token => { await never.Task.WaitAsync(token); return []; })
                .WithControls(new PrivacyControlsService(controlsPlatform, new OptimizationService(new StubOptimizationPlatform())));
            model.ConfigureSession();
            model.Presentation.SelectedTab = 1;

            var personalChanged = 0;
            model.Presentation.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PrivacyPresentation.PersonalControls)) personalChanged++;
            };

            model.Open();
            await WaitUntilAsync(() => model.Page.Load.Running && model.Options.Count > 0);
            Assert.Equal(0, personalChanged);

            model.CancelReads();
            await model.RefreshCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitUntilAsync(() => !model.RefreshCommand.IsRunning);

            Assert.Equal(1, personalChanged);
            Assert.False(model.Presentation.IsLoading);
            model.StopReads();
        }
        finally { TryDelete(temp); }
    });

    [Fact]
    public Task Tweaks_native_settings_open_invalidates_exact_animation_and_hibernation_phases() => WpfTestThread.Run(async () =>
    {
        var temp = CreateTemp("tweaks-inv");
        try
        {
            var history = new FakeHistoryService();
            var fixture = new WindowsFeaturesFixture(history);
            var countingTweaks = new CountingTweakPlatform(fixture.System);
            var tweakService = new TweakService(countingTweaks, fixture.Journal, history, fixture.Tools);
            var optPlatform = new StubOptimizationPlatform();
            var hiberPlatform = new CountingHibernationPlatform();
            var optService = new OptimizationService(optPlatform, sessionCaching: true);
            var hiberService = new HibernationService(hiberPlatform, new FunctionalStateStore(Path.Combine(temp, "hiber")), history);
            var model = new TweaksViewModel(tweakService, fixture.Restore, fixture.Confirmation);
            model.AttachOptimization(optService, hiberService);
            model.ConfigureSession(new InMemorySettings { Settings = { TweaksMode = "Advanced" } });

            await model.OpenAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await model.AdvancedRead.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, hiberPlatform.Reads);

            var hiberRow = model.OptimizationGroups.SelectMany(g => g.Rows).Single(r => r.IsHibernation);
            await model.OpenOptimizationCommand.ExecuteAsync(hiberRow);
            model.RefreshAfterNativeSettings();
            await model.OpenAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(hiberPlatform.Reads >= 2);

            var animReadsBefore = countingTweaks.AnimationReads;
            var animRow = new OptimizationRow(new(OptimizationCatalog.Animation, OptimizationObservation.Unknown, CanOpen: true));
            model.OptimizationGroups = [.. model.OptimizationGroups, new OptimizationGroup("Test", [animRow])];
            await model.OpenOptimizationCommand.ExecuteAsync(animRow);
            model.RefreshAfterNativeSettings();
            await model.OpenAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(countingTweaks.AnimationReads > animReadsBefore);

            model.StopQueries();
            optService.Dispose();
        }
        finally { TryDelete(temp); }
    });

    [Fact]
    public async Task DeliveryOptimization_invalidation_during_inflight_query_prevents_stale_cache_publication()
    {
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstGate = new TaskCompletionSource<OptimizationObservation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var platform = new DelegateOptimizationPlatform(token =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                firstStarted.TrySetResult();
                return firstGate.Task; // Simulates an in-flight PowerShell query that does not cancel immediately
            }
            return Task.FromResult(new OptimizationObservation(OptimizationState.Observed, "Fresh"));
        });
        using var service = new OptimizationService(platform, sessionCaching: true);

        var firstRead = service.ReadDeliveryAsync(default);
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));

        // Invalidate while flight #1 is still running (e.g. returning from native Windows Settings)
        service.InvalidateDelivery();

        // Late completion of flight #1 must NOT poison the cache and must be rejected
        firstGate.SetResult(new OptimizationObservation(OptimizationState.Observed, "Stale"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstRead.WaitAsync(TimeSpan.FromSeconds(3)));

        // Subsequent read MUST execute a fresh generation and return "Fresh"
        var fresh = await service.ReadDeliveryAsync(default).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("Fresh", fresh.Observation.Detail);
        Assert.Equal(2, calls);
    }

    [Fact]
    public Task DeliveryOptimization_invalidation_in_flight_does_not_throw_or_error_in_viewmodels() => WpfTestThread.Run(async () =>
    {
        var temp = CreateTemp("do-vm");
        try
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var gate = new TaskCompletionSource<OptimizationObservation>(TaskCreationOptions.RunContinuationsAsynchronously);
            var optPlatform = new DelegateOptimizationPlatform(_ => { started.TrySetResult(); return gate.Task; });
            using var optService = new OptimizationService(optPlatform, sessionCaching: true);

            var fixture = new WindowsFeaturesFixture();
            var tweaks = new TweaksViewModel(fixture.Tweaks, fixture.Restore, fixture.Confirmation);
            tweaks.AttachOptimization(optService);
            tweaks.ConfigureSession(new InMemorySettings { Settings = { TweaksMode = "Advanced" } });
            await tweaks.OpenAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await tweaks.AdvancedRead.WaitAsync(TimeSpan.FromSeconds(5));

            var deliveryTask = tweaks.RefreshDeliveryCommand.ExecuteAsync(null);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            optService.InvalidateDelivery();
            gate.SetResult(new OptimizationObservation(OptimizationState.Observed, "Stale"));
            await deliveryTask.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal("", tweaks.OptimizationStatus);

            var started2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var gate2 = new TaskCompletionSource<OptimizationObservation>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var optService2 = new OptimizationService(new DelegateOptimizationPlatform(_ => { started2.TrySetResult(); return gate2.Task; }), sessionCaching: true);
            var privacy = new PrivacyViewModel(
                new PrivacyService(new MinimalPrivacyPlatform(), new(Path.Combine(temp, "u")), new(Path.Combine(temp, "d"))),
                _ => Task.FromResult<IReadOnlyList<ProtectionReading>>([]))
                .WithControls(new PrivacyControlsService(new GatedPrivacyControlsPlatform(Task.CompletedTask), optService2, shareEnvironment: true));
            privacy.ConfigureSession();
            privacy.Open();
            await privacy.RefreshCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(5));

            var deliveryControl = PrivacyControls.Catalog.Single(c => c.Category == PrivacyCategory.Network);
            var detailTask = privacy.ReadControlDetailAsync(deliveryControl, CancellationToken.None);
            await started2.Task.WaitAsync(TimeSpan.FromSeconds(3));
            optService2.InvalidateDelivery();
            gate2.SetResult(new OptimizationObservation(OptimizationState.Observed, "Stale"));
            await detailTask.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Null(privacy.Error);

            tweaks.StopQueries();
            privacy.StopReads();
        }
        finally { TryDelete(temp); }
    });

    [Fact]
    public async Task SettingsLoadProgress_stale_run_cannot_clear_Running_of_newer_run()
    {
        var progress = new SettingsLoadProgress();
        var oldGate = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var newGate = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var oldCts = new CancellationTokenSource();
        var oldRun = progress.RunAsync([("SettingsPage.Phase.Power", () => oldGate.Task)], oldCts.Token);
        Assert.True(progress.Running);

        oldCts.Cancel();
        var newRun = progress.RunAsync([("SettingsPage.Phase.Power", () => newGate.Task)], CancellationToken.None);
        Assert.True(progress.Running);

        oldGate.SetResult(true);
        await oldRun;
        // Stale run's finally MUST NOT have cleared Running for newRun!
        Assert.True(progress.Running);

        newGate.SetResult(true);
        await newRun;
        Assert.False(progress.Running);
        Assert.Equal(100, progress.Percent);
    }

    [Fact]
    public void FunctionalStateStore_read_shares_delete_consistent_with_tweak_journals()
    {
        var temp = CreateTemp("state-share");
        try
        {
            var store = new FunctionalStateStore(temp);
            using var held = store.Lock();
            store.Save("hibernation", new StateProbe(1, "before"), replace: false);
            var path = Path.Combine(temp, "hibernation.json");
            using (var reader = WinCoreManager.Services.Startup.WindowsStartupFileMove.OpenVerifiedFileForRead(path, allowReplacement: true))
            {
                // A verified read opened with FILE_SHARE_READ|FILE_SHARE_DELETE must not block another verified read or Delete.
                var concurrent = store.Read<StateProbe>("hibernation");
                Assert.Equal("before", concurrent?.Stage);
                Assert.True(reader.Length > 0);
            }
            store.Save("hibernation", new StateProbe(1, "after"), replace: true);
            var latest = store.Read<StateProbe>("hibernation");
            Assert.Equal("after", latest?.Stage);
        }
        finally { TryDelete(temp); }
    }

    [Fact]
    public Task ProcessMonitor_authorized_actions_exercise_close_terminate_tree_cancel_change_partial_busy_and_history() => WpfTestThread.Run(async () =>
    {
        var temp = CreateTemp("pm-auth");
        try
        {
            var settings = new PathSettings(temp);
            var history = new HistoryService(settings);

            var chromePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Google\Chrome\Application\chrome.exe");
            var rootTime = DateTimeOffset.UtcNow.AddMinutes(-10).ToFileTime();
            var childTime = DateTimeOffset.UtcNow.AddMinutes(-5).ToFileTime();
            var root = EligibleSample(4100, rootTime, 1, "chrome.exe", chromePath);
            var child = EligibleSample(4101, childTime, 4100, "chrome.exe", chromePath);

            var inventory = new MutableProcessInventory([root, child]);
            var runtime = new FakeProcessActionRuntime(chromePath, "Google LLC", "Google LLC");
            runtime.Register(root, window: 0x1001);
            runtime.Register(child, window: 0x1002);

            var idle = true;
            var vm = new ProcessMonitorViewModel(new SensorPanelViewModel(new HardwareTestScheduler()), history, inventory, runtime)
            {
                OperationsIdle = () => idle
            };
            vm.SetActive(true);
            vm.Apply(new ProcessFrame(DateTimeOffset.UtcNow, 1, [root, child], true));
            vm.Selected = vm.CurrentRows.Single(r => r.Pid == 4100);

            // 1. Concurrent WinCore operation blocks before any native action
            idle = false;
            var confirmCalls = 0;
            await vm.ActAsync(ProcessAction.Terminate, (_, _) => { confirmCalls++; return true; });
            Assert.Equal(0, confirmCalls);
            Assert.Empty(runtime.TerminatedPids);
            Assert.Equal(LocalizationService.Current["ProcessMonitor.Outcome.Busy"], vm.ActionStatus);

            // 2. Confirmation cancelled -> Cancelled, zero terminations, recorded in SQLite
            idle = true;
            await vm.ActAsync(ProcessAction.Terminate, (_, msg) => { confirmCalls++; Assert.Contains("chrome.exe", msg); return false; });
            Assert.Equal(1, confirmCalls);
            Assert.Empty(runtime.TerminatedPids);
            Assert.Equal(LocalizationService.Current["ProcessMonitor.Outcome.Cancelled"], vm.ActionStatus);

            // 3. Normal close (WM_CLOSE) -> Closed without forced confirmation
            await vm.ActAsync(ProcessAction.Close, (_, _) => throw new InvalidOperationException("Close should not ask forced confirmation"));
            Assert.Contains(4100, runtime.ClosedPids);
            Assert.Equal(LocalizationService.Current["ProcessMonitor.Outcome.Closed"], vm.ActionStatus);

            // 4. Identity changed between confirmation and ExecuteAsync -> Changed, zero termination
            runtime.ResetProcess(root);
            await vm.ActAsync(ProcessAction.Terminate, (_, _) =>
            {
                runtime.MutateCreated(4100, rootTime + 999);
                return true;
            });
            Assert.Empty(runtime.TerminatedPids);
            Assert.Equal(LocalizationService.Current["ProcessMonitor.Outcome.Changed"], vm.ActionStatus);

            // 5. Authorized forced termination -> Terminated + recorded in SQLite history
            runtime.ResetProcess(root);
            await vm.ActAsync(ProcessAction.Terminate, (_, _) => true);
            Assert.Contains(4100, runtime.TerminatedPids);
            Assert.Equal(LocalizationService.Current["ProcessMonitor.Outcome.Terminated"], vm.ActionStatus);

            // 6. Authorized tree termination (child before root) -> Terminated + summary & per-member SQLite history
            runtime.ResetProcess(root);
            runtime.ResetProcess(child);
            runtime.TerminatedPids.Clear();
            await vm.ActAsync(ProcessAction.Tree, (_, msg) =>
            {
                Assert.Contains("4101", msg);
                Assert.Contains("4100", msg);
                return true;
            });
            Assert.Equal([4101, 4100], runtime.TerminatedPids);
            Assert.Equal(LocalizationService.Current["ProcessMonitor.Outcome.Terminated"], vm.ActionStatus);

            // 7. Partial tree outcome (child terminates, root fails with AccessDenied) -> Partial
            runtime.ResetProcess(root);
            runtime.ResetProcess(child);
            runtime.TerminatedPids.Clear();
            runtime.DenyTerminate(4100);
            await vm.ActAsync(ProcessAction.Tree, (_, _) => true);
            Assert.Equal([4101], runtime.TerminatedPids);
            Assert.Equal(LocalizationService.Current["ProcessMonitor.Outcome.Partial"], vm.ActionStatus);

            // Verify SQLite history captured all actions cleanly
            var stored = await history.QueryAsync(new HistoryFilter { Type = HistoryType.ProcessMonitor, Limit = 50 });
            Assert.Contains(stored, r => r.Status == HistoryStatus.Cancelled);
            Assert.Contains(stored, r => r.Status == HistoryStatus.Success && r.Target.Contains("4100"));
            Assert.Contains(stored, r => r.Status == HistoryStatus.Interrupted); // Partial tree

            await vm.CloseAsync();
        }
        finally { TryDelete(temp); }
    });

    private static ProcessSample EligibleSample(int pid, long created, int parentPid, string exe, string path) =>
        new(new(pid, created), parentPid, exe, path, 1, 4, 30, 50UL << 20, 40UL << 20, null, null, null, true, ProcessProtection.Candidate)
        { Owner = "S-1-5-21-USER" };

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 4000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 >= deadline) throw new TimeoutException("Condition not met in time.");
            await Task.Delay(15);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        }
    }

    private static string CreateTemp(string tag) =>
        Directory.CreateTempSubdirectory($"wincore-stage18-{tag}-").FullName;

    private static void TryDelete(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed record StateProbe(int Version, string Stage);

    private sealed class InMemorySettings : ISettingsService
    {
        public AppSettings Settings { get; } = new();
        public string DataDirectory => Path.GetTempPath();
        public string HistoryDatabasePath => Path.Combine(Path.GetTempPath(), "s18.db");
        public void Save() { }
    }

    private sealed class PathSettings(string root) : ISettingsService
    {
        public AppSettings Settings { get; } = new();
        public string DataDirectory => root;
        public string HistoryDatabasePath => Path.Combine(root, "history.db");
        public void Save() { }
    }

    private sealed class MinimalPrivacyPlatform : IPrivacyPlatform
    {
        public bool CanWrite(PrivacyOption option) => true;
        public ManagementAuthority ReadAuthority() => ManagementAuthority.Local;
        public OperationAccess Access(PrivacyOption option) => OperationAccess.Available;
        public bool MdmConfigured(PrivacyOption option) => false;
        public int? Read(PrivacyOption option) => null;
        public PrivacyPreference ReadPreference(PrivacyOption option) => PrivacyPreference.Unknown;
        public bool CompareExchange(PrivacyOption option, int? expected, int? desired) => true;
    }

    private sealed class GatedPrivacyControlsPlatform(Task gate) : IPrivacyControlsPlatform
    {
        public Task Gate { get; set; } = gate;
        public OptimizationEnvironment Environment() => new(26100, true, true, true);
        public async Task<IReadOnlyList<PrivacyControlReading>> ReadAsync(OptimizationEnvironment environment, CancellationToken token)
        {
            await Gate.WaitAsync(token);
            return PrivacyControls.Catalog.Select(c => new PrivacyControlReading(c, PrivacySignal.On)).ToArray();
        }
        public PrivacyControlReading ReadRecall(PrivacyControl control, OptimizationEnvironment environment, CancellationToken token) => new(control, PrivacySignal.Unknown);
        public bool Open(string uri) => true;
    }

    private sealed class ManageableServicePlatform : IServiceInventoryPlatform
    {
        public OperationAccess ChangeAccess(string name) => OperationAccess.Available;
        public ManagementAuthority ReadAuthority() => ManagementAuthority.Local;
        public bool? LocalServicePolicy(string name) => false;
        public bool? InUse(string name) => false;
        public ServiceSnapshot? Query(string name) => name == "DiagTrack"
            ? new(0x20, @"%SystemRoot%\System32\svchost.exe -k utcsvc -p", 2, false, false)
            : null;
        public ServiceReading Read(string name) => name == "DiagTrack"
            ? new(name, ServiceRunState.Running, ServiceStartMode.Automatic)
            : new(name, ServiceRunState.Unavailable, ServiceStartMode.Unknown);
    }

    private sealed class StubOptimizationPlatform : IOptimizationPlatform
    {
        public OptimizationEnvironment Environment() => new(26100, true, true, true);
        public OptimizationObservation Read(OptimizationDefinition definition, OptimizationEnvironment environment) => OptimizationObservation.Unknown;
        public bool Open(string destination) => true;
        public Task<OptimizationObservation> ReadDeliveryAsync(CancellationToken token) => Task.FromResult(OptimizationObservation.Unknown);
    }

    private sealed class DelegateOptimizationPlatform(Func<CancellationToken, Task<OptimizationObservation>> readDelivery) : IOptimizationPlatform
    {
        public OptimizationEnvironment Environment() => new(26100, true, true, true);
        public OptimizationObservation Read(OptimizationDefinition definition, OptimizationEnvironment environment) => OptimizationObservation.Unknown;
        public bool Open(string destination) => true;
        public Task<OptimizationObservation> ReadDeliveryAsync(CancellationToken token) => readDelivery(token);
    }

    private sealed class CountingTweakPlatform(ITweakPlatform inner) : ITweakPlatform
    {
        private int _animationReads;
        public int AnimationReads => Volatile.Read(ref _animationReads);
        public Guid ReadActivePlan() => inner.ReadActivePlan();
        public bool HasBattery() => inner.HasBattery();
        public TweakReading Read(TweakAddress address)
        {
            if (address.Setting == TweakSetting.ControlAnimation) Interlocked.Increment(ref _animationReads);
            return inner.Read(address);
        }
        public void Write(TweakAddress address, TweakValue before, TweakValue value) => inner.Write(address, before, value);
    }

    private sealed class CountingHibernationPlatform : IHibernationPlatform
    {
        public int Reads { get; private set; }
        public OperationAccess Access() => OperationAccess.Available;
        public string UserSid() => "S-1-5-21-18";
        public HibernationConfiguration Read() { Reads++; return new(true, true, 2, true, true, 1, 0, 1, null); }
        public Task<bool> SetEnabledAsync(bool enabled) => Task.FromResult(true);
    }

    private sealed class MutableProcessInventory(IReadOnlyList<ProcessSample> samples) : IProcessInventory
    {
        public IReadOnlyList<ProcessSample> Samples { get; set; } = samples;
        public ProcessFrame Read(CancellationToken token, bool includeWindows = true) => new(DateTimeOffset.UtcNow, 1, Samples, true);
    }

    private sealed class FakeProcessActionRuntime(string path, string company, string publisher) : IProcessActionRuntime
    {
        private sealed class FakeHandle(int pid) : IProcessTargetHandle
        {
            public int Pid { get; } = pid;
            public void Dispose() { }
        }
        private sealed class NoopPin : IDisposable { public void Dispose() { } }

        private sealed class ProcState
        {
            public long Created;
            public bool Exited;
            public nint Window;
            public bool DenyTerminate;
        }

        private readonly Dictionary<int, ProcState> _procs = [];
        public List<int> ClosedPids { get; } = [];
        public List<int> TerminatedPids { get; } = [];

        public void Register(ProcessSample sample, nint window) =>
            _procs[sample.Id.Pid] = new() { Created = sample.Id.Created, Window = window };

        public void ResetProcess(ProcessSample sample)
        {
            var s = _procs[sample.Id.Pid];
            s.Created = sample.Id.Created;
            s.Exited = false;
            s.DenyTerminate = false;
        }

        public void MutateCreated(int pid, long created) => _procs[pid].Created = created;
        public void DenyTerminate(int pid) => _procs[pid].DenyTerminate = true;

        public (IProcessTargetHandle? Handle, int ErrorCode) OpenProcess(uint rights, int pid) =>
            _procs.TryGetValue(pid, out var state) && !state.Exited ? (new FakeHandle(pid), 0) : (null, 87);

        public uint WaitExited(IProcessTargetHandle handle, uint milliseconds) =>
            _procs[((FakeHandle)handle).Pid].Exited ? 0u : ProcessNative.Pending;

        public bool TryReadCreated(IProcessTargetHandle handle, out long created)
        {
            created = _procs[((FakeHandle)handle).Pid].Created;
            return true;
        }

        public string? ReadImagePath(IProcessTargetHandle handle) => path;
        public ProcessProtection ReadProtection(IProcessTargetHandle handle) => ProcessProtection.Candidate;
        public (string? Owner, int? Session, bool? Elevated) ReadCurrentIdentity() => ("S-1-5-21-USER", 1, false);
        public (string? Owner, int? Session, bool? Elevated) ReadTargetIdentity(IProcessTargetHandle handle) => ("S-1-5-21-USER", 1, false);
        public (uint? Current, uint? Target) ReadIntegrity(IProcessTargetHandle handle) => (0x2000, 0x2000);
        public bool? IsInJob(IProcessTargetHandle handle) => false;

        public (IDisposable? ImagePin, FileMetadata? Metadata) OpenAndIdentifyImage(ProcessIdentity id, string p,
            ProcessMetadata metadata, CancellationToken token) =>
            (new NoopPin(), new FileMetadata("Google Chrome", company, publisher, SignatureState.Verified, null));

        public nint FindWindow(int pid, CancellationToken token) => _procs.TryGetValue(pid, out var s) ? s.Window : 0;
        public bool IsWindowAliveForPid(nint window, int pid) => _procs.TryGetValue(pid, out var s) && !s.Exited && s.Window == window;
        public bool IsWindowHung(nint window) => false;

        public bool RequestClose(nint window, out int errorCode)
        {
            var match = _procs.FirstOrDefault(p => p.Value.Window == window);
            if (match.Value is null) { errorCode = 87; return false; }
            ClosedPids.Add(match.Key);
            match.Value.Exited = true;
            errorCode = 0;
            return true;
        }

        public bool Terminate(IProcessTargetHandle handle, out int errorCode)
        {
            var pid = ((FakeHandle)handle).Pid;
            var state = _procs[pid];
            if (state.DenyTerminate) { errorCode = 5; return false; }
            TerminatedPids.Add(pid);
            state.Exited = true;
            errorCode = 0;
            return true;
        }
    }
}
