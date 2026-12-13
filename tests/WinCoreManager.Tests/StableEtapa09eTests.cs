using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Sounds;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

// Stable Etapa 09E: two authorized effects, one centralized service, independent preferences.
public sealed class StableEtapa09eTests
{
    internal sealed class CountingSounds : ISoundService
    {
        public int Completions { get; private set; }
        public bool PlayStartup() => false;
        public bool NotifyTaskCompleted() { Completions++; return true; }
        public Task<IDisposable> SuspendForMeasurementAsync() => Task.FromResult<IDisposable>(new NoopHold());
        public void Dispose() { }
        private sealed class NoopHold : IDisposable { public void Dispose() { } }
    }

    private sealed class BackupPlatform(bool failSecond) : IDriverPlatform
    {
        public bool CanExport => true;
        public IReadOnlyList<InstalledDriver> Inventory(CancellationToken token) =>
            [new("one", "one", "", "", "", "oem1.inf", "", true, ""),
             new("two", "two", "", "", "", "oem2.inf", "", true, "")];
        public DriverSearch Search(CancellationToken token) => new([], false, false);
        public IReadOnlyList<DriverHistoryEntry> History(CancellationToken token) => [];
        public Task<bool> ExportAsync(string inf, string directory, CancellationToken token)
        {
            if (failSecond && inf == "oem2.inf") return Task.FromResult(false);
            File.WriteAllText(Path.Combine(directory, inf), "fixture");
            return Task.FromResult(true);
        }
    }

    [Theory]
    [InlineData(false, true, 1)]
    [InlineData(true, true, 0)]
    [InlineData(false, false, 0)]
    public async Task Driver_backup_command_sounds_only_after_the_entire_confirmed_batch_succeeds(
        bool failSecond, bool confirm, int expected)
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCore09e-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var sounds = new CountingSounds();
            var model = new DriversViewModel(new DriverUpdateService(new BackupPlatform(failSecond), root), sounds)
                { ConfirmBackup = _ => confirm };
            await model.BackupCommand.ExecuteAsync(new[] { "oem1.inf", "oem2.inf" });
            Assert.Equal(expected, sounds.Completions);
            if (confirm) Assert.Equal(failSecond ? 1 : 0, model.LastBackup!.Failed.Count);
            else Assert.Null(model.LastBackup);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Event_report_sounds_after_a_successful_write_but_not_after_a_failure()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCore09e-report-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var sounds = new CountingSounds();
            var model = new WindowsEventsViewModel { Sounds = sounds };
            var view = model.CreateView(1);
            await Assert.ThrowsAnyAsync<IOException>(() => view.SaveReportAsync(Path.Combine(root, "missing", "report.txt"), () => "report"));
            Assert.Equal(0, sounds.Completions);
            var path = Path.Combine(root, "report.txt");
            await view.SaveReportAsync(path, () => "report");
            Assert.True(File.Exists(path));
            Assert.Equal(1, sounds.Completions);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private const string StartupHash = "3798e52c8614253f2ed417f8012722bb53643a20fa46c4fa9eb11c378b5c073c";
    private const string CompletionHash = "15cef67d212e4d521f916d644ec45e0f5e8bd2cc82a1657cb4f81d3148db1acf";

    internal sealed class FakePlayback : ISoundPlayback
    {
        public List<string> Played { get; } = [];
        public bool IsPlaying { get; private set; }
        public event Action? Finished;
        public bool FailOnPlay { get; set; }
        public int DisposeCalls { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Play(string filePath)
        {
            if (FailOnPlay) throw new IOException("audio endpoint unavailable");
            Played.Add(Path.GetFileName(filePath));
            IsPlaying = true;
            Started.TrySetResult();
        }

        public void Stop() => IsPlaying = false;

        /// <summary>Simulates the end of the effect without touching Media Foundation.</summary>
        public void Finish() { IsPlaying = false; Finished?.Invoke(); }

        public void Dispose()
        {
            DisposeCalls++;
            Stop();
        }
    }

    internal sealed class FakeClips : ISoundClipLibrary
    {
        public string Materialize(SoundClip clip) =>
            clip == SoundClip.Startup ? "bootstart.mp3" : "success.mp3";
    }

    private sealed class BlockingClips : ISoundClipLibrary
    {
        public ManualResetEventSlim Entered { get; } = new();
        public ManualResetEventSlim Release { get; } = new();
        public string Materialize(SoundClip clip)
        {
            Entered.Set();
            if (!Release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            return "success.mp3";
        }
    }

    [Fact]
    public async Task Slow_clip_preparation_does_not_block_the_requesting_thread()
    {
        var clips = new BlockingClips();
        var playback = new FakePlayback();
        using var service = new SoundService(new TestSettings(), playback, clips, action => action(), prepareAsynchronously: true);
        Assert.True(service.NotifyTaskCompleted());
        try
        {
            Assert.True(clips.Entered.Wait(TimeSpan.FromSeconds(5)));
            Assert.Empty(playback.Played);
            clips.Release.Set();
            await playback.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(["success.mp3"], playback.Played);
        }
        finally { clips.Release.Set(); }
    }

