using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    // This fixture also compiles against the incoming RC.22 revision.
    private static async Task CaptureRc22UpdateProgressAsync(MainWindow window, MainViewModel main, string directory, string tag,
        double scale, bool profile)
    {
        var fixture = App.Services.GetRequiredService<UpdateProgressFixture>();
        var updates = main.Updates;
        updates.ReviewBatch = _ => true;
        var dispatcher = window.Dispatcher;
        await Navigate(updates);
        if (updates.LoadCommand.ExecutionTask is { } initial) await initial.WaitAsync(TimeSpan.FromSeconds(10));

        using var probe = profile ? new UpdateProgressProbe(dispatcher, updates) : null;
        var layout = new List<string>();
        fixture.HoldScan = true;
        var clicked = Stopwatch.GetTimestamp();
        var scan = updates.RefreshCommand.ExecuteAsync(null);
        await dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        var firstLoadingMs = Stopwatch.GetElapsedTime(clicked).TotalMilliseconds;
        if (!updates.IsScanning || !Descendants<ProgressBar>(window).Any(bar => bar.IsVisible && bar.IsIndeterminate))
            throw new InvalidOperationException("Expected a visible scan.");
        await Task.Delay(profile ? 1150 : 1350);
        await Capture("01-scan");
        probe?.Mark("scan");
        fixture.ScanFinished.SetResult();
        await scan.WaitAsync(TimeSpan.FromSeconds(10));
        fixture.HoldScan = false;

        updates.AllSelected = true;
        var batch = updates.UpdateSelectedCommand.ExecuteAsync(null);
        var first = await Attempt(0);
        var portuguese = LocalizationService.Current.CultureName == "pt-BR";
        first.Output(portuguese ? "Baixando https://example.invalid/fixture" : "Downloading https://example.invalid/fixture");
        await Until(() => updates.ShowDownloadProgress && updates.DownloadIndeterminate);
        await Capture("02-download-indeterminate");
        var unit = profile ? "KB" : "KiB";
        var frames = Enumerable.Range(1, 900).Select(i => $"██▒ {i} {unit} / 900 {unit}").ToArray();
        var producer = Task.Run(async () =>
        {
            for (var index = 0; index < frames.Length; index += 6)
            {
                for (var offset = 0; offset < 6; offset++) first.Output(frames[index + offset]);
                await Task.Delay(15);
            }
        });
        await Task.Delay(1200);
        await Capture("03-download-determined");
        await producer.WaitAsync(TimeSpan.FromSeconds(10));
        await Until(() => updates.DownloadPercent == 100);
        probe?.Mark("download");
        first.Output(portuguese ? "Hash do instalador verificado com êxito" : "Successfully verified installer hash");
        await Until(() => !updates.ShowDownloadProgress);
        first.Output(portuguese ? "Iniciando a instalação do pacote..." : "Starting package install...");
        await Until(() => updates.OperationStatus == LocalizationService.Source("UpdateOperation.Installing"));
        await Capture("04-install");
        if (!profile)
        {
            first.Output("  █████████████  45%");
            await Until(() => !updates.OperationIndeterminate && updates.OperationPercent == 45);
            await Capture("04b-install-percent");
            first.Output("\x1b]9;4;3;0\x1b\\");
            await Until(() => updates.OperationIndeterminate);
        }
        await Task.Delay(profile ? 1500 : 150);
        probe?.Mark("installerVisible");
        var indicator = Descendants<UpdatesPage>(window).Single().FindName("UpdateIndeterminateProgress") as ProgressBar;
        var marquee = indicator?.Template.FindName("marquee", indicator) as WinCoreMarquee;
        if (marquee is null) throw new InvalidOperationException("Expected horizontal marquee progress bar.");
        await Navigate(main.History);
        if (marquee.IsAnimating) throw new InvalidOperationException("An unloaded marquee still has a clock.");
        if (profile)
        {
            await Task.Delay(350);
            probe!.Mark("navigation");
        }
        await Task.Delay(profile ? 1500 : 150);
        probe?.Mark("installerAway");
        await Navigate(updates);
        if (!updates.IsUpdating || fixture.Attempts.Count != 1) throw new InvalidOperationException("Navigation restarted the queue.");
        await Capture("05-return");
        first.Output(LocalizationService.Source("UpdateOperation.WaitingForExternalInstaller"));
        await Task.Delay(320);
        await Capture("06-external");
        first.Complete();
        await Until(() => updates.OperationStatus == LocalizationService.Source("UpdateOperation.Confirming"));
        await Capture("07-verification");
        first.Installed.SetResult("2.0");
        var second = await Attempt(1);
        await Capture("08-queue");
        if (!profile)
        {
            second.Output(portuguese ? "Baixando https://example.invalid/percent-only" : "Downloading https://example.invalid/percent-only");
            second.Output("  ███ 25%");
            await Task.Delay(550);
            second.Output("  ██████ 50%");
            await Task.Delay(550);
            second.Output("  █████████ 75%");
            await Until(() => !updates.DownloadIndeterminate && updates.DownloadEta.Contains("restantes", StringComparison.Ordinal));
            await Capture("08b-download-percent-only");
        }
        second.Complete(exitCode: 5);
        second.Installed.SetResult("1.0");
        var third = await Attempt(2);
        third.Complete();
        third.Installed.SetResult("2.0");
        await batch.WaitAsync(TimeSpan.FromSeconds(10));
        await Capture("09-results");
        if (profile)
        {
            probe!.Mark("queueDone");
            await Task.Delay(2000);
            probe.Mark("idleOnUpdates");
            await Navigate(main.History);
            await Task.Delay(450);
            probe.Mark("historyEntry");
            await Task.Delay(2000);
            probe.Mark("idleOnHistory");
            await probe.SaveAsync(Path.Combine(directory, $"{tag}.json"), firstLoadingMs, frames.Length);
            return;
        }

        // Leave the uncertain attempt last. Its receipt must remain available for recovery.
        await updates.RefreshCommand.ExecuteAsync(null);
        updates.AllSelected = false;
        updates.Rows[0].IsSelected = true;
        batch = updates.UpdateSelectedCommand.ExecuteAsync(null);
        var failed = await Attempt(3);
        failed.Complete(exitCode: 5);
        failed.Installed.SetResult("1.0");
        await batch.WaitAsync(TimeSpan.FromSeconds(10));
        await Capture("10-failed");

        await NewQueue();
        batch = updates.UpdateSelectedCommand.ExecuteAsync(null);
        var fourth = await Attempt(4);
        updates.CancelUpdateCommand.Execute(null);
        await Capture("11-stop-requested");
        fourth.Complete(exitCode: 1602, cancelled: true);
        fourth.Installed.SetResult("1.0");
        await batch.WaitAsync(TimeSpan.FromSeconds(10));
        await Capture("12-stopped");

        await NewQueue();
        batch = updates.UpdateSelectedCommand.ExecuteAsync(null);
        var fifth = await Attempt(5);
        fifth.Installed.SetResult(null);
        fifth.Finished.SetResult(new() { Interrupted = true, HasExitCode = false });
        await batch.WaitAsync(TimeSpan.FromSeconds(10));
        if (!updates.HasInterruptedUpdate) throw new InvalidOperationException("Expected an unresolved interruption.");
        await Capture("13-uncertain");
        await File.WriteAllLinesAsync(Path.Combine(directory, $"{tag}-layout.txt"), layout);

        async Task NewQueue()
        {
            await updates.RefreshCommand.ExecuteAsync(null);
            updates.AllSelected = true;
        }

        async Task Navigate(ViewModelBase target)
        {
            main.NavItems.Single(item => ReferenceEquals(item.ViewModel, target)).IsSelected = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }

        async Task<ProgressAttempt> Attempt(int index)
        {
            try { await Until(() => fixture.Attempts.Count > index || batch.IsCompleted); }
            catch (TimeoutException ex)
            {
                throw new TimeoutException($"Attempt {index + 1}: {updates.StatusText} | {updates.OperationStatus}", ex);
            }
            if (fixture.Attempts.Count <= index)
            {
                await batch;
                throw new InvalidOperationException($"Attempt {index + 1} did not start: {updates.StatusText} | " +
                    $"Selection {updates.SelectedCount} | {updates.UpdateSelectedDisabledReason} | {updates.BatchSummary} | {updates.LogLines.LastOrDefault()}");
            }
            return fixture.Attempts[index];
        }

        async Task Capture(string scene)
        {
            if (profile) return;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var page = Descendants<UpdatesPage>(window).Single();
            var scroll = (ScrollViewer)page.FindName("UpdateControlsScroll");
            scroll.ScrollToTop();
            window.UpdateLayout();
            layout.Add($"{scene} | {updates.CurrentOperation} | {updates.OperationStatus} | {updates.BatchSummary} | controls {scroll.ViewportHeight:0}/{scroll.ExtentHeight:0}");
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-{scene}.png"), scale);
        }

        static async Task Until(Func<bool> ready)
        {
            var watch = Stopwatch.StartNew();
            while (!ready())
            {
                if (watch.Elapsed >= TimeSpan.FromSeconds(8)) throw new TimeoutException("Fixture state was not published.");
                await Task.Delay(25);
            }
        }
    }

    private sealed class ProgressAttempt(Action<string> output)
    {
        internal Action<string> Output { get; } = output;
        internal TaskCompletionSource<ProcessRunResult> Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<string?> Installed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void Complete(int exitCode = 0, bool cancelled = false) =>
            Finished.SetResult(new()
            {
                ExitCode = exitCode,
                Cancelled = cancelled,
                Observation = new(ControlledProcessState.Exited, DelegatedProcessState.CompletionVerified),
            });
    }

    private sealed class UpdateProgressFixture : IControlledWinGetService
    {
        internal bool HoldScan { get; set; }
        internal TaskCompletionSource ScanFinished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal List<ProgressAttempt> Attempts { get; } = [];
        public string? ExecutablePath => null;
        public WinGetAvailability? LastDetection => null;
        public async Task<WinGetAvailability> DetectAsync(CancellationToken token = default)
        {
            if (HoldScan) await Task.Delay(175, token);
            return new() { IsInstalled = true };
        }

        public async Task<WinGetScanResult> ListUpdatesAsync(CancellationToken token = default)
        {
            if (HoldScan) await ScanFinished.Task.WaitAsync(token);
            return new()
            {
                Packages = new[] { "OpenBot", "Northwind Editor", "Atlas Player" }.Select((name, i) => new WinGetPackage
                {
                    Id = $"Fixture.App{i + 1}", Name = name, InstalledVersion = "1.0", AvailableVersion = "2.0", Source = "winget",
                }).ToArray(),
            };
        }

        public Task<ProcessRunResult> UpgradePackageAsync(WinGetPackage package, Action<string>? output, CancellationToken token) =>
            throw new NotSupportedException();

        public Task<ProcessRunResult> UpgradeControlledAsync(WinGetPackage package, Action<string> output, WinGetProcessControl control,
            CancellationToken token)
        {
            control.RootIdentity = new(int.MaxValue, 1);
            control.State = WinGetControlState.Running;
            var attempt = new ProgressAttempt(output);
            Attempts.Add(attempt);
            return attempt.Finished.Task;
        }

        public Task<string?> ReadInstalledVersionAsync(WinGetPackage package) => Attempts[^1].Installed.Task;
    }

    private sealed class UpdateProgressProbe : IDisposable
    {
        private readonly Dispatcher _dispatcher;
        private readonly UpdatesViewModel _updates;
        private readonly Process _process = Process.GetCurrentProcess();
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _pulse;
        private readonly List<double> _input = [];
        private readonly Dictionary<DispatcherOperation, long> _renders = [];
        private readonly List<Measurement> _measurements = [];
        private Snapshot _previous;
        private int _notifications, _downloadNotifications, _renderCount;
        private double _renderMs;

        internal UpdateProgressProbe(Dispatcher dispatcher, UpdatesViewModel updates)
        {
            _dispatcher = dispatcher;
            _updates = updates;
            _previous = Read();
            _updates.PropertyChanged += OnPropertyChanged;
            _dispatcher.Hooks.OperationStarted += OnStarted;
            _dispatcher.Hooks.OperationCompleted += OnCompleted;
            var token = _stop.Token;
            _pulse = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        await Task.Delay(30, token).ConfigureAwait(false);
                        var posted = Stopwatch.GetTimestamp();
                        await dispatcher.InvokeAsync(() => _input.Add(Stopwatch.GetElapsedTime(posted).TotalMilliseconds),
                            DispatcherPriority.Input, token).Task.ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            }, token);
        }

        private void OnPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            _notifications++;
            if (args.PropertyName == nameof(UpdatesViewModel.DownloadPercent)) _downloadNotifications++;
        }

        private void OnStarted(object? sender, DispatcherHookEventArgs args)
        {
            if (args.Operation.Priority == DispatcherPriority.Render) _renders[args.Operation] = Stopwatch.GetTimestamp();
        }

        private void OnCompleted(object? sender, DispatcherHookEventArgs args)
        {
            if (!_renders.Remove(args.Operation, out var start)) return;
            _renderCount++;
            _renderMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        private Snapshot Read()
        {
            _process.Refresh();
            return new(Stopwatch.GetTimestamp(), _process.TotalProcessorTime.TotalMilliseconds, GC.GetTotalAllocatedBytes(false),
                _process.PrivateMemorySize64, _notifications, _downloadNotifications, _renderCount, _renderMs);
        }

        internal void Mark(string name)
        {
            var now = Read();
            _input.Sort();
            double? Percentile(double percentile) => _input.Count == 0 ? null : _input[(int)Math.Ceiling(_input.Count * percentile) - 1];
            _measurements.Add(new(name, Stopwatch.GetElapsedTime(_previous.Timestamp, now.Timestamp).TotalMilliseconds,
                now.CpuMs - _previous.CpuMs, now.Allocated - _previous.Allocated, now.PrivateBytes, _input.Count,
                Percentile(0.95), Percentile(0.99), now.Notifications - _previous.Notifications,
                now.DownloadNotifications - _previous.DownloadNotifications, now.RenderCount - _previous.RenderCount,
                now.RenderMs - _previous.RenderMs));
            _previous = now;
            _input.Clear();
        }

        internal async Task SaveAsync(string path, double firstLoadingMs, int frames)
        {
            _stop.Cancel();
            await _pulse;
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { firstLoadingMs, frames, phases = _measurements },
                new JsonSerializerOptions { WriteIndented = true }));
        }

        public void Dispose()
        {
            _stop.Cancel();
            _dispatcher.Hooks.OperationStarted -= OnStarted;
            _dispatcher.Hooks.OperationCompleted -= OnCompleted;
            _updates.PropertyChanged -= OnPropertyChanged;
            _stop.Dispose();
            _process.Dispose();
        }

        private readonly record struct Snapshot(long Timestamp, double CpuMs, long Allocated, long PrivateBytes,
            int Notifications, int DownloadNotifications, int RenderCount, double RenderMs);
        private sealed record Measurement(string Name, double WallMs, double CpuMs, long AllocatedBytes, long PrivateBytes,
            int InputSamples, double? P95Ms, double? P99Ms, int Notifications, int DownloadNotifications, int RenderCount, double RenderMs);
    }
}
