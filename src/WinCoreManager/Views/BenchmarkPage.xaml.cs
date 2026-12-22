using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class BenchmarkPage : UserControl
{
    /// <summary>Selo de estado ({Text, Tone}) a partir de duas propriedades do ViewModel.</summary>
    public static IMultiValueConverter Badge { get; } = new BadgeConverter();
    /// <summary>Visível quando o texto de estado vazio está vazio (há resultado para mostrar).</summary>
    public static IValueConverter WhenEmpty { get; } = new EmptyConverter();
    /// <summary>Visível quando a contagem é maior que zero.</summary>
    public static IValueConverter HasAny { get; } = new AnyConverter();
    /// <summary>Bytes em GB, na cultura do aplicativo.</summary>
    public static IValueConverter Gigabytes { get; } = new GigabyteConverter();

    private Window? _tooltipWindow;
    private ToolTip? _activeTip;
    private ToolTip? _pinnedTip;
    private BenchmarkViewModel? _model;
    private Func<string, string, string, bool>? _confirm;
    private Func<bool>? _confirmFull;

    public BenchmarkPage()
    {
        InitializeComponent();
        // na altura mínima da janela, o cabeçalho encolhe para os resultados caberem
        SizeChanged += (_, e) =>
        {
            var compact = e.NewSize.Height < 560;
            Subtitle.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            Root.Margin = compact ? new Thickness(16, 8, 16, 8) : (Thickness)FindResource("PagePadding");
            if (compact) PageTitle.FontSize = 20;
            else PageTitle.ClearValue(TextBlock.FontSizeProperty);
        };
        // as condições do teste de estresse acompanham os sensores enquanto a aba está aberta (só leitura)
        var readiness = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readiness.Tick += (_, _) =>
        {
            if (DataContext is BenchmarkViewModel { SelectedTab: 5, IsBusy: false } vm && IsVisible) vm.RefreshReadiness();
        };
        void UpdateReadinessTimer()
        {
            if (IsLoaded && IsVisible) readiness.Start();
            else readiness.Stop();
        }
        Loaded += (_, _) => UpdateReadinessTimer();
        IsVisibleChanged += (_, _) => UpdateReadinessTimer();
        Unloaded += (_, _) => readiness.Stop();
        Loaded += (_, _) =>
        {
            _tooltipWindow = Window.GetWindow(this);
            if (_tooltipWindow is { } window)
            {
                window.AddHandler(PreviewKeyDownEvent, new KeyEventHandler(OnTooltipKeyDown), true);
                window.PreviewMouseDown += OnTooltipMouseDown;
                window.Deactivated += OnTooltipWindowDeactivated;
            }
            PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnTooltipLanguageChanged, nameof(LocalizationService.Culture));
            if (DataContext is not BenchmarkViewModel vm) return;
            _model = vm;
            GpuHost.DataFolder = vm.WebViewFolder;
            vm.GpuHost = GpuHost;
            vm.Confirm = _confirm = (title, message, accept) => LocalizedDialog.Confirm(Window.GetWindow(this), title, message, accept, symbol: "gauge");
            vm.PickSavePath = PickSavePath;
            vm.ConfirmFull = _confirmFull = () => new BenchmarkConfirmDialog(Window.GetWindow(this), vm.SelectedDrive?.Letter).ShowDialog() == true;
            // Returning to the page reuses the loaded hardware and history; drives have their own refresh command.
            if (!vm.IsLoaded && vm.LoadCommand.CanExecute(null)) vm.LoadCommand.Execute(null);
        };
        Unloaded += (_, _) =>
        {
            CloseReferenceTip();
            PropertyChangedEventManager.RemoveHandler(LocalizationService.Current, OnTooltipLanguageChanged, nameof(LocalizationService.Culture));
            if (_tooltipWindow is { } window)
            {
                window.RemoveHandler(PreviewKeyDownEvent, new KeyEventHandler(OnTooltipKeyDown));
                window.PreviewMouseDown -= OnTooltipMouseDown;
                window.Deactivated -= OnTooltipWindowDeactivated;
                _tooltipWindow = null;
            }
            if (_model is not { } vm) return;
            _model = null;
            if (vm.Confirm == _confirm) vm.Confirm = null;
            if (vm.PickSavePath == PickSavePath) vm.PickSavePath = null;
            if (vm.ConfirmFull == _confirmFull) vm.ConfirmFull = null;
            _confirm = null;
            _confirmFull = null;
            // o host gráfico sai junto com a página: um teste de GPU em andamento é interrompido e seus recursos liberados
            if (ReferenceEquals(vm.GpuHost, GpuHost)) vm.GpuHost = null;
            GpuHost.Release();
        };
    }

    /// <summary>Abre (ou fecha) o texto do ícone de informação: clique, Enter e Espaço fazem a mesma coisa.</summary>
    private void ToggleReferenceTip(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ToolTip: ToolTip tip } button) return;
        if (ReferenceEquals(_pinnedTip, tip) && tip.IsOpen)
        {
            CloseReferenceTip();
            return;
        }
        if (_activeTip != tip) CloseReferenceTip();
        _activeTip = _pinnedTip = tip;
        tip.PlacementTarget = button;
        tip.IsOpen = true;
    }

    private void OnReferenceTipOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ToolTip tip || _activeTip == tip) return;
        CloseReferenceTip();
        _activeTip = tip;
    }

    private void OnReferenceTipClosed(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, _activeTip)) _activeTip = _pinnedTip = null;
    }

    private void CloseReferenceTip()
    {
        var tip = _activeTip;
        _activeTip = _pinnedTip = null;
        if (tip is not null) tip.IsOpen = false;
    }

    private void OnTooltipKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || _activeTip is null) return;
        CloseReferenceTip();
        e.Handled = true;
    }

    private void OnTooltipMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_activeTip?.PlacementTarget is Button button && !button.IsMouseOver)
            CloseReferenceTip();
    }

    private void OnReferenceFocusLost(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (ReferenceEquals(_activeTip?.PlacementTarget, sender)) CloseReferenceTip();
    }

    private void OnReferenceVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false && ReferenceEquals(_activeTip?.PlacementTarget, sender)) CloseReferenceTip();
    }

    private void OnTooltipLanguageChanged(object? sender, PropertyChangedEventArgs e) => CloseReferenceTip();
    private void OnTooltipWindowDeactivated(object? sender, EventArgs e) => CloseReferenceTip();

    /// <summary>Enter não aciona um botão que não é o padrão da janela; aqui ele abre o mesmo texto.</summary>
    private void ToggleReferenceTipByKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        ToggleReferenceTip(sender, e);
    }

    private void OpenGuide(object sender, RoutedEventArgs e) =>
        new BenchmarkGuideDialog(Window.GetWindow(this), App.Services.GetRequiredService<IExternalNavigation>()).ShowDialog();

    private string? PickSavePath(string name, string filter)
    {
        var dialog = new SaveFileDialog
        {
            FileName = name, Filter = filter, AddExtension = true, OverwritePrompt = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            DefaultExt = Path.GetExtension(name),
        };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
    }

    private sealed record BadgeContent(string Text, string Tone)
    {
        public override string ToString() => Text;
    }

    private sealed class BadgeConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
            new BadgeContent(values.ElementAtOrDefault(0) as string ?? "", values.ElementAtOrDefault(1) as string ?? "Neutral");

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    private sealed class AnyConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is > 0 ? Visibility.Visible : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    private sealed class GigabyteConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is long bytes
            ? StorageSize.Format(bytes) : "";

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    private sealed class EmptyConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            string.IsNullOrWhiteSpace(value as string) ? Visibility.Visible : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
