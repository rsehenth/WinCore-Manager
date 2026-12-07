using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// RC.22, Etapa 4: discos simulados com leitura controlada. Nada lê nem escreve no hardware.
// Os cartões de Sensores saem do StorageSensors real, alimentado por um WMI de fixture.
internal static partial class Program
{
    private static void ConfigureRc22DiskHealth(IServiceCollection services)
    {
        ConfigureNebula(services);
        services.AddSingleton<ISensorScheduler, Rc22StorageScheduler>();
        services.AddSingleton(DiskGate);
        services.AddSingleton(_ => new DiskHealthService(DiskGate.Read, DiskGate));
    }

    private static readonly Rc22DiskGate DiskGate = new();

    private sealed class Rc22DiskGate : TimeProvider
    {
        private TimeSpan skipped;
        internal ManualResetEventSlim Open { get; } = new(false);
        internal Func<DiskHealthReport> Next = () => Rc3Disks();
        internal int Calls;
        public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + skipped;
        internal void ExpireCache() => skipped += TimeSpan.FromSeconds(11);
        internal DiskHealthReport Read(CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            Open.Wait(token);
            return Next();
        }
    }

    private static async Task CaptureRc22DiskHealthAsync(MainWindow shell, MainViewModel main, string directory, string tag, double scale)
    {
        var model = App.Services!.GetRequiredService<DiskHealthViewModel>();
        var log = new List<string>();
        var logPath = Path.Combine(directory, $"{tag}-lifecycle.log");
        void Check(bool condition, string message)
        {
            log.Add((condition ? "OK   " : "FALHA ") + message);
            File.WriteAllLines(logPath, log);
            if (!condition) throw new InvalidOperationException(message);
        }
        void Navigate(object page) => main.NavItems.Single(item => ReferenceEquals(item.ViewModel, page)).IsSelected = true;
        void Capture(string name) => Shot((FrameworkElement)shell.Content, Path.Combine(directory, $"{tag}-{name}.png"), scale);

        async Task CloseDuringRead(string kind)
        {
            var watch = Stopwatch.StartNew();
            shell.Closed += (_, _) =>
            {
                log.Add($"OK   fechamento durante leitura {kind} em {watch.ElapsedMilliseconds} ms, com a aquisição ainda presa");
                File.WriteAllLines(logPath, log);
            };
            shell.Close();
            await Task.Delay(3000);
            Check(false, $"A janela não fechou durante a leitura {kind}.");
        }
        if (Args.ContainsKey("close-passive"))
        {
            Check(DiskGate.Calls == 1 && model.Disks.Count == 0, "leitura passiva inicial presa");
            await CloseDuringRead("passiva");
            return;
        }

        async Task<(SensorPanel Panel, MaintenancePage Page)> Shortcut()
        {
            Navigate(main.Sensors);
            await Settle(500);
            var sensors = Descendant<SensorPanel>(shell);
            Descendants<Button>(sensors).Single(button => Equals(button.Content, LocalizationService.Current["Sensors.DiskDetails"]))
                .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Settle(500);
            Check(ReferenceEquals(main.CurrentViewModel, main.Maintenance), "atalho de Sensores seleciona Manutenção");
            return (sensors, Descendant<MaintenancePage>(shell));
        }
        static DiskHealthCard Section(MaintenancePage page) => (DiskHealthCard)page.FindName("DiskSection");
        static object? Loading(DiskHealthCard card) =>
            typeof(DiskHealthCard).GetField("_loading", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(card);

        using (main.Sensors.HoldMonitoring())
        {
            Navigate(main.Sensors);
            await Settle(900);
            var panel = Descendant<SensorPanel>(shell);
            var scroll = (ScrollViewer)panel.FindName("SensorScroll");
            var list = (ItemsControl)panel.FindName("SensorGroups");
            ((FrameworkElement)list).BringIntoView();
            await Settle(300);
            Capture("sensors");
            var row = list.Items.OfType<SensorGroupRow>().First(item => item.Id.StartsWith("disk/", StringComparison.Ordinal));
            if (list.ItemContainerGenerator.ContainerFromItem(row) is FrameworkElement disk && scroll.Content is UIElement content)
                scroll.ScrollToVerticalOffset(disk.TranslatePoint(default, content).Y);
            await Settle(300);
            Capture("sensors-disks");
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + scroll.ViewportHeight);
            await Settle(300);
            Capture("sensors-rows");
            Check(panel.FindName("DiskSection") is null, "Sensores não contém mais a seção detalhada");

            // Carregamento: a primeira leitura continua presa na fixture.
            var (_, page) = await Shortcut();
            var section = Section(page);
            section.BringIntoView();
            await Settle(300);
            Check(DiskGate.Calls == 1 && model.Disks.Count == 0, "entrada em Manutenção durante leitura ativa não inicia outra");
            Capture("loading");

            for (var i = 0; i < 5; i++)
            {
                Navigate(main.Sensors);
                await Settle(80);
                Navigate(main.Maintenance);
                await Settle(80);
            }
            var left = Section(Descendant<MaintenancePage>(shell));
            Navigate(main.Sensors);
            await Settle(200);
            Check(Loading(left) is null, "cartão descarregado libera o próprio cancelamento");
            Check(DiskGate.Calls == 1, "navegação rápida durante o carregamento mantém uma única aquisição");

            // Retorno durante o carregamento: o atalho precisa ficar na seção depois que os discos chegam.
            (_, page) = await Shortcut();
            DiskGate.Open.Set();
            await Settle(900);
            section = Section(page);
            var pageScroll = (ScrollViewer)page.FindName("PageScroll");
            var top = section.TranslatePoint(default, (UIElement)pageScroll.Content).Y;
            Check(Math.Abs(pageScroll.VerticalOffset - Math.Min(top, pageScroll.ScrollableHeight)) <= 2,
                $"atalho posiciona a seção após o carregamento (offset {pageScroll.VerticalOffset:F0}, seção {top:F0}, máximo {pageScroll.ScrollableHeight:F0})");
            Check(model.Disks.Count != 0 && model.Status is null && DiskGate.Calls == 1, "resultado concluído com uma aquisição");
            Capture("maintenance");

            var refresh = (Button)section.FindName("RefreshButton");
            DiskGate.Open.Reset();
            DiskGate.ExpireCache();
            refresh.Command.Execute(null);
            await Settle(300);
            Check(!refresh.IsEnabled && DiskGate.Calls == 2 && model.Disks.Count != 0,
                "atualização manual em andamento: botão desabilitado e dados anteriores mantidos");
            Capture("refreshing");
            await model.LoadAsync(false);
            Check(DiskGate.Calls == 2, "leitura passiva durante a atualização manual não consulta de novo");
            DiskGate.Open.Set();
            await Settle(500);
            Check(refresh.IsEnabled && model.Status is null, "atualização manual concluída");

            DiskGate.Next = () => throw new InvalidOperationException("fixture");
            DiskGate.ExpireCache();
            refresh.Command.Execute(null);
            await Settle(500);
            Check(model.Disks.Count != 0 && model.Status == LocalizationService.Source("DiskHealth.Timeout"), "falha mantém os discos e informa");
            Capture("failure");

            DiskGate.Next = () => new(ReadingState.Available, [.. Rc3Disks().Disks.Take(1).Select(disk => disk with
            {
                Sample = new(ReadingState.Restricted, DiskHealthState.Unknown, "", []), Thermal = null
            })]);
            DiskGate.ExpireCache();
            refresh.Command.Execute(null);
            await Settle(500);
            Capture("unavailable");

            DiskGate.Next = () => new(ReadingState.Restricted, []);
            DiskGate.ExpireCache();
            refresh.Command.Execute(null);
            await Settle(500);
            Check(model.Disks.Count == 0 && model.Status == HardwareReading.StateLabel(ReadingState.Restricted), "acesso negado sem discos");
            Capture("denied");

            DiskGate.Next = () => Rc3Disks();
            DiskGate.Open.Reset();
            DiskGate.ExpireCache();
            refresh.Command.Execute(null);
            await Settle(200);
        }
        await CloseDuringRead("manual");
    }

