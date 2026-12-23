using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WinCoreManager.Services.GamingBoost;

internal enum GameStore { Unknown, Steam, Gog, Epic, Manual }

/// <summary>Directory is the folder of the executable. Exactly one of Game and Incompatible is set.</summary>
internal sealed record GameInstall(string Directory, GameStore Store, GameDefinition? Game, IncompatibleEdition? Incompatible = null);

/// <summary>
/// Finds supported games from store records, the Windows uninstall list and the usual library folders. Reads only
/// known locations, one level deep; it never walks a disk, signs in to a store or runs a program.
/// </summary>
internal sealed partial class GameLocator
{
    internal Func<IEnumerable<string>> SteamRoots { get; init; } = ReadSteamRoots;
    internal Func<IEnumerable<(string Folder, GameStore Store)>> OtherFolders { get; init; } = ReadOtherFolders;

    /// <summary>Yields each installation as soon as it is known, so the page can fill in while detection continues.</summary>
    internal IEnumerable<GameInstall> Find(IEnumerable<string> manualFolders, CancellationToken cancellation)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var install in Candidates(manualFolders, cancellation))
        {
            cancellation.ThrowIfCancellationRequested();
            if (seen.Add(install.Directory)) yield return install;
        }
    }

    private IEnumerable<GameInstall> Candidates(IEnumerable<string> manualFolders, CancellationToken cancellation)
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
        foreach (var folder in manualFolders)
            if (Identify(folder) is { } install) yield return install;
        foreach (var (folder, store) in Quiet(OtherFolders))
        {
            cancellation.ThrowIfCancellationRequested();
            if (Identify(folder) is { } install) yield return install with { Store = store };
        }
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

    private static IEnumerable<(string, GameStore)> ReadOtherFolders()
    {
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            foreach (var folder in RegistryFolders(RegistryHive.LocalMachine, view, @"SOFTWARE\GOG.com\Games", "path"))
                yield return (folder, GameStore.Gog);
            foreach (var folder in RegistryFolders(RegistryHive.LocalMachine, view, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", "InstallLocation"))
                yield return (folder, GameStore.Unknown);
        }
        foreach (var folder in RegistryFolders(RegistryHive.CurrentUser, RegistryView.Default, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", "InstallLocation"))
            yield return (folder, GameStore.Unknown);

        var epic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            @"Epic\EpicGamesLauncher\Data\Manifests");
        foreach (var manifest in Quiet(() => Directory.Exists(epic) ? Directory.GetFiles(epic, "*.item") : []))
            if (EpicFolder(manifest) is { } folder) yield return (folder, GameStore.Epic);

        foreach (var drive in Quiet(() => DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady)))
            foreach (var (relative, store) in new[]
            {
                (@"GOG Games", GameStore.Gog), (@"GOG Galaxy\Games", GameStore.Gog), (@"Program Files (x86)\GOG Galaxy\Games", GameStore.Gog),
                (@"Program Files\Epic Games", GameStore.Epic), (@"Epic Games", GameStore.Epic), (@"Games", GameStore.Unknown),
            })
            {
                var parent = Path.Combine(drive.RootDirectory.FullName, relative);
                foreach (var folder in Quiet(() => Directory.Exists(parent) ? Directory.GetDirectories(parent) : []))
                    yield return (folder, store);
            }
    }

    private static List<string> RegistryFolders(RegistryHive hive, RegistryView view, string path, string value) => Quiet(() =>
    {
        var folders = new List<string>();
        using var root = RegistryKey.OpenBaseKey(hive, view);
        using var parent = root.OpenSubKey(path);
        foreach (var name in parent?.GetSubKeyNames() ?? [])
        {
            using var key = parent!.OpenSubKey(name);
            if (key?.GetValue(value) is string folder && folder.Trim(' ', '"') is { Length: > 3 } trimmed) folders.Add(trimmed);
        }
        return folders;
    });

    private static string? EpicFolder(string manifest)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(manifest));
            return document.RootElement.TryGetProperty("InstallLocation", out var location) ? location.GetString()?.Replace('/', '\\') : null;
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

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex LibraryPath();
}
