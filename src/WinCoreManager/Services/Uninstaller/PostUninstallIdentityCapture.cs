using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal sealed partial class PostUninstallResidues
{
    private ResidueIdentitySnapshot CaptureIdentity(PostUninstallTarget target, CancellationToken token)
    {
        var program = target.Program;
        var observations = new List<ResidueIdentityObservation>();
        var limitations = new HashSet<ResidueIdentityLimitation>();
        var applications = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var binaries = new Dictionary<string, (CleanupFileIdentity? Identity, ResidueExecutableMetadata? Metadata)>(StringComparer.OrdinalIgnoreCase);

        if (ResiduePathRules.IsUninstallEntryPath(program.RegistryPath))
            Add(new(ResidueIdentitySource.Arp, ResidueIdentityKind.RegistryKey, program.RegistryPath) { Is64BitView = program.Is64Bit });
        if (program.MsiProductCode != Guid.Empty)
            Add(new(ResidueIdentitySource.WindowsInstaller, ResidueIdentityKind.Package, program.MsiProductCode.ToString("B")));
        if (SafeLabel(program.WinGetPackageIdentifier) is { } identifier && identifier.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
            Add(new(ResidueIdentitySource.WinGetRegistration, ResidueIdentityKind.Package, identifier));
        if (program.Kind == ProgramKind.StoreApp)
        {
            if (SafeLabel(program.OptionalPackageFullName) is { } package)
                Add(new(ResidueIdentitySource.Msix, ResidueIdentityKind.Package, package) { Target = SafeLabel(program.OptionalPackageFamily) });
            return Snapshot();
        }

        var locationSource = Normalize(program.InstallLocation) is null
            ? (!string.IsNullOrWhiteSpace(program.InnoAppPath) ? ResidueIdentitySource.InstallLocation : ResidueIdentitySource.WindowsInstaller)
            : ResidueIdentitySource.InstallLocation;
        if (target.Location is { } location) ObserveDirectory(locationSource, location);
        else if (Normalize(program.InnoAppPath) is { } innoLocation && !InstallerMetadataEnricher.IsSharedBootstrapperCache(innoLocation))
            ObserveDirectory(ResidueIdentitySource.InstallLocation, innoLocation);
        var productName = ResidueNameMatcher.TrimProductName(program.Name);
        var productNames = new[] { program.Name.Trim(), productName }.Where(SafeProductSegment)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var localPrograms = Normalize(rules.AppDataLocal) is { } localRoot ? Path.Combine(localRoot, "Programs") : string.Empty;
        var localLow = Normalize(rules.UserProfile) is { } profileRoot ? Path.Combine(profileRoot, "AppData", "LocalLow") : string.Empty;
        var knownRoots = new[] { rules.AppDataLocal, rules.AppDataRoaming, localPrograms, localLow, rules.ProgramData, rules.ProgramFiles, rules.ProgramFilesX86 };
        var safePublishers = new[] { program.Publisher.Trim(), ResidueNameMatcher.TrimPublisherName(program.Publisher) }
            .Where(SafeProductSegment)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var name in productNames)
        {
            foreach (var root in knownRoots)
                if (Normalize(root) is { } knownRoot)
                {
                    ObserveDirectory(ResidueIdentitySource.KnownDirectory, Path.Combine(knownRoot, name));
                    foreach (var safePublisher in safePublishers)
                        if (!SamePath(safePublisher, name))
                            ObserveDirectory(ResidueIdentitySource.KnownDirectory, Path.Combine(knownRoot, safePublisher, name));
                }
        }
        if (program.DisplayIconRegistration.Length <= 4096 && RegisteredProgramIcon.TryParse(program.DisplayIconRegistration, out var icon, out _))
            ObserveExecutable(ResidueIdentitySource.DisplayIcon, icon, installer: false);
        ObserveCommand(ResidueIdentitySource.UninstallCommand, program.UninstallString);
        ObserveCommand(ResidueIdentitySource.QuietUninstallCommand, program.QuietUninstallString);

        foreach (var directory in directories.ToArray())
        {
            Probe(ResidueIdentitySource.ExecutableMetadata, () =>
            {
                if (rules.DescribeFileSystemProtection(directory, false, allowMachineCleanup: true) is not null ||
                    !ProbePath(directory, reportUnsafe: true) || ReadAttributes(directory) is not { } attributes ||
                    !attributes.HasFlag(FileAttributes.Directory) || attributes.HasFlag(FileAttributes.ReparsePoint))
                    return;

                using var pins = new WindowsStartupFileMove.DirectoryPins();
                pins.Pin(directory, forCleanup: true);
                var count = 0;
                foreach (var path in Directory.EnumerateFiles(directory, "*.exe", SearchOption.TopDirectoryOnly))
                {
                    token.ThrowIfCancellationRequested();
                    if (++count > 24) { LimitSource(ResidueIdentitySource.ExecutableMetadata); break; }
                    ObserveExecutable(ResidueIdentitySource.ExecutableMetadata, path, installer: false, requireProduct: true);
                }
                foreach (var appDir in InstallerMetadataEnricher.EnumerateSquirrelAppDirectories(directory))
                {
                    token.ThrowIfCancellationRequested();
                    if (!ProbePath(appDir, reportUnsafe: true)) continue;
                    foreach (var path in Directory.EnumerateFiles(appDir, "*.exe", SearchOption.TopDirectoryOnly))
                    {
                        token.ThrowIfCancellationRequested();
                        if (++count > 32) { LimitSource(ResidueIdentitySource.ExecutableMetadata); break; }
                        ObserveExecutable(ResidueIdentitySource.ExecutableMetadata, path, installer: false, requireProduct: true);
                    }
                }
            });
        }

        var configurationProbes = 0;
        // Progressive fallback: probe Configuration keys and App Paths even when DisplayIcon/InstallLocation were absent.
        foreach (var (hive, view) in IdentityViews())
        {
            foreach (var name in productNames)
            {
                ObserveRegistry(ResidueIdentitySource.Configuration, hive, view, $@"SOFTWARE\{name}", null);
                foreach (var publisher in safePublishers)
                    if (!SamePath(publisher, name))
                        ObserveRegistry(ResidueIdentitySource.Configuration, hive, view, $@"SOFTWARE\{publisher}\{name}", null);
            }
        }

        var candidateImageNames = applications.Select(Path.GetFileName).OfType<string>()
            .Concat(productNames.SelectMany(name => new[] { name + ".exe", name.Replace(" ", "") + ".exe" }))
            .Where(name => name.Length is > 4 and <= 128 && !StartupPaths.Indirect.Contains(name))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(16).ToArray();
        if (applications.Count > 12)
        {
            LimitSource(ResidueIdentitySource.AppPaths);
            LimitSource(ResidueIdentitySource.Classes);
        }
        foreach (var (hive, view) in IdentityViews())
        {
            foreach (var name in candidateImageNames)
                ObserveAppPathFallback(hive, view, $@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{name}");
        }

        if (applications.Count == 0 && shortcutRoots is { Count: > 0 })
        {
            foreach (var root in shortcutRoots.Where(r => !r.IsStartup))
                Probe(ResidueIdentitySource.Shortcuts, () => ProbeShortcutsWithoutKnownExecutable(root));
        }

        var distinctNames = applications.Select(Path.GetFileName).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToArray();
        if (applications.Count > 8 && shortcutRoots is { Count: > 0 }) LimitSource(ResidueIdentitySource.Shortcuts);
        foreach (var (hive, view) in IdentityViews())
        {
            foreach (var name in productNames)
            {
                if (applications.Count > 0)
                    ObserveRegistry(ResidueIdentitySource.Classes, hive, view, $@"SOFTWARE\Classes\{name}\shell\open\command", "");
            }

            foreach (var name in distinctNames)
            {
                ObserveRegistry(ResidueIdentitySource.AppPaths, hive, view,
                    $@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{name}", "");
                ObserveRegistry(ResidueIdentitySource.Classes, hive, view, $@"SOFTWARE\Classes\Applications\{name}\shell\open\command", "");
            }
        }

        if (applications.Count > 0)
        {
            foreach (var (hive, view, path) in StartupRegistryLocations())
                ObserveRegistry(ResidueIdentitySource.Startup, hive, view, path, valueName: null, requireCommand: true);

            foreach (var source in startupSources ?? [])
            {
                Probe(ResidueIdentitySource.Tasks, () =>
                {
                    var entries = new List<StartupEntry>();
                    var warnings = new List<string>();
                    source.Read(entries, warnings, token);
                    if (warnings.Count > 0) limitations.Add(new(ResidueIdentitySource.Tasks, ResidueIdentityIssue.Unavailable));
                    foreach (var entry in entries.Where(entry => entry.Source == StartupSource.ScheduledTask))
                    {
                        token.ThrowIfCancellationRequested();
                        if (entry.FilePath is { } executable && applications.Contains(executable) && SafeLabel(entry.Location, 1024) is { } task)
                            Add(new(ResidueIdentitySource.Tasks, ResidueIdentityKind.Task, task) { Target = executable });
                    }
                });
            }

            Probe(ResidueIdentitySource.Services, ReadServices);
            foreach (var root in shortcutRoots ?? [])
            {
                foreach (var executable in applications.Take(8))
                {
                    Probe(ResidueIdentitySource.Shortcuts, () =>
                    {
                        var matches = new List<ResidueItem>();
                        ScanShortcuts(program, executable, root, matches, null, token, () => { });
                        foreach (var match in matches)
                            Add(new(ResidueIdentitySource.Shortcuts, ResidueIdentityKind.Shortcut, match.Location) { Target = executable });
                    });
                }
            }
        }
        return Snapshot();

        ResidueIdentitySnapshot Snapshot() => new(ResidueIdentitySnapshot.CurrentVersion, Guid.NewGuid(),
            DateTimeOffset.UtcNow, WindowsSessionCapabilities.CurrentUserSid(),
            SafeLabel(program.Name) ?? string.Empty, SafeLabel(program.Publisher), SafeLabel(program.DisplayVersion),
            MachineUninstallPolicy.IsMachine(program), program.MsiProductCode, program.MsiContext,
            observations.Distinct().ToArray(), limitations.OrderBy(entry => entry.Source).ThenBy(entry => entry.Issue).ToArray());

        void Add(ResidueIdentityObservation observation)
        {
            if (observations.Count < ResidueIdentitySnapshot.MaxObservations)
                observations.Add(observation);
            else
                LimitSource(observation.Source);
        }

        void LimitSource(ResidueIdentitySource source) => limitations.Add(new(source, ResidueIdentityIssue.Limit));

        void Probe(ResidueIdentitySource source, Action read)
        {
            token.ThrowIfCancellationRequested();
            try { read(); }
            catch (Exception ex) when (IsReadError(ex) || StartupErrors.Expected(ex))
            {
                TraceFailure(ex);
                var issue = ex is UnauthorizedAccessException or System.Security.SecurityException or System.ComponentModel.Win32Exception { NativeErrorCode: 5 }
                    ? ResidueIdentityIssue.AccessDenied
                    : LimitationFor(ex) == Limit ? ResidueIdentityIssue.Limit : ResidueIdentityIssue.Unavailable;
                limitations.Add(new(source, issue));
            }
        }

        void ObserveDirectory(ResidueIdentitySource source, string path) => Probe(source, () =>
        {
            if (rules.DescribeFileSystemProtection(path, false, allowMachineCleanup: true) is not null ||
                !ProbePath(path, reportUnsafe: true) || ReadAttributes(path) is not { } attributes ||
                !attributes.HasFlag(FileAttributes.Directory)) return;
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                limitations.Add(new(source, ResidueIdentityIssue.Indirect));
                return;
            }
            using var pins = new WindowsStartupFileMove.DirectoryPins();
            pins.Pin(path, forCleanup: true);
            using var handle = ResidueFileGuard.OpenCleanupFile(path, deleting: false);
            var identity = ResidueFileGuard.ReadCleanupDirectoryIdentity(handle, path);
            Add(new(source, ResidueIdentityKind.Directory, path) { DirectoryIdentity = identity });
            if (identity is not null) directories.Add(path);
        });

        void ObserveCommand(ResidueIdentitySource source, string command)
        {
            if (command.Length > 4096) { LimitSource(source); return; }
            if (UninstallCommandSplitter.TrySeparate(command, out var split) && Normalize(split.FileName) is { } image)
                ObserveExecutable(source, image, installer: true);
        }

        void ObserveExecutable(ResidueIdentitySource source, string path, bool installer, bool requireProduct = false) => Probe(source, () =>
        {
            if (Normalize(path) is not { } normalized || !Path.GetExtension(normalized).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return;
            var image = Path.GetFileName(normalized);
            var indirect = StartupPaths.Indirect.Contains(image);
            // A scoped Update.exe is useful as an installer location, never as the app executable.
            if (indirect && (!installer || !image.Equals("Update.exe", StringComparison.OrdinalIgnoreCase))) return;
            if (!binaries.TryGetValue(normalized, out var observed))
            {
                if (rules.DescribeFileSystemProtection(normalized, false, allowMachineCleanup: true) is not null ||
                    !ProbePath(normalized, reportUnsafe: true) || ReadAttributes(normalized) is not { } attributes) return;
                if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                {
                    limitations.Add(new(source, ResidueIdentityIssue.Indirect));
                    return;
                }
                using var pins = new WindowsStartupFileMove.DirectoryPins();
                pins.Pin(Path.GetDirectoryName(normalized)!, forCleanup: true);
                using var handle = WindowsStartupFileMove.OpenVerifiedFileForRead(normalized);
                var identity = ResidueFileGuard.ReadCleanupIdentity(handle.SafeFileHandle, normalized);
                if (identity is null) return;
                var version = FileVersionInfo.GetVersionInfo(normalized);
                var metadata = new ResidueExecutableMetadata(SafeLabel(version.ProductName), SafeLabel(version.CompanyName),
                    SafeLabel(version.OriginalFilename), SafeLabel(version.InternalName), SafeLabel(version.FileVersion));
                binaries.Add(normalized, observed = (identity, metadata));
            }

            var matchesProduct = !string.IsNullOrWhiteSpace(program.Name) &&
                (ResidueNameMatcher.IsExactProductName(program.Name, Path.GetFileNameWithoutExtension(normalized)) ||
                 observed.Metadata?.Product is { } product && ResidueNameMatcher.IsExactProductName(program.Name, product));
            if (requireProduct && !matchesProduct) return;
            Add(new(source, installer ? ResidueIdentityKind.Installer : ResidueIdentityKind.Executable, normalized)
                { FileIdentity = observed.Identity, Executable = observed.Metadata });
            if (!installer && matchesProduct) applications.Add(normalized);
            if (!requireProduct && Path.GetDirectoryName(normalized) is { } parent &&
                !InstallerMetadataEnricher.IsSharedBootstrapperCache(parent) &&
                rules.DescribeFileSystemProtection(parent, false, allowMachineCleanup: true) is null)
                ObserveDirectory(source, parent);
        });

        void ObserveAppPathFallback(ResidueRegistryHive hive, bool view, string path) => Probe(ResidueIdentitySource.AppPaths, () =>
        {
            var contents = registry.ReadSmallLeaf(hive, path, view, maxValues: 16);
            if (contents is null || contents.IsSymbolicLink) return;
            foreach (var value in contents.Values)
            {
                if (value.Name.Length != 0 || ReadCommand(value) is not { } raw) continue;
                var candidate = ResidueRegistryIdentity.CommandPath(raw, value.Kind == RegistryValueKind.ExpandString);
                if (candidate is null || InstallerMetadataEnricher.IsSharedBootstrapperCache(candidate)) continue;
                ObserveExecutable(ResidueIdentitySource.AppPaths, candidate, installer: false, requireProduct: true);
            }
        });

        void ProbeShortcutsWithoutKnownExecutable(PostUninstallShortcutRoot root)
        {
            if (Normalize(root.Path) is not { } normalizedRoot) return;
            var dirs = new List<string> { normalizedRoot };
            foreach (var name in productNames)
                if (Normalize(Path.Combine(normalizedRoot, name)) is { } sub) dirs.Add(sub);
            if (SafeProductSegment(program.InnoIconGroup) && Normalize(Path.Combine(normalizedRoot, program.InnoIconGroup)) is { } innoSub)
                dirs.Add(innoSub);
            foreach (var directory in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                token.ThrowIfCancellationRequested();
                if (!ProbePath(directory, reportUnsafe: true) || ReadAttributes(directory) is null) continue;
                var inspected = 0;
                foreach (var link in Directory.EnumerateFiles(directory, "*.lnk", SearchOption.TopDirectoryOnly))
                {
                    token.ThrowIfCancellationRequested();
                    if (++inspected > ShortcutLimit) { LimitSource(ResidueIdentitySource.Shortcuts); break; }
                    if (!productNames.Any(name => ResidueNameMatcher.IsExactProductName(name, Path.GetFileNameWithoutExtension(link)))) continue;
                    if (!UninstallPlanner.IsPlainLocalPath(link, directory: false) || !ResidueFileGuard.PathIsCanonical(link)) continue;
                    if (new FileInfo(link).Length > 1024 * 1024) continue;
                    var metadata = WindowsStartupShortcutReader.TryReadRaw(link, checkTargetAvailability: false);
                    if (Normalize(metadata.Target.Path) is not { } targetExe ||
                        InstallerMetadataEnricher.IsSharedBootstrapperCache(targetExe)) continue;
                    ObserveExecutable(ResidueIdentitySource.Shortcuts, targetExe, installer: false, requireProduct: true);
                    if (applications.Contains(targetExe))
                        Add(new(ResidueIdentitySource.Shortcuts, ResidueIdentityKind.Shortcut, link) { Target = targetExe });
                }
            }
        }

        void ObserveRegistry(ResidueIdentitySource source, ResidueRegistryHive hive, bool view, string path,
            string? valueName, bool requireCommand = false, int configurationDepth = 0) => Probe(source, () =>
        {
            if (source == ResidueIdentitySource.Configuration && ++configurationProbes > 128)
            {
                LimitSource(source);
                return;
            }
            var contents = source == ResidueIdentitySource.Configuration
                ? registry.ReadSmallConfiguration(hive, path, view, maxValues: 32)
                : registry.ReadSmallLeaf(hive, path, view, maxValues: requireCommand ? StartupValueLimit : 32);
            if (contents is null) return;
            if (contents.IsSymbolicLink) { limitations.Add(new(source, ResidueIdentityIssue.Indirect)); return; }
            var fullPath = (hive == ResidueRegistryHive.CurrentUser ? "HKEY_CURRENT_USER" : "HKEY_LOCAL_MACHINE") + "\\" + path;
            if (source == ResidueIdentitySource.Configuration)
            {
                Add(new(source, ResidueIdentityKind.RegistryKey, fullPath)
                {
                    Is64BitView = view,
                    RegistryLastWrite = contents.LastWrite,
                    RegistryConfigurationFingerprint = contents.Values.All(value => ResidueRegistryInvestigator.SafeConfigurationName(value.Name))
                        ? WindowsRegistryInvestigationReader.ConfigurationFingerprint(contents.Values) : null,
                });
                foreach (var child in contents.SubKeyNames)
                {
                    if (!RegistryResidueTree.SafeSegment(child)) continue;
                    if (configurationDepth == RegistryResidueTree.MaxDepth)
                    {
                        LimitSource(source);
                        break;
                    }
                    ObserveRegistry(source, hive, view, $@"{path}\{child}", null, configurationDepth: configurationDepth + 1);
                }
                foreach (var value in contents.Values)
                {
                    if (!InstallationValueNames.Contains(value.Name) &&
                        !value.Name.Equals("Path", StringComparison.OrdinalIgnoreCase) &&
                        !value.Name.Equals("Executable", StringComparison.OrdinalIgnoreCase) &&
                        !value.Name.Equals("ExePath", StringComparison.OrdinalIgnoreCase) &&
                        !value.Name.Equals("AppPath", StringComparison.OrdinalIgnoreCase)) continue;
                    if (ReadCommand(value) is not { } raw) continue;
                    var candidate = ResidueRegistryIdentity.CommandPath(raw, value.Kind == RegistryValueKind.ExpandString);
                    if (candidate is null || InstallerMetadataEnricher.IsSharedBootstrapperCache(candidate)) continue;
                    if (Path.GetExtension(candidate).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                        ObserveExecutable(ResidueIdentitySource.Configuration, candidate, installer: false, requireProduct: true);
                    else
                        ObserveDirectory(ResidueIdentitySource.Configuration, candidate);
                }
                return;
            }
            foreach (var value in contents.Values)
            {
                if (valueName is not null && !valueName.Equals(value.Name, StringComparison.OrdinalIgnoreCase)) continue;
                if (value.Name.Length > 256 || value.Name.Any(char.IsControl) || ReadCommand(value) is not { } command) continue;
                var image = applications.FirstOrDefault(executable => MatchesStartupCommand(command, value.Kind, executable));
                if (image is not null)
                    Add(new(source, ResidueIdentityKind.RegistryValue, fullPath)
                        { Is64BitView = view, ValueName = value.Name, Target = image, RegistryLastWrite = contents.LastWrite });
            }
        });

        void ReadServices()
        {
            const ResidueRegistryHive machine = ResidueRegistryHive.LocalMachine;
            if (registry.GetRawValue(machine, @"SYSTEM\Select", "Current", true) is not int controlSet || controlSet is < 1 or > 999) return;
            var parent = $@"SYSTEM\ControlSet{controlSet:000}\Services";
            var names = registry.GetSubKeyNames(machine, parent, true);
            if (names.Count > 2048) LimitSource(ResidueIdentitySource.Services);
            foreach (var name in names.Take(2048))
            {
                token.ThrowIfCancellationRequested();
                if (name.Length is < 1 or > 256 || name.Any(c => char.IsControl(c) || c is '\\' or '/')) continue;
                var path = $@"{parent}\{name}";
                var value = registry.GetStringValue(machine, path, "ImagePath", true);
                if (value is null || value.Length > 4096 || !UninstallCommandSplitter.TrySeparate(value, out var command) ||
                    Normalize(command.FileName) is not { } image || !applications.Contains(image)) continue;
                Add(new(ResidueIdentitySource.Services, ResidueIdentityKind.Service, $@"HKEY_LOCAL_MACHINE\{path}")
                    { Target = image, ValueName = "ImagePath", Is64BitView = true });
            }
        }
    }

    private static IEnumerable<(ResidueRegistryHive Hive, bool View)> IdentityViews()
    {
        yield return (ResidueRegistryHive.CurrentUser, true);
        yield return (ResidueRegistryHive.LocalMachine, true);
        if (Environment.Is64BitOperatingSystem) yield return (ResidueRegistryHive.LocalMachine, false);
    }

    private static bool SafeProductSegment(string name) => name.Length is >= 1 and <= 100 &&
        name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '.' or '-' or '_') && name.Any(char.IsLetterOrDigit);

    private static string? SafeLabel(string? value, int limit = 256) =>
        value is { Length: > 0 } && value.Length <= limit && !value.Any(char.IsControl) ? value.Trim() : null;
}
