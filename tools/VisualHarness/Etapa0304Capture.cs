using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Models.Network;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Notifications;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// 1.1.5 Etapas 03-04: sino no cabeçalho do Painel, painel vazio e preenchido,
// seção de Notificações em Configurações, cinco temas, três idiomas e fluxo simulado.
internal static partial class Program
{
    private static async Task CaptureEtapa0304Async(MainWindow window, MainViewModel main, string directory, double scale)
    {
        var capturesDir = Path.Combine(directory, "capturas");
        var framesDir = Path.Combine(directory, "frames");
        Directory.CreateDirectory(capturesDir);
        Directory.CreateDirectory(framesDir);

        var notifications = main.Notifications;
        if (notifications is null)
            throw new InvalidOperationException("Notification service is not attached to MainViewModel.");

        var dashboardNav = main.NavItems.Single(item => ReferenceEquals(item.ViewModel, main.Dashboard));
        var settingsNav = main.NavItems.Single(item => ReferenceEquals(item.ViewModel, main.Settings));

        var themes = new (string File, AppTheme Theme, bool HighContrast)[]
        {
            ("escuro", AppTheme.Dark, false),
            ("claro", AppTheme.Light, false),
            ("full-black", AppTheme.FullBlack, false),
            ("full-white", AppTheme.FullWhite, false),
            ("alto-contraste", AppTheme.Light, true),
        };

        LocalizationService.Current.Apply(LocalizationService.Portuguese);
        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark, false);

        // 1. Painel de notificações vazio (Escuro e Claro).
        dashboardNav.IsSelected = true;
        await Settle(450);
        foreach (var (file, theme, hc) in themes.Take(2))
        {
            ThemeResources.Install(Application.Current.Resources, theme, hc);
            await Settle(250);
            main.Dashboard.NotificationCenter.IsOpen = true;
            await Settle(350);
            window.UpdateLayout();
            ShotPopup(window, Path.Combine(capturesDir, $"painel-vazio-{file}.png"), scale);
            main.Dashboard.NotificationCenter.IsOpen = false;
            await Settle(200);
        }

        // 2. Publicar resultados operacionais variados (valores simulados de domínio, sem executar nada no Windows).
        SeedShowcaseNotifications(notifications);
        main.Cleanup.Message = LocalizationService.Source("Cleanup.Result", 18, 0, 0,
            StorageSize.Format(1_420_000_000L, LocalizationService.SourceCulture));

        // 3. Sino + contador, painel preenchido e seção de Configurações nos 5 temas (PT-BR).
        foreach (var (file, theme, hc) in themes)
        {
            ThemeResources.Install(Application.Current.Resources, theme, hc);
            dashboardNav.IsSelected = true;
            await Settle(350);
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(capturesDir, $"dashboard-sino-{file}.png"), scale);

            var bell = Descendants<ToggleButton>(window).FirstOrDefault(b => b.Name == "NotificationBellButton");
            if (bell is not null)
                Shot(bell, Path.Combine(capturesDir, $"sino-contador-{file}.png"), scale);

            main.Dashboard.NotificationCenter.IsOpen = true;
            await Settle(350);
            window.UpdateLayout();
            ShotPopup(window, Path.Combine(capturesDir, $"painel-notificacoes-{file}.png"), scale);
            main.Dashboard.NotificationCenter.IsOpen = false;
            await Settle(200);

