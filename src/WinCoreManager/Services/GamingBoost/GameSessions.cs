using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.Services.GamingBoost;

internal enum SessionState { Preparing, Applying, Waiting, Running, Restoring, Finished, FinishedWithWarnings, RecoveryNeeded, Failed }
internal enum AdjustmentKind { PowerPlan, Priority, UnhobbleX, CloseApp }
internal enum AdjustmentScope { Machine, Process, GameFolder, UserApp }
internal enum AdjustmentState
{
    /// <summary>Written down before the change; after a crash it may or may not have happened.</summary>
    Pending,
    Applied, AlreadySet, Unavailable, UsedByOtherSession, Closed, StillOpen, NotRunning,
    Restored, EndedWithGame, HeldByOtherSession, ChangedByUser, RestoreFailed,
}

/// <summary>One option of the profile and what became of it. Before and After hold the original and the applied value.</summary>
internal sealed record Adjustment(
    [property: JsonConverter(typeof(JsonStringEnumConverter<AdjustmentKind>))] AdjustmentKind Kind,
    [property: JsonConverter(typeof(JsonStringEnumConverter<AdjustmentScope>))] AdjustmentScope Scope,
    string Subject, string? Before, string? After,
    [property: JsonConverter(typeof(JsonStringEnumConverter<AdjustmentState>))] AdjustmentState State)
{
    /// <summary>The change is, or may be, in effect and has to be undone.</summary>
    internal bool NeedsRestore => State is AdjustmentState.Pending or AdjustmentState.Applied or AdjustmentState.RestoreFailed;
    internal bool IsWarning => State is AdjustmentState.Unavailable or AdjustmentState.UsedByOtherSession or AdjustmentState.StillOpen or
        AdjustmentState.ChangedByUser or AdjustmentState.RestoreFailed;
}

/// <summary>The part of a session that is written to disk while its changes are in effect.</summary>
internal sealed record SessionRecord(Guid Id, string GameId, string Game, string Profile, DateTimeOffset Started, IReadOnlyList<Adjustment> Adjustments);
internal sealed record SessionJournal(int Schema, IReadOnlyList<SessionRecord> Sessions);

/// <summary>A session from start to history. Read it from any thread; only the manager changes it.</summary>
internal sealed class GameSession(LibraryGame game, GameProfile profile, bool launch)
{
    internal Guid Id { get; } = Guid.NewGuid();
    internal LibraryGame Game { get; } = game;
    internal GameProfile Profile { get; } = profile;
    internal bool Launch { get; } = launch;
    internal DateTimeOffset Started { get; } = DateTimeOffset.Now;
    internal SessionState State { get; set; } = SessionState.Preparing;
    internal IReadOnlyList<Adjustment> Adjustments { get; set; } = [];
    /// <summary>Set while the game process is running.</summary>
    internal long? RunningSince { get; set; }
    internal TimeSpan PlayedBefore { get; set; }
    internal TimeSpan Played => PlayedBefore + (RunningSince is { } since ? Stopwatch.GetElapsedTime(since) : TimeSpan.Zero);
    internal string? FailureKey { get; set; }
    /// <summary>The game never appeared, or the session ended before it did.</summary>
    internal bool GameSeen { get; set; }
    internal bool IsActive => State is SessionState.Preparing or SessionState.Applying or SessionState.Waiting or SessionState.Running or SessionState.Restoring;
    internal Task Completion { get; set; } = Task.CompletedTask;
    internal CancellationTokenSource Ending { get; } = new();
    internal ProcessIdentity? Picked { get; set; }
    /// <summary>The game process while it runs. A capture measures this one.</summary>
    internal RunningApp? Process { get; set; }

    internal SessionRecord Record => new(Id, Game.Id, Game.Name, Profile.Name, Started, Adjustments);
}

/// <summary>
/// Runs game sessions. Every temporary change is written to gaming-session.json before it is made and leaves the file only
/// after it was undone, so an interruption at any point can be recovered on the next start. Nothing runs without a session.
///
/// The journal can be edited by the user it belongs to, so it never decides anything by itself: a value is restored only while
/// the setting still has the value WinCore applied, and every change it can cause is one that user may make without
/// administrator rights (choosing an existing power plan, the priority of an own process, the files of an own game).
/// </summary>
internal sealed class GameSessionManager
{
    internal const string FileName = "gaming-session.json";
    private readonly IGamingSystem _system;
    private readonly UnhobbleXIntegration _unhobbleX;
    private readonly string _path;
    private readonly Lock _gate = new();
    private readonly List<GameSession> _active = [];
    private List<SessionRecord> _interrupted = [];

