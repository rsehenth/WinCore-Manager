using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.HardwareDiagnosis;
using WinCoreManager.ViewModels;
using static WinCoreManager.Tests.HardwareDiagnosisScenarios;

namespace WinCoreManager.Tests;

public sealed class HardwareDiagnosisTests
{
    [Theory]
    [InlineData("healthy", "ram.test/NoTest")]
    [InlineData("memory-pressure", "ram.pressure/Paging ram.test/NoTest")]
    [InlineData("momentary-heat", "cpu.load/Busy cpu.thermal/AtLimitBriefly ram.test/NoTest")]
    [InlineData("persistent-heat", "alert.cpu-throttling/Alert alert.gpu-cooling/Alert cpu.limit/Limited cpu.load/Busy cpu.thermal/AtLimit gpu.thermal/Limited ram.test/NoTest")]
    [InlineData("missing-data", "board.identity/Unknown cooling.fans/Unavailable cpu.thermal/NoLimit disk.events/Unavailable gpu.driver/Unavailable gpu.identity/Unavailable gpu.memory/Unavailable gpu.slowdown/Unavailable gpu.thermal/Unavailable ram.errors/Unavailable ram.test/Unavailable system.corrected/Unavailable system.fatal/Unavailable system.shutdown/Unavailable volume.events/Unavailable volume.space/Unavailable volume.state/Unavailable")]
    [InlineData("no-sensors", "cooling.fans/Unavailable cpu.limit/Unavailable cpu.load/Unavailable cpu.thermal/Unavailable gpu.memory/Unavailable gpu.slowdown/Unavailable gpu.thermal/Unavailable ram.pressure/Unavailable ram.test/NoTest")]
    [InlineData("incomplete-smart", "disk.integrity/Unavailable disk.status/Unavailable disk.thermal/Unavailable disk.wear/Unavailable ram.test/NoTest")]
    [InlineData("contradiction", "disk.status/Failing disk.thermal/Unavailable ram.test/Mixed")]
    [InlineData("isolated-events", "disk.events/Recent gpu.driver/Recent ram.errors/Old ram.test/NoTest system.corrected/Recent system.fatal/Old system.shutdown/Recent")]
    [InlineData("recurring-events", "disk.events/Recurring gpu.driver/Recurring ram.test/NoTest system.corrected/Recurring system.fatal/Recurring system.shutdown/Recurring volume.events/Recurring")]
    [InlineData("several-gpus", "gpu.driver/Recent gpu.memory/Unavailable gpu.thermal/Unavailable ram.test/NoTest")]
    [InlineData("failing-disk", "alert.disk-failing/Alert disk.events/BadBlocks disk.integrity/Defects disk.thermal/NoLimit ram.test/NoTest")]
    [InlineData("faulty-memory", "alert.ram-faulty/Alert ram.errors/Recent ram.test/Errors")]
    [InlineData("standard-user", "cpu.thermal/NeedsElevation disk.integrity/NeedsElevation disk.thermal/NeedsElevation disk.wear/NeedsElevation ram.test/NoTest")]
    [InlineData("gpu-power", "gpu.memory/Pressure gpu.slowdown/Held ram.test/NoTest")]
    [InlineData("devices-and-volumes", "ram.test/NoTest system.devices/NoDriver system.devices/NotWorking system.devices/Reported volume.space/Low volume.space/LowSystem volume.state/Repair volume.state/Scan volume.state/Warning")]
    public void Each_computer_gets_only_the_conclusions_its_evidence_supports(string scenario, string expected)
    {
        var (results, alerts) = HardwareDiagnosisService.Evaluate(All[scenario]());
        Assert.Equal(expected, string.Join(' ', results.Select(result => (Id: result.RuleId, result.Verdict.Name))
            .Concat(alerts.Select(alert => (alert.Id, alert.Verdict.Name)))
            .Where(entry => entry.Name is not ("Normal" or "NotApplicable")).Select(entry => $"{entry.Id}/{entry.Name}").Distinct().Order(StringComparer.Ordinal)));
        // An answer without a reading is never a normal one, and a part of an alert says so.
        Assert.All(results.Where(result => result.State == DiagnosticState.Unavailable), result => Assert.Empty(result.Evidence));
        Assert.All(alerts.SelectMany(alert => alert.Because.Select(part => (alert, part))), entry =>
            Assert.Contains(results, result => result.RuleId == entry.part.RuleId && result.ComponentId == entry.part.ComponentId && result.AlertId == entry.alert.Id));
    }

