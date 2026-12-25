using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using Xunit;

namespace WinCoreManager.Tests;

public sealed partial class AppCenter2WorkflowTests : IDisposable
{
    private const string FixtureId = "Fixture.Alpha";
    private static readonly string[] Selected = ["winget:Fixture.Alpha", "msstore:Fixture.Alpha"];
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WinCore.AppCenter2." + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Concurrent_kit_reads_share_the_store_without_a_sharing_violation()
    {
        const int readers = 8;
        var kits = new AppKitStore(new FunctionalStateStore(_root));
        kits.Save("Fixture", ["vscode"]);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyCount = 0;

        var reads = Enumerable.Range(0, readers).Select(async _ =>
        {
            if (Interlocked.Increment(ref readyCount) == readers) ready.SetResult();
            await ready.Task.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            return Assert.Single(kits.Read());
        }).ToArray();

        Assert.All(await Task.WhenAll(reads), kit => Assert.Equal("Fixture", kit.Name));
    }

    [Fact]
    public void Kit_reads_preserve_the_exclusive_file_lock_held_by_another_store()
    {
        var kits = new AppKitStore(new FunctionalStateStore(_root));
        using var heldByAnotherStore = new FunctionalStateStore(_root).Lock();
        var error = Assert.Throws<System.ComponentModel.Win32Exception>(() => kits.Read());
        Assert.Equal(32, error.NativeErrorCode);
    }

