using WinCoreManager.Components;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace WinCoreManager.Tests;

public sealed partial class FunctionalNebulaPresentationTests
{
    [Fact]
    public Task IndeterminateProgressUsesTheLoaderAndStopsWithIt() => WpfTestThread.Run(async () =>
    {
        var bar = new ProgressBar { IsIndeterminate = true, Width = 150 };
        var window = new Window { Content = bar, Width = 250, Height = 100, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(bar.ApplyTemplate() || bar.Template is not null);
            var loader = Assert.IsType<WinCoreLoader>(bar.Template.FindName("loader", bar));
            Assert.True(loader.IsVisible);
            Assert.True(bar.ActualHeight >= 18, $"pontos cortados: {bar.ActualHeight}");
            Assert.Equal(SystemParameters.ClientAreaAnimation, loader.IsAnimating);

            // Operação concluída: nenhum relógio continua rodando.
            bar.Visibility = Visibility.Collapsed;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.False(loader.IsAnimating);
            bar.Visibility = Visibility.Visible;
            bar.IsIndeterminate = false;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.False(loader.IsAnimating);
            Assert.False(loader.IsVisible);
        }
        finally { window.Close(); }
    });
}
