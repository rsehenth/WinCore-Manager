using System.Windows;
using System.Windows.Controls;

namespace WinCoreManager.Views;

public partial class FixOverviewView : UserControl
{
    public FixOverviewView()
    {
        InitializeComponent();
        // In a narrow window the words need the space of the picture.
        SizeChanged += (_, e) => Scene.Visibility = e.NewSize.Width < 600 ? Visibility.Collapsed : Visibility.Visible;
    }
}