    private static (SoundService Service, FakePlayback Playback, TestSettings Settings) Create()
    {
        var settings = new TestSettings();
        var playback = new FakePlayback();
        var service = new SoundService(settings, playback, new FakeClips(), action => action());
        return (service, playback, settings);
    }

    [Fact]
    public void The_startup_effect_plays_once_per_process()
    {
        var (service, playback, _) = Create();

        Assert.True(service.PlayStartup());
        // Duplicate openings and repeated reveals are silent.
        Assert.False(service.PlayStartup());
        Assert.False(service.PlayStartup());

        Assert.Equal(["bootstart.mp3"], playback.Played);
    }

    [Fact]
    public void The_startup_preference_is_independent()
    {
        var (service, playback, settings) = Create();

        settings.Settings.StartupSoundEnabled = false;
        Assert.False(service.PlayStartup());
        Assert.Empty(playback.Played);

        // The completion preference is untouched by the startup one.
        Assert.True(service.NotifyTaskCompleted());
        Assert.Equal(["success.mp3"], playback.Played);
    }

    [Fact]
    public void The_completion_preference_is_independent()
    {
        var (service, playback, settings) = Create();

        settings.Settings.TaskCompletionSoundEnabled = false;
        Assert.False(service.NotifyTaskCompleted());
        Assert.Empty(playback.Played);

        Assert.True(service.PlayStartup());
        Assert.Equal(["bootstart.mp3"], playback.Played);
    }

    [Theory]
    [InlineData(new string[0], false, true)]
    [InlineData(new[] { "--windows-startup" }, false, false)]
    [InlineData(new[] { "--restart-as-administrator", "10", "T" }, false, false)]
    [InlineData(new[] { "--wincore-update-session", "p", "j", "1.0.0" }, false, false)]
    [InlineData(new[] { "--updated-from", "0.9.0" }, false, false)]
    [InlineData(new[] { "--administrator-startup-handoff", "10", "T" }, true, true)]
    public void Only_a_manual_launch_earns_the_startup_effect(string[] args, bool handoff, bool expected) =>
        Assert.Equal(expected, SoundStartupPolicy.IsManualLaunch(args, handoff));

    [Theory]
    [InlineData(1, 0, 0, 0, true)]
    [InlineData(3, 0, 0, 0, true)]
    [InlineData(0, 0, 0, 0, false)]
    [InlineData(2, 1, 0, 0, false)]
    [InlineData(2, 0, 1, 0, false)]
    [InlineData(2, 0, 0, 1, false)]
    [InlineData(0, 0, 1, 0, false)]
    public void A_batch_earns_one_effect_only_when_every_item_succeeded(
        int succeeded, int failed, int cancelled, int inconclusive, bool expected) =>
        Assert.Equal(expected, SoundCompletionPolicy.AllSucceeded(succeeded, failed, cancelled, inconclusive));

    [Fact]
    public void Distinct_tasks_are_played_in_order_without_overlapping()
    {
        var (service, playback, _) = Create();

        Assert.True(service.NotifyTaskCompleted());
        // A separate task waits for the current effect instead of being lost or overlapping.
        Assert.True(service.NotifyTaskCompleted());
        Assert.Equal(["success.mp3"], playback.Played);

        playback.Finish();
        Assert.Equal(2, playback.Played.Count);
        Assert.True(playback.IsPlaying);
    }

    [Fact]
    public void Disabling_completion_sounds_discards_queued_notifications()
    {
        var (service, playback, settings) = Create();
        Assert.True(service.PlayStartup());
        Assert.True(service.NotifyTaskCompleted());
        settings.Settings.TaskCompletionSoundEnabled = false;
        playback.Finish();
        Assert.Equal(["bootstart.mp3"], playback.Played);
    }

    [Fact]
    public Task Measurement_waits_for_active_audio_and_defers_other_tasks() => WpfTestThread.Run(async () =>
    {
        var playback = new FakePlayback();
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        void Dispatch(Action action)
        {
            if (dispatcher.CheckAccess()) action();
            else dispatcher.BeginInvoke(action);
        }
        using var sounds = new SoundService(new TestSettings(), playback, new FakeClips(), Dispatch);
        Assert.True(sounds.PlayStartup());
        var holdTask = sounds.SuspendForMeasurementAsync();
        Assert.False(holdTask.IsCompleted);
        Assert.True(sounds.NotifyTaskCompleted());
        playback.Finish();
        using (await holdTask.WaitAsync(TimeSpan.FromSeconds(5)))
        {
            Assert.Equal(["bootstart.mp3"], playback.Played);
            Assert.True(sounds.NotifyTaskCompleted());
            Assert.Single(playback.Played);
        }
        Assert.Equal(["bootstart.mp3", "success.mp3"], playback.Played);
        playback.Finish();
        Assert.Equal(3, playback.Played.Count);
    });

