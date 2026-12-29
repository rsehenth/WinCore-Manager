using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.FixMyPc;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.HardwareDiagnosis;

namespace WinCoreManager.ViewModels;

internal enum FixTab { Overview, Hardware, System, Recommendations, History }

/// <summary>What the Recommendations tab shows. The other tabs stay available in every one of them.</summary>
internal enum FixStage { List, Review, Run, Results }

/// <summary>
/// The page of FixMyPC. The five tabs show one session: the analysis that the engine keeps. It asks for the engine on the first analysis,
/// and its only timer counts the elapsed time while something runs.
/// </summary>
internal sealed partial class FixMyPcViewModel : ViewModelBase, IModuleActivitySource
{
    private readonly Func<FixMyPcEngine> _create;
    private readonly FixMyPcHistoryStore _store;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _clock;
    private readonly Stopwatch _elapsed = new();
    private readonly ModuleActivityRun _activity = new(ModuleIcon.FixMyPc);
    private FixMyPcEngine? _engine;
    // What the history and the export tell about this session: what was found, and every step since then.
    private FixHistoryEntry? _session;
    private FixPlan? _plan;
    private FixRun? _run;
    private readonly HashSet<FixStepResult> _undone = new(ReferenceEqualityComparer.Instance);
    private FixProgress? _progress;
    private FixRunProgress? _step;
    private IReadOnlyList<FixHistoryEntry> _entries = [];
    private bool _historyRead;

    internal FixMyPcViewModel(Func<FixMyPcEngine> create, FixMyPcHistoryStore store)
    {
        (_create, _store) = (create, store);
        Title = LocalizationService.Source("FixMyPc.Title");
        _clock = new(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) => OnPropertyChanged(nameof(ElapsedText));
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
        Render();
    }

    public ModuleActivityTracker Activity => _activity.Tracker;
    internal Action<FixPage> OpenPage { get; set; } = _ => { };
    internal Func<string, string, string, bool> Confirm { get; set; } = (_, _, _) => false;
    internal Func<string, string?> PickReportFile { get; set; } = _ => null;
    internal FixMyPcEngine Engine => _engine ??= _create();

    private static CultureInfo Culture => LocalizationService.Current.Culture;
    private static string Say(string key, params object[] values) => FixMyPcText.Page(key, Culture, values);

