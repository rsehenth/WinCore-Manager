using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal sealed record ManualAppDataReviewScope(Guid Id, string FolderPath, CleanupDirectoryIdentity DirectoryIdentity,
    DateTimeOffset AuthorizedAt, DateTimeOffset ExpiresAt)
{
    internal static readonly TimeSpan Retention = TimeSpan.FromMinutes(15);
}

internal sealed record PostUninstallTarget(InstalledProgram Program, string? Location = null,
    CleanupDirectoryIdentity? DirectoryIdentity = null, string? Executable = null, string? ExecutableFingerprint = null,
    CleanupFileIdentity? ExecutableIdentity = null, string? Limitation = null)
{
    internal IReadOnlyList<InstalledProgram> InventoryBeforeUninstall { get; init; } = [];
    internal IReadOnlyDictionary<string, PostUninstallRegistryEvidence> RegistryBeforeUninstall { get; init; } =
        new Dictionary<string, PostUninstallRegistryEvidence>(StringComparer.OrdinalIgnoreCase);
    internal string? ReferenceExecutable { get; init; }
    internal ResidueIdentitySnapshot? IdentitySnapshot { get; init; }
    internal Guid? SavedSnapshotId { get; init; }
    internal HistoricalMachineAnchor? HistoricalAnchor { get; init; }
    internal ResidueInvestigationFocus? InvestigationFocus { get; init; }
    internal ManualAppDataReviewScope? ManualAppDataReview { get; init; }
    internal RegistryPruneCheckpoints RegistryPruning { get; } = new();
}

internal sealed record PostUninstallRegistryEvidence(string Fingerprint, long? LastWrite);

internal sealed record PostUninstallReview(PostUninstallTarget Target, IReadOnlyList<ResidueItem> Items, string? Limitation = null)
{
    internal bool AbsenceVerified { get; init; }
    internal bool OrphanArpVerified { get; init; }
    internal ResidueFileInvestigation? Investigation { get; init; }
    internal ResidueRegistryInvestigation? RegistryInvestigation { get; init; }
    /// <summary>Candidatos detectados nos locais verificados, mas protegidos ou não elegíveis (somente leitura).</summary>
    internal IReadOnlyList<ResidueItem> NonEligibleItems { get; init; } = [];
    internal int ProtectedCount => NonEligibleItems.Count(item => item.Policy?.Classification == ResiduePolicyClass.Protected ||
        item.Policy is null && item.Confidence == ResidueConfidence.Protected);
    internal int IneligibleCount => NonEligibleItems.Count - ProtectedCount;

    public string Status
    {
        get
        {
            var loc = LocalizationService.Current;
            var program = Target.Program.Name;
            if (Limitation == "Uninstaller.Residue.SavedIdentity")
                return loc["Uninstaller.Residue.SavedIdentity"];
            if (Investigation is { } investigation)
            {
                var state = Limitation == "Uninstaller.Residue.Canceled" || investigation.State == ResidueInvestigationState.Canceled ? ResidueInvestigationState.Canceled
                    : Limitation is not null || RegistryInvestigation?.Partial == true ? ResidueInvestigationState.Partial : investigation.State;
                var summary = loc.Format($"Uninstaller.Investigation.Status.{state}", program);
                var outcomes = Items.Count + NonEligibleItems.Count == 0
                    ? loc["Uninstaller.Investigation.Empty"]
                    : loc.Format("Uninstaller.Investigation.Items", Items.Count + NonEligibleItems.Count, Items.Count);
                var details = investigation.Coverage.Where(source => source.State != ResidueSourceState.Completed &&
                        source.State != ResidueSourceState.Canceled)
                    .Select(source => loc.Format($"Uninstaller.Investigation.Source.{source.State}", loc[source.Source]))
                    .Distinct();
                if (Limitation is not (null or "Uninstaller.Residue.Metadata" or "Uninstaller.Investigation.Partial" or "Uninstaller.Residue.Canceled"))
                    details = details.Append(loc[Limitation]);
                // Found is not confirmed: say so when no item has proven ownership.
                if (Items.Count + NonEligibleItems.Count > 0 &&
                    !Items.Any(item => item.Policy is null || item.Policy.Ownership == ResidueOwnership.Exclusive))
                    outcomes += " " + loc["Uninstaller.Investigation.NoneConfirmed"];
                return string.Join("\n", new[] { summary, outcomes }.Concat(details));
            }
            if (Items.Count + NonEligibleItems.Count > 0)
                return loc.Format("Uninstaller.Residue.Found", program, Items.Count + NonEligibleItems.Count) +
                    (Limitation is null ? "" : "\n" + loc[Limitation]);
            return Limitation is null ? loc.Format("Uninstaller.Residue.None", program)
                : loc.Format("Uninstaller.Residue.Incomplete", program, loc[Limitation]);
        }
    }

    public PostUninstallReview Intersect(PostUninstallReview current)
    {
        var preserved = new List<ResidueItem>(current.NonEligibleItems);
        var selectable = new List<ResidueItem>();
        foreach (var candidate in current.Items)
        {
            if (Items.Any(previous => SameCandidate(previous, candidate)))
                selectable.Add(candidate);
            else if (candidate.Policy is { } decision)
            {
                var changed = decision with
                {
                    Classification = ResiduePolicyClass.Unavailable, Reason = ResiduePolicyReason.Changed,
                    Risk = ResidueRemovalRisk.Blocked, Revision = null,
                };
                if (candidate.Investigation is { } file) preserved.Add(file.ToReviewItem(policy: changed));
                else if (candidate.RegistryInvestigation is { } key) preserved.Add(key.ToReviewItem(policy: changed));
            }
        }
        var staleLimitation = current.Limitation is null &&
            Limitation is "Uninstaller.Residue.Limit" or "Uninstaller.Residue.Metadata" or "Uninstaller.Investigation.Partial" or "Uninstaller.RegistryDiscovery.Partial"
            && (current.Investigation?.State == ResidueInvestigationState.Completed)
            && (current.RegistryInvestigation?.Partial != true);
        return current with { Items = selectable, NonEligibleItems = preserved, Limitation = staleLimitation ? null : current.Limitation ?? Limitation };
    }

