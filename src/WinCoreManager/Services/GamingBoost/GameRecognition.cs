using System.IO;

namespace WinCoreManager.Services.GamingBoost;

/// <summary>Decides whether the program in front is a game, for the overlay that appears by itself.</summary>
internal static class GameRecognition
{
    // Launchers, installers and crash reporters sit in game folders too.
    private static readonly string[] Companions = ["launcher", "crash", "report", "setup", "unins", "redist", "install", "update", "helper", "prereq"];

    /// <summary>The library game the program belongs to, a new entry for a program Windows lists as a game, or null.</summary>
    internal static LibraryGame? Match(string path, IEnumerable<LibraryGame> games, Func<IReadOnlyCollection<string>> windowsGames)
    {
        var library = games.ToArray();
        if (library.FirstOrDefault(game => string.Equals(game.Executable, path, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;
        var name = Path.GetFileNameWithoutExtension(path);
        if (Companions.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase))) return null;
        // A store folder holds one game. A folder picked by hand may hold anything, so there only the chosen program counts.
        if (library.FirstOrDefault(game => !game.IsManual && game.Root.Length > 3 &&
                path.StartsWith(Path.TrimEndingDirectorySeparator(game.Root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) is { } inside)
            return inside;
        return windowsGames().Contains(path, StringComparer.OrdinalIgnoreCase)
            ? new() { Id = "windows:" + path, Name = name, Root = Path.GetDirectoryName(path) ?? "", Executable = path }
            : null;
    }
}
