using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace WinCoreManager.Services.GamingBoost;

/// <summary>One game of the library. Id comes from the store, or from the folder when there is no store, never from the name.</summary>
internal sealed class LibraryGame
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    [JsonConverter(typeof(JsonStringEnumConverter<GameStore>))]
    public GameStore Store { get; set; }
    public string? StoreId { get; set; }
    /// <summary>Installation folder reported by the store or picked by the user.</summary>
    public string Root { get; set; } = "";
    /// <summary>The program that runs the game itself, not its launcher. Null until it is known.</summary>
    public string? Executable { get; set; }
    /// <summary>The user changed the name or picked the executable: detection no longer replaces it.</summary>
    public bool NameEdited { get; set; }
    public bool ExecutableChosen { get; set; }
    /// <summary>A detected game the user removed from the list.</summary>
    public bool Hidden { get; set; }
    public string ProfileId { get; set; } = GameProfile.DefaultId;
    public DateTimeOffset? LastSession { get; set; }
    public long PlayedSeconds { get; set; }

    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; set; }

    [JsonIgnore] internal bool IsManual => Store == GameStore.Manual;
    [JsonIgnore] internal bool HasUserData => NameEdited || ExecutableChosen || Hidden || PlayedSeconds > 0 || ProfileId != GameProfile.DefaultId;
}

/// <summary>Everything Gaming Boost remembers between runs. Fields added by a later version survive a save by this one.</summary>
internal sealed class GamingBoostData
{
    internal const int CurrentSchema = 1;
    public int Schema { get; set; } = CurrentSchema;
    public List<LibraryGame> Games { get; set; } = [];
    public List<GameProfile> Profiles { get; set; } = [];
    /// <summary>The profile of every game without a choice of its own. It stays here, unused, while the switch is off.</summary>
    public GameProfile? GlobalProfile { get; set; }
    public bool UseGlobalProfile { get; set; }
    /// <summary>Overlay of every game whose profile has none of its own.</summary>
    public OverlaySettings? Overlay { get; set; }
    /// <summary>Looks the user saved under a name.</summary>
    public List<OverlayTemplate> OverlayTemplates { get; set; } = [];
    /// <summary>Shortcut that shows and hides the overlay. Null is the default, empty turns it off.</summary>
    public string? OverlayHotkey { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; set; }
}

/// <summary>The local gaming-boost.json file and the rules that merge detection into it.</summary>
internal sealed partial class GameLibrary
{
    internal const string FileName = "gaming-boost.json";
    private readonly string _path;
    private bool _readOnly;

    internal GameLibrary(string dataDirectory)
    {
        _path = Path.Combine(dataDirectory, FileName);
        Data = Load();
    }

    internal GamingBoostData Data { get; }
    /// <summary>Localization key of a problem found while loading, or null.</summary>
    internal string? ProblemKey { get; private set; }

    internal IEnumerable<LibraryGame> Visible => Data.Games.Where(game => !game.Hidden);

    private GamingBoostData Load()
    {
        try
        {
            if (!File.Exists(_path)) return new();
            var data = JsonSerializer.Deserialize<GamingBoostData>(File.ReadAllText(_path)) ?? throw new JsonException();
            if (data.Schema > GamingBoostData.CurrentSchema)
            {
                // Written by a later version: use nothing from it and never overwrite it.
                _readOnly = true;
                ProblemKey = "GamingBoost.Library.NewerFile";
                return new();
            }
            data.Games.RemoveAll(game => game is null || game.Id.Length == 0 || game.Name.Length == 0 || !Path.IsPathFullyQualified(game.Root));
            data.Profiles.RemoveAll(profile => profile is null || !profile.IsValid);
            // Identity and overlay are not the file's to decide: the overlay of every game is the one of the library.
            data.GlobalProfile = data.GlobalProfile is { HasValidOptions: true } global
                ? global with { Id = GameProfile.GlobalId, Name = GameProfile.EmptyGlobal.Name, GameId = null, Overlay = null } : null;
            data.OverlayTemplates = [.. (data.OverlayTemplates ?? []).Where(template => template is { IsValid: true })
                .Take(OverlayTemplate.Maximum).Select(template => template with { Settings = template.Settings.Normalized() })];
            data.Overlay = data.Overlay?.Normalized();
            for (var index = 0; index < data.Profiles.Count; index++)
                if (data.Profiles[index].Overlay is { } overlay) data.Profiles[index] = data.Profiles[index] with { Overlay = overlay.Normalized() };
            return data;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or NullReferenceException)
        {
            DiagnosticTrace.Operation("gamingboost.library.load", error, "unreadable library moved aside");
            ProblemKey = "GamingBoost.Library.Unreadable";
            try { File.Move(_path, $"{_path}.{DateTime.Now:yyyyMMdd-HHmmss}.unreadable"); }
            catch (Exception move) when (move is IOException or UnauthorizedAccessException) { _readOnly = true; }
            return new();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("gamingboost.library.load", error, "library kept for this session only");
            _readOnly = true;
            ProblemKey = "GamingBoost.Library.NotSaved";
            return new();
        }
    }

