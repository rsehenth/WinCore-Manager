using System.Diagnostics;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;
using static WinCoreManager.Services.Uninstaller.ResidueRegistryIdentity;

namespace WinCoreManager.Services.Uninstaller;

internal enum RegistryInvestigationSource
{
    Software, VirtualStore, Arp, AppPaths, Startup, StartupApproved, Com, Classes, ClassLinks, Associations, ShellExtensions,
    RegisteredApplications, Msi, Msix, Services, Tasks, UserScope, Snapshot,
}

internal sealed record RegistryInvestigationCoverage(RegistryInvestigationSource Source, RegistryInvestigationScope Scope,
    int Keys, int Values, int Candidates, TimeSpan Duration, IReadOnlyList<RegistryInvestigationIssue> Issues)
{
    internal string Describe()
    {
        var loc = LocalizationService.Current;
        var physical = Scope.Machine ? Scope.Hive : Scope.Sid is null ? Scope.Hive : $"{Scope.Hive} ({Scope.PhysicalRoot})";
        var view = loc[$"Uninstaller.RegistryDiscovery.View.{Scope.View}"];
        var state = Issues.Count == 0 ? loc["Uninstaller.RegistryDiscovery.Complete"] : string.Join(", ", Issues
            .Select(issue => loc[$"Uninstaller.RegistryDiscovery.Issue.{issue}"]));
        return loc.Format("Uninstaller.RegistryDiscovery.CoverageRow", physical, view,
            loc[$"Uninstaller.RegistryDiscovery.Source.{Source}"], state, Keys, Values, Candidates, Duration.TotalMilliseconds);
    }
}

internal sealed record RegistryInvestigationFinding(RegistryInvestigationScope Scope, RegistryInvestigationSource Source,
    string Path, string PhysicalPath, long LastWrite, string? ValueName, string? ValueType, string? Parent,
    IReadOnlyList<RegistryAssociationBasis> Reasons, Guid? SnapshotId, bool NarrowReference = false,
    string? ReferencePath = null, string? ContentFingerprint = null, bool ExactProductCode = false,
    ServiceRunState ServiceState = ServiceRunState.Unavailable, bool DeviceAssociation = false,
    bool OrphanArpVerified = false, bool DedicatedConfiguration = false,
    RegistryResidueTreeMember[]? TreeProof = null, bool ExclusiveProtocol = false, bool CanProveEmptyAfterRemoval = false, Guid? PruneAfterValue = null)
{
    internal string Location => $@"{Scope.Hive}\{Path}";
    internal bool IsProtected => Reasons.Any(reason => reason is RegistryAssociationBasis.Shared or
        RegistryAssociationBasis.OtherProduct or RegistryAssociationBasis.Restricted);
    internal ResidueItem ToReviewItem(ResidueItem? legacy = null, ResiduePolicyDecision? policy = null)
    {
        var reasons = Reasons.Select(reason => LocalizationService.Source($"Uninstaller.RegistryDiscovery.Basis.{reason}")).ToList();
        reasons.Insert(0, LocalizationService.Source($"Uninstaller.RegistryDiscovery.Source.{Source}"));
        reasons.Add(LocalizationService.Source("Uninstaller.RegistryDiscovery.Physical", DisplayPhysical()));
        if (ServiceState is ServiceRunState.Running or ServiceRunState.Pending)
            reasons.Add(LocalizationService.Source("Uninstaller.Ownership.Reason.ActiveReference"));
        if (DeviceAssociation) reasons.Add(LocalizationService.Source("Uninstaller.Ownership.Reason.DriverDevice"));
        if (Parent is not null) reasons.Add(LocalizationService.Source("Uninstaller.Investigation.Parent", Parent));
        if (TreeProof is { } tree)
            reasons.Add(LocalizationService.Source("Uninstaller.RegistryDiscovery.TreeMembers", tree.Length));
        if (legacy is not null) reasons.AddRange(legacy.Justifications);
        return new()
        {
            Id = Guid.NewGuid(),
            Category = ValueName is null ? ResidueCategory.RegistryKey : ResidueCategory.RegistryValue,
            Location = Location, Is64BitView = Scope.View != RegistryInvestigationView.Registry32,
            Confidence = policy is not null ? policy.Classification == ResiduePolicyClass.Protected
                ? ResidueConfidence.Protected : policy.IdentityConfidence
                : IsProtected ? ResidueConfidence.Protected :
                Reasons.All(reason => reason is RegistryAssociationBasis.Name or RegistryAssociationBasis.Alias)
                    ? ResidueConfidence.Low : ResidueConfidence.Medium,
            ValueName = ValueName, ValueType = ValueType, RegistryInvestigation = this, Policy = policy,
            Justifications = reasons.Distinct().ToArray(),
        };
    }

    internal string DisplayPhysical() => PhysicalPath.StartsWith(@"\REGISTRY\MACHINE", StringComparison.OrdinalIgnoreCase)
        ? "HKEY_LOCAL_MACHINE" + PhysicalPath[@"\REGISTRY\MACHINE".Length..]
        : PhysicalPath.StartsWith(@"\REGISTRY\USER", StringComparison.OrdinalIgnoreCase) ? "HKEY_USERS" + PhysicalPath[14..] : PhysicalPath;
}