    internal GameSessionManager(IGamingSystem system, UnhobbleXIntegration unhobbleX, string dataDirectory)
    {
        (_system, _unhobbleX) = (system, unhobbleX);
        _path = Path.Combine(dataDirectory, FileName);
        ReadJournal();
    }

    internal TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(2);
    /// <summary>How long a session waits for a game that never opens before it restores everything.</summary>
    internal TimeSpan StartLimit { get; init; } = TimeSpan.FromMinutes(30);
    /// <summary>A game that closes and opens again within this time is still the same session.</summary>
    internal TimeSpan RestartGrace { get; init; } = TimeSpan.FromSeconds(12);

    /// <summary>Raised from a background thread after every change of a session.</summary>
    internal event Action<GameSession>? Changed;

    internal IReadOnlyList<GameSession> Active { get { lock (_gate) return [.. _active]; } }
    internal IReadOnlyList<SessionRecord> Interrupted { get { lock (_gate) return [.. _interrupted]; } }
    /// <summary>The journal existed but could not be read, so what was applied is unknown.</summary>
    internal bool JournalUnreadable { get; private set; }

    /// <summary>Starts a session, or returns null while the game has one or an earlier one still has to be recovered.</summary>
    internal GameSession? Start(LibraryGame game, GameProfile profile, bool launch)
    {
        var session = new GameSession(game, profile, launch);
        lock (_gate)
        {
            // Settings left by an interrupted session would be taken for the original ones.
            if (JournalUnreadable || _interrupted.Count > 0 || _active.Any(item => item.Game.Id == game.Id)) return null;
            _active.Add(session);
        }
        session.Completion = Task.Run(() => RunAsync(session));
        return session;
    }

    /// <summary>Ends the session and restores the settings. The game itself is never closed.</summary>
    internal Task EndAsync(GameSession session)
    {
        session.Ending.Cancel();
        return session.Completion;
    }

    internal Task EndAllAsync() => Task.WhenAll(Active.Select(EndAsync));

    /// <summary>The user says which running program is the game.</summary>
    internal void Pick(GameSession session, ProcessIdentity process) => session.Picked = process;

    private async Task RunAsync(GameSession session)
    {
        IGameProcess? process = null;
        try
        {
            var stop = session.Ending.Token;
            Set(session, SessionState.Applying);
            await ApplyAsync(session, stop);
            stop.ThrowIfCancellationRequested();

            process = Locate(session);
            if (process is null && session.Launch) _system.Launch(session.Game);
            var limit = StartLimit;
            while (true)
            {
                if (process is null)
                {
                    Set(session, SessionState.Waiting);
                    process = await WaitForGameAsync(session, limit, stop);
                }
                if (process is null) break;
                session.GameSeen = true;
                session.RunningSince = Stopwatch.GetTimestamp();
                session.Process = new(process.Id, process.Path);
                ApplyPriority(session, process);
                Set(session, SessionState.Running);
                try { await process.WaitForExitAsync(stop); }
                finally
                {
                    session.PlayedBefore = session.Played;
                    session.RunningSince = null;
                    session.Process = null;
                }
                process.Dispose();
                process = null;
                Replace(session, AdjustmentKind.Priority, item => item.NeedsRestore ? item with { State = AdjustmentState.EndedWithGame } : item);
                limit = RestartGrace;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is GamingBoostException or IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            DiagnosticTrace.Operation("gamingboost.session", error, "session ended early");
            session.FailureKey = (error as GamingBoostException)?.ReasonKey ?? "GamingBoost.Session.Error.Unexpected";
        }
        finally
        {
            Set(session, SessionState.Restoring);
            session.Adjustments = Restore(session.Id, session.Adjustments, process);
            process?.Dispose();
            Finish(session);
        }
    }

    private void Finish(GameSession session)
    {
        lock (_gate)
        {
            _active.Remove(session);
            if (session.Adjustments.Any(item => item.NeedsRestore)) _interrupted.Add(session.Record);
            TryWriteJournal();
        }
        Set(session, session.Adjustments.Any(item => item.NeedsRestore) ? SessionState.RecoveryNeeded
            : session.FailureKey is not null ? SessionState.Failed
            : !session.GameSeen || session.Adjustments.Any(item => item.IsWarning) ? SessionState.FinishedWithWarnings : SessionState.Finished);
    }

    // ------------------------------------------------------------------ the game process

    private IGameProcess? Locate(GameSession session)
    {
        if (session.Picked is { } picked)
        {
            session.Picked = null;
            if (_system.Open(picked) is { } chosen)
            {
                session.Game.Executable = chosen.Path;
                session.Game.ExecutableChosen = true;
                return chosen;
            }
        }
        return session.Game.Executable is { } executable ? _system.Find(executable) : null;
    }

    // Windows has no documented notification for a process start that works without administrator rights. The check is one
    // process list by name, only while a session waits, and it slows down for a game that takes long to open.
    private async Task<IGameProcess?> WaitForGameAsync(GameSession session, TimeSpan limit, CancellationToken stop)
    {
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            if (Locate(session) is { } process) return process;
            var waited = Stopwatch.GetElapsedTime(started);
            if (waited >= limit) return null;
            await Task.Delay(waited > TimeSpan.FromMinutes(2) ? PollInterval * 2.5 : PollInterval, stop);
        }
    }

