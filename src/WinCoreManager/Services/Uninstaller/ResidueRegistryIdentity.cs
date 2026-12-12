using System.IO;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal enum RegistryAssociationBasis
{
    Executable, Library, Directory, Installer, ProductCode, Package, Registration, Name, Alias,
    PublisherProduct, Historical, CrossReference, Shared, OtherProduct, Restricted, OrphanArp,
}

internal sealed class ResidueRegistryIdentity
{
    internal static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;
    private readonly Dictionary<string, RegistryAssociationBasis> _paths = new(Comparer);
    private readonly HashSet<string> _otherPaths = new(Comparer);
    private readonly HashSet<string> _otherNames = new(Comparer);
    private readonly HashSet<string> _packages = new(Comparer);
    private readonly HashSet<string> _names = new(Comparer);
    private readonly HashSet<string> _publishers = new(Comparer);
    internal readonly HashSet<string> ProductIds = new(Comparer);
    internal readonly HashSet<string> PackageIds = new(Comparer);
    internal IReadOnlyList<ResidueIdentityObservation> History { get; }
    internal Guid? SnapshotId { get; }
    internal IEnumerable<string> Names => _names.Where(name => !_otherNames.Contains(name));
    internal IEnumerable<string> Publishers => _publishers;
    internal string Product { get; }
    internal string? Arp { get; }
    internal bool Machine { get; }
    internal uint MsiContext { get; }

    internal ResidueRegistryIdentity(PostUninstallTarget target, IReadOnlyList<InstalledProgram> competitors,
        ResidueFileInvestigation? files, string? sid, DateTimeOffset now)
    {
        var program = target.Program;
        var snapshot = target.IdentitySnapshot;
        if (snapshot is null || sid is null || !Comparer.Equals(sid, snapshot.OwnerSid) ||
            snapshot.Version != ResidueIdentitySnapshot.CurrentVersion || snapshot.CapturedAt > now ||
            snapshot.CapturedAt < now - ResidueIdentitySnapshotStore.Retention) snapshot = null;
        SnapshotId = snapshot?.Id;
        History = snapshot?.Observations ?? [];
        Product = ResidueNameMatcher.TrimProductName(snapshot?.Name ?? program.Name);
        Arp = RegistryPath(History.FirstOrDefault(item => item.Source == ResidueIdentitySource.Arp)?.Location ?? program.RegistryPath);
        Machine = snapshot?.Machine ?? MachineUninstallPolicy.IsMachine(program);
        MsiContext = snapshot?.MsiContext ?? program.MsiContext;
        AddLabel(_names, Product);
        AddLabel(_publishers, snapshot?.Publisher ?? program.Publisher);
        AddProduct(snapshot?.ProductCode ?? program.MsiProductCode);
        AddPackage(program.OptionalPackageFullName);
        AddPackage(program.OptionalPackageFamily);
        AddLabel(_packages, program.WinGetPackageIdentifier);

        foreach (var other in competitors.Where(other => !ReferenceEquals(other, program)))
        {
            AddLabel(_otherNames, ResidueNameMatcher.TrimProductName(other.Name));
            if (Normalize(other.InstallLocation) is { } directory) _otherPaths.Add(directory);
            if (RegisteredProgramIcon.TryParse(other.DisplayIconRegistration, out var icon, out _) &&
                Normalize(icon) is { } path) _otherPaths.Add(path);
        }

        AddDirectory(target.Location ?? (program.InstallLocation.Length > 0 ? program.InstallLocation : program.InnoAppPath));
        AddBinary(target.Executable);
        AddBinary(target.ReferenceExecutable);
        // DisplayIcon alone can designate a launcher. Require a path within the attributed installation.
        if (RegisteredProgramIcon.TryParse(program.DisplayIconRegistration, out var image, out _) &&
            Normalize(image) is { } iconPath && DirectoryMatch(iconPath)) AddBinary(iconPath);
        AddInstaller(CommandPath(program.UninstallString, expand: false));
        AddInstaller(CommandPath(program.QuietUninstallString, expand: false));

        foreach (var observation in History)
        {
            switch (observation.Kind)
            {
                case ResidueIdentityKind.Directory when observation.DirectoryIdentity is not null:
                    AddDirectory(observation.Location);
                    break;
                case ResidueIdentityKind.Executable when observation.FileIdentity is not null:
                    AddBinary(observation.Location);
                    if (observation.Executable is { } metadata && MetadataMatches(metadata))
                    {
                        AddLabel(_publishers, metadata.Company);
                        AddLabel(_names, metadata.Product);
                        AddLabel(_names, Path.GetFileNameWithoutExtension(metadata.OriginalFileName));
                        AddLabel(_names, Path.GetFileNameWithoutExtension(metadata.InternalName));
                    }
                    break;
                case ResidueIdentityKind.Installer:
                    AddInstaller(observation.Location);
                    break;
                case ResidueIdentityKind.Package when observation.Source == ResidueIdentitySource.Msix:
                    AddPackage(observation.Location);
                    AddPackage(observation.Target);
                    break;
                case ResidueIdentityKind.Package when observation.Source == ResidueIdentitySource.WinGetRegistration:
                    AddLabel(_packages, observation.Location);
                    break;
            }
        }

        foreach (var item in files?.Candidates ?? [])
        {
            const ResidueInspectionFlags disqualifying = ResidueInspectionFlags.OtherProduct | ResidueInspectionFlags.Shared |
                ResidueInspectionFlags.Changed | ResidueInspectionFlags.Indirect | ResidueInspectionFlags.RestrictedPath;
            if ((item.Flags & disqualifying) != 0) continue;
            if (item.FileIdentity is not null && item.Executable is { } metadata && MetadataMatches(metadata))
            {
                AddBinary(item.Path);
                AddLabel(_names, Path.GetFileNameWithoutExtension(metadata.InternalName));
                AddLabel(_names, Path.GetFileNameWithoutExtension(metadata.OriginalFileName));
                AddLabel(_publishers, metadata.Company);
            }
            if (item.DirectoryIdentity is not null && item.Associations.Any(e => e.Basis is
                ResidueDiscoveryBasis.ContainingDirectory or ResidueDiscoveryBasis.RegisteredDirectory or ResidueDiscoveryBasis.Package))
            {
                AddDirectory(item.Path);
                AddLabel(_names, Path.GetFileName(item.Path));
            }
            if (Normalize(item.ShortcutTarget) is { } destination && DirectoryMatch(destination))
                AddBinary(destination);
        }
    }

