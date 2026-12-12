using System.Diagnostics;
using System.IO;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal enum HistoricalAnchorKind
{
    SignedImageWithAppPaths,
    SignedImageWithMachineRegistry,
    OrphanMachineArp,
}

internal sealed record HistoricalMachineAnchor(string Image, CleanupFileIdentity Identity, CleanupDirectoryIdentity Directory,
    string Digest, string RegistryPath, string PhysicalPath, RegistryInvestigationView View, long RegistryWrite,
    string ReferenceFingerprint, ResidueExecutableMetadata Metadata,
    HistoricalAnchorKind Kind = HistoricalAnchorKind.SignedImageWithAppPaths,
    string? InstallDirectory = null,
    string? VerifiedSigner = null);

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
        target ??= await TryReconstructHistoricalOrphanArpTargetAsync(
            new InstalledProgram { Name = hint.Name, Publisher = hint.Publisher ?? string.Empty, DisplayVersion = hint.DisplayVersion ?? string.Empty },
            inventory, token).ConfigureAwait(false);
        return target is null ? null : await ReviewReconstructedTargetAsync(target, inventory, token).ConfigureAwait(false);
    }

    public async Task<PostUninstallReview?> ReviewHistoricalMachineAsync(InstalledProgram clue,
        IProgramInventoryService inventory, CancellationToken token)
    {
        if (!MachineResidueProcessTrust.IsAvailable()) return null;
        var target = await Task.Run(() => ReconstructManualTarget(clue, token), token).ConfigureAwait(false);
        target ??= await TryReconstructHistoricalOrphanArpTargetAsync(clue, inventory, token).ConfigureAwait(false);
        return target is null ? null : await ReviewReconstructedTargetAsync(target, inventory, token).ConfigureAwait(false);
    }

    public async Task<PostUninstallReview?> ReviewHistoricalUserAsync(ResidueIdentitySnapshot hint,
        IProgramInventoryService inventory, CancellationToken token)
    {
        if (Environment.IsPrivilegedProcess || hint.Machine ||
            hint.OwnerSid != WindowsSessionCapabilities.CurrentUserSid())
            return null;
        var folder = hint.Observations.FirstOrDefault(o => o.Kind == ResidueIdentityKind.Directory &&
            !rules.IsMachineCleanupPath(o.Location))?.Location ?? string.Empty;
        var clue = new InstalledProgram
        {
            Name = hint.Name,
            Publisher = hint.Publisher ?? string.Empty,
            DisplayVersion = hint.DisplayVersion ?? string.Empty,
            InstallLocation = folder,
            UninstallString = hint.Observations.FirstOrDefault(o => o.Kind == ResidueIdentityKind.Installer)?.Location ?? string.Empty,
        };
        return await ReviewHistoricalUserAsync(clue, inventory, token).ConfigureAwait(false);
    }

    public async Task<PostUninstallReview?> ReviewHistoricalUserAsync(InstalledProgram clue,
        IProgramInventoryService inventory, CancellationToken token)
    {
        if (Environment.IsPrivilegedProcess) return null;
        var target = await Task.Run(() => ReconstructHistoricalUserTarget(clue, token), token).ConfigureAwait(false);
        if (target is null) return null;
        var review = await ScanAsync(target, inventory, token).ConfigureAwait(false);
        return review.AbsenceVerified || review.OrphanArpVerified ? review : null;
    }

    private async Task<PostUninstallReview> ReviewReconstructedTargetAsync(PostUninstallTarget target,
        IProgramInventoryService inventory, CancellationToken token)
    {
        var review = await ScanAsync(target, inventory, token).ConfigureAwait(false);
        if ((!review.AbsenceVerified && !review.OrphanArpVerified) || review.Items.Count == 0) return review;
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
            rules.DescribeFileSystemProtection(folder, false, allowMachineCleanup: true) is not null)
            return null;
        var inProgramFiles = new[] { rules.ProgramFiles, rules.ProgramFilesX86 }.Any(root => root.Length > 0 &&
            ResiduePathRules.IsSameOrUnder(folder, root));
        if (!inProgramFiles && !WindowsRecycleRemover.IsAdministratorControlledChain(folder))
            return null;
        try
        {
            using var pins = new WindowsStartupFileMove.DirectoryPins();
            pins.Pin(folder, forCleanup: true);
            var proven = FindUniqueHistoricalAnchorInFolder(folder, clue.Name, clue.Publisher, clue.DisplayVersion,
                "*.exe", token)
                ?? FindUniqueHistoricalAnchorInFolder(folder, clue.Name, clue.Publisher, clue.DisplayVersion,
                "*.dll", token);
            if (proven is null ||
                ResidueNameMatcher.TrimProductName(proven.Metadata.Product!) is not { Length: > 0 } name || !SafeProductSegment(name))
                return null;

            return CreateHistoricalTarget(proven, $@"HKEY_LOCAL_MACHINE\{WindowsUninstallRegistryView.UninstallPath}\{name}",
                proven.View != RegistryInvestigationView.Registry32, WindowsSessionCapabilities.CurrentUserSid(), DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (IsReadError(ex) || StartupErrors.Expected(ex)) { TraceFailure(ex); }
        return null;
    }

    private HistoricalMachineAnchor? FindUniqueHistoricalAnchorInFolder(string folder, string name, string? publisher,
        string? version, string pattern, CancellationToken token)
    {
        var candidates = Directory.EnumerateFiles(folder, pattern).Take(13).ToArray();
        if (candidates.Length > 12) return null;
        var anchors = new List<HistoricalMachineAnchor>();
        foreach (var path in candidates)
        {
            token.ThrowIfCancellationRequested();
            if (ReadHistoricalAnchor(path) is { } anchor && SameHistoricalProduct(name, publisher, version, anchor))
                anchors.Add(anchor);
        }
        return anchors is [var proven] ? proven : null;
    }

    internal async Task<PostUninstallTarget?> TryReconstructHistoricalOrphanArpTargetAsync(InstalledProgram clue,
        IProgramInventoryService inventory, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(clue.Name) || !SafeProductSegment(ResidueNameMatcher.TrimProductName(clue.Name)))
            return null;
        var reader = registryInvestigationReader ?? (registry is WindowsResidueRegistry ? new WindowsRegistryInvestigationReader() : null);
        if (reader is null) return null;
        var live = await inventory.GetInstalledProgramsAsync(token).ConfigureAwait(false);
        var verifier = orphanArpVerifier ?? new OrphanArpVerifier(rules);
        var views = reader.HasAlternateView
            ? new[] { RegistryInvestigationView.Registry64, RegistryInvestigationView.Registry32 }
            : [RegistryInvestigationView.Shared];
        var matches = new List<(RegistryInvestigationScope Scope, string LogicalPath, RegistryInvestigationRead Read, string DisplayName, string Publisher, string Version, string? InstallDir, string? Image)>();
        foreach (var view in views)
        {
            token.ThrowIfCancellationRequested();
            var scope = new RegistryInvestigationScope(true, null, view);
            var rootRead = reader.Read(scope, WindowsUninstallRegistryView.UninstallPath, children: true, readValue: null, () => token.ThrowIfCancellationRequested());
            foreach (var child in rootRead.Children ?? [])
            {
                token.ThrowIfCancellationRequested();
                var path = $@"{WindowsUninstallRegistryView.UninstallPath}\{child}";
                var fullRead = reader.Read(scope, path, children: true, readValue: _ => true, () => token.ThrowIfCancellationRequested());
                if (fullRead.Issue is not null || fullRead.PhysicalPath is null || fullRead.Values is null) continue;
                var displayName = fullRead.Values.FirstOrDefault(v => v.Name.Equals("DisplayName", StringComparison.OrdinalIgnoreCase))?.Text is [var dn] ? dn : null;
                if (string.IsNullOrWhiteSpace(displayName) || !ResidueNameMatcher.IsExactProductName(clue.Name, displayName)) continue;
                var publisher = fullRead.Values.FirstOrDefault(v => v.Name.Equals("Publisher", StringComparison.OrdinalIgnoreCase))?.Text is [var pub] ? pub : string.Empty;
                var version = fullRead.Values.FirstOrDefault(v => v.Name.Equals("DisplayVersion", StringComparison.OrdinalIgnoreCase))?.Text is [var ver] ? ver : string.Empty;
                if (!string.IsNullOrWhiteSpace(clue.Publisher) && !string.IsNullOrWhiteSpace(publisher) &&
                    !ResidueNameMatcher.MatchesPublisherName(clue.Publisher, publisher)) continue;
                var candidateProgram = new InstalledProgram
                {
                    Name = displayName, Publisher = publisher, DisplayVersion = version,
                    RegistryPath = $@"HKEY_LOCAL_MACHINE\{path}", RegistryKeyName = child,
                    Is64Bit = view != RegistryInvestigationView.Registry32,
                };
                if (!verifier.Verify(scope, path, fullRead, new(candidateProgram), live, new HashSet<string>(StringComparer.OrdinalIgnoreCase), []))
                    continue;
                var installDir = fullRead.Values.FirstOrDefault(v => v.Name.Equals("InstallLocation", StringComparison.OrdinalIgnoreCase))?.Text is [var loc] ? Normalize(loc) : null;
                var iconRaw = fullRead.Values.FirstOrDefault(v => v.Name.Equals("DisplayIcon", StringComparison.OrdinalIgnoreCase))?.Text is [var ic] ? ic : null;
                var iconPath = iconRaw is not null && RegisteredProgramIcon.TryParse(iconRaw, out var parsedIcon, out _) ? Normalize(parsedIcon) : null;
                matches.Add((scope, path, fullRead, displayName, publisher, version, installDir, iconPath));
            }
        }
        if (matches is not [var orphan]) return null;
        var fingerprint = ResidueOwnershipPolicy.Stamp(orphan.Read.Values!.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase));
        var anchor = new HistoricalMachineAnchor(
            orphan.Image ?? string.Empty, default, default, fingerprint,
            orphan.LogicalPath, orphan.Read.PhysicalPath!, orphan.Scope.View, orphan.Read.Stamp, fingerprint,
            new(orphan.DisplayName, orphan.Publisher, null, null, orphan.Version),
            HistoricalAnchorKind.OrphanMachineArp, orphan.InstallDir);
        var fullReg = $@"HKEY_LOCAL_MACHINE\{orphan.LogicalPath}";
        var is64 = orphan.Scope.View != RegistryInvestigationView.Registry32;
        var program = new InstalledProgram
        {
            Name = orphan.DisplayName, Publisher = orphan.Publisher, DisplayVersion = orphan.Version,
            RegistryPath = fullReg, RegistryKeyName = orphan.LogicalPath.Split('\\')[^1], Is64Bit = is64,
            InstallLocation = orphan.InstallDir ?? string.Empty,
        };
        var observations = new List<ResidueIdentityObservation>
        {
            new(ResidueIdentitySource.Arp, ResidueIdentityKind.RegistryKey, fullReg) { Is64BitView = is64, RegistryLastWrite = orphan.Read.Stamp },
        };
        return new(program, orphan.InstallDir)
        {
            IdentitySnapshot = new(ResidueIdentitySnapshot.CurrentVersion, Guid.NewGuid(), DateTimeOffset.UtcNow,
                WindowsSessionCapabilities.CurrentUserSid(), program.Name,
                SafeLabel(program.Publisher), SafeLabel(program.DisplayVersion), true, Guid.Empty, 0, observations.ToArray(), []),
            HistoricalAnchor = anchor,
        };
    }

    private PostUninstallTarget? ReconstructHistoricalUserTarget(InstalledProgram clue, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(clue.Name) ||
            ResidueNameMatcher.TrimProductName(clue.Name) is not { Length: > 0 } product || !SafeProductSegment(product))
            return null;
        if (!ResiduePathRules.TryNormalize(clue.InstallLocation, out var folder) ||
            rules.IsMachineCleanupPath(folder) ||
            rules.DescribeFileSystemProtection(folder, false, allowMachineCleanup: false) is not null ||
            !ProbePath(folder))
            return null;
        try
        {
            using var pins = new WindowsStartupFileMove.DirectoryPins();
            pins.Pin(folder, forCleanup: true);
            using var dirHandle = ResidueFileGuard.OpenCleanupFile(folder, deleting: false);
            var dirIdentity = ResidueFileGuard.ReadCleanupDirectoryIdentity(dirHandle, folder);
            if (dirIdentity is null) return null;

            var observations = new List<ResidueIdentityObservation>
            {
                new(ResidueIdentitySource.InstallLocation, ResidueIdentityKind.Directory, folder) { DirectoryIdentity = dirIdentity },
            };
            var corroborated = false;
            var executablePath = default(string);
            var scanDirs = new List<string> { folder };
            scanDirs.AddRange(InstallerMetadataEnricher.EnumerateSquirrelAppDirectories(folder));
            foreach (var dir in scanDirs)
            {
                foreach (var path in Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly).Take(16))
                {
                    token.ThrowIfCancellationRequested();
                    var leaf = Path.GetFileName(path);
                    if (StartupPaths.Indirect.Contains(leaf) && !leaf.Equals("Update.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    using var file = WindowsStartupFileMove.OpenVerifiedFileForRead(path);
                    var fileId = ResidueFileGuard.ReadCleanupIdentity(file.SafeFileHandle, path);
                    if (fileId is null) continue;
                    var ver = FileVersionInfo.GetVersionInfo(path);
                    var meta = new ResidueExecutableMetadata(SafeLabel(ver.ProductName), SafeLabel(ver.CompanyName),
                        SafeLabel(ver.OriginalFilename), SafeLabel(ver.InternalName), SafeLabel(ver.FileVersion));
                    if (meta.Product is not null && ResidueNameMatcher.IsExactProductName(clue.Name, meta.Product) &&
                        (string.IsNullOrWhiteSpace(clue.Publisher) || meta.Company is not null && ResidueNameMatcher.MatchesPublisherName(clue.Publisher, meta.Company)))
                    {
                        corroborated = true;
                        executablePath ??= path;
                        observations.Add(new(ResidueIdentitySource.ExecutableMetadata, ResidueIdentityKind.Executable, path)
                        {
                            FileIdentity = fileId, Executable = meta,
                        });
                    }
                    else if (InstallerMetadataEnricher.IsRecognizedProductUninstaller(clue, path, folder))
                    {
                        observations.Add(new(ResidueIdentitySource.UninstallCommand, ResidueIdentityKind.Installer, path)
                        {
                            FileIdentity = fileId, Executable = meta,
                        });
                    }
                }
                var unpacked = Path.Combine(dir, "resources", "app", "package.json");
                var packed = Path.Combine(dir, "resources", "app.asar");
                if (File.Exists(unpacked))
                {
                    using var fs = WindowsStartupFileMove.OpenVerifiedFileForRead(unpacked);
                    if (fs.Length <= 65536)
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(fs, new System.Text.Json.JsonDocumentOptions { MaxDepth = 16 });
                        if (doc.RootElement.TryGetProperty("productName", out var pn) && pn.ValueKind == System.Text.Json.JsonValueKind.String &&
                            ResidueNameMatcher.IsExactProductName(clue.Name, pn.GetString()!))
                            corroborated = true;
                    }
                }
                else if (File.Exists(packed))
                {
                    using var fs = WindowsStartupFileMove.OpenVerifiedFileForRead(packed);
                    if (InstallerMetadataEnricher.TryReadElectronAsarManifest(fs, out var pn, out _, out _) &&
                        pn is not null && ResidueNameMatcher.IsExactProductName(clue.Name, pn))
                        corroborated = true;
                }
            }
            if (!corroborated) return null;

            var registration = $@"HKEY_CURRENT_USER\{WindowsUninstallRegistryView.UninstallPath}\{product}";
            var program = new InstalledProgram
            {
                Name = clue.Name, Publisher = clue.Publisher, DisplayVersion = clue.DisplayVersion,
                RegistryPath = registration, RegistryKeyName = product, Is64Bit = true,
                InstallLocation = folder, DisplayIconRegistration = executablePath is null ? string.Empty : "\"" + executablePath + "\"",
                UninstallString = clue.UninstallString,
            };
            return new(program, folder, dirIdentity)
            {
                IdentitySnapshot = new(ResidueIdentitySnapshot.CurrentVersion, Guid.NewGuid(), DateTimeOffset.UtcNow,
                    WindowsSessionCapabilities.CurrentUserSid(), program.Name, SafeLabel(program.Publisher),
                    SafeLabel(program.DisplayVersion), Machine: false, Guid.Empty, 0, observations.ToArray(), []),
            };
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
        var root = anchor.InstallDirectory ?? Path.GetDirectoryName(anchor.Image)!;
        var program = new InstalledProgram
        {
            Name = anchor.Metadata.Product!, Publisher = anchor.Metadata.Company!, DisplayVersion = anchor.Metadata.Version!,
            RegistryPath = registration, RegistryKeyName = registration.Split('\\')[^1], Is64Bit = registry64,
            InstallLocation = root, DisplayIconRegistration = anchor.Image.Length > 0 ? "\"" + anchor.Image + "\"" : string.Empty,
        };
        // Only live observations are projected into the newly minted snapshot. The old snapshot contributes no
        // identities, timestamps, fingerprints, ownership claims or permission to mutate.
        var registrySource = anchor.Kind == HistoricalAnchorKind.SignedImageWithAppPaths
            ? ResidueIdentitySource.AppPaths
            : anchor.Kind == HistoricalAnchorKind.OrphanMachineArp
                ? ResidueIdentitySource.Arp : ResidueIdentitySource.Configuration;
        var observations = new ResidueIdentityObservation[]
        {
            new(ResidueIdentitySource.InstallLocation, ResidueIdentityKind.Directory, root) { DirectoryIdentity = anchor.Directory },
            new(ResidueIdentitySource.DisplayIcon, ResidueIdentityKind.Executable, anchor.Image)
            {
                FileIdentity = anchor.Identity, Executable = anchor.Metadata,
            },
            new(registrySource, ResidueIdentityKind.RegistryValue, @"HKEY_LOCAL_MACHINE\" + anchor.RegistryPath)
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
                rules.DescribeFileSystemProtection(image, false, allowMachineCleanup: true) is not null)
                return null;
            var extension = Path.GetExtension(image);
            var isExe = extension.Equals(".exe", StringComparison.OrdinalIgnoreCase);
            var isDll = extension.Equals(".dll", StringComparison.OrdinalIgnoreCase);
            if ((!isExe && !isDll) || StartupPaths.Indirect.Contains(Path.GetFileName(image)))
                return null;

            var folder = Path.GetDirectoryName(image)!;
            var inProgramFiles = new[] { rules.ProgramFiles, rules.ProgramFilesX86 }.Any(root => root.Length > 0 &&
                ResiduePathRules.IsSameOrUnder(image, root));
            using var pins = new WindowsStartupFileMove.DirectoryPins();
            pins.Pin(folder, forCleanup: true);
            using var file = WindowsStartupFileMove.OpenVerifiedFileForRead(image);
            if (!MachineUninstallPolicy.IsProtectedUninstallImage(image) ||
                (!inProgramFiles && !WindowsRecycleRemover.IsAdministratorControlledChain(folder)) ||
                ReadVerifiedPeImage(file, image, allowDll: isDll) is not { } verified ||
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
            var metadata = new ResidueExecutableMetadata(product, company, version.OriginalFilename, version.InternalName, productVersion);
            var reader = registryInvestigationReader ?? new WindowsRegistryInvestigationReader();
            var mutation = new ResidueRegistryMutation(rules);
            var views = reader.HasAlternateView
                ? new[] { RegistryInvestigationView.Registry64, RegistryInvestigationView.Registry32 }
                : [RegistryInvestigationView.Shared];

            // Anchor Type 1 (07B): Signed binary + protected HKLM App Paths.
            if (isExe)
            {
                var appPathsKey = AppPaths + Path.GetFileName(image);
                HistoricalMachineAnchor? appPathsAnchor = null;
                var appPathsConflict = false;
                foreach (var view in views)
                {
                    var scope = new RegistryInvestigationScope(true, null, view);
                    var observation = reader.Read(scope, appPathsKey, false, name => name.Length == 0, () => { });
                    if (observation.Issue == RegistryInvestigationIssue.Missing) continue;
                    if (observation.Issue is not null || observation.PhysicalPath is not { } physical ||
                        observation.Values is not [{ Type: 1 or 2, Text: [var reference], Fingerprint: { } hash }] ||
                        !SamePath(ResidueRegistryIdentity.CommandPath(reference, observation.Values[0].Type == 2), image) ||
                        !mutation.IsProtectedHistoricalRegistryKey(appPathsKey, physical))
                    {
                        appPathsConflict = true;
                        break;
                    }
                    appPathsAnchor ??= new(image, verified.Identity, directoryIdentity, verified.Digest, appPathsKey, physical, view,
                        observation.Stamp, hash, metadata, HistoricalAnchorKind.SignedImageWithAppPaths, folder, signer);
                }
                if (appPathsConflict) return null;
                if (appPathsAnchor is not null) return appPathsAnchor;
            }

            // Anchor Type 2 (Stage 08): Signed binary (EXE or DLL) + protected HKLM SOFTWARE/Classes reference (when App Paths is absent).
            var trimmedProduct = ResidueNameMatcher.TrimProductName(product);
            var candidateKeys = new List<string>();
            if (SafeProductSegment(trimmedProduct))
            {
                candidateKeys.Add($@"SOFTWARE\{trimmedProduct}");
                if (SafeProductSegment(company) && !SamePath(company, trimmedProduct))
                    candidateKeys.Add($@"SOFTWARE\{company}\{trimmedProduct}");
            }
            if (isExe)
                candidateKeys.Add($@"SOFTWARE\Classes\Applications\{Path.GetFileName(image)}\shell\open\command");

            foreach (var regKey in candidateKeys.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                HistoricalMachineAnchor? regAnchor = null;
                var conflict = false;
                foreach (var view in views)
                {
                    var scope = new RegistryInvestigationScope(true, null, view);
                    var observation = reader.Read(scope, regKey, false, name =>
                        name.Length == 0 || InstallationValueNames.Contains(name) ||
                        name.Equals("Path", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Executable", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("ExePath", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("AppPath", StringComparison.OrdinalIgnoreCase), () => { });
                    if (observation.Issue == RegistryInvestigationIssue.Missing) continue;
                    if (observation.Issue is not null || observation.PhysicalPath is not { } physical ||
                        !mutation.IsProtectedHistoricalRegistryKey(regKey, physical))
                    {
                        conflict = true;
                        break;
                    }
                    var matched = observation.Values?.FirstOrDefault(v =>
                        v.Type is 1 or 2 && v.Text is [var raw] && v.Fingerprint is not null &&
                        ResidueRegistryIdentity.CommandPath(raw, v.Type == 2) is { } targetPath &&
                        (SamePath(targetPath, image) || SamePath(targetPath, folder)));
                    if (matched is not null)
                    {
                        regAnchor ??= new(image, verified.Identity, directoryIdentity, verified.Digest, regKey, physical, view,
                            observation.Stamp, matched.Fingerprint!, metadata,
                            HistoricalAnchorKind.SignedImageWithMachineRegistry, folder, signer);
                    }
                }
                if (conflict) return null;
                if (regAnchor is not null) return regAnchor;
            }
            return null;
        }
        catch (Exception ex) when (IsReadError(ex) || StartupErrors.Expected(ex)) { TraceFailure(ex); }
        return null;
    }

    private static UninstallImage? ReadVerifiedPeImage(FileStream stream, string path, bool allowDll)
    {
        if (!allowDll) return MachineUninstallPolicy.ReadImage(stream, path);
        if (ResidueFileGuard.ReadUninstallIdentity(stream.SafeFileHandle, path) is not { } identity) return null;
        using (var pe = new PEReader(stream, PEStreamOptions.LeaveOpen))
        {
            var headers = pe.PEHeaders;
            var characteristics = headers.CoffHeader.Characteristics;
            if (headers.PEHeader is null || !characteristics.HasFlag(Characteristics.ExecutableImage) ||
                !characteristics.HasFlag(Characteristics.Dll))
                return null;
        }
        stream.Position = 0;
        return new(identity, Convert.ToHexString(SHA256.HashData(stream)));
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
        var anchorDir = anchor.InstallDirectory ?? (anchor.Image.Length > 0 ? Path.GetDirectoryName(anchor.Image) : null);
        if (anchor.Kind == HistoricalAnchorKind.OrphanMachineArp)
        {
            if (item.RegistryInvestigation is { Scope.Machine: true, Source: RegistryInvestigationSource.Arp, OrphanArpVerified: true } arp)
                return SamePath(arp.PhysicalPath, anchor.PhysicalPath);
            return item.RegistryInvestigation is { Scope.Machine: true, NarrowReference: true, IsProtected: false,
                    Source: RegistryInvestigationSource.Software or RegistryInvestigationSource.AppPaths or RegistryInvestigationSource.Classes } reg &&
                (anchor.Image.Length > 0 && SamePath(reg.ReferencePath, anchor.Image) ||
                 anchorDir is not null && SamePath(reg.ReferencePath, anchorDir)) &&
                new ResidueRegistryMutation(rules).IsProtectedHistoricalRegistryKey(reg.Path, reg.PhysicalPath);
        }

        if (item.Category == ResidueCategory.File)
        {
            if (SamePath(item.Location, anchor.Image) && item.Investigation?.FileIdentity == anchor.Identity)
                return true;
            if (anchorDir is not null && item.Investigation is { FileIdentity: not null, Executable: { } meta } &&
                item.Investigation.Content is ResidueContentKind.Library or ResidueContentKind.Executable &&
                SamePath(Path.GetDirectoryName(item.Location), anchorDir) &&
                meta.Product is not null && ResidueNameMatcher.IsExactProductName(anchor.Metadata.Product!, meta.Product) &&
                meta.Company is not null && ResidueNameMatcher.MatchesPublisherName(anchor.Metadata.Company!, meta.Company) &&
                anchor.VerifiedSigner is not null &&
                StartupSignature.VerifiedPublisher(item.Location) is { Length: > 0 } fileSigner &&
                ResidueNameMatcher.MatchesPublisherName(anchor.VerifiedSigner, fileSigner))
                return true;
            return false;
        }

        return item.RegistryInvestigation is { Scope.Machine: true, NarrowReference: true, IsProtected: false,
                Source: RegistryInvestigationSource.Software or RegistryInvestigationSource.AppPaths or RegistryInvestigationSource.Classes } finding &&
            (SamePath(finding.ReferencePath, anchor.Image) ||
             anchorDir is not null && SamePath(finding.ReferencePath, anchorDir)) &&
            new ResidueRegistryMutation(rules).IsProtectedHistoricalRegistryKey(finding.Path, finding.PhysicalPath);
    }
}
