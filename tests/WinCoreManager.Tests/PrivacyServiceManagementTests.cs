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
            Assert.Equal(!row.Option.RestoreOnly, row.CanApply);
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
        // Só a biometria permanece bloqueada por natureza; os demais dependem das verificações em tempo real.
        Assert.Equal(ServiceManagement.Protected, rows.Single(x => x.Name == "WbioSrvc").Management);
        Assert.Empty(rows.Single(x => x.Name == "WbioSrvc").Targets);
        Assert.All(rows.Where(x => x.Name != "WbioSrvc"), x => Assert.Equal(ServiceManagement.Manageable, x.Management));
        Assert.Equal(15, rows.Count(x => x.Management == ServiceManagement.Manageable));
        platform.Services["XboxNetApiSvc"] = null;
        Assert.Equal(ServiceManagement.Unavailable, (await Inventory(platform).ReadAsync(CancellationToken.None)).Single(x => x.Name == "XboxNetApiSvc").Management);
    }

    [Theory]
    [InlineData("RetailDemo", "Automatic,AutomaticDelayed,Disabled")]
    [InlineData("MapsBroker", "Automatic,Manual,Disabled")]
    [InlineData("DiagTrack", "Automatic,AutomaticDelayed,Manual")]
    [InlineData("WSearch", "Automatic,Manual")]                 // dependentes: desabilitar quebraria Pastas de Trabalho e o compartilhamento do WMP
    [InlineData("XblAuthManager", "Automatic,AutomaticDelayed")] // XblGameSave depende dele
    [InlineData("RemoteRegistry", "Manual")]                     // nunca automático: superfície de ataque remota
    [InlineData("WerSvc", "Automatic,AutomaticDelayed")]         // Microsoft: não desabilitar
    [InlineData("Spooler", "AutomaticDelayed,Manual,Disabled")]
    public async Task Offered_targets_follow_policy_dependents_and_current_mode(string name, string expected)
    {
        var rows = await Inventory(new FakeServices()).ReadAsync(CancellationToken.None);
        Assert.Equal(expected, string.Join(",", rows.Single(x => x.Name == name).Targets));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public async Task Installed_or_unverifiable_printers_keep_the_spooler_starting_automatically(bool? printers)
    {
        var platform = new FakeServices { Printers = printers };
        var spooler = (await Inventory(platform).ReadAsync(CancellationToken.None)).Single(x => x.Name == "Spooler");
        Assert.Equal(ServiceManagement.Manageable, spooler.Management);
        Assert.Equal([ServiceStartMode.AutomaticDelayed], spooler.Targets);
        Assert.Equal([ServiceControl.Restart], spooler.Controls); // parar deixaria de imprimir; reiniciar não
        var asked = false;
        Assert.Equal(ServiceChangeStatus.Unavailable, await Inventory(platform).ChangeAsync("Spooler", ServiceStartMode.Disabled,
            (_, _) => asked = true, CancellationToken.None));
        Assert.False(asked);
        Assert.Equal(0, platform.Writes);
    }

    [Fact]
    public async Task Each_service_must_run_its_own_system_image()
    {
        async Task<ServiceManagement> Classify(string name, string path)
        {
            var platform = new FakeServices();
            platform.Services[name] = platform.Services[name]! with { BinaryPath = path };
            return (await Inventory(platform).ReadAsync(CancellationToken.None)).Single(x => x.Name == name).Management;
        }
        Assert.Equal(ServiceManagement.Unproven, await Classify("Spooler", Svchost));
        Assert.Equal(ServiceManagement.Unproven, await Classify("Spooler", @"C:\Tools\spoolsv.exe"));
        Assert.Equal(ServiceManagement.Unproven, await Classify("RetailDemo", @"%SystemRoot%\System32\spoolsv.exe"));
        Assert.Equal(ServiceManagement.Unproven, await Classify("WSearch", @"%SystemRoot%\System32\SearchIndexerX.exe /Embedding"));
        Assert.Equal(ServiceManagement.Manageable, await Classify("Spooler", @"""C:\Windows\System32\spoolsv.exe"""));
    }

    [Fact]
    public async Task Dependents_block_only_disabling_never_asking_for_it()
    {
        var platform = new FakeServices();
        var asked = false;
        Assert.Equal(ServiceChangeStatus.Unavailable, await Inventory(platform).ChangeAsync("WSearch", ServiceStartMode.Disabled,
            (_, _) => asked = true, CancellationToken.None));
        Assert.Equal(ServiceChangeStatus.Unavailable, await Inventory(platform).ChangeAsync("RemoteRegistry", ServiceStartMode.Automatic,
            (_, _) => asked = true, CancellationToken.None));
        Assert.False(asked);
        Assert.Equal(0, platform.Writes);
        Assert.Equal(ServiceChangeStatus.Applied, await Inventory(platform).ChangeAsync("WSearch", ServiceStartMode.Manual, Accept, CancellationToken.None));
        Assert.Equal(3u, platform.Services["WSearch"]!.StartType);
    }

    [Fact]
    public async Task Automatic_and_delayed_targets_write_the_delayed_flag_and_restore_it()
    {
        var platform = new FakeServices();
        Assert.Equal(ServiceChangeStatus.Applied, await Inventory(platform).ChangeAsync("RetailDemo", ServiceStartMode.AutomaticDelayed, Accept, CancellationToken.None));
        Assert.Equal((2u, true), (platform.Services["RetailDemo"]!.StartType, platform.Services["RetailDemo"]!.Delayed));
        Assert.Equal(ServiceChangeStatus.Restored, await Inventory(platform).ChangeAsync("RetailDemo", null, Accept, CancellationToken.None));
        Assert.Equal(ServiceStartMode.Manual, platform.Read("RetailDemo").StartMode);

        Assert.Equal(ServiceChangeStatus.Applied, await Inventory(platform).ChangeAsync("MapsBroker", ServiceStartMode.Automatic, Accept, CancellationToken.None));
        Assert.Equal((2u, false), (platform.Services["MapsBroker"]!.StartType, platform.Services["MapsBroker"]!.Delayed));
        Assert.Equal(ServiceChangeStatus.Restored, await Inventory(platform).ChangeAsync("MapsBroker", null, Accept, CancellationToken.None));
        Assert.Equal(ServiceStartMode.AutomaticDelayed, platform.Read("MapsBroker").StartMode);
    }

    [Fact]
    public async Task External_change_of_only_the_delayed_flag_blocks_restore()
    {
        var platform = new FakeServices();
        Assert.Equal(ServiceChangeStatus.Applied, await Inventory(platform).ChangeAsync("RetailDemo", ServiceStartMode.Automatic, Accept, CancellationToken.None));
        platform.Services["RetailDemo"] = platform.Services["RetailDemo"]! with { Delayed = true };
        var writes = platform.Writes;
        Assert.Equal(ServiceChangeStatus.Conflict, await Inventory(platform).ChangeAsync("RetailDemo", null, Accept, CancellationToken.None));
        Assert.Equal(writes, platform.Writes);
        Assert.True(HasBackup("RetailDemo"));
    }

    [Fact]
    public async Task Backup_written_before_delayed_tracking_still_restores()
    {
        Directory.CreateDirectory(_root);
        var platform = new FakeServices();
        platform.Services["RetailDemo"] = platform.Services["RetailDemo"]! with { StartType = 4 };
        File.WriteAllText(Path.Combine(_root, "RetailDemo.json"),
            $$"""{"Version":1,"Name":"RetailDemo","ServiceType":32,"BinaryPath":{{System.Text.Json.JsonSerializer.Serialize(Svchost)}},"BeforeStart":3,"BeforeDelayed":false,"AfterStart":4}""");
        Assert.True((await Inventory(platform).ReadAsync(CancellationToken.None)).Single(x => x.Name == "RetailDemo").CanRestore);
        Assert.Equal(ServiceChangeStatus.Restored, await Inventory(platform).ChangeAsync("RetailDemo", null, Accept, CancellationToken.None));
        Assert.Equal(3u, platform.Services["RetailDemo"]!.StartType);
    }

    // ---------- Serviços: iniciar, parar e reiniciar ----------

    [Theory]
    [InlineData("SysMain", "Stop,Restart")]
    [InlineData("RetailDemo", "Start")]
    [InlineData("DiagTrack", "")]       // desabilitado: o SCM recusaria iniciar
    [InlineData("RemoteRegistry", "")]  // a política nunca o deixa em execução por iniciativa do WinCore
    [InlineData("WSearch", "")]         // parar derrubaria dependentes
    [InlineData("XblAuthManager", "")]
    [InlineData("WbioSrvc", "")]
    public async Task Run_controls_are_offered_only_when_safe(string name, string expected)
    {
        var platform = new FakeServices();
        platform.Services["RemoteRegistry"] = platform.Services["RemoteRegistry"]! with { StartType = 3 };
        var rows = await Inventory(platform).ReadAsync(CancellationToken.None);
        Assert.Equal(expected, string.Join(",", rows.Single(x => x.Name == name).Controls));
    }

    [Fact]
    public async Task Stop_and_start_are_confirmed_verified_and_change_no_configuration()
    {
        var platform = new FakeServices();
        var before = platform.Services["SysMain"];
        Assert.Equal(ServiceChangeStatus.Cancelled, await Inventory(platform).ControlAsync("SysMain", ServiceControl.Stop, (_, _) => false, CancellationToken.None));
        Assert.Equal(0, platform.Controls);
        Assert.Equal(ServiceChangeStatus.Applied, await Inventory(platform).ControlAsync("SysMain", ServiceControl.Stop, (_, _) => true, CancellationToken.None));
        Assert.DoesNotContain("SysMain", platform.Running);
        Assert.Equal(ServiceChangeStatus.Applied, await Inventory(platform).ControlAsync("SysMain", ServiceControl.Start, (_, _) => true, CancellationToken.None));
        Assert.Equal(ServiceChangeStatus.Applied, await Inventory(platform).ControlAsync("SysMain", ServiceControl.Restart, (_, _) => true, CancellationToken.None));
        Assert.Contains("SysMain", platform.Running);
        Assert.Equal(before, platform.Services["SysMain"]);
        Assert.Equal(0, platform.Writes);
        Assert.False(HasBackup("SysMain"));
    }

    [Fact]
    public async Task Run_control_rechecks_state_and_configuration_after_confirmation()
    {
        var platform = new FakeServices();
        Assert.Equal(ServiceChangeStatus.Conflict, await Inventory(platform).ControlAsync("SysMain", ServiceControl.Stop,
            (_, _) => { platform.Running.Remove("SysMain"); return true; }, CancellationToken.None));
        platform.Running.Add("SysMain");
        Assert.Equal(ServiceChangeStatus.Conflict, await Inventory(platform).ControlAsync("SysMain", ServiceControl.Stop,
            (_, _) => { platform.Services["SysMain"] = platform.Services["SysMain"]! with { StartType = 3 }; return true; }, CancellationToken.None));
        Assert.Equal(ServiceChangeStatus.Unavailable, await Inventory(platform).ControlAsync("SysMain", ServiceControl.Stop,
            (_, _) => { platform.Authority = ManagementAuthority.Organization; return true; }, CancellationToken.None));
        Assert.Equal(0, platform.Controls);
    }

    [Fact]
    public async Task Ineligible_or_blocked_run_controls_never_ask()
    {
        var asked = false;
        foreach (var (name, action, arrange) in new (string, ServiceControl, Action<FakeServices>)[]
        {
            ("WbioSrvc", ServiceControl.Start, _ => { }),
            ("DiagTrack", ServiceControl.Start, _ => { }),
            ("WSearch", ServiceControl.Stop, _ => { }),
            ("RetailDemo", ServiceControl.Stop, _ => { }),
            ("SysMain", ServiceControl.Stop, p => p.Access = OperationAccess.RequiresElevation),
            ("SysMain", ServiceControl.Stop, p => p.LocalPolicy = true),
        })
        {
            var platform = new FakeServices();
            arrange(platform);
            Assert.Equal(ServiceChangeStatus.Unavailable, await Inventory(platform).ControlAsync(name, action, (_, _) => asked = true, CancellationToken.None));
            Assert.Equal(0, platform.Controls);
        }
        Assert.False(asked);
    }

    [Fact]
    public async Task Unverified_or_failed_run_control_is_not_reported_as_success()
    {
        Assert.Equal(ServiceChangeStatus.Unconfirmed, await Inventory(new FakeServices { IgnoreControls = true })
            .ControlAsync("SysMain", ServiceControl.Stop, (_, _) => true, CancellationToken.None));
        Assert.Equal(ServiceChangeStatus.Unconfirmed, await Inventory(new FakeServices { ThrowOnControl = true })
            .ControlAsync("SysMain", ServiceControl.Stop, (_, _) => true, CancellationToken.None));
        Assert.Equal(ServiceChangeStatus.Failed, await Inventory(new FakeServices { ThrowOnQuery = true })
            .ControlAsync("SysMain", ServiceControl.Stop, (_, _) => true, CancellationToken.None));
    }

    [Theory]
    [InlineData("WSD-1a483e51-5f03-4ca4-8a4d-04ef7d999dc3", true)]
    [InlineData("USB001", true)]
    [InlineData("IP_192.168.0.20", true)]
    [InlineData("LPT1:", true)]
    [InlineData("COM3:", true)]
    [InlineData("PORTPROMPT:", false)]
    [InlineData("FOXIT_PDF:", false)]
    [InlineData("nul:", false)]
    [InlineData("", true)] // sem porta legível: tratar como física e manter o spooler
    public void Printer_ports_are_classified_conservatively(string port, bool physical)
        => Assert.Equal(physical, WindowsServiceInventory.IsPhysicalPrinterPort(port));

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
        Assert.Equal(ServiceManagement.Manageable, await Classify(p => p.Services["RetailDemo"] = p.Services["RetailDemo"]! with { HasDependents = true }));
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
        Assert.Equal(ServiceChangeStatus.Unavailable, await inventory.ChangeAsync("WbioSrvc", ServiceStartMode.Disabled, Accept, CancellationToken.None));
        Assert.Equal(ServiceChangeStatus.Unavailable, await inventory.ChangeAsync("DiagTrack", ServiceStartMode.Disabled, Accept, CancellationToken.None));
        Assert.Equal(ServiceChangeStatus.Unavailable, await inventory.ChangeAsync("RetailDemo", ServiceStartMode.Unknown, Accept, CancellationToken.None));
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
        var manual = new ServiceReading("RetailDemo", ServiceRunState.Running, ServiceStartMode.Manual)
        {
            Management = ServiceManagement.Manageable, Targets = [ServiceStartMode.Automatic, ServiceStartMode.Disabled],
            Controls = [ServiceControl.Stop, ServiceControl.Restart], HasDependents = false, InUse = false,
        };
        var row = new PrivacyServiceRow(manual, canChange: true);
        Assert.Equal([ServiceStartMode.Automatic, ServiceStartMode.Disabled], row.Targets.Select(x => x.Mode));
        Assert.True(row.ShowApply);
        Assert.Null(row.ReadOnlyReason);
        Assert.True(row.CanStop);
        Assert.True(row.CanRestart);
        Assert.False(row.CanStart);
        Assert.Equal(LocalizationServiceText("Privacy.ServiceManagement.Manageable"), row.Protection.Text);
        var locked = new PrivacyServiceRow(manual, canChange: false);
        Assert.False(locked.ShowApply);
        Assert.False(locked.CanStop);

        var blocked = new PrivacyServiceRow(manual with { Management = ServiceManagement.ExternallyManaged }, canChange: true);
        Assert.False(blocked.ShowApply);
        Assert.False(blocked.ShowRestore);
        Assert.Equal(LocalizationServiceText("Privacy.ServiceReason.ExternallyManaged"), blocked.ReadOnlyReason);

        var changed = new PrivacyServiceRow(manual with { Changed = true, CanRestore = true, StartMode = ServiceStartMode.Disabled }, canChange: true);
        Assert.False(changed.ShowApply);
        Assert.True(changed.ShowRestore);

        var readOnly = new PrivacyServiceRow(new ServiceReading("WbioSrvc", ServiceRunState.Running, ServiceStartMode.Manual)
            { Management = ServiceManagement.Protected }, canChange: true);
        Assert.False(readOnly.ShowApply);
        Assert.Equal(LocalizationServiceText("Privacy.Service.WbioSrvc.ReadOnlyReason"), readOnly.ReadOnlyReason);
        Assert.Equal(LocalizationServiceText("Privacy.ServiceManagement.Protected"), readOnly.Protection.Text);

        // Dependentes e impressoras explicam por que um destino não aparece.
        var search = new PrivacyServiceRow(new ServiceReading("WSearch", ServiceRunState.Running, ServiceStartMode.AutomaticDelayed)
            { Management = ServiceManagement.Manageable, Targets = [ServiceStartMode.Automatic, ServiceStartMode.Manual], HasDependents = true, InUse = false }, canChange: true);
        Assert.Equal(LocalizationServiceText("Privacy.Services.LimitDependents"), search.Limit);
        var spooler = new PrivacyServiceRow(new ServiceReading("Spooler", ServiceRunState.Running, ServiceStartMode.Automatic)
            { Management = ServiceManagement.Manageable, Targets = [ServiceStartMode.AutomaticDelayed], HasDependents = false, InUse = true }, canChange: true);
        Assert.Equal(LocalizationServiceText("Privacy.Services.LimitPrinters"), spooler.Limit);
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
            .Concat(Enum.GetValues<ServiceControl>().SelectMany(x => new[] { $"Privacy.ServiceControl.{x}", $"Privacy.ServiceControlConfirm.{x}" }))
            .Concat(["Privacy.Services.Protection.Limited", "Privacy.Services.Details", "Privacy.Services.OpenWindows",
                "Privacy.Services.OpenWindowsFailed", "Privacy.Services.LimitDependents", "Privacy.Services.LimitPrinters", "Privacy.Services.LimitPolicy",
                "Privacy.Services.ColumnService", "Privacy.Services.ColumnState", "Privacy.Services.ColumnStart", "Privacy.Services.ColumnProtection",
                "Privacy.Services.ColumnAction", "Privacy.Services.ControlNote", "Privacy.Services.ApplyShort", "Privacy.ServiceControlResult.Applied", "Privacy.ServiceControlResult.Unconfirmed"])
            .Concat(Enum.GetValues<ServiceRunState>().Select(x => $"Privacy.ServiceRun.{x}"))
            .Concat(Enum.GetValues<ServiceStartMode>().Select(x => $"Privacy.ServiceTarget.{x}"))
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
        private static ServiceSnapshot Host(uint type, string group, uint start, bool delayed = false, bool dependents = false) =>
            new(type, $@"%SystemRoot%\System32\svchost.exe -k {group} -p", start, delayed, dependents);

        // Configuração lida (somente leitura) de um Windows 11 real; WbioSrvc fica fora por não ser elegível.
        public Dictionary<string, ServiceSnapshot?> Services { get; } = new()
        {
            ["DiagTrack"] = Host(0x10, "utcsvc", 4),
            ["dmwappushservice"] = Host(0x20, "netsvcs", 3, delayed: true),
            ["RetailDemo"] = new(0x20, Svchost, 3, false, false),
            ["MapsBroker"] = Host(0x10, "NetworkService", 2, delayed: true),
            ["RemoteRegistry"] = Host(0x20, "localService", 4),
            ["WerSvc"] = Host(0x10, "WerSvcGroup", 3),
            ["Spooler"] = new(0x10, @"%SystemRoot%\System32\spoolsv.exe", 2, false, false),
            ["SysMain"] = Host(0x20, "LocalSystemNetworkRestricted", 2),
            ["WSearch"] = new(0x10, @"%systemroot%\system32\SearchIndexer.exe /Embedding", 2, true, true),
            ["XboxGipSvc"] = Host(0x20, "netsvcs", 3),
            ["XblAuthManager"] = Host(0x20, "netsvcsRedirectionGuard", 3, dependents: true),
            ["XblGameSave"] = Host(0x20, "netsvcs", 3),
            ["XboxNetApiSvc"] = Host(0x20, "netsvcs", 3),
            ["lfsvc"] = Host(0x20, "netsvcsRedirectionGuard", 3),
            ["PhoneSvc"] = Host(0x20, "LocalService", 3),
        };
        public HashSet<string> Running { get; } = ["Spooler", "SysMain", "WSearch", "XblAuthManager", "lfsvc", "PhoneSvc"];
        public ManagementAuthority Authority { get; set; } = ManagementAuthority.Local;
        public OperationAccess Access { get; set; } = OperationAccess.Available;
        public bool? LocalPolicy { get; set; } = false;
        public bool? Printers { get; set; } = false;
        public bool? LocalServicePolicy(string name) => LocalPolicy;
        public bool? InUse(string name) => name == "Spooler" ? Printers : false;
        public Action? BeforeWrite { get; set; }
        public Action? BeforeControl { get; set; }
        public bool IgnoreWrites, ThrowOnWrite, ThrowOnQuery, IgnoreControls, ThrowOnControl;
        public int Writes, Controls;

        public ServiceReading Read(string name)
        {
            if (!Services.TryGetValue(name, out var snapshot)) return new(name, ServiceRunState.Running, ServiceStartMode.Manual);
            if (snapshot is null) return new(name, ServiceRunState.Unavailable, ServiceStartMode.Unknown);
            var mode = snapshot.StartType switch
            {
                2 => snapshot.Delayed ? ServiceStartMode.AutomaticDelayed : ServiceStartMode.Automatic,
                3 => ServiceStartMode.Manual, 4 => ServiceStartMode.Disabled, _ => ServiceStartMode.Unknown,
            };
            return new(name, Running.Contains(name) ? ServiceRunState.Running : ServiceRunState.Stopped, mode);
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

        public bool Control(string name, ServiceSnapshot expected, ServiceControl action)
        {
            BeforeControl?.Invoke();
            if (Services.GetValueOrDefault(name) != expected) return false;
            Controls++;
            if (ThrowOnControl) throw new Win32Exception(1053);
            if (IgnoreControls) return true;
            if (action == ServiceControl.Stop) Running.Remove(name);
            else Running.Add(name);
            return true;
        }
    }
}
