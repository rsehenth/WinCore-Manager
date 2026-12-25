using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

internal partial class MonitoringWidget : Window
{
    private readonly WidgetTelemetry _telemetry = new();
    private readonly DispatcherTimer _watchdog;
    private readonly SettingsViewModel _settings;
    private readonly Func<string?> _cpuName;
    private readonly SensorPanelViewModel _sensors;
    private IDisposable? _subscription;
    private HwndSource? _source;
    private DispatcherOperation? _displayChange;

    internal MonitoringWidget(SettingsViewModel settings, SensorPanelViewModel sensors, Func<string?> cpuName)
    {
        _settings = settings;
        _sensors = sensors;
        _cpuName = cpuName;
        DataContext = settings;
        InitializeComponent();
        Body.Telemetry = _telemetry;
        _watchdog = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _watchdog.Tick += CheckAgeAndForeground;
        SizeChanged += (_, _) => RequestPlacement();
        MouseEnter += (_, _) => ShowControls();
        MouseLeave += (_, _) => ShowControls();
        IsKeyboardFocusWithinChanged += (_, _) => ShowControls();
        RefreshAppearance();
        UpdateThemeButton();
    }

    internal void Start()
    {
        Show();
        LimitHeightToWorkArea();
        WindowPlacement.PlaceWidget(this, _settings.WidgetPosition);
        UpdateTopmost();
        _subscription = _sensors.SubscribeWidget(ApplySnapshot);
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
        PropertyChangedEventManager.AddHandler(_settings, OnThemeChanged, nameof(SettingsViewModel.SelectedThemeOption));
        _watchdog.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _source = (HwndSource)PresentationSource.FromVisual(this);
        _source.AddHook(OnWindowMessage);
    }

    protected override void OnClosed(EventArgs e)
    {
        _displayChange?.Abort();
        _source?.RemoveHook(OnWindowMessage);
        _source = null;
        _watchdog.Stop();
        _watchdog.Tick -= CheckAgeAndForeground;
        _subscription?.Dispose();
        _subscription = null;
        PropertyChangedEventManager.RemoveHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
        PropertyChangedEventManager.RemoveHandler(_settings, OnThemeChanged, nameof(SettingsViewModel.SelectedThemeOption));
        base.OnClosed(e);
    }

    internal double SurfaceOpacity => Body.SurfaceOpacity;

    internal void RefreshAppearance()
    {
        Body.Look = _settings.WidgetLook;
        var scale = _settings.WidgetLook.Size / 100d;
        Controls.LayoutTransform = new ScaleTransform(scale, scale);
        Controls.Margin = new((Discreet ? 6 : 12) * scale);
        if (Discreet) Controls.SetResourceReference(Border.BackgroundProperty, "WindowBgBrush");
        else Controls.Background = null;
        ShowControls();
        if (IsVisible) UpdateTopmost();
    }

    private bool Discreet => _settings.WidgetLook.Layout == WidgetLayout.Compact;

    /// <summary>The discreet layout has no header: its buttons wait, invisible but reachable by keyboard and screen readers.</summary>
    private void ShowControls() => Controls.Opacity = !Discreet || IsMouseOver || IsKeyboardFocusWithin ? 1 : 0;

    internal void ResetPosition() => WindowPlacement.PlaceWidget(this, null);

    private void ApplySnapshot(SensorSnapshot snapshot)
    {
        _telemetry.Apply(snapshot, _cpuName());
        Body.Render();
    }

    private void CheckAgeAndForeground(object? sender, EventArgs args)
    {
        if (_telemetry.Expire(DateTimeOffset.Now)) Body.Render();
        UpdateTopmost();
    }

    private void UpdateTopmost()
    {
        var topmost = _settings.WidgetAlwaysOnTop && !WindowPlacement.ForegroundIsFullscreen(this);
        if (Topmost != topmost) Topmost = topmost;
    }

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs args) => UpdateThemeButton();

    private void OnThemeChanged(object? sender, PropertyChangedEventArgs args) => UpdateThemeButton();

    private void ToggleTheme(object sender, RoutedEventArgs args) => _settings.ToggleTheme();

    /// <summary>The glyph and the name describe the action: a sun offers the light skin, a moon the dark one.</summary>
    private void UpdateThemeButton()
    {
        var dark = _settings.SelectedThemeOption.Theme.IsDark();
        ThemeButton.Tag = TryFindResource(dark ? "Icon.Sun" : "Icon.Moon");
        var text = LocalizationService.Current[dark ? "Widget.ThemeToLight" : "Widget.ThemeToDark"];
        ThemeButton.ToolTip = text;
        AutomationProperties.SetName(ThemeButton, text);
    }

    private void DragBody(object sender, MouseButtonEventArgs args)
    {
        if (args.ChangedButton != MouseButton.Left) return;
        DragMove();
        var position = WindowPlacement.Current(this);
        WindowPlacement.PlaceWidget(this, position);
        _settings.RememberWidgetPosition(WindowPlacement.Current(this));
        UpdateTopmost();
    }

    private void CloseWidget(object sender, RoutedEventArgs args) => Close();

    private void OpenSettings(object sender, RoutedEventArgs args) => _settings.OpenApplicationSettings();

    private nint OnWindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message is 0x007E or 0x02E0) RequestPlacement();
        return 0;
    }

    private void RequestPlacement()
    {
        if (!IsVisible || _displayChange is { Status: DispatcherOperationStatus.Pending }) return;
        _displayChange = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!IsVisible) return;
            LimitHeightToWorkArea();
            WindowPlacement.PlaceWidget(this, WindowPlacement.Current(this));
            UpdateTopmost();
        }));
    }

    /// <summary>On a short work area (for example 768 px at 125% scaling) the cards scroll instead of the window leaving the screen.</summary>
    private void LimitHeightToWorkArea()
    {
        if (WindowPlacement.WorkArea(this) is not { } area) return;
        var limit = Math.Max(240, area.Height / VisualTreeHelper.GetDpi(this).DpiScaleY - 8);
        if (Math.Abs(MaxHeight - limit) > 0.5) MaxHeight = limit;
    }
}
