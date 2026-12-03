using System.ComponentModel;
using System.IO;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;
using Xunit;

namespace WinCoreManager.Tests;

// Provedores simulados: nenhum serviço, política ou permissão real é alterado.
public sealed class PrivacyServiceManagementTests : IDisposable
{
    private const string Svchost = @"%SystemRoot%\System32\svchost.exe -k LocalSystemNetworkRestricted -p";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WinCore.Services." + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static Func<ServiceReading, ServiceStartMode?, bool> Accept => (_, _) => true;
    private PrivacyServiceInventory Inventory(FakeServices platform) => new(platform, new FunctionalStateStore(_root));
    private bool HasBackup(string name) => File.Exists(Path.Combine(_root, name + ".json"));

    // ---------- Privacidade: autoridade por opção ----------

    [Theory]
    [InlineData(0, false, 0, 0)] // local, sem MDM, sessão disponível
    [InlineData(0, false, 1, 1)] // requer elevação
    [InlineData(0, false, 2, 2)] // conta errada
    [InlineData(0, true, 0, 4)]  // MDM da própria opção
    [InlineData(1, false, 0, 4)] // organização
    [InlineData(2, false, 0, 5)] // autoridade desconhecida
    public void Privacy_authorization_is_decided_per_option(int authority, bool mdm, int session, int expected)
        => Assert.Equal((OperationAccess)expected, WindowsPrivacyPlatform.Authorize((ManagementAuthority)authority, mdm, (OperationAccess)session));

    [Fact]
    public void Failed_mdm_probe_blocks_the_option_as_insufficient_evidence()
        => Assert.Equal(OperationAccess.NotHomologated, WindowsPrivacyPlatform.Authorize(ManagementAuthority.Local, null, OperationAccess.Available));

    [Theory]
    [InlineData(2, 0)] // somente conta corporativa registrada → local
    [InlineData(1, 1)] // dispositivo ingressado no Entra → organização
    [InlineData(0, 2)] // tipo de ingresso desconhecido → desconhecida
    public void Work_account_registration_alone_does_not_make_the_device_managed(int joinType, int expected)
        => Assert.Equal((ManagementAuthority)expected, new ManagementEvidence(0, 2, 0, true, 0, false, joinType).Authority);

    [Fact]
    public void Work_account_with_mdm_enrollment_is_still_managed()
        => Assert.Equal(ManagementAuthority.Organization, new ManagementEvidence(0, 2, 0, true, 0, true, 2).Authority);

    [Fact]
    public async Task Mdm_policy_for_one_option_blocks_only_that_option()
    {
        var platform = new MdmPrivacy("clipboard-sync");
        var service = new PrivacyService(platform, new FunctionalStateStore(Path.Combine(_root, "u")), new FunctionalStateStore(Path.Combine(_root, "m")));
        var rows = await service.ReadAsync(CancellationToken.None);
        var clipboard = rows.Single(row => row.Option.Id == "clipboard-sync");
        Assert.Equal(PrivacyOrigin.Mdm, clipboard.Origin);
        Assert.False(clipboard.CanApply);
        Assert.Equal(OperationAccess.PolicyManaged, clipboard.Access);
        Assert.Equal(LocalizationServiceText("Privacy.Blocked.Mdm"), new PrivacySetting(clipboard, false).UnavailableReason);
        Assert.All(rows.Where(row => row.Option.Id != "clipboard-sync"), row =>
        {
            Assert.True(row.CanApply);
            Assert.Equal(PrivacyOrigin.None, row.Origin);
        });
    }

    [Fact]
    public void Organization_reason_differs_from_unknown_authority()
    {
        var option = PrivacyService.Options[0];
        var organization = new PrivacyReading(option, PrivacyPolicyState.Unconfigured, false, false)
        { Access = OperationAccess.PolicyManaged, Authority = ManagementAuthority.Organization };
        var unknown = new PrivacyReading(option, PrivacyPolicyState.Unconfigured, false, false) { Access = OperationAccess.NotHomologated };
        Assert.Equal(LocalizationServiceText("Privacy.Blocked.Organization"), new PrivacySetting(organization, false).UnavailableReason);
        Assert.Equal(LocalizationServiceText("Privacy.WritesNotValidated"), new PrivacySetting(unknown, false).UnavailableReason);
    }