    [Fact]
    public void A_drive_event_is_only_given_to_a_drive_when_the_number_still_means_the_same_one()
    {
        DiagnosticResult Events(double daysAgo, int number) => HardwareDiagnosisService.Evaluate(Computer(_ => new()) with
        { Events = [Event("disk", 7, daysAgo, $@"\Device\Harddisk{number}\DR{number}")] }).Results.Single(result => result.RuleId == "disk.events");
        Assert.Equal("disk/0", Events(0, 0).ComponentId);
        Assert.Equal("disk", Events(1, 0).ComponentId);
        Assert.Equal("disk", Events(0, 4).ComponentId);
    }

    [Fact]
    public void A_flood_of_one_event_does_not_hide_the_others()
    {
        // The log answers with the newest records first and stops at a limit, as Windows does.
        WindowsEvent[] log = [.. Enumerable.Range(0, 1500).Select(index => Event("Microsoft-Windows-WHEA-Logger", 17, index / 1000d)), Event("Microsoft-Windows-WHEA-Logger", 18, 2), Event("disk", 7, 3)];
        var read = HardwareDiagnosisService.ReadEvents((filter, events) =>
        {
            var found = log.Where(entry => filter.Contains($"'{entry.Provider}'") && Regex.IsMatch(filter, $@"EventID={entry.Id}\b")).ToArray();
            events.AddRange(found.Take(1000));
            return found.Length > 1000;
        });
        Assert.Single(read, entry => entry.Id == 18);
        Assert.Single(read, entry => entry.Id == 7);
        Assert.Equal(1000, read.Count(entry => entry.Id == 17));
    }

    [Fact]
    public void A_quick_analysis_never_calls_a_condition_persistent()
    {
        var (results, alerts) = HardwareDiagnosisService.Evaluate(Computer(_ => new(Load: 99, CpuTemperature: 100, Performance: 60, Reasons: 0x20, Fan: 0), seconds: 4));
        Assert.Empty(alerts);
        Assert.Equal("AtLimitBriefly", results.Single(result => result.RuleId == "cpu.thermal").Verdict.Name);
        Assert.Equal("LimitedBriefly", results.Single(result => result.RuleId == "gpu.thermal").Verdict.Name);
    }

