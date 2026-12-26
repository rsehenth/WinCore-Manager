using WinCoreManager.Services.Hardware;
using static WinCoreManager.Services.HardwareDiagnosis.DiagnosticState;

namespace WinCoreManager.Services.HardwareDiagnosis;

internal sealed record Finding(string ComponentId, string? Component, string Verdict, IReadOnlyList<DiagnosticEvidence> Evidence);

/// <summary>Requires: without this source the rule does not run and its answer is Unavailable.</summary>
internal sealed record DiagnosticRule(string Id, DiagnosticCategory Category, DiagnosticSourceKind Requires,
    IReadOnlyList<DiagnosticVerdict> Verdicts, Func<HardwareFacts, IEnumerable<Finding>> Evaluate);

internal sealed record DiagnosticCorrelation(string Id, DiagnosticCategory Category, DiagnosticVerdict Verdict,
    Func<HardwareFacts, IReadOnlyList<DiagnosticResult>, IEnumerable<IReadOnlyList<DiagnosticResult>>> Match);

/// <summary>
/// The catalog. A new check is one more entry here plus its texts; the engine does not change. The reasons and the technical source of
/// each limit are in docs/HARDWARE-DIAGNOSIS.md.
/// </summary>
internal static partial class DiagnosticRules
{
    private const DiagnosticSeverity Low = DiagnosticSeverity.Low, Moderate = DiagnosticSeverity.Moderate,
        High = DiagnosticSeverity.High, Critical = DiagnosticSeverity.Critical;
    private const DiagnosticConfidence Weak = DiagnosticConfidence.Low, Fair = DiagnosticConfidence.Medium, Strong = DiagnosticConfidence.High;

    // Answers that any rule may give.
    internal static readonly DiagnosticVerdict Missing = new("Unavailable", Unavailable), NeedsElevation = new("NeedsElevation", Unavailable),
        Failed = new("Failed", Unavailable), DoesNotApply = new("NotApplicable", NotApplicable);
    internal static readonly IReadOnlyList<DiagnosticVerdict> Common = [Missing, NeedsElevation, Failed, DoesNotApply];

    private static readonly DiagnosticVerdict Fine = new("Normal", Normal, Confidence: Fair), Past = new("Old", Normal, Confidence: Weak);

