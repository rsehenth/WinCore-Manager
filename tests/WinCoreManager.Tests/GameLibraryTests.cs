using System.IO;
using System.Text.Json;
using WinCoreManager.Services.GamingBoost;

namespace WinCoreManager.Tests;

/// <summary>Library, profiles and the shared profile file. Store records are fixtures in a disposable folder.</summary>
public sealed class GameLibraryTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WinCoreGameLibraryTests-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // ------------------------------------------------------------------ detection

    [Fact]
    public void Installed_games_come_from_store_records_with_their_own_identifiers()
    {
        var steam = Path.Combine(_root, "Steam", "steamapps");
        foreach (var (id, folder, name) in new[]
        {
            (33930, "Arma 2", "Arma 2: Operation Arrowhead"), (33900, "Arma 2", "Arma 2"),
            (228980, "Steamworks Shared", "Steamworks Common Redistributables"), (1493710, "Proton", "Proton Experimental"), (620, "Portal 2", "Portal 2"),
        })
        {
            Write(Path.Combine(steam, $"appmanifest_{id}.acf"), $"\"AppState\" {{ \"appid\" \"{id}\" \"name\" \"{name}\" \"installdir\" \"{folder}\" }}");
            Directory.CreateDirectory(Path.Combine(steam, "common", folder));
        }
        // A second Steam library on another drive, with one record that points outside of it and is not followed.
        var second = Path.Combine(_root, "Library");
        Write(Path.Combine(steam, "libraryfolders.vdf"), $"\"libraryfolders\" {{ \"1\" {{ \"path\" \"{second.Replace(@"\", @"\\")}\" }} }}");
        Write(Path.Combine(second, "steamapps", "appmanifest_70.acf"), "\"AppState\" { \"name\" \"Half-Life\" \"installdir\" \"Half-Life\" }");
        Directory.CreateDirectory(Path.Combine(second, "steamapps", "common", "Half-Life"));
        Write(Path.Combine(second, "steamapps", "appmanifest_80.acf"), "\"AppState\" { \"name\" \"Elsewhere\" \"installdir\" \"..\\..\\Elsewhere\" }");
        Folder("Elsewhere");
        var gog = Folder("GOG game");
        string? Gog(string value) => value switch { "path" => gog, "exe" => @"bin\game.exe", "gameName" => "A GOG game", _ => null };
        var epic = Folder("EpicGame");
        string Epic(string application, string main, string category) => JsonSerializer.Serialize(new
        {
            InstallLocation = epic.Replace('\\', '/'), AppName = application, MainGameAppName = main, CatalogNamespace = "ns", CatalogItemId = "item",
            DisplayName = "An Epic game", LaunchExecutable = "Bin/Game.exe", AppCategories = new[] { "public", category },
        });
        StoreRecord?[] records =
        [
            GameLocator.GogRecord("1207658924", Gog),
            GameLocator.GogRecord("1", value => value == "dependsOn" ? "1207658924" : Gog(value)),
            GameLocator.EpicRecord(Epic("App", "App", "games")), GameLocator.EpicRecord(Epic("Extra", "App", "games")), GameLocator.EpicRecord(Epic("Engine", "", "engines")),
            GameLocator.EpicRecord("{ not json"),
        ];
        var locator = new GameLocator { SteamRoots = () => [Path.Combine(_root, "Steam")], OtherRecords = () => records.OfType<StoreRecord>() };

        var found = locator.FindInstalled(CancellationToken.None);

        Assert.Equal(["epic:ns:item:App", "gog:1207658924", "steam:33900", "steam:620", "steam:70"], found.Select(GameLibrary.IdOf).Order(StringComparer.Ordinal));
        Assert.Equal(Path.Combine(epic, "Bin", "Game.exe"), found.Single(record => record.Store == GameStore.Epic).Executable);
        Assert.Equal(Path.Combine(gog, "bin", "game.exe"), found.Single(record => record.Store == GameStore.Gog).Executable);
    }

    [Fact]
    public void Game_program_is_told_apart_from_its_launcher_and_tools()
    {
        var game = Folder("Great Game");
        Write(Path.Combine(game, "GreatGame.exe"), "stub");
        Write(Path.Combine(game, "GreatGameLauncher.exe"), new string('x', 400_000));
        Write(Path.Combine(game, "unins000.exe"), new string('x', 400_000));
        Write(Path.Combine(game, "_CommonRedist", "GreatGame.exe"), new string('x', 400_000));
        Assert.Equal(Path.Combine(game, "GreatGame.exe"), GameExecutable.Find(game, "Great Game"));

        var shipping = Path.Combine(game, "Great", "Binaries", "Win64", "Great-Win64-Shipping.exe");
        Write(shipping, "the real one");
        Assert.Equal(shipping, GameExecutable.Find(game, "Great Game"));
        Assert.Null(GameExecutable.Find(Folder("No program"), "No program"));
    }

    // ------------------------------------------------------------------ library

    [Fact]
    public void Choices_of_the_user_survive_new_detections_a_move_and_a_restart()
    {
        var first = Game("LibraryA", "One");
        var library = new GameLibrary(_root);
        library.Merge([Steam(first, "10", "One")], Find);
        var game = Assert.Single(library.Data.Games);
        game.Name = "My title";
        game.NameEdited = true;
        game.Executable = Path.Combine(first, "other.exe");
        game.ExecutableChosen = true;
        Write(game.Executable, "exe");
        library.Data.Profiles.Add(Profile("p", game.Id));
        game.ProfileId = "p";
        Assert.True(library.Save());

        // Steam moved the game to another drive.
        var moved = Game("LibraryB", "One");
        Write(Path.Combine(moved, "other.exe"), "exe");
        library = new GameLibrary(_root);
        library.Merge([Steam(moved, "10", "One")], Find);
        game = Assert.Single(library.Data.Games);
        Assert.Equal(("steam:10", "My title", Path.Combine(moved, "other.exe"), "p"), (game.Id, game.Name, game.Executable, library.ProfileOf(game).Id));

        // Removed from the list: it does not come back with the next search, only when the user adds it.
        library.Remove(game);
        library.Merge([Steam(moved, "10", "One")], Find);
        Assert.Empty(library.Visible);
        Assert.Empty(library.Data.Profiles);
        Assert.Same(game, library.Add(moved, Path.Combine(moved, "One.exe")));
        Assert.Single(library.Visible);
        Assert.True(File.Exists(Path.Combine(moved, "One.exe")));
    }

    [Fact]
    public void Global_profile_reaches_only_games_without_a_choice_and_never_mixes_with_one()
    {
        var library = new GameLibrary(_root);
        LibraryGame Add(string name, string profile)
        {
            var folder = Game("Manual", name);
            var added = library.Add(folder, Path.Combine(folder, name + ".exe"));
            added.ProfileId = profile;
            return added;
        }
        var free = Add("Free", GameProfile.DefaultId);
        var chosen = Add("Chosen", "p");
        var left = Add("Left", GameProfile.NothingId);
        var ready = Add("Ready", GameProfile.PerformanceId);
        var own = Profile("p", chosen.Id) with { Priority = GamePriority.Unchanged, CloseApps = [] };
        library.Data.Profiles.Add(own);
        library.Data.GlobalProfile = GameProfile.EmptyGlobal with { Priority = GamePriority.AboveNormal, CloseApps = ["chat.exe"] };

        // Prepared but off: every game stays as it was.
        Assert.Equal([GameProfile.DefaultId, "p", GameProfile.NothingId, GameProfile.PerformanceId], Applied());
        library.Data.UseGlobalProfile = true;
        Assert.True(library.Save());

        library = new GameLibrary(_root);
        Assert.Equal([GameProfile.GlobalId, "p", GameProfile.NothingId, GameProfile.PerformanceId], Applied());
        var global = library.ProfileOf(library.Data.Games[0]);
        Assert.Equal(GamePriority.AboveNormal, global.Priority);
        Assert.Equal(["chat.exe"], global.CloseApps);
        var replaced = library.ProfileOf(library.Data.Games[1]);
        Assert.Equal(GamePriority.Unchanged, replaced.Priority);
        Assert.Empty(replaced.CloseApps);
        Assert.Equal(GameProfile.DefaultId, library.Data.Games[0].ProfileId); // following is not written into the game

        library.Data.UseGlobalProfile = false;
        Assert.Equal([GameProfile.DefaultId, "p", GameProfile.NothingId, GameProfile.PerformanceId], Applied());

        string[] Applied() => library.Data.Games.Select(game => library.ProfileOf(game).Id).ToArray();
    }

    [Fact]
    public void Same_game_is_one_entry_and_same_name_is_not_enough()
    {
        var library = new GameLibrary(_root);
        var folder = Game("Manual", "Two");
        var manual = library.Add(folder, Path.Combine(folder, "Two.exe"));
        library.Data.Profiles.Add(Profile("p", manual.Id));
        Assert.Same(manual, library.Add(folder, Path.Combine(folder, "TWO.EXE")));

        // The store reports the same folder later: the entry gets the store identity and keeps its profile.
        library.Merge([Steam(folder, "20", "Two"), Steam(Game("Other", "Two"), "21", "Two")], Find);
        Assert.Equal(["steam:20", "steam:21"], library.Data.Games.Select(game => game.Id));
        Assert.Equal("steam:20", Assert.Single(library.Data.Profiles).GameId);

        // An uninstalled game without anything of the user leaves; the other stays because of what it holds.
        library.Data.Games[0].ProfileId = "p";
        library.Merge([], Find);
        Assert.Equal(["steam:20"], library.Data.Games.Select(game => game.Id));
    }

    [Fact]
    public void Library_of_a_later_version_is_not_overwritten_and_an_unreadable_one_is_kept()
    {
        var path = Path.Combine(_root, GameLibrary.FileName);
        const string later = """{"Schema":2,"Games":[]}""";
        File.WriteAllText(path, later);
        var library = new GameLibrary(_root);
        Assert.Equal("GamingBoost.Library.NewerFile", library.ProblemKey);
        Assert.False(library.Save());
        Assert.Equal(later, File.ReadAllText(path));

        File.WriteAllText(path, "{ broken");
        library = new GameLibrary(_root);
        Assert.Equal("GamingBoost.Library.Unreadable", library.ProblemKey);
        Assert.Equal("{ broken", File.ReadAllText(Assert.Single(Directory.GetFiles(_root, "*.unreadable"))));

        // Data another version of the same format has, such as the removed UnhobbleX options, is carried along and changes nothing.
        File.WriteAllText(path, """
            {"Schema":1,"Future":{"a":1},"UnhobbleXFolders":["C:\\G"],"Games":[{"Id":"steam:1","Name":"G","Store":"Steam","Root":"C:\\G","Fps":60}],
             "Profiles":[{"Id":"p","Name":"P","GameId":"steam:1","UnhobbleX":true,"Haptics":true},{"Id":"bad","Name":"P","GameId":"steam:1","CloseApps":["..\\x.exe"]}]}
            """);
        library = new GameLibrary(_root);
        Assert.True(Assert.Single(library.Data.Profiles) is { Id: "p", ChangesNothing: true });
        library.Save();
        var saved = File.ReadAllText(path);
        Assert.All(["\"Future\"", "\"Fps\"", "\"Haptics\""], name => Assert.Contains(name, saved));
    }

    [Theory]
    [InlineData("Steam", "620", "steam://rungameid/620")]
    [InlineData("Steam", "620/../x", null)]
    [InlineData("Epic", "ns:item:App", "com.epicgames.launcher://apps/ns%3Aitem%3AApp?action=launch&silent=true")]
    [InlineData("Epic", "ns:item:App?x=1", null)]
    [InlineData("Gog", "1207658924", null)]
    public void Store_address_is_built_only_from_a_valid_identifier(string store, string id, string? expected) =>
        Assert.Equal(expected, GameLibrary.LaunchAddress(new() { Store = Enum.Parse<GameStore>(store), StoreId = id })?.AbsoluteUri);

    // ------------------------------------------------------------------ profile file

    [Fact]
    public void Shared_profile_has_no_local_information_and_finds_the_game_on_another_pc()
    {
        var game = new LibraryGame { Id = "steam:620", Name = "Portal 2", Store = GameStore.Steam, StoreId = "620", Root = @"D:\Private\Me\Portal 2", Executable = @"D:\Private\Me\Portal 2\portal2.exe" };
        var profile = GameProfile.Performance with { Id = "secret-id", GameId = game.Id, CloseApps = ["app.exe"] };

        var text = ProfileFile.Export(profile, "Loud", game);
        Assert.All(["Private", "secret-id", Environment.UserName, Environment.MachineName], secret => Assert.DoesNotContain(secret, text));

        var imported = ProfileFile.Parse(text);
        Assert.Empty(imported.Ignored);
        Assert.Equal(("", "Loud", null), (imported.Profile.Id, imported.Profile.Name, imported.Profile.GameId));
        Assert.Equal((profile.PowerPlan, profile.Priority), (imported.Profile.PowerPlan, imported.Profile.Priority));
        Assert.Equal(["app.exe"], imported.Profile.CloseApps);

        LibraryGame[] elsewhere = [new() { Id = "x", Name = "Portal 2" }, new() { Id = "steam:620", Name = "Renamed", Store = GameStore.Steam, StoreId = "620" }];
        Assert.Equal("steam:620", ProfileFile.Match(imported.Game, elsewhere)?.Id);
        Assert.Null(ProfileFile.Match(imported.Game, [new() { Name = "Portal" }]));
    }

    [Fact]
    public void Shared_overlay_leaves_local_choices_behind_and_tolerates_unknown_values()
    {
        var game = new LibraryGame { Id = "steam:620", Name = "Portal 2", Store = GameStore.Steam, StoreId = "620" };
        var overlay = OverlaySettings.For(OverlayPreset.Neon) with { Accent = "#112233", Monitor = "LocalScreen", MeasureInSession = true };

        var text = ProfileFile.Export(GameProfile.Default with { Overlay = overlay }, "Neon", game);
        Assert.DoesNotContain("LocalScreen", text);
        var imported = ProfileFile.Parse(text).Profile.Overlay!;
        Assert.Equal((OverlayPreset.Neon, "#112233", "", false), (imported.Preset, imported.Accent, imported.Monitor, imported.MeasureInSession));

        var hand = ProfileFile.Parse("""
            {"format":"wincore-game-profile","version":2,"name":"P","game":{"name":"G","store":"manual"},"options":{},
             "overlay":{"preset":"hologram","accent":"red","opacity":9,"metrics":["fps","latency"],"measureInSession":true}}
            """).Profile.Overlay!;
        Assert.Equal((OverlayPreset.Performance, false), (hand.Preset, hand.MeasureInSession));
        Assert.Equal(OverlaySettings.For(OverlayPreset.Performance).Accent, hand.Accent);
        Assert.InRange(hand.Opacity, 0, 1);
        Assert.Equal([OverlayMetric.Fps], hand.Metrics);
    }

    [Theory]
    [InlineData("{", "NotJson")]
    [InlineData("""{"format":"wincore-game-profile","version":1,"name":"\ud800","game":{"name":"G","store":"steam"},"options":{}}""", "NotJson")]
    [InlineData("""{"format":"wincore-game-profile","version":1,"name":"P","\ud800":1,"game":{"name":"G","store":"steam"},"options":{}}""", "NotJson")]
    [InlineData("[]", "NotProfile")]
    [InlineData("""{"format":"other","version":1}""", "NotProfile")]
    [InlineData("""{"format":"wincore-game-profile","version":3}""", "Newer")]
    [InlineData("""{"format":"wincore-game-profile","version":0}""", "Field:version")]
    [InlineData("""{"format":"wincore-game-profile","version":1,"game":{"name":"G","store":"steam"},"options":{}}""", "Field:name")]
    [InlineData("""{"format":"wincore-game-profile","version":1,"name":"P","options":{}}""", "Field:game")]
    [InlineData("""{"format":"wincore-game-profile","version":1,"name":"P","game":{"name":"G","store":"99"},"options":{}}""", "Field:game.store")]
    [InlineData("""{"format":"wincore-game-profile","version":1,"name":"P","game":{"name":"G","store":"steam","storeId":"1 & calc"},"options":{}}""", "Field:game.storeId")]
    [InlineData("""{"format":"wincore-game-profile","version":1,"name":"P","game":{"name":"G","store":"steam"}}""", "Field:options")]
    [InlineData("""{"format":"wincore-game-profile","version":1,"name":"P","game":{"name":"G","store":"steam"},"options":{"priority":"realtime"}}""", "Field:options.priority")]
    [InlineData("""{"format":"wincore-game-profile","version":1,"name":"P","game":{"name":"G","store":"steam"},"options":{"powerPlan":"cmd"}}""", "Field:options.powerPlan")]
    [InlineData("""{"format":"wincore-game-profile","version":1,"name":"P","game":{"name":"G","store":"steam"},"options":{"closeApps":["C:\\x.exe"]}}""", "Field:options.closeApps")]
    [InlineData("""{"format":"wincore-game-profile","version":1,"name":"P","game":{"name":"G","store":"steam"},"options":{"closeApps":["x.exe /all"]}}""", "Field:options.closeApps")]
    public void Invalid_profile_is_refused_with_its_reason(string text, string reason)
    {
        var error = Assert.Throws<ProfileFormatException>(() => ProfileFile.Parse(text));
        Assert.Equal("GamingBoost.Import.Error." + reason, error.Field.Length == 0 ? error.ReasonKey : $"{error.ReasonKey}:{error.Field}");
    }

    [Fact]
    public void Unknown_fields_are_reported_and_never_become_part_of_the_profile()
    {
        var imported = ProfileFile.Parse("""
            {"format":"wincore-game-profile","version":1,"name":"P","command":"calc.exe","game":{"name":"G","store":"manual"},"options":{"registry":[1],"priority":"normal","unhobbleX":true}}
            """);
        Assert.Equal(["command", "options.registry", "options.unhobbleX"], imported.Ignored);
        Assert.Null(imported.Profile.Unknown);
        Assert.Equal(GamePriority.Normal, imported.Profile.Priority);
    }

    // ------------------------------------------------------------------ fixtures

    private static StoreRecord Steam(string folder, string id, string name) => new(folder, GameStore.Steam, id, name);
    private static string? Find(string folder, string name) => GameExecutable.Find(folder, name);
    private static GameProfile Profile(string id, string game) => new() { Id = id, Name = id, GameId = game };
    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    private string Game(string library, string name)
    {
        var folder = Folder(Path.Combine(library, name));
        Write(Path.Combine(folder, name + ".exe"), "exe");
        return folder;
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
