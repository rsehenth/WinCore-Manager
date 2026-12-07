#define ETAPA16B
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
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static void ConfigureEtapa16B(IServiceCollection services)
    {
        ConfigureEtapa15Capture(services);
        if (Args.ContainsKey("retention")) services.AddSingleton<ISensorScheduler, WidgetCaptureSensors>();
        services.AddSingleton<ISettingsService>(_ =>
        {
            var root = Path.GetFullPath(Args["out"]);
            var settings = new SettingsService(Path.Combine(root, "isolated-settings"), Path.Combine(root, "isolated-local"));
            settings.Settings.CheckUpdatesOnStartup = false;
#if ETAPA16B
            settings.Settings.TweaksMode = Args.GetValueOrDefault("mode", "Basic");
#endif
            return settings;
        });
        services.AddSingleton<Etapa16Fixture>();
        services.AddSingleton(sp =>
        {
            var fixture = sp.GetRequiredService<Etapa16Fixture>();
            var root = Path.GetFullPath(Args["out"]);
            var policy = new PrivacyService(fixture, new(Path.Combine(root, "fixture-user")), new(Path.Combine(root, "fixture-device")));
            if (Args.ContainsKey("rc22-etapa16b-capture"))
            {
                var seeded = policy.ChangeAsync("cloud-search", false, (_, _) => true, default).GetAwaiter().GetResult();
                if (seeded != PrivacyChangeStatus.Applied)
                    throw new InvalidOperationException("Could not seed the isolated privacy receipt: " + seeded);
            }
            var page = new PrivacyViewModel(policy, async token =>
            {
                await Task.Delay(Etapa16Fixture.Delay / 4, token);
                return [new("defender", Args.ContainsKey("rc22-etapa16b-capture") ? ProtectionState.Unknown : ProtectionState.Enabled, "Fixture")];
            }).WithControls(new(fixture, new(fixture)));
#if ETAPA16B
            page.ConfigureSession();
#endif
            return page;
        });
    }

