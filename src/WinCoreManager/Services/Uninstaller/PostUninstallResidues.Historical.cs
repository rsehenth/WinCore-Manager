using System.Diagnostics;
using System.IO;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal sealed record HistoricalMachineAnchor(string Image, CleanupFileIdentity Identity, CleanupDirectoryIdentity Directory,
    string Digest, string RegistryPath, string PhysicalPath, RegistryInvestigationView View, long RegistryWrite,
    string ReferenceFingerprint, ResidueExecutableMetadata Metadata);

internal sealed partial class PostUninstallResidues
{
    internal const string HistoricalEvidenceMissing = "Uninstaller.Residue.HistoricalEvidenceMissing";
    private const string AppPaths = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\";

    public async Task<PostUninstallReview?> ReviewHistoricalMachineAsync(ResidueIdentitySnapshot hint,
        IProgramInventoryService inventory, CancellationToken token)
    {
        if (!Environment.IsPrivilegedProcess || hint.OwnerSid != WindowsSessionCapabilities.CurrentUserSid() ||
            !hint.Machine || hint.ProductCode != Guid.Empty)
            return null;
        if (!MachineResidueProcessTrust.IsAvailable())
            return new(new(new InstalledProgram { Name = hint.Name }), [], "Uninstaller.Selective.MachineSource");

        var target = await Task.Run(() => ReconstructHistoricalTarget(hint, ReadHistoricalAnchor,
            WindowsSessionCapabilities.CurrentUserSid(), DateTimeOffset.UtcNow, token), token).ConfigureAwait(false);
        return target is null ? null : await ReviewReconstructedTargetAsync(target, inventory, token).ConfigureAwait(false);
    }

    public async Task<PostUninstallReview?> ReviewHistoricalMachineAsync(InstalledProgram clue,
        IProgramInventoryService inventory, CancellationToken token)
    {
        if (!MachineResidueProcessTrust.IsAvailable()) return null;
        var target = await Task.Run(() => ReconstructManualTarget(clue, token), token).ConfigureAwait(false);
        return target is null ? null : await ReviewReconstructedTargetAsync(target, inventory, token).ConfigureAwait(false);
    }

