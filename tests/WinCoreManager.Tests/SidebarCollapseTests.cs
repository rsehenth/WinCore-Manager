using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>Stable 1.0.0, Etapa 04: menu lateral recolhível (layout e preferência; sem recriar páginas).</summary>
public sealed partial class StartupPresentationTests
{
    private static MainWindow SidebarWindow(MainViewModel vm, double width = 1280)
    {
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0, Width = width, Height = 820 };
        window.Show();
        return window;
    }

    private static double SidebarWidthOf(MainWindow window) => ((Grid)window.Content).ColumnDefinitions[0].ActualWidth;

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 100 && !condition(); attempt++)
            await Task.Delay(20);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static void Invoke(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();

    private static async Task SettleSidebarAsync(MainWindow window, double width) =>
        await WaitUntilAsync(() =>
        {
            window.UpdateLayout();
            // A largura chega um quadro antes do fim da transição: espera também o estado de apresentação final.
            var collapsed = Sidebar.GetIsCollapsed((Border)window.FindName("SidebarPanel"));
            return Math.Abs(SidebarWidthOf(window) - width) < 0.6 && collapsed == (width == MainWindow.CollapsedSidebarWidth);
        });

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, "Recolher menu.", "Expandir menu.")]
    [InlineData("en-US", AppTheme.Light, "Collapse sidebar.", "Expand sidebar.")]
    public Task Sidebar_collapses_and_expands_without_recreating_pages(string language, AppTheme theme, string collapseText,
        string expandText) => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply(language);
        ThemeResources.Install(Application.Current.Resources, theme);
        var screens = new ScreenFixture();
        var vm = screens.CreateMain();
        var window = SidebarWindow(vm);
        try
        {
            vm.WindowsSettings.Section = WindowsSettingsSection.System;
            var tweaks = vm.NavItems.Single(item => item.ViewModel == vm.WindowsSettings);
            tweaks.IsSelected = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var page = Assert.Single(Descendants<TweaksPage>(window));
            var toggle = Assert.IsType<Button>(window.FindName("SidebarToggle"));
            var panel = Assert.IsType<Border>(window.FindName("SidebarPanel"));
            var nav = Descendants<RadioButton>(panel).First(button => ReferenceEquals(button.DataContext, tweaks));
            var contentBefore = ((Grid)window.Content).ColumnDefinitions[1].ActualWidth;

            // Expandido: identidade e rodapé como antes; hambúrguer com a dica de recolher.
            var expanded = SidebarWidthOf(window);
            Assert.Contains(expanded, new[] { 212d, 248d, 280d });
            Assert.False(Sidebar.GetIsCollapsed(panel));
            Assert.Equal(collapseText, toggle.ToolTip);
            Assert.Equal(collapseText, System.Windows.Automation.AutomationProperties.GetName(toggle));
            Assert.Null(nav.ToolTip);
            Assert.Equal(Visibility.Visible, Assert.IsType<StackPanel>(window.FindName("BrandText")).Visibility);
            Assert.True(Assert.IsType<TextBlock>(window.FindName("VersionLabel")).IsVisible);
            Assert.True(Assert.IsType<TextBlock>(window.FindName("AdministratorModeLabel")).IsVisible);
            Assert.Equal(Visibility.Collapsed, Assert.IsType<Border>(window.FindName("ModeBadge")).Visibility);
            Assert.Equal(Visibility.Visible, LabelOf(nav).Visibility);

            Invoke(toggle);
            await SettleSidebarAsync(window, MainWindow.CollapsedSidebarWidth);

            Assert.True(vm.IsSidebarCollapsed);
            Assert.True(screens.Settings.Settings.SidebarCollapsed);
            Assert.True(Sidebar.GetIsCollapsed(panel));
            Assert.Equal(expandText, toggle.ToolTip);
            Assert.Equal(expandText, System.Windows.Automation.AutomationProperties.GetName(toggle));
            Assert.Equal(nav.Content, Assert.IsType<string>(nav.ToolTip));
            Assert.False(string.IsNullOrWhiteSpace((string)nav.Content));
            Assert.Equal(Visibility.Collapsed, LabelOf(nav).Visibility);
            Assert.Equal(Visibility.Collapsed, Assert.IsType<StackPanel>(window.FindName("BrandText")).Visibility);
            Assert.False(Assert.IsType<TextBlock>(window.FindName("VersionLabel")).IsVisible);
            Assert.False(Assert.IsType<TextBlock>(window.FindName("AdministratorModeLabel")).IsVisible);
            Assert.Equal(Visibility.Visible, Assert.IsType<Border>(window.FindName("ModeBadge")).Visibility);
            Assert.Equal(Visibility.Collapsed, Assert.IsType<Image>(window.FindName("SidebarArt")).Visibility);
            // A largura liberada vai para o conteúdo; nenhum vazio sobra.
            var contentAfter = ((Grid)window.Content).ColumnDefinitions[1].ActualWidth;
            Assert.Equal(contentBefore + expanded - MainWindow.CollapsedSidebarWidth, contentAfter, 1);
            // Mesmos objetos: nada foi recriado nem reiniciado.
            Assert.Same(vm.WindowsSettings, vm.CurrentViewModel);
            Assert.Same(page, Assert.Single(Descendants<TweaksPage>(window)));
            Assert.Same(toggle, window.FindName("SidebarToggle"));

            Invoke(toggle);
            await SettleSidebarAsync(window, expanded);

            Assert.False(vm.IsSidebarCollapsed);
            Assert.False(screens.Settings.Settings.SidebarCollapsed);
            Assert.False(Sidebar.GetIsCollapsed(panel));
            Assert.Equal(collapseText, toggle.ToolTip);
            Assert.Null(nav.ToolTip);
            Assert.Equal(Visibility.Visible, LabelOf(nav).Visibility);
            Assert.Equal(contentBefore, ((Grid)window.Content).ColumnDefinitions[1].ActualWidth, 1);
            Assert.Same(page, Assert.Single(Descendants<TweaksPage>(window)));
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task First_window_shows_the_whole_menu_or_fills_the_work_area_and_small_windows_scroll(bool collapsed) => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply("pt-BR");
        var screens = new ScreenFixture();
        screens.Settings.Settings.SidebarCollapsed = collapsed;
        var window = new MainWindow(screens.CreateMain()) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        window.Show();
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var menu = Assert.IsType<ScrollViewer>(window.FindName("MainNavigationScroll"));
            var area = WindowPlacement.WorkArea(window)!.Value;
            var limit = area.Height / VisualTreeHelper.GetDpi(window).DpiScaleY;
            Assert.True(window.ActualHeight <= limit + 1, $"{window.ActualHeight} > {limit}");
            Assert.True(menu.ScrollableHeight == 0 || window.ActualHeight >= limit - 1,
                $"{menu.ScrollableHeight} px hidden at {window.ActualHeight} of {limit}");

            window.Height = window.MinHeight;
            window.UpdateLayout();
            Assert.True(menu.ScrollableHeight > 0);
            Assert.Equal(Visibility.Visible, menu.ComputedVerticalScrollBarVisibility);
            menu.ScrollToEnd();
            window.UpdateLayout();
            var last = Descendants<RadioButton>(menu).Last();
            var bounds = last.TransformToAncestor(menu).TransformBounds(new Rect(last.RenderSize));
            Assert.True(bounds.Top >= 0 && bounds.Bottom <= menu.ActualHeight + 1, $"{bounds} outside {menu.ActualHeight}");
        }
        finally { window.Close(); }
    });

    private static FrameworkElement LabelOf(RadioButton button)
    {
        button.ApplyTemplate();
        return (FrameworkElement)button.Template.FindName("label", button);
    }

    [Fact]
    public Task Collapsed_sidebar_navigates_by_mouse_and_keyboard_and_keeps_the_footer_reachable() => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply("pt-BR");
        var screens = new ScreenFixture();
        screens.Settings.Settings.SidebarCollapsed = true;
        var vm = screens.CreateMain();
        var window = SidebarWindow(vm);
        try
        {
            window.UpdateLayout();
            Assert.True(vm.IsSidebarCollapsed);
            // Inicia recolhido sem animação nem faixa vazia.
            Assert.Equal(MainWindow.CollapsedSidebarWidth, SidebarWidthOf(window));
            var panel = Assert.IsType<Border>(window.FindName("SidebarPanel"));
            Assert.True(Sidebar.GetIsCollapsed(panel));
            Assert.True(screens.Settings.Settings.SidebarCollapsed);

            var buttons = Descendants<RadioButton>(panel).ToList();
            Assert.Equal(vm.NavItems.Count + 1, buttons.Count);
            foreach (var button in buttons)
            {
                Assert.True(button.IsVisible);
                Assert.False(string.IsNullOrWhiteSpace(System.Windows.Automation.AutomationProperties.GetName(button)));
                Assert.False(string.IsNullOrWhiteSpace(button.ToolTip as string));
                Assert.Equal(Visibility.Collapsed, LabelOf(button).Visibility);
            }
            // O ícone continua centralizado na faixa de 72 px.
            var plate = (FrameworkElement)buttons[0].Template.FindName("plate", buttons[0]);
            var center = plate.TranslatePoint(new Point(plate.ActualWidth / 2, 0), panel).X;
            Assert.InRange(center, 35.4, 36.6);

            var history = vm.NavItems.Single(item => item.ViewModel == vm.History);
            var target = buttons.Single(button => ReferenceEquals(button.DataContext, history));
            var peer = new RadioButtonAutomationPeer(target);
            ((ISelectionItemProvider)peer.GetPattern(PatternInterface.SelectionItem)!).Select();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Same(vm.History, vm.CurrentViewModel);
            Assert.True(history.IsSelected);

            // Foco e teclado: o botão do rodapé é uma parada de tabulação e continua único.
            var toggle = Assert.IsType<Button>(window.FindName("SidebarToggle"));
            Assert.True(toggle.IsTabStop && toggle.IsVisible && toggle.Focusable);
            FocusManager.SetFocusedElement(window, toggle);
            Invoke(toggle);
            await SettleSidebarAsync(window, window.ActualWidth < 1000 ? 212 : window.ActualWidth < 1440 ? 248 : 280);
            Assert.Same(toggle, FocusManager.GetFocusedElement(window));
            Assert.Same(vm.History, vm.CurrentViewModel);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Pressing_and_dragging_off_a_nav_item_leaves_no_focus_ring_but_keyboard_focus_shows_it(bool collapsed) =>
        WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply("pt-BR");
        var screens = new ScreenFixture();
        screens.Settings.Settings.SidebarCollapsed = collapsed;
        var vm = screens.CreateMain();
        var window = SidebarWindow(vm);
        try
        {
            window.UpdateLayout();
            var panel = Assert.IsType<Border>(window.FindName("SidebarPanel"));
            var buttons = Descendants<RadioButton>(panel).ToList();
            var selected = buttons.Single(button => button.IsChecked == true);
            var pressed = buttons.Last(button => button.IsChecked != true);
            // The last input device decides like WPF's own focus visual; synthetic events do not update it.
            var device = typeof(InputManager).GetProperty(nameof(InputManager.MostRecentInputDevice))!;
            var previous = InputManager.Current.MostRecentInputDevice;
            try
            {
                // Mouse down, then focus, then the press is cancelled by dragging away: no click and no ring.
                device.SetValue(InputManager.Current, Mouse.PrimaryDevice);
                pressed.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
                pressed.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, pressed) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
                Assert.False(Sidebar.GetIsFocusCueVisible(pressed));
                Assert.NotEqual(true, pressed.IsChecked);
                Assert.True(selected.IsChecked);
                pressed.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, pressed, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });

                // Returning with a mouse click restores focus without a ring as well.
                pressed.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, pressed) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
                Assert.False(Sidebar.GetIsFocusCueVisible(pressed));
                pressed.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, pressed, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });

                // Real keyboard navigation keeps the visible focus cue.
                device.SetValue(InputManager.Current, Keyboard.PrimaryDevice);
                pressed.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, pressed) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
                Assert.True(Sidebar.GetIsFocusCueVisible(pressed));
                pressed.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, pressed, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
                Assert.False(Sidebar.GetIsFocusCueVisible(pressed));
            }
            finally { device.SetValue(InputManager.Current, previous); }
            await Task.CompletedTask;
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(420)] // janela mínima: a navegação não cabe e rolaria
    public Task Collapsed_icons_are_never_clipped_even_when_the_navigation_scrolls(double height) => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply("pt-BR");
        var screens = new ScreenFixture();
        screens.Settings.Settings.SidebarCollapsed = true;
        var vm = screens.CreateMain();
        var window = SidebarWindow(vm);
        try
        {
            window.Height = height;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var panel = Assert.IsType<Border>(window.FindName("SidebarPanel"));
            var scroll = Assert.IsType<ScrollViewer>(window.FindName("MainNavigationScroll"));
            // A barra sobrepõe a margem dos itens: indica que há mais menu sem tirar largura dos botões (71 px úteis).
            Assert.Equal(Visibility.Visible, scroll.ComputedVerticalScrollBarVisibility);
            Assert.Equal(MainWindow.CollapsedSidebarWidth - 1, scroll.ViewportWidth, 1);
            foreach (var button in Descendants<RadioButton>(panel))
            {
                var plate = (FrameworkElement)button.Template.FindName("plate", button);
                var content = (FrameworkElement)button.Template.FindName("content", button);
                // O ícone cabe na área do botão: nada de ColumnDefinition/margem comendo a placa.
                Assert.True(content.ActualWidth >= plate.ActualWidth, $"{button.Content}: {content.ActualWidth} < {plate.ActualWidth}");
                var origin = plate.TranslatePoint(new Point(0, 0), button);
                Assert.True(origin.X >= 0 && origin.X + plate.ActualWidth <= button.ActualWidth, $"{button.Content} clipped horizontally");
                Assert.Equal(button.ActualWidth, Math.Round(button.ActualWidth)); // sem largura fracionária estreitando o botão
            }
            // Os botões vizinhos têm o mesmo eixo: o rodapé fica alinhado com a lista.
            var axes = Descendants<RadioButton>(panel).Select(button =>
            {
                var plate = (FrameworkElement)button.Template.FindName("plate", button);
                return Math.Round(plate.TranslatePoint(new Point(plate.ActualWidth / 2, 0), panel).X, 1);
            }).Distinct().ToList();
            Assert.Single(axes);

            // A lista rolável nunca invade o rodapé, mesmo na altura mínima (420 px).
            var footer = Assert.IsType<Grid>(window.FindName("SidebarFooter"));
            var scrollBottom = scroll.TranslatePoint(new Point(0, scroll.ActualHeight), panel).Y;
            var footerTop = footer.TranslatePoint(new Point(0, 0), panel).Y;
            Assert.True(scrollBottom <= footerTop + 0.5, $"Nav scroll ({scrollBottom}) overlapped footer ({footerTop}) at height {height}.");
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Collapsed_sidebar_keeps_settings_fully_visible_above_footer_at_1280x820() => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply("en-US");
        var screens = new ScreenFixture();
        screens.Settings.Settings.SidebarCollapsed = true;
        var vm = screens.CreateMain();
        var window = SidebarWindow(vm, 1280);
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var panel = Assert.IsType<Border>(window.FindName("SidebarPanel"));
            var scroll = Assert.IsType<ScrollViewer>(window.FindName("MainNavigationScroll"));
            var footer = Assert.IsType<Grid>(window.FindName("SidebarFooter"));
            var settingsItem = vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm.Settings));
            var settingsButton = Descendants<RadioButton>(scroll).Single(b => ReferenceEquals(b.DataContext, settingsItem));

            var settingsBottom = settingsButton.TranslatePoint(new Point(0, settingsButton.ActualHeight), panel).Y;
            var scrollBottom = scroll.TranslatePoint(new Point(0, scroll.ActualHeight), panel).Y;
            var footerTop = footer.TranslatePoint(new Point(0, 0), panel).Y;

            Assert.True(settingsBottom <= scrollBottom + 0.5, $"Settings ({settingsBottom}) clipped by scroll ({scrollBottom}) at 1280x820.");
            Assert.True(scrollBottom <= footerTop + 0.5, $"Scroll ({scrollBottom}) overlapped footer ({footerTop}) at 1280x820.");
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Rapid_toggles_and_resizing_end_in_a_consistent_state() => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply("en-US");
        var screens = new ScreenFixture();
        var vm = screens.CreateMain();
        var window = SidebarWindow(vm);
        try
        {
            var dashboard = vm.CurrentViewModel;
            var toggle = Assert.IsType<Button>(window.FindName("SidebarToggle"));
            var panel = Assert.IsType<Border>(window.FindName("SidebarPanel"));
            for (var count = 0; count < 7; count++) Invoke(toggle); // ímpar: termina recolhido
            await SettleSidebarAsync(window, MainWindow.CollapsedSidebarWidth);
            Assert.True(vm.IsSidebarCollapsed);
            Assert.True(Sidebar.GetIsCollapsed(panel));

            // Recolhido, a largura da janela não reabre a faixa.
            window.Width = 1600;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            Assert.Equal(MainWindow.CollapsedSidebarWidth, SidebarWidthOf(window));

            Invoke(toggle);
            await SettleSidebarAsync(window, 280); // ≥ 1440 px usa a faixa larga
            Assert.False(Sidebar.GetIsCollapsed(panel));

            window.Width = 900;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            Assert.Equal(212, SidebarWidthOf(window));
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            Invoke(toggle);
            await SettleSidebarAsync(window, MainWindow.CollapsedSidebarWidth);
            Assert.Same(dashboard, vm.CurrentViewModel);
            Assert.Single(Descendants<DashboardPage>(window));
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Collapsed_preference_survives_a_new_view_model_and_a_failed_save_never_undoes_the_gesture() => WpfTestThread.Run(() =>
    {
        var screens = new ScreenFixture();
        var vm = screens.CreateMain();
        Assert.False(vm.IsSidebarCollapsed); // novo usuário: expandido
        vm.ToggleSidebarCommand.Execute(null);
        Assert.True(screens.Settings.Settings.SidebarCollapsed);
        Assert.True(screens.CreateMain().IsSidebarCollapsed);

        var failing = new FailingSettings();
        var viewSettings = new SettingsViewModel(failing, new FakeHistoryService(), new OfflineWinGet(), null, null,
            new SelfUpdateViewModel(failing, NoReleaseChecks, GitHubReleases.InstalledVersion, failing.DataDirectory));
        var other = screens.CreateMain(viewSettings: viewSettings);
        other.ToggleSidebarCommand.Execute(null);
        Assert.True(other.IsSidebarCollapsed);
        Assert.Equal(1, failing.SaveAttempts);
        Assert.True(failing.Settings.SidebarCollapsed);
        return Task.CompletedTask;
    });

    private sealed class FailingSettings : ISettingsService
    {
        public AppSettings Settings { get; } = new();
        public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"));
        public string HistoryDatabasePath => Path.Combine(DataDirectory, "history.db");
        public int SaveAttempts { get; private set; }
        public void Save()
        {
            SaveAttempts++;
            throw new IOException("disk is read-only");
        }
    }
}

