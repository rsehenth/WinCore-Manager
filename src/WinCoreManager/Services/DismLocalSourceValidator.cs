using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Services;

public enum DismLocalSourceKind
{
    Invalid = 0,
    Wim = 1,
    Esd = 2,
    WinSxS = 3,
}

public enum DismSourceCompatibility
{
    Incompatible = 0,
    Unproven = 1,
    Confirmed = 2,
}

public sealed record WindowsInstallationTarget(
    string Architecture,
    int Major,
    int Minor,
    int Build,
    int Ubr,
    string EditionId,
    string ProductName)
{
    public string VersionText => Build > 0
        ? (Ubr > 0 ? $"{Major}.{Minor}.{Build}.{Ubr}" : $"{Major}.{Minor}.{Build}")
        : Environment.OSVersion.Version.ToString();

    public string SummaryLabel
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(ProductName)) parts.Add(ProductName.Trim());
            else if (!string.IsNullOrWhiteSpace(EditionId)) parts.Add($"Windows ({EditionId.Trim()})");
            else parts.Add("Windows");
            if (Build > 0) parts.Add($"Build {VersionText}");
            if (!string.IsNullOrWhiteSpace(Architecture)) parts.Add(Architecture);
            return string.Join(" · ", parts);
        }
    }

    public static WindowsInstallationTarget ReadCurrent()
    {
        var arch = RuntimeInformation.OSArchitecture switch
        {
            System.Runtime.InteropServices.Architecture.X64 => "x64",
            System.Runtime.InteropServices.Architecture.X86 => "x86",
            System.Runtime.InteropServices.Architecture.Arm64 => "ARM64",
            _ => RuntimeInformation.OSArchitecture.ToString(),
        };

        var major = Environment.OSVersion.Version.Major;
        var minor = Environment.OSVersion.Version.Minor;
        var build = Environment.OSVersion.Version.Build;
        var ubr = 0;
        var edition = string.Empty;
        var productName = string.Empty;

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (key is not null)
            {
                if (key.GetValue("CurrentMajorVersionNumber") is int regMajor && regMajor > 0) major = regMajor;
                if (key.GetValue("CurrentMinorVersionNumber") is int regMinor && regMinor >= 0) minor = regMinor;
                if (key.GetValue("CurrentBuildNumber") is string regBuildStr &&
                    int.TryParse(regBuildStr, NumberStyles.None, CultureInfo.InvariantCulture, out var regBuild) && regBuild > 0)
                    build = regBuild;
                if (key.GetValue("UBR") is int regUbr && regUbr >= 0) ubr = regUbr;
                if (key.GetValue("EditionID") is string regEdition) edition = regEdition.Trim();
                if (key.GetValue("ProductName") is string regProduct) productName = regProduct.Trim();
                // Windows 11 still reports "Windows 10 ..." in ProductName on many builds; avoid misleading version label.
                if (build >= 22000 && productName.Contains("Windows 10", StringComparison.OrdinalIgnoreCase))
                    productName = productName.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Read-only metadata lookup; fall back to runtime OS version when unavailable.
        }

        return new WindowsInstallationTarget(arch, major, minor, build, ubr, edition, productName);
    }
}

public sealed record DismWimImageInfo(
    int Index,
    string Name,
    string EditionId,
    string Architecture,
    int Major,
    int Minor,
    int Build,
    int SpBuild,
    string Language)
{
    public string VersionText => Build > 0
        ? (SpBuild > 0 ? $"{Major}.{Minor}.{Build}.{SpBuild}" : $"{Major}.{Minor}.{Build}")
        : string.Empty;

    public string DisplayLabel
    {
        get
        {
            var title = string.IsNullOrWhiteSpace(Name) ? $"Index {Index}" : Name;
            var meta = new List<string>();
            if (!string.IsNullOrWhiteSpace(Architecture)) meta.Add(Architecture);
            if (!string.IsNullOrWhiteSpace(VersionText)) meta.Add(VersionText);
            if (!string.IsNullOrWhiteSpace(Language)) meta.Add(Language);
            return meta.Count == 0 ? $"{Index}: {title}" : $"{Index}: {title} ({string.Join(" · ", meta)})";
        }
    }

    public override string ToString() => DisplayLabel;
}

