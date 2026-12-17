using WinCoreManager.Components;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace WinCoreManager.Tests;

public sealed partial class FunctionalNebulaPresentationTests
{
    [Fact]
    public Task IndeterminateProgressUsesTheCapsuleAndStopsWithIt() => WpfTestThread.Run(async () =>
    {
        var bar = new ProgressBar { IsIndeterminate = true, Width = 150 };
        var window = new Window { Content = bar, Width = 250, Height = 100, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(bar.ApplyTemplate() || bar.Template is not null);
            var capsule = Assert.IsType<WinCoreMarquee>(bar.Template.FindName("marquee", bar));
            Assert.True(capsule.IsVisible);
            Assert.Equal(10, bar.ActualHeight);
            Assert.Equal(SystemParameters.ClientAreaAnimation, capsule.IsAnimating);

            // Operação concluída: nenhum relógio continua rodando.
            bar.Visibility = Visibility.Collapsed;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Null(capsule.ShiftClock);
            bar.Visibility = Visibility.Visible;
            bar.IsIndeterminate = false;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Null(capsule.ShiftClock);
        }
        finally { window.Close(); }
    });
}
