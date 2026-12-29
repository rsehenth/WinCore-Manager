using System.Net;
using System.Net.Sockets;
using WinCoreManager.Models;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.HardwareDiagnosis;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using static WinCoreManager.Services.FixMyPc.FixLevel;
using static WinCoreManager.Services.HardwareDiagnosis.DiagnosticConfidence;
using Severity = WinCoreManager.Services.HardwareDiagnosis.DiagnosticSeverity;

namespace WinCoreManager.Services.FixMyPc;

/// <param name="Personal">The name came from this computer, such as a program or a process.</param>
/// <param name="Offers">Targets for the actions of the answer. Without them the actions act on the computer.</param>
internal sealed record FixFinding(string Answer, string Target, string? Name, IReadOnlyList<DiagnosticEvidence> Evidence,
    bool Personal = false, IReadOnlyList<FixOffer>? Offers = null);

/// <summary>Requires: without this source the rule stays silent, and the missing source is told once by sources.coverage.</summary>
internal sealed record FixRule(string Id, FixArea Area, FixSourceKind? Requires, IReadOnlyList<FixAnswer> Answers, Func<FixFacts, IEnumerable<FixFinding>> Evaluate);

/// <summary>
/// The catalog of recommendations. Hardware conclusions come ready from the hardware diagnosis and only get a level, a page and actions
/// here. A rule returns nothing when there is nothing to recommend. The reasons of each limit are in docs/FIXMYPC-ENGINE.md.
/// </summary>
internal static class FixMyPcRules
{
    internal const string Computer = "computer";
    /// <summary>Evidence that the folder was not read to the end.</summary>
    internal const string Incomplete = "Incomplete";
    private const ulong MiB = 1UL << 20;
    internal const ulong CleanupWorthwhile = 100 * MiB, RecycleBinWorthwhile = 1024 * MiB;
    internal const int PrivacyWorthReview = 3, UpdateFailures = 2;
    private static readonly TimeSpan UpdateHistoryWindow = TimeSpan.FromDays(30);

    /// <summary>Only leftovers of Windows, drivers and developer tools. Browsers, Discord and the Recycle Bin hold personal data: they
    /// are cleaned from the Cleanup page, by a person who looks at them.</summary>
    internal static readonly IReadOnlyList<string> CleanupCategories =
        [CleanupFiles.UserTemp, CleanupFiles.UserReports, CleanupFiles.UserDumps, "WinCore.WerLogs", CleanupCatalog.Thumbnails,
         "WinCore.Nvidia", "WinCore.Amd", "WinCore.Npm", "WinCore.Pip", "WinCore.NuGet"];

    /// <summary>The temporary folder and the caches of developer tools can have hundreds of thousands of files.</summary>
    internal static readonly IReadOnlyList<string> QuickCleanupCategories =
        [.. CleanupCategories.Except([CleanupFiles.UserTemp, "WinCore.Npm", "WinCore.Pip", "WinCore.NuGet"])];

    /// <summary>Settings that share data for ads, suggestions or optional diagnostics. Camera, location and the like depend on the use of each person.</summary>
    internal static readonly IReadOnlyList<string> PrivacyReview =
        ["optional-diagnostics", "advertising-id", "tailored-experiences", "writing-personalization", "activity-history"];

