using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinCoreManager.Services.GamingBoost;

internal enum GamePriority { Unchanged, Normal, AboveNormal }

/// <summary>What one session may change. A profile is data: it names options WinCore Manager already knows and nothing else.</summary>
internal sealed record GameProfile
{
    internal const int MaximumName = 80;
    internal const int MaximumApps = 20;
    internal const string DefaultId = "default";
    internal const string PerformanceId = "performance";
    internal const string NothingId = "none";
    internal const string GlobalId = "global";
    internal static readonly Guid HighPerformancePlan = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

    internal static GameProfile Default { get; } = new() { Id = DefaultId, Name = "GamingBoost.Profile.Default" };
    internal static GameProfile Performance { get; } = new()
    {
        Id = PerformanceId, Name = "GamingBoost.Profile.Performance", PowerPlan = HighPerformancePlan, Priority = GamePriority.AboveNormal,
    };
    /// <summary>A game the user leaves out of the global profile. A version without a global profile reads it as Default, which is the same.</summary>
    internal static GameProfile Nothing { get; } = new() { Id = NothingId, Name = "GamingBoost.Profile.Nothing" };
    /// <summary>The global profile before the user fills it in: it changes nothing.</summary>
    internal static GameProfile EmptyGlobal { get; } = new() { Id = GlobalId, Name = "GamingBoost.Profile.Global" };

    public string Id { get; init; } = "";
    /// <summary>Text of the user, or a localization key when <see cref="IsNamedByApp"/>.</summary>
    public string Name { get; init; } = "";
    /// <summary>The only game that uses this profile, so editing it never changes another game.</summary>
    public string? GameId { get; init; }
    public Guid? PowerPlan { get; init; }
    [JsonConverter(typeof(JsonStringEnumConverter<GamePriority>))]
    public GamePriority Priority { get; init; }
    /// <summary>File names of programs the user chose to close before playing.</summary>
    public IReadOnlyList<string> CloseApps { get; init; } = [];
    /// <summary>The overlay of this game; null follows the default of the library. It changes nothing in Windows.</summary>
    public OverlaySettings? Overlay { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; init; }

    /// <summary>Read-only: it can be used and copied, not changed.</summary>
    [JsonIgnore] internal bool IsTemplate => Id is DefaultId or PerformanceId or NothingId;
    [JsonIgnore] internal bool IsNamedByApp => IsTemplate || Id == GlobalId;
    [JsonIgnore] internal bool ChangesNothing => PowerPlan is null && Priority == GamePriority.Unchanged && CloseApps.Count == 0;
    [JsonIgnore] internal bool IsValid => Id.Length > 0 && !IsNamedByApp && IsName(Name) && GameId is { Length: > 0 } && HasValidOptions;
    [JsonIgnore] internal bool HasValidOptions => Enum.IsDefined(Priority) &&
        PowerPlan != Guid.Empty && CloseApps is not null && CloseApps.Count <= MaximumApps && CloseApps.All(IsAppName);

    internal static bool IsName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= MaximumName && !name.Any(char.IsControl);

    /// <summary>A bare program name: no folder, argument, wildcard or script.</summary>
    internal static bool IsAppName(string? name) => name is { Length: > 4 and <= 100 } && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
        name == name.Trim() && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    internal static string UniqueName(string name, IEnumerable<string> taken)
    {
        var used = taken.ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        if (!used.Contains(name)) return name;
        for (var number = 2; ; number++)
        {
            var suffix = $" ({number})";
            var candidate = name[..Math.Min(name.Length, MaximumName - suffix.Length)] + suffix;
            if (!used.Contains(candidate)) return candidate;
        }
    }
}

/// <summary>Which game a shared profile was made for. It has no path and no local identifier.</summary>
internal sealed record ProfileGame(string Name, GameStore Store, string? StoreId, string? Executable);

/// <summary>A profile read from a file, not yet used or saved. Ignored lists the fields this version does not know.</summary>
internal sealed record ImportedProfile(GameProfile Profile, ProfileGame Game, IReadOnlyList<string> Ignored);

