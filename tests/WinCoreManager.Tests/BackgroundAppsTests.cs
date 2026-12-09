using System.Globalization;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using Xunit;

namespace WinCoreManager.Tests;

/// <summary>
/// Testes direcionados da seção "Aplicativos em segundo plano": inventário dinâmico, leitura de
/// estados, alteração/restauração simuladas, políticas externas, permissões insuficientes,
/// componentes protegidos, atualização após alteração, histórico e traduções.
/// A plataforma é simulada em memória; nenhuma permissão real é alterada aqui.
/// </summary>
public sealed class BackgroundAppsTests
{
    private const string FamilyA = "Microsoft.WindowsCalculator_8wekyb3d8bbwe";
    private const string FamilyB = "Microsoft.WindowsCamera_8wekyb3d8bbwe";
    private const string FamilyProtected = "Microsoft.Paint_8wekyb3d8bbwe";

    private static PackagedBackgroundApp Packaged(string family, string protection = "") =>
        new(family, family.Split('_')[0] + "_1.0.0.0_x64__" + family.Split('_')[1], "CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US", protection.Length == 0 ? null : protection,
            @"C:\Program Files\WindowsApps\" + family + "_1.0.0.0_x64__9f8e7d6c5v4b3n2m");

    private static InstalledProgram DesktopProgram(string name, string location = "") => new()
    {
        Name = name,
        Kind = ProgramKind.Executable,
        InstallLocation = location,
    };

    private sealed class FakePlatform : IBackgroundAppsPlatform
    {
        public bool SupportsDirectPreference { get; set; } = true;
        public List<PackagedBackgroundApp> Packages { get; set; } = [];
        public bool PackagedUnavailable { get; set; }
        public HashSet<string> Running { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<BackgroundRunningProcess> Processes { get; set; } = [];
        public BackgroundAppsPolicy Policy { get; set; } = BackgroundAppsPolicy.Default;
        public bool PolicyUnavailable { get; set; }
        public bool PreferenceUnavailable { get; set; }
        public Dictionary<string, BackgroundAppPermission?> Permissions { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(string Family, BackgroundAppPermission Permission)> Writes { get; } = [];
        public bool WriteFails { get; set; }
        public Exception? WriteError { get; set; }
        /// <summary>Pacotes cuja gravação não surte efeito (o Windows não confirmaria a mudança).</summary>
        public HashSet<string> FailFamilies { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<IReadOnlyList<PackagedBackgroundApp>?> ReadPackagedAppsAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<PackagedBackgroundApp>?>(PackagedUnavailable ? null : Packages);

        public BackgroundRunningState ReadRunningState() => new(Running, Processes);

        public BackgroundAppsPolicy ReadPolicy(CancellationToken token = default) => PolicyUnavailable ? throw new UnauthorizedAccessException() : Policy;

        public BackgroundAppPermission? ReadPermission(string family) => PreferenceUnavailable
            ? throw new IOException("Fixture preference read failed.")
            : Permissions.GetValueOrDefault(family);

        public bool WritePermission(string family, BackgroundAppPermission permission)
        {
            if (WriteError is not null) throw WriteError;
            Writes.Add((family, permission));
            if (WriteFails || FailFamilies.Contains(family)) return false;
            Permissions[family] = permission;
            return ReadPermission(family) == permission;
        }
    }

    private sealed class MemoryJournal : IBackgroundAppsJournal
    {
        public BackgroundAppsJournalState State { get; set; } = new();
        public bool Conflicting { get; set; }

        public IDisposable Lock() => new NoOp();
        public BackgroundAppsJournalState Read() => State;
        public void Save(BackgroundAppsJournalState state) => State = state;

        private sealed class NoOp : IDisposable
        {
            public void Dispose() { }
        }
    }

    private sealed class FakeInventory : IProgramInventoryService
    {
        public IReadOnlyList<InstalledProgram> Programs { get; set; } = [];
        public Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Programs);
    }

    private sealed class FakeStartup : IStartupInventory
    {
        public IReadOnlyList<StartupEntry> Entries { get; set; } = [];
        public Task<StartupInventoryResult> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new StartupInventoryResult(Entries, []));
    }

    private sealed class Harness
    {
        public FakePlatform Platform { get; } = new();
        public MemoryJournal Journal { get; } = new();
        public FakeInventory Inventory { get; } = new();
        public FakeStartup Startup { get; } = new();
        public FakeHistoryService History { get; } = new();

        public BackgroundAppsService CreateService() => new(Platform, Journal, History);
        public BackgroundAppsViewModel CreateViewModel() =>
            new(CreateService(), new WindowsFeaturesFixture.FakeFeatureConfirmation());
    }

    [Theory]
    [InlineData(0, BackgroundManagedEnvironment.Personal)]
    [InlineData(1, BackgroundManagedEnvironment.DomainJoined)]
    [InlineData(2, BackgroundManagedEnvironment.Unknown)]
    public void Management_authority_requires_evidence(int authority, BackgroundManagedEnvironment expected) =>
        Assert.Equal(expected, WindowsBackgroundAppsPlatform.CombineAuthority(BackgroundManagedEnvironment.Personal, (ManagementAuthority)authority));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Apply_does_not_write_when_management_evidence_is_unknown(bool policyUnavailable)
    {
        var harness = new Harness();
        harness.Platform.PolicyUnavailable = policyUnavailable;
        harness.Platform.Policy = new(false, 0, BackgroundAppsPolicy.Default.ForceAllow,
            BackgroundAppsPolicy.Default.ForceDeny, null, BackgroundManagedEnvironment.Unknown);
        var change = new BackgroundAppsChange(FamilyA, "Alpha", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);

        var result = await harness.CreateService().ApplyAsync([change], true);

        Assert.False(result.Success);
        Assert.Empty(harness.Platform.Writes);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("protected")]
    [InlineData("ambiguous")]
    [InlineData("unavailable")]
    [InlineData("policy")]
    public async Task Apply_revalidates_package_and_policy_before_writing(string scenario)
    {
        var harness = new Harness();
        harness.Platform.Packages = scenario switch
        {
            "missing" => [],
            "protected" => [Packaged(FamilyA, "NonRemovable")],
            "ambiguous" => [Packaged(FamilyA), Packaged(FamilyA)],
            _ => [Packaged(FamilyA)],
        };
        harness.Platform.PackagedUnavailable = scenario == "unavailable";
        if (scenario == "policy")
            harness.Platform.Policy = new(false, 2, BackgroundAppsPolicy.Default.ForceAllow,
                BackgroundAppsPolicy.Default.ForceDeny, null, BackgroundManagedEnvironment.Personal);
        var change = new BackgroundAppsChange(FamilyA, "Alpha", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);

        var result = await harness.CreateService().ApplyAsync([change], true);

        Assert.False(result.Success);
        Assert.Empty(harness.Platform.Writes);
    }

    // O catálogo fornece o nome apresentado. A identidade usada para o ícone vem do pacote AppX.
    [Fact]
    public async Task ReadAsync_builds_inventory_from_packaged_main_packages()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA), Packaged(FamilyProtected, "NonRemovable"), Packaged("Contoso.Lib_9f8e7d6c5v4b3n2m", "Framework")];

