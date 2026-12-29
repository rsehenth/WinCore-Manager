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
    [Fact]
    public Task Dispatcher_processes_input_while_power_plans_are_being_read() => WpfTestThread.Run(async () =>
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        using var power = new DelayedPower();
        var fixture = new WindowsFeaturesFixture();
        var service = new TweakService(power, fixture.Journal, new FakeHistoryService(), fixture.Tools);
        var model = CreateModel(new DelayedApps(), fixture, service: service);
        var heartbeat = Task.Run(async () =>
        {
            try
            {
                await power.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                return await dispatcher.InvokeAsync(() => dispatcher.CheckAccess() && !power.Release.IsSet, DispatcherPriority.Input).Task
                    .WaitAsync(TimeSpan.FromSeconds(1));
            }
            finally { power.Release.Set(); }
        });

        var refresh = model.RefreshCommand.ExecuteAsync(null);
        try { Assert.True(await heartbeat); }
        finally { await refresh.WaitAsync(TimeSpan.FromSeconds(5)); }
    });

    [Fact]
    public Task Ready_settings_accept_commands_while_the_restore_read_is_pending() => WpfTestThread.Run(async () =>
    {
        using var restore = new BlockingRestore();
        var fixture = new WindowsFeaturesFixture();
        var model = CreateModel(new DelayedApps(), fixture, restore: restore);
        var refresh = model.RefreshCommand.ExecuteAsync(null);
        try
        {
            await restore.Started.Task.WaitAsync(TimeSpan.FromSeconds(4));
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
            restore.Release.Set();
            await refresh.WaitAsync(TimeSpan.FromSeconds(5));
        }
    });

    [Fact]
    public Task The_archived_background_inventory_is_never_queried_by_the_page() => WpfTestThread.Run(async () =>
    {
        using var platform = new DelayedApps();
        var fixture = new WindowsFeaturesFixture();
        var model = CreateModel(platform, fixture);
        await model.OpenAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await model.RefreshCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(model.BackgroundApps);
        Assert.Equal(0, platform.PackageReads);
        Assert.False(model.BackgroundApps!.IsLoading);
        Assert.False(model.IsBusy);
    });

        [Fact]
    public Task Duplicate_requests_join_and_warm_return_reuses_rows_but_reads_live_settings() => WpfTestThread.Run(async () =>
    {
        var fixture = new WindowsFeaturesFixture();
        var model = CreateModel(new DelayedApps(), fixture);
        model.ConfigureSession();
        var first = model.OpenAsync();
        var manualWhileLoading = model.RefreshCommand.ExecuteAsync(null);
        Assert.Same(first, model.OpenAsync());
        await Task.WhenAll(first, manualWhileLoading).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, fixture.RestoreReader.Reads);

        var originalRows = model.FolderOptions;
        var address = new TweakAddress(TweakSetting.HiddenFiles);
        fixture.System.Values[address] = new(1u);
        var warm = model.OpenAsync();
        await warm.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Same(originalRows, model.FolderOptions);
        Assert.Equal(1, fixture.RestoreReader.Reads);

        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(2, fixture.RestoreReader.Reads);
        Assert.Equal(1u, model.FolderOptions.Single(row => row.Reading.Address == address).Reading.Current?.Number);
    });

    [Fact]
    public Task Refresh_reuses_identical_settings_rows_and_replaces_edited_or_changed_rows() => WpfTestThread.Run(async () =>
    {
        var fixture = new WindowsFeaturesFixture();
        var model = CreateModel(new DelayedApps(), fixture);
        model.ConfigureSession();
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
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.False(model.ApplyCommand.CanExecute(edited));
        Assert.False(model.FolderOptions[0].Changed);
        Assert.Equal([nameof(model.FolderOptions)], changedCollections);

        var hiddenFiles = new TweakAddress(TweakSetting.HiddenFiles);
        fixture.System.Values[hiddenFiles] = new(1u);
        await model.RefreshCommand.ExecuteAsync(null);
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
    public Task Cancel_discards_late_restore_data_and_failure_stays_distinct() => WpfTestThread.Run(async () =>
    {
        using var restore = new BlockingRestore();
        var fixture = new WindowsFeaturesFixture();
        var model = CreateModel(new DelayedApps(), fixture, restore: restore);
        model.ConfigureSession();
        var load = model.OpenAsync();
        try
        {
            await restore.Started.Task.WaitAsync(TimeSpan.FromSeconds(4));
            Assert.True(model.Page.Load.Running);
            model.CancelInitialLoadCommand.Execute(null);
            restore.Fail = true;
            restore.Release.Set();
            await load.WaitAsync(TimeSpan.FromSeconds(5));
            // Cancelling marks the page stale and leaves no busy indicator or category error behind.
            Assert.False(model.Page.Load.Running);
            Assert.True(model.Page.Stale);
            Assert.False(model.IsBusy);
            Assert.Equal("", model.PowerStatus);
            Assert.Equal("", model.FolderStatus);
            Assert.Empty(fixture.System.Writes);
        }
        finally
        {
            restore.Release.Set();
            if (!load.IsCompleted) await load.WaitAsync(TimeSpan.FromSeconds(5));
        }
    });

    [Fact]
    public Task Apply_and_undo_use_live_values_and_SQLite_while_the_restore_read_is_pending() => WpfTestThread.Run(async () =>
    {
        using var restore = new BlockingRestore();
        var history = new HistoryService(new TestSettings());
        var fixture = new WindowsFeaturesFixture(history);
        var model = CreateModel(new DelayedApps(), fixture, history, restore: restore);
        var load = model.OpenAsync();
        try
        {
            await restore.Started.Task.WaitAsync(TimeSpan.FromSeconds(4));
            await Until(() => model.FolderOptions.Count > 0 && model.CanEditFolders);
            var row = model.FolderOptions[0];
            row.Choice = row.Choices.Single(choice => choice.Value.Number == 1u);
            await model.ApplyCommand.ExecuteAsync(row).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1u, fixture.System.Values[row.Reading.Address].Number);
            Assert.True(model.UndoCommand.CanExecute(null));
            await model.UndoCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(0u, fixture.System.Values[row.Reading.Address].Number);
            Assert.Equal(2, fixture.Confirmation.Requests.Count);
            Assert.False(load.IsCompleted);

            var records = await history.RecentAsync(5);
            Assert.Equal(2, records.Count);
            Assert.All(records, record =>
            {
                Assert.Equal(HistoryType.Tweak, record.Type);
                Assert.Equal(HistoryStatus.Success, record.Status);
            });
        }
        finally
        {
            restore.Release.Set();
            await load.WaitAsync(TimeSpan.FromSeconds(5));
        }
    });

    [Fact]
    public Task Hidden_minimized_and_unloaded_loader_removes_the_pulse_clock() => WpfTestThread.Run(async () =>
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
            await StopAndVerifyAsync(() => window.WindowState = WindowState.Minimized);
            window.WindowState = WindowState.Normal;
            Assert.True(loader.IsAnimating);
            await StopAndVerifyAsync(() => window.Content = null);
        }
        finally { window.Close(); }
    });

    internal static TweaksViewModel CreateModel(DelayedApps platform, WindowsFeaturesFixture? fixture = null,
        IHistoryService? history = null, TimeProvider? time = null, TweakService? service = null, BlockingRestore? restore = null)
    {
        history ??= new FakeHistoryService();
        fixture ??= new WindowsFeaturesFixture(history);
        var apps = new BackgroundAppsViewModel(new BackgroundAppsService(platform,
            new MemoryAppsJournal(), history), fixture.Confirmation, time);
        return new(service ?? fixture.Tweaks, restore is null ? fixture.Restore : new(restore), fixture.Confirmation, apps);
    }

    private static async Task Until(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        while (!predicate()) await Task.Delay(10, timeout.Token);
    }

    internal sealed class DelayedApps : IBackgroundAppsPlatform, IDisposable
    {
        public TaskCompletionSource<IReadOnlyList<PackagedBackgroundApp>?> Packages { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int PackageReads { get; private set; }

        public Task<IReadOnlyList<PackagedBackgroundApp>?> ReadPackagedAppsAsync(CancellationToken token)
        {
            PackageReads++;
            return Packages.Task.WaitAsync(token);
        }

        public BackgroundRunningState ReadRunningState() => BackgroundRunningState.Empty;
        public BackgroundAppsPolicy ReadPolicy(CancellationToken token = default) => BackgroundAppsPolicy.Default;
        public BackgroundAppPermission? ReadPermission(string family) => null;
        public bool WritePermission(string family, BackgroundAppPermission permission) => throw new NotSupportedException();
        public void Dispose() { }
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

    internal sealed class BlockingRestore : IRestorePointReader, IDisposable
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Release { get; } = new();
        public CancellationToken Token { get; private set; }
        public int Reads { get; private set; }
        public bool Fail { get; set; }

        public bool DisabledByPolicy() => false;

        public IReadOnlyList<RawRestorePoint> Read(CancellationToken token = default)
        {
            Reads++;
            Token = token;
            Started.TrySetResult();
            Release.Wait(TimeSpan.FromSeconds(6), token);
            if (Fail) throw new InvalidOperationException("Simulated restore failure.");
            return [];
        }

        public void Dispose() => Release.Dispose();
    }

    private sealed class MemoryAppsJournal : IBackgroundAppsJournal
    {
        public IDisposable Lock() => throw new NotSupportedException();
        public BackgroundAppsJournalState Read() => new();
        public void Save(BackgroundAppsJournalState state) => throw new NotSupportedException();
    }
}
