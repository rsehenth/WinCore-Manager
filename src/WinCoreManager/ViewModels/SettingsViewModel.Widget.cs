using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Views;

namespace WinCoreManager.ViewModels;

public partial class SettingsViewModel
{
    private Func<MonitoringWidget>? _createWidget;
    private MonitoringWidget? _widget;
    public bool WidgetActive
    {
        get => _widget is not null;
        set { if (value != WidgetActive) ToggleWidget(); }
    }

    internal ScreenPosition? WidgetPosition => _settings.Settings is { WidgetX: { } x, WidgetY: { } y } ? new(x, y) : null;

    public int WidgetOpacity
    {
        get => _settings.Settings.WidgetOpacity;
        set => SaveWidgetAppearance(Math.Clamp(value, AppSettings.MinimumWidgetOpacity, 100), WidgetAlwaysOnTop);
    }

    public bool WidgetAlwaysOnTop
    {
        get => _settings.Settings.WidgetAlwaysOnTop;
        set => SaveWidgetAppearance(WidgetOpacity, value);
    }

    internal void AttachWidget(SensorPanelViewModel sensors, HardwareViewModel hardware) =>
        _createWidget = () => new MonitoringWidget(this, sensors, () =>
            hardware.SummaryCards.SelectMany(section => section.Devices)
                .FirstOrDefault(device => device.Kind == HardwareKind.Cpu)?.Name);

    [RelayCommand]
    private void ToggleWidget()
    {
        if (_widget is not null) { CloseWidget(); return; }
        if (_createWidget is null) return;
        MonitoringWidget? window = null;
        try
        {
            window = _createWidget();
            _widget = window;
            window.Closed += OnWidgetClosed;
            window.Start();
            OnPropertyChanged(nameof(WidgetActive));
        }
        catch (InvalidOperationException error)
        {
            window?.Close();
            DiagnosticTrace.Operation("widget.open", error, "monitoring window unavailable");
            StatusNote = LocalizationService.Source("Widget.OpenFailed");
        }
    }

    private void OnWidgetClosed(object? sender, EventArgs args)
    {
        if (sender is MonitoringWidget window) window.Closed -= OnWidgetClosed;
        _widget = null;
        OnPropertyChanged(nameof(WidgetActive));
    }

    internal void CloseWidget() => _widget?.Close();

    /// <summary>Set by the main window: brings the application forward on its Settings page.</summary>
    internal Action? RequestOpenSettings { get; set; }

    /// <summary>Header button of the Widget: flips the application skin exactly as the Settings selector does (applied and saved).</summary>
    internal void ToggleTheme() => SelectedThemeOption = ThemeOptions.First(option => option.Theme == SelectedThemeOption.Theme.Counterpart());

    internal void OpenApplicationSettings() => RequestOpenSettings?.Invoke();

    [RelayCommand]
    private void ResetWidgetPosition()
    {
        RememberWidgetPosition(null);
        if (WidgetPosition is null) _widget?.ResetPosition();
    }

    [RelayCommand]
    private void ResetWidgetAppearance() => SaveWidgetAppearance(AppSettings.DefaultWidgetOpacity, false);

    internal void RememberWidgetPosition(ScreenPosition? position)
    {
        var previous = WidgetPosition;
        if (previous == position) return;
        var settings = _settings.Settings;
        (settings.WidgetX, settings.WidgetY) = (position?.X, position?.Y);
        if (!SaveWithNote(LocalizationService.Source("Widget.SettingsSaved")))
            (settings.WidgetX, settings.WidgetY) = (previous?.X, previous?.Y);
    }

    private void SaveWidgetAppearance(int opacity, bool topmost)
    {
        var previous = (WidgetOpacity, WidgetAlwaysOnTop);
        if (previous == (opacity, topmost)) return;
        var settings = _settings.Settings;
        (settings.WidgetOpacity, settings.WidgetAlwaysOnTop) = (opacity, topmost);
        if (!SaveWithNote(LocalizationService.Source("Widget.SettingsSaved")))
            (settings.WidgetOpacity, settings.WidgetAlwaysOnTop) = previous;
        _widget?.RefreshAppearance();
        OnPropertyChanged(nameof(WidgetOpacity));
        OnPropertyChanged(nameof(WidgetAlwaysOnTop));
    }
}