        var snapshot = await harness.CreateService().ReadAsync();

        var alpha = Assert.Single(snapshot.Apps, app => app.Family == FamilyA);
        Assert.Equal(OptionalWindowsApps.Find(FamilyA)!.DisplayName, alpha.Name);
        var iconProgram = Assert.IsType<InstalledProgram>(alpha.Program);
        Assert.Equal(ProgramKind.StoreApp, iconProgram.Kind);
        Assert.Equal(FamilyA, iconProgram.OptionalPackageFamily);
        Assert.Equal(Packaged(FamilyA).InstallLocation, iconProgram.InstallLocation);
        Assert.True(alpha.IsPackaged);
        Assert.Equal(BackgroundAppState.ManagedByWindows, alpha.State);
        Assert.True(alpha.CanChoose);
        var protectedApp = Assert.Single(snapshot.Apps, app => app.Family == FamilyProtected);
        Assert.Equal(BackgroundAppState.Protected, protectedApp.State);
        Assert.False(protectedApp.CanChoose);
        Assert.DoesNotContain(snapshot.Apps, app => app.Family == "Contoso.Lib_9f8e7d6c5v4b3n2m");
        Assert.Empty(snapshot.StatusKeys);
    }

    [Theory]
    [InlineData("Microsoft.WindowsCamera_8wekyb3d8bbwe")]
    [InlineData("Microsoft.WindowsCalculator_8wekyb3d8bbwe")]
    [InlineData("Microsoft.BingWeather_8wekyb3d8bbwe")]
    [InlineData("Microsoft.WindowsFeedbackHub_8wekyb3d8bbwe")]
    [InlineData("Microsoft.Windows.Photos_8wekyb3d8bbwe")]
    [InlineData("Microsoft.WindowsSoundRecorder_8wekyb3d8bbwe")]
    [InlineData("Microsoft.WindowsMaps_8wekyb3d8bbwe")]
    [InlineData("Microsoft.Paint_8wekyb3d8bbwe")]
    [InlineData("Microsoft.BingNews_8wekyb3d8bbwe")]
    public async Task Inventory_includes_installed_catalog_app(string family)
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(family)];
        var app = Assert.Single((await harness.CreateService().ReadAsync()).Apps);
        Assert.Equal(family, app.Family);
        Assert.True(app.CanChoose);
    }

    [Fact]
    public async Task Inventory_requires_catalog_identity_publisher_and_unique_package()
    {
        var harness = new Harness();
        harness.Platform.Packages =
        [
            Packaged(FamilyA),
            Packaged(FamilyB) with { Publisher = "CN=Contoso" },
            Packaged(FamilyProtected, "NonRemovable"),
            Packaged("Contoso.ThirdParty_8wekyb3d8bbwe"),
            Packaged("Microsoft.WindowsMaps_8wekyb3d8bbwe") with { FullName = "Contoso.Fake_1.0.0.0_x64__8wekyb3d8bbwe" },
            Packaged("Microsoft.BingNews_8wekyb3d8bbwe"),
            Packaged("Microsoft.BingNews_8wekyb3d8bbwe"),
        ];
        harness.Inventory.Programs = [DesktopProgram("Third Party")];
        var snapshot = await harness.CreateService().ReadAsync();
        Assert.Equal(2, snapshot.Apps.Count);
        Assert.Contains(snapshot.Apps, app => app.Family == FamilyA && app.CanChoose);
        Assert.Contains(snapshot.Apps, app => app.Family == FamilyProtected && !app.CanChoose);
    }

    [Fact]
    public async Task Apply_rejects_uncatalogued_package_even_if_it_is_installed()
    {
        var harness = new Harness();
        var family = "Contoso.ThirdParty_8wekyb3d8bbwe";
        harness.Platform.Packages = [Packaged(family)];
        var result = await harness.CreateService().ApplyAsync(
            [new(family, "Third Party", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked)], true);
        Assert.False(result.Success);
        Assert.Empty(harness.Platform.Writes);
    }

    [Fact]
    public async Task ReadAsync_reports_unavailable_packaged_inventory()
    {
        var harness = new Harness();
        harness.Platform.PackagedUnavailable = true;
        harness.Inventory.Programs = [DesktopProgram("Microsoft OneDrive")];

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.Contains("Message.BackgroundInventoryUnavailable", snapshot.StatusKeys);
        Assert.Empty(snapshot.Apps);
    }

    // Estados: valores do usuário (0/1/ausente) preservam os três estados do Windows.
    [Theory]
    [InlineData(BackgroundAppPermission.ManagedByWindows, BackgroundAppState.ManagedByWindows)]
    [InlineData(BackgroundAppPermission.Allowed, BackgroundAppState.Allowed)]
    [InlineData(BackgroundAppPermission.Blocked, BackgroundAppState.Blocked)]
    public async Task ReadAsync_reflects_user_permission(BackgroundAppPermission permission, BackgroundAppState expected)
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        if (permission != BackgroundAppPermission.ManagedByWindows) harness.Platform.Permissions[FamilyA] = permission;

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.Equal(expected, Assert.Single(snapshot.Apps).State);
    }

    // Políticas externas: precedência sobre o valor do usuário e leitura somente leitura.
    [Theory]
    [InlineData(2, BackgroundAppState.BlockedByPolicy)]
    [InlineData(1, BackgroundAppState.AllowedByPolicy)]
    public async Task ReadAsync_machine_policy_overrides_user_value(int letApps, BackgroundAppState expected)
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        harness.Platform.Permissions[FamilyA] = BackgroundAppPermission.Allowed;
        harness.Platform.Policy = new(false, letApps, BackgroundAppsPolicy.Default.ForceAllow, BackgroundAppsPolicy.Default.ForceDeny, null, BackgroundManagedEnvironment.Personal);

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.Equal(expected, Assert.Single(snapshot.Apps).State);
    }

    [Fact]
    public async Task ReadAsync_package_lists_win_over_default_policy()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        var forceDeny = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { FamilyB };
        var forceAllow = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { FamilyA };
        harness.Platform.Policy = new(false, 2, forceAllow, forceDeny, null, BackgroundManagedEnvironment.Personal);

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.Equal(BackgroundAppState.AllowedByPolicy, Assert.Single(snapshot.Apps).State);
    }

    [Fact]
    public async Task ReadAsync_global_switch_blocks_everything_and_warns()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        harness.Platform.Policy = new(true, null, BackgroundAppsPolicy.Default.ForceAllow, BackgroundAppsPolicy.Default.ForceDeny, null, BackgroundManagedEnvironment.Personal);

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.Equal(BackgroundAppState.BlockedGlobally, Assert.Single(snapshot.Apps).State);
        Assert.Contains("Message.BackgroundGloballyDisabled", snapshot.StatusKeys);
    }

    // MDM (PolicyManager): valor reconhecido aplica política externa; "usuário no controle" devolve o controle.
    [Theory]
    [InlineData(2, BackgroundAppState.BlockedByPolicy)]
    [InlineData(1, BackgroundAppState.AllowedByPolicy)]
    public async Task ReadAsync_mdm_policy_overrides_user_value(int mdmValue, BackgroundAppState expected)
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        harness.Platform.Permissions[FamilyA] = BackgroundAppPermission.Allowed;
        harness.Platform.Policy = new(false, null, BackgroundAppsPolicy.Default.ForceAllow,
            BackgroundAppsPolicy.Default.ForceDeny, mdmValue, BackgroundManagedEnvironment.MdmManaged);

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.Equal(expected, Assert.Single(snapshot.Apps).State);
    }

    [Fact]
    public async Task ReadAsync_mdm_user_in_control_keeps_user_values_editable()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        harness.Platform.Policy = new(false, null, BackgroundAppsPolicy.Default.ForceAllow,
            BackgroundAppsPolicy.Default.ForceDeny, 0, BackgroundManagedEnvironment.MdmManaged);

        var snapshot = await harness.CreateService().ReadAsync();

        var app = Assert.Single(snapshot.Apps);
        Assert.Equal(BackgroundAppState.ManagedByWindows, app.State);
        // MDM presente sem política efetiva: o estado é do usuário e permanece editável
        // (as chaves efetivas comprovam o controle do usuário).
        Assert.True(app.CanChoose);
        Assert.Null(app.Restriction);
    }

    // Política presente com valor não reconhecido: o efeito não é comprovável — controle bloqueado.
    [Theory]
    [InlineData(-1, null)]   // GPO com valor desconhecido (marca do platform)
    [InlineData(null, -1)]   // MDM com valor desconhecido
    public async Task ReadAsync_unrecognized_policy_value_locks_the_control(int? gpo, int? mdm)
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        harness.Platform.Permissions[FamilyA] = BackgroundAppPermission.Allowed;
        harness.Platform.Policy = new(false, gpo, BackgroundAppsPolicy.Default.ForceAllow,
            BackgroundAppsPolicy.Default.ForceDeny, mdm, BackgroundManagedEnvironment.Personal);

        var snapshot = await harness.CreateService().ReadAsync();

        var app = Assert.Single(snapshot.Apps);
        Assert.Equal(BackgroundAppState.Unknown, app.State);
        Assert.False(app.CanChoose);
        Assert.Equal("Message.BackgroundPolicyUnresolved", app.Restriction);
    }

    // Ambiente gerenciado (domínio/Entra/MDM): estados seguem as chaves efetivas, mas o controle
    // das permissões alteráveis localmente fica bloqueado —" não é possível comprovar que a
    // alteração local persistiria com segurança.
    [Fact]
    public async Task ReadAsync_managed_environment_locks_the_control_without_hiding_states()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA), Packaged(FamilyProtected, "NonRemovable")];
        harness.Platform.Policy = new(false, null, BackgroundAppsPolicy.Default.ForceAllow,
            BackgroundAppsPolicy.Default.ForceDeny, null, BackgroundManagedEnvironment.DomainJoined);

        var snapshot = await harness.CreateService().ReadAsync();

        var app = Assert.Single(snapshot.Apps, candidate => candidate.Family == FamilyA);
        Assert.Equal(BackgroundAppState.ManagedByWindows, app.State);
        Assert.False(app.CanChoose);
        Assert.Equal("Message.BackgroundRestrictedByManagedEnvironment", app.Restriction);
        // Estados de política e protegidos não ganham restrição: já são de controle bloqueado.
        var protectedApp = Assert.Single(snapshot.Apps, candidate => candidate.Family == FamilyProtected);
        Assert.Equal(BackgroundAppState.Protected, protectedApp.State);
        Assert.Null(protectedApp.Restriction);
    }

    // Computador pessoal e conta corporativa apenas cadastrada: sem gestão do dispositivo,
    // os controles individuais permanecem habilitados (comprovadamente permitido).
    [Theory]
    [InlineData(BackgroundManagedEnvironment.Personal)]
    [InlineData(BackgroundManagedEnvironment.WorkplaceAccount)]
    public async Task ReadAsync_unmanaged_environments_keep_controls_enabled(BackgroundManagedEnvironment environment)
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        harness.Platform.Policy = new(false, null, BackgroundAppsPolicy.Default.ForceAllow,
            BackgroundAppsPolicy.Default.ForceDeny, null, environment);

        var snapshot = await harness.CreateService().ReadAsync();

        var app = Assert.Single(snapshot.Apps);
        Assert.Equal(BackgroundAppState.ManagedByWindows, app.State);
        Assert.True(app.CanChoose);
        Assert.Null(app.Restriction);
    }

    // Domínio, Entra e MDM ativo: gestão administrativa real, controle bloqueado com estado exibido.
    [Theory]
    [InlineData(BackgroundManagedEnvironment.DomainJoined)]
    [InlineData(BackgroundManagedEnvironment.EntraJoined)]
    [InlineData(BackgroundManagedEnvironment.MdmManaged)]
    public async Task ReadAsync_managed_devices_lock_the_controls(BackgroundManagedEnvironment environment)
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        harness.Platform.Policy = new(false, null, BackgroundAppsPolicy.Default.ForceAllow,
            BackgroundAppsPolicy.Default.ForceDeny, null, environment);

        var snapshot = await harness.CreateService().ReadAsync();

        var app = Assert.Single(snapshot.Apps);
        Assert.Equal(BackgroundAppState.ManagedByWindows, app.State);
        Assert.False(app.CanChoose);
        Assert.Equal("Message.BackgroundRestrictedByManagedEnvironment", app.Restriction);
    }

    // Política explícita de "usuário no controle" (0) comprova a edição local, mesmo gerenciado.
    [Theory]
    [InlineData(0, null)]
    [InlineData(null, 0)]
    public async Task ReadAsync_user_in_control_policy_keeps_controls_enabled(int? gpo, int? mdm)
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        harness.Platform.Policy = new(false, gpo, BackgroundAppsPolicy.Default.ForceAllow,
            BackgroundAppsPolicy.Default.ForceDeny, mdm, BackgroundManagedEnvironment.MdmManaged);

        var snapshot = await harness.CreateService().ReadAsync();

        var app = Assert.Single(snapshot.Apps);
        Assert.Equal(BackgroundAppState.ManagedByWindows, app.State);
        Assert.True(app.CanChoose);
        Assert.Null(app.Restriction);
    }

    // Sem evidência da precedência efetiva, políticas divergentes bloqueiam o controle.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(0, 2)]
    [InlineData(2, 0)]
    public async Task ReadAsync_conflicting_group_and_mdm_policy_is_unknown(int gpo, int mdm)
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        harness.Platform.Policy = new(false, gpo, BackgroundAppsPolicy.Default.ForceAllow,
            BackgroundAppsPolicy.Default.ForceDeny, mdm, BackgroundManagedEnvironment.MdmManaged);

        var snapshot = await harness.CreateService().ReadAsync();

        var app = Assert.Single(snapshot.Apps);
        Assert.Equal(BackgroundAppState.Unknown, app.State);
        Assert.False(app.CanChoose);
    }

    // Listas conflitantes não comprovam o resultado efetivo.
    [Fact]
    public async Task ReadAsync_conflicting_package_lists_are_unknown()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        var forceAllow = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { FamilyA };
        var forceDeny = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { FamilyA };
        harness.Platform.Policy = new(false, null, forceAllow, forceDeny, null, BackgroundManagedEnvironment.MdmManaged);

        var snapshot = await harness.CreateService().ReadAsync();

        var app = Assert.Single(snapshot.Apps);
        Assert.Equal(BackgroundAppState.Unknown, app.State);
        Assert.False(app.CanChoose);
    }

    // Restauração revalidada contra a política ATUAL: valor anterior hoje imposto por política
    // não é regravado; os demais itens do lote seguem.

    [Fact]
    public async Task ApplyAsync_refuses_changes_blocked_by_managed_environment()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        harness.Platform.Policy = new(false, null, BackgroundAppsPolicy.Default.ForceAllow,
            BackgroundAppsPolicy.Default.ForceDeny, null, BackgroundManagedEnvironment.DomainJoined);
        var service = harness.CreateService();
        var change = new BackgroundAppsChange(FamilyA, "Alpha", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);

        var result = await service.ApplyAsync([change], confirmed: true);

        Assert.False(result.Success);
        Assert.Equal(LocalizationService.Source("Message.BackgroundRestrictedByManagedEnvironment"), result.Message);
        Assert.Empty(harness.Platform.Writes);
        Assert.DoesNotContain(harness.History.Records, record => record.Status == HistoryStatus.Success);
    }

    // Em ambiente gerenciado, a restauração exige política explícita de controle pelo usuário.
    [Theory]
    [InlineData(null, false)]
    [InlineData(0, true)]
    public async Task UndoAsync_requires_user_control_in_managed_environment(int? policyValue, bool allowed)
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        var change = new BackgroundAppsChange(FamilyA, "Alpha", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);
        harness.Platform.Permissions[FamilyA] = BackgroundAppPermission.Blocked;
        harness.Journal.State = new([change], null);
        harness.Platform.Policy = new(false, policyValue, BackgroundAppsPolicy.Default.ForceAllow,
            BackgroundAppsPolicy.Default.ForceDeny, null, BackgroundManagedEnvironment.DomainJoined);

        var result = await harness.CreateService().UndoAsync(
            [change with { Before = change.After, After = change.Before }], confirmed: true);

        Assert.Equal(allowed, result.Success);
        Assert.Equal(allowed ? BackgroundAppPermission.ManagedByWindows : BackgroundAppPermission.Blocked, harness.Platform.Permissions[FamilyA]);
    }

    // Restauração revalidada: quando a política ATUAL impõe estado para um pacote (ex.: ForceDeny
    // aplicado após a alteração), aquele item não é regravado; os demais seguem normalmente.
    [Fact]
    public async Task UndoAsync_revalidates_each_item_against_current_policy()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA), Packaged(FamilyB)];
        var first = new BackgroundAppsChange(FamilyA, "Alpha", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);
        var second = new BackgroundAppsChange(FamilyB, "Beta", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);
        harness.Platform.Permissions[FamilyA] = BackgroundAppPermission.Blocked;
        harness.Platform.Permissions[FamilyB] = BackgroundAppPermission.Blocked;
        harness.Journal.State = new([first, second], null);
        var forceDeny = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { FamilyA };
        harness.Platform.Policy = new(false, 0, BackgroundAppsPolicy.Default.ForceAllow,
            forceDeny, null, BackgroundManagedEnvironment.DomainJoined);

        var result = await harness.CreateService().UndoAsync(
        [
            first with { Before = first.After, After = first.Before },
            second with { Before = second.After, After = second.Before },
        ], confirmed: true);

        // FamilyA virou ForceDeny: restauração recusada para ele; FamilyB volta ao anterior.
        Assert.False(result.Success);
        Assert.Equal(BackgroundAppPermission.Blocked, harness.Platform.Permissions[FamilyA]);
        Assert.Equal(BackgroundAppPermission.ManagedByWindows, harness.Platform.Permissions[FamilyB]);
        Assert.Contains(LocalizationService.Source("Message.BackgroundPartiallyConfirmed"), result.Message);
    }

    // Componentes protegidos: sem escolhas e sem gravação.
    [Fact]
    public async Task ReadAsync_protection_classes_are_read_only()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyProtected, "NonRemovable"), Packaged(FamilyB, "Dependency")];

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.Equal(2, snapshot.Apps.Count);
        Assert.All(snapshot.Apps, app =>
        {
            Assert.Equal(BackgroundAppState.Protected, app.State);
            Assert.False(app.CanChoose);
            Assert.False(new BackgroundAppRow(app, [], null).ShowPackageSettings);
        });
    }

    // Estado observado ≠ permissão: execução vem dos processos, não da permissão.
    [Fact]
    public async Task ReadAsync_running_state_is_observed_separately_from_permission()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        harness.Platform.Permissions[FamilyA] = BackgroundAppPermission.Blocked;
        harness.Platform.Running = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Packaged(FamilyA).FullName };

        var snapshot = await harness.CreateService().ReadAsync();

        var app = Assert.Single(snapshot.Apps);
        Assert.Equal(BackgroundAppState.Blocked, app.State);
        Assert.True(app.IsRunning);
    }

    // Programas Win32: nunca recebem permissão emprestada; correlação com Inicializar e execução.
    [Fact]
    public async Task ReadAsync_win32_programs_are_not_manageable_but_show_running_and_startup()
    {
        var location = @"C:\Program Files\OneDrive";
        var harness = new Harness();
        harness.Inventory.Programs = [DesktopProgram("Microsoft OneDrive", location)];
        harness.Startup.Entries = [new StartupEntry("id", "OneDrive", null, StartupSource.UserRun, StartupStatus.Enabled,
            @"HKCU\...\Run", Path.Combine(location, "OneDrive.exe"), null, null)];
        harness.Platform.Processes = [new(Path.Combine(location, "setup"), "OneDrive.exe")];

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.Empty(snapshot.Apps);
    }

    // Identificação dinâmica Win32: usuário comum, sem categoria de segundo plano, entra por
    // evidência —" processo do próprio programa em execução agora.
    [Fact]
    public async Task ReadAsync_win32_user_program_with_running_process_is_presented()
    {
        var location = @"C:\Program Files\FooPlayer";
        var harness = new Harness();
        harness.Inventory.Programs = [DesktopProgram("Foo Player", location)];
        harness.Platform.Processes = [new(location, "FooPlayer.exe")];

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.Empty(snapshot.Apps);
    }

    // Executável citado no registro (sem pasta de instalação) em execução também evidencia.
    [Fact]
    public async Task ReadAsync_win32_running_cited_executable_is_presented()
    {
        var harness = new Harness();
        harness.Inventory.Programs =
        [
            new InstalledProgram
            {
                Name = "Bar Tools", Kind = ProgramKind.Executable,
                DisplayIconRegistration = @"C:\Program Files\BarTools\bartools.exe",
                UninstallString = @"C:\Program Files\BarTools\unins000.exe",
            },
        ];
        harness.Platform.Processes = [new(@"C:\Program Files\BarTools", "bartools.exe")];

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.Empty(snapshot.Apps);
    }

    // Entrada de inicialização habilitada evidencia relevância mesmo sem processo agora.
    [Fact]
    public async Task ReadAsync_win32_enabled_startup_entry_is_presented()
    {
        var harness = new Harness();
        harness.Inventory.Programs = [DesktopProgram("Qux Assistant")];
        harness.Startup.Entries = [new StartupEntry("id", "Qux Assistant", null, StartupSource.UserRun,
            StartupStatus.Enabled, @"HKCU\...\Run", @"C:\Program Files\Qux\qux.exe", null, null)];

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.Empty(snapshot.Apps);
    }

    // Entrada desativada, sem processo e sem categoria: não é relevante.
    [Fact]
    public async Task ReadAsync_win32_disabled_startup_without_evidence_is_skipped()
    {
        var harness = new Harness();
        harness.Inventory.Programs = [DesktopProgram("Qux Assistant")];
        harness.Startup.Entries = [new StartupEntry("id", "Qux Assistant", null, StartupSource.UserRun,
            StartupStatus.Disabled, @"HKCU\...\Run", @"C:\Program Files\Qux\qux.exe", null, null)];

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.Empty(snapshot.Apps);
    }

    // Subprocessos redundantes (atualizadores/desinstaladores) não evidenciam o programa.
    [Fact]
    public async Task ReadAsync_win32_intermediary_process_is_not_evidence()
    {
        var location = @"C:\Users\alguém\AppData\Local\ZetaChat";
        var harness = new Harness();
        harness.Inventory.Programs = [DesktopProgram("Zeta Chat", location)];
        harness.Platform.Processes =
        [
            new(location, "Update.exe"),
            new(location, "unins000.exe"),
            new(location, "wscript.exe"),
        ];

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.Empty(snapshot.Apps);
    }

    // Processos de pastas do Windows (críticos) nunca evidenciam programas de usuário.
    [Fact]
    public async Task ReadAsync_win32_critical_directory_process_is_not_evidence()
    {
        var harness = new Harness();
        var program = new InstalledProgram
        {
            Name = "Host Thing", Kind = ProgramKind.Executable,
            DisplayIconRegistration = @"C:\Windows\System32\hostthing.exe",
        };
        harness.Inventory.Programs = [program];
        harness.Platform.Processes = [new(Environment.SystemDirectory, "hostthing.exe")];

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.Empty(snapshot.Apps);
    }

    // Componentes do Windows e dependências compartilhadas nunca entram, mesmo com processo.
    [Fact]
    public async Task ReadAsync_win32_system_components_and_dependencies_are_excluded()
    {
        var location = @"C:\Program Files\Runtime";
        var harness = new Harness();
        harness.Inventory.Programs =
        [
            new() { Name = "Some Runtime", Kind = ProgramKind.Executable, IsSystemComponent = true, InstallLocation = location },
            new() { Name = "Visual C++ Runtime Fixture", Kind = ProgramKind.Executable, InstallLocation = location },
        ];
        harness.Platform.Processes = [new(location, "runtime.exe")];

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.Empty(snapshot.Apps);
    }

    // Alteração: grava, revalida, registra no journal e no Histórico e atualiza o estado.
    [Fact]
    public async Task ApplyAsync_writes_verifies_journals_and_records_history()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        var service = harness.CreateService();
        var change = new BackgroundAppsChange(FamilyA, "Alpha", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);

        var result = await service.ApplyAsync([change], confirmed: true);

        Assert.True(result.Success);
        Assert.Equal([(FamilyA, BackgroundAppPermission.Blocked)], harness.Platform.Writes);
        Assert.NotNull(harness.Journal.State.Last);
        var record = Assert.Single(harness.History.Records);
        Assert.Equal(HistoryType.BackgroundApps, record.Type);
        Assert.Equal(HistoryStatus.Success, record.Status);
        var snapshot = await service.ReadAsync();
        Assert.Equal(BackgroundAppState.Blocked, Assert.Single(snapshot.Apps).State);
        Assert.NotNull(snapshot.Undo);
    }

    [Fact]
    public async Task ApplyAsync_without_confirmation_changes_nothing()
    {
        var harness = new Harness();
        var service = harness.CreateService();
        var change = new BackgroundAppsChange(FamilyA, "Alpha", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);

        var result = await service.ApplyAsync([change], confirmed: false);

        Assert.False(result.Success);
        Assert.Empty(harness.Platform.Writes);
        Assert.Empty(harness.History.Records);
    }

    [Fact]
    public async Task ApplyAsync_rejects_when_state_changed_since_read()
    {
        var harness = new Harness();
        harness.Platform.Permissions[FamilyA] = BackgroundAppPermission.Allowed;
        var service = harness.CreateService();
        var change = new BackgroundAppsChange(FamilyA, "Alpha", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);

        var result = await service.ApplyAsync([change], confirmed: true);

        Assert.False(result.Success);
        Assert.Empty(harness.Platform.Writes);
    }

    // Resultado não confirmado pelo Windows: nada é apresentado como sucesso.
    [Fact]
    public async Task ApplyAsync_unverified_write_reports_failure_and_keeps_pending()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        harness.Platform.WriteFails = true;
        var service = harness.CreateService();
        var change = new BackgroundAppsChange(FamilyA, "Alpha", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);

        var result = await service.ApplyAsync([change], confirmed: true);

        Assert.False(result.Success);
        Assert.NotNull(harness.Journal.State.Pending);
        var snapshot = await service.ReadAsync();
        Assert.Equal(BackgroundAppState.ManagedByWindows, Assert.Single(snapshot.Apps).State);
    }

    // Falha parcial: parte confirmada vira desfazível; a parte não confirmada fica pendente e a
    // leitura seguinte resolve como "não aplicada" porque o valor atual ainda é o anterior.
    [Fact]
    public async Task ApplyAsync_partial_failure_commits_only_verified_changes()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA), Packaged(FamilyB)];
        harness.Platform.FailFamilies.Add(FamilyB);
        var service = harness.CreateService();
        var first = new BackgroundAppsChange(FamilyA, "Alpha", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);
        var second = new BackgroundAppsChange(FamilyB, "Beta", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);

        var result = await service.ApplyAsync([first, second], confirmed: false);
        Assert.False(result.Success); // sem confirmação nada acontece
        Assert.Empty(harness.Platform.Writes);

        result = await service.ApplyAsync([first, second], confirmed: true);

        Assert.False(result.Success);
        Assert.Equal(2, harness.Platform.Writes.Count);
        Assert.NotNull(harness.Journal.State.Pending); // segundo pacote sem confirmação do Windows

        var snapshot = await service.ReadAsync();

        var undo = snapshot.Undo;
        Assert.NotNull(undo);
        Assert.Equal([FamilyA], undo.Select(change => change.Family));
        var states = snapshot.Apps.ToDictionary(app => app.Family, app => app.State);
        Assert.Equal(BackgroundAppState.Blocked, states[FamilyA]);
        Assert.Equal(BackgroundAppState.ManagedByWindows, states[FamilyB]);
    }

    // Restauração: o lote anterior volta ao estado anterior com revalidação.
    [Fact]
    public async Task UndoAsync_restores_previous_values_and_clears_journal()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        var service = harness.CreateService();
        var change = new BackgroundAppsChange(FamilyA, "Alpha", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);
        _ = await service.ApplyAsync([change], confirmed: true);

        var result = await service.UndoAsync([change with { Before = change.After, After = change.Before }], confirmed: true);

        Assert.True(result.Success);
        Assert.Equal(BackgroundAppPermission.ManagedByWindows, harness.Platform.Permissions[FamilyA]);
        var snapshot = await service.ReadAsync();
        Assert.Null(snapshot.Undo);
        Assert.Equal(HistoryType.BackgroundApps, Assert.Single(harness.History.Records, record => record.Details == LocalizationService.Source("Message.UndoChange")).Type);
    }

    [Fact]
    public async Task UndoAsync_rejects_batch_that_no_longer_matches_journal()
    {
        var harness = new Harness();
        var service = harness.CreateService();
        var change = new BackgroundAppsChange(FamilyA, "Alpha", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);
        harness.Journal.State = new([change], null);

        var result = await service.UndoAsync([change with { Before = change.After, After = change.Before }], confirmed: true);

        Assert.False(result.Success);
        Assert.Empty(harness.Platform.Writes);
    }

    // Journal incerto: leitura marca para revisão e desabilita o desfazer.
    [Fact]
    public async Task ReadAsync_flags_conflicting_pending_journal()
    {
        var harness = new Harness();
        var change = new BackgroundAppsChange(FamilyA, "Alpha", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);
        harness.Journal.State = new(null, [change]);
        harness.Platform.Permissions[FamilyA] = BackgroundAppPermission.Allowed; // nem Before nem After

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.Contains("Message.APreviousChangeNeedsReviewItsRecoveryRecord", snapshot.StatusKeys);
        Assert.Null(snapshot.Undo);
    }

    // Pendência resolvida: o Windows já aplicou o valor; a leitura promove a desfazível.
    [Fact]
    public async Task ReadAsync_promotes_pending_change_already_effective()
    {
        var harness = new Harness();
        var change = new BackgroundAppsChange(FamilyA, "Alpha", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);
        harness.Journal.State = new(null, [change]);
        harness.Platform.Permissions[FamilyA] = BackgroundAppPermission.Blocked;

        var snapshot = await harness.CreateService().ReadAsync();

        Assert.NotNull(snapshot.Undo);
        Assert.DoesNotContain("Message.APreviousChangeNeedsReviewItsRecoveryRecord", snapshot.StatusKeys);
    }

    // Permissões insuficientes: mensagem específica e nada de sucesso.
    [Fact]
    public async Task ApplyAsync_unauthorized_write_reports_permission_failure()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        harness.Platform.WriteError = new UnauthorizedAccessException();
        var service = harness.CreateService();
        var change = new BackgroundAppsChange(FamilyA, "Alpha", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);

        var result = await service.ApplyAsync([change], confirmed: true);

        Assert.False(result.Success);
        Assert.Equal(LocalizationService.Source("Message.YouDoNotHavePermissionToChangeThis"), result.Message);
        var record = Assert.Single(harness.History.Records);
        Assert.Equal(HistoryStatus.Failure, record.Status);
    }

    // ViewModel: contadores, busca, filtro por estado e escolhas de três estados.
    [Fact]
    public async Task ViewModel_counters_search_and_state_filter()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA), Packaged(FamilyProtected, "NonRemovable"), Packaged(FamilyB)];
        harness.Platform.Permissions[FamilyA] = BackgroundAppPermission.Blocked;
        harness.Inventory.Programs = [DesktopProgram("Microsoft OneDrive")];
        var model = harness.CreateViewModel();
        await model.RefreshAsync();

        Assert.Equal(0, model.AllowedCount);
        Assert.Equal(1, model.BlockedCount);
        Assert.Equal(2, model.ManageableCount);
        Assert.Equal(1, model.DefaultCount);
        Assert.True(model.HasDefaultApps);

        model.SelectedFilterIndex = BackgroundAppsViewModel.FilterUnmanageable;
        Assert.Empty(model.Visible);
        Assert.All(model.Visible, row => Assert.False(row.Info.CanChoose));

        model.SelectedFilterIndex = BackgroundAppsViewModel.FilterAll;
        model.SearchText = "onedrive";
        Assert.Empty(model.Visible);

        model.SearchText = "";
        model.SelectedFilterIndex = BackgroundAppsViewModel.FilterBlocked;
        var blocked = Assert.Single(model.Visible);
        Assert.True(blocked.CanChoose);
        Assert.Equal(3, blocked.Choices.Count);
        Assert.Equal(BackgroundAppPermission.Blocked, blocked.Choice!.Value);
    }

    [Fact]
    public async Task ReadOnly_provider_distinguishes_unverified_preference_from_packaged_desktop_and_preserves_legacy()
    {
        var harness = new Harness();
        harness.Platform.SupportsDirectPreference = false;
        harness.Platform.Packages =
        [
            Packaged(FamilyA) with { Runtime = BackgroundAppRuntime.Uwp },
            Packaged(FamilyB) with { Runtime = BackgroundAppRuntime.PackagedDesktop },
        ];
        var receipt = new BackgroundAppsChange(FamilyA, "Fixture", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);
        harness.Journal.State = new([receipt]);
        var service = harness.CreateService();
        var snapshot = await service.ReadAsync();

        Assert.True(snapshot.IsComplete);
        Assert.Null(snapshot.Undo);
        Assert.Contains("Optimization.BackgroundLegacy", snapshot.StatusKeys);
        var uwp = Assert.Single(snapshot.Apps, app => app.Family == FamilyA);
        Assert.Equal(BackgroundAppState.Unknown, uwp.State);
        Assert.Equal("Message.BackgroundPreferenceUnverified", uwp.Restriction);
        Assert.Null(uwp.Permission);
        Assert.Equal(BackgroundAppState.NotManageable, Assert.Single(snapshot.Apps, app => app.Family == FamilyB).State);
        Assert.All(snapshot.Apps, app => Assert.False(app.CanChoose));
        Assert.False((await service.ApplyAsync([receipt], true)).Success);
        Assert.False((await service.UndoAsync([receipt], true)).Success);
        Assert.Same(receipt, Assert.Single(harness.Journal.State.Last!));
        Assert.Empty(harness.Platform.Writes);
        Assert.Empty(harness.History.Records);
    }

    [Fact]
    public async Task Failed_preference_read_is_unavailable_and_refuses_apply_even_if_expected_value_is_default()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        harness.Platform.PreferenceUnavailable = true;
        var service = harness.CreateService();
        var snapshot = await service.ReadAsync();
        var app = Assert.Single(snapshot.Apps);
        Assert.Equal(BackgroundAppState.Unavailable, app.State);
        Assert.False(app.CanChoose);
        Assert.Null(app.Permission);

        var change = new BackgroundAppsChange(FamilyA, "Fixture", BackgroundAppPermission.ManagedByWindows, BackgroundAppPermission.Blocked);
        Assert.False((await service.ApplyAsync([change], true)).Success);
        Assert.Empty(harness.Platform.Writes);
        Assert.Null(harness.Journal.State.Pending);
    }

    [Fact]
    public async Task Failed_policy_read_is_unavailable_even_when_inventory_succeeds()
    {
        var harness = new Harness();
        harness.Platform.SupportsDirectPreference = false;
        harness.Platform.Packages = [Packaged(FamilyA)];
        harness.Platform.PolicyUnavailable = true;
        var snapshot = await harness.CreateService().ReadAsync();
        var app = Assert.Single(snapshot.Apps);
        Assert.False(snapshot.IsComplete);
        Assert.Equal(BackgroundAppState.Unavailable, app.State);
        Assert.Equal("Message.BackgroundPolicyUnavailable", app.Restriction);
        Assert.False(app.CanChoose);
    }

    [Fact]
    public async Task ViewModel_apply_requests_confirmation_then_refreshes_states()
    {
        var harness = new Harness();
        harness.Platform.Packages = [Packaged(FamilyA)];
        var confirmation = new WindowsFeaturesFixture.FakeFeatureConfirmation { Accepted = true };
        var model = new BackgroundAppsViewModel(harness.CreateService(), confirmation);
        await model.RefreshAsync();
        var row = Assert.Single(model.Visible);
        Assert.False(model.ApplyCommand.CanExecute(null));
        Assert.False(model.RestoreCommand.CanExecute(null)); // sem journal não há desfazer

        row.Choice = row.Choices.Single(choice => choice.Value == BackgroundAppPermission.Blocked);
        Assert.True(model.ApplyCommand.CanExecute(null));
        await model.ApplyCommand.ExecuteAsync(null);

        var request = Assert.Single(confirmation.Requests);
        Assert.Contains(row.Name, request.Message);
        var english = CultureInfo.GetCultureInfo("en-US");
        Assert.Contains($"{row.Name}: from Managed by Windows to Blocked",
            PresentationText.Translate(request.Message, english), StringComparison.Ordinal);
        Assert.Equal(BackgroundAppPermission.Blocked, harness.Platform.Permissions[FamilyA]);
        Assert.Equal(BackgroundAppState.Blocked, Assert.Single(model.Visible).Info.State);
        Assert.True(model.RestoreCommand.CanExecute(null));
        Assert.Equal(1, model.BlockedCount);

        await model.RestoreCommand.ExecuteAsync(null);
        Assert.Equal($"{row.Name}: restore to Managed by Windows",
            PresentationText.Translate(confirmation.Requests[1].Message, english));
        Assert.Equal(BackgroundAppState.ManagedByWindows, Assert.Single(model.Visible).Info.State);
    }

    [Fact]
    public void ViewModel_builds_choices_only_for_manageable_states()
    {
        var manageable = new BackgroundAppInfo
        {
            Name = "Alpha", Family = FamilyA, IsPackaged = true, State = BackgroundAppState.ManagedByWindows,
        };
        var protectedApp = new BackgroundAppInfo
        {
            Name = "Essential", Family = FamilyProtected, IsPackaged = true, State = BackgroundAppState.Protected,
        };
        var win32 = new BackgroundAppInfo
        {
            Name = "OneDrive", IsPackaged = false, State = BackgroundAppState.NotManageable,
        };

        var vmRow = new BackgroundAppRow(manageable, BuildChoices(), null);
        Assert.True(vmRow.CanChoose);
        Assert.Equal(3, vmRow.Choices.Count);
        Assert.Equal(BackgroundAppPermission.ManagedByWindows, vmRow.Choice!.Value);
        Assert.False(vmRow.ShowStartupShortcut);

        var protectedRow = new BackgroundAppRow(protectedApp, [], null);
        Assert.False(protectedRow.CanChoose);
        Assert.Empty(protectedRow.Choices);
        Assert.NotEmpty(protectedRow.Explanation);

        var win32Row = new BackgroundAppRow(win32, [], null);
        Assert.Equal(LocalizationService.Source("Message.BackgroundStateNotManageable"), win32Row.StateLabel);
        Assert.False(win32Row.ShowStartupShortcut); // sem entrada de inicialização não há atalho
        Assert.NotEmpty(win32Row.Explanation);
    }

    [Fact]
    public void UnderDirectory_requires_separator_boundary()
    {
        Assert.True(BackgroundAppsService.UnderDirectory(@"C:\Program Files\App\sub", @"C:\Program Files\App\"));
        Assert.True(BackgroundAppsService.UnderDirectory(@"C:\Program Files\App", @"C:\Program Files\App"));
        Assert.False(BackgroundAppsService.UnderDirectory(@"C:\Program Files\Application\x", @"C:\Program Files\App"));
        Assert.False(BackgroundAppsService.UnderDirectory(@"C:\Program Files\App", ""));
        Assert.False(BackgroundAppsService.UnderDirectory(null, @"C:\Program Files\App"));
    }

    private static BackgroundAppChoice[] BuildChoices() =>
    [
        new(BackgroundAppPermission.ManagedByWindows, LocalizationService.Source("Message.BackgroundStateManaged")),
        new(BackgroundAppPermission.Allowed, LocalizationService.Source("Message.BackgroundStateAllowed")),
        new(BackgroundAppPermission.Blocked, LocalizationService.Source("Message.BackgroundStateBlocked")),
    ];

    // Traduções: as novas chaves existem em pt-BR e en-US, com placeholders equivalentes.
    [Theory]
    [InlineData("Message.BackgroundApps")]
    [InlineData("Message.BackgroundRunningNow")]
    [InlineData("Message.BackgroundStateManaged")]
    [InlineData("Message.BackgroundStateAllowed")]
    [InlineData("Message.BackgroundStateBlocked")]
    [InlineData("Message.BackgroundStateAllowedByPolicy")]
    [InlineData("Message.BackgroundStateBlockedByPolicy")]
    [InlineData("Message.BackgroundStateBlockedGlobally")]
    [InlineData("Message.BackgroundStateProtected")]
    [InlineData("Message.BackgroundStateNotManageable")]
    [InlineData("Message.BackgroundStateUnknown")]
    [InlineData("Message.BackgroundExplainManaged")]
    [InlineData("Message.BackgroundExplainAllowedByPolicy")]
    [InlineData("Message.BackgroundExplainBlockedByPolicy")]
    [InlineData("Message.BackgroundExplainBlockedGlobally")]
    [InlineData("Message.BackgroundExplainProtected")]
    [InlineData("Message.BackgroundExplainNotManageable")]
    [InlineData("Message.BackgroundExplainUnknown")]
    [InlineData("Message.BackgroundRestrictedByManagedEnvironment")]
    [InlineData("Message.ReadingBackgroundApps")]
    [InlineData("Message.BackgroundInventoryUnavailable")]
    [InlineData("Message.BackgroundScanFailed")]
    [InlineData("Message.BackgroundGloballyDisabled")]
    [InlineData("Message.BackgroundUndoAvailable0")]
    [InlineData("Message.BackgroundApplyTitle")]
    [InlineData("Message.BackgroundChangeLine012")]
    [InlineData("Message.BackgroundImpactNote")]
    [InlineData("Message.BackgroundRestoreTitle")]
    [InlineData("Message.BackgroundRestoreLine01")]
    [InlineData("Message.BackgroundMore0")]
    [InlineData("Message.BackgroundAppliedAndVerified")]
    [InlineData("Message.BackgroundRestoredAndVerified")]
    [InlineData("Message.BackgroundPartiallyConfirmed")]
    [InlineData("Message.BackgroundChangesNotConfirmed")]
    [InlineData("Tweaks.BackgroundTitle")]
    [InlineData("Tweaks.BackgroundDescription")]
    [InlineData("Tweaks.BackgroundSearch")]
    [InlineData("Tweaks.BackgroundFilter")]
    [InlineData("Tweaks.BackgroundFilterAll")]
    [InlineData("Tweaks.BackgroundFilterAllowed")]
    [InlineData("Tweaks.BackgroundFilterBlocked")]
    [InlineData("Tweaks.BackgroundFilterManaged")]
    [InlineData("Tweaks.BackgroundFilterRestricted")]
    [InlineData("Tweaks.BackgroundFilterUnmanageable")]
    [InlineData("Tweaks.BackgroundApply")]
    [InlineData("Tweaks.BackgroundRestore")]
    [InlineData("Tweaks.BackgroundOpenStartup")]
    [InlineData("Tweaks.BackgroundEmpty")]
    [InlineData("Tweaks.BackgroundAllowedCount")]
    [InlineData("Tweaks.BackgroundBlockedCount")]
    [InlineData("Tweaks.BackgroundManageableCount")]
    [InlineData("Tweaks.BackgroundPermissionFor0")]
    [InlineData("Message.BackgroundPreferenceUnverified")]
    [InlineData("Message.BackgroundExplainPackagedDesktop")]
    [InlineData("Optimization.BackgroundSettings")]
    [InlineData("Optimization.BackgroundNative")]
    [InlineData("Optimization.BackgroundLegacy")]
    [InlineData("Optimization.PackageSettings")]
    public void Translations_exist_in_both_cultures(string key)
    {
        var portuguese = LocalizationService.Source(key);
        var english = LocalizationService.Resources.GetString(key, CultureInfoCache.English);
        Assert.False(string.IsNullOrWhiteSpace(portuguese), key);
        Assert.False(string.IsNullOrWhiteSpace(english), key);
        Assert.NotEqual(portuguese, english);
    }

    [Fact]
    public void Windows_adapter_stays_view_only()
    {
        var platform = new WindowsBackgroundAppsPlatform();
        Assert.False(((IBackgroundAppsPlatform)platform).SupportsDirectPreference);
        Assert.Throws<NotSupportedException>(() => platform.WritePermission("Microsoft.WindowsCamera_8wekyb3d8bbwe", BackgroundAppPermission.Blocked));
    }

    private static class CultureInfoCache
    {
        public static readonly System.Globalization.CultureInfo English = System.Globalization.CultureInfo.GetCultureInfo("en-US");
    }
}