    /// <summary>False when the change is only kept in memory.</summary>
    internal bool Save()
    {
        if (_readOnly) return false;
        try
        {
            GameFiles.WriteJson(_path, Data);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("gamingboost.library.save", error, "library kept for this session only");
            ProblemKey = "GamingBoost.Library.NotSaved";
            return false;
        }
    }

    /// <summary>Brings the list in line with what the stores report. Choices made by the user always win.</summary>
    internal void Merge(IReadOnlyList<StoreRecord> found, Func<string, string, string?> findExecutable)
    {
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in found)
        {
            var id = IdOf(record);
            var game = Data.Games.FirstOrDefault(item => item.Id == id) ??
                Data.Games.FirstOrDefault(item => !present.Contains(item.Id) && (SamePath(item.Root, record.Folder) ||
                    item.IsManual && item.Executable is { } picked && IsInside(record.Folder, picked)));
            if (game is null) Data.Games.Add(game = new() { Name = NameOf(record) });
            for (var index = 0; index < Data.Profiles.Count; index++)
                if (game.Id.Length > 0 && game.Id != id && Data.Profiles[index].GameId == game.Id) Data.Profiles[index] = Data.Profiles[index] with { GameId = id };
            present.Add(game.Id = id);
            (game.Store, game.StoreId) = (record.Store, record.StoreId);
            if (!game.NameEdited) game.Name = NameOf(record);
            // A choice survives a move of the library, but not the removal of the file.
            if (game.Executable is { } old && IsInside(game.Root, old) && !IsInside(record.Folder, old))
                game.Executable = Path.Combine(record.Folder, Path.GetRelativePath(game.Root, old));
            game.Root = record.Folder;
            if (game.Executable is { } known && File.Exists(known)) continue;
            game.ExecutableChosen = false;
            game.Executable = record.Executable is { } named && File.Exists(named) && !GameExecutable.IsAuxiliary(named)
                ? named : findExecutable(record.Folder, game.Name);
        }
        Data.Games.RemoveAll(game => !game.IsManual && !present.Contains(game.Id) && !game.HasUserData);
    }

    /// <summary>Adds the program the user picked, or updates the game that is already installed in that folder.</summary>
    internal LibraryGame Add(string root, string executable, string? name = null)
    {
        root = Path.TrimEndingDirectorySeparator(root);
        var game = Data.Games.FirstOrDefault(item => SamePath(item.Executable, executable)) ??
            Data.Games.FirstOrDefault(item => !item.IsManual && IsInside(item.Root, executable));
        if (game is null)
            Data.Games.Add(game = new()
            {
                Id = "manual:" + Guid.NewGuid().ToString("N"), Store = GameStore.Manual, Root = root,
                Name = name ?? GameExecutable.TitleOf(executable) ?? Path.GetFileNameWithoutExtension(executable),
            });
        game.Hidden = false;
        game.Executable = executable;
        game.ExecutableChosen = true;
        return game;
    }

    /// <summary>Only the entry goes away; the game and its files stay. A detected game would come back, so it is hidden instead.</summary>
    internal void Remove(LibraryGame game)
    {
        Data.Profiles.RemoveAll(profile => profile.GameId == game.Id);
        game.ProfileId = GameProfile.DefaultId;
        if (game.IsManual) Data.Games.Remove(game);
        else game.Hidden = true;
    }

    /// <summary>The global profile, or null while it is off.</summary>
    internal GameProfile? Global => Data.UseGlobalProfile ? Data.GlobalProfile ?? GameProfile.EmptyGlobal : null;

    /// <summary>
    /// What this game can use: first what applies when nothing was chosen for it, then the templates and its own profiles.
    /// With the global profile on, "change nothing" becomes a choice of its own.
    /// </summary>
    internal IReadOnlyList<GameProfile> ProfilesFor(LibraryGame game) =>
    [
        Global ?? GameProfile.Default, .. Global is not null || game.ProfileId == GameProfile.NothingId ? [GameProfile.Nothing] : Array.Empty<GameProfile>(),
        GameProfile.Performance, .. Data.Profiles.Where(profile => profile.GameId == game.Id),
    ];

    /// <summary>A choice made for the game replaces the global profile as a whole; the two are never mixed.</summary>
    internal GameProfile ProfileOf(LibraryGame game)
    {
        var profiles = ProfilesFor(game);
        return profiles.FirstOrDefault(profile => profile.Id == game.ProfileId) ?? profiles[0];
    }

    internal static string IdOf(StoreRecord record) => record.StoreId is { Length: > 0 } id
        ? $"{record.Store.ToString().ToLowerInvariant()}:{id}"
        : "folder:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(record.Folder.ToUpperInvariant())))[..24];

    private static string NameOf(StoreRecord record) => string.IsNullOrWhiteSpace(record.Name) ? Path.GetFileName(record.Folder) : record.Name.Trim();

    internal static bool SamePath(string? first, string? second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
    internal static bool IsInside(string root, string path) =>
        path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    internal static bool IsStoreId(GameStore store, string? id) => id is not null && store switch
    {
        GameStore.Steam or GameStore.Gog => NumericId().IsMatch(id),
        GameStore.Epic => EpicId().IsMatch(id),
        _ => false,
    };

    /// <summary>The address the store itself uses in its shortcuts, or null when the game starts from its executable.</summary>
    internal static Uri? LaunchAddress(LibraryGame game) => !IsStoreId(game.Store, game.StoreId) ? null : game.Store switch
    {
        GameStore.Steam => new($"steam://rungameid/{game.StoreId}"),
        GameStore.Epic => new($"com.epicgames.launcher://apps/{game.StoreId!.Replace(":", "%3A", StringComparison.Ordinal)}?action=launch&silent=true"),
        _ => null,
    };

    [GeneratedRegex(@"\A[0-9]{1,20}\z", RegexOptions.CultureInvariant)]
    private static partial Regex NumericId();
    [GeneratedRegex(@"\A[A-Za-z0-9._-]{1,80}:[A-Za-z0-9._-]{1,80}:[A-Za-z0-9._-]{1,80}\z", RegexOptions.CultureInvariant)]
    private static partial Regex EpicId();
}

