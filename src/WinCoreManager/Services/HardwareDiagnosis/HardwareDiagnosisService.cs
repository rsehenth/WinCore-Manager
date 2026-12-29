using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Services.HardwareDiagnosis;

/// <summary>
/// Runs one hardware diagnosis when someone asks for it: reads the services WinCore already has, watches the shared sensors for a short
/// while and applies the rules. It only reads, starts nothing by itself and keeps nothing running afterwards.
/// </summary>
internal sealed class HardwareDiagnosisService(ICpuProvider cpu, IGpuProvider gpu, IRamProvider ram, IBoardProvider board,
    DiskHealthService disks, IHardwareWmi wmi, Func<CancellationToken, IReadOnlyList<WindowsEvent>> events, Func<IDiagnosticSensors> sensors,
    TimeProvider? time = null)
{
    // Three samples: the first one has no rates yet.
    internal const int QuickSnapshots = 3;
    internal static readonly TimeSpan QuickLimit = TimeSpan.FromSeconds(10), DetailedWindow = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan SourceLimit = TimeSpan.FromSeconds(20), CloseLimit = TimeSpan.FromSeconds(2);
    private const int EventLimit = 1000;
    private readonly TimeProvider _clock = time ?? TimeProvider.System;
    private int _running;

    /// <summary>Cancelling ends the wait and still returns a session with what was read until then.</summary>
    internal async Task<DiagnosticSession> RunAsync(DiagnosticProfile profile, IProgress<DiagnosticProgress>? progress, CancellationToken token)
    {
        if (Interlocked.Exchange(ref _running, 1) != 0) throw new InvalidOperationException("A hardware diagnosis is already running.");
        try
        {
            var started = _clock.GetLocalNow();
            var sources = new List<DiagnosticSource>();
            var snapshots = new List<SensorSnapshot>();
            var total = Enum.GetValues<DiagnosticSourceKind>().Length;
            var observed = 0d;

            var processors = Section(DiagnosticSourceKind.Processor, cpu);
            var graphics = Section(DiagnosticSourceKind.Graphics, gpu);
            var memory = Section(DiagnosticSourceKind.Memory, ram);
            var boards = Section(DiagnosticSourceKind.Board, board);
            var health = Source(DiagnosticSourceKind.Disks, async stop =>
            {
                var report = await disks.ReadAsync(refresh: true, stop).ConfigureAwait(false);
                return (report.State, report.Disks);
            });
            var volumes = Source(DiagnosticSourceKind.Volumes, stop => Task.FromResult(Volumes(stop)));
            var devices = Source(DiagnosticSourceKind.Devices, stop => Task.FromResult(Devices(stop)));
            var log = Source(DiagnosticSourceKind.Events, stop => Task.FromResult((ReadingState.Available, events(stop))));
            var watch = Source(DiagnosticSourceKind.Sensors, async stop =>
            {
                await ObserveAsync(stop).ConfigureAwait(false);
                return (snapshots.Count > 0 ? ReadingState.Available : ReadingState.NoReading, (IReadOnlyList<SensorSnapshot>)[]);
            }, profile == DiagnosticProfile.Quick ? QuickLimit + SourceLimit : DetailedWindow + SourceLimit);
            await Task.WhenAll(processors, graphics, memory, boards, health, volumes, devices, log, watch).ConfigureAwait(false);

            var now = _clock.GetLocalNow();
            HardwareFacts facts;
            lock (snapshots)
                facts = new(profile, now)
                {
                    BootedAt = now - TimeSpan.FromMilliseconds(Environment.TickCount64),
                    Processors = processors.Result, Graphics = graphics.Result, Memory = memory.Result, Boards = boards.Result,
                    Disks = health.Result, Volumes = volumes.Result, DeviceProblems = devices.Result, Events = log.Result,
                    Snapshots = [.. snapshots], Sources = [.. sources.OrderBy(source => source.Kind)],
                };
            var (results, alerts) = Evaluate(facts);
            var outcome = token.IsCancellationRequested ? DiagnosticOutcome.Cancelled
                : facts.Sources.Any(source => source.State != ReadingState.Available) ? DiagnosticOutcome.Partial : DiagnosticOutcome.Completed;
            return new(Guid.NewGuid(), profile, outcome, started, _clock.GetLocalNow(), DiagnosticRules.Components(facts), results, alerts, facts.Sources, facts);

            Task<IReadOnlyList<HardwareDevice>> Section(DiagnosticSourceKind kind, IInventoryProvider provider) => Source(kind, stop =>
            {
                var section = provider.Read(stop);
                return Task.FromResult((section.State, section.Devices));
            });

            // One source that fails, hangs or is refused leaves its own part empty and never stops the others.
            async Task<IReadOnlyList<T>> Source<T>(DiagnosticSourceKind kind, Func<CancellationToken, Task<(ReadingState State, IReadOnlyList<T> Value)>> read,
                TimeSpan? limit = null)
            {
                var since = _clock.GetTimestamp();
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
                var stopping = stop.Token;
                IReadOnlyList<T> value = [];
                ReadingState state;
                Task reading = Task.CompletedTask;
                try
                {
                    var running = Task.Run(() => read(stopping), CancellationToken.None);
                    reading = running;
                    // A native call that ignores the cancellation may end after the session; its failure has no one left to handle it.
                    _ = running.ContinueWith(late => _ = late.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                    (state, value) = await running.WaitAsync(limit ?? SourceLimit, _clock, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { state = ReadingState.NoReading; }
                catch (TimeoutException) { state = ReadingState.TimedOut; }
                catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException) { state = ReadingState.Restricted; }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    DiagnosticTrace.Operation("hardware.diagnosis." + kind, error, "source left out");
                    state = ReadingState.Error;
                }
                stop.Cancel();
                // Whatever is still open, such as the sensor session, gets a moment to close before another analysis may start.
                await Task.WhenAny(reading, Task.Delay(CloseLimit)).ConfigureAwait(false);
                lock (sources) sources.Add(new(kind, state, _clock.GetElapsedTime(since), token.IsCancellationRequested && state != ReadingState.Available));
                Report();
                return value;
            }

            async Task ObserveAsync(CancellationToken stop)
            {
                var since = _clock.GetTimestamp();
                var window = profile == DiagnosticProfile.Quick ? QuickLimit : DetailedWindow;
                using var end = new CancellationTokenSource(window, _clock);
                using var both = CancellationTokenSource.CreateLinkedTokenSource(stop, end.Token);
                try
                {
                    await foreach (var snapshot in sensors().ObserveAsync(both.Token).ConfigureAwait(false))
                    {
                        int count;
                        lock (snapshots) { snapshots.Add(snapshot); count = snapshots.Count; }
                        Volatile.Write(ref observed, Math.Min(1, profile == DiagnosticProfile.Quick
                            ? (double)count / QuickSnapshots : _clock.GetElapsedTime(since) / window));
                        Report();
                        if (profile == DiagnosticProfile.Quick && count == QuickSnapshots) break;
                    }
                }
                catch (OperationCanceledException) when (both.IsCancellationRequested) { }
                Volatile.Write(ref observed, 1);
            }

            void Report()
            {
                int finished;
                lock (sources) finished = sources.Count;
                progress?.Report(new(finished, total, Volatile.Read(ref observed)));
            }
        }
        finally { Volatile.Write(ref _running, 0); }
    }

    /// <summary>The rules over facts already read. It asks nothing of the computer, so the same facts always give the same answer.</summary>
    internal static (IReadOnlyList<DiagnosticResult> Results, IReadOnlyList<DiagnosticAlert> Alerts) Evaluate(HardwareFacts facts)
    {
        var results = DiagnosticRules.All.SelectMany(rule => Apply(rule, facts)).ToArray();
        var alerts = new List<DiagnosticAlert>();
        foreach (var correlation in DiagnosticRules.Correlations)
            foreach (var parts in correlation.Match(facts, results))
            {
                var alert = new DiagnosticAlert(correlation.Id, correlation.Category, parts[0].ComponentId, parts[0].Component, correlation.Verdict, parts, facts.At);
                // An alert is never less certain than what it is made of.
                if (parts.Any(part => part.State == DiagnosticState.Confirmed)) alert = alert with { Verdict = alert.Verdict with { State = DiagnosticState.Confirmed } };
                alerts.Add(alert);
                results = [.. results.Select(result => parts.Contains(result) ? result with { AlertId = alert.Id } : result)];
            }
        return (results, alerts);
    }

    private static IReadOnlyList<DiagnosticResult> Apply(DiagnosticRule rule, HardwareFacts facts)
    {
        DiagnosticResult Result(string id, string? name, DiagnosticVerdict verdict, IReadOnlyList<DiagnosticEvidence> evidence) =>
            new(rule.Id, rule.Category, id, name, verdict, evidence, facts.At);
        var scope = rule.Id[..rule.Id.IndexOf('.')];
        var state = facts.StateOf(rule.Requires);
        if (state != ReadingState.Available)
            return [Result(scope, null, state == ReadingState.Restricted ? DiagnosticRules.NeedsElevation : DiagnosticRules.Missing, [])];
        try
        {
            return [.. rule.Evaluate(facts).Select(finding => Result(finding.ComponentId, finding.Component,
                rule.Verdicts.Concat(DiagnosticRules.Common).First(verdict => verdict.Name == finding.Verdict), finding.Evidence))];
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("hardware.diagnosis." + rule.Id, error, "rule left out");
            return [Result(scope, null, DiagnosticRules.Failed, [])];
        }
    }

    /// <summary>Hardware events of the System log, without their text: the rules only use the structured fields.</summary>
    internal static IReadOnlyList<WindowsEvent> ReadEvents(CancellationToken token) =>
        ReadEvents((filter, events) => WindowsEventsService.Query("System", filter, EventLimit, describe: false, events, token));

    /// <param name="query">Adds the newest records of a filter and answers whether the limit left others out.</param>
    internal static IReadOnlyList<WindowsEvent> ReadEvents(Func<string, List<WindowsEvent>, bool> query)
    {
        var events = new List<WindowsEvent>();
        // One short query per period keeps each filter far below the size that the log service accepts.
        foreach (var period in DiagnosticRules.EventSources.GroupBy(source => source.Days))
        {
            var before = events.Count;
            if (!query(Filter(period.Key, period.Select(source => (source.Provider, source.Ids))), events)) continue;
            // One event written thousands of times fills the limit and would hide the others, so each one gets a limit of its own.
            events.RemoveRange(before, events.Count - before);
            foreach (var source in period)
                foreach (var id in source.Ids) query(Filter(period.Key, [(source.Provider, [id])]), events);
        }
        return events;

        static string Filter(int days, IEnumerable<(string Provider, int[] Ids)> sources) => $"*[System[({string.Join(" or ", sources.Select(source =>
            $"(Provider[@Name='{source.Provider}'] and ({string.Join(" or ", source.Ids.Select(id => $"EventID={id}"))}))"))}) and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]";
    }

    private (ReadingState, IReadOnlyList<VolumeFact>) Volumes(CancellationToken token)
    {
        var system = WindowsVolumeSensor.FindRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows))?[..2];
        var read = wmi.Read(HardwareWmi.Storage, "MSFT_Volume", "DriveLetter,DriveType,HealthStatus,OperationalStatus,Size,SizeRemaining", token);
        return (read.State, [.. read.Rows.Where(row => row.UInt("DriveType") == 3)
            .Select(row => (Row: row, Letter: WindowsStorageProvider.Letter(row.Get("DriveLetter")), Size: row.Number("Size"), Free: row.Number("SizeRemaining")))
            .Where(volume => volume.Letter is not null && volume.Size > 0 && volume.Free <= volume.Size).OrderBy(volume => volume.Letter, StringComparer.Ordinal)
            .Select(volume => new VolumeFact(volume.Letter!, volume.Letter == system, volume.Size!.Value, volume.Free!.Value, volume.Row.UInt("HealthStatus"),
                volume.Row.Get("OperationalStatus") is ushort[] codes ? [.. codes.Select(code => (uint)code)] : []))]);
    }

    private (ReadingState, IReadOnlyList<DeviceProblem>) Devices(CancellationToken token)
    {
        var read = wmi.Read(HardwareWmi.Cim, "Win32_PnPEntity", "PNPClass,ConfigManagerErrorCode", token, "ConfigManagerErrorCode <> 0");
        // No row is the good answer: no device has a problem.
        return (read.State == ReadingState.NoReading ? ReadingState.Available : read.State, [.. read.Rows
            .Where(row => row.UInt("ConfigManagerErrorCode").HasValue)
            .GroupBy(row => (Class: row.Text("PNPClass"), Code: row.UInt("ConfigManagerErrorCode")!.Value))
            .Select(group => new DeviceProblem(group.Key.Class, group.Key.Code, group.Count()))]);
    }
}
