using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Localization;
using WinCoreManager.Services.FixMyPc;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.HardwareDiagnosis;

namespace WinCoreManager.ViewModels;

// What the page of FixMyPC shows. Every row is made of the report or of the recommendations, already in words; none of them holds the facts.

internal sealed record FixBadge(string Text, string Tone);

internal sealed record FixCountRow(string Title, string Caption, int Value, string Tone, string Symbol)
{
    public string AccessibleName => $"{Title}: {Value}. {Caption}";
}

internal sealed partial class FixSourceRow(FixSourceKind kind, string name) : ObservableObject
{
    internal FixSourceKind Kind => kind;
    public string Name => name;
    [ObservableProperty] private string _state = "";
    [ObservableProperty] private string _symbol = "running";
    public string AccessibleName => $"{Name}: {State}";
    partial void OnStateChanged(string value) => OnPropertyChanged(nameof(AccessibleName));
}

/// <summary>One action that this analysis allows. It starts unselected and choosing it runs nothing.</summary>
internal sealed partial class FixOfferRow : ObservableObject
{
    [ObservableProperty] private bool _isSelected;

    internal FixOfferRow(FixAnalysis analysis, FixOffer offer, CultureInfo culture)
    {
        var action = FixActions.Find(offer.ActionId)!;
        Selection = new(offer.ActionId, offer.Target);
        Name = Named(FixMyPcText.Name(action, culture), offer.Name, culture);
        Changes = FixMyPcText.Changes(action, culture);
        Benefit = FixMyPcText.Benefit(action, culture);
        Risk = FixMyPcText.Risk(action, culture);
        var elevation = FixPlan.Elevation(analysis, action, offer.Target);
        Tags = [.. new[] { action.ReadsOnly ? "Kind.Check" : "Kind.Change", elevation ? "Tag.Administrator" : null, action.Undo == FixUndo.Impossible ? "Tag.NoUndo" : null, action.MayRestart ? "Tag.Restart" : null }
            .OfType<string>().Select(key => FixMyPcText.Page(key, culture))];
        // Care that changes the decision stays in sight; the rest is with the details of the action.
        var warns = action.Undo == FixUndo.Impossible || action.Risk == FixRisk.Moderate || action.MayRestart;
        var care = $"{FixMyPcText.Page("Trait.Care", culture)}: {Risk}";
        (Warning, Care) = warns ? (care, (string?)null) : (null, care);
        Traits = [.. TraitsOf(action, elevation, culture)];
        Scope = Facts(offer.Scope, culture);
        BenefitText = $"{FixMyPcText.Page("Trait.Benefit", culture)}: {Benefit}";
        DetailsName = $"{FixMyPcText.Page("ActionDetails", culture)}: {Name}";
    }

    internal FixSelection Selection { get; }
    public string Name { get; }
    public string Changes { get; }
    public string Benefit { get; }
    public string Risk { get; }
    public IReadOnlyList<string> Tags { get; }
    public string? Warning { get; }
    public string? Care { get; }
    public string BenefitText { get; }
    public IReadOnlyList<FixFact> Traits { get; }
    /// <summary>What exactly it touches, such as the folder and the size of a cleaning.</summary>
    public IReadOnlyList<FixFact> Scope { get; }
    public string DetailsName { get; }

    internal static string Named(string title, string? name, CultureInfo culture) => name is null ? title : $"{title} · {PresentationText.Translate(name, culture)}";
    internal static IReadOnlyList<FixFact> Facts(IEnumerable<DiagnosticEvidence> evidence, CultureInfo culture) =>
        [.. evidence.Select(value => new FixFact(FixMyPcText.Label(value, culture), FixMyPcText.Value(value, culture)))];
    internal static IEnumerable<FixFact> TraitsOf(FixAction action, bool elevation, CultureInfo culture) =>
    [
        new(FixMyPcText.Page("Trait.Risk", culture), FixMyPcText.Name(action.Risk, culture)),
        new(FixMyPcText.Page("Trait.Administrator", culture), FixMyPcText.Page(elevation ? "Trait.Needed" : "Trait.NotNeeded", culture)),
        new(FixMyPcText.Page("Trait.Undo", culture), FixMyPcText.Name(action.Undo, culture)),
        new(FixMyPcText.Page("Trait.Cancel", culture), FixMyPcText.Name(action.Cancel, culture)),
    ];
}