    internal IEnumerable<string> Images => _paths.Where(entry => entry.Value == RegistryAssociationBasis.Executable)
        .Select(entry => Path.GetFileName(entry.Key)).Distinct(Comparer);

    internal bool IsOtherName(string? value) => value is not null && _otherNames.Contains(value);
    internal RegistryAssociationBasis? Name(string value) => IsOtherName(value) ? null :
        Comparer.Equals(value, Product) && _names.Contains(value) ? RegistryAssociationBasis.Name :
        _names.Contains(value) ? RegistryAssociationBasis.Alias : null;

    internal RegistryAssociationBasis? Match(string raw, bool expand, bool command, bool externalOnly = false)
    {
        if (!externalOnly)
        {
            if (ProductIds.Contains(raw) || Guid.TryParseExact(raw, "D", out var guid) && ProductIds.Contains(guid.ToString("B")))
                return RegistryAssociationBasis.ProductCode;
            if (_packages.Contains(raw)) return RegistryAssociationBasis.Package;
        }
        var path = command ? CommandPath(raw, expand) : Normalize(expand ? Expand(raw) : raw);
        if (path is null) return null;
        for (string? prefix = path; prefix is not null; prefix = Path.GetDirectoryName(prefix))
            if (_otherPaths.Contains(prefix)) return RegistryAssociationBasis.OtherProduct;
        if (_paths.TryGetValue(path, out var match)) return match;
        return DirectoryMatch(path) ? RegistryAssociationBasis.Directory : null;
    }

    private bool MetadataMatches(ResidueExecutableMetadata metadata) =>
        metadata.Product is { Length: > 0 } product && _names.Contains(ResidueNameMatcher.TrimProductName(product)) &&
        !_otherNames.Contains(ResidueNameMatcher.TrimProductName(product)) &&
        (_publishers.Count == 0 || metadata.Company is { } company && _publishers.Contains(company.Trim()));

    private void AddProduct(Guid code)
    {
        if (code == Guid.Empty) return;
        ProductIds.Add(code.ToString("B"));
        ProductIds.Add(MsiGuidPacker.ToPackedString(code));
    }

