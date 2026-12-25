using WinCoreManager.Components;
using System.Windows.Media;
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

    private static void ConfigureGamingBoost(IServiceCollection services) => services.AddSingleton(sp => new GamingBoostViewModel(
        sp.GetRequiredService<ISettingsService>(), sp.GetRequiredService<IHistoryService>(), sp.GetRequiredService<IExternalNavigation>(),
        new GameLocator { SteamRoots = () => _gamingBoostSteam is { } steam ? [steam] : [], OtherRecords = () => [] },
        new FixtureGamingSystem(), new GameSessionManager(new FixtureGamingSystem(), sp.GetRequiredService<ISettingsService>().DataDirectory),
        new CaptureManager(new FixtureFrames(), new(sp.GetRequiredService<ISettingsService>().DataDirectory)) { ReadEnvironment = (_, path) => FixtureEnvironment(path), IsGone = _ => false }));

    private static CaptureEnvironment FixtureEnvironment(string path) => new()
    {
        Executable = Path.GetFileName(path), GameVersion = "1.4.2", Cpu = "Fixture CPU 8-Core", Gpu = "Fixture GPU 12 GB", GpuDriver = "32.0.15.7000", GpuMemory = 12e9, Memory = 32e9,
        Windows = "Windows 11 25H2 (26300)", WindowSize = "2560 × 1440", RefreshRate = 144,
    };

    /// <summary>Artificial frames for the live view: a wave around 110 FPS in real time.</summary>
    private sealed class FixtureFrames : IFrameSource
    {
        public bool NeedsApproval => true;
        public async Task<FrameSourceResult> RunAsync(ProcessIdentity target, TimeSpan limit, FrameBytes receive, Action started, CancellationToken stop)
        {
            started();
            receive("Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,AllowsTearing,PresentMode,TimeInQPC,MsBetweenPresents,MsBetweenDisplayChange,MsCPUBusy,MsGPUBusy\n"u8);
            var time = Stopwatch.GetTimestamp();
            for (var frame = 0; !stop.IsCancellationRequested; frame++)
            {
                var ms = FixtureFrameTime(frame, 9);
                time += (long)(ms * Stopwatch.Frequency / 1000);
                receive(Encoding.ASCII.GetBytes(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"game.exe,{target.Pid},0x10,DXGI,0,1,Hardware: Independent Flip,{time},{ms:F4},{ms:F4},{ms * 0.5:F4},{ms * 0.96:F4}\n")));
                if (Stopwatch.GetTimestamp() < time) await Task.Delay(Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), time)).ConfigureAwait(false);
            }
            return new(FrameSourceOutcome.Completed);
        }
    }

    private static double FixtureFrameTime(int frame, double center) => center + Math.Sin(frame / 220d) * center * 0.12 + frame * 7919 % 13 * 0.05 + (frame % 900 == 899 ? center * 2.4 : 0);

    /// <summary>Artificial captures of one game: three before and three after, and one that a limiter held.</summary>
    private static void SaveFixtureCaptures(CaptureStore store, LibraryGame game)
    {
        for (var index = 0; index < 7; index++)
        {
            var (after, capped) = (index is >= 3 and < 6, index == 6);
            var center = capped ? 16.67 : after ? 8.2 + index * 0.03 : 9.4 + index * 0.04;
            var frames = new List<FrameSample>();
            for (double time = 0; time < 60;)
            {
                var ms = (float)(capped ? 16.6667 + (frames.Count % 2 == 0 ? 0.1 : -0.1) : FixtureFrameTime(frames.Count, center));
                frames.Add(new(time += ms / 1000d, ms, ms, ms * 0.5f, ms * (capped ? 0.45f : 0.96f), 0, true));
            }
            var metrics = FrameMetrics.From(frames, 0)!;
            var system = new SystemReading { CpuLoad = 41, BusiestCore = 74, CpuClock = 4700, CpuTemperature = 68, GpuLoad = capped ? 48 : 97, GpuClock = 2610, GpuTemperature = 71, GpuPower = 214, GpuMemoryUsed = 7.6e9, MemoryLoad = 52, MemoryAvailable = 15e9, MemoryLow = false, DiskActive = 3, DiskRate = 2e6, GameFileRate = 1e6 };
            store.Save(new()
            {
                Id = Guid.NewGuid(), Session = Guid.NewGuid(), GameId = game.Id, Game = game.Name, Profile = after ? "Noite" : "Padrão", Started = DateTimeOffset.Now.AddMinutes(-90 + index * 9), State = CaptureState.Completed, RequestedSeconds = 60,
                Conditions = new() { Scenario = "Benchmark", Resolution = "2560 × 1440", GraphicsSettings = "Ultra", VSync = VSyncSetting.Off, FpsLimit = capped ? 60 : null },
                Environment = FixtureEnvironment(game.Executable!), Runtime = "DXGI", PresentMode = "Hardware: Independent Flip", Metrics = metrics,
                Seconds = CaptureManager.SecondsOf(frames, [.. Enumerable.Range(0, 61).Select(second => (second + 0.5, system))]), Distribution = FrameMetrics.Distribution(frames, metrics),
            }, frames);
        }
    }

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
            async Task Scrolled<T>(string name) where T : FrameworkElement
            {
                var scroll = Descendant<ScrollViewer>(Descendant<T>(window));
                for (var part = 2; part < 9 && scroll.VerticalOffset < scroll.ScrollableHeight - 1; part++)
                {
                    scroll.ScrollToVerticalOffset(scroll.VerticalOffset + Math.Max(1, scroll.ViewportHeight * 0.85)); // a list scrolls by items
                    await Settle(250);
                    Shot(content, Path.Combine(directory, $"{tag}-{name}-{part}.png"), scale);
                }
                scroll.ScrollToTop();
            }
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
            // The global profile: as it is found, then on and filled in, then a game that follows it.
            await Tab(2, "global-off");
            page.UseGlobalProfile = true;
            page.EditedProfile!.PlanKey = GameProfile.HighPerformancePlan.ToString("D");
            page.EditedProfile.PriorityIndex = 2;
            await Tab(2, "global-on");
            await Scrolled<GamingBoostPage>("global-on");
            page.ProfilesForAll = false;
            await Tab(2, "profiles-follows-global");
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
            await Scrolled<GamingBoostPage>("profiles");
            page.ImportProfileCommand.Execute(null);
            await Tab(2, "import");
            page.CancelImportCommand.Execute(null);
            await Tab(GamingBoostViewModel.OverlayTab, "overlay");
            await Scrolled<OverlayEditorView>("overlay");
            var editor = page.OverlayEditor;
            var sections = Descendant<TabControl>(Descendant<OverlayEditorView>(window));
            for (var section = 1; section < sections.Items.Count; section++)
            {
                sections.SelectedIndex = section;
                await Settle(300);
                Shot(content, Path.Combine(directory, $"{tag}-overlay-section{section}.png"), scale);
            }
            sections.SelectedIndex = 0;
            editor.Selected = editor.Presets.Single(row => !row.IsOwn && row.Preset == OverlayPreset.Text);
            await Tab(GamingBoostViewModel.OverlayTab, "overlay-text");
            using (var other = new OverlayDesktop()) // plays the program that already owns the combination
            {
                _ = other.Register("Ctrl+Alt+Shift+F11", () => { });
                foreach (var (gesture, name) in new[] { ("O", "invalid"), ("Ctrl+Alt+Shift+F11", "taken"), ("Ctrl+C", "common"), ("Ctrl+Alt+Shift+F10", "saved") })
                {
                    editor.SetHotkey(gesture);
                    await Settle(200);
                    Shot(content, Path.Combine(directory, $"{tag}-shortcut-{name}.png"), scale);
                }
            }
            editor.ResetHotkeyCommand.Execute(null);
            editor.NewTemplateCommand.Execute(null);
            editor.LightBackdrop = true;
            page.Confirm = (_, _, _) => true;
            page.OverlayInGames = true; // nothing is in front on the fixtures, so nothing is measured
            await Tab(GamingBoostViewModel.OverlayTab, "overlay-on-light-own");
            await Scrolled<OverlayEditorView>("overlay-on-light-own");
            page.OverlayInGames = false;
            editor.LightBackdrop = false;
            CaptureOverlayPresets(directory, tag, scale);
            page.StartSessionCommand.Execute(null);
            await Task.Delay(1500);
            await Tab(0, "session");
            await CapturePerformanceAsync(window, page, directory, tag, scale);
            page.EndSessions();
            while (page.HasActiveSession) await Task.Delay(50);
            await Tab(0, "session-ended");
            await Tab(GamingBoostViewModel.HistoryTab, "history");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    /// <summary>Every preset drawn by the overlay renderer over a plain game-like backdrop, with illustrative numbers.</summary>
    private static void CaptureOverlayPresets(string directory, string tag, double scale)
    {
        foreach (var preset in Enum.GetValues<OverlayPreset>())
        {
            var settings = OverlaySettings.For(preset);
            var view = new OverlayView { Settings = settings, Content = OverlayContent.Sample(settings, "Dados ilustrativos") };
            var host = new Border
            {
                Child = view, Padding = new Thickness(24),
                Background = new LinearGradientBrush(System.Windows.Media.Color.FromRgb(0x2B, 0x4C, 0x6F), System.Windows.Media.Color.FromRgb(0x6E, 0x7F, 0x95), 90),
            };
            host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            host.Arrange(new Rect(host.DesiredSize));
            host.UpdateLayout();
            Shot(host, Path.Combine(directory, $"{tag}-preset-{preset.ToString().ToLowerInvariant()}.png"), scale);
            // Cost of one redraw, measured and laid out again as when a new reading arrives.
            var clock = Stopwatch.StartNew();
            for (var pass = 0; pass < 500; pass++) { view.InvalidateMeasure(); view.InvalidateVisual(); host.UpdateLayout(); }
            File.AppendAllText(Path.Combine(directory, $"{tag}-overlay-draw.tsv"), $"{preset}\t{clock.Elapsed.TotalMilliseconds / 500:F3} ms\n");
        }
    }

    /// <summary>The Performance, Comparison and Bottleneck tabs, from the first visit to a running capture.</summary>
    private static async Task CapturePerformanceAsync(MainWindow window, GamingBoostViewModel page, string directory, string tag, double scale)
    {
        var performance = page.Performance;
        var content = (FrameworkElement)window.Content;
        async Task Pages<T>(int section, string name) where T : FrameworkElement
        {
            (page.SelectedTab, page.PerformanceSection) = (GamingBoostViewModel.PerformanceTab, section);
            await Settle(700);
            var scroll = Descendant<ScrollViewer>(Descendant<T>(window));
            scroll.ScrollToTop();
            await Settle(250);
            for (var part = 1; ; part++)
            {
                Shot(content, Path.Combine(directory, $"{tag}-{name}-{part}.png"), scale);
                if (scroll.VerticalOffset >= scroll.ScrollableHeight - 1) break;
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + scroll.ViewportHeight * 0.85);
                await Settle(250);
            }
        }

        SaveFixtureCaptures(performance.Captures.Store, page.SelectedGame!.Game);
        page.SelectedTab = GamingBoostViewModel.PerformanceTab;
        await performance.ReloadAsync();
        performance.Delay = performance.Delays[0];
        await Settle(700);
        Shot(content, Path.Combine(directory, $"{tag}-dashboard-idle.png"), scale);
        performance.ToggleMonitoringCommand.Execute(null);
        await Task.Delay(5000);
        await Pages<PerformanceView>(GamingBoostViewModel.MeasureSection, "dashboard-live");
        performance.ToggleMonitoringCommand.Execute(null);
        await Task.Delay(500);
        performance.StartCaptureCommand.Execute(null);
        await Task.Delay(6000);
        page.SelectedTab = GamingBoostViewModel.PerformanceTab;
        Descendant<ScrollViewer>(Descendant<PerformanceView>(window)).ScrollToTop();
        await Settle(600);
        Shot(content, Path.Combine(directory, $"{tag}-capturing.png"), scale);
        performance.CancelCaptureCommand.Execute(null);
        while (performance.IsCapturing) await Task.Delay(50);
        performance.SelectedCapture = performance.Rows[1];
        await Pages<PerformanceView>(GamingBoostViewModel.MeasureSection, "performance");
        foreach (var row in performance.Rows.Skip(1).Take(3)) row.IsAfter = true;
        foreach (var row in performance.Rows.Skip(4)) row.IsBefore = true;
        await performance.SaveComparisonCommand.ExecuteAsync(null);
        await Pages<ComparisonView>(GamingBoostViewModel.ComparisonSection, "comparison");
        await Pages<DiagnosisView>(GamingBoostViewModel.DiagnosisSection, "diagnosis");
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
        await Task.Delay(2000);
        lines.Add($"memory-page-open-mb\t{Memory():F1}");
        lines.Add($"idle-cpu-page-open-percent\t{await Cpu(10):F3}");
        await Show(main.Settings);
        await Task.Delay(2000);
        lines.Add($"idle-cpu-page-hidden-percent\t{await Cpu(10):F3}");
        lines.Add($"idle-cpu-page-hidden-later-percent\t{await Cpu(10):F3}");
        lines.Add($"reopen-ms\t{await Show(page):F1}");
        var refresh = Stopwatch.StartNew();
        await page.RefreshCommand.ExecuteAsync(null);
        lines.Add($"manual-refresh-ms\t{refresh.Elapsed.TotalMilliseconds:F1}");
        for (var tab = 1; tab <= GamingBoostViewModel.HistoryTab; tab++)
        {
            var clock = Stopwatch.StartNew();
            page.SelectedTab = tab;
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            lines.Add($"tab-{tab}-ms\t{clock.Elapsed.TotalMilliseconds:F1}");
        }
        lines.Add($"memory-all-tabs-mb\t{Memory():F1}\tmanaged={GC.GetTotalMemory(true) / 1048576d:F1}");
        lines.Add($"children-after\t{Children(process.Id)}");
        page.SelectedTab = GamingBoostViewModel.OverlayTab;
        await Task.Delay(2000);
        // What one step of a slider costs until the page is still again.
        var steps = new List<double>();
        for (var step = 0; step < 60; step++)
        {
            var clock = Stopwatch.StartNew();
            page.OverlayEditor.FontSize = 11 + step % 15;
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            if (step >= 10) steps.Add(clock.Elapsed.TotalMilliseconds);
        }
        steps.Sort();
        page.OverlayEditor.DiscardCommand.Execute(null);
        lines.Add($"overlay-editor-step-ms\t{steps[steps.Count / 2]:F1}\tmax={steps[^1]:F1}");
        // Twice: work left over from the edits ends, a running timer or animation does not.
        lines.Add($"idle-cpu-overlay-editor-percent\t{await Cpu(10):F3}");
        lines.Add($"idle-cpu-overlay-editor-later-percent\t{await Cpu(10):F3}");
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
                    others, new FixtureGamingSystem());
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
                var sessions = new GameSessionManager(new WindowsGamingSystem(), root);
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