    private sealed class Rc22StorageScheduler : ISensorScheduler
    {
        public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([EnumeratorCancellation] CancellationToken token)
        {
            using var storage = new StorageSensors(new Rc22Wmi(), new Rc22NoTemperature(), new Rc22Smart());
            while (!token.IsCancellationRequested)
            {
                var batch = storage.Read(token);
                yield return new(DateTimeOffset.Now, [.. batch.Groups], []);
                await Task.Delay(400, token);
            }
        }
    }

    private sealed class Rc22NoTemperature : IDiskTemperatures
    {
        public DiskTemperatureResult Read(uint number, string? privateSerial) => new(ReadingState.Unsupported, []);
    }

    private sealed class Rc22Smart : IDiskHealthProbe
    {
        public DiskHealthSample Read(uint number, string? privateSerial, uint? bus, bool mechanical) =>
            new(ReadingState.Available, DiskHealthState.Healthy, WindowsSmart.NvmeSource,
                [new("PowerHours", "999 h", Count: 999), new("Reallocated", "0", Count: 0)], mechanical ? 38 : 44, 91)
            { CollectedAt = DateTimeOffset.Now };
    }

    private sealed class Rc22Wmi : IHardwareWmi
    {
        private static WmiRow Row(string path, params (string Name, object? Value)[] values) =>
            new(path, values.ToDictionary(value => value.Name, value => value.Value));

