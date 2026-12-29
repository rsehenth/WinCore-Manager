using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class DiskHealthCard : UserControl
{
    private const double TwoColumnWidth = 700;
    private CancellationTokenSource? _loading;

    /// <summary>Versão de Sensores: um disco por linha, com contadores e origem da leitura.</summary>
    public static readonly DependencyProperty DetailedProperty =
        DependencyProperty.Register(nameof(Detailed), typeof(bool), typeof(DiskHealthCard));

    /// <summary>Versão do Painel: uma linha por disco dentro de um único cartão.</summary>
    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(nameof(Compact), typeof(bool),
        typeof(DiskHealthCard), new PropertyMetadata(false, (card, args) =>
        {
            var compact = (bool)args.NewValue;
            ((DiskHealthCard)card).CompactCard.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
            ((DiskHealthCard)card).FullView.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        }));

    /// <summary>Falso quando a janela hospedeira já tem cabeçalho próprio (modal de Sensores).</summary>
    public static readonly DependencyProperty ShowHeaderProperty = DependencyProperty.Register(nameof(ShowHeader), typeof(bool),
        typeof(DiskHealthCard), new PropertyMetadata(true, (card, args) =>
            ((DiskHealthCard)card).HeaderGrid.Visibility = (bool)args.NewValue ? Visibility.Visible : Visibility.Collapsed));

    public static readonly DependencyProperty ItemWidthProperty =
        DependencyProperty.Register(nameof(ItemWidth), typeof(double), typeof(DiskHealthCard), new PropertyMetadata(double.NaN));

    public DiskHealthCard()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += (_, _) => CancelLoading();
        // A altura também muda quando os discos chegam, então este evento cobre largura e quantidade.
        DiskList.SizeChanged += (_, _) => ArrangeColumns();
    }

    /// <summary>Cancela a leitura inicial deste cartão; a leitura compartilhada do serviço segue para os demais.</summary>
    internal void CancelLoading()
    {
        _loading?.Cancel();
        _loading?.Dispose();
        _loading = null;
    }

    public bool Detailed
    {
        get => (bool)GetValue(DetailedProperty);
        set => SetValue(DetailedProperty, value);
    }

    public bool Compact
    {
        get => (bool)GetValue(CompactProperty);
        set => SetValue(CompactProperty, value);
    }

    public bool ShowHeader
    {
        get => (bool)GetValue(ShowHeaderProperty);
        set => SetValue(ShowHeaderProperty, value);
    }

    public double ItemWidth
    {
        get => (double)GetValue(ItemWidthProperty);
        private set => SetValue(ItemWidthProperty, value);
    }

    private void ArrangeColumns()
    {
        // A margem negativa da lista já inclui o espaçamento do último card de cada linha.
        var width = DiskList.ActualWidth;
        var columns = Detailed ? Math.Clamp((int)(width / TwoColumnWidth), 1, Math.Max(1, DiskList.Items.Count))
            : DiskList.Items.Count > 1 && width >= TwoColumnWidth ? 2 : 1;
        if (width > 0)
            ItemWidth = Math.Floor(width / columns);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Um modelo já herdado da janela hospedeira vale mais que o singleton; páginas herdam outro tipo de modelo.
        var model = DataContext as DiskHealthViewModel ?? App.Services?.GetService<DiskHealthViewModel>();
        if (model is null)
            return;
        DataContext = model;
        _loading?.Cancel();
        _loading?.Dispose();
        _loading = new CancellationTokenSource();
        await model.LoadAsync(false, _loading.Token);
    }

    private void OnOpenInSensors(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this)?.DataContext is MainViewModel main)
            main.OpenDiskHealth();
    }

    private void OnDetails(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: DiskHealthRow row } && Window.GetWindow(this) is { } owner)
            new DiskHealthDetailsWindow(row) { Owner = owner }.ShowDialog();
    }
}
