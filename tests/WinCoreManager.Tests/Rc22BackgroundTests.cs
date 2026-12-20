using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class StartupPresentationTests
{
    [Fact]
    public Task Rc22_background_minimize_cancel_keyboard_close_and_restore_use_the_same_window() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var window = fixture.Window;
        var tray = new FakeTray();
        var creations = 0;
        var requests = 0;
        window.EnableBackground(() => { creations++; return tray; });
        window.ChooseWindowCloseAction = _ => { requests++; return ShutdownPlan.Keep; };
        window.Show();
        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            _ = SendWindowCommand(handle, 0x0112, 0xF020, 0); // SC_MINIMIZE
            Assert.Equal(WindowState.Minimized, window.WindowState);
            Assert.True(window.ShowInTaskbar);
            Assert.Equal(0, requests + creations);
            window.WindowState = WindowState.Normal;
            window.Close();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(1, requests);
            Assert.True(window.IsVisible && window.ShowInTaskbar && !window.IsInBackground);

            fixture.Main.OpenSensors();
            var page = fixture.Main.CurrentViewModel;
            window.ChooseWindowCloseAction = _ => ShutdownPlan.RunInBackground;
            _ = SendWindowCommand(handle, 0x0112, 0xF060, -1); // Keyboard SC_CLOSE (Alt+F4 route).
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(window.IsInBackground);
            Assert.False(window.IsVisible || window.ShowInTaskbar);
            Assert.Equal(1, tray.Registrations);
            Assert.Equal(1, tray.Notifications); // The fixture does not display a notification.
            window.ExecuteTrayCommand(TrayCommand.Open);
            Assert.True(window.IsVisible && window.ShowInTaskbar);
            Assert.Equal(handle, new WindowInteropHelper(window).Handle);
            Assert.Same(page, fixture.Main.CurrentViewModel);

            window.Close();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.ExecuteTrayCommand(TrayCommand.Settings);
            Assert.True(window.IsVisible);
            Assert.Same(fixture.Main.Settings, fixture.Main.CurrentViewModel);
            Assert.Equal(1, creations);

            var closed = ClosedSignal(window);
            window.ChooseWindowCloseAction = _ => throw new InvalidOperationException("Tray exit offered background.");
            window.ExecuteTrayCommand(TrayCommand.Exit);
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, tray.Disposals);
        }
        finally { CloseFixtureWindow(window); }
    });

    [Fact]
    public Task Rc22_tray_registration_failure_leaves_the_main_window_accessible() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var window = fixture.Window;
        var tray = new FakeTray { Available = false };
        window.EnableBackground(() => tray);
        window.ChooseWindowCloseAction = plan =>
        {
            _ = window.Dispatcher.InvokeAsync(() =>
                Application.Current.Windows.OfType<LocalizedDialog>().Single(dialog => ReferenceEquals(dialog.Owner, window)).Close(),
                DispatcherPriority.ApplicationIdle);
            return ShutdownPlan.RunInBackground;
        };
        window.Show();
        try
        {
            window.Close();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(window.IsVisible && window.ShowInTaskbar && !window.IsInBackground);
            Assert.Equal(0, tray.Notifications);
            Assert.Equal(1, tray.Disposals);
        }
        finally { CloseFixtureWindow(window); }
    });

    [Theory]
    [InlineData("pt-BR", "Abrir o WinCore Manager", "Ativar Widget de monitoramento", "Desativar Widget de monitoramento", "Configurações", "Fechar WinCore Manager")]
    [InlineData("en-US", "Open WinCore Manager", "Enable monitoring Widget", "Disable monitoring Widget", "Settings", "Exit WinCore Manager")]
    public Task Rc22_tray_menu_labels_match_the_language_and_widget_state(string language, string open, string enable,
        string disable, string settings, string exit) => WpfTestThread.Run(() =>
    {
        var loc = LocalizationService.Current;
        loc.Apply(language);
        Assert.Equal(open, loc[SystemTray.MenuLabel(TrayCommand.Open, false)]);
        Assert.Equal(enable, loc[SystemTray.MenuLabel(TrayCommand.ToggleWidget, false)]);
        Assert.Equal(disable, loc[SystemTray.MenuLabel(TrayCommand.ToggleWidget, true)]);
        Assert.Equal(settings, loc[SystemTray.MenuLabel(TrayCommand.Settings, true)]);
        Assert.Equal(exit, loc[SystemTray.MenuLabel(TrayCommand.Exit, true)]);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Rc22_widget_closes_independently_and_authorized_update_releases_both_windows_and_tray() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var main = fixture.Window;
        var settings = fixture.Main.Settings;
        var tray = new FakeTray();
        main.EnableBackground(() => tray);
        main.Show();
        try
        {
            Assert.False(settings.WidgetActive);
            main.ExecuteTrayCommand(TrayCommand.ToggleWidget);
            var first = Assert.Single(Application.Current.Windows.OfType<MonitoringWidget>());
            Assert.True(settings.WidgetActive);
            Assert.False(first.ShowInTaskbar || first.ShowActivated);
            first.Close();
            Assert.False(settings.WidgetActive);
            Assert.True(main.IsVisible);

            main.ChooseWindowCloseAction = _ => ShutdownPlan.RunInBackground;
            main.Close();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            main.ExecuteTrayCommand(TrayCommand.ToggleWidget);
            var widget = Assert.Single(Application.Current.Windows.OfType<MonitoringWidget>());
            settings.WidgetOpacity = 66;
            Assert.Equal(.66, widget.SurfaceOpacity, 3);
            Assert.Equal(1, widget.Opacity);
            // The window never asks for more height than the monitor work area offers; cards scroll instead.
            Assert.True(widget.MaxHeight is > 0 and < double.PositiveInfinity);
            Assert.True(widget.ActualHeight <= widget.MaxHeight + 1);
            // The header button names the action it offers and flips the skin with the Settings selector's own path.
            var themeAction = System.Windows.Automation.AutomationProperties.GetName(widget.ThemeButton);
            var themeBefore = settings.SelectedThemeOption.Theme;
            widget.ThemeButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.NotEqual(themeBefore, settings.SelectedThemeOption.Theme);
            Assert.NotEqual(themeAction, System.Windows.Automation.AutomationProperties.GetName(widget.ThemeButton));
            widget.ThemeButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.Equal(themeBefore, settings.SelectedThemeOption.Theme);
            Assert.Equal(themeAction, System.Windows.Automation.AutomationProperties.GetName(widget.ThemeButton));
            main.ExecuteTrayCommand(TrayCommand.Open);
            Assert.Same(widget, Assert.Single(Application.Current.Windows.OfType<MonitoringWidget>()));
            var closed = ClosedSignal(main);
            main.ChooseWindowCloseAction = _ => throw new InvalidOperationException("Authorized updater asked to close.");
            main.ChooseCloseAction = _ => throw new InvalidOperationException("Authorized updater asked about operations.");
            await main.CloseForUpdateAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(settings.WidgetActive);
            Assert.Empty(Application.Current.Windows.OfType<MonitoringWidget>());
            Assert.Equal(1, tray.Disposals);
        }
        finally { CloseFixtureWindow(main); }
    });

    [Fact]
    public Task Rc22_closed_widgets_become_collectible_without_forcing_their_release() => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var main = fixture.Window;
        var settings = fixture.Main.Settings;
        main.EnableBackground(() => new FakeTray());
        main.Show();
        try
        {
            var references = new List<WeakReference>();
            for (var cycle = 0; cycle < 6; cycle++)
            {
                references.Add(OpenAndCloseWidget(settings));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            }
            for (var pass = 0; pass < 3; pass++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            }
            Assert.Equal(0, references.Count(reference => reference.IsAlive));
        }
        finally { CloseFixtureWindow(main); }
    });

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference OpenAndCloseWidget(WinCoreManager.ViewModels.SettingsViewModel settings)
    {
        settings.ToggleWidgetCommand.Execute(null);
        var reference = new WeakReference(Application.Current.Windows.OfType<MonitoringWidget>().Single());
        settings.CloseWidget();
        return reference;
    }

    [Fact]
    public Task Rc22_background_preserves_the_s1_confirmation_and_reservation() => WpfTestThread.Run(async () =>
    {
        var (fixture, update) = await Rc22QueueWithScheduleAsync();
        var window = fixture.Window;
        var uninstallers = fixture.Main.Uninstallers;
        var tray = new FakeTray();
        window.EnableBackground(() => tray);
        window.ChooseWindowCloseAction = plan =>
        {
            Assert.Equal(EditorName, plan.ScheduledUninstall);
            return ShutdownPlan.RunInBackground;
        };
        window.Show();
        try
        {
            window.Close();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(window.IsInBackground && uninstallers.HasScheduledUninstall);
            Assert.False(window.ShutdownPending || fixture.Token("update").IsCancellationRequested);
            fixture.Release("update");
            await update;
            await fixture.WaitForAsync("uninstall");
            Assert.True(window.IsInBackground && fixture.Main.Updates.HasExternalReservation);
            Assert.False(uninstallers.HasScheduledUninstall);
            fixture.Release("uninstall");
            await uninstallers.ScheduledStart;
            // The queue can finish before its receipt reconciliation releases the close guard.
            using var idleTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            while (!window.CanCloseNormally || window.CollectShutdownPlan().RequiresConfirmation)
                await Task.Delay(25, idleTimeout.Token);
            var closed = ClosedSignal(window);
            window.ExecuteTrayCommand(TrayCommand.Exit);
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            fixture.ReleaseAll();
            await update;
            await uninstallers.ScheduledStart;
            CloseFixtureWindow(window);
        }
    });

    [Fact]
    public Task Rc22_close_dialog_keeps_critical_exit_disabled_and_uses_a_single_confirmation() => WpfTestThread.Run(() =>
    {
        var operation = new ShutdownOperation("critical", "Message.Maintenance", "fixture", ShutdownBehavior.Critical, () => true);
        var blocked = true;
        var dialog = new ShutdownDialog(null, () => blocked ? new([operation]) : new([]), () => true);
        try
        {
            var actions = Assert.IsType<WrapPanel>(dialog.FindName("Actions"));
            var buttons = actions.Children.OfType<Button>().ToArray();
            Assert.Equal([L("Tray.RunInBackground"), L("Tray.ExitCompletely"), L("Shutdown.ReturnToApp")],
                buttons.Select(button => (string)button.Content));
            Assert.True(buttons[0].IsEnabled && !buttons[1].IsEnabled && buttons[2].IsCancel);
            blocked = false;
            dialog.Refresh();
            Assert.True(actions.Children.OfType<Button>().ElementAt(1).IsEnabled);
        }
        finally { dialog.Close(); }
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(null, true)]
    [InlineData(ShutdownPlan.Keep, true)]
    [InlineData(ShutdownPlan.RunInBackground, true)]
    [InlineData(ShutdownPlan.Close, false)]
    public Task Always_close_is_saved_only_after_confirming_a_full_exit(string? choice, bool expected) => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var window = fixture.Window;
        var tray = new FakeTray();
        window.EnableBackground(() => tray);
        window.Show();
        try
        {
            Assert.True(fixture.Main.Settings.AskBeforeClosing);
            var clicked = false;
            _ = window.Dispatcher.InvokeAsync(() =>
            {
                var dialog = Assert.Single(window.OwnedWindows.OfType<ShutdownDialog>());
                Assert.False(dialog.AlwaysClose.IsChecked);
                dialog.AlwaysClose.IsChecked = true;
                clicked = true;
                if (choice is null) dialog.Close();
                else dialog.Choose(choice);
            }, DispatcherPriority.ApplicationIdle);
            window.Close();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(clicked);
            Assert.Equal(expected, fixture.Main.Settings.AskBeforeClosing);
            Assert.Equal(choice == ShutdownPlan.RunInBackground, window.IsInBackground);
        }
        finally { CloseFixtureWindow(window); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Disabling_the_question_closes_through_both_window_routes(bool keyboard) => WpfTestThread.Run(async () =>
    {
        var fixture = await ConcurrentModules.CreateAsync();
        var window = fixture.Window;
        var tray = new FakeTray();
        window.EnableBackground(() => tray);
        var questions = 0;
        window.ChooseWindowCloseAction = _ => { questions++; return ShutdownPlan.Keep; };
        fixture.Main.Settings.AskBeforeClosing = false;
        window.Show();
        try
        {
            var closed = ClosedSignal(window);
            if (keyboard) SendWindowCommand(new WindowInteropHelper(window).Handle, 0x0112, 0xF060, -1);
            else window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(4));
            Assert.Equal(0, questions);
            Assert.Equal(0, tray.Registrations);
        }
        finally { CloseFixtureWindow(window); }
    });

    private static void CloseFixtureWindow(MainWindow window)
    {
        if (new WindowInteropHelper(window).Handle == 0) return;
        window.PrepareApplicationShutdown(WindowCloseReason.Application);
        window.Close();
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW", ExactSpelling = true)]
    private static extern nint SendWindowCommand(nint hwnd, int message, nint wParam, nint lParam);

    private sealed class FakeTray : ISystemTray
    {
        private bool _registered, _notified;
        internal bool Available { get; init; } = true;
        internal int Registrations { get; private set; }
        internal int Notifications { get; private set; }
        internal int Disposals { get; private set; }
        public bool TryRegister()
        {
            if (!_registered) Registrations++;
            return _registered = Available;
        }
        public void RequestBackgroundNotification()
        {
            if (_notified) return;
            _notified = true;
            Notifications++;
        }
        public void Dispose() => Disposals++;
    }
}
