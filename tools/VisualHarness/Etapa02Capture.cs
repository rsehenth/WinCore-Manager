using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinCoreManager;
using WinCoreManager.Components;
using WinCoreManager.Helpers;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;

namespace VisualHarness;

// 1.1.5 Etapa 02: ícone 3D de atividade no cabeçalho e na sidebar. Estados reais do CleanupViewModel
// (análise/limpeza simuladas pelas propriedades de estado), navegação durante a operação e sidebar recolhida.
internal static partial class Program
{
    private static async Task CaptureEtapa02Async(MainWindow window, MainViewModel main, string directory, double scale)
    {
        Directory.CreateDirectory(directory);
        // A janela do harness pode não estar ativa; a captura mostra o movimento permitido pelo MotionGate.
        Motion.IsWindowActive = _ => true;
        var cleanup = main.Cleanup;
        var cleanupNav = main.NavItems.Single(item => ReferenceEquals(item.ViewModel, cleanup));
        var aboutNav = main.AboutNavItem;
        var themes = new (string File, AppTheme Theme, bool HighContrast)[]
        {
            ("escuro", AppTheme.Dark, false),
            ("claro", AppTheme.Light, false),
            ("full-black", AppTheme.FullBlack, false),
            ("full-white", AppTheme.FullWhite, false),
            ("alto-contraste", AppTheme.Light, true),
        };

        foreach (var (file, theme, highContrast) in themes)
        {
            ThemeResources.Install(Application.Current.Resources, theme, highContrast);
            cleanupNav.IsSelected = true;
            await Settle(400);
            window.UpdateLayout();
            var tile = Descendants<ContentControl>(window).Single(c => c.Name == "tile");
            var radio = Descendants<RadioButton>(window).Single(r => ReferenceEquals(r.DataContext, cleanupNav));
            var art = (ImageSource)Application.Current.FindResource("Art.cleanup");

            // Antes: o mesmo cabeçalho e a mesma sidebar com o ícone 2D anterior.
            tile.Content = art;
            radio.Tag = art;
            await Settle(150);
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"cleanup-{file}-antes-repouso.png"), scale);
            tile.Content = cleanup.Activity;
            radio.Tag = cleanup.Activity;
            await Settle(150);