    internal static readonly IReadOnlyList<FixRule> All =
    [
        new("sources.coverage", FixArea.WindowsHealth, null,
            [new("Missing", Unavailable), new("NeedsElevation", Unavailable), new("Undetermined", Unavailable, Page: FixPage.MyComputer)], Coverage),

        new("windows.check", FixArea.WindowsHealth, FixSourceKind.Hardware,
            [new("Suggested", Prevention, Severity.Low, Low, FixPage.Maintenance, FixActions.ScanImage, FixActions.VerifyFiles)], SuggestedCheck),
        new("windows.files", FixArea.WindowsHealth, null,
            [new("Damaged", ConfirmedProblem, Severity.High, High, FixPage.Maintenance, FixActions.RepairImage, FixActions.RepairFiles),
             new("Repaired", Optional, Page: FixPage.Maintenance, Actions: FixActions.VerifyFiles)], WindowsFiles),
        new("windows.image", FixArea.WindowsHealth, null,
            [new("Damaged", ConfirmedProblem, Severity.High, High, FixPage.Maintenance, FixActions.RepairImage),
             new("RepairFailed", ConfirmedProblem, Severity.High, High, FixPage.Maintenance),
             new("Repaired", Optional, Page: FixPage.Maintenance, Actions: FixActions.CheckImage)], WindowsImage),
        new("windows.wmi", FixArea.WindowsHealth, null,
            [new("Damaged", ConfirmedProblem, Severity.Moderate, High, FixPage.Maintenance)], WindowsWmi),
        new("volume.scan", FixArea.Storage, null,
            [new("Problems", ConfirmedProblem, Severity.Moderate, High, FixPage.Maintenance),
             new("Repaired", Optional, Page: FixPage.Maintenance, Actions: FixActions.ScanVolume)], VolumeScan),

        new("cleanup.files", FixArea.Storage, FixSourceKind.Cleanup,
            [new("NeedsSpace", Opportunity, Severity.Low, High, FixPage.Cleanup, FixActions.CleanFiles),
             new("Available", Optional, Page: FixPage.Cleanup, Actions: FixActions.CleanFiles)], Cleanup),
        new("cleanup.recycle-bin", FixArea.Storage, FixSourceKind.Cleanup, [new("Large", Optional, Page: FixPage.Cleanup)], RecycleBin),

        new("updates.winget", FixArea.Updates, FixSourceKind.Updates, [new("NotReady", Unavailable, Page: FixPage.Updates)],
            facts => facts.Updates is { Known: false } ? [new("NotReady", "winget", null, [])] : []),
        new("updates.available", FixArea.Updates, FixSourceKind.Updates, [new("Pending", Prevention, Severity.Low, High, FixPage.Updates)], Updates),
        new("updates.unknown", FixArea.Updates, FixSourceKind.Updates, [new("Version", Optional, Page: FixPage.Updates)], UnknownUpdates),
        new("updates.failing", FixArea.Updates, FixSourceKind.UpdateHistory, [new("Repeated", Indication, Severity.Low, High, FixPage.Updates)], FailingUpdates),

        new("startup.impact", FixArea.Startup, FixSourceKind.Startup,
            [new("High", Opportunity, Severity.None, High, FixPage.Startup, FixActions.DisableStartup)], StartupImpact),
        new("startup.missing", FixArea.Startup, FixSourceKind.Startup,
            [new("NoProgram", ConfirmedProblem, Severity.Low, High, FixPage.Startup, FixActions.DisableStartup)], StartupMissing),
        new("startup.duplicate", FixArea.Startup, FixSourceKind.Startup, [new("SameCommand", Opportunity, Severity.None, High, FixPage.Startup)], StartupDuplicate),

        new("process.load", FixArea.Performance, FixSourceKind.Processes,
            [new("Cpu", Optional, Severity.None, Medium, FixPage.ProcessMonitor), new("Memory", Optional, Severity.None, Medium, FixPage.ProcessMonitor),
             new("Disk", Optional, Severity.None, Medium, FixPage.ProcessMonitor), new("Gpu", Optional, Severity.None, Medium, FixPage.ProcessMonitor)],
            facts => facts.Processes.Select(load => new FixFinding(load.Resource.ToString(), "process", load.Name,
                [Seen(facts, load.Resource switch { ProcessResource.Cpu => "ProcessCpu", ProcessResource.Gpu => "ProcessGpu", ProcessResource.Disk => "ProcessDisk", _ => "ProcessMemory" },
                    load.Resource is ProcessResource.Memory or ProcessResource.Disk ? (ulong)load.Value : Math.Round(load.Value, 1),
                    load.Resource switch { ProcessResource.Memory => "B", ProcessResource.Disk => "B/s", _ => "%" }, "ProcessMonitor"),
                 Seen(facts, "Observed", Math.Round(load.Observed.TotalSeconds), "s", "ProcessMonitor")], Personal: true))),

        new("network.connection", FixArea.Network, FixSourceKind.Network,
            [new("Disconnected", Indication, Severity.Moderate, High, FixPage.Network), new("NoAddress", ConfirmedProblem, Severity.Moderate, High, FixPage.Network),
             new("NoGateway", Indication, Severity.Moderate, Medium, FixPage.Network), new("NoDns", Indication, Severity.Moderate, Medium, FixPage.Network)], Connection),
        new("network.internet", FixArea.Network, FixSourceKind.Connectivity,
            [new("DnsFailing", Indication, Severity.Moderate, High, FixPage.Network, FixActions.FlushDns),
             new("NoInternet", Indication, Severity.Moderate, High, FixPage.Network), new("Unstable", Indication, Severity.Low, Medium, FixPage.Network)], Internet),

        new("security.protection", FixArea.Security, FixSourceKind.Protections,
            [new("Defender", Indication, Severity.High, Medium, FixPage.Security), new("Firewall", Indication, Severity.High, Medium, FixPage.Security),
             new("Uac", ConfirmedProblem, Severity.High, High, FixPage.Security), new("SmartScreen", Indication, Severity.Moderate, High, FixPage.Security),
             new("MemoryIntegrity", Prevention, Severity.Low, High, FixPage.Security), new("Unknown", Unavailable, Page: FixPage.Security)], Protections),
        new("privacy.sharing", FixArea.Privacy, FixSourceKind.Privacy, [new("Review", Optional, Page: FixPage.Privacy)], Privacy),

        new("settings.extensions", FixArea.Settings, FixSourceKind.FileExtensions,
            [new("Hidden", Prevention, Severity.Low, High, FixPage.Tweaks, FixActions.ShowExtensions)], Extensions),
        new("settings.restore", FixArea.Settings, FixSourceKind.RestorePoint,
            [new("Disabled", Prevention, Severity.Moderate, High, FixPage.Security), new("Empty", Prevention, Severity.Low, High, FixPage.Security)], Restore),
        new("programs.entries", FixArea.Programs, FixSourceKind.Programs, [new("MissingFolder", Optional, Severity.None, Medium, FixPage.Uninstaller)],
            facts => facts.Programs is { MissingFolder: > 0 } programs
                ? [new("MissingFolder", "programs", null, [Seen(facts, "Entries", (uint)programs.MissingFolder), Seen(facts, "Programs", (uint)programs.Registered)])] : []),
    ];

