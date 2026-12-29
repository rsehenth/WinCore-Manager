using WinCoreManager.Models;

namespace WinCoreManager.Services.FixMyPc;

internal enum FixService { Maintenance, Cleanup, Startup, Tweaks }
internal enum FixRisk { None, Low, Moderate }

/// <summary>Nothing: there is nothing to put back. Automatic: the owning service puts it back. Impossible: nobody can.</summary>
internal enum FixUndo { Nothing, Automatic, Impossible }

/// <summary>Interrupting: it stops only if the person also accepts to leave a repair half done. Never: it runs to the end.</summary>
internal enum FixCancel { Anytime, BetweenItems, Interrupting, Never }

/// <summary>How the end is checked. ToolReport: the tool says it, and only another check can confirm a repair.</summary>
internal enum FixVerification { ToolReport, ItemsLeft, SettingReadBack }

/// <param name="Tool">Key in the closed list of MaintenanceService.</param>
/// <param name="After">Actions that must have succeeded before this one, when both are in the plan.</param>
internal sealed record FixAction(string Id, FixService Service, FixRisk Risk, FixUndo Undo, FixCancel Cancel, FixVerification Verification,
    bool Repairs = false, bool MayRestart = false, string? Tool = null, params string[] After)
{
    internal MaintenanceToolDef? Definition => Tool is null ? null : MaintenanceService.Tools.Single(tool => tool.Key == Tool);
    /// <summary>It only reads: nothing to put back, and it can stop at any time.</summary>
    internal bool ReadsOnly => Risk == FixRisk.None && Undo == FixUndo.Nothing && Cancel == FixCancel.Anytime;
}

/// <summary>Everything FixMyPC can execute. The order of the list is the order of a plan: read first, repair next, delete last.</summary>
internal static class FixActions
{
    internal const string VerifyFiles = "windows.verify-files", CheckImage = "windows.check-image", ScanImage = "windows.scan-image",
        VerifyWmi = "windows.verify-wmi", ScanVolume = "volume.scan", RepairImage = "windows.repair-image", RepairFiles = "windows.repair-files",
        FlushDns = "network.flush-dns", DisableStartup = "startup.disable", ShowExtensions = "settings.show-extensions", CleanFiles = "cleanup.files";

    internal static readonly IReadOnlyList<FixAction> All =
    [
        Check(CheckImage, "dism_checkhealth"),
        Check(ScanImage, "dism_scanhealth"),
        Check(VerifyFiles, "sfc_verifyonly"),
        Check(VerifyWmi, "wmi_verifyrepository"),
        // Windows may correct small errors of the volume during the online scan, so it is not a plain reading.
        new(ScanVolume, FixService.Maintenance, FixRisk.Low, FixUndo.Impossible, FixCancel.Never, FixVerification.ToolReport, Repairs: true, Tool: "chkdsk_scan"),
        new(RepairImage, FixService.Maintenance, FixRisk.Moderate, FixUndo.Impossible, FixCancel.Interrupting, FixVerification.ToolReport,
            Repairs: true, MayRestart: true, Tool: "dism_restorehealth", ScanVolume),
        new(RepairFiles, FixService.Maintenance, FixRisk.Moderate, FixUndo.Impossible, FixCancel.Interrupting, FixVerification.ToolReport,
            Repairs: true, MayRestart: true, Tool: "sfc_scannow", ScanVolume, RepairImage),
        new(FlushDns, FixService.Maintenance, FixRisk.None, FixUndo.Nothing, FixCancel.Never, FixVerification.ToolReport, Tool: "flushdns"),
        new(DisableStartup, FixService.Startup, FixRisk.Low, FixUndo.Automatic, FixCancel.BetweenItems, FixVerification.SettingReadBack),
        new(ShowExtensions, FixService.Tweaks, FixRisk.None, FixUndo.Automatic, FixCancel.BetweenItems, FixVerification.SettingReadBack),
        new(CleanFiles, FixService.Cleanup, FixRisk.Low, FixUndo.Impossible, FixCancel.Anytime, FixVerification.ItemsLeft),
    ];

    /// <summary>They write a lot to the system drive. With signs of a failing drive the advice is a backup, not a repair.</summary>
    internal static bool StressesDisk(string action) => action is ScanVolume or RepairImage or RepairFiles;

    /// <summary>Repairs that FixMyPC recommends but leaves to the Maintenance page until they are validated on real computers.</summary>
    internal static bool RunsOnlyInMaintenance(string action) => action is RepairImage or RepairFiles;

    internal static FixAction? Find(string id) => All.FirstOrDefault(action => action.Id == id);

    private static FixAction Check(string id, string tool) =>
        new(id, FixService.Maintenance, FixRisk.None, FixUndo.Nothing, FixCancel.Anytime, FixVerification.ToolReport, Tool: tool);
}
