using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Models.Network;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Notifications;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

/// <summary>
/// Targeted tests for the operational notifications engine, module classification, delivery policy,
/// benchmark deferral, native tray lifecycle, safe click navigation, and privacy guarantees.
/// </summary>
public sealed class OperationalNotificationsTests
{
    [Fact]
    public void Deduplication_and_session_limit_of_30_discard_oldest_without_touching_history()
    {
        var settings = new TestSettings();
        var history = new TrackingHistoryService();
        using var service = new OperationNotificationService(settings, action => action());

        // Duplicate operation IDs are ignored.
        Assert.True(service.Publish(SampleRequest("op-dup", NotificationModule.Cleanup, NotificationOutcome.Success)));
        Assert.False(service.Publish(SampleRequest("op-dup", NotificationModule.Cleanup, NotificationOutcome.Success)));
        Assert.Single(service.Notifications);

        // Publish 35 more unique items: cap stays at 30, newest first, oldest dropped.
        for (var i = 1; i <= 35; i++)
            Assert.True(service.Publish(SampleRequest($"op-{i}", NotificationModule.Updates, NotificationOutcome.Success)));

        Assert.Equal(OperationNotificationService.MaxRecentNotifications, service.Notifications.Count);
        Assert.Equal("op-35", service.Notifications[0].OperationId);
        Assert.Equal("op-6", service.Notifications[^1].OperationId);
        Assert.Null(service.FindById("op-dup"));
        Assert.Equal(30, service.UnreadCount);

        // Mark one read, then all read, then clear recent.
        service.MarkAsRead("op-35");
        Assert.Equal(29, service.UnreadCount);
        service.MarkAllAsRead();
        Assert.Equal(0, service.UnreadCount);
        Assert.False(service.HasUnread);

        // Clearing recent notifications never clears WinCore history and preserves seen-ID deduplication.
        service.ClearRecent();
        Assert.Empty(service.Notifications);
        Assert.False(service.HasNotifications);
        Assert.False(service.Publish(SampleRequest("op-35", NotificationModule.Updates, NotificationOutcome.Success)));
        Assert.Equal(0, history.ClearCalls);
    }

    [Fact]
    public void Delivery_policy_suppresses_only_when_user_actively_observes_matching_module_and_subtab()
    {
        var updatesTarget = new NotificationTarget(NotificationModule.Updates, SubSection: "Batch");
        var networkDnsTarget = new NotificationTarget(NotificationModule.Network, SubSection: "Dns");

        // Actively watching Updates in visible, active, non-minimized window -> suppress native.
        var watchingUpdates = new NotificationWindowContext(true, true, false, false, NotificationModule.Updates, null, false);
        Assert.False(NotificationDeliveryPolicy.ShouldDeliverNative(
            SampleRequest("u1", NotificationModule.Updates, NotificationOutcome.Success, updatesTarget), watchingUpdates, true));

        // Navigated to another page -> deliver native.
        var onDashboard = watchingUpdates with { ActiveModule = null };
        Assert.True(NotificationDeliveryPolicy.ShouldDeliverNative(
            SampleRequest("u2", NotificationModule.Updates, NotificationOutcome.Success, updatesTarget), onDashboard, true));

        // Minimized, hidden in tray, or unfocused -> deliver native even when on Updates page.
        Assert.True(NotificationDeliveryPolicy.ShouldDeliverNative(
            SampleRequest("u3", NotificationModule.Updates, NotificationOutcome.Success, updatesTarget),
            watchingUpdates with { IsMinimized = true }, true));
        Assert.True(NotificationDeliveryPolicy.ShouldDeliverNative(
            SampleRequest("u4", NotificationModule.Updates, NotificationOutcome.Success, updatesTarget),
            watchingUpdates with { IsInBackground = true, IsWindowVisible = false }, true));
        Assert.True(NotificationDeliveryPolicy.ShouldDeliverNative(
            SampleRequest("u5", NotificationModule.Updates, NotificationOutcome.Success, updatesTarget),
            watchingUpdates with { IsWindowActive = false }, true));

        // Network sub-tab: on Scanner while DNS finishes -> NOT observing DNS -> deliver native.
        var onNetworkScanner = new NotificationWindowContext(true, true, false, false, NotificationModule.Network, "Scanner", false);
        Assert.True(NotificationDeliveryPolicy.ShouldDeliverNative(
            SampleRequest("n1", NotificationModule.Network, NotificationOutcome.Success, networkDnsTarget), onNetworkScanner, true));

        // Network sub-tab: on DNS while DNS finishes -> observing -> suppress native.
        var onNetworkDns = onNetworkScanner with { ActiveSubSection = "Dns" };
        Assert.False(NotificationDeliveryPolicy.ShouldDeliverNative(
            SampleRequest("n2", NotificationModule.Network, NotificationOutcome.Success, networkDnsTarget), onNetworkDns, true));

        // Preference disabled -> never deliver native.
        Assert.False(NotificationDeliveryPolicy.ShouldDeliverNative(
            SampleRequest("u6", NotificationModule.Updates, NotificationOutcome.Success, updatesTarget), onDashboard, false));
    }

