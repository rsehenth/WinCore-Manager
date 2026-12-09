using System.ComponentModel;
using System.Windows;
using WinCoreManager.Localization;
using WinCoreManager.Services;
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
    internal bool IsInBackground => _inBackground;
    internal Func<ShutdownPlan, string?>? ChooseWindowCloseAction { get; set; }

    internal void EnableBackground(Func<ISystemTray>? createTray = null) =>
        _createTray = createTray ?? (() => new SystemTray(this, () => Model.Settings.WidgetActive,
            ExecuteTrayCommand, RestoreFromBackground));

    private MainViewModel Model => (MainViewModel)DataContext;

    private bool CanRunInBackground => !UpdateSessionPending && (!ShutdownPending || Model.Updates.CanCloseWithoutWaiting) && IsEnabled &&
        Model.Benchmark?.IsBusy != true && !OwnedWindows.OfType<Window>().Any(window => window.IsVisible && window is not ShutdownDialog);

    private bool TryRunInBackground()
    {
        if (_createTray is null || !CanRunInBackground) return false;
        try
        {
            _tray ??= _createTray();
            if (_tray.TryRegister())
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
            _tray?.Dispose();
            _tray = null;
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

    internal void ExecuteTrayCommand(TrayCommand command)
    {
        if (_backgroundResourcesReleased || !IsEnabled || _askingAboutClose) return;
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
        try { (DataContext as MainViewModel)?.Settings.CloseWidget(); }
        finally
        {
            _tray?.Dispose();
            _tray = null;
        }
    }
}
