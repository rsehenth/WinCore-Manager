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
using WinCoreManager.Services.DiskSpace;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// 1.1.6 Etapa 02: disco da Análise Avançada de Espaço e Central de Apps refinada.
// `--phase antes` roda no build de base (sem os estados do disco); `--phase depois` (build com AFTER) liga estados e gravação.
// Todas as operações são simuladas: a análise usa um executor sintético e o rastreador da Central de Apps recebe os estados.
internal static partial class Program
{
    private static readonly (string File, AppTheme Theme, bool HighContrast)[] V116Themes =
    [
        ("escuro", AppTheme.Dark, false), ("claro", AppTheme.Light, false),
        ("full-black", AppTheme.FullBlack, false), ("full-white", AppTheme.FullWhite, false), ("alto-contraste", AppTheme.Light, true),
    ];

    private static async Task CaptureEtapa02V116Async(MainWindow window, MainViewModel main, string directory, double scale)
    {
        Directory.CreateDirectory(directory);
        var phase = Args.GetValueOrDefault("phase", "depois");
        var original = Motion.IsWindowActive;
        var log = new List<string>();
        var cleanupNav = main.NavItems.Single(item => ReferenceEquals(item.ViewModel, main.Cleanup));
        var appsNav = main.NavItems.Single(item => ReferenceEquals(item.ViewModel, main.Essentials));
        var panel = (FrameworkElement)window.FindName("SidebarPanel");

        foreach (var (file, theme, hc) in V116Themes)
        {
            ThemeResources.Install(Application.Current.Resources, theme, hc);
            Motion.IsWindowActive = _ => true; // a janela do harness pode não estar ativa; a Central de Apps usa o gate normal
            cleanupNav.IsSelected = true;
            await Settle(500);
            window.UpdateLayout();
            var card = Descendants<Border>(window).Single(item => item.Name == "AdvancedSpaceCard");
            ShotRegion((FrameworkElement)window.Content, card, Path.Combine(directory, $"disco-{file}-{phase}-repouso.png"), scale);
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"limpeza-{file}-{phase}.png"), 1);
#if AFTER
            if (phase == "depois") await CaptureDiskStatesAsync(window, main, cleanupNav, directory, scale, file, original, log);
            Motion.IsWindowActive = _ => true;
#endif
            await CaptureAppCenterAsync(window, main, cleanupNav, appsNav, panel, directory, scale, file, phase, theme is AppTheme.Dark or AppTheme.Light && !hc);
        }

        Motion.IsWindowActive = original;
#if AFTER
        if (phase == "depois") await RecordV116Async(window, main, cleanupNav, appsNav, directory);
