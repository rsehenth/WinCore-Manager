using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Network.Dns;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager;

public partial class MainWindow : Window
{
    private static readonly DependencyPropertyKey IsUpdateBannerCompactPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsUpdateBannerCompact), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsUpdateBannerCompactProperty = IsUpdateBannerCompactPropertyKey.DependencyProperty;
    public bool IsUpdateBannerCompact => (bool)GetValue(IsUpdateBannerCompactProperty);

    internal bool UpdateSessionPending { get; set; }
    internal bool CanCloseForUpdate => _shutdownCleanup is null && !ShutdownPending && !UpdateSessionPending &&
        OperationsIdle && DataContext is MainViewModel viewModel &&
        !viewModel.Updates.PackageChangesBlockedNow && !viewModel.ProcessMonitor.ActionInProgress &&
        // An update would close the app and silently discard what the person scheduled.
        viewModel.Tools?.Power.IsActive != true;

    private bool OperationsIdle => DataContext is MainViewModel viewModel &&
        OtherOperationsIdle(viewModel) && !viewModel.Updates.IsBusy && !viewModel.Updates.IsCheckingInterruption &&
        !viewModel.Updates.IsPreparingResume;

    private static bool OtherOperationsIdle(MainViewModel viewModel) =>
        !viewModel.Maintenance.IsRunning && !viewModel.Maintenance.IsRestartingExplorer &&
        !viewModel.Maintenance.IsAdvancedStartupPending && !viewModel.Uninstallers.IsRunning &&
        !viewModel.Updates.HasExternalReservation &&
        viewModel.Network?.Scanner.IsScanning != true &&
        viewModel.Network?.DnsBenchmark?.IsRunning != true &&
        viewModel.Network?.Diagnostics?.IsRunning != true &&
        LocalWritesIdle(viewModel);

    private static bool LocalWritesIdle(MainViewModel viewModel) =>
        !viewModel.Startup.ApplyCommand.IsRunning && !viewModel.Cleanup.EmptyCommand.IsRunning && !viewModel.Cleanup.EmptyNativeCommand.IsRunning &&
        viewModel.Settings.Advanced?.IsChanging != true &&
        !viewModel.Tweaks.IsChanging && viewModel.Benchmark?.IsBusy != true &&
        !viewModel.Settings.ClearHistoryCommand.IsRunning && !viewModel.Essentials.InstallSelectedAppsCommand.IsRunning &&
        viewModel.Privacy?.IsChanging != true && viewModel.WindowsApps?.IsRemoving != true && viewModel.FixMyPc?.IsRunning != true && viewModel.Tools?.Files.IsChanging != true;

    internal bool CanCloseNormally => OperationsIdle
        && DataContext is MainViewModel viewModel && !viewModel.Settings.SelfUpdate.IsApplying && !viewModel.ProcessMonitor.ActionInProgress;

    internal event Action? ShutdownStarted;
    private readonly TaskCompletionSource _windowClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _shutdownCleanup;

    internal Task CloseForUpdateAsync()
    {
        CloseWithReason(WindowCloseReason.Update);
        return _shutdownCleanup is null ? Task.CompletedTask : _windowClosed.Task;
    }
    private bool _askingAboutClose;
    private bool _restartingAsAdministrator;
    private WindowState _lastNonMinimizedWindowState = WindowState.Normal;
    private HwndSource? _windowSource;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        NotificationCenterPopup.CustomPopupPlacementCallback = PlaceNotificationPopup;
        DataContext = viewModel;
        AttachNotifications(viewModel.Notifications);
        InitializeSidebarMotion();
        ApplySidebarPreference(animate: false);
        viewModel.ProcessMonitor.OperationsIdle = () => OperationsIdle && !ShutdownPending && !_askingAboutClose &&
            !UpdateSessionPending && !viewModel.Settings.SelfUpdate.IsApplying && !viewModel.Updates.PackageChangesBlockedNow &&
            IsVisible && WindowState != WindowState.Minimized && viewModel.CurrentViewModel == viewModel.ProcessMonitor;
        viewModel.ProcessMonitor.OpenSensors = viewModel.OpenSensors;
        viewModel.Settings.AttachWidget(viewModel.Sensors, viewModel.Hardware);
        viewModel.Settings.RequestOpenSettings = () => ExecuteTrayCommand(TrayCommand.Settings);
        viewModel.Settings.RequestAdministratorRestart = () => RestartAsAdministratorAsync(viewModel);
        viewModel.Sensors.RequestAdministratorRestart = viewModel.Settings.RequestAdministratorRestart;
        // Accepting a close discards a scheduled uninstall and stops background interruption polling.
        viewModel.Uninstallers.ShutdownPending = () => ShutdownPending;
        ShutdownAccepted += viewModel.Uninstallers.DiscardScheduledForShutdown;
        ShutdownAccepted += viewModel.Updates.StopInterruptionPolling;
        ShutdownStarted += viewModel.Updates.StopInterruptionPolling;
        viewModel.Updates.FailureReviewRequested += QueueFailureReview;
        viewModel.Startup.RequestAdministratorRestart = viewModel.Settings.RequestAdministratorRestart;
        viewModel.Maintenance.CancelConfirmHandler ??= (title, message) => Task.FromResult(
            LocalizedDialog.Confirm(this, title, message, "Maintenance.CancelTerminate", symbol: "attention"));
        var loc = LocalizationService.Current;
        viewModel.Essentials.ConfirmInstallation = packages => LocalizedDialog.Confirm(this, loc["Functional.AppConfirmTitle"],
            loc["Functional.AppConfirm"] + Environment.NewLine + Environment.NewLine +
            string.Join(Environment.NewLine, packages.Select(package => package.Source switch
            {
                CuratedAppInstallation.FeatureSource => $"{package.Name} · {loc["AppHub.MethodFeature"]}",
                CuratedAppInstallation.OfficialSource => $"{package.Name} {package.AvailableVersion} · {loc["AppHub.MethodOfficial"]}",
                _ => $"{package.Name} ({package.Id} · {package.Source})",
            } + (AppCenterCatalog.HasUnsignedInstaller(package.Id, package.Source) ? Environment.NewLine + "⚠ " + loc["AppHub.Unsigned"] : ""))),
            "AppHub.Install", symbol: "download");
        viewModel.Essentials.AppHub?.UpdateAvailability();
        if (viewModel.FixMyPcPage is { } fixMyPc)
        {
            fixMyPc.Confirm = (title, message, accept) => LocalizedDialog.Confirm(this, title, message, accept, symbol: "attention");
            fixMyPc.PickReportFile = name =>
            {
                var picker = new Microsoft.Win32.SaveFileDialog { Title = loc["FixMyPc.Page.Export"], Filter = "HTML (*.html)|*.html|TXT (*.txt)|*.txt", FileName = name, AddExtension = true, DefaultExt = ".html" };
                return picker.ShowDialog(this) == true ? picker.FileName : null;
            };
        }
        if (viewModel.Tools is { } tools)
        {
            tools.Files.Confirm = (title, message, accept) => LocalizedDialog.Confirm(this, title, message, accept, symbol: "attention");
            tools.Files.PickFile = () =>
            {
                // A shortcut is an item like any other: it is checked itself, not what it opens.
                var picker = new Microsoft.Win32.OpenFileDialog { Title = loc["Tools.Files.PickFile"], DereferenceLinks = false };
                return picker.ShowDialog(this) == true ? picker.FileName : null;
            };
            string? PickToolFolder(string title)
            {
                var picker = new Microsoft.Win32.OpenFolderDialog { Title = loc[title], Multiselect = false };
                return picker.ShowDialog(this) == true ? picker.FolderName : null;
            }
            tools.Files.PickFolder = () => PickToolFolder("Tools.Files.PickFolder");
            tools.Files.PickDestination = () => PickToolFolder("Tools.Files.Move");
            tools.Power.Confirm = (title, message, accept) => LocalizedDialog.Confirm(this, title, message, accept, symbol: "power");
            tools.Power.Busy = PowerActionWouldInterrupt;
            // It has no owner, so it also appears while WinCore is in the tray.
            tools.Power.WarningStarted += () => new PowerWarningWindow(tools.Power).Show();
            Closed += (_, _) => tools.Power.Cancel();
        }
        if (viewModel.GamingBoost is { } gamingBoost)
        {
            gamingBoost.Confirm = (title, message, accept) => LocalizedDialog.Confirm(this, title, message, accept);
            gamingBoost.PickFolder = () =>
            {
                var picker = new Microsoft.Win32.OpenFolderDialog { Title = loc["GamingBoost.PickFolder"], Multiselect = false };
                return picker.ShowDialog(this) == true ? picker.FolderName : null;
            };
            gamingBoost.PickExecutable = () =>
            {
                var picker = new Microsoft.Win32.OpenFileDialog { Title = loc["GamingBoost.PickExecutable"], Filter = $"{loc["GamingBoost.PickExecutable.Filter"]} (*.exe)|*.exe" };
                return picker.ShowDialog(this) == true ? picker.FileName : null;
            };
            gamingBoost.PickImportFile = () =>
            {
                var picker = new Microsoft.Win32.OpenFileDialog { Title = loc["GamingBoost.Import"], Filter = "JSON (*.json)|*.json" };
                return picker.ShowDialog(this) == true ? picker.FileName : null;
            };
            gamingBoost.AttachOverlay(() => new Components.OverlayWindow(), new Components.OverlayDesktop());
            gamingBoost.PickExportFile = name =>
            {
                var extension = System.IO.Path.GetExtension(name);
                var picker = new Microsoft.Win32.SaveFileDialog { Title = loc["GamingBoost.Export"], Filter = $"{extension[1..].ToUpperInvariant()} (*{extension})|*{extension}", FileName = name, AddExtension = true, DefaultExt = extension };
                return picker.ShowDialog(this) == true ? picker.FileName : null;
            };
            Loaded += (_, _) =>
            {
                gamingBoost.AnnounceInterruptedSession();
                // Nothing is measured yet: a capture trace can only be a leftover of a WinCore that was killed together with its helper.
                _ = Task.Run(Services.GamingBoost.PresentMonSource.StopTrace);
            };
        }
        if (viewModel.Privacy is { } privacy)
        {
            privacy.Presentation.RequestAdministratorRestart = viewModel.Settings.RequestAdministratorRestart;
            privacy.ConfirmChange = (option, undo) => LocalizedDialog.Confirm(this,
                loc[$"Functional.PrivacyName.{option.Id}"], string.Join(Environment.NewLine + Environment.NewLine,
                    undo ? loc["Functional.PrivacyUndoConfirm"] : loc[$"Functional.PrivacyEffect.{option.Id}"],
                    loc[option.DeviceScope ? "Functional.ScopeDevice" : "Functional.ScopeUser"],
                    loc[undo ? "Privacy16.ConfirmRestore" : "Privacy16.ConfirmPolicy"],
                    option.Id == "advertising-id" ? loc["Privacy16.Impact.advertising-id"] : "",
                    loc["Functional.PrivacyVerifyNote"]), undo ? "Common.Undo" : "Functional.ApplyPrivacy", symbol: undo ? "shield+restore" : "shield+repair");
            privacy.ConfirmServiceChange = (service, target) => LocalizedDialog.Confirm(this,
                $"{loc[$"Privacy.Service.{service.Name}.Name"]} ({service.Name})", string.Join(Environment.NewLine + Environment.NewLine,
                    loc[$"Privacy.ServiceStart.{service.StartMode}"] + " → " +
                        (target is { } mode ? loc[$"Privacy.ServiceStart.{mode}"] : loc["Privacy.Services.RestoreOriginal"]),
                    loc[$"Privacy.Service.{service.Name}.Effect"], loc["Privacy.Services.ConfirmNote"]),
                target is null ? "Common.Undo" : "Privacy.Services.Apply", symbol: "system+repair");
            privacy.ConfirmServiceControl = (service, action) => LocalizedDialog.Confirm(this,
                $"{loc[$"Privacy.Service.{service.Name}.Name"]} ({service.Name})", string.Join(Environment.NewLine + Environment.NewLine,
                    loc[$"Privacy.ServiceControlConfirm.{action}"], loc[$"Privacy.Service.{service.Name}.Effect"], loc["Privacy.Services.ControlNote"]),
                $"Privacy.ServiceControl.{action}", symbol: "power");
        }
        var workArea = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, workArea.Width);
        MinHeight = Math.Min(MinHeight, workArea.Height);
        Width = Math.Min(Width, workArea.Width);
        Height = Math.Min(Height, workArea.Height);
        var initialSize = new Size(Width, Height);
        Loaded += (_, _) =>
        {
            // Only the untouched default size is adjusted; the window is still cloaked behind the splash.
            if (new Size(Width, Height) == initialSize && WindowStartupLocation == WindowStartupLocation.CenterScreen) FitInitialSize();
        };

        // Painel e Sensores compartilham a mesma sessão de monitoramento; nas demais telas ela é liberada.
        // O Benchmark mantém a sessão ligada por conta própria (HoldMonitoring) enquanto um teste roda.
        void UpdateSensors() => viewModel.Sensors.SetActive(IsVisible && IsActive && WindowState != WindowState.Minimized
            && (viewModel.CurrentViewModel == viewModel.Sensors || viewModel.CurrentViewModel == viewModel.Dashboard
                || (viewModel.Benchmark is not null && viewModel.CurrentViewModel == viewModel.Benchmark)));
        void UpdateMonitor() => viewModel.ProcessMonitor.SetActive(IsVisible && WindowState != WindowState.Minimized
            && viewModel.CurrentViewModel == viewModel.ProcessMonitor);
        void UpdateGamingBoost() => viewModel.GamingBoost?.SetActive(IsVisible && WindowState != WindowState.Minimized
            && viewModel.CurrentViewModel == viewModel.GamingBoost);
        void UpdateSettingsVisibility()
        {
            var visible = IsVisible && WindowState != WindowState.Minimized;
            if (viewModel.CurrentViewModel == viewModel.Tweaks)
            {
                if (visible) _ = viewModel.Tweaks.OpenAsync();
                else viewModel.Tweaks.SuspendQueries();
            }
            if (viewModel.CurrentViewModel == viewModel.Privacy && viewModel.Privacy?.Page.TracksSession == true)
            {
                if (visible) viewModel.Privacy.Open();
                else viewModel.Privacy.Leave();
            }
        }
        void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason is not (SessionSwitchReason.SessionLogon or SessionSwitchReason.SessionLogoff or
                SessionSwitchReason.ConsoleConnect or SessionSwitchReason.ConsoleDisconnect or
                SessionSwitchReason.RemoteConnect or SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.SessionUnlock)) return;
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (_windowClosed.Task.IsCompleted) return;
                App.Services?.GetService<OptimizationService>()?.InvalidateEnvironment();
                viewModel.Tweaks.InvalidateSessionContext();
                viewModel.Privacy?.InvalidateSessionContext();
            });
        }
        void OnNavigationChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.IsSidebarCollapsed)) ApplySidebarPreference(animate: true);
            if (e.PropertyName == nameof(MainViewModel.CurrentViewModel))
            {
                UpdateSensors();
                UpdateMonitor();
                UpdateGamingBoost();
                OfferDiagnosticsIntro();
                if (viewModel.CurrentViewModel == viewModel.Settings)
                    viewModel.Settings.RefreshWindowsStartup();
            }
        }
        // The page is drawn first. Another window in front, such as the welcome board, keeps the offer for when this one is active again.
        void OfferDiagnosticsIntro()
        {
            if (viewModel.FixMyPcPage is null || viewModel.CurrentViewModel != viewModel.FixMyPcPage || viewModel.Settings.Preferences is not { Settings.DiagnosticsIntroShown: false } settings) return;
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (viewModel.CurrentViewModel != viewModel.FixMyPcPage || !IsVisible || ShutdownPending || ComponentDispatcher.IsThreadModal) return;
                settings.OfferDiagnosticsIntro(shown => FixMyPcIntroWindow.Open(this, shown));
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        viewModel.PropertyChanged += OnNavigationChanged;
        var observeSession = viewModel.Privacy?.Page.TracksSession == true;
        if (observeSession) SystemEvents.SessionSwitch += OnSessionSwitch;
        Deactivated += (_, _) =>
        {
            viewModel.Sensors.SetActive(false);
            CloseNotificationPanel();
        };
        IsVisibleChanged += (_, _) => { UpdateSensors(); UpdateMonitor(); UpdateGamingBoost(); UpdateSettingsVisibility(); };
        StateChanged += (_, _) =>
        {
            if (WindowState != WindowState.Minimized) _lastNonMinimizedWindowState = WindowState;
            UpdateSensors();
            UpdateMonitor();
            UpdateGamingBoost();
            UpdateSettingsVisibility();
        };
        Closed += (_, _) =>
        {
            _windowSource?.RemoveHook(OnWindowMessage);
            _windowSource = null;
            BeginAnimation(SidebarWidthProperty, null);
            viewModel.PropertyChanged -= OnNavigationChanged;
            viewModel.Updates.FailureReviewRequested -= QueueFailureReview;
            if (observeSession) SystemEvents.SessionSwitch -= OnSessionSwitch;
            viewModel.Privacy?.StopReads();
            ReleaseBackgroundResources();
            _shutdownCleanup ??= StopMonitoringAsync(viewModel);
            _windowClosed.TrySetResult();
        };

        // Em janelas baixas a navegação rola: o destino ativo nunca fica escondido atrás do rodapé.
        // Loaded: no Checked a lista ainda não tem layout quando a seleção vem do código.
        MainNavigationScroll.AddHandler(System.Windows.Controls.Primitives.ToggleButton.CheckedEvent,
            new RoutedEventHandler((_, e) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                new Action(() => ((FrameworkElement)e.OriginalSource).BringIntoView()))));

        // Sidebar acompanha a largura; a arte só aparece quando sobra altura para a navegação inteira.
        SizeChanged += (_, e) =>
        {
            OnWindowSizeChangedForSidebar(e.NewSize);
            SetValue(IsUpdateBannerCompactPropertyKey, e.NewSize.Width < 1080);
            BrandTagline.Visibility = e.NewSize.Height < 640 ? Visibility.Collapsed : Visibility.Visible;
            RepositionNotificationPopup();
        };
        LocationChanged += (_, _) => RepositionNotificationPopup();
        PreviewMouseDown += OnWindowPreviewMouseDown;
        PreviewKeyDown += OnWindowPreviewKeyDown;

        SourceInitialized += (_, _) =>
        {
            WindowEffects.Apply(this);
            if (PresentationSource.FromVisual(this) is HwndSource source)
            {
                _windowSource = source;
                source.AddHook(OnWindowMessage);
            }
        };
        Activated += (_, _) =>
        {
            if (ShutdownPending) return;
            UpdateSensors();
            OfferDiagnosticsIntro();
            viewModel.Dashboard.Activation.RefreshOnReturn();
            viewModel.Updates.RefreshInterruptionState();
            viewModel.Privacy?.RefreshAfterNativeSettings();
            viewModel.Tweaks.RefreshAfterNativeSettings();
            if (viewModel.CurrentViewModel == viewModel.Settings)
                viewModel.Settings.RefreshWindowsStartup();
            QueueFailureReview();
        };
        Closing += async (_, e) =>
        {
            var reason = _closeReason;
            if (reason is WindowCloseReason.Application or WindowCloseReason.WindowsSession) return;
            if (_restartingAsAdministrator) { e.Cancel = true; return; }
            if (ShutdownPending && reason != WindowCloseReason.WindDown) { e.Cancel = true; return; }
            if (_shutdownCleanup is { } cleanup)
            {
                e.Cancel = !cleanup.IsCompleted;
                return;
            }
            var plan = CollectShutdownPlan();
            var offerBackground = reason == WindowCloseReason.Window && _createTray is not null && IsVisible;
            var transferred = reason is WindowCloseReason.Update or WindowCloseReason.AdministratorRestart;
            if (transferred || (!offerBackground && CanCloseNormally && !plan.RequiresConfirmation))
            {
                if (transferred) ShutdownAccepted?.Invoke();
                foreach (var operation in plan.Operations) operation.Stop?.Invoke(); // Read-only analyses only.
                ShutdownStarted?.Invoke();
                ReleaseBackgroundResources();
                _shutdownCleanup = StopMonitoringAsync(viewModel);
                if (_shutdownCleanup.IsCompleted) return;
                e.Cancel = true;
                IsEnabled = false;
                await _shutdownCleanup;
                await Dispatcher.InvokeAsync(() => CloseWithReason(WindowCloseReason.WindDown));
                return;
            }
            e.Cancel = true;
            if (_askingAboutClose) return;
            _askingAboutClose = true;
            if (offerBackground || (reason == WindowCloseReason.Tray && IsInBackground))
            {
                // WPF cannot hide or show this Window while it is raising Closing.
                await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Normal);
                if (_backgroundResourcesReleased) { _askingAboutClose = false; return; }
            }
            Task closing;
            try
            {
                if (reason == WindowCloseReason.Tray && plan.RequiresConfirmation) RevealForInteraction();
                closing = AskAndCloseAsync(offerBackground);
            }
            finally { _askingAboutClose = false; }
            await closing;
        };
    }

    private static async Task StopMonitoringAsync(MainViewModel viewModel)
    {
        App.Services?.GetService<DiskHealthViewModel>()?.Stop();
        viewModel.Tweaks.StopQueries();
        try
        {
            await Task.WhenAll(viewModel.Benchmark?.ShutdownAsync() ?? Task.CompletedTask,
                viewModel.Network?.Scanner.ShutdownAsync() ?? Task.CompletedTask,
                App.Services?.GetService<DnsBenchmarkEngine>()?.ShutdownAsync() ?? Task.CompletedTask,
                viewModel.Network?.Diagnostics?.ShutdownAsync() ?? Task.CompletedTask,
                viewModel.Sensors.CloseAsync(), viewModel.ProcessMonitor.CloseAsync(),
                viewModel.GamingBoost?.ShutdownAsync() ?? Task.CompletedTask,
                viewModel.Settings.Advanced?.StopCheckingAsync() ?? Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(15));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("shutdown.monitoring", error, "monitoring shutdown could not complete");
        }
        finally
        {
            var dataDir = App.Services?.GetService<ISettingsService>()?.DataDirectory;
            await Task.Run(() => SessionTempCleanup.CleanCurrentSession(dataDir));
        }
    }

    private async Task RestartAsAdministratorAsync(MainViewModel viewModel)
    {
        if (_restartingAsAdministrator || viewModel.IsAdministrator) return;
        var loc = LocalizationService.Current;
        if (viewModel.Tools?.Power is { IsActive: true } power)
        {
            if (!LocalizedDialog.Confirm(this, loc["Tools.Power.Active"], loc.Format("Tools.Power.Admin", power.ActionText), "Tools.Power.Cancel", symbol: "power")) return;
            power.Cancel();
        }
        bool CanRestart() => CanCloseForUpdate && CanCloseNormally;
        if (!CanRestart())
        {
            LocalizedDialog.Inform(this, loc["Administrator.Required"], loc["Message.WaitForTheOperationBeforeClosing"]);
            return;
        }
            var confirmation = LocalizedDialog.CreateAdministratorConfirmation(this,
                viewModel.Settings.CanSetAlwaysRunAsAdministrator && !viewModel.Settings.AlwaysRunAsAdministrator);
            if (confirmation.ShowDialog() != true) return;
            if (!CanRestart())
            {
                LocalizedDialog.Inform(this, loc["Administrator.Required"], loc["Message.WaitForTheOperationBeforeClosing"]);
                return;
            }
            if (confirmation.RememberAdministratorStartup && !viewModel.Settings.TrySetAlwaysRunAsAdministrator(true))
            {
                LocalizedDialog.Inform(this, loc["Administrator.Restart"], loc["Administrator.PreferenceSaveFailed"], symbol: "failure");
                return;
            }

        _restartingAsAdministrator = true;
        IsEnabled = false;
        AdministratorRestartResult result;
        try { result = await AdministratorRestart.RequestAsync(viewModel.AdministratorReturnPage, CanRestart); }
        finally { IsEnabled = true; _restartingAsAdministrator = false; }

        if (result == AdministratorRestartResult.Transferred) CloseWithReason(WindowCloseReason.AdministratorRestart);
        else if (result == AdministratorRestartResult.Failed)
            LocalizedDialog.Inform(this, loc["Administrator.Required"], loc["Administrator.RestartFailed"], symbol: "failure");
    }

    private void UpdateNotificationPopupMaxHeight()
    {
        var hostHeight = Content is FrameworkElement root && root.ActualHeight > 0 ? root.ActualHeight : ActualHeight;
        var maxScroll = Math.Clamp(hostHeight - 170, 80, 380);
        if (Math.Abs(NotificationListScroll.MaxHeight - maxScroll) > 1)
            NotificationListScroll.MaxHeight = maxScroll;
    }

    private void RepositionNotificationPopup()
    {
        if (!NotificationCenterPopup.IsOpen) return;
        UpdateNotificationPopupMaxHeight();
        var offset = NotificationCenterPopup.HorizontalOffset;
        NotificationCenterPopup.HorizontalOffset = offset + 0.01;
        NotificationCenterPopup.HorizontalOffset = offset;
    }

    private CustomPopupPlacement[] PlaceNotificationPopup(Size popupSize, Size targetSize, Point offset)
    {
        // Anchored to the sidebar bell: expands to the right and upward while clamped inside window bounds (DPI-aware).
        UpdateNotificationPopupMaxHeight();
        var dpi = VisualTreeHelper.GetDpi(this);
        var sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        if (Content is FrameworkElement root && root.ActualWidth > 0 && root.ActualHeight > 0 &&
            NotificationBellButton.IsDescendantOf(root))
        {
            var bellOrigin = NotificationBellButton.TransformToAncestor(root).Transform(new Point(0, 0));
            var rootW = root.ActualWidth * sx;
            var rootH = root.ActualHeight * sy;
            var sidebarRight = SidebarPanel.ActualWidth * sx;
            var marginX = 8 * sx;
            var marginY = 8 * sy;
            var bellX = bellOrigin.X * sx;
            var bellY = bellOrigin.Y * sy;

            var desiredX = Math.Clamp(sidebarRight + marginX, marginX, Math.Max(marginX, rootW - popupSize.Width - marginX));
            var desiredY = Math.Clamp(bellY + targetSize.Height + 6 * sy - popupSize.Height, marginY, Math.Max(marginY, rootH - popupSize.Height - marginY));
            var primary = new Point(desiredX - bellX, desiredY - bellY);
            var fallback = new Point(desiredX - bellX, marginY - bellY);
            return
            [
                new CustomPopupPlacement(primary, PopupPrimaryAxis.Vertical),
                new CustomPopupPlacement(fallback, PopupPrimaryAxis.Horizontal),
            ];
        }

        var horizontalGap = (Model.IsSidebarCollapsed ? 14 : 62) * sx;
        return
        [
            new CustomPopupPlacement(new Point(targetSize.Width + horizontalGap, targetSize.Height - popupSize.Height + 6 * sy), PopupPrimaryAxis.Vertical),
            new CustomPopupPlacement(new Point(targetSize.Width + horizontalGap, 0), PopupPrimaryAxis.Horizontal),
        ];
    }

    private void OnNotificationPopupOpened(object? sender, EventArgs e)
    {
        UpdateNotificationPopupMaxHeight();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
        {
            if (NotificationCenterPopup.IsOpen)
                NotificationPopupRoot.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }));
    }

    private void OnNotificationPopupClosed(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel vm && vm.NotificationCenter.IsOpen)
            vm.NotificationCenter.ClosePanelCommand.Execute(null);
    }

    private void OnNotificationPopupKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        CloseNotificationPanel(restoreBellFocus: true);
        e.Handled = true;
    }

    private void OnNotificationCloseClick(object sender, RoutedEventArgs e) =>
        CloseNotificationPanel(restoreBellFocus: true);

    private void OnWindowPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not MainViewModel vm || !vm.NotificationCenter.IsOpen) return;
        if (e.OriginalSource is DependencyObject source &&
            (ReferenceEquals(source, NotificationBellButton) || NotificationBellButton.IsAncestorOf(source) ||
             ReferenceEquals(source, NotificationPopupRoot) || NotificationPopupRoot.IsAncestorOf(source))) return;
        CloseNotificationPanel();
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || DataContext is not MainViewModel vm || !vm.NotificationCenter.IsOpen) return;
        CloseNotificationPanel(restoreBellFocus: true);
        e.Handled = true;
    }

    private void CloseNotificationPanel(bool restoreBellFocus = false)
    {
        if (DataContext is MainViewModel vm && vm.NotificationCenter.IsOpen)
            vm.NotificationCenter.ClosePanelCommand.Execute(null);
        if (restoreBellFocus)
            NotificationBellButton.Focus();
    }

    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg is 0x00A1 or 0x00A3 or 0x00A4 or 0x00A7)
            CloseNotificationPanel();
        return IntPtr.Zero;
    }
}