    [Fact]
    public void Every_answer_has_words_in_the_three_languages_and_a_problem_always_has_a_next_step()
    {
        foreach (var culture in new[] { "pt-BR", "en-US", "es-ES" }.Select(CultureInfo.GetCultureInfo))
        {
            void Written(string text) => Assert.DoesNotContain("Diagnosis.", text);
            void Answer(string id, DiagnosticVerdict verdict)
            {
                Written(DiagnosisText.Finding(id, verdict, culture));
                if (verdict.State is DiagnosticState.Attention or DiagnosticState.Indication or DiagnosticState.Confirmed)
                    Assert.False(string.IsNullOrEmpty(DiagnosisText.Advice(id, verdict, culture)), $"{id}/{verdict.Name}");
                Written(DiagnosisText.Name(verdict.State, culture));
                Written(DiagnosisText.Name(verdict.Severity, culture));
                Written(DiagnosisText.Name(verdict.Confidence, culture));
            }
            foreach (var rule in DiagnosticRules.All)
            {
                Written(DiagnosisText.Title(rule.Id, culture));
                Written(DiagnosisText.Name(rule.Category, culture));
                Assert.All(rule.Verdicts.Concat(DiagnosticRules.Common), verdict => Answer(rule.Id, verdict));
            }
            foreach (var alert in DiagnosticRules.Correlations) { Written(DiagnosisText.Title(alert.Id, culture)); Answer(alert.Id, alert.Verdict); }
            Assert.All(Enum.GetValues<DiagnosticSourceKind>(), kind => Written(DiagnosisText.Name(kind, culture)));
            Assert.All(Enum.GetValues<DiagnosticOutcome>(), outcome => Written(DiagnosisText.Name(outcome, culture)));
            Assert.All(Enum.GetValues<DiagnosticProfile>(), profile => Written(DiagnosisText.Name(profile, culture)));
            foreach (var facts in All.Values.Select(scenario => scenario()))
                Assert.All(HardwareDiagnosisService.Evaluate(facts).Results.SelectMany(result => result.Evidence)
                    .Concat(DiagnosticRules.Components(facts).SelectMany(component => component.Details)), evidence =>
                {
                    Written(DiagnosisText.Label(evidence, culture));
                    Written(DiagnosisText.Value(evidence, culture));
                });
        }
    }

    [Fact]
    public void Results_carry_no_serial_number_and_no_identifier_of_the_adapter_or_the_device()
    {
        foreach (var facts in All.Values.Select(scenario => scenario()))
        {
            var (results, alerts) = HardwareDiagnosisService.Evaluate(facts);
            var text = JsonSerializer.Serialize(new { results, alerts, inventory = DiagnosticRules.Components(facts) });
            Assert.DoesNotContain("SECRET-SERIAL", text);
            Assert.DoesNotContain("gpu/a", text);
            Assert.DoesNotContain("Harddisk", text);
        }
    }

    [Fact]
    public async Task A_source_that_fails_or_is_refused_only_leaves_its_own_part_out()
    {
        var sensors = new FakeSensors(snapshots: 5);
        var progress = new Progress();
        var session = await Service(sensors, cpu: _ => throw new InvalidOperationException(), events: _ => throw new UnauthorizedAccessException())
            .RunAsync(DiagnosticProfile.Quick, progress, default);
        Assert.Equal(DiagnosticOutcome.Partial, session.Outcome);
        DiagnosticResult Of(string rule) => session.Results.Single(result => result.RuleId == rule);
        Assert.Equal("Unavailable", Of("cpu.identity").Verdict.Name);
        Assert.True(Of("system.fatal").NeedsElevation);
        Assert.Equal(DiagnosticState.Normal, Of("cpu.load").State);
        Assert.Equal(HardwareDiagnosisService.QuickSnapshots, session.Facts.Snapshots.Count);
        Assert.Equal(1, sensors.Closed);
        Assert.Equal(new(9, 9, 1), progress.Last);
    }

