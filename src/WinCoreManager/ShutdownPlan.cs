using WinCoreManager.Localization;

namespace WinCoreManager;

/// <summary>What closing the app can do about a running operation.</summary>
internal enum ShutdownBehavior
{
    /// <summary>Read-only work that closing cancels without asking.</summary>
    Query,
    /// <summary>WinCore stops it on request and nothing outside the app keeps running.</summary>
    Cancellable,
    /// <summary>WinCore asks it to stop, but a Windows process may finish its current step.</summary>
    CancelRequest,
    /// <summary>Nothing to cancel: WinCore only stops watching an external window.</summary>
    ObservationOnly,
    /// <summary>Must finish before the app may close.</summary>
    Critical,
}

/// <param name="Wait">False for read-only work whose cancellation nobody needs to wait for.</param>
internal sealed record ShutdownOperation(string Id, string ModuleKey, string Description, ShutdownBehavior Behavior,
    Func<bool> IsActive, Action? Stop = null, bool Wait = true, string? CriticalReason = null)
{
    public string Module => LocalizationService.Current[ModuleKey];
    public override string ToString() => $"{Module} — {Description}";
}

/// <summary>Live description of what closing would affect; rebuilt on every look, never cached.</summary>
internal sealed class ShutdownPlan(IReadOnlyList<ShutdownOperation> operations, string? scheduledUninstall = null,
    bool canCloseWithoutWaiting = false)
{
    public const string Keep = "Shutdown.KeepUsing";
    public const string RunInBackground = "Tray.RunInBackground";
    public const string CancelAndClose = "Shutdown.CancelAndClose";
    public const string CloseAnyway = "Shutdown.CloseAnyway";
    public const string DiscardAndClose = "Shutdown.DiscardAndClose";
    public const string Close = "Shutdown.Close";
    public const string CloseWithoutWaiting = "UpdateOperation.CloseWithoutWaiting";

    public IReadOnlyList<ShutdownOperation> Operations { get; } = operations;
    public string? ScheduledUninstall { get; } = scheduledUninstall;
    public IReadOnlyList<ShutdownOperation> Relevant => Operations.Where(op => op.Behavior != ShutdownBehavior.Query).ToArray();
    public bool HasCritical => Operations.Any(op => op.Behavior == ShutdownBehavior.Critical);
    public IReadOnlyList<string> CriticalReasons => Operations
        .Where(op => op.Behavior == ShutdownBehavior.Critical && !string.IsNullOrWhiteSpace(op.CriticalReason))
        .Select(op => op.CriticalReason!)
        .Distinct(StringComparer.CurrentCulture)
        .ToArray();
    public bool ExternalMayContinue => Operations.Any(op => op.Behavior is ShutdownBehavior.CancelRequest or ShutdownBehavior.ObservationOnly);
    public bool RequiresConfirmation => Relevant.Count > 0 || ScheduledUninstall is not null;
    public bool OffersCloseWithoutWaiting => canCloseWithoutWaiting && !HasCritical;

    /// <summary>The close action that matches the real state, or null when the app must stay open.</summary>
    public string? PrimaryAction => HasCritical ? null
        : Relevant.Any(op => op.Behavior is ShutdownBehavior.Cancellable or ShutdownBehavior.CancelRequest) ? CancelAndClose
        : Relevant.Count > 0 ? CloseAnyway
        : ScheduledUninstall is not null ? DiscardAndClose
        : Close;

    public IReadOnlyList<string> Actions => new[] { Keep, PrimaryAction, OffersCloseWithoutWaiting ? CloseWithoutWaiting : null }
        .OfType<string>().ToArray();

    public string Header => Operations.Count switch
    {
        0 => string.Empty,
        1 => LocalizationService.Current["Shutdown.HeaderOne"],
        var count => LocalizationService.Current.Format("Shutdown.HeaderMany", count),
    };

    public IReadOnlyList<string> Lines => Operations.Select(op => op.ToString()).ToArray();

    public IReadOnlyList<string> Notes
    {
        get
        {
            var notes = new List<string>();
            if (HasCritical) notes.AddRange(CriticalReasons);
            if (ExternalMayContinue && !HasCritical) notes.Add(LocalizationService.Current["Shutdown.NoteExternal"]);
            if (ScheduledUninstall is { } name) notes.Add(LocalizationService.Current.Format("Shutdown.NoteScheduled", name));
            if (OffersCloseWithoutWaiting) notes.Add(LocalizationService.Current["UpdateOperation.CloseWithoutWaitingWarning"]);
            return notes;
        }
    }

    public string Question => LocalizationService.Current[PrimaryAction switch
    {
        null => "Shutdown.QuestionCritical",
        CancelAndClose when OffersCloseWithoutWaiting => "UpdateOperation.CancellationUnconfirmed",
        CancelAndClose => Operations.Count > 1 ? "Shutdown.QuestionCancelMany" : "Shutdown.QuestionCancelOne",
        CloseAnyway => "Shutdown.QuestionObservation",
        DiscardAndClose => "Shutdown.QuestionDiscard",
        _ => "Shutdown.QuestionFinished",
    }];

    /// <summary>Changes whenever anything the dialog shows changes.</summary>
    public string Signature => string.Join("\n", Lines.Concat(Notes).Concat(Actions).Append(Header).Append(Question));
}
