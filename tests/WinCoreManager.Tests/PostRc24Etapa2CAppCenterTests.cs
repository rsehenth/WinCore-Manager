using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>
/// Etapa 2C pós-RC.24 — a Central de Apps mostra o progresso real da verificação de
/// aplicativos instalados, sem os indicadores redundantes de três pontos.
/// </summary>
public sealed class PostRc24Etapa2CAppCenterTests
{
    [Fact]
    public void Local_app_inventory_uses_exact_registry_ids_and_registered_store_families()
    {
        var registry = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Google.Chrome"] = "123",
            ["Microsoft.EdgeWebView2Runtime"] = null,
            ["9NKSQGP7F2NH"] = "foreign",
        };
        var store = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["5319275A.WhatsAppDesktop_cv1g1gvanyjgm"] = "2.1",
            ["Microsoft.GamingApp_fake"] = "9",
        };
        Assert.Equal(new(EssentialState.Installed, "123"), WinGetService.MatchLocal(new("google.chrome", "winget"), registry, store));
        Assert.Equal(new(EssentialState.Installed), WinGetService.MatchLocal(new("Microsoft.EdgeWebView2Runtime", "winget"), registry, store));
        Assert.Equal(new(EssentialState.Installed, "2.1"), WinGetService.MatchLocal(new("9NKSQGP7F2NH", "msstore"), registry, store));
        Assert.Null(WinGetService.MatchLocal(new("9MV0B5HZVK9Z", "msstore"), registry, store));
        Assert.Null(WinGetService.MatchLocal(new("Google.Chrome.Beta", "winget"), registry, store));
        Assert.Null(WinGetService.MatchLocal(new("Google.Chrome", "msstore"), registry, store));
    }

    [Theory]
    [InlineData("firefox", "Mozilla Firefox (x64 pt-BR)", "Mozilla Firefox", true)]
    [InlineData("firefox", "Mozilla Firefox ESR (x64 pt-BR)", "Mozilla Firefox ESR", false)]
    [InlineData("discord", "Discord", "Discord", true)]
    [InlineData("discord", "Discord Canary", "DiscordCanary", false)]
    [InlineData("brave", "Brave", "BraveSoftware Brave-Browser", true)]
    [InlineData("brave", "Brave Beta", "BraveSoftware Brave-Browser-Beta", false)]
    public void Unmatched_registry_registration_requires_an_exact_catalog_probe(
        string appId, string display, string registration, bool expected)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { registration };
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            display, WinGetService.NormalizedRegistrationName(display),
        };
        Assert.Equal(expected, WinGetService.HasRecommendedRegistration(AppCenterCatalog.PackageFor(appId)!, keys, names));
    }

    [Fact]
    public async Task Recommended_check_reuses_one_fresh_snapshot_per_run()
    {
        var probe = new Probe { UseBatch = true };
        var service = new AppCenter(probe, new FakeHistoryService());

        var installed = await service.DetectAsync(default);
        Assert.Equal(EssentialState.Installed, installed["chrome"].State);
        probe.BatchState = EssentialState.NotInstalled;
        var removed = await service.DetectAsync(default);
        Assert.Equal(EssentialState.NotInstalled, removed["chrome"].State);
        Assert.Equal(2, probe.BatchCalls);
        Assert.Equal(0, probe.Calls);
    }

    private sealed class Probe : IAppWinGet, IEssentialInstallationService
    {
        public TaskCompletionSource Entered { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool GateFirst { get; set; } = true;
        public bool Throw { get; set; }
        public Func<WinGetPackage, EssentialDetection> Result { get; set; } = _ => new(EssentialState.NotVerified);
        public int Calls => _calls;
        public bool UseBatch { get; init; }
        public EssentialState BatchState { get; set; } = EssentialState.Installed;
        public int BatchCalls { get; private set; }

        public Task<IReadOnlyDictionary<AppPackageIdentity, EssentialDetection>?> ReadRecommendedInventoryAsync(
            IReadOnlyList<WinGetPackage> packages, bool catalogAvailable, CancellationToken token)
        {
            if (!UseBatch) return Task.FromResult<IReadOnlyDictionary<AppPackageIdentity, EssentialDetection>?>(null);
            token.ThrowIfCancellationRequested();
            BatchCalls++;
            return Task.FromResult<IReadOnlyDictionary<AppPackageIdentity, EssentialDetection>?>(
                packages.ToDictionary(AppPackageIdentity.From, _ => new EssentialDetection(BatchState)));
        }
        private int _calls;

        public void Reset()
        {
            Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _calls = 0;
        }

        public async Task<EssentialDetection> DetectAppAsync(WinGetPackage package, CancellationToken token)
        {
            if (Interlocked.Increment(ref _calls) == 1 && GateFirst)
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(token);
            }
            token.ThrowIfCancellationRequested();
            if (Throw) throw new InvalidDataException("fixture");
            return Result(package);
        }

        public Task<EssentialDetection> DetectAppAsync(string id, CancellationToken token) =>
            AppCenterCatalog.PackageFor(id) is { } package ? DetectAppAsync(package, token)
                : Task.FromResult(new EssentialDetection(EssentialState.NotVerified));

        public Task<IReadOnlyDictionary<string, EssentialDetection>> DetectAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyDictionary<string, EssentialDetection>>(new Dictionary<string, EssentialDetection>());

        public Task<ProcessRunResult> InstallAppAsync(string id, Action<string, double?> stage,
            WinGetProcessControl control, CancellationToken token) => throw new NotSupportedException();

        public Task<ProcessRunResult> InstallAppAsync(WinGetPackage package, Action<string, double?> stage,
            WinGetProcessControl control, CancellationToken token) => throw new NotSupportedException();
    }

    private static EssentialsViewModel CreateModel(Probe probe)
    {
        var settings = new TestSettings();
        Directory.CreateDirectory(settings.DataDirectory);
        var store = new FunctionalStateStore(settings.DataDirectory);
        return new EssentialsViewModel(new EssentialNavigation(_ => false), probe,
            new AppCenter(probe, new HistoryService(settings)), new AppKitStore(store), null!);
    }

    private static string Text(string key) => LocalizationService.Current[key];

    [Fact]
    public async Task Probe_is_called_by_the_detection_service()
    {
        var probe = new Probe();
        var service = new AppCenter(probe, new FakeHistoryService());
        var task = service.DetectAsync(default, new Progress<AppCenterCheckProgress>(_ => { }));
        await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        probe.Release.SetResult();
        await task;
    }

    [Fact]
    public Task Progress_reports_real_counts_and_current_app() => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply("pt-BR");
        var probe = new Probe();
        var model = CreateModel(probe);
        var hub = model.AppHub!;
        var clock = Stopwatch.StartNew();
        var refresh = model.RefreshAppCenterCommand.ExecuteAsync(null);
        try
        {
            await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5));
            Assert.Equal(AppCenterCheckStage.Catalog, model.AppCenterCheckStage);
            Assert.True(model.AppCenterCheckTotal > 0);
            Assert.Equal(0, model.AppCenterCheckCompleted);
            Assert.False(string.IsNullOrWhiteSpace(model.AppCenterCheckCurrent));
            Assert.False(hub.CheckProgressIndeterminate);
            Assert.Equal("0%", hub.CheckPercentText);
            Assert.Equal(LocalizationService.Current.Format("AppHub.CheckCount", 0, model.AppCenterCheckTotal),
                hub.CheckCountText);
            Assert.Equal(Text("AppHub.CheckPhaseApps"), hub.CheckPhaseText);
            Assert.Contains("00:", hub.CheckElapsedText);
        }
        finally
        {
            probe.Release.TrySetResult();
        }
        await refresh;

        Assert.Equal(AppCenterCheckStage.Completed, model.AppCenterCheckStage);
        Assert.Equal(model.AppCenterCheckTotal, model.AppCenterCheckCompleted);
        Assert.Equal(model.AppCenterCheckTotal, model.AppCenterCheckVerified);
        Assert.True(hub.ShowCheckSummary);
        Assert.False(hub.ShowCheckProgress);
        Assert.Contains(model.AppCenterCheckTotal.ToString(), hub.CheckSummaryTitle);
        Assert.False(string.IsNullOrWhiteSpace(hub.CheckSummaryDetail));
    });

    [Fact]
    public Task Cancellation_stops_the_progress_and_shows_a_clear_summary() => WpfTestThread.Run(async () =>
    {
        var probe = new Probe();
        var model = CreateModel(probe);
        var hub = model.AppHub!;
        var refresh = model.RefreshAppCenterCommand.ExecuteAsync(null);
        try
        {
            await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            model.RefreshAppCenterCancelCommand.Execute(null);
        }
        finally
        {
            probe.Release.TrySetResult();
        }
        await refresh;

        Assert.Equal(AppCenterCheckStage.Cancelled, model.AppCenterCheckStage);
        Assert.False(model.AppCenterChecked);
        Assert.True(hub.ShowCheckSummary);
        Assert.False(hub.ShowCheckProgress);
        Assert.Equal(Text("AppHub.CheckCancelled"), hub.CheckSummaryTitle);
        Assert.Equal("", hub.CheckSummaryDetail);
    });

    [Fact]
    public Task Failure_stops_the_progress_and_keeps_the_error() => WpfTestThread.Run(async () =>
    {
        var probe = new Probe { GateFirst = false, Throw = true };
        var model = CreateModel(probe);
        var hub = model.AppHub!;
        await model.RefreshAppCenterCommand.ExecuteAsync(null);

        Assert.Equal(AppCenterCheckStage.Failed, model.AppCenterCheckStage);
        Assert.Equal("RefreshFailed", model.AppCenterError);
        Assert.False(hub.ShowCheckPanel);
        Assert.False(hub.ShowCheckProgress);
        Assert.False(string.IsNullOrWhiteSpace(hub.Error));
    });

    [Fact]
    public Task Summary_separates_installed_not_installed_and_unconfirmed() => WpfTestThread.Run(async () =>
    {
        var probe = new Probe
        {
            GateFirst = false,
            Result = package => package.Id switch
            {
                "Google.Chrome" => new(EssentialState.Installed, "1.0"),
                "Mozilla.Firefox" => new(EssentialState.NotInstalled),
                _ => new(EssentialState.NotVerified),
            },
        };
        var model = CreateModel(probe);
        var hub = model.AppHub!;
        await model.RefreshAppCenterCommand.ExecuteAsync(null);

        Assert.Equal(1, model.AppCenterCheckInstalled);
        Assert.Equal(1, model.AppCenterCheckNotInstalled);
        Assert.Equal(model.AppCenterCheckTotal - 2, model.AppCenterCheckNotVerified);
        Assert.Equal(model.AppCenterCheckTotal, model.AppCenterCheckVerified);
        Assert.Contains("1", hub.CheckSummaryDetail);
        Assert.Contains((model.AppCenterCheckTotal - 2).ToString(), hub.CheckSummaryDetail);
    });

    [Fact]
    public Task Restart_resets_counts_before_reporting_new_progress() => WpfTestThread.Run(async () =>
    {
        var probe = new Probe { GateFirst = false };
        var model = CreateModel(probe);
        await model.RefreshAppCenterCommand.ExecuteAsync(null);
        Assert.Equal(AppCenterCheckStage.Completed, model.AppCenterCheckStage);
        Assert.True(model.AppCenterCheckTotal > 0);

        probe.Reset();
        probe.GateFirst = true;
        var refresh = model.RefreshAppCenterCommand.ExecuteAsync(null);
        try
        {
            await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(AppCenterCheckStage.Catalog, model.AppCenterCheckStage);
            Assert.Equal(0, model.AppCenterCheckCompleted);
            Assert.False(string.IsNullOrWhiteSpace(model.AppCenterCheckCurrent));
        }
        finally
        {
            probe.Release.TrySetResult();
        }
        await refresh;
        Assert.Equal(AppCenterCheckStage.Completed, model.AppCenterCheckStage);
    });

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark)]
    [InlineData("pt-BR", AppTheme.Light)]
    [InlineData("en-US", AppTheme.Dark)]
    [InlineData("en-US", AppTheme.Light)]
    public Task Panel_replaces_the_redundant_loaders_and_keeps_texts_readable(string language, AppTheme theme) =>
        WpfTestThread.Run(async () =>
        {
            LocalizationService.Current.Apply(language);
            ThemeResources.Install(Application.Current.Resources, theme);
            var probe = new Probe();
            var model = CreateModel(probe);
            var hub = model.AppHub!;
            var page = new AppHubView { DataContext = hub };
            var window = new Window { Content = page, Width = 1080, Height = 720, ShowInTaskbar = false, ShowActivated = false };
            var refresh = model.RefreshAppCenterCommand.ExecuteAsync(null);
            try
            {
                window.Show();
                await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();

                var panel = Assert.IsType<Border>(page.FindName("CheckProgressPanel"));
                var bar = Assert.IsType<ProgressBar>(page.FindName("CheckInstalledProgress"));
                Assert.True(panel.IsVisible && bar.IsVisible);
                Assert.DoesNotContain(Descendants<WinCoreLoader>(panel), loader => loader.IsVisible);
                Assert.Contains(Descendants<TextBlock>(panel), text => text.IsVisible && text.Text == hub.CheckPhaseText);
                Assert.Contains(Descendants<TextBlock>(panel), text => text.IsVisible && text.Text == hub.CheckCountText);
                Capture(page, $"{language}-{theme}-progresso");
            }
            finally
            {
                probe.Release.TrySetResult();
                await refresh;
                window.Close();
            }
        });

    [Fact]
    public Task Installed_card_exposes_a_non_selectable_check_and_keeps_pending_states_selectable() =>
        WpfTestThread.Run(async () =>
        {
            LocalizationService.Current.Apply("pt-BR");
            var probe = new Probe
            {
                GateFirst = false,
                Result = package => package.Id switch
                {
                    "Google.Chrome" => new(EssentialState.Installed, "1.0"),
                    "Mozilla.Firefox" => new(EssentialState.NotInstalled),
                    _ => new(EssentialState.NotVerified),
                },
            };
            var model = CreateModel(probe);
            var hub = model.AppHub!;
            await model.RefreshAppCenterCommand.ExecuteAsync(null);

            var installed = hub.CatalogCards.Single(card => card.Key == "chrome");
            Assert.True(installed.Installed);
            Assert.False(installed.CanSelect);
            Assert.False(installed.ShowSelectLabel);
            installed.IsSelected = true;
            Assert.False(model.IsAppSelected("chrome"));

            var missing = hub.CatalogCards.Single(card => card.Key == "firefox");
            Assert.False(missing.Installed);
            Assert.True(missing.CanSelect);
            Assert.True(missing.ShowSelectLabel);
            missing.IsSelected = true;
            Assert.True(model.IsAppSelected("firefox"));
            missing.IsSelected = false;

            var unverified = hub.CatalogCards.Single(card => card.Key == "brave");
            Assert.False(unverified.Installed);
            Assert.True(unverified.CanSelect);
            Assert.True(unverified.ShowSelectLabel);
            unverified.IsSelected = true;
            Assert.True(model.IsAppSelected("brave"));
        });

    [Fact]
    public Task Selection_made_before_the_check_is_removed_when_the_app_is_found_installed() =>
        WpfTestThread.Run(async () =>
        {
            var probe = new Probe { GateFirst = false, Result = _ => new(EssentialState.NotInstalled) };
            var model = CreateModel(probe);
            var hub = model.AppHub!;
            var chrome = hub.CatalogCards.Single(card => card.Key == "chrome");
            Assert.True(chrome.CanSelect);
            chrome.IsSelected = true;
            Assert.True(model.IsAppSelected("chrome"));

            probe.Result = package => package.Id == "Google.Chrome"
                ? new(EssentialState.Installed, "1.0") : new(EssentialState.NotInstalled);
            await model.RefreshAppCenterCommand.ExecuteAsync(null);

            Assert.False(model.IsAppSelected("chrome"));
            Assert.True(chrome.Installed);
            Assert.False(chrome.CanSelect);
        });

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark)]
    [InlineData("pt-BR", AppTheme.Light)]
    public Task Installed_card_renders_the_check_badge_in_place_of_the_selector(string language, AppTheme theme) =>
        WpfTestThread.Run(async () =>
        {
            var locale = LocalizationService.Current;
            locale.Apply(language);
            ThemeResources.Install(Application.Current.Resources, theme);
            var probe = new Probe
            {
                GateFirst = false,
                Result = package => package.Id switch
                {
                    "Google.Chrome" => new(EssentialState.Installed, "1.0"),
                    "Mozilla.Firefox" => new(EssentialState.NotInstalled),
                    _ => new(EssentialState.NotVerified),
                },
            };
            var model = CreateModel(probe);
            var hub = model.AppHub!;
            var page = new AppHubView { DataContext = hub };
            var window = new Window
            {
                Content = page, Width = 1080, Height = 720,
                ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
            };
            try
            {
                window.Show();
                await model.RefreshAppCenterCommand.ExecuteAsync(null);
                hub.SelectedCategory = AppCategory.Browser;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();

                var catalog = Assert.IsType<ListBox>(page.FindName("CatalogApps"));
                var installedCard = hub.CatalogCards.Single(card => card.Key == "chrome");
                var installedCheck = Descendants<CheckBox>(catalog)
                    .Single(item => ReferenceEquals(item.DataContext, installedCard));
                Assert.False(installedCheck.IsEnabled);
                var installedBadge = Badge(catalog, installedCard);
                Assert.True(installedBadge.IsVisible);
                Assert.False(installedBadge.IsHitTestVisible);
                Assert.Equal(locale["AppHub.InstalledBadgeTooltip"], installedBadge.ToolTip);
                Assert.Equal(locale["AppHub.InstalledBadgeTooltip"], AutomationProperties.GetName(installedBadge));
                Assert.Equal("\uE73E", Assert.Single(Descendants<TextBlock>(installedBadge)).Text);
                Assert.Same(Application.Current.FindResource("SuccessBrush"), installedBadge.BorderBrush);

                var missingCard = hub.CatalogCards.Single(card => card.Key == "firefox");
                var missingCheck = Descendants<CheckBox>(catalog)
                    .Single(item => ReferenceEquals(item.DataContext, missingCard));
                Assert.True(missingCheck.IsEnabled);
                Assert.False(Badge(catalog, missingCard).IsVisible);

                var unverifiedCard = hub.CatalogCards.Single(card => card.Key == "brave");
                var unverifiedCheck = Descendants<CheckBox>(catalog)
                    .Single(item => ReferenceEquals(item.DataContext, unverifiedCard));
                Assert.True(unverifiedCheck.IsEnabled);
                Assert.False(Badge(catalog, unverifiedCard).IsVisible);

                static Border Badge(DependencyObject root, AppHubCard card) =>
                    Descendants<Border>(root).Single(item =>
                        ReferenceEquals(item.DataContext, card) && item.Name == "InstalledBadge");
            }
            finally
            {
                window.Close();
                ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
            }
        });

    [Fact]
    public void Installed_badge_tooltip_resources_cover_pt_br_and_en_us()
    {
        Assert.Equal("Este aplicativo já está instalado.", LocalizationService.Resources.GetString(
            "AppHub.InstalledBadgeTooltip", CultureInfo.GetCultureInfo("pt-BR")));
        Assert.Equal("This app is already installed.", LocalizationService.Resources.GetString(
            "AppHub.InstalledBadgeTooltip", CultureInfo.GetCultureInfo("en-US")));
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static void Capture(FrameworkElement element, string name)
    {
        var directory = Environment.GetEnvironmentVariable("WINCORE_APPCENTER_REVIEW_DIR");
        if (string.IsNullOrEmpty(directory)) directory = Environment.GetEnvironmentVariable("WINCORE_ETAPA4_SCREENSHOTS");
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory);
        var bounds = new Rect(element.RenderSize);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle((Brush)Application.Current.FindResource("WindowBgBrush"), null, bounds);
            drawing.DrawRectangle(new VisualBrush(element) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds },
                null, bounds);
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width), (int)Math.Ceiling(bounds.Height),
            96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(directory, name + ".png"));
        encoder.Save(output);
    }
}