            // Depois, repouso: sem movimento e sem indicador.
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"cleanup-{file}-depois-repouso.png"), scale);

            // Depois, atividade real: cabeçalho e sidebar animam juntos.
            cleanup.IsBusy = true;
            await Settle(700);
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"cleanup-{file}-depois-atividade.png"), scale);
            var icons = Descendants<ModuleActivityIcon>(window).Where(icon => icon.Kind == ModuleIcon.Cleanup).ToList();
            for (var i = 0; i < icons.Count; i++)
                Shot(icons[i], Path.Combine(directory, $"cleanup-{file}-atividade-{(icons[i].ActualWidth >= 40 ? "cabecalho" : "sidebar")}.png"), scale);

            // Navegação durante a operação: a página muda, a sidebar continua acompanhando a Limpeza.
            aboutNav.IsSelected = true;
            await Settle(600);
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"cleanup-{file}-navegacao-atividade.png"), scale);
            cleanupNav.IsSelected = true;
            await Settle(300);

            // Concluída: um movimento curto e depois repouso estático.
            cleanup.IsBusy = false;
            await Settle(1200);
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"cleanup-{file}-concluida.png"), scale);

            if (file is "escuro" or "claro")
            {
                // Sidebar recolhida: o indicador continua na faixa estreita, em operação.
                var panel = (FrameworkElement)window.FindName("SidebarPanel");
                Sidebar.SetIsCollapsed(panel, true);
                cleanup.IsBusy = true;
                await Settle(700);
                window.UpdateLayout();
                Shot((FrameworkElement)window.Content, Path.Combine(directory, $"cleanup-{file}-sidebar-recolhida-atividade.png"), scale);
                cleanup.IsBusy = false;
                await Settle(300);
                Sidebar.SetIsCollapsed(panel, false);
                await Settle(300);
            }
        }

        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        cleanupNav.IsSelected = true;
        await Settle(300);
        await CaptureEtapa02ModulesAsync(window, main, directory, scale);
        await RecordCleanupActivityAsync(window, cleanup, directory);
        File.WriteAllText(Path.Combine(directory, "README-EVIDENCIAS.txt"),
            "Capturas do XAML real do WinCore Manager (WPF) com VisualHarness --etapa02." + Environment.NewLine +
            "Limpeza nos cinco temas: antes (ícone 2D anterior), repouso, atividade, navegação durante a operação e conclusão." + Environment.NewLine +
            "Sidebar recolhida nos temas Escuro e Claro. Estados simulados pelas propriedades de estado da Limpeza; nenhuma limpeza real foi executada." + Environment.NewLine);
    }

    // Os seis módulos: repouso (o mesmo elemento 3D, sem indicador), atividade, espera estática e conclusão.
    // Os estados entram pelo mesmo rastreador que a operação real usa; nenhuma operação do módulo é executada.
    private static async Task CaptureEtapa02ModulesAsync(MainWindow window, MainViewModel main, string directory, double scale)
    {
        static NavItem? NavOf(MainViewModel main, object? viewModel) =>
            viewModel is null ? null : main.NavItems.FirstOrDefault(item => ReferenceEquals(item.ViewModel, viewModel));
        var modules = new (string Name, NavItem? Nav, ModuleActivityTracker? Tracker)[]
        {
            ("limpeza", NavOf(main, main.Cleanup), main.Cleanup.Activity),
            ("desinstalador", NavOf(main, main.Uninstallers), main.Uninstallers.Activity),
            ("manutencao", NavOf(main, main.Maintenance), main.Maintenance.Activity),
            ("benchmark", NavOf(main, main.Benchmark), main.Benchmark?.Activity),
            ("rede", NavOf(main, main.Network), main.Network?.Activity),
            ("central-apps", NavOf(main, main.Essentials), main.Essentials.Activity),
        };
        var themes = new (string File, AppTheme Theme)[] { ("escuro", AppTheme.Dark), ("claro", AppTheme.Light) };
        foreach (var (name, nav, tracker) in modules)
        {
            if (nav is null || tracker is null) continue;
            foreach (var (file, theme) in themes)
            {
                ThemeResources.Install(Application.Current.Resources, theme, false);
                nav.IsSelected = true;
                await Settle(500);
                window.UpdateLayout();
                var prefix = $"{name}-{file}";
                // Repouso: é o mesmo elemento 3D da atividade, na posição de descanso.
                Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{prefix}-repouso.png"), scale);
                // Antes do ajuste de tamanho da sidebar: mesmo ícone, sem a escala de apresentação.
                var sidebar = Descendants<ModuleActivityIcon>(window).Where(icon => icon.Kind == tracker.Icon && icon.ActualWidth < 40).ToList();
                foreach (var icon in sidebar) icon.FitToBounds = false;
                window.UpdateLayout();
                await Settle(200);
                ShotIcons(window, Path.Combine(directory, prefix), "repouso-antes", scale, tracker.Icon);
                foreach (var icon in sidebar) icon.FitToBounds = true;
                window.UpdateLayout();
                await Settle(200);
                ShotIcons(window, Path.Combine(directory, prefix), "repouso", scale, tracker.Icon);

                tracker.Begin();
                await Settle(700);
                window.UpdateLayout();
                Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{prefix}-atividade.png"), scale);
                ShotIcons(window, Path.Combine(directory, prefix), "atividade", scale, tracker.Icon);

                if (name == "manutencao")
                {
                    tracker.Wait(); // espera por autorização: indicação estática, sem movimento
                    await Settle(500);
                    window.UpdateLayout();
                    ShotIcons(window, Path.Combine(directory, prefix), "espera", scale, tracker.Icon);
                }

                tracker.End(true);
                await Settle(1200);
                window.UpdateLayout();
                ShotIcons(window, Path.Combine(directory, prefix), "concluida", scale, tracker.Icon);
            }
        }
    }

    private static void ShotIcons(MainWindow window, string prefix, string state, double scale, ModuleIcon kind)
    {
        // Só os ícones do módulo: cada um grava um arquivo próprio (cabeçalho e sidebar).
        var icons = Descendants<ModuleActivityIcon>(window).Where(icon => icon.Kind == kind).ToList();
        for (var i = 0; i < icons.Count; i++)
            Shot(icons[i], $"{prefix}-{state}-{(icons[i].ActualWidth >= 40 ? "cabecalho" : "sidebar")}.png", scale);
    }

    // Quadros curtos do cabeçalho em atividade, para a gravação de demonstração (ffmpeg monta o vídeo fora do app).
    private static async Task RecordCleanupActivityAsync(MainWindow window, CleanupViewModel cleanup, string directory)
    {
        var frames = Path.Combine(directory, "frames");
        Directory.CreateDirectory(frames);
        cleanup.IsBusy = true;
        var watch = Stopwatch.StartNew();
        var index = 0;
        while (watch.Elapsed < TimeSpan.FromSeconds(4))
        {
            await Settle(66); // deixa o WPF avançar os relógios entre os quadros
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(frames, $"{index:D4}.png"), 1);
            index++;
        }
        cleanup.IsBusy = false;
    }
}
