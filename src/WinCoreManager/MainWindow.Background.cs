using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Notifications;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager;

internal enum WindowCloseReason { Window, Tray, WindDown, Update, AdministratorRestart, Application, WindowsSession }

public partial class MainWindow
{
    private WindowCloseReason _closeReason;
    private Func<ISystemTray>? _createTray;
    private ISystemTray? _tray;
    private bool _inBackground;
    private bool _backgroundResourcesReleased;
    private TrayNativeNotificationChannel? _notificationChannel;
    internal bool IsInBackground => _inBackground;
    internal Func<ShutdownPlan, string?>? ChooseWindowCloseAction { get; set; }

    internal void EnableBackground(Func<ISystemTray>? createTray = null) =>
        _createTray = createTray ?? (() => new SystemTray(this, () => Model.Settings.WidgetActive,
            ExecuteTrayCommand, () =>
            {
                if (_inBackground) RestoreFromBackground();
                else DisposeTrayInstance();
            }));

    private ISystemTray? EnsureTrayInstance()
    {
        if (_tray is not null) return _tray;
        if (_createTray is null || _backgroundResourcesReleased) return null;
        var tray = _createTray();
        tray.BalloonActivated += OnTrayBalloonActivated;
        _tray = tray;
        return tray;
    }

    private void DisposeTrayInstance()
    {
        if (_tray is not { } tray) return;
        _tray = null;
        tray.BalloonActivated -= OnTrayBalloonActivated;
        tray.Dispose();
    }

    internal void AttachNotifications(IOperationNotificationService? notifications)
    {
        if (notifications is null) return;
        notifications.AttachContextProvider(new WindowNotificationContextProvider(this));
        _notificationChannel = new TrayNativeNotificationChannel(this);
        notifications.AttachNativeChannel(_notificationChannel);
    }

    private void DetachNotifications()
    {
        if (_notificationChannel is { } channel && DataContext is MainViewModel vm)
            vm.Notifications?.DetachNativeChannel(channel);
        _notificationChannel = null;
    }

    internal bool TryShowNativeNotification(NativeNotificationPayload payload)
    {
        if (_backgroundResourcesReleased || ShutdownPending || _createTray is null) return false;
        try
        {
            var tray = EnsureTrayInstance();
            if (tray is null) return false;
            if (!tray.TryRegister())
            {
                if (!_inBackground) DisposeTrayInstance();
                return false;
            }
            var icon = payload.Severity switch
            {
                NotificationSeverity.Failure => TrayNotificationIcon.Error,
                NotificationSeverity.Attention => TrayNotificationIcon.Warning,
                _ => TrayNotificationIcon.Info,
            };
            return tray.TryShowNotification(new TrayNotificationRequest(
                payload.Title, payload.Body, icon, payload.Silent, payload.OperationId));
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            DiagnosticTrace.Operation("notifications.tray", error, "native tray notification unavailable");
            if (!_inBackground) DisposeTrayInstance();
            return false;
        }
    }

    private void OnTrayBalloonActivated(TrayBalloonActivatedEventArgs args)
    {
        if (_backgroundResourcesReleased || ShutdownPending || !IsEnabled || _askingAboutClose) return;
        var hasVisibleModal = OwnedWindows.OfType<Window>().Any(w => w.IsVisible);
        RestoreFromBackground();
        if (hasVisibleModal) return;
        _notificationChannel?.RaiseActivated(new NativeNotificationClick(args.OperationId, args.IsAmbiguous));
    }

    internal NotificationWindowContext CaptureNotificationContext()
    {
        var vm = DataContext as MainViewModel;
        var activeOwned = OwnedWindows.OfType<Window>().FirstOrDefault(w => w.IsVisible && w.IsActive);
        if (activeOwned is ResidueScanWindow)
        {
            return new NotificationWindowContext(
                IsWindowVisible: true,
                IsWindowActive: true,
                IsMinimized: false,
                IsInBackground: false,
                ActiveModule: NotificationModule.Uninstaller,
                ActiveSubSection: "ResidueReview",
                IsBenchmarkMeasuring: vm?.Benchmark?.IsBusy == true);
        }
        if (activeOwned is ResidueBackupWindow)
        {
            return new NotificationWindowContext(
                IsWindowVisible: true,
                IsWindowActive: true,
                IsMinimized: false,
                IsInBackground: false,
                ActiveModule: NotificationModule.Uninstaller,
                ActiveSubSection: "Quarantine",
                IsBenchmarkMeasuring: vm?.Benchmark?.IsBusy == true);
        }

        var (module, subSection) = vm?.CurrentViewModel switch
        {
            UpdatesViewModel => (NotificationModule.Updates, (string?)null),
            CleanupViewModel => (NotificationModule.Cleanup, (string?)null),
            UninstallersViewModel => (NotificationModule.Uninstaller, (string?)null),
            MaintenanceViewModel => (NotificationModule.Maintenance, (string?)null),
            BenchmarkViewModel benchmark => (NotificationModule.Benchmark, benchmark.SelectedTab switch
            {
                1 => "Cpu",
                2 => "Gpu",
                3 => "Memory",
                4 => "Disk",
                5 => "Stress",
                6 => "History",
                _ => "Overview",
            }),
            NetworkViewModel network => (NotificationModule.Network, network.SelectedTab switch
            {
                1 => "Dns",
                2 => "Diagnostics",
                _ => "Scanner",
            }),
            EssentialsViewModel => (NotificationModule.AppCenter, (string?)null),
            _ => ((NotificationModule?)null, (string?)null),
        };

        return new NotificationWindowContext(
            IsWindowVisible: IsVisible,
            IsWindowActive: IsActive || activeOwned is not null,
            IsMinimized: WindowState == WindowState.Minimized,
            IsInBackground: _inBackground,
            ActiveModule: module,
            ActiveSubSection: subSection,
            IsBenchmarkMeasuring: vm?.Benchmark?.IsBusy == true);
    }