    [Theory]
    [InlineData("framework35", CuratedAppInstallation.FeatureSource)]
    [InlineData("stirling", CuratedAppInstallation.OfficialSource)]
    public async Task Curated_apps_use_the_same_consent_queue_inventory_and_history(string id, string source)
    {
        var installer = new InstallerSim { MissingSource = "winget" };
        var native = new CuratedFixture();
        var history = new TestHistory();
        var store = new WinGetInterruptionStore(_root);
        var appCenter = new AppCenter(installer.Service, history, native);
        var declined = await appCenter.RunAsync([id], _ => false, Reserve(store), _ => { }, default);
        Assert.Empty(declined.Results);
        Assert.Empty(native.Executed);
        Assert.False(store.HasReceipt);
        var report = await appCenter.RunAsync([id], packages =>
        {
            Assert.Equal(source, Assert.Single(packages).Source);
            Assert.Empty(native.Executed);
            return true;
        }, Reserve(store), _ => { }, default);
        Assert.Equal(AppInstallState.Installed, Assert.Single(report.Results).State);
        Assert.Equal(source, Assert.Single(native.Executed));
        Assert.Equal(HistoryStatus.Success, Assert.Single(history.Records).Status);
        Assert.False(store.HasReceipt);
        Assert.DoesNotContain(installer.Calls, args => args[0] == "install");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Invalid_curated_install_data_preserves_the_receipt_only_after_launch_intent(bool launchIntent)
    {
        var native = new CuratedFixture { FailWithInvalidData = true, PersistIntentBeforeFailure = launchIntent };
        var history = new TestHistory();
        var store = new WinGetInterruptionStore(_root);
        var appCenter = new AppCenter(new InstallerSim { MissingSource = "winget" }.Service, history, native);

        var report = await appCenter.RunAsync(["stirling"], _ => true, Reserve(store), _ => { }, default);

        Assert.Equal(launchIntent ? AppInstallState.Interrupted : AppInstallState.Failed, Assert.Single(report.Results).State);
        Assert.Equal(launchIntent ? HistoryStatus.Interrupted : HistoryStatus.Failure, Assert.Single(history.Records).Status);
        Assert.Equal(launchIntent, store.HasReceipt);
    }

    [Fact]
    public async Task An_unavailable_curated_download_never_persists_launch_intent()
    {
        if (!System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.Equals(System.Runtime.InteropServices.Architecture.X64))
            return;
        using var client = new HttpClient(new UnavailableCuratedDownload());
        var installer = new CuratedAppInstallation(new EssentialInstallationService(), client);
        var control = new WinGetProcessControl();
        control.PersistLaunchIntent = () => throw new InvalidOperationException("The installer must not launch.");

        var result = await installer.InstallAsync(CuratedAppInstallation.OfficialStirling(), (_, _) => { }, control, default);
        Assert.True(result.StartFailed);
        Assert.False(result.Interrupted || result.Cancelled || result.HasExitCode);
        Assert.Equal("AppHub.InstallDownloadFailed", result.StartError);
    }

    private sealed class UnavailableCuratedDownload : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            await Task.Delay(5, token).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }
    }

    private sealed class CuratedFixture : ICuratedAppInstallation
    {
        internal List<string> Executed { get; } = [];
        internal bool FailWithInvalidData { get; init; }
        internal bool PersistIntentBeforeFailure { get; init; }
        public bool CanUse(WinGetPackage package) => CuratedAppInstallation.IsIdentity(package.Id, package.Source);
        public Task<EssentialDetection> DetectAsync(WinGetPackage package, CancellationToken token) =>
            Task.FromResult(Executed.Contains(package.Source) ? new EssentialDetection(EssentialState.Installed, package.AvailableVersion)
                : new EssentialDetection(EssentialState.NotInstalled));
        public Task<ProcessRunResult> InstallAsync(WinGetPackage package, Action<string, double?> stage,
            WinGetProcessControl control, CancellationToken token)
        {
            if (FailWithInvalidData)
            {
                if (PersistIntentBeforeFailure) control.PersistLaunchIntent?.Invoke();
                throw new InvalidDataException();
            }
            control.PersistLaunchIntent?.Invoke();
            control.RootIdentity = new(424242, DateTime.UtcNow.ToFileTimeUtc());
            Executed.Add(package.Source);
            return Task.FromResult(new ProcessRunResult { ExitCode = 0, HasExitCode = true,
                Observation = new(ControlledProcessState.Exited, DelegatedProcessState.Possible) });
        }
    }

    [Fact]
    public async Task Name_search_passes_user_text_as_one_argument_and_keeps_inventory_evidence()
    {
        var fixture = new InstallerSim();
        var catalog = (IAppCatalogSource)fixture.Service;
        fixture.Installed.Add("winget:" + FixtureId);
        const string query = "Alpha \"quoted\" --source private";
        var result = await catalog.QueryAsync(new(query, "winget", false), default);
        var row = Assert.Single(result.Packages);
        Assert.Equal(AppCatalogState.Ready, result.State);
        Assert.Equal(FixtureId, row.Package.Id);
        Assert.Equal("2.0", row.Package.AvailableVersion);
        Assert.Equal(new EssentialDetection(EssentialState.Installed, "1.0"), row.Detection);
        Assert.Equal(["search", "--name", query, "--count", "101", "--source", "winget", "--disable-interactivity",
            "--accept-source-agreements"], Assert.Single(fixture.Calls, args => args[0] == "search"));
        fixture.Calls.Clear();
        Assert.Equal(AppCatalogState.InvalidQuery, (await catalog.QueryAsync(new("--override", "winget", false), default)).State);
        Assert.Equal(AppCatalogState.InvalidQuery, (await catalog.QueryAsync(new(FixtureId, "other", true), default)).State);
        Assert.Empty(fixture.Calls);
    }

    [Fact]
    public async Task Exact_lookup_requires_matching_heading_reports_publisher_and_distinguishes_network_and_source_failure()
    {
        var fixture = new InstallerSim();
        var catalog = (IAppCatalogSource)fixture.Service;
        var query = new AppCatalogQuery(FixtureId, "msstore", true);
        var result = await catalog.QueryAsync(query, default);
        var row = Assert.Single(result.Packages);
        Assert.Equal("msstore", row.Package.Source);
        Assert.Equal("Fixture Publisher", row.Publisher);
        Assert.Equal(EssentialState.NotInstalled, row.Detection.State);
        Assert.Equal(["show", "--id", FixtureId, "--exact", "--source", "msstore", "--disable-interactivity",
            "--accept-source-agreements"], Assert.Single(fixture.Calls, args => args[0] == "show"));

        fixture.ExactId = "Fixture.Similar";
        Assert.Equal(AppCatalogState.Failed, (await catalog.QueryAsync(query, default)).State);
        fixture.NetworkFailure = true;
        Assert.Equal(AppCatalogState.Offline, (await catalog.QueryAsync(query, default)).State);
        fixture.Calls.Clear();
        fixture.Untrusted = true;
        Assert.Equal(AppCatalogState.UntrustedSource, (await catalog.QueryAsync(query, default)).State);
        Assert.All(fixture.Calls, args => Assert.Equal("source", args[0]));
    }

    [Fact]
    public async Task Kit_queue_revalidates_every_source_before_confirmation_or_reservation()
    {
        var fixture = new InstallerSim { MissingSource = "msstore" };
        var history = new TestHistory();
        var service = new AppCenter(fixture.Service, history);
        var report = await service.RunAsync(Selected, _ => throw new InvalidOperationException("Unexpected confirmation."),
            (PackageChangeKind _, string _, out PackageChangeReservation? lease) => throw new InvalidOperationException("Unexpected reservation."),
            _ => { }, default);
        Assert.True(report.RevalidationFailed);
        Assert.Equal([AppInstallState.Waiting, AppInstallState.Failed], report.Results.Select(row => row.State));
        Assert.Equal("Catalog.NoResults", report.Results[1].Stage);
        Assert.Equal(["winget", "msstore"], fixture.Calls.Where(args => args[0] == "show").Select(SourceOf));
        Assert.DoesNotContain(fixture.Calls, args => args[0] == "install");
        Assert.Empty(history.Records);
    }

    [Theory]
    [InlineData("rufus", "Rufus.Rufus")]
    [InlineData("ventoy", "Ventoy.Ventoy")]
    public async Task Portable_recommended_apps_use_normal_queue_and_confirm_inventory(string id, string packageId)
    {
        var fixture = new InstallerSim { ExactId = packageId };
        var history = new TestHistory();
        var report = await new AppCenter(fixture.Service, history).RunAsync([id], _ => true,
            Reserve(new WinGetInterruptionStore(_root)), _ => { }, default);
        Assert.Equal(AppInstallState.Installed, Assert.Single(report.Results).State);
        var command = Assert.Single(fixture.Calls, args => args[0] == "install");
        Assert.Equal(["install", "--id", packageId, "--exact", "--source", "winget", "--interactive",
            "--disable-interactivity", "--no-upgrade", "--accept-source-agreements", "--accept-package-agreements"], command);
        Assert.Equal("winget:" + packageId, Assert.Single(history.Records).Target);
        Assert.All(fixture.Calls, args => Assert.Contains(args[0], new[] { "source", "show", "--version", "list", "install" }));
    }

    [Fact]
    public async Task Dynamic_queue_installs_sequentially_and_audits_exact_id_and_source()
    {
        var fixture = new InstallerSim();
        var store = new WinGetInterruptionStore(_root);
        var history = new TestHistory();
        var service = new AppCenter(fixture.Service, history);
        var progress = new List<AppInstallProgress>();

        var report = await service.RunAsync(Selected, packages =>
        {
            Assert.Equal(Selected, packages.Select(package => AppPackageIdentity.From(package).Key));
            Assert.All(fixture.Calls, args => Assert.True(args[0] is "source" or "show"));
            return true;
        }, Reserve(store), progress.Add, default);

        Assert.Equal([AppInstallState.Installed, AppInstallState.Installed], report.Results.Select(row => row.State));
        Assert.Equal(["winget", "msstore"], fixture.Calls.Where(args => args[0] == "install").Select(SourceOf));
        Assert.All(fixture.Calls.Where(args => args[0] == "install"), args =>
            Assert.Equal(["install", "--id", FixtureId, "--exact", "--source", SourceOf(args), "--interactive",
                "--disable-interactivity", "--no-upgrade", "--accept-source-agreements", "--accept-package-agreements"], args));
        Assert.Equal(Selected, history.Records.Select(item => item.Target));
        Assert.Equal(2, progress.Count(row => row.Percent == 50));
        Assert.False(store.HasReceipt);
    }

    [Theory]
    [InlineData(true, AppInstallState.Interrupted)]
    [InlineData(false, AppInstallState.RestartRequired)]
    public async Task Dynamic_cancel_and_restart_hold_later_packages_and_preserve_source_for_recovery(bool cancel, AppInstallState state)
    {
        using var stop = new CancellationTokenSource();
        var fixture = new InstallerSim { OnInstall = cancel ? stop.Cancel : null, RestartWarning = !cancel };
        var store = new WinGetInterruptionStore(_root);
        var report = await new AppCenter(fixture.Service, new TestHistory()).RunAsync(Selected.Reverse(), _ => true, Reserve(store),
            _ => { }, stop.Token);
        Assert.True(report.QueueBlocked);
        Assert.Equal([state, AppInstallState.Waiting], report.Results.Select(row => row.State));
        Assert.Equal("msstore", SourceOf(Assert.Single(fixture.Calls, args => args[0] == "install")));
        using var receipt = store.OpenForReview();
        Assert.Equal("msstore:Fixture.Alpha", receipt.Target);
        Assert.Equal("msstore", AppCenterCatalog.PackageByIdentity(receipt.Target)?.Source);
        Assert.Equal(cancel, receipt.Outcome?.Interrupted);
        Assert.Equal(!cancel, receipt.Outcome?.RestartRequired);
        if (cancel) Assert.True(fixture.StopObserved);
    }

    [Fact]
    public Task Installed_application_icon_still_wins_over_the_local_logo() => WpfTestThread.Run(async () =>
    {
        var installed = new InstalledProgram
        {
            Name = "Signal", DisplayIconRegistration = Path.Combine(Environment.SystemDirectory, "cmd.exe") + ",0",
        };
        var model = new EssentialsViewModel(new EssentialNavigation(_ => false), new EssentialInstallationService(),
            new AppCenter(new InstallerSim().Service, new TestHistory()), new AppKitStore(new FunctionalStateStore(_root)),
            new AppCenterIcons(new FunctionalStateStore(Path.Combine(_root, "icons"))), new SignalInventory(installed));

        var icon = await model.LoadAppIconAsync("signal", default);
        Assert.NotNull(icon);
        Assert.NotSame(EssentialApp.BundledArt("signal"), icon);
    });

    private sealed class SignalInventory(InstalledProgram program) : IProgramInventoryService
    {
        public Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<InstalledProgram>>([program]);
    }

    [Fact]
    public Task Opening_the_app_center_does_not_detect_installed_apps_until_asked() => WpfTestThread.Run(async () =>
    {
        var fixture = new InstallerSim();
        var model = new EssentialsViewModel(new EssentialNavigation(_ => false), new EssentialInstallationService(),
            new AppCenter(fixture.Service, new TestHistory()), new AppKitStore(new FunctionalStateStore(_root)),
            new AppCenterIcons(new FunctionalStateStore(Path.Combine(_root, "icons"))));

        await model.OpenAppCenterCommand.ExecuteAsync(null);
        Assert.False(model.AppCenterChecked);
        Assert.DoesNotContain(fixture.Calls, args => args[0] == "list");
        model.ConfirmInstallation = _ => true;
        model.SetAppSelected("git", true);
        Assert.True(model.AppHub!.InstallCommand.CanExecute(null));
        var card = Assert.Single(model.AppHub.Selected);
        Assert.DoesNotContain("0x00000000", new AppHubQueueRow(card, new("git", AppInstallState.Installed, ExitCode: 0), false).Detail);
        Assert.Contains("0x00000000", new AppHubQueueRow(card, new("git", AppInstallState.Failed, ExitCode: 0), false).Detail);
        Assert.Contains("0x00000005", new AppHubQueueRow(card, new("git", AppInstallState.Failed, ExitCode: 5), false).Detail);
        Assert.DoesNotContain("0x00000000", new AppHubHistoryRow(new HistoryRecord { Status = HistoryStatus.Success, ExitCode = 0 }).Detail);
        Assert.Contains("0x00000005", new AppHubHistoryRow(new HistoryRecord { Status = HistoryStatus.Failure, ExitCode = 5 }).Detail);

        await model.RefreshAppCenterCommand.ExecuteAsync(null);
        Assert.True(model.AppCenterChecked);
        Assert.Contains(fixture.Calls, args => args[0] == "list");
    });

    [Fact]
    public Task Refresh_after_asynchronous_icons_notifies_commands_on_the_dispatcher() => WpfTestThread.Run(async () =>
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        using var http = new HttpClient(new UnavailableCuratedDownload());
        var model = new EssentialsViewModel(new EssentialNavigation(_ => false), new EssentialInstallationService(),
            new AppCenter(new InstallerSim().Service, new TestHistory()), new AppKitStore(new FunctionalStateStore(_root)),
            new AppCenterIcons(new FunctionalStateStore(Path.Combine(_root, "icons")), http));
        var notified = false;
        model.AppHub!.InstallCommand.CanExecuteChanged += (_, _) =>
        {
            dispatcher.VerifyAccess();
            notified |= model.AppCenterChecked;
        };

        await model.RefreshAppCenterCommand.ExecuteAsync(null);

        Assert.True(model.AppCenterChecked);
        Assert.True(notified);
    });

    [Fact]
    public Task Language_change_after_a_window_closes_stays_on_each_models_dispatcher() => WpfTestThread.Run(async () =>
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        EssentialsViewModel Create() => new(new EssentialNavigation(_ => false), new EssentialInstallationService(),
            new AppCenter(new SearchSim(), new TestHistory()), new AppKitStore(new FunctionalStateStore(_root)),
            new AppCenterIcons(new FunctionalStateStore(Path.Combine(_root, "icons"))));

        var previous = Create();
        var priorView = new AppHubView { DataContext = previous.AppHub };
        var priorWindow = new Window { Content = priorView, Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
        priorWindow.Show();
        priorWindow.Close();

        var current = Create();
        var previousNotification = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var currentNotification = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.AppHub!.InstallCommand.CanExecuteChanged += (_, _) =>
        {
            dispatcher.VerifyAccess();
            previousNotification.TrySetResult();
        };
        current.AppHub!.InstallCommand.CanExecuteChanged += (_, _) =>
        {
            dispatcher.VerifyAccess();
            currentNotification.TrySetResult();
        };
        // The localization subscription is weak. Both models must survive until the dispatcher handles the change.
        GC.Collect();
        await Task.Run(() => LocalizationService.Current.Apply(LocalizationService.English));
        await Task.WhenAll(previousNotification.Task, currentNotification.Task).WaitAsync(TimeSpan.FromSeconds(5));
        GC.KeepAlive(previous);
        GC.KeepAlive(current);
        GC.KeepAlive(priorView);
    });

    [Fact]
    public Task Search_cancels_old_query_virtualizes_results_and_keeps_selection_across_catalogs() => WpfTestThread.Run(async () =>
    {
        var catalog = new SearchSim();
        var model = new EssentialsViewModel(new EssentialNavigation(_ => false), new EssentialInstallationService(),
            new AppCenter(catalog, new TestHistory()), new AppKitStore(new FunctionalStateStore(_root)),
            new AppCenterIcons(new FunctionalStateStore(Path.Combine(_root, "icons"))));
        var hub = model.AppHub!;
        var view = new AppHubView { DataContext = hub };
        var window = new Window { Width = 980, Height = 690, ShowInTaskbar = false, Content = view };
        window.Show();
        try
        {
            hub.SearchText = "old";
            var old = hub.SearchTask;
            await catalog.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            hub.SearchText = "new";
            await hub.SearchTask.WaitAsync(TimeSpan.FromSeconds(5));
            await old.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(catalog.Cancelled.Task.IsCompletedSuccessfully);
            Assert.Equal(100, hub.SearchRows.Count);
            await window.Dispatcher.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            var list = Assert.IsType<ListBox>(view.FindName("WinGetResults"));
            Assert.True(VirtualizingPanel.GetIsVirtualizing(list));
            Assert.Equal(VirtualizationMode.Recycling, VirtualizingPanel.GetVirtualizationMode(list));
            Assert.NotNull(list.ItemContainerGenerator.ContainerFromIndex(0));
            Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(99));

            hub.SearchRows[0].IsSelected = true;
            hub.SearchSource = "msstore";
            await hub.SearchTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(hub.SearchRows[0].IsSelected);
            hub.SearchRows[0].IsSelected = true;
            hub.SelectedFilter = AppHubFilter.Selected;
            Assert.Equal(["winget:Fixture.App0", "msstore:Fixture.App0"], hub.SearchRows.Select(row => row.Key));
            hub.KitName = "Both sources";
            await hub.SaveKitCommand.ExecuteAsync(null);
            Assert.Equal(2, Assert.Single(hub.Kits).Kit.Packages.Count);
        }
        finally
        {
            view.DataContext = null;
            window.Content = null;
            window.Close();
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
    });

    [Fact]
    public Task Searching_replaces_the_catalog_with_a_single_result_list() => WpfTestThread.Run(async () =>
    {
        var model = new EssentialsViewModel(new EssentialNavigation(_ => false), new EssentialInstallationService(),
            new AppCenter(new SearchSim(), new TestHistory()), new AppKitStore(new FunctionalStateStore(_root)),
            new AppCenterIcons(new FunctionalStateStore(Path.Combine(_root, "icons"))));
        var hub = model.AppHub!;
        Assert.True(hub.ShowRecommended);
        Assert.False(hub.ShowSearchResults);

        hub.SearchText = "Visual Studio Code";
        await hub.SearchTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(hub.ShowRecommended);
        Assert.False(hub.ShowRecommendedHeading);
        Assert.True(hub.ShowSearchResults);
        Assert.Equal("vscode", hub.SearchRows[0].Key);
        Assert.Equal(102, hub.SearchRows.Count);

        // Categoria e links oficiais não consultam o WinGet, mas continuam em uma única lista.
        hub.SelectedCategory = AppCategory.Ide;
        Assert.False(hub.ShowRecommended);
        Assert.Equal(["vscode", "rscode"], hub.SearchRows.Select(row => row.Key));
        hub.SearchText = "RSCode";
        Assert.Equal("rscode", Assert.Single(hub.SearchRows).Key);
        Assert.Equal(LocalizationService.Current["AppHub.SearchCountOne"], hub.SearchStatus);

        hub.SearchText = "nao-existe";
        Assert.Empty(hub.SearchRows);
        Assert.Equal(hub.EmptyBody, hub.SearchStatus);

        hub.SearchText = "";
        Assert.True(hub.ShowRecommended);
        Assert.False(hub.ShowSearchResults);
    });

    private static string SourceOf(string[] args)=> args[Array.IndexOf(args, "--source") + 1];

    private static TryReserveOperation Reserve(WinGetInterruptionStore store) =>
        (PackageChangeKind kind, string target, out PackageChangeReservation? reservation) =>
        {
            reservation = new(store.BeginExternal(kind, target), () => { });
            return true;
        };

    public void Dispose()
    {
        // Another process can briefly hold a sidecar the store never creates (WINGET-UPDATE.JSON.tmp) after a MoveFileEx replace.
        // Only that sharing violation is retried; a handle the test leaks still fails the test and keeps the evidence.
        for (var attempt = 0; Directory.Exists(_root); attempt++)
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException error) when (attempt < 3 && (error.HResult & 0xFFFF) is 32 or 33)
            {
                Thread.Sleep(50);
            }
        }
    }

    private sealed class InstallerSim
    {
        private const string OfficialWinget = """
            {"Name":"winget","Arg":"https://cdn.winget.microsoft.com/cache","Type":"Microsoft.PreIndexed.Package","Data":"Microsoft.Winget.Source_8wekyb3d8bbwe","Identifier":"Microsoft.Winget.Source_8wekyb3d8bbwe","TrustLevel":["Trusted","StoreOrigin"]}
            """;
        private const string OfficialStore = """
            {"Name":"msstore","Arg":"https://storeedgefd.dsx.mp.microsoft.com/v9.0","Type":"Microsoft.Rest","Identifier":"StoreEdgeFD","TrustLevel":["Trusted"]}
            """;
        public List<string[]> Calls { get; } = [];
        public HashSet<string> Installed { get; } = [];
        public string ExactId { get; set; } = FixtureId;
        public string? MissingSource { get; init; }
        public bool NetworkFailure { get; set; }
        public bool Untrusted { get; set; }
        public bool RestartWarning { get; init; }
        public Action? OnInstall { get; init; }
        public bool StopObserved { get; private set; }

        public WinGetService Service => new(() => @"C:\Fixture\winget.exe", (start, progress, token, control, _) =>
        {
            var args = start.ArgumentList.ToArray();
            Calls.Add(args);
            ProcessRunResult result;
            if (args[0] == "source")
                result = new() { Output = [Untrusted ? "{}" : args[3] == "winget" ? OfficialWinget : OfficialStore] };
            else if (args[0] == "--version")
                result = new() { Output = ["v1.30.310"] };
            else
            {
                var source = SourceOf(args);
                var key = source + ":" + ExactId;
                result = args[0] switch
                {
                    "show" when NetworkFailure => new() { ExitCode = unchecked((int)0x80072EFD) },
                    "show" when source == MissingSource => NoResults(),
                    "show" => new() { Output = [$"Found Alpha [{ExactId}]", "Version: 2.0", "Publisher: Fixture Publisher"] },
                    "search" => new() { Output = Table("2.0") },
                    "list" => Installed.Contains(key) ? new() { Output = Table("1.0") } : NoResults(),
                    "install" => RunInstall(key, progress!, control!, token),
                    _ => throw new InvalidOperationException("Unexpected WinGet command.")
                };
            }
            return Task.FromResult(result);
        });

        private ProcessRunResult RunInstall(string key, Action<string> progress, WinGetProcessControl control, CancellationToken token)
        {
            control.PersistLaunchIntent?.Invoke();
            control.RootIdentity = new(900_000, 1234L);
            OnInstall?.Invoke();
            StopObserved = control.BatchStopRequested;
            progress("10 MB / 20 MB");
            if (!token.IsCancellationRequested && !RestartWarning) Installed.Add(key);
            return new() { Interrupted = token.IsCancellationRequested, RestartRequestedByInstaller = RestartWarning,
                Observation = new(ControlledProcessState.Exited, DelegatedProcessState.Possible) };
        }

        private List<string> Table(string version) =>
            [$"{"Name",-13}{"Id",-20}Version", new string('-', 48), $"{"Alpha",-13}{ExactId,-20}{version}"];
        private static ProcessRunResult NoResults() => new() { ExitCode = unchecked((int)0x8A150014) };
    }

    [Fact]
    public Task App_Center_prepares_WinGet_with_the_service_of_the_updates_page() => WpfTestThread.Run(async () =>
    {
        var winget = new SearchSim { Unavailable = "WinGetUnavailable" };
        var calls = 0;
        var finish = new TaskCompletionSource<WinGetComponentOutcome>();
        Action<WinGetComponentProgress>? report = null;
        Task<WinGetAvailability> Detect(CancellationToken token) => Task.FromResult(winget.Unavailable is null
            ? new WinGetAvailability { IsInstalled = true, Version = "v1.30.320" } : new WinGetAvailability());
        var preparer = new WinGetPreparer(new WinGetInterruptionStore(Path.Combine(_root, "receipts")), Detect, (progress, token) =>
        {
            calls++;
            report = progress;
            return finish.Task.WaitAsync(token);
        });
        var model = new EssentialsViewModel(new EssentialNavigation(_ => false), new EssentialInstallationService(),
            new AppCenter(winget, new TestHistory()), new AppKitStore(new FunctionalStateStore(_root)),
            new AppCenterIcons(new FunctionalStateStore(Path.Combine(_root, "icons")))) { WinGetPreparer = preparer };
        var hub = model.AppHub!;

        // Both pages ask at once and the other one insists: a single attempt answers them.
        var open = model.OpenAppCenterCommand.ExecuteAsync(null);
        Assert.True(hub.IsLoading);
        WinGetComponentProgress? seen = null;
        var other = preparer.EnsureAsync(step => seen = step, CancellationToken.None, retry: true);
        Assert.NotNull(seen);
        report!(new(true, .42, Downloading: true));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal(42, hub.CheckProgressValue);
        Assert.False(hub.CheckProgressIndeterminate);
        hub.CancelRefreshCommand.Execute(null);
        await Task.WhenAll(open, other).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, calls);
        Assert.False(hub.IsLoading);
        Assert.NotNull(hub.Error);
        Assert.Equal(WinGetComponentOutcome.Cancelled, model.WinGetProblem);

        // Another visit waits for the interval; the person does not.
        await model.OpenAppCenterCommand.ExecuteAsync(null);
        Assert.Equal(1, calls);
        winget.Unavailable = null;
        finish.SetResult(WinGetComponentOutcome.Registered);
        await model.RetryWinGetAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, calls);
        Assert.Null(hub.Error);
        Assert.Null(model.InstallationAvailabilityReason);
    });

    private sealed class SearchSim : IAppWinGet, IAppCatalogSource
    {
        public string? Unavailable { get; set; }
        public Task<string?> CheckAppInstallationAsync(CancellationToken token) => Task.FromResult(Unavailable);
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<AppCatalogResult> QueryAsync(AppCatalogQuery query, CancellationToken token)
        {
            if (query.Text == "old")
            {
                Entered.SetResult();
                try { await Task.Delay(Timeout.Infinite, token); }
                finally { Cancelled.SetResult(); }
            }

            return new(AppCatalogState.Ready, Enumerable.Range(0, 100).Select(index => new AppCatalogEntry(new WinGetPackage
            {
                Id = $"Fixture.App{index}", Name = $"Fixture {index}", Source = query.Source
            }, new(EssentialState.NotInstalled))).ToArray());
        }

        public Task<AppCatalogDetail> ReadDetailAsync(AppPackageIdentity identity, CancellationToken token) =>
            Task.FromResult(new AppCatalogDetail(null, AppCatalogState.Ready));
        public Task<EssentialDetection> DetectAppAsync(string id, CancellationToken token) => throw new NotSupportedException();
        public Task<ProcessRunResult> InstallAppAsync(string id, Action<string, double?> stage, WinGetProcessControl control,
            CancellationToken token) => throw new NotSupportedException();
    }

    private sealed class TestHistory : IHistoryService
    {
        public List<HistoryRecord> Records { get; } = [];
        public Task AddAsync(HistoryRecord record) { Records.Add(record); return Task.CompletedTask; }
        public Task<IReadOnlyList<HistoryRecord>> QueryAsync(HistoryFilter filter) => Task.FromResult<IReadOnlyList<HistoryRecord>>(Records);
        public Task<IReadOnlyList<HistoryRecord>> RecentAsync(int count) => throw new NotSupportedException();
        public Task<int> ClearAsync() => throw new NotSupportedException();
        public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff) => throw new NotSupportedException();
    }
}