    // ------------------------------------------------------------------ apply

    private async Task ApplyAsync(GameSession session, CancellationToken stop)
    {
        foreach (var app in session.Profile.CloseApps)
        {
            stop.ThrowIfCancellationRequested();
            ProcessOutcome outcome;
            try { outcome = await _system.CloseAsync(app, stop); }
            catch (Win32Exception error)
            {
                DiagnosticTrace.Operation("gamingboost.session.close", error, app);
                outcome = ProcessOutcome.Failed;
            }
            // Closing an app is not a setting: nothing reopens it, so it is only reported.
            Add(session, new(AdjustmentKind.CloseApp, AdjustmentScope.UserApp, app, null, null, outcome switch
            {
                ProcessOutcome.Closed => AdjustmentState.Closed,
                ProcessOutcome.NoWindow => AdjustmentState.NotRunning,
                ProcessOutcome.Unconfirmed => AdjustmentState.StillOpen,
                _ => AdjustmentState.Unavailable,
            }));
        }
        stop.ThrowIfCancellationRequested();
        if (session.Profile.PowerPlan is { } plan) ApplyPlan(session, plan);
        if (session.Profile.UnhobbleX) await ApplyUnhobbleXAsync(session);
    }

    private void ApplyPlan(GameSession session, Guid plan)
    {
        var adjustment = new Adjustment(AdjustmentKind.PowerPlan, AdjustmentScope.Machine, "", null, plan.ToString("D"), AdjustmentState.Unavailable);
        lock (_gate)
        {
            // The plan belongs to the whole PC. The first session decides it; one that wants the same plan shares it and its original value.
            if (Holder(session.Id) is { } holder)
            {
                Add(session, holder.After == adjustment.After ? adjustment with { Before = holder.Before, State = AdjustmentState.Applied }
                    : adjustment with { State = AdjustmentState.UsedByOtherSession });
                return;
            }
            try
            {
                var current = _system.ActivePlan();
                if (current == plan || _system.PowerPlans().All(item => item.Id != plan))
                {
                    Add(session, adjustment with { State = current == plan ? AdjustmentState.AlreadySet : AdjustmentState.Unavailable });
                    return;
                }
                adjustment = adjustment with { Before = current.ToString("D"), State = AdjustmentState.Pending };
                if (!AddDurably(session, adjustment)) return;
                _system.SetPlan(current, plan);
                Replace(session, AdjustmentKind.PowerPlan, item => item with { State = AdjustmentState.Applied });
            }
            catch (Exception error) when (error is Win32Exception or TweakConflictException)
            {
                DiagnosticTrace.Operation("gamingboost.session.plan", error, "power plan unchanged");
                session.Adjustments = [.. session.Adjustments.Where(item => item.Kind != AdjustmentKind.PowerPlan)];
                Add(session, adjustment with { State = AdjustmentState.Unavailable });
            }
        }
    }

    private async Task ApplyUnhobbleXAsync(GameSession session)
    {
        var install = GameLocator.Identify(session.Game.Root) ??
            (session.Game.Executable is { } executable ? GameLocator.Identify(Path.GetDirectoryName(executable)!) : null);
        var adjustment = new Adjustment(AdjustmentKind.UnhobbleX, AdjustmentScope.GameFolder, install?.Directory ?? session.Game.Root, null, null, AdjustmentState.Unavailable);
        var state = install is null ? GameState.Incompatible : _unhobbleX.Inspect(install).State;
        if (state != GameState.Compatible)
        {
            Add(session, adjustment with { State = state == GameState.Active ? AdjustmentState.AlreadySet : AdjustmentState.Unavailable });
            return;
        }
        if (!AddDurably(session, adjustment with { State = AdjustmentState.Pending })) return;
        try
        {
            await _unhobbleX.ApplyAsync(install!);
            Replace(session, AdjustmentKind.UnhobbleX, item => item with { State = AdjustmentState.Applied });
        }
        catch (GamingBoostException error)
        {
            DiagnosticTrace.Operation("gamingboost.session.unhobblex", error.InnerException ?? error, error.ReasonKey);
            // A failed activation undoes itself. Only an unfinished rollback stays pending.
            if (error.ReasonKey != "GamingBoost.Error.RollbackPending")
                Replace(session, AdjustmentKind.UnhobbleX, item => item with { State = AdjustmentState.Unavailable });
        }
    }

