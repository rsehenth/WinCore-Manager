using System.IO;
using System.Globalization;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed class SettingsPageSessionTests
{
    [Fact]
    public void Loader_activity_and_dynamic_progress_use_the_selected_language()
    {
        var english = CultureInfo.GetCultureInfo("en-US");
        Assert.Equal("Checking power plans", PresentationText.Translate(LocalizationService.Source("SettingsPage.Phase.Power"), english));
        Assert.Equal("3 of 4 steps complete", PresentationText.Translate(LocalizationService.Source("SettingsPage.Steps", 3, 4), english));
        Assert.Equal("Core controls and access to recovery.", PresentationText.Translate(LocalizationService.Source("SettingsPage.BasicDescription"), english));
    }

    [Fact]
    public Task Legacy_Tweaks_mode_is_ignored_and_the_page_is_unified() => WpfTestThread.Run(async () =>
    {
        var locations = new TestSettings();
        Directory.CreateDirectory(locations.DataDirectory);
        var path = Path.Combine(locations.DataDirectory, "settings.json");
        await File.WriteAllTextAsync(path, """{"Theme":"Light","TweaksMode":"Experimental","PrivacyMode":42}""");
        try
        {
            var fixture = new WindowsFeaturesFixture();
            var privacy = new PrivacyViewModel(new(new PrivacyFixture(), new(locations.DataDirectory), new(locations.DataDirectory)));
            fixture.TweaksPage.ConfigureSession();
            privacy.ConfigureSession();
            Assert.True(fixture.TweaksPage.ShowOptimization == fixture.TweaksPage.HasOptimization);
            Assert.True(privacy.Page.TracksSession);
            var reopened = new SettingsService(locations.DataDirectory + "-exe", locations.DataDirectory);
            Assert.Null(reopened.Settings.TweaksMode);
            Assert.Equal("Light", reopened.Settings.Theme);
            // A próxima gravação normaliza o arquivo e descarta a chave legada de Privacidade.
            reopened.Save();
            Assert.DoesNotContain("PrivacyMode", await File.ReadAllTextAsync(path));
            Assert.Empty(fixture.System.Writes);
            Assert.Empty(fixture.Confirmation.Requests);
        }
        finally { Directory.Delete(locations.DataDirectory, recursive: true); }
    });

    [Fact]
    public Task Single_catalog_exposes_all_controls_and_restores_a_legacy_receipt() => WpfTestThread.Run(async () =>
    {
        var settings = new TestSettings();
        var fixture = new PrivacyFixture();
        var service = new PrivacyService(fixture, new(Path.Combine(settings.DataDirectory, "user")), new(Path.Combine(settings.DataDirectory, "device")));
        try
        {
            Assert.Equal(PrivacyChangeStatus.Applied, await service.ChangeAsync("cloud-search", false, (_, _) => true, default));
            var sounds = new StableEtapa09eTests.CountingSounds();
            var model = new PrivacyViewModel(service, _ => Task.FromResult<IReadOnlyList<ProtectionReading>>([]), sounds: sounds)
                .WithControls(new(fixture, new(fixture)));
            model.ConfirmChange = (_, _) => true;
            model.ConfigureSession();
            model.Open();
            var initial = model.RefreshCommand.ExecutionTask!;
            model.Leave();
            model.Open();
            Assert.Same(initial, model.RefreshCommand.ExecutionTask);
            await initial;
            Assert.Equal(1, fixture.SnapshotReads);
            var advanced = new List<string>();
            for (var tab = 1; tab <= 2; tab++)
            {
                model.Presentation.SelectedTab = tab;
                for (var i = 0; i < (tab == 1 ? 3 : 4); i++)
                {
                    if (tab == 1) model.Presentation.PersonalCategory = i;
                    else model.Presentation.DeviceCategory = i;
                    advanced.AddRange((tab == 1 ? model.Presentation.PersonalControls : model.Presentation.DeviceControls)
                        .Select(row => row.Control.Id));
                }
            }
            Assert.Equal(PrivacyControls.Catalog.Select(control => control.Id).Order(), advanced.Order());
            model.Presentation.SelectedTab = 1;
            model.Presentation.PersonalCategory = 2;
            var recovery = model.Presentation.PersonalControls.Single(row => row.Control.Id == "cloud-search");
            Assert.Equal("cloud-search", recovery.Control.Id);
            Assert.True(recovery.ShowRestore);
            Assert.Equal(1, fixture.Writes);
            fixture.Value = 1; // external change after the snapshot
            await model.Presentation.UndoCommand.ExecuteAsync(recovery.Policy);
            Assert.Equal(PrivacyChangeStatus.Conflict, model.LastChange);
            Assert.Equal(0, sounds.Completions);
            Assert.Equal(1, fixture.Writes);
            fixture.Value = 0;
            await model.RefreshCommand.ExecuteAsync(null);
            var revalidated = model.Presentation.PersonalControls.Single(row => row.Control.Id == "cloud-search");
            await model.Presentation.UndoCommand.ExecuteAsync(revalidated.Policy);
            Assert.Equal(PrivacyChangeStatus.Undone, model.LastChange);
            Assert.Equal(1, sounds.Completions);
            Assert.Null(fixture.Value);
            model.StopReads();
        }
        finally { Directory.Delete(settings.DataDirectory, recursive: true); }
    });

    [Fact]
    public Task Windows_settings_routes_sections_searches_settings_and_lists_one_history() => WpfTestThread.Run(async () =>
    {
        var locations = new TestSettings();
        Directory.CreateDirectory(locations.DataDirectory);
        try
        {
            var history = new ListHistory();
            await history.AddAsync(new() { Type = HistoryType.Tweak, Target = "older", Timestamp = DateTime.Now.AddMinutes(-1) });
            await history.AddAsync(new() { Type = HistoryType.Privacy, Target = "newer", Timestamp = DateTime.Now });
            await history.AddAsync(new() { Type = HistoryType.Cleanup, Target = "other module", Timestamp = DateTime.Now });
            var fixture = new WindowsFeaturesFixture();
            var privacy = new PrivacyViewModel(new(new PrivacyFixture(), new(locations.DataDirectory), new(locations.DataDirectory)),
                _ => Task.FromResult<IReadOnlyList<ProtectionReading>>([]), history);
            var module = new WindowsSettingsViewModel(fixture.TweaksPage, privacy);

            module.Section = WindowsSettingsSection.Services;
            Assert.Equal(3, privacy.Presentation.SelectedTab);
            Assert.Same(privacy.Presentation, module.Content);
            privacy.Presentation.SelectedTab = 2;
            Assert.Equal(WindowsSettingsSection.Privacy, module.Section);
            module.Section = WindowsSettingsSection.System;
            Assert.Same(fixture.TweaksPage, module.Content);
            module.Section = WindowsSettingsSection.Privacy;
            Assert.Equal(2, privacy.Presentation.SelectedTab);

            await privacy.RefreshCommand.ExecuteAsync(null);
            Assert.Equal(new[] { "newer", "older" }, privacy.HistoryRows.Select(row => row.Target));

            await fixture.TweaksPage.RefreshCommand.ExecuteAsync(null);
            fixture.TweaksPage.Search = "extens";
            Assert.True(fixture.TweaksPage.FoldersMatches);
            Assert.False(fixture.TweaksPage.PowerMatches);
            fixture.TweaksPage.Search = "zzzz";
            Assert.True(fixture.TweaksPage.NoSearchResults);
            Assert.Empty(fixture.System.Writes);
        }
        finally { Directory.Delete(locations.DataDirectory, recursive: true); }
    });

    private sealed class ListHistory : IHistoryService
    {
        private readonly List<HistoryRecord> _records = [];
        public Task AddAsync(HistoryRecord record) { _records.Add(record); return Task.CompletedTask; }
        public Task<IReadOnlyList<HistoryRecord>> QueryAsync(HistoryFilter filter) =>
            Task.FromResult<IReadOnlyList<HistoryRecord>>(_records.Where(record => record.Type == filter.Type).ToArray());
        public Task<IReadOnlyList<HistoryRecord>> RecentAsync(int count) => throw new NotSupportedException();
        public Task<int> ClearAsync() => throw new NotSupportedException();
        public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff) => throw new NotSupportedException();
    }

    [Fact]
    public Task Tweaks_reuses_inflight_and_completed_results_until_manual_refresh() => WpfTestThread.Run(async () =>
    {
        var fixture = new WindowsFeaturesFixture();
        using var restore = new BlockingRestore();
        var model = new TweaksViewModel(fixture.Tweaks, new(restore), fixture.Confirmation);
        model.ConfigureSession();
        var first = model.OpenAsync();
        await restore.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        model.SuspendQueries();
        Assert.Same(first, model.OpenAsync());
        restore.Release.Set();
        await first;
        Assert.Equal(100, model.Page.Load.Percent);
        Assert.Equal(new[] { TweakSetting.ActivePlan, TweakSetting.MonitorAc, TweakSetting.SleepAc, TweakSetting.MonitorDc, TweakSetting.SleepDc },
            model.Power.Select(row => row.Reading.Address.Setting));
        Assert.Equal(new[] { TweakSetting.FileExtensions, TweakSetting.HiddenFiles }, model.FolderOptions.Select(row => row.Reading.Address.Setting));
        var rows = model.Power;
        model.SuspendQueries();
        await model.OpenAsync();
        Assert.Same(rows, model.Power);
        Assert.Equal(1, restore.Reads);
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(2, restore.Reads);
        model.StopQueries();
        Assert.Empty(fixture.System.Writes);
    });

    [Fact]
    public Task Progress_accounts_for_completed_unavailable_and_cancelled_work() => WpfTestThread.Run(async () =>
    {
        var progress = new SettingsLoadProgress();
        var values = new List<int>();
        progress.PropertyChanged += (_, change) => { if (change.PropertyName == nameof(progress.Percent)) values.Add(progress.Percent); };
        var ready = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = progress.RunAsync([("SettingsPage.Phase.Power", () => Task.FromResult<bool?>(false)), ("SettingsPage.Phase.Folders", () => ready.Task)], default);
        Assert.Equal(50, progress.Percent);
        Assert.True(progress.Partial);
        ready.SetResult(true);
        await pending;
        Assert.Equal(new[] { 50, 100 }, values);
        Assert.NotNull(progress.ReadAt);
        using var cancellation = new CancellationTokenSource();
        var cancelled = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending = progress.RunAsync([("SettingsPage.Phase.Power", () => Task.FromResult<bool?>(true)), ("SettingsPage.Phase.Folders", () => cancelled.Task)], cancellation.Token);
        cancellation.Cancel();
        cancelled.SetResult(true);
        await pending;
        Assert.Equal(50, progress.Percent);
        Assert.False(progress.Running);
    });

    [Fact]
    public async Task Shared_query_retains_other_consumers_and_rejects_retired_generations()
    {
        var reads = 0;
        var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var query = new SessionQuery<int>(_ => Interlocked.Increment(ref reads) == 1 ? gate.Task : Task.FromResult(2), true);
        using var cancel = new CancellationTokenSource();
        var first = query.ReadAsync(cancel.Token);
        var joined = query.ReadAsync(default);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        gate.SetResult(1);
        Assert.Equal(1, await joined);
        Assert.Equal(1, await query.ReadAsync(default));
        query.Invalidate();
        Assert.Equal(2, await query.ReadAsync(default));
        Assert.Equal(2, reads);
        query.Invalidate(close: true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => query.ReadAsync(default));

        var stale = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var other = new SessionQuery<int>(_ => stale.Task, false);
        var old = other.ReadAsync(default);
        other.Invalidate();
        stale.SetResult(3);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => old);
    }

    [Fact]
    public Task Detected_context_change_discards_privacy_readings_and_restarts_the_active_plan() => WpfTestThread.Run(async () =>
    {
        var settings = new TestSettings();
        var fixture = new PrivacyFixture();
        var calls = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldProtection = new TaskCompletionSource<IReadOnlyList<ProtectionReading>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var model = new PrivacyViewModel(new(fixture, new(settings.DataDirectory), new(settings.DataDirectory)), token =>
        {
            if (++calls > 1) return Task.FromResult<IReadOnlyList<ProtectionReading>>([new("new-user", ProtectionState.Enabled, "fixture")]);
            started.SetResult();
            return oldProtection.Task; // Models a native call that does not react to cancellation immediately.
        }).WithControls(new(fixture, new(fixture)));
        model.ConfigureSession();
        model.Open();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(4));
        var initial = model.RefreshCommand.ExecutionTask!;
        model.InvalidateSessionContext();
        Assert.Empty(model.Options);
        oldProtection.SetResult([new("old-user", ProtectionState.Enabled, "fixture")]);
        await initial;
        var until = System.Diagnostics.Stopwatch.StartNew();
        while (ReferenceEquals(initial, model.RefreshCommand.ExecutionTask))
        {
            Assert.True(until.Elapsed < TimeSpan.FromSeconds(4));
            await Task.Yield();
        }
        await model.RefreshCommand.ExecutionTask!;
        Assert.Equal("new-user", Assert.Single(model.Protections).Id);
        Assert.Equal(100, model.Page.Load.Percent);
        Assert.Equal(2, calls);
        model.StopReads();
    });

    private sealed class BlockingRestore : IRestorePointReader, IDisposable
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Release { get; } = new();
        public int Reads { get; private set; }
        public bool DisabledByPolicy() => false;
        public IReadOnlyList<RawRestorePoint> Read(CancellationToken token = default)
        {
            Reads++;
            Started.TrySetResult();
            Release.Wait(TimeSpan.FromSeconds(5), token);
            return [];
        }
        public void Dispose() => Release.Dispose();
    }

    private sealed class PrivacyFixture : IPrivacyPlatform, IPrivacyControlsPlatform, IOptimizationPlatform
    {
        public int Writes { get; private set; }
        public int SnapshotReads { get; private set; }
        public int? Value { get; set; }
        public bool CanWrite(PrivacyOption option) => option.Id == "cloud-search";
        public string UserSid() => "S-1-5-21-16";
        public int? Read(PrivacyOption option) => CanWrite(option) ? Value : null;
        public bool CompareExchange(PrivacyOption option, int? expected, int? desired)
        {
            if (!CanWrite(option) || Value != expected) return false;
            Value = desired;
            Writes++;
            return true;
        }
        public OptimizationEnvironment Environment() => new(26100, true, true, true, 5000);
        public bool Open(string uri) => false;
        public Task<IReadOnlyList<PrivacyControlReading>> ReadAsync(OptimizationEnvironment environment, CancellationToken token)
        {
            SnapshotReads++;
            return Task.FromResult<IReadOnlyList<PrivacyControlReading>>(PrivacyControls.Catalog
                .Select(control => new PrivacyControlReading(control, PrivacySignal.Unknown)).ToArray());
        }
        public PrivacyControlReading ReadRecall(PrivacyControl control, OptimizationEnvironment environment, CancellationToken token) =>
            throw new InvalidOperationException("Recall must stay on demand");
        public OptimizationObservation Read(OptimizationDefinition definition, OptimizationEnvironment environment) => OptimizationObservation.Unknown;
        public Task<OptimizationObservation> ReadDeliveryAsync(CancellationToken token) =>
            throw new InvalidOperationException("Delivery Optimization must stay on demand");
    }
}
