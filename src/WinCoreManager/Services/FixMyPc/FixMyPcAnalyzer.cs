using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.HardwareDiagnosis;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.Services.FixMyPc;

/// <summary>Reads the sources in parallel, each with its own limit, and applies the rules. It changes nothing and keeps nothing running.</summary>
internal sealed class FixMyPcAnalyzer(FixMyPcSources sources, TimeProvider? time = null)
{
    private static readonly TimeSpan QuickLimit = TimeSpan.FromSeconds(12), CompleteLimit = TimeSpan.FromSeconds(60), CloseLimit = TimeSpan.FromSeconds(2);
    // The hardware diagnosis limits its own sources; this only covers a failure of that limit.
    private static readonly TimeSpan HardwareLimit = TimeSpan.FromSeconds(110);
    private readonly TimeProvider _clock = time ?? TimeProvider.System;
    internal TimeSpan ProcessPause { get; init; } = TimeSpan.FromSeconds(1);

    internal static IReadOnlyList<FixSourceKind> SourcesOf(FixRequest request) =>
    [
        FixSourceKind.Hardware, FixSourceKind.Cleanup, FixSourceKind.Startup, FixSourceKind.UpdateHistory, FixSourceKind.Network,
        FixSourceKind.Protections, FixSourceKind.FileExtensions, FixSourceKind.RestorePoint,
        .. request.Profile == FixProfile.Complete ? new[] { FixSourceKind.Privacy, FixSourceKind.Processes, FixSourceKind.Programs } : [],
        .. request is { Profile: FixProfile.Complete, OnlineUpdates: true } ? new[] { FixSourceKind.Updates } : [],
        .. request is { Profile: FixProfile.Complete, OnlineConnectivity: true } ? new[] { FixSourceKind.Connectivity } : [],
    ];