/// <summary>A profile file that was refused. ReasonKey explains it; Field names the offending part.</summary>
internal sealed class ProfileFormatException(string reasonKey, string field = "") : Exception(reasonKey)
{
    internal string ReasonKey { get; } = reasonKey;
    internal string Field { get; } = field;
}

/// <summary>The portable profile file documented in docs/GAMING-BOOST.md.</summary>
internal static class ProfileFile
{
    internal const string Format = "wincore-game-profile";
    /// <summary>Version 2 adds the overlay section. A profile without one is still written as version 1.</summary>
    internal const int Version = 2;
    private static readonly JsonSerializerOptions OverlayJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
    internal const int MaximumBytes = 64 * 1024;

    internal static string Export(GameProfile profile, string name, LibraryGame game)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new() { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteString("format", Format);
            json.WriteNumber("version", profile.Overlay is null ? 1 : Version);
            json.WriteString("name", name);
            json.WriteStartObject("game");
            json.WriteString("name", game.Name);
            json.WriteString("store", game.Store.ToString().ToLowerInvariant());
            if (GameLibrary.IsStoreId(game.Store, game.StoreId)) json.WriteString("storeId", game.StoreId);
            if (game.Executable is { } executable) json.WriteString("executable", Path.GetFileName(executable));
            json.WriteEndObject();
            json.WriteStartObject("options");
            if (profile.PowerPlan is { } plan) json.WriteString("powerPlan", plan);
            json.WriteString("priority", Name(profile.Priority));
            json.WriteStartArray("closeApps");
            foreach (var app in profile.CloseApps) json.WriteStringValue(app);
            json.WriteEndArray();
            json.WriteEndObject();
            if (profile.Overlay is { } overlay) WriteOverlay(json, overlay);
            json.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    // The monitor name belongs to this computer, and measuring may ask for administrator permission: neither travels.
    private static void WriteOverlay(Utf8JsonWriter json, OverlaySettings overlay)
    {
        json.WriteStartObject("overlay");
        foreach (var property in JsonSerializer.SerializeToElement(overlay with { Unknown = null }, OverlayJson).EnumerateObject())
            if (property.Name is not ("monitor" or "measureInSession")) property.WriteTo(json);
        json.WriteEndObject();
    }

    private static OverlaySettings? ReadOverlay(JsonElement root, List<string> ignored)
    {
        if (!root.TryGetProperty("overlay", out var section) || section.ValueKind == JsonValueKind.Null) return null;
        if (section.ValueKind != JsonValueKind.Object) throw Invalid("overlay");
        OverlaySettings overlay;
        try { overlay = section.Deserialize<OverlaySettings>(OverlayJson) ?? throw Invalid("overlay"); }
        catch (JsonException) { throw Invalid("overlay"); }
        ignored.AddRange((overlay.Unknown?.Keys ?? Enumerable.Empty<string>()).Select(name => "overlay." + (name.Length > 40 ? name[..40] + "…" : name)));
        return (overlay with { Monitor = "", MeasureInSession = false, Unknown = null }).Normalized();
    }

    internal static ImportedProfile Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaximumBytes) throw new ProfileFormatException("GamingBoost.Import.Error.TooLarge");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>Accepts only known fields with allowed values. Anything else is refused or, for unknown fields, reported and dropped.</summary>
    internal static ImportedProfile Parse(string text)
    {
        // Valid JSON can still hold escapes that are no text, such as half of a surrogate pair; .NET reports them only when they are read.
        try { return ParseFields(text); }
        catch (InvalidOperationException) { throw new ProfileFormatException("GamingBoost.Import.Error.NotJson"); }
    }

