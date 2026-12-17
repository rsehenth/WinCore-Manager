using System.Windows;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class ProcessChartWindow : Window
{
    internal ProcessChartWindow(ProcessMetric metric, ProcessMonitorViewModel monitor)
    {
        InitializeComponent();
        DataContext = metric;
        Tag = monitor;
    }
}
