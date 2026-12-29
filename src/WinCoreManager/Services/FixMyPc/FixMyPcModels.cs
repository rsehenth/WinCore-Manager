using System.Text.Json.Serialization;
using WinCoreManager.Models;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.HardwareDiagnosis;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.Services.FixMyPc;

internal enum FixProfile { Quick, Complete }
internal enum FixArea { Hardware, Storage, WindowsHealth, Updates, Startup, Performance, Network, Security, Privacy, Settings, Programs }

/// <summary>What a recommendation is. Only ConfirmedProblem says that something is wrong.</summary>
internal enum FixLevel { ConfirmedProblem, Indication, Opportunity, Prevention, Optional, Unavailable }

internal enum FixSourceKind { Hardware, Cleanup, Startup, Updates, UpdateHistory, Network, Connectivity, Protections, Privacy, FileExtensions, RestorePoint, Processes, Programs }
internal enum FixOutcome { Completed, Partial, Cancelled }

/// <summary>The existing page where the person reviews and decides. FixMyPC never repeats what those pages do.</summary>
internal enum FixPage { MyComputer, DiskHealth, Updates, Maintenance, Uninstaller, Startup, Cleanup, Tweaks, ProcessMonitor, Privacy, Network, Security }

/// <summary>What to analyze. Everything that leaves the computer or takes long is off until someone asks for it.</summary>
/// <param name="DetailedHardware">Watches the sensors for one minute. Only in the complete profile.</param>
/// <param name="OnlineUpdates">Asks WinGet for updates, which contacts its catalogs. Only in the complete profile.</param>
/// <param name="OnlineConnectivity">Runs the connectivity diagnosis, which contacts public servers. Only in the complete profile.</param>
/// <param name="HardwareOnly">Reads the hardware and nothing else. What an earlier analysis read about the system is kept.</param>
internal sealed record FixRequest(FixProfile Profile, bool DetailedHardware = false, bool OnlineUpdates = false, bool OnlineConnectivity = false, bool HardwareOnly = false);

internal sealed record FixSource(FixSourceKind Kind, ReadingState State, TimeSpan Took, bool Cancelled = false);
/// <param name="Wanted">Every source of this analysis. All of them start together, so the ones not finished are being read.</param>
internal sealed record FixProgress(IReadOnlyList<FixSource> Finished, IReadOnlyList<FixSourceKind> Wanted, DiagnosticProgress? Hardware)
{
    internal int FinishedSources => Finished.Count;
    internal int TotalSources => Wanted.Count;
}

/// <summary>Known: WinGet answered. Hidden: how many offers the person chose not to see. Reused: an older list, not read by this analysis.</summary>
internal sealed record UpdateFacts(bool Known, IReadOnlyList<WinGetPackage> Packages, int Hidden, DateTimeOffset At, bool Reused = false);

internal enum ProcessResource { Cpu, Memory, Disk, Gpu }
internal sealed record ProcessLoad(ProcessResource Resource, string Name, double Value, TimeSpan Observed);

/// <summary>Everything one analysis read, in the types of the services that read it. The rules are pure functions of this record.
/// It holds paths, addresses and names, so it stays in memory: see FixReport for what may leave.</summary>
internal sealed record FixFacts(FixRequest Request, DateTimeOffset At)
{
    public DiagnosticSession? Hardware { get; init; }
    /// <summary>Set when the hardware was read again later than the rest, which is still from <see cref="At"/>.</summary>
    public DateTimeOffset? HardwareReadAt { get; init; }
    /// <summary>An earlier analysis found signs of a failing drive, and this one could not ask the drives again.</summary>
    public bool DiskRiskKnown { get; init; }
    /// <summary>The last reading of the hardware did not finish, and the session kept here is from before it.</summary>
    public bool HardwareUnread { get; init; }
    /// <summary>Lets FixMyPC itself run what <see cref="FixActions.RunsOnlyInMaintenance"/> holds back. The application never sets it.</summary>
    public bool RepairsReleased { get; init; }
    public CleanupSnapshot? Cleanup { get; init; }
    public IReadOnlyList<StartupEntry> Startup { get; init; } = [];
    /// <summary>Ids of the entries whose program Windows says does not exist.</summary>
    public IReadOnlySet<string> MissingStartup { get; init; } = new HashSet<string>();
    public UpdateFacts? Updates { get; init; }
    public IReadOnlyList<HistoryRecord> UpdateHistory { get; init; } = [];
    public IReadOnlyList<AdapterInfo> Adapters { get; init; } = [];
    public ConnectivityDiagnosticResult? Connectivity { get; init; }
    public IReadOnlyList<ProtectionReading> Protections { get; init; } = [];
    public IReadOnlyList<PrivacyControlReading> Privacy { get; init; } = [];
    public TweakReading? FileExtensions { get; init; }
    public RestorePointInfo? RestorePoint { get; init; }
    public IReadOnlyList<ProcessLoad> Processes { get; init; } = [];
    /// <summary>Registered programs, and how many of them point to a folder that is gone.</summary>
    public (int Registered, int MissingFolder)? Programs { get; init; }
    /// <summary>Drives that Windows can scan while in use.</summary>
    public IReadOnlyList<string> ScanDrives { get; init; } = [];
    /// <summary>Last answer of each maintenance tool run by FixMyPC in this session, by action and target.</summary>
    public IReadOnlyDictionary<(string Action, string Target), MaintenanceDiagnostic> Checks { get; init; } = new Dictionary<(string, string), MaintenanceDiagnostic>();
    public IReadOnlyList<FixSource> Sources { get; init; } = [];