    [Fact]
    public async Task Unresponsive_audio_cannot_hold_a_measurement_indefinitely()
    {
        var (service, playback, _) = Create();
        using (service)
        {
            Assert.True(service.PlayStartup());
            using var hold = await service.SuspendForMeasurementAsync().WaitAsync(TimeSpan.FromSeconds(6));
            Assert.False(playback.IsPlaying);
        }
    }

    [Fact]
    public Task Measurement_waits_for_clip_preparation_and_defers_its_playback() => WpfTestThread.Run(async () =>
    {
        var clips = new BlockingClips();
        var playback = new FakePlayback();
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        void Dispatch(Action action)
        {
            if (dispatcher.CheckAccess()) action();
            else dispatcher.BeginInvoke(action);
        }
        using var sounds = new SoundService(new TestSettings(), playback, clips, Dispatch, prepareAsynchronously: true);
        Assert.True(sounds.NotifyTaskCompleted());
        try
        {
            Assert.True(await Task.Run(() => clips.Entered.Wait(TimeSpan.FromSeconds(5))));
            var holdTask = sounds.SuspendForMeasurementAsync();
            Assert.False(holdTask.IsCompleted);
            clips.Release.Set();
            using (await holdTask.WaitAsync(TimeSpan.FromSeconds(5)))
                Assert.Empty(playback.Played);
            await playback.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(["success.mp3"], playback.Played);
        }
        finally { clips.Release.Set(); }
    });

    [Fact]
    public void An_audio_device_failure_never_throws_and_never_blocks_a_second_attempt()
    {
        var (service, playback, _) = Create();
        playback.FailOnPlay = true;

        Assert.False(service.PlayStartup());
        Assert.False(service.NotifyTaskCompleted());
        Assert.Empty(playback.Played);

        playback.FailOnPlay = false;
        Assert.True(service.NotifyTaskCompleted());
        Assert.Equal(["success.mp3"], playback.Played);
    }

    [Fact]
    public void Disposing_releases_the_audio_resources_once_and_stops_playback()
    {
        var (service, playback, _) = Create();
        Assert.True(service.NotifyTaskCompleted());

        service.Dispose();
        service.Dispose();

        Assert.Equal(1, playback.DisposeCalls);
        Assert.False(playback.IsPlaying);
        Assert.False(service.NotifyTaskCompleted());
        Assert.Equal(["success.mp3"], playback.Played);
    }

    [Fact]
    public void Old_settings_keep_both_effects_enabled()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "settings.json"), "{\"HistoryRetentionDays\": 30}");
            var settings = new SettingsService(root, root);

            Assert.True(settings.Settings.StartupSoundEnabled);
            Assert.True(settings.Settings.TaskCompletionSoundEnabled);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_disabled_effect_persists_on_its_own()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var settings = new SettingsService(root, root);
            settings.Settings.TaskCompletionSoundEnabled = false;
            settings.Save();

