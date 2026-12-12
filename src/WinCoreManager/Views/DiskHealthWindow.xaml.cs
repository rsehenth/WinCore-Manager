using System.Windows;
using System.Windows.Input;
using WinCoreManager.Helpers;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

/// <summary>
/// Saúde dos Discos como modal da janela principal. Hospeda o mesmo cartão detalhado de Manutenção, ligado ao mesmo
/// <see cref="DiskHealthViewModel"/> e, portanto, ao mesmo cache e à mesma leitura compartilhada do serviço.
/// </summary>
public partial class DiskHealthWindow : Window
{
    private static DiskHealthWindow? _open;

    internal DiskHealthWindow(DiskHealthViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        MaxHeight = SystemParameters.WorkArea.Height;
        MaxWidth = SystemParameters.WorkArea.Width;
        SourceInitialized += (_, _) => WindowEffects.Apply(this);
        // O Unloaded de uma janela fechada não é imediato; cancelar aqui garante que nada do modal sobreviva a ele.
        Closed += (_, _) => Disks.CancelLoading();
    }

    internal static bool IsOpen => _open is not null;

    /// <summary>
    /// Abre o modal sem navegar. Uma segunda chamada com o modal aberto só o traz à frente; ao fechar, o foco volta
    /// ao controle que o abriu (o do teclado, quando <paramref name="opener"/> não é informado).
    /// </summary>
    internal static void Open(Window owner, DiskHealthViewModel model, IInputElement? opener = null)
    {
        if (_open is { } current)
        {
            current.Activate();
            return;
        }

        opener ??= Keyboard.FocusedElement;
        var window = new DiskHealthWindow(model) { Owner = owner };
        _open = window;
        try { window.ShowDialog(); }
        finally
        {
            _open = null;
            if (opener is UIElement { IsVisible: true } element) element.Focus();
        }
    }
}