    internal static bool SameCandidate(ResidueItem previous, ResidueItem candidate) =>
        previous.Category == candidate.Category && previous.Is64BitView == candidate.Is64BitView &&
        string.Equals(previous.Location, candidate.Location, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(previous.ValueName, candidate.ValueName, StringComparison.OrdinalIgnoreCase) &&
        (previous.Policy is not null || candidate.Policy is not null
            ? previous.Policy is { CanSelect: true } && previous.Policy == candidate.Policy &&
                previous.ValueType == candidate.ValueType && previous.RegistryInvestigation?.Scope == candidate.RegistryInvestigation?.Scope &&
                string.Equals(previous.RegistryInvestigation?.PhysicalPath, candidate.RegistryInvestigation?.PhysicalPath, StringComparison.OrdinalIgnoreCase)
            : previous.Fingerprint is not null && previous.Fingerprint == candidate.Fingerprint &&
                previous.ObservedRegistryWrite == candidate.ObservedRegistryWrite);
}

internal interface IPostUninstallResidues
{
    Task<PostUninstallReview?> ReviewHistoricalMachineAsync(ResidueIdentitySnapshot hint, IProgramInventoryService inventory,
        CancellationToken token) => Task.FromResult<PostUninstallReview?>(null);
    Task<PostUninstallReview?> ReviewHistoricalMachineAsync(InstalledProgram clue, IProgramInventoryService inventory,
        CancellationToken token) => Task.FromResult<PostUninstallReview?>(null);
    Task<PostUninstallReview?> ReviewHistoricalUserAsync(ResidueIdentitySnapshot hint, IProgramInventoryService inventory,
        CancellationToken token) => Task.FromResult<PostUninstallReview?>(null);
    Task<PostUninstallReview?> ReviewHistoricalUserAsync(InstalledProgram clue, IProgramInventoryService inventory,
        CancellationToken token) => Task.FromResult<PostUninstallReview?>(null);
    Task<ResidueIdentitySnapshot?> LoadSnapshotAsync(Guid id) => Task.FromResult<ResidueIdentitySnapshot?>(null);
    Task<IReadOnlyList<PostUninstallTarget>> CaptureAsync(IReadOnlyList<InstalledProgram> programs, CancellationToken token);
    Task<PostUninstallReview> ScanAsync(PostUninstallTarget target, IProgramInventoryService inventory, CancellationToken token);
    Task<PostUninstallReview> ScanAsync(PostUninstallTarget target, IProgramInventoryService inventory,
        Action<ResidueScanProgress>? onProgress, CancellationToken token) => ScanAsync(target, inventory, token);
}

/// <summary>Verifica somente locais atribuíveis por metadados guardados antes da execução oficial.</summary>
internal sealed partial class PostUninstallResidues(
    ResiduePathRules rules, IResidueRegistryReader registry, IResidueQuarantineService? quarantine,
    Func<InstalledProgram, bool?> entryExists, Func<string, bool>? pendingFileOperations = null,
    IReadOnlyList<PostUninstallShortcutRoot>? shortcutRoots = null,
    IReadOnlyList<IStartupSource>? startupSources = null, ResidueIdentitySnapshotStore? snapshotStore = null,
    IRegistryInvestigationReader? registryInvestigationReader = null,
    Func<string, HistoricalMachineAnchor?>? historicalAnchorForTest = null,
    OrphanArpVerifier? orphanArpVerifier = null) : IPostUninstallResidues
{
    private const string Limit = "Uninstaller.Residue.Limit";
    private const string ReadError = "Uninstaller.Residue.ReadError";
    private const string Metadata = "Uninstaller.Residue.Metadata";
    private const string Changed = "Uninstaller.Residue.Identity";
    private static readonly TimeSpan ScanBudget = TimeSpan.FromSeconds(5);
    private static readonly HashSet<string> InstallationValueNames = new(StringComparer.OrdinalIgnoreCase)
        { "ProductCode", "InstallDir", "InstallLocation", "InstallPath" };

    public async Task<IReadOnlyList<PostUninstallTarget>> CaptureAsync(
        IReadOnlyList<InstalledProgram> programs, CancellationToken token)
    {
        var targets = new List<PostUninstallTarget>(programs.Count);
        using (var budget = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            budget.CancelAfter(ScanBudget);
            var boundedToken = budget.Token;
            foreach (var program in programs)
            {
                try
                {
                    targets.Add(await Task.Run(() => Capture(program, boundedToken), boundedToken)
                        .WaitAsync(boundedToken).ConfigureAwait(false));
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    targets.AddRange(programs.Skip(targets.Count).Select(entry => new PostUninstallTarget(entry, Limitation: Limit)));
                    break;
                }
            }
        }

        using var identityBudget = CancellationTokenSource.CreateLinkedTokenSource(token);
        identityBudget.CancelAfter(TimeSpan.FromSeconds(Math.Min(15, ScanBudget.TotalSeconds * Math.Max(1, targets.Count))));
        var identityToken = identityBudget.Token;
        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            try
            {
                targets[i] = await StartupInventory.RunOnSta(() => CaptureWithIdentity(target, identityToken), identityToken)
                    .WaitAsync(identityToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                return targets.Select((entry, index) => index < i ? entry : entry with { Limitation = entry.Limitation ?? Limit }).ToArray();
            }
        }
        return targets;
    }

    public Task<ResidueIdentitySnapshot?> LoadSnapshotAsync(Guid id) =>
        Task.Run(() => snapshotStore?.Load(id));

    private PostUninstallTarget CaptureWithIdentity(PostUninstallTarget target, CancellationToken token)
    {
        try
        {
            var identity = CaptureIdentity(target, token);
            target = target with { IdentitySnapshot = identity };
            token.ThrowIfCancellationRequested();
            if (snapshotStore is null || identity.Observations.Count == 0) return target;
            if (snapshotStore.Save(identity)) return target with { SavedSnapshotId = identity.Id };
        }
        catch (Exception ex) when (IsReadError(ex) || StartupErrors.Expected(ex))
        {
            TraceFailure(ex);
        }

        return target with
        {
            IdentitySnapshot = target.IdentitySnapshot is { } snapshot
                ? snapshot with { Limitations = [.. snapshot.Limitations, new(ResidueIdentitySource.Persistence, ResidueIdentityIssue.Unavailable)] }
                : null,
            Limitation = target.Limitation ?? ReadError,
        };
    }

    private PostUninstallTarget Capture(InstalledProgram program, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (program.Kind == ProgramKind.StoreApp) return new(program);
        if (!HasSufficientIdentity(program)) return new(program, Normalize(program.InstallLocation), Limitation: Metadata);
        var target = CaptureInstallation(program, token);
        var baseline = new Dictionary<string, PostUninstallRegistryEvidence>(StringComparer.OrdinalIgnoreCase);
        var limitation = target.Limitation;
        foreach (var path in ProductRegistryPaths(program))
        {
            token.ThrowIfCancellationRequested();
            if (rules.DescribeRegistryProtection($@"HKEY_CURRENT_USER\{path}", []) is not null) continue;
            try
            {
                var contents = registry.ReadSmallLeaf(ResidueRegistryHive.CurrentUser, path, is64BitView: true);
                if (contents is not null && GetRegistryEvidence(target, path, contents) is { } evidence)
                    baseline.Add(path, evidence);
            }
            catch (Exception ex) when (IsReadError(ex))
            {
                TraceFailure(ex);
                limitation ??= LimitationFor(ex);
            }
        }
        return target with
        {
            Limitation = limitation,
            RegistryBeforeUninstall = baseline,
            ReferenceExecutable = CaptureReferenceExecutable(target),
        };
    }

    private PostUninstallTarget CaptureInstallation(InstalledProgram program, CancellationToken token)
    {
        var location = Normalize(program.InstallLocation) ??
            (InstallerMetadataEnricher.IsSharedBootstrapperCache(program.InnoAppPath) ? null : Normalize(program.InnoAppPath));
        try
        {
            if (location is null && program.IsMsi)
                location = Normalize(WindowsMsiInventory.ReadInstallLocation(program.MsiProductCode, program.MsiContext));
            if (location is null) return new(program, Limitation: Metadata);
            if (!IsDedicatedLocation(program, location) && !IsCustomMachineInstallLocation(program, location) &&
                !IsCustomUserInstallLocation(program, location))
                return new(program, location);
            if (!ProbePath(location)) return new(program, location);
            var attributes = ReadAttributes(location);
            if (attributes is null) return new(program, location);
            if (!UninstallPlanner.IsPlainLocalPath(location, directory: true) || !ResidueFileGuard.PathIsCanonical(location))
                return new(program, location, Limitation: ReadError);
            using var handle = ResidueFileGuard.OpenCleanupFile(location, deleting: false);
            var identity = ResidueFileGuard.ReadCleanupDirectoryIdentity(handle, location);
            if (identity is null) return new(program, location, Limitation: ReadError);

            if (!RegisteredProgramIcon.TryParse(program.DisplayIconRegistration, out var executable, out _) ||
                !Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                StartupPaths.Indirect.Contains(Path.GetFileName(executable)) ||
                !string.Equals(Path.GetDirectoryName(executable), location, StringComparison.OrdinalIgnoreCase) ||
                !ResidueNameMatcher.IsExactProductName(program.Name, Path.GetFileNameWithoutExtension(executable)))
                return new(program, location, identity);

            if (ReadAttributes(executable) is not { } file) return new(program, location, identity);
            if (rules.DescribeFileSystemProtection(executable, file.HasFlag(FileAttributes.ReparsePoint)) is not null)
                return new(program, location, identity);
            using var executableHandle = ResidueFileGuard.OpenCleanupFile(executable, deleting: false);
            var executableIdentity = ResidueFileGuard.ReadCleanupIdentity(executableHandle, executable);
            var inspection = Inspect(executable, token);
            return executableIdentity is not null &&
                inspection is { IsDirectory: false, HasHardLinks: false, HasReparsePoint: false, Complete: true }
                ? new(program, location, identity, executable, inspection.Fingerprint, executableIdentity)
                : new(program, location, identity);
        }
        catch (Exception ex) when (IsReadError(ex))
        {
            TraceFailure(ex);
            return new(program, location, Limitation: ReadError);
        }
    }

    internal static bool HasSufficientIdentity(InstalledProgram program)
    {
        var product = ResidueNameMatcher.TrimProductName(program.Name);
        return EligibleSegment(product) && (ResiduePathRules.IsUninstallEntryPath(program.RegistryPath) || program.MsiProductCode != Guid.Empty);
    }

    public Task<PostUninstallReview> ScanAsync(PostUninstallTarget target, IProgramInventoryService inventory, CancellationToken token) =>
        ScanAsync(target, inventory, onProgress: null, token);

    public async Task<PostUninstallReview> ScanAsync(PostUninstallTarget target, IProgramInventoryService inventory,
        Action<ResidueScanProgress>? onProgress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var installed = (IReadOnlyList<InstalledProgram>)Array.Empty<InstalledProgram>();
        string? inventoryIssue = null;
        using var inventoryBudget = CancellationTokenSource.CreateLinkedTokenSource(token);
        inventoryBudget.CancelAfter(ScanBudget);
        try
        {
            onProgress?.Invoke(new ResidueScanProgress(target.Program.Name, ResidueScanPhase.Inventory));
            var boundedToken = inventoryBudget.Token;
            installed = await Task.Run(() => inventory is RegistryProgramScanner scanner
                    ? scanner.ReadForResidueVerificationAsync(boundedToken)
                    : inventory.GetInstalledProgramsAsync(boundedToken), boundedToken)
                .WaitAsync(boundedToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            inventoryIssue = Limit;
        }
        catch (Exception ex) when (IsReadError(ex))
        {
            TraceFailure(ex);
            inventoryIssue = LimitationFor(ex);
        }

        if (target.HistoricalAnchor is { } historical)
        {
            var isOrphanArpAnchor = historical.Kind == HistoricalAnchorKind.OrphanMachineArp;
            var otherConflicting = installed.Any(other =>
                !(isOrphanArpAnchor && SameRegistration(target.Program, other)) &&
                ConflictsWith(target.Location, target.Program.Name, other));
            if (inventoryIssue is not null || installed.Count > 8192 || otherConflicting ||
                (!isOrphanArpAnchor && !IsHistoricalRegistrationAbsent(target.Program, entryExists)))
                return new(target, [], "Uninstaller.Residue.InstallationUnverified");
            if (!isOrphanArpAnchor && (historicalAnchorForTest ?? ReadHistoricalAnchor)(historical.Image) != historical)
                return new(target, [], HistoricalEvidenceMissing);
        }

        var competitors = target.InventoryBeforeUninstall
            .Where(other => !ReferenceEquals(other, target.Program)).Concat(installed)
            .Take(16385).ToArray();
        // Discovery and the existing eligibility check are independent. Each lane owns its results.
        var investigationTask = StartupInventory.RunOnSta(
            () => new ResidueFileInvestigator(rules, shortcutRoots ?? []).Scan(target, competitors, onProgress, token,
                inventoryAvailable: inventoryIssue is null), token);
        var authorizationTask = VerifyExistingAsync();
        var investigation = await investigationTask.ConfigureAwait(false);
        var runningImages = RunningImages(investigation.Candidates);
        var advancedReader = registryInvestigationReader ?? (registry is WindowsResidueRegistry ? new WindowsRegistryInvestigationReader() : null);
        var arpVerifier = orphanArpVerifier ?? new OrphanArpVerifier(rules);
        var registryDiscovery = advancedReader is null ? null : await Task.Run(() =>
            new ResidueRegistryInvestigator(advancedReader, orphanArpVerifier: arpVerifier)
                .Scan(target, competitors, investigation, onProgress, token, installed, runningImages)).ConfigureAwait(false);
        var legacy = await authorizationTask.ConfigureAwait(false);
        if (inventoryIssue is not null)
            investigation = investigation with
            {
                Coverage = [..investigation.Coverage, new("Uninstaller.Investigation.Inventory", null,
                    inventoryIssue == Limit ? ResidueSourceState.Limited : ResidueSourceState.Unavailable, 0, TimeSpan.Zero)],
            };
        if (token.IsCancellationRequested && investigation.Candidates.Count == 0 && registryDiscovery is null)
            token.ThrowIfCancellationRequested();

        var sameProductLive = installed.Any(other => SameRegistration(target.Program, other) ||
            string.Equals(ResidueNameMatcher.TrimProductName(target.Program.Name),
                ResidueNameMatcher.TrimProductName(other.Name), StringComparison.OrdinalIgnoreCase));
        var otherSameProductLive = installed.Any(other => !SameRegistration(target.Program, other) &&
            string.Equals(ResidueNameMatcher.TrimProductName(target.Program.Name),
                ResidueNameMatcher.TrimProductName(other.Name), StringComparison.OrdinalIgnoreCase));
        var hasVerifiedOrphanArp = registryDiscovery?.Findings.Any(f => f.Source == RegistryInvestigationSource.Arp && f.OrphanArpVerified) == true;
        var orphanArpAllowed = hasVerifiedOrphanArp && inventoryIssue is null && !token.IsCancellationRequested &&
            !WinGetNative.WindowsInstallerBusy() && !otherSameProductLive;
        var policy = new ResidueOwnershipPolicy(target, rules, investigation, WindowsSessionCapabilities.CurrentUserSid(),
            legacy.AbsenceVerified && inventoryIssue is null && !token.IsCancellationRequested,
            sameProductLive || legacy.Limitation == "Uninstaller.Residue.InstallationUnverified", DateTimeOffset.UtcNow,
            orphanArpAllowed: orphanArpAllowed);
        var fileDecisions = policy.ClassifyFiles(registryDiscovery, runningImages);
        var findings = investigation.Candidates.ToDictionary(candidate => candidate.Path, StringComparer.OrdinalIgnoreCase);
        var registryCandidates = registryDiscovery?.Findings ?? [];
        var authorized = token.IsCancellationRequested || sameProductLive ? [] : legacy.Items.Where(item =>
            item.IsRegistry
                ? !registryCandidates.Any(candidate => SameRegistry(candidate, item) && candidate.IsProtected)
                : !fileDecisions.TryGetValue(item.Location, out var decision) ||
                    (decision.Classification == ResiduePolicyClass.Exclusive ||
                     decision is { Classification: ResiduePolicyClass.Inconclusive, CanSelect: false })).ToArray();
        var existingFiles = new HashSet<string>(authorized.Where(item => !item.IsRegistry).Select(item => item.Location),
            StringComparer.OrdinalIgnoreCase);
        var existingObservations = legacy.NonEligibleItems.Where(item => !item.IsRegistry)
            .ToLookup(item => item.Location, StringComparer.OrdinalIgnoreCase);
        var oldRegistry = legacy.NonEligibleItems.Where(item => item.IsRegistry).ToArray();
        var observations = legacy.NonEligibleItems.Concat(legacy.Items.Except(authorized))
            .Where(item => item.IsRegistry
                ? !registryCandidates.Any(candidate => SameRegistry(candidate, item)) : !findings.ContainsKey(item.Location))
            .Concat(investigation.Candidates.Where(item => !existingFiles.Contains(item.Path))
                .Select(item => item.ToReviewItem(existingObservations[item.Path].OrderByDescending(old => old.Confidence).FirstOrDefault(),
                    fileDecisions[item.Path])))
            .Concat(registryCandidates.Where(candidate => !authorized.Any(old => SameRegistry(candidate, old)))
                .Select(candidate => candidate.ToReviewItem(oldRegistry.FirstOrDefault(old => SameRegistry(candidate, old)),
                    policy.ClassifyRegistry(candidate)))).ToArray();
        if (target.HistoricalAnchor is not null)
        {
            observations = observations.Select(item =>
            {
                if (item.Policy is not { CanSelect: true } policyDecision || HistoricalCandidate(target, item)) return item;
                var blocked = policyDecision with { Classification = ResiduePolicyClass.Inconclusive,
                    Reason = ResiduePolicyReason.InsufficientEvidence, Risk = ResidueRemovalRisk.Blocked, Revision = null };
                return item.Investigation is { } file ? file.ToReviewItem(item, blocked)
                    : item.RegistryInvestigation!.ToReviewItem(item, blocked);
            }).ToArray();
            authorized = [];
        }
        var selectableItems = authorized.Concat(observations.Where(item => item.Policy?.CanSelect == true)).ToArray();
        var effectiveLegacyLimitation = legacy.Limitation == Metadata && selectableItems.Length > 0
            ? null
            : legacy.Limitation == "Uninstaller.Residue.InstallationUnverified" && orphanArpAllowed &&
              selectableItems.Any(item => item.RegistryInvestigation?.OrphanArpVerified == true)
                ? null : legacy.Limitation;
        return legacy with
        {
            Items = selectableItems,
            NonEligibleItems = observations.Where(item => item.Policy?.CanSelect != true).ToArray(),
            Investigation = investigation,
            RegistryInvestigation = registryDiscovery,
            OrphanArpVerified = orphanArpAllowed && selectableItems.Any(item => item.RegistryInvestigation?.OrphanArpVerified == true),
            Limitation = token.IsCancellationRequested ? "Uninstaller.Residue.Canceled" :
                effectiveLegacyLimitation ?? (investigation.State == ResidueInvestigationState.Partial ? "Uninstaller.Investigation.Partial" :
                    registryDiscovery?.Partial == true ? "Uninstaller.RegistryDiscovery.Partial" : null),
        };

        static bool SameRegistry(RegistryInvestigationFinding candidate, ResidueItem item) =>
            item.IsRegistry && string.Equals(candidate.Location, item.Location, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(candidate.ValueName, item.ValueName, StringComparison.OrdinalIgnoreCase) &&
            (candidate.Scope.View == RegistryInvestigationView.Shared ||
                item.Is64BitView == (candidate.Scope.View == RegistryInvestigationView.Registry64));

        async Task<PostUninstallReview> VerifyExistingAsync()
        {
            if (inventoryIssue is not null) return new(target, [], inventoryIssue);
            if (target.Program.Kind == ProgramKind.StoreApp)
            {
                var absent = entryExists(target.Program) == false &&
                    !installed.Any(other => SameRegistration(target.Program, other) ||
                        !string.IsNullOrWhiteSpace(target.Program.OptionalPackageFamily) &&
                        string.Equals(target.Program.OptionalPackageFamily, other.OptionalPackageFamily, StringComparison.OrdinalIgnoreCase));
                return new(target, [], absent ? null : "Uninstaller.Residue.InstallationUnverified") { AbsenceVerified = absent };
            }
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
            budget.CancelAfter(ScanBudget);
            try
            {
                return await StartupInventory.RunOnSta(
                    () => Scan(target, installed, budget.Token, onProgress, investigateFiles: false), budget.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return new(target, [], token.IsCancellationRequested ? "Uninstaller.Residue.Canceled" : Limit);
            }
            catch (Exception ex) when (IsReadError(ex))
            {
                TraceFailure(ex);
                return new(target, [], LimitationFor(ex));
            }
        }
    }

    private static HashSet<string> RunningImages(IEnumerable<ResidueCandidateEvidence> candidates)
    {
        var images = candidates.Where(item => item.Content == ResidueContentKind.Executable)
            .ToLookup(item => Path.GetFileNameWithoutExtension(item.Path), StringComparer.OrdinalIgnoreCase);
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (images.Count == 0) return running;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                string? name = null;
                try
                {
                    name = process.ProcessName;
                    if (!images.Contains(name)) continue;
                    if (process.MainModule?.FileName is { } image) running.Add(image);
                    else running.UnionWith(images[name].Select(item => item.Path));
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException
                                           or NotSupportedException)
                {
                    if (name is not null) running.UnionWith(images[name].Select(item => item.Path));
                }
            }
        }
        return running;
    }

    internal PostUninstallReview Scan(PostUninstallTarget target, IReadOnlyList<InstalledProgram> installed,
        CancellationToken token, Action<ResidueScanProgress>? onProgress = null, bool investigateFiles = true)
    {
        token.ThrowIfCancellationRequested();
        var program = target.Program;
        var product = ResidueNameMatcher.TrimProductName(program.Name);
        if (!EligibleSegment(product) || (!ResiduePathRules.IsUninstallEntryPath(program.RegistryPath) && program.MsiProductCode == Guid.Empty))
            return new(target, [], Metadata);
        if (installed.Count > 8192 || target.InventoryBeforeUninstall.Count > 8192) return new(target, [], Limit);
        if (WinGetNative.WindowsInstallerBusy() || entryExists(program) != false ||
            installed.Any(other => SameRegistration(program, other)))
            return new(target, [], "Uninstaller.Residue.InstallationUnverified");
        if (target.Location is { } scope && pendingFileOperations?.Invoke(scope) == true)
            return new(target, [], "Uninstaller.Residue.Reboot");

        // Preserve shared ownership evidence even when two related apps disappear in the same batch.
        var otherPrograms = target.InventoryBeforeUninstall
            .Where(other => !ReferenceEquals(other, program)).Concat(installed).ToArray();
        var shared = otherPrograms.Any(other => ConflictsWith(target.Location, product, other));

        var items = new List<ResidueItem>();
        var nonEligible = new List<ResidueItem>();
        var limitation = target.Limitation;
        Probe(() => ScanFiles(target, items, nonEligible, shared, onProgress, token));
        foreach (var (path, source) in investigateFiles ? AdditionalDirectories(program) : [])
        {
            token.ThrowIfCancellationRequested();
            if (SamePath(target.Location, path)) continue;
            Probe(() => ScanAdditionalDirectory(program.Name, path, source, nonEligible, onProgress));
        }
        foreach (var path in ProductRegistryPaths(program))
        {
            token.ThrowIfCancellationRequested();
            var sharedKey = shared || otherPrograms.Any(other => ResidueNameMatcher.MatchesPublisherName(other.Publisher, product) ||
                path.Equals($@"SOFTWARE\{other.Publisher.Trim()}", StringComparison.OrdinalIgnoreCase));
            Probe(() => ScanRegistry(target, path, items, nonEligible, sharedKey, onProgress));
            Probe(() => ScanMachineRegistry(target, path, is64BitView: true, nonEligible, onProgress));
            if (Environment.Is64BitOperatingSystem)
                Probe(() => ScanMachineRegistry(target, path, is64BitView: false, nonEligible, onProgress));
        }
        if (target.ReferenceExecutable is { } reference)
        {
            if (target.Executable is null)
                Probe(() => ScanUnverifiedExecutable(target, reference, nonEligible, onProgress));
            var startupVerified = true;
            var startupReference = false;
            foreach (var (hive, view, path) in StartupRegistryLocations())
            {
                token.ThrowIfCancellationRequested();
                startupVerified &= Probe(() => startupReference |= ScanStartupRegistry(program.Name, reference, hive, view, path,
                    nonEligible, onProgress, token));
            }
            foreach (var root in shortcutRoots ?? [])
            {
                if (!investigateFiles && !root.IsStartup) continue;
                var complete = Probe(() => ScanShortcuts(program, reference, root, nonEligible, onProgress, token,
                    () => startupReference |= root.IsStartup));
                if (root.IsStartup) startupVerified &= complete;
            }
            if (startupReference || !startupVerified)
            {
                var executable = items.Find(item => SamePath(item.Location, reference));
                if (executable is not null)
                {
                    items.Remove(executable);
                    AddNonEligible(nonEligible, executable.Category, executable.Location, ResidueConfidence.Protected,
                        LocalizationService.Source(startupReference ? "Uninstaller.Residue.ReferencedExecutable" : ReadError),
                        executable.SizeBytes, "Uninstaller.Residue.ExecutableSource");
                }
            }
        }
        token.ThrowIfCancellationRequested();
        return entryExists(program) == false && !WinGetNative.WindowsInstallerBusy()
            ? new PostUninstallReview(target, items, limitation) { NonEligibleItems = nonEligible, AbsenceVerified = true }
            : new(target, [], "Uninstaller.Residue.InstallationUnverified");

        bool Probe(Action action)
        {
            try { action(); return true; }
            catch (Exception ex) when (IsReadError(ex))
            {
                TraceFailure(ex);
                if (limitation is null or Metadata) limitation = LimitationFor(ex);
                return false;
            }
        }
    }

    private void ScanFiles(PostUninstallTarget target, List<ResidueItem> items, List<ResidueItem> nonEligible, bool shared,
        Action<ResidueScanProgress>? onProgress, CancellationToken token)
    {
        if (target.Location is not { } location) return;
        onProgress?.Invoke(new ResidueScanProgress(target.Program.Name, ResidueScanPhase.Files, location));
        if (!ProbePath(location) || ReadAttributes(location) is not { } attributes) return;
        if (shared)
        {
            AddNonEligible(nonEligible, ResidueCategory.Folder, location, ResidueConfidence.Protected,
                LocalizationService.Source("Uninstaller.Residue.SharedEvidence"), source: "Uninstaller.Residue.InstallSource");
            return;
        }
        if (rules.DescribeFileSystemProtection(location, attributes.HasFlag(FileAttributes.ReparsePoint)) is { } protection)
        {
            AddNonEligible(nonEligible, ResidueCategory.Folder, location, ResidueConfidence.Protected, protection,
                source: "Uninstaller.Residue.InstallSource");
            return;
        }
        if (!IsDedicatedLocation(target.Program, location))
        {
            if (ResiduePathRules.IsUninstallEntryPath(target.Program.RegistryPath) &&
                ResidueNameMatcher.IsExactProductName(target.Program.Name, Path.GetFileName(location)))
            {
                AddNonEligible(nonEligible, ResidueCategory.Folder, location, ResidueConfidence.Protected,
                    LocalizationService.Source("Uninstaller.Residue.ProtectedLocation"), source: "Uninstaller.Residue.InstallSource");
            }
            return;
        }
        if (!UninstallPlanner.IsPlainLocalPath(location, directory: true)) throw new IOException();
        using var handle = ResidueFileGuard.OpenCleanupFile(location, deleting: false);
        var current = ResidueFileGuard.ReadCleanupDirectoryIdentity(handle, location);
        if (current is null) throw new IOException();
        if (target.DirectoryIdentity is not { } original || !original.SameDirectory(current.Value))
        {
            AddNonEligible(nonEligible, ResidueCategory.Folder, location, ResidueConfidence.Protected,
                LocalizationService.Source(Changed), source: "Uninstaller.Residue.InstallSource");
            throw new InvalidOperationException(LocalizationService.Source(Changed));
        }

        // Zero descendant budget: a nonempty directory never becomes a recursive cleanup target.
        var directory = Inspect(location, token);
        if (directory is { IsDirectory: true, Complete: true, HasReparsePoint: false })
            Add(items, nonEligible, ResidueCategory.Folder, location, directory.Fingerprint, "Uninstaller.Residue.EmptyInstallFolder");
        else if (directory is { IsDirectory: true, HasReparsePoint: false })
            AddNonEligible(nonEligible, ResidueCategory.Folder, location, ResidueConfidence.Low,
                LocalizationService.Source("Uninstaller.Residue.NonEmptyFolder"), source: "Uninstaller.Residue.InstallSource");

        if (target.Executable is not { } path || ReadAttributes(path) is not { } file) return;
        if (rules.DescribeFileSystemProtection(path, file.HasFlag(FileAttributes.ReparsePoint)) is { } fileProtection)
        {
            AddNonEligible(nonEligible, ResidueCategory.File, path, ResidueConfidence.Protected, fileProtection,
                source: "Uninstaller.Residue.ExecutableSource");
            return;
        }
        using var executableHandle = ResidueFileGuard.OpenCleanupFile(path, deleting: false);
        var executableIdentity = ResidueFileGuard.ReadCleanupIdentity(executableHandle, path);
        if (Inspect(path, token) is { IsDirectory: false, Complete: true, HasReparsePoint: false, HasHardLinks: false } executable &&
            executableIdentity is not null && executableIdentity == target.ExecutableIdentity &&
            executable.Fingerprint == target.ExecutableFingerprint)
            Add(items, nonEligible, ResidueCategory.File, path, executable.Fingerprint, "Uninstaller.Residue.RegisteredExecutable", executable.TotalBytes);
        else
            AddNonEligible(nonEligible, ResidueCategory.File, path, ResidueConfidence.Protected,
                LocalizationService.Source(Changed), source: "Uninstaller.Residue.ExecutableSource");
    }

    private void ScanRegistry(PostUninstallTarget target, string path, List<ResidueItem> items, List<ResidueItem> nonEligible,
        bool shared,
        Action<ResidueScanProgress>? onProgress)
    {
        var fullPath = $@"HKEY_CURRENT_USER\{path}";
        onProgress?.Invoke(new ResidueScanProgress(target.Program.Name, ResidueScanPhase.Registry, fullPath));
        if (rules.DescribeRegistryProtection(fullPath, []) is { } regProtection)
        {
            if (registry.KeyExists(ResidueRegistryHive.CurrentUser, path, is64BitView: true))
                AddNonEligible(nonEligible, ResidueCategory.RegistryKey, fullPath, ResidueConfidence.Protected, regProtection,
                    source: "Uninstaller.Residue.ProductRegistrySource");
            return;
        }
        // HKCU\Software outside Classes uses a shared view on WOW64.
        var contents = registry.ReadSmallLeaf(ResidueRegistryHive.CurrentUser, path, is64BitView: true);
        if (contents is null) return;
        var evidence = GetRegistryEvidence(target, path, contents);
        if (shared || contents.IsSymbolicLink || contents.SubKeyNames.Count != 0)
        {
            AddNonEligible(nonEligible, ResidueCategory.RegistryKey, fullPath,
                ResidueConfidence.Protected, LocalizationService.Source(shared ? "Uninstaller.Residue.SharedEvidence" :
                    "Uninstaller.Residue.RegistryNotEligible"), source: "Uninstaller.Residue.ProductRegistrySource");
            return;
        }
        if (evidence is null || !target.RegistryBeforeUninstall.TryGetValue(path, out var original) || evidence != original)
        {
            AddNonEligible(nonEligible, ResidueCategory.RegistryKey, fullPath, evidence is null ? ResidueConfidence.Low : ResidueConfidence.Medium,
                LocalizationService.Source(evidence is null ? "Uninstaller.Residue.RegistryNotEligible" : "Uninstaller.Residue.RegistryChanged"),
                source: "Uninstaller.Residue.ProductRegistrySource");
            return;
        }
        Add(items, nonEligible, ResidueCategory.RegistryKey, fullPath, evidence.Fingerprint,
            "Uninstaller.Residue.RegistryEvidence", registryWrite: evidence.LastWrite);
    }

    private PostUninstallRegistryEvidence? GetRegistryEvidence(PostUninstallTarget target, string path, RegistryKeyContents contents)
    {
        if (contents.IsSymbolicLink || contents.SubKeyNames.Count != 0 || contents.Values.Count is 0 or > 16 ||
            contents.Values.Any(value => !InstallationValueNames.Contains(value.Name))) return null;
        var productCode = target.Program.MsiProductCode;
        var explicitlyLinked = contents.Values.All(value => value.Name.Equals("ProductCode", StringComparison.OrdinalIgnoreCase)
            ? productCode != Guid.Empty && Guid.TryParse(ReadString(value), out var code) && code == productCode
            : target.Location is { } location && IsDedicatedLocation(target.Program, location) &&
              string.Equals(Normalize(ReadString(value)), location, StringComparison.OrdinalIgnoreCase));
        if (!explicitlyLinked) return null;
        var snapshot = new RegistryKeyData
        {
            SubKeyPath = path.Split('\\')[^1],
            Values = contents.Values.OrderBy(value => value.Name, StringComparer.OrdinalIgnoreCase)
                .Select(value => RegistryValueData.From(value.Name, value.Kind, value.Data)).ToArray(),
        };
        return new(RegistrySnapshot.ComputeHash(snapshot), contents.LastWrite);
    }

    private void Add(List<ResidueItem> items, List<ResidueItem> nonEligible, ResidueCategory category, string location, string fingerprint,
        string reason, long size = 0, long? registryWrite = null)
    {
        var item = new ResidueItem
        {
            Id = Guid.NewGuid(), Category = category, Location = location, Fingerprint = fingerprint,
            Is64BitView = category == ResidueCategory.RegistryKey, ObservedRegistryWrite = registryWrite,
            Confidence = ResidueConfidence.High, Justifications = [LocalizationService.Source(reason)], SizeBytes = size,
        };
        if (quarantine is not null)
        {
            var unsupported = quarantine.DescribeUnsupportedItem(item);
            if (unsupported is null)
                items.Add(item);
            else
                AddNonEligible(nonEligible, category, location, ResidueConfidence.Medium, unsupported, size, reason);
        }
    }

    private static void AddNonEligible(List<ResidueItem> nonEligible, ResidueCategory category, string location,
        ResidueConfidence confidence, string reason, long size = 0, string? source = null)
    {
        nonEligible.Add(new ResidueItem
        {
            Id = Guid.NewGuid(),
            Category = category,
            Location = location,
            Is64BitView = category == ResidueCategory.RegistryKey,
            Confidence = confidence,
            Justifications = source is null ? [reason] : [LocalizationService.Source(source), reason],
            SizeBytes = size,
        });
    }

    private bool IsCustomMachineInstallLocation(InstalledProgram program, string location) =>
        MachineUninstallPolicy.IsMachine(program) && ResiduePathRules.IsUninstallEntryPath(program.RegistryPath) &&
        !rules.IsInsideApprovedScope(location, installLocation: null) &&
        rules.DescribeFileSystemProtection(location, isReparsePoint: false) is null &&
        ResidueNameMatcher.IsExactProductName(program.Name, Path.GetFileName(location));

    private bool IsCustomUserInstallLocation(InstalledProgram program, string location) =>
        !MachineUninstallPolicy.IsMachine(program) && ResiduePathRules.IsUninstallEntryPath(program.RegistryPath) &&
        !rules.IsInsideApprovedScope(location, installLocation: null) &&
        !rules.IsMachineCleanupPath(location) &&
        rules.DescribeFileSystemProtection(location, isReparsePoint: false) is null &&
        ResidueNameMatcher.IsExactProductName(program.Name, Path.GetFileName(location));

    private bool IsDedicatedLocation(InstalledProgram program, string location) =>
        ResiduePathRules.IsUninstallEntryPath(program.RegistryPath) &&
        rules.IsInsideApprovedScope(location, installLocation: null) && !rules.IsMachineCleanupPath(location) &&
        rules.DescribeFileSystemProtection(location, isReparsePoint: false) is null &&
        ResidueNameMatcher.IsExactProductName(program.Name, Path.GetFileName(location));

    private static bool SameRegistration(InstalledProgram program, InstalledProgram other) =>
        program.MsiProductCode != Guid.Empty && program.MsiProductCode == other.MsiProductCode ||
        program.RegistryPath.Length > 0 && program.Is64Bit == other.Is64Bit &&
        program.RegistryPath.Equals(other.RegistryPath, StringComparison.OrdinalIgnoreCase);

    internal static bool ConflictsWith(string? location, string product, InstalledProgram other)
    {
        if (ResidueNameMatcher.MatchProduct(product, other.Name).Quality is
            ResidueNameMatcher.MatchQuality.Perfect or ResidueNameMatcher.MatchQuality.Containment) return true;
        if (location is null) return false;
        if (Overlaps(Normalize(other.InstallLocation))) return true;
        if (RegisteredProgramIcon.TryParse(other.DisplayIconRegistration, out var icon, out _) &&
            ResiduePathRules.IsSameOrUnder(icon, location)) return true;
        return RefersToLocation(other.UninstallString) || RefersToLocation(other.QuietUninstallString);

        bool RefersToLocation(string commandLine) => UninstallCommandSplitter.TrySeparate(commandLine, out var command) &&
            Normalize(command.FileName) is { } executable && Overlaps(Path.GetDirectoryName(executable));

        bool Overlaps(string? path) => path is not null &&
            (ResiduePathRules.IsSameOrUnder(location, path) || ResiduePathRules.IsSameOrUnder(path, location));
    }

    private static ResidueFileInspection Inspect(string path, CancellationToken token) =>
        ResidueFileGuard.PathIsCanonical(path) && ResidueFileGuard.Inspect(path, 0, token) is { } info ? info : throw new IOException();

    private static string? Normalize(string? path) =>
        path is { Length: > 0 and <= 1024 } && !path.Split('\\', '/').Any(part => part is "." or "..") &&
        ResiduePathRules.TryNormalize(path.Trim().Trim('"'), out var normalized) ? normalized : null;

    private static FileAttributes? ReadAttributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static bool EligibleSegment(string name) =>
        name.Length is >= 3 and <= 100 && name.All(ch => char.IsLetterOrDigit(ch) || ch is ' ' or '.' or '-' or '_') &&
        name.Any(char.IsLetterOrDigit) && !ResidueNameMatcher.IsGenericName(name.ToLowerInvariant());

    private static string? ReadString(RegistryRawValue value) => value.Kind == RegistryValueKind.String ? DecodeText(value) : null;

    private static string? ReadCommand(RegistryRawValue value) => value.Kind is RegistryValueKind.String or RegistryValueKind.ExpandString
        && DecodeText(value) is { Length: > 0 and <= 2048 } command && !command.Any(ch => char.IsControl(ch) && ch != '\t')
        ? command : null;

    private static string? DecodeText(RegistryRawValue value) => value.Data switch
    {
        string text => text,
        NativeRegistryValue native when native.Bytes.Length % 2 == 0 => Encoding.Unicode.GetString(native.Bytes).TrimEnd('\0'),
        _ => null,
    };

    internal static bool HasPendingFileOperations(string location)
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = root.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager", writable: false);
        if (key is null) throw new IOException();
        if (key.GetValue("PendingFileRenameOperations") is not { } pending) return false;
        if (pending is not string[] paths || paths.Length > 8192)
            throw new InvalidOperationException(LocalizationService.Source(Limit));
        return paths.Any(path => IsPendingFor(path, location));
    }

    internal static bool IsPendingFor(string operationPath, string location)
    {
        var path = operationPath.TrimStart('!');
        if (path.StartsWith(@"\??\", StringComparison.Ordinal) || path.StartsWith(@"\\?\", StringComparison.Ordinal))
            path = path[4..];
        return Normalize(path) is { } normalized &&
            (ResiduePathRules.IsSameOrUnder(normalized, location) || ResiduePathRules.IsSameOrUnder(location, normalized));
    }

    private static bool IsReadError(Exception error) => MachineUninstallPolicy.IsValidationError(error) ||
        error is System.Runtime.InteropServices.COMException;
    private static string LimitationFor(Exception error) => error.Message == LocalizationService.Source(Limit) ? Limit : ReadError;
    private static void TraceFailure(Exception error) => Debug.WriteLine($"post-uninstall residue: {error.GetType().Name}");
}
