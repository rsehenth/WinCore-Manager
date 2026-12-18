using System.ComponentModel;
using System.Globalization;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.Tests;

public sealed partial class OptimizationTests
{
    [Theory]
    [InlineData(19045, true, false, OptimizationState.Unsupported)]
    [InlineData(21999, true, true, OptimizationState.Unsupported)]
    [InlineData(22000, true, false, OptimizationState.Unknown)]
    [InlineData(22631, true, true, OptimizationState.Managed)]
    [InlineData(26100, false, true, OptimizationState.Unsupported)]
    public async Task Widgets_respeita_cliente_build_e_disponibilidade_de_politica(int build, bool client, bool policyEdition,
        OptimizationState expected)
    {
        var platform = new FixturePlatform(new(build, client, policyEdition, true));
        var reading = (await new OptimizationService(platform).ReadAsync(false, default))
            .Single(row => row.Definition.Surface == OptimizationSurface.Widgets);
        Assert.Equal(expected, reading.Observation.State);
        Assert.Equal(client && build >= 22000, reading.CanOpen);
    }

    [Fact]
    public async Task A_conta_da_sessao_e_revalidada_ao_abrir_e_antes_de_ler_preferencias()
    {
        var platform = new FixturePlatform(new(26100, true, true, false));
        var service = new OptimizationService(platform);
        var readings = await service.ReadAsync(false, default);
        Assert.All(readings.Where(item => item.Definition.Scope == OptimizationScope.User),
            item => Assert.Equal(OptimizationState.Unavailable, item.Observation.State));
        Assert.All(readings, item => Assert.False(item.CanOpen));
        platform.Context = platform.Context with { DesktopMatches = true };
        var captured = (await service.ReadAsync(false, default)).First();
        platform.Context = platform.Context with { DesktopMatches = false };
        Assert.False(service.Open(captured));
        Assert.Empty(platform.Launches);
    }

    [Fact]
    public async Task Atualizacao_explicita_agrupa_a_sonda_e_transmite_cancelamento()
    {
        var platform = new FixturePlatform(new(26100, true, true, true)) { BlockDelivery = true };
        var service = new OptimizationService(platform);
        using var cancel = new CancellationTokenSource();
        var initial = await service.ReadAsync(false, default);
        Assert.Equal(0, platform.DeliveryCalls);
        Assert.Equal(OptimizationState.Unknown, initial.Single(row => row.Definition == OptimizationCatalog.DeliveryOptimization).Observation.State);
        var read = service.ReadAsync(true, cancel.Token);
        await platform.ProbeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        Assert.Equal(1, platform.DeliveryCalls);
        Assert.False(platform.DeliveryRunning);
    }

    [Theory]
    [InlineData("Lan", "DefaultProvider", OptimizationState.NotConfigured)]
    [InlineData("Internet", "GroupPolicyProvider", OptimizationState.Managed)]
    [InlineData("CdnOnly", "User", OptimizationState.Observed)]
    [InlineData("Simple", "UnrecognizedProvider", OptimizationState.Unknown)]
    [InlineData("Bypass", "User", OptimizationState.Unknown)]
    [InlineData(null, null, OptimizationState.Unknown)]
    public void Modo_efetivo_e_origem_permanecem_independentes(string? mode, string? provider, OptimizationState state) =>
        Assert.Equal(state, WindowsOptimizationPlatform.DescribeDelivery(mode, provider).State);

    [Theory]
    [InlineData("Core", true, false)]
    [InlineData("Professional", true, true)]
    [InlineData("Enterprise", false, true)]
    [InlineData("IoTEnterpriseS", false, true)]
    [InlineData("unknown", false, false)]
    public void Edicoes_desconhecidas_nunca_autorizam_alteracao(string edition, bool hibernation, bool policy)
    {
        Assert.Equal(hibernation, WindowsHibernationPlatform.SupportedEdition(edition));
        Assert.Equal(policy, WindowsOptimizationPlatform.SupportsAdministrativePolicies(edition));
    }

    [Theory]
    [InlineData(true, true, 2, true, OptimizationState.Enabled)]
    [InlineData(false, true, 1, false, OptimizationState.Partial)]
    [InlineData(true, false, 0, false, OptimizationState.Disabled)]
    [InlineData(false, false, 0, false, OptimizationState.Unavailable)]
    [InlineData(false, true, 2, false, OptimizationState.Unknown)]
    public void Arquivo_reduzido_capacidade_e_disponibilidade_tem_estados_proprios(bool s4, bool present, int fileType,
        bool allowed, OptimizationState state) =>
        Assert.Equal(state, WindowsOptimizationProbes.DescribeHibernation(s4, present, (byte)fileType, true, allowed, 0).State);