#endif
        File.WriteAllLines(Path.Combine(directory, $"harness-{phase}.log"), log);
    }

    private static async Task CaptureAppCenterAsync(MainWindow window, MainViewModel main, NavItem cleanupNav, NavItem appsNav,
        FrameworkElement panel, string directory, double scale, string file, string phase, bool rich)
    {
        var tracker = main.Essentials.Activity;
        appsNav.IsSelected = true;
        await Settle(500);
        window.UpdateLayout();
        Shot((FrameworkElement)window.Content, Path.Combine(directory, $"apps-{file}-{phase}-selecionado-repouso.png"), 1);
        ShotKind(window, Path.Combine(directory, $"apps-{file}-{phase}-selecionado-repouso"), scale);

        tracker.Begin();
        foreach (var moment in new[] { "a", "b" }) // dois instantes do movimento
        {
            await Settle(moment == "a" ? 500 : 650);
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"apps-{file}-{phase}-selecionado-atividade-{moment}.png"), 1);
            ShotKind(window, Path.Combine(directory, $"apps-{file}-{phase}-selecionado-atividade-{moment}"), scale);
        }

        if (rich)
        {
            // Item não selecionado: a Central de Apps em atividade enquanto outra página está aberta.
            cleanupNav.IsSelected = true;
            await Settle(600);
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"apps-{file}-{phase}-nao-selecionado-atividade.png"), 1);
            ShotKind(window, Path.Combine(directory, $"apps-{file}-{phase}-nao-selecionado-atividade"), scale);
            appsNav.IsSelected = true;
            await Settle(400);

            Sidebar.SetIsCollapsed(panel, true);
            await Settle(700);
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"apps-{file}-{phase}-recolhida-atividade.png"), 1);
            ShotKind(window, Path.Combine(directory, $"apps-{file}-{phase}-recolhida-atividade"), scale);
            Sidebar.SetIsCollapsed(panel, false);
            await Settle(300);
        }

        tracker.End(true);
        await Settle(1200);
        window.UpdateLayout();
        ShotKind(window, Path.Combine(directory, $"apps-{file}-{phase}-concluida"), scale);
    }

    // Recorte de um elemento a partir da janela renderizada: renderizar um filho solto sai em branco quando ele não está na origem.
    private static void ShotRegion(FrameworkElement root, FrameworkElement element, string path, double scale)
    {
        root.UpdateLayout();
        var bounds = element.TransformToAncestor(root).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        var dpi = 96 * scale;
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * scale),
            (int)Math.Ceiling(root.ActualHeight * scale), dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var area = new Int32Rect((int)Math.Floor(bounds.X * scale), (int)Math.Floor(bounds.Y * scale),
            (int)Math.Ceiling(bounds.Width * scale), (int)Math.Ceiling(bounds.Height * scale));
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(new System.Windows.Media.Imaging.CroppedBitmap(bitmap, area)));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    // Só os ícones da Central de Apps (cabeçalho e sidebar), um arquivo para cada.
    private static void ShotKind(MainWindow window, string prefix, double scale)
    {
        var icons = Descendants<ModuleActivityIcon>(window).Where(icon => icon.Kind == ModuleIcon.AppCenter).ToList();
        foreach (var icon in icons)
            Shot(icon, $"{prefix}-{(icon.ActualWidth >= 40 ? "cabecalho" : "sidebar")}.png", scale);
    }