/// <summary>An action that cannot run now, and the reason.</summary>
internal sealed record FixHeldRow(string Name, string Reason)
{
    internal static FixHeldRow From(FixHeld held, CultureInfo culture) =>
        new(FixOfferRow.Named(FixMyPcText.Name(FixActions.Find(held.Offer.ActionId)!, culture), held.Offer.Name, culture), FixMyPcText.Name(held.Reason, culture));
}

internal sealed class FixCard
{
    internal FixCard(FixAnalysis analysis, FixRecommendation item, IReadOnlyDictionary<string, string> names, CultureInfo culture)
    {
        Item = item;
        Title = FixMyPcText.Title(item, culture);
        Name = names.GetValueOrDefault(item.Target) ?? (item.Name is null ? null : PresentationText.Translate(item.Name, culture));
        Badge = new(FixMyPcText.Name(item.Answer.Level, culture), FixMyPcText.Tone(item.Answer.Level, item.Answer.Severity));
        Art = ArtOf(item);
        Finding = FixMyPcText.Finding(item, culture);
        Advice = FixMyPcText.Advice(item, culture);
        Note = FixMyPcText.Note(item, analysis.Facts.Updates is { Reused: true } updates ? updates.At : null, culture);
        Limits = FixMyPcText.Limits(item, culture);
        Physical = item.Hardware?.Physical == true ? LocalizationService.Resources.GetString("Diagnosis.Physical", culture) : null;
        Details =
        [
            .. item.Answer.Severity == DiagnosticSeverity.None ? [] : new[] { new FixFact(FixMyPcText.Page("Report.Severity", culture), DiagnosisText.Name(item.Answer.Severity, culture)) },
            .. item.Answer.Confidence == DiagnosticConfidence.None ? [] : new[] { new FixFact(FixMyPcText.Page("Report.Confidence", culture), DiagnosisText.Name(item.Answer.Confidence, culture)) },
            .. FixOfferRow.Facts(item.Evidence, culture),
        ];
        Offers = [.. item.Offers.Select(offer => new FixOfferRow(analysis, offer, culture))];
        Held = [.. item.Held.Select(held => FixHeldRow.From(held, culture))];
        // Without an action of its own, or when it is serious, the advice is the next step and is not folded away.
        var next = Offers.Count == 0 || Badge.Tone == "Danger";
        (KeyAdvice, MoreAdvice) = next ? (Advice, (string?)null) : (null, Advice);
        Page = item.Answer.Page;
        PageText = Page is { } page ? FixMyPcText.Page("Open", culture, FixMyPcText.Name(page, culture)) : null;
    }

    internal FixRecommendation Item { get; }
    public string Title { get; }
    public string? Name { get; }
    public FixBadge Badge { get; }
    public string Art { get; }
    public string Finding { get; }
    public string? Advice { get; }
    public string? KeyAdvice { get; }
    public string? MoreAdvice { get; }
    public string? Note { get; }
    public string? Limits { get; }
    public string? Physical { get; }
    public IReadOnlyList<FixFact> Details { get; }
    public bool HasDetails => Details.Count > 0 || Limits is not null || MoreAdvice is not null;
    public IReadOnlyList<FixOfferRow> Offers { get; }
    public IReadOnlyList<FixHeldRow> Held { get; }
    public FixPage? Page { get; }
    public string? PageText { get; }
    public string DetailsName => $"{(Name is null ? Title : $"{Title}, {Name}")}: {FixMyPcText.Page("Details", LocalizationService.Current.Culture)}";
    public string AccessibleName => string.Join(". ", new[] { Name is null ? Title : $"{Title}, {Name}", Badge.Text, Finding, Note }.OfType<string>());

    private static string ArtOf(FixRecommendation item) => item.RuleId.Split('.')[0] switch
    {
        "windows" => "Art.maintenance",
        "cleanup" => "Art.cleanup",
        "updates" => "Art.updates",
        "startup" => "Art.startup",
        "network" => "Art.network",
        "security" or "privacy" => "Art.privacy_security",
        "process" => "Art.performance_settings",
        "programs" => "Art.uninstaller",
        "settings" => item.RuleId == "settings.restore" ? "Art.system_restore" : "Art.folder_options",
        "sources" => "Art.fixmypc",
        _ => item.Area == FixArea.Storage ? "Art.part.Storage" : "Art.part." + (DiagnosticRules.All.FirstOrDefault(rule => rule.Id == item.RuleId)?.Category
            ?? DiagnosticRules.Correlations.FirstOrDefault(rule => rule.Id == item.RuleId)?.Category ?? DiagnosticCategory.Stability),
    };
}