    [Fact]
    public void Observed_state_follows_the_policy_value_without_inventing_user_preference()
    {
        var option = PrivacyService.Options.Single(x => x.Id == "advertising-id");
        string Observed(PrivacyPolicyState state, int? value, PrivacyOrigin origin = PrivacyOrigin.None) =>
            new PrivacySetting(new PrivacyReading(option, state, false, false) { PolicyValue = value, Origin = origin }, false).Observed;
        Assert.Equal(LocalizationServiceText("Privacy.Observed.PolicyRestricted"), Observed(PrivacyPolicyState.Restricted, 1, PrivacyOrigin.WinCore));
        Assert.Equal(LocalizationServiceText("Privacy.Observed.PolicyOther"), Observed(PrivacyPolicyState.ConfiguredExternally, 0, PrivacyOrigin.Policy));
        Assert.Equal(LocalizationServiceText("Privacy.Observed.NotConfigured"), Observed(PrivacyPolicyState.Unconfigured, null));
        Assert.Equal(LocalizationServiceText("Privacy.Observed.Mdm"), Observed(PrivacyPolicyState.Unconfigured, null, PrivacyOrigin.Mdm));
        Assert.Equal(LocalizationServiceText("Privacy.Observed.Unknown"), Observed(PrivacyPolicyState.Unavailable, null));
    }

    [Fact]
    public void Compact_summary_distinguishes_policy_evidence_from_unknown_effective_state()
    {
        var option = PrivacyService.Options.Single(x => x.Id == "advertising-id");
        PrivacySetting Setting(PrivacyPolicyState state, int? value = null, PrivacyOrigin origin = PrivacyOrigin.None) =>
            new(new PrivacyReading(option, state, false, false) { PolicyValue = value, Origin = origin }, false);
        Assert.Equal(LocalizationServiceText("Privacy.Summary.Applied"), Setting(PrivacyPolicyState.Restricted, 1).RestrictionSummary);
        Assert.Equal(LocalizationServiceText("Privacy.Summary.NotApplied"), Setting(PrivacyPolicyState.Unconfigured).RestrictionSummary);
        Assert.Equal(LocalizationServiceText("Privacy.Summary.NotApplied"), Setting(PrivacyPolicyState.ConfiguredExternally, 0).RestrictionSummary);
        Assert.Equal(LocalizationServiceText("Privacy.Summary.Unknown"), Setting(PrivacyPolicyState.Unavailable).RestrictionSummary);
        Assert.Equal(LocalizationServiceText("Privacy.Summary.Unknown"), Setting(PrivacyPolicyState.PendingRecovery).RestrictionSummary);
        Assert.Equal(LocalizationServiceText("Privacy.Summary.Unknown"), Setting(PrivacyPolicyState.Unconfigured, null, PrivacyOrigin.Mdm).RestrictionSummary);
        Assert.Equal(LocalizationServiceText("Privacy.Summary.Blocked"), Setting(PrivacyPolicyState.ConfiguredExternally, 0).ShortReason);
        var managed = new PrivacySetting(new PrivacyReading(option, PrivacyPolicyState.Unconfigured, false, false)
            { Access = OperationAccess.PolicyManaged, Authority = ManagementAuthority.Organization }, false);
        Assert.Equal(LocalizationServiceText("Privacy.Summary.Managed"), managed.ShortReason);
        var admin = new PrivacySetting(new PrivacyReading(option, PrivacyPolicyState.Unconfigured, false, false)
            { Access = OperationAccess.RequiresElevation }, false);
        Assert.Equal(LocalizationServiceText("Privacy.Summary.Admin"), admin.ShortReason);
    }

    // ---------- Serviços: classificação ----------

    [Fact]
    public async Task Inventory_classifies_each_service_individually()
    {
        var platform = new FakeServices();
        var rows = await Inventory(platform).ReadAsync(CancellationToken.None);
        Assert.Equal(16, rows.Count);
        Assert.Equal(ServiceManagement.Manageable, rows.Single(x => x.Name == "RetailDemo").Management);
        Assert.Equal(ServiceManagement.Manageable, rows.Single(x => x.Name == "MapsBroker").Management);
        Assert.Equal(ServiceManagement.Protected, rows.Single(x => x.Name == "RemoteRegistry").Management);
        Assert.Equal(ServiceManagement.Protected, rows.Single(x => x.Name == "WbioSrvc").Management);
        Assert.Equal(ServiceManagement.CriticalDependency, rows.Single(x => x.Name == "Spooler").Management);
        Assert.Equal(ServiceManagement.Unproven, rows.Single(x => x.Name == "DiagTrack").Management);
        Assert.Equal(ServiceManagement.Unavailable, rows.Single(x => x.Name == "XboxNetApiSvc").Management);
        Assert.Equal(2, rows.Count(x => x.Management == ServiceManagement.Manageable));
    }