    private sealed class WindowNotificationContextProvider(MainWindow window) : INotificationContextProvider
    {
        public NotificationWindowContext Capture() => window.CaptureNotificationContext();
    }

    private sealed class TrayNativeNotificationChannel(MainWindow window) : INativeNotificationChannel
    {
        public event Action<NativeNotificationClick>? Activated;
        public bool TryShow(NativeNotificationPayload payload) => window.TryShowNativeNotification(payload);
        internal void RaiseActivated(NativeNotificationClick click) => Activated?.Invoke(click);
    }

    private MainViewModel Model => (MainViewModel)DataContext;

    private bool CanRunInBackground => !UpdateSessionPending && (!ShutdownPending || Model.Updates.CanCloseWithoutWaiting) && IsEnabled &&
        Model.Benchmark?.IsBusy != true && !OwnedWindows.OfType<Window>().Any(window => window.IsVisible && window is not ShutdownDialog);

    private bool TryRunInBackground()
    {
        if (_createTray is null || !CanRunInBackground) return false;
        try
        {
            var tray = EnsureTrayInstance();
            if (tray?.TryRegister() == true)
            {
                _inBackground = true;
                Hide();
                ShowInTaskbar = false;
            }
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            DiagnosticTrace.Operation("tray.register", error, "notification icon unavailable");
            if (_inBackground)
            {
                _inBackground = false;
                ShowInTaskbar = true;
                if (!IsVisible) Show();
            }
        }
        if (!_inBackground)
        {
            DisposeTrayInstance();
            var loc = LocalizationService.Current;
            LocalizedDialog.Inform(this, Title, loc["Tray.Unavailable"]);
            return false;
        }
        _tray?.RequestBackgroundNotification();
        return true;
    }

    internal void RestoreFromBackground()
    {
        if (_backgroundResourcesReleased || ShutdownPending) return;
        var wasInBackground = _inBackground;
        if (wasInBackground)
        {
            _inBackground = false;
            ShowInTaskbar = true;
            Show();
        }
        WindowPlacement.RestoreWindow(this, _lastNonMinimizedWindowState);
        if (wasInBackground) WindowPlacement.EnsureCaptionReachable(this);
        var activeOwned = OwnedWindows.OfType<Window>().LastOrDefault(owned => owned.IsVisible);
        if (activeOwned is not null)
        {
            WindowPlacement.RestoreWindow(activeOwned, WindowState.Normal);
            WindowPlacement.BringToForeground(activeOwned);
        }
        else
        {
            WindowPlacement.BringToForeground(this);
        }
    }

    internal void RevealForInteraction()
    {
        if (_inBackground) RestoreFromBackground();
    }

    // Queued so the batch releases its reservation before the modal opens. Away from the app, the review waits for the
    // next activation: the existing notification is what calls the person back, never a window that takes the focus.
    private void QueueFailureReview() => _ = Dispatcher.InvokeAsync(PresentFailureReviewAsync, DispatcherPriority.Background);

    private async Task PresentFailureReviewAsync()
    {
        if (!IsActive || !IsVisible || WindowState == WindowState.Minimized || _inBackground || _backgroundResourcesReleased ||
            !IsEnabled || ShutdownPending || UpdateSessionPending || _askingAboutClose || Model.Updates.IsBusy ||
            OwnedWindows.OfType<Window>().Any(window => window.IsVisible)) return;
        var failures = Model.Updates.TakeFailuresToReview();
        if (failures.Count == 0 || UpdateFailureWindow.Open(this, failures, Model.Updates.RetryableRow, updates: Model.Updates) is not { } row) return;
        Model.OnNavigateRequested(Model.Updates);
        await Model.Updates.RetryAsync(row);
    }

    internal void ExecuteTrayCommand(TrayCommand command)
    {
        if (_backgroundResourcesReleased || ShutdownPending || !IsEnabled || _askingAboutClose) return;
        switch (command)
        {
            case TrayCommand.Open:
                RestoreFromBackground();
                break;
            case TrayCommand.ToggleWidget:
                Model.Settings.ToggleWidgetCommand.Execute(null);
                break;
            case TrayCommand.Settings:
                RestoreFromBackground();
                Model.OpenAdministratorPage(AdministratorPage.Settings);
                break;
            case TrayCommand.Exit:
                CloseWithReason(WindowCloseReason.Tray);
                break;
        }
    }

    private void CloseWithReason(WindowCloseReason reason)
    {
        _closeReason = reason;
        try { Close(); }
        finally
        {
            if (_closeReason == reason) _closeReason = WindowCloseReason.Window;
        }
    }

    internal void PrepareApplicationShutdown(WindowCloseReason reason)
    {
        _closeReason = reason;
        ReleaseBackgroundResources();
    }

    internal void ReleaseBackgroundResources()
    {
        if (_backgroundResourcesReleased) return;
        _backgroundResourcesReleased = true;
        try
        {
            DetachNotifications();
            (DataContext as MainViewModel)?.Settings.CloseWidget();
        }
        finally
        {
            DisposeTrayInstance();
        }
    }
}