internal sealed record FixClusterItem(FixCard Card, string? Name);

/// <summary>Recommendations that say the same about different targets are read once. Each target keeps its own choice and details.</summary>
internal sealed class FixCluster
{
    private FixCluster(IReadOnlyList<FixCard> cards)
    {
        Head = cards[0];
        Items = [.. cards.Select(card => new FixClusterItem(card, cards.Count > 1 && card.Offers.Count + card.Held.Count == 0 ? card.Name : null))];
    }

    internal static IReadOnlyList<FixCluster> Of(IEnumerable<FixCard> cards) =>
        [.. cards.GroupBy(card => (card.Title, card.Badge, card.Finding, card.KeyAdvice, card.Note, card.Physical, card.Page,
            // Without a name or an action there is nothing to tell two of them apart, so they are not put together.
            Alone: card.Name is null && card.Offers.Count + card.Held.Count == 0 ? card : null)).Select(group => new FixCluster([.. group]))];

    public FixCard Head { get; }
    public IReadOnlyList<FixClusterItem> Items { get; }
    public string? Name => Items.Count == 1 ? Head.Name : null;
    public string? CountText => Items.Count == 1 ? null : FixMyPcText.Page("Cluster.Count", LocalizationService.Current.Culture, Items.Count);
    public string AccessibleName => Items.Count == 1 ? Head.AccessibleName : string.Join(". ", new[] { Head.Title, CountText, Head.Badge.Text, Head.Finding, Head.Note }.OfType<string>());
}

/// <param name="Checks">Tools that nobody needs to run. They are not recommendations.</param>
/// <param name="Held">The ones of them that cannot run now.</param>
internal sealed record FixGroup(string Title, string Guide, IReadOnlyList<FixCard> Cards, IReadOnlyList<FixOfferRow> Checks, IReadOnlyList<FixHeldRow> Held)
{
    public bool HasChecks => Checks.Count + Held.Count > 0;
    public IReadOnlyList<FixCluster> Clusters { get; } = FixCluster.Of(Cards);
}

/// <param name="Missing">What this analysis did not read about the area, or did not read to the end.</param>
internal sealed record FixAreaRow(string Title, string About, string Art, FixBadge Badge, string? Missing, IReadOnlyList<FixCard> Cards, FixPage Page, string PageText)
{
    public string AccessibleName => $"{Title}. {Badge.Text}";
    public string RecommendationsName => $"{Title}: {FixMyPcText.Page("ShowRecommendations", LocalizationService.Current.Culture)}";
    public bool HasCards => Cards.Count > 0;
    // The cards come ordered by importance: the first one is read, the others are named and open on request.
    public FixCard? First => Cards.Count > 0 ? Cards[0] : null;
    public IReadOnlyList<FixCard> Rest => [.. Cards.Skip(1)];
    public string? MoreText => Cards.Count < 2 ? null : FixMyPcText.Page("Area.More", LocalizationService.Current.Culture, Cards.Count - 1, string.Join(", ", Cards.Skip(1).Select(card => card.Title).Distinct()));
}

/// <param name="Above">Its words are already in the summary of the part, so the details keep only the evidence.</param>
internal sealed record FixFindingRow(string Title, FixBadge Badge, string Finding, string? Advice, string? Limits, string? Physical, IReadOnlyList<FixFact> Facts, bool Above = false)
{
    public bool HasEvidence => Facts.Count > 0 || Limits is not null;
}

/// <param name="Rank">How much the worst result of the part asks for attention. Above 2 it is shown with the summary.</param>
internal sealed record FixPartRow(DiagnosticCategory Category, string Title, IReadOnlyList<string> Names, FixBadge Badge, string Summary, IReadOnlyList<FixFact> Facts, IReadOnlyList<FixFindingRow> Findings, int Rank)
{
    public FixFindingRow? Highlight => Rank > 2 ? Findings[0] : null;
    public string Art => "Art.part." + Category;
    public string AccessibleName => $"{Title}. {string.Join(", ", Names)}. {Badge.Text}. {Summary}";
    public string DetailsName => $"{Title}: {FixMyPcText.Page("Details", LocalizationService.Current.Culture)}";
}

/// <summary>A step of the plan, first to be reviewed and then to be followed.</summary>
internal sealed partial class FixStepRow : ObservableObject
{
    [ObservableProperty] private FixBadge _badge;
    [ObservableProperty] private bool _isCurrent;

