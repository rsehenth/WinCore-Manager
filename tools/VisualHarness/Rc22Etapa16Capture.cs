using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static readonly JsonSerializerOptions Etapa16Json = new() { WriteIndented = true };

    private static void ConfigureEtapa16(IServiceCollection services)
    {
        services.AddSingleton<ISettingsService>(_ =>
        {
            var root = Path.GetFullPath(Args["out"]);
            var settings = new SettingsService(Path.Combine(root, "isolated-settings"), Path.Combine(root, "isolated-local"));
            settings.Settings.CheckUpdatesOnStartup = false;
            return settings;
        });
        services.AddSingleton<Etapa16Fixture>();
        services.AddSingleton(sp =>
        {
            var fixture = sp.GetRequiredService<Etapa16Fixture>();
            var directory = Path.GetFullPath(Args["out"]);
            var policy = new PrivacyService(fixture, new FunctionalStateStore(Path.Combine(directory, "fixture-user")),
                new FunctionalStateStore(Path.Combine(directory, "fixture-device")));
            if (Args.ContainsKey("rc22-etapa16-capture") &&
                policy.ChangeAsync("cloud-search", false, (_, _) => true, default).GetAwaiter().GetResult() != PrivacyChangeStatus.Applied)
                throw new InvalidOperationException("Could not seed isolated fixture receipt.");
            var model = new PrivacyViewModel(policy, async token =>
            {
                await Task.Delay(Etapa16Fixture.Delay, token);
                return [new("defender", ProtectionState.Enabled, "Fixture")];
            });
            return Args.ContainsKey("legacy-shape") ? model : model.WithControls(new PrivacyControlsService(fixture, new OptimizationService(fixture)));
        });
    }

    private static async Task<int> ReadEtapa16HostAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        var platform = new WindowsOptimizationPlatform();
        var service = new PrivacyControlsService(new WindowsPrivacyControls(platform), new OptimizationService(platform));
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var timer = Stopwatch.StartNew();
        var snapshot = await service.ReadAsync(limit.Token);
        var readMs = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        var recall = await service.ReadDetailAsync(PrivacyControls.Catalog.Single(row => row.Id == "recall"), limit.Token);
        var recallMs = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        var delivery = await service.ReadDetailAsync(PrivacyControls.Catalog.Single(row => row.Id == "delivery-optimization"), limit.Token);
        var deliveryMs = timer.Elapsed.TotalMilliseconds;
        var clipboardError = snapshot.Environment.DesktopMatches
            ? (await WindowsPrivacySignals.ReadClipboardAsync(limit.Token)).Error : null;
        await File.WriteAllTextAsync(Path.Combine(directory, "host-readonly.json"), JsonSerializer.Serialize(new
        {
            snapshot.Environment.Build, snapshot.Environment.Revision, snapshot.Environment.AdministrativePoliciesSupported,
            snapshot.Environment.DesktopMatches, ReadMs = readMs, RecallMs = recallMs, DeliveryMs = deliveryMs,
            ClipboardApi = clipboardError is { } code ? $"0x{code:X8}" : "OK",
            Controls = snapshot.Readings.Where(row => row.Control != recall.Control && row.Control != delivery.Control).Append(recall).Append(delivery)
                .Select(row => new { row.Control.Id, State = row.State.ToString(), row.CanOpen }),
        }, Etapa16Json));
        return 0;
    }

    private static async Task CaptureEtapa16Async(MainWindow window, MainViewModel main, string directory, string tag, double scale)
    {
        using var bindingLog = new TextWriterTraceListener(Path.Combine(directory, "bindings.log"));
        var source = PresentationTraceSources.DataBindingSource;
        source.Switch.Level = SourceLevels.Warning;
        source.Listeners.Add(bindingLog);
        var model = main.Privacy!;
        var presentation = model.Presentation;
        var fixture = App.Services!.GetRequiredService<Etapa16Fixture>();
        try
        {
            main.OnNavigateRequested(model);
            await model.RefreshCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(12));
            var page = Descendants<PrivacyView>(window).Single();

            async Task<Border> Capture(string id, int tab, int category, string suffix)
            {
                presentation.SelectedTab = tab;
                if (tab == 1) presentation.PersonalCategory = category;
                else presentation.DeviceCategory = category;
                await Settle(65);
                var row = Descendants<Border>(page).First(element => element.IsVisible &&
                    element.DataContext is PrivacyControlRow control && control.Control.Id == id &&
                    element.Child is StackPanel);
                var scroll = Descendants<ScrollViewer>(page).First(element => element.IsVisible && element.ExtentHeight > 100);
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + row.TranslatePoint(new Point(), scroll).Y - 5);
                await Settle(80);
                var offset = row.TranslatePoint(new Point(), scroll).Y;
                if (offset >= scroll.ViewportHeight - 15 || offset + row.ActualHeight < 15)
                    throw new InvalidOperationException("Privacy control outside viewport: " + suffix);
                Shot(window, Path.Combine(directory, tag + "-" + suffix + ".png"), scale);
                return row;
            }

            await Capture("optional-diagnostics", 1, 0, "unknown");
            await Capture("advertising-id", 1, 1, "enabled-id-reset");
            var capturedConfirmation = false;
            var confirmationTimer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(50) };
            confirmationTimer.Tick += (_, _) =>
            {
                if (Application.Current.Windows.OfType<LocalizedDialog>().SingleOrDefault(dialog => dialog.IsVisible) is not { } dialog) return;
                try
                {
                    Shot(dialog, Path.Combine(directory, tag + "-id-confirmation.png"), scale);
                    capturedConfirmation = true;
                }
                finally { dialog.DialogResult = false; }
            };
            confirmationTimer.Start();
            try
            {
                await presentation.ApplyPolicyCommand.ExecuteAsync(presentation.PersonalControls.Single(row => row.Control.Id == "advertising-id").Policy);
            }
            finally { confirmationTimer.Stop(); }
            if (!capturedConfirmation || fixture.Writes != 1) throw new InvalidOperationException("The advertising ID confirmation did not cancel safely.");
            await Capture("tailored-experiences", 1, 1, "disabled");
            await Capture("location", 2, 0, "managed");
            await Capture("camera", 2, 0, "camera");
            await Capture("notifications", 2, 0, "notification-access");
            await Capture("clipboard-history", 2, 1, "clipboard-history");

            await Capture("recall", 2, 2, "recall-warning");
            await presentation.RefreshDetailCommand.ExecuteAsync(presentation.DeviceControls.Single());
            await Capture("recall", 2, 2, "recall-partial");
            fixture.RecallComponent = 3;
            await presentation.RefreshDetailCommand.ExecuteAsync(presentation.DeviceControls.Single());
            await Capture("recall", 2, 2, "unavailable");

            await Capture("delivery-optimization", 2, 3, "delivery-pending");
            await presentation.RefreshDetailCommand.ExecuteAsync(presentation.DeviceControls.Single());
            await Capture("delivery-optimization", 2, 3, "not-configured");

            var cloud = await Capture("cloud-search", 1, 2, "cloud-policy");
            var expander = Descendants<Expander>(cloud).Single();
            expander.IsExpanded = true;
            await Settle(65);
            var recovery = Descendants<Button>(expander).Single(button => button.IsVisible &&
                Equals(button.Content, LocalizationService.Current["Privacy16.RestorePolicy"]));
            recovery.BringIntoView();
            await Settle(80);
            if (!recovery.IsEnabled) throw new InvalidOperationException("Recovery is disabled.");
            Shot(window, Path.Combine(directory, tag + "-restore-available.png"), scale);

            fixture.Build = 22631;
            await model.RefreshCommand.ExecuteAsync(null);
            await Capture("recall", 2, 2, "unsupported");
            if (fixture.Writes != 1 || fixture.NativeOpens != 0)
                throw new InvalidOperationException("Capture performed an unexpected action.");
        }
        finally
        {
            source.Listeners.Remove(bindingLog);
            bindingLog.Flush();
        }
    }

    private static async Task ProfileEtapa16Async(MainWindow window, MainViewModel main, string directory)
    {
        var fixture = App.Services!.GetRequiredService<Etapa16Fixture>();
        Etapa16Fixture.Delay = 140;
        var model = main.Privacy!;
        main.WindowsSettings.Section = WindowsSettingsSection.Privacy;
        var route = main.NavItems.Single(item => item.ViewModel == main.WindowsSettings);
        var away = main.AboutNavItem;
        away.IsSelected = true;
        await Settle(1800);
        using var process = Process.GetCurrentProcess();
        recordResources(out var initial);
        var dispatcher = new List<double>();
        var next = Stopwatch.GetTimestamp();
        var pulse = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(15) };
        pulse.Tick += (_, _) =>
        {
            var now = Stopwatch.GetTimestamp();
            dispatcher.Add(Stopwatch.GetElapsedTime(next, now).TotalMilliseconds);
            next = now;
        };
        pulse.Start();
        var timer = Stopwatch.StartNew();
        route.IsSelected = true;
        model.Presentation.SelectedTab = 1;
        window.UpdateLayout();
        var enterMs = timer.Elapsed.TotalMilliseconds;
        await WaitForControls();
        var controlsMs = timer.Elapsed.TotalMilliseconds;
        await model.RefreshCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(10));

        away.IsSelected = true;
        route.IsSelected = true;
        var pending = model.RefreshCommand.ExecutionTask!;
        await Task.Delay(35);
        away.IsSelected = true;
        timer.Restart();
        route.IsSelected = true;
        var reusedFlight = ReferenceEquals(pending, model.RefreshCommand.ExecutionTask);
        await pending.WaitAsync(TimeSpan.FromSeconds(10));
        var returnMs = timer.Elapsed.TotalMilliseconds;
        for (var i = 0; i < 4; i++)
        {
            away.IsSelected = true;
            await Settle(35);
            route.IsSelected = true;
            await model.RefreshCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(10));
        }
        pulse.Stop();
        away.IsSelected = true;
        await Settle(600);
        recordResources(out var beforeIdle);
        var calls = (fixture.Reads, fixture.Writes, fixture.NativeOpens);
        await Task.Delay(1600);
        recordResources(out var afterIdle);
        if (calls != (fixture.Reads, fixture.Writes, fixture.NativeOpens) || model.RefreshCommand.IsRunning ||
            model.Presentation.RefreshDetailCommand.IsRunning)
            throw new InvalidOperationException("Privacy activity continued after navigation.");
        var ordered = dispatcher.Order().ToArray();
        await File.WriteAllTextAsync(Path.Combine(directory, "profile.json"), JsonSerializer.Serialize(new
        {
            LegacyShape = Args.ContainsKey("legacy-shape"), EnterMs = enterMs, FirstControlsMs = controlsMs,
            ReturnDuringReadMs = returnMs, ReusedFlight = reusedFlight,
            DispatcherP95Ms = ordered[(int)((ordered.Length - 1) * .95)], DispatcherMaxMs = ordered[^1],
            SnapshotReads = fixture.Reads, PolicyWrites = fixture.Writes, NativeLaunches = fixture.NativeOpens,
            Initial = initial, BeforeIdle = beforeIdle, AfterIdle = afterIdle,
        }, Etapa16Json));

        async Task WaitForControls()
        {
            var deadline = Stopwatch.StartNew();
            while (model.HasExpandedControls ? model.ControlReadings.Count == 0 : model.Options.Count == 0)
            {
                if (deadline.Elapsed.TotalSeconds > 10) throw new TimeoutException("First privacy controls.");
                await Task.Delay(10);
            }
        }
        void recordResources(out object data)
        {
            process.Refresh();
            data = new
            {
                CpuMs = process.TotalProcessorTime.TotalMilliseconds, AllocatedBytes = GC.GetTotalAllocatedBytes(true),
                ManagedBytes = GC.GetTotalMemory(false), WorkingSetBytes = process.WorkingSet64,
                PrivateBytes = process.PrivateMemorySize64, Handles = process.HandleCount, Threads = process.Threads.Count,
            };
        }
    }

    private sealed class Etapa16Fixture : IPrivacyPlatform, IPrivacyControlsPlatform, IOptimizationPlatform
    {
        private readonly Dictionary<string, int> _policies = [];
        internal static int Delay;
        internal int Build = 26100;
        internal int RecallComponent = 1;
        internal int Writes, Reads, NativeOpens;
        public bool CanWrite(PrivacyOption option) => option.Id is "cloud-search" or "advertising-id";
        public ManagementAuthority ReadAuthority() => ManagementAuthority.Local;
        public string UserSid() => "S-1-5-21-16";
        public int? Read(PrivacyOption option) => _policies.TryGetValue(option.Id, out var value) ? value : null;
        public bool CompareExchange(PrivacyOption option, int? expected, int? desired)
        {
            if (Read(option) != expected) return false;
            Writes++;
            if (desired is { } value) _policies[option.Id] = value;
            else _policies.Remove(option.Id);
            return true;
        }
        public OptimizationEnvironment Environment() => new(Build, true, true, true, 5000, true);
        public bool Open(string uri) { NativeOpens++; return false; }
        public async Task<IReadOnlyList<PrivacyControlReading>> ReadAsync(OptimizationEnvironment environment, CancellationToken token)
        {
            Interlocked.Increment(ref Reads);
            await Task.Delay(Delay, token);
            return PrivacyControls.Catalog.Select(control => PrivacyControls.Compatible(control, environment)
                ? new PrivacyControlReading(control, control.Id switch
                {
                    "advertising-id" or "clipboard-history" => PrivacySignal.On,
                    "tailored-experiences" or "clipboard-sync" => PrivacySignal.Off,
                    "location" or "cloud-search" => PrivacySignal.Managed,
                    _ => PrivacySignal.Unknown,
                }, DetailKey: control.Id == "location" ? "AppPolicy" : null)
                : new(control, PrivacySignal.Unsupported, CanOpen: false)).ToArray();
        }
        public PrivacyControlReading ReadRecall(PrivacyControl control, OptimizationEnvironment environment, CancellationToken token) =>
            WindowsPrivacyControls.DescribeRecall(control, RecallComponent, false, null, null);
        public OptimizationObservation Read(OptimizationDefinition definition, OptimizationEnvironment environment) => OptimizationObservation.Unknown;
        public Task<OptimizationObservation> ReadDeliveryAsync(CancellationToken token) =>
            Task.FromResult(WindowsOptimizationPlatform.DescribeDelivery("Lan", "DefaultProvider"));
    }
}