    [Fact]
    public async Task Cancelling_returns_what_was_read_closes_the_sensors_and_allows_another_run()
    {
        var sensors = new FakeSensors(snapshots: 2);
        var service = Service(sensors);
        using var stop = new CancellationTokenSource();
        var running = service.RunAsync(DiagnosticProfile.Detailed, null, stop.Token);
        await sensors.Drained.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RunAsync(DiagnosticProfile.Quick, null, default));
        stop.Cancel();
        var session = await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(DiagnosticOutcome.Cancelled, session.Outcome);
        Assert.Equal(2, session.Facts.Snapshots.Count);
        Assert.Equal(1, sensors.Closed);
        Assert.Equal(DiagnosticOutcome.Cancelled, (await service.RunAsync(DiagnosticProfile.Quick, null, stop.Token)).Outcome);
    }

    [Fact]
    public Task The_open_sensor_panel_lends_its_session_and_goes_back_to_what_it_was() => WpfTestThread.Run(async () =>
    {
        var demands = new List<SensorDemand>();
        var provider = new RecordingProvider(demands);
        var panel = new SensorPanelViewModel(new SensorScheduler(new OneProvider(provider), TimeProvider.System, TimeSpan.FromMilliseconds(20)));
        var widget = panel.SubscribeWidget(_ => { });
        try
        {
            var count = 0;
            await foreach (var _ in new SensorPanelDiagnosis(panel, Dispatcher.CurrentDispatcher).ObserveAsync(default))
                if (++count == 3) break;
            lock (demands) Assert.Contains(demands, demand => demand.HasFlag(SensorDemand.Diagnosis));
            var after = 0;
            for (var wait = 0; wait < 200 && after < 3; wait++)
            {
                await Task.Delay(20);
                lock (demands) after = demands.AsEnumerable().Reverse().TakeWhile(demand => !demand.HasFlag(SensorDemand.Diagnosis)).Count();
            }
            Assert.True(after >= 3, "The session kept the readings of the diagnosis.");
        }
        finally { widget.Dispose(); await panel.CloseAsync(); }
        Assert.Equal(1, provider.Disposals);
    });

    private static HardwareDiagnosisService Service(FakeSensors sensors, Func<CancellationToken, HardwareSection>? cpu = null,
        Func<CancellationToken, IReadOnlyList<WindowsEvent>>? events = null)
    {
        var computer = Computer(_ => new());
        HardwareSection Section(string title, IReadOnlyList<HardwareDevice> devices) => new(title, "", devices);
        return new(new Provider(cpu ?? (_ => Section("cpu", computer.Processors))), new Provider(_ => Section("gpu", computer.Graphics)),
            new Provider(_ => Section("ram", computer.Memory)), new Provider(_ => Section("board", computer.Boards)),
            new DiskHealthService(_ => new(ReadingState.Available, computer.Disks), TimeProvider.System), new NoRows(), events ?? (_ => []), () => sensors);
    }

    private sealed class Provider(Func<CancellationToken, HardwareSection> read) : ICpuProvider, IGpuProvider, IRamProvider, IBoardProvider
    {
        public HardwareSection Read(CancellationToken token) => read(token);
    }

    private sealed class NoRows : IHardwareWmi
    {
        public WmiResult Read(string scope, string className, string columns, CancellationToken token, string? filter = null) => new(ReadingState.NoReading, []);
        public WmiResult Associated(string scope, string path, string association, string resultClass, string columns, CancellationToken token) => new(ReadingState.NoReading, []);
    }

    /// <summary>Gives its snapshots at once and then waits like a real session.</summary>
    private sealed class FakeSensors(int snapshots) : IDiagnosticSensors
    {
        public TaskCompletionSource Drained { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Closed { get; private set; }

        public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
        {
            try
            {
                for (var i = 0; i < snapshots; i++) yield return Snapshot(At.AddSeconds(2 * i), new());
                Drained.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            }
            finally { Closed++; }
        }
    }

    private sealed class Progress : IProgress<DiagnosticProgress>
    {
        private readonly object _gate = new();
        public DiagnosticProgress? Last { get; private set; }
        public void Report(DiagnosticProgress value) { lock (_gate) if (Last is null || value.FinishedSources >= Last.FinishedSources) Last = value; }
    }

    private sealed class OneProvider(ISensorProvider provider) : ISensorProviderFactory { public IReadOnlyList<ISensorProvider> Create() => [provider]; }

    private sealed class RecordingProvider(List<SensorDemand> demands) : ISensorProvider
    {
        public int Disposals { get; private set; }
        public string Category => "Fixture";
        public TimeSpan Interval => TimeSpan.Zero;
        public SensorBatch Read(CancellationToken token) => SensorBatch.Empty;
        public SensorBatch Read(CancellationToken token, SensorDemand demand) { lock (demands) demands.Add(demand); return SensorBatch.Empty; }
        public void Dispose() => Disposals++;
    }
}
