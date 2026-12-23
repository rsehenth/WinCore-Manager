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
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

/// <summary>
/// --gaming-boost: fixture games in every state (disposable folders, no real game).
/// --gaming-boost-profile: the real read-only detection of this PC, with timing, memory and idle CPU.
/// </summary>
internal static partial class Program
{
    private static UnhobbleXIntegration GamingBoostFixtureIntegration() =>
        new(new PhysXRuntime { InstalledCore = _ => null, IsGpuSelected = () => true, Publisher = _ => null }) { IsRunning = _ => false };

    private static void ConfigureGamingBoost(IServiceCollection services) => services.AddSingleton(sp => new GamingBoostViewModel(
        sp.GetRequiredService<ISettingsService>(), sp.GetRequiredService<IHistoryService>(), sp.GetRequiredService<IExternalNavigation>(),
        new GameLocator { SteamRoots = () => [], OtherFolders = () => [] }, new PhysXRuntime { InstalledCore = _ => null, IsGpuSelected = () => true },
        GamingBoostFixtureIntegration()));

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
            var scroll = Descendant<ScrollViewer>(view);
            Shot(content, Path.Combine(directory, $"{tag}-empty.png"), scale);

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
        lines.Add($"children-after\t{Children(process.Id)}");
        File.WriteAllLines(Path.Combine(directory, "gaming-boost-profile.tsv"), lines);
    }
}
