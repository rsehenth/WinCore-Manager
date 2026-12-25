using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static void ConfigureAppCenter2Capture(IServiceCollection services)
    {
        services.AddSingleton<VisualAppCatalog>();
        services.AddSingleton(sp =>
        {
            var root = sp.GetRequiredService<ISettingsService>().DataDirectory;
            return new EssentialsViewModel(sp.GetRequiredService<IEssentialNavigation>(), new EssentialInstallationService(),
                new AppCenter(sp.GetRequiredService<VisualAppCatalog>(), sp.GetRequiredService<IHistoryService>()),
                new AppKitStore(new FunctionalStateStore(Path.Combine(root, "AppKits"))),
                new AppCenterIcons(new FunctionalStateStore(Path.Combine(root, "AppIconCache"))));
        });
    }

    private static async Task CaptureAppCenter2(Window window, MainViewModel model, string output, string tag, double scale)
    {
        var app = model.Essentials;
        var hub = app.AppHub!;
        model.NavItems.Single(item => ReferenceEquals(item.ViewModel, app)).IsSelected = true;
        await hub.RefreshCommand.ExecuteAsync(null);
        await Settle(300);
        var visual = Descendant<AppHubView>(window);
        async Task Save(string name)
        {
            await Settle(450);
            Shot((FrameworkElement)window.Content, Path.Combine(output, $"{tag}-{name}.png"), scale);
        }
        await Save("01-recommended");
        hub.SearchText = "video";
        await hub.SearchTask;
        if (hub.SearchRows.Count < 4 || !visual.IsVisible) throw new InvalidOperationException("WinGet results did not load.");
        var found = hub.SearchRows.TakeLast(4).ToArray(); // recomendados que batem vêm antes dos pacotes do fixture
        found[0].IsSelected = true;
        found[2].IsSelected = true;
        await hub.ReadPackageDetailsCommand.ExecuteAsync(found[0]);
        await Save("02-search");
        hub.ExactIdSearch = true;
        hub.SearchText = "VideoLAN.VLC";
        await hub.SearchTask;
        if (hub.SearchRows.Count != 1 || hub.Selected.Count != 2) throw new InvalidOperationException("The exact result lost the selection.");
        await Save("03-exact-id");
        hub.KitName = "Media";
        await hub.SaveKitCommand.ExecuteAsync(null);
        if (hub.Kits.Count != 1) throw new InvalidOperationException($"Kit save failed: {app.AppCenterError}");
        hub.SelectedTab = 1;
        await Save("04-kits");
        hub.EditKitCommand.Execute(hub.Kits.Single());
        hub.KitName = "Media tools";
        await Save("05-edit-kit");
        await hub.SaveKitCommand.ExecuteAsync(null);
        var receipts = new WinGetInterruptionStore(Path.Combine(output, "simulated-queue"), () => null);
        app.TryReservePackageChange = (PackageChangeKind kind, string target, out PackageChangeReservation? lease) =>
        {
            lease = new(receipts.BeginExternal(kind, target), () => { });
            return true;
        };
        app.ConfirmInstallation = _ => true;
        await hub.InstallCommand.ExecuteAsync(null);
        if (hub.Queue.Count != 2 || hub.Queue.Any(row => row.Progress.State != AppInstallState.Installed))
            throw new InvalidOperationException("The simulated queue did not complete.");
        await Save("06-queue");
        hub.SelectedTab = 3;
        await Save("07-history");
        hub.SelectedTab = 0;
        hub.SelectedFilter = AppHubFilter.All;
        hub.ExactIdSearch = false;
        hub.SearchText = "offline";
        await hub.SearchTask;
        if (!hub.CanRetrySearch) throw new InvalidOperationException("The offline state did not load.");
        await Save("08-offline");
    }

    private static async Task<int> ProbeAppCatalog(string output)
    {
        Directory.CreateDirectory(output);
        var catalog = (IAppCatalogSource)new WinGetService(new WinGetInterruptionStore(Path.Combine(output, "unused-recovery")));
        var lines = new List<string>();
        var exit = 0;
        foreach (var query in new AppCatalogQuery[]
        {
            new("video", "winget", false), new("VideoLAN.VLC", "winget", true),
            new("Microsoft.VisualStudioCode", "winget", true), new("WinCoreNoMatchingCatalogPackage23109", "winget", false),
            new("9N0DX20HK701", "msstore", true)
        })
        {
            var result = await catalog.QueryAsync(query, CancellationToken.None);
            lines.Add($"{query.Source} | {query.Text} | exact={query.Exact} | {result.State} | {result.Packages.Count} package(s) | partial={result.Partial}");
            lines.AddRange(result.Packages.Take(4).Select(entry =>
                $"{entry.Package.Id} | {entry.Package.AvailableVersion} | {entry.Detection.State} | {entry.Publisher}"));
            if (query.Source == "winget" && result.State != (query.Text.StartsWith("WinCoreNo", StringComparison.Ordinal)
                    ? AppCatalogState.NoResults : AppCatalogState.Ready)) exit = 1;
        }
        File.WriteAllLines(Path.Combine(output, "winget-readonly.txt"), lines);
        return exit;
    }

    private sealed class VisualAppCatalog : IAppWinGet, IAppCatalogSource
    {
        internal static string? Unavailable { get; set; }
        public Task<string?> CheckAppInstallationAsync(CancellationToken token) => Task.FromResult(Unavailable);
        private static readonly (string Id, string Name, string? Version, string? Publisher)[] Packages =
        [
            ("Rufus.Rufus", "Rufus", "4.16", "pbatard"),
            ("Ventoy.Ventoy", "Ventoy", "1.1.18", "Ventoy"),
            ("VideoLAN.VLC", "VLC media player", "3.0.24", "VideoLAN"),
            ("HandBrake.HandBrake", "HandBrake", null, null),
            ("OBSProject.OBSStudio", "OBS Studio", null, null),
            ("KDE.Kdenlive", "Kdenlive", null, null)
        ];
        private readonly HashSet<string> _installed = [];

        public Task<AppCatalogResult> QueryAsync(AppCatalogQuery query, CancellationToken token)
        {
            if (query.Text == "offline") return Task.FromResult(new AppCatalogResult(AppCatalogState.Offline, []));
            var entries = Packages.Where(row => !query.Exact || row.Id == query.Text)
                .Select(row => new AppCatalogEntry(new WinGetPackage
                {
                    Id = row.Id, Name = row.Name, Source = query.Source, AvailableVersion = row.Version ?? ""
                }, State(row.Id), query.Exact ? row.Publisher : null)).ToArray();
            return Task.FromResult(new AppCatalogResult(entries.Length > 0 ? AppCatalogState.Ready : AppCatalogState.NoResults, entries));
        }

        public Task<AppCatalogDetail> ReadDetailAsync(AppPackageIdentity identity, CancellationToken token)
        {
            var row = Packages.Single(item => item.Id == identity.Id);
            return Task.FromResult(new AppCatalogDetail(row.Publisher, AppCatalogState.Ready, row.Version));
        }

        public Task<(WinGetPackage? Package, AppCatalogState State)> VerifyAppAsync(WinGetPackage package, CancellationToken token)
        {
            var entry = Packages.Single(row => row.Id == package.Id);
            return Task.FromResult<(WinGetPackage?, AppCatalogState)>((new WinGetPackage
            {
                Id = entry.Id, Name = entry.Name, Source = package.Source, AvailableVersion = entry.Version ?? ""
            }, AppCatalogState.Ready));
        }

        public Task<EssentialDetection> DetectAppAsync(string id, CancellationToken token) => Task.FromResult(new EssentialDetection(EssentialState.NotInstalled));
        public Task<EssentialDetection> DetectAppAsync(WinGetPackage package, CancellationToken token) => Task.FromResult(State(package.Id));
        private EssentialDetection State(string id) => new(_installed.Contains(id) ? EssentialState.Installed : EssentialState.NotInstalled);

        public Task<ProcessRunResult> InstallAppAsync(string id, Action<string, double?> stage, WinGetProcessControl control, CancellationToken token) =>
            throw new InvalidOperationException("The capture uses dynamic packages only.");

        public async Task<ProcessRunResult> InstallAppAsync(WinGetPackage package, Action<string, double?> stage, WinGetProcessControl control,
            CancellationToken token)
        {
            control.PersistLaunchIntent?.Invoke();
            control.RootIdentity = new(900_000, 1234L);
            stage("UpdateOperation.Downloading", 50);
            await Task.Delay(150, token);
            _installed.Add(package.Id);
            return new() { Observation = new(ControlledProcessState.Exited, DelegatedProcessState.Possible) };
        }
    }
}