    [Fact]
    public async Task Organization_unknown_authority_permissions_and_identity_keep_services_read_only()
    {
        async Task<ServiceManagement> Classify(Action<FakeServices> arrange)
        {
            var platform = new FakeServices();
            arrange(platform);
            return (await Inventory(platform).ReadAsync(CancellationToken.None)).Single(x => x.Name == "RetailDemo").Management;
        }
        Assert.Equal(ServiceManagement.ExternallyManaged, await Classify(p => p.Authority = ManagementAuthority.Organization));
        Assert.Equal(ServiceManagement.ExternallyManaged, await Classify(p => p.LocalPolicy = true));
        Assert.Equal(ServiceManagement.Unproven, await Classify(p => p.LocalPolicy = null));
        Assert.Equal(ServiceManagement.Unproven, await Classify(p => p.Authority = ManagementAuthority.Unknown));
        Assert.Equal(ServiceManagement.RequiresAdministrator, await Classify(p => p.Access = OperationAccess.RequiresElevation));
        Assert.Equal(ServiceManagement.Unproven, await Classify(p => p.Services["RetailDemo"] = p.Services["RetailDemo"]! with { BinaryPath = @"C:\Tools\fake.exe" }));
        Assert.Equal(ServiceManagement.CriticalDependency, await Classify(p => p.Services["RetailDemo"] = p.Services["RetailDemo"]! with { HasDependents = true }));
        Assert.Equal(ServiceManagement.CriticalDependency, await Classify(p => p.Services["RetailDemo"] = p.Services["RetailDemo"]! with { HasDependents = null }));
        Assert.Equal(ServiceManagement.Protected, await Classify(p => p.Services["RetailDemo"] = p.Services["RetailDemo"]! with { StartType = 1 }));
        Assert.Equal(ServiceManagement.Unavailable, await Classify(p => p.Services["RetailDemo"] = null));
    }

    // ---------- Serviços: alteração supervisionada ----------

    [Fact]
    public async Task Refused_confirmation_writes_nothing()
    {
        var platform = new FakeServices();
        Assert.Equal(ServiceChangeStatus.Cancelled,
            await Inventory(platform).ChangeAsync("MapsBroker", ServiceStartMode.Disabled, (_, _) => false, CancellationToken.None));
        Assert.Equal(0, platform.Writes);
        Assert.False(HasBackup("MapsBroker"));
    }

    [Fact]
    public async Task Supervised_change_saves_backup_first_verifies_and_restores_delayed_automatic_exactly()
    {
        var platform = new FakeServices();
        var inventory = Inventory(platform);
        platform.BeforeWrite = () => Assert.True(HasBackup("MapsBroker"));
        Assert.Equal(ServiceChangeStatus.Applied, await inventory.ChangeAsync("MapsBroker", ServiceStartMode.Disabled, Accept, CancellationToken.None));
        Assert.Equal(4u, platform.Services["MapsBroker"]!.StartType);
        Assert.True(platform.Services["MapsBroker"]!.Delayed); // configuração adicional preservada

        var changed = (await Inventory(platform).ReadAsync(CancellationToken.None)).Single(x => x.Name == "MapsBroker");
        Assert.True(changed.Changed);
        Assert.True(changed.CanRestore);
        Assert.Equal(ServiceStartMode.Disabled, changed.StartMode);
        Assert.Equal(ServiceChangeStatus.Conflict, await inventory.ChangeAsync("MapsBroker", ServiceStartMode.Manual, Accept, CancellationToken.None));

        platform.BeforeWrite = null;
        Assert.Equal(ServiceChangeStatus.Restored, await Inventory(platform).ChangeAsync("MapsBroker", null, Accept, CancellationToken.None));
        Assert.Equal(2u, platform.Services["MapsBroker"]!.StartType);
        Assert.True(platform.Services["MapsBroker"]!.Delayed);
        Assert.Equal(ServiceStartMode.AutomaticDelayed, platform.Read("MapsBroker").StartMode);
        Assert.False(HasBackup("MapsBroker"));
    }