    /// <summary>Hardware answers that are more, or less, than their state says. Every other one follows <see cref="LevelOf"/>.</summary>
    internal static readonly IReadOnlyDictionary<string, FixAnswer> HardwareLinks = new Dictionary<string, FixAnswer>
    {
        ["cpu.load/Busy"] = new("Busy", Optional, Page: FixPage.ProcessMonitor),
        ["gpu.memory/Pressure"] = new("Pressure", Optional, Page: FixPage.ProcessMonitor),
        ["ram.pressure/Now"] = new("Now", Optional, Page: FixPage.ProcessMonitor),
        ["ram.pressure/Pressure"] = new("Pressure", Opportunity, Page: FixPage.ProcessMonitor),
        ["ram.pressure/Paging"] = new("Paging", Opportunity, Page: FixPage.ProcessMonitor),
        ["disk.wear/Spent"] = new("Spent", Prevention, Page: FixPage.DiskHealth),
        ["volume.space/LowSystem"] = new("LowSystem", Opportunity, Page: FixPage.Cleanup),
        ["volume.space/Low"] = new("Low", Opportunity, Page: FixPage.Cleanup),
        ["volume.state/Scan"] = new("Scan", Prevention, Page: FixPage.Maintenance, Actions: FixActions.ScanVolume),
        ["volume.state/Warning"] = new("Warning", Indication, Page: FixPage.Maintenance, Actions: FixActions.ScanVolume),
        ["volume.state/Repair"] = new("Repair", ConfirmedProblem, Page: FixPage.Maintenance, Actions: FixActions.ScanVolume),
        ["volume.events/Recent"] = new("Recent", Indication, Page: FixPage.Maintenance, Actions: FixActions.ScanVolume),
        ["volume.events/Recurring"] = new("Recurring", Indication, Page: FixPage.Maintenance, Actions: FixActions.ScanVolume),
        ["system.shutdown/Recent"] = new("Recent", Indication, Page: FixPage.Maintenance),
        ["system.shutdown/Recurring"] = new("Recurring", Indication, Page: FixPage.Maintenance),
    };