            settingsNav.IsSelected = true;
            await Settle(350);
            var settingsCard = Descendants<Border>(window).FirstOrDefault(b => b.Name == "NotificationSettings");
            settingsCard?.BringIntoView();
            await Settle(250);
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(capturesDir, $"configuracoes-notificacoes-{file}.png"), scale);
        }

        // 4. Localização completa em PT-BR, EN-US e ES-ES (Escuro).
        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark, false);
        var languages = new (string Tag, string Code)[]
        {
            ("pt-BR", LocalizationService.Portuguese),
            ("en-US", LocalizationService.English),
            ("es-ES", LocalizationService.Spanish),
        };
        foreach (var (tag, code) in languages)
        {
            LocalizationService.Current.Apply(code);
            dashboardNav.IsSelected = true;
            await Settle(350);
            main.Dashboard.NotificationCenter.IsOpen = true;
            await Settle(350);
            window.UpdateLayout();
            ShotPopup(window, Path.Combine(capturesDir, $"painel-idioma-{tag}.png"), scale);
            main.Dashboard.NotificationCenter.IsOpen = false;
            await Settle(200);

            settingsNav.IsSelected = true;
            await Settle(300);
            var settingsCard = Descendants<Border>(window).FirstOrDefault(b => b.Name == "NotificationSettings");
            settingsCard?.BringIntoView();
            await Settle(250);
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(capturesDir, $"configuracoes-idioma-{tag}.png"), scale);
        }

        // 5. Quadros de demonstração: operação simulada termina em segundo plano e clique abre resultado.
        LocalizationService.Current.Apply(LocalizationService.Portuguese);
        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark, false);
        notifications.ClearRecent();
        dashboardNav.IsSelected = true;
        await Settle(350);

        var frameIndex = 0;
        async Task HoldFramesAsync(int count, bool includePopup = false)
        {
            for (var i = 0; i < count; i++)
            {
                await Settle(50);
                window.UpdateLayout();
                ShotWindowWithPopup(window, Path.Combine(framesDir, $"{frameIndex++:D4}.png"), includePopup);
            }
        }

        // Cena 1: Painel sem notificações (usuário fora da Limpeza).
        await HoldFramesAsync(12);

        // Cena 2: Limpeza simulada em atividade (ícone 3D na sidebar) enquanto usuário está no Painel.
        main.Cleanup.IsBusy = true;
        await HoldFramesAsync(16);

        // Cena 3: Operação encerra em segundo plano -> contador aparece no sino.
        main.Cleanup.IsBusy = false;
        main.Cleanup.Message = LocalizationService.Source("Cleanup.Result", 18, 0, 0,
            StorageSize.Format(1_420_000_000L, LocalizationService.SourceCulture));
        var demoOpId = "demo:cleanup:bg";
        notifications.Publish(ModuleNotificationFactory.ForCleanupFiles(
            demoOpId,
            new CleanupFileResult([new CleanupCategoryResult("Temp", 18, 0, 0, 0, 1_420_000_000L, [], 2)], Cancelled: false),
            alreadyPlayedSound: false));
        await Settle(250);
        await HoldFramesAsync(14);

        // Cena 4: Usuário abre a central de notificações no Painel.
        main.Dashboard.NotificationCenter.IsOpen = true;
        await Settle(250);
        await HoldFramesAsync(18, includePopup: true);

        // Cena 5: Clique na notificação marca como lida e abre o resultado na Limpeza (sem reexecutar).
        var demoItem = notifications.FindById(demoOpId);
        if (demoItem is not null)
            main.Dashboard.NotificationCenter.OpenNotificationCommand.Execute(demoItem);
        await Settle(350);
        await HoldFramesAsync(18);

        // 6. Verificação segura da integração nativa real com Shell_NotifyIconW (sem alterar configurações do Windows).
        var nativeLog = new List<string>
        {
            $"Timestamp: {DateTimeOffset.Now:O}",
            $"OS: {Environment.OSVersion}",
            $"ProcessElevated: {Environment.IsPrivilegedProcess}",
            $"PortableMode: {main.Settings.PortableMode}",
        };
        try
        {
            using var tray = new SystemTray(window, () => false, _ => { }, () => { });
            var registered = tray.TryRegister();
            nativeLog.Add($"TrayRegistered: {registered}");
            if (registered)
            {
                var accepted = tray.TryShowNotification(new TrayNotificationRequest(
                    LocalizationService.Current["Notification.Cleanup.Files.TitleSuccess"],
                    LocalizationService.Current.Format("Notification.Cleanup.Files.SummaryFreed",
                        StorageSize.Format(1_420_000_000L, LocalizationService.Current.Culture)),
                    TrayNotificationIcon.Info,
                    Silent: true,
                    OperationId: "probe:tray:verify"));
                nativeLog.Add($"ShellNotifyAccepted: {accepted}");
                nativeLog.Add("Note: Shell acceptance does not confirm visual display (controlled by Windows Focus Assist / notification settings).");
                await Settle(300);
            }
        }
        catch (Exception ex)
        {
            nativeLog.Add($"TrayProbeException: {ex.GetType().Name}: {ex.Message}");
        }
        File.WriteAllLines(Path.Combine(directory, "native-tray-check.txt"), nativeLog);
    }

    private static async Task CaptureEtapa04ABellAsync(MainWindow window, MainViewModel main, string directory, double scale)
    {
        var capturesDir = Path.Combine(directory, "capturas");
        Directory.CreateDirectory(capturesDir);
        var notifications = main.Notifications
            ?? throw new InvalidOperationException("Notification service is not attached to MainViewModel.");

        SeedShowcaseNotifications(notifications);
        LocalizationService.Current.Apply(LocalizationService.Portuguese);

        var dashboardNav = main.NavItems.Single(item => ReferenceEquals(item.ViewModel, main.Dashboard));
        var settingsNav = main.NavItems.Single(item => ReferenceEquals(item.ViewModel, main.Settings));
        var themes = new (string File, AppTheme Theme, bool HighContrast)[]
        {
            ("escuro", AppTheme.Dark, false),
            ("claro", AppTheme.Light, false),
            ("alto-contraste", AppTheme.Light, true),
        };

        foreach (var (file, theme, hc) in themes)
        {
            ThemeResources.Install(Application.Current.Resources, theme, hc);

            // Expandida no Dashboard (confirma remoção do cabeçalho e posicionamento no rodapé da sidebar).
            main.IsSidebarCollapsed = false;
            dashboardNav.IsSelected = true;
            await Settle(350);
            window.UpdateLayout();
            ShotWindowWithPopup(window, Path.Combine(capturesDir, $"etapa04a-expandida-dashboard-{file}.png"), includePopup: false);

            // Expandida em outra página (Configurações) com painel aberto para direita e para cima.
            settingsNav.IsSelected = true;
            await Settle(300);
            main.NotificationCenter.IsOpen = true;
            await Settle(350);
            window.UpdateLayout();
            ShotWindowWithPopup(window, Path.Combine(capturesDir, $"etapa04a-expandida-painel-outra-pagina-{file}.png"), includePopup: true);
            main.NotificationCenter.IsOpen = false;
            await Settle(200);

            // Recolhida: sino imediatamente acima do hambúrguer, sem sobrepor selo de modo nem itens.
            main.IsSidebarCollapsed = true;
            dashboardNav.IsSelected = true;
            await Settle(400);
            window.UpdateLayout();
            ShotWindowWithPopup(window, Path.Combine(capturesDir, $"etapa04a-recolhida-dashboard-{file}.png"), includePopup: false);

            // Recolhida com painel aberto para direita e para cima.
            main.NotificationCenter.IsOpen = true;
            await Settle(350);
            window.UpdateLayout();
            ShotWindowWithPopup(window, Path.Combine(capturesDir, $"etapa04a-recolhida-painel-{file}.png"), includePopup: true);
            main.NotificationCenter.IsOpen = false;
            await Settle(200);
        }

        main.IsSidebarCollapsed = false;
    }

    private static void SeedShowcaseNotifications(IOperationNotificationService notifications)
    {
        notifications.ClearRecent();
        // Mais antigas primeiro (a mais recente aparece no topo).
        notifications.Publish(ModuleNotificationFactory.ForBenchmarkRun(
            new BenchmarkRun { Id = "demo-bench", Kind = BenchmarkKind.Full, Outcome = BenchmarkOutcome.Completed, Score = 1480 },
            hasMeasuredData: true, alreadyPlayedSound: false));
        notifications.Publish(ModuleNotificationFactory.ForAppInstall(
            "demo-appcenter",
            new AppInstallReport([new AppInstallProgress("7zip", AppInstallState.Failed)], QueueBlocked: false, HistoryIncomplete: false),
            requestedCount: 1, alreadyPlayedSound: false)!);
        notifications.Publish(ModuleNotificationFactory.ForMaintenanceTool(
            "demo-maint", "sfc_scannow", new MaintenanceDiagnostic(MaintenanceFinding.SfcClean), alreadyPlayedSound: false));
        notifications.Publish(ModuleNotificationFactory.ForNetworkScan(
            "demo-net", ScanOutcome.Completed, detectedCount: 12, runId: "demo-scan"));
        notifications.Publish(ModuleNotificationFactory.ForUpdateBatch(
            "demo-updates", succeeded: 3, failed: 1, cancelled: 0, inconclusive: 0, notStarted: 0,
            hasInterrupted: false, cancelRequested: false, restartRequired: true, alreadyPlayedSound: false));
        notifications.Publish(ModuleNotificationFactory.ForCleanupFiles(
            "demo-cleanup",
            new CleanupFileResult([new CleanupCategoryResult("Temp", 18, 0, 0, 0, 1_420_000_000L, [], 2)], Cancelled: false),
            alreadyPlayedSound: false));

        // Marca duas antigas como lidas para demonstrar diferença visual lida/não lida.
        notifications.MarkAsRead("demo-bench");
        notifications.MarkAsRead("demo-maint");
    }

    private static void ShotPopup(MainWindow window, string path, double scale)
    {
        var popup = Descendants<Popup>(window).FirstOrDefault(p => p.Name == "NotificationCenterPopup");
        if (popup?.Child is FrameworkElement child && child.ActualWidth > 0 && child.ActualHeight > 0)
        {
            Shot(child, path, scale);
            return;
        }
        Shot((FrameworkElement)window.Content, path, scale);
    }

    private static void ShotWindowWithPopup(MainWindow window, string path, bool includePopup)
    {
        var root = (FrameworkElement)window.Content;
        root.UpdateLayout();
        var w = Math.Max(1, (int)Math.Round(root.ActualWidth));
        var h = Math.Max(1, (int)Math.Round(root.ActualHeight));
        var area = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        var visual = new DrawingVisual();
        using (var ctx = visual.RenderOpen())
        {
            ctx.DrawRectangle((Brush)Application.Current.FindResource("WindowBgBrush"), null, area);
            ctx.DrawRectangle(new VisualBrush(root)
            {
                Stretch = Stretch.None,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = area,
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = area,
            }, null, area);
            if (includePopup)
            {
                var popup = Descendants<Popup>(window).FirstOrDefault(p => p.Name == "NotificationCenterPopup");
                var bell = Descendants<ToggleButton>(window).FirstOrDefault(b => b.Name == "NotificationBellButton");
                var sidebar = window.FindName("SidebarPanel") as FrameworkElement;
                if (popup?.Child is FrameworkElement child && bell is not null && child.ActualWidth > 0 && child.ActualHeight > 0)
                {
                    var bellTopLeft = bell.TransformToAncestor(root).Transform(new Point(0, 0));
                    var sidebarRight = sidebar?.ActualWidth ?? (bellTopLeft.X + bell.ActualWidth);
                    var px = Math.Clamp(sidebarRight + 8, 8, Math.Max(8, root.ActualWidth - child.ActualWidth - 8));
                    var py = Math.Clamp(bellTopLeft.Y + bell.ActualHeight + 6 - child.ActualHeight, 8, Math.Max(8, root.ActualHeight - child.ActualHeight - 8));
                    var childArea = new Rect(0, 0, child.ActualWidth, child.ActualHeight);
                    ctx.DrawRectangle(new VisualBrush(child)
                    {
                        Stretch = Stretch.None,
                        AlignmentX = AlignmentX.Left,
                        AlignmentY = AlignmentY.Top,
                        ViewboxUnits = BrushMappingMode.Absolute,
                        Viewbox = childArea,
                        ViewportUnits = BrushMappingMode.Absolute,
                        Viewport = new Rect(px, py, child.ActualWidth, child.ActualHeight),
                    }, null, new Rect(px, py, child.ActualWidth, child.ActualHeight));
                }
            }
        }
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
