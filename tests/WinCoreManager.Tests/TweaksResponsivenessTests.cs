using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed class TweaksResponsivenessTests
{
    private static readonly PackagedBackgroundApp Calculator = new("Microsoft.WindowsCalculator_8wekyb3d8bbwe",
        "Microsoft.WindowsCalculator_1.0.0.0_x64__8wekyb3d8bbwe", "CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US", null, "");

    [Fact]
    public Task Dispatcher_processes_input_while_background_policy_is_blocked() => WpfTestThread.Run(async () =>
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        using var platform = new DelayedApps { HoldPolicy = true };
        var user = WindowsSessionCapabilities.CurrentUserSid();
        var model = CreateModel(platform);
        var heartbeat = Task.Run(async () =>
        {
            try
            {
                await platform.PolicyEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                return await dispatcher.InvokeAsync(() => dispatcher.CheckAccess() && !platform.ReleasePolicy.IsSet, DispatcherPriority.Input).Task
                    .WaitAsync(TimeSpan.FromSeconds(1));
            }
            finally { platform.ReleasePolicy.Set(); }
        });

        var refresh = model.RefreshCommand.ExecuteAsync(null);
        try
        {
            Assert.True(await heartbeat);
            Assert.Equal(user, platform.PolicyUser);
        }
        finally
        {
            platform.Packages.TrySetResult([]);
            await refresh.WaitAsync(TimeSpan.FromSeconds(5));
        }
    });

    [Fact]
    public Task Ready_settings_accept_commands_while_AppX_is_pending() => WpfTestThread.Run(async () =>
    {
        using var platform = new DelayedApps();
        var model = CreateModel(platform);
        var refresh = model.RefreshCommand.ExecuteAsync(null);
        try
        {
            await platform.PackagesEntered.Task.WaitAsync(TimeSpan.FromSeconds(4));
            var dispatcher = Dispatcher.CurrentDispatcher;
            Assert.True(await dispatcher.InvokeAsync(dispatcher.CheckAccess, DispatcherPriority.Input));
            await Until(() => model.Power.Count > 0 && model.FolderOptions.Count > 0);
            var row = model.FolderOptions[0];
            row.Choice = row.Choices.First(choice => choice.Value != row.Reading.Current);
            Assert.True(model.ApplyCommand.CanExecute(row));
            Assert.True(model.OpenPerformanceCommand.CanExecute(null));
            Assert.False(refresh.IsCompleted);
        }
        finally
        {
            platform.Packages.TrySetResult([]);
            await refresh.WaitAsync(TimeSpan.FromSeconds(5));
        }
    });

    [Fact]
    public Task Folder_visual_and_restore_publish_while_power_and_AppX_are_pending() => WpfTestThread.Run(async () =>
    {
        using var platform = new DelayedApps();
        using var power = new DelayedPower();
        var fixture = new WindowsFeaturesFixture();
        var service = new TweakService(power, fixture.Journal, new FakeHistoryService(), fixture.Tools);
        var model = CreateModel(platform, fixture, service: service);
        var load = model.OpenAsync();
        try
        {
            await power.Started.Task.WaitAsync(TimeSpan.FromSeconds(4));
            await platform.PackagesEntered.Task.WaitAsync(TimeSpan.FromSeconds(4));
            await Until(() => model.FolderOptions.Count == 2 && model.OpenPerformanceCommand.CanExecute(null) && model.RestoreDescription.Length > 0);
            Assert.True(model.CanEditFolders);
            Assert.True(model.IsPowerLoading);
            Assert.Empty(model.Power);
            Assert.True(model.BackgroundApps!.IsLoading);
            Assert.False(load.IsCompleted);
        }
        finally
        {
            power.Release.Set();
            platform.Packages.TrySetResult([]);
            await load.WaitAsync(TimeSpan.FromSeconds(5));
        }
    });

    [Fact]
    public Task Duplicate_requests_join_and_warm_return_reuses_rows_but_reads_live_settings() => WpfTestThread.Run(async () =>
    {
        using var platform = new DelayedApps();
        var fixture = new WindowsFeaturesFixture();
        var clock = new ProbeClock();
        var model = CreateModel(platform, fixture, time: clock);
        var apps = model.BackgroundApps!;
        var first = model.OpenAsync();
        await platform.PackagesEntered.Task.WaitAsync(TimeSpan.FromSeconds(4));
        var manualWhileLoading = model.RefreshCommand.ExecuteAsync(null);
        Assert.Same(first, model.OpenAsync());
        Assert.Same(apps.RefreshAsync(), apps.RefreshIfStaleAsync());
        platform.Packages.TrySetResult([Calculator]);
        await Task.WhenAll(first, manualWhileLoading).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, platform.PackageReads);

        var originalRows = apps.Visible;
        Assert.Single(originalRows);
        var address = new TweakAddress(TweakSetting.HiddenFiles);
        fixture.System.Values[address] = new(1u);
        await model.OpenAsync();
        Assert.Same(originalRows, apps.Visible);
        Assert.Equal(1, platform.PackageReads);
        Assert.Equal(1u, model.FolderOptions.Single(row => row.Reading.Address == address).Reading.Current?.Number);

        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(2, platform.PackageReads);
        clock.Advance(TimeSpan.FromSeconds(31));
        await model.OpenAsync();
        Assert.Equal(3, platform.PackageReads);
    });

    [Fact]
    public Task Refresh_reuses_identical_settings_rows_and_replaces_edited_or_changed_rows() => WpfTestThread.Run(async () =>
    {
        using var platform = new DelayedApps();
        var fixture = new WindowsFeaturesFixture();
        var model = CreateModel(platform, fixture);
        platform.Packages.SetResult([Calculator]);
        await model.OpenAsync();

        var power = model.Power;
        var folders = model.FolderOptions;
        var changedCollections = new List<string>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(model.Power) or nameof(model.FolderOptions))
                changedCollections.Add(args.PropertyName);
        };
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Same(power, model.Power);
        Assert.Same(folders, model.FolderOptions);
        Assert.Empty(changedCollections);

        var edited = folders[0];
        edited.Choice = edited.Choices.First(choice => choice.Value != edited.Reading.Current);
        Assert.True(model.ApplyCommand.CanExecute(edited));
        await model.OpenAsync();
        Assert.False(model.ApplyCommand.CanExecute(edited));
        Assert.False(model.FolderOptions[0].Changed);
        Assert.Equal([nameof(model.FolderOptions)], changedCollections);

        var hiddenFiles = new TweakAddress(TweakSetting.HiddenFiles);
        fixture.System.Values[hiddenFiles] = new(1u);
        await model.OpenAsync();
        Assert.Same(power, model.Power);
        Assert.Equal(1u, model.FolderOptions.Single(row => row.Reading.Address == hiddenFiles).Reading.Current?.Number);
        Assert.Equal([nameof(model.FolderOptions), nameof(model.FolderOptions)], changedCollections);
    });

    [Fact]
    public Task Tweaks_uses_shared_control_styles_without_a_page_dictionary_copy() => WpfTestThread.Run(() =>
    {
        var appStyle = Application.Current.FindResource("CardBorder");
        var first = new TweaksPage();
        var second = new TweaksPage();
        Assert.Same(appStyle, first.FindResource("CardBorder"));
        Assert.Same(appStyle, second.FindResource("CardBorder"));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Cancel_discards_late_data_and_failure_and_empty_inventory_are_distinct() => WpfTestThread.Run(async () =>
    {
        using var platform = new DelayedApps();
        var model = CreateModel(platform);
        var apps = model.BackgroundApps!;
        platform.Packages.SetResult([Calculator]);
        await model.OpenAsync();
        var row = Assert.Single(apps.Visible);
        row.Choice = row.Choices.Single(choice => choice.Value == BackgroundAppPermission.Blocked);
        Assert.True(apps.ApplyCommand.CanExecute(null));

        platform.ResetPackages(ignoreCancellation: true);
        var refresh = model.RefreshCommand.ExecuteAsync(null);
        await platform.PackagesEntered.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.True(apps.CancelLoadCommand.CanExecute(null));
        Assert.False(apps.ApplyCommand.CanExecute(null));
        apps.CancelLoadCommand.Execute(null);
        Assert.True(platform.PackageToken.IsCancellationRequested);
        platform.Packages.SetResult([Calculator]);
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(apps.Visible);
        Assert.False(apps.ShowEmptyInventory);
        Assert.Contains("Message.BackgroundScanCanceled", apps.Status.Keys);

        platform.ResetPackages();
        platform.Packages.SetResult(null);
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Contains("Message.BackgroundInventoryUnavailable", apps.Status.Keys);
        Assert.False(apps.ShowEmptyInventory);
        Assert.False(apps.RestoreCommand.CanExecute(null));
        Assert.True(model.CanEditFolders);
        Assert.True(model.OpenPerformanceCommand.CanExecute(null));

        platform.ResetPackages();
        platform.Packages.SetResult([]);
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.True(apps.ShowEmptyInventory);
        Assert.Empty(apps.Status.Keys);
    });

    [Fact]
    public Task Apply_and_undo_use_live_values_and_SQLite_while_AppX_is_pending() => WpfTestThread.Run(async () =>
    {
        using var platform = new DelayedApps();
        var history = new HistoryService(new TestSettings());
        var fixture = new WindowsFeaturesFixture(history);
        var model = CreateModel(platform, fixture, history);
        var load = model.OpenAsync();
        try
        {
            await platform.PackagesEntered.Task.WaitAsync(TimeSpan.FromSeconds(4));
            await Until(() => model.FolderOptions.Count > 0 && model.CanEditFolders);
            var row = model.FolderOptions[0];
            row.Choice = row.Choices.Single(choice => choice.Value.Number == 1u);
            await model.ApplyCommand.ExecuteAsync(row).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1u, fixture.System.Values[row.Reading.Address].Number);
            Assert.True(model.UndoCommand.CanExecute(null));
            await model.UndoCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(0u, fixture.System.Values[row.Reading.Address].Number);
            Assert.Equal(2, fixture.Confirmation.Requests.Count);
            Assert.True(model.BackgroundApps!.IsLoading);
            Assert.False(load.IsCompleted);

            var records = await history.RecentAsync(5);
            Assert.Equal(2, records.Count);
            Assert.All(records, record =>
            {
                Assert.Equal(HistoryType.Tweak, record.Type);
                Assert.Equal(HistoryStatus.Success, record.Status);
            });
            Assert.Equal(1, platform.PackageReads);
        }
        finally
        {
            platform.Packages.TrySetResult([]);
            await load.WaitAsync(TimeSpan.FromSeconds(5));
        }
    });

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, "Carregando aplicativos em segundo plano...", "Isso pode levar alguns segundos.")]
    [InlineData("pt-BR", AppTheme.Light, "Carregando aplicativos em segundo plano...", "Isso pode levar alguns segundos.")]
    [InlineData("en-US", AppTheme.Dark, "Loading background apps...", "This may take a few seconds.")]
    [InlineData("en-US", AppTheme.Light, "Loading background apps...", "This may take a few seconds.")]
    public Task Loader_uses_localized_text_and_stops_on_completion(string language, AppTheme theme, string title, string hint) => WpfTestThread.Run(async () =>
    {
        using var platform = new DelayedApps();
        var model = CreateModel(platform);
        ThemeResources.Install(Application.Current.Resources, theme);
        LocalizationService.Current.Apply(language);
        var page = new TweaksPage { DataContext = model };
        var window = new Window { Width = 840, Height = 420, ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Content = page };
        var load = model.OpenAsync();
        try
        {
            window.Show();
            await platform.PackagesEntered.Task.WaitAsync(TimeSpan.FromSeconds(4));
            window.UpdateLayout();
            var loading = Assert.IsType<Grid>(page.FindName("BackgroundAppsLoading"));
            var loader = Assert.Single(Descendants<WinCoreLoader>(loading));
            Assert.Equal(3, loader.Children.Count);
            Assert.True(loading.IsVisible);
            Assert.Contains(Descendants<TextBlock>(loading), text => text.Text == title);
            Assert.Contains(Descendants<TextBlock>(loading), text => text.Text == hint);
            Assert.Equal(SystemParameters.ClientAreaAnimation, loader.IsAnimating);
            Assert.False(model.BackgroundApps!.ShowEmptyInventory);

            platform.Packages.SetResult([Calculator]);
            await load.WaitAsync(TimeSpan.FromSeconds(5));
            window.UpdateLayout();
            Assert.False(loading.IsVisible);
            Assert.False(loader.IsAnimating);
            Assert.Single(Assert.IsType<ItemsControl>(page.FindName("BackgroundAppsList")).Items);
        }
        finally
        {
            platform.Packages.TrySetResult([]);
            await load.WaitAsync(TimeSpan.FromSeconds(5));
            window.Close();
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        }
    });

    private static IEnumerable<T> Descendants<T>(DependencyObject node) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    [Fact]
    public Task Hidden_and_unloaded_loader_removes_the_pulse_clock() => WpfTestThread.Run(async () =>
    {
        var loader = new WinCoreLoader();
        var window = new Window { Content = loader, ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };
        void AssertStatic()
        {
            Assert.False(loader.IsAnimating);
            Assert.All(loader.Children.Cast<Ellipse>(), dot =>
            {
                Assert.False(dot.HasAnimatedProperties);
                Assert.False(Assert.IsType<ScaleTransform>(dot.RenderTransform).HasAnimatedProperties);
            });
        }

        try
        {
            window.Show();
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            if (!SystemParameters.ClientAreaAnimation)
            {
                AssertStatic();
                return;
            }

            async Task StopAndVerifyAsync(Action stop)
            {
                var clock = Assert.IsType<System.Windows.Media.Animation.ClockGroup>(loader.PulseClock);
                Assert.Equal(6, clock.Children.Count);
                var removed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                clock.RemoveRequested += (_, _) => removed.TrySetResult();
                stop();
                await removed.Task.WaitAsync(TimeSpan.FromSeconds(4));
                AssertStatic();
            }

            await StopAndVerifyAsync(() => loader.Visibility = Visibility.Collapsed);
            loader.Visibility = Visibility.Visible;
            await StopAndVerifyAsync(() => window.Content = null);
        }
        finally { window.Close(); }
    });

    internal static TweaksViewModel CreateModel(DelayedApps platform, WindowsFeaturesFixture? fixture = null,
        IHistoryService? history = null, TimeProvider? time = null, TweakService? service = null)
    {
        history ??= new FakeHistoryService();
        fixture ??= new WindowsFeaturesFixture(history);
        var apps = new BackgroundAppsViewModel(new BackgroundAppsService(platform,
            new MemoryAppsJournal(), history), fixture.Confirmation, time);
        return new(service ?? fixture.Tweaks, fixture.Restore, fixture.Confirmation, apps);
    }

    private static async Task Until(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        while (!predicate()) await Task.Delay(10, timeout.Token);
    }

    internal sealed class DelayedApps : IBackgroundAppsPlatform, IDisposable
    {
        public bool HoldPolicy { get; init; }
        public TaskCompletionSource PolicyEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim ReleasePolicy { get; } = new();
        public TaskCompletionSource PackagesEntered { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<IReadOnlyList<PackagedBackgroundApp>?> Packages { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken PackageToken { get; private set; }
        public string? PolicyUser { get; private set; }
        public bool IgnoreCancellation { get; private set; }
        public int PackageReads { get; private set; }

        public BackgroundAppsPolicy ReadPolicy(CancellationToken token = default)
        {
            PolicyUser = WindowsSessionCapabilities.CurrentUserSid();
            PolicyEntered.TrySetResult();
            if (HoldPolicy && !ReleasePolicy.Wait(TimeSpan.FromSeconds(6))) throw new TimeoutException();
            return BackgroundAppsPolicy.Default;
        }

        public Task<IReadOnlyList<PackagedBackgroundApp>?> ReadPackagedAppsAsync(CancellationToken token)
        {
            PackageToken = token;
            PackageReads++;
            PackagesEntered.TrySetResult();
            return IgnoreCancellation ? Packages.Task : Packages.Task.WaitAsync(token);
        }

        public void ResetPackages(bool ignoreCancellation = false)
        {
            IgnoreCancellation = ignoreCancellation;
            PackagesEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Packages = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public BackgroundRunningState ReadRunningState() => BackgroundRunningState.Empty;
        public BackgroundAppPermission? ReadPermission(string family) => null;
        public bool WritePermission(string family, BackgroundAppPermission permission) => throw new NotSupportedException();
        public void Dispose() => ReleasePolicy.Dispose();
    }

    private sealed class ProbeClock : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _timestamp;
        public void Advance(TimeSpan elapsed) => _timestamp += elapsed.Ticks;
    }

    private sealed class DelayedPower : ITweakPlatform, IDisposable
    {
        private readonly WindowsFeaturesFixture.FakeTweakPlatform _inner = new();
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Release { get; } = new();

        public TweakReading Read(TweakAddress address)
        {
            if (address.Setting == TweakSetting.ActivePlan)
            {
                Started.TrySetResult();
                if (!Release.Wait(TimeSpan.FromSeconds(8))) throw new TimeoutException();
            }
            return _inner.Read(address);
        }

        public Guid ReadActivePlan() => _inner.ReadActivePlan();
        public bool HasBattery() => _inner.HasBattery();
        public void Write(TweakAddress address, TweakValue before, TweakValue value) => throw new NotSupportedException();
        public void Dispose() => Release.Dispose();
    }

    private sealed class MemoryAppsJournal : IBackgroundAppsJournal
    {
        public IDisposable Lock() => throw new NotSupportedException();
        public BackgroundAppsJournalState Read() => new();
        public void Save(BackgroundAppsJournalState state) => throw new NotSupportedException();
    }

}
