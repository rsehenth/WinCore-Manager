using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using WinCoreManager;
using WinCoreManager.Helpers;
using WinCoreManager.Models;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// --brand true [--theme Light|Dark]: splash, carregadores, Inicializar consultando, scrollbar parada/ativa,
// Limpeza sem seleção e janela estreita. Só apresentação; nada é executado no Windows.
internal static partial class Program
{
    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static async Task CaptureBrand(MainWindow window, MainViewModel vm, string outDir, string tag, double scale)
    {
        window.Left = -3000; // fora do ponteiro, para a scrollbar aparecer realmente parada
        var theme = Enum.Parse<AppTheme>(Args.GetValueOrDefault("theme", "Light"));

        var splash = new SplashWindow(theme, "Manutenção e diagnóstico do Windows", "1.0.0", "Preparando os serviços…");
        splash.Show();
        await Settle(900);
        Shot(splash, Path.Combine(outDir, $"{tag}-splash.png"), scale);
        splash.Close();

        var variants = new StackPanel { Margin = new Thickness(24) };
        foreach (var size in Enum.GetValues<WinCoreManager.Components.LoaderVariant>())
        {
            variants.Children.Add(new TextBlock { Text = size.ToString() });
            var bar = new ProgressBar { IsIndeterminate = true, Margin = new Thickness(0, 6, 0, 14) };
            WinCoreManager.Components.WinCoreLoader.SetVariant(bar, size);
            variants.Children.Add(bar);
        }

        variants.Children.Add(new TextBlock { Text = "Determinado (valor real: 62%)" });
        variants.Children.Add(new ProgressBar { Maximum = 100, Value = 62, Height = 8, Margin = new Thickness(0, 6, 0, 0) });
        var sheet = new Window { Content = variants, Width = 360, Height = 330, Owner = window };
        sheet.SetResourceReference(Control.BackgroundProperty, "WindowBgBrush");
        sheet.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        sheet.Show();
        await Settle(700);
        Shot((FrameworkElement)sheet.Content, Path.Combine(outDir, $"{tag}-loaders.png"), scale);

        // CPU do processo (em % de um núcleo) com os quatro carregadores na tela e depois de fechados.
        async Task<double> Cpu()
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var before = process.TotalProcessorTime;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await Task.Delay(8000);
            process.Refresh();
            return (process.TotalProcessorTime - before).TotalMilliseconds / watch.Elapsed.TotalMilliseconds * 100;
        }

        var animating = await Cpu();
        sheet.Close();
        await Settle(1000);
        File.WriteAllText(Path.Combine(outDir, $"{tag}-cpu.txt"), $"carregadores={animating:0.0}% sem={await Cpu():0.0}%");

        var items = vm.NavItems.ToList();
        items.Single(item => item.ViewModel is StartupViewModel).IsSelected = true;
        await Settle(1500);
        var startup = Descendant<StartupPage>(window);
        var reading = Descendants<ProgressBar>(startup).First(bar => bar.IsIndeterminate);
        reading.Visibility = Visibility.Visible; // estado de consulta mostrado sem iniciar nova leitura
        await Settle(700);
        Shot((FrameworkElement)window.Content, Path.Combine(outDir, $"{tag}-inicializar-consultando.png"), scale);

        items.Single(item => item.ViewModel is CleanupViewModel).IsSelected = true;
        await Settle(2000);
        if (vm.Cleanup.RefreshCommand.ExecutionTask is { } analysis) await analysis;
        var cleanup = Descendant<CleanupPage>(window);
        await Settle(2500);
        var scroll = Descendants<ScrollBar>(cleanup).First(bar => bar.Orientation == Orientation.Vertical && bar.IsVisible);
        Shot((FrameworkElement)window.Content, Path.Combine(outDir, $"{tag}-scrollbar-parada.png"), scale);
        var idle = scroll.Opacity;
        var viewer = (ScrollViewer)scroll.TemplatedParent;
        viewer.ScrollToVerticalOffset(60);
        await Settle(250);
        Shot((FrameworkElement)window.Content, Path.Combine(outDir, $"{tag}-scrollbar-ativa.png"), scale);
        File.WriteAllText(Path.Combine(outDir, $"{tag}-scrollbar.txt"),
            $"ponteiro={viewer.IsMouseOver} parada={idle:0.00} ativa={scroll.Opacity:0.00} largura={scroll.ActualWidth} minimo={ScrollBarFade.IdleOpacity}");
        viewer.ScrollToTop();

        foreach (var box in Descendants<CheckBox>(cleanup).Where(box => box.IsChecked == true)) box.IsChecked = false;
        await Settle(400);
        Shot((FrameworkElement)window.Content, Path.Combine(outDir, $"{tag}-limpeza-sem-selecao.png"), scale);

        window.Width = 960;
        window.Height = 700;
        await Settle(600);
        viewer.ScrollToEnd();
        await Settle(400);
        Shot((FrameworkElement)window.Content, Path.Combine(outDir, $"{tag}-limpeza-estreita.png"), scale);
        items[0].IsSelected = true;
        await Settle(1200);
        Shot((FrameworkElement)window.Content, Path.Combine(outDir, $"{tag}-painel-estreito.png"), scale);
    }
}
