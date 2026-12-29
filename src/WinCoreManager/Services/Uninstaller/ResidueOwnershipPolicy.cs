using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Services.Uninstaller;

internal enum ResiduePolicyClass { Exclusive, Review, AppData, Protected, Inconclusive, Unavailable }
internal enum ResidueOwnership { Exclusive, Shared, Other, Unknown }
internal enum ResidueRemovalRisk { Routine, Integration, DataLoss, Blocked }
internal enum ResidueProtectionOrigin { None, WinCorePolicy, WindowsPermissionOrLock, CriticalOrShared }
internal enum ResiduePolicyReason
{
    DirectOwnership, ExactReference, AppData, Installer, Shortcut, WholeDirectory, WholeKey, RegistryTree, PruneEmptyKey, OrphanArp,
    Structural, Shared, OtherProduct, Installed, ActiveReference, UnverifiedShortcut, DriverActive, DriverDevice, DriverRegistration, DriverUnknown,
    Personal, Indirect, Changed, Incomplete, Mixed, SnapshotUnavailable, AbsenceUnverified, InsufficientEvidence,
    AccessDenied, InUse,
    PlausibleAppData, PlausibleInstallation, PlausibleRegistry,
    // Only the name of the item or of a folder above it, in a known root, links it to the app: manual review only.
    PlausibleName,
    // Explicitly unlocked by user opt-in for one verified user AppData folder; still requires individual confirmation and full revalidation.
    ManualAppDataReview,
}

internal sealed record ResiduePolicyDecision(ResiduePolicyClass Classification, ResidueConfidence IdentityConfidence,
    ResidueOwnership Ownership, ResidueRemovalRisk Risk, ResiduePolicyReason Reason, string? Revision,
    DateTimeOffset ExpiresAt)
{
    internal const string PendingExecutor = "Uninstaller.Ownership.PendingExecutor";
    internal bool CanSelect => Revision is not null &&
        (Ownership == ResidueOwnership.Exclusive &&
            Classification is ResiduePolicyClass.Exclusive or ResiduePolicyClass.Review or ResiduePolicyClass.AppData ||
         Ownership == ResidueOwnership.Unknown && Classification == ResiduePolicyClass.Inconclusive &&
            Reason is ResiduePolicyReason.PlausibleAppData or ResiduePolicyReason.PlausibleInstallation or
                ResiduePolicyReason.PlausibleRegistry or ResiduePolicyReason.PlausibleName or
                ResiduePolicyReason.ManualAppDataReview);
    internal bool CanSelectInBulk => CanSelect && Classification == ResiduePolicyClass.Exclusive;
    internal bool RequiresAdditionalConsent => CanSelect && !CanSelectInBulk;
    internal ResidueProtectionOrigin ProtectionOrigin => CanSelect ? ResidueProtectionOrigin.None : Reason switch
    {
        ResiduePolicyReason.Personal or ResiduePolicyReason.InsufficientEvidence or
            ResiduePolicyReason.SnapshotUnavailable or ResiduePolicyReason.Mixed
            => ResidueProtectionOrigin.WinCorePolicy,
        ResiduePolicyReason.AccessDenied or ResiduePolicyReason.InUse or
            ResiduePolicyReason.Incomplete or ResiduePolicyReason.Changed or ResiduePolicyReason.AbsenceUnverified
            => ResidueProtectionOrigin.WindowsPermissionOrLock,
        _ => ResidueProtectionOrigin.CriticalOrShared,
    };
    // Selectable inconclusive items are "probable" (captured evidence) or "manual review" (name or explicit AppData scope).
    // Unavailable items carry a specific operational state rather than a generic fallback whenever a cause is known.
    private string LabelClass => Classification == ResiduePolicyClass.Inconclusive && CanSelect
        ? Reason is ResiduePolicyReason.PlausibleName or ResiduePolicyReason.ManualAppDataReview ? "ManualReview" : "Probable"
        : Classification == ResiduePolicyClass.Unavailable
            ? Reason switch
            {
                ResiduePolicyReason.AccessDenied => "AccessDenied",
                ResiduePolicyReason.InUse => "InUse",
                ResiduePolicyReason.Changed => "Changed",
                ResiduePolicyReason.Incomplete => "Partial",
                ResiduePolicyReason.SnapshotUnavailable or ResiduePolicyReason.AbsenceUnverified => "InsufficientData",
                _ => "Unavailable",
            }
            : Classification.ToString();
    internal string Label => LocalizationService.Source($"Uninstaller.Ownership.Class.{LabelClass}");
    internal string Explanation => LocalizationService.Current[$"Uninstaller.Ownership.Reason.{Reason}"];
}

// Consent is deliberately session-local. A later executor must re-observe the object and decision.
internal sealed class ResidueConsentSession(TimeProvider? clock = null)
{
    private readonly HashSet<string> _grants = new(StringComparer.Ordinal);
    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    internal bool Grant(ResidueItem item, bool additionalConsent = false)
    {
        if (item.Policy is not { CanSelect: true, Revision: { } revision } decision || decision.ExpiresAt <= Now ||
            decision.RequiresAdditionalConsent && !additionalConsent)
            return false;
        _grants.Add(revision);
        return true;
    }