    /// <summary>A log or an exception that prints it says nothing.</summary>
    public override string ToString() => nameof(FixFacts);

    internal bool CleanupCut => Cleanup?.Categories.Any(category => category.FileScan?.OutOfTime == true) == true;
    /// <summary>Some folder was not read to the end, so its size is only a part.</summary>
    internal bool CleanupIncomplete => Cleanup?.Categories.Any(category => FixMyPcRules.CleanupCategories.Contains(category.Id) && category.FileScan?.IsPartial == true) == true;
    internal bool Read(FixSourceKind kind) => Sources.Any(source => source.Kind == kind && source.State == ReadingState.Available);
}

/// <summary>One possible answer of a rule. Actions are ids of the closed catalog; Page is where the rest is decided.</summary>
internal sealed record FixAnswer(string Name, FixLevel Level, DiagnosticSeverity Severity = DiagnosticSeverity.None,
    DiagnosticConfidence Confidence = DiagnosticConfidence.None, FixPage? Page = null, params string[] Actions);

/// <summary>An action that this analysis allows, for one target. The evidence is the scope the person reviews. The target of a startup entry has its path.</summary>
internal sealed record FixOffer(string ActionId, [property: JsonIgnore] string Target, [property: JsonIgnore] string? Name, IReadOnlyList<DiagnosticEvidence> Scope);

/// <summary>An action that fits the answer but cannot run now, and why. It never enters a plan.</summary>
internal sealed record FixHeld(FixOffer Offer, FixReason Reason);

/// <param name="Target">Stable id, such as volume/C: or cleanup/WinCore.UserTemp.</param>
/// <param name="Name">Name for the screen. Personal: it came from this computer, so it never goes to a report.</param>
/// <param name="Hardware">The answer of the hardware diagnosis, when it is the origin.</param>
internal sealed record FixRecommendation(string RuleId, FixArea Area, FixAnswer Answer, string Target, [property: JsonIgnore] string? Name, bool Personal,
    IReadOnlyList<DiagnosticEvidence> Evidence, IReadOnlyList<FixOffer> Offers, DateTimeOffset At, DiagnosticVerdict? Hardware = null)
{
    public IReadOnlyList<FixHeld> Held { get; init; } = [];
}

/// <summary>The whole answer of one analysis. Checks are optional tools that nobody needs to run; none of them started.</summary>
internal sealed record FixAnalysis(Guid Id, FixRequest Request, FixOutcome Outcome, DateTimeOffset StartedAt, DateTimeOffset FinishedAt,
    IReadOnlyList<FixRecommendation> Recommendations, IReadOnlyList<FixOffer> Checks, IReadOnlyList<FixSource> Sources,
    [property: JsonIgnore] FixFacts Facts)
{
    /// <summary>Optional tools that cannot run now.</summary>
    public IReadOnlyList<FixHeld> HeldChecks { get; init; } = [];
    internal IEnumerable<FixOffer> Offers => Recommendations.SelectMany(item => item.Offers).Concat(Checks);
}