    // ---------- Session ----------

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowRunBanner), nameof(ShowAnalysisBanner))] private int _selectedTab;
    /// <summary>What went wrong outside the analysis, such as a file that could not be saved.</summary>
    [ObservableProperty] private string _notice = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsQuick), nameof(IsComplete), nameof(ModeText))] private FixProfile _profile;
    [ObservableProperty] private bool _detailedHardware;
    [ObservableProperty] private bool _onlineUpdates;
    [ObservableProperty] private bool _onlineConnectivity;
    [ObservableProperty] private bool _hardwareDetailed;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle), nameof(ShowAnalysisBanner), nameof(ShowWelcome), nameof(ShowSummary), nameof(ShowNoHardware), nameof(ShowNoSystem), nameof(ShowNoRecommendations))]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeCommand), nameof(AnalyzeHardwareCommand), nameof(CancelAnalysisCommand), nameof(ReviewCommand), nameof(RunCommand), nameof(UndoCommand))]
    private bool _isAnalyzing;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle), nameof(ShowRunBanner))]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeCommand), nameof(AnalyzeHardwareCommand), nameof(ReviewCommand), nameof(RunCommand), nameof(UndoCommand))]
    private bool _isRunning;

    public string ModeText => $"{Say("Mode.Title")}: {(IsQuick ? Say("Mode.QuickTitle") : LocalizationService.Current["FixMyPc.FixProfile.Complete"])}";
    public bool IsIdle => !IsAnalyzing && !IsRunning;
    public bool IsQuick { get => Profile == FixProfile.Quick; set { if (value) Profile = FixProfile.Quick; } }
    public bool IsComplete { get => Profile == FixProfile.Complete; set { if (value) Profile = FixProfile.Complete; } }
    private FixAnalysis? Current => _engine?.Current;
    private bool HasSystem => Current is { Request.HardwareOnly: false };
    public bool HasTopCards => TopCards.Count > 0;
    public bool ShowWelcome => !IsAnalyzing && Current is null;
    public bool ShowSummary => !IsAnalyzing && Current is not null;
    public bool ShowNoHardware => !IsAnalyzing && Parts.Count == 0;
    public bool ShowNoSystem => !IsAnalyzing && !HasSystem;
    public bool ShowNoRecommendations => !IsAnalyzing && Current is null;
    public string ElapsedText => FixMyPcText.Page("Elapsed", Culture, FixMyPcText.Time(TimeSpan.FromSeconds(Math.Floor(_elapsed.Elapsed.TotalSeconds)), Culture));

    partial void OnSelectedTabChanged(int value)
    {
        if ((FixTab)value == FixTab.History && !_historyRead) _ = ReadHistoryAsync();
    }

    partial void OnIsAnalyzingChanged(bool value) => Follow(value);
    partial void OnIsRunningChanged(bool value) => Follow(value);

    private void Follow(bool working)
    {
        if (working) { _elapsed.Restart(); _clock.Start(); }
        else { _elapsed.Stop(); _clock.Stop(); }
        OnPropertyChanged(nameof(ElapsedText));
        _activity.Sync(working);
    }

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_dispatcher.CheckAccess())
        {
            if (!_dispatcher.HasShutdownStarted) _dispatcher.BeginInvoke(() => OnLanguageChanged(sender, e));
            return;
        }
        Render();
    }

    /// <summary>Writes everything again from the session, in the current language. What was chosen stays chosen.</summary>
    private void Render()
    {
        RenderAnalysis();
        RenderProgress();
        if (_plan is { } plan) Steps = [.. plan.Steps.Select((_, index) => new FixStepRow(plan, index, Culture))];
        RenderPlan();
        RenderStep();
        RenderResults();
        RenderHistory();
        OnPropertyChanged(nameof(ElapsedText));
        OnPropertyChanged(nameof(ModeText));
    }

    // ---------- Analysis ----------

    [ObservableProperty] private IReadOnlyList<FixSourceRow> _sources = [];
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private bool _isProgressUnknown = true;
    [ObservableProperty] private string _progressText = "";
    [ObservableProperty] private string _stageText = "";
    [ObservableProperty] private string _sensorText = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(CancelAnalysisCommand))] private bool _isCancelling;

    [ObservableProperty] private FixBadge _overallBadge = new("", "");
    [ObservableProperty] private string _overallText = "";
    [ObservableProperty] private string _overallNote = "";
    [ObservableProperty] private string _analysisInfo = "";
    [ObservableProperty] private string _hardwareInfo = "";
    [ObservableProperty] private string _systemDateText = "";
    [ObservableProperty] private string _mixedDatesText = "";
    [ObservableProperty] private IReadOnlyList<FixCountRow> _counts = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasTopCards))] private IReadOnlyList<FixCard> _topCards = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowNoHardware))] private IReadOnlyList<FixPartRow> _parts = [];
    [ObservableProperty] private IReadOnlyList<FixAreaRow> _areas = [];
    [ObservableProperty] private IReadOnlyList<FixGroup> _groups = [];
    private IReadOnlyList<FixOfferRow> _offers = [];

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task AnalyzeAsync() => AnalyzeAsync(IsQuick ? new(FixProfile.Quick) : new(FixProfile.Complete, DetailedHardware, OnlineUpdates, OnlineConnectivity));

    /// <summary>Only the hardware, with the same diagnosis. It asks nothing of the system and nothing of the internet.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task AnalyzeHardwareAsync() => AnalyzeAsync(new(HardwareDetailed ? FixProfile.Complete : FixProfile.Quick, HardwareDetailed, HardwareOnly: true));

    private async Task AnalyzeAsync(FixRequest request)
    {
        var engine = Engine;
        ClearPlan();
        // What was ticked belongs to the analysis that is being replaced.
        foreach (var offer in _offers) offer.IsSelected = false;
        Notice = "";
        _progress = null;
        Sources = [.. FixMyPcAnalyzer.SourcesOf(request).Select(kind => new FixSourceRow(kind, FixMyPcText.Name(kind, Culture)))];
        IsCancelling = false;
        IsAnalyzing = true;
        RenderProgress();
        var hadSystem = HasSystem;
        try
        {
            var fresh = await engine.AnalyzeAsync(request, new Progress<FixProgress>(value =>
            {
                // A report may arrive after the end, or out of order.
                if (!IsAnalyzing || value.FinishedSources < (_progress?.FinishedSources ?? 0)) return;
                _progress = value;
                RenderProgress();
            }));
            var entry = new FixHistoryEntry(Guid.NewGuid(), FixReport.From(fresh));
            // The hardware alone enters the history by itself, and the session goes on with what was already known about the system.
            _session = request.HardwareOnly && hadSystem ? new(Guid.NewGuid(), FixReport.From(engine.Current!) with { Steps = _session?.Report.Steps ?? [] }) : entry;
            await SaveAsync(entry);
            if (fresh.Outcome == FixOutcome.Cancelled) _activity.MarkIncomplete();
        }
        finally
        {
            RenderAnalysis();
            IsAnalyzing = false;
        }
    }

    private bool CanCancelAnalysis => IsAnalyzing && !IsCancelling;

    [RelayCommand(CanExecute = nameof(CanCancelAnalysis))]
    private void CancelAnalysis()
    {
        IsCancelling = true;
        _activity.RequestCancel();
        _engine?.Cancel();
        RenderProgress();
    }

    private void RenderProgress()
    {
        foreach (var row in Sources)
        {
            var done = _progress?.Finished.FirstOrDefault(source => source.Kind == row.Kind);
            row.State = Say(done is null ? "Source.Reading" : done.State == ReadingState.Available ? "Source.Done" : "Source.Missing");
            row.Symbol = done is null ? "running" : done.State == ReadingState.Available ? "success" : "unavailable";
        }
        // The hardware has sources of its own, so each of them counts as one. Without its first report the total is not known.
        var parts = _progress?.Hardware;
        var total = Sources.Count - 1 + (parts?.TotalSources ?? 0);
        var finished = Sources.Count(row => row.Symbol != "running" && row.Kind != FixSourceKind.Hardware) + (parts?.FinishedSources ?? 0);
        IsProgressUnknown = parts is null;
        ProgressValue = parts is null || total <= 0 ? 0 : 100d * finished / total;
        ProgressText = parts is null ? "" : Say("Progress.Count", finished, total);
        var reading = Sources.Where(row => row.Symbol == "running").Select(row => row.Name).ToArray();
        StageText = IsCancelling ? Say("Progress.Cancelling") : reading.Length == 0 ? Say("Progress.Concluding") : Say("Progress.Reading", string.Join(", ", reading.Take(3)) + (reading.Length > 3 ? "…" : ""));
        SensorText = parts is { Observed: > 0 and < 1 } ? Say("Progress.Sensors", parts.Observed) : "";
    }

    private void RenderAnalysis()
    {
        var culture = Culture;
        var chosen = _offers.Where(offer => offer.IsSelected).Select(offer => offer.Selection).ToHashSet();
        foreach (var offer in _offers) offer.PropertyChanged -= OnOfferChanged;
        if (Current is not { } analysis)
        {
            (_offers, Counts, TopCards, Parts, Groups) = ([], [], [], [], []);
            (SystemDateText, MixedDatesText) = ("", "");
            Areas = [];
        }
        else
        {
            var report = FixReport.From(analysis);
            var summary = FixSummary.Of(report);
            var overall = summary.Overall(report);
            OverallText = Say("Overall." + overall);
            OverallNote = overall == "Unknown" ? "" : Say(analysis.Outcome == FixOutcome.Completed ? "Overall.Note" : analysis.Outcome == FixOutcome.Partial ? "Overall.PartialNote" : "Overall.CancelledNote");
            OverallBadge = new(Say("Badge." + overall), summary.Tone(report));
            AnalysisInfo = string.Join(" · ", FixMyPcText.Kind(report, culture), analysis.FinishedAt.ToLocalTime().ToString("g", culture), FixMyPcText.Time(TimeSpan.FromSeconds(report.Seconds), culture),
                FixMyPcText.Name(analysis.Outcome, culture));
            var systemAt = analysis.FinishedAt.ToLocalTime().ToString("g", culture);
            MixedDatesText = HasSystem && analysis.Facts.HardwareReadAt is { } later ? Say("Dates.Mixed", systemAt, later.ToLocalTime().ToString("g", culture)) : "";
            SystemDateText = MixedDatesText.Length > 0 ? MixedDatesText : Say("Dates.System", systemAt);
            if (MixedDatesText.Length > 0) AnalysisInfo += Environment.NewLine + MixedDatesText;
            FixCountRow Count(string key, int value, string tone, string symbol) => new(Say("Count." + key), Say($"Count.{key}.About"), value, value == 0 ? "" : tone, symbol);
            Counts = [Count("Confirmed", summary.Confirmed, "Danger", "failure"), Count("Attention", summary.Attention, "Warning", "attention"), Count("Improvements", summary.Improvements, "Info", "sliders"),
                Count("Normal", summary.Normal, "Success", "success"), Count("Unavailable", summary.Unavailable, "", "unavailable")];

            var names = FixDocument.Names(report.Components);
            var cards = analysis.Recommendations.Select(item => new FixCard(analysis, item, names, culture)).ToArray();
            var checks = analysis.Checks.Select(offer => new FixOfferRow(analysis, offer, culture)).ToArray();
            TopCards = [.. cards.Where(card => card.Item.Answer.Level != FixLevel.Unavailable).Take(3)];
            // What asks for attention comes first; the healthy parts keep their usual order.
            Parts = analysis.Facts.Hardware is { } session ? [.. Enum.GetValues<DiagnosticCategory>().Select(category => Part(session, category, names)).OrderByDescending(part => part.Rank > 2 ? part.Rank : 0)] : [];
            HardwareInfo = analysis.Facts.Hardware is { } read ? $"{DiagnosisText.Name(read.Profile, culture)} · {read.FinishedAt.ToLocalTime().ToString("g", culture)} · {DiagnosisText.Name(read.Outcome, culture)}" : "";
            Areas = HasSystem ? [.. AreasOf(analysis, cards).OrderBy(area => area.First is { } first ? Array.IndexOf(cards, first) : area.Missing is null ? cards.Length + 1 : cards.Length)] : [];
            FixGroup Group(string key, IReadOnlyList<FixOfferRow> tools, Func<FixRecommendation, bool> belongs) => new(Say("Group." + key), Say($"Group.{key}.Guide"), [.. cards.Where(card => belongs(card.Item))], tools,
                tools.Count == 0 ? [] : [.. analysis.HeldChecks.Select(held => FixHeldRow.From(held, culture))]);
            static bool Checks(FixRecommendation item) => item.Answer.Level == FixLevel.Indication || item.Answer.Level == FixLevel.Prevention && item.Offers.Concat(item.Held.Select(held => held.Offer)).Any(offer => FixActions.Find(offer.ActionId)?.Service == FixService.Maintenance);
            Groups = [.. new[]
            {
                Group("Confirmed", [], item => item.Answer.Level == FixLevel.ConfirmedProblem),
                Group("Checks", [], Checks),
                Group("Improvements", [], item => item.Answer.Level is FixLevel.Opportunity or FixLevel.Prevention or FixLevel.Optional && !Checks(item)),
                Group("Guidance", HasSystem ? checks : [], item => item.Answer.Level == FixLevel.Unavailable),
            }.Where(group => group.Cards.Count > 0 || group.HasChecks)];
            _offers = [.. Groups.SelectMany(group => group.Cards.SelectMany(card => card.Offers).Concat(group.Checks))];
            foreach (var offer in _offers)
            {
                offer.IsSelected = chosen.Contains(offer.Selection);
                offer.PropertyChanged += OnOfferChanged;
            }
        }
        OnPropertyChanged(nameof(ShowWelcome));
        OnPropertyChanged(nameof(ShowSummary));
        OnPropertyChanged(nameof(ShowNoSystem));
        OnPropertyChanged(nameof(ShowNoRecommendations));
        RenderSelection();
    }

    private static FixPartRow Part(DiagnosticSession session, DiagnosticCategory category, IReadOnlyDictionary<string, string> names)
    {
        var culture = Culture;
        var parts = session.Inventory.Where(part => part.Category == category).ToArray();
        var told = session.Alerts.Where(alert => alert.Category == category)
            .Select(alert => (Rule: alert.Id, Target: alert.ComponentId, Name: alert.Component, alert.Verdict, Evidence: (IReadOnlyList<DiagnosticEvidence>)[.. alert.Because.SelectMany(part => part.Evidence)]))
            .Concat(session.Results.Where(result => result.Category == category && result.AlertId is null && result.State != DiagnosticState.NotApplicable)
                .Select(result => (Rule: result.RuleId, Target: result.ComponentId, Name: result.Component, result.Verdict, result.Evidence)))
            .OrderByDescending(item => Weight(item.Verdict.State)).ToArray();
        // To know the name of a part is not to know that it works.
        var tested = told.Where(item => !item.Rule.EndsWith(".identity", StringComparison.Ordinal)).ToArray();
        var found = tested.Count(item => Weight(item.Verdict.State) > 2);
        var unread = tested.Count(item => item.Verdict.State is DiagnosticState.Unavailable or DiagnosticState.Inconclusive);
        var worst = tested.Length > 0 ? tested[0].Verdict : null;
        var badge = worst is null ? new FixBadge(Say(parts.Length > 0 ? "Part.Identified" : "Part.NotIdentified"), "") : new(DiagnosisText.Name(worst.State, culture), FixMyPcText.Tone(worst.State, worst.Severity));
        var summary = worst is null ? Say(parts.Length > 0 ? "Part.OnlyIdentity" : "Part.NoIdentity")
            : string.Join(" ", new[] { found > 0 ? Say(found == 1 ? "Part.FoundOne" : "Part.Found", found) : worst.State == DiagnosticState.Normal ? Say("Part.Fine") : "", unread > 0 ? Say(unread == 1 ? "Part.UnreadOne" : "Part.Unread", unread) : "" }.Where(text => text.Length > 0));
        var rank = worst is null ? 0 : Weight(worst.State);
        var row = new FixPartRow(category, DiagnosisText.Name(category, culture), [.. parts.Select(part => names.GetValueOrDefault(part.Id) ?? part.Name)], badge, summary,
            parts.Length == 1 ? FixOfferRow.Facts(parts[0].Details, culture)
                : [.. parts.Select(part => new FixFact(names.GetValueOrDefault(part.Id) ?? part.Name, string.Join(" · ", part.Details.Select(value => FixMyPcText.Value(value, culture)))))],
            [.. told.Select(item => new FixFindingRow(names.GetValueOrDefault(item.Target) is { } name && parts.Length > 1 ? $"{DiagnosisText.Title(item.Rule, culture)} · {name}" : DiagnosisText.Title(item.Rule, culture),
                new(DiagnosisText.Name(item.Verdict.State, culture), FixMyPcText.Tone(item.Verdict.State, item.Verdict.Severity)), DiagnosisText.Finding(item.Rule, item.Verdict, culture),
                DiagnosisText.Advice(item.Rule, item.Verdict, culture), DiagnosisText.Limits(item.Rule, culture), item.Verdict.Physical ? LocalizationService.Current["Diagnosis.Physical"] : null,
                [.. item.Verdict.Severity == DiagnosticSeverity.None ? [] : new[] { new FixFact(Say("Report.Severity"), DiagnosisText.Name(item.Verdict.Severity, culture)) },
                 .. item.Verdict.Confidence == DiagnosticConfidence.None ? [] : new[] { new FixFact(Say("Report.Confidence"), DiagnosisText.Name(item.Verdict.Confidence, culture)) },
                 .. FixOfferRow.Facts(item.Evidence, culture)]))], rank);
        return rank > 2 ? row with { Findings = [row.Findings[0] with { Above = true }, .. row.Findings.Skip(1)] } : row;

        static int Weight(DiagnosticState state) => state switch
        {
            DiagnosticState.Confirmed => 5, DiagnosticState.Indication => 4, DiagnosticState.Attention => 3, DiagnosticState.Normal => 2, DiagnosticState.Inconclusive => 1, _ => 0,
        };
    }

    private static IReadOnlyList<FixAreaRow> AreasOf(FixAnalysis analysis, IReadOnlyList<FixCard> cards)
    {
        var culture = Culture;
        return
        [
            Area("Maintenance", "Art.maintenance", FixPage.Maintenance, id => id.StartsWith("windows.", StringComparison.Ordinal) || id is "settings.restore" or "system.shutdown", FixSourceKind.RestorePoint),
            Area("Cleanup", "Art.cleanup", FixPage.Cleanup, id => Is(id, "cleanup", "programs"), FixSourceKind.Cleanup, FixSourceKind.Programs),
            Area("Updates", "Art.updates", FixPage.Updates, id => Is(id, "updates"), FixSourceKind.UpdateHistory, FixSourceKind.Updates),
            Area("Startup", "Art.startup", FixPage.Startup, id => Is(id, "startup"), FixSourceKind.Startup),
            Area("Performance", "Art.performance_settings", FixPage.ProcessMonitor, id => Is(id, "process") || id is "cpu.load" or "gpu.memory" or "ram.pressure", FixSourceKind.Hardware, FixSourceKind.Processes),
            Area("Network", "Art.network", FixPage.Network, id => Is(id, "network"), FixSourceKind.Network, FixSourceKind.Connectivity),
            Area("Security", "Art.privacy_security", FixPage.Security, id => Is(id, "security", "privacy") || id == "settings.extensions", FixSourceKind.Protections, FixSourceKind.Privacy, FixSourceKind.FileExtensions),
            Area("Storage", "Art.part.Storage", FixPage.DiskHealth, id => Is(id, "disk", "volume") || id == "alert.disk-failing", FixSourceKind.Hardware),
        ];

        static bool Is(string id, params string[] parts) => parts.Contains(id[..id.IndexOf('.')]);

        FixAreaRow Area(string key, string art, FixPage page, Func<string, bool> belongs, params FixSourceKind[] sources)
        {
            var found = cards.Where(card => belongs(card.Item.RuleId)).ToArray();
            var unread = sources.Where(kind => !analysis.Facts.Read(kind)).ToArray();
            // Cards come ordered by importance, so the first one speaks for the area.
            var badge = found.Length > 0 ? found[0].Badge : unread.Length < sources.Length ? new(Say("Area.Nothing"), unread.Length == 0 ? "Success" : "") : new FixBadge(Say("Area.NotRead"), "");
            string?[] missing =
            [
                unread.Length == 0 ? null : Say("Area.Missing", string.Join(", ", unread.Select(kind => FixMyPcText.Name(kind, culture)))),
                page == FixPage.Cleanup && analysis.Facts.CleanupIncomplete ? Say("Note.Incomplete") : null,
                page == FixPage.Updates && analysis.Facts.Updates is { Reused: true } updates ? FixMyPcText.UpdatesNote(updates.At, culture) : null,
            ];
            return new(Say("Area." + key), Say($"Area.{key}.About"), art, badge, missing.OfType<string>().ToArray() is { Length: > 0 } notes ? string.Join(Environment.NewLine, notes) : null,
                found, page, Say("Open", FixMyPcText.Name(page, culture)));
        }
    }

    [RelayCommand] private void Open(FixPage? page) { if (page is { } target) OpenPage(target); }
    [RelayCommand] private void ShowRecommendations() => SelectedTab = (int)FixTab.Recommendations;
    [RelayCommand] private void ShowOverview() => SelectedTab = (int)FixTab.Overview;

    // ---------- Plan ----------

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowList), nameof(ShowReview), nameof(ShowRun), nameof(ShowResults), nameof(ShowRunBanner))] private FixStage _stage;
    [ObservableProperty] private IReadOnlyList<FixStepRow> _steps = [];
    [ObservableProperty] private IReadOnlyList<string> _planWarnings = [];
    [ObservableProperty] private string _planText = "";
    [ObservableProperty] private string _selectionText = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ReviewCommand))] private bool _hasSelection;

    public bool ShowList => Stage == FixStage.List;
    public bool ShowReview => Stage == FixStage.Review;
    public bool ShowRun => Stage == FixStage.Run;
    public bool ShowResults => Stage == FixStage.Results;
    /// <summary>What is in progress follows the person to the other tabs.</summary>
    public bool ShowRunBanner => IsRunning && Stage == FixStage.Run && SelectedTab != (int)FixTab.Recommendations;
    public bool ShowAnalysisBanner => IsAnalyzing && SelectedTab != (int)FixTab.Overview;

    private void OnOfferChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The plan is of what was chosen when it was made.
        if (Stage == FixStage.Review) ClearPlan();
        RenderSelection();
    }

    private void RenderSelection()
    {
        var count = _offers.Count(offer => offer.IsSelected);
        HasSelection = count > 0;
        SelectionText = Say(count switch { 0 => "Selection.None", 1 => "Selection.One", _ => "Selection.Many" }, count);
    }

    private void ClearPlan()
    {
        _plan = null;
        _run = null;
        Steps = [];
        Results = [];
        Stage = FixStage.List;
    }

    private bool CanReview => IsIdle && HasSelection;

    /// <summary>Makes the plan that the person reads. Nothing runs here.</summary>
    [RelayCommand(CanExecute = nameof(CanReview))]
    private void Review()
    {
        var plan = _plan = Engine.CreatePlan(_offers.Where(offer => offer.IsSelected).Select(offer => offer.Selection));
        Steps = [.. plan.Steps.Select((_, index) => new FixStepRow(plan, index, Culture))];
        RenderPlan();
        Stage = FixStage.Review;
        SelectedTab = (int)FixTab.Recommendations;
    }

    private void RenderPlan()
    {
        if (_plan is not { } plan) return;
        PlanText = Say(plan.Steps.Count == 1 ? "Plan.StepsOne" : "Plan.Steps", plan.Steps.Count) +
            (plan.Reclaimable > 0 ? " " + Say("Plan.Reclaimable", FixMyPcText.Value(new("Size", plan.Reclaimable, "B", "", default), Culture)) : "");
        PlanWarnings = [.. new[]
        {
            (plan.Steps.Any(step => step.Scope.Any(part => part.Key == FixMyPcRules.Incomplete)), "Note.Incomplete"), (plan.HasIrreversible, "Plan.Irreversible"), (plan.NeedsElevation, "Plan.Administrator"), (plan.MayRestart, "Plan.Restart"),
            (plan.Steps.Any(step => step.Action.Cancel is FixCancel.Never or FixCancel.Interrupting), "Plan.NoCancel"),
        }.Where(warning => warning.Item1).Select(warning => Say(warning.Item2))];
    }

    [RelayCommand] private void Back() { if (!IsRunning) ClearPlan(); }

    // ---------- Run ----------

    [ObservableProperty] private string _runTitle = "";
    [ObservableProperty] private string _runText = "";
    [ObservableProperty] private string _runCancelText = "";
    [ObservableProperty] private double _runValue;
    [ObservableProperty] private bool _isRunValueUnknown = true;
    [ObservableProperty] private bool _canStopNow;
    [ObservableProperty] private bool _canStopLater;
    [ObservableProperty] private bool _isStopping;
    [ObservableProperty] private IReadOnlyList<FixResultRow> _results = [];
    [ObservableProperty] private string _resultText = "";
    [ObservableProperty] private bool _needsRestart;

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task RunAsync()
    {
        if (_plan is not { } plan || Stage != FixStage.Review) return;
        // The yes is to this plan, the one on the screen. Whatever cannot be put back, or left in the middle, asks once more.
        if ((plan.HasIrreversible || plan.MayRestart) && !Confirm(Say("Plan.ConfirmTitle"), string.Join(Environment.NewLine + Environment.NewLine, [PlanText, .. PlanWarnings]), "FixMyPc.Page.Plan.Run")) return;
        if (!ReferenceEquals(plan, _plan)) return;
        var confirmation = plan.Confirm();
        (_step, _run, IsStopping, NeedsRestart) = (null, null, false, false);
        _undone.Clear();
        Notice = "";
        IsRunning = true;
        Stage = FixStage.Run;
        RenderStep();
        try
        {
            _run = await Engine.RunAsync(plan, confirmation, new Progress<FixRunProgress>(value =>
            {
                if (!IsRunning || _step is { } last && value.Index < last.Index) return;
                _step = value;
                RenderStep();
            }));
            if (_run.Results.Any(result => !result.Succeeded)) _activity.MarkIncomplete();
            await TellAsync(FixReport.StepsOf(_run.Results, _run.StartedAt), _run.After);
        }
        finally
        {
            RenderAnalysis();
            foreach (var offer in _offers) offer.IsSelected = false;
            RenderResults();
            Stage = _run is null ? FixStage.List : FixStage.Results;
            IsRunning = false;
        }
    }

    private void RenderStep()
    {
        if (_plan is not { } plan || Steps.Count == 0) return;
        for (var index = 0; index < Steps.Count; index++)
        {
            var done = _step is not null && (index < _step.Index || index == _step.Index && _step.Phase == FixStepPhase.Finished);
            var current = !done && index == (_step?.Index ?? 0);
            Steps[index].IsCurrent = current;
            Steps[index].Badge = done ? new(Say("Run.Done"), "Info") : current ? new(FixMyPcText.Name(_step?.Phase ?? FixStepPhase.Checking, Culture), "Running") : new(Say("Run.Pending"), "");
        }
        var at = _step?.Index ?? 0;
        var action = plan.Steps[at].Action;
        var pending = plan.Steps.Count - at - 1;
        RunTitle = Steps[at].Name;
        RunText = Say("Run.Step", at + 1, plan.Steps.Count) + " · " + FixMyPcText.Name(_step?.Phase ?? FixStepPhase.Checking, Culture);
        IsRunValueUnknown = _step?.Fraction is null;
        RunValue = 100 * (_step?.Fraction ?? 0);
        CanStopNow = !IsStopping && action.Cancel is (FixCancel.Anytime or FixCancel.Interrupting);
        CanStopLater = !IsStopping && pending > 0 && action.Cancel != FixCancel.Anytime;
        RunCancelText = IsStopping ? Say("Run.Stopping") : FixMyPcText.Name(action.Cancel, Culture);
    }

    /// <summary>Ends the step that can be ended. A repair is only left in the middle after the person reads what that means.</summary>
    [RelayCommand]
    private void StopNow()
    {
        if (!IsRunning || !CanStopNow || _plan is not { } plan) return;
        var action = plan.Steps[_step?.Index ?? 0].Action;
        var interrupts = action.Cancel == FixCancel.Interrupting;
        if (interrupts && !Confirm(Say("Run.InterruptTitle"), Say("Run.InterruptText", FixMyPcText.Name(action, Culture)), "FixMyPc.Page.Run.Interrupt")) return;
        // The answer took time: the step it was about may have ended, and the next one was not asked about.
        if (!IsRunning || plan.Steps[_step?.Index ?? 0].Action != action) return;
        Stop(interrupts);
    }

    /// <summary>Lets the step in progress finish and starts no other.</summary>
    [RelayCommand] private void StopLater() { if (IsRunning && CanStopLater) Stop(false); }

    private void Stop(bool interrupt)
    {
        IsStopping = true;
        _activity.RequestCancel();
        Engine.Cancel(interrupt);
        RenderStep();
    }

    private void RenderResults()
    {
        if (_run is not { } run) return;
        Results = [.. run.Results.Select(result => FixResultRow.From(result, _undone.Contains(result), Culture))];
        NeedsRestart = run.Results.Any(result => result.State == FixStepState.RestartRequired);
        ResultText = Say("Result.Count", run.Results.Count(result => result.Succeeded), run.Results.Count) + " " + FixMyPcText.Time(run.FinishedAt - run.StartedAt, Culture);
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task UndoAsync(FixResultRow? row)
    {
        if (row is not { CanUndo: true } || _run is not { } run) return;
        if (!Confirm(Say("Undo.Title"), Say("Undo.Text", row.Name), "Common.Undo")) return;
        Notice = "";
        IsRunning = true;
        try
        {
            var at = DateTimeOffset.Now;
            var undone = await Engine.UndoAsync(row.Result);
            if (undone.Succeeded) _undone.Add(row.Result);
            else Notice = Say("Undo.Failed", row.Name) + " " + (undone.Reason == FixReason.None ? "" : FixMyPcText.Name(undone.Reason, Culture));
            await TellAsync(FixReport.StepsOf([undone], at, undo: true), run.After);
        }
        finally
        {
            RenderResults();
            IsRunning = false;
        }
    }

    // ---------- History ----------

    [ObservableProperty] private IReadOnlyList<FixHistoryRow> _historyRows = [];
    [ObservableProperty] private FixHistoryRow? _selectedHistory;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasHistoryDocument))] private FixDocument? _historyDocument;
    [ObservableProperty] private IReadOnlyList<FixChoice> _kinds = [];
    [ObservableProperty] private IReadOnlyList<FixChoice> _periods = [];
    [ObservableProperty] private FixChoice? _selectedKind;
    [ObservableProperty] private FixChoice? _selectedPeriod;
    [ObservableProperty] private string _historyEmptyText = "";

    public bool HasHistoryDocument => HistoryDocument is not null;
    public bool HasHistory => _entries.Count > 0;
    partial void OnSelectedKindChanged(FixChoice? value) { if (value is not null) FilterHistory(); }
    partial void OnSelectedPeriodChanged(FixChoice? value) { if (value is not null) FilterHistory(); }
    partial void OnSelectedHistoryChanged(FixHistoryRow? value) => HistoryDocument = value is null ? null : FixDocument.Create(value.Entry.Report, Culture);

    private void RenderHistory()
    {
        var (kind, period) = (SelectedKind?.Value ?? "All", SelectedPeriod?.Value ?? "All");
        Kinds = [.. new[] { "All", "Quick", "Complete", "Hardware" }.Select(value => new FixChoice(value, Say("Filter.Kind." + value)))];
        Periods = [.. new[] { "All", "1", "7", "30" }.Select(value => new FixChoice(value, Say("Filter.Period." + value)))];
        SelectedKind = Kinds.First(choice => choice.Value == kind);
        SelectedPeriod = Periods.First(choice => choice.Value == period);
        FilterHistory();
    }

    private void FilterHistory()
    {
        var selected = SelectedHistory?.Entry.Id;
        // One day is today, not the last 24 hours.
        var since = int.TryParse(SelectedPeriod?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var days) ? DateTime.Today.AddDays(1 - days) : DateTime.MinValue;
        HistoryRows = [.. _entries.Where(entry => entry.Report.At.LocalDateTime >= since && SelectedKind?.Value switch
        {
            "Hardware" => entry.Report.HardwareOnly,
            "Quick" => entry.Report is { HardwareOnly: false, Profile: FixProfile.Quick },
            "Complete" => entry.Report is { HardwareOnly: false, Profile: FixProfile.Complete },
            _ => true,
        }).Select(entry => FixHistoryRow.From(entry, Culture))];
        SelectedHistory = HistoryRows.FirstOrDefault(row => row.Entry.Id == selected);
        LastResult = _entries.Count > 0 ? FixHistoryRow.From(_entries[0], Culture) : null;
        HistoryEmptyText = HistoryRows.Count > 0 ? "" : Say(HasHistory ? "History.NoMatch" : "History.Empty");
        OnPropertyChanged(nameof(HasHistory));
    }

    /// <summary>The newest saved result, for the card of the Dashboard. Null without one.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLastResult))] private FixHistoryRow? _lastResult;
    public bool HasLastResult => LastResult is not null;

    /// <summary>Reads what is saved, once. It never starts an analysis.</summary>
    internal Task ReadLastResultAsync() => _historyRead ? Task.CompletedTask : ReadHistoryAsync();

    internal async Task ReadHistoryAsync()
    {
        await StoreAsync(() => { });
    }

    private Task SaveAsync(FixHistoryEntry entry) => StoreAsync(() => _store.Save(entry));

    /// <summary>Adds steps to the session, with what they found, and saves it.</summary>
    private Task TellAsync(IReadOnlyList<FixReportStep> steps, FixAnalysis after)
    {
        var report = (_session ??= new(Guid.NewGuid(), FixReport.From(after))).Report;
        var found = FixReport.From(after).Items.Where(item => report.Items.All(known => (known.Rule, known.Answer, known.Target) != (item.Rule, item.Answer, item.Target)));
        _session = _session with { Report = report with { Items = [.. report.Items, .. found], Steps = [.. report.Steps, .. steps] } };
        return SaveAsync(_session);
    }

    /// <summary>Changes the file away from the interface and reads it again. The analysis on the screen never depends on it.</summary>
    private async Task StoreAsync(Action change)
    {
        try
        {
            _entries = await Task.Run(() => { change(); return _store.Load(); });
            _historyRead = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("fixmypc.history", error, "history not changed");
            Notice = Say("History.Failed");
        }
        FilterHistory();
    }

    [RelayCommand] private void ShowHistory(FixHistoryRow? row) => SelectedHistory = row;
    [RelayCommand] private void CloseHistory() => SelectedHistory = null;

    [RelayCommand]
    private async Task DeleteHistoryAsync(FixHistoryRow? row)
    {
        if (row is null || !Confirm(Say("History.DeleteTitle"), Say("History.DeleteText", row.When, row.Kind), "FixMyPc.Page.History.Delete")) return;
        await StoreAsync(() => _store.Delete(row.Entry.Id));
    }

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        if (!HasHistory || !Confirm(Say("History.ClearTitle"), Say("History.ClearText", _entries.Count), "FixMyPc.Page.History.Clear")) return;
        await StoreAsync(_store.Clear);
    }

    // ---------- Report ----------

    [RelayCommand] private Task ExportAsync() => _session is { } session ? ExportAsync(session.Report) : Task.CompletedTask;
    [RelayCommand] private Task ExportHistoryAsync(FixHistoryRow? row) => row is null ? Task.CompletedTask : ExportAsync(row.Entry.Report);

    private async Task ExportAsync(FixReport report)
    {
        var culture = Culture;
        if (PickReportFile($"WinCore - {FixMyPcText.Title(culture)} - {report.At.ToLocalTime().ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture)}.html") is not { } path) return;
        try
        {
            var logo = Logo();
            await Task.Run(() => FixDocument.Create(report, culture).Export(path, culture, logo));
            Notice = Say("Export.Done", Path.GetFileName(path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            DiagnosticTrace.Operation("fixmypc.export", error, "report not written");
            Notice = Say("Export.Failed");
        }
    }

    private static byte[]? Logo()
    {
        if (Application.GetResourceStream(new Uri("pack://application:,,,/WinCoreManager;component/Assets/Icons/fixmypc.png")) is not { } resource) return null;
        using var image = resource.Stream;
        using var copy = new MemoryStream();
        image.CopyTo(copy);
        return copy.ToArray();
    }
}