    internal static (IReadOnlyList<FixRecommendation> Recommendations, IReadOnlyList<FixOffer> Checks, IReadOnlyList<FixHeld> HeldChecks) Evaluate(FixFacts facts)
    {
        FixRecommendation Recommend(string id, FixArea area, FixAnswer answer, FixFinding finding, DiagnosticVerdict? hardware = null) => new(id, area, answer,
            finding.Target, finding.Name, finding.Personal, finding.Evidence,
            [.. answer.Actions.SelectMany(action => finding.Offers?.Where(offer => offer.ActionId == action) ?? [new(action, Computer, null, [])])], facts.At, hardware);

        var found = Hardware(facts).Select(item => Recommend(item.Id, item.Area, item.Answer, item.Finding, item.Verdict))
            .Concat(All.Where(rule => rule.Requires is not { } source || facts.Read(source))
                .SelectMany(rule => rule.Evaluate(facts).Select(finding =>
                    Recommend(rule.Id, rule.Area, rule.Answers.First(answer => answer.Name == finding.Answer), finding))))
            // The same action on the same target is offered once, by its most important reason.
            .OrderBy(item => item.Answer.Level).ThenByDescending(item => item.Answer.Severity).ToArray();
        var offered = new HashSet<(string, string)>();
        var recommendations = found.Select(item =>
        {
            var (allowed, held) = Split(item.Offers);
            return item with { Offers = allowed, Held = held };
        }).ToArray();

        string[] checks = [FixActions.CheckImage, FixActions.ScanImage, FixActions.VerifyFiles, FixActions.VerifyWmi];
        var optional = Split(checks.Select(action => new FixOffer(action, Computer, null, [])).Concat(ScanOffers(facts, null)));
        return (recommendations, optional.Allowed, optional.Held);

        (IReadOnlyList<FixOffer> Allowed, IReadOnlyList<FixHeld> Held) Split(IEnumerable<FixOffer> offers)
        {
            var known = offers.Where(offer => offered.Add((offer.ActionId, offer.Target))).Select(offer => new FixHeld(offer, HoldOf(facts, offer.ActionId))).ToArray();
            return ([.. known.Where(item => item.Reason == FixReason.None).Select(item => item.Offer)], [.. known.Where(item => item.Reason != FixReason.None)]);
        }
    }

    /// <summary>Why an action cannot run with these facts. None: it can. The state of the drives comes first, because it matters on every page.</summary>
    internal static FixReason HoldOf(FixFacts facts, string action) =>
        FixActions.StressesDisk(action) && DiskAtRisk(facts) ? FixReason.DiskAtRisk
        : FixActions.StressesDisk(action) && DiskUnknown(facts) ? FixReason.DiskUnknown
        : FixActions.RunsOnlyInMaintenance(action) && !facts.RepairsReleased ? FixReason.MaintenanceOnly : FixReason.None;

    /// <summary>Not knowing how the drives are is not knowing that they are fine. As above, one drive without an answer counts for all.</summary>
    internal static bool DiskUnknown(FixFacts facts) => facts.HardwareUnread || facts.Hardware is not { } session ||
        session.Facts.StateOf(DiagnosticSourceKind.Disks) != ReadingState.Available || session.Facts.StateOf(DiagnosticSourceKind.Events) != ReadingState.Available ||
        session.Results.Where(result => result.RuleId == "disk.status").Select(result => result.State).DefaultIfEmpty(DiagnosticState.Unavailable)
            .Any(state => state is DiagnosticState.Unavailable or DiagnosticState.Inconclusive);

    /// <summary>Signs that a drive may be failing. The volumes are not matched to the drives, so one drive at risk holds back every disk repair.</summary>
    internal static bool DiskAtRisk(FixFacts facts) => facts.DiskRiskKnown || facts.Hardware is { } session &&
        (session.Alerts.Any(alert => alert.Id == "alert.disk-failing") || session.Results.Any(result => result.RuleId switch
        {
            "disk.status" or "disk.integrity" => result.State is DiagnosticState.Indication or DiagnosticState.Confirmed,
            "disk.events" => result.Verdict.Name is "BadBlocks" or "Predicted",
            _ => false,
        }));

    /// <summary>Null: nothing to recommend. What the hardware diagnosis could not tell is counted by sources.coverage.</summary>
    internal static FixLevel? LevelOf(DiagnosticState state) => state switch
    {
        DiagnosticState.Confirmed => ConfirmedProblem,
        DiagnosticState.Indication or DiagnosticState.Attention => Indication,
        _ => null,
    };

