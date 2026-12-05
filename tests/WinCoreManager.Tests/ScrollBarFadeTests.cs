using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using WinCoreManager.Helpers;

namespace WinCoreManager.Tests;

public sealed class ScrollBarFadeTests
{
    private static (Window Window, ScrollBar Bar) Show()
    {
        var bar = new ScrollBar { Orientation = Orientation.Vertical, Maximum = 100, Height = 200, Width = 12 };
        ScrollBarFade.SetEnabled(bar, true);
        // A barra recebe apenas o estímulo programático do teste, mesmo com o ponteiro sobre a janela.
        var window = new Window
        {
            Content = bar, Width = 120, Height = 260, ShowInTaskbar = false, ShowActivated = false, IsHitTestVisible = false,
        };
        window.Show();
        return (window, bar);
    }

    [Fact]
    public Task Loaded_bar_starts_at_rest_without_a_load_fade() => WpfTestThread.Run(async () =>
    {
        var (window, bar) = Show();
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await Task.Delay(50);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            // Antes: 1,0 por 500 ms e fade de 600 ms em cada ScrollBar carregada.
            Assert.Equal(SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast ? ScrollBarFade.IdleOpacity : 1, bar.Opacity, 3);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Scroll_pulse_holds_full_opacity_then_rests() => WpfTestThread.Run(async () =>
    {
        if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast) return;
        var (window, bar) = Show();
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            bar.Value = 40; // pulso: cheia, 900 ms parada (BeginTime, sem relógio ativo), 500 ms até o repouso
            await Task.Delay(120);
            Assert.Equal(1, bar.Opacity, 3);
            await Task.Delay(500);
            Assert.Equal(1, bar.Opacity, 3);
            await Task.Delay(1100);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(ScrollBarFade.IdleOpacity, bar.Opacity, 3);
        }
        finally { window.Close(); }
    });
}