#if AFTER
    private static async Task CaptureDiskStatesAsync(MainWindow window, MainViewModel main, NavItem cleanupNav, string directory,
        double scale, string file, Func<Window, bool> original, List<string> log)
    {
        const long GB = 1_000_000_000;
        var drive = new DiskVolume(@"C:\", "Fixture", "synthetic-c", 512 * GB, 196 * GB);
        var target = new DiskScanTarget(drive);
        var complete = DiskResult(drive, partial: false);
        var first = complete.Largest[0];
        var folder = complete.Root.Children[0];
        using var step = new AutoResetEvent(false);
        var runs = 0;
        var space = new DiskSpaceWindow(new([target], true, false), (_, report, token) =>
        {
            var run = ++runs;
            report(new(target, 1, 1, 18_214, 1460, 84 * GB, TimeSpan.FromSeconds(2),
                [new(first.Path, first.LogicalBytes)], [new(folder.Path, folder.LogicalBytes)]));
            WaitHandle.WaitAny([step, token.WaitHandle], TimeSpan.FromSeconds(20));
            token.ThrowIfCancellationRequested();
            return new([complete], [], true, null, TimeSpan.FromSeconds(8));
        }) { Owner = window, Width = 900, Height = 600 };

        var card = () => Descendants<Border>(window).Single(item => item.Name == "AdvancedSpaceCard");
        var icon = () => Descendants<ModuleActivityIcon>(window).Single(item => item.Kind == ModuleIcon.Disk);
        space.Show();
        space.Activate();
        await Settle(600);
        // Estado real de ativação: com a janela de análise ativa a principal pode estar inativa; o gate considera a análise.
        log.Add($"{file}: main.IsActive={window.IsActive} space.IsActive={space.IsActive} gate(main)={original(window)} defaultGate(main)={Motion.IsWindowActive(window)}");
        if (!original(window)) Motion.IsWindowActive = _ => true; // sem ativação possível neste desktop, registra e segue
        else Motion.IsWindowActive = original;

        // Voltar à página com a análise aberta: o ícone relê o estado real da janela.
        var other = main.NavItems.First(item => !ReferenceEquals(item, cleanupNav));
        other.IsSelected = true;
        await Settle(300);
        cleanupNav.IsSelected = true;
        await Settle(700);
        window.UpdateLayout();
        log.Add($"{file}: window.Activity={space.Activity.Value} icon.Activity={icon().Activity} loop={icon().LoopState}");
        ShotRegion((FrameworkElement)window.Content, card(), Path.Combine(directory, $"disco-{file}-depois-atividade-a.png"), scale);
        await Settle(600);
        ShotRegion((FrameworkElement)window.Content, card(), Path.Combine(directory, $"disco-{file}-depois-atividade-b.png"), scale);

        space.CancelAnalysis();
        await Settle(1400);
        window.UpdateLayout();
        log.Add($"{file}: after cancel window.Activity={space.Activity.Value} icon.Activity={icon().Activity} loop={icon().LoopState}");
        ShotRegion((FrameworkElement)window.Content, card(), Path.Combine(directory, $"disco-{file}-depois-cancelada.png"), scale);

        ((Button)space.FindName("RefreshButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Settle(800);
        step.Set();
        await Settle(1500);
        window.UpdateLayout();
        log.Add($"{file}: after completion window.Activity={space.Activity.Value} icon.Activity={icon().Activity} loop={icon().LoopState}");
        ShotRegion((FrameworkElement)window.Content, card(), Path.Combine(directory, $"disco-{file}-depois-concluida.png"), scale);
        space.Close();
        await Settle(400);
        Motion.IsWindowActive = original;
    }

    // Quadros curtos para a gravação: disco (análise simulada) e Central de Apps em atividade. ffmpeg monta o vídeo fora do app.
    private static async Task RecordV116Async(MainWindow window, MainViewModel main, NavItem cleanupNav, NavItem appsNav, string directory)
    {
        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark, false);
        Motion.IsWindowActive = _ => true;
        const long GB = 1_000_000_000;
        var drive = new DiskVolume(@"C:\", "Fixture", "synthetic-c", 512 * GB, 196 * GB);
        var target = new DiskScanTarget(drive);
        var complete = DiskResult(drive, partial: false);
        using var step = new AutoResetEvent(false);
        var space = new DiskSpaceWindow(new([target], true, false), (_, _, token) =>
        {
            WaitHandle.WaitAny([step, token.WaitHandle], TimeSpan.FromSeconds(30));
            token.ThrowIfCancellationRequested();
            return new([complete], [], true, null, TimeSpan.FromSeconds(8));
        }) { Owner = window, Width = 900, Height = 600 };
        space.Show();
        cleanupNav.IsSelected = true;
        await Settle(300);
        main.NavItems.First(item => !ReferenceEquals(item, cleanupNav)).IsSelected = true;
        await Settle(200);
        cleanupNav.IsSelected = true;
        await Settle(500);
        await Frames(Path.Combine(directory, "frames-disco"), () => Descendants<Border>(window).Single(item => item.Name == "AdvancedSpaceCard"), 3.5, (FrameworkElement)window.Content);
        step.Set();
        await Settle(1200);
        space.Close();

        appsNav.IsSelected = true;
        await Settle(400);
        main.Essentials.Activity.Begin();
        await Settle(300);
        await Frames(Path.Combine(directory, "frames-apps"), () => (FrameworkElement)window.Content, 3.5);
        main.Essentials.Activity.End(true);
        Motion.IsWindowActive = _ => true;
    }

    private static async Task Frames(string folder, Func<FrameworkElement> target, double seconds, FrameworkElement? root = null)
    {
        Directory.CreateDirectory(folder);
        var watch = Stopwatch.StartNew();
        var index = 0;
        while (watch.Elapsed.TotalSeconds < seconds)
        {
            await Settle(40); // deixa o WPF avançar os relógios entre os quadros
            var element = target();
            element.UpdateLayout();
            var path = Path.Combine(folder, $"{index:D4}.png");
            if (root is null) Shot(element, path, 1); else ShotRegion(root, element, path, 2);
            index++;
        }
        File.WriteAllText(Path.Combine(folder, "fps.txt"), (index / watch.Elapsed.TotalSeconds).ToString("F3", System.Globalization.CultureInfo.InvariantCulture));
    }
#endif
}
