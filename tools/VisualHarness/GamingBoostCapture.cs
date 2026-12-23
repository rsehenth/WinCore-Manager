using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Services;
using WinCoreManager.Services.GamingBoost;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

/// <summary>
/// --gaming-boost: fixture games in every state (disposable folders, no real game).
/// --gaming-boost-profile: the real read-only detection of this PC, with timing, memory and idle CPU.
/// </summary>
internal static partial class Program
{
    private static string? _gamingBoostSteam;

    private static UnhobbleXIntegration GamingBoostFixtureIntegration() =>
        new(new PhysXRuntime { InstalledCore = _ => null, IsGpuSelected = () => true, Publisher = _ => null }) { IsRunning = _ => false };

    private static void ConfigureGamingBoost(IServiceCollection services) => services.AddSingleton(sp => new GamingBoostViewModel(
        sp.GetRequiredService<ISettingsService>(), sp.GetRequiredService<IHistoryService>(), sp.GetRequiredService<IExternalNavigation>(),
        new GameLocator { SteamRoots = () => _gamingBoostSteam is { } steam ? [steam] : [], OtherRecords = () => [] }, new PhysXRuntime { InstalledCore = _ => null, IsGpuSelected = () => true },
        GamingBoostFixtureIntegration(), new FixtureGamingSystem(), new GameSessionManager(new FixtureGamingSystem(), GamingBoostFixtureIntegration(),
            sp.GetRequiredService<ISettingsService>().DataDirectory)));

    /// <summary>Shows a session on screen without touching a power plan, a process or a store.</summary>
    private sealed class FixtureGamingSystem : IGamingSystem
    {
        private Guid _plan = new("381b4222-f694-41f0-9685-ff5bb260df2e");
        public IReadOnlyList<PowerPlanChoice> PowerPlans() => [new(new("381b4222-f694-41f0-9685-ff5bb260df2e"), "Balanced"), new(GameProfile.HighPerformancePlan, "High performance")];
        public Guid ActivePlan() => _plan;
        public void SetPlan(Guid before, Guid after) => _plan = after;
        public IGameProcess? Find(string executable) => new FixtureProcess(executable);
        public IGameProcess? Open(ProcessIdentity id) => null;
        public IReadOnlyList<RunningApp> Apps(CancellationToken cancellation) => [new(new(10, 10), @"C:\Program Files\Chat\chat.exe")];
        public Task<ProcessOutcome> CloseAsync(string executable, CancellationToken cancellation) => Task.FromResult(ProcessOutcome.Unconfirmed);
        public void Launch(LibraryGame game) { }

        private sealed class FixtureProcess(string path) : IGameProcess
        {
            public ProcessIdentity Id => new(4242, 1);
            public string Path => path;
            public bool HasExited => false;
            public Task WaitForExitAsync(CancellationToken cancellation) => Task.Delay(Timeout.Infinite, cancellation);
            public ProcessPriorityClass? Priority { get; private set; } = ProcessPriorityClass.Normal;
            public bool TrySetPriority(ProcessPriorityClass priority) { Priority = priority; return true; }
            public void Dispose() { }
        }
    }

    private static readonly string[] FixtureTitles = ["Aurora Station", "Borderline Drift", "Cidade Submersa", "Dust & Echoes", "El Último Faro", "Frostline: Definitive Expedition Edition", "Glass Harbor", "Hollow Orbit"];

    /// <summary>A disposable Steam library with programs that are never started.</summary>
    private static string FixtureSteam(string root, int count)
    {
        var apps = Path.Combine(root, "steamapps");
        for (var index = 0; index < count; index++)
        {
            var name = FixtureTitles[index % FixtureTitles.Length] + (index < FixtureTitles.Length ? "" : $" {index / FixtureTitles.Length + 1}");
            var folder = $"game{index:000}";
            var bin = Directory.CreateDirectory(Path.Combine(apps, "common", folder, "bin", "win64")).FullName;
            File.WriteAllText(Path.Combine(apps, $"appmanifest_{index + 1}.acf"), $"\"AppState\" {{ \"name\" \"{name}\" \"installdir\" \"{folder}\" }}");
            File.Copy(Path.Combine(Environment.SystemDirectory, "find.exe"), Path.Combine(bin, folder + ".exe"), true);
            File.WriteAllText(Path.Combine(apps, "common", folder, "unins000.exe"), "");
        }
        return root;
    }