    [Fact]
    public void Catalogo_sem_alvos_duplicados_e_com_recursos_bilingues()
    {
        Assert.Equal(OptimizationCatalog.All.Count, OptimizationCatalog.All.Select(x => x.Surface).Distinct().Count());
        Assert.Equal(OptimizationCatalog.All.Count, OptimizationCatalog.All.Select(x => x.Id).Distinct().Count());
        foreach (var definition in OptimizationCatalog.All)
        {
            foreach (var description in new[] { definition.Title, definition.Description, definition.Consequences })
            {
                Assert.NotEmpty(PresentationText.Translate(description, CultureInfo.GetCultureInfo("pt-BR")));
                Assert.NotEqual(description, PresentationText.Translate(description, CultureInfo.GetCultureInfo("en-US")));
            }
        }
        Assert.True(WindowsBackgroundAppsPlatform.ValidFamily("Microsoft.WindowsCamera_8wekyb3d8bbwe"));
        Assert.False(WindowsBackgroundAppsPlatform.ValidFamily("Microsoft.Camera?uri=abc_8wekyb3d8bbwe"));
    }

    [Fact]
    public async Task Animacao_preserva_o_valor_anterior_sem_substituir_o_diario_do_explorador()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCoreAnimationFixture", Guid.NewGuid().ToString("N"));
        var journal = new WindowsTweakJournal(root);
        var fixture = new WindowsFeaturesFixture();
        var service = new TweakService(fixture.System, journal, new FakeHistoryService(), fixture.Tools);
        var animation = new TweakAddress(TweakSetting.ControlAnimation);
        var folder = new TweakAddress(TweakSetting.FileExtensions);
        try
        {
            var current = await service.ReadAnimationAsync(default);
            Assert.True((await service.ApplyAsync(current, Opposite(current), true)).Success);
            var changed = await service.ReadAnimationAsync(default);
            Assert.False((await service.ApplyAsync(changed, Opposite(changed), true)).Success);
            var folderReading = fixture.System.Read(folder);
            Assert.True((await service.ApplyAsync(folderReading, Opposite(folderReading), true)).Success);
            Assert.Equal(folder, journal.Read().Last!.Address);

            var saved = (await service.ReadAnimationUndoAsync(default)).Change;
            Assert.NotNull(saved);
            Assert.Equal(animation, saved.Address);
            fixture.System.Restricted.Add(animation.Setting);
            Assert.False((await service.UndoAsync(saved, true)).Success);
            Assert.Equal(saved, journal.For(animation.Setting).Read().Last);
            fixture.System.Restricted.Remove(animation.Setting);
            Assert.True((await service.UndoAsync(saved, true)).Success);
            Assert.Equal(current.Current, (await service.ReadAnimationAsync(default)).Current);
            Assert.Equal(folder, journal.Read().Last!.Address);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }

        static TweakValue Opposite(TweakReading reading) => new(reading.Current?.Number == 1 ? 0u : 1u);
    }

    private sealed class FixturePlatform(OptimizationEnvironment context) : IOptimizationPlatform
    {
        internal OptimizationEnvironment Context { get; set; } = context;
        internal List<string> Launches { get; } = [];
        internal bool BlockDelivery { get; init; }
        internal int DeliveryCalls { get; private set; }
        internal bool DeliveryRunning { get; private set; }
        internal TaskCompletionSource ProbeStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public OptimizationEnvironment Environment() => Context;
        public bool Open(string destination) { Launches.Add(destination); return true; }
        public OptimizationObservation Read(OptimizationDefinition definition, OptimizationEnvironment environment) =>
            definition.Surface == OptimizationSurface.Widgets && environment.AdministrativePoliciesSupported
                ? new(OptimizationState.Managed) : OptimizationObservation.Unknown;
        public async Task<OptimizationObservation> ReadDeliveryAsync(CancellationToken token)
        {
            DeliveryCalls++;
            DeliveryRunning = true;
            ProbeStarted.TrySetResult();
            try
            {
                if (BlockDelivery) await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new(OptimizationState.NotConfigured);
            }
            finally { DeliveryRunning = false; }
        }
    }
}