#if ETAPA16B
    private static async Task CaptureEtapa16BAsync(MainWindow window, MainViewModel main, string output, double scale)
    {
        using var bindingLog = new TextWriterTraceListener(Path.Combine(output, "bindings.log"));
        var bindingSource = PresentationTraceSources.DataBindingSource;
        bindingSource.Switch.Level = SourceLevels.Warning;
        bindingSource.Listeners.Add(bindingLog);
        Etapa16Fixture.Delay = 1250;
        var tweaks = main.Tweaks;
        var privacy = main.Privacy!;
        var tweakNav = main.NavItems.Single(item => item.ViewModel == tweaks);
        var privacyNav = main.NavItems.Single(item => item.ViewModel == privacy);
        try
        {
            var power = App.Services!.GetRequiredService<Etapa15PowerFixture>();
            power.Current = Etapa15PowerFixture.Full;
            var hibernation = App.Services!.GetRequiredService<HibernationService>();
            var observed = await hibernation.ReadAsync(default);
            if (!(await hibernation.ChangeAsync(observed, restore: false, confirmed: true)).Success)
                throw new InvalidOperationException("Could not seed isolated hibernation receipt.");

            tweakNav.IsSelected = true;
            var tweaksInitial = tweaks.OpenAsync();
            await Capture("tweaks-loader", 160);
            await tweaksInitial.WaitAsync(TimeSpan.FromSeconds(8));
            await Capture("tweaks-basic-recovery");
            if (!tweaks.ShowHibernationRecovery) throw new InvalidOperationException("The Basic page lost the hibernation receipt.");
            tweaks.Page.ModeIndex = 1;
            tweaks.OptimizationExpanded = true;
            await tweaks.AdvancedRead;
            await Capture("tweaks-advanced");
            foreach (var category in Descendants<Expander>(window).Where(item => item.Name == "GroupExpander")) category.IsExpanded = true;
            await Capture("tweaks-advanced-expanded", 160);
            foreach (var category in Descendants<Expander>(window).Where(item => item.Name == "GroupExpander")) category.IsExpanded = false;
            var refreshing = tweaks.RefreshCommand.ExecuteAsync(null);
            await Capture("tweaks-refresh", 425);
            await refreshing.WaitAsync(TimeSpan.FromSeconds(8));
            tweaks.Page.ModeIndex = 0;

            privacyNav.IsSelected = true;
            var privacyInitial = privacy.RefreshCommand.ExecutionTask!;
            await Capture("privacy-loader-start", 100);
            await Capture("privacy-loader-later", 550);
            await privacyInitial.WaitAsync(TimeSpan.FromSeconds(8));
            privacy.Presentation.SelectedTab = 1;
            await Capture("privacy-catalog");
            privacy.Presentation.PersonalCategory = 1;
            await Settle(80);
            var notificationsCard = Descendants<Border>(window).Single(border =>
                border.Name == "ExpandedPrivacyControlCard" && border.DataContext is PrivacyControlRow { IsWindowsNotifications: true });
            var notifications = Descendants<Button>(notificationsCard).Single(button =>
                Equals(button.Content, LocalizationService.Current["Privacy16.Native.Notifications"]));
            if (!notifications.IsEnabled)
                throw new InvalidOperationException("The notification shortcut is disabled in the fixture.");
            if (Descendants<FrameworkElement>(notificationsCard).Any(element => element.IsVisible &&
                element.Name is "PrivacyControlState" or "PrivacyControlCapabilities"))
                throw new InvalidOperationException("Legacy Windows tips badges are visible on the notification shortcut.");
            if (!Descendants<Expander>(notificationsCard).Any(expander =>
                Equals(expander.Header, LocalizationService.Current["Privacy16.Name.windows-tips"])))
                throw new InvalidOperationException("The legacy Windows tips policy is not accessible.");
            notificationsCard.BringIntoView();
            await Capture("privacy-windows-notifications");
            privacy.Presentation.SelectedTab = 2;
            privacy.Presentation.DeviceCategory = 2;
            await Capture("privacy-device");
            privacy.Presentation.SelectedTab = 1;
            var privacyRefresh = privacy.RefreshCommand.ExecuteAsync(null);
            await Capture("privacy-refresh", 300);
            await privacyRefresh.WaitAsync(TimeSpan.FromSeconds(8));

            privacy.Presentation.SelectedTab = 4;
            await Capture("privacy-history");


            tweakNav.IsSelected = true;
            if (tweaks.Page.Load.Running) throw new InvalidOperationException("Warm Tweaks started a full refresh.");
            await Capture("tweaks-warm");
            privacyNav.IsSelected = true;
            if (privacy.Page.Load.Running) throw new InvalidOperationException("Warm Privacy started a full refresh.");
            await Capture("privacy-warm");
        }
        finally
        {
            bindingSource.Listeners.Remove(bindingLog);
            bindingLog.Flush();
        }

        async Task Capture(string name, int settle = 90)
        {
            await Settle(settle);
            var toolbar = Descendants<RadioButton>(window).SingleOrDefault(element =>
                System.Windows.Automation.AutomationProperties.GetAutomationId(element) == "SettingsPageAdvanced" && element.IsVisible);
            if (ReferenceEquals(main.CurrentViewModel, tweaks) != (toolbar is not null))
                throw new InvalidOperationException("Unexpected mode selector state in " + name);
            Shot(window, Path.Combine(output, name + ".png"), scale);
        }
    }
#else
    private static Task CaptureEtapa16BAsync(MainWindow window, MainViewModel main, string output, double scale) =>
        throw new InvalidOperationException("Capture requires Etapa 16B.");