    internal static readonly IReadOnlyList<DiagnosticRule> All =
    [
        new("cpu.identity", DiagnosticCategory.Processor, DiagnosticSourceKind.Processor, [Fine, new("Unknown", Inconclusive)],
            facts => Identity(facts, DiagnosticCategory.Processor)),
        new("cpu.load", DiagnosticCategory.Processor, DiagnosticSourceKind.Sensors, [Fine, new("Busy", Attention, Low, Strong)], CpuLoad),
        new("cpu.thermal", DiagnosticCategory.Processor, DiagnosticSourceKind.Sensors,
            [Fine, new("NoLimit", Inconclusive), new("AtLimitBriefly", Attention, Low, Weak), new("AtLimit", Indication, Moderate, Fair),
             new("AtLimitIdle", Indication, High, Fair, Physical: true)], CpuThermal),
        new("cpu.limit", DiagnosticCategory.Processor, DiagnosticSourceKind.Sensors,
            [Fine, new("Limited", Attention, Moderate, Fair), new("LimitedBefore", Attention, Low, Weak)], CpuLimit),

        new("gpu.identity", DiagnosticCategory.Graphics, DiagnosticSourceKind.Graphics, [Fine, new("Unknown", Inconclusive)],
            facts => Identity(facts, DiagnosticCategory.Graphics)),
        new("gpu.thermal", DiagnosticCategory.Graphics, DiagnosticSourceKind.Sensors,
            [Fine, new("NoLimit", Inconclusive), new("LimitedBriefly", Attention, Low, Fair), new("Limited", Confirmed, Moderate, Strong),
             new("AtLimitBriefly", Attention, Low, Weak), new("AtLimit", Indication, Moderate, Fair)], GpuThermal),
        new("gpu.slowdown", DiagnosticCategory.Graphics, DiagnosticSourceKind.Sensors,
            [Fine, new("Briefly", Attention, Low, Weak), new("Held", Indication, Moderate, Fair, Physical: true)], GpuSlowdown),
        new("gpu.memory", DiagnosticCategory.Graphics, DiagnosticSourceKind.Sensors,
            [Fine, new("Full", Normal, Confidence: Fair), new("Pressure", Attention, Low, Fair)], GpuMemory),
        new("gpu.driver", DiagnosticCategory.Graphics, DiagnosticSourceKind.Events,
            [Fine, Past, new("Recent", Attention, Low, Weak), new("Recurring", Indication, Moderate, Fair)], GpuDriver),

        new("ram.identity", DiagnosticCategory.Memory, DiagnosticSourceKind.Memory, [Fine, new("Unknown", Inconclusive)],
            facts => Identity(facts, DiagnosticCategory.Memory)),
        new("ram.pressure", DiagnosticCategory.Memory, DiagnosticSourceKind.Sensors,
            [Fine, new("Now", Attention, Low, Weak), new("Pressure", Attention, Moderate, Fair), new("Paging", Indication, Moderate, Strong)], RamPressure),
        new("ram.test", DiagnosticCategory.Memory, DiagnosticSourceKind.Events,
            [new("Normal", Normal, Confidence: Strong), new("NoTest", Inconclusive), new("Incomplete", Inconclusive),
             new("Mixed", Indication, High, Fair, Physical: true), new("Errors", Confirmed, High, Strong, Physical: true)], RamTest),
        new("ram.errors", DiagnosticCategory.Memory, DiagnosticSourceKind.Events,
            [Fine, Past, new("Recent", Attention, Low, Weak), new("Recurring", Indication, High, Fair, Physical: true),
             new("Fatal", Indication, High, Fair, Physical: true)], RamErrors),

        new("disk.status", DiagnosticCategory.Storage, DiagnosticSourceKind.Disks,
            [new("Normal", Normal, Confidence: Strong), new("Warning", Indication, Moderate, Fair), new("Failing", Confirmed, High, Strong, Physical: true),
             new("ReadOnly", Confirmed, Critical, Strong, Physical: true)], DiskStatus),
        new("disk.integrity", DiagnosticCategory.Storage, DiagnosticSourceKind.Disks,
            [Fine, new("Defects", Indication, High, Fair, Physical: true)], DiskIntegrity),
        new("disk.wear", DiagnosticCategory.Storage, DiagnosticSourceKind.Disks,
            [new("Normal", Normal, Confidence: Strong), new("Spent", Attention, Moderate, Strong)], DiskWear),
        new("disk.thermal", DiagnosticCategory.Storage, DiagnosticSourceKind.Disks,
            [Fine, new("NoLimit", Inconclusive), new("AtLimitBriefly", Attention, Low, Fair), new("AtLimit", Indication, Moderate, Strong)], DiskThermal),
        new("disk.events", DiagnosticCategory.Storage, DiagnosticSourceKind.Events,
            [Fine, Past, new("Recent", Attention, Low, Weak), new("Recurring", Indication, Moderate, Fair),
             new("BadBlocks", Indication, High, Fair, Physical: true), new("Predicted", Indication, High, Strong, Physical: true)], DiskEvents),
        new("volume.space", DiagnosticCategory.Storage, DiagnosticSourceKind.Volumes,
            [new("Normal", Normal, Confidence: Strong), new("LowSystem", Attention, Moderate, Strong), new("Low", Attention, Low, Strong)], VolumeSpace),
        new("volume.state", DiagnosticCategory.Storage, DiagnosticSourceKind.Volumes,
            [new("Normal", Normal, Confidence: Strong), new("Scan", Attention, Low, Strong), new("Warning", Attention, Moderate, Fair),
             new("Repair", Confirmed, Moderate, Strong)], VolumeState),
        new("volume.events", DiagnosticCategory.Storage, DiagnosticSourceKind.Events,
            [Fine, Past, new("Recent", Indication, Moderate, Weak), new("Recurring", Indication, High, Fair)],
            facts => History(facts, facts.EventsOf("Ntfs", 55).Concat(facts.EventsOf("Microsoft-Windows-Ntfs", 55)), "volumes", null)),

        new("board.identity", DiagnosticCategory.Board, DiagnosticSourceKind.Board, [Fine, new("Unknown", Inconclusive)],
            facts => Identity(facts, DiagnosticCategory.Board)),
        new("cooling.fans", DiagnosticCategory.Cooling, DiagnosticSourceKind.Sensors, [Fine], Fans),

        new("system.fatal", DiagnosticCategory.Stability, DiagnosticSourceKind.Events,
            [Fine, new("Old", Attention, Low, Weak), new("Recent", Indication, High, Fair, Physical: true),
             new("Recurring", Confirmed, High, Strong, Physical: true)],
            facts => History(facts, facts.EventsOf(Whea, 1, 18, 20), "system", null)),
        new("system.corrected", DiagnosticCategory.Stability, DiagnosticSourceKind.Events,
            [Fine, Past, new("Recent", Normal, Confidence: Weak), new("Recurring", Attention, Low, Fair)],
            facts => History(facts, facts.EventsOf(Whea, 17, 19), "system", null)),
        new("system.shutdown", DiagnosticCategory.Stability, DiagnosticSourceKind.Events,
            [Fine, Past, new("Recent", Attention, Low, Weak), new("Recurring", Attention, Moderate, Weak)], Shutdown),
        new("system.devices", DiagnosticCategory.Stability, DiagnosticSourceKind.Devices,
            [new("Normal", Normal, Confidence: Strong), new("NoDriver", Attention, Low, Strong), new("NotWorking", Attention, Moderate, Fair),
             new("Reported", Indication, Moderate, Fair)], Devices),
    ];

    internal static readonly IReadOnlyList<DiagnosticCorrelation> Correlations =
    [
        new("alert.cpu-throttling", DiagnosticCategory.Processor, new("Alert", Indication, Moderate, Strong), CpuThrottling),
        new("alert.gpu-cooling", DiagnosticCategory.Graphics, new("Alert", Indication, High, Fair, Physical: true), GpuCooling),
        new("alert.ram-faulty", DiagnosticCategory.Memory, new("Alert", Confirmed, High, Strong, Physical: true), RamFaulty),
        new("alert.disk-failing", DiagnosticCategory.Storage, new("Alert", Indication, High, Strong, Physical: true), DiskFailing),
    ];

    /// <summary>Events the rules use, with how many days back each group is read. Everything is in the System log.</summary>
    internal static readonly IReadOnlyList<(int Days, string Provider, int[] Ids)> EventSources =
    [
        (30, Whea, [1, 17, 18, 19, 20, 46, 47]),
        (30, "Microsoft-Windows-Kernel-Power", [41]),
        (30, "Microsoft-Windows-Kernel-Processor-Power", [37]),
        (30, "Display", [4101]),
        (30, "nvlddmkm", [153]),
        (30, "disk", [7, 11, 51, 52, 153]),
        (30, "stornvme", [11, 129]),
        (30, "storahci", [11, 129]),
        (30, "Ntfs", [55]),
        (30, "Microsoft-Windows-Ntfs", [55]),
        (90, "Microsoft-Windows-MemoryDiagnostics-Results", [1101, 1102, 1103, 1104, 1201, 1202]),
    ];

    private const string Whea = "Microsoft-Windows-WHEA-Logger";
}