public sealed record DismLocalSourceSelection(
    DismLocalSourceKind Kind,
    string CanonicalPath,
    int? ImageIndex,
    bool LimitAccess);

public sealed record DismLocalSourceInspection(
    bool IsValid,
    DismLocalSourceKind Kind,
    string CanonicalPath,
    IReadOnlyList<DismWimImageInfo> Images,
    int? SelectedIndex,
    DismSourceCompatibility Compatibility,
    string StatusCode,
    bool NewerOsUpdatesCaveat = false,
    bool LanguageDiffersCaveat = false)
{
    public DismLocalSourceSelection? ToSelection(bool limitAccess) => IsValid && Kind != DismLocalSourceKind.Invalid
        ? new DismLocalSourceSelection(Kind, CanonicalPath, Kind is DismLocalSourceKind.Wim or DismLocalSourceKind.Esd ? (SelectedIndex ?? 1) : null, limitAccess)
        : null;
}

/// <summary>
/// Validates local repair sources for DISM /RestoreHealth (install.wim, install.esd or WinSxS directory),
/// inspects WIM/ESD embedded XML headers in read-only mode to compare against the running Windows installation,
/// and strictly differentiates confirmed base compatibility from unproven or incompatible sources.
/// </summary>
internal static class DismLocalSourceValidator
{
    private const int MinWimHeaderSize = 208;
    private const int MaxXmlBytes = 4 * 1024 * 1024;
    private const int MaxPathLength = 240;
    private static readonly byte[] WimMagic = "MSWIM\0\0\0"u8.ToArray();
    private static readonly char[] ForbiddenPathChars = ['"', ';', '&', '|', '<', '>', '%', '\r', '\n', '\0', '*', '?'];
    private const string BaseArgsPrefix = "/Online /Cleanup-Image /RestoreHealth ";