#endif

    private static async Task ProfileEtapa16BAsync(MainWindow window, MainViewModel main, string output)
    {
        const string folderObservation = "setting.FileExtensions.start";
        const string appObservation = "apps.appx.start";
        var trace = App.Services!.GetRequiredService<TweaksProfileTrace>();
        var privacyFixture = App.Services!.GetRequiredService<Etapa16Fixture>();
        Etapa16Fixture.Delay = 510;
        var tweaks = main.Tweaks;
        var privacy = main.Privacy!;
        var tweakNav = main.NavItems.Single(item => item.ViewModel == tweaks);
        var privacyNav = main.NavItems.Single(item => item.ViewModel == privacy);
        var away = main.AboutNavItem;
        var samples = new Dictionary<string, double>();
        var notifications = 0;
        tweaks.PropertyChanged += (_, _) => notifications++;
        privacy.PropertyChanged += (_, _) => notifications++;
        var delays = new List<double>();
        double[] commonDelays = [];
        var resources = new Dictionary<string, object>();
        var pageProbes = new List<WeakReference<UserControl>>();
        var retentionProbe = Args.ContainsKey("retention");
        var cycleCount = int.Parse(Args.GetValueOrDefault("cycles", "30"));
        var cycleSamples = new List<object>();
        var elements = new Dictionary<string, object>();
        var scenario = Args.GetValueOrDefault("scenario", "toggle");
        var idleMs = Args.ContainsKey("idle-yield") ? -1 : int.Parse(Args.GetValueOrDefault("idle-ms", "0"));
        var gcEvery = int.Parse(Args.GetValueOrDefault("gc-every", "0"));
        var diagSamples = new List<object>();
        using var allocationListener = Args.ContainsKey("alloc-profile") ? new SampledAllocationListener() : null;
        var coldOnly = Args.ContainsKey("cold-only");
        using var process = Process.GetCurrentProcess();
        var last = Stopwatch.GetTimestamp();
        var pulse = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) };
        pulse.Tick += (_, _) =>
        {
            var now = Stopwatch.GetTimestamp();
            delays.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
            last = now;
        };
        away.IsSelected = true;
        await Settle(600);
        Snapshot("start");
        last = Stopwatch.GetTimestamp();
        trace.Start.Start();
        pulse.Start();
        try
        {
            var timer = Stopwatch.StartNew();
            Navigate(tweakNav);
            samples["TweaksEnter"] = timer.Elapsed.TotalMilliseconds;
#if ETAPA16B
            samples["TweaksLoader"] = tweaks.Page.Load.Running ? timer.Elapsed.TotalMilliseconds : -1;
#endif
            var tweakFirst = tweaks.OpenAsync();
            await Until(() => tweaks.Power.Count != 0 && tweaks.FolderOptions.Count != 0);
            samples["TweaksControls"] = timer.Elapsed.TotalMilliseconds;
            if (coldOnly)
            {
                await AwaitTweaks();
                window.UpdateLayout();
                samples["TweaksColdReady"] = timer.Elapsed.TotalMilliseconds;
            }
            else
            {
                await Until(() => trace.Events.Any(item => item.Event == appObservation));
                Navigate(away);
                await Settle(90);
                timer.Restart();
                Navigate(tweakNav);
                await AwaitTweaks();
                samples["TweaksReturnDuring"] = timer.Elapsed.TotalMilliseconds;
                await tweakFirst;

                Navigate(away);
                timer.Restart();
                Navigate(tweakNav);
                await AwaitTweaks();
                samples["TweaksReturnWarm"] = timer.Elapsed.TotalMilliseconds;
                timer.Restart();
                await tweaks.RefreshCommand.ExecuteAsync(null);
                samples["TweaksRefresh"] = timer.Elapsed.TotalMilliseconds;
            }

            Navigate(away);
            timer.Restart();
            Navigate(privacyNav);
            privacy.Presentation.SelectedTab = 1;
            samples["PrivacyEnter"] = timer.Elapsed.TotalMilliseconds;
#if ETAPA16B
            samples["PrivacyLoader"] = privacy.Page.Load.Running ? timer.Elapsed.TotalMilliseconds : -1;
#endif
            var privacyFirst = privacy.RefreshCommand.ExecutionTask!;
            await Until(() => privacy.Options.Count != 0);
            samples["PrivacyPolicies"] = timer.Elapsed.TotalMilliseconds;
            if (coldOnly)
            {
                await privacyFirst;
                window.UpdateLayout();
                samples["PrivacyColdReady"] = timer.Elapsed.TotalMilliseconds;
            }
            else
            {
                Navigate(away);
                await Settle(90);
                timer.Restart();
                Navigate(privacyNav);
                if (!ReferenceEquals(privacyFirst, privacy.RefreshCommand.ExecutionTask))
                    throw new InvalidOperationException("Privacy restarted while in flight.");
                await privacyFirst;
                samples["PrivacyReturnDuring"] = timer.Elapsed.TotalMilliseconds;

                Navigate(away);
                timer.Restart();
                Navigate(privacyNav);
                await privacy.RefreshCommand.ExecutionTask!;
                samples["PrivacyReturnWarm"] = timer.Elapsed.TotalMilliseconds;
                timer.Restart();
                await privacy.RefreshCommand.ExecuteAsync(null);
                samples["PrivacyRefresh"] = timer.Elapsed.TotalMilliseconds;
            }
            Snapshot("commonEnd");
            commonDelays = delays.Order().ToArray();
#if ETAPA16B
            if (Args.ContainsKey("elements"))
            {
                // Visual-tree census after the common path; Advanced is measured with the category list collapsed and expanded.
                foreach (var modeIndex in new[] { 0, 1 })
                {
                    Navigate(tweakNav);
                    tweaks.Page.ModeIndex = modeIndex;
                    await AwaitTweaks();
                    foreach (var expanded in modeIndex == 1 ? new[] { false, true } : new[] { false })
                    {
                        tweaks.OptimizationExpanded = expanded;
                        window.UpdateLayout();
                        await Settle(120);
                        elements[$"Tweaks.mode{modeIndex}.expanded{expanded}"] = Census(Descendants<UserControl>(window).First(element => element is TweaksPage));
                    }
                    Navigate(privacyNav);

                    await privacy.RefreshCommand.ExecutionTask!;
                    for (var tab = 0; tab < 5; tab++)
                    {
                        privacy.Presentation.SelectedTab = tab;
                        window.UpdateLayout();
                        await Settle(120);
                        elements[$"Privacy.mode{modeIndex}.tab{tab}"] = Census(Descendants<UserControl>(window).First(element => element is PrivacyView));
                    }
                }
                tweaks.Page.ModeIndex = 0;

                privacy.Presentation.SelectedTab = 1;
            }
#endif
            commonDelays = delays.Order().ToArray();
#if ETAPA16B
            if (!coldOnly)
            {
                timer.Restart();

                window.UpdateLayout();
                samples["PrivacyMode"] = timer.Elapsed.TotalMilliseconds;
                Navigate(tweakNav);
                timer.Restart();
                tweaks.Page.ModeIndex = 1 - tweaks.Page.ModeIndex;
                window.UpdateLayout();
                samples["TweaksMode"] = timer.Elapsed.TotalMilliseconds;
                await tweaks.AdvancedRead;
            }
#endif
            if (retentionProbe)
            {
                if (scenario == "tweaks-only") await AwaitTweaks();
                for (var cycle = 1; cycle <= cycleCount; cycle++)
                {
                    var toggle = !Args.ContainsKey("retention-no-toggle");
                    switch (scenario)
                    {
                        case "tweaks-only":
                            Navigate(away);
                            Navigate(tweakNav);
#if ETAPA16B
                            if (toggle) tweaks.Page.ModeIndex = 1 - tweaks.Page.ModeIndex;
#endif
                            await AwaitTweaks();
                            break;
                        case "privacy-only":
                            Navigate(away);
                            Navigate(privacyNav);
#if ETAPA16B
                            if (toggle) privacy.Page.ModeIndex = 1 - privacy.Page.ModeIndex;
#endif
                            await privacy.RefreshCommand.ExecutionTask!;
                            break;
                        case "away-only":
                            Navigate(away);
                            Navigate(main.NavItems.First(item => item != away && item != tweakNav && item != privacyNav));
                            break;
                        default:
                            Navigate(tweakNav);
#if ETAPA16B
                            if (toggle) tweaks.Page.ModeIndex = 1 - tweaks.Page.ModeIndex;
#endif
                            if (cycle == 1) _ = tweaks.RefreshCommand.ExecuteAsync(null);
                            Navigate(privacyNav);
#if ETAPA16B
                            if (toggle) privacy.Page.ModeIndex = 1 - privacy.Page.ModeIndex;
#endif
                            if (cycle == 1) _ = privacy.RefreshCommand.ExecuteAsync(null);
                            Navigate(away);
                            Navigate(tweakNav);
                            await AwaitTweaks();
                            Navigate(privacyNav);
                            await privacy.RefreshCommand.ExecutionTask!;
                            break;
                    }
                    if (Args.TryGetValue("yield-priority", out var yieldName))
                        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, Enum.Parse<DispatcherPriority>(yieldName));
                    else if (idleMs > 0) await Settle(idleMs);
                    else if (idleMs < 0) await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    if (gcEvery > 0 && cycle % gcEvery == 0)
                    {
                        // Diagnostic-only runs: forced collection isolates what survives a full GC from heap budget growth.
                        GC.Collect(2, GCCollectionMode.Forced, true, true);
                        GC.WaitForPendingFinalizers();
                        GC.Collect(2, GCCollectionMode.Forced, true, true);
                        diagSamples.Add(new { Cycle = cycle, RetainedManagedBytes = GC.GetTotalMemory(false), LivePages = pageProbes.Count(reference => reference.TryGetTarget(out _)),
                            PrivateBytes = Process.GetCurrentProcess().PrivateMemorySize64, CommittedBytes = GC.GetGCMemoryInfo(GCKind.Any).TotalCommittedBytes });
                    }
                    cycleSamples.Add(Sample(cycle));
                    if (cycle == 1 || cycle == 15 || cycle == cycleCount) Snapshot("cycle" + cycle);
                }
                window.WindowState = WindowState.Minimized;
                await Settle(250);
                Snapshot("minimized");
                window.WindowState = WindowState.Normal;
                main.Settings.ToggleWidgetCommand.Execute(null);
                if (!main.Settings.WidgetActive) throw new InvalidOperationException("Widget did not start.");
                window.EnableBackground(() => new RetentionTray());
                window.ChooseWindowCloseAction = _ => ShutdownPlan.RunInBackground;
                window.Close();
                await Until(() => window.IsInBackground);
                await Settle(600);
                Snapshot("backgroundWidget");
                window.RestoreFromBackground();
                main.Settings.CloseWidget();
            }
        }
        finally { pulse.Stop(); }
        Navigate(away);
        await Settle(400);
        Snapshot("idleStart");
        var oldCount = trace.Events.Count;
        var oldPrivacy = privacyFixture.Reads;
        await Settle(850);
        Snapshot("idleEnd");
        if (retentionProbe)
        {
            await Settle(2500);
            Snapshot("naturalQuiescence");
            // Complementary diagnostic after all primary memory observations. No forced GC in the cycle measurements.
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            GC.Collect(2);
            Snapshot("diagnosticAfterCollection");
        }
        var ordered = delays.Order().ToArray();
        await File.WriteAllTextAsync(Path.Combine(output, "profile.json"), JsonSerializer.Serialize(new
        {
            Mode = Args.GetValueOrDefault("mode", "Etapa16"), Samples = samples,
            Dispatcher = new { P50 = Percentile(.50), P95 = Percentile(.95), P99 = Percentile(.99), Max = ordered[^1] },
            CommonDispatcher = new
            {
                P50 = CommonPercentile(.50), P95 = CommonPercentile(.95), P99 = CommonPercentile(.99), Max = commonDelays[^1],
            },
            Resources = resources, Elements = elements, Cycles = cycleSamples, GcDiagnostics = diagSamples,
            Allocations = allocationListener?.Top(60), FolderReads = trace.Events.Count(item => item.Event == folderObservation),
            AppReads = trace.Events.Count(item => item.Event == appObservation),
            AppCancelled = trace.Events.Count(item => item.Event == "apps.appx.cancel"),
            PrivacyReads = privacyFixture.Reads, PrivacyWrites = privacyFixture.Writes, Notifications = notifications,
            ResidualTweaks = trace.Events.Count - oldCount, ResidualPrivacy = privacyFixture.Reads - oldPrivacy,
            Events = trace.Events.ToArray(),
        }, Etapa16Json));

        void Navigate(NavItem item)
        {
            item.IsSelected = true;
            window.UpdateLayout();
            if (retentionProbe)
            {
                var page = Descendants<UserControl>(window).FirstOrDefault(element => element is TweaksPage or PrivacyView);
                if (page is not null) pageProbes.Add(new(page));
            }
        }

        async Task AwaitTweaks()
        {
            await tweaks.OpenAsync().WaitAsync(TimeSpan.FromSeconds(12));
#if ETAPA16B
            await tweaks.AdvancedRead.WaitAsync(TimeSpan.FromSeconds(12));
#endif
        }

        static async Task Until(Func<bool> ready)
        {
            var timer = Stopwatch.StartNew();
            while (!ready())
            {
                if (timer.Elapsed.TotalSeconds > 10) throw new TimeoutException("Expected fixture observation.");
                await Task.Delay(10);
            }
        }

        double Percentile(double fraction) => ordered[(int)((ordered.Length - 1) * fraction)];
        double CommonPercentile(double fraction) => commonDelays[(int)((commonDelays.Length - 1) * fraction)];
        static object Census(DependencyObject root)
        {
            var counts = new Dictionary<string, int>();
            var total = 0;
            void Visit(DependencyObject node)
            {
                total++;
                var name = node.GetType().Name;
                counts[name] = counts.GetValueOrDefault(name) + 1;
                for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++)
                    Visit(System.Windows.Media.VisualTreeHelper.GetChild(node, i));
            }
            Visit(root);
            return new { Total = total, TextBlock = counts.GetValueOrDefault("TextBlock"), Border = counts.GetValueOrDefault("Border"),
                Expander = counts.GetValueOrDefault("Expander"), Button = counts.GetValueOrDefault("Button"), ComboBox = counts.GetValueOrDefault("ComboBox"),
                Image = counts.GetValueOrDefault("Image") };
        }

        object Sample(int cycle)
        {
            process.Refresh();
            var info = GC.GetGCMemoryInfo(GCKind.Any);
            long Gen(int index) => info.GenerationInfo.Length > index ? info.GenerationInfo[index].SizeAfterBytes : -1;
            return new
            {
                Cycle = cycle, PrivateBytes = process.PrivateMemorySize64, WorkingSetBytes = process.WorkingSet64,
                ManagedBytes = GC.GetTotalMemory(false), CommittedBytes = info.TotalCommittedBytes, HeapSizeBytes = info.HeapSizeBytes,
                FragmentedBytes = info.FragmentedBytes, Gen0 = GC.CollectionCount(0), Gen1 = GC.CollectionCount(1), Gen2 = GC.CollectionCount(2),
                Gen0After = Gen(0), Gen1After = Gen(1), Gen2After = Gen(2), LohAfter = Gen(3), PohAfter = Gen(4),
                AllocatedBytes = GC.GetTotalAllocatedBytes(false), Handles = process.HandleCount, Threads = process.Threads.Count,
                LivePages = pageProbes.Count(reference => reference.TryGetTarget(out _)),
            };
        }

        void Snapshot(string name)
        {
            process.Refresh();
            resources[name] = new
            {
                CpuMs = process.TotalProcessorTime.TotalMilliseconds, AllocatedBytes = GC.GetTotalAllocatedBytes(true),
                WorkingSetBytes = process.WorkingSet64, PrivateBytes = process.PrivateMemorySize64,
                ManagedBytes = GC.GetTotalMemory(false), Handles = process.HandleCount, Threads = process.Threads.Count,
                Gen2Collections = GC.CollectionCount(2), CommittedBytes = GC.GetGCMemoryInfo(GCKind.Any).TotalCommittedBytes,
                FragmentedBytes = GC.GetGCMemoryInfo(GCKind.Any).FragmentedBytes, LivePageProbes = pageProbes.Count(reference => reference.TryGetTarget(out _)),
            };
        }
    }

    private sealed class SampledAllocationListener : System.Diagnostics.Tracing.EventListener
    {
        private readonly Dictionary<string, (long Ticks, long Bytes)> totals = new();

        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            // GC keyword: GCAllocationTick fires about every 100 KB allocated and names the type that crossed the threshold.
            if (source.Name == "Microsoft-Windows-DotNETRuntime")
                EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Verbose, (System.Diagnostics.Tracing.EventKeywords)0x1);
        }

        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs data)
        {
            if (data.EventName?.StartsWith("GCAllocationTick", StringComparison.Ordinal) != true || data.Payload is null || data.PayloadNames is null) return;
            var type = data.Payload[data.PayloadNames.IndexOf("TypeName")] as string ?? "?";
            var amount = Convert.ToInt64(data.Payload[data.PayloadNames.IndexOf("AllocationAmount64")], System.Globalization.CultureInfo.InvariantCulture);
            lock (totals) { totals.TryGetValue(type, out var current); totals[type] = (current.Ticks + 1, current.Bytes + amount); }
        }

        public object Top(int count)
        {
            lock (totals) return totals.OrderByDescending(item => item.Value.Bytes).Take(count)
                .Select(item => new { Type = item.Key, Samples = item.Value.Ticks, SampledObjectBytes = item.Value.Bytes }).ToArray();
        }
    }

    private sealed class RetentionTray : ISystemTray
    {
        public bool TryRegister() => true;
        public void RequestBackgroundNotification() { }
        public void Dispose() { }
    }
}
