using System.IO;
using System.Text.Json;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal sealed partial class ResidueFileInvestigator
{
    private sealed partial class Session
    {
        private void DiscoverRegistration(Budget scan)
        {
            var registered = Normalize(Program.InstallLocation);
            var innoLocation = registered is null ? Normalize(Program.InnoAppPath) : null;
            if ((Target.Location ?? registered ?? innoLocation) is { } location &&
                !InstallerMetadataEnricher.IsSharedBootstrapperCache(location))
                AddRoot(location, new(Installation, ResidueDiscoveryBasis.RegisteredDirectory, location,
                    registered is null && innoLocation is null ? ResidueIdentitySource.WindowsInstaller : ResidueIdentitySource.InstallLocation));
            else if (Program.MsiProductCode != Guid.Empty && Owner.ReadMsiLocation(Program.MsiProductCode, Program.MsiContext) is { } msi)
                AddRoot(msi, new(Installation, ResidueDiscoveryBasis.RegisteredDirectory, msi, ResidueIdentitySource.WindowsInstaller));
            else if (!(Program.Kind == ProgramKind.StoreApp && SafePackageFamily(Program.OptionalPackageFamily)))
                scan.Note(ResidueSourceState.Unavailable);

            if (ReadIcon(Program) is { } icon)
                ProbeExecutable(icon, new(Installation, ResidueDiscoveryBasis.RegisteredBinary, icon,
                    ResidueIdentitySource.DisplayIcon), scan, direct: true);
        }

        private void DiscoverSnapshot(Budget scan)
        {
            var snapshot = Target.IdentitySnapshot;
            if (snapshot is null || snapshot.CapturedAt < _clock.GetUtcNow() - ResidueIdentitySnapshotStore.Retention ||
                snapshot.CapturedAt > _clock.GetUtcNow() || snapshot.Version != ResidueIdentitySnapshot.CurrentVersion)
            {
                scan.Note(ResidueSourceState.Unavailable);
                return;
            }

            foreach (var limitation in snapshot.Limitations)
                scan.Note(limitation.Issue switch
                {
                    ResidueIdentityIssue.Limit => ResidueSourceState.Limited,
                    ResidueIdentityIssue.AccessDenied => ResidueSourceState.AccessDenied,
                    _ => ResidueSourceState.Partial,
                });

            foreach (var observation in snapshot.Observations)
            {
                scan.Step();
                var evidence = new ResidueAssociation(Snapshot, ResidueDiscoveryBasis.HistoricalPath,
                    observation.Location, observation.Source);
                var path = Normalize(observation.Location);
                switch (observation.Kind)
                {
                    case ResidueIdentityKind.Directory when path is not null:
                        if (observation.DirectoryIdentity is { } directory) _historicalDirectories.TryAdd(path, directory);
                        // An icon or an installer located in a shared folder does not identify its parent.
                        if (observation.Source is ResidueIdentitySource.InstallLocation or ResidueIdentitySource.WindowsInstaller or
                            ResidueIdentitySource.KnownDirectory or ResidueIdentitySource.Configuration &&
                            !InstallerMetadataEnricher.IsSharedBootstrapperCache(path))
                            AddRoot(path, evidence);
                        break;
                    case ResidueIdentityKind.Installer when path is not null:
                        if (observation.FileIdentity is { } installer) _historicalFiles.TryAdd(path, installer);
                        _installers.Add(path);
                        AddEvidence(_references, path, evidence);
                        break;
                    case ResidueIdentityKind.Executable when path is not null:
                        if (observation.FileIdentity is { } file) _historicalFiles.TryAdd(path, file);
                        if (observation.Executable is { } metadata && ProductMatches(metadata.Product) && CompanyMatches(metadata.Company))
                            AddMetadataAliases(metadata, evidence with { Basis = ResidueDiscoveryBasis.BinaryMetadata });
                        ProbeExecutable(path, evidence, scan, direct: observation.Source == ResidueIdentitySource.DisplayIcon);
                        break;
                    case ResidueIdentityKind.Shortcut when path is not null:
                        // Reread it only through an approved shortcut root. A historical path alone is not a current link.
                        AddEvidence(_references, path, evidence);
                        break;
                    case ResidueIdentityKind.RegistryKey:
                    case ResidueIdentityKind.RegistryValue:
                    case ResidueIdentityKind.Task:
                    case ResidueIdentityKind.Service:
                        if (Normalize(observation.Target) is { } reference && IsExecutable(reference))
                        {
                            AddEvidence(_references, reference, evidence);
                            ProbeExecutable(reference, evidence, scan, direct: false);
                        }
                        break;
                }
            }
        }

        private void DiscoverInstallers(Budget scan)
        {
            DiscoverCommand(Program.UninstallString, ResidueIdentitySource.UninstallCommand);
            DiscoverCommand(Program.QuietUninstallString, ResidueIdentitySource.QuietUninstallCommand);

            // A saved snapshot can outlive its ARP commands.
            foreach (var image in _installers.ToArray())
            {
                var evidence = _references.GetValueOrDefault(image)?.FirstOrDefault() ??
                    new(Installer, ResidueDiscoveryBasis.Installer, image);
                ProbeInstaller(image, evidence, scan);
            }

            void DiscoverCommand(string command, ResidueIdentitySource source)
            {
                if (ReadCommandPath(command) is not { } image) return;
                _installers.Add(image);
                AddEvidence(_references, image, new(Installer, ResidueDiscoveryBasis.Installer, image, source));
            }
        }

        private void ProbeInstaller(string image, ResidueAssociation evidence, Budget scan)
        {
            if (Path.GetDirectoryName(image) is not { } parent || Protection(parent) ||
                InstallerMetadataEnricher.IsSharedBootstrapperCache(parent)) return;
            var leaf = Path.GetFileNameWithoutExtension(image);
            var inno = InstallerMetadataEnricher.IsInnoUninstallerFileName(leaf);
            var squirrel = Paths.Equals(leaf, "Update") && StrictlyUnder(parent, Rules.AppDataLocal);
            var nsisName = leaf.StartsWith("uninstall ", StringComparison.OrdinalIgnoreCase) ? leaf[10..] : null;
            var dedicated = ProductMatches(Path.GetFileName(parent));
            var tech = Program.Technologies != InstallerTechnology.None ? Program.Technologies : InstallerMetadataEnricher.DetectTechnologies(Program);
            var nsis = ProductMatches(nsisName) || (dedicated || tech.HasFlag(InstallerTechnology.Nsis)) &&
                (Program.Kind == ProgramKind.Nsis || tech.HasFlag(InstallerTechnology.Nsis) ||
                 Paths.Equals(leaf, "uninstall") || Paths.Equals(leaf, "uninst"));
            var userPrograms = Normalize(Path.Combine(Rules.AppDataLocal, "Programs"));
            var grandparent = Path.GetDirectoryName(parent);
            var vendorNested = grandparent is not null && SafeSegment(Program.Publisher) &&
                Paths.Equals(Path.GetFileName(grandparent), Program.Publisher) &&
                Path.GetDirectoryName(grandparent) is { } greatGrand &&
                Rules.StandardRoots.Any(root => Paths.Equals(root, greatGrand));
            var dedicatedScope = Rules.IsInsideApprovedScope(parent, null) &&
                (grandparent is not null && Rules.StandardRoots.Any(root => Paths.Equals(root, grandparent)) ||
                 userPrograms is not null && Paths.Equals(grandparent, userPrograms) ||
                 vendorNested);
            if (!dedicated && !(dedicatedScope && (inno || squirrel || nsis))) return;

            Visit(image, false, [evidence], scan, depth: -1, driverContext: false);
            // Squirrel/Inno/NSIS give a location lead. The installer itself cannot validate a product binary.
            AddRoot(parent, evidence with { Basis = ResidueDiscoveryBasis.ContainingDirectory });
            if ((nsis || inno || squirrel) && SafeSegment(Path.GetFileName(parent)))
                AddAlias(Path.GetFileName(parent), evidence); // The same command remains the origin of this alias.
        }

        private void DiscoverPackages(Budget scan)
        {
            var snapshot = Target.IdentitySnapshot is { } saved && saved.Version == ResidueIdentitySnapshot.CurrentVersion &&
                saved.CapturedAt >= _clock.GetUtcNow() - ResidueIdentitySnapshotStore.Retention &&
                saved.CapturedAt <= _clock.GetUtcNow() ? saved : null;
            var packageFamily = Program.OptionalPackageFamily ??
                snapshot?.Observations.FirstOrDefault(item => item.Source == ResidueIdentitySource.Msix)?.Target;
            var winget = Program.WinGetPackageIdentifier ??
                snapshot?.Observations.FirstOrDefault(item => item.Source == ResidueIdentitySource.WinGetRegistration)?.Location;
            if (SafePackageFamily(packageFamily))
            {
                _packageScope = Normalize(Path.Combine(Rules.AppDataLocal, "Packages", packageFamily!));
                AddRoot(_packageScope, new(Packages, ResidueDiscoveryBasis.Package, packageFamily!, ResidueIdentitySource.Msix));
            }
            if (SafeSegment(winget) && winget!.Contains('.') && !winget.Contains(' '))
            {
                var parent = Path.Combine(Rules.AppDataLocal, "Microsoft", "WinGet", "Packages");
                ProbeWinGetPackages(parent, winget, scan);
            }
            if (Normalize(Target.Location ?? Program.InstallLocation) is { } location &&
                (StrictlyUnder(location, Rules.ProgramFiles) || StrictlyUnder(location, Rules.ProgramFilesX86)))
            {
                _virtualStoreScope = Normalize(Path.Combine(Rules.AppDataLocal, "VirtualStore", location[3..]));
                AddRoot(_virtualStoreScope, new(Packages, ResidueDiscoveryBasis.RegisteredDirectory, location,
                    ResidueIdentitySource.InstallLocation));
            }
        }

        private void ProbeWinGetPackages(string parent, string identifier, Budget scan)
        {
            if (Normalize(parent) is not { } normalized ||
                !StrictlyUnder(normalized, Rules.AppDataLocal) ||
                Rules.AdditionalProtectedDirectories.Append(Rules.AppBaseDirectory).Any(location => location.Length > 0 &&
                    (ResiduePathRules.IsSameOrUnder(normalized, location) || ResiduePathRules.IsSameOrUnder(location, normalized))))
                return;
            try
            {
                using var pins = new WindowsStartupFileMove.DirectoryPins();
                pins.Pin(parent, forCleanup: true);
                if (!ResidueFileGuard.PathIsCanonical(parent))
                {
                    scan.Note(ResidueSourceState.Unavailable);
                    return;
                }
                foreach (var directory in Directory.EnumerateDirectories(parent))
                {
                    scan.Step();
                    var name = Path.GetFileName(directory);
                    if (Paths.Equals(name, identifier) ||
                        name.StartsWith(identifier + "_", StringComparison.OrdinalIgnoreCase) &&
                        SafePackageFamily(name[(identifier.Length + 1)..]))
                    {
                        _winGetScopes.Add(directory);
                        AddRoot(directory, new(Packages, ResidueDiscoveryBasis.Package, identifier, ResidueIdentitySource.WinGetRegistration));
                    }
                }
            }
            catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode is 2 or 3) { }
        }

        private static bool SafePackageFamily(string? family)
        {
            if (family is not { Length: > 14 } || family[^14] != '_') return false;
            return family[..^14].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.') &&
                family[^13..].All(char.IsAsciiLetterOrDigit);
        }

        private void ProbeExecutable(string path, ResidueAssociation evidence, Budget scan, bool direct)
        {
            if (!IsExecutable(path) || Protection(path) || Path.GetDirectoryName(path) is not { } parent) return;
            var candidate = Visit(path, false, [evidence], scan, depth: -1, driverContext: false);
            var nameMatches = ProductMatches(Path.GetFileNameWithoutExtension(path));
            var metadataMatches = candidate?.Associations.Any(item => item.Basis == ResidueDiscoveryBasis.BinaryMetadata) == true;
            var verifiedStamp = candidate?.Associations.Any(item => item.Basis == ResidueDiscoveryBasis.HistoricalIdentity) == true;
            var associatedParent = ProductMatches(Path.GetFileName(parent)) ||
                _roots.ContainsKey(parent) || _expanded.Contains(parent);
            if (metadataMatches || nameMatches || verifiedStamp && associatedParent || direct && associatedParent)
                _binaries.Add(path);
            if (metadataMatches || associatedParent || direct && nameMatches &&
                Rules.IsInsideApprovedScope(parent, null) && !Paths.Equals(Path.GetFileName(parent), Program.Publisher))
                AddRoot(parent, evidence with { Basis = ResidueDiscoveryBasis.ContainingDirectory });
        }

        private void AddMetadataAliases(ResidueExecutableMetadata metadata, ResidueAssociation evidence)
        {
            AddAlias(metadata.Product, evidence);
            foreach (var name in new[] { metadata.InternalName, metadata.OriginalFileName })
            {
                if (name is null) continue;
                var alias = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
                AddAlias(alias, evidence);
            }
        }

        private void ReadElectronManifest(Candidate root, Budget scan)
        {
            if (root.Flags.HasFlag(ResidueInspectionFlags.OtherProduct) || !_expanded.Contains(root.Path) ||
                !_manifestChecked.Add(root.Path)) return;
            var bases = new List<string> { root.Path };
            bases.AddRange(InstallerMetadataEnricher.EnumerateSquirrelAppDirectories(root.Path));
            foreach (var appBase in bases)
            {
                if (TryReadUnpackedElectronManifest(root, Path.Combine(appBase, "resources", "app", "package.json"), scan))
                    return;
                if (TryReadPackedElectronManifest(root, Path.Combine(appBase, "resources", "app.asar"), scan))
                    return;
            }
        }

        private bool TryReadUnpackedElectronManifest(Candidate root, string manifest, Budget scan)
        {
            if (Protection(manifest)) return false;
            scan.Step();
            try
            {
                using var pins = new WindowsStartupFileMove.DirectoryPins();
                var parent = Path.GetDirectoryName(manifest)!;
                pins.Pin(parent, forCleanup: true);
                if (!ResidueFileGuard.PathIsCanonical(parent)) return false;
                using var input = WindowsStartupFileMove.OpenVerifiedFileForRead(manifest);
                if (!_candidates.TryGetValue(manifest, out var file) || file.FileIdentity is not { } stamp ||
                    !ResidueFileGuard.IsPlainReadFile(input.SafeFileHandle, manifest) ||
                    ResidueFileGuard.ReadUninstallIdentity(input.SafeFileHandle, manifest) != stamp)
                    return false;
                if (input.Length > 65536) { scan.Note(ResidueSourceState.Limited); return false; }
                using var json = JsonDocument.Parse(input, new JsonDocumentOptions { MaxDepth = 16 });
                if (json.RootElement.ValueKind != JsonValueKind.Object ||
                    !json.RootElement.TryGetProperty("productName", out var product) || product.ValueKind != JsonValueKind.String ||
                    !ProductMatches(product.GetString()) ||
                    !json.RootElement.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String) return false;
                if (ResidueFileGuard.ReadUninstallIdentity(input.SafeFileHandle, manifest) != stamp)
                {
                    file.Flags |= ResidueInspectionFlags.Changed;
                    scan.Note(ResidueSourceState.Changed);
                    return false;
                }
                var evidence = new ResidueAssociation(scan.Source, ResidueDiscoveryBasis.ElectronManifest, manifest);
                root.Associations.Add(evidence);
                file.Associations.Add(evidence);
                AddAlias(name.GetString(), evidence);
                return true;
            }
            catch (Exception error) when (Expected(error))
            {
                if (error is FileNotFoundException or DirectoryNotFoundException ||
                    error is System.ComponentModel.Win32Exception { NativeErrorCode: 2 or 3 }) return false;
                scan.Note(ErrorState(error));
                return false;
            }
        }

        private bool TryReadPackedElectronManifest(Candidate root, string asarPath, Budget scan)
        {
            if (Protection(asarPath)) return false;
            scan.Step();
            try
            {
                using var pins = new WindowsStartupFileMove.DirectoryPins();
                var parent = Path.GetDirectoryName(asarPath)!;
                pins.Pin(parent, forCleanup: true);
                if (!ResidueFileGuard.PathIsCanonical(parent)) return false;
                using var input = WindowsStartupFileMove.OpenVerifiedFileForRead(asarPath);
                if (!_candidates.TryGetValue(asarPath, out var file) || file.FileIdentity is not { } stamp ||
                    !ResidueFileGuard.IsPlainReadFile(input.SafeFileHandle, asarPath) ||
                    ResidueFileGuard.ReadUninstallIdentity(input.SafeFileHandle, asarPath) != stamp)
                    return false;
                if (!InstallerMetadataEnricher.TryReadElectronAsarManifest(input, out var productName, out var packageName, out var limited))
                {
                    if (limited) scan.Note(ResidueSourceState.Limited);
                    return false;
                }
                if (!ProductMatches(productName)) return false;
                if (ResidueFileGuard.ReadUninstallIdentity(input.SafeFileHandle, asarPath) != stamp)
                {
                    file.Flags |= ResidueInspectionFlags.Changed;
                    scan.Note(ResidueSourceState.Changed);
                    return false;
                }
                var evidence = new ResidueAssociation(scan.Source, ResidueDiscoveryBasis.ElectronManifest, asarPath);
                root.Associations.Add(evidence);
                file.Associations.Add(evidence);
                AddAlias(packageName, evidence);
                return true;
            }
            catch (Exception error) when (Expected(error))
            {
                if (error is FileNotFoundException or DirectoryNotFoundException ||
                    error is System.ComponentModel.Win32Exception { NativeErrorCode: 2 or 3 }) return false;
                scan.Note(ErrorState(error));
                return false;
            }
        }

        private void DiscoverShortcuts(PostUninstallShortcutRoot source, Budget scan)
        {
            if (Normalize(source.Path) is not { } root)
            {
                scan.Note(ResidueSourceState.Unavailable);
                return;
            }
            try
            {
                using var pins = new WindowsStartupFileMove.DirectoryPins();
                pins.Pin(Path.GetDirectoryName(root)!, forCleanup: true);
                Walk(root, ShortcutDepth);
            }
            catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode is 2 or 3) { }

            void Walk(string directory, int depth)
            {
                using var pin = WindowsStartupFileMove.DirectoryPins.PinCleanupDirectory(directory);
                if (!ResidueFileGuard.PathIsCanonical(directory)) { scan.Note(ResidueSourceState.Unavailable); return; }
                foreach (var path in Directory.EnumerateFileSystemEntries(directory))
                {
                    scan.Step();
                    try
                    {
                        var attributes = File.GetAttributes(path);
                        if ((attributes & WindowsFeatures.CleanupFiles.IndirectAttributes) != 0) continue;
                        if (attributes.HasFlag(FileAttributes.Directory))
                        {
                            if (depth > 0) Walk(path, depth - 1);
                            else scan.Note(ResidueSourceState.Limited);
                        }
                        else if (Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                            ReadShortcut(path, source, scan);
                    }
                    catch (Exception error) when (Expected(error)) { scan.Note(ErrorState(error)); }
                }
            }
        }

        private void ReadShortcut(string path, PostUninstallShortcutRoot source, Budget scan)
        {
            using var read = WindowsStartupFileMove.OpenVerifiedFileForRead(path);
            if (!ResidueFileGuard.IsPlainReadFile(read.SafeFileHandle, path)) return;
            if (read.Length > 1024 * 1024) { scan.Note(ResidueSourceState.Limited); return; }

            var metadata = WindowsStartupShortcutReader.TryReadRaw(path, checkTargetAvailability: false);
            var binary = Normalize(metadata.Target.Path);
            if (binary is null || !IsExecutable(binary) || Protection(binary))
            {
                if (_references.ContainsKey(path) || ProductMatches(Path.GetFileNameWithoutExtension(path)))
                {
                    var unresolved = GetCandidate(path, false, false, []);
                    unresolved.Flags |= ResidueInspectionFlags.Indirect;
                    scan.Note(ResidueSourceState.Unavailable);
                }
                return;
            }

            var known = _binaries.Contains(binary) || ProductMatches(Path.GetFileNameWithoutExtension(binary)) &&
                (_rootHints.Any(root => StrictlyUnder(binary, root)) ||
                 _candidates.TryGetValue(binary, out var observed) && observed.Content == ResidueContentKind.Executable);
            var evidence = new ResidueAssociation(source.Source, ResidueDiscoveryBasis.ShortcutTarget, binary, ResidueIdentitySource.Shortcuts);
            if (!known)
            {
                // Link name alone can't pull a new location into scope. Check PE metadata when the link and target
                // indicate the same product, then require evidence from the actual target.
                if (!ProductMatches(Path.GetFileNameWithoutExtension(path)) &&
                    !ProductMatches(Path.GetFileNameWithoutExtension(binary))) return;
                known = ProbeShortcutTarget(binary, evidence, scan);
            }
            if (!known || _otherReferences.Contains(binary) || OtherProductDirectory(binary))
                return;

            var candidate = GetCandidate(path, false, false, [evidence]);
            candidate.FileIdentity = ResidueFileGuard.ReadUninstallIdentity(read.SafeFileHandle, path);
            candidate.Length = candidate.FileIdentity?.Length;
            candidate.ShortcutTarget = binary;
            candidate.Flags |= source.IsStartup ? ResidueInspectionFlags.Referenced : ResidueInspectionFlags.RestrictedPath;
            AddEvidence(_references, binary, evidence);
            if (_candidates.TryGetValue(binary, out var referenced) && source.IsStartup)
                referenced.Flags |= ResidueInspectionFlags.Referenced;
            _binaries.Add(binary);
        }

        private bool ProbeShortcutTarget(string binary, ResidueAssociation evidence, Budget scan)
        {
            // Hold a provisional file apart from the candidate set unless its PE identifies the product.
            var alreadyDiscovered = _candidates.ContainsKey(binary);
            var product = Visit(binary, false, [evidence], scan, -1, driverContext: false);
            if (product?.Associations.Any(item => item.Basis == ResidueDiscoveryBasis.BinaryMetadata) == true)
            {
                AddRoot(Path.GetDirectoryName(binary), evidence with { Basis = ResidueDiscoveryBasis.ContainingDirectory });
                return true;
            }
            if (!alreadyDiscovered) _candidates.Remove(binary);
            return false;
        }

        private string? ReadIcon(InstalledProgram program) =>
            program.DisplayIconRegistration.Length <= 4096 &&
            RegisteredProgramIcon.TryParse(program.DisplayIconRegistration, out var icon, out _) && Normalize(icon) is { } path &&
            IsExecutable(path) ? path : null;

        private string? ReadCommandPath(string command) => command.Length is > 0 and <= 4096 &&
            UninstallCommandSplitter.TrySeparate(command, out var split) && Normalize(split.FileName) is { } path &&
            Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) ? path : null;

        private static bool IsExecutable(string path) => Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
            !StartupPaths.Indirect.Contains(Path.GetFileName(path));
    }
}
