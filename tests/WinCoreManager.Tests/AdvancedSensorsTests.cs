using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using WinCore.SensorClient;
using WinCore.SensorContracts;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using Xunit;

namespace WinCoreManager.Tests;

public sealed partial class HardwareSensorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WinCore.Advanced." + Guid.NewGuid().ToString("N"));
    private readonly Endpoint _endpoint = new();
    private readonly Provider _provider = new();

    [Fact]
    public async Task Choosing_limited_persists_and_never_calls_the_setup_provider()
    {
        var first = Open();
        Assert.True(first.NeedsOnboarding);
        await first.ChangeAsync(AdvancedAction.RestoreLimited);
        var reopened = Open();
        await reopened.CheckAsync();
        Assert.False(reopened.NeedsOnboarding);
        Assert.Equal(AdvancedSetupState.Limited, reopened.Current.Setup);
        Assert.Empty(_provider.Calls);
    }

    [Fact]
    public async Task Candidate_prepares_local_configuration_without_claiming_activation()
    {
        var candidate = new CandidateAdvancedSetupProvider();
        Assert.False(CandidateAdvancedSetupProvider.AdministrativeInstallationEnabled);
        var first = Open(candidate);
        await first.ChangeAsync(AdvancedAction.Prepare);
        Assert.Equal(AdvancedSetupState.Prepared, first.Current.Setup);
        Assert.Equal(PawnIoAvailability.Missing, first.Current.PawnIo);
        Assert.Equal(1750, first.Preference.PollInterval);
        var reopened = Open(candidate);
        await reopened.CheckAsync();
        Assert.False(reopened.NeedsOnboarding);
        Assert.Equal(AdvancedSetupState.Prepared, reopened.Current.Setup);
        Assert.Equal(SensorConnection.Unavailable, reopened.Current.Host);
    }

    [Fact]
    public async Task Monitor_interval_is_persisted_and_preparation_targets_the_component_version()
    {
        var first = Open(new CandidateAdvancedSetupProvider());
        await first.ChangeAsync(AdvancedAction.Prepare);
        Assert.True(await first.SetIntervalAsync(2000));
        var reopened = Open();
        Assert.Equal(2000, reopened.Preference.PollInterval);
        Assert.Equal(SensorProtocol.HostVersion, reopened.Preference.PreparedFor);
        Assert.False((reopened.Preference with { PreparedFor = "0.1.0" }).Prepared);
    }

    [Fact]
    public async Task Uac_cancellation_leaves_setup_pending_across_reopen()
    {
        _provider.Handler = _ => throw new Win32Exception(1223);
        var first = Open();
        await first.ChangeAsync(AdvancedAction.Prepare);
        Assert.Equal("Advanced.UacCancelled", first.Current.ErrorKey);
        Assert.False(first.Preference.Prepared);
        Assert.Equal(AdvancedSetupState.Pending, first.Current.Setup);
        var reopened = Open();
        _endpoint.Host = Connected(); // A canceled setup cannot enable a later endpoint on its own.
        await reopened.CheckAsync();
        Assert.False(reopened.NeedsOnboarding);
        Assert.Equal(AdvancedSetupState.Pending, reopened.Current.Setup);
        Assert.Equal("Advanced.SensorLimited", new HostTemperatures(reopened, TimeProvider.System).Read(default).Host!.StatusKey);
    }

    [Fact]
    public async Task Failed_setup_is_repairable_and_readiness_requires_a_compatible_real_probe()
    {
        var first = Open();
        _provider.Handler = _ => AdvancedSetupResult.Failed;
        await first.ChangeAsync(AdvancedAction.Prepare);
        Assert.Equal(AdvancedSetupState.RepairRequired, first.Current.Setup);
        _provider.Handler = _ => AdvancedSetupResult.Applied;
        _endpoint.Host = new(SensorConnection.Incompatible);
        await first.ChangeAsync(AdvancedAction.Repair);
        Assert.Equal(AdvancedSetupState.Incompatible, first.Current.Setup);
        _endpoint.Host = Connected();
        _endpoint.Sample = AvailableSample();
        await first.CheckAsync();
        Assert.Equal(AdvancedSetupState.Ready, first.Current.Setup);
        Assert.Equal(SensorProtocol.HostVersion, first.Current.HostVersion);
        Assert.Equal("2.2.0.0", first.Current.PawnIoVersion);
        Assert.Equal(new[] { AdvancedAction.Prepare, AdvancedAction.Repair }, _provider.Calls);
    }

    [Fact]
    public async Task A_healthy_host_waiting_only_for_PawnIO_is_pending_and_not_a_repair()
    {
        _provider.Handler = _ => AdvancedSetupResult.Applied;
        _endpoint.Host = new(SensorConnection.Connected,
            Connected().Snapshot! with { PawnIoVersion = null, PawnIoState = SensorState.Unsupported });
        var first = Open();
        await first.ChangeAsync(AdvancedAction.Prepare);
        Assert.Equal("Advanced.PawnMissing", first.Current.ErrorKey);
        // Repairing the service cannot install PawnIO, so it must not be offered as the diagnosis.
        Assert.Equal(AdvancedSetupState.Pending, first.Current.Setup);
    }

    [Fact]
    public async Task A_missing_dotnet_runtime_is_named_until_it_is_installed()
    {
        // Setup refused before UAC, and the same message when the runtime disappears after an install.
        _provider.Handler = _ => AdvancedSetupResult.RuntimeMissing;
        _endpoint.Runtime = false;
        var first = Open();
        await first.ChangeAsync(AdvancedAction.Prepare);
        Assert.Equal(AdvancedSetupState.Pending, first.Current.Setup);
        Assert.Equal("Advanced.RuntimeMissing", first.Current.ErrorKey);

        _endpoint.Runtime = true;
        await first.CheckAsync();
        Assert.NotEqual("Advanced.RuntimeMissing", first.Current.ErrorKey);

        _provider.Handler = _ => AdvancedSetupResult.Applied;
        await first.ChangeAsync(AdvancedAction.Repair);
        _endpoint.Runtime = false;
        _endpoint.Host = new(SensorConnection.Error);
        await first.CheckAsync();
        Assert.Equal(AdvancedSetupState.Pending, first.Current.Setup);
        Assert.Equal("Advanced.RuntimeMissing", first.Current.ErrorKey);
    }

    [Fact]
    public void Host_runtime_detection_requires_a_stable_matching_framework_with_its_manifest()
    {
        var shared = Path.Combine(_directory, "shared", "Microsoft.NETCore.App");
        Assert.False(SensorServiceLayout.HasHostRuntime(_directory));
        AddManifest("8.0.20");
        AddManifest("10.0.16-preview.1");
        AddManifest("10.invalid");
        Directory.CreateDirectory(Path.Combine(shared, "10.0.15"));
        Assert.False(SensorServiceLayout.HasHostRuntime(_directory));
        AddManifest("10.0.15");
        AddManifest("10.1.16");
        AddManifest("11.0.16");
        Assert.False(SensorServiceLayout.HasHostRuntime(_directory));
        AddManifest("10.0.16");
        Assert.True(SensorServiceLayout.HasHostRuntime(_directory));
        Directory.Delete(Path.Combine(shared, "10.0.16"), recursive: true);
        AddManifest("10.0.17");
        Assert.True(SensorServiceLayout.HasHostRuntime(_directory));

        void AddManifest(string version)
        {
            var framework = Directory.CreateDirectory(Path.Combine(shared, version));
            File.WriteAllText(Path.Combine(framework.FullName, "Microsoft.NETCore.App.deps.json"), "{}");
        }
    }

    [Fact]
    public async Task Disable_changes_only_the_user_preference_and_stops_live_reads()
    {
        var candidate = new CandidateAdvancedSetupProvider();
        _endpoint.Host = Connected();
        var first = Open(candidate);
        await first.ChangeAsync(AdvancedAction.Prepare);
        Assert.Equal(AdvancedSetupState.Prepared, first.Current.Setup);
        await first.ChangeAsync(AdvancedAction.Disable);
        Assert.Equal("Advanced.RemovalDeferred", first.Current.ErrorKey);
        Assert.Equal(AdvancedSetupState.Limited, first.Current.Setup);
        Assert.Equal(PawnIoAvailability.Ready, first.Current.PawnIo);
        Assert.Equal("Advanced.SensorLimited", new HostTemperatures(first, TimeProvider.System).Read(default).Host!.StatusKey);
        Assert.Equal(0, _endpoint.Reads);
        var reopened = Open(candidate);
        await reopened.CheckAsync();
        Assert.Equal(AdvancedSetupState.Limited, reopened.Current.Setup);
    }

    [Fact]
    public async Task A_missing_or_stale_sample_cannot_leave_previous_live_values_in_the_next_batch()
    {
        _provider.Handler = _ => AdvancedSetupResult.Applied;
        var first = Open();
        await first.ChangeAsync(AdvancedAction.Prepare);
        var provider = new HostTemperatures(first, TimeProvider.System);
        var reading = new SensorReading("/cpu/temperature/0", SensorArea.Cpu, "CPU Package", 48,
            SensorState.Ok, null, "/cpu/0", "Intel Core");
        _endpoint.Host = Connected();
        _endpoint.Sample = _endpoint.Host.Snapshot! with { Readings = [reading] };
        Assert.Single(provider.Read(default).Groups);
        _endpoint.Sample = _endpoint.Sample with { At = DateTimeOffset.UtcNow.AddMinutes(-1) };
        var stale = provider.Read(default);
        Assert.Empty(stale.Groups);
        Assert.Equal("Advanced.SensorStale", stale.Host!.StatusKey);
        _endpoint.Host = new(SensorConnection.Unavailable);
        _endpoint.Sample = null;
        Assert.Equal("Advanced.HostUnavailable", provider.Read(default).Host!.StatusKey);
    }

    [Fact]
    public void Unmapped_motherboard_channels_keep_hardware_names_and_are_technical_only()
    {
        var sample = Connected().Snapshot!;
        var board = new SensorReading("/lpc/nct6796dr/0/temperature/6", SensorArea.Motherboard, "Temperature #6", 1,
            SensorState.Ok, null, "/lpc/nct6796dr/0", "Nuvoton NCT6796D-R");
        var core = new SensorReading("/cpu/temperature/1", SensorArea.Cpu, "P-Core #1", 47,
            SensorState.Ok, null, "/cpu/0", "Intel Core");
        var offset = core with { Label = "P-Core #1 Distance to TjMax", Id = "/cpu/temperature/2" };
        var batch = HostTemperatures.Project(sample with { Readings = [board, core, offset] }, sample.At);
        var chip = Assert.Single(batch.Groups, g => g.Id.StartsWith("board/", StringComparison.Ordinal));
        Assert.Empty(chip.Readings);
        Assert.Equal("Nuvoton NCT6796D-R", chip.Name);
        Assert.Equal("Temperature #6", Assert.Single(chip.TechnicalReadings).Label);
        var cpu = Assert.Single(batch.Groups, g => g.Id.StartsWith("cpu/", StringComparison.Ordinal));
        Assert.Equal("P-Core #1", Assert.Single(cpu.CpuCoreReadings).Label);
    }


    [Fact]
    public async Task A_status_response_without_sensor_values_cannot_activate_setup()
    {
        _provider.Handler = _ => AdvancedSetupResult.Applied;
        _endpoint.Host = Connected();
        var sensors = Open();
        await sensors.ChangeAsync(AdvancedAction.Prepare);
        Assert.NotEqual(AdvancedSetupState.Ready, sensors.Current.Setup);

        _endpoint.Sample = _endpoint.Host.Snapshot! with
        {
            Readings = [new("/cpu/temperature/0", SensorArea.Cpu, "CPU Package", 48,
                SensorState.Ok, null, "/cpu/0", "Intel Core")]
        };
        var reopened = Open();
        await reopened.CheckAsync();
        Assert.Equal(AdvancedSetupState.Ready, reopened.Current.Setup);
        Assert.Single(_provider.Calls);
    }
    [Fact]
    public Task Settings_opens_on_first_navigation_and_after_reopening_the_portable_profile() => WpfTestThread.Run(async () =>
    {
        var portable = Directory.CreateDirectory(Path.Combine(_directory, "portable with spaces")).FullName;
        var profile = Path.Combine(_directory, "local");
        var settingsPath = Path.Combine(portable, "settings.json");
        const string initialSettings = """{"PortableMode":true,"CheckUpdatesOnStartup":false}""";
        File.WriteAllText(settingsPath, initialSettings);
        var locale = LocalizationService.Current;

        foreach (var first in new[] { true, false })
        {
            var settings = new SettingsService(portable, profile);
            locale.Apply(settings.Settings.Language);
            var sensors = Open();
            Assert.Equal(first, sensors.NeedsOnboarding);
            if (first) await sensors.ChangeAsync(AdvancedAction.RestoreLimited);
            else await sensors.CheckAsync();
            var advanced = new AdvancedSensorsViewModel(sensors);
            var defaultChannel = GitHubReleases.DefaultChannel(GitHubReleases.InstalledVersion);
            var savedChannel = defaultChannel == UpdateChannel.Stable ? UpdateChannel.Prerelease : UpdateChannel.Stable;
            var update = new SelfUpdateViewModel(settings, StartupPresentationTests.NoReleaseChecks,
                GitHubReleases.InstalledVersion, portable);
            var viewModel = new SettingsViewModel(settings, new FakeHistoryService(), new StartupPresentationTests.OfflineWinGet(),
                theme: null, advanced: advanced, selfUpdate: update);
            var main = StartupPresentationTests.CreateFixtureMain(viewModel);
            var window = new MainWindow(main) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0, Left = -4500 };
            try
            {
                window.Show();
                Assert.Same(main.Dashboard, main.CurrentViewModel);
                main.OpenSettingsCommand.Execute(null);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
                var page = Assert.Single(StartupPresentationTests.Descendants<SettingsPage>(window));
                Assert.Null(page.FindName("AdvancedSection"));
                Assert.False(advanced.PrefersAdvanced);
                Assert.Contains("Advanced.Limited", advanced.Setup.Keys);
                var language = Assert.IsType<ComboBox>(page.FindName("LanguageSelector"));
                var channel = Assert.IsType<ComboBox>(page.FindName("UpdateChannelPicker"));
                Assert.Equal(first ? LocalizationService.Portuguese : LocalizationService.English,
                    Assert.IsType<LanguageOption>(language.SelectedItem).Code);
                Assert.Equal((int)(first ? defaultChannel : savedChannel), channel.SelectedIndex);
                Assert.False(update.CheckOnStartup);
                if (first)
                {
                    Assert.Equal(initialSettings, File.ReadAllText(settingsPath));
                    language.SelectedIndex = 1;
                    channel.SelectedIndex = (int)savedChannel;
                    Assert.Equal(LocalizationService.English, settings.Settings.Language);
                    Assert.Equal(savedChannel.ToString(), settings.Settings.UpdateChannel);
                }
                main.OpenSensors();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
                var monitor = Assert.Single(StartupPresentationTests.Descendants<SensorPanel>(window));
                // Pós-RC.22: a página Sensores termina nos cartões; a configuração segue no modelo e na primeira execução.
                Assert.Null(monitor.FindName("AdvancedSection"));
                Assert.Empty(StartupPresentationTests.Descendants<Expander>(monitor));
                Assert.Same(advanced, main.Sensors.Advanced);
            }
            finally { window.Close(); }
        }
    });

    [Fact]
    public Task Unsigned_candidate_onboarding_only_offers_limited_mode() => WpfTestThread.Run(async () =>
    {
        var sensors = Open(new CandidateAdvancedSetupProvider());
        var viewModel = new AdvancedSensorsViewModel(sensors);
        Assert.False(viewModel.CanConfigure);
        var owner = new Window { Width = 300, Height = 200, ShowInTaskbar = false, Left = -4000 };
        owner.Show();
        try
        {
            var activation = Visibility.Visible;
            _ = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                var welcome = Application.Current.Windows.OfType<AdvancedOnboardingWindow>().Single();
                activation = ((Button)welcome.FindName("EnableAdvanced")!).Visibility;
                welcome.Close();
            });
            await viewModel.RunFirstUseAsync(owner);
            Assert.Equal(Visibility.Collapsed, activation);
            Assert.Equal(AdvancedChoice.Limited, Open().Preference.Choice);
        }
        finally { owner.Close(); }
    });

    [Fact]
    public async Task Authenticated_existing_installation_skips_onboarding_and_checks_the_live_connection()
    {
        _endpoint.Inspecting = _ => Task.FromResult(new SensorHostResult(SensorConnection.Stopped));
        _endpoint.Sample = AvailableSample();
        var sensors = Open();
        await sensors.CheckAsync();
        Assert.False(sensors.NeedsOnboarding);
        Assert.Equal(AdvancedSetupState.Ready, sensors.Current.Setup);
        Assert.Empty(_provider.Calls);
        Assert.Equal(SensorProtocol.HostVersion, Open().Preference.InstalledFor);
    }

    [Fact]
    public async Task A_hung_host_inspection_times_out_and_releases_the_operation_lock()
    {
        var late = new TaskCompletionSource<SensorHostResult>();
        _endpoint.Inspecting = _ => late.Task; // Never answers in time and ignores the token.
        var sensors = Open(new CandidateAdvancedSetupProvider(), TimeSpan.FromMilliseconds(200));

        await sensors.ChangeAsync(AdvancedAction.Prepare).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(SensorConnection.TimedOut, sensors.Current.Host);
        Assert.Equal(AdvancedSetupState.Prepared, sensors.Current.Setup);
        Assert.Equal("Advanced.HostTimedOut", sensors.Current.ErrorKey);

        // A late answer after the deadline is dropped and cannot promote the state.
        late.SetResult(new(SensorConnection.Connected, AvailableSample()));
        await Task.Delay(50);
        Assert.Equal(SensorConnection.TimedOut, sensors.Current.Host);

        _endpoint.Inspecting = null;
        await sensors.CheckAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(SensorConnection.Unavailable, sensors.Current.Host);
    }

    [Fact]
    public async Task A_thread_blocking_component_probe_is_bounded()
    {
        using var release = new ManualResetEventSlim();
        _endpoint.Detecting = () => release.Wait(TimeSpan.FromSeconds(30));
        var sensors = Open(new CandidateAdvancedSetupProvider(), TimeSpan.FromMilliseconds(200));
        try
        {
            await sensors.ChangeAsync(AdvancedAction.Prepare).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(SensorConnection.TimedOut, sensors.Current.Host);
            Assert.Equal(PawnIoAvailability.Unavailable, sensors.Current.PawnIo);
            Assert.True(Open().Preference.Prepared);
        }
        finally { release.Set(); }
    }

    [Fact]
    public async Task Unexpected_host_and_provider_faults_end_in_a_controlled_recoverable_state()
    {
        _endpoint.Inspecting = _ => throw new InvalidOperationException("SCM unavailable");
        _provider.Handler = _ => throw new InvalidOperationException("helper missing");
        var sensors = Open();

        await sensors.ChangeAsync(AdvancedAction.Prepare);
        Assert.Equal(SensorConnection.Error, sensors.Current.Host);
        Assert.Equal(AdvancedSetupState.RepairRequired, sensors.Current.Setup);
        Assert.Equal("Advanced.SetupFailed", sensors.Current.ErrorKey);

        var reopened = Open();
        Assert.False(reopened.NeedsOnboarding);
        _endpoint.Inspecting = null;
        _provider.Handler = _ => AdvancedSetupResult.Prepared;
        await reopened.ChangeAsync(AdvancedAction.Repair);
        Assert.Equal(AdvancedSetupState.Prepared, reopened.Current.Setup);
    }

    [Fact]
    public async Task Caller_cancellation_propagates_without_leaving_the_lock_held()
    {
        _endpoint.Inspecting = async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return Connected();
        };
        var sensors = Open();
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sensors.CheckAsync(cancel.Token));

        _endpoint.Inspecting = null;
        await sensors.CheckAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(SensorConnection.Unavailable, sensors.Current.Host);
    }

    [Fact]
    public Task Welcome_can_close_during_activation_and_the_choice_is_still_completed() => WpfTestThread.Run(async () =>
    {
        var answer = new TaskCompletionSource<AdvancedSetupResult>();
        var sensors = Open(new GatedProvider(answer.Task));
        var viewModel = new AdvancedSensorsViewModel(sensors);
        var owner = new Window { Width = 300, Height = 200, ShowInTaskbar = false, Left = -4000 };
        owner.Show();
        try
        {
            _ = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                var welcome = Application.Current.Windows.OfType<AdvancedOnboardingWindow>().Single();
                ((Button)welcome.FindName("EnableAdvanced")!).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                welcome.Close(); // The user leaves while the provider is still working.
            });
            var firstUse = viewModel.RunFirstUseAsync(owner, showOutcome: false);
            await Task.Delay(100);
            Assert.Empty(Application.Current.Windows.OfType<AdvancedOnboardingWindow>());
            Assert.False(firstUse.IsCompleted);
            Assert.False(viewModel.CanInteract);

            answer.SetResult(AdvancedSetupResult.Prepared);
            await firstUse.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(AdvancedChoice.Advanced, Open().Preference.Choice);
            Assert.Equal(AdvancedSetupState.Prepared, sensors.Current.Setup);
            Assert.True(viewModel.CanInteract);
        }
        finally { owner.Close(); }
    });

    [Fact]
    public Task A_read_only_check_never_holds_the_close_and_ends_with_it_while_a_change_still_does() => WpfTestThread.Run(async () =>
    {
        var portable = Directory.CreateDirectory(Path.Combine(_directory, "portable")).FullName;
        var settings = new SettingsService(portable, Path.Combine(_directory, "local"));
        var answer = new TaskCompletionSource<AdvancedSetupResult>();
        var sensors = Open(new GatedProvider(answer.Task));
        var advanced = new AdvancedSensorsViewModel(sensors);
        var update = new SelfUpdateViewModel(settings, StartupPresentationTests.NoReleaseChecks,
            GitHubReleases.InstalledVersion, portable);
        var main = StartupPresentationTests.CreateFixtureMain(new SettingsViewModel(settings, new FakeHistoryService(),
            new StartupPresentationTests.OfflineWinGet(), theme: null, advanced: advanced, selfUpdate: update));
        var window = new MainWindow(main) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0, Left = -4500 };
        var asked = false;
        window.ChooseCloseAction = _ => { asked = true; return null; };
        var closed = new TaskCompletionSource();
        window.Closed += (_, _) => closed.TrySetResult();
        var owner = new Window { Width = 300, Height = 200, ShowInTaskbar = false, Left = -4000 };
        owner.Show();
        try
        {
            window.Show();

            // A change the person asked for keeps the close protected until it finishes.
            _ = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                var welcome = Application.Current.Windows.OfType<AdvancedOnboardingWindow>().Single();
                ((Button)welcome.FindName("EnableAdvanced")!).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                welcome.Close();
            });
            var change = advanced.RunFirstUseAsync(owner, showOutcome: false);
            await Task.Delay(100);
            Assert.Contains(window.CollectShutdownPlan().Operations, operation => operation.Id == "settings.advanced");
            Assert.False(window.CanCloseNormally);
            answer.SetResult(AdvancedSetupResult.Prepared);
            await change.WaitAsync(TimeSpan.FromSeconds(10));

            // The check only reads: it is not an operation, and closing ends it instead of waiting for it.
            _endpoint.Inspecting = async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return Connected();
            };
            var check = advanced.CheckCommand.ExecuteAsync(null);
            Assert.True(advanced.IsBusy);
            Assert.DoesNotContain(window.CollectShutdownPlan().Operations, operation => operation.Id is "settings.advanced" or "unknown");
            Assert.True(window.CanCloseNormally);
            window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await check.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(asked);
            Assert.False(advanced.IsBusy);
            Assert.DoesNotContain("Advanced.SetupFailed", advanced.LastError.Keys);
        }
        finally
        {
            owner.Close();
            if (!closed.Task.IsCompleted) { window.PrepareApplicationShutdown(WindowCloseReason.Application); window.Close(); }
        }
    });

    private sealed class GatedProvider(Task<AdvancedSetupResult> answer) : IAdvancedSetupProvider
    {
        public Task<AdvancedSetupResult> ApplyAsync(AdvancedAction action, CancellationToken token) => answer;
    }

    [Fact]
    public void Elevated_session_reads_the_cpu_directly_and_standard_session_waits_for_sensorhost()
    {
        var advanced = Open();
        Assert.IsType<CpuTemperatureSensors>(WindowsSensorFactory.CpuTemperature(advanced, elevated: true));
        Assert.IsType<HostTemperatures>(WindowsSensorFactory.CpuTemperature(advanced, elevated: false));
        Assert.IsType<CpuTemperatureSensors>(WindowsSensorFactory.CpuTemperature(null, elevated: false));
    }

    private AdvancedSensors Open(IAdvancedSetupProvider? provider = null, TimeSpan? verification = null) => new(
        new FunctionalStateStore(_directory), _endpoint, provider ?? _provider)
    { VerificationTimeout = verification ?? TimeSpan.FromSeconds(15) };

    private static WinCore.SensorContracts.SensorSnapshot AvailableSample() => Connected().Snapshot! with
    {
        Readings = [new("/cpu/temperature/0", SensorArea.Cpu, "CPU Package", 48,
            SensorState.Ok, null, "/cpu/0", "Intel Core")]
    };

    private static SensorHostResult Connected() => new(SensorConnection.Connected,
        new WinCore.SensorContracts.SensorSnapshot(DateTimeOffset.UtcNow, SensorProtocol.HostVersion, true, "2.2.0.0", SensorState.Ok, [], null));

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    private sealed class Endpoint : IAdvancedSensorEndpoint
    {
        public SensorHostResult Host { get; set; } = new(SensorConnection.Unavailable);
        public WinCore.SensorContracts.SensorSnapshot? Sample { get; set; }
        public int Reads { get; private set; }
        public Action? Detecting { get; set; }
        public Func<CancellationToken, Task<SensorHostResult>>? Inspecting { get; set; }
        public bool Runtime { get; set; } = true;
        public bool HasHostRuntime() => Runtime;
        public (PawnIoAvailability, string?) DetectPawnIo()
        {
            Detecting?.Invoke();
            return (PawnIoAvailability.Missing, null);
        }
        public Task<SensorHostResult> InspectAsync(CancellationToken token) => Inspecting?.Invoke(token) ?? Task.FromResult(Host);
        public Task<SensorHostResult> ReadAsync(CancellationToken token)
        {
            Reads++;
            return Task.FromResult(Sample is null ? Host : new(SensorConnection.Connected, Sample));
        }
    }

    private sealed class Provider : IAdvancedSetupProvider
    {
        public List<AdvancedAction> Calls { get; } = [];
        public Func<AdvancedAction, AdvancedSetupResult> Handler { get; set; } = _ => AdvancedSetupResult.Prepared;
        public Task<AdvancedSetupResult> ApplyAsync(AdvancedAction action, CancellationToken token)
        {
            Calls.Add(action);
            return Task.FromResult(Handler(action));
        }
    }
}