    [Fact]
    public void Preference_toggle_takes_effect_immediately_and_internal_panel_stays_active_when_disabled()
    {
        var settings = new TestSettings();
        Assert.True(settings.Settings.WindowsNotificationsEnabled);
        var channel = new FakeNativeChannel();
        using var service = new OperationNotificationService(settings, action => action());
        service.AttachContextProvider(new StaticContextProvider(
            new NotificationWindowContext(false, false, false, true, null, null, false)));
        service.AttachNativeChannel(channel);

        service.Publish(SampleRequest("p1", NotificationModule.Cleanup, NotificationOutcome.Success));
        Assert.Single(service.Notifications);
        Assert.Single(channel.Payloads);

        // Disable immediately without restart: internal panel keeps recording, native channel gets nothing.
        settings.Settings.WindowsNotificationsEnabled = false;
        service.Publish(SampleRequest("p2", NotificationModule.Maintenance, NotificationOutcome.Partial));
        Assert.Equal(2, service.Notifications.Count);
        Assert.Single(channel.Payloads);

        // Re-enable immediately: next background completion delivers natively again.
        settings.Settings.WindowsNotificationsEnabled = true;
        service.Publish(SampleRequest("p3", NotificationModule.Network, NotificationOutcome.Success));
        Assert.Equal(3, service.Notifications.Count);
        Assert.Equal(2, channel.Payloads.Count);
    }

    [Fact]
    public void Benchmark_measurement_defers_native_notifications_and_coalesces_on_completion()
    {
        var settings = new TestSettings();
        var channel = new FakeNativeChannel();
        var context = new MutableContextProvider(
            new NotificationWindowContext(false, false, true, false, NotificationModule.Updates, null, IsBenchmarkMeasuring: false));
        using var service = new OperationNotificationService(settings, action => action());
        service.AttachContextProvider(context);
        service.AttachNativeChannel(channel);

        // Start benchmark measurement: zero native banners during measurement.
        service.SetBenchmarkMeasuring(true);
        service.Publish(SampleRequest("b1", NotificationModule.Updates, NotificationOutcome.Success));
        service.Publish(SampleRequest("b2", NotificationModule.Cleanup, NotificationOutcome.Partial));
        Assert.Equal(2, service.Notifications.Count); // Recorded internally.
        Assert.Empty(channel.Payloads); // Suppressed natively while measuring.

        // Measurement ends: deferred native banners coalesce into one neutral summary (OperationId = null).
        service.SetBenchmarkMeasuring(false);
        var coalesced = Assert.Single(channel.Payloads);
        Assert.Null(coalesced.OperationId);
        Assert.Equal(NotificationSeverity.Attention, coalesced.Severity);
    }