    private void AddPackage(string? identity)
    {
        if (!SafeName(identity) || !identity!.Contains('_') ||
            !identity.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-')) return;
        PackageIds.Add(identity);
        _packages.Add(identity);
    }

    private void AddDirectory(string? value)
    {
        if (Normalize(value) is { Length: > 3 } directory &&
            !StartupPaths.Indirect.Contains(Path.GetFileName(directory)) &&
            !new[] { "Windows", "System32", "Program Files", "Program Files (x86)", "Common Files", "ProgramData",
                "Users", "AppData", "Local", "Roaming", "Temp", "Packages", "Programs" }.Contains(Path.GetFileName(directory), Comparer))
            _paths.TryAdd(directory, RegistryAssociationBasis.Directory);
    }

    private bool DirectoryMatch(string value) =>
        _paths.Any(entry => entry.Value == RegistryAssociationBasis.Directory && Under(value, entry.Key));

    private void AddBinary(string? value)
    {
        if (Normalize(value) is not { } path || StartupPaths.Indirect.Contains(Path.GetFileName(path))) return;
        var extension = Path.GetExtension(path);
        if (Comparer.Equals(extension, ".exe")) _paths[path] = RegistryAssociationBasis.Executable;
        else if (Comparer.Equals(extension, ".dll") || Comparer.Equals(extension, ".ocx"))
            _paths[path] = RegistryAssociationBasis.Library;
    }

    private void AddInstaller(string? value)
    {
        if (Normalize(value) is not { } path || StartupPaths.Indirect.Contains(Path.GetFileName(path)) ||
            InstallerMetadataEnricher.IsSharedBootstrapperCache(path) ||
            Path.GetDirectoryName(path) is not { } directory) return;
        _paths.TryAdd(path, RegistryAssociationBasis.Installer);
        var image = Path.GetFileNameWithoutExtension(path);
        if (image.StartsWith("Uninstall ", StringComparison.OrdinalIgnoreCase) &&
            Comparer.Equals(image[10..], Product) && Comparer.Equals(Path.GetFileName(directory), Product) ||
            (InstallerMetadataEnricher.IsInnoUninstallerFileName(image) || Comparer.Equals(image, "uninstall") ||
             Comparer.Equals(image, "uninst") || Comparer.Equals(image, "Update")) &&
            Comparer.Equals(Path.GetFileName(directory), Product))
            AddDirectory(directory);
    }

    private static bool Under(string path, string root) =>
        Comparer.Equals(path, root) || path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);

    internal static string? CommandPath(string text, bool expand)
    {
        text = text.Trim();
        if (text.Length == 0) return null;
        var first = text[0] == '@' ? text[1..] : text;
        if (first.Length == 0) return null;
        if (first[0] == '"')
        {
            var end = first.IndexOf('"', 1);
            if (end <= 1 || end + 1 < first.Length && !char.IsWhiteSpace(first[end + 1]) && first[end + 1] != ',') return null;
            first = first[1..end];
        }
        else
        {
            // Accept a whole path, or an unambiguous unquoted image token (including icon indices).
            var end = first.IndexOfAny([' ', '\t', ',']);
            if (end >= 0 && (first[end] == ',' || Path.HasExtension(first[..end]))) first = first[..end];
        }
        return Normalize(expand ? Expand(first) : first);
    }

    private static string Expand(string text) => Environment.ExpandEnvironmentVariables(text);

    private static string? Normalize(string? path) =>
        path is { Length: >= 3 and <= 1024 } && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/' &&
        !path.Any(char.IsControl) && path.IndexOfAny(['"', '<', '>', '|', '*', '?', '%'], 3) < 0 && path.IndexOf(':', 2) < 0 &&
        !path.Split('\\', '/').Any(part => part is "." or "..") ? ResidueDetectionEngine.NormalizeProgramPath(path) : null;

    internal static bool SafeName(string? value) => value is { Length: > 0 and <= 200 } &&
        !value.Any(char.IsControl) && value.IndexOfAny(['\\', '/']) < 0 && value is not ("." or "..");

    private static void AddLabel(HashSet<string> labels, string? value)
    {
        if (SafeName(value)) labels.Add(value!.Trim());
    }

    internal static string? RegistryPath(string? value)
    {
        if (value is null) return null;
        if (value.StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase)) return "HKEY_CURRENT_USER" + value[4..];
        if (value.StartsWith(@"HKLM\", StringComparison.OrdinalIgnoreCase)) return "HKEY_LOCAL_MACHINE" + value[4..];
        return value.StartsWith(@"HKEY_CURRENT_USER\", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith(@"HKEY_LOCAL_MACHINE\", StringComparison.OrdinalIgnoreCase) ? value : null;
    }
}
