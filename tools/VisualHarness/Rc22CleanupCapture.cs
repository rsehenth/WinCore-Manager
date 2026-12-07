using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static void ConfigureRc22Cleanup(IServiceCollection services)
    {
        var root = Path.GetFullPath(Args["cleanup-fixtures"]);
        if (Directory.Exists(root)) throw new InvalidOperationException("Use a new fixture directory.");
        var local = Path.Combine(root, "Local");
        var roaming = Path.Combine(root, "Roaming");
        Directory.CreateDirectory(roaming);
        var profile = Args.ContainsKey("cleanup-profile");
        var count = int.Parse(Args.GetValueOrDefault("cleanup-count", "256"));
        PutFiles(Path.Combine(local, "Temp"), count, ".tmp");
        PutFiles(Path.Combine(local, "CrashDumps"), 8, ".dmp");
        PutFiles(Path.Combine(local, "Google", "Chrome", "User Data", "Default", "Cache"), 16, ".bin");
        var fixture = new Rc22CleanupFixture();
        if (profile)
        {
            fixture.Volume.Release.Set();
            fixture.Temp.Release.Set();
            fixture.Categories.Release.Set();
        }
        services.AddSingleton(fixture);
        services.AddSingleton<ICleanupPlatform>(fixture);
        services.AddSingleton(sp => new CleanupService(fixture, sp.GetRequiredService<IWindowsTools>(),
            sp.GetRequiredService<IHistoryService>())
        {
            DirectFiles = CleanupFiles.ForUserPaths(local, roaming,
                isRunning: _ => { fixture.Pass(fixture.Categories, 2); return false; },
                resolveTemp: () =>
                {
                    fixture.Pass(fixture.Temp, 12);
                    return UserTempAccess.Resolve("fixture", local);
                }),
        });
        services.AddSingleton(sp => new CleanupViewModel(sp.GetRequiredService<CleanupService>(),
            sp.GetRequiredService<IWindowsFeatureConfirmation>())
        {
            AnalysisClock = profile ? TimeProvider.System : fixture.Clock,
            CategoryMeasured = profile ? (key, duration) => fixture.CategoryTimes[key] = duration.TotalMilliseconds : null,
        });

        static void PutFiles(string path, int count, string extension)
        {
            Directory.CreateDirectory(path);
            var old = DateTime.UtcNow.AddDays(-9);
            for (var i = 0; i < count; i++)
            {
                var file = Path.Combine(path, $"fixture-{i}{extension}");
                File.WriteAllText(file, "WinCore read-only test fixture");
                File.SetCreationTimeUtc(file, old);
                File.SetLastWriteTimeUtc(file, old);
            }
        }
    }

    private static async Task CaptureRc22CleanupAsync(MainWindow window, MainViewModel shell, string output, string tag, double scale)
    {
        var fixture = App.Services.GetRequiredService<Rc22CleanupFixture>();
        var model = shell.Cleanup;
        if (Args.ContainsKey("cleanup-profile"))
        {
            await ProfileCleanupAsync(window, shell, output, fixture);
            return;
        }
        ScrollViewer scroll;
        try
        {
            shell.NavItems.Single(item => item.ViewModel == model).IsSelected = true;
            await fixture.Volume.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var first = model.RefreshCommand.ExecutionTask!;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var page = Descendant<CleanupPage>(window) ?? throw new InvalidOperationException("Cleanup page was not laid out.");
            scroll = (ScrollViewer)page.FindName("CleanupScroll");
            var bar = (ProgressBar)page.FindName("CleanupAnalysisBar");
            var direct = (FrameworkElement)page.FindName("CleanupDirectCard");

            await Save("02-indeterminate", direct);
            if (!bar.IsIndeterminate) throw new InvalidOperationException("Expected indeterminate preparation.");
            fixture.Volume.Release.Set();
            await fixture.Temp.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitFor(() => model.HasUsage);
            await Save("01-layout");
            if (window.ActualHeight < 600)
                await Save("01b-cards", (FrameworkElement)page.FindName("WindowsVolumeCard"));
            fixture.Temp.Release.Set();
            await fixture.Categories.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitFor(() => model.AnalysisProgress is { Value: > 0, IsIndeterminate: false });
            await Save("03-determined", direct);
            fixture.Categories.Release.Set();
            await first.WaitAsync(TimeSpan.FromSeconds(10));
            if (!model.AnalysisResult.Keys.Contains("Cleanup.AnalysisComplete"))
                throw new InvalidOperationException(string.Join(", ", model.AnalysisResult.Keys));
            await Save("04-results", direct);
            await Save("05-sidebar", (FrameworkElement)page.FindName("CleanupHero"));

            await model.RefreshCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));
            fixture.Temp.Reset();
            var third = model.RefreshCommand.ExecuteAsync(null);
            await fixture.Temp.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            fixture.Clock.Advance(3);
            await WaitFor(() => model.AnalysisProgress is { RemainingSeconds: > 0 });
            await Save("06-eta", direct);
            model.CancelCommand.Execute(null);
            await Save("07-cancelling", direct);
            if (bar.IsVisible) throw new InvalidOperationException("The progress animation is still visible.");
            fixture.Temp.Release.Set();
            await third.WaitAsync(TimeSpan.FromSeconds(10));
            if (model.AnalysisProgress is not null) throw new InvalidOperationException("Residual progress.");
            await Save("08-cancelled", direct);
            File.WriteAllText(Path.Combine(output, "visual-validation.txt"),
                $"Window: {window.ActualWidth} x {window.ActualHeight} DIPs. DPI scale: {VisualTreeHelper.GetDpi(window).DpiScaleX}."
                + Environment.NewLine + "The fixture clock advances at controlled pipeline boundaries.");
        }
        finally
        {
            fixture.Volume.Release.Set();
            fixture.Temp.Release.Set();
            fixture.Categories.Release.Set();
        }

        async Task Save(string name, FrameworkElement? target = null)
        {
            if (target is null) scroll.ScrollToTop();
            else
            {
                var y = target.TranslatePoint(new Point(), scroll).Y + scroll.VerticalOffset;
                scroll.ScrollToVerticalOffset(Math.Max(0, y - 16));
            }
            await Settle(120);
            Shot((FrameworkElement)window.Content, Path.Combine(output, $"{tag}-{name}.png"), scale);
        }

        static async Task WaitFor(Func<bool> predicate)
        {
            for (var attempt = 0; attempt < 60 && !predicate(); attempt++) await Task.Delay(50);
            if (!predicate()) throw new TimeoutException("Cleanup state did not become visible.");
        }
    }

    private static async Task ProfileCleanupAsync(MainWindow window, MainViewModel shell, string output, Rc22CleanupFixture fixture)
    {
        using var process = Process.GetCurrentProcess();
        var model = shell.Cleanup;
        var clock = Stopwatch.StartNew();
        var stamp = Stopwatch.GetTimestamp();
        var initialCpu = process.TotalProcessorTime;
        var initialAllocated = GC.GetTotalAllocatedBytes();
        var entries = new List<(double At, CleanupAnalysisProgress Progress)>();
        var gaps = new List<double>();
        var last = clock.Elapsed.TotalMilliseconds;
        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) =>
        {
            var now = clock.Elapsed.TotalMilliseconds;
            gaps.Add(Math.Max(0, now - last - 30));
            last = now;
        };
        void Changed(object? _, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(model.AnalysisProgress) && model.AnalysisProgress is { } progress)
                entries.Add((clock.Elapsed.TotalMilliseconds, progress));
        }
        model.PropertyChanged += Changed;
        timer.Start();
        try
        {
            shell.NavItems.Single(item => item.ViewModel == model).IsSelected = true;
            await Dispatcher.Yield(DispatcherPriority.Render);
            window.UpdateLayout();
            var layout = clock.Elapsed.TotalMilliseconds;
            var load = model.RefreshCommand.ExecutionTask!;
            if (Args.ContainsKey("cleanup-cancel"))
            {
                while (model.AnalysisProgress is { FilesExamined: 0 } && !load.IsCompleted) await Task.Delay(25);
                if (!load.IsCompleted && Descendant<CleanupPage>(window) is { } view)
                {
                    var selectedCard = (FrameworkElement)view.FindName("CleanupDirectCard");
                    selectedCard.BringIntoView();
                    window.UpdateLayout();
                    Shot((FrameworkElement)window.Content, Path.Combine(output, "temp-during-first-category.png"), 1);
                }
                var cancelAt = clock.Elapsed.TotalMilliseconds;
                model.CancelCommand.Execute(null);
                var cancelVisualMs = clock.Elapsed.TotalMilliseconds - cancelAt;
                await load.WaitAsync(TimeSpan.FromSeconds(60));
                Save(new { cancelAt, cancelVisualMs, cancelLatencyMs = clock.Elapsed.TotalMilliseconds - cancelAt });
                return;
            }
            await load.WaitAsync(TimeSpan.FromMinutes(3));
            process.Refresh();
            var ordered = gaps.Order().ToArray();
            var firstWork = entries.FindIndex(entry => entry.Progress.FilesExamined > 0);
            Save(new
            {
                layoutMs = layout,
                scanStartMs = Stopwatch.GetElapsedTime(stamp, fixture.ScanStarted).TotalMilliseconds,
                firstVisualMs = entries.Count > 0 ? entries[0].At : (double?)null,
                firstWorkVisualMs = firstWork >= 0 ? entries[firstWork].At : (double?)null,
                firstWork = firstWork >= 0 ? entries[firstWork].Progress : null,
                totalMs = clock.Elapsed.TotalMilliseconds,
                cpuMs = (process.TotalProcessorTime - initialCpu).TotalMilliseconds,
                allocatedBytes = GC.GetTotalAllocatedBytes() - initialAllocated,
                privateBytes = process.PrivateMemorySize64,
                workingSet = process.WorkingSet64,
                heapBytes = GC.GetTotalMemory(false),
                handles = process.HandleCount,
                threads = process.Threads.Count,
                dispatcher = new { p50 = Percentile(.50), p95 = Percentile(.95), p99 = Percentile(.99), max = Percentile(1) },
                categories = fixture.CategoryTimes,
                result = model.AnalysisResult.Keys,
            });

            double Percentile(double p) => ordered.Length == 0 ? 0 : ordered[(int)Math.Ceiling(ordered.Length * p) - 1];
        }
        finally
        {
            timer.Stop();
            model.PropertyChanged -= Changed;
        }

        void Save(object result) => File.WriteAllText(Path.Combine(output, "cleanup-profile.json"),
            JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
    }

    private sealed class Rc22CleanupClock : TimeProvider
    {
        private long _stamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _stamp);
        public void Advance(int seconds) => Interlocked.Add(ref _stamp, TimeSpan.FromSeconds(seconds).Ticks);
    }

    private sealed class Rc22CleanupGate : IDisposable
    {
        public TaskCompletionSource Entered { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Release { get; } = new(false);
        public void Reset()
        {
            Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Release.Reset();
        }
        public void Dispose() => Release.Dispose();
    }

    private sealed class Rc22CleanupFixture : ICleanupPlatform, IDisposable
    {
        public Rc22CleanupClock Clock { get; } = new();
        public ConcurrentDictionary<string, double> CategoryTimes { get; } = new();
        public long ScanStarted { get; private set; }
        public Rc22CleanupGate Volume { get; } = new();
        public Rc22CleanupGate Temp { get; } = new();
        public Rc22CleanupGate Categories { get; } = new();
        public void Pass(Rc22CleanupGate gate, int seconds)
        {
            gate.Entered.TrySetResult();
            if (!gate.Release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Fixture gate timed out.");
            Clock.Advance(seconds);
        }
        public WindowsVolume ReadWindowsVolume()
        {
            ScanStarted = Stopwatch.GetTimestamp();
            Pass(Volume, 0);
            return new(@"D:\", "fixture", 256L << 30, 144L << 30);
        }
        public IReadOnlyList<CleanupCategory> ReadCatalog() => [];
        public RecycleEstimate? QueryRecycleBin(string root) => new(0, 0);
        public WindowsActionResult EmptyRecycleBin(string root, nint owner) => throw new NotSupportedException();
        public void Dispose()
        {
            Volume.Dispose();
            Temp.Dispose();
            Categories.Dispose();
        }
    }
}