/// <summary>Tells the program that runs a game apart from the setup, crash and launcher programs next to it.</summary>
internal static partial class GameExecutable
{
    private const int MaximumFolders = 200;
    private const int MaximumDepth = 4;

    internal static bool IsAuxiliary(string path) => Auxiliary().IsMatch(Path.GetFileNameWithoutExtension(path));

    /// <summary>
    /// Steam does not publish the executable in its manifests, so the game folder is read: bounded in depth and in number of
    /// folders, without following links. Returns null when nothing fits; the user picks the file then.
    /// </summary>
    internal static string? Find(string root, string name)
    {
        var best = (Score: 0L, Path: (string?)null);
        var pending = new Queue<(string Folder, int Depth)>([(root, 0)]);
        for (var visited = 0; visited < MaximumFolders && pending.TryDequeue(out var current); visited++)
        {
            try
            {
                foreach (var entry in new DirectoryInfo(current.Folder).EnumerateFileSystemInfos())
                {
                    if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    if (entry is FileInfo file)
                    {
                        if (!file.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) || IsAuxiliary(file.Name)) continue;
                        var score = Score(file, name, current.Depth);
                        if (score > best.Score) best = (score, file.FullName);
                    }
                    else if (current.Depth < MaximumDepth && !SupportFolder().IsMatch(entry.Name)) pending.Enqueue((entry.FullName, current.Depth + 1));
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return best.Path;
    }

    private static long Score(FileInfo file, string name, int depth)
    {
        var stem = Letters(Path.GetFileNameWithoutExtension(file.Name));
        var title = Letters(name);
        // Unreal games start through a small stub in the root; the "Shipping" program is the one that keeps running.
        var score = file.Name.Contains("-Shipping", StringComparison.OrdinalIgnoreCase) ? 4000L : 0;
        if (stem.Length > 2 && title.Length > 2 && (title.Contains(stem, StringComparison.Ordinal) || stem.Contains(title, StringComparison.Ordinal))) score += 2000;
        score += Math.Min(1000, file.Length >> 17);
        return Math.Max(1, score - depth * 150);
    }

    private static string Letters(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    internal static string? TitleOf(string executable)
    {
        try
        {
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(executable);
            return info.ProductName?.Trim() is { Length: > 1 and <= GameProfile.MaximumName } product ? product : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    [GeneratedRegex("unins|setup|install|redist|crash(report|handler|pad|sender|dump|$)|reporter|bugreport|launcher|updater|^update|patcher|^patch|helper|cefprocess|webengine|subprocess|touchup|cleanup|dxweb|dotnet|directx|physx|oalinst|" +
        "battleye|beservice|easyanticheat|^eac|bootstrap|config|settings|activation|register|benchmark|dedicatedserver|server$|editor|modkit|^7z|ffmpeg|^python",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Auxiliary();
    [GeneratedRegex("redist|^support$|^directx$|installer|^prereq|easyanticheat|battleye|^extras$|^docs?$|_data$|^mods?$|^dlc", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SupportFolder();
}
