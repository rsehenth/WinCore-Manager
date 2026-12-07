using System.Globalization;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using Xunit.Abstractions;
using static WinCoreManager.Tests.HardwareInventoryTests;

namespace WinCoreManager.Tests;

// RC.22, Etapa 4. Tudo aqui é simulado: nenhum teste abre um disco real. A contagem mede chamadas ao
// provedor SMART e passagens pelo cache real de WindowsSmart, não transações físicas no barramento.
public sealed class Rc22DiskHealthTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Smart_queries_are_shared_between_sensors_and_maintenance()
    {
        var clock = new Clock();
        var wmi = new TestHardwareWmi();
        // Dois dispositivos com o mesmo modelo: a identidade vem do número e do serial.
        wmi.Add("MSFT_Disk", Disk(0, 17, "SERIAL-A"), Disk(1, 11, "SERIAL-B"));
        var probe = new CountingProbe(clock);
        var service = new DiskHealthService(new WindowsStorageProvider(wmi), probe, clock);
        var model = new DiskHealthViewModel(service);
        StorageSensors Sensors() => new(wmi, new NoTemperature(), probe);
        var seenRequests = 0;
        var seenQueries = 0;
        void Step(string name, int requests, int queries)
        {
            var asked = probe.Requests - seenRequests;
            var made = probe.Queries - seenQueries;
            seenRequests = probe.Requests;
            seenQueries = probe.Queries;
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{name} | solicitações {asked} | acertos de cache {asked - made} | consultas ao provedor {made}"));
            Assert.Equal((requests, queries), (asked, made));
        }

        using var sensors = Sensors();
        sensors.Read(default);
        Step("Consulta inicial (Sensores, 2 discos de modelo igual)", 2, 2);
        await model.LoadAsync(false);
        Step("Navegação Sensores → Manutenção dentro de 10 s", 2, 0);
        Assert.Equal(2, model.Disks.Count);
        sensors.Read(default);
        Step("Retorno a Sensores (lote de 45 s)", 0, 0);
        await model.LoadAsync(false);
        Step("Retorno à Manutenção (cache do serviço)", 0, 0);
        await model.LoadAsync(true);
        Step("Atualização manual dentro de 10 s", 0, 0);

        clock.Now += TimeSpan.FromSeconds(10);
        await model.LoadAsync(false);
        Step("Leitura passiva após 10 s (o cache passivo não expira)", 0, 0);
        await model.LoadAsync(true);
        Step("Atualização manual após 10 s", 2, 2);

        using (var later = Sensors()) later.Read(default);
        Step("Nova coleta de Sensores logo após a atualização", 2, 0);
        clock.Now += TimeSpan.FromSeconds(10);
        using (var expired = Sensors()) expired.Read(default);
        Step("Nova coleta de Sensores após a expiração", 2, 2);

        wmi.Add("MSFT_Disk", Disk(0, 17, "SERIAL-A"), Disk(1, 11, "SERIAL-C"));
        using (var changed = Sensors()) changed.Read(default);
        Step("Dispositivo trocado no número 1", 2, 1);
        wmi.Add("MSFT_Disk", Disk(0, 17, "SERIAL-A"));
        clock.Now += TimeSpan.FromSeconds(1);
        using (var removed = Sensors()) Assert.DoesNotContain(removed.Read(default).Groups, group => group.Id == "disk/1");
        Step("Dispositivo 1 removido", 1, 0);
        clock.Now += TimeSpan.FromSeconds(10);
        await model.LoadAsync(true);
        Step("Atualização manual com um disco restante", 1, 1);
        Assert.Single(model.Disks);

        output.WriteLine($"Total | solicitações {probe.Requests} | acertos {probe.Requests - probe.Queries} | consultas {probe.Queries}");
    }

    [Fact]
    public async Task Simultaneous_reads_of_one_device_make_one_provider_query()
    {
        var probe = new CountingProbe(new Clock());
        using var release = new ManualResetEventSlim();
        probe.Gate = release;
        var first = Task.Run(() => probe.Read(0, "SERIAL-A", 17, false));
        Assert.True(probe.Started.Wait(TimeSpan.FromSeconds(2)));
        var second = Task.Run(() => probe.Read(0, "SERIAL-A", 17, false));
        release.Set();
        Assert.Same(await first, await second);
        Assert.Equal((2, 1), (probe.Requests, probe.Queries));
        output.WriteLine("Leituras simultâneas | solicitações 2 | acertos 1 | consultas 1");
    }

    [Fact]
    public async Task Returning_while_loading_and_refreshing_twice_share_one_read()
    {
        using var read = new GatedRead();
        var model = new DiskHealthViewModel(new DiskHealthService(read.Read, TimeProvider.System));
        using var left = new CancellationTokenSource();
        var abandoned = model.LoadAsync(false, left.Token);
        read.WaitStarted();
        left.Cancel();
        await abandoned;
        Assert.Empty(model.Disks);

        var returned = model.LoadAsync(false);
        var manual = model.LoadAsync(true);
        var again = model.LoadAsync(true);
        read.Release();
        await Task.WhenAll(returned, manual, again);

        Assert.Equal(1, read.Calls);
        Assert.Equal(2, model.Disks.Count);
        Assert.Null(model.Status);
    }

    [Fact]
    public async Task Shutdown_during_a_passive_read_does_not_wait_and_blocks_later_reads()
    {
        using var read = new GatedRead();
        var model = new DiskHealthViewModel(new DiskHealthService(read.Read, TimeProvider.System));
        var passive = model.LoadAsync(false);
        read.WaitStarted();
        model.Stop();
        await passive.WaitAsync(TimeSpan.FromSeconds(2)); // a aquisição continua presa
        await model.LoadAsync(true);
        Assert.Equal(1, read.Calls);
        Assert.Empty(model.Disks);
    }

    [Fact]
    public async Task Failed_and_denied_reads_are_reported_without_erasing_known_disks()
    {
        var clock = new Clock();
        var report = Rc3FunctionalTests.TestDisks();
        Func<DiskHealthReport> next = () => throw new InvalidOperationException("fixture");
        var model = new DiskHealthViewModel(new DiskHealthService(_ => next(), clock));

        await model.LoadAsync(false);
        Assert.Empty(model.Disks);
        Assert.Equal(LocalizationService.Source("DiskHealth.Timeout"), model.Status);

        next = () => new(ReadingState.Restricted, []);
        await model.LoadAsync(true);
        Assert.Equal(HardwareReading.StateLabel(ReadingState.Restricted), model.Status);

        next = () => report;
        clock.Now += TimeSpan.FromSeconds(10);
        await model.LoadAsync(true);
        Assert.Null(model.Status);

        next = () => throw new InvalidOperationException("fixture");
        clock.Now += TimeSpan.FromSeconds(10);
        await model.LoadAsync(true);
        Assert.Equal(report.Disks.Count, model.Disks.Count);
        Assert.Equal(LocalizationService.Source("DiskHealth.Timeout"), model.Status);
        Assert.Equal(ReadingState.Restricted, WindowsDiskTemperatures.Error(5));
    }

    private static WmiRow Disk(int number, int bus, string serial) =>
        R(("Number", number), ("Size", 1000UL), ("BusType", bus), ("SerialNumber", serial), ("Model", "Same Model"));

    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class CountingProbe(TimeProvider clock) : IDiskHealthProbe
    {
        private readonly WindowsSmart smart = new(clock);
        private int requests;
        private int queries;
        internal ManualResetEventSlim? Gate;
        internal ManualResetEventSlim Started { get; } = new();
        internal int Requests => requests;
        internal int Queries => queries;

        public DiskHealthSample Read(uint number, string? privateSerial, uint? bus, bool mechanical)
        {
            Interlocked.Increment(ref requests);
            return smart.Cached(number, privateSerial!, bus, mechanical, () =>
            {
                Interlocked.Increment(ref queries);
                Started.Set();
                Gate?.Wait(TimeSpan.FromSeconds(5));
                return new(ReadingState.Available, DiskHealthState.Healthy, "Fixture", []);
            });
        }
    }

    private sealed class NoTemperature : IDiskTemperatures
    {
        public DiskTemperatureResult Read(uint number, string? privateSerial) => new(ReadingState.Unsupported, []);
    }

    private sealed class GatedRead : IDisposable
    {
        private readonly ManualResetEventSlim release = new();
        private readonly ManualResetEventSlim started = new();
        internal int Calls;
        internal DiskHealthReport Read(CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            started.Set();
            release.Wait(token);
            return Rc3FunctionalTests.TestDisks();
        }
        internal void WaitStarted() => Assert.True(started.Wait(TimeSpan.FromSeconds(2)));
        internal void Release() => release.Set();
        // Os eventos não são descartados: a aquisição pode sobreviver ao teste.
        public void Dispose() => release.Set();
    }
}