            var reloaded = new SettingsService(root, root);
            Assert.True(reloaded.Settings.StartupSoundEnabled);
            Assert.False(reloaded.Settings.TaskCompletionSoundEnabled);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(SoundClip.Startup, StartupHash)]
    [InlineData(SoundClip.Completion, CompletionHash)]
    public void The_two_authorized_clips_travel_inside_the_application_assembly(SoundClip clip, string expectedHash)
    {
        var assembly = typeof(SoundService).Assembly;
        var (resource, fileName) = EmbeddedSoundLibrary.Descriptor(clip);

        Assert.Contains(resource, assembly.GetManifestResourceNames());
        using var stream = assembly.GetManifestResourceStream(resource);
        Assert.NotNull(stream);
        Assert.Equal(expectedHash, Convert.ToHexStringLower(SHA256.HashData(stream)));
        Assert.EndsWith(".mp3", fileName, StringComparison.Ordinal);
    }

    [Fact]
    public void Materialized_clips_are_removed_when_the_library_is_disposed()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCore09e-clips-" + Guid.NewGuid().ToString("N"));
        var library = new EmbeddedSoundLibrary(typeof(SoundService).Assembly, root);
        var startup = library.Materialize(SoundClip.Startup);
        var completion = library.Materialize(SoundClip.Completion);
        Assert.True(File.Exists(startup));
        Assert.True(File.Exists(completion));
        library.Dispose();
        Assert.False(Directory.Exists(root));
    }

    [Theory]
    [InlineData("pt-BR", "Sons", "Som de inicialização", "Som de conclusão de tarefas")]
    [InlineData("en-US", "Sounds", "Startup sound", "Task completion sound")]
    [InlineData("es-ES", "Sonidos", "Sonido de inicio", "Sonido de finalización de tareas")]
    public void The_sound_section_exists_in_three_languages(string culture, string title, string startup, string completion)
    {
        var info = CultureInfo.GetCultureInfo(culture);

        Assert.Equal(title, LocalizationService.Resources.GetString("Settings.Sounds", info));
        Assert.Equal(startup, LocalizationService.Resources.GetString("Settings.StartupSound", info));
        Assert.Equal(completion, LocalizationService.Resources.GetString("Settings.CompletionSound", info));
        Assert.False(string.IsNullOrWhiteSpace(LocalizationService.Resources.GetString("Settings.SoundsDescription", info)));
        Assert.False(string.IsNullOrWhiteSpace(LocalizationService.Resources.GetString("Settings.StartupSoundDescription", info)));
        Assert.False(string.IsNullOrWhiteSpace(LocalizationService.Resources.GetString("Settings.CompletionSoundDescription", info)));
    }

    private sealed class NoopHistory : IHistoryService
    {
        public Task AddAsync(HistoryRecord record) => Task.CompletedTask;
        public Task<IReadOnlyList<HistoryRecord>> QueryAsync(HistoryFilter filter) => Task.FromResult<IReadOnlyList<HistoryRecord>>([]);
        public Task<IReadOnlyList<HistoryRecord>> RecentAsync(int count) => Task.FromResult<IReadOnlyList<HistoryRecord>>([]);
        public Task<int> ClearAsync() => Task.FromResult(0);
        public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff) => Task.FromResult(0);
    }

    private sealed class NoopWinGet : IWinGetService
    {
        public string? ExecutablePath => null;
        public WinGetAvailability? LastDetection => null;
        public Task<WinGetAvailability> DetectAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new WinGetAvailability());
        public Task<WinGetScanResult> ListUpdatesAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<ProcessRunResult> UpgradePackageAsync(WinGetPackage package, Action<string>? onOutputLine,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [Fact]
    public void The_settings_toggles_stay_independent()
    {
        var settings = new TestSettings();
        var model = new ViewModels.SettingsViewModel(settings, new NoopHistory(), new NoopWinGet());

        Assert.True(model.StartupSound);
        Assert.True(model.TaskCompletionSound);

        model.StartupSound = false;
        Assert.False(settings.Settings.StartupSoundEnabled);
        Assert.True(settings.Settings.TaskCompletionSoundEnabled);
        Assert.True(model.TaskCompletionSound);

        model.TaskCompletionSound = false;
        Assert.False(settings.Settings.TaskCompletionSoundEnabled);
        Assert.False(model.StartupSound);

        // The service obeys the same persisted values.
        var playback = new FakePlayback();
        using var sound = new SoundService(settings, playback, new FakeClips(), action => action());
        Assert.False(sound.PlayStartup());
        Assert.False(sound.NotifyTaskCompleted());
        Assert.Empty(playback.Played);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    [Fact]
    public Task The_compact_sound_section_renders_and_saves_both_options() => WpfTestThread.Run(async () =>
    {
        var settings = new TestSettings();
        var model = new ViewModels.SettingsViewModel(settings, new HistoryService(settings), new NoopWinGet());
        var page = new SettingsPage { DataContext = model };
        var window = new Window
        {
            Content = page, Width = 900, Height = 700, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
        };
        window.Show();
        try
        {
            window.UpdateLayout();
            var startup = Assert.IsType<CheckBox>(page.FindName("StartupSoundToggle"));
            var completion = Assert.IsType<CheckBox>(page.FindName("TaskCompletionSoundToggle"));

            Assert.True(startup.IsChecked);
            Assert.True(completion.IsChecked);
            var texts = Descendants<TextBlock>(page).Select(text => text.Text).ToArray();
            Assert.Contains("Sons", texts);
            Assert.Contains("Som de inicialização", texts);
            Assert.Contains("Som de conclusão de tarefas", texts);

            startup.IsChecked = false;
            window.UpdateLayout();
            Assert.False(settings.Settings.StartupSoundEnabled);
            Assert.True(settings.Settings.TaskCompletionSoundEnabled);
            await Task.Yield();
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void The_sound_service_is_a_singleton_resolved_by_dependency_injection()
    {
        var settings = new TestSettings();
        var services = new ServiceCollection();
        services.AddSingleton<ISettingsService>(_ => settings);
        services.AddSingleton<ISoundService>(sp => new SoundService(sp.GetRequiredService<ISettingsService>()));
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

        var first = provider.GetRequiredService<ISoundService>();
        var second = provider.GetRequiredService<ISoundService>();

        Assert.IsType<SoundService>(first);
        Assert.Same(first, second);
        first.Dispose();
    }
}
