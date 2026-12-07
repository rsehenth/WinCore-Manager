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
    private readonly WidgetCard _cpu, _gpu, _ram, _volume;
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
        _cpu = AddCard(new("Widget.Cpu", "Icon.Cpu", "WidgetCpuBrush", "Widget.Usage", -30, 125), _telemetry.CpuLoad, _telemetry.CpuTemperature);
        _gpu = AddCard(new("Widget.Gpu", "Icon.Gpu", "WidgetGpuBrush", "Widget.Usage", 0, 150), _telemetry.GpuLoad, _telemetry.GpuTemperature);
        _ram = AddCard(new("Widget.Ram", "Icon.Ram", "WidgetRamBrush", "Widget.Usage"), _telemetry.RamLoad);
        _volume = AddCard(new("Widget.WindowsVolume", "Icon.Disk", "WidgetDiskBrush", "Widget.Occupied"), _telemetry.VolumeLoad);
        _watchdog = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _watchdog.Tick += CheckAgeAndForeground;
        SizeChanged += (_, _) => RequestPlacement();
        RefreshAppearance();
        RenderValues();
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

    /// <summary>Opacity of the translucent surfaces (window backdrop). Text and graphs stay fully opaque so legibility holds at 55%.</summary>
    internal double SurfaceOpacity => Backdrop.Opacity;

    internal void RefreshAppearance()
    {
        Backdrop.Opacity = _settings.WidgetOpacity / 100d;
        if (IsVisible) UpdateTopmost();
    }

    internal void ResetPosition() => WindowPlacement.PlaceWidget(this, null);

    private void ApplySnapshot(SensorSnapshot snapshot)
    {
        _telemetry.Apply(snapshot, _cpuName());
        RenderValues();
    }

    private void CheckAgeAndForeground(object? sender, EventArgs args)
    {
        if (_telemetry.Expire(DateTimeOffset.Now)) RenderValues();
        UpdateTopmost();
    }

    private void UpdateTopmost()
    {
        var topmost = _settings.WidgetAlwaysOnTop && !WindowPlacement.ForegroundIsFullscreen(this);
        if (Topmost != topmost) Topmost = topmost;
    }

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        RenderValues();
        UpdateThemeButton();
    }

    private void OnThemeChanged(object? sender, PropertyChangedEventArgs args) => UpdateThemeButton();

    private void ToggleTheme(object sender, RoutedEventArgs args) => _settings.ToggleTheme();

    /// <summary>The glyph and the name describe the action: a sun offers the light skin, a moon the dark one.</summary>
    private void UpdateThemeButton()
    {
        var dark = _settings.SelectedThemeOption.Theme == AppTheme.Dark;
        ThemeButton.Tag = TryFindResource(dark ? "Icon.Sun" : "Icon.Moon");
        var text = LocalizationService.Current[dark ? "Widget.ThemeToLight" : "Widget.ThemeToDark"];
        ThemeButton.ToolTip = text;
        AutomationProperties.SetName(ThemeButton, text);
    }

    private void DragHeader(object sender, MouseButtonEventArgs args)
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

    private WidgetCard AddCard(WidgetCardSpec spec, SampleHistory load, SampleHistory? temperature = null)
    {
        var card = new WidgetCard(spec, load, temperature);
        Cards.Children.Add(card.Content);
        return card;
    }

    private void RenderValues()
    {
        var loc = LocalizationService.Current;
        string Bytes(ulong bytes) => HardwareReading.FormatBytes(bytes, loc.Culture);
        _cpu.Update(loc, _telemetry.CpuName);
        _gpu.Update(loc, _telemetry.GpuName is { } gpu ? PresentationText.Translate(gpu, loc.Culture) : loc["Widget.NoGpuTelemetry"]);
        if (_telemetry.Memory is { } memory)
            _ram.Update(loc, null, loc.Format("Widget.UsedSlashTotal", Bytes(memory.Total - memory.Available), Bytes(memory.Total)), null,
                loc.Format("Widget.UsedTotal", Bytes(memory.Total - memory.Available), Bytes(memory.Total)));
        else _ram.Update(loc, null);
        if (_telemetry.Volume is { } volume)
            _volume.Update(loc, loc.Format("Widget.VolumeUsedTotal", Bytes((ulong)volume.Used), Bytes((ulong)volume.Total)),
                loc.Format("Widget.FreeSpace", Bytes((ulong)volume.Free)), DriveLabel(volume.Root));
        else _volume.Update(loc, null, null, DriveLabel(_telemetry.VolumeName));
        var active = _cpu.HasReading || _gpu.HasReading || _ram.HasReading || _volume.HasReading;
        WidgetCard.SetText(StatusText, loc[active ? "Widget.StatusActive" : "Widget.StatusIdle"]);
        var dot = active ? "SuccessBrush" : "WarningBrush";
        if (!ReferenceEquals(StatusDot.Tag, dot))
        {
            StatusDot.Tag = dot;
            StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, dot);
        }
    }

    private static string? DriveLabel(string? root) => string.IsNullOrWhiteSpace(root) ? null : root.TrimEnd('\\');
}
