using System.Windows.Controls;

namespace WinCoreManager.Views;

/// <summary>Captures: start one, follow it live and read its result.</summary>
public partial class PerformanceView : UserControl
{
    public PerformanceView() => InitializeComponent();

    private async void OnProgramsOpened(object sender, EventArgs e)
    {
        if (DataContext is ViewModels.GamePerformanceViewModel page) await page.ListProgramsAsync();
    }
}
