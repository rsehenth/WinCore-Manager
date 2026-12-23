using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WinCoreManager.Services.GamingBoost;

internal enum GameStore { Unknown, Steam, Gog, Epic, Manual }

/// <summary>Directory is the folder of the executable. Exactly one of Game and Incompatible is set.</summary>
internal sealed record GameInstall(string Directory, GameStore Store, GameDefinition? Game, IncompatibleEdition? Incompatible = null);

/// <summary>
/// One installation as its store describes it. StoreId is the store's own identifier and Name its title; both are null when
/// the source has none. IsGame is false for records that may be any program, which only count when the catalog knows them.
/// </summary>
internal sealed record StoreRecord(string Folder, GameStore Store, string? StoreId = null, string? Name = null,
    string? Executable = null, bool IsGame = true);

/// <summary>
/// Finds games from store records, the Windows uninstall list and the usual library folders. Reads only
/// known locations, one level deep; it never walks a disk, signs in to a store or runs a program.
/// </summary>
internal sealed partial class GameLocator
{
    internal Func<IEnumerable<string>> SteamRoots { get; init; } = ReadSteamRoots;
    internal Func<IEnumerable<StoreRecord>> OtherRecords { get; init; } = ReadOtherRecords;

    /// <summary>The records outside Steam. Read once per refresh and handed to both searches below.</summary>
    internal IReadOnlyList<StoreRecord> ReadOthers() => Quiet(OtherRecords);

