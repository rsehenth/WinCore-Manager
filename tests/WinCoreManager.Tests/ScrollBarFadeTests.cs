using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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
            TimeSpan? started = null;
            double? pulse = null;
            double? held = null;
            var faded = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);

            // RenderingTime acompanha o relógio de animação mesmo quando a Dispatcher retoma uma continuação atrasada.
            void Observe(object? sender, EventArgs args)
            {
                var frame = ((RenderingEventArgs)args).RenderingTime;
                if (started is null)
                {
                    started = frame;
                    bar.Value = 40;
                    return;
                }

                var elapsed = (frame - started.Value).TotalMilliseconds;
                if (elapsed is >= 80 and <= 350) pulse ??= bar.Opacity;
                if (elapsed is >= 500 and < 850) held ??= bar.Opacity;
                if (elapsed >= 1700) faded.TrySetResult(bar.Opacity);
            }

            CompositionTarget.Rendering += Observe;
            try
            {
                var restingOpacity = await faded.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(1, Assert.IsType<double>(pulse), 3);
                Assert.Equal(1, Assert.IsType<double>(held), 3);
                Assert.Equal(ScrollBarFade.IdleOpacity, restingOpacity, 3);
            }
            finally { CompositionTarget.Rendering -= Observe; }
        }
        finally { window.Close(); }
    });
}
