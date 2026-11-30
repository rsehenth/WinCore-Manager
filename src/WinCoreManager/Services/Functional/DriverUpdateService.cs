using System.Diagnostics;
using System.IO;
using System.Management;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Services.Functional;

public sealed record InstalledDriver(string DeviceId, string Name, string Manufacturer, string Provider, string Version,
    string Inf, string HardwareId, bool? IsSigned, string? Signer, bool Present = true, string? PnpHardwareIds = null,
    string? DeviceClass = null);
public enum DriverRebootBehavior { Unknown, Never, Always, MayRequire }
public sealed record DriverCandidate(Guid Id, int Revision, string Title, string Manufacturer, string Provider,
    string HardwareId, string? Version, DateTime? DriverDate, DriverRebootBehavior Restart, bool? SignatureVerified = null,
    bool OfferedForInstallation = true, DriverInstallDetail? Restriction = null, bool Optional = false,
    string? DeviceClass = null);
public readonly record struct DriverIdentity(Guid Id, int Revision)
{
    internal bool IsValid => Id != Guid.Empty && Revision > 0;
    internal static DriverIdentity Of(DriverCandidate candidate) => new(candidate.Id, candidate.Revision);
}
public sealed record DriverSearch(IReadOnlyList<DriverCandidate> Candidates, bool Partial, bool? RestartPending,
    bool OfficialWindowsUpdate = false, bool ManagedPolicy = false);
public sealed record DriverHistoryEntry(Guid Id, int Revision, string Title, DateTime Date, int Operation, int Result, int HResult,
    string? ClientApplicationId = null, DriverInstallState? ExecutionState = null, bool? RestartRequired = null,
    DriverInstallDetail? Detail = null, bool OfficialWindowsUpdate = false, bool? RestoreRequested = null);
public sealed record DriverBackup(string Directory, IReadOnlyList<string> Exported, IReadOnlyList<string> Failed, bool Cancelled);
public sealed record DriverInstallPlan(IReadOnlyList<DriverCandidate> Candidates, IReadOnlyList<InstalledDriver> MatchingDrivers,
    IReadOnlyList<string> BackupEligibleInf, bool MayRequireRestart, bool ExecutorEnabled, bool ImpactVerified = false);
public enum DriverDownloadOutcome { Succeeded, Cancelled, Failed, NotApplicable, IdentityMismatch, PolicyBlocked, AccessDenied, EulaRequired }
public sealed record DriverDownloadResult(Guid Id, int Revision, string Title, DriverDownloadOutcome Outcome, int HResult = 0);

internal interface IDriverPlatform
{
    IReadOnlyList<InstalledDriver> Inventory(CancellationToken token);
    DriverSearch Search(CancellationToken token);
    IReadOnlyList<DriverHistoryEntry> History(CancellationToken token);
    Task<bool> ExportAsync(string inf, string directory, CancellationToken token);
    bool CanExport { get; }
}

internal interface IDriverInstallation
{
    OperationAccess Access { get; }
    bool PrepareRecovery(CancellationToken token);
    DriverInstallItem InstallOfficial(Guid operation, DriverCandidate candidate, Func<bool> sameImpact,
        Func<DriverInstallDetail?> prepareProtection, Action checkpoint, IProgress<DriverInstallProgress>? progress,
        CancellationToken token);
}

// Optional capability: only a platform backed by the real Windows Update Agent can fetch content. Downloading
// places the payload in Windows' own managed cache; it never stages or installs anything on a device.
internal interface IDriverDownload
{
    OperationAccess DownloadAccess { get; }
    DriverDownloadResult DownloadOfficial(DriverCandidate candidate, IProgress<DriverInstallProgress>? progress,
        CancellationToken token);
}

