using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

/// <summary>Identificador do grupo de sensores → ícone do componente.</summary>
public sealed class SensorIconConverter : System.Windows.Data.IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        var id = value as string ?? "";
        var key = id.StartsWith("cpu/", StringComparison.Ordinal) ? "Art.sensor_cpu"
            : id.StartsWith("board/", StringComparison.Ordinal) ? "Art.motherboard_firmware"
            : id == "ram" ? "Art.sensor_memory"
            : id.StartsWith("disk/", StringComparison.Ordinal) ? "Art.storage" : "Art.sensor_gpu";
        return System.Windows.Application.Current?.TryFindResource(key);
    }

    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        throw new NotSupportedException();
}

public partial class SensorPanel : UserControl
{
    private readonly List<SensorGroupRow> _watched = [];
    private SensorRow? _focusedRow;
    private int _focusedIndex;

    public SensorPanel()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ((INotifyCollectionChanged)SensorGroups.Items).CollectionChanged += OnGroupsChanged;
            Watch();
            if (DataContext is SensorPanelViewModel { DiskHealthRequested: true } model)
            {
                model.DiskHealthRequested = false;
                ShowDiskHealth();
            }
        };
        // As linhas são atualizadas no lugar; o foco só precisa de destino quando o sensor deixa de existir.
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnGotFocus), true);
        AddHandler(Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnLostFocus), true);
        Unloaded += (_, _) =>
        {
            ((INotifyCollectionChanged)SensorGroups.Items).CollectionChanged -= OnGroupsChanged;
            ClearWatchedGroups();
            _focusedRow = null;
        };
    }

    /// <summary>Guarda a linha focada e a posição dela para a transferência de foco ser previsível.</summary>
    private void OnGotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _focusedRow = e.NewFocus is DependencyObject element ? RowOf(element) : null;
        var icons = RowIcons();
        _focusedIndex = _focusedRow is null || e.NewFocus is not TextBlock icon ? 0 : Math.Max(0, icons.IndexOf(icon));
    }

    private void OnLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // WPF can park focus on the window itself when a focused row is removed.
        if (e.NewFocus is null || ReferenceEquals(e.NewFocus, Window.GetWindow(this))) RestoreFocusIfLost();
        else if (e.NewFocus is not Visual next || !IsAncestorOf(next)) _focusedRow = null;
    }

    private SensorRow? RowOf(DependencyObject element)
    {
        for (DependencyObject? node = element; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is FrameworkElement { DataContext: SensorRow row } && IsAncestorOf(node)) return row;
        }
        return null;
    }

    /// <summary>Ícones de alerta focáveis, na ordem em que o teclado os alcança.</summary>
    private List<TextBlock> RowIcons()
    {
        var icons = new List<TextBlock>();
        Collect(this);
        return icons;

        void Collect(DependencyObject root)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is TextBlock { Focusable: true, IsVisible: true, DataContext: SensorRow } text) icons.Add(text);
                Collect(child);
            }
        }
    }

    /// <summary>
    /// O mesmo sensor continua com o foco; se ele desapareceu, o foco vai para o próximo ícone de alerta na ordem
    /// visual e, sem nenhum, para o botão de pausa — sem pausar a coleta e sem forçar o primeiro plano da janela.
    /// </summary>
    private void RestoreFocusIfLost() => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
    {
        if (_focusedRow is not { } row || !IsLoaded || !IsVisible) return;
        if (Window.GetWindow(this) is not { IsActive: true } owner) return;
        if (Keyboard.FocusedElement is { } focus && !ReferenceEquals(focus, owner) &&
            (focus is not UIElement element || element.IsVisible)) return;

        var icons = RowIcons();
        var target = icons.FirstOrDefault(icon => ReferenceEquals(icon.DataContext, row))
            ?? (icons.Count > 0 ? icons[Math.Clamp(_focusedIndex, 0, icons.Count - 1)] : null);
        (target ?? (UIElement?)SensorPauseButton)?.Focus();
    }));

    /// <summary>Acompanha as coleções de linhas dos cartões exibidos.</summary>
    private void Watch()
    {
        ClearWatchedGroups();
        foreach (var item in SensorGroups.Items)
        {
            if (item is not SensorGroupRow group) continue;
            group.Readings.CollectionChanged += OnRowChanged;
            group.CpuCoreReadings.CollectionChanged += OnRowChanged;
            group.TechnicalReadings.CollectionChanged += OnRowChanged;
            _watched.Add(group);
        }
    }

    private void OnGroupsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Watch();
        RestoreFocusIfLost();
    }

    private void ClearWatchedGroups()
    {
        foreach (var group in _watched) Unwatch(group);
        _watched.Clear();
    }

    private void Unwatch(SensorGroupRow group)
    {
        group.Readings.CollectionChanged -= OnRowChanged;
        group.CpuCoreReadings.CollectionChanged -= OnRowChanged;
        group.TechnicalReadings.CollectionChanged -= OnRowChanged;
    }

    private void OnRowChanged(object? sender, NotifyCollectionChangedEventArgs e) => RestoreFocusIfLost();

    private void OnShowDiskHealth(object sender, RoutedEventArgs e) => ShowDiskHealth();

    private async void ShowDiskHealth()
    {
        // Sem os cartões carregados a página ainda é curta demais para rolar até o título da seção.
        if (App.Services?.GetService<DiskHealthViewModel>() is { } disks)
            await disks.LoadAsync(false);
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        if (!IsLoaded) return;
        if (SensorScroll.Content is UIElement content && DiskSection.IsDescendantOf(content))
            SensorScroll.ScrollToVerticalOffset(DiskSection.TranslatePoint(default, content).Y);
        if (IsKeyboardFocusWithin) DiskSection.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }
}
