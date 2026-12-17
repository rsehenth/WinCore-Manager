using System.Windows;
using System.Windows.Controls;
using WinCoreManager.Models;

namespace WinCoreManager.Helpers;

public sealed class MaintenanceCardTemplateSelector : DataTemplateSelector
{
    public DataTemplate? ToolTemplate { get; set; }
    public DataTemplate? NativeTemplate { get; set; }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container) =>
        item is MaintenanceToolDef ? ToolTemplate : NativeTemplate;
}