    internal static bool IsSafeLocalPath(string? rawPath, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPath)) return false;
        var trimmed = rawPath.Trim();
        if (trimmed.Length > MaxPathLength) return false;
        if (trimmed.IndexOfAny(ForbiddenPathChars) >= 0) return false;
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal)) return false;
        if (trimmed.Length < 3 || !char.IsAsciiLetter(trimmed[0]) || trimmed[1] != ':' || (trimmed[2] != '\\' && trimmed[2] != '/'))
            return false;
        if (!Path.IsPathFullyQualified(trimmed)) return false;

        try
        {
            var full = Path.GetFullPath(trimmed);
            if (full.Length > MaxPathLength || full.IndexOfAny(ForbiddenPathChars) >= 0) return false;
            if (full.StartsWith(@"\\", StringComparison.Ordinal) || full.IndexOf(':', 2) >= 0) return false;
            canonical = Path.TrimEndingDirectorySeparator(full);
            return canonical.Length >= 3 && char.IsAsciiLetter(canonical[0]) && canonical[1] == ':';
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    internal static bool IsRunningWindowsWinSxS(string canonicalPath, string? windowsDirectory = null)
    {
        var winDir = windowsDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrWhiteSpace(winDir)) return false;
        try
        {
            var systemWinSxS = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(winDir, "WinSxS")));
            systemWinSxS = ResidueFileGuard.ResolveLocalPath(systemWinSxS) ?? systemWinSxS;
            var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(canonicalPath));
            return string.Equals(target, systemWinSxS, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    public static DismLocalSourceInspection Inspect(
        string? rawPath,
        int? requestedIndex = null,
        WindowsInstallationTarget? target = null,
        string? currentUiLanguage = null,
        string? windowsDirectory = null)
    {
        if (!IsSafeLocalPath(rawPath, out var canonical))
        {
            return Invalid("InvalidPath");
        }

        // Resolve common Windows media layouts when the user selects a mounted ISO root, sources\, or Windows\ folder.
        var resolvedPath = ResolveKnownMediaLayout(canonical);
        if (File.Exists(resolvedPath) || Directory.Exists(resolvedPath))
        {
            // Everything from here on uses the real location: a junction must not disguise the system store or a network share.
            if (!IsSafeLocalPath(ResidueFileGuard.ResolveLocalPath(resolvedPath), out resolvedPath)) return Invalid("InvalidPath");
        }

        if (File.Exists(resolvedPath))
        {
            return InspectImageFile(resolvedPath, requestedIndex, target ?? WindowsInstallationTarget.ReadCurrent(), currentUiLanguage);
        }

        if (Directory.Exists(resolvedPath))
        {
            return InspectWinSxSDirectory(resolvedPath, windowsDirectory);
        }

        return Invalid("NotFound", resolvedPath);
    }

    internal static bool TryBuildRestoreHealthArguments(
        DismLocalSourceSelection? selection,
        out string arguments,
        string? windowsDirectory = null)
    {
        arguments = string.Empty;
        if (selection is null) return false;
        if (!IsSafeLocalPath(selection.CanonicalPath, out var canonical)) return false;
        if (!string.Equals(ResidueFileGuard.ResolveLocalPath(canonical), canonical, StringComparison.OrdinalIgnoreCase)) return false;

        string sourceSpec;
        switch (selection.Kind)
        {
            case DismLocalSourceKind.Wim:
            case DismLocalSourceKind.Esd:
            {
                var expectedExt = selection.Kind == DismLocalSourceKind.Wim ? ".wim" : ".esd";
                if (!canonical.EndsWith(expectedExt, StringComparison.OrdinalIgnoreCase)) return false;
                if (!File.Exists(canonical) || !HasValidWimMagic(canonical)) return false;
                if (selection.ImageIndex is not int index || index is < 1 or > 999) return false;
                var prefix = selection.Kind == DismLocalSourceKind.Wim ? "WIM" : "ESD";
                sourceSpec = $"{prefix}:{canonical}:{index.ToString(CultureInfo.InvariantCulture)}";
                break;
            }
            case DismLocalSourceKind.WinSxS:
            {
                if (!Directory.Exists(canonical) || IsRunningWindowsWinSxS(canonical, windowsDirectory) || !LooksLikeWinSxS(canonical))
                    return false;
                sourceSpec = canonical;
                break;
            }
            default:
                return false;
        }

        var sourceToken = sourceSpec.Contains(' ') ? $"\"/Source:{sourceSpec}\"" : $"/Source:{sourceSpec}";
        arguments = BaseArgsPrefix + sourceToken + (selection.LimitAccess ? " /LimitAccess" : string.Empty);
        return true;
    }

    /// <summary>
    /// Parses and re-validates a DISM /RestoreHealth /Source:... command line inside the elevated runner
    /// so no unvalidated or injected arguments can ever reach Dism.exe.
    /// </summary>
    internal static bool TryParseAndValidateArguments(
        string? arguments,
        out DismLocalSourceSelection? selection,
        string? windowsDirectory = null)
    {
        selection = null;
        if (string.IsNullOrWhiteSpace(arguments)) return false;
        if (!arguments.StartsWith(BaseArgsPrefix, StringComparison.Ordinal)) return false;

        var remainder = arguments[BaseArgsPrefix.Length..];
        var limitAccess = false;
        const string limitSuffix = " /LimitAccess";
        if (remainder.EndsWith(limitSuffix, StringComparison.Ordinal))
        {
            limitAccess = true;
            remainder = remainder[..^limitSuffix.Length];
        }

        string sourceToken;
        if (remainder.StartsWith("\"/Source:", StringComparison.Ordinal) && remainder.EndsWith('"'))
        {
            sourceToken = remainder[1..^1];
        }
        else if (remainder.StartsWith("/Source:", StringComparison.Ordinal) && !remainder.Contains(' '))
        {
            sourceToken = remainder;
        }
        else
        {
            return false;
        }

        var payload = sourceToken["/Source:".Length..];
        DismLocalSourceSelection candidate;
        if (payload.StartsWith("WIM:", StringComparison.Ordinal) || payload.StartsWith("ESD:", StringComparison.Ordinal))
        {
            var kind = payload.StartsWith("WIM:", StringComparison.Ordinal) ? DismLocalSourceKind.Wim : DismLocalSourceKind.Esd;
            var body = payload[4..];
            var lastColon = body.LastIndexOf(':');
            if (lastColon <= 2) return false;
            var pathPart = body[..lastColon];
            var indexPart = body[(lastColon + 1)..];
            if (!int.TryParse(indexPart, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index is < 1 or > 999)
                return false;
            candidate = new DismLocalSourceSelection(kind, pathPart, index, limitAccess);
        }
        else
        {
            candidate = new DismLocalSourceSelection(DismLocalSourceKind.WinSxS, payload, null, limitAccess);
        }

        if (!TryBuildRestoreHealthArguments(candidate, out var rebuilt, windowsDirectory)) return false;
        if (!string.Equals(rebuilt, arguments, StringComparison.Ordinal)) return false;
        selection = candidate;
        return true;
    }

    /// <summary>
    /// Holds the source against writes, renames and deletion and re-inspects it, so what was reviewed is what DISM reads.
    /// Returns null when the source can no longer be used. The content of a WinSxS folder cannot be held, only the folder.
    /// </summary>
    internal static IDisposable? Pin(DismLocalSourceSelection? selection, WindowsInstallationTarget target, string? windowsDirectory = null)
    {
        if (selection is null || !TryBuildRestoreHealthArguments(selection, out _, windowsDirectory)) return null;
        IDisposable pin;
        try
        {
            if (selection.Kind == DismLocalSourceKind.WinSxS)
            {
                var folder = ResidueFileGuard.OpenForSecurity(selection.CanonicalPath, pin: true);
                if (folder.IsInvalid)
                {
                    folder.Dispose();
                    return null;
                }
                pin = folder;
            }
            else
            {
                pin = new FileStream(selection.CanonicalPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var current = Inspect(selection.CanonicalPath, selection.ImageIndex, target, windowsDirectory: windowsDirectory);
        if (current.IsValid && current.ToSelection(selection.LimitAccess) == selection) return pin;
        pin.Dispose();
        return null;
    }

    private static string ResolveKnownMediaLayout(string canonical)
    {
        if (File.Exists(canonical) || !Directory.Exists(canonical)) return canonical;

        if (LooksLikeWinSxS(canonical)) return canonical;

        var nestedWinSxS = Path.Combine(canonical, "WinSxS");
        if (Directory.Exists(nestedWinSxS) && LooksLikeWinSxS(nestedWinSxS)) return nestedWinSxS;

        var windowsWinSxS = Path.Combine(canonical, "Windows", "WinSxS");
        if (Directory.Exists(windowsWinSxS) && LooksLikeWinSxS(windowsWinSxS)) return windowsWinSxS;

        var directWim = Path.Combine(canonical, "install.wim");
        if (File.Exists(directWim)) return directWim;
        var directEsd = Path.Combine(canonical, "install.esd");
        if (File.Exists(directEsd)) return directEsd;

        var sourcesWim = Path.Combine(canonical, "sources", "install.wim");
        if (File.Exists(sourcesWim)) return sourcesWim;
        var sourcesEsd = Path.Combine(canonical, "sources", "install.esd");
        if (File.Exists(sourcesEsd)) return sourcesEsd;

        return canonical;
    }

    private static DismLocalSourceInspection InspectWinSxSDirectory(string canonical, string? windowsDirectory)
    {
        if (IsRunningWindowsWinSxS(canonical, windowsDirectory))
        {
            return new DismLocalSourceInspection(
                IsValid: false,
                Kind: DismLocalSourceKind.WinSxS,
                CanonicalPath: canonical,
                Images: [],
                SelectedIndex: null,
                Compatibility: DismSourceCompatibility.Incompatible,
                StatusCode: "SystemWinSxSNotAllowed");
        }

        if (!LooksLikeWinSxS(canonical))
        {
            return Invalid("NotWinSxS", canonical);
        }

        return new DismLocalSourceInspection(
            IsValid: true,
            Kind: DismLocalSourceKind.WinSxS,
            CanonicalPath: canonical,
            Images: [],
            SelectedIndex: null,
            Compatibility: DismSourceCompatibility.Unproven,
            StatusCode: "WinSxSUnproven");
    }

    private static DismLocalSourceInspection InspectImageFile(
        string canonical,
        int? requestedIndex,
        WindowsInstallationTarget target,
        string? currentUiLanguage)
    {
        var ext = Path.GetExtension(canonical);
        var kind = ext.Equals(".wim", StringComparison.OrdinalIgnoreCase) ? DismLocalSourceKind.Wim
            : ext.Equals(".esd", StringComparison.OrdinalIgnoreCase) ? DismLocalSourceKind.Esd
            : DismLocalSourceKind.Invalid;
        if (kind == DismLocalSourceKind.Invalid)
        {
            return Invalid("UnsupportedFileType", canonical);
        }

        if (ReadWimImages(canonical, out var images) is { } problem)
        {
            // Without readable metadata nobody can tell which image an index refers to, so the source stays unavailable.
            return problem == "MetadataUnavailable"
                ? new DismLocalSourceInspection(
                    IsValid: false,
                    Kind: kind,
                    CanonicalPath: canonical,
                    Images: [],
                    SelectedIndex: null,
                    Compatibility: DismSourceCompatibility.Unproven,
                    StatusCode: problem)
                : Invalid(problem, canonical);
        }

        var selected = requestedIndex is int req
            ? images.FirstOrDefault(img => img.Index == req)
            : null;
        selected ??= images.FirstOrDefault(img => img.Build == target.Build && IsBaseMatch(img, target))
            ?? images.FirstOrDefault(img => IsBaseMatch(img, target))
            ?? images.FirstOrDefault(img => IsBuildAndArchMatch(img, target))
            ?? images[0];

        if (!string.IsNullOrEmpty(selected.Architecture) &&
            !string.IsNullOrEmpty(target.Architecture) &&
            !string.Equals(selected.Architecture, target.Architecture, StringComparison.OrdinalIgnoreCase))
        {
            return new DismLocalSourceInspection(
                IsValid: false,
                Kind: kind,
                CanonicalPath: canonical,
                Images: images,
                SelectedIndex: selected.Index,
                Compatibility: DismSourceCompatibility.Incompatible,
                StatusCode: "ArchMismatch");
        }

        if (selected.Major > 0 && selected.Build > 0 && target.Build > 0 &&
            (selected.Major != target.Major || selected.Minor != target.Minor || BaseBuild(selected.Build) != BaseBuild(target.Build)))
        {
            return new DismLocalSourceInspection(
                IsValid: false,
                Kind: kind,
                CanonicalPath: canonical,
                Images: images,
                SelectedIndex: selected.Index,
                Compatibility: DismSourceCompatibility.Incompatible,
                StatusCode: "BuildMismatch");
        }

        if (!string.IsNullOrEmpty(selected.EditionId) &&
            !string.IsNullOrEmpty(target.EditionId) &&
            !string.Equals(selected.EditionId, target.EditionId, StringComparison.OrdinalIgnoreCase))
        {
            return new DismLocalSourceInspection(
                IsValid: false,
                Kind: kind,
                CanonicalPath: canonical,
                Images: images,
                SelectedIndex: selected.Index,
                Compatibility: DismSourceCompatibility.Incompatible,
                StatusCode: "EditionMismatch");
        }

        var newerUpdates = target.Ubr > 0 && selected.SpBuild > 0 && selected.SpBuild < target.Ubr;
        var uiLang = currentUiLanguage ?? CultureInfo.InstalledUICulture.Name;
        var langDiffers = !string.IsNullOrWhiteSpace(selected.Language) &&
            !string.IsNullOrWhiteSpace(uiLang) &&
            !string.Equals(selected.Language, uiLang, StringComparison.OrdinalIgnoreCase);

        if (selected.Major > 0 && selected.Build > 0 &&
            !string.IsNullOrEmpty(selected.Architecture) &&
            !string.IsNullOrEmpty(selected.EditionId) &&
            !string.IsNullOrEmpty(target.EditionId))
        {
            var sameBuild = selected.Build == target.Build;
            return new DismLocalSourceInspection(
                IsValid: true,
                Kind: kind,
                CanonicalPath: canonical,
                Images: images,
                SelectedIndex: selected.Index,
                Compatibility: sameBuild ? DismSourceCompatibility.Confirmed : DismSourceCompatibility.Unproven,
                StatusCode: sameBuild ? "Confirmed" : "SharedBaseBuild",
                NewerOsUpdatesCaveat: newerUpdates,
                LanguageDiffersCaveat: langDiffers);
        }

        return new DismLocalSourceInspection(
            IsValid: true,
            Kind: kind,
            CanonicalPath: canonical,
            Images: images,
            SelectedIndex: selected.Index,
            Compatibility: DismSourceCompatibility.Unproven,
            StatusCode: "PartialMetadata",
            NewerOsUpdatesCaveat: newerUpdates,
            LanguageDiffersCaveat: langDiffers);
    }

    private static bool IsBaseMatch(DismWimImageInfo image, WindowsInstallationTarget target) =>
        IsBuildAndArchMatch(image, target) &&
        !string.IsNullOrEmpty(image.EditionId) &&
        !string.IsNullOrEmpty(target.EditionId) &&
        string.Equals(image.EditionId, target.EditionId, StringComparison.OrdinalIgnoreCase);

    private static bool IsBuildAndArchMatch(DismWimImageInfo image, WindowsInstallationTarget target) =>
        image.Major == target.Major && image.Minor == target.Minor && BaseBuild(image.Build) == BaseBuild(target.Build) &&
        string.Equals(image.Architecture, target.Architecture, StringComparison.OrdinalIgnoreCase);

    // Versions delivered as an enablement package share one component store, and official media reports the shared base build.
    private static int BaseBuild(int build) => build switch
    {
        >= 19041 and <= 19045 => 19041,
        22621 or 22631 => 22621,
        26100 or 26200 or 26300 => 26100,
        _ => build,
    };

    private static bool LooksLikeWinSxS(string directoryPath)
    {
        try
        {
            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(directoryPath));
            if (!name.Equals("WinSxS", StringComparison.OrdinalIgnoreCase)) return false;
            if (Directory.Exists(Path.Combine(directoryPath, "Manifests"))) return true;
            return Directory.EnumerateFiles(directoryPath, "*.manifest", SearchOption.TopDirectoryOnly).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool HasValidWimMagic(string filePath)
    {
        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < MinWimHeaderSize) return false;
            Span<byte> magic = stackalloc byte[8];
            return ReadExact(stream, magic) && magic.SequenceEqual(WimMagic);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Reads the image list; returns null on success or the status code that explains why it is not available.</summary>
    private static string? ReadWimImages(string filePath, out IReadOnlyList<DismWimImageInfo> images)
    {
        const string unavailable = "MetadataUnavailable";
        images = [];
        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var header = new byte[MinWimHeaderSize];
            if (!ReadExact(stream, header) || !header.AsSpan(0, 8).SequenceEqual(WimMagic)) return "InvalidWimHeader";

            // WIM_HEADER_V1.rhXmlData sits at byte offset 0x48 (72): 8-byte size/flags + 8-byte offset + 8-byte original size.
            var sizeAndFlags = BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(72, 8));
            var xmlSize = (long)(sizeAndFlags & 0x00FF_FFFF_FFFF_FFFFUL);
            var xmlOffset = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(80, 8));
            if (xmlOffset < MinWimHeaderSize || xmlSize < 4 || xmlSize > MaxXmlBytes || xmlOffset > stream.Length - xmlSize)
                return unavailable;

            stream.Seek(xmlOffset, SeekOrigin.Begin);
            var xmlBytes = new byte[xmlSize];
            if (!ReadExact(stream, xmlBytes)) return unavailable;

            var xmlText = Encoding.Unicode.GetString(xmlBytes).Trim('\uFEFF', '\0', ' ', '\t', '\r', '\n');
            if (xmlText.Length == 0) return unavailable;

            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
            };
            using var reader = XmlReader.Create(new StringReader(xmlText), settings);
            var doc = XDocument.Load(reader);
            if (doc.Root?.Element("ESD")?.Element("ENCRYPTED") is not null) return "EncryptedImage";
            var parsed = new List<DismWimImageInfo>();
            foreach (var imageEl in doc.Root?.Elements("IMAGE") ?? [])
            {
                if (!int.TryParse((string?)imageEl.Attribute("INDEX"), NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
                    index is < 1 or > 999)
                    continue;
                var name = ((string?)imageEl.Element("DISPLAYNAME") ?? (string?)imageEl.Element("NAME") ?? string.Empty).Trim();
                var win = imageEl.Element("WINDOWS");
                var archCode = ((string?)win?.Element("ARCH") ?? string.Empty).Trim();
                var arch = archCode switch
                {
                    "0" => "x86",
                    "9" => "x64",
                    "12" => "ARM64",
                    _ => archCode,
                };
                var edition = ((string?)win?.Element("EDITIONID") ?? string.Empty).Trim();
                var version = win?.Element("VERSION");
                int.TryParse((string?)version?.Element("MAJOR"), NumberStyles.None, CultureInfo.InvariantCulture, out var major);
                int.TryParse((string?)version?.Element("MINOR"), NumberStyles.None, CultureInfo.InvariantCulture, out var minor);
                int.TryParse((string?)version?.Element("BUILD"), NumberStyles.None, CultureInfo.InvariantCulture, out var build);
                int.TryParse((string?)version?.Element("SPBUILD"), NumberStyles.None, CultureInfo.InvariantCulture, out var spBuild);
                var language = ((string?)win?.Element("LANGUAGES")?.Element("DEFAULT") ?? string.Empty).Trim();

                parsed.Add(new DismWimImageInfo(index, name, edition, arch, major, minor, build, spBuild, language));
            }

            images = parsed;
            return parsed.Count > 0 ? null : unavailable;
        }
        catch (XmlException)
        {
            return unavailable;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Unreadable";
        }
    }

    private static bool ReadExact(Stream stream, Span<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer[total..]);
            if (read <= 0) return false;
            total += read;
        }
        return true;
    }

    private static DismLocalSourceInspection Invalid(string statusCode, string canonicalPath = "") =>
        new(
            IsValid: false,
            Kind: DismLocalSourceKind.Invalid,
            CanonicalPath: canonicalPath,
            Images: [],
            SelectedIndex: null,
            Compatibility: DismSourceCompatibility.Incompatible,
            StatusCode: statusCode);
}
