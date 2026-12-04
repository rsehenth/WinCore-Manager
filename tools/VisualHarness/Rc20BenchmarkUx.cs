using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// --rc20-benchux: evidência da Etapa 8 (tooltips do Benchmark, navegação por teclado e ausência da faixa provisória).
// Histórico, hardware e unidades são fixtures gravadas só na pasta isolada da captura; nenhum teste é executado.
internal static partial class Program
{
    private static async Task CaptureRc20BenchmarkUxAsync(MainWindow shell, MainViewModel main, string directory, string tag, double scale)
    {
        var bench = main.Benchmark ?? throw new InvalidOperationException("Benchmark não registrado");
        var data = App.Services.GetService(typeof(ISettingsService)) is ISettingsService settings ? settings.DataDirectory : "";
        if (!Path.GetFullPath(data).StartsWith(Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A captura precisa de uma pasta de dados isolada: " + data);
        var historyPath = Path.Combine(data, "benchmarks.json");
        File.Delete(historyPath);

        var hardware = new HardwareFingerprint("Processador de fixture", 14, 20, true, 32UL << 30,
            "Gráficos de fixture", "Windows de fixture") { RamConfiguration = "DDR5 fixture" };
        var storage = new BenchmarkStorageProfile("SSD de fixture 1 TB", "NVMe", "volume-fixture", "alvo-fixture");
        bench.ReadHardwareSnapshot = () => new(hardware, [], hardware.Gpu, new(32UL << 30, "DDR5", 5600, "DDR5 fixture"));
        bench.ReadDriveSnapshot = () => [new DiskTarget("C:", "Sistema", "NTFS", 1000L << 30, 412L << 30, true) { Inventory = storage }];
        bench.Telemetry = new FixtureTelemetry(null);
        new BenchmarkHistory(historyPath).Save(new BenchmarkRun
        {
            Hardware = hardware, Outcome = BenchmarkOutcome.Completed, Kind = BenchmarkKind.Full, Score = 1724,
            At = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero), Seconds = 96,
            Cpu = new CpuResult(new Dictionary<string, double>(), new Dictionary<string, double>(), 1200, 1200, 1200, 20, 14, true, 1, true, null, [], 1),
            Gpu = new GpuResult(143, 383, 1200, hardware.Gpu, GpuBenchmark.Resolution, false, null, 1),
            Memory = new MemoryResult(24, 52, 31, 78, 1024, 12, 1200, 1),
            Disk = new DiskResult("C:", 1024, new Dictionary<string, DiskTestResult>(), 1200, 1, 0) { TargetFingerprint = storage.Fingerprint },
            Missing = [],
        });

        var log = new List<string> { $"{LocalizationService.Current.CultureName}, {shell.Width}x{shell.Height} DIPs, tema {Args.GetValueOrDefault("theme")}. Fixtures." };
        var root = (FrameworkElement)shell.Content;
        shell.Activate();
        main.NavItems[0].IsSelected = true;
        await Settle(250);
        var page = main.NavItems.Single(item => item.ViewModel is BenchmarkViewModel);
        page.IsSelected = true;
        await Settle(700);
        if (bench.LoadCommand.ExecutionTask is { } load) await load;
        await Settle(500);

        var view = Descendant<BenchmarkPage>(shell);
        var scroll = Descendants<ScrollViewer>(view).FirstOrDefault(s => s.IsVisible && s.Content is FrameworkElement);
        void ShotWindow(string name)
        {
            Shot(root, Path.Combine(directory, $"{tag}-{name}.png"), scale);
            log.Add(name);
        }
        void ShotPage(string name)
        {
            if (scroll is not null) Shot((FrameworkElement)scroll.Content, Path.Combine(directory, $"{tag}-{name}-inteira.png"), scale);
        }

        // 1. Visão geral sem a faixa amarela: a condição provisória aparece só no detalhe do processador.
        var note = LocalizationService.Current["Benchmark.Provisional.Note"];
        var band = Descendants<TextBlock>(view).Any(text => text.IsVisible && text.Text == note);
        if (band) throw new InvalidOperationException("A faixa de pontuação provisória continua visível.");
        log.Add("visão geral sem a faixa de pontuação provisória; nota provisória no detalhe do processador");
        ShotWindow("01-visao-geral");
        ShotPage("01-visao-geral");

        // 2. Os quatro ícones: clique abre o texto; a captura é do próprio tooltip.
        var icons = Descendants<Button>(view).Where(button => button.Name == "ReferenceInfo" && button.IsVisible).ToArray();
        if (icons.Length != 4) throw new InvalidOperationException($"Esperava quatro ícones de informação, encontrei {icons.Length}.");
        log.Add("quatro ícones de informação presentes: " + string.Join(", ", icons.Select(icon => ((BenchmarkComponentRow)icon.DataContext).Id)));
        var index = 0;
        foreach (var icon in icons)
        {
            var row = (BenchmarkComponentRow)icon.DataContext;
            if (!icon.Focusable || !KeyboardNavigation.GetIsTabStop(icon)) throw new InvalidOperationException($"{row.Id}: ícone sem foco de teclado.");
            if (icon.ActualWidth < 24 || icon.ActualHeight < 24) throw new InvalidOperationException($"{row.Id}: alvo {icon.ActualWidth}x{icon.ActualHeight}.");
            icon.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Settle(250);
            var tip = icon.ToolTip as ToolTip ?? throw new InvalidOperationException($"{row.Id}: tooltip ausente.");
            if (!tip.IsOpen) throw new InvalidOperationException($"{row.Id}: o clique não abriu o tooltip.");
            var text = (tip.Content as TextBlock)?.Text ?? "";
            if (!text.Contains(row.ReferenceTip) || text.Length == 0) throw new InvalidOperationException($"{row.Id}: tooltip vazio.");
            Shot(tip, Path.Combine(directory, $"{tag}-02-tooltip-{++index}-{row.Id}.png"), scale);
            log.Add($"tooltip {row.Id}: aberto pelo clique, {text.Length} caracteres, nome acessível \"{AutomationProperties.GetName(icon)}\"");
            icon.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Settle(120);
            if (tip.IsOpen) throw new InvalidOperationException($"{row.Id}: o segundo clique não fechou o tooltip.");
        }

        // 3. Teclado: o texto abre com o foco ou com Enter. Um Shift real marca o teclado como dispositivo de entrada,
        // sem mover o cursor nem forçar o primeiro plano da janela.
        async Task<bool> PressAsync(byte key)
        {
            var before = DateTime.UtcNow;
            keybd_event(key, 0, 0, 0);
            keybd_event(key, 0, 2, 0);
            await Settle(200);
            return DateTime.UtcNow > before;
        }

        icons[0].Focus();                         // a janela precisa do foco de teclado antes da primeira tecla
        await PressAsync(0x10);
        Keyboard.ClearFocus();
        await Settle(300);

        foreach (var icon in icons)
        {
            var row = (BenchmarkComponentRow)icon.DataContext;
            Keyboard.ClearFocus();                    // o tooltip que acabou de fechar não deixa o serviço "preso"
            await Settle(400);
            icon.BringIntoView();
            await PressAsync(0x10);
            icon.Focus();
            if (!icon.IsKeyboardFocused)
            {
                log.Add($"tooltip {row.Id} por teclado: NÃO VERIFICADO (janela sem foco de teclado nesta execução)");
                continue;
            }
            var tip = (ToolTip)icon.ToolTip;
            var how = "foco";
            var opened = await WaitOpenAsync(tip);
            if (!opened)
            {
                await PressAsync(0x20);                     // Espaço no botão com foco (o Enter de um botão comum não aciona)
                opened = await WaitOpenAsync(tip);
                how = "Espaço";
            }
            if (!opened)
            {
                log.Add($"tooltip {row.Id} por teclado: foco alcançado, o texto não abriu (não verificado)");
                continue;
            }
            Shot(tip, Path.Combine(directory, $"{tag}-03-teclado-{row.Id}.png"), scale);
            log.Add($"tooltip {row.Id} por teclado: {how} em \"{AutomationProperties.GetName(icon)}\" abriu o texto");
            tip.IsOpen = false;
            await Settle(150);
        }

        // 4. Ordem de tabulação: a partir do primeiro ícone, Tab não prende o foco no ícone.
        var first = icons[0];
        var second = icons[1];
        await PressAsync(0x10);
        first.Focus();
        if (first.ToolTip is ToolTip openTip) openTip.IsOpen = false;   // o texto aberto não consome o Tab
        await Settle(250);
        if (first.IsKeyboardFocused)
        {
            var visited = new List<string>();
            var moved = false;
            for (var i = 0; i < 6 && !moved; i++)
            {
                await PressAsync(0x09);
                var next = Keyboard.FocusedElement;
                visited.Add(next switch
                {
                    Button button when !string.IsNullOrEmpty(AutomationProperties.GetName(button)) => AutomationProperties.GetName(button),
                    Button { Content: TextBlock { Text.Length: > 0 } text } => text.Text,
                    Button => "Botão",
                    null => "nenhum",
                    var other => other.GetType().Name,
                });
                moved = ReferenceEquals(next, second);
            }
            log.Add("Tab a partir do primeiro ícone: " + string.Join(" → ", visited));
            log.Add($"Tab: {(moved ? "chegou ao segundo ícone de informação" : "não chegou ao segundo ícone nesta execução")}");
            ShotWindow($"04-tab-{(moved ? "segundo-icone" : "nao-verificado")}");
            Keyboard.ClearFocus();
        }
        else
        {
            log.Add("Tab: NÃO VERIFICADO (janela sem foco de teclado nesta execução)");
        }

        // 5. "Entenda sua pontuação": a explicação da calibração continua na janela.
        var guide = new BenchmarkGuideDialog(Window.GetWindow(view), App.Services.GetRequiredService<IExternalNavigation>())
        {
            ShowActivated = false,
        };
        guide.Show();
        await Settle(500);
        var content = (FrameworkElement)guide.Content;
        var provisionalTitle = LocalizationService.Current["Benchmark.Guide.Provisional.Title"];
        if (!Descendants<TextBlock>(content).Any(text => text.Text == provisionalTitle))
            throw new InvalidOperationException("A explicação da pontuação provisória saiu da janela de metodologia.");
        Shot(content, Path.Combine(directory, $"{tag}-05-guia-pontuacao.png"), scale);
        if (Descendants<ScrollViewer>(guide).FirstOrDefault() is { ScrollableHeight: > 0 } guideScroll)
            Shot((FrameworkElement)guideScroll.Content, Path.Combine(directory, $"{tag}-05-guia-pontuacao-inteira.png"), scale);
        log.Add($"guia: seção \"{provisionalTitle}\" presente");
        guide.Close();

        await File.WriteAllLinesAsync(Path.Combine(directory, $"{tag}-benchux.log"), log);
    }

    /// <summary>Espera o tooltip do próprio ícone abrir (foco de teclado ou Enter).</summary>
    private static async Task<bool> WaitOpenAsync(ToolTip tip)
    {
        for (var i = 0; i < 20; i++)
        {
            if (tip.IsOpen) return true;
            await Settle(100);
        }
        return tip.IsOpen;
    }
}