    /// <summary>Cancelling ends the wait and still returns what was read until then.</summary>
    internal async Task<FixAnalysis> RunAsync(FixRequest request, IProgress<FixProgress>? progress, CancellationToken token)
    {
        var started = _clock.GetLocalNow();
        var complete = request.Profile == FixProfile.Complete;
        var wanted = SourcesOf(request);
        var read = new List<FixSource>();
        DiagnosticProgress? hardwareProgress = null;
        var known = sources.KnownUpdates();

        var hardware = Source(FixSourceKind.Hardware, stop => sources.Hardware(complete && request.DetailedHardware ? DiagnosticProfile.Detailed : DiagnosticProfile.Quick,
            new Relay<DiagnosticProgress>(value => { hardwareProgress = value; Report(); }), stop), HardwareLimit);
        var cleanup = Source(FixSourceKind.Cleanup, stop => sources.Cleanup(complete ? FixMyPcRules.CleanupCategories : FixMyPcRules.QuickCleanupCategories, stop));
        var startup = Source(FixSourceKind.Startup, async stop =>
        {
            var entries = (await sources.Startup(stop).ConfigureAwait(false)).Entries;
            return (Entries: entries, Missing: (IReadOnlySet<string>)entries.Where(entry => FixMyPcSources.IsGone(entry.FilePath)).Select(entry => entry.Id).ToHashSet());
        });
        var history = Source(FixSourceKind.UpdateHistory, _ => sources.UpdateHistory());
        var adapters = Source(FixSourceKind.Network, _ => Task.FromResult(sources.Adapters()));
        var connectivity = Source(FixSourceKind.Connectivity, async stop => NetworkAdapterCatalogService.SelectDefault(await adapters.ConfigureAwait(false) ?? []) is { } adapter
            ? await sources.Connectivity(adapter, stop).ConfigureAwait(false) : null);
        var protections = Source(FixSourceKind.Protections, stop => sources.Protections(stop));
        var privacy = Source(FixSourceKind.Privacy, stop => sources.Privacy(stop));
        var folder = Source(FixSourceKind.FileExtensions, async stop => (await sources.FolderOptions(stop).ConfigureAwait(false))
            .FirstOrDefault(reading => reading.Address.Setting == TweakSetting.FileExtensions && reading.Current is not null));
        var restore = Source(FixSourceKind.RestorePoint, stop => sources.RestorePoint(stop));
        var programs = Source(FixSourceKind.Programs, async stop => ((int, int)?)await sources.ReadProgramsAsync(stop).ConfigureAwait(false));
        var processes = Source(FixSourceKind.Processes, stop => sources.ReadProcessesAsync(_clock, ProcessPause, stop));
        var updates = Source(FixSourceKind.Updates, stop => sources.ReadUpdatesAsync(stop));
        await Task.WhenAll(hardware, cleanup, startup, history, adapters, connectivity, protections, privacy, folder, restore, programs, processes, updates).ConfigureAwait(false);

        var updateFacts = updates.Result;
        // A list the Updates page already has costs nothing, so it is used even when nobody asked for a new one.
        if (updateFacts is null && known is { } list)
        {
            updateFacts = sources.Visible(list.Packages, list.At);
            read.RemoveAll(source => source.Kind == FixSourceKind.Updates);
            read.Add(new(FixSourceKind.Updates, ReadingState.Available, TimeSpan.Zero));
        }
        var session = hardware.Result;
        var loads = processes.Result ?? [];
        if (complete && loads is not null && session is not null)
            loads = [.. loads, .. FixMyPcSources.GpuLoads(session, NameOf)];
        var facts = new FixFacts(request, _clock.GetLocalNow())
        {
            Hardware = session, Cleanup = cleanup.Result, Startup = startup.Result.Entries ?? [], MissingStartup = startup.Result.Missing ?? new HashSet<string>(),
            Updates = updateFacts, UpdateHistory = history.Result ?? [], Adapters = adapters.Result ?? [], Connectivity = connectivity.Result,
            Protections = protections.Result ?? [], Privacy = privacy.Result ?? [], FileExtensions = folder.Result, RestorePoint = restore.Result,
            Processes = loads!, Programs = programs.Result, ScanDrives = sources.ScanDrives(), Sources = [.. read.OrderBy(source => source.Kind)],
        };
        var outcome = token.IsCancellationRequested ? FixOutcome.Cancelled
            : session?.Outcome != DiagnosticOutcome.Completed || facts.Sources.Any(source => source.State != ReadingState.Available) ? FixOutcome.Partial : FixOutcome.Completed;
        return Conclude(facts, outcome, started);

        // One source that fails, hangs or is refused leaves its own part empty and never stops the others.
        async Task<T?> Source<T>(FixSourceKind kind, Func<CancellationToken, Task<T>> action, TimeSpan? limit = null)
        {
            if (!wanted.Contains(kind)) return default;
            var since = _clock.GetTimestamp();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
            var stopping = stop.Token;
            T? value = default;
            ReadingState state;
            Task reading = Task.CompletedTask;
            try
            {
                var running = Task.Run(() => action(stopping), CancellationToken.None);
                reading = running;
                // A native call that ignores the cancellation may fail after the analysis, when no one is left to handle it.
                _ = running.ContinueWith(late => _ = late.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                // The hardware diagnosis answers a cancellation with what it already read, so it gets the time to do it.
                value = await running.WaitAsync(limit ?? (complete ? CompleteLimit : QuickLimit), _clock, kind == FixSourceKind.Hardware ? CancellationToken.None : token).ConfigureAwait(false);
                state = value is null ? ReadingState.NoReading : ReadingState.Available;
            }
            catch (OperationCanceledException) { state = ReadingState.NoReading; }
            catch (TimeoutException) { state = ReadingState.TimedOut; }
            catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException) { state = ReadingState.Restricted; }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                DiagnosticTrace.Operation("fixmypc." + kind, error, "source left out");
                state = ReadingState.Error;
            }
            stop.Cancel();
            await Task.WhenAny(reading, Task.Delay(CloseLimit)).ConfigureAwait(false);
            lock (read) read.Add(new(kind, state, _clock.GetElapsedTime(since), token.IsCancellationRequested && state != ReadingState.Available));
            Report();
            return value;
        }

        void Report()
        {
            int finished;
            lock (read) finished = read.Count;
            progress?.Report(new(finished, wanted.Count, hardwareProgress));
        }
    }

    /// <summary>The rules over facts already read. The same facts always give the same recommendations.</summary>
    internal static FixAnalysis Conclude(FixFacts facts, FixOutcome outcome, DateTimeOffset started)
    {
        var (recommendations, checks) = FixMyPcRules.Evaluate(facts);
        return new(Guid.NewGuid(), facts.Request, outcome, started, facts.At, recommendations, checks, facts.Sources, facts);
    }

    private static string? NameOf(int pid)
    {
        try { using var process = System.Diagnostics.Process.GetProcessById(pid); return process.ProcessName; }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return null; }
    }

    private sealed class Relay<T>(Action<T> report) : IProgress<T> { public void Report(T value) => report(value); }
}