/// <summary>Persistência real em settings.json: configurações antigas e valores inválidos.</summary>
public partial class SplashTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wincore-sidebar-settings-").FullName;
    private string Executable => Path.Combine(_root, "application");
    private string LocalData => Path.Combine(_root, "data");

    private SettingsService Open() => new(Executable, LocalData);

    private void Write(string json)
    {
        Directory.CreateDirectory(LocalData);
        File.WriteAllText(Path.Combine(LocalData, "settings.json"), json);
    }

    [Fact]
    public void New_users_and_old_files_without_the_property_start_expanded() =>
        Assert.False(Open().Settings.SidebarCollapsed);

    [Fact]
    public void Old_settings_keep_working_and_gain_the_default()
    {
        Write("""{"Theme":"Dark","Language":"en-US","HistoryRetentionDays":30,"HardwareFullList":true}""");
        var settings = Open().Settings;
        Assert.False(settings.SidebarCollapsed);
        Assert.Equal("Dark", settings.Theme);
        Assert.Equal(30, settings.HistoryRetentionDays);
        Assert.True(settings.HardwareFullList);
    }

    [Fact]
    public void Preference_round_trips_and_does_not_disturb_other_values()
    {
        var first = Open();
        first.Settings.Theme = "Light";
        first.Settings.SidebarCollapsed = true;
        first.Save();
        var second = Open().Settings;
        Assert.True(second.SidebarCollapsed);
        Assert.Equal("Light", second.Theme);
        // Uma atualização que regrava o arquivo preserva a escolha.
        var third = Open();
        third.Settings.WidgetAlwaysOnTop = true;
        third.Save();
        Assert.True(Open().Settings.SidebarCollapsed);
    }

    [Theory]
    [InlineData("\"yes\"")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("{}")]
    public void Invalid_values_are_ignored_without_dropping_other_preferences(string value)
    {
        Write($$"""{"SidebarCollapsed":{{value}},"Theme":"Dark"}""");
        var service = Open();
        Assert.False(service.Settings.SidebarCollapsed);
        Assert.Equal("Dark", service.Settings.Theme);
        Assert.Null(service.LoadProblem);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { /* temp dir of this test only */ }
    }
}
