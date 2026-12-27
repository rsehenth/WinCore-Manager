using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using WinCoreManager.Services.HardwareDiagnosis;

namespace WinCoreManager.Services.FixMyPc;

internal sealed record FixSelection(string ActionId, string Target);

/// <param name="After">Positions of the steps of this plan that must succeed before this one.</param>
internal sealed record FixPlanStep(FixAction Action, [property: JsonIgnore] string Target, [property: JsonIgnore] string? Name, IReadOnlyList<DiagnosticEvidence> Scope, IReadOnlyList<int> After)
{
    internal bool NeedsElevation { get; init; }
}

/// <summary>What the person reviews. Creating a plan runs nothing.</summary>
internal sealed record FixPlan(Guid Id, Guid AnalysisId, IReadOnlyList<FixPlanStep> Steps)
{
    internal bool NeedsElevation => Steps.Any(step => step.NeedsElevation);
    internal bool MayRestart => Steps.Any(step => step.Action.MayRestart);
    internal bool HasIrreversible => Steps.Any(step => step.Action.Undo == FixUndo.Impossible);
    /// <summary>Space the plan may free, when it has a cleanup.</summary>
    internal ulong Reclaimable => Steps.Where(step => step.Action.Id == FixActions.CleanFiles).SelectMany(step => step.Scope)
        .Where(part => part.Key == "Size").Aggregate(0UL, (sum, part) => sum + (ulong)part.Value);

    /// <summary>Everything the person saw, in one value: the plan, the order, each action, each target and its scope.</summary>
    internal string Fingerprint()
    {
        var text = new StringBuilder($"{Id:N}|{AnalysisId:N}");
        foreach (var step in Steps)
        {
            Part(step.Action.Id); Part(step.Target); Part(string.Join(',', step.After)); Part(step.NeedsElevation ? "1" : "0");
            foreach (var part in step.Scope) { Part(part.Key); Part(Convert.ToString(part.Value, CultureInfo.InvariantCulture) ?? ""); Part(part.Unit); }
            text.Append('\n');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));

        // The length keeps two different lists of parts from giving the same text.
        void Part(string value) => text.Append('|').Append(value.Length).Append(':').Append(value);
    }

    /// <summary>The yes of the person to this exact plan. Any change to the plan makes it worthless.</summary>
    internal FixConfirmation Confirm() => new(Id, Fingerprint());

    /// <summary>Only what the analysis offered can enter a plan, so no text read from the computer ever becomes a command.</summary>
    /// <exception cref="ArgumentException">Something that this analysis did not offer was selected.</exception>
    internal static FixPlan Create(FixAnalysis analysis, IEnumerable<FixSelection> selections)
    {
        var offers = analysis.Offers.ToArray();
        var chosen = selections.Distinct().Select(selection => (Action: FixActions.Find(selection.ActionId),
            Offer: offers.FirstOrDefault(offer => offer.ActionId == selection.ActionId && offer.Target == selection.Target))).ToArray();
        if (chosen.Length == 0 || chosen.Any(item => item.Action is null || item.Offer is null))
            throw new ArgumentException("The selection is not part of what this analysis offered.", nameof(selections));

        var ordered = FixActions.All.SelectMany(action => chosen.Where(item => item.Action == action).OrderBy(item => item.Offer!.Target, StringComparer.Ordinal)).ToArray();
        return new(Guid.NewGuid(), analysis.Id, [.. ordered.Select((item, index) => new FixPlanStep(item.Action!, item.Offer!.Target, item.Offer.Name, item.Offer.Scope,
            [.. Enumerable.Range(0, index).Where(earlier => item.Action!.After.Contains(ordered[earlier].Action!.Id))])
            { NeedsElevation = Elevation(analysis, item.Action!, item.Offer.Target) })]);
    }

    internal static bool Elevation(FixAnalysis analysis, FixAction action, string target) => action.Definition?.RequiresElevation == true ||
        action.Id == FixActions.DisableStartup && analysis.Facts.Startup.Any(entry => "startup/" + entry.Id == target && entry.RequiresElevation);
}

internal sealed record FixConfirmation(Guid PlanId, string Fingerprint);
