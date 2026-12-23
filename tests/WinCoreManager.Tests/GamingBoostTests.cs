using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.GamingBoost;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

/// <summary>
/// Disposable game folders with fake libraries. No real game, store library, NVIDIA file or registry value is touched,
/// so these tests prove file handling and states, not compatibility or performance in a real game.
/// </summary>
public sealed class GamingBoostTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WinCoreGamingBoostTests-").FullName;

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    // ------------------------------------------------------------------ component

    [Fact]
    public void Distributed_loader_is_the_audited_release()
    {
        Assert.Equal(UnhobbleXComponent.LoaderSha256, GameFiles.Sha256(UnhobbleXComponent.DefaultLoaderPath));
        Assert.True(GameFiles.IsX86(UnhobbleXComponent.DefaultLoaderPath));
        Assert.True(GameFiles.Contains(UnhobbleXComponent.DefaultLoaderPath, "physx_loader attach"u8));
    }

    [Theory]
    [InlineData("borderlands2", 20, 12, 8)]
    [InlineData("borderlands2", 16, 8, 12)]
    [InlineData("metro2033", 20, 12, 12)]
    [InlineData("metro2033", 4, 4, 4)]
    [InlineData("borderlands2", 1, 1, 2)]
    public void Default_threads_follow_upstream(string id, int logical, int physical, int expected) =>
        Assert.Equal(expected, UnhobbleXCatalog.DefaultThreads(UnhobbleXCatalog.Games.Single(game => game.Id == id), logical, physical));

    // ------------------------------------------------------------------ detection

    [Fact]
    public void Detection_reads_store_records_and_tells_the_remaster_apart()
    {
        var steam = Path.Combine(_root, "Steam");
        var library = Path.Combine(_root, "Library");
        Write(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), $"\"libraryfolders\" {{ \"1\" {{ \"path\" \"{library.Replace(@"\", @"\\")}\" }} }}");
        Write(Path.Combine(library, "steamapps", "appmanifest_43110.acf"), "\"AppState\" { \"installdir\" \"Renamed Metro\" }");
        Write(Path.Combine(library, "steamapps", "common", "Renamed Metro", "metro2033.exe"), "exe");
        Write(Path.Combine(library, "steamapps", "appmanifest_286690.acf"), "\"AppState\" { \"installdir\" \"Metro 2033 Redux\" }");
        Write(Path.Combine(library, "steamapps", "common", "Metro 2033 Redux", "metro.exe"), "exe");
        // A record that points outside the library is not followed.
        Write(Path.Combine(library, "steamapps", "appmanifest_49520.acf"), "\"AppState\" { \"installdir\" \"..\\\\..\\\\Elsewhere\" }");
        Write(Path.Combine(_root, "Elsewhere", "Binaries", "Win32", "Borderlands2.exe"), "exe");
        var gog = Path.Combine(_root, "GOG", "Mafia II");
        Write(Path.Combine(gog, "pc", "mafia2.exe"), "exe");
        var locator = new GameLocator
        {
            SteamRoots = () => [steam],
            // The same folder reported by two sources is one installation.
            OtherRecords = () => [new(gog, GameStore.Gog), new(gog, GameStore.Unknown), new(Path.Combine(_root, "missing"), GameStore.Unknown)],
        };

        var found = locator.Find([], locator.ReadOthers(), CancellationToken.None).ToArray();

        Assert.Equal(3, found.Length);
        Assert.Equal("Metro 2033 Redux", Assert.Single(found, item => item.Incompatible is not null).Incompatible!.Name);
        Assert.Equal((Path.Combine(library, "steamapps", "common", "Renamed Metro"), GameStore.Steam),
            found.Where(item => item.Game?.Id == "metro2033").Select(item => (item.Directory, item.Store)).Single());
        Assert.Equal((Path.Combine(gog, "pc"), GameStore.Gog),
            found.Where(item => item.Game?.Id == "mafia2").Select(item => (item.Directory, item.Store)).Single());
        Assert.Equal(GameState.Incompatible, Integration().Inspect(found.Single(item => item.Incompatible is not null)).State);
    }

    [Fact]
    public void Manual_folder_may_be_the_game_root_or_the_executable_folder()
    {
        var binaries = Path.Combine(_root, "BL2", "Binaries", "Win32");
        Write(Path.Combine(binaries, "Borderlands2.exe"), "exe");

        Assert.Equal(binaries, GameLocator.Identify(Path.Combine(_root, "BL2"))?.Directory);
        Assert.Equal(binaries, GameLocator.Identify(binaries)?.Directory);
        Assert.Null(GameLocator.Identify(_root));
        Assert.Null(GameLocator.Identify("relative"));
    }

    // ------------------------------------------------------------------ compatibility

    [Fact]
    public void Compatibility_needs_the_exact_core_and_missing_information_is_not_incompatibility()
    {
        var game = Game();
        Assert.Equal(GameState.Compatible, Integration().Inspect(game).State);

        var core = Path.Combine(game.Directory, "PhysXCore.dll");
        File.WriteAllText(core, "CORE-original-build");
        Assert.Equal((GameState.Unconfirmed, "GamingBoost.Reason.AlteredCore"), State(game));
        File.WriteAllText(core, "some other build of another size");
        Assert.Equal((GameState.Incompatible, "GamingBoost.Reason.UnknownCore"), State(game));
        File.Delete(core);
        Assert.Equal((GameState.Unconfirmed, "GamingBoost.Reason.MissingFile"), State(game));

        File.Copy(Path.Combine(Environment.SystemDirectory, "find.exe"), Path.Combine(game.Directory, game.Game!.Executable), overwrite: true);
        Assert.Equal((GameState.Incompatible, "GamingBoost.Reason.OtherEdition"), State(game));
    }

    [Fact]
    public void Copy_installed_by_another_program_is_reported_and_left_alone()
    {
        var game = Game();
        File.WriteAllText(Path.Combine(game.Directory, "PhysXLoader.dll"), "MZ physx_loader attach other build");
        var before = Snapshot(game);

        Assert.Equal(GameState.ActiveOutsideWinCore, Integration().Inspect(game).State);
        Assert.Empty(Integration().Restore(game));
        Assert.Equal(before, Snapshot(game));
    }

    // ------------------------------------------------------------------ activation and restore

    [Fact]
    public async Task Activation_uses_the_exact_mode_and_restore_returns_the_folder_to_its_first_state()
    {
        var game = Game();
        Write(Path.Combine(game.Directory, "par_nokeys.txt"), "from the user");
        File.SetAttributes(Path.Combine(game.Directory, "PhysXLoader.dll"), FileAttributes.ReadOnly);
        var before = Snapshot(game);
        var integration = Integration();

        await integration.ApplyAsync(game);
        await integration.ApplyAsync(game);

        Assert.Equal(GameState.Active, integration.Inspect(game).State);
        Assert.Equal("LOADER", Read(game, "PhysXLoader.dll")[..6]);
        Assert.Equal("NVIDIA original loader", Read(game, UnhobbleXIntegration.LoaderBackupName));
        Assert.Equal("8", Read(game, "physx_par.txt"));
        Assert.Equal("off popup=off", Read(game, "par_overlay.txt"));
        Assert.Equal("", Read(game, "par_nokeys.txt"));
        Assert.False(File.Exists(Path.Combine(game.Directory, "par_allow280.txt")));

        // Files the loader writes while the game runs belong to the activation too.
        Write(Path.Combine(game.Directory, "physx_loader.log"), LoaderLog);
        Write(Path.Combine(game.Directory, "unhobblex_working.txt"), "1 2026-12-23 10:00 game 1");
        Assert.NotNull(integration.Inspect(game).ParallelWorkSeen);

        Assert.Empty(integration.Restore(game));
        Assert.Empty(integration.Restore(game));
        Assert.Equal(before, Snapshot(game));
        Assert.True(File.GetAttributes(Path.Combine(game.Directory, "PhysXLoader.dll")).HasFlag(FileAttributes.ReadOnly));
    }

    [Fact]
    public async Task Interruption_at_any_replacement_is_detected_and_recovered()
    {
        for (var step = 1; step <= 4; step++)
        {
            var game = Game($"interrupted-{step}");
            var before = Snapshot(game);
            var moves = 0;
            var interrupted = Integration(move: (source, target) =>
            {
                if (++moves == step) throw new InvalidOperationException("process ended");
                File.Move(source, target, overwrite: true);
            });

            await Assert.ThrowsAsync<InvalidOperationException>(() => interrupted.ApplyAsync(game));

            Assert.Equal(GameState.RecoveryNeeded, Integration().Inspect(game).State);
            await Assert.ThrowsAsync<GamingBoostException>(() => Integration().ApplyAsync(game));
            Assert.Empty(Integration().Restore(game));
            Assert.Equal(before, Snapshot(game));
            Assert.Equal(GameState.Compatible, Integration().Inspect(game).State);
        }
    }

    [Fact]
    public async Task Refused_file_rolls_back_and_an_interrupted_restore_can_be_repeated()
    {
        var game = Game();
        var before = Snapshot(game);
        using (new FileStream(Path.Combine(game.Directory, "PhysXLoader.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var error = await Assert.ThrowsAsync<GamingBoostException>(() => Integration().ApplyAsync(game));
            Assert.Equal("GamingBoost.Error.FileRefused", error.ReasonKey);
        }
        Assert.Equal(before, Snapshot(game));

        await Integration().ApplyAsync(game);
        var stopping = Integration(move: (_, _) => throw new InvalidOperationException("process ended"));
        Assert.Throws<InvalidOperationException>(() => stopping.Restore(game));
        Assert.Equal(GameState.RecoveryNeeded, Integration().Inspect(game).State);
        Assert.Empty(Integration().Restore(game));
        Assert.Equal(before, Snapshot(game));
    }

    [Fact]
    public async Task Mod_is_announced_and_returns_and_a_game_update_is_never_overwritten()
    {
        var game = Game();
        var loader = Path.Combine(game.Directory, "PhysXLoader.dll");
        Assert.True(Integration().Inspect(game).ThirdPartyLoader);

        await Integration().ApplyAsync(game);
        File.WriteAllText(loader, "loader of a newer game version");
        var changed = Integration().Inspect(game);
        Assert.Equal((GameState.RecoveryNeeded, "GamingBoost.Reason.ChangedOutside", "PhysXLoader.dll"), (changed.State, changed.ReasonKey, changed.Subject));

        Assert.Equal(["PhysXLoader.dll"], Integration().Restore(game));
        Assert.Equal("loader of a newer game version", File.ReadAllText(loader));
        Assert.Equal("NVIDIA original loader", Read(game, UnhobbleXIntegration.LoaderBackupName));
        Assert.False(File.Exists(Path.Combine(game.Directory, "physx_par.txt")));

        // The next activation keeps the older copy and backs up the current file.
        await Integration().ApplyAsync(game);
        Assert.Equal("loader of a newer game version", Read(game, UnhobbleXIntegration.LoaderBackupName));
        Assert.Equal("NVIDIA original loader", File.ReadAllText(Assert.Single(
            Directory.GetFiles(Path.Combine(game.Directory, UnhobbleXIntegration.WorkFolder, "previous")))));
        Assert.Empty(Integration().Restore(game));
        Assert.Equal("loader of a newer game version", File.ReadAllText(loader));
    }

    [Fact]
    public async Task File_the_loader_did_not_write_is_kept_and_reported()
    {
        var game = Game();
        await Integration().ApplyAsync(game);
        var log = Path.Combine(game.Directory, "physx_loader.log");
        Write(log, "notes of another program");

        Assert.Equal(["physx_loader.log"], Integration().Restore(game));
        Assert.Equal("notes of another program", File.ReadAllText(log));
        Assert.Equal("NVIDIA original loader", Read(game, "PhysXLoader.dll"));
    }

    [Fact]
    public async Task Administrator_rights_are_the_last_resort_and_pin_the_folder_they_write_to()
    {
        var game = Game("elevated");
        var before = Snapshot(game);
        var elsewhere = Path.Combine(_root, "elsewhere");
        var moves = 0;
        // The game folder cannot be swapped for another one between the check and the write.
        var elevated = Integration(elevated: true, move: (source, target) =>
        {
            moves++;
            Assert.ThrowsAny<IOException>(() => Directory.Move(game.Directory, elsewhere));
            Assert.ThrowsAny<IOException>(() => Directory.Move(_root, _root + "-moved"));
            File.Move(source, target, overwrite: true);
        });
        await elevated.ApplyAsync(game);
        Assert.Equal(GameState.Active, elevated.Inspect(game).State);
        Assert.Empty(elevated.Restore(game));
        Assert.True(moves > 0);
        Assert.Equal(before, Snapshot(game));
        // Nothing stays held afterwards.
        Directory.Move(game.Directory, elsewhere);
        Directory.Move(elsewhere, game.Directory);

        // A link planted where WinCore keeps its files is refused, and what it points to is not touched.
        var target = Directory.CreateDirectory(Path.Combine(_root, "target")).FullName;
        Write(Path.Combine(target, "keep.txt"), "keep");
        using (var junction = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
            $"/c mklink /J \"{Path.Combine(game.Directory, UnhobbleXIntegration.WorkFolder)}\" \"{target}\"") { CreateNoWindow = true })!) await junction.WaitForExitAsync();
        Assert.Equal("GamingBoost.Error.Link", (await Assert.ThrowsAsync<GamingBoostException>(
            () => Integration(elevated: true).ApplyAsync(game))).ReasonKey);
        Assert.Equal(["keep.txt"], Directory.GetFileSystemEntries(target).Select(path => Path.GetFileName(path)!));
        Directory.Delete(Path.Combine(game.Directory, UnhobbleXIntegration.WorkFolder));
    }

    [Fact]
    public async Task Elevated_change_runs_with_the_rights_of_the_user_when_they_are_enough()
    {
        var game = Game();
        var before = Snapshot(game);
        var impersonated = new List<bool>();
        var integration = Integration(elevated: true, asUser: true, move: (source, target) =>
        {
            using var current = WindowsIdentity.GetCurrent(ifImpersonating: true);
            impersonated.Add(current is not null);
            File.Move(source, target, overwrite: true);
        });

        await integration.ApplyAsync(game);
        Assert.Empty(integration.Restore(game));

        Assert.NotEmpty(impersonated);
        Assert.All(impersonated, Assert.True);
        Assert.Equal(before, Snapshot(game));
    }

    [Fact]
    public async Task Damaged_backup_is_never_written_over_the_game()
    {
        var game = Game();
        await Integration().ApplyAsync(game);
        File.WriteAllText(Path.Combine(game.Directory, UnhobbleXIntegration.LoaderBackupName), "damaged");

        Assert.Equal("GamingBoost.Error.BackupMissing", Assert.Throws<GamingBoostException>(() => Integration().Restore(game)).ReasonKey);
        Assert.Equal("LOADER", Read(game, "PhysXLoader.dll")[..6]);

        // The store put its own file back: only what WinCore added is removed.
        File.WriteAllText(Path.Combine(game.Directory, "PhysXLoader.dll"), "NVIDIA original loader");
        Assert.Empty(Integration().Restore(game));
        Assert.Equal("NVIDIA original loader", Read(game, "PhysXLoader.dll"));
    }

    [Fact]
    public async Task Refusals_change_nothing()
    {
        var game = Game();
        var before = Snapshot(game);

        Assert.Equal("GamingBoost.Error.Running", (await Assert.ThrowsAsync<GamingBoostException>(
            () => Integration(running: true).ApplyAsync(game))).ReasonKey);
        Assert.Equal("GamingBoost.Error.Component", (await Assert.ThrowsAsync<GamingBoostException>(
            () => Integration(loaderHash: new string('0', 64)).ApplyAsync(game))).ReasonKey);
        Assert.Equal(before, Snapshot(game));

        var folder = new DirectoryInfo(game.Directory);
        var rule = new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null),
            FileSystemRights.CreateDirectories, AccessControlType.Deny);
        var access = folder.GetAccessControl();
        access.AddAccessRule(rule);
        folder.SetAccessControl(access);
        try
        {
            var refused = await Assert.ThrowsAsync<GamingBoostException>(() => Integration().ApplyAsync(game));
            Assert.Equal(!Environment.IsPrivilegedProcess, refused.NeedsAdministrator);
        }
        finally
        {
            access.RemoveAccessRule(rule);
            folder.SetAccessControl(access);
        }
        Assert.Equal(before, Snapshot(game));
    }

    [Fact]
    public async Task Tampered_manifest_cannot_reach_files_outside_the_integration()
    {
        var game = Game();
        await Integration().ApplyAsync(game);
        var victim = Path.Combine(_root, "victim.txt");
        Write(victim, "keep");
        var manifest = Path.Combine(game.Directory, UnhobbleXIntegration.WorkFolder, "manifest.json");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("physx_loader.log", @"..\\victim.txt"));

        Assert.Equal(GameState.Failed, Integration().Inspect(game).State);
        Assert.Throws<GamingBoostException>(() => Integration().Restore(game));
        Assert.Equal("keep", File.ReadAllText(victim));
    }

    [Fact]
    public async Task Physx_files_come_only_from_a_recognized_installer_of_the_game()
    {
        var core = Encoding.ASCII.GetBytes("bundled core");
        var installer = Encoding.ASCII.GetBytes("HEAD" + "package bytes" + "TAIL");
        var game = Game();
        File.Delete(Path.Combine(game.Directory, "PhysXCore.dll"));
        File.WriteAllBytes(Path.Combine(game.Directory, "physx-setup.exe"), installer);
        var bundle = new BundledPhysX("physx-setup.exe", installer.Length, 4, 13, new("2.8.4.1", core.Length, Crc(core), true), Hash(installer));
        game = game with { Game = game.Game! with { LocalCoreOnly = false, Bundled = bundle } };
        var before = Snapshot(game);
        string? package = null;
        var runtime = Runtime(unpack: (msi, destination) =>
        {
            package = File.ReadAllText(msi);
            Write(Path.Combine(destination, "Engine", "v2.8.3", "PhysXCore.dll"), "another version");
            Write(Path.Combine(destination, "Engine", "v2.8.4", "PhysXCore.dll"), "bundled core");
            Write(Path.Combine(destination, "Engine", "v2.8.4", "PhysXCooking.dll"), "cooking");
            Write(Path.Combine(destination, "Common", "cudart32_30_9.dll"), "cuda");
            Write(Path.Combine(destination, "Common", "cudart64_30_9.dll"), "cuda 64");
            return Task.CompletedTask;
        });

        await Integration(runtime: runtime).ApplyAsync(game);

        Assert.Equal("package bytes", package);
        var pinned = Path.Combine(game.Directory, "UnhobbleX_PhysX", "v2.8.4");
        Assert.Equal(["PhysXCooking.dll", "PhysXCore.dll", "cudart32_30_9.dll"],
            Directory.GetFiles(pinned).Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal));
        Assert.Equal(GameState.Active, Integration(runtime: runtime).Inspect(game).State);
        Assert.Empty(Integration(runtime: runtime).Restore(game));
        Assert.Equal(before, Snapshot(game));

        // Same size, other content and no NVIDIA signature: ignored, and without a runtime nothing is confirmed.
        installer[^1]++;
        File.WriteAllBytes(Path.Combine(game.Directory, "physx-setup.exe"), installer);
        Assert.Equal((GameState.Unconfirmed, "GamingBoost.Reason.RuntimeMissing"), State(game));
    }

    // ------------------------------------------------------------------ page

    [Fact]
    public Task Page_detects_once_asks_before_changing_and_records_the_result() => WpfTestThread.Run(async () =>
    {
        var folder = Path.Combine(_root, "BL2", "Binaries", "Win32");
        Write(Path.Combine(folder, "Borderlands2.exe"), "not a program");
        var settings = new TestSettings();
        var history = new FakeHistoryService();
        var searches = 0;
        var page = new GamingBoostViewModel(settings, history, new NoNavigation(),
            new GameLocator { SteamRoots = () => { searches++; return []; }, OtherRecords = () => [] }, Runtime(), Integration(), new FakeGamingSystem());
        page.Open();
        await page.Opening!;
        var first = searches;
        page.Open();
        await page.Opening!;
        Assert.True(first > 0);
        Assert.Equal(first, searches);
        Assert.True(page.ShowEmpty);

        var empty = Directory.CreateDirectory(Path.Combine(_root, "empty")).FullName;
        page.PickFolder = () => empty;
        await page.AddFolderCommand.ExecuteAsync(null);
        Assert.Contains(empty, page.Notice);
        page.PickFolder = () => Path.Combine(_root, "BL2");
        await page.AddFolderCommand.ExecuteAsync(null);
        // The game is remembered in the library, so it is there again after a restart.
        Assert.Equal(Path.Combine(folder, "Borderlands2.exe"), Assert.Single(new GameLibrary(settings.DataDirectory).Data.Games).Executable);
        var unread = Assert.Single(page.Games);
        Assert.Equal(GameState.Unconfirmed, unread.State);
        Assert.False(page.RunActionCommand.CanExecute(unread));
        Assert.True(page.Catalog.Single(row => row.Id == "borderlands2").IsFound);

        var row = new GamingBoostGameRow(Game());
        page.Games.Add(row);
        row.Show(Integration().Inspect(row.Install));
        var before = Snapshot(row.Install);
        page.Confirm = (_, _, _) => false;
        await page.RunActionCommand.ExecuteAsync(row);
        Assert.Equal(before, Snapshot(row.Install));
        Assert.Empty(history.Records);

        page.Confirm = (_, _, _) => true;
        await page.RunActionCommand.ExecuteAsync(row);
        Assert.Equal((GameState.Active, "UnhobbleX ativo"), (row.State, row.StateText));
        Assert.Equal([row.Folder], new GameLibrary(settings.DataDirectory).Data.UnhobbleXFolders);
        LocalizationService.Current.Apply("en-US");
        Assert.Equal("UnhobbleX active", row.StateText);
        await page.RunActionCommand.ExecuteAsync(row);
        Assert.Equal(GameState.Compatible, row.State);
        Assert.Equal(before, Snapshot(row.Install));
        Assert.False(page.IsChanging);
        Assert.All(history.Records, record => Assert.Equal((HistoryType.GamingBoost, HistoryStatus.Success), (record.Type, record.Status)));
        Assert.Equal(2, history.Records.Count);
        Assert.Empty(new GameLibrary(settings.DataDirectory).Data.UnhobbleXFolders);

        // One action restores every game WinCore changed, also one the page does not list, and leaves other copies alone.
        var forgotten = Game("forgotten", "metro2033");
        await Integration().ApplyAsync(forgotten);
        var foreign = Game("foreign", "borderlands2");
        File.WriteAllText(Path.Combine(foreign.Directory, "PhysXLoader.dll"), "MZ physx_loader attach other build");
        var library = new GameLibrary(settings.DataDirectory);
        library.Data.UnhobbleXFolders.AddRange([forgotten.Directory, foreign.Directory]);
        library.Save();
        var later = new GamingBoostViewModel(settings, history, new NoNavigation(),
            new GameLocator { SteamRoots = () => [], OtherRecords = () => [] }, Runtime(), Integration(), new FakeGamingSystem()) { Confirm = (_, _, _) => true };
        await later.RestoreAllCommand.ExecuteAsync(null);
        Assert.Equal("NVIDIA original loader", Read(forgotten, "PhysXLoader.dll"));
        Assert.Equal("MZ physx_loader attach other build", Read(foreign, "PhysXLoader.dll"));
        Assert.Contains("1", later.Notice);
        Directory.Delete(settings.DataDirectory, recursive: true);
    });

    // ------------------------------------------------------------------ fixtures

    private const string LoaderLog = "10:00:00.000 [t1] physx_loader attach, pid 1234\r\nmore";

    private GameInstall Game(string name = "game", string id = "fixture")
    {
        var directory = Path.Combine(_root, name);
        var core = Encoding.ASCII.GetBytes("CORE-audited--build");
        Directory.CreateDirectory(directory);
        // Any 32-bit Windows program stands in for the game executable; it is never started.
        File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86), "find.exe"), Path.Combine(directory, "Fixture.exe"));
        File.WriteAllBytes(Path.Combine(directory, "PhysXCore.dll"), core);
        File.WriteAllText(Path.Combine(directory, "PhysXLoader.dll"), "NVIDIA original loader");
        return new(directory, GameStore.Manual, new GameDefinition(id, "Fixture", 0, "", "", "Fixture.exe", "2.8.4",
            [new("2.8.4", core.Length, Crc(core), false)], "") { LocalCoreOnly = true });
    }

    private UnhobbleXIntegration Integration(PhysXRuntime? runtime = null, bool running = false, string? loaderHash = null, Action<string, string>? move = null,
        bool elevated = false, bool asUser = false)
    {
        var loader = Path.Combine(_root, "component.dll");
        var bytes = Encoding.ASCII.GetBytes("LOADER physx_loader attach");
        File.WriteAllBytes(loader, bytes);
        return new(runtime ?? Runtime())
        {
            LoaderSource = loader, LoaderSha256 = loaderHash ?? Hash(bytes), IsRunning = _ => running, Threads = _ => 8,
            // The current account stands in for the signed-in user; the test needs no administrator rights.
            Elevated = () => elevated, StandardUser = () => asUser ? WindowsIdentity.GetCurrent().AccessToken : null,
            Move = move ?? ((source, target) => File.Move(source, target, overwrite: true)),
        };
    }

    private static PhysXRuntime Runtime(Func<string, string, Task>? unpack = null) => new()
    {
        InstalledCore = _ => null, IsGpuSelected = () => false, Publisher = _ => null,
        Unpack = unpack ?? ((_, _) => throw new InvalidOperationException("nothing to unpack")),
    };

    private (GameState, string) State(GameInstall game)
    {
        var inspection = Integration().Inspect(game);
        return (inspection.State, inspection.ReasonKey);
    }

    private static string[] Snapshot(GameInstall game) => Directory.EnumerateFileSystemEntries(game.Directory, "*", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal).Select(path => $"{path}|{(File.Exists(path) ? GameFiles.Sha256(path) : "folder")}").ToArray();

    private static string Read(GameInstall game, string name) => File.ReadAllText(Path.Combine(game.Directory, name));

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private uint Crc(byte[] bytes)
    {
        var file = Path.Combine(_root, "crc.bin");
        File.WriteAllBytes(file, bytes);
        return GameFiles.Crc32(file);
    }

    private sealed class NoNavigation : IExternalNavigation
    {
        public bool OpenWeb(Uri uri) => false;
        public bool OpenFileLocation(string path) => false;
    }
}