    internal void Revoke(ResidueItem item)
    {
        if (item.Policy?.Revision is { } revision) _grants.Remove(revision);
    }

    internal bool Authorizes(ResidueItem item, ResidueItem current) =>
        item.Policy is { CanSelect: true, Revision: { } revision } &&
        current.Policy is { CanSelect: true } decision && decision.ExpiresAt > Now &&
        PostUninstallReview.SameCandidate(item, current) && _grants.Contains(revision);
}

internal sealed class ResidueOwnershipPolicy
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private readonly PostUninstallTarget _target;
    private readonly ResiduePathRules _rules;
    private readonly ResiduePolicyReason? _reviewBlock;
    private readonly bool _orphanArpAllowed;
    private readonly string? _ownerSid;
    private readonly ResidueIdentitySnapshot? _snapshot;
    private readonly ManualAppDataReviewScope? _manualReview;
    private readonly Dictionary<string, ResidueCandidateEvidence> _files;
    private readonly Dictionary<string, string> _scopes = new(Paths);
    private readonly Dictionary<string, string> _plausibleDataScopes = new(Paths);
    private readonly Dictionary<string, string> _binaries = new(Paths);
    private IReadOnlySet<string> _activeImages = new HashSet<string>(Paths);
    private readonly Dictionary<string, ResiduePolicyDecision> _decisions = new(Paths);

    internal ResidueOwnershipPolicy(PostUninstallTarget target, ResiduePathRules rules, ResidueFileInvestigation files,
        string? ownerSid, bool absenceVerified, bool installedOrOtherVersion, DateTimeOffset now,
        bool orphanArpAllowed = false)
    {
        _target = target;
        _rules = rules;
        _ownerSid = ownerSid;
        var snapshot = target.IdentitySnapshot;
        if (snapshot is not null && snapshot.Version == ResidueIdentitySnapshot.CurrentVersion &&
            snapshot.Id != Guid.Empty && !string.IsNullOrEmpty(ownerSid) && Paths.Equals(snapshot.OwnerSid, ownerSid) &&
            Paths.Equals(snapshot.Name, target.Program.Name) && Paths.Equals(snapshot.DisplayVersion ?? "", target.Program.DisplayVersion ?? "") &&
            snapshot.ProductCode == target.Program.MsiProductCode && snapshot.CapturedAt <= now &&
            snapshot.CapturedAt + ResidueIdentitySnapshotStore.Retention > now)
            _snapshot = snapshot;

        _orphanArpAllowed = orphanArpAllowed && _snapshot is not null;
        _reviewBlock = installedOrOtherVersion ? ResiduePolicyReason.Installed
            : !absenceVerified ? ResiduePolicyReason.AbsenceUnverified
            : _snapshot is null ? ResiduePolicyReason.SnapshotUnavailable : null;
        _files = files.Candidates.ToDictionary(item => item.Path, Paths);
        if (target.ManualAppDataReview is { } manual &&
            manual.Id != Guid.Empty && !string.IsNullOrEmpty(ownerSid) &&
            absenceVerified && !installedOrOtherVersion &&
            manual.AuthorizedAt <= now && manual.ExpiresAt > now &&
            IsUserAppDataFolder(rules, manual.FolderPath) &&
            _files.TryGetValue(manual.FolderPath, out var manualRoot) &&
            manualRoot.Category == ResidueCategory.Folder &&
            manualRoot.DirectoryIdentity is { } liveId &&
            liveId.SameDirectory(manual.DirectoryIdentity) &&
            !manualRoot.Flags.HasFlag(ResidueInspectionFlags.ContainsOtherProduct) &&
            HardProtection(manualRoot) is null)
            _manualReview = manual;
        if (_snapshot is not null) IndexOwnership();
    }

    internal static bool IsUserAppDataFolder(ResiduePathRules rules, string path)
    {
        if (!ResiduePathRules.TryNormalize(path, out var normalized) || rules.IsMachineCleanupPath(normalized))
            return false;
        var underUserAppData = Under(normalized, rules.AppDataRoaming) ||
            Under(normalized, rules.AppDataLocal) || Under(normalized, rules.AppDataLocalLow);
        return underUserAppData &&
            rules.DescribeFileSystemProtection(normalized, isReparsePoint: false, allowMachineCleanup: false) is null;
    }

    private void IndexOwnership()
    {
        var filesByParent = _files.Values.Where(file => file.Parent is not null).ToLookup(file => file.Parent!, Paths);
        var roots = _files.Values.Where(item => item.Category == ResidueCategory.Folder && item.DirectoryIdentity is not null &&
            HardProtection(item) is null && item.Content != ResidueContentKind.Driver).ToArray();

        foreach (var root in roots)
        {
            var registered = _snapshot!.Observations.Any(o => o.Kind == ResidueIdentityKind.Directory &&
                o.Source is ResidueIdentitySource.InstallLocation or ResidueIdentitySource.WindowsInstaller &&
                Paths.Equals(o.Location, root.Path) && o.DirectoryIdentity is { } before &&
                before.SameDirectory(root.DirectoryIdentity!.Value));

            var manifest = root.Associations.FirstOrDefault(a => a.Basis == ResidueDiscoveryBasis.ElectronManifest &&
                _files.TryGetValue(a.Reference, out var file) && file.FileIdentity is not null && HardProtection(file) is null);
            var installer = root.Associations.FirstOrDefault(a => a.Basis == ResidueDiscoveryBasis.ContainingDirectory &&
                a.OriginalSource is ResidueIdentitySource.UninstallCommand or ResidueIdentitySource.QuietUninstallCommand &&
                _snapshot!.Observations.Any(o => o.Kind == ResidueIdentityKind.Installer && Paths.Equals(o.Location, a.Reference)) &&
                InstallerMetadataEnricher.IsRecognizedProductUninstaller(_target.Program, a.Reference, root.Path));
            var squirrelChildren = filesByParent[root.Path].Where(child => child.Category == ResidueCategory.Folder &&
                Path.GetFileName(child.Path).StartsWith("app-", StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(child.Path).Length >= 5 && char.IsAsciiDigit(Path.GetFileName(child.Path)[4]) &&
                HardProtection(child) is null).SelectMany(child => filesByParent[child.Path]);
            var images = filesByParent[root.Path].Concat(squirrelChildren).Where(file => file.Content == ResidueContentKind.Executable &&
                file.FileIdentity is not null && HardProtection(file) is null &&
                (VerifiedMetadata(file) || registered && VerifiedIcon(file))).ToArray();

            if (!(registered && (images.Length > 0 || _target.DirectoryIdentity is { } directory &&
                      Paths.Equals(root.Path, _target.Location) && directory.SameDirectory(root.DirectoryIdentity!.Value))) &&
                !(installer is not null && (manifest is not null || images.Length > 0)) &&
                !(images.Length > 0 && root.Associations.Any(a => a.Basis == ResidueDiscoveryBasis.ContainingDirectory &&
                    images.Any(image => Paths.Equals(a.Reference, image.Path) &&
                        a.OriginalSource is ResidueIdentitySource.DisplayIcon or ResidueIdentitySource.Shortcuts or
                            ResidueIdentitySource.AppPaths or ResidueIdentitySource.Configuration)))) continue;

            _scopes[root.Path] = Stamp(new
            {
                root.Path, root.DirectoryIdentity, registered, installer,
                manifest = manifest is null ? null : _files[manifest.Reference].FileIdentity,
                images = images.OrderBy(image => image.Path, Paths).Select(image => new { image.Path, image.FileIdentity, image.Executable }),
            });
            foreach (var image in images) _binaries.TryAdd(image.Path, _scopes[root.Path]);
        }

        var installationClaims = _scopes.Values.Order(StringComparer.Ordinal).ToArray();
        foreach (var root in roots.Where(root => IsAppDataRoot(root.Path)))
        {
            var historical = _snapshot!.Observations.FirstOrDefault(o => o.Kind == ResidueIdentityKind.Directory &&
                o.Source == ResidueIdentitySource.KnownDirectory && Paths.Equals(o.Location, root.Path) &&
                o.DirectoryIdentity is { } before && before.SameDirectory(root.DirectoryIdentity!.Value));
            var alias = root.Associations.FirstOrDefault(a => a.Basis == ResidueDiscoveryBasis.ElectronManifest &&
                _files.TryGetValue(a.Reference, out var manifest) && manifest.FileIdentity is not null &&
                _scopes.Keys.Any(scope => Under(manifest.Path, scope)));
            if (installationClaims.Length > 0 && (historical is not null || alias is not null))
                _scopes.TryAdd(root.Path, Stamp(new { root.Path, root.DirectoryIdentity, installationClaims, alias }));

            // Keep the association when the native uninstaller removes the installation binaries.
            // A name match without a captured directory identity cannot authorize this route.
            if (historical is not null)
                _plausibleDataScopes.TryAdd(root.Path, Stamp(new { root.Path, historical.DirectoryIdentity }));
        }
    }

    private bool VerifiedMetadata(ResidueCandidateEvidence item)
    {
        if (item.Executable is not { Product.Length: > 0, Company.Length: > 0 } metadata ||
            !ResidueNameMatcher.IsExactProductName(_target.Program.Name, metadata.Product) ||
            !item.Associations.Any(a => a.Basis == ResidueDiscoveryBasis.BinaryMetadata && Paths.Equals(a.Reference, item.Path)))
            return false;
        return string.IsNullOrWhiteSpace(_target.Program.Publisher) ||
            ResidueNameMatcher.MatchesPublisherName(_target.Program.Publisher, metadata.Company);
    }

    private bool VerifiedIcon(ResidueCandidateEvidence item) => _snapshot!.Observations.Any(o =>
        o.Kind == ResidueIdentityKind.Executable && o.Source == ResidueIdentitySource.DisplayIcon &&
        Paths.Equals(o.Location, item.Path) && o.FileIdentity is { } before && before == item.FileIdentity &&
        (string.IsNullOrWhiteSpace(item.Executable?.Product) || VerifiedMetadata(item)));

    private bool IsAppDataRoot(string path) => Under(path, _rules.ProgramData) || Under(path, _rules.AppDataLocal) ||
        Under(path, _rules.AppDataRoaming) || Under(path, _rules.AppDataLocalLow);

    internal IReadOnlyDictionary<string, ResiduePolicyDecision> ClassifyFiles(ResidueRegistryInvestigation? registry,
        IReadOnlySet<string> running)
    {
        var references = (registry?.Findings ?? []).Where(f => f.ReferencePath is not null && f.Source is
            RegistryInvestigationSource.Services or RegistryInvestigationSource.Startup or RegistryInvestigationSource.Tasks)
            .ToLookup(f => f.ReferencePath!, Paths);
        _activeImages = references.Select(group => group.Key).Concat(running).ToHashSet(Paths);
        foreach (var item in _files.Values.OrderByDescending(item => item.Path.Length))
            _decisions[item.Path] = ClassifyFile(item, references);
        return _decisions;
    }

    private ResiduePolicyDecision ClassifyFile(ResidueCandidateEvidence item, ILookup<string, RegistryInvestigationFinding> references)
    {
        var scope = item.Path;
        while (scope is not null && !_scopes.ContainsKey(scope)) scope = Path.GetDirectoryName(scope);
        var identity = _binaries.ContainsKey(item.Path) || VerifiedMetadata(item)
            ? ResidueConfidence.High : scope is null ? ResidueConfidence.Low : ResidueConfidence.Medium;
        var inManualReview = _manualReview is { } manual &&
            ResiduePathRules.IsSameOrUnder(item.Path, manual.FolderPath) &&
            IsUserAppDataFolder(_rules, item.Path);
        if (HardProtection(item) is { } protection) return Block(protection, identity);
        var personalConservative = item.Category == ResidueCategory.File && (IsPersonal(item.Path) ||
            IsBackupContext(item, scope) && !VerifiedProductBinaryBackup(item));
        if (personalConservative && !inManualReview)
            return Block(ResiduePolicyReason.Personal, identity);
        if (item.Content == ResidueContentKind.Driver)
        {
            var driver = references[item.Path].Where(r => r.Source == RegistryInvestigationSource.Services).ToArray();
            var driverReason = driver.Any(r => r.ServiceState is ServiceRunState.Running or ServiceRunState.Pending)
                ? ResiduePolicyReason.DriverActive : driver.Any(r => r.DeviceAssociation) ? ResiduePolicyReason.DriverDevice
                : driver.Length > 0 ? ResiduePolicyReason.DriverRegistration : ResiduePolicyReason.DriverUnknown;
            return Block(driverReason, identity);
        }
        if (_activeImages.Contains(item.Path))
            return Block(ResiduePolicyReason.ActiveReference, identity);
        if (_reviewBlock is { } blocked && !(inManualReview && blocked == ResiduePolicyReason.SnapshotUnavailable))
            return Block(blocked, identity);
        if (item.Category == ResidueCategory.Folder ? item.DirectoryIdentity is null : item.FileIdentity is null)
            return Block(ResiduePolicyReason.Incomplete, identity);
        if (item.Flags.HasFlag(ResidueInspectionFlags.Incomplete))
            return Block(ResiduePolicyReason.Incomplete, identity);

        var shortcut = item.ShortcutTarget is { } destination && !_activeImages.Contains(destination) ? RegistryTargetClaim(destination) : null;
        if (item.Content == ResidueContentKind.Shortcut && shortcut is null)
            return Block(ResiduePolicyReason.UnverifiedShortcut, identity);
        var children = item.Children.Order(Paths).Select(path => _decisions.GetValueOrDefault(path)).ToArray();
        if (item.Flags.HasFlag(ResidueInspectionFlags.ContainsOtherProduct) ||
            children.Any(child => child?.Classification == ResiduePolicyClass.Protected))
            return Block(ResiduePolicyReason.Mixed, identity);
        if (children.Any(child => child is null || child.Reason == ResiduePolicyReason.Incomplete))
            return Block(ResiduePolicyReason.Incomplete, identity);
        if (children.Any(child => child!.Classification == ResiduePolicyClass.Unavailable))
            return Block(ResiduePolicyReason.Mixed, identity);
        if (children.Any(child => child?.CanSelect != true))
            return scope is null ? Unknown(identity) : Block(ResiduePolicyReason.Mixed, identity);

        if (inManualReview && (personalConservative || _snapshot is null ||
            children.Any(child => child!.Reason == ResiduePolicyReason.ManualAppDataReview)))
            return ManualEligible(item, identity, children);

        var data = IsAppDataContent(item, scope) || children.Any(child => child!.Classification == ResiduePolicyClass.AppData);
        var review = item.Content is ResidueContentKind.Installer or ResidueContentKind.Shortcut ||
            children.Any(child => child!.Classification == ResiduePolicyClass.Review);
        var direct = _binaries.ContainsKey(item.Path) ||
            item.Content == ResidueContentKind.Library && VerifiedMetadata(item);
        var knownInstaller = scope is not null && item.Content == ResidueContentKind.Installer &&
            InstallerMetadataEnricher.IsRecognizedProductUninstaller(_target.Program, item.Path, scope) &&
            _snapshot!.Observations.Any(o => o.Kind == ResidueIdentityKind.Installer && Paths.Equals(o.Location, item.Path) &&
                o.FileIdentity is { } before && before == item.FileIdentity);
        var knownContent = data || direct || knownInstaller || item.Content == ResidueContentKind.Directory;
        var uncertain = shortcut is null && (scope is null || !knownContent) ||
            children.Any(child => child!.Classification == ResiduePolicyClass.Inconclusive);
        var scopeProof = scope is null ? null : _scopes[scope];
        var capturedDataProof = uncertain && scopeProof is null ? FindPlausibleDataScope(item) : null;
        var nameProof = uncertain && scopeProof is null && capturedDataProof is null ? FindNameAnchor(item) : null;
        if (uncertain && scopeProof is null && capturedDataProof is null && nameProof is null)
            return inManualReview ? ManualEligible(item, identity, children) : Unknown(identity);

        var classification = uncertain ? ResiduePolicyClass.Inconclusive :
            data ? ResiduePolicyClass.AppData : review ? ResiduePolicyClass.Review : ResiduePolicyClass.Exclusive;
        var reason = uncertain
            ? capturedDataProof is not null ? ResiduePolicyReason.PlausibleAppData
                : nameProof is not null ? ResiduePolicyReason.PlausibleName : ResiduePolicyReason.PlausibleInstallation :
            data ? ResiduePolicyReason.AppData : item.Content switch
        {
            ResidueContentKind.Directory => ResiduePolicyReason.WholeDirectory,
            ResidueContentKind.Installer => ResiduePolicyReason.Installer,
            ResidueContentKind.Shortcut => ResiduePolicyReason.Shortcut,
            _ => ResiduePolicyReason.DirectOwnership,
        };
        return Eligible(classification, direct || classification == ResiduePolicyClass.Exclusive ? ResidueConfidence.High : identity,
            reason, new
            {
                item.Path, item.FileIdentity, item.DirectoryIdentity, item.ParentIdentity, item.Content, item.Executable, item.Flags,
                item.ShortcutTarget, scopeProof, capturedDataProof, nameProof, shortcut,
                evidence = item.Associations.OrderBy(a => a.Basis).ThenBy(a => a.Source, StringComparer.Ordinal)
                    .ThenBy(a => a.Reference, Paths).ThenBy(a => a.OriginalSource),
                children = children.Select(child => child!.Revision),
                item.EmptyDirectoryFingerprint,
            });
    }

    private string? FindPlausibleDataScope(ResidueCandidateEvidence item)
    {
        if (item.Content is not (ResidueContentKind.Directory or ResidueContentKind.Configuration or
            ResidueContentKind.Log or ResidueContentKind.Unknown)) return null;
        for (var path = item.Path; path is not null; path = Path.GetDirectoryName(path))
            if (_plausibleDataScopes.TryGetValue(path, out var proof)) return proof;
        return null;
    }

    // The item or a folder above it was found by the product name in a known root (or its publisher folder).
    // That is the minimum association for a manual review; it never proves ownership.
    private string? FindNameAnchor(ResidueCandidateEvidence item)
    {
        // A live shortcut still points at it: something outside the review uses the item.
        if (item.Associations.Any(a => a.Basis == ResidueDiscoveryBasis.ShortcutTarget)) return null;
        for (var current = item; ; current = _files[current.Parent!])
        {
            if (current.Category == ResidueCategory.Folder && current.DirectoryIdentity is { } identity &&
                current.Associations.FirstOrDefault(a => a.Basis is ResidueDiscoveryBasis.ExactName or
                    ResidueDiscoveryBasis.SimilarName) is { } name)
                return Stamp(new { current.Path, identity, name.Basis, name.Reference });
            if (current.Parent is null || !_files.ContainsKey(current.Parent)) return null;
        }
    }

    private bool IsAppDataContent(ResidueCandidateEvidence item, string? scope)
    {
        if (scope is null) return false;
        if (item.Content is ResidueContentKind.Log or ResidueContentKind.License) return true;
        var name = Path.GetFileNameWithoutExtension(item.Path);
        var appData = item.Path[scope.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)
            .Any(part => part.ToLowerInvariant() is "cache" or "caches" or "gpucache" or "code cache" or "logs" or
                "profiles" or "preferences" or "settings" or "backup" or "backups" or "settingbackups");
        var knownName = name.ToLowerInvariant() is "settings" or "config" or "preferences" or "local state" or
            "profile" or "profiles" or "manifest" or "package" || ResidueNameMatcher.IsExactProductName(_target.Program.Name, name);
        return item.Content switch
        {
            ResidueContentKind.Configuration => knownName || appData,
            ResidueContentKind.Backup => item.Category == ResidueCategory.Folder || VerifiedProductBinaryBackup(item),
            ResidueContentKind.Directory => appData,
            ResidueContentKind.Unknown => (appData && Path.GetExtension(item.Path).ToLowerInvariant() is
                ".cache" or ".db" or ".sqlite" or ".sqlite3" or ".ldb" or ".prefs") ||
                (IsAppDataRoot(scope) && Path.GetExtension(item.Path).Length == 0 &&
                 name.ToLowerInvariant() is "preferences" or "local state"),
            _ => false,
        };
    }

    private static bool IsBackupContext(ResidueCandidateEvidence item, string? scope) =>
        item.Content == ResidueContentKind.Backup ||
        Path.GetDirectoryName(item.Path) is { } parent &&
        (scope is not null && parent.Length >= scope.Length ? parent[scope.Length..] : parent).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)
            .Any(part => part.ToLowerInvariant() is "backup" or "backups" or "settingbackups");

    private bool VerifiedProductBinaryBackup(ResidueCandidateEvidence item) =>
        BinaryBackupName(item.Path) is { } original &&
        item.Executable is { OriginalFileName.Length: > 0 } metadata &&
        Paths.Equals(original, metadata.OriginalFileName) && VerifiedMetadata(item);

    internal static string? BinaryBackupName(string path)
    {
        if (!IsBackupSuffix(Path.GetExtension(path))) return null;
        var original = Path.GetFileNameWithoutExtension(path);
        return Path.GetExtension(original).ToLowerInvariant() is ".exe" or ".dll" ? original : null;
    }

    internal static bool IsBackupSuffix(string extension) => extension.ToLowerInvariant() is ".bak" or ".old" or ".backup";

    internal static bool IsPersonal(string path)
    {
        var name = Path.GetFileName(path);
        while (IsBackupSuffix(Path.GetExtension(name))) name = Path.GetFileNameWithoutExtension(name);
        return Path.GetExtension(name).ToLowerInvariant() is
            ".doc" or ".docx" or ".pdf" or ".xlsx" or ".xls" or ".pptx" or ".jpg" or ".jpeg" or ".png" or ".heic" or
            ".mp4" or ".mov" or ".mp3" or ".wav" or ".zip" or ".7z" or ".rar" or ".txt" or ".csv" or ".pst" or
            ".kdbx" or ".pfx" or ".p12" or ".pem" or ".psd" or ".odt" or ".ods" or ".rtf" or ".md" or ".mkv" or
            ".flac" or ".sav";
    }

    private ResiduePolicyReason? HardProtection(ResidueCandidateEvidence item)
    {
        var flags = item.Flags;
        if (flags.HasFlag(ResidueInspectionFlags.Indirect)) return ResiduePolicyReason.Indirect;
        if (flags.HasFlag(ResidueInspectionFlags.Changed)) return ResiduePolicyReason.Changed;
        if (flags.HasFlag(ResidueInspectionFlags.OtherProduct)) return ResiduePolicyReason.OtherProduct;
        if (flags.HasFlag(ResidueInspectionFlags.Shared)) return ResiduePolicyReason.Shared;
        if (flags.HasFlag(ResidueInspectionFlags.Referenced)) return ResiduePolicyReason.ActiveReference;
        if (flags.HasFlag(ResidueInspectionFlags.AccessDenied)) return ResiduePolicyReason.AccessDenied;
        if (flags.HasFlag(ResidueInspectionFlags.InUse)) return ResiduePolicyReason.InUse;
        if (flags.HasFlag(ResidueInspectionFlags.Unreadable) ||
            item.Category == ResidueCategory.File && flags.HasFlag(ResidueInspectionFlags.Incomplete))
            return ResiduePolicyReason.Incomplete;
        if (flags.HasFlag(ResidueInspectionFlags.RestrictedPath) && item.Content != ResidueContentKind.Shortcut)
            return ResiduePolicyReason.Structural;
        return _rules.DescribeFileSystemProtection(item.Path, false, allowMachineCleanup: true) is null
            ? null : ResiduePolicyReason.Structural;
    }

    internal ResiduePolicyDecision ClassifyRegistry(RegistryInvestigationFinding finding)
    {
        var claim = finding.ReferencePath is { } path ? RegistryTargetClaim(path) : null;
        if (finding.DedicatedConfiguration)
        {
            if (_snapshot is null || _snapshot.Id != finding.SnapshotId) return Unknown(ResidueConfidence.Low);
            if (_activeImages.Any(image => _binaries.ContainsKey(image) || _scopes.Keys.Any(scope => Under(image, scope))))
                return Block(ResiduePolicyReason.ActiveReference, ResidueConfidence.Medium);
            // An attested snapshot can still contain profile-derived clues. Require a currently protected
            // key and a verified product binary from protected machine storage before granting HKLM authority.
            if (finding.Scope.Machine)
            {
                var registry = new ResidueRegistryMutation(_rules);
                if (!_snapshot.Machine || !registry.IsProtectedHistoricalRegistryKey(finding.Path, finding.PhysicalPath) ||
                    finding.TreeProof is { } tree && tree.Skip(1).Any(member => !registry.IsProtectedHistoricalRegistryKey(
                        RegistryResidueTree.Address(finding.Path, member.RelativePath),
                        RegistryResidueTree.Address(finding.PhysicalPath, member.RelativePath))))
                    return Block(ResiduePolicyReason.Structural, ResidueConfidence.Medium);
                claim = _binaries.OrderBy(entry => entry.Key, Paths)
                    .FirstOrDefault(entry => VerifiedMetadata(_files[entry.Key]) &&
                        IsProtectedRegistryOwnerImage(entry.Key)).Value;
            }
            else
                claim = _scopes.TryGetValue(_target.Location ?? "", out var installation) ? installation
                    : _binaries.OrderBy(entry => entry.Key, Paths).Select(entry => entry.Value).FirstOrDefault() ??
                        (_target.ReferenceExecutable is { } historical && VerifiedHistoricalImage(historical)
                            ? Stamp(_snapshot.Observations.Where(observation => Paths.Equals(observation.Location, historical)))
                            : null);
        }
        if (finding.ExclusiveProtocol && finding.Scope.Machine &&
            (_snapshot?.Machine != true || finding.ReferencePath is not { } machineImage ||
             !_files.TryGetValue(machineImage, out var file) || !VerifiedMetadata(file) ||
             !IsProtectedRegistryOwnerImage(machineImage) ||
             !new ResidueRegistryMutation(_rules).IsProtectedHistoricalRegistryKey(finding.Path, finding.PhysicalPath)))
            return Block(ResiduePolicyReason.Structural, ResidueConfidence.Medium);
        var direct = claim is not null;
        var productCode = finding.ExactProductCode && _snapshot is { ProductCode: var code } && code != Guid.Empty;
        var orphanArp = finding.Source == RegistryInvestigationSource.Arp && finding.OrphanArpVerified &&
            finding.NarrowReference && !finding.Reasons.Contains(RegistryAssociationBasis.Restricted);
        var identity = direct || productCode || orphanArp ? ResidueConfidence.High : finding.Reasons.Any(r => r is
            RegistryAssociationBasis.Executable or RegistryAssociationBasis.Library or RegistryAssociationBasis.Directory or
            RegistryAssociationBasis.Historical) ? ResidueConfidence.Medium : ResidueConfidence.Low;
        if (finding.Reasons.Contains(RegistryAssociationBasis.OtherProduct)) return Block(ResiduePolicyReason.OtherProduct, identity);
        if (orphanArp)
        {
            if (!_orphanArpAllowed) return Block(_reviewBlock ?? ResiduePolicyReason.SnapshotUnavailable, identity);
            return Eligible(ResiduePolicyClass.Review, ResidueConfidence.High, ResiduePolicyReason.OrphanArp,
                new
                {
                    finding.Scope, finding.PhysicalPath, finding.LastWrite, finding.ContentFingerprint,
                    finding.Source, orphanArp = true, reasons = finding.Reasons.Order(),
                });
        }
        if (finding.Reasons.Contains(RegistryAssociationBasis.Restricted) || finding.Source is
            RegistryInvestigationSource.Arp or RegistryInvestigationSource.Services or RegistryInvestigationSource.Tasks or
            RegistryInvestigationSource.Msi or RegistryInvestigationSource.Msix)
            return Block(ResiduePolicyReason.Structural, identity);
        if (_reviewBlock is { } blocked) return Block(blocked, identity);
        if (finding.ReferencePath is { } destination && _activeImages.Contains(destination))
            return Block(ResiduePolicyReason.ActiveReference, identity);
        if (finding.Reasons.Contains(RegistryAssociationBasis.Shared) &&
            (finding.DedicatedConfiguration || !finding.NarrowReference))
            return Block(ResiduePolicyReason.Shared, identity);
        if (!finding.NarrowReference) return Unknown(identity);
        var uncertain = !(direct || productCode);
        if (uncertain && (finding.IsProtected || finding.Scope.Machine || finding.DedicatedConfiguration ||
            finding.ExclusiveProtocol || finding.TreeProof is not null || finding.PruneAfterValue is not null ||
            finding.SnapshotId != _snapshot!.Id || !Paths.Equals(finding.Scope.Sid, _snapshot.OwnerSid) ||
            finding.ContentFingerprint is null ||
            finding.LastWrite <= 0 || finding.ReferencePath is null))
            return Unknown(identity);
        return Eligible(uncertain ? ResiduePolicyClass.Inconclusive : ResiduePolicyClass.Review, identity,
            uncertain ? ResiduePolicyReason.PlausibleRegistry :
            finding.TreeProof is not null ? ResiduePolicyReason.RegistryTree :
                finding.PruneAfterValue is not null ? ResiduePolicyReason.PruneEmptyKey :
                finding.ValueName is null ? ResiduePolicyReason.WholeKey : ResiduePolicyReason.ExactReference,
            new
            {
                finding.Scope, finding.PhysicalPath, finding.LastWrite, finding.ValueName, finding.ValueType,
                finding.ContentFingerprint, finding.ReferencePath, finding.ExactProductCode, finding.Source,
                finding.DedicatedConfiguration, finding.SnapshotId,
                finding.CanProveEmptyAfterRemoval, finding.PruneAfterValue, finding.ExclusiveProtocol,
                reasons = finding.Reasons.Order(), claim,
            });
    }

    private static bool IsProtectedRegistryOwnerImage(string path)
    {
        try { return MachineUninstallPolicy.IsProtectedUninstallImage(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            System.ComponentModel.Win32Exception or System.Security.SecurityException) { return false; }
    }

    private string? RegistryTargetClaim(string path)
    {
        if (_binaries.TryGetValue(path, out var binary)) return binary;
        if (_scopes.TryGetValue(path, out var scope)) return scope;
        if (_decisions.TryGetValue(path, out var file) && file.Classification == ResiduePolicyClass.Exclusive &&
            _files[path].Content == ResidueContentKind.Library) return file.Revision;
        return VerifiedHistoricalImage(path) ? Stamp(_snapshot!.Observations.Where(o => Paths.Equals(o.Location, path))) : null;
    }

    private bool VerifiedHistoricalImage(string path)
    {
        if (_snapshot is null || _files.ContainsKey(path) || _rules.DescribeFileSystemProtection(path, false, true) is not null)
            return false;
        try { File.GetAttributes(path); return false; }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            return false;
        }
        // Missing paths are useful for exact registry references, never as proof for a live file.
        return _snapshot.Observations.Any(o => o.Kind == ResidueIdentityKind.Executable &&
            o.FileIdentity is { FileId: not 0 } && Paths.Equals(path, o.Location) &&
            (o.Executable?.Product is { } name && ResidueNameMatcher.IsExactProductName(_target.Program.Name, name) &&
                o.Executable.Company is { Length: > 0 } company && (string.IsNullOrWhiteSpace(_target.Program.Publisher) ||
                    ResidueNameMatcher.MatchesPublisherName(_target.Program.Publisher, company)) ||
             o.Source == ResidueIdentitySource.DisplayIcon && _snapshot.Observations.Any(root =>
                root.Kind == ResidueIdentityKind.Directory && root.DirectoryIdentity is { FileId: not 0 } &&
                root.Source is ResidueIdentitySource.InstallLocation or ResidueIdentitySource.WindowsInstaller &&
                Paths.Equals(root.Location, Path.GetDirectoryName(path)))));
    }

    private ResiduePolicyDecision ManualEligible(ResidueCandidateEvidence item, ResidueConfidence identity,
        ResiduePolicyDecision?[] children) =>
        new(ResiduePolicyClass.Inconclusive, identity, ResidueOwnership.Unknown, ResidueRemovalRisk.DataLoss,
            ResiduePolicyReason.ManualAppDataReview, Stamp(new
            {
                PolicyVersion = 2,
                ManualScope = _manualReview!.Id,
                _manualReview.FolderPath,
                ScopeDirectoryIdentity = _manualReview.DirectoryIdentity,
                _ownerSid,
                _manualReview.AuthorizedAt,
                _target.Program.Name,
                item.Path, item.FileIdentity, item.DirectoryIdentity, item.ParentIdentity,
                item.Content, item.Flags, item.EmptyDirectoryFingerprint,
                children = children.Select(child => child!.Revision),
            }), _manualReview.ExpiresAt);

    private ResiduePolicyDecision Eligible(ResiduePolicyClass classification, ResidueConfidence identity,
        ResiduePolicyReason reason, object proof)
    {
        var risk = classification switch
        {
            ResiduePolicyClass.AppData or ResiduePolicyClass.Inconclusive => ResidueRemovalRisk.DataLoss,
            ResiduePolicyClass.Review => ResidueRemovalRisk.Integration,
            _ => ResidueRemovalRisk.Routine,
        };
        var ownership = classification == ResiduePolicyClass.Inconclusive ? ResidueOwnership.Unknown : ResidueOwnership.Exclusive;
        return new(classification, identity, ownership, risk, reason, Stamp(new
        {
            PolicyVersion = 2, _snapshot!.Id, _snapshot.OwnerSid, _snapshot.CapturedAt, _target.Program.Name,
            classification, identity, risk, reason, proof,
        }), _snapshot.CapturedAt + ResidueIdentitySnapshotStore.Retention);
    }

    private static ResiduePolicyDecision Unknown(ResidueConfidence identity) =>
        new(ResiduePolicyClass.Inconclusive, identity, ResidueOwnership.Unknown, ResidueRemovalRisk.Blocked,
            ResiduePolicyReason.InsufficientEvidence, null, default);

    private static ResiduePolicyDecision Block(ResiduePolicyReason reason, ResidueConfidence identity) =>
        new(reason is ResiduePolicyReason.Incomplete or ResiduePolicyReason.Changed or
                ResiduePolicyReason.SnapshotUnavailable or ResiduePolicyReason.AbsenceUnverified or
                ResiduePolicyReason.AccessDenied or ResiduePolicyReason.InUse
            ? ResiduePolicyClass.Unavailable : ResiduePolicyClass.Protected, identity, reason switch
        {
            ResiduePolicyReason.Shared => ResidueOwnership.Shared,
            ResiduePolicyReason.OtherProduct => ResidueOwnership.Other,
            _ => ResidueOwnership.Unknown,
        }, ResidueRemovalRisk.Blocked, reason, null, default);

    internal static string Stamp(object value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    private static bool Under(string path, string root) => root.Length > 0 && path.StartsWith(root + @"\", StringComparison.OrdinalIgnoreCase);

    internal static bool Overlaps(ResidueItem left, ResidueItem right)
    {
        if (left.IsRegistry != right.IsRegistry) return false;
        if (!left.IsRegistry)
            return Paths.Equals(left.Location, right.Location) ||
                left.Category == ResidueCategory.Folder && Under(right.Location, left.Location) ||
                right.Category == ResidueCategory.Folder && Under(left.Location, right.Location);
        var leftPath = left.RegistryInvestigation?.PhysicalPath ?? left.Location;
        var rightPath = right.RegistryInvestigation?.PhysicalPath ?? right.Location;
        if (left.RegistryInvestigation is null || right.RegistryInvestigation is null)
        {
            if (left.Is64BitView != right.Is64BitView) return false;
            leftPath = left.Location;
            rightPath = right.Location;
        }
        return Paths.Equals(leftPath, rightPath) && (left.ValueName is null || right.ValueName is null ||
            Paths.Equals(left.ValueName, right.ValueName)) ||
            left.ValueName is null && Under(rightPath, leftPath) || right.ValueName is null && Under(leftPath, rightPath);
    }
}