    private static GameInstall GamingBoostFixture(string root, string id, GameStore store)
    {
        var game = UnhobbleXCatalog.Games.Single(item => item.Id == id);
        var directory = Path.Combine(root, game.SteamFolder.Length > 0 ? game.SteamFolder : game.Name, game.BinaryFolder);
        Directory.CreateDirectory(directory);
        File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86), "find.exe"), Path.Combine(directory, game.Executable), true);
        var core = Path.Combine(directory, "PhysXCore.dll");
        File.WriteAllBytes(core, Encoding.ASCII.GetBytes("fixture core"));
        File.WriteAllText(Path.Combine(directory, "PhysXLoader.dll"), "fixture loader");
        if (game.RequiredFile is { } required) File.WriteAllText(Path.Combine(directory, required), "fixture");
        return new(directory, store, game with { Bundled = null, Cores = [game.Cores[0] with { Size = 12, Crc32 = GameFiles.Crc32(core) }] });
    }

    private static async Task CaptureGamingBoostAsync(MainWindow window, MainViewModel main, string directory, string tag, double scale)
    {
        var page = main.GamingBoost!;
        var root = Directory.CreateTempSubdirectory("WinCoreGamingBoostCapture-").FullName;
        try
        {
            main.NavItems.Single(item => ReferenceEquals(item.ViewModel, page)).IsSelected = true;
            await page.Opening!;
            await Settle(700);
            var view = Descendant<GamingBoostPage>(window);
            var content = (FrameworkElement)window.Content;
            Shot(content, Path.Combine(directory, $"{tag}-empty.png"), scale);
            async Task Tab(int index, string name)
            {
                page.SelectedTab = index;
                await Settle(600);
                Shot(content, Path.Combine(directory, $"{tag}-{name}.png"), scale);
            }

            // Library, profiles and one session, all on fixtures.
            _gamingBoostSteam = FixtureSteam(Path.Combine(root, "steam"), 24);
            await page.RefreshCommand.ExecuteAsync(null);
            await page.ListAppsAsync();
            page.DuplicateProfileCommand.Execute(null);
            page.SelectedProfile!.Name = "Noite";
            page.SelectedProfile.PlanKey = GameProfile.HighPerformancePlan.ToString("D");
            page.SelectedProfile.PriorityIndex = 2;
            page.AppToClose = page.RunningApps[0];
            page.AddCloseAppCommand.Execute(null);
            page.UseProfileCommand.Execute(null);
            await Tab(1, "library");
            var shared = Path.Combine(root, "shared.json");
            page.PickExportFile = _ => shared;
            page.PickImportFile = () => shared;
            page.ExportProfileCommand.Execute(null);
            await Tab(2, "profiles");
            page.ImportProfileCommand.Execute(null);
            await Tab(2, "import");
            page.CancelImportCommand.Execute(null);
            page.StartSessionCommand.Execute(null);
            await Task.Delay(1500);
            await Tab(0, "session");
            page.EndSessions();
            while (page.HasActiveSession) await Task.Delay(50);
            await Tab(0, "session-ended");
            await Tab(4, "history");
            await Tab(3, "unhobblex");
            var scroll = Descendant<ScrollViewer>(Descendant<UnhobbleXView>(view));

            var integration = GamingBoostFixtureIntegration();
            var active = GamingBoostFixture(root, "metrolastlight", GameStore.Steam);
            await integration.ApplyAsync(active);
            var interrupted = GamingBoostFixture(root, "arkhamcity", GameStore.Steam);
            await integration.ApplyAsync(interrupted);
            File.WriteAllText(Path.Combine(interrupted.Directory, "PhysXLoader.dll"), "updated by the store");
            var unread = GamingBoostFixture(root, "arkhamasylum", GameStore.Gog);
            File.Delete(Path.Combine(unread.Directory, "PhysXCore.dll"));
            foreach (var install in new[]
            {
                active, GamingBoostFixture(root, "borderlands2", GameStore.Steam), interrupted, unread,
                new GameInstall(Path.Combine(root, "Metro 2033 Redux"), GameStore.Epic, null, UnhobbleXCatalog.IncompatibleEditions[0]),
            })
            {
                var row = new GamingBoostGameRow(install);
                row.Show(integration.Inspect(install));
                page.Games.Add(row);
                if (page.Catalog.FirstOrDefault(entry => entry.Id == install.Game?.Id) is { } entry) entry.IsFound = true;
            }
            page.Games[1].Finish(new GamingBoostException("GamingBoost.Error.NeedsAdministrator") { NeedsAdministrator = true }, []);
            await Settle(700);
            Shot(content, Path.Combine(directory, $"{tag}-games.png"), scale);
            for (var part = 2; scroll.VerticalOffset < scroll.ScrollableHeight - 1; part++)
            {
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + scroll.ViewportHeight * 0.85);
                await Settle(250);
                Shot(content, Path.Combine(directory, $"{tag}-games-{part}.png"), scale);
            }

            // The real confirmation text and dialog, declined.
            page.Confirm = (title, message, accept) =>
            {
                var dialog = LocalizedDialog.CreateConfirmation(window, title, message, accept);
                dialog.Loaded += async (_, _) =>
                {
                    await Settle(500);
                    Shot((FrameworkElement)System.Windows.Media.VisualTreeHelper.GetChild(dialog, 0), Path.Combine(directory, $"{tag}-confirm.png"), scale);
                    dialog.Close();
                };
                return dialog.ShowDialog() == true;
            };
            await page.RunActionCommand.ExecuteAsync(page.Games[1]);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static async Task ProfileGamingBoostAsync(MainViewModel main, string directory)
    {
        var page = main.GamingBoost!;
        using var process = Process.GetCurrentProcess();
        double Memory()
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            process.Refresh();
            return process.PrivateMemorySize64 / 1048576d;
        }
        async Task<double> Cpu(int seconds)
        {
            process.Refresh();
            var before = process.TotalProcessorTime;
            await Task.Delay(TimeSpan.FromSeconds(seconds));
            process.Refresh();
            return (process.TotalProcessorTime - before).TotalMilliseconds / (seconds * 1000d) * 100;
        }
        static int Children(int parent)
        {
            using var search = new System.Management.ManagementObjectSearcher($"SELECT ProcessId FROM Win32_Process WHERE ParentProcessId = {parent}");
            using var found = search.Get();
            return found.Count;
        }
        async Task<double> Show(ViewModelBase target)
        {
            var clock = Stopwatch.StartNew();
            main.NavItems.Single(item => ReferenceEquals(item.ViewModel, target)).IsSelected = true;
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            return clock.Elapsed.TotalMilliseconds;
        }

        // The settings page is static, so it is the reference for idle CPU and memory.
        await Show(main.Settings);
        await Task.Delay(4000);
        var lines = new List<string> { $"memory-before-mb\t{Memory():F1}", $"idle-cpu-before-percent\t{await Cpu(10):F3}", $"children-before\t{Children(process.Id)}" };
        var detection = Stopwatch.StartNew();
        lines.Add($"first-open-ms\t{await Show(page):F1}");
        await page.Opening!;
        lines.Add($"first-open-with-detection-ms\t{detection.Elapsed.TotalMilliseconds:F1}");
        lines.Add($"library-games\t{page.LibraryGames.Count}\twith-program={page.LibraryGames.Count(row => row.HasExecutable)}");
        lines.Add($"games-found\t{page.Games.Count}\t{string.Join(", ", page.Games.Select(row => row.Name + "=" + row.State))}");
        lines.Add($"physx-on-gpu\t{page.IsPhysXOnGpu}");
        await Task.Delay(2000);
        lines.Add($"memory-page-open-mb\t{Memory():F1}");
        lines.Add($"idle-cpu-page-open-percent\t{await Cpu(10):F3}");
        await Show(main.Settings);
        await Task.Delay(2000);
        lines.Add($"idle-cpu-page-hidden-percent\t{await Cpu(10):F3}");
        lines.Add($"reopen-ms\t{await Show(page):F1}");
        var refresh = Stopwatch.StartNew();
        await page.RefreshCommand.ExecuteAsync(null);
        lines.Add($"manual-refresh-ms\t{refresh.Elapsed.TotalMilliseconds:F1}");
        for (var tab = 1; tab < 5; tab++)
        {
            var clock = Stopwatch.StartNew();
            page.SelectedTab = tab;
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            lines.Add($"tab-{tab}-ms\t{clock.Elapsed.TotalMilliseconds:F1}");
        }
        lines.Add($"memory-all-tabs-mb\t{Memory():F1}\tmanaged={GC.GetTotalMemory(true) / 1048576d:F1}");
        lines.Add($"children-after\t{Children(process.Id)}");
        await ProfileGamingFixturesAsync(lines, process, Cpu);
        File.WriteAllLines(Path.Combine(directory, "gaming-boost-profile.tsv"), lines);
    }

    /// <summary>Small and large simulated libraries, and a real session on a helper program that changes only that program's priority.</summary>
    private static async Task ProfileGamingFixturesAsync(List<string> lines, Process process, Func<int, Task<double>> cpu)
    {
        var root = Directory.CreateTempSubdirectory("WinCoreGamingBoostProfile-").FullName;
        try
        {
            foreach (var count in new[] { 5, 60 })
            {
                var steam = FixtureSteam(Path.Combine(root, "steam" + count), count);
                var others = new GameLocator { SteamRoots = () => [steam], OtherRecords = () => [] };
                var data = Path.Combine(root, "data" + count);
                GamingBoostViewModel Create() => new(new FixtureSettings(data), App.Services!.GetRequiredService<IHistoryService>(), App.Services!.GetRequiredService<IExternalNavigation>(),
                    others, new PhysXRuntime { InstalledCore = _ => null, IsGpuSelected = () => false }, GamingBoostFixtureIntegration(), new FixtureGamingSystem());
                foreach (var pass in new[] { "first", "saved" })
                {
                    var page = Create();
                    var allocated = GC.GetTotalAllocatedBytes(true);
                    var clock = Stopwatch.StartNew();
                    page.Open();
                    var shown = clock.Elapsed.TotalMilliseconds;
                    await page.Opening!;
                    lines.Add($"simulated-{count}-{pass}\tshown-ms={shown:F1}\tdetected-ms={clock.Elapsed.TotalMilliseconds:F1}\tgames={page.LibraryGames.Count}\tallocated-mb={(GC.GetTotalAllocatedBytes(true) - allocated) / 1048576d:F2}");
                }
            }

            var helper = Path.Combine(root, "wincore-session-helper.exe");
            File.Copy(Path.Combine(Environment.SystemDirectory, "waitfor.exe"), helper);
            using var game = Process.Start(new ProcessStartInfo(helper, "/t 90 WinCoreProfile" + Environment.ProcessId) { CreateNoWindow = true, UseShellExecute = false })!;
            try
            {
                var sessions = new GameSessionManager(new WindowsGamingSystem(), GamingBoostFixtureIntegration(), root);
                var entry = new LibraryGame { Id = "manual:helper", Name = "Helper", Store = GameStore.Manual, Root = root, Executable = Path.Combine(root, "not-yet.exe") };
                var windows = new WindowsGamingSystem();
                windows.Find(entry.Executable);
                process.Refresh();
                var searched = process.TotalProcessorTime;
                var search = Stopwatch.StartNew();
                for (var pass = 0; pass < 50; pass++) windows.Find(entry.Executable)?.Dispose();
                process.Refresh();
                lines.Add($"process-search-ms\t{search.Elapsed.TotalMilliseconds / 50:F2}\tcpu-ms={(process.TotalProcessorTime - searched).TotalMilliseconds / 50:F2}");
                lines.Add($"idle-cpu-before-session-percent\t{await cpu(10):F3}");
                var waiting = sessions.Start(entry, GameProfile.Default, launch: false)!;
                await Task.Delay(500);
                lines.Add($"session-waiting-cpu-percent\t{await cpu(10):F3}\t{waiting.State}");
                await sessions.EndAsync(waiting);
                entry.Executable = helper;
                var running = sessions.Start(entry, new GameProfile { Id = "x", Name = "x", GameId = entry.Id, Priority = GamePriority.AboveNormal }, launch: false)!;
                await Task.Delay(500);
                var before = GC.GetTotalAllocatedBytes(true);
                var used = await cpu(10);
                lines.Add($"session-running-cpu-percent\t{used:F3}\t{running.State}\tallocated-kb={(GC.GetTotalAllocatedBytes(true) - before) / 1024d:F0}");
                game.Kill();
                await running.Completion;
                lines.Add($"session-end\t{running.State}\t{string.Join(",", running.Adjustments.Select(item => item.Kind + "=" + item.State))}");
            }
            finally
            {
                if (!game.HasExited) game.Kill();
                await game.WaitForExitAsync();
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private sealed class FixtureSettings(string directory) : ISettingsService
    {
        public WinCoreManager.Models.AppSettings Settings { get; } = new();
        public string DataDirectory { get; } = directory;
        public string HistoryDatabasePath => Path.Combine(DataDirectory, "history.db");
        public void Save() { }
    }
}