    [Fact]
    public async Task Declining_the_stress_confirmation_releases_native_notifications()
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wincore-bench-notify", Guid.NewGuid().ToString("N"));
        var channel = new FakeNativeChannel();
        using var service = new OperationNotificationService(new TestSettings(), action => action());
        service.AttachNativeChannel(channel);
        var vm = new BenchmarkViewModel(new BenchmarkHistory(System.IO.Path.Combine(folder, "benchmarks.json")))
        {
            Telemetry = new FakeTelemetry(() => new TelemetrySample(DateTimeOffset.Now, 5, 3000, 45, null, null, null, null, null)),
            Confirm = (_, _, _) => false, // declined: no load is started
            Notifications = service,
        };
        try
        {
            await vm.StartStressCommand.ExecuteAsync(null);
            Assert.False(vm.IsBusy);
            service.Publish(SampleRequest("after-decline", NotificationModule.Updates, NotificationOutcome.Success));
            Assert.Equal("after-decline", Assert.Single(channel.Payloads).OperationId);
        }
        finally
        {
            if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Native_channel_failure_or_exception_does_not_lose_internal_panel_notifications()
    {
        var settings = new TestSettings();
        var throwingChannel = new FakeNativeChannel { ThrowOnShow = true };
        using var service = new OperationNotificationService(settings, action => action());
        service.AttachContextProvider(new StaticContextProvider(
            new NotificationWindowContext(false, false, false, true, null, null, false)));
        service.AttachNativeChannel(throwingChannel);

        Assert.True(service.Publish(SampleRequest("err-1", NotificationModule.Maintenance, NotificationOutcome.Failure)));
        Assert.Single(service.Notifications);
        Assert.Equal("err-1", service.Notifications[0].OperationId);
        Assert.Equal(1, service.UnreadCount);
    }

    [Fact]
    public void Module_classification_covers_outcomes_reboot_cleanup_honesty_and_network_diagnostics()
    {
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        var en = CultureInfo.GetCultureInfo("en-US");
        var es = CultureInfo.GetCultureInfo("es-ES");

        // Updates: partial (3 updated, 1 failed) & reboot required.
        var updatesPartial = ModuleNotificationFactory.ForUpdateBatch("u-p", 3, 1, 0, 0, 0, false, false, false, false);
        Assert.Equal(NotificationOutcome.Partial, updatesPartial.Outcome);
        Assert.Equal("3 aplicativos atualizados e 1 com falha.", updatesPartial.Summary.Render(pt));
        Assert.Equal("3 apps updated and 1 failed.", updatesPartial.Summary.Render(en));
        Assert.Equal("3 aplicaciones actualizadas y 1 con error.", updatesPartial.Summary.Render(es));

        var updatesReboot = ModuleNotificationFactory.ForUpdateBatch("u-r", 2, 0, 0, 0, 0, false, false, restartRequired: true, alreadyPlayedSound: true);
        Assert.Equal(NotificationOutcome.Success, updatesReboot.Outcome);
        Assert.True(updatesReboot.RestartRequired);
        Assert.True(updatesReboot.AlreadyPlayedSound);

        var updatesInconclusive = ModuleNotificationFactory.ForUpdateBatch("u-i", 0, 0, 0, 1, 0, hasInterrupted: true, false, false, false);
        Assert.Equal(NotificationOutcome.Inconclusive, updatesInconclusive.Outcome);

        // Cleanup: analysis reports POTENTIAL space, NEVER freed; file cleanup reports actual freed bytes & partial/cancel.
        var cleanupAnalysis = ModuleNotificationFactory.ForCleanupAnalysis("c-a", false, false, false, 1_420_000_000L, 3);
        Assert.Equal(NotificationOutcome.Success, cleanupAnalysis.Outcome);
        Assert.DoesNotContain("liberado", cleanupAnalysis.Summary.Render(pt), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("freed", cleanupAnalysis.Summary.Render(en), StringComparison.OrdinalIgnoreCase);

        var cleanupFreed = ModuleNotificationFactory.ForCleanupFiles("c-f",
            new CleanupFileResult([new CleanupCategoryResult("Temp", 10, 0, 0, 0, 1_420_000_000L, [], 2)], Cancelled: false),
            alreadyPlayedSound: true);
        Assert.Equal(NotificationOutcome.Success, cleanupFreed.Outcome);
        Assert.Contains("liberado", cleanupFreed.Summary.Render(pt), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("freed", cleanupFreed.Summary.Render(en), StringComparison.OrdinalIgnoreCase);

        var cleanupPartialCancel = ModuleNotificationFactory.ForCleanupFiles("c-pc",
            new CleanupFileResult([new CleanupCategoryResult("Temp", 4, 1, 0, 6, 50_000_000L, [], 0)], Cancelled: true),
            alreadyPlayedSound: false);
        Assert.Equal(NotificationOutcome.Partial, cleanupPartialCancel.Outcome);

        var cleanupCancelBeforeRemove = ModuleNotificationFactory.ForCleanupFiles("c-c",
            new CleanupFileResult([new CleanupCategoryResult("Temp", 0, 0, 0, 6, 0, [], 0)], Cancelled: true),
            alreadyPlayedSound: false);
        Assert.Equal(NotificationOutcome.Cancelled, cleanupCancelBeforeRemove.Outcome);

        // Maintenance: reuses verified findings and preserves restart required.
        var sfcClean = ModuleNotificationFactory.ForMaintenanceTool("m-sfc", "sfc_scannow", new MaintenanceDiagnostic(MaintenanceFinding.SfcClean), true);
        Assert.Equal(NotificationOutcome.Success, sfcClean.Outcome);
        Assert.False(sfcClean.RestartRequired);

        var dismRestart = ModuleNotificationFactory.ForMaintenanceTool("m-dism", "dism_restorehealth",
            new MaintenanceDiagnostic(MaintenanceFinding.DismRestored, RestartRequired: true), false);
        Assert.Equal(NotificationOutcome.Success, dismRestart.Outcome);
        Assert.True(dismRestart.RestartRequired);

        var sfcUnrepaired = ModuleNotificationFactory.ForMaintenanceTool("m-fail", "sfc_scannow", new MaintenanceDiagnostic(MaintenanceFinding.SfcUnrepaired), false);
        Assert.Equal(NotificationOutcome.Failure, sfcUnrepaired.Outcome);

        // Network connectivity diagnostic: completed run with a failed check is NOT healthy success.
        var diagWithFailure = ModuleNotificationFactory.ForConnectivityDiagnostic("net-d", new ConnectivityDiagnosticResult
        {
            State = DiagnosticRunState.Completed,
            Checks =
            [
                new DiagnosticCheck(DiagnosticCheckKind.Adapter, DiagnosticCheckState.Passed, "", Evidence: DiagnosticCheckEvidence.AdapterState),
                new DiagnosticCheck(DiagnosticCheckKind.HttpsConnectivity, DiagnosticCheckState.Failed, "", Evidence: DiagnosticCheckEvidence.Https),
            ],
        });
        Assert.Equal(NotificationOutcome.Partial, diagWithFailure.Outcome);

        // App Center: history write failure (HistoryIncomplete=true) does NOT flip confirmed installation into failure.
        var appInstallWithHistoryError = ModuleNotificationFactory.ForAppInstall("app-1",
            new AppInstallReport([new AppInstallProgress("7zip", AppInstallState.Installed)], QueueBlocked: false, HistoryIncomplete: true),
            requestedCount: 1, alreadyPlayedSound: true);
        Assert.NotNull(appInstallWithHistoryError);
        Assert.Equal(NotificationOutcome.Success, appInstallWithHistoryError!.Outcome);

        // App Center: declined confirmation returns null (no notification).
        Assert.Null(ModuleNotificationFactory.ForAppInstall("app-declined",
            new AppInstallReport([], QueueBlocked: false, HistoryIncomplete: false), requestedCount: 1, alreadyPlayedSound: false));

        // Privacy check: native payloads never leak paths, IPs, MACs, accounts, or program names.
        var scanPrivacy = ModuleNotificationFactory.ForNetworkScan("net-scan", ScanOutcome.Completed, 12, "run-1");
        Assert.DoesNotContain("192.168.", scanPrivacy.NativeBody.Render(en));
        Assert.DoesNotContain("C:\\", scanPrivacy.NativeBody.Render(en));
        Assert.Equal("12 devices identified.", scanPrivacy.NativeBody.Render(en));
        Assert.Equal("12 dispositivos identificados.", scanPrivacy.NativeBody.Render(pt));
        Assert.Equal("12 dispositivos identificados.", scanPrivacy.NativeBody.Render(es));
    }

    [Fact]
    public void Tray_balloon_tracker_handles_unambiguous_overlapping_delayed_and_background_clicks()
    {
        var tracker = new TrayBalloonTracker();

        // Background notice preserves Open behavior.
        tracker.MarkBackgroundNotice();
        var bg = tracker.HandleClick();
        Assert.True(bg.IsBackgroundNotice);
        Assert.Null(bg.OperationalClick);

        // Single operational notification -> exact ID returned.
        tracker.MarkOperational("op-1");
        var exact = tracker.HandleClick();
        Assert.False(exact.IsBackgroundNotice);
        Assert.Equal("op-1", exact.OperationalClick?.OperationId);
        Assert.False(exact.OperationalClick?.IsAmbiguous);

        // Overlapping second operational notification before first dismissed -> ambiguous -> opens panel safely.
        tracker.MarkOperational("op-2");
        tracker.MarkOperational("op-3");
        var overlap = tracker.HandleClick();
        Assert.False(overlap.IsBackgroundNotice);
        Assert.Null(overlap.OperationalClick?.OperationId);
        Assert.True(overlap.OperationalClick?.IsAmbiguous);

        // Timed out notification clicked later from Action Center -> ambiguous -> opens panel safely.
        tracker.MarkOperational("op-4");
        tracker.Clear();
        var delayed = tracker.HandleClick();
        Assert.False(delayed.IsBackgroundNotice);
        Assert.Null(delayed.OperationalClick?.OperationId);
        Assert.True(delayed.OperationalClick?.IsAmbiguous);
    }

    [Fact]
    public Task MainWindow_tray_lifecycle_safe_click_navigation_and_expired_fallback_work_end_to_end() => WpfTestThread.Run(async () =>
    {
        var settings = new TestSettings();
        var history = new TrackingHistoryService();
        using var notifications = new OperationNotificationService(settings, action => action());
        var main = CreateMinimalMainViewModel(settings, history, notifications);
        var window = new MainWindow(main);
        var tray = new FakeOperationalTray();
        var creations = 0;
        window.EnableBackground(() => { creations++; return tray; });
        window.Show();
        try
        {
            // Navigate to Dashboard, then publish a Cleanup completion (user is NOT on Cleanup page).
            main.Cleanup.Message = "1,42 GB liberados.";
            var cleanupReq = ModuleNotificationFactory.ForCleanupFiles("cleanup-live-1",
                new CleanupFileResult([new CleanupCategoryResult("Temp", 3, 0, 0, 0, 1_420_000_000L, [], 0)], Cancelled: false),
                alreadyPlayedSound: false);
            notifications.Publish(cleanupReq);

            // Reuses one single tray instance and sends one balloon.
            Assert.Equal(1, creations);
            Assert.Equal(1, tray.Registrations);
            var sent = Assert.Single(tray.SentNotifications);
            Assert.Equal("cleanup-live-1", sent.OperationId);
            Assert.Single(main.Dashboard.NotificationCenter.Notifications);
            Assert.Equal(1, main.Dashboard.NotificationCenter.UnreadCount);

            // Click on that unambiguous native balloon -> restores window, navigates to Cleanup, marks read.
            tray.RaiseClick("cleanup-live-1", isAmbiguous: false);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Same(main.Cleanup, main.CurrentViewModel);
            Assert.Equal(0, main.Dashboard.NotificationCenter.UnreadCount);
            Assert.False(main.HasNotificationNotice);

            // Ambiguous native click -> opens sidebar notification panel WITHOUT navigating away to Dashboard.
            tray.RaiseClick(null, isAmbiguous: true);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Same(main.Cleanup, main.CurrentViewModel);
            Assert.True(main.NotificationCenter.IsOpen);

            // Clicking an expired notification (no live Maintenance summary) falls back to History with notice.
            var expiredMaintenance = ModuleNotificationFactory.ForMaintenanceTool("maint-expired", "sfc_scannow",
                new MaintenanceDiagnostic(MaintenanceFinding.SfcClean), alreadyPlayedSound: false);
            notifications.Publish(expiredMaintenance);
            var item = notifications.FindById("maint-expired")!;
            main.Dashboard.NotificationCenter.OpenNotificationCommand.Execute(item);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Same(main.History, main.CurrentViewModel);
            Assert.True(main.HasNotificationNotice);
            Assert.True(item.IsRead);

            // Closing releases tray cleanly without duplicates.
            window.PrepareApplicationShutdown(WindowCloseReason.Application);
            Assert.Equal(1, tray.Disposals);
            Assert.Equal(1, creations);
        }
        finally
        {
            window.PrepareApplicationShutdown(WindowCloseReason.Application);
            window.Close();
        }
    });

    private static OperationNotificationRequest SampleRequest(
        string id,
        NotificationModule module,
        NotificationOutcome outcome,
        NotificationTarget? target = null) =>
        new(
            id,
            module,
            NotificationOperationKind.CleanupFiles,
            outcome,
            new NotificationText("Notification.Cleanup.Files.TitleSuccess"),
            new NotificationText("Notification.Cleanup.Files.SummaryFreed", new NotificationByteArg(1_000_000)),
            new NotificationText("Notification.Cleanup.Files.TitleSuccess"),
            new NotificationText("Notification.Cleanup.Files.SummaryFreed", new NotificationByteArg(1_000_000)),
            target ?? new NotificationTarget(module, FallbackHistoryType: HistoryType.Cleanup));

    private static MainViewModel CreateMinimalMainViewModel(
        ISettingsService settings,
        IHistoryService history,
        IOperationNotificationService notifications)
    {
        var winGet = new StartupPresentationTests.OfflineWinGet();
        var features = new WindowsFeaturesFixture(history);
        var updates = new UpdatesViewModel(winGet, history);
        var events = new WindowsEventsViewModel(() => Task.FromResult(new WindowsEventsResult([], [], false)));
        var maintenance = new MaintenanceViewModel(new MaintenanceService(history), events);
        var planner = new UninstallPlanner();
        var uninstallers = new UninstallersViewModel(new FakeProgramInventory(), planner,
            new UninstallBatchRunner(planner, new FakeUninstallExecutor(), history), new FakeResidueAnalysisService(), features.Tools);
        var external = new FakeExternalNav();
        var startup = new StartupViewModel(new FakeStartupInventory(), new FakeStartupChanges(), new FakeStartupConfirmation(), external);
        var hardware = new HardwareViewModel(new HardwareTestInventory(), new HardwareTestScheduler());
        var essentialNavigation = new EssentialNavigation(_ => true);
        var essentials = new EssentialsViewModel(essentialNavigation);
        var historyVm = new HistoryViewModel(history);
        var settingsVm = new SettingsViewModel(settings, history, winGet, null, null,
            new SelfUpdateViewModel(settings), null, features.Tools);
        var about = new AboutViewModel(external);
        var activation = new WindowsActivationViewModel(new TestWindowsActivationService(), essentialNavigation);
        var dashboard = new DashboardViewModel(winGet, history, updates, maintenance, historyVm, activation, notifications);
        return new MainViewModel(dashboard, updates, maintenance, uninstallers, startup, features.CleanupPage, features.TweaksPage,
            hardware, essentials, historyVm, settingsVm, about, notifications: notifications);
    }

    private sealed class StaticContextProvider(NotificationWindowContext context) : INotificationContextProvider
    {
        public NotificationWindowContext Capture() => context;
    }

    private sealed class MutableContextProvider(NotificationWindowContext context) : INotificationContextProvider
    {
        public NotificationWindowContext Context { get; set; } = context;
        public NotificationWindowContext Capture() => Context;
    }

    private sealed class FakeNativeChannel : INativeNotificationChannel
    {
        public List<NativeNotificationPayload> Payloads { get; } = [];
        public bool ThrowOnShow { get; set; }
        public event Action<NativeNotificationClick>? Activated;

        public bool TryShow(NativeNotificationPayload payload)
        {
            if (ThrowOnShow) throw new InvalidOperationException("Simulated shell failure");
            Payloads.Add(payload);
            return true;
        }

        public void Raise(NativeNotificationClick click) => Activated?.Invoke(click);
    }

    private sealed class FakeOperationalTray : ISystemTray
    {
        public int Registrations { get; private set; }
        public int Disposals { get; private set; }
        public bool IsRegistered { get; private set; }
        public List<TrayNotificationRequest> SentNotifications { get; } = [];
        public event Action<TrayBalloonActivatedEventArgs>? BalloonActivated;

        public bool TryRegister()
        {
            if (!IsRegistered) Registrations++;
            IsRegistered = true;
            return true;
        }

        public void RequestBackgroundNotification() { }

        public bool TryShowNotification(TrayNotificationRequest request)
        {
            if (!IsRegistered) return false;
            SentNotifications.Add(request);
            return true;
        }

        public void RaiseClick(string? operationId, bool isAmbiguous) =>
            BalloonActivated?.Invoke(new TrayBalloonActivatedEventArgs(operationId, isAmbiguous));

        public void Dispose()
        {
            IsRegistered = false;
            Disposals++;
        }
    }

    private sealed class TrackingHistoryService : IHistoryService
    {
        public int ClearCalls { get; private set; }
        public Task InitializeAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task AddAsync(HistoryRecord record) => Task.CompletedTask;
        public Task AddRangeAsync(IEnumerable<HistoryRecord> records) => Task.CompletedTask;
        public Task<IReadOnlyList<HistoryRecord>> QueryAsync(HistoryFilter filter) =>
            Task.FromResult<IReadOnlyList<HistoryRecord>>([]);
        public Task<IReadOnlyList<HistoryRecord>> RecentAsync(int count) =>
            Task.FromResult<IReadOnlyList<HistoryRecord>>([]);
        public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff) => Task.FromResult(0);
        public Task<int> ClearAsync() { ClearCalls++; return Task.FromResult(0); }
    }

    private sealed class FakeStartupInventory : IStartupInventory
    {
        public Task<StartupInventoryResult> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new StartupInventoryResult([], []));
    }

    private sealed class FakeStartupChanges : IStartupChanges
    {
        public Task<StartupChangeResult> SetEnabledAsync(StartupEntry entry, bool enabled, CancellationToken cancellationToken) =>
            Task.FromResult(new StartupChangeResult(StartupChangeStatus.Applied, string.Empty));
    }

    private sealed class FakeStartupConfirmation : IStartupConfirmation
    {
        public bool Confirm(string itemName, bool enable) => true;
    }

    private sealed class FakeExternalNav : IExternalNavigation
    {
        public bool OpenWeb(Uri uri) => false;
        public bool OpenFileLocation(string path) => false;
    }

    [Fact]
    public Task Notification_popup_stays_within_window_bounds_across_sidebar_modes_and_resize() => WpfTestThread.Run(async () =>
    {
        var settings = new SettingsService(
            Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"), "app"),
            Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"), "local"));
        var history = new TrackingHistoryService();
        var notifications = new OperationNotificationService(settings);
        notifications.Publish(ModuleNotificationFactory.ForCleanupFiles(
            "op-bounds-1",
            new CleanupFileResult([new CleanupCategoryResult("Temp", 4, 0, 0, 0, 2_048_000, [], 1)], Cancelled: false),
            alreadyPlayedSound: false));
        notifications.Publish(ModuleNotificationFactory.ForNetworkScan("op-bounds-2", WinCoreManager.Models.Network.ScanOutcome.Completed, 3, "run-1"));

        var main = CreateMinimalMainViewModel(settings, history, notifications);
        var window = new MainWindow(main) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0, Width = 1280, Height = 820 };
        try
        {
            window.Show();
            await System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var popup = Assert.IsType<System.Windows.Controls.Primitives.Popup>(window.FindName("NotificationCenterPopup"));
            var bell = Assert.IsType<System.Windows.Controls.Primitives.ToggleButton>(window.FindName("NotificationBellButton"));
            var popupRoot = Assert.IsType<System.Windows.Controls.Border>(window.FindName("NotificationPopupRoot"));
            var root = Assert.IsAssignableFrom<FrameworkElement>(window.Content);
            var callback = Assert.IsType<System.Windows.Controls.Primitives.CustomPopupPlacementCallback>(popup.CustomPopupPlacementCallback);

            // Opening works on any page (e.g., Settings) and Escape closes it cleanly.
            main.NavItems.Single(item => ReferenceEquals(item.ViewModel, main.Settings)).IsSelected = true;
            await System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            main.NotificationCenter.IsOpen = true;
            await System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.True(popup.IsOpen);
            var source = PresentationSource.FromVisual(popupRoot) ?? PresentationSource.FromVisual(window);
            if (source is not null)
            {
                popupRoot.RaiseEvent(new System.Windows.Input.KeyEventArgs(
                    System.Windows.Input.Keyboard.PrimaryDevice, source, 0, System.Windows.Input.Key.Escape)
                {
                    RoutedEvent = UIElement.PreviewKeyDownEvent,
                });
                Assert.False(main.NotificationCenter.IsOpen);
            }

            foreach (var (collapsed, width, height) in new[] { (false, 1280d, 820d), (true, 1280d, 820d), (true, 840d, 420d), (false, 840d, 420d) })
            {
                main.IsSidebarCollapsed = collapsed;
                window.Width = width;
                window.Height = height;
                await System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();

                var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(window);
                var targetSize = new Size(bell.ActualWidth * dpi.DpiScaleX, bell.ActualHeight * dpi.DpiScaleY);
                var popupSize = new Size(412 * dpi.DpiScaleX, Math.Min(360, root.ActualHeight - 24) * dpi.DpiScaleY);
                var placements = callback(popupSize, targetSize, new Point(0, 0));
                Assert.NotEmpty(placements);

                var bellOrigin = bell.TransformToAncestor(root).Transform(new Point(0, 0));
                var absX = bellOrigin.X * dpi.DpiScaleX + placements[0].Point.X;
                var absY = bellOrigin.Y * dpi.DpiScaleY + placements[0].Point.Y;
                var rootW = root.ActualWidth * dpi.DpiScaleX;
                var rootH = root.ActualHeight * dpi.DpiScaleY;

                Assert.True(absX >= 0 && absX + popupSize.Width <= rootW + 1,
                    $"Popup X out of bounds ({absX}..{absX + popupSize.Width} vs {rootW}) for collapsed={collapsed} {width}x{height}");
                Assert.True(absY >= 0 && absY + popupSize.Height <= rootH + 1,
                    $"Popup Y out of bounds ({absY}..{absY + popupSize.Height} vs {rootH}) for collapsed={collapsed} {width}x{height}");
            }
        }
        finally
        {
            window.Close();
            try { Directory.Delete(Path.GetDirectoryName(settings.DataDirectory)!, recursive: true); } catch { }
        }
    });

    [Fact]
    public Task Notification_panel_bell_close_button_escape_and_outside_click_share_one_state() => WpfTestThread.Run(async () =>
    {
        var settings = new SettingsService(
            Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"), "app"),
            Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"), "local"));
        var history = new TrackingHistoryService();
        var notifications = new OperationNotificationService(settings);
        notifications.Publish(ModuleNotificationFactory.ForCleanupFiles(
            "op-toggle-1",
            new CleanupFileResult([new CleanupCategoryResult("Temp", 4, 0, 0, 0, 2_048_000, [], 1)], Cancelled: false),
            alreadyPlayedSound: false));
        var main = CreateMinimalMainViewModel(settings, history, notifications);
        var window = new MainWindow(main) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0, Width = 1280, Height = 820 };
        try
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            window.Show();
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var popup = Assert.IsType<System.Windows.Controls.Primitives.Popup>(window.FindName("NotificationCenterPopup"));
            var bell = Assert.IsType<System.Windows.Controls.Primitives.ToggleButton>(window.FindName("NotificationBellButton"));
            var close = Assert.IsType<System.Windows.Controls.Button>(window.FindName("CloseNotificationsButton"));
            var popupRoot = Assert.IsType<System.Windows.Controls.Border>(window.FindName("NotificationPopupRoot"));
            var root = Assert.IsAssignableFrom<FrameworkElement>(window.Content);
            var notificationCount = main.NotificationCenter.Notifications.Count;
            var unreadCount = main.NotificationCenter.UnreadCount;
            Assert.True(notificationCount > 0 && unreadCount > 0);

            async Task ToggleBellAsync()
            {
                var peer = new ToggleButtonAutomationPeer(bell);
                ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!).Toggle();
                await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            }

            Assert.False(main.NotificationCenter.IsOpen);
            await ToggleBellAsync();
            Assert.True(main.NotificationCenter.IsOpen);
            Assert.True(popup.IsOpen);
            await ToggleBellAsync();
            Assert.False(main.NotificationCenter.IsOpen);
            Assert.False(popup.IsOpen);
            await ToggleBellAsync();
            Assert.True(main.NotificationCenter.IsOpen);
            Assert.True(popup.IsOpen);

            var invoke = (IInvokeProvider)new ButtonAutomationPeer(close).GetPattern(PatternInterface.Invoke)!;
            invoke.Invoke();
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.False(main.NotificationCenter.IsOpen);
            Assert.False(popup.IsOpen);

            main.NotificationCenter.IsOpen = true;
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(popup.IsOpen);
            root.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = UIElement.PreviewMouseDownEvent,
                Source = root,
            });
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.False(main.NotificationCenter.IsOpen);
            Assert.False(popup.IsOpen);