    internal FixStepRow(FixPlan plan, int index, CultureInfo culture)
    {
        Step = plan.Steps[index];
        var action = Step.Action;
        Order = index + 1;
        Name = FixOfferRow.Named(FixMyPcText.Name(action, culture), Step.Name, culture);
        Changes = FixMyPcText.Changes(action, culture);
        Risk = FixMyPcText.Risk(action, culture);
        IsIrreversible = action.Undo == FixUndo.Impossible;
        Depends = Step.After.Count == 0 ? null : FixMyPcText.Page("Plan.After", culture, string.Join(", ", Step.After.Select(before => before + 1)));
        Traits =
        [
            .. FixOfferRow.TraitsOf(action, Step.NeedsElevation, culture),
            .. action.MayRestart ? new[] { new FixFact(FixMyPcText.Page("Trait.Restart", culture), FixMyPcText.Page("Trait.May", culture)) } : [],
            new(FixMyPcText.Page("Trait.Check", culture), FixMyPcText.Name(action.Verification, culture)), .. FixOfferRow.Facts(Step.Scope, culture),
        ];
        _badge = new(FixMyPcText.Page("Run.Pending", culture), "");
    }

    internal FixPlanStep Step { get; }
    public int Order { get; }
    public string Name { get; }
    public string Changes { get; }
    public string Risk { get; }
    public bool IsIrreversible { get; }
    public string? Depends { get; }
    public IReadOnlyList<FixFact> Traits { get; }
    public string AccessibleName => $"{Order}. {Name}. {Badge.Text}";
    partial void OnBadgeChanged(FixBadge value) => OnPropertyChanged(nameof(AccessibleName));
}

/// <param name="Detail">What the service said. It may name files, so it stays on the screen.</param>
internal sealed record FixResultRow(FixStepResult Result, string Name, FixBadge Badge, string? Reason, string? Detail, string? Next, IReadOnlyList<FixFact> Facts, bool CanUndo)
{
    public string AccessibleName => $"{Name}. {Badge.Text}";

    internal static FixResultRow From(FixStepResult result, bool undone, CultureInfo culture)
    {
        string When(string key) => FixMyPcText.Page("Report." + key, culture);
        var action = result.Step.Action;
        return new(result, FixOfferRow.Named(FixMyPcText.Name(action, culture), result.Step.Name, culture),
            new(undone && result.Succeeded ? FixMyPcText.Page("Result.Undone", culture) : FixMyPcText.Name(result.State, culture), FixMyPcText.Tone(result.State)),
            result.Reason == FixReason.None ? null : FixMyPcText.Name(result.Reason, culture),
            result.Check is { } check ? MaintenanceSummaryDisplay.ResultText(check).Render(culture) : string.IsNullOrWhiteSpace(result.Detail) ? null : PresentationText.Translate(result.Detail, culture),
            FixMyPcText.Next(result.State, action, undone, culture),
            [.. FixOfferRow.Facts(result.Before, culture).Select(fact => fact with { Label = $"{fact.Label} ({When("Before")})" }),
             .. FixOfferRow.Facts(result.After, culture).Select(fact => fact with { Label = $"{fact.Label} ({When("After")})" }),
             new(When("Duration"), FixMyPcText.Time(result.Took, culture))], result.CanUndo && !undone);
    }
}

internal sealed record FixHistoryRow(FixHistoryEntry Entry, string When, string Kind, string Summary, FixBadge Badge)
{
    public string AccessibleName => $"{When}. {Kind}. {Badge.Text}. {Summary}";

    internal static FixHistoryRow From(FixHistoryEntry entry, CultureInfo culture)
    {
        var report = entry.Report;
        var summary = FixSummary.Of(report);
        var overall = summary.Overall(report);
        return new(entry, report.At.ToLocalTime().ToString("g", culture), FixMyPcText.Kind(report, culture),
            FixMyPcText.Page("History.Row", culture, summary.Confirmed, summary.Attention, summary.Improvements, report.Steps.Count, FixMyPcText.Time(TimeSpan.FromSeconds(report.Seconds), culture)),
            new(FixMyPcText.Page("Badge." + overall, culture), summary.Tone(report)));
    }
}

/// <summary>A choice of a filter. The value stays the same when the language changes.</summary>
internal sealed record FixChoice(string Value, string Text) { public override string ToString() => Text; }