    [Fact]
    public async Task External_change_between_confirmation_and_write_is_rejected_without_backup()
    {
        var platform = new FakeServices();
        var result = await Inventory(platform).ChangeAsync("RetailDemo", ServiceStartMode.Disabled, (_, _) =>
        {
            platform.Services["RetailDemo"] = platform.Services["RetailDemo"]! with { StartType = 2 };
            return true;
        }, CancellationToken.None);
        Assert.Equal(ServiceChangeStatus.Conflict, result);
        Assert.Equal(0, platform.Writes);
        Assert.Equal(2u, platform.Services["RetailDemo"]!.StartType);
        Assert.False(HasBackup("RetailDemo"));
    }

    [Fact]
    public async Task Change_racing_inside_the_write_is_rejected_and_backup_discarded()
    {
        var platform = new FakeServices();
        platform.BeforeWrite = () => platform.Services["RetailDemo"] = platform.Services["RetailDemo"]! with { StartType = 2 };
        Assert.Equal(ServiceChangeStatus.Conflict,
            await Inventory(platform).ChangeAsync("RetailDemo", ServiceStartMode.Disabled, Accept, CancellationToken.None));
        // Nada foi gravado pelo WinCore: a configuração externa permanece e não sobra backup enganoso.
        Assert.False(HasBackup("RetailDemo"));
        Assert.Equal(0, platform.Writes);
        Assert.Equal(2u, platform.Services["RetailDemo"]!.StartType);
    }

    [Fact]
    public async Task Unverified_write_reports_unconfirmed_and_keeps_backup()
    {
        var platform = new FakeServices { IgnoreWrites = true };
        Assert.Equal(ServiceChangeStatus.Unconfirmed,
            await Inventory(platform).ChangeAsync("RetailDemo", ServiceStartMode.Disabled, Accept, CancellationToken.None));
        Assert.True(HasBackup("RetailDemo"));
    }

    [Fact]
    public async Task Write_failure_after_backup_reports_unconfirmed_not_success()
    {
        var platform = new FakeServices { ThrowOnWrite = true };
        Assert.Equal(ServiceChangeStatus.Unconfirmed,
            await Inventory(platform).ChangeAsync("RetailDemo", ServiceStartMode.Disabled, Accept, CancellationToken.None));
        Assert.True(HasBackup("RetailDemo"));
        // O backup não fica preso: o serviço segue no estado original e a restauração apenas o descarta.
        platform.ThrowOnWrite = false;
        Assert.True((await Inventory(platform).ReadAsync(CancellationToken.None)).Single(x => x.Name == "RetailDemo").CanRestore);
        Assert.Equal(ServiceChangeStatus.Restored, await Inventory(platform).ChangeAsync("RetailDemo", null, Accept, CancellationToken.None));
        Assert.False(HasBackup("RetailDemo"));
    }

    [Fact]
    public async Task Permission_denied_unknown_authority_and_missing_service_block_without_confirmation()
    {
        foreach (var arrange in new Action<FakeServices>[]
        {
            p => p.Access = OperationAccess.RequiresElevation,
            p => p.Authority = ManagementAuthority.Unknown,
            p => p.Services["RetailDemo"] = null,
            p => p.Services["RetailDemo"] = p.Services["RetailDemo"]! with { BinaryPath = @"C:\Tools\fake.exe" },
        })
        {
            var platform = new FakeServices();
            arrange(platform);
            var asked = false;
            Assert.Equal(ServiceChangeStatus.Unavailable, await Inventory(platform).ChangeAsync("RetailDemo", ServiceStartMode.Disabled,
                (_, _) => asked = true, CancellationToken.None));
            Assert.False(asked);
            Assert.Equal(0, platform.Writes);
        }
    }

    [Fact]
    public async Task Ineligible_service_or_target_is_never_changed()
    {
        var platform = new FakeServices();
        var inventory = Inventory(platform);
        Assert.Equal(ServiceChangeStatus.Unavailable, await inventory.ChangeAsync("DiagTrack", ServiceStartMode.Disabled, Accept, CancellationToken.None));
        Assert.Equal(ServiceChangeStatus.Unavailable, await inventory.ChangeAsync("RetailDemo", ServiceStartMode.Automatic, Accept, CancellationToken.None));
        Assert.Equal(ServiceChangeStatus.Unavailable, await inventory.ChangeAsync("RetailDemo", ServiceStartMode.Manual, Accept, CancellationToken.None));
        Assert.Equal(ServiceChangeStatus.Unavailable, await new PrivacyServiceInventory(platform).ChangeAsync("RetailDemo", ServiceStartMode.Disabled, Accept, CancellationToken.None));
        Assert.Equal(0, platform.Writes);
    }

