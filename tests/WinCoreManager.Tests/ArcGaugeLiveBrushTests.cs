using System.Windows.Data;
using System.Windows.Media;
using WinCoreManager.Helpers;

namespace WinCoreManager.Tests;

// Regressão: na paleta de Alto Contraste os pincéis usam recursos dinâmicos (cores do sistema),
// que não podem ser congelados. ArcGauge.CreatePen congelava sempre e lançava InvalidOperationException.
public sealed class ArcGaugeLiveBrushTests
{
    [Fact]
    public Task Pen_with_a_dynamic_system_color_brush_is_created_without_freezing() => WpfTestThread.Run(() =>
    {
        var brush = new SolidColorBrush();
        // Uma cor vinculada (expressão ativa) impede o congelamento, como os recursos dinâmicos do Alto Contraste.
        var source = new SolidColorBrush(Colors.Red);
        BindingOperations.SetBinding(brush, SolidColorBrush.ColorProperty, new Binding("Color") { Source = source });
        Assert.False(brush.CanFreeze);

        var pen = ArcGauge.CreatePen(brush, 4);

        Assert.False(pen.IsFrozen);
        Assert.Same(brush, pen.Brush);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Pen_with_a_static_brush_is_frozen() => WpfTestThread.Run(() =>
    {
        var pen = ArcGauge.CreatePen(new SolidColorBrush(Colors.Teal), 4);

        Assert.True(pen.IsFrozen);
        return Task.CompletedTask;
    });
}
