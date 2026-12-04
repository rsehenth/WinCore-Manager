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
            if (DataContext is BenchmarkViewModel { SelectedTab: 6, IsBusy: false } vm && IsVisible) vm.RefreshReadiness();
        };
        Loaded += (_, _) => readiness.Start();
        Unloaded += (_, _) => readiness.Stop();
        Loaded += (_, _) =>
        {
            if (DataContext is not BenchmarkViewModel vm) return;
            GpuHost.DataFolder = vm.WebViewFolder;
            vm.GpuHost = GpuHost;
            vm.Confirm = (title, message, accept) => LocalizedDialog.Confirm(Window.GetWindow(this), title, message, accept);
            vm.PickSavePath = PickSavePath;
            vm.ConfirmFull = () => new BenchmarkConfirmDialog(Window.GetWindow(this), vm.SelectedDrive?.Letter).ShowDialog() == true;
            if (vm.LoadCommand.CanExecute(null)) vm.LoadCommand.Execute(null);
        };
        Unloaded += (_, _) =>
        {
            if (DataContext is not BenchmarkViewModel vm) return;
            // o host gráfico sai junto com a página: um teste de GPU em andamento é interrompido e seus recursos liberados
            if (ReferenceEquals(vm.GpuHost, GpuHost)) vm.GpuHost = null;
            GpuHost.Release();
        };
    }

    /// <summary>Abre (ou fecha) o texto do ícone de informação: clique, Enter e Espaço fazem a mesma coisa.</summary>
    private void ToggleReferenceTip(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ToolTip: ToolTip tip } button) return;
        tip.PlacementTarget = button;
        tip.IsOpen = !tip.IsOpen;
    }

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