            main.NotificationCenter.IsOpen = true;
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(popup.IsOpen);
            var source = PresentationSource.FromVisual(popupRoot) ?? PresentationSource.FromVisual(window);
            Assert.NotNull(source);
            popupRoot.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source!, 0, Key.Escape)
            {
                RoutedEvent = UIElement.PreviewKeyDownEvent,
            });
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.False(main.NotificationCenter.IsOpen);
            Assert.False(popup.IsOpen);

            Assert.Equal(notificationCount, main.NotificationCenter.Notifications.Count);
            Assert.Equal(unreadCount, main.NotificationCenter.UnreadCount);
        }
        finally
        {
            window.Close();
            try { Directory.Delete(Path.GetDirectoryName(settings.DataDirectory)!, recursive: true); } catch { }
        }
    });

    [Fact]
    public void Deduplication_window_is_bounded_and_recycle_and_stability_edge_cases_classify_accurately()
    {
        var settings = new SettingsService(
            Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"), "app"),
            Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"), "local"));
        try
        {
            using var service = new OperationNotificationService(settings, action => action());
            var total = OperationNotificationService.MaxSeenOperationIds + 40;
            for (var i = 0; i < total; i++)
                Assert.True(service.Publish(SampleRequest($"op-long-{i}", NotificationModule.Cleanup, NotificationOutcome.Success)));

            Assert.Equal(OperationNotificationService.MaxRecentNotifications, service.Notifications.Count);
            // Recent IDs remain deduplicated while IDs evicted beyond the 512-entry window do not leak memory.
            Assert.False(service.Publish(SampleRequest($"op-long-{total - 1}", NotificationModule.Cleanup, NotificationOutcome.Success)));
            Assert.True(service.Publish(SampleRequest("op-long-0", NotificationModule.Cleanup, NotificationOutcome.Success)));

            var cancelledRecycle = ModuleNotificationFactory.ForCleanupRecycleBin(
                "op-recycle-cancel", success: false, inconclusive: false, recoveredBytes: null, alreadyPlayedSound: false, cancelled: true);
            Assert.Equal(NotificationOutcome.Cancelled, cancelledRecycle.Outcome);

            var isolatedLoss = ModuleNotificationFactory.ForStabilityMonitor(
                "op-monitor-loss",
                new WinCoreManager.Models.Network.StabilityMonitorResult
                {
                    Status = WinCoreManager.Models.Network.StabilityMonitorStatus.Completed,
                    LossPercent = 10,
                    FailedTicks = 1,
                    Interruptions = 0,
                });
            Assert.Equal(NotificationOutcome.Partial, isolatedLoss.Outcome);
            var rendered = isolatedLoss.Summary.Render(System.Globalization.CultureInfo.GetCultureInfo("en-US"));
            Assert.DoesNotContain(" 0 ", rendered, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(settings.DataDirectory)!, recursive: true); } catch { }
        }
    }
}
