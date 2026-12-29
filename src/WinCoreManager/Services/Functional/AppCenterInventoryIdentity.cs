using System.Text.RegularExpressions;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Services;

internal sealed record AppInventoryRegistration(string Key, string Name, string? Publisher, string? Version, bool? Installed);

public sealed partial class WinGetService
{
    internal static Dictionary<AppPackageIdentity, EssentialDetection> MatchRecommendedRegistrations(
        IEnumerable<WinGetPackage> packages, IReadOnlyList<AppInventoryRegistration> registrations)
    {
        var relevant = registrations.Where(row => row.Installed != false).ToArray();
        var keys = relevant.Select(row => row.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = relevant.SelectMany(row => new[] { row.Name, NormalizedRegistrationName(row.Name) })
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Dictionary<AppPackageIdentity, EssentialDetection> result = [];
        foreach (var package in packages)
        {
            var identity = AppPackageIdentity.From(package);
            var candidates = relevant.Where(row => MatchesRegistration(identity, row)).ToArray();
            var positives = candidates.Where(row => row.Installed == true).ToArray();
            if (positives.Length > 0)
                result.Add(identity, InstalledVersions(positives.Select(row => row.Version)));
            else if (candidates.Length > 0 || HasRecommendedRegistration(package, keys, names))
                result.Add(identity, new(EssentialState.NotVerified));
        }
        return result;
    }

    private static bool MatchesRegistration(AppPackageIdentity identity, AppInventoryRegistration row)
    {
        bool Key(string value) => string.Equals(row.Key, value, StringComparison.OrdinalIgnoreCase);
        bool Name(string value) => string.Equals(row.Name, value, StringComparison.OrdinalIgnoreCase);
        bool Publisher(string value) => string.Equals(row.Publisher, value, StringComparison.OrdinalIgnoreCase);
        bool VersionedName(string value) => Name(value) || !string.IsNullOrWhiteSpace(row.Version) && Name($"{value} {row.Version}");

        // A package ID registered as an ARP key is distinct from a display-name resemblance.
        if (identity.Source == "winget" && Key(identity.Id)) return true;
        return (identity.Source, identity.Id) switch
        {
            ("winget", "Google.Chrome") => Key("Google Chrome") && Name("Google Chrome") && Publisher("Google LLC"),
            ("winget", "Mozilla.Firefox") => Key("Mozilla Firefox") && Publisher("Mozilla") &&
                string.Equals(NormalizedRegistrationName(row.Name), "Mozilla Firefox", StringComparison.OrdinalIgnoreCase),
            ("winget", "Brave.Brave") => Key("BraveSoftware Brave-Browser") && Name("Brave") &&
                (Publisher("Brave Software Inc") || Publisher("Brave Software, Inc.") || Publisher("BraveSoftware Inc") ||
                 Publisher("Brave Authors") || Publisher("Autores do Brave")),
            ("winget", "Discord.Discord") => Key("Discord") && Name("Discord") && Publisher("Discord Inc."),
            ("winget", "OBSProject.OBSStudio") => Key("OBS Studio") && Name("OBS Studio") && Publisher("OBS Project"),
            ("winget", "MediaHuman.YouTubeToMP3Converter") => Key("MediaHuman YouTube to MP3 Converter_is1") &&
                VersionedName("MediaHuman YouTube to MP3 Converter") && Publisher("MediaHuman"),
            ("winget", "Valve.Steam") => Key("Steam") && Name("Steam") && Publisher("Valve Corporation"),
            ("winget", "Blizzard.BattleNet") => Key("Battle.net") && Name("Battle.net") && Publisher("Blizzard Entertainment"),
            ("winget", "Git.Git") => Key("Git_is1") && (Name("Git") || Name($"Git version {row.Version}")) &&
                Publisher("The Git Development Community"),
            ("winget", "GitHub.cli") => Name("GitHub CLI") && Publisher("GitHub, Inc."),
            ("winget", "astral-sh.uv") => Key("astral-sh.uv_Microsoft.Winget.Source_8wekyb3d8bbwe") &&
                Name("uv") && Publisher("Astral Software Inc."),
            ("winget", "Oracle.VirtualBox") => VersionedName("Oracle VirtualBox") && Publisher("Oracle and/or its affiliates"),
            ("winget", "Microsoft.VisualStudioCode") => (Name("Microsoft Visual Studio Code") ||
                Name("Microsoft Visual Studio Code (User)")) && Publisher("Microsoft Corporation"),
            ("winget", "CodecGuide.K-LiteCodecPack.Mega") => Key("KLiteCodecPack_is1") &&
                VersionedName("K-Lite Mega Codec Pack") && Publisher("KLCP"),
            ("winget", "RARLab.WinRAR") => Key("WinRAR archiver") && Publisher("win.rar GmbH") &&
                Regex.IsMatch(row.Name, @"\AWinRAR(?: [\d.]+)?(?: \((?:32|64)-bit\))?\z", RegexOptions.CultureInvariant),
            ("winget", "Python.Python.3.13") => Publisher("Python Software Foundation") &&
                Regex.IsMatch(row.Name, @"\APython 3\.13\.\d+ \((?:32|64)-bit\)\z", RegexOptions.CultureInvariant),
            ("winget", "Amazon.Kiro") => (Name("Kiro") || Name("Kiro (User)")) && Publisher("Amazon Web Services"),
            ("winget", "ArtCraft.CraftLauncher") => Name("ArtCraft Launcher") &&
                (Publisher("Learning Machines LLC") || Publisher("Learning Machines Inc") || Publisher("ArtCraft") || Publisher("ArtCraft Team")),
            ("winget", "Skillbrains.Lightshot") => (Key("{30A5B3C9-2084-4063-A32A-628A98DE512B}_is1") || VersionedName("Lightshot")) &&
                Publisher("Skillbrains"),
            ("winget", "Webadderall.Recordly") => VersionedName("Recordly") && Publisher("webadderall"),
            ("winget", "AntonioOrionus.Arroxy") => VersionedName("Arroxy") && Publisher("Antonio Orionus"),
            ("winget", "CommandCode.CommandCodeDesktop") => VersionedName("Command Code") && Publisher("Command Code"),
            ("winget", "Anomaly.OpenCode.Desktop") => Key("d074f30d-5f88-5885-b075-be1348cc7676") &&
                VersionedName("OpenCode") && Publisher("OpenCode"),
            ("winget", CuratedAppInstallation.StirlingId) =>
                Key("{FAF46DE8-C50E-4D41-B65A-E85DA671FAD7}") || Name("Stirling PDF") && Publisher("Stirling PDF Inc."),
            ("msstore", AppCenterCatalog.TraceDrawStoreId) =>
                Key("{7E6E3B5C-4C1E-4F7B-9D7A-2B9D5C1A0E11}_is1") && Publisher("TraceDraw"),
            _ => false,
        };
    }

    internal static string? RecommendedStoreFamily(AppPackageIdentity identity) => (identity.Source, identity.Id) switch
    {
        ("msstore", "9NKSQGP7F2NH") => "5319275A.WhatsAppDesktop_cv1g1gvanyjgm",
        ("msstore", "9MV0B5HZVK9Z") => "Microsoft.GamingApp_8wekyb3d8bbwe",
        ("winget", "Microsoft.Teams") => "MSTeams_8wekyb3d8bbwe",
        ("winget", "Python.Python.3.13") => "PythonSoftwareFoundation.Python.3.13_qbz5n2kfra8p0",
        _ => null,
    };

    internal static string? RecommendedWinGetAlias(AppPackageIdentity identity) => (identity.Source, identity.Id) switch
    {
        ("winget", "Google.Chrome") => "Google.Chrome.EXE",
        _ => null,
    };

    private static EssentialDetection InstalledVersions(IEnumerable<string?> versions)
    {
        var known = versions.Where(value => value is not null && WingetTableParser.IsCompleteField(value) &&
            !WingetTableParser.IsUnknownVersion(value)).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
        return new(EssentialState.Installed, known is [var version] ? version : null);
    }
}