    private static ImportedProfile ParseFields(string text)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(text, new() { MaxDepth = 8, AllowDuplicateProperties = false }); }
        catch (JsonException) { throw new ProfileFormatException("GamingBoost.Import.Error.NotJson"); }
        using (document)
        {
            var ignored = new List<string>();
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "format", 40) != Format) throw new ProfileFormatException("GamingBoost.Import.Error.NotProfile");
            if (!root.TryGetProperty("version", out var number) || number.ValueKind != JsonValueKind.Number || !number.TryGetInt32(out var version) || version < 1)
                throw Invalid("version");
            if (version > Version) throw new ProfileFormatException("GamingBoost.Import.Error.Newer");
            Note(root, "", version == 1 ? ["format", "version", "name", "game", "options"] : ["format", "version", "name", "game", "options", "overlay"]);
            var overlay = version == 1 ? null : ReadOverlay(root, ignored);

            var name = Text(root, "name", GameProfile.MaximumName);
            if (!GameProfile.IsName(name)) throw Invalid("name");

            var game = Section(root, "game");
            Note(game, "game.", ["name", "store", "storeId", "executable"]);
            var gameName = Text(game, "name", 200);
            if (string.IsNullOrWhiteSpace(gameName) || gameName.Any(char.IsControl)) throw Invalid("game.name");
            if (!Enum.TryParse<GameStore>(Text(game, "store", 20), ignoreCase: true, out var store) || !Enum.IsDefined(store)) throw Invalid("game.store");
            var storeId = Text(game, "storeId", 260);
            if (storeId is not null && !GameLibrary.IsStoreId(store, storeId)) throw Invalid("game.storeId");
            var executable = Text(game, "executable", 100);
            if (executable is not null && !GameProfile.IsAppName(executable)) throw Invalid("game.executable");

            var options = Section(root, "options");
            Note(options, "options.", ["powerPlan", "priority", "closeApps"]);
            Guid? plan = null;
            if (Text(options, "powerPlan", 40) is { } planText)
                plan = Guid.TryParseExact(planText, "D", out var parsed) && parsed != Guid.Empty ? parsed : throw Invalid("options.powerPlan");
            var priority = Text(options, "priority", 20) switch
            {
                null or "unchanged" => GamePriority.Unchanged,
                "normal" => GamePriority.Normal,
                "aboveNormal" => GamePriority.AboveNormal,
                _ => throw Invalid("options.priority"),
            };
            var apps = new List<string>();
            if (options.TryGetProperty("closeApps", out var list))
            {
                if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > GameProfile.MaximumApps) throw Invalid("options.closeApps");
                foreach (var item in list.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } app || !GameProfile.IsAppName(app)) throw Invalid("options.closeApps");
                    if (!apps.Contains(app, StringComparer.OrdinalIgnoreCase)) apps.Add(app);
                }
            }

            return new(new() { Name = name!.Trim(), PowerPlan = plan, Priority = priority, CloseApps = apps, Overlay = overlay },
                new(gameName.Trim(), store, storeId, executable), ignored);

            void Note(JsonElement element, string prefix, string[] known) => ignored.AddRange(element.EnumerateObject()
                .Where(property => !known.Contains(property.Name, StringComparer.Ordinal))
                .Select(property => prefix + (property.Name.Length > 40 ? property.Name[..40] + "…" : property.Name)));
        }
    }

    /// <summary>The installed game a shared profile belongs to: same store identifier, or the same executable and name.</summary>
    internal static LibraryGame? Match(ProfileGame wanted, IEnumerable<LibraryGame> games)
    {
        var installed = games.ToArray();
        return installed.FirstOrDefault(game => wanted.StoreId is not null && game.Store == wanted.Store && game.StoreId == wanted.StoreId) ??
            installed.FirstOrDefault(game => string.Equals(game.Name, wanted.Name, StringComparison.OrdinalIgnoreCase) &&
                (wanted.Executable is null || string.Equals(Path.GetFileName(game.Executable), wanted.Executable, StringComparison.OrdinalIgnoreCase)));
    }

    private static string Name(GamePriority priority) => priority switch
    {
        GamePriority.Normal => "normal",
        GamePriority.AboveNormal => "aboveNormal",
        _ => "unchanged",
    };

    private static ProfileFormatException Invalid(string field) => new("GamingBoost.Import.Error.Field", field);

    private static JsonElement Section(JsonElement root, string name) =>
        root.TryGetProperty(name, out var section) && section.ValueKind == JsonValueKind.Object ? section : throw Invalid(name);

    private static string? Text(JsonElement element, string name, int maximum)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind == JsonValueKind.String && value.GetString() is { } text && text.Length <= maximum ? text : throw Invalid(name);
    }
}