    private void ApplyPriority(GameSession session, IGameProcess process)
    {
        if (session.Profile.Priority == GamePriority.Unchanged) return;
        var wanted = session.Profile.Priority == GamePriority.Normal ? ProcessPriorityClass.Normal : ProcessPriorityClass.AboveNormal;
        // A restarted game is a new process: its entry replaces the one of the process that ended.
        lock (_gate) session.Adjustments = [.. session.Adjustments.Where(item => item.Kind != AdjustmentKind.Priority)];
        var current = process.Priority;
        var adjustment = new Adjustment(AdjustmentKind.Priority, AdjustmentScope.Process,
            string.Create(CultureInfo.InvariantCulture, $"{process.Id.Pid}:{process.Id.Created}"), current?.ToString(), wanted.ToString(), AdjustmentState.Pending);
        // A game that raised its own priority knows better; it is never lowered to "above normal".
        if (current is null || current == wanted || wanted == ProcessPriorityClass.AboveNormal && current is ProcessPriorityClass.High or ProcessPriorityClass.RealTime)
        {
            Add(session, adjustment with { State = current is null ? AdjustmentState.Unavailable : AdjustmentState.AlreadySet });
            return;
        }
        if (!AddDurably(session, adjustment)) return;
        var applied = process.TrySetPriority(wanted);
        Replace(session, AdjustmentKind.Priority, item => item with { State = applied ? AdjustmentState.Applied : AdjustmentState.Unavailable });
    }

    // ------------------------------------------------------------------ restore

    /// <summary>Undoes what is still in effect. Also used for a session interrupted in an earlier run, where the process is unknown.</summary>
    private IReadOnlyList<Adjustment> Restore(Guid session, IReadOnlyList<Adjustment> adjustments, IGameProcess? process)
    {
        var result = new List<Adjustment>(adjustments.Count);
        foreach (var item in adjustments)
        {
            if (!item.NeedsRestore) { result.Add(item); continue; }
            AdjustmentState state;
            try
            {
                state = item.Kind switch
                {
                    AdjustmentKind.PowerPlan => RestorePlan(session, item),
                    AdjustmentKind.Priority => RestorePriority(item, process),
                    AdjustmentKind.UnhobbleX => RestoreUnhobbleX(item),
                    _ => AdjustmentState.Restored,
                };
            }
            catch (Exception error) when (error is Win32Exception or TweakConflictException or GamingBoostException or IOException or UnauthorizedAccessException)
            {
                DiagnosticTrace.Operation("gamingboost.session.restore", error, item.Kind.ToString());
                state = AdjustmentState.RestoreFailed;
            }
            result.Add(item with { State = state });
        }
        return result;
    }

    private AdjustmentState RestorePlan(Guid session, Adjustment item)
    {
        lock (_gate)
        {
            if (Holder(session) is { } other && other.After == item.After) return AdjustmentState.HeldByOtherSession;
            if (!Guid.TryParse(item.Before, out var before) || !Guid.TryParse(item.After, out var after)) return AdjustmentState.ChangedByUser;
            var current = _system.ActivePlan();
            if (current == before) return AdjustmentState.Restored;
            // Someone chose another plan meanwhile, or removed the original one: that choice stays.
            if (current != after || _system.PowerPlans().All(plan => plan.Id != before)) return AdjustmentState.ChangedByUser;
            _system.SetPlan(after, before);
            return AdjustmentState.Restored;
        }
    }

