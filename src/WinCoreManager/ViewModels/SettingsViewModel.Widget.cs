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

    /// <summary>The look in use.</summary>
    internal WidgetLook WidgetLook => WidgetLook.From(_settings.Settings);

    private WidgetLook? _widgetDraft;
    /// <summary>The look in the panel and in its preview. The widget only changes when it is applied.</summary>
    public WidgetLook WidgetDraft
    {
        get => _widgetDraft ?? WidgetLook;
        internal set
        {
            _widgetDraft = value == WidgetLook ? null : value;
            RefreshWidgetDraft();
        }
    }

    public bool WidgetHasChanges => _widgetDraft is not null;
    public bool WidgetIsCards { get => WidgetDraft.Layout == WidgetLayout.Cards; set => Choose(value, WidgetLayout.Cards); }
    public bool WidgetIsCompact { get => WidgetDraft.Layout == WidgetLayout.Compact; set => Choose(value, WidgetLayout.Compact); }
    public bool WidgetIsOrbit { get => WidgetDraft.Layout == WidgetLayout.Orbit; set => Choose(value, WidgetLayout.Orbit); }
    public bool WidgetShowsCpu { get => Shows(WidgetItems.Cpu); set => Show(WidgetItems.Cpu, value); }
    public bool WidgetShowsGpu { get => Shows(WidgetItems.Gpu); set => Show(WidgetItems.Gpu, value); }
    public bool WidgetShowsRam { get => Shows(WidgetItems.Ram); set => Show(WidgetItems.Ram, value); }
    public bool WidgetShowsVolume { get => Shows(WidgetItems.Volume); set => Show(WidgetItems.Volume, value); }
    public bool WidgetShowsTemperature { get => Shows(WidgetItems.Temperature); set => Show(WidgetItems.Temperature, value); }
    public bool WidgetShowsGraphs { get => Shows(WidgetItems.Graphs); set => Show(WidgetItems.Graphs, value); }
    public int WidgetColorIndex { get => (int)WidgetDraft.Color; set { if (value >= 0) WidgetDraft = WidgetDraft with { Color = (WidgetColor)value }; } }
    public int WidgetSize { get => WidgetDraft.Size; set => WidgetDraft = WidgetDraft with { Size = Math.Clamp(value, WidgetLook.MinimumSize, WidgetLook.MaximumSize) }; }
    public int WidgetOpacity { get => WidgetDraft.Opacity; set => WidgetDraft = WidgetDraft with { Opacity = Math.Clamp(value, AppSettings.MinimumWidgetOpacity, 100) }; }

    private void Choose(bool chosen, WidgetLayout layout)
    {
        if (chosen) WidgetDraft = WidgetDraft with { Layout = layout };
    }

    private bool Shows(WidgetItems item) => WidgetDraft.Items.HasFlag(item);

    /// <summary>The last component stays: a widget without any would be an empty window.</summary>
    private void Show(WidgetItems item, bool shown)
    {
        var items = shown ? WidgetDraft.Items | item : WidgetDraft.Items & ~item;
        if ((items & WidgetItems.Components) != 0) WidgetDraft = WidgetDraft with { Items = items };
        else RefreshWidgetDraft();
    }

    private void RefreshWidgetDraft()
    {
        foreach (var name in new[] { nameof(WidgetDraft), nameof(WidgetHasChanges), nameof(WidgetIsCards), nameof(WidgetIsCompact), nameof(WidgetIsOrbit),
            nameof(WidgetShowsCpu), nameof(WidgetShowsGpu), nameof(WidgetShowsRam), nameof(WidgetShowsVolume),
            nameof(WidgetShowsTemperature), nameof(WidgetShowsGraphs), nameof(WidgetColorIndex), nameof(WidgetSize), nameof(WidgetOpacity) }) OnPropertyChanged(name);
        ApplyWidgetLookCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(WidgetHasChanges))]
    private void ApplyWidgetLook() => SaveWidget(WidgetDraft, WidgetAlwaysOnTop);

    [RelayCommand]
    private void DiscardWidgetLook() => WidgetDraft = WidgetLook;

    public bool WidgetAlwaysOnTop
    {
        get => _settings.Settings.WidgetAlwaysOnTop;
        set => SaveWidget(WidgetLook, value);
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
    private void ResetWidgetAppearance()
    {
        SaveWidget(WidgetLook.Default, false);
        WidgetDraft = WidgetLook;
    }

    internal void RememberWidgetPosition(ScreenPosition? position)
    {
        var previous = WidgetPosition;
        if (previous == position) return;
        var settings = _settings.Settings;
        (settings.WidgetX, settings.WidgetY) = (position?.X, position?.Y);
        if (!SaveWithNote(LocalizationService.Source("Widget.SettingsSaved")))
            (settings.WidgetX, settings.WidgetY) = (previous?.X, previous?.Y);
    }

    private void SaveWidget(WidgetLook look, bool topmost)
    {
        var settings = _settings.Settings;
        var (previous, wasTopmost) = (WidgetLook, settings.WidgetAlwaysOnTop);
        if ((previous, wasTopmost) == (look, topmost)) return;
        look.SaveTo(settings);
        settings.WidgetAlwaysOnTop = topmost;
        if (!SaveWithNote(LocalizationService.Source("Widget.SettingsSaved")))
        {
            previous.SaveTo(settings);
            settings.WidgetAlwaysOnTop = wasTopmost;
        }
        _widget?.RefreshAppearance();
        // Keeps a draft that was not saved; drops the one that now is the look in use.
        WidgetDraft = WidgetDraft;
        OnPropertyChanged(nameof(WidgetAlwaysOnTop));
    }
}