internal sealed record ResidueRegistryInvestigation(IReadOnlyList<RegistryInvestigationFinding> Findings,
    IReadOnlyList<RegistryInvestigationCoverage> Coverage, TimeSpan Duration)
{
    internal bool Partial => Coverage.Any(entry => entry.Issues.Any(issue => issue != RegistryInvestigationIssue.NotApplicable));
}

internal sealed partial class ResidueRegistryInvestigator(IRegistryInvestigationReader reader, TimeProvider? clock = null,
    TimeSpan? sourceDuration = null, OrphanArpVerifier? orphanArpVerifier = null)
{
    private const string Software = "SOFTWARE";
    private const string Classes = @"SOFTWARE\Classes";
    private const string CurrentVersion = @"SOFTWARE\Microsoft\Windows\CurrentVersion";
    private const string Uninstall = CurrentVersion + @"\Uninstall";
    internal static bool SafeConfigurationName(string name) => !new[] { "password", "credential", "secret", "token",
        "license", "privatekey", "recentfiles", "mru", "history", "symboliclinkvalue" }
        .Any(fragment => name.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    private readonly IRegistryInvestigationReader _reader = reader;
    private readonly TimeSpan? _sourceDuration = sourceDuration;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly OrphanArpVerifier? _orphanArpVerifier = orphanArpVerifier;

    internal ResidueRegistryInvestigation Scan(PostUninstallTarget target, IReadOnlyList<InstalledProgram> competitors,
        ResidueFileInvestigation? files, Action<ResidueScanProgress>? progress, CancellationToken token,
        IReadOnlyList<InstalledProgram>? liveInventory = null, IReadOnlySet<string>? runningImages = null)
    {
        var sid = _reader.CurrentSid;
        var identity = new ResidueRegistryIdentity(target, competitors, files, sid, _clock.GetUtcNow());
        return new Session(this, identity, target, sid, progress, token, liveInventory, runningImages).Run();
    }

    private sealed partial class Session(ResidueRegistryInvestigator owner, ResidueRegistryIdentity identity,
        PostUninstallTarget target, string? sid, Action<ResidueScanProgress>? progress, CancellationToken token,
        IReadOnlyList<InstalledProgram>? liveInventory, IReadOnlySet<string>? runningImages)
    {
        private readonly Dictionary<(string Path, string? Value), RegistryInvestigationFinding> _findings = new(new FindingComparer());
        private readonly HashSet<(string Path, string? Value)> _changed = new(new FindingComparer());
        private readonly List<(RegistryInvestigationScope Scope, string Path, RegistryInvestigationRead FullRead)> _arpCandidates = [];
        private readonly List<RegistryInvestigationCoverage> _coverage = [];
        private readonly List<(RegistryInvestigationScope Scope, string Name)> _startup = [];
        private readonly List<(RegistryInvestigationScope Scope, string Kind, string Id)> _comLinks = [];
        private readonly HashSet<(bool Machine, RegistryInvestigationView View, Guid Id)> _ownedCom = [];
        private readonly HashSet<(bool Machine, RegistryInvestigationView View, Guid Id)> _otherCom = [];
        private readonly Stopwatch _watch = Stopwatch.StartNew();

        internal ResidueRegistryInvestigation Run()
        {
            var user = new RegistryInvestigationScope(false, sid, RegistryInvestigationView.Shared);
            var machineShared = new RegistryInvestigationScope(true, null, RegistryInvestigationView.Shared);
            var machine = machineShared with { View = owner._reader.HasAlternateView ? RegistryInvestigationView.Registry64 : RegistryInvestigationView.Registry32 };
            var machineViews = owner._reader.HasAlternateView ? new[] { machine, machine with { View = RegistryInvestigationView.Registry32 } } : [machine];
            var regular = new[] { user }.Concat(machineViews);
            var shared = new[] { user, machineShared };
            var com = shared.SelectMany(scope => machineViews.Select(view => scope with { View = view.View })).ToArray();
            if (sid is null) Record(RegistryInvestigationSource.UserScope, user, RegistryInvestigationIssue.Unavailable);
            if (target.IdentitySnapshot is not null && identity.SnapshotId is null)
                Record(RegistryInvestigationSource.Snapshot, user, RegistryInvestigationIssue.Unavailable);

            foreach (var scope in regular)
            {
                RunSource(RegistryInvestigationSource.Software, scope, ScanSoftware);
                RunSource(RegistryInvestigationSource.Arp, scope, ScanArp);
                RunSource(RegistryInvestigationSource.Startup, scope, ScanStartup);
            }
            RunSource(RegistryInvestigationSource.VirtualStore, user, budget =>
                ScanConfiguration(budget, Classes + @"\VirtualStore\MACHINE\SOFTWARE"));

            foreach (var scope in shared)
            {
                RunSource(RegistryInvestigationSource.AppPaths, scope, ScanAppPaths);
                RunSource(RegistryInvestigationSource.RegisteredApplications, scope, ScanRegisteredApplications);
            }
            foreach (var scope in com) RunSource(RegistryInvestigationSource.Com, scope, ScanCom);
            foreach (var scope in shared)
            {
                RunSource(RegistryInvestigationSource.ClassLinks, scope, ScanClassLinks);
                RunSource(RegistryInvestigationSource.Classes, scope, ScanClasses);
                RunSource(RegistryInvestigationSource.Associations, scope, ScanAssociations);
                RunSource(RegistryInvestigationSource.ShellExtensions, scope, ScanShellExtensions);
            }

            foreach (var scope in regular) RunSource(RegistryInvestigationSource.StartupApproved, scope, ScanStartupApproved);
            foreach (var scope in shared) RunSource(RegistryInvestigationSource.Msi, scope, ScanMsi);
            RunSource(RegistryInvestigationSource.Msix, user, ScanMsix);
            RunSource(RegistryInvestigationSource.Services, machineShared, ScanServices);
            RunSource(RegistryInvestigationSource.Tasks, machine, ScanTasks);
            VerifyOrphanArpCandidates();
            return new(_findings.Values.OrderBy(item => item.Location, Comparer).ThenBy(item => item.ValueName, Comparer).ToArray(),
                _coverage.ToArray(), _watch.Elapsed);
        }

        private void VerifyOrphanArpCandidates()
        {
            if (owner._orphanArpVerifier is null || _arpCandidates.Count == 0 || token.IsCancellationRequested) return;
            var allFindings = _findings.Values.ToArray();
            var live = liveInventory ?? [];
            var running = runningImages ?? new HashSet<string>(Comparer);
            foreach (var (scope, path, fullRead) in _arpCandidates)
            {
                if (fullRead.PhysicalPath is not { } physical) continue;
                var key = (physical, (string?)null);
                if (!_findings.TryGetValue(key, out var existing) || existing.Source != RegistryInvestigationSource.Arp) continue;
                if (!owner._orphanArpVerifier.Verify(scope, path, fullRead, target, live, running, allFindings)) continue;

                var fingerprint = ResidueOwnershipPolicy.Stamp(fullRead.Values!.OrderBy(v => v.Name, Comparer));
                var updatedReasons = existing.Reasons.Where(r => r != RegistryAssociationBasis.Restricted)
                    .Append(RegistryAssociationBasis.OrphanArp).Distinct().ToArray();
                _findings[key] = existing with
                {
                    Reasons = updatedReasons,
                    NarrowReference = true,
                    ContentFingerprint = fingerprint,
                    OrphanArpVerified = true,
                };
            }
        }

        private void Record(RegistryInvestigationSource source, RegistryInvestigationScope scope, RegistryInvestigationIssue issue) =>
            _coverage.Add(new(source, scope, 0, 0, 0, TimeSpan.Zero, [issue]));

        private void RunSource(RegistryInvestigationSource source, RegistryInvestigationScope scope, Action<Budget> scan)
        {
            var duration = owner._sourceDuration ?? (source is RegistryInvestigationSource.Com or RegistryInvestigationSource.Classes or RegistryInvestigationSource.Associations or RegistryInvestigationSource.ShellExtensions
                ? TimeSpan.FromSeconds(2.5) : TimeSpan.FromSeconds(1));
            var budget = new Budget(owner._reader, owner._clock, scope, source, duration, token);
            var label = $"{scope.Hive} · " + LocalizationService.Current[$"Uninstaller.RegistryDiscovery.Source.{source}"];
            try
            {
                budget.Check();
                progress?.Invoke(new(target.Program.Name, ResidueScanPhase.Registry, label,
                    CoveredKeysAndValues(), _findings.Count, _watch.Elapsed));
                scan(budget);
                budget.Check();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                budget.Issues.Add(RegistryInvestigationIssue.Canceled);
            }
            catch (SourceStopped stopped)
            {
                budget.Issues.Add(stopped.Issue);
            }
            _coverage.Add(budget.Summary());
            progress?.Invoke(new(target.Program.Name, ResidueScanPhase.Registry, label,
                CoveredKeysAndValues(), _findings.Count, _watch.Elapsed));
        }

        private int CoveredKeysAndValues() =>
            _coverage.Sum(entry => entry.Keys + entry.Values);

        private bool Add(Budget budget, string path, RegistryInvestigationRead read, RegistryInvestigationValue? value,
            params RegistryAssociationBasis[] reasons)
        {
            if (read.PhysicalPath is not { } physical || reasons.Length == 0) return false;
            var logical = $@"{budget.Scope.Hive}\{path}";
            var parent = value is not null ? logical : logical[..logical.LastIndexOf('\\')];
            var historical = identity.History.Any(item => Comparer.Equals(RegistryPath(item.Location), logical) &&
                (budget.Scope.View == RegistryInvestigationView.Shared || item.Is64BitView == (budget.Scope.View == RegistryInvestigationView.Registry64)) &&
                Comparer.Equals(item.ValueName, value?.Name) && item.RegistryLastWrite is { } stamp && stamp == read.Stamp);
            var key = (physical, value?.Name);
            if (_changed.Contains(key)) return false;
            if (historical) reasons = [.. reasons, RegistryAssociationBasis.Historical];
            if (_findings.TryGetValue(key, out var existing))
            {
                if (existing.LastWrite != read.Stamp)
                {
                    _findings.Remove(key);
                    _changed.Add(key);
                    budget.Issues.Add(RegistryInvestigationIssue.Changed);
                    return false;
                }
                _findings[key] = existing with { Reasons = existing.Reasons.Union(reasons).ToArray() };
                return true;
            }
            if (_findings.Count >= 1024) throw new SourceStopped(RegistryInvestigationIssue.Limited);
            _findings.Add(key, new(budget.Scope, budget.Source, path, physical, read.Stamp, value?.Name,
                value?.TypeName, parent, reasons.Distinct().ToArray(), identity.SnapshotId));
            budget.Candidates++;
            return true;
        }

        private bool ReadReferences(Budget budget, string path, RegistryInvestigationRead read, bool shared,
            bool restricted = false, bool pathNames = false, bool allowNarrow = false)
        {
            var matched = false;
            foreach (var value in read.Values ?? [])
            {
                var textValues = value.Text.Select(text => budget.Source == RegistryInvestigationSource.Services &&
                    text.StartsWith(@"\??\", StringComparison.Ordinal) ? text[4..] : text).ToArray();
                var associations = textValues.Select(text => identity.Match(text, value.Type == 2, command: true))
                    .OfType<RegistryAssociationBasis>().Distinct().ToList();
                if (pathNames && identity.Match(value.Name, false, command: false, externalOnly: true) is { } nameBasis)
                    associations.Add(nameBasis);
                if (!associations.Any(IsPositive)) continue;
                if (shared || value.Text.Length > 1) associations.Add(RegistryAssociationBasis.Shared);
                if (restricted) associations.Add(RegistryAssociationBasis.Restricted);
                if (!Add(budget, path, read, value, associations.ToArray())) continue;
                matched = true;
                var key = (read.PhysicalPath!, value.Name);
                var finding = _findings[key];
                var observed = textValues is [var raw] ? CommandPath(raw, value.Type == 2) : null;
                if (observed is not null && finding.ReferencePath is null)
                    _findings[key] = finding = finding with { ReferencePath = observed };
                if (allowNarrow && !restricted && read.Issue is null &&
                    NarrowProof(value, out var exact, out var code) && (exact is not null || code))
                    _findings[key] = finding with
                    {
                        NarrowReference = true, ReferencePath = exact, ExactProductCode = code,
                        ContentFingerprint = value.Fingerprint ?? ResidueOwnershipPolicy.Stamp(new { value.Name, value.Type, value.Text }),
                    };
            }
            return matched;
        }

        private bool NarrowProof(RegistryInvestigationValue value, out string? reference, out bool productCode)
        {
            reference = null;
            productCode = false;
            if (value.Type is not (1 or 2) || value.Text is not [var raw]) return false;
            var basis = identity.Match(raw, value.Type == 2, command: true);
            productCode = Comparer.Equals(value.Name, "ProductCode") && basis == RegistryAssociationBasis.ProductCode;
            if (productCode) return true;
            if (basis is not (RegistryAssociationBasis.Executable or RegistryAssociationBasis.Library or RegistryAssociationBasis.Directory))
                return false;
            var literal = raw.Trim();
            var path = literal;
            if (literal.StartsWith('"'))
            {
                var end = literal.IndexOf('"', 1);
                if (end < 2 || literal[(end + 1)..].Trim() is not ("" or "\"%1\"" or "%1" or "\"%L\""))
                    return false;
                path = literal[1..end];
            }
            var resolved = value.Type == 2 ? Environment.ExpandEnvironmentVariables(path) : path;
            reference = CommandPath(raw, value.Type == 2);
            return reference is not null && Comparer.Equals(reference, resolved.TrimEnd('\\'));
        }

        private void ProveLeaf(Budget budget, string path, RegistryInvestigationRead read)
        {
            if (read.Issue is not null || read.PhysicalPath is not { } physical || read.Children is not { Count: 0 } ||
                read.Values is not { Count: > 0 } values || read.TotalValues != values.Count ||
                !values.All(value => NarrowProof(value, out _, out _))) return;
            // Require a single exact target for the whole leaf. Objects with mixed references stay separate.
            var proofs = values.Select(value =>
            {
                NarrowProof(value, out var reference, out var productCode);
                return (value, reference, productCode);
            }).ToArray();
            if (proofs.Any(proof => !Comparer.Equals(proof.reference, proofs[0].reference) ||
                proof.productCode != proofs[0].productCode)) return;

            var basis = proofs[0].productCode ? RegistryAssociationBasis.ProductCode :
                identity.Match(values[0].Text[0], values[0].Type == 2, command: true)!.Value;
            if (!Add(budget, path, read, null, basis)) return;
            var key = (physical, (string?)null);
            _findings[key] = _findings[key] with
            {
                NarrowReference = true, ReferencePath = proofs[0].reference, ExactProductCode = proofs[0].productCode,
                ContentFingerprint = ResidueOwnershipPolicy.Stamp(values.OrderBy(v => v.Name, Comparer)),
            };
        }

        private static bool IsPositive(RegistryAssociationBasis basis) => basis != RegistryAssociationBasis.OtherProduct;
        private static bool SafeChild(string name) => SafeName(name) && !SensitiveName(name) &&
            !name.Equals("Wow6432Node", StringComparison.OrdinalIgnoreCase) && !name.Equals("WowAA32Node", StringComparison.OrdinalIgnoreCase);
        private static bool SensitiveName(string name) => !SafeConfigurationName(name);

        private sealed class Budget(IRegistryInvestigationReader reader, TimeProvider clock, RegistryInvestigationScope scope,
            RegistryInvestigationSource source, TimeSpan duration, CancellationToken token)
        {
            private readonly long _start = clock.GetTimestamp();
            private int _probes, _keys, _values;
            internal readonly HashSet<RegistryInvestigationIssue> Issues = [];
            internal int Candidates { get; set; }
            internal void NotApplicable() => Issues.Add(RegistryInvestigationIssue.NotApplicable);
            internal RegistryInvestigationScope Scope => scope;
            internal RegistryInvestigationSource Source => source;

            internal void Check()
            {
                token.ThrowIfCancellationRequested();
                if (clock.GetElapsedTime(_start) >= duration) throw new SourceStopped(RegistryInvestigationIssue.Timeout);
            }

            internal RegistryInvestigationRead Read(string path, bool children = false, Func<string, bool>? select = null)
            {
                Check();
                if (!scope.Machine && scope.Sid is null)
                    throw new SourceStopped(RegistryInvestigationIssue.Unavailable);
                if (++_probes > 18_000) throw new SourceStopped(RegistryInvestigationIssue.Limited);
                var result = reader.Read(scope, path, children, select is null ? null : name =>
                    (name.Length == 0 || !name.Any(char.IsControl) && name.Length <= 256 && !SensitiveName(name)) &&
                    select(name), Check);
                _values += result.ValuesExamined;
                if (result.PhysicalPath is not null) _keys++;
                if (result.Issue is { } issue && issue != RegistryInvestigationIssue.Missing) Issues.Add(issue);
                return result;
            }

            internal RegistryInvestigationRead ReadConfigurationLeaf(string path, bool treeNode = false)
            {
                Check();
                if (++_probes > 18_000) throw new SourceStopped(RegistryInvestigationIssue.Limited);
                var result = treeNode ? reader.ReadTreeNode(scope, path, Check) : reader.ReadConfigurationLeaf(scope, path, Check);
                _values += result.ValuesExamined;
                if (result.PhysicalPath is not null) _keys++;
                if (result.Issue is { } issue && issue != RegistryInvestigationIssue.Missing) Issues.Add(issue);
                return result;
            }

            internal RegistryInvestigationCoverage Summary() =>
                new(source, scope, _keys, _values, Candidates, clock.GetElapsedTime(_start), Issues.Order().ToArray());
        }

        private sealed class SourceStopped(RegistryInvestigationIssue issue) : Exception
        {
            internal RegistryInvestigationIssue Issue => issue;
        }

        private sealed class FindingComparer : IEqualityComparer<(string Path, string? Value)>
        {
            public bool Equals((string Path, string? Value) x, (string Path, string? Value) y) =>
                Comparer.Equals(x.Path, y.Path) && Comparer.Equals(x.Value, y.Value);
            public int GetHashCode((string Path, string? Value) item) =>
                HashCode.Combine(Comparer.GetHashCode(item.Path), item.Value is null ? 0 : Comparer.GetHashCode(item.Value));
        }
    }
}