    private AdjustmentState RestorePriority(Adjustment item, IGameProcess? known)
    {
        var parts = item.Subject.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var pid) ||
            !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var created)) return AdjustmentState.EndedWithGame;
        // Number and creation time together: a new process that got the same number is not the game.
        var opened = known is null ? _system.Open(new(pid, created)) : null;
        using (opened)
        {
            var process = known ?? opened;
            if (process is null || process.HasExited) return AdjustmentState.EndedWithGame;
            if (!Enum.TryParse<ProcessPriorityClass>(item.Before, out var before) || !Enum.TryParse<ProcessPriorityClass>(item.After, out var after) ||
                after is not (ProcessPriorityClass.Normal or ProcessPriorityClass.AboveNormal) || process.Priority != after)
                return process.Priority?.ToString() == item.Before ? AdjustmentState.Restored : AdjustmentState.ChangedByUser;
            return process.TrySetPriority(before) || process.HasExited ? AdjustmentState.Restored : AdjustmentState.RestoreFailed;
        }
    }

    private AdjustmentState RestoreUnhobbleX(Adjustment item)
    {
        if (UnhobbleXIntegration.FindManaged(item.Subject) is not { } install) return AdjustmentState.Restored;
        return _unhobbleX.Restore(install).Count == 0 ? AdjustmentState.Restored : AdjustmentState.ChangedByUser;
    }

    /// <summary>Finishes what an interrupted session left behind. Returns the final records; what failed stays for another try.</summary>
    internal IReadOnlyList<SessionRecord> Recover()
    {
        var done = new List<SessionRecord>();
        foreach (var record in Interrupted)
        {
            var restored = record with { Adjustments = Restore(record.Id, record.Adjustments, null) };
            lock (_gate)
            {
                _interrupted.RemoveAll(item => item.Id == record.Id);
                if (restored.Adjustments.Any(item => item.NeedsRestore)) _interrupted.Add(restored);
                TryWriteJournal();
            }
            done.Add(restored);
        }
        if (JournalUnreadable)
        {
            // Kept aside for diagnosis; nothing in it can be undone.
            try { File.Move(_path, _path + ".unreadable", overwrite: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                DiagnosticTrace.Operation("gamingboost.session.unreadable", error, "session file not moved");
            }
            JournalUnreadable = false;
        }
        return done;
    }

    // The power plan another session, running or interrupted, has in effect.
    private Adjustment? Holder(Guid except) => _active.Where(item => item.Id != except).SelectMany(item => item.Adjustments)
        .Concat(_interrupted.Where(item => item.Id != except).SelectMany(item => item.Adjustments))
        .FirstOrDefault(item => item.Kind == AdjustmentKind.PowerPlan && item.NeedsRestore);

    // ------------------------------------------------------------------ journal

    private void Set(GameSession session, SessionState state)
    {
        session.State = state;
        Changed?.Invoke(session);
    }

    private void Add(GameSession session, Adjustment adjustment)
    {
        lock (_gate)
        {
            session.Adjustments = [.. session.Adjustments, adjustment];
            TryWriteJournal();
        }
        Changed?.Invoke(session);
    }

    /// <summary>False when the intention could not be written down; the change is then not made.</summary>
    private bool AddDurably(GameSession session, Adjustment adjustment)
    {
        lock (_gate)
        {
            var before = session.Adjustments;
            session.Adjustments = [.. before, adjustment];
            if (TryWriteJournal()) return true;
            session.Adjustments = [.. before, adjustment with { State = AdjustmentState.Unavailable }];
        }
        Changed?.Invoke(session);
        return false;
    }

    private void Replace(GameSession session, AdjustmentKind kind, Func<Adjustment, Adjustment> change)
    {
        lock (_gate)
        {
            session.Adjustments = [.. session.Adjustments.Select(item => item.Kind == kind ? change(item) : item)];
            TryWriteJournal();
        }
        Changed?.Invoke(session);
    }

    private bool TryWriteJournal()
    {
        try
        {
            SessionRecord[] sessions = [.. _interrupted, .. _active.Select(item => item.Record).Where(item => item.Adjustments.Any(change => change.NeedsRestore))];
            if (sessions.Length == 0) File.Delete(_path);
            else GameFiles.WriteJson(_path, new SessionJournal(1, sessions));
            return true;
        }
        catch (DirectoryNotFoundException) { return true; } // Nothing was ever written there, so there is nothing to delete.
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("gamingboost.session.journal", error, "session file not updated");
            return false;
        }
    }

    private void ReadJournal()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var journal = JsonSerializer.Deserialize<SessionJournal>(File.ReadAllText(_path));
            if (journal is not { Schema: 1, Sessions: not null } || journal.Sessions.Any(item => item?.Adjustments is null || item.Game is null || item.Profile is null ||
                item.Adjustments.Any(change => change?.Subject is null || !Enum.IsDefined(change.Kind)))) throw new JsonException();
            _interrupted = [.. journal.Sessions];
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("gamingboost.session.read", error, "interrupted session could not be read");
            JournalUnreadable = true;
        }
    }
}