internal sealed partial class DriverUpdateService(IDriverPlatform platform, string backupRoot, bool machineScoped = false,
    IDriverInstallation? controlledInstallation = null)
{
    private readonly SemaphoreSlim _search = new(1);
    private readonly SemaphoreSlim _download = new(1);
    private readonly IDriverInstallation? _installation = controlledInstallation ?? (machineScoped ? platform as IDriverInstallation : null);
    internal bool CanExport => platform.CanExport;
    internal OperationAccess DownloadAccess => (platform as IDriverDownload)?.DownloadAccess ?? OperationAccess.Unsupported;
    internal OperationAccess InstallationAccess => _installation?.Access ?? OperationAccess.Unsupported;
    private DriverInstallExecutor Executor => new(new FunctionalStateStore(backupRoot, machineScoped));

    internal async Task<DriverInstallAttempt?> InstallAsync(DriverInstallPlan plan, Func<DriverInstallPlan, bool> confirm,
        CancellationToken token, IProgress<DriverInstallProgress>? progress = null, Action<DriverBackup>? backupCompleted = null)
    {
        if (_installation is not { Access: OperationAccess.Available } installation)
            throw new InvalidOperationException($"Driver installation is unavailable: {InstallationAccess}.");
        var live = await InventoryAsync(token);
        token.ThrowIfCancellationRequested();
        if (!plan.ExecutorEnabled || !DriverInstallExecutor.HasSameImpact(plan, live) || !confirm(plan)) return null;
        var protectionPrepared = false;
        var restoreRequested = false;
        return await Task.Run(() => Executor.Run(plan, live, _ => true,
            (operation, candidate, checkpoint, cancellation) =>
            {
                var before = platform.Inventory(cancellation);
                if (!DriverInstallExecutor.HasSameImpact(plan, before, candidate))
                    return DriverInstallItem.For(candidate, DriverInstallState.Rejected, DriverInstallDetail.ImpactChanged);
                DriverInstallDetail? PrepareProtection()
                {
                    if (protectionPrepared) return null;
                    progress?.Report(new(candidate.Title, DriverInstallPhase.Protection));
                    if (plan.BackupEligibleInf.Count > 0)
                    {
                        if (plan.BackupEligibleInf.Count > 128) return DriverInstallDetail.BackupFailed;
                        var backup = BackupAsync(plan.BackupEligibleInf, _ => true, cancellation).GetAwaiter().GetResult();
                        cancellation.ThrowIfCancellationRequested();
                        if (backup is not null) backupCompleted?.Invoke(backup);
                        if (backup is null || backup.Exported.Count != plan.BackupEligibleInf.Count || backup.Cancelled)
                            return DriverInstallDetail.BackupFailed;
                    }
                    restoreRequested = installation.PrepareRecovery(cancellation);
                    protectionPrepared = true;
                    return null;
                }
                var result = installation.InstallOfficial(operation, candidate,
                    () => DriverInstallExecutor.HasSameImpact(plan, platform.Inventory(cancellation), candidate),
                    PrepareProtection, checkpoint, progress, cancellation);
                if (result.State != DriverInstallState.Succeeded) return result with { RestoreRequested = restoreRequested };
                progress?.Report(new(candidate.Title, DriverInstallPhase.Verifying));
                IReadOnlyList<InstalledDriver> after = [];
                try { after = platform.Inventory(CancellationToken.None); }
                catch (Exception ex) when (DriverInstallExecutor.Expected(ex)) { }
                var verified = DriverInstallExecutor.HasExpectedVersion(candidate, before, after);
                return result with
                {
                    State = verified ? DriverInstallState.Succeeded : DriverInstallState.Partial,
                    Detail = verified ? null : result.RestartRequired == true
                        ? DriverInstallDetail.VerificationAfterRestart : DriverInstallDetail.VersionUnconfirmed,
                    RestoreRequested = restoreRequested,
                };
            }, () => platform.History(token), token), token);
    }

    // Download is decoupled from installation on purpose: an official offer whose device is absent (or that
    // cannot be installed unattended) may still be fetched into the WUA managed cache. Eligibility for
    // installation is unchanged and is never inferred from a successful download.
    internal static bool IsDownloadable(DriverCandidate candidate) =>
        DriverIdentity.Of(candidate).IsValid && !string.IsNullOrWhiteSpace(candidate.HardwareId) &&
        candidate.SignatureVerified is not false && candidate.Restriction is not DriverInstallDetail.NotApplicable;

    internal async Task<DriverDownloadResult> DownloadAsync(DriverCandidate candidate, CancellationToken token,
        IProgress<DriverInstallProgress>? progress = null)
    {
        if (platform is not IDriverDownload download || !IsDownloadable(candidate) || download.DownloadAccess == OperationAccess.Unsupported)
            return new(candidate.Id, candidate.Revision, candidate.Title, DriverDownloadOutcome.NotApplicable);
        if (download.DownloadAccess == OperationAccess.RequiresElevation)
            return new(candidate.Id, candidate.Revision, candidate.Title, DriverDownloadOutcome.AccessDenied);
        try
        {
            await _download.WaitAsync(token);
            try
            {
                return await Task.Run(() => download.DownloadOfficial(candidate, progress, token), token);
            }
            finally { _download.Release(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        { return new(candidate.Id, candidate.Revision, candidate.Title, DriverDownloadOutcome.Cancelled); }
    }

    internal Task<IReadOnlyList<InstalledDriver>> InventoryAsync(CancellationToken token) =>
        Task.Run(() => platform.Inventory(token), token);

    internal async Task<DriverSearch> SearchAsync(CancellationToken token)
    {
        await _search.WaitAsync(token);
        var worker = Task.Run(() =>
        {
            try { return platform.Search(token); }
            finally { _search.Release(); }
        }, CancellationToken.None);
        try { return await worker.WaitAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _ = worker.ContinueWith(task => { _ = task.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            throw;
        }
    }

    internal Task<IReadOnlyList<DriverHistoryEntry>> HistoryAsync(CancellationToken token) =>
        Task.Run(() => platform.History(token), token);

    internal Task<(IReadOnlyList<DriverHistoryEntry> Entries, bool Complete)> ReadHistorySnapshotAsync(CancellationToken token) =>
        Task.Run(() =>
        {
            bool complete = true;
            IReadOnlyList<DriverHistoryEntry> native = [];
            IReadOnlyList<DriverInstallAttempt> local = [];
            try { native = platform.History(token); }
            catch (Exception ex) when (DriverInstallExecutor.Expected(ex)) { complete = false; }
            try { if (!string.IsNullOrEmpty(backupRoot)) local = Executor.Read(); }
            catch (Exception ex) when (DriverInstallExecutor.Expected(ex)) { complete = false; }
            token.ThrowIfCancellationRequested();
            return (DriverInstallExecutor.MergeHistory(native, local), complete);
        }, token);

    internal static DriverInstallPlan Prepare(DriverSearch scan, IEnumerable<Guid> selection,
        IReadOnlyList<InstalledDriver> installed)
    {
        var ids = selection.Distinct().Take(101).ToArray();
        if (ids.Length is < 1 or > 100) throw new ArgumentException("Invalid driver selection.", nameof(selection));
        var options = scan.Candidates.Where(candidate => ids.Contains(candidate.Id)).ToArray();
        if (options.Length != ids.Length || options.Select(candidate => candidate.Id).Distinct().Count() != options.Length)
            throw new ArgumentException("Driver selection is absent or ambiguous.", nameof(selection));
        return PrepareExact(scan, options.Select(DriverIdentity.Of), installed);
    }

    internal static DriverInstallPlan PrepareExact(DriverSearch scan, IEnumerable<DriverIdentity> selection,
        IReadOnlyList<InstalledDriver> installed)
    {
        var ids = selection.Take(101).ToArray();
        if (ids.Length is < 1 or > 100 || ids.Any(id => !id.IsValid) || ids.Select(id => id.Id).Distinct().Count() != ids.Length)
            throw new ArgumentException("Invalid driver selection.", nameof(selection));
        var options = scan.Candidates.Where(candidate => ids.Contains(DriverIdentity.Of(candidate))).ToArray();
        if (options.Length != ids.Length || options.Select(DriverIdentity.Of).Distinct().Count() != ids.Length)
            throw new ArgumentException("Driver selection is absent or ambiguous.", nameof(selection));
        var matches = installed.Where(item => options.Any(option => Matches(option, item))).ToArray();
        var impactVerified = scan is { OfficialWindowsUpdate: true, Partial: false, RestartPending: false } &&
            options.All(option => IsEligible(option, matches));
        return new(Array.AsReadOnly(options), Array.AsReadOnly(matches), Array.AsReadOnly(matches.Select(item => item.Inf)
            .Where(IsExportableInf).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()),
            options.Any(option => option.Restart != DriverRebootBehavior.Never), impactVerified, impactVerified);
    }

    // The restart behavior is informational for the plan (MayRequireRestart already covers anything but Never);
    // a failed InstallationBehavior read must not make a real offer unselectable.
    internal static bool IsEligible(DriverCandidate candidate, IReadOnlyList<InstalledDriver> installed) =>
        EligibilityRestriction(candidate, installed) is null;

    // Port of StellarHub drivers.py _classify. Check every impacted device because a WUA offer can target several.
    internal static string? EligibilityRestriction(DriverCandidate candidate, IReadOnlyList<InstalledDriver> installed)
    {
        if (string.IsNullOrWhiteSpace(candidate.HardwareId))
            return "Drivers.SelectionIncompatible";
        var matches = installed.Where(item => MatchesHardware(candidate, item)).ToArray();
        var present = matches.Where(item => item.Present).ToArray();
        if (present.Length == 0) return matches.Length > 0 ? "Drivers.SelectionNoDevicePresent" : "Drivers.SelectionNoDeviceMatch";
        if (candidate.Restriction is { } restriction) return $"Drivers.OfferRestriction.{restriction}";
        if (candidate is not { OfferedForInstallation: true, SignatureVerified: not false, Title.Length: > 0 and <= 1024 })
            return "Drivers.SelectionIncompatible";
        if (!string.IsNullOrEmpty(candidate.DeviceClass) && present.Any(item => !string.IsNullOrEmpty(item.DeviceClass) &&
            !candidate.DeviceClass.Equals(item.DeviceClass, StringComparison.OrdinalIgnoreCase)))
            return "Drivers.SelectionIncompatible";
        if (Version.TryParse(candidate.Version, out var offered) &&
            present.Any(item => Version.TryParse(item.Version, out var current) && offered < current))
            return "Drivers.SelectionOlder";
        return null;
    }

    internal static bool Matches(DriverCandidate candidate, InstalledDriver driver) =>
        driver.Present && MatchesHardware(candidate, driver);

    private static bool MatchesHardware(DriverCandidate candidate, InstalledDriver driver) =>
        !string.IsNullOrWhiteSpace(candidate.HardwareId) && !string.IsNullOrWhiteSpace(driver.DeviceId) &&
        OfferedHardwareIds(candidate.HardwareId).Any(offer => driver.PnpHardwareIds is { } ids
            ? ids.Split('\n').Any(id => SameDevice(offer, id))
            : SameDevice(offer, driver.HardwareId));

    // Windows Update's DriverHardwareID is frequently a multi-string ("PCI\...;PCI\...") and may omit the device's
    // revision suffix. Match the way StellarHub matches its catalog: any offered id against any of the device's
    // ids, identical or a less/more specific form cut at a separator ("ACPI\INT340" is not a form of "ACPI\INT3400").
    internal static string[] OfferedHardwareIds(string offered) =>
        offered.Split([';', '\0'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    internal static bool SameDevice(string first, string second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase) ||
        HardwareIdPrefix(first, second) || HardwareIdPrefix(second, first);

    private static bool HardwareIdPrefix(string shorter, string longer) =>
        longer.StartsWith(shorter, StringComparison.OrdinalIgnoreCase) &&
        (longer.Length == shorter.Length || longer[shorter.Length] is '&' or '\\' or '_');

    internal async Task<DriverBackup?> BackupAsync(IEnumerable<string> selection, Func<IReadOnlyList<string>, bool> confirm,
        CancellationToken token)
    {
        var ids = selection.Take(129).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (ids.Length is < 1 or > 128 || ids.Any(inf => !IsExportableInf(inf)))
            throw new ArgumentException("Select published OEM INF names.", nameof(selection));
        if (token.IsCancellationRequested || !platform.CanExport) return null;
        var live = await InventoryAsync(token);
        if (ids.Any(inf => !live.Any(item => item.Inf.Equals(inf, StringComparison.OrdinalIgnoreCase))) ||
            !confirm(Array.AsReadOnly(ids)) || token.IsCancellationRequested) return null;

        var destination = Path.Combine(backupRoot, Guid.NewGuid().ToString("N"));
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(backupRoot, create: true);
        if (machineScoped && !MachineUninstallPolicy.IsProtectedProgramFilesDirectory(backupRoot))
            throw new UnauthorizedAccessException("Driver backup directory is not administrator-controlled.");
        pins.Pin(destination, create: true);
        var exported = new List<string>();
        var failed = new List<string>();
        foreach (var id in ids)
        {
            if (token.IsCancellationRequested) break;
            var folder = Path.Combine(destination, Path.GetFileNameWithoutExtension(id));
            try
            {
                pins.Pin(folder, create: true);
                if (await platform.ExportAsync(id, folder, token) &&
                    Directory.EnumerateFiles(folder, "*.inf", new System.IO.EnumerationOptions
                    {
                        RecurseSubdirectories = true, MaxRecursionDepth = 5, AttributesToSkip = FileAttributes.ReparsePoint,
                    }).Any(StartupPaths.IsSafeFile))
                    exported.Add(id);
                else if (!token.IsCancellationRequested) failed.Add(id);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex) when (StartupErrors.Expected(ex)) { failed.Add(id); }
        }
        var report = new DriverBackup(destination, exported.ToArray(), failed.ToArray(), token.IsCancellationRequested);
        StartupJournalFile.Save(Path.Combine(destination, "backup.json"), report, replace: false);
        return report;
    }

    internal static bool IsExportableInf(string? value) => value is not null && PublishedInf().IsMatch(value);

    [GeneratedRegex(@"\Aoem[0-9]{1,10}\.inf\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PublishedInf();
}

internal sealed partial class WindowsDriverPlatform(bool online = true) : IDriverPlatform, IDriverInstallation, IDriverDownload
{
    private const string DriverCategory = "ebfc1fc5-71a4-4f7b-9aca-3b9a503104a0";
    public bool CanExport => WindowsSessionCapabilities.IsAdministrator;
    public OperationAccess Access => !online ? OperationAccess.Unsupported : WindowsSessionCapabilities.AdministratorAccess;
    public OperationAccess DownloadAccess { get; } = GetDownloadAccess(online);

    private static OperationAccess GetDownloadAccess(bool online)
    {
        if (!online) return OperationAccess.Unsupported;
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator) || principal.IsInRole(WindowsBuiltInRole.PowerUser)
            ? OperationAccess.Available : OperationAccess.RequiresElevation;
    }

    public IReadOnlyList<InstalledDriver> Inventory(CancellationToken token)
    {
        var devices = DriverSetupApi.Read(token);
        using var query = new ManagementObjectSearcher(
            "SELECT DeviceID, DeviceName, Manufacturer, DriverProviderName, DriverVersion, InfName, HardWareID, IsSigned, Signer FROM Win32_PnPSignedDriver")
            { Options = { ReturnImmediately = true, Timeout = TimeSpan.FromSeconds(15) } };
        using var rows = query.Get();
        var result = new List<InstalledDriver>();
        foreach (ManagementBaseObject row in rows)
        {
            using (row)
            {
                token.ThrowIfCancellationRequested();
                string Read(string field) => row[field] as string ?? "";
                var id = Read("DeviceID");
                if (id.Length > 0)
                {
                    devices.TryGetValue(id, out var hardware);
                    result.Add(new(id, Read("DeviceName"), Read("Manufacturer"), Read("DriverProviderName"),
                        Read("DriverVersion"), Read("InfName"), Read("HardWareID"), row["IsSigned"] as bool?, Read("Signer"),
                        hardware?.Present == true, hardware?.Ids, hardware?.DeviceClass));
                }
            }
        }
        // Port of drivers.py _devices_for/_classify: offers are evaluated against PRESENT devices, not only
        // devices that already have a driver. A connected device that is still driver-less (its offer exists in
        // the WU catalog) must stay selectable; only the device list carries its hardware and compatible ids.
        var bound = result.Select(row => row.DeviceId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, device) in devices)
        {
            token.ThrowIfCancellationRequested();
            if (!bound.Contains(id)) result.Add(new(id, device.Name, "", "", "", "", "", null, null,
                device.Present, device.Ids, device.DeviceClass));
        }
        return result;
    }

    public DriverSearch Search(CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(4));
        using var com = new ComScope();
        dynamic session = CreateSession(com, "WinCore Manager");
        var managed = online && ManagedDriverSource();
        if (managed) return new([], true, ReadPendingRestart(com), ManagedPolicy: true);
        var searcher = CreateOfficialSearcher((object)session, com, online);
        dynamic result = SearchNative(searcher, DriverCriteria, com, token);
        var code = (int)result.ResultCode;
        if (code is not (2 or 3)) throw new InvalidOperationException($"Windows Update search result {code}.");
        dynamic updates = com.Own(result.Updates);
        var candidates = new List<DriverCandidate>();
        var count = (int)updates.Count;
        for (var i = 0; i < count; i++)
        {
            if (deadline.IsCancellationRequested)
            {
                token.ThrowIfCancellationRequested();
                throw new TimeoutException("Windows Update driver search timed out.");
            }
            using var item = new ComScope();
            dynamic update = item.Own(updates.Item(i));
            dynamic identity = item.Own(update.Identity);
            if (!Guid.TryParse((string)identity.UpdateID, out Guid id) ||
                !new DriverIdentity(id, (int)identity.RevisionNumber).IsValid) continue;
            string title = update.Title;
            var version = VersionSuffix().Match(title);
            var restriction = ReadOfferRestriction(update, item);
            candidates.Add(new(id, (int)identity.RevisionNumber, title, (string)update.DriverManufacturer,
                (string)update.DriverProvider, (string)update.DriverHardwareID, version.Success ? version.Value : null,
                (DateTime)update.DriverVerDate, ReadRestart(update, item), OfferedForInstallation:
                restriction is null, Restriction: restriction, Optional: (bool)update.BrowseOnly,
                DeviceClass: (string?)update.DriverClass));
        }
        return new(candidates, code == 3 || candidates.Count != count, ReadPendingRestart(com), OfficialWindowsUpdate: online);
    }

    public IReadOnlyList<DriverHistoryEntry> History(CancellationToken token)
    {
        using var com = new ComScope();
        dynamic session = com.Create("Microsoft.Update.Session");
        dynamic searcher = com.Own(session.CreateUpdateSearcher());
        var remaining = Math.Min(1000, (int)searcher.GetTotalHistoryCount());
        var results = new List<DriverHistoryEntry>();
        for (var offset = 0; offset < remaining; offset += 100)
        {
            token.ThrowIfCancellationRequested();
            using var page = new ComScope();
            dynamic batch = page.Own(searcher.QueryHistory(offset, Math.Min(remaining - offset, 100)));
            for (int i = 0, count = batch.Count; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                using var entry = new ComScope();
                dynamic row = entry.Own(batch.Item(i));
                string? client = row.ClientApplicationID;
                var isDriver = IsDriverClient(client);
                if (!isDriver)
                {
                    dynamic categories = entry.Own(row.Categories);
                    for (int j = 0, categoryCount = categories.Count; j < categoryCount; j++)
                    {
                        dynamic category = entry.Own(categories.Item(j));
                        if (DriverCategory.Equals((string)category.CategoryID, StringComparison.OrdinalIgnoreCase))
                        { isDriver = true; break; }
                    }
                }
                if (!isDriver) continue;
                dynamic identity = entry.Own(row.UpdateIdentity);
                if (Guid.TryParse((string)identity.UpdateID, out Guid id))
                    results.Add(new(id, (int)identity.RevisionNumber, (string)row.Title,
                        DateTime.SpecifyKind((DateTime)row.Date, DateTimeKind.Utc), (int)row.Operation,
                        (int)row.ResultCode, (int)row.HResult, client, OfficialWindowsUpdate: (int)row.ServerSelection == WindowsUpdateServer));
            }
        }
        return results;
    }

    public async Task<bool> ExportAsync(string inf, string directory, CancellationToken token)
    {
        if (!CanExport || !DriverUpdateService.IsExportableInf(inf) || !StartupPaths.IsSafeDirectory(directory))
            return false;
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"))
        { WorkingDirectory = Environment.SystemDirectory };
        foreach (var value in new[] { "/export-driver", inf, directory }) start.ArgumentList.Add(value);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(3));
        var result = await ProcessRunner.RunAsync(start, cancellationToken: deadline.Token);
        return result is { ExitCode: 0, HasExitCode: true, Cancelled: false, Interrupted: false, StartFailed: false };
    }

    private static DriverRebootBehavior ReadRestart(dynamic update, ComScope com)
    {
        try
        {
            dynamic behavior = com.Own(update.InstallationBehavior);
            return (int)behavior.RebootBehavior switch
            { 0 => DriverRebootBehavior.Never, 1 => DriverRebootBehavior.Always, 2 => DriverRebootBehavior.MayRequire, _ => DriverRebootBehavior.Unknown };
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return DriverRebootBehavior.Unknown; }
    }

    private static bool? ReadPendingRestart(ComScope com)
    {
        try { return (bool)((dynamic)com.Create("Microsoft.Update.SystemInfo")).RebootRequired; }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return null; }
    }

    [GeneratedRegex(@"[0-9]+(?:\.[0-9]+){2,3}$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionSuffix();


    private sealed class ComScope : IDisposable
    {
        private readonly List<object> _objects = [];
        public object Create(string progId) => Own(Activator.CreateInstance(Type.GetTypeFromProgID(progId, true)!)!);
        public object Own(object rcw)
        {
            _objects.Add(rcw);
            return rcw;
        }
        public void Dispose()
        {
            for (var i = _objects.Count - 1; i >= 0; i--)
                if (Marshal.IsComObject(_objects[i])) Marshal.ReleaseComObject(_objects[i]);
        }
    }
}