    /// <summary>Every game the stores report, one entry per installation folder. No folder content is read here.</summary>
    internal IReadOnlyList<StoreRecord> FindInstalled(IReadOnlyList<StoreRecord> others, CancellationToken cancellation)
    {
        var found = new Dictionary<string, StoreRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in Quiet(SteamLibraries).SelectMany(library => Quiet(() => SteamRecords(library))).Concat(others))
        {
            cancellation.ThrowIfCancellationRequested();
            if (!record.IsGame || !TryFolder(record.Folder, out var folder)) continue;
            // Two store records may share one folder (Arma 2 has two Steam ids); the first is kept.
            found.TryAdd(folder, record with { Folder = folder });
        }
        return [.. found.Values];
    }

    private static bool TryFolder(string value, out string folder)
    {
        folder = "";
        try
        {
            if (!Path.IsPathFullyQualified(value)) return false;
            folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
            return Path.GetDirectoryName(folder) is not null && Directory.Exists(folder);
        }
        catch (Exception error) when (IsReadFailure(error)) { return false; }
    }

    private static IEnumerable<StoreRecord> SteamRecords(string library)
    {
        var apps = Path.Combine(library, "steamapps");
        if (!Directory.Exists(apps)) yield break;
        foreach (var manifest in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(manifest)["appmanifest_".Length..], out var id)) continue;
            var text = Quiet<string>(() => [File.ReadAllText(manifest)]).FirstOrDefault();
            var name = text is null ? "" : SteamName().Match(text).Groups[1].Value;
            if (IsSteamTool(id, name) || SteamFolder(apps, id, null) is not { } folder) continue;
            yield return new(folder, GameStore.Steam, id.ToString(System.Globalization.CultureInfo.InvariantCulture), name.Length == 0 ? null : name);
        }
    }

    // Steam keeps its shared runtimes in the same library as the games.
    private static bool IsSteamTool(int id, string name) => id is 228980 or 250820 ||
        name.StartsWith("Proton ", StringComparison.Ordinal) || name.StartsWith("Steam Linux Runtime", StringComparison.Ordinal);

    /// <summary>Yields each installation as soon as it is known, so the page can fill in while detection continues.</summary>
    internal IEnumerable<GameInstall> Find(IEnumerable<string> manualFolders, IReadOnlyList<StoreRecord> others, CancellationToken cancellation)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var install in Candidates(manualFolders, others, cancellation))
        {
            cancellation.ThrowIfCancellationRequested();
            if (seen.Add(install.Directory)) yield return install;
        }
    }

    private IEnumerable<GameInstall> Candidates(IEnumerable<string> manualFolders, IReadOnlyList<StoreRecord> others, CancellationToken cancellation)
    {
        foreach (var library in Quiet(SteamLibraries))
        {
            var apps = Path.Combine(library, "steamapps");
            foreach (var edition in UnhobbleXCatalog.IncompatibleEditions)
                if (SteamFolder(apps, edition.SteamAppId, null) is { } folder)
                    yield return new(folder, GameStore.Steam, null, edition);
            foreach (var game in UnhobbleXCatalog.Games)
                if (game.SteamAppId != 0 && SteamFolder(apps, game.SteamAppId, game.SteamFolder) is { } folder &&
                    Match(game, folder) is { } directory)
                    yield return new(directory, GameStore.Steam, game);
        }
        cancellation.ThrowIfCancellationRequested();
        foreach (var record in others)
        {
            cancellation.ThrowIfCancellationRequested();
            if (Identify(record.Folder) is { } install) yield return install with { Store = record.Store };
        }
        foreach (var folder in manualFolders)
            if (Identify(folder) is { } install) yield return install;
    }

    /// <summary>A folder the user picked: the game folder itself or the one that holds the executable.</summary>
    internal static GameInstall? Identify(string folder)
    {
        foreach (var game in UnhobbleXCatalog.Games)
            if (Match(game, folder) is { } directory) return new(directory, GameStore.Manual, game);
        return null;
    }

    private static string? Match(GameDefinition game, string folder)
    {
        try
        {
            if (!Path.IsPathFullyQualified(folder)) return null;
            foreach (var candidate in new[] { folder, Path.Combine(folder, game.BinaryFolder) })
            {
                var executable = Path.Combine(candidate, game.Executable);
                if (File.Exists(executable) && game.IsThisEdition?.Invoke(executable) != false)
                    return Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate));
            }
        }
        catch (Exception error) when (IsReadFailure(error)) { }
        return null;
    }

    private static string? SteamFolder(string steamApps, int appId, string? defaultFolder)
    {
        try
        {
            var manifest = Path.Combine(steamApps, $"appmanifest_{appId}.acf");
            var name = File.Exists(manifest) ? InstallDirectory().Match(File.ReadAllText(manifest)).Groups[1].Value : defaultFolder;
            // installdir is one folder name; anything else is not a Steam record.
            if (string.IsNullOrEmpty(name) || name != Path.GetFileName(name) || name is "." or "..") return null;
            var folder = Path.Combine(steamApps, "common", name);
            return Directory.Exists(folder) ? folder : null;
        }
        catch (Exception error) when (IsReadFailure(error)) { return null; }
    }

    private IEnumerable<string> SteamLibraries()
    {
        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in SteamRoots())
        {
            libraries.Add(Path.TrimEndingDirectorySeparator(root));
            var list = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(list)) continue;
            foreach (Match match in LibraryPath().Matches(File.ReadAllText(list)))
                libraries.Add(Path.TrimEndingDirectorySeparator(match.Groups[1].Value.Replace(@"\\", @"\")));
        }
        return libraries;
    }

    private static List<string> ReadSteamRoots()
    {
        var roots = new List<string>();
        using (var user = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
            if (user?.GetValue("SteamPath") is string path && path.Length > 0) roots.Add(path.Replace('/', '\\'));
        using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
        using (var steam = machine.OpenSubKey(@"SOFTWARE\Valve\Steam"))
            if (steam?.GetValue("InstallPath") is string path && path.Length > 0) roots.Add(path);
        return roots;
    }

    private static IEnumerable<StoreRecord> ReadOtherRecords()
    {
        const string uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            foreach (var record in RegistryRecords(RegistryHive.LocalMachine, view, @"SOFTWARE\GOG.com\Games", GogRecord)) yield return record;
            foreach (var record in RegistryRecords(RegistryHive.LocalMachine, view, uninstall, WindowsRecord)) yield return record;
        }
        foreach (var record in RegistryRecords(RegistryHive.CurrentUser, RegistryView.Default, uninstall, WindowsRecord)) yield return record;

        var epic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            @"Epic\EpicGamesLauncher\Data\Manifests");
        foreach (var manifest in Quiet(() => Directory.Exists(epic) ? Directory.GetFiles(epic, "*.item") : []))
            if (Quiet<string>(() => [File.ReadAllText(manifest)]).FirstOrDefault() is { } text && EpicRecord(text) is { } record) yield return record;

        foreach (var drive in Quiet(() => DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady)))
            foreach (var (relative, store) in new[]
            {
                (@"GOG Games", GameStore.Gog), (@"GOG Galaxy\Games", GameStore.Gog), (@"Program Files (x86)\GOG Galaxy\Games", GameStore.Gog),
                (@"Program Files\Epic Games", GameStore.Epic), (@"Epic Games", GameStore.Epic), (@"Games", GameStore.Unknown),
            })
            {
                var parent = Path.Combine(drive.RootDirectory.FullName, relative);
                foreach (var folder in Quiet(() => Directory.Exists(parent) ? Directory.GetDirectories(parent) : []))
                    if (Path.GetFileName(folder) is not ("Launcher" or "DirectXRedist")) yield return new(folder, store);
            }
    }

    private static List<StoreRecord> RegistryRecords(RegistryHive hive, RegistryView view, string path, Func<string, Func<string, string?>, StoreRecord?> read) => Quiet(() =>
    {
        var records = new List<StoreRecord>();
        using var root = RegistryKey.OpenBaseKey(hive, view);
        using var parent = root.OpenSubKey(path);
        foreach (var name in parent?.GetSubKeyNames() ?? [])
        {
            using var key = parent!.OpenSubKey(name);
            if (key is not null && read(name, value => (key.GetValue(value) as string)?.Trim(' ', '"')) is { Folder.Length: > 3 } record) records.Add(record);
        }
        return records;
    });

    internal static StoreRecord? GogRecord(string id, Func<string, string?> value)
    {
        // A record that depends on another product is downloadable content inside that game's folder.
        if (value("path") is not { } folder || value("dependsOn") is { Length: > 0 }) return null;
        var executable = value("exe");
        if (executable is { Length: > 0 } && !Path.IsPathFullyQualified(executable)) executable = Path.Combine(folder, executable);
        return new(folder, GameStore.Gog, id, value("gameName"), string.IsNullOrEmpty(executable) ? null : executable);
    }

    // The Windows list does not say which programs are games.
    private static StoreRecord? WindowsRecord(string id, Func<string, string?> value) =>
        value("InstallLocation") is { } folder ? new(folder, GameStore.Unknown, IsGame: false) : null;

    /// <summary>StoreId joins namespace, catalog item and application, the three parts of the address Epic writes in its own shortcuts.</summary>
    internal static StoreRecord? EpicRecord(string manifest)
    {
        try
        {
            using var document = JsonDocument.Parse(manifest);
            var root = document.RootElement;
            string? Text(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            if (Text("InstallLocation")?.Replace('/', '\\') is not { Length: > 3 } folder) return null;
            var application = Text("AppName");
            var game = root.TryGetProperty("AppCategories", out var categories) && categories.ValueKind == JsonValueKind.Array &&
                categories.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.String && item.GetString() == "games") &&
                (Text("MainGameAppName") is not { Length: > 0 } main || main == application);
            var id = string.Join(':', Text("CatalogNamespace"), Text("CatalogItemId"), application);
            return new(folder, GameStore.Epic, GameLibrary.IsStoreId(GameStore.Epic, id) ? id : null, Text("DisplayName"),
                Text("LaunchExecutable") is { Length: > 0 } executable ? Path.GetFullPath(Path.Combine(folder, executable)) : null, game);
        }
        catch (Exception error) when (IsReadFailure(error) || error is JsonException or InvalidOperationException) { return null; }
    }

    // One unreadable store record must not hide the games the other sources know about.
    private static List<T> Quiet<T>(Func<IEnumerable<T>> read)
    {
        var items = new List<T>();
        try
        {
            foreach (var item in read()) items.Add(item);
        }
        catch (Exception error) when (IsReadFailure(error))
        {
            DiagnosticTrace.Operation("gamingboost.detect", error, "source skipped");
        }
        return items;
    }

    private static bool IsReadFailure(Exception error) =>
        error is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException;

    [GeneratedRegex("\"installdir\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex InstallDirectory();

    [GeneratedRegex("\"name\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex SteamName();

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex LibraryPath();
}