public sealed partial class OptimizationTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WinCoreHibernationFixture", Guid.NewGuid().ToString("N"));
    private readonly FakeHistoryService _history = new();
    private readonly HibernationFixturePlatform _platform = new();
    private HibernationService Service => new(_platform, new FunctionalStateStore(_directory), _history);

    [Theory]
    [InlineData(null, 1)]
    [InlineData(0, null)]
    [InlineData(1, 0)]
    public async Task Restaura_estado_verificado_preservando_opcionais_ausentes_ou_explicitos(int? quick, int? menu)
    {
        _platform.Original = _platform.Current = _platform.Original with { FastStartupPreference = quick, MenuPreference = menu };
        var before = await Service.ReadAsync(default);
        Assert.True(before.CanDisable);
        Assert.True((await Service.ChangeAsync(before, false, true)).Success);
        var disabled = await Service.ReadAsync(default);
        Assert.True(disabled.CanRestore);
        Assert.True((await Service.ChangeAsync(disabled, true, true)).Success);
        Assert.Equal(_platform.Original, _platform.Current);
        Assert.Equal(new[] { false, true }, _platform.Writes);
        Assert.False(File.Exists(Path.Combine(_directory, "hibernation.json")));
    }

    [Theory]
    [InlineData((int)OperationAccess.PolicyManaged)]
    [InlineData((int)OperationAccess.Unsupported)]
    [InlineData((int)OperationAccess.RequiresElevation)]
    [InlineData((int)OperationAccess.WrongUser)]
    public async Task Restricoes_impedem_gravacao_mesmo_apos_leitura_permissiva(int access)
    {
        var reading = await Service.ReadAsync(default);
        _platform.CurrentAccess = (OperationAccess)access;
        Assert.False((await Service.ChangeAsync(reading, false, true)).Success);
        Assert.Empty(_platform.Writes);
        Assert.False(Directory.Exists(_directory));
    }

    [Fact]
    public async Task Perfil_personalizado_cancelamento_e_erro_de_acesso_nao_disparam_nova_acao()
    {
        _platform.Current = _platform.Original with { ConfiguredSize = 72 };
        var custom = await Service.ReadAsync(default);
        Assert.False(custom.CanDisable);
        Assert.False((await Service.ChangeAsync(custom, false, true)).Success);
        Assert.Empty(_platform.Writes);

        _platform.Current = _platform.Original;
        var normal = await Service.ReadAsync(default);
        Assert.False((await Service.ChangeAsync(normal, false, false)).Success);
        Assert.Empty(_platform.Writes);
        _platform.Error = new Win32Exception(5);
        Assert.False((await Service.ChangeAsync(normal, false, true)).Success);
        Assert.True((await Service.ReadAsync(default)).Review);
        Assert.Single(_platform.Writes);
    }

    [Fact]
    public async Task Estado_alterado_externamente_e_operador_diferente_conservam_o_recibo()
    {
        Assert.True((await Service.ChangeAsync(await Service.ReadAsync(default), false, true)).Success);
        var restore = await Service.ReadAsync(default);
        _platform.Sid = "S-1-5-21-999";
        Assert.False((await Service.ReadAsync(default)).CanRestore);
        Assert.False((await Service.ChangeAsync(restore, true, true)).Success);
        _platform.Sid = "S-1-5-21-123";
        _platform.Current = _platform.Current with { MenuPreference = 1 };
        Assert.False((await Service.ChangeAsync(restore, true, true)).Success);
        Assert.Single(_platform.Writes);
        Assert.True(File.Exists(Path.Combine(_directory, "hibernation.json")));
    }

    [Fact]
    public async Task Configuracao_parcial_nunca_e_confirmada_nem_sobrescrita()
    {
        _platform.Partial = true;
        Assert.False((await Service.ChangeAsync(await Service.ReadAsync(default), false, true)).Success);
        var incomplete = await Service.ReadAsync(default);
        Assert.True(incomplete.Review);
        Assert.False(incomplete.CanRestore);
        Assert.False(incomplete.CanDisable);
        Assert.True(File.Exists(Path.Combine(_directory, "hibernation.json")));
    }

    public void Dispose()
    {
        if (!Directory.Exists(_directory)) return;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try { Directory.Delete(_directory, recursive: true); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(25); }
        }
    }

    private sealed class HibernationFixturePlatform : IHibernationPlatform
    {
        internal HibernationConfiguration Original { get; set; } = new(true, true, 2, true, true, 1, 0, null, null);
        internal HibernationConfiguration Current { get; set; } = new(true, true, 2, true, true, 1, 0, null, null);
        internal OperationAccess CurrentAccess { get; set; } = OperationAccess.Available;
        internal string Sid { get; set; } = "S-1-5-21-123";
        internal List<bool> Writes { get; } = [];
        internal Exception? Error { get; set; }
        internal bool Partial { get; set; }

        public OperationAccess Access() => CurrentAccess;
        public HibernationConfiguration Read() => Current;
        public string UserSid() => Sid;
        public Task<bool> SetEnabledAsync(bool enabled)
        {
            Writes.Add(enabled);
            if (Error is not null) throw Error;
            Current = enabled ? Original : Current with
            {
                S4 = false, FilePresent = Partial, HibernateAllowed = false, Enabled = 0,
                FileType = Partial ? (byte)1 : (byte)0, FastStartupAvailable = Partial,
            };
            return Task.FromResult(true);
        }
    }
}
