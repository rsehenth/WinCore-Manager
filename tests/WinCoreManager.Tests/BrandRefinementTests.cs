using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinCoreManager.Models;
using WinCoreManager.Services;

namespace WinCoreManager.Tests;

/// <summary>Identidade nova: tema padrão e persistência, quadros do ícone, arte da Limpeza e scrollbar discreta.</summary>
public class BrandRefinementTests
{
    [Theory]
    [InlineData(null, AppTheme.Light)]
    [InlineData("", AppTheme.Light)]
    [InlineData("azul", AppTheme.Light)]
    [InlineData("7", AppTheme.Light)]
    [InlineData("Dark", AppTheme.Dark)]
    [InlineData("light", AppTheme.Light)]
    public void Sem_preferencia_valida_o_tema_e_Light_e_a_escolha_explicita_vale(string? saved, AppTheme expected) =>
        Assert.Equal(expected, ThemeService.Parse(saved));

    [Fact]
    public void A_escolha_de_tema_persiste_entre_aberturas_sem_apagar_o_resto()
    {
        var root = Path.Combine(Path.GetTempPath(), "wincore-theme-" + Guid.NewGuid().ToString("N"));
        try
        {
            SettingsService Open() => new(Path.Combine(root, "settings"), Path.Combine(root, "local"));
            var first = Open();
            Assert.Equal(AppTheme.Light, ThemeService.Parse(first.Settings.Theme));
            first.Settings.CheckUpdatesOnStartup = false;
            foreach (var choice in new[] { AppTheme.Dark, AppTheme.Light })
            {
                var settings = Open();
                settings.Settings.CheckUpdatesOnStartup = false;
                settings.Settings.Theme = choice.ToString();
                settings.Save();
                var reopened = Open();
                Assert.Equal(choice, ThemeService.Parse(reopened.Settings.Theme));
                Assert.False(reopened.Settings.CheckUpdatesOnStartup);
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public Task O_icone_tem_todos_os_quadros() => WpfTestThread.Run(() =>
    {
        using var stream = Application.GetResourceStream(
            new Uri("pack://application:,,,/WinCoreManager;component/Assets/app.ico"))!.Stream;
        var frames = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
        Assert.Equal([16, 20, 24, 32, 40, 48, 64, 128, 256], frames.Select(f => f.PixelWidth).Order());
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_arte_da_Limpeza_troca_com_a_skin() => WpfTestThread.Run(() =>
    {
        try
        {
            string Art() => ((ImageBrush)Application.Current.FindResource("CleanupArtBrush")).ImageSource.ToString();
            ThemeResources.Install(Application.Current.Resources, AppTheme.Light, highContrast: false);
            Assert.EndsWith("limpeza-light.png", Art());
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark, highContrast: false);
            Assert.EndsWith("reciclagem-3d.png", Art());
        }
        finally { ThemeResources.Install(Application.Current.Resources, AppTheme.Light); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_scrollbar_e_discreta_parada_e_continua_rolando() => WpfTestThread.Run(async () =>
    {
        var viewer = new ScrollViewer { Content = new Border { Height = 2000 } };
        var window = new Window { Content = viewer, Width = 200, Height = 200, Left = -4000, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Task.Delay(1500);
            var bar = (ScrollBar)viewer.Template.FindName("PART_VerticalScrollBar", viewer);
            Assert.True(bar.IsVisible);
            Assert.Equal(10, bar.ActualWidth);
            if (SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast && !viewer.IsMouseOver)
            {
                Assert.InRange(bar.Opacity, 0.2, 0.35);
                viewer.ScrollToVerticalOffset(500);
                await Task.Delay(200);
                Assert.True(bar.Opacity > 0.9, $"rolagem não revelou a barra: {bar.Opacity}");
            }

            ScrollBar.PageDownCommand.Execute(null, bar);
            viewer.ScrollToEnd();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(viewer.ScrollableHeight, viewer.VerticalOffset);
        }
        finally { window.Close(); }
    });
}