    private async Task<PostUninstallReview> ReviewReconstructedTargetAsync(PostUninstallTarget target,
        IProgramInventoryService inventory, CancellationToken token)
    {
        var review = await ScanAsync(target, inventory, token).ConfigureAwait(false);
        if (!review.AbsenceVerified || review.Items.Count == 0) return review;
        try
        {
            if (SelectiveResidueExecution.MachineEvidence(rules).Attest(target.IdentitySnapshot!, DateTimeOffset.UtcNow))
                return review;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { TraceFailure(ex); }

        return review with { Items = [], NonEligibleItems = [.. review.NonEligibleItems, .. review.Items],
            Limitation = "Uninstaller.Selective.MachineStore" };
    }

    private PostUninstallTarget? ReconstructManualTarget(InstalledProgram clue, CancellationToken token)
    {
        if (!ResiduePathRules.TryNormalize(clue.InstallLocation, out var folder) ||
            !new[] { rules.ProgramFiles, rules.ProgramFilesX86 }.Any(root => root.Length > 0 &&
                ResiduePathRules.IsSameOrUnder(folder, root)) ||
            rules.DescribeFileSystemProtection(folder, false, allowMachineCleanup: true) is not null)
            return null;
        try
        {
            using var pins = new WindowsStartupFileMove.DirectoryPins();
            pins.Pin(folder, forCleanup: true);
            var candidates = Directory.EnumerateFiles(folder, "*.exe").Take(13).ToArray();
            if (candidates.Length > 12) return null;
            var anchors = new List<HistoricalMachineAnchor>();
            foreach (var path in candidates)
            {
                token.ThrowIfCancellationRequested();
                if (ReadHistoricalAnchor(path) is { } anchor && SameHistoricalProduct(clue.Name, clue.Publisher, clue.DisplayVersion, anchor))
                    anchors.Add(anchor);
            }
            if (anchors is not [var proven] ||
                ResidueNameMatcher.TrimProductName(proven.Metadata.Product!) is not { Length: > 0 } name || !SafeProductSegment(name))
                return null;

            return CreateHistoricalTarget(proven, $@"HKEY_LOCAL_MACHINE\{WindowsUninstallRegistryView.UninstallPath}\{name}",
                proven.View != RegistryInvestigationView.Registry32, WindowsSessionCapabilities.CurrentUserSid(), DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (IsReadError(ex) || StartupErrors.Expected(ex)) { TraceFailure(ex); }
        return null;
    }

    private static bool SameHistoricalProduct(string name, string? publisher, string? version, HistoricalMachineAnchor anchor) =>
        ResidueNameMatcher.IsExactProductName(name, anchor.Metadata.Product!) &&
        (string.IsNullOrWhiteSpace(version) || string.Equals(version, anchor.Metadata.Version, StringComparison.OrdinalIgnoreCase)) &&
        (string.IsNullOrWhiteSpace(publisher) || ResidueNameMatcher.MatchesPublisherName(publisher, anchor.Metadata.Company!));

    internal static PostUninstallTarget? ReconstructHistoricalTarget(ResidueIdentitySnapshot hint,
        Func<string, HistoricalMachineAnchor?> readAnchor, string ownerSid, DateTimeOffset now, CancellationToken token)
    {
        if (!hint.Machine || hint.OwnerSid != ownerSid || hint.ProductCode != Guid.Empty) return null;
        var registrations = hint.Observations.Where(o => o is { Source: ResidueIdentitySource.Arp, Kind: ResidueIdentityKind.RegistryKey } &&
            ResiduePathRules.IsUninstallEntryPath(o.Location) && ResiduePathRules.TryParseRegistryPath(o.Location, out var hive, out _) &&
            hive == ResidueRegistryHive.LocalMachine).Take(2).ToArray();
        if (registrations is not [var registration]) return null;

        var candidates = hint.Observations.Where(o => o.Kind == ResidueIdentityKind.Executable)
            .Select(o => o.Location).Distinct(StringComparer.OrdinalIgnoreCase).Take(12);
        foreach (var image in candidates)
        {
            token.ThrowIfCancellationRequested();
            if (readAnchor(image) is not { } anchor || !SameHistoricalProduct(hint.Name, hint.Publisher, hint.DisplayVersion, anchor))
                continue;

            return CreateHistoricalTarget(anchor, registration.Location, registration.Is64BitView, ownerSid, now);
        }
        return null;
    }

    private static PostUninstallTarget CreateHistoricalTarget(HistoricalMachineAnchor anchor, string registration,
        bool registry64, string ownerSid, DateTimeOffset now)
    {
        var program = new InstalledProgram
        {
            Name = anchor.Metadata.Product!, Publisher = anchor.Metadata.Company!, DisplayVersion = anchor.Metadata.Version!,
            RegistryPath = registration, RegistryKeyName = registration.Split('\\')[^1], Is64Bit = registry64,
            InstallLocation = Path.GetDirectoryName(anchor.Image)!, DisplayIconRegistration = "\"" + anchor.Image + "\"",
        };
        // Only live observations are projected into the newly minted snapshot. The old snapshot contributes no
        // identities, timestamps, fingerprints, ownership claims or permission to mutate.
        var root = Path.GetDirectoryName(anchor.Image)!;
        var observations = new ResidueIdentityObservation[]
        {
            new(ResidueIdentitySource.InstallLocation, ResidueIdentityKind.Directory, root) { DirectoryIdentity = anchor.Directory },
            new(ResidueIdentitySource.DisplayIcon, ResidueIdentityKind.Executable, anchor.Image)
            {
                FileIdentity = anchor.Identity, Executable = anchor.Metadata,
            },
            new(ResidueIdentitySource.AppPaths, ResidueIdentityKind.RegistryValue, @"HKEY_LOCAL_MACHINE\" + anchor.RegistryPath)
            {
                Target = anchor.Image, Is64BitView = anchor.View != RegistryInvestigationView.Registry32,
                ValueName = "", RegistryLastWrite = anchor.RegistryWrite,
            },
        };
        return new(program, root, anchor.Directory)
        {
            IdentitySnapshot = new(ResidueIdentitySnapshot.CurrentVersion, Guid.NewGuid(), now, ownerSid, program.Name,
                program.Publisher, program.DisplayVersion, true, Guid.Empty, 0, observations, []),
            HistoricalAnchor = anchor,
        };
    }

    private HistoricalMachineAnchor? ReadHistoricalAnchor(string path)
    {
        try
        {
            if (!ResiduePathRules.TryNormalize(path, out var image) || !SamePath(path, image) ||
                !new[] { rules.ProgramFiles, rules.ProgramFilesX86 }.Any(root => root.Length > 0 &&
                    ResiduePathRules.IsSameOrUnder(image, root)) ||
                !Path.GetExtension(image).Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                StartupPaths.Indirect.Contains(Path.GetFileName(image)) ||
                rules.DescribeFileSystemProtection(image, false, allowMachineCleanup: true) is not null)
                return null;

            var folder = Path.GetDirectoryName(image)!;
            using var pins = new WindowsStartupFileMove.DirectoryPins();
            pins.Pin(folder, forCleanup: true);
            using var file = WindowsStartupFileMove.OpenVerifiedFileForRead(image);
            if (!MachineUninstallPolicy.IsProtectedUninstallImage(image) ||
                MachineUninstallPolicy.ReadImage(file, image) is not { } verified ||
                StartupSignature.VerifiedPublisher(image) is not { Length: > 0 } signer)
                return null;

            var version = FileVersionInfo.GetVersionInfo(image);
            if (version.ProductName is not { Length: > 0 and <= 256 } product ||
                version.ProductVersion is not { Length: > 0 and <= 128 } productVersion ||
                version.CompanyName is not { Length: > 0 and <= 256 } company ||
                !ResidueNameMatcher.MatchesPublisherName(signer, company) ||
                !ResidueNameMatcher.IsExactProductName(product, Path.GetFileName(folder)))
                return null;

            using var directory = ResidueFileGuard.OpenCleanupFile(folder, deleting: false);
            if (ResidueFileGuard.ReadCleanupDirectoryIdentity(directory, folder) is not { } directoryIdentity)
                return null;
            var reader = new WindowsRegistryInvestigationReader();
            var key = AppPaths + Path.GetFileName(image);
            var mutation = new ResidueRegistryMutation(rules);
            HistoricalMachineAnchor? anchor = null;
            foreach (var view in Environment.Is64BitOperatingSystem
                ? new[] { RegistryInvestigationView.Registry64, RegistryInvestigationView.Registry32 }
                : [RegistryInvestigationView.Shared])
            {
                var scope = new RegistryInvestigationScope(true, null, view);
                var observation = reader.Read(scope, key, false, name => name.Length == 0, () => { });
                if (observation.Issue == RegistryInvestigationIssue.Missing) continue;
                if (observation.Issue is not null || observation.PhysicalPath is not { } physical ||
                    observation.Values is not [ { Type: 1, Text: [var reference], Fingerprint: { } hash } ] ||
                    !SamePath(reference.Trim('"'), image) ||
                    !mutation.IsProtectedHistoricalRegistryKey(key, physical))
                    return null;
                anchor ??= new(image, verified.Identity, directoryIdentity, verified.Digest, key, physical, view,
                    observation.Stamp, hash, new(product, company, version.OriginalFilename, version.InternalName, productVersion));
            }
            return anchor;
        }
        catch (Exception ex) when (IsReadError(ex) || StartupErrors.Expected(ex)) { TraceFailure(ex); }
        return null;
    }

    internal static bool IsHistoricalRegistrationAbsent(InstalledProgram program, Func<InstalledProgram, bool?> exists)
    {
        try
        {
            if (exists(program) != false) return false;
            if (!Environment.Is64BitOperatingSystem) return true;
            var alternate = new SelectiveProgramRegistration(program.RegistryPath, program.RegistryKeyName,
                !program.Is64Bit, program.Kind, program.MsiProductCode, program.MsiContext);
            return exists(alternate.ToProgram(program.Name)) == false;
        }
        catch (Exception ex) when (IsReadError(ex) || StartupErrors.Expected(ex)) { TraceFailure(ex); return false; }
    }

    private bool HistoricalCandidate(PostUninstallTarget target, ResidueItem item)
    {
        var anchor = target.HistoricalAnchor!;
        if (item.Category == ResidueCategory.File)
            return SamePath(item.Location, anchor.Image) && item.Investigation?.FileIdentity == anchor.Identity;
        return item.RegistryInvestigation is { Scope.Machine: true, Source: RegistryInvestigationSource.Software,
                NarrowReference: true, IsProtected: false } finding &&
            SamePath(finding.ReferencePath, anchor.Image) &&
            new ResidueRegistryMutation(rules).IsProtectedHistoricalRegistryKey(finding.Path, finding.PhysicalPath);
    }
}