    /// <summary>The results of an alert are not repeated: the alert already tells them.</summary>
    private static IEnumerable<(string Id, FixArea Area, FixAnswer Answer, FixFinding Finding, DiagnosticVerdict Verdict)> Hardware(FixFacts facts)
    {
        if (facts.Hardware is not { } session) yield break;
        foreach (var alert in session.Alerts)
            if (Link(alert.Id, alert.Category, alert.Verdict) is { } answer)
                yield return (alert.Id, Area(alert.Category), answer, new(answer.Name, alert.ComponentId, alert.Component,
                    [.. alert.Because.SelectMany(part => part.Evidence)]), alert.Verdict);
        foreach (var result in session.Results.Where(result => result.AlertId is null))
            if (Link(result.RuleId, result.Category, result.Verdict) is { } answer)
                yield return (result.RuleId, Area(result.Category), answer, new(answer.Name, result.ComponentId, result.Component, result.Evidence,
                    Offers: answer.Actions.Contains(FixActions.ScanVolume) ? ScanOffers(facts, result.ComponentId) : null), result.Verdict);

        static FixArea Area(DiagnosticCategory category) => category == DiagnosticCategory.Storage ? FixArea.Storage : FixArea.Hardware;

        static FixAnswer? Link(string id, DiagnosticCategory category, DiagnosticVerdict verdict) =>
            HardwareLinks.TryGetValue($"{id}/{verdict.Name}", out var link) ? link with { Severity = verdict.Severity, Confidence = verdict.Confidence }
            : LevelOf(verdict.State) is { } level ? new(verdict.Name, level, verdict.Severity, verdict.Confidence,
                category == DiagnosticCategory.Storage ? FixPage.DiskHealth : FixPage.MyComputer) : null;
    }

    /// <summary>An event of the file system does not name the volume, so every volume that can be scanned is offered.</summary>
    private static IReadOnlyList<FixOffer> ScanOffers(FixFacts facts, string? component) => [.. facts.ScanDrives
        .Select(letter => $"volume/{letter}:").Where(volume => component is null or "volumes" || component == volume)
        .Select(volume => new FixOffer(FixActions.ScanVolume, volume, volume["volume/".Length..], []))];

    private static IEnumerable<FixFinding> Coverage(FixFacts facts)
    {
        var missing = facts.Sources.Where(source => source.Kind != FixSourceKind.Hardware && source.State != ReadingState.Available).ToArray();
        var restricted = missing.Count(source => source.State == ReadingState.Restricted);
        var results = facts.Hardware?.Results ?? [];
        var elevation = restricted + results.Count(result => result.NeedsElevation);
        var unread = missing.Length - restricted + (facts.Hardware is null && facts.Sources.Any(source => source.Kind == FixSourceKind.Hardware) ? 1 : 0) + (facts.CleanupCut ? 1 : 0) +
            results.Count(result => result.State == DiagnosticState.Unavailable && !result.NeedsElevation);
        var undetermined = results.Count(result => result.State == DiagnosticState.Inconclusive);
        if (elevation > 0) yield return new("NeedsElevation", Computer, null, [Seen(facts, "Checks", (uint)elevation)]);
        if (unread > 0) yield return new("Missing", Computer, null, [Seen(facts, "Checks", (uint)unread)]);
        if (undetermined > 0) yield return new("Undetermined", Computer, null, [Seen(facts, "Checks", (uint)undetermined)]);
    }

    private static IEnumerable<FixFinding> SuggestedCheck(FixFacts facts)
    {
        // Sudden shutdowns and file system errors are the evidence that Windows files may have been cut short. Without it nothing is suggested.
        if (facts.Checks.Keys.Any(check => check.Action is FixActions.CheckImage or FixActions.ScanImage or FixActions.VerifyFiles or FixActions.RepairImage or FixActions.RepairFiles)) yield break;
        var reasons = facts.Hardware!.Results.Where(result => result.RuleId == "system.shutdown" && result.Verdict.Name == "Recurring" ||
            result.RuleId == "volume.events" && result.Verdict.Name is ("Recent" or "Recurring")).ToArray();
        if (reasons.Length > 0) yield return new("Suggested", Computer, null, [.. reasons.SelectMany(result => result.Evidence)]);
    }

    private static IEnumerable<FixFinding> WindowsFiles(FixFacts facts) => Checked(facts, (FixActions.VerifyFiles, FixActions.RepairFiles), finding => finding switch
    {
        MaintenanceFinding.SfcViolations or MaintenanceFinding.SfcUnrepaired or MaintenanceFinding.SfcPartial => "Damaged",
        MaintenanceFinding.SfcRepaired => "Repaired",
        _ => null,
    });

