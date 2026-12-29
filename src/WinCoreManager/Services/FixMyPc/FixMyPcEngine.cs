namespace WinCoreManager.Services.FixMyPc;

/// <summary>
/// The assistant that a page talks to: analyze, choose, review the plan, confirm, run, read the result. It starts nothing by itself, keeps
/// one analysis in memory and has no timer or thread of its own. docs/FIXMYPC-ENGINE.md has the contract.
/// </summary>
internal sealed class FixMyPcEngine(FixMyPcSources sources, FixMyPcExecutor executor)
{
    private readonly FixMyPcAnalyzer _analyzer = new(sources);
    private CancellationTokenSource? _stop, _interrupt;
    private int _busy;

    internal FixMyPcSources Sources => sources;
    internal FixMyPcExecutor Executor => executor;
    /// <summary>The last analysis, with the hardware of the last analysis of the hardware alone. A run replaces it, and a plan made from an
    /// older one is no longer accepted.</summary>
    internal FixAnalysis? Current { get; private set; }
    internal bool IsAnalyzing { get; private set; }
    internal bool IsRunning { get; private set; }
    /// <summary>The step in progress is a repair of Windows: closing the app has to wait for it.</summary>
    internal bool IsRepairing { get; private set; }

    /// <returns>What this analysis read. <see cref="Current"/> may also have what an earlier one read.</returns>
    /// <exception cref="InvalidOperationException">Another analysis or run is in progress.</exception>
    internal async Task<FixAnalysis> AnalyzeAsync(FixRequest request, IProgress<FixProgress>? progress = null, CancellationToken token = default)
    {
        using var stop = Enter(token);
        IsAnalyzing = true;
        try
        {
            var fresh = await _analyzer.RunAsync(request, progress, stop.Token);
            Current = FixMyPcAnalyzer.KeepDiskRisk(Current, request.HardwareOnly && Current is { } before ? FixMyPcAnalyzer.Merge(before, fresh) : fresh);
            return fresh;
        }
        finally { IsAnalyzing = false; Leave(); }
    }

    internal FixPlan CreatePlan(IEnumerable<FixSelection> selections) =>
        FixPlan.Create(Current ?? throw new InvalidOperationException("There is no analysis yet."), selections);

    /// <exception cref="InvalidOperationException">Another analysis or run is in progress.</exception>
    internal async Task<FixRun> RunAsync(FixPlan plan, FixConfirmation confirmation, IProgress<FixRunProgress>? progress = null, CancellationToken token = default)
    {
        var analysis = Current ?? throw new InvalidOperationException("There is no analysis yet.");
        using var stop = Enter(token);
        using var interrupt = _interrupt = new();
        IsRunning = true;
        try
        {
            var run = await executor.RunAsync(analysis, plan, confirmation, new Follow(this, progress), stop.Token, interrupt.Token);
            Current = run.After;
            return run;
        }
        finally { IsRunning = IsRepairing = false; _interrupt = null; Leave(); }
    }

    /// <summary>Asks the analysis or the run to stop. A repair that already started goes on unless the person accepts to interrupt it.</summary>
    internal void Cancel(bool interruptRepair = false)
    {
        _stop?.Cancel();
        if (interruptRepair) _interrupt?.Cancel();
    }

    /// <exception cref="InvalidOperationException">Another analysis or run is in progress.</exception>
    internal async Task<FixStepResult> UndoAsync(FixStepResult done, CancellationToken token = default)
    {
        using var stop = Enter(token);
        IsRunning = true;
        try { return await executor.UndoAsync(done, stop.Token); }
        finally { IsRunning = false; Leave(); }
    }

    private CancellationTokenSource Enter(CancellationToken token)
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0) throw new InvalidOperationException("FixMyPC is already analyzing or running a plan.");
        return _stop = CancellationTokenSource.CreateLinkedTokenSource(token);
    }

    private void Leave() { _stop = null; Volatile.Write(ref _busy, 0); }

    private sealed class Follow(FixMyPcEngine engine, IProgress<FixRunProgress>? next) : IProgress<FixRunProgress>
    {
        public void Report(FixRunProgress value)
        {
            engine.IsRepairing = value.Phase != FixStepPhase.Finished && value.Step.Action.Repairs;
            next?.Report(value);
        }
    }
}
