using System.Windows;
using System.Windows.Controls;

namespace WinCoreManager.Views;

public partial class DriversView : UserControl
{
    public DriversView()
    {
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            // Janela baixa: os cartões cedem lugar à tabela (mesma regra das outras páginas).
            SummaryCards.Visibility = e.NewSize.Height < 760 ? Visibility.Collapsed : Visibility.Visible;
            Visibility From(double width) => e.NewSize.Width >= width ? Visibility.Visible : Visibility.Collapsed;
            SourceColumn.Visibility = From(1100);
            SignatureColumn.Visibility = From(860);
            DeviceSignatureColumn.Visibility = From(1100);
            DateColumn.Visibility = From(900);
            MakerColumn.Visibility = From(760);
        };
    }
}
