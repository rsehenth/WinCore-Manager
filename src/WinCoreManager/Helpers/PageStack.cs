using System.Windows;
using System.Windows.Controls;

namespace WinCoreManager.Helpers;

/// <summary>The column of a page: it starts next to the menu and fills the width up to <see cref="FrameworkElement.MaxWidth"/>.
/// A StackPanel with only a MaxWidth is centred by WPF, and with a left alignment it shrinks to its content.</summary>
public sealed class PageStack : StackPanel
{
    static PageStack()
    {
        HorizontalAlignmentProperty.OverrideMetadata(typeof(PageStack), new FrameworkPropertyMetadata(HorizontalAlignment.Left));
        MaxWidthProperty.OverrideMetadata(typeof(PageStack), new FrameworkPropertyMetadata(2240d));
    }

    protected override Size MeasureOverride(Size constraint)
    {
        var size = base.MeasureOverride(constraint);
        return double.IsInfinity(constraint.Width) ? size : new(constraint.Width, size.Height);
    }
}
