using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace WinCoreManager.Tests;

public sealed partial class FunctionalNebulaPresentationTests
{
    [Fact]
    public Task IndeterminateProgressHonorsWindowsAnimations() => WpfTestThread.Run(async () =>
    {
        var bar = new ProgressBar { IsIndeterminate = true, Width = 150 };
        var window = new Window { Content = bar, Width = 250, Height = 100, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(bar.ApplyTemplate() || bar.Template is not null);
            var indicator = Assert.IsType<Border>(bar.Template.FindName("indBar", bar));
            TranslateTransform Current() => Assert.IsType<TranslateTransform>(indicator.Background.RelativeTransform);
            var before = Current().X;
            await Task.Delay(280);
            if (SystemParameters.ClientAreaAnimation)
                Assert.NotEqual(before, Current().X);
            else
                Assert.Equal(before, Current().X);
        }
        finally { window.Close(); }
    });
}