    private static IEnumerable<FixFinding> WindowsImage(FixFacts facts)
    {
        // A repair says more than the check that came before it.
        if (Answer(facts, FixActions.RepairImage) is { } repair)
            return repair.Finding switch
            {
                MaintenanceFinding.DismRestored => [new("Repaired", Computer, null, [])],
                MaintenanceFinding.DismNotRepairable or MaintenanceFinding.DismRepairFailed or MaintenanceFinding.DismSourceMissing
                    or MaintenanceFinding.DismPartial or MaintenanceFinding.DismRepairPending => [new("RepairFailed", Computer, null, [])],
                _ => [],
            };
        return new[] { FixActions.ScanImage, FixActions.CheckImage }.Select(action => Answer(facts, action)?.Finding).OfType<MaintenanceFinding>()
            .Select(finding => finding switch { MaintenanceFinding.DismRepairable => "Damaged", MaintenanceFinding.DismNotRepairable => "RepairFailed", _ => null })
            .OfType<string>().Take(1).Select(answer => new FixFinding(answer, Computer, null, []));
    }

    private static IEnumerable<FixFinding> WindowsWmi(FixFacts facts) =>
        Answer(facts, FixActions.VerifyWmi)?.Finding == MaintenanceFinding.WmiRepositoryInconsistent ? [new("Damaged", Computer, null, [])] : [];

    private static IEnumerable<FixFinding> VolumeScan(FixFacts facts) => facts.Checks.Where(check => check.Key.Action == FixActions.ScanVolume)
        .Select(check => (check.Key.Target, Answer: check.Value.Finding switch
        {
            MaintenanceFinding.DiskProblems or MaintenanceFinding.DiskOfflineRepair => "Problems",
            MaintenanceFinding.DiskRepaired => "Repaired",
            _ => null,
        })).Where(check => check.Answer is not null).Select(check => new FixFinding(check.Answer!, check.Target, check.Target["volume/".Length..], [],
            Offers: ScanOffers(facts, check.Target)));

    private static IEnumerable<FixFinding> Checked(FixFacts facts, (string Check, string Repair) actions, Func<MaintenanceFinding, string?> answer) =>
        (Answer(facts, actions.Repair) ?? Answer(facts, actions.Check)) is { } last && answer(last.Finding) is { } name ? [new(name, Computer, null, [])] : [];

    private static MaintenanceDiagnostic? Answer(FixFacts facts, string action) => facts.Checks.GetValueOrDefault((action, Computer));

    private static IEnumerable<FixFinding> Cleanup(FixFacts facts)
    {
        var tight = facts.Hardware?.Results.Any(result => result.RuleId == "volume.space" && result.Verdict.Name == "LowSystem") == true;
        foreach (var category in facts.Cleanup!.Categories.Where(category => CleanupCategories.Contains(category.Id) && category.Selectable &&
            category.FileScan is not null && category.Bytes >= (long)CleanupWorthwhile).OrderByDescending(category => category.Bytes))
        {
            IReadOnlyList<DiagnosticEvidence> scope = [Seen(facts, "Items", (ulong)(category.Items ?? 0), "", "Cleanup"), Seen(facts, "Size", (ulong)category.Bytes!.Value, "B", "Cleanup"),
                .. category.FileScan!.IsPartial ? [Seen(facts, Incomplete, true, "", "Cleanup")] : Array.Empty<DiagnosticEvidence>()];
            yield return new(tight ? "NeedsSpace" : "Available", "cleanup/" + category.Id, category.Name, scope,
                Offers: [new(FixActions.CleanFiles, "cleanup/" + category.Id, category.Name, scope)]);
        }
    }

    private static IEnumerable<FixFinding> RecycleBin(FixFacts facts) => facts.Cleanup!.Categories
        .Where(category => category.Id.Equals(CleanupService.RecycleBin, StringComparison.OrdinalIgnoreCase) && category.Bytes >= (long)RecycleBinWorthwhile)
        .Select(category => new FixFinding("Large", "cleanup/recycle-bin", null,
            [Seen(facts, "Items", (ulong)(category.Items ?? 0), "", "Cleanup"), Seen(facts, "Size", (ulong)category.Bytes!.Value, "B", "Cleanup")]));

