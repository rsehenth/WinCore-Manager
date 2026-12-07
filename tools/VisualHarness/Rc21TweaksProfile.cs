using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static void ConfigureRc21Tweaks(IServiceCollection services)
    {
        services.AddSingleton(new TweaksProfileTrace(Dispatcher.CurrentDispatcher));
        services.AddSingleton<ITweakJournal>(_ => new WindowsTweakJournal(Path.Combine(Args["out"], "fixture-tweak-journal")));
        services.AddSingleton<IBackgroundAppsJournal>(_ => new WindowsBackgroundAppsJournal(Path.Combine(Args["out"], "fixture-apps-journal")));
        services.AddSingleton<ITweakPlatform, ProfileTweakPlatform>();
        services.AddSingleton<IWindowsTools, ProfileWindowsTools>();
        services.AddSingleton<IRestorePointReader, ProfileRestoreReader>();
        services.AddSingleton<ProfileBackgroundApps>();
        services.AddSingleton<IBackgroundAppsPlatform>(sp => sp.GetRequiredService<ProfileBackgroundApps>());
        services.AddSingleton<IProgramInventoryService, ProfilePrograms>();
    }

    private static async Task ProfileRc21TweaksAsync(MainWindow window, MainViewModel vm, string outDir)
    {
        var trace = App.Services!.GetRequiredService<TweaksProfileTrace>();
        var model = vm.Tweaks;
        if (Args.ContainsKey("expanded-tweaks")) model.GetType().GetProperty("OptimizationExpanded")?.SetValue(model, true);
        var apps = model.BackgroundApps!;
        var tweaks = vm.NavItems.Single(item => item.ViewModel == model);
        var dashboard = vm.NavItems.Single(item => item.ViewModel == vm.Dashboard);
        var history = vm.NavItems.Single(item => item.ViewModel == vm.History);
        using var stop = new CancellationTokenSource();
        var pulse = new List<DispatcherSample>();
        var counters = new List<ProcessSample>();
        await Settle(1800);
        var detailed = Args.ContainsKey("trace-dispatcher");
        var active = new Stack<(DispatcherOperation Operation, double Start, int Publications)>();
        var callbacks = new List<object>();
        var publications = new List<object>();
        var messages = new List<object>();
        using var runtimeEvents = detailed ? new TweaksRuntimeEvents(trace.Start) : null;
        var callbackName = detailed ? typeof(DispatcherOperation).GetProperty("Name", BindingFlags.NonPublic | BindingFlags.Instance) : null;
        var commandNotifications = 0;
        void OnStarted(object? sender, DispatcherHookEventArgs args) =>
            active.Push((args.Operation, trace.Start.Elapsed.TotalMilliseconds, publications.Count));
        void OnCompleted(object? sender, DispatcherHookEventArgs args)
        {
            if (!active.TryPeek(out var entry) || entry.Operation != args.Operation) return;
            active.Pop();
            var end = trace.Start.Elapsed.TotalMilliseconds;
            callbacks.Add(new
            {
                entry.Start, End = end, Priority = args.Operation.Priority.ToString(),
                Name = callbackName?.GetValue(args.Operation) as string,
                Publications = publications.Count - entry.Publications,
            });
        }
        void OnChanged(object? sender, PropertyChangedEventArgs args) => publications.Add(new
        {
            At = trace.Start.Elapsed.TotalMilliseconds,
            Model = ReferenceEquals(sender, model) ? "Tweaks" : "BackgroundApps",
            args.PropertyName,
        });
        void OnCanExecuteChanged(object? sender, EventArgs args) => commandNotifications++;
        void OnMessage(ref MSG message, ref bool handled) => messages.Add(new
        {
            At = trace.Start.Elapsed.TotalMilliseconds,
            Code = message.message,
            Window = message.hwnd.ToInt64(),
            Timer = message.message == 0x0113 ? (long?)message.wParam.ToInt64() : null,
        });
        if (detailed)
        {
            ComponentDispatcher.ThreadFilterMessage += OnMessage;
            window.Dispatcher.Hooks.OperationStarted += OnStarted;
            window.Dispatcher.Hooks.OperationCompleted += OnCompleted;
            model.PropertyChanged += OnChanged;
            apps.PropertyChanged += OnChanged;
            model.ApplyCommand.CanExecuteChanged += OnCanExecuteChanged;
        }
        trace.Start.Start();
        var inputSampler = Task.Run(async () =>
        {
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
                while (await timer.WaitForNextTickAsync(stop.Token))
                {
                    var posted = trace.Start.Elapsed.TotalMilliseconds;
                    var sample = await window.Dispatcher.InvokeAsync(() =>
                    {
                        var completed = trace.Start.Elapsed.TotalMilliseconds;
                        var page = Descendants<TweaksPage>(window).FirstOrDefault();
                        var power = page?.FindName("PowerRows") as ItemsControl;
                        var folder = page?.FindName("FolderRows") as ItemsControl;
                        return new DispatcherSample(posted, completed, model.IsBusy, apps.IsBusy,
                            power is { IsEnabled: true, HasItems: true }, folder is { IsEnabled: true, HasItems: true },
                            model.OpenPerformanceCommand.CanExecute(null), model.RestoreDescription.Length > 0, apps.Visible.Count);
                    }, DispatcherPriority.Input, stop.Token).Task;
                    pulse.Add(sample);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        });
        var processSampler = Task.Run(async () =>
        {
            using var process = Process.GetCurrentProcess();
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
            try
            {
                do
                {
                    process.Refresh();
                    var gc = GC.GetGCMemoryInfo();
                    var memory = new ExtendedMemoryCounters { Size = (uint)Marshal.SizeOf<ExtendedMemoryCounters>() };
                    var privateWorkingSet = GetProcessMemoryInfo(process.Handle, ref memory, memory.Size) ? (long?)memory.PrivateWorkingSet : null;
                    counters.Add(new(trace.Start.Elapsed.TotalMilliseconds, process.TotalProcessorTime.TotalMilliseconds,
                        process.WorkingSet64, privateWorkingSet, process.PrivateMemorySize64, GC.GetTotalMemory(false), gc.HeapSizeBytes,
                        gc.FragmentedBytes, gc.TotalCommittedBytes, gc.PinnedObjectsCount,
                        gc.GenerationInfo.Length > 3 ? gc.GenerationInfo[3].SizeAfterBytes : 0,
                        GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalPauseDuration().TotalMilliseconds,
                        process.HandleCount, process.Threads.Count, privateWorkingSet.HasValue ? (long?)memory.SharedCommit : null,
                        GC.GetTotalAllocatedBytes()));
                }
                while (await timer.WaitForNextTickAsync(stop.Token));
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        });

        async Task NavigateAsync(NavItem item, string name)
        {
            trace.Mark(name + ".navigation");
            var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnRendering(object? sender, EventArgs args)
            {
                if (vm.CurrentViewModel == item.ViewModel && frame.TrySetResult()) trace.Mark(name + ".render");
            }
            CompositionTarget.Rendering += OnRendering;
            try
            {
                item.IsSelected = true;
                await frame.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally { CompositionTarget.Rendering -= OnRendering; }
        }

        try
        {
            await NavigateAsync(tweaks, "first");
            await Task.Delay(750);
            await NavigateAsync(history, "away");
            await Task.Delay(180);
            await NavigateAsync(tweaks, "returnDuringLoad");
            await Task.Delay(3300);
            await NavigateAsync(dashboard, "dashboard");
            await Task.Delay(150);
            await NavigateAsync(tweaks, "returnWarm");
            await Task.Delay(3300);
            trace.Mark("manual.request");
            if (!model.RefreshCommand.CanExecute(null)) throw new InvalidOperationException("Manual refresh remained unavailable.");
            model.RefreshCommand.Execute(null);
            await Task.Delay(3300);
            for (var i = 1; i <= 6; i++)
            {
                await NavigateAsync(i % 2 == 0 ? dashboard : history, $"cycle{i}.away");
                await Task.Delay(80);
                await NavigateAsync(tweaks, $"cycle{i}.return");
                await Task.Delay(100);
            }
            await Task.Delay(3300);
            await NavigateAsync(history, "finalAway");
            await Task.Delay(2500);
        }
        finally
        {
            if (detailed)
            {
                ComponentDispatcher.ThreadFilterMessage -= OnMessage;
                window.Dispatcher.Hooks.OperationStarted -= OnStarted;
                window.Dispatcher.Hooks.OperationCompleted -= OnCompleted;
                model.PropertyChanged -= OnChanged;
                apps.PropertyChanged -= OnChanged;
                model.ApplyCommand.CanExecuteChanged -= OnCanExecuteChanged;
            }
            await stop.CancelAsync();
            await Task.WhenAll(inputSampler, processSampler);
            File.WriteAllText(Path.Combine(outDir, "tweaks-profile.json"), JsonSerializer.Serialize(new
            {
                Version = FileVersionInfo.GetVersionInfo(typeof(MainWindow).Assembly.Location).ProductVersion,
                Processors = Environment.ProcessorCount,
                Framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
                Size = new[] { window.ActualWidth, window.ActualHeight },
                Dpi = VisualTreeHelper.GetDpi(window).DpiScaleX,
                trace.Events,
                Dispatcher = pulse,
                Process = counters,
                Callbacks = callbacks,
                Publications = publications,
                ApplyCanExecuteNotifications = commandNotifications,
                NativeMessages = messages,
                Runtime = runtimeEvents?.Events.ToArray(),
            }));
        }
    }

    private static async Task CaptureRc21TweaksAsync(MainWindow window, MainViewModel vm, string outDir, string tag, double scale)
    {
        var platform = App.Services!.GetRequiredService<ProfileBackgroundApps>();
        var model = vm.Tweaks;
        vm.NavItems.Single(item => item.ViewModel == model).IsSelected = true;
        try
        {
            await platform.PackagesStarted.Task.WaitAsync(TimeSpan.FromSeconds(6));
            await Settle(250);
            var page = Descendants<TweaksPage>(window).Single();
            var scroll = (ScrollViewer)page.FindName("TweaksScroll");
            var card = (FrameworkElement)page.FindName("BackgroundAppsCard");
            var loading = (FrameworkElement)page.FindName("BackgroundAppsLoading");
            var power = (ItemsControl)page.FindName("PowerRows");
            var folder = (ItemsControl)page.FindName("FolderRows");
            if (!loading.IsVisible || !power.IsEnabled || !power.HasItems || !folder.IsEnabled || !folder.HasItems)
                throw new InvalidOperationException("The capture did not reach independent settings and a pending app inventory.");

            Shot(window, Path.Combine(outDir, $"{tag}-pagina.png"), scale);
            async Task ScrollToAppsAsync()
            {
                window.UpdateLayout();
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + card.TranslatePoint(new Point(), scroll).Y - 12);
                await Settle(100);
            }

            await ScrollToAppsAsync();
            var top = loading.TranslatePoint(new Point(), scroll).Y;
            if (top < 0 || top + loading.ActualHeight > scroll.ViewportHeight)
                throw new InvalidOperationException("The loading indicator is outside the visible viewport.");
            Shot(window, Path.Combine(outDir, $"{tag}-carregando.png"), scale);

            platform.FinishCapture.TrySetResult();
            await model.OpenAsync().WaitAsync(TimeSpan.FromSeconds(6));
            await ScrollToAppsAsync();
            if (loading.IsVisible || model.BackgroundApps!.Visible.Count != 3)
                throw new InvalidOperationException("The capture did not reach the completed app inventory.");
            Shot(window, Path.Combine(outDir, $"{tag}-concluido.png"), scale);
        }
        finally { platform.FinishCapture.TrySetResult(); }
    }

    private static async Task<int> MeasureRc21TweaksHostAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var tweak = new WindowsTweakPlatform();
        var apps = new WindowsBackgroundAppsPlatform();
        var tools = new WindowsTools();
        var inventory = new RegistryProgramScanner(new WindowsUninstallRegistryView(), includeWindowsInstaller: true);
        var restore = new RestorePointService(new WindowsRestorePointReader());
        List<NativeQuerySample> samples = [];
        for (var round = 1; round <= 3; round++)
        {
            async Task Measure(string query, Func<Task<string>> read)
            {
                var started = Stopwatch.GetTimestamp();
                string outcome;
                try { outcome = await read().ConfigureAwait(false); }
                catch (Exception error) when (error is not OutOfMemoryException) { outcome = error.GetType().Name; }
                samples.Add(new(round, query, Stopwatch.GetElapsedTime(started).TotalMilliseconds, outcome));
            }

            await Measure("power", () =>
            {
                var plan = tweak.Read(new(TweakSetting.ActivePlan));
                if (plan.Current?.Plan is not { } active) return Task.FromResult("Unavailable");
                _ = tweak.Read(new(TweakSetting.MonitorAc, active));
                _ = tweak.Read(new(TweakSetting.SleepAc, active));
                if (tweak.HasBattery())
                {
                    _ = tweak.Read(new(TweakSetting.MonitorDc, active));
                    _ = tweak.Read(new(TweakSetting.SleepDc, active));
                }
                return Task.FromResult("Read");
            });
            await Measure("folders", () =>
            {
                _ = tweak.Read(new(TweakSetting.FileExtensions));
                _ = tweak.Read(new(TweakSetting.HiddenFiles));
                return Task.FromResult("Read");
            });
            await Measure("visual-tool", () => Task.FromResult(tools.IsAvailable(WindowsTool.Performance) ? "Available" : "Unavailable"));
            await Measure("restore-wmi", async () => (await restore.ReadAsync()).State.ToString());
            await Measure("app-policy", () => { _ = apps.ReadPolicy(); return Task.FromResult("Read"); });
            await Measure("appx", async () => (await apps.ReadPackagedAppsAsync(CancellationToken.None)) is null ? "Unavailable" : "Read");
            await Measure("processes", () => { _ = apps.ReadRunningState(); return Task.FromResult("Read"); });
            await Measure("programs-registry-msi", async () => { _ = await inventory.GetInstalledProgramsAsync(); return "Read"; });
        }
        File.WriteAllText(Path.Combine(outDir, "native-readonly.json"), JsonSerializer.Serialize(samples));
        return 0;
    }

    private sealed record NativeQuerySample(int Round, string Query, double Milliseconds, string Outcome);

    private sealed record DispatcherSample(double Posted, double Completed, bool Busy, bool AppsBusy, bool Power, bool Folder,
        bool Performance, bool Restore, int AppRows);
    private sealed record ProcessSample(double At, double CpuMilliseconds, long WorkingSet, long? PrivateWorkingSet,
        long PrivateBytes, long ManagedBytes, long HeapAfterLastGc, long FragmentedBytes, long GcCommittedBytes,
        long PinnedObjects, long LohAfterLastGc, int Gc0, int Gc1, int Gc2, double GcPauseMs, int Handles, int Threads,
        long? SharedCommit, long TotalAllocatedBytes);

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedMemoryCounters
    {
        public uint Size, Faults;
        public nuint PeakWorkingSet, WorkingSet, QuotaPeakPaged, QuotaPaged, QuotaPeakNonPaged, QuotaNonPaged,
            Pagefile, PeakPagefile, PrivateBytes, PrivateWorkingSet, SharedCommit;
    }

    [DllImport("psapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessMemoryInfo(nint process, ref ExtendedMemoryCounters counters, uint size);

    private sealed class TweaksRuntimeEvents(Stopwatch clock) : EventListener
    {
        public ConcurrentQueue<object> Events { get; } = new();

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime")
                EnableEvents(source, EventLevel.Informational, (EventKeywords)0x4001);
        }

        protected override void OnEventWritten(EventWrittenEventArgs data)
        {
            if (data.EventName is { } name && (name.StartsWith("GCSuspendEE", StringComparison.Ordinal) ||
                name.StartsWith("GCRestartEE", StringComparison.Ordinal) || name.StartsWith("Contention", StringComparison.Ordinal)))
                Events?.Enqueue(new { At = clock.Elapsed.TotalMilliseconds, Name = name, data.OSThreadId });
        }
    }

    private sealed class TweaksProfileTrace(Dispatcher dispatcher)
    {
        public Stopwatch Start { get; } = new();
        public ConcurrentQueue<TraceEvent> Events { get; } = new();
        public void Mark(string name)
        {
            if (Start.IsRunning) Events.Enqueue(new(name, Start.Elapsed.TotalMilliseconds, dispatcher.CheckAccess()));
        }
        public T Measure<T>(string name, Func<T> read, int delay = 0)
        {
            Mark(name + ".start");
            try
            {
                if (delay > 0) Thread.Sleep(delay);
                return read();
            }
            finally { Mark(name + ".end"); }
        }
    }

    private sealed record TraceEvent(string Event, double At, bool OnDispatcher);

    private sealed class ProfileTweakPlatform(TweaksProfileTrace trace) : ITweakPlatform
    {
        private static readonly Guid Plan = Guid.Parse("af0f945a-eda2-434b-bf64-b12962295ddb");
        private static readonly Guid SecondPlan = Guid.Parse("2af01b48-c580-475b-9db5-52759dd05ce5");
        public Guid ReadActivePlan() => Plan;
        public bool HasBattery() => false;

        public TweakReading Read(TweakAddress address) => trace.Measure($"setting.{address.Setting}", () =>
        {
            TweakChoice[] choices = address.Setting == TweakSetting.ActivePlan
                ? [new(TweakValue.ForPlan(Plan), Demo("Balanced", "Equilibrado")), new(TweakValue.ForPlan(SecondPlan), Demo("High performance", "Alto desempenho"))]
                : address.IsTimeout ? [new(new(600), "10 min"), new(new(1200), "20 min")] : [.. TweakService.ToggleChoices];
            return new TweakReading(address, TweakService.Label(address.Setting), choices[0].Value, choices);
        }, address.Setting switch { TweakSetting.ActivePlan => 180, TweakSetting.FileExtensions => 35, _ => 0 });

        public void Write(TweakAddress address, TweakValue before, TweakValue value) => throw new NotSupportedException();
    }

    private sealed class ProfileWindowsTools(TweaksProfileTrace trace) : IWindowsTools
    {
        public bool IsAvailable(WindowsTool tool) => trace.Measure($"tool.{tool}", () => true, tool == WindowsTool.Performance ? 20 : 0);
        public WindowsActionResult Open(WindowsTool tool, string? driveRoot = null) => throw new NotSupportedException();
    }

    private sealed class ProfileRestoreReader(TweaksProfileTrace trace) : IRestorePointReader
    {
        public bool DisabledByPolicy() => false;
        public IReadOnlyList<RawRestorePoint> Read(CancellationToken token = default) => trace.Measure<IReadOnlyList<RawRestorePoint>>("restore.wmi",
            () => [new("20261123153000.000000-180", "WinCore Manager")], 260);
    }

    private sealed class ProfileBackgroundApps(TweaksProfileTrace trace) : IBackgroundAppsPlatform
    {
        private const string Publisher = "CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US";
        public bool SupportsDirectPreference => !Args.ContainsKey("rc22-etapa15-capture");

        public TaskCompletionSource PackagesStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FinishCapture { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IReadOnlyList<PackagedBackgroundApp>?> ReadPackagedAppsAsync(CancellationToken token)
        {
            trace.Mark("apps.appx.start");
            PackagesStarted.TrySetResult();
            try
            {
                if (Args.ContainsKey("rc21-tweaks-capture")) await FinishCapture.Task.WaitAsync(token).ConfigureAwait(false);
                else await Task.Delay(1200, token).ConfigureAwait(false);
                return
                [
                    new("Microsoft.Windows.Photos_8wekyb3d8bbwe", "Microsoft.Windows.Photos_1.0.0.0_x64__8wekyb3d8bbwe", Publisher, null, ""),
                    new("Microsoft.WindowsCalculator_8wekyb3d8bbwe", "Microsoft.WindowsCalculator_1.0.0.0_x64__8wekyb3d8bbwe", Publisher, null, ""),
                    new("Microsoft.WindowsCamera_8wekyb3d8bbwe", "Microsoft.WindowsCamera_1.0.0.0_x64__8wekyb3d8bbwe", Publisher, null, ""),
                ];
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                trace.Mark("apps.appx.cancel");
                throw;
            }
            finally { trace.Mark("apps.appx.end"); }
        }

        public BackgroundRunningState ReadRunningState() => trace.Measure("apps.processes", () => BackgroundRunningState.Empty, 90);
        public BackgroundAppsPolicy ReadPolicy(CancellationToken token = default) => trace.Measure("apps.policy", () => BackgroundAppsPolicy.Default, 350);
        public BackgroundAppPermission? ReadPermission(string family) => BackgroundAppPermission.ManagedByWindows;
        public bool WritePermission(string family, BackgroundAppPermission permission) => throw new NotSupportedException();
    }

    private sealed class ProfilePrograms(TweaksProfileTrace trace) : IProgramInventoryService
    {
        public async Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default)
        {
            trace.Mark("installed.start");
            try { await Task.Delay(180, cancellationToken).ConfigureAwait(false); return []; }
            finally { trace.Mark("installed.end"); }
        }
    }
}
