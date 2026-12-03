using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;
using WinCoreManager.Localization;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class BenchmarkPage : UserControl
{
    /// <summary>Selo de estado ({Text, Tone}) a partir de duas propriedades do ViewModel.</summary>
    public static IMultiValueConverter Badge { get; } = new BadgeConverter();
    /// <summary>Visível quando o texto de estado vazio está vazio (há resultado para mostrar).</summary>
    public static IValueConverter WhenEmpty { get; } = new EmptyConverter();

    public BenchmarkPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (DataContext is not BenchmarkViewModel vm) return;
            GpuHost.DataFolder = vm.WebViewFolder;
            vm.GpuHost = GpuHost;
            vm.Confirm = (title, message, accept) => LocalizedDialog.Confirm(Window.GetWindow(this), title, message, accept);
            vm.PickSavePath = PickSavePath;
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

    private sealed class EmptyConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            string.IsNullOrWhiteSpace(value as string) ? Visibility.Visible : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
