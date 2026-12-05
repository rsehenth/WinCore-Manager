using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// Etapa 7 da RC.20: temperaturas simuladas por provedor controlado; nada aquece nem lê o hardware.
internal static partial class Program
{
    private static void ConfigureRc20Sensors(IServiceCollection services)
    {
        ConfigureNebula(services);
        services.AddSingleton<Rc20SensorFixture>();
        services.AddSingleton<ISensorScheduler>(sp => sp.GetRequiredService<Rc20SensorFixture>());
        services.AddSingleton(_ => new DiskHealthService(_ => Rc20SensorDisks(), TimeProvider.System));
    }

    private static DiskHealthReport Rc20SensorDisks()
    {
        PhysicalDiskHealth Disk(int number, string model, string type, StorageMedia media, int celsius) =>
            new(new InventoryDevice($"disk/{number}", HardwareKind.Disk, Sim(model), DateTimeOffset.Now)
                    .Add(LocalizationService.Source("Message.Type"), type, "Fixture").Build(),
                new(ReadingState.Available, DiskHealthState.Healthy, "Fixture", [], celsius)
                { CollectedAt = DateTimeOffset.Now, TemperatureSource = "Fixture" })
            { Thermal = ThermalPolicy.Disk($"fixture-{number}", (uint)number, media, null) };
        return new(ReadingState.Available,
            [Disk(0, "Example NVMe 1 TB", "NVMe", StorageMedia.Ssd, 44), Disk(1, "Example HDD 8 TB", "HDD", StorageMedia.Hdd, 38)]);
    }

