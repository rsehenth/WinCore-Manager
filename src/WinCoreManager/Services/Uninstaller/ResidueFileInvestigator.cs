using System.Diagnostics;
using System.IO;
using System.Security;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

// The post-uninstall investigation never produces cleanup fingerprints or eligible items.
internal sealed partial class ResidueFileInvestigator(
    ResiduePathRules rules, IReadOnlyList<PostUninstallShortcutRoot> shortcutRoots,
    TimeSpan? timePerSource = null, int probesPerSource = 4096, TimeProvider? clock = null,
    Func<Guid, uint, string?>? readMsiLocation = null)
{
    private const int TreeDepth = 6;
    private const int ShortcutDepth = 4;
    private const int FocusDepth = 24;
    private const int CandidateLimit = 24_000;
    private const int SimilarNameEntries = 4096;
    private const string DeepScan = "Uninstaller.Investigation.DeepScan";
    private const string DeepValidation = "Uninstaller.Investigation.DeepValidation";
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    internal ResidueFileInvestigation Scan(PostUninstallTarget target, IReadOnlyList<InstalledProgram> competing,
        Action<ResidueScanProgress>? progress, CancellationToken token, bool inventoryAvailable = true) =>
        new Session(this, target, competing, progress, token, inventoryAvailable).Scan();

    private sealed partial class Session(ResidueFileInvestigator owner, PostUninstallTarget target,
        IReadOnlyList<InstalledProgram> competing, Action<ResidueScanProgress>? progress, CancellationToken token, bool inventoryAvailable)
    {
        private readonly Dictionary<string, Candidate> _candidates = new(Paths);
        // Normalização é determinística dentro da sessão; reaproveitar evita GetFullPath repetido por fonte.
        private readonly Dictionary<string, string?> _normalized = new(Paths);
        private readonly HashSet<string> _expanded = new(Paths);
        private readonly HashSet<string> _manifestChecked = new(Paths);
        private readonly List<ResidueSourceCoverage> _coverage = [];
        private readonly Dictionary<string, ResidueAssociation> _aliases = new(Paths);
        private readonly HashSet<string> _binaries = new(Paths);
        private readonly Dictionary<string, List<ResidueAssociation>> _references = new(Paths);
        private readonly HashSet<string> _installers = new(Paths);
        private readonly Dictionary<string, List<ResidueAssociation>> _roots = new(Paths);
        private readonly Dictionary<string, CleanupFileIdentity> _historicalFiles = new(Paths);
        private readonly Dictionary<string, CleanupDirectoryIdentity> _historicalDirectories = new(Paths);
        private readonly HashSet<string> _rootHints = new(Paths);
        private readonly HashSet<string> _winGetScopes = new(Paths);
        private readonly HashSet<string> _otherDirectories = new(Paths);
        private readonly HashSet<string> _otherReferences = new(Paths);
        private readonly HashSet<string> _otherContainers = new(Paths);
        private readonly HashSet<string> _otherNames = new(Paths);
        private readonly TimeProvider _clock = owner.Clock;
        private string? _packageScope;
        private string? _virtualStoreScope;
        private bool _inventoryKnown = inventoryAvailable;

        private InstalledProgram Program => target.Program;
        private PostUninstallTarget Target => target;
        private ResidueFileInvestigator Owner => owner;
        private ResiduePathRules Rules => owner.Rules;
        private const string Key = "Uninstaller.Investigation.";
        private const string Installation = Key + "Installation";
        private const string Snapshot = Key + "Snapshot";
        private const string Installer = Key + "Installer";
        private const string Packages = Key + "Packages";
        private const string Inventory = Key + "Inventory";

        internal ResidueFileInvestigation Scan()
        {
            var duration = Stopwatch.StartNew();
            AddAlias(Program.Name, new(Installation, ResidueDiscoveryBasis.ExactName, Program.Name));
            AddAlias(ResidueNameMatcher.TrimProductName(Program.Name), new(Installation, ResidueDiscoveryBasis.ExactName, Program.Name));

            Run(duration, Inventory, null, IndexCompetitors);
            Run(duration, Installation, target.Location, DiscoverRegistration);
            Run(duration, Snapshot, null, DiscoverSnapshot);
            Run(duration, Installer, null, DiscoverInstallers);
            Run(duration, Packages, null, DiscoverPackages);
            ExamineDiscoveredRoots(duration);

            ScanKnownRoot(duration, Key + "ProgramFiles", Rules.ProgramFiles);
            ScanKnownRoot(duration, Key + "ProgramFilesX86", Rules.ProgramFilesX86);
            ScanKnownRoot(duration, Key + "LocalPrograms", Normalize(Rules.AppDataLocal) is { } local ? Path.Combine(local, "Programs") : null);

            // A verified shortcut can introduce a product path after standard installation roots are known.
            foreach (var root in owner.ShortcutRoots)
                Run(duration, root.Source, root.Path, scan => DiscoverShortcuts(root, scan));
            ExamineDiscoveredRoots(duration);

            ScanKnownRoot(duration, Key + "ProgramData", Rules.ProgramData);
            ScanKnownRoot(duration, Key + "Local", Rules.AppDataLocal);
            ScanKnownRoot(duration, Key + "LocalLow", Rules.AppDataLocalLow);
            ScanKnownRoot(duration, Key + "Roaming", Rules.AppDataRoaming);
            var focus = target.InvestigationFocus;
            if (focus is not null)
            {
                Run(duration, DeepScan, focus.Path, scan => InvestigateFocus(focus, scan),
                    owner.FocusTime, ResidueQuarantineService.MaxTreeEntries);
                Run(duration, DeepValidation, focus.Path,
                    scan => CheckDirectObservations(scan, item => ResiduePathRules.IsSameOrUnder(item.Path, focus.Path)),
                    owner.FocusTime, ResidueQuarantineService.MaxTreeEntries);
            }
            // One identity check per discovered candidate: the per-source budget (4,096) left the tail of a
            // large discovery (up to CandidateLimit) unvalidated, so those items could never be selected.
            Run(duration, Key + "Validation", null,
                scan => CheckDirectObservations(scan, item => focus is null || !ResiduePathRules.IsSameOrUnder(item.Path, focus.Path)),
                owner.FocusTime, CandidateLimit);

            // Data and shortcut references can add provenance to an already visited resource.
            foreach (var (path, associations) in _references)
                if (_candidates.TryGetValue(path, out var candidate))
                    candidate.Associations.UnionWith(associations);

            foreach (var candidate in _candidates.Values)
            {
                if (Path.GetDirectoryName(candidate.Path) is { } path && _candidates.TryGetValue(path, out var parent) &&
                    parent.Category == ResidueCategory.Folder)
                {
                    candidate.Parent = path;
                    parent.Children.Add(candidate.Path);
                }
            }

            // Propagate only mixed-content evidence upward. A protected child does not taint its siblings.
            foreach (var candidate in _candidates.Values.OrderByDescending(item => item.Path.Length))
                if (candidate.Parent is { } path && (candidate.Flags != 0 || candidate.Content == ResidueContentKind.Unknown))
                    _candidates[path].Flags |= ResidueInspectionFlags.Mixed;

            return new(_candidates.Values.Select(item => item.ToEvidence(target, _inventoryKnown)).ToArray(),
                _coverage.ToArray(), duration.Elapsed);
        }

        private void Run(Stopwatch elapsed, string source, string? scope, Action<Budget> probe,
            TimeSpan? limit = null, int? probes = null)
        {
            var lastProgress = TimeSpan.Zero;
            var scan = new Budget(source, _clock, limit ?? owner.TimePerSource, probes ?? owner.ProbesPerSource, token,
                source is DeepScan or DeepValidation ? ReportProgress : null);
            try
            {
                scan.Check();
                progress?.Invoke(new ResidueScanProgress(Program.Name, ResidueScanPhase.Files,
                    scope ?? LocalizationService.Source(source), scan.Probes, _candidates.Count, elapsed.Elapsed));
                scan.Check();
                probe(scan);
                scan.Check();
            }
            catch (StopSource stopped) { scan.NoteLimit(stopped.Limit); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { scan.Note(ResidueSourceState.Canceled); }
            catch (Exception error) when (Expected(error)) { scan.Note(ErrorState(error)); }
            progress?.Invoke(new ResidueScanProgress(Program.Name, ResidueScanPhase.Files,
                scope ?? LocalizationService.Source(source), scan.Probes, _candidates.Count, elapsed.Elapsed));
            _coverage.Add(new(source, scope, scan.State, scan.Probes, scan.Elapsed, scan.Limit));

            void ReportProgress(int processed)
            {
                if (progress is null || elapsed.Elapsed - lastProgress < TimeSpan.FromMilliseconds(250)) return;
                lastProgress = elapsed.Elapsed;
                progress(new(Program.Name, ResidueScanPhase.Files, scope, processed, _candidates.Count, elapsed.Elapsed));
            }
        }

        private void InvestigateFocus(ResidueInvestigationFocus focus, Budget scan)
        {
            _candidates.TryGetValue(focus.Path, out var previous);
            if (previous is not null && (previous.DirectoryIdentity != focus.Identity ||
                (previous.Flags & (ResidueInspectionFlags.Changed | ResidueInspectionFlags.Indirect |
                    ResidueInspectionFlags.Unreadable | ResidueInspectionFlags.OtherProduct |
                    ResidueInspectionFlags.RestrictedPath)) != 0))
            {
                // The prior authorization context is stale. Preserve the newly observed branch as read-only.
                foreach (var candidate in _candidates.Values.Where(item => ResiduePathRules.IsSameOrUnder(item.Path, focus.Path)))
                    candidate.Flags |= ResidueInspectionFlags.Changed;
                scan.Note(ResidueSourceState.Changed);
                return;
            }

            // Re-enumerate this branch from its pinned identity on every pass. No open enumerators or
            // old authorization evidence cross user requests. Earlier candidates outside the branch survive.
            foreach (var path in _candidates.Keys.Where(path => ResiduePathRules.IsSameOrUnder(path, focus.Path)).ToArray())
            {
                _expanded.Remove(path);
                if (!Paths.Equals(path, focus.Path)) _candidates.Remove(path);
            }
            if (previous is not null)
                previous.Flags &= ~(ResidueInspectionFlags.Incomplete | ResidueInspectionFlags.Mixed);
            _focusedRoot = focus;
            try
            {
                if (Visit(focus.Path, true, previous?.Associations.ToArray() ?? [], scan, FocusDepth, driverContext: false) is null)
                    scan.Note(ResidueSourceState.Unavailable);
            }
            finally { _focusedRoot = null; }
        }

        private ResidueInvestigationFocus? _focusedRoot;

        private void IndexCompetitors(Budget scan)
        {
            if (competing.Count > 16384) { _inventoryKnown = false; scan.Note(ResidueSourceState.Limited); }
            try
            {
                foreach (var other in competing.Take(16384))
                {
                    scan.Check();
                    _otherNames.Add(other.Name);
                    _otherNames.Add(ResidueNameMatcher.TrimProductName(other.Name));
                    if (Normalize(other.InstallLocation) is { } location) _otherDirectories.Add(location);
                    if (ReadIcon(other) is { } icon) _otherReferences.Add(icon);
                    if (ReadCommandPath(other.UninstallString) is { } exe && !StartupPaths.Indirect.Contains(Path.GetFileName(exe)))
                        _otherReferences.Add(exe);
                    if (ReadCommandPath(other.QuietUninstallString) is { } quiet && !StartupPaths.Indirect.Contains(Path.GetFileName(quiet)))
                        _otherReferences.Add(quiet);
                }
                foreach (var path in _otherReferences.Concat(_otherDirectories))
                    for (var parent = Path.GetDirectoryName(path); parent is not null && _otherContainers.Add(parent); parent = Path.GetDirectoryName(parent))
                        scan.Check();
            }
            catch (StopSource) { _inventoryKnown = false; throw; }
        }

        private void CheckDirectObservations(Budget scan, Func<Candidate, bool> include)
        {
            var siblings = _candidates.Values.Where(item => include(item) &&
                (item.DirectoryIdentity is not null || item.FileIdentity is not null))
                .GroupBy(item => Path.GetDirectoryName(item.Path)!, Paths);
            foreach (var group in siblings)
            {
                using var pins = new WindowsStartupFileMove.DirectoryPins();
                try
                {
                    scan.Check();
                    pins.Pin(group.Key, forCleanup: true);
                    if (!ResidueFileGuard.PathIsCanonical(group.Key))
                    {
                        foreach (var item in group) MarkChanged(item);
                        continue;
                    }
                }
                catch (Exception error) when (Expected(error))
                {
                    foreach (var item in group) MarkUnreadable(item, error);
                    continue;
                }

                foreach (var item in group)
                {
                    scan.Step();
                    Validate(item);
                }
            }

            void Validate(Candidate item)
            {
                try
                {
                    using var handle = ResidueFileGuard.OpenCleanupFile(item.Path, deleting: false);
                    if (item.DirectoryIdentity is { } directory
                        ? ResidueFileGuard.ReadCleanupDirectoryIdentity(handle, item.Path) != directory
                        : ResidueFileGuard.ReadUninstallIdentity(handle, item.Path) != item.FileIdentity ||
                          !ResidueFileGuard.IsPlainReadFile(handle, item.Path))
                        MarkChanged(item);
                    else
                        item.Validated = true;
                }
                catch (Exception error) when (Expected(error))
                {
                    if (error is FileNotFoundException or DirectoryNotFoundException ||
                        error is System.ComponentModel.Win32Exception { NativeErrorCode: 2 or 3 })
                        MarkChanged(item);
                    else
                        MarkUnreadable(item, error);
                }
            }

            void MarkUnreadable(Candidate item, Exception error)
            {
                item.Flags |= ErrorFlags(error);
                item.Length = null;
                scan.Note(ErrorState(error));
            }

            void MarkChanged(Candidate item)
            {
                item.Flags |= ResidueInspectionFlags.Changed;
                item.Length = null;
                scan.Note(ResidueSourceState.Changed);
            }
        }

        private void ExamineDiscoveredRoots(Stopwatch elapsed)
        {
            var roots = _roots.OrderBy(pair => pair.Key.Length).ToArray();
            _roots.Clear();
            foreach (var group in roots.GroupBy(pair => pair.Value[0].Source))
                Run(elapsed, group.Key, null, scan =>
                {
                    foreach (var (path, associations) in group)
                        if (Visit(path, directoryExpected: true, associations, scan, TreeDepth, driverContext: false) is { } candidate)
                            ReadElectronManifest(candidate, scan);
                });
        }

        private void AddRoot(string? path, ResidueAssociation association)
        {
            if (Normalize(path) is not { } normalized) return;
            if (!Protection(normalized) && !_otherDirectories.Contains(normalized)) _rootHints.Add(normalized);
            AddEvidence(_roots, normalized, association);
        }

        private static void AddEvidence(Dictionary<string, List<ResidueAssociation>> map, string path, ResidueAssociation association)
        {
            if (!map.TryGetValue(path, out var evidence)) map.Add(path, evidence = []);
            if (!evidence.Contains(association)) evidence.Add(association);
        }

        private void AddAlias(string? name, ResidueAssociation evidence)
        {
            if (_aliases.Count < 32 && SafeSegment(name) && !_otherNames.Contains(name!))
                _aliases.TryAdd(name!, evidence);
        }

        private void ScanKnownRoot(Stopwatch elapsed, string source, string? value)
        {
            Run(elapsed, source, value, scan =>
            {
                if (Normalize(value) is not { } root) { scan.Note(ResidueSourceState.Unavailable); return; }
                var parents = new List<string> { root };
                foreach (var publisher in new[] { Program.Publisher.Trim(), ResidueNameMatcher.TrimPublisherName(Program.Publisher) }
                    .Where(SafeSegment).Distinct(Paths))
                {
                    if (!_aliases.ContainsKey(publisher))
                        parents.Add(Path.Combine(root, publisher));
                }

                foreach (var parent in parents)
                foreach (var (name, basis) in _aliases.ToArray())
                {
                    var path = Path.Combine(parent, name);
                    var evidence = new ResidueAssociation(source, ResidueDiscoveryBasis.ExactName, name, basis.OriginalSource);
                    if (Visit(path, directoryExpected: true, [evidence, basis], scan, TreeDepth, driverContext: false) is { } candidate)
                        ReadElectronManifest(candidate, scan);
                }

                // BCU-style pass over the direct children: finds separator and spacing variants. The policy keeps
                // these inconclusive and for manual review unless independent evidence proves ownership.
                foreach (var parent in parents)
                foreach (var path in SimilarChildren(parent, scan))
                    Visit(path, directoryExpected: true,
                        [new ResidueAssociation(source, ResidueDiscoveryBasis.SimilarName, Path.GetFileName(path))],
                        scan, TreeDepth, driverContext: false);
            });
        }

        private List<string> SimilarChildren(string parent, Budget scan)
        {
            var found = new List<string>();
            IEnumerable<string> children;
            try
            {
                if (!Directory.Exists(parent)) return found;
                children = Directory.EnumerateDirectories(parent).Take(SimilarNameEntries).ToArray();
            }
            catch (Exception error) when (Expected(error)) { scan.Note(ErrorState(error)); return found; }
            foreach (var child in children)
            {
                scan.Check();
                var name = Path.GetFileName(child);
                if (_aliases.ContainsKey(name) || _otherNames.Contains(name) || !SafeSegment(name) ||
                    ResidueNameMatcher.MatchesPublisherName(Program.Publisher, name)) continue;
                if (_aliases.Keys.Any(alias => ResidueNameMatcher.IsNameVariationMatch(alias, name)))
                    found.Add(child);
            }
            return found;
        }

        private Candidate? Visit(string path, bool? directoryExpected, IReadOnlyList<ResidueAssociation> evidence,
            Budget scan, int depth, bool driverContext, bool parentPinned = false)
        {
            scan.Step();
            if (Normalize(path) is not { } normalized || !Paths.Equals(path, normalized)) return null;
            if (_candidates.TryGetValue(path, out var seen))
            {
                seen.Associations.UnionWith(evidence);
                if (depth < 0 || _expanded.Contains(path) || seen.Category == ResidueCategory.File) return seen;
            }

            try
            {
                var protection = Protection(path);
                if (protection || IsStructural(path, directoryExpected))
                {
                    scan.Note(ResidueSourceState.Unavailable);
                    return null;
                }
                var parent = Path.GetDirectoryName(path);
                if (parent is null) return null;
                using var pins = parentPinned ? null : new WindowsStartupFileMove.DirectoryPins();
                pins?.Pin(parent, forCleanup: true);
                if (!parentPinned && !ResidueFileGuard.PathIsCanonical(parent))
                {
                    scan.Note(ResidueSourceState.Unavailable);
                    return null;
                }

                var attributes = File.GetAttributes(path);
                var directory = attributes.HasFlag(FileAttributes.Directory);
                if (directoryExpected.HasValue && directory != directoryExpected.Value) return null;
                if (seen is null && _candidates.Count >= CandidateLimit)
                    throw new StopSource(ResidueInvestigationLimit.Candidates);
                var candidate = GetCandidate(path, directory, driverContext, evidence);

                if ((attributes & WindowsFeatures.CleanupFiles.IndirectAttributes) != 0)
                {
                    candidate.Flags |= ResidueInspectionFlags.Indirect;
                    scan.Note(ResidueSourceState.Unavailable);
                    return candidate;
                }
                if ((attributes & FileAttributes.System) != 0 || IsStructural(path, directory))
                {
                    candidate.Flags |= ResidueInspectionFlags.RestrictedPath;
                    return candidate;
                }

                if (directory)
                    InspectDirectory(candidate, scan, depth);
                else
                    InspectFile(candidate, scan);
                return candidate;
            }
            catch (Exception error) when (Expected(error))
            {
                var missing = error is FileNotFoundException or DirectoryNotFoundException ||
                    error is System.ComponentModel.Win32Exception { NativeErrorCode: 2 or 3 };
                if (missing && seen is null && !parentPinned) return null;
                var state = missing ? ResidueSourceState.Changed : ErrorState(error);
                if (_candidates.TryGetValue(path, out var candidate))
                {
                    candidate.Flags |= missing ? ResidueInspectionFlags.Changed : ErrorFlags(error);
                    scan.Note(state);
                    return state is ResidueSourceState.AccessDenied or ResidueSourceState.Busy ? candidate : null;
                }
                scan.Note(state);
                return null;
            }
        }

        private Candidate GetCandidate(string path, bool directory, bool driverContext, IReadOnlyList<ResidueAssociation> evidence)
        {
            if (!_candidates.TryGetValue(path, out var candidate))
            {
                var content = ContentOf(path, directory, driverContext || WithinDriverPath(path));
                if (!directory && _installers.Contains(path)) content = ResidueContentKind.Installer;
                candidate = new(path, directory ? ResidueCategory.Folder : ResidueCategory.File, content);
                if (content is ResidueContentKind.Driver or ResidueContentKind.License or ResidueContentKind.Backup ||
                    !directory && ResidueOwnershipPolicy.IsPersonal(path))
                    candidate.Flags |= ResidueInspectionFlags.Sensitive;
                var competitorOwnsPath = OtherProductDirectory(path);
                var competitorRefersToPath = _otherReferences.Contains(path);
                if (competitorOwnsPath || competitorRefersToPath)
                    candidate.Flags |= ResidueInspectionFlags.OtherProduct | ResidueInspectionFlags.Shared;
                if (directory && _otherContainers.Contains(path))
                    candidate.Flags |= ResidueInspectionFlags.ContainsOtherProduct;
                _candidates.Add(path, candidate);
            }
            candidate.Associations.UnionWith(evidence);
            return candidate;
        }

        private void InspectDirectory(Candidate candidate, Budget scan, int depth)
        {
            if (candidate.Flags.HasFlag(ResidueInspectionFlags.OtherProduct))
            {
                candidate.Flags |= ResidueInspectionFlags.Incomplete;
                return;
            }

            using var handle = WindowsStartupFileMove.DirectoryPins.PinCleanupDirectory(candidate.Path);
            var before = ResidueFileGuard.ReadCleanupDirectoryIdentity(handle, candidate.Path);
            if (before is null)
            {
                candidate.Flags |= ResidueInspectionFlags.Unreadable;
                scan.Note(ResidueSourceState.Unavailable);
                return;
            }
            if (_focusedRoot is { } focus && Paths.Equals(focus.Path, candidate.Path) && focus.Identity != before)
            {
                candidate.Flags |= ResidueInspectionFlags.Changed;
                scan.Note(ResidueSourceState.Changed);
                return;
            }
            candidate.DirectoryIdentity = before;
            // Keep the boundary directory's identity so it can be reopened for focused investigation.
            if (depth < 0)
            {
                candidate.Flags |= ResidueInspectionFlags.Incomplete;
                scan.NoteLimit(ResidueInvestigationLimit.Depth);
                return;
            }
            if (_historicalDirectories.TryGetValue(candidate.Path, out var historical))
            {
                if (historical.SameDirectory(before.Value))
                    candidate.Associations.Add(new(Snapshot, ResidueDiscoveryBasis.HistoricalIdentity, candidate.Path));
                else
                    candidate.Flags |= ResidueInspectionFlags.Changed;
            }

            try
            {
                var childBasis = new ResidueAssociation(scan.Source, ResidueDiscoveryBasis.Descendant, candidate.Path);
                var complete = true;
                foreach (var child in Directory.EnumerateFileSystemEntries(candidate.Path))
                {
                    complete &= Visit(child, null, [childBasis], scan, depth - 1,
                        candidate.Content == ResidueContentKind.Driver, parentPinned: true) is not null;
                }
                if (complete && EmptyResidueDirectory.Observe(candidate.Path, requireEmpty: false) is { } fingerprint)
                {
                    candidate.ParentIdentity = ResidueFileGuard.ReadRecoveryIdentity(Path.GetDirectoryName(candidate.Path)!, directory: true);
                    candidate.EmptyDirectoryFingerprint = fingerprint;
                }
                _expanded.Add(candidate.Path);
                if (complete) candidate.Flags &= ~ResidueInspectionFlags.Incomplete;
                else candidate.Flags |= ResidueInspectionFlags.Incomplete;
            }
            catch (Exception error) when (error is StopSource or OperationCanceledException || Expected(error))
            {
                candidate.Flags |= ResidueInspectionFlags.Incomplete;
                throw;
            }
            finally
            {
                if (ResidueFileGuard.ReadCleanupDirectoryIdentity(handle, candidate.Path) != before)
                {
                    candidate.Flags |= ResidueInspectionFlags.Changed;
                    scan.Note(ResidueSourceState.Changed);
                }
            }
        }

        private void InspectFile(Candidate candidate, Budget scan)
        {
            using var handle = ResidueFileGuard.OpenCleanupFile(candidate.Path, deleting: false);
            var stamp = ResidueFileGuard.ReadUninstallIdentity(handle, candidate.Path);
            if (stamp is null)
            {
                candidate.Flags |= ResidueInspectionFlags.Unreadable;
                scan.Note(ResidueSourceState.Unavailable);
                return;
            }
            var singleLink = ResidueFileGuard.IsPlainReadFile(handle, candidate.Path);
            if (!singleLink)
            {
                candidate.Flags |= ResidueInspectionFlags.Shared;
                return; // Counting hard-link aliases would overstate the available bytes.
            }

            candidate.ParentIdentity = ResidueFileGuard.ReadRecoveryIdentity(Path.GetDirectoryName(candidate.Path)!, directory: true);
            candidate.FileIdentity = stamp;
            candidate.Length = stamp.Value.Length;
            if (_historicalFiles.TryGetValue(candidate.Path, out var historical))
            {
                if (historical == stamp)
                    candidate.Associations.Add(new(Snapshot, ResidueDiscoveryBasis.HistoricalIdentity, candidate.Path));
                else
                    candidate.Flags |= ResidueInspectionFlags.Changed;
            }
            var binaryBackup = candidate.Content == ResidueContentKind.Backup &&
                ResidueOwnershipPolicy.BinaryBackupName(candidate.Path) is not null;
            if (!binaryBackup && candidate.Content is not (ResidueContentKind.Executable or ResidueContentKind.Library or ResidueContentKind.Installer)
                || candidate.Flags.HasFlag(ResidueInspectionFlags.OtherProduct)) return;

            using var read = WindowsStartupFileMove.OpenVerifiedFileForRead(candidate.Path);
            var stable = ResidueFileGuard.ReadUninstallIdentity(read.SafeFileHandle, candidate.Path);
            if (stable != stamp || !ResidueFileGuard.IsPlainReadFile(read.SafeFileHandle, candidate.Path))
            {
                candidate.Flags |= ResidueInspectionFlags.Changed;
                scan.Note(ResidueSourceState.Changed);
                return;
            }

            var version = FileVersionInfo.GetVersionInfo(candidate.Path);
            candidate.Executable = new(Label(version.ProductName), Label(version.CompanyName),
                Label(version.OriginalFilename), Label(version.InternalName), Label(version.FileVersion));
            if (ResidueFileGuard.ReadUninstallIdentity(read.SafeFileHandle, candidate.Path) != stamp)
            {
                candidate.Flags |= ResidueInspectionFlags.Changed;
                candidate.Executable = null;
                scan.Note(ResidueSourceState.Changed);
                return;
            }

            if (candidate.Content != ResidueContentKind.Installer && candidate.Executable is { } metadata &&
                ProductMatches(metadata.Product) && CompanyMatches(metadata.Company))
            {
                var proof = new ResidueAssociation(scan.Source, ResidueDiscoveryBasis.BinaryMetadata, candidate.Path,
                    ResidueIdentitySource.ExecutableMetadata);
                candidate.Associations.Add(proof);
                AddMetadataAliases(metadata, proof);
                if (candidate.Content == ResidueContentKind.Executable) _binaries.Add(candidate.Path);
            }
            else if (candidate.Executable is { Product: { } product } && _otherNames.Contains(product))
                candidate.Flags |= ResidueInspectionFlags.OtherProduct;
        }

        private bool Protection(string path)
        {
            var restriction = Rules.DescribeFileSystemProtection(path, false, allowMachineCleanup: true);
            if (restriction is null) return false;
            if (Rules.AdditionalProtectedDirectories.Append(Rules.AppBaseDirectory).Any(directory => directory.Length > 0 &&
                (ResiduePathRules.IsSameOrUnder(path, directory) || ResiduePathRules.IsSameOrUnder(directory, path))))
                return true;
            if (restriction == LocalizationService.Source("Message.AFolderSharedByWindowsOrMultipleApps") &&
                (_packageScope is { } package && ResiduePathRules.IsSameOrUnder(path, package) ||
                 _virtualStoreScope is { } virtualStore && ResiduePathRules.IsSameOrUnder(path, virtualStore) ||
                 _winGetScopes.Any(scope => ResiduePathRules.IsSameOrUnder(path, scope)))) return false;
            return true;
        }

        private static bool StrictlyUnder(string path, string parent) => !Paths.Equals(path, parent) && ResiduePathRules.IsSameOrUnder(path, parent);

        private bool OtherProductDirectory(string path)
        {
            for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
                if (_otherDirectories.Contains(current)) return true;
            return false;
        }

        private static bool IsStructural(string path, bool? directory) => directory == true &&
            Path.GetFileName(path).ToLowerInvariant() is "users" or "apps" or "programs" or "applications" or "data" or
                "documents" or "downloads" or "desktop" or "pictures" or "videos" or "music" or "public" or "temp" or "packages";
        private static string? Label(string? value) => value is { Length: > 0 and <= 256 } && !value.Any(char.IsControl) ? value.Trim() : null;

        private static bool SafeSegment(string? name) => name is { Length: >= 3 and <= 128 } &&
            char.IsLetterOrDigit(name[0]) && char.IsLetterOrDigit(name[^1]) &&
            name.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' or ' ') &&
            name.ToLowerInvariant() is not ("app" or "bin" or "lib" or "programs" or "packages" or "data" or "setup" or "update" or "electron");

        private bool ProductMatches(string? name) => name is { Length: > 0 } &&
            (Paths.Equals(Program.Name, name) || ResidueNameMatcher.IsExactProductName(Program.Name, name) || _aliases.ContainsKey(name));

        private bool CompanyMatches(string? name) => string.IsNullOrWhiteSpace(Program.Publisher) ||
            name is not null && ResidueNameMatcher.MatchesPublisherName(Program.Publisher, name);

        private static bool WithinDriverPath(string path) => path.Split(Path.DirectorySeparatorChar)
            .Any(part => part.Equals("drivers", StringComparison.OrdinalIgnoreCase) || part.Equals("driverstore", StringComparison.OrdinalIgnoreCase));

        private static ResidueContentKind ContentOf(string path, bool directory, bool driverContext)
        {
            var name = Path.GetFileName(path).ToLowerInvariant();
            var extension = Path.GetExtension(name);
            if (driverContext || extension is ".sys" or ".inf" or ".cat") return ResidueContentKind.Driver;
            if (name.StartsWith("license", StringComparison.Ordinal) || extension is ".lic" or ".key")
                return ResidueContentKind.License;
            if (name is "backup" or "backups" or "settingbackups" || ResidueOwnershipPolicy.IsBackupSuffix(extension))
                return ResidueContentKind.Backup;
            if (directory) return ResidueContentKind.Directory;
            return extension switch
            {
                ".exe" => ResidueContentKind.Executable,
                ".dll" or ".ocx" => ResidueContentKind.Library,
                ".msi" or ".msp" or ".nupkg" => ResidueContentKind.Installer,
                ".log" or ".etl" or ".jsonl" => ResidueContentKind.Log,
                ".lnk" => ResidueContentKind.Shortcut,
                ".ini" or ".json" or ".xml" or ".config" or ".yaml" or ".yml" or ".toml" => ResidueContentKind.Configuration,
                _ => ResidueContentKind.Unknown,
            };
        }

        private string? Normalize(string? path)
        {
            if (path is not { Length: > 0 and <= 1024 }) return null;
            if (_normalized.TryGetValue(path, out var cached)) return cached;
            var normalized = !path.Split('\\', '/').Any(part => part is "." or "..") &&
                ResidueDetectionEngine.NormalizeProgramPath(path) is { } value ? value : null;
            // A sessão já é limitada por fonte; o teto evita crescer sem controle com dados hostis.
            if (_normalized.Count < 8192) _normalized[path] = normalized;
            return normalized;
        }

        private static bool Expected(Exception error) => StartupErrors.Expected(error) || error is SecurityException;
        private static ResidueSourceState ErrorState(Exception error) => error switch
        {
            UnauthorizedAccessException or SecurityException or System.ComponentModel.Win32Exception { NativeErrorCode: 5 }
                => ResidueSourceState.AccessDenied,
            System.ComponentModel.Win32Exception { NativeErrorCode: 32 or 33 } or IOException { HResult: unchecked((int)0x80070020) or unchecked((int)0x80070021) }
                => ResidueSourceState.Busy,
            _ => ResidueSourceState.Unavailable,
        };

        private static ResidueInspectionFlags ErrorFlags(Exception error) => ErrorState(error) switch
        {
            ResidueSourceState.AccessDenied => ResidueInspectionFlags.Unreadable | ResidueInspectionFlags.AccessDenied,
            ResidueSourceState.Busy => ResidueInspectionFlags.Unreadable | ResidueInspectionFlags.InUse,
            _ => ResidueInspectionFlags.Unreadable,
        };

        private sealed class Candidate(string path, ResidueCategory category, ResidueContentKind content)
        {
            internal string Path { get; } = path;
            internal ResidueCategory Category { get; } = category;
            internal ResidueContentKind Content { get; } = content;
            internal ResidueInspectionFlags Flags { get; set; }
            internal HashSet<ResidueAssociation> Associations { get; } = [];
            internal CleanupDirectoryIdentity? DirectoryIdentity { get; set; }
            internal CleanupFileIdentity? FileIdentity { get; set; }
            internal string? ParentIdentity { get; set; }
            internal string? EmptyDirectoryFingerprint { get; set; }
            internal ResidueExecutableMetadata? Executable { get; set; }
            internal long? Length { get; set; }
            internal bool Validated { get; set; }
            internal string? ShortcutTarget { get; set; }
            internal string? Parent { get; set; }
            internal List<string> Children { get; } = [];

            internal ResidueCandidateEvidence ToEvidence(PostUninstallTarget target, bool inventoryKnown) => new(Path, Category, Content,
                target.Program.Name, target.Program.MsiProductCode, target.IdentitySnapshot?.Id, Parent, Children.ToArray(),
                Associations.ToArray(), inventoryKnown && Validated ? Flags : Flags | ResidueInspectionFlags.Incomplete,
                Length, Executable, FileIdentity, DirectoryIdentity, ShortcutTarget)
                { ParentIdentity = ParentIdentity, EmptyDirectoryFingerprint = EmptyDirectoryFingerprint };
        }
    }

    private TimeProvider Clock => clock ?? TimeProvider.System;
    private TimeSpan TimePerSource => timePerSource ?? TimeSpan.FromMilliseconds(1500);
    private int ProbesPerSource => probesPerSource;
    private TimeSpan FocusTime => timePerSource ?? TimeSpan.FromSeconds(15);
    private ResiduePathRules Rules => rules;
    private IReadOnlyList<PostUninstallShortcutRoot> ShortcutRoots => shortcutRoots;
    private Func<Guid, uint, string?> ReadMsiLocation => readMsiLocation ?? WindowsMsiInventory.ReadInstallLocation;

    private sealed class StopSource(ResidueInvestigationLimit limit) : Exception
    {
        internal ResidueInvestigationLimit Limit { get; } = limit;
    }

    private sealed class Budget(string source, TimeProvider clock, TimeSpan limit, int probes, CancellationToken token,
        Action<int>? progress)
    {
        private readonly long _start = clock.GetTimestamp();
        internal string Source => source;
        internal int Probes { get; private set; }
        internal ResidueSourceState State { get; private set; }
        internal ResidueInvestigationLimit? Limit { get; private set; }
        internal TimeSpan Elapsed => clock.GetElapsedTime(_start);
        internal void Check()
        {
            token.ThrowIfCancellationRequested();
            if (Elapsed > limit) throw new StopSource(ResidueInvestigationLimit.Time);
        }
        internal void Step()
        {
            Check();
            if (Probes >= probes) throw new StopSource(ResidueInvestigationLimit.Probes);
            Probes++;
            if (Probes % 64 == 0) progress?.Invoke(Probes);
        }
        internal void NoteLimit(ResidueInvestigationLimit cause)
        {
            Limit = cause;
            Note(ResidueSourceState.Limited);
        }
        internal void Note(ResidueSourceState state)
        {
            if (state > State) State = state;
        }
    }
}