    /// <summary>The same test that decides what can be selected on the Updates page.</summary>
    private static bool KnownVersion(WinGetPackage package) => new UpdateItemRow(package).CanSelect;

    private static IEnumerable<FixFinding> Updates(FixFacts facts) => facts.Updates is { Known: true } updates && updates.Packages.Count(KnownVersion) is > 0 and var count
        ? [new("Pending", "apps", null, [Seen(facts, "Updates", (uint)count, "", "WinGet"), Seen(facts, "HiddenUpdates", (uint)updates.Hidden, "", "WinGet")])] : [];

    private static IEnumerable<FixFinding> UnknownUpdates(FixFacts facts) => facts.Updates is { Known: true } updates && updates.Packages.Count(package => !KnownVersion(package)) is > 0 and var count
        ? [new("Version", "apps", null, [Seen(facts, "Updates", (uint)count, "", "WinGet")])] : [];

    private static IEnumerable<FixFinding> FailingUpdates(FixFacts facts) => facts.UpdateHistory
        .Where(record => record.Type == HistoryType.Update && record.Timestamp >= facts.At - UpdateHistoryWindow)
        .GroupBy(record => record.Target, StringComparer.OrdinalIgnoreCase)
        .Select(app => (Name: app.Key, Failures: app.OrderByDescending(record => record.Timestamp).TakeWhile(record => record.Status != HistoryStatus.Success)
            .Count(record => record.Status == HistoryStatus.Failure)))
        .Where(app => app.Failures >= UpdateFailures).OrderByDescending(app => app.Failures)
        .Select(app => new FixFinding("Repeated", "app", app.Name, [Seen(facts, "Failures", (uint)app.Failures, "", "History")], Personal: true));

    private static FixOffer[] Disable(StartupEntry entry) => entry is { CanChange: true, Protection: null, Status: StartupStatus.Enabled }
        ? [new(FixActions.DisableStartup, "startup/" + entry.Id, entry.DisplayName ?? entry.Name, [])] : [];

    private static IEnumerable<FixFinding> StartupImpact(FixFacts facts) => facts.Startup
        .Where(entry => entry is { Status: StartupStatus.Enabled, Protection: null, CanChange: true, Impact.Level: StartupImpactLevel.High } && !facts.MissingStartup.Contains(entry.Id))
        .Select(entry => new FixFinding("High", "startup", entry.DisplayName ?? entry.Name,
            [Seen(facts, "StartupCpu", Math.Round(entry.Impact!.AverageCpuMs), "ms", "WDI"), Seen(facts, "StartupDisk", (ulong)Math.Max(0, entry.Impact.AverageDiskBytes), "B", "WDI"),
             Seen(facts, "Startups", (uint)entry.Impact.SampleCount, "", "WDI")], Personal: true, Disable(entry)));

    private static IEnumerable<FixFinding> StartupMissing(FixFacts facts) => facts.Startup
        .Where(entry => entry.Status == StartupStatus.Enabled && facts.MissingStartup.Contains(entry.Id))
        .Select(entry => new FixFinding("NoProgram", "startup", entry.DisplayName ?? entry.Name, [], Personal: true, Disable(entry)));

    private static IEnumerable<FixFinding> StartupDuplicate(FixFacts facts) => facts.Startup
        .Where(entry => entry is { Status: StartupStatus.Enabled, FilePath.Length: > 0 } && !facts.MissingStartup.Contains(entry.Id))
        .GroupBy(entry => (entry.FilePath!.ToUpperInvariant(), entry.Arguments ?? "")).Where(group => group.Count() > 1)
        .Select(group => new FixFinding("SameCommand", "startup", group.First().DisplayName ?? group.First().Name,
            [Seen(facts, "Entries", (uint)group.Count(), "", "Startup")], Personal: true));