    private static async Task CaptureRc20SensorsAsync(MainWindow shell, MainViewModel main, string directory, string tag, double scale)
    {
        var fixture = App.Services.GetRequiredService<Rc20SensorFixture>();
        var vm = main.Sensors;
        var root = (FrameworkElement)shell.Content;
        var loc = LocalizationService.Current;
        var log = new List<string> { $"{loc.CultureName}, {shell.Width}x{shell.Height} DIPs, tema {Args.GetValueOrDefault("theme")}. Leituras sintéticas." };

        shell.Activate();
        main.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm)).IsSelected = true;
        await Settle(500);
        // A captura usa leituras sintéticas mesmo quando a janela perde o primeiro plano.
        using var monitoring = vm.HoldMonitoring();
        var page = Descendant<SensorPanel>(shell);
        var scroll = (ScrollViewer)page.FindName("SensorScroll");
        var section = (FrameworkElement)page.FindName("ThermalAlertSection");
        var cpuValue = (TextBlock)page.FindName("CpuTemperatureValue");

        async Task Phase(string phase)
        {
            fixture.Phase = phase;
            bool PhaseApplied() => fixture.LastSample is { } sample && sample.Phase == phase && vm.SnapshotAt == sample.At;
            for (var i = 0; i < 100 && !PhaseApplied(); i++) await Settle(50);
            Check(PhaseApplied(), $"No sensor sample for phase '{phase}' was applied.");
            await Settle(250);
        }
        async Task Capture(string name, double offset = 0)
        {
            scroll.ScrollToVerticalOffset(offset);
            await Settle(200);
            Shot(root, Path.Combine(directory, $"{tag}-{name}.png"), scale);
            log.Add(name);
        }
        double Offset(FrameworkElement element) => element.TranslatePoint(default, (UIElement)scroll.Content).Y;
        TextBlock Value(string text) => Descendants<TextBlock>(page).First(item => item.IsVisible && item.Text == text);
        Color Brush(string key) => ((SolidColorBrush)Application.Current.FindResource(key)).Color;
        void Expect(string text, string brush)
        {
            var color = ((SolidColorBrush)Value(text).Foreground).Color;
            if (color != Brush(brush)) throw new InvalidOperationException($"{text}: {color}, esperado {brush} {Brush(brush)}.");
        }
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        // Nova sessão: faixas sem nenhum alerta.
        await Phase("bands");
        vm.ShowCpuCores = true;
        await Settle(250);
        Check(vm.ThermalAlerts.Count == 0 && !section.IsVisible, "A new session must start without alerts.");
        Expect("12 °C", "AccentTextBrush");
        Expect("46 °C", "TextPrimaryBrush");
        Expect("83 °C", "WarningBrush");
        foreach (var brush in new[] { "AccentTextBrush", "TextPrimaryBrush", "WarningBrush", "DangerTextBrush" })
        {
            var contrast = Contrast(Brush(brush), Brush("CardBgBrush"));
            Check(contrast >= 4.5, $"{brush} contrast is {contrast:F2}:1.");
            log.Add(FormattableString.Invariant($"contraste {brush} sobre CardBg: {contrast:F2}:1"));
        }
        await Capture("01-nova-sessao-faixas");

        await Phase("critical");
        Check(vm.ThermalAlerts.Count == 3 && section.IsVisible, $"Expected CPU, GPU and disk alerts, got {vm.ThermalAlerts.Count}.");
        Check(((SolidColorBrush)cpuValue.Foreground).Color == Brush("DangerTextBrush"), "CPU summary is not red.");
        await Capture("02-cpu-acima-de-90");
        await Capture("03-multiplos-alertas", Offset(section));
        var groups = (ItemsControl)page.FindName("SensorGroups");
        await Capture("04-valores-criticos", Offset(groups));

        // Tooltip por teclado: o ícone do resumo e o do cartão são elementos estáveis.
        var cardIcon = Descendants<TextBlock>(section).First(item => item.Focusable && item.IsVisible);
        scroll.ScrollToVerticalOffset(Offset(section));
        await Settle(200);
        var headerIcon = Descendants<TextBlock>(page).First(item => item.Focusable && item.IsVisible);
        foreach (var (icon, name) in new[] { (headerIcon, "05-tooltip-resumo-cpu"), (cardIcon, "06-tooltip-alerta") })
        {
            Check(!string.IsNullOrWhiteSpace(AutomationProperties.GetName(icon)) &&
                !string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(icon)), "The alert icon has no accessible text.");
            Check(icon.Cursor is null || icon.Cursor == Cursors.Arrow, "A non-clickable alert changed the cursor.");
            var tooltip = await FocusByKeyboard(icon);
            if (tooltip is null && GetForegroundWindow() != new System.Windows.Interop.WindowInteropHelper(shell).Handle)
            {
                log.Add($"{name}: janela sem primeiro plano; tooltip por teclado NÃO verificado nesta execução.");
                continue;
            }
            Check(tooltip is not null, $"{name}: no tooltip on keyboard focus. focused={icon.IsKeyboardFocused} active={shell.IsActive} " +
                $"device={InputManager.Current.MostRecentInputDevice?.GetType().Name} text={((TextBlock)icon).Text.Length} popups={string.Join(",", PresentationSource.CurrentSources.Cast<PresentationSource>().Select(s => s.RootVisual?.GetType().Name))}");
            Shot(tooltip!, Path.Combine(directory, $"{tag}-{name}.png"), scale);
            log.Add($"{name}: foco por teclado abriu o tooltip; nome acessível: {AutomationProperties.GetName(icon)}");
        }
        Check(cardIcon.Focus() || !shell.IsActive, "The alert icon cannot take focus.");
        var focused = Keyboard.FocusedElement;
        await Phase("critical");
        Check(ReferenceEquals(focused, Keyboard.FocusedElement), "A new sample moved focus away from the alert.");
        Keyboard.ClearFocus();

        // Etapa 8: a linha do cartão de sensores é atualizada no lugar; o foco não é perdido nem recriado.
        var rowIcon = Descendants<TextBlock>(groups).First(item => item.Focusable && item.IsVisible);
        var rowFocused = rowIcon.Focus() && rowIcon.IsKeyboardFocused;
        var rowElement = Keyboard.FocusedElement;
        await Phase("critical");
        if (rowFocused && !shell.IsActive) rowFocused = false;
        Check(!rowFocused || ReferenceEquals(rowElement, Keyboard.FocusedElement), "A new sample moved focus away from the sensor row.");
        Keyboard.ClearFocus();
        log.Add(rowFocused
            ? "linha do cartão de sensores: foco do teclado mantido depois de uma nova amostra"
            : "linha do cartão de sensores: foco por teclado NÃO verificado (janela sem primeiro plano)");

        await Phase("normal");
        Check(vm.ThermalAlerts.Count == 3 && vm.ThermalAlerts.All(alert => !alert.ActiveNow), "Alerts must stay, inactive.");
        Check(((SolidColorBrush)cpuValue.Foreground).Color == Brush("TextPrimaryBrush"), "A normal CPU is still colored.");
        Check(vm.CpuAlert is { Peak: 94, Current: 45 }, "Peak or current value was lost.");
        await Capture("07-normal-com-alerta-persistente");
        await Capture("08-historico-nos-cartoes", Offset(section));

        await Phase("missing");
        Check(vm.ThermalAlerts.Count == 3 && vm.CpuAlert is { Current: null, Peak: 94 }, "The interruption erased an alert.");
        await Capture("09-sensor-indisponivel");
        await Capture("10-sensor-indisponivel-cartoes", Offset(section));

        main.NavItems[0].IsSelected = true;
        await Settle(600);
        Shot(root, Path.Combine(directory, $"{tag}-11-painel-inalterado.png"), scale);
        log.Add("11-painel-inalterado");
        main.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm)).IsSelected = true;
        await Phase("normal");
        page = Descendant<SensorPanel>(shell);
        scroll = (ScrollViewer)page.FindName("SensorScroll");
        section = (FrameworkElement)page.FindName("ThermalAlertSection");
        Check(vm.ThermalAlerts.Count == 3 && section.IsVisible, "Navigation lost the alerts.");
        await Capture("12-apos-navegacao");

        var disks = (FrameworkElement)page.FindName("DiskSection");
        await Capture("13-saude-dos-discos", Offset(disks));
        Check(scroll.ExtentWidth <= scroll.ViewportWidth + 1, "The page scrolls horizontally.");

        var other = loc.CultureName == "pt-BR" ? "en-US" : "pt-BR";
        loc.Apply(other);
        ApplyTheme(Args.GetValueOrDefault("theme") == "Light" ? "Dark" : "Light");
        await Settle(500);
        Check(vm.ThermalAlerts.Count == 3, "Language or theme change lost the alerts.");
        await Capture("14-apos-trocar-idioma-e-tema", Offset(section));
        log.Add("Alertas mantidos após navegação, troca de idioma e tema, interrupção e recuperação.");
        await File.WriteAllLinesAsync(Path.Combine(directory, $"{tag}-visual.log"), log);
    }

    /// <summary>Entrada real de Tab marca o teclado como dispositivo ativo; devolve o tooltip aberto.</summary>
    private static async Task<FrameworkElement?> FocusByKeyboard(FrameworkElement target)
    {
        Keyboard.ClearFocus();
        await Settle(150);
        // Shift real (inofensivo) marca o teclado como dispositivo ativo; só com o harness em primeiro plano.
        var hwnd = new System.Windows.Interop.WindowInteropHelper(Window.GetWindow(target)!).Handle;
        if (GetForegroundWindow() != hwnd) SetForegroundWindow(hwnd);
        await Settle(150);
        // Sem primeiro plano nada é digitado: quem chama registra o tooltip como não verificado.
        if (GetForegroundWindow() != hwnd) return null;
        keybd_event(0x10, 0, 0, 0);
        keybd_event(0x10, 0, 2, 0);
        await Settle(150);
        target.BringIntoView();
        target.Focus();
        for (var i = 0; i < 40; i++)
        {
            await Settle(100);
            foreach (PresentationSource popup in PresentationSource.CurrentSources)
                if (popup.RootVisual is FrameworkElement visual && Descendants<ToolTip>(visual).FirstOrDefault() is { IsOpen: true } tip)
                    return tip;
        }
        return null;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);

    private static int ProbeRc20Sensors(string directory)
    {
        Directory.CreateDirectory(directory);
        var wmi = new HardwareWmi();
        var smart = new WindowsSmart();
        var adapters = new DxgiGraphicsAdapters();
        using var cpu = new CpuTemperatureSensors(() => new LibreCpuTemperatureSession());
        using var gpu = new NvidiaSensors(adapters);
        using var storage = new StorageSensors(wmi, new WindowsDiskTemperatures(), smart);
        var session = new ThermalSession();
        var batches = new[] { cpu.Read(default), gpu.Read(default), storage.Read(default) };
        var groups = session.Annotate(batches.SelectMany(batch => batch.Groups).ToArray(), DateTimeOffset.Now);
        var lines = new List<string>
        {
            $"Coleta real somente leitura em {DateTimeOffset.Now:O}; processo elevado: {Environment.IsPrivilegedProcess}."
        };
        foreach (var group in groups)
            foreach (var reading in group.Readings.Concat(group.CpuCoreReadings).Where(reading => reading.Unit == "°C"))
                lines.Add(FormattableString.Invariant(
                    $"{group.Id.Split('/')[0]} | {reading.Label} | {reading.Display} | {reading.State} | {reading.Source} | limites {reading.Thermal?.ElevatedAt}/{reading.Thermal?.CriticalAt} | {reading.ThermalState?.Level}"));
        var health = new DiskHealthService(new WindowsStorageProvider(wmi), smart).ReadAsync(true).GetAwaiter().GetResult();
        foreach (var disk in health.Disks)
            lines.Add(FormattableString.Invariant(
                $"cartão de disco | {disk.Sample.Celsius} °C | declarado aviso {disk.Sample.NativeTemperature?.WarningLimit} crítico {disk.Sample.NativeTemperature?.CriticalLimit} | limites {disk.Thermal?.ElevatedAt}/{disk.Thermal?.CriticalAt}"));
        lines.Add($"Alertas após a coleta: {session.Alerts.Count}.");
        File.WriteAllLines(Path.Combine(directory, "coleta-real-sensores.log"), lines);
        return 0;
    }

    private sealed class Rc20SensorFixture : ISensorScheduler
    {
        public string Phase { get; set; } = "bands";
        public (string Phase, DateTimeOffset At)? LastSample { get; private set; }

        public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([EnumeratorCancellation] CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                var time = DateTimeOffset.Now;
                var phase = Phase;
                LastSample = (phase, time);
                yield return new(time, Build(phase, time), []);
                await Task.Delay(400, token);
            }
        }

        private static SensorGroup[] Build(string phase, DateTimeOffset time)
        {
            double? Pick(double bands, double critical, double normal) =>
                phase == "bands" ? bands : phase == "critical" ? critical : phase == "normal" ? normal : null;
            HardwareReading T(ThermalSensor? sensor, string id, string label, double? value, string source = "Fixture") =>
                HardwareReading.Create(id, label, value, source, time, "°C") with { Thermal = sensor };
            const string cpuId = "cpu/temperature/intelcpu/0";
            HardwareReading Core(string label, double? value) =>
                T(ThermalPolicy.Cpu(cpuId, label, 100), cpuId, label, value, CpuTemperatureSensors.Source);
            var gpu = ThermalPolicy.Gpu("gpu/0", "core", 93, 95);
            var disk = ThermalPolicy.Disk("fixture-0", 0, StorageMedia.Ssd, null)!;
            var gpuLabel = LocalizationService.Source("Message.GPUTemperature");
            return
            [
                new(cpuId, Sim("Example CPU 12-core"), [Core("CPU Package", Pick(46, 94, 45))])
                {
                    CpuCoreReadings = [Core("P-Core #1", Pick(12, 92, 44)), Core("P-Core #2", Pick(83, 88, 43)), Core("E-Core #1", Pick(38, 52, 36))]
                },
                new("gpu/0", Sim("Example GPU 12 GB"), [T(gpu, "gpu/0", gpuLabel, Pick(49, 91, 51)),
                    HardwareReading.Create("gpu/0", LocalizationService.Source("Message.GPUCoreClock"), 1665d, "Fixture", time, "MHz")]),
                new("disk/0", Sim("Example NVMe 1 TB"), [T(disk, "disk/0", LocalizationService.Source("Message.Temperature"), Pick(41, 76, 42)),
                    T(null, "disk/0", LocalizationService.Source("Message.TemperatureSensor0", 1), Pick(66, 80, 64))]),
                new("board/temperature/0", Sim("Example board"), [])
                {
                    TechnicalReadings = [T(null, "board/0", "Temperature #1", Pick(33, 34, 32))]
                }
            ];
        }
    }
}