        public WmiResult Read(string scope, string className, string columns, CancellationToken token, string? filter = null) =>
            new(ReadingState.Available, className switch
            {
                "MSFT_Disk" =>
                [
                    Row("disk0", ("Number", 0), ("Model", Sim("Example NVMe 1 TB")), ("Size", 1000UL), ("BusType", 17), ("SerialNumber", "FIXTURE-0"), ("HealthStatus", 0)),
                    Row("disk1", ("Number", 1), ("Model", Sim("Example HDD 8 TB")), ("Size", 8000UL), ("BusType", 11), ("SerialNumber", "FIXTURE-1"), ("HealthStatus", 0))
                ],
                "MSFT_PhysicalDisk" =>
                [
                    Row("physical0", ("Size", 1000UL), ("SerialNumber", "FIXTURE-0"), ("MediaType", 4)),
                    Row("physical1", ("Size", 8000UL), ("SerialNumber", "FIXTURE-1"), ("MediaType", 3))
                ],
                "MSFT_Partition" => [Row("", ("DiskNumber", 0), ("DriveLetter", 'C')), Row("", ("DiskNumber", 1), ("DriveLetter", 'D'))],
                "Win32_PerfFormattedData_PerfDisk_PhysicalDisk" =>
                [
                    Row("", ("Name", "0 C:"), ("PercentIdleTime", 92UL), ("DiskReadBytesPersec", 5_242_880UL), ("DiskWriteBytesPersec", 1_048_576UL)),
                    Row("", ("Name", "1 D:"), ("PercentIdleTime", 99UL), ("DiskReadBytesPersec", 0UL), ("DiskWriteBytesPersec", 4096UL))
                ],
                _ => []
            });

        public WmiResult Associated(string scope, string path, string association, string resultClass, string columns, CancellationToken token) =>
            new(ReadingState.Available, path.StartsWith("physical", StringComparison.Ordinal)
                ? [Row("", ("PowerOnHours", 4321UL), ("Wear", 3), ("ReadErrorsUncorrected", 0UL), ("WriteErrorsUncorrected", 0UL))]
                : []);
    }
}
