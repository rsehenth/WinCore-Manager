using WinCoreManager.Localization;
using WinCoreManager.Models;

namespace WinCoreManager.Services.Uninstaller;

internal enum ResidueInvestigationState { Completed, Partial, Canceled }
internal enum ResidueSourceState { Completed, Partial, Unavailable, AccessDenied, Busy, Limited, Changed, Canceled }
internal enum ResidueInvestigationLimit { Probes, Time, Depth, Candidates }

internal sealed record ResidueInvestigationFocus(string Path, CleanupDirectoryIdentity Identity);
internal enum ResidueDiscoveryBasis
{
    RegisteredDirectory, RegisteredBinary, Installer, Package, ExactName, HistoricalPath,
    HistoricalIdentity, BinaryMetadata, ElectronManifest, ShortcutTarget, ContainingDirectory, Descendant,
    // Separator or case variant of the product name in a known root; never ownership evidence on its own.
    SimilarName,
}

internal enum ResidueContentKind
{
    Directory, Executable, Library, Installer, Configuration, Log, Backup, License, Driver, Shortcut, Unknown,
}

[Flags]
internal enum ResidueInspectionFlags
{
    None = 0, RestrictedPath = 1, Indirect = 2, OtherProduct = 4, Shared = 8, Referenced = 16,
    Sensitive = 32, Changed = 64, Unreadable = 128, Mixed = 256, Incomplete = 512, ContainsOtherProduct = 1024,
    AccessDenied = 2048, InUse = 4096,
}

internal sealed record ResidueAssociation(string Source, ResidueDiscoveryBasis Basis, string Reference,
    ResidueIdentitySource? OriginalSource = null);

internal sealed record ResidueSourceCoverage(string Source, string? Scope, ResidueSourceState State, int Probes, TimeSpan Duration, ResidueInvestigationLimit? Limit = null);

internal sealed record ResidueCandidateEvidence(string Path, ResidueCategory Category, ResidueContentKind Content,
    string Product, Guid ProductCode, Guid? SnapshotId, string? Parent, IReadOnlyList<string> Children,
    IReadOnlyList<ResidueAssociation> Associations, ResidueInspectionFlags Flags, long? Length,
    ResidueExecutableMetadata? Executable, CleanupFileIdentity? FileIdentity, CleanupDirectoryIdentity? DirectoryIdentity,
    string? ShortcutTarget)
{
    internal string? ParentIdentity { get; init; }
    internal string? EmptyDirectoryFingerprint { get; init; }

    internal ResidueItem ToReviewItem(ResidueItem? existing = null, ResiduePolicyDecision? policy = null)
    {
        var reasons = Associations.Select(evidence => LocalizationService.Source(
            $"Uninstaller.Investigation.Basis.{evidence.Basis}", evidence.Reference)).ToList();
        reasons.Add(LocalizationService.Source($"Uninstaller.Investigation.Content.{Content}"));
        reasons.AddRange(Enum.GetValues<ResidueInspectionFlags>().Where(flag => flag != 0 && Flags.HasFlag(flag))
            .Select(flag => LocalizationService.Source($"Uninstaller.Investigation.Flag.{flag}")));
        if (Executable?.Product is { } product) reasons.Add(product);
        if (Parent is not null) reasons.Add(LocalizationService.Source("Uninstaller.Investigation.Parent", Parent));
        if (existing is not null) reasons.AddRange(existing.Justifications);
        return new ResidueItem
        {
            Id = Guid.NewGuid(), Category = Category, Location = Path, SizeBytes = Length ?? 0,
            Confidence = policy is not null ? policy.Classification == ResiduePolicyClass.Protected
                ? ResidueConfidence.Protected : policy.Classification == ResiduePolicyClass.Inconclusive && existing?.Confidence == ResidueConfidence.Protected
                    ? ResidueConfidence.Protected : policy.IdentityConfidence
                : Flags == 0 && existing?.Confidence != ResidueConfidence.Protected ? ResidueConfidence.Low : ResidueConfidence.Protected,
            Justifications = reasons.Distinct().ToArray(),
            Investigation = this,
            Policy = policy,
        };
    }
}

internal sealed record ResidueFileInvestigation(IReadOnlyList<ResidueCandidateEvidence> Candidates,
    IReadOnlyList<ResidueSourceCoverage> Coverage, TimeSpan Duration)
{
    internal ResidueInvestigationState State => Coverage.Any(source => source.State == ResidueSourceState.Canceled)
        ? ResidueInvestigationState.Canceled
        : Coverage.Any(source => source.State != ResidueSourceState.Completed)
            ? ResidueInvestigationState.Partial : ResidueInvestigationState.Completed;
}