    [Fact]
    public async Task Query_failure_reports_failed_without_writing()
    {
        var platform = new FakeServices { ThrowOnQuery = true };
        Assert.Equal(ServiceChangeStatus.Failed, await Inventory(platform).ChangeAsync("RetailDemo", ServiceStartMode.Disabled, Accept, CancellationToken.None));
        Assert.Equal(0, platform.Writes);
    }

    [Fact]
    public async Task Restore_does_not_overwrite_external_reconfiguration_or_replaced_service()
    {
        foreach (var external in new Func<ServiceSnapshot, ServiceSnapshot?>[]
        {
            snapshot => snapshot with { StartType = 2 },
            snapshot => snapshot with { BinaryPath = @"C:\Tools\fake.exe -k x" },
            _ => null,
        })
        {
            var platform = new FakeServices();
            Assert.Equal(ServiceChangeStatus.Applied, await Inventory(platform).ChangeAsync("RetailDemo", ServiceStartMode.Disabled, Accept, CancellationToken.None));
            var changed = external(platform.Services["RetailDemo"]!);
            platform.Services["RetailDemo"] = changed;
            var writes = platform.Writes;
            Assert.Equal(ServiceChangeStatus.Conflict, await Inventory(platform).ChangeAsync("RetailDemo", null, Accept, CancellationToken.None));
            Assert.Equal(writes, platform.Writes);
            Assert.Equal(changed, platform.Services["RetailDemo"]);
            Assert.True(HasBackup("RetailDemo"));
            Assert.False((await Inventory(platform).ReadAsync(CancellationToken.None)).Single(x => x.Name == "RetailDemo").CanRestore);
            File.Delete(Path.Combine(_root, "RetailDemo.json"));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public async Task Local_service_policy_appearing_after_the_change_blocks_restore_and_keeps_backup(bool? policy)
    {
        var platform = new FakeServices();
        Assert.Equal(ServiceChangeStatus.Applied, await Inventory(platform).ChangeAsync("RetailDemo", ServiceStartMode.Disabled, Accept, CancellationToken.None));
        platform.LocalPolicy = policy;
        var writes = platform.Writes;
        Assert.Equal(ServiceChangeStatus.Unavailable, await Inventory(platform).ChangeAsync("RetailDemo", null, Accept, CancellationToken.None));
        Assert.Equal(writes, platform.Writes);
        Assert.True(HasBackup("RetailDemo"));
    }

    [Fact]
    public async Task Local_service_policy_detected_between_confirmation_and_write_blocks_the_change()
    {
        var platform = new FakeServices();
        Assert.Equal(ServiceChangeStatus.Unavailable, await Inventory(platform).ChangeAsync("RetailDemo", ServiceStartMode.Disabled,
            (_, _) => { platform.LocalPolicy = true; return true; }, CancellationToken.None));
        Assert.Equal(0, platform.Writes);
        Assert.False(HasBackup("RetailDemo"));
    }

    [Fact]
    public void Local_security_template_service_section_is_read_per_service()
    {
        string[] template = ["[Unicode]", "Unicode=yes", "[Service General Setting]", "\"MapsBroker\",4,\"\"", "; comentário", "[Registry Values]", "\"RetailDemo\",1"];
        Assert.True(WindowsServiceInventory.TemplateConfiguresService(template, "MapsBroker"));
        Assert.True(WindowsServiceInventory.TemplateConfiguresService(template, "mapsbroker"));
        Assert.False(WindowsServiceInventory.TemplateConfiguresService(template, "RetailDemo"));
        Assert.False(WindowsServiceInventory.TemplateConfiguresService(["[Unicode]", "Unicode=yes"], "RetailDemo"));
        Assert.Null(WindowsServiceInventory.TemplateConfiguresService(["[Service General Setting]", "linha sem formato"], "RetailDemo"));
    }

    [Fact]
    public async Task Restore_already_done_externally_only_discards_the_backup()
    {
        var platform = new FakeServices();
        Assert.Equal(ServiceChangeStatus.Applied, await Inventory(platform).ChangeAsync("RetailDemo", ServiceStartMode.Disabled, Accept, CancellationToken.None));
        platform.Services["RetailDemo"] = platform.Services["RetailDemo"]! with { StartType = 3 };
        var writes = platform.Writes;
        Assert.Equal(ServiceChangeStatus.Restored, await Inventory(platform).ChangeAsync("RetailDemo", null, (_, _) => throw new InvalidOperationException(), CancellationToken.None));
        Assert.Equal(writes, platform.Writes);
        Assert.False(HasBackup("RetailDemo"));
    }

    [Fact]
    public async Task Corrupt_service_backup_blocks_changes_and_is_preserved()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "RetailDemo.json"), "{corrupt");
        var platform = new FakeServices();
        Assert.Equal(ServiceChangeStatus.Failed, await Inventory(platform).ChangeAsync("RetailDemo", ServiceStartMode.Disabled, Accept, CancellationToken.None));
        Assert.Equal(ServiceManagement.Unproven, (await Inventory(platform).ReadAsync(CancellationToken.None)).Single(x => x.Name == "RetailDemo").Management);
        Assert.Equal(0, platform.Writes);
        Assert.True(HasBackup("RetailDemo"));
    }

    // ---------- Interface ----------

    [Fact]
    public void Service_row_offers_only_real_targets_and_separates_running_from_startup()
    {
        var manual = new ServiceReading("RetailDemo", ServiceRunState.Running, ServiceStartMode.Manual) { Management = ServiceManagement.Manageable };
        var row = new PrivacyServiceRow(manual, canChange: true);
        Assert.Equal([ServiceStartMode.Disabled], row.Targets.Select(x => x.Mode));
        Assert.True(row.ShowApply);
        Assert.Null(row.ReadOnlyReason);
        Assert.False(new PrivacyServiceRow(manual, canChange: false).ShowApply);

        var blocked = new PrivacyServiceRow(manual with { Management = ServiceManagement.ExternallyManaged }, canChange: true);
        Assert.False(blocked.ShowApply);
        Assert.False(blocked.ShowRestore);
        Assert.Equal(LocalizationServiceText("Privacy.ServiceReason.ExternallyManaged"), blocked.ReadOnlyReason);

        var changed = new PrivacyServiceRow(manual with { Changed = true, CanRestore = true, StartMode = ServiceStartMode.Disabled }, canChange: true);
        Assert.False(changed.ShowApply);
        Assert.True(changed.ShowRestore);

        var readOnly = new PrivacyServiceRow(new ServiceReading("DiagTrack", ServiceRunState.Running, ServiceStartMode.Automatic), canChange: true);
        Assert.False(readOnly.ShowApply);
        Assert.Equal(LocalizationServiceText("Privacy.Service.DiagTrack.ReadOnlyReason"), readOnly.ReadOnlyReason);
    }

    [Fact]
    public void Filters_combine_state_startup_and_management()
    {
        var delayed = new ServiceReading("MapsBroker", ServiceRunState.Stopped, ServiceStartMode.AutomaticDelayed) { Management = ServiceManagement.Manageable };
        var changed = new ServiceReading("RetailDemo", ServiceRunState.Stopped, ServiceStartMode.Disabled) { Changed = true, Management = ServiceManagement.Manageable };
        var running = new ServiceReading("Spooler", ServiceRunState.Running, ServiceStartMode.Automatic) { Management = ServiceManagement.CriticalDependency };
        Assert.True(PrivacyPresentation.MatchesFilter(delayed, 2, 2, 1));
        Assert.False(PrivacyPresentation.MatchesFilter(delayed, 0, 1, 0));
        Assert.True(PrivacyPresentation.MatchesFilter(changed, 0, 4, 3));
        Assert.False(PrivacyPresentation.MatchesFilter(delayed, 0, 0, 3));
        Assert.True(PrivacyPresentation.MatchesFilter(running, 1, 1, 2));
        Assert.False(PrivacyPresentation.MatchesFilter(running, 0, 0, 1));
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public void New_states_are_translated(string language)
    {
        var resources = WinCoreManager.Localization.LocalizationService.Resources.GetResourceSet(System.Globalization.CultureInfo.GetCultureInfo(language), true, false);
        Assert.NotNull(resources);
        var keys = Enum.GetValues<ServiceManagement>().SelectMany(x => new[] { $"Privacy.ServiceManagement.{x}", $"Privacy.ServiceReason.{x}" })
            .Concat(Enum.GetValues<ServiceChangeStatus>().Select(x => $"Privacy.ServiceResult.{x}"))
            .Concat(new[] { ServiceStartMode.Automatic, ServiceStartMode.AutomaticDelayed, ServiceStartMode.Manual, ServiceStartMode.Disabled }.Select(x => $"Privacy.ServiceTarget.{x}"))
            .Concat(Enum.GetValues<PrivacyOrigin>().Select(x => $"Privacy.Origin.{x}"))
            .Concat(PrivacyServiceInventory.Manageable.Select(x => $"Privacy.Service.{x}.Effect"))
            .Concat(["Privacy.Origin.Unknown", "Privacy.Blocked.Mdm", "Privacy.Blocked.Organization", "Privacy.Observed.PolicyRestricted",
                "Privacy.Observed.PolicyOther", "Privacy.Observed.Mdm", "Privacy.Observed.NotConfigured", "Privacy.Services.Apply",
                "Privacy.Services.RestoreOriginal", "Privacy.Services.ConfirmNote", "Privacy.Services.ChangedByWinCore", "Privacy.Services.ChangedBlocked"]);
        foreach (var key in keys) Assert.False(string.IsNullOrWhiteSpace(resources.GetString(key)), key);
    }

    private static string LocalizationServiceText(string key) => WinCoreManager.Localization.LocalizationService.Current[key];

    private sealed class MdmPrivacy(string mdmOption) : IPrivacyPlatform
    {
        public bool CanWrite(PrivacyOption option) => option.Id != mdmOption;
        public int? Read(PrivacyOption option) => null;
        public bool MdmConfigured(PrivacyOption option) => option.Id == mdmOption;
        public ManagementAuthority ReadAuthority() => ManagementAuthority.Local;
        public bool CompareExchange(PrivacyOption option, int? expected, int? desired) => false;
    }

    internal sealed class FakeServices : IServiceInventoryPlatform
    {
        public Dictionary<string, ServiceSnapshot?> Services { get; } = new()
        {
            ["RetailDemo"] = new(0x20, Svchost, 3, false, false),
            ["MapsBroker"] = new(0x20, @"%SystemRoot%\System32\svchost.exe -k NetworkService -p", 2, true, false),
        };
        public ManagementAuthority Authority { get; set; } = ManagementAuthority.Local;
        public OperationAccess Access { get; set; } = OperationAccess.Available;
        public bool? LocalPolicy { get; set; } = false;
        public bool? LocalServicePolicy(string name) => LocalPolicy;
        public Action? BeforeWrite { get; set; }
        public bool IgnoreWrites, ThrowOnWrite, ThrowOnQuery;
        public int Writes;

        public ServiceReading Read(string name)
        {
            if (name == "XboxNetApiSvc") return new(name, ServiceRunState.Unavailable, ServiceStartMode.Unknown);
            if (!Services.TryGetValue(name, out var snapshot)) return new(name, ServiceRunState.Running, ServiceStartMode.Automatic);
            if (snapshot is null) return new(name, ServiceRunState.Unavailable, ServiceStartMode.Unknown);
            var mode = snapshot.StartType switch
            {
                2 => snapshot.Delayed ? ServiceStartMode.AutomaticDelayed : ServiceStartMode.Automatic,
                3 => ServiceStartMode.Manual, 4 => ServiceStartMode.Disabled, _ => ServiceStartMode.Unknown,
            };
            return new(name, ServiceRunState.Stopped, mode);
        }

        public ServiceSnapshot? Query(string name) => ThrowOnQuery ? throw new Win32Exception(5) : Services.GetValueOrDefault(name);
        public OperationAccess ChangeAccess(string name) => Access;
        public ManagementAuthority ReadAuthority() => Authority;

        public bool CompareExchangeStart(string name, ServiceSnapshot expected, uint startType, bool delayed)
        {
            BeforeWrite?.Invoke();
            if (Services.GetValueOrDefault(name) != expected) return false;
            Writes++;
            if (ThrowOnWrite) throw new Win32Exception(1061);
            if (!IgnoreWrites) Services[name] = expected with { StartType = startType, Delayed = startType == 2 ? delayed : expected.Delayed };
            return true;
        }
    }
}