    private static IEnumerable<FixFinding> Connection(FixFacts facts)
    {
        var real = facts.Adapters.Where(adapter => adapter.Kind is NetworkAdapterKind.Ethernet or NetworkAdapterKind.Wireless).ToArray();
        if (real.Length == 0) return [];
        var up = real.Where(adapter => adapter.IsUp).ToArray();
        if (up.Length == 0) return [new("Disconnected", "network", null, [])];
        // One adapter that works is enough. A second one without a cable or a gateway is common and is not a problem.
        if (up.Any(adapter => Usable(adapter) && adapter.HasGateway && adapter.DnsServerAddresses.Count > 0)) return [];
        return [new(!up.Any(Usable) ? "NoAddress" : !up.Any(adapter => Usable(adapter) && adapter.HasGateway) ? "NoGateway" : "NoDns", "network", null, [])];

        // 169.254.0.0/16 is what Windows gives itself when no DHCP server answers.
        static bool Usable(AdapterInfo adapter) => adapter.Ipv4Addresses.Any(address => address.Address.GetAddressBytes() is not [169, 254, ..] and not [0, 0, 0, 0]) ||
            adapter.Ipv6Addresses.Any(address => address.Address is { AddressFamily: AddressFamily.InterNetworkV6, IsIPv6LinkLocal: false } && !IPAddress.IsLoopback(address.Address));
    }

    private static IEnumerable<FixFinding> Internet(FixFacts facts)
    {
        if (facts.Connectivity is not { State: DiagnosticRunState.Completed } run) return [];
        bool Is(DiagnosticCheckKind kind, DiagnosticCheckState state) => run.Checks.Any(check => check.Kind == kind && check.State == state);
        var reached = Is(DiagnosticCheckKind.Ipv4Connectivity, DiagnosticCheckState.Passed) || Is(DiagnosticCheckKind.Ipv6Connectivity, DiagnosticCheckState.Passed);
        var https = Is(DiagnosticCheckKind.HttpsConnectivity, DiagnosticCheckState.Passed);
        if (Is(DiagnosticCheckKind.DnsResolution, DiagnosticCheckState.Failed) && reached) return [new("DnsFailing", "network", null, [])];
        // A network that drops ping is not a network without internet.
        if (!reached && !https) return [new("NoInternet", "network", null, [])];
        return run is { Interruptions: > 0, Latency.LossPercent: > 0 and var loss }
            ? [new("Unstable", "network", null, [Seen(facts, "PacketLoss", Math.Round(loss, 1), "%", "Connectivity")])] : [];
    }

    private static IEnumerable<FixFinding> Protections(FixFacts facts)
    {
        var off = facts.Protections.Where(row => row.State == ProtectionState.Disabled).ToArray();
        foreach (var (id, answer) in new[] { ("defender", "Defender"), ("uac", "Uac"), ("smartscreen", "SmartScreen"), ("memory-integrity", "MemoryIntegrity") })
            if (off.Any(row => row.Id == id)) yield return new(answer, "protection/" + id, null, []);
        if (off.Count(row => row.Id.StartsWith("firewall-", StringComparison.Ordinal)) is > 0 and var profiles)
            yield return new("Firewall", "protection/firewall", null, [Seen(facts, "FirewallProfiles", (uint)profiles, "", "INetFwPolicy2")]);
        if (facts.Protections.Count(row => row.State == ProtectionState.Unknown) is > 0 and var unknown)
            yield return new("Unknown", "protection", null, [Seen(facts, "Checks", (uint)unknown)]);
    }

    private static IEnumerable<FixFinding> Privacy(FixFacts facts) =>
        facts.Privacy.Count(reading => reading.State == PrivacySignal.On && PrivacyReview.Contains(reading.Control.Id)) is >= PrivacyWorthReview and var on
            ? [new("Review", "privacy", null, [Seen(facts, "PrivacyOn", (uint)on, "", "Privacy")])] : [];

    private static IEnumerable<FixFinding> Extensions(FixFacts facts) => facts.FileExtensions is { Current.Number: 0 } reading
        ? [new("Hidden", "settings/extensions", null, [], Offers: reading.Restriction is null && reading.Choices.Any(choice => choice.Value.Number == 1)
            ? [new(FixActions.ShowExtensions, "settings/extensions", null, [Seen(facts, "Enabled", false, "", "Explorer")])] : [])] : [];

    private static IEnumerable<FixFinding> Restore(FixFacts facts) => facts.RestorePoint?.State switch
    {
        RestoreQueryState.Disabled => [new("Disabled", "settings/restore", null, [])],
        RestoreQueryState.Empty => [new("Empty", "settings/restore", null, [])],
        _ => [],
    };

    private static DiagnosticEvidence Seen(FixFacts facts, string key, object value, string unit = "", string source = "WinCore") => new(key, value, unit, source, facts.At);
}
