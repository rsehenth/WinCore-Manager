using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed class StartupEtapa5Tests
{
    [Fact]
    public async Task Ollama_atalho_pessoal_desativado_no_Windows_ativa_e_restaura_bytes_exatos_via_StartupApproved()
    {
        using var env = new Etapa5Fixture();
        var ollamaExe = env.CreateExe("ollama app.exe");
        env.Products.Set(ollamaExe, new("", "", ""), "Ollama Inc.");
        var shortcut = env.CreatePersonalShortcut("Ollama.lnk", ollamaExe);
        byte[] originalDisabled = [3, 0, 0, 0, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88];
        env.Registry.Put(RegistryHive.CurrentUser, RegistryView.Registry64,
            FakeStartupRegistry.ApprovalPrefix + "StartupFolder", "Ollama.lnk", originalDisabled);

        var entry = Assert.Single((await env.Inventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupSource.UserFolder, entry.Source);
        Assert.Equal(StartupStatus.Disabled, entry.Status);
        Assert.False(entry.Stored);
        Assert.True(entry.CanChange);
        Assert.False(entry.RequiresElevation);
        Assert.Null(entry.Protection);

        var enabledResult = await env.Changes.SetEnabledAsync(entry, true, default);
        Assert.Equal(StartupChangeStatus.Applied, enabledResult.Status);
        Assert.True(File.Exists(shortcut));
        Assert.Equal(StartupApproval.EnabledBytes, env.ReadApproval(RegistryHive.CurrentUser, "StartupFolder", "Ollama.lnk"));
        var active = Assert.Single((await env.Inventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupStatus.Enabled, active.Status);
        Assert.True(active.CanChange);

        var disabledResult = await env.Changes.SetEnabledAsync(active, false, default);
        Assert.Equal(StartupChangeStatus.Applied, disabledResult.Status);
        Assert.True(File.Exists(shortcut));
        Assert.Equal(originalDisabled, env.ReadApproval(RegistryHive.CurrentUser, "StartupFolder", "Ollama.lnk"));
        var restored = Assert.Single((await env.Inventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupStatus.Disabled, restored.Status);
        Assert.False(restored.Stored);
        Assert.Equal(2, env.History.Records.Count);
        Assert.All(env.History.Records, r => Assert.Equal(HistoryStatus.Success, r.Status));
    }

    [Fact]
    public async Task Atalho_pessoal_ativo_desativa_via_StartupApproved_sem_excluir_arquivo_e_restaura_estado_ausente()
    {
        using var env = new Etapa5Fixture();
        var appExe = env.CreateExe("Voicemeeter.exe");
        env.Products.Set(appExe, new("Voicemeeter", "VB-Audio", "voicemeeter.exe"), "VB-Audio");
        var shortcut = env.CreatePersonalShortcut("Voicemeeter.lnk", appExe);

        var active = Assert.Single((await env.Inventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupStatus.Enabled, active.Status);
        Assert.True(active.CanChange);

        Assert.Equal(StartupChangeStatus.Applied, (await env.Changes.SetEnabledAsync(active, false, default)).Status);
        Assert.True(File.Exists(shortcut));
        var disabledBytes = env.ReadApproval(RegistryHive.CurrentUser, "StartupFolder", "Voicemeeter.lnk");
        Assert.NotNull(disabledBytes);
        Assert.Equal(3, disabledBytes![0]);

        var disabled = Assert.Single((await env.Inventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupStatus.Disabled, disabled.Status);
        Assert.True(disabled.Stored);
        Assert.True(disabled.CanChange);

        Assert.Equal(StartupChangeStatus.Applied, (await env.Changes.SetEnabledAsync(disabled, true, default)).Status);
        Assert.True(File.Exists(shortcut));
        Assert.Null(env.ReadApproval(RegistryHive.CurrentUser, "StartupFolder", "Voicemeeter.lnk"));
        var reenabled = Assert.Single((await env.Inventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupStatus.Enabled, reenabled.Status);
        Assert.False(reenabled.Stored);
    }

    [Fact]
    public async Task WavesLocalServer_e_WavesPluginServer_na_pasta_compartilhada_alternam_via_HKLM_StartupApproved_sem_mover_atalhos()
    {
        using var env = new Etapa5Fixture();
        var localExe = env.CreateExe("WavesLocalServer.exe");
        var pluginExe = env.CreateExe("WavesPluginServer.exe");
        env.Products.Set(localExe, new("WavesLocalServer", "Waves Audio Ltd.", ""), "Waves Inc");
        env.Products.Set(pluginExe, new("WavesPluginServer", "Waves Audio Ltd.", ""), "Waves Inc");
        var localLnk = env.CreateCommonShortcut("WavesLocalServer.lnk", localExe);
        var pluginLnk = env.CreateCommonShortcut("WavesPluginServer.lnk", pluginExe);
        env.Registry.Approve(RegistryHive.LocalMachine, "StartupFolder", "WavesLocalServer.lnk", 2);
        env.Registry.Approve(RegistryHive.LocalMachine, "StartupFolder", "WavesPluginServer.lnk", 2);

        var entries = (await env.Inventory.LoadAsync(default)).Entries;
        Assert.Equal(2, entries.Count);
        Assert.All(entries, entry =>
        {
            Assert.Equal(StartupSource.CommonFolder, entry.Source);
            Assert.Equal(StartupStatus.Enabled, entry.Status);
            Assert.True(entry.CanChange);
            Assert.Null(entry.Protection);
        });

        var wavesLocal = entries.Single(e => e.Name == "WavesLocalServer");
        Assert.Equal(StartupChangeStatus.Applied, (await env.Changes.SetEnabledAsync(wavesLocal, false, default)).Status);
        Assert.True(File.Exists(localLnk));
        Assert.True(File.Exists(pluginLnk));
        Assert.Equal(3, env.ReadApproval(RegistryHive.LocalMachine, "StartupFolder", "WavesLocalServer.lnk")![0]);
        Assert.Equal(2, env.ReadApproval(RegistryHive.LocalMachine, "StartupFolder", "WavesPluginServer.lnk")![0]);

        var disabled = (await env.Inventory.LoadAsync(default)).Entries.Single(e => e.Name == "WavesLocalServer");
        Assert.Equal(StartupStatus.Disabled, disabled.Status);
        Assert.True(disabled.Stored);

        Assert.Equal(StartupChangeStatus.Applied, (await env.Changes.SetEnabledAsync(disabled, true, default)).Status);
        Assert.Equal(StartupApproval.EnabledBytes, env.ReadApproval(RegistryHive.LocalMachine, "StartupFolder", "WavesLocalServer.lnk"));
        var restored = (await env.Inventory.LoadAsync(default)).Entries.Single(e => e.Name == "WavesLocalServer");
        Assert.Equal(StartupStatus.Enabled, restored.Status);
        Assert.False(restored.Stored);
    }

    [Fact]
    public async Task Pasta_compartilhada_mantem_protecao_contra_componentes_de_seguranca_e_Windows()
    {
        using var env = new Etapa5Fixture();
        var avExe = env.CreateExe("EndpointGuard.exe");
        env.Products.Set(avExe, new("Endpoint Antivirus", "Security Corp", "guard.exe"), "Security Corp");
        env.CreateCommonShortcut("EndpointGuard.lnk", avExe);

        var entry = Assert.Single((await env.Inventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupSource.CommonFolder, entry.Source);
        Assert.False(entry.CanChange);
        Assert.Equal(LocalizationService.Source("Message.TheEntryIsAssociatedWithSecurityAuthenticationOr"), entry.Protection);
        Assert.Equal(StartupChangeStatus.Protected, (await env.Changes.SetEnabledAsync(entry, false, default)).Status);
    }

    [Fact]
    public async Task Lightshot_HKLM_Run32_desativa_e_reativa_via_StartupApproved_Run32_sem_excluir_valor_Run()
    {
        using var env = new Etapa5Fixture();
        var lightshotExe = env.CreateExe("Lightshot.exe");
        env.Products.Set(lightshotExe, new("Starter Module", "", "Starter.exe"), "Kilonova LLC");
        var original = new StartupRunValue("Lightshot", 1, Encoding.Unicode.GetBytes(lightshotExe + "\0"));
        env.MachineRun32Registry.Value = original;
        env.Registry.Approve(RegistryHive.LocalMachine, "Run32", "Lightshot", 2);

        var active = Assert.Single((await env.Machine32Inventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupSource.MachineRun32, active.Source);
        Assert.Equal(StartupStatus.Enabled, active.Status);
        Assert.True(active.CanChange);
        Assert.Null(active.Protection);

        Assert.Equal(StartupChangeStatus.Applied, (await env.Changes.SetEnabledAsync(active, false, default)).Status);
        Assert.True(original.Matches(env.MachineRun32Registry.Value)); // Never deleted!
        Assert.Equal(3, env.ReadApproval(RegistryHive.LocalMachine, "Run32", "Lightshot")![0]);

        var disabled = Assert.Single((await env.Machine32Inventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupStatus.Disabled, disabled.Status);
        Assert.True(disabled.Stored);
        Assert.True(disabled.CanChange);

        Assert.Equal(StartupChangeStatus.Applied, (await env.Changes.SetEnabledAsync(disabled, true, default)).Status);
        Assert.True(original.Matches(env.MachineRun32Registry.Value));
        Assert.Equal(StartupApproval.EnabledBytes, env.ReadApproval(RegistryHive.LocalMachine, "Run32", "Lightshot"));

        // Re-enable externally in Windows after WinCore disabled it -> does not lock out future changes.
        Assert.Equal(StartupChangeStatus.Applied, (await env.Changes.SetEnabledAsync(
            Assert.Single((await env.Machine32Inventory.LoadAsync(default)).Entries), false, default)).Status);
        env.Registry.Approve(RegistryHive.LocalMachine, "Run32", "Lightshot", 2);
        var externallyReenabled = Assert.Single((await env.Machine32Inventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupStatus.Enabled, externallyReenabled.Status);
        Assert.True(externallyReenabled.CanChange);
    }

    [Fact]
    public async Task Office_Automatic_Updates_e_Office_Feature_Updates_Logon_sao_elegiveis_com_justificativa_e_nota_de_gatilhos()
    {
        using var env = new Etapa5Fixture();
        var c2r = env.CreateExe("OfficeC2RClient.exe");
        var sdx = env.CreateExe("sdxhelper.exe");
        env.Products.Set(c2r, new("Microsoft 365 and Office", "Microsoft Corporation", "OfficeC2RClient.exe"), "Microsoft Corporation");
        env.Products.Set(sdx, new("Microsoft Office", "Microsoft Corporation", "SDXHELPER.EXE"), "Microsoft Corporation");

        var autoUpdatesXml = $"""
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Principals><Principal id="Author"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Triggers>
                <CalendarTrigger><StartBoundary>2010-12-16T03:00:00</StartBoundary></CalendarTrigger>
                <LogonTrigger><Delay>PT5M</Delay></LogonTrigger>
                <IdleTrigger />
              </Triggers>
              <Actions Context="Author"><Exec><Command>{c2r}</Command><Arguments>/frequentupdate SCHEDULEDTASK displaylevel=False</Arguments></Exec></Actions>
            </Task>
            """;
        var featureLogonXml = $"""
            <Task version="1.3" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Principals><Principal id="Author"><GroupId>S-1-5-32-545</GroupId></Principal></Principals>
              <Triggers>
                <LogonTrigger><Delay>PT15M</Delay></LogonTrigger>
                <SessionStateChangeTrigger><StateChange>SessionUnlock</StateChange></SessionStateChangeTrigger>
              </Triggers>
              <Actions Context="Author"><Exec><Command>{sdx}</Command><Arguments>/onlogon</Arguments></Exec></Actions>
            </Task>
            """;

        var autoUpdates = env.Tasks.Parse(@"\Microsoft\Office\Office Automatic Updates 2.0", "Office Automatic Updates 2.0", true, autoUpdatesXml);
        var featureLogon = env.Tasks.Parse(@"\Microsoft\Office\Office Feature Updates Logon", "Office Feature Updates Logon", true, featureLogonXml);

        Assert.NotNull(autoUpdates);
        Assert.True(autoUpdates!.CanChange);
        Assert.Equal(StartupStatus.Enabled, autoUpdates.Status);
        Assert.Null(autoUpdates.Protection);
        Assert.Equal(!Environment.IsPrivilegedProcess, autoUpdates.RequiresElevation);
        Assert.Equal(LocalizationService.Source("Startup.TaskMultipleTriggersNote"), autoUpdates.ChangeNote);

        Assert.NotNull(featureLogon);
        Assert.True(featureLogon!.CanChange);
        Assert.Equal(StartupStatus.Enabled, featureLogon.Status);
        Assert.Null(featureLogon.Protection);
        Assert.Equal(!Environment.IsPrivilegedProcess, featureLogon.RequiresElevation);
        Assert.Equal(LocalizationService.Source("Startup.TaskMultipleTriggersNote"), featureLogon.ChangeNote);

        // Verify reversible backup + restore via ApplyTaskState.
        var taskStore = new FunctionalStateStore(Path.Combine(env.Root, "office-task-state"));
        using var held = taskStore.Lock();
        var liveTask = featureLogon;
        var disabled = StartupTaskSource.ApplyTaskState(taskStore, "office-logon", liveTask, false,
            () => liveTask, value => liveTask = liveTask with { Status = value ? StartupStatus.Enabled : StartupStatus.Disabled }, default);
        Assert.Equal(StartupChangeStatus.Applied, disabled.Status);
        Assert.Equal(StartupStatus.Disabled, liveTask.Status);

        var restored = StartupTaskSource.ApplyTaskState(taskStore, "office-logon", liveTask, true,
            () => liveTask, value => liveTask = liveTask with { Status = value ? StartupStatus.Enabled : StartupStatus.Disabled }, default);
        Assert.Equal(StartupChangeStatus.Applied, restored.Status);
        Assert.Equal(StartupStatus.Enabled, liveTask.Status);
    }

    [Fact]
    public void Tarefas_nao_elegiveis_recebem_justificativa_tecnica_especifica_e_protegem_sistema()
    {
        using var env = new Etapa5Fixture();
        var signedExe = env.CreateExe("App.exe");
        var unsignedExe = env.CreateExe("Unsigned.exe");
        var winlogonExe = env.CreateExe("Winlogon.exe");
        env.Products.Set(signedExe, new("Vendor App", "Vendor Inc", "App.exe"), "Vendor Inc");
        env.Products.Set(unsignedExe, new("Unsigned App", "Vendor Inc", "Unsigned.exe"), null);
        env.Products.Set(winlogonExe, new("Winlogon Helper", "Vendor Inc", "Winlogon.exe"), "Vendor Inc");

        string Xml(string triggers, string principal, string action) => $"""
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Principals>{principal}</Principals>
              <Triggers>{triggers}</Triggers>
              <Actions>{action}</Actions>
            </Task>
            """;

        var groupPrincipal = "<Principal><GroupId>S-1-5-32-545</GroupId></Principal>";
        var execSigned = $"<Exec><Command>{signedExe}</Command></Exec>";

        var windowsNs = env.Tasks.Parse(@"\Microsoft\Windows\Defender\Scan", "Scan", true, Xml("<LogonTrigger/>", groupPrincipal, execSigned))!;
        Assert.False(windowsNs.CanChange);
        Assert.Equal(LocalizationService.Source("Startup.TaskSystemPathProtected"), windowsNs.Protection);

        var oneCoreNs = env.Tasks.Parse(@"\Microsoft\OneCore\CoreTask", "CoreTask", true, Xml("<LogonTrigger/>", groupPrincipal, execSigned))!;
        Assert.False(oneCoreNs.CanChange);
        Assert.Equal(LocalizationService.Source("Startup.TaskSystemPathProtected"), oneCoreNs.Protection);

        var bootTask = env.Tasks.Parse(@"\Vendor\BootAgent", "BootAgent", true, Xml("<BootTrigger/>", groupPrincipal, execSigned))!;
        Assert.False(bootTask.CanChange);
        Assert.Equal(LocalizationService.Source("Startup.TaskBootTriggerProtected"), bootTask.Protection);

        var inactiveLogon = env.Tasks.Parse(@"\Vendor\Paused", "Paused", true, Xml("<LogonTrigger><Enabled>false</Enabled></LogonTrigger>", groupPrincipal, execSigned))!;
        Assert.False(inactiveLogon.CanChange);
        Assert.Equal(LocalizationService.Source("Startup.TaskLogonTriggerInactive"), inactiveLogon.Protection);

        var indirect = env.Tasks.Parse(@"\Vendor\Script", "Script", true, Xml("<LogonTrigger/>", groupPrincipal, "<Exec><Command>C:\\Windows\\System32\\powershell.exe</Command></Exec>"))!;
        Assert.False(indirect.CanChange);
        Assert.Equal(LocalizationService.Source("Startup.TaskIndirectActionProtected"), indirect.Protection);

        var unsignedTask = env.Tasks.Parse(@"\Vendor\Unsigned", "Unsigned", true, Xml("<LogonTrigger/>", groupPrincipal, $"<Exec><Command>{unsignedExe}</Command></Exec>"))!;
        Assert.False(unsignedTask.CanChange);
        Assert.Equal(LocalizationService.Source("Startup.TaskSignatureRequired"), unsignedTask.Protection);

        var winlogonTask = env.Tasks.Parse(@"\Vendor\Winlogon", "Winlogon", true, Xml("<LogonTrigger/>", groupPrincipal, $"<Exec><Command>{winlogonExe}</Command></Exec>"))!;
        Assert.False(winlogonTask.CanChange);
        Assert.Equal(LocalizationService.Source("Message.TheEntryIsAssociatedWithSecurityAuthenticationOr"), winlogonTask.Protection);
    }

    [StandardUserFact]
    public async Task Elevacao_pontual_delega_apenas_entradas_elegiveis_e_rejeita_forjadas_no_worker()
    {
        using var env = new Etapa5Fixture();
        var executor = new FakeElevatedExecutor();
        var changes = env.CreateChanges(executor);

        var eligible = new StartupEntry("MachineRun32:LIGHTSHOT", "Lightshot", "Kilonova LLC",
            StartupSource.MachineRun32, StartupStatus.Enabled, "HKLM Run (32 bits) · Lightshot",
            env.CreateExe("Lightshot.exe"), null, null, Fingerprint: "fp-1")
        {
            RequiresElevation = true,
        };

        // UAC cancel does not log a failure in history.
        executor.NextResult = new(StartupChangeStatus.Cancelled, LocalizationService.Source("Message.AdministratorApprovalWasCanceled"));
        var cancelled = await changes.SetEnabledAsync(eligible, false, default);
        Assert.Equal(StartupChangeStatus.Cancelled, cancelled.Status);
        Assert.Single(executor.Calls);
        Assert.Empty(env.History.Records);

        // Protected entry never invokes UAC.
        var protectedEntry = eligible with { Protection = LocalizationService.Source("Message.TheEntryIsAssociatedWithSecurityAuthenticationOr") };
        var blocked = await changes.SetEnabledAsync(protectedEntry, false, default);
        Assert.Equal(StartupChangeStatus.Protected, blocked.Status);
        Assert.Single(executor.Calls);

        // Successful elevated change logs HistoryType.Startup.
        executor.NextResult = new(StartupChangeStatus.Applied, LocalizationService.Source("Startup.ApprovalDisabled"));
        var applied = await changes.SetEnabledAsync(eligible, false, default);
        Assert.Equal(StartupChangeStatus.Applied, applied.Status);
        Assert.Equal(2, executor.Calls.Count);
        var record = Assert.Single(env.History.Records);
        Assert.Equal(HistoryType.Startup, record.Type);
        Assert.Equal(HistoryStatus.Success, record.Status);

        // Etapa 9 (M1): an answer lost after the request reached the worker is logged as interrupted, never success.
        executor.NextResult = new(StartupChangeStatus.Unconfirmed, LocalizationService.Source("Startup.ElevatedChangeUnconfirmed"));
        var unconfirmed = await changes.SetEnabledAsync(eligible, false, default);
        Assert.Equal(StartupChangeStatus.Unconfirmed, unconfirmed.Status);
        Assert.Equal(2, env.History.Records.Count);
        Assert.Equal(HistoryStatus.Interrupted, env.History.Records[^1].Status);
        Assert.Equal(LocalizationService.Source("Startup.ElevatedChangeUnconfirmed"), env.History.Records[^1].Message);
        executor.NextResult = new(StartupChangeStatus.Applied, LocalizationService.Source("Startup.ApprovalDisabled"));

        // Worker-side zero-trust revalidation rejects forged source, stale fingerprint, and protected live entry.
        var liveInventory = new StaticInventory([eligible]);
        var innerChanges = new RecordingChanges();

        var forgedSource = await ElevatedStartupRunner.ExecuteElevatedAsync(
            new(StartupSource.UserRun, eligible.Id, eligible.Name, eligible.Location, "fp-1", StartupStatus.Enabled, false, false),
            liveInventory, innerChanges, default);
        Assert.Equal(StartupChangeStatus.Protected, forgedSource.Status);
        Assert.Empty(innerChanges.Calls);

        var staleFp = await ElevatedStartupRunner.ExecuteElevatedAsync(
            new(StartupSource.MachineRun32, eligible.Id, eligible.Name, eligible.Location, "fp-STALE", StartupStatus.Enabled, false, false),
            liveInventory, innerChanges, default);
        Assert.Equal(StartupChangeStatus.Conflict, staleFp.Status);
        Assert.Empty(innerChanges.Calls);

        var protectedLive = await ElevatedStartupRunner.ExecuteElevatedAsync(
            new(StartupSource.MachineRun32, eligible.Id, eligible.Name, eligible.Location, "fp-1", StartupStatus.Enabled, false, false),
            new StaticInventory([protectedEntry]), innerChanges, default);
        Assert.Equal(StartupChangeStatus.Protected, protectedLive.Status);
        Assert.Empty(innerChanges.Calls);

        var valid = await ElevatedStartupRunner.ExecuteElevatedAsync(
            new(StartupSource.MachineRun32, eligible.Id, eligible.Name, eligible.Location, "fp-1", StartupStatus.Enabled, false, false),
            liveInventory, innerChanges, default);
        Assert.Equal(StartupChangeStatus.Applied, valid.Status);
        Assert.Single(innerChanges.Calls);
    }

    [Fact]
    public void WindowsStartupApprovalStore_grava_e_remove_StartupFolder_em_hive_isolado()
    {
        var directory = Path.Combine(Path.GetTempPath(), "WinCoreApprovalHiveTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var status = RegLoadAppKeyW(Path.Combine(directory, "approval-etapa5.hive"), out var handle, 0xF003F, 1, 0);
            Assert.Equal(0, status);
            using (handle)
            {
                using var root = RegistryKey.FromHandle(handle);
                var store = WindowsStartupApprovalStore.ForApplicationHive(handle);
                var disabled = StartupApproval.CreateDisabledBytes(DateTimeOffset.UtcNow);

                // Absent -> Disabled (creates subkey automatically) -> Restored to absent (deleted).
                Assert.True(store.CompareExchange(RegistryHive.CurrentUser, "StartupFolder", "Ollama.lnk", null, disabled, default));
                using (var key = root.OpenSubKey(FakeStartupRegistry.ApprovalPrefix + "StartupFolder")!)
                {
                    Assert.Equal(disabled, (byte[])key.GetValue("Ollama.lnk")!);
                }

                // Mismatched expected bytes -> Conflict (false), value intact.
                Assert.False(store.CompareExchange(RegistryHive.CurrentUser, "StartupFolder", "Ollama.lnk", StartupApproval.EnabledBytes, disabled, default));

                // Disabled -> Enabled -> Restored back to exact disabled bytes.
                Assert.True(store.CompareExchange(RegistryHive.CurrentUser, "StartupFolder", "Ollama.lnk", disabled, StartupApproval.EnabledBytes, default));
                using (var key = root.OpenSubKey(FakeStartupRegistry.ApprovalPrefix + "StartupFolder")!)
                {
                    Assert.Equal(StartupApproval.EnabledBytes, (byte[])key.GetValue("Ollama.lnk")!);
                }

                Assert.True(store.CompareExchange(RegistryHive.CurrentUser, "StartupFolder", "Ollama.lnk", StartupApproval.EnabledBytes, disabled, default));
                Assert.True(store.CompareExchange(RegistryHive.CurrentUser, "StartupFolder", "Ollama.lnk", disabled, null, default));
                using (var key = root.OpenSubKey(FakeStartupRegistry.ApprovalPrefix + "StartupFolder")!)
                {
                    Assert.Null(key.GetValue("Ollama.lnk"));
                }
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Textos_novos_da_Etapa5_estao_localizados_em_PT_BR_e_EN_US()
    {
        var keys = new[]
        {
            "Startup.ApprovalDisabled",
            "Startup.ApprovalStateUnsupported",
            "Startup.CommonShortcutUnverifiable",
            "Startup.ElevationRequiredNote",
            "Startup.ElevationUnavailable",
            "Startup.TaskSystemPathProtected",
            "Startup.TaskBootTriggerProtected",
            "Startup.TaskLogonTriggerInactive",
            "Startup.TaskIndirectActionProtected",
            "Startup.TaskPrincipalUnsupported",
            "Startup.TaskSignatureRequired",
            "Startup.TaskMultipleTriggersNote",
        };
        var english = CultureInfo.GetCultureInfo("en-US");
        foreach (var key in keys)
        {
            var pt = LocalizationService.Source(key);
            var en = PresentationText.Translate(pt, english);
            Assert.False(string.IsNullOrWhiteSpace(pt), key);
            Assert.False(string.IsNullOrWhiteSpace(en), key);
            Assert.NotEqual(key, pt);
            Assert.NotEqual(pt, en);
        }

        var row = new StartupRow(new StartupEntry("task:\\Microsoft\\Office\\Office Feature Updates Logon",
            "Office Feature Updates Logon", "Microsoft Corporation", StartupSource.ScheduledTask,
            StartupStatus.Enabled, @"\Microsoft\Office\Office Feature Updates Logon", @"C:\Program Files\Office\sdxhelper.exe",
            "/onlogon", null, Fingerprint: "fp")
        {
            RequiresElevation = true,
            ChangeNote = LocalizationService.Source("Startup.TaskMultipleTriggersNote"),
        });
        var translatedDetails = PresentationText.Translate(row.Details, english);
        Assert.Contains("pauses all of its triggers", translatedDetails);
        Assert.DoesNotContain("gatilhos", translatedDetails);
    }

    private sealed class Etapa5Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "WinCoreEtapa5Tests", Guid.NewGuid().ToString("N"));
        public string Personal => Path.Combine(Root, "personal");
        public string Common => Path.Combine(Root, "common");
        public FakeStartupRegistry Registry { get; } = new();
        public MapProductReader Products { get; } = new();
        public FakeHistoryService History { get; } = new();
        public FakeApprovalStore ApprovalStore { get; }
        public FakeMachineRunRegistry MachineRun32Registry { get; }
        public StartupBackupStore Backups { get; }
        public StartupFolderSource Folders { get; }
        public StartupRunSource MachineRun32 { get; }
        public StartupTaskSource Tasks { get; }
        public IStartupInventory Inventory { get; }
        public IStartupInventory Machine32Inventory { get; }
        public StartupChanges Changes { get; }

        public Etapa5Fixture()
        {
            Directory.CreateDirectory(Personal);
            Directory.CreateDirectory(Common);
            ApprovalStore = new(Registry);
            MachineRun32Registry = new(Registry, StartupSource.MachineRun32);
            Backups = new(Path.Combine(Root, "legacy-backups"));
            var policy = new StartupPolicy(Products);
            Folders = new(Personal, Common, Registry, new SimpleShortcutReader(), Products, policy, Backups,
                ApprovalStore,
                new FunctionalStateStore(Path.Combine(Root, "user-folder-approval")),
                new FunctionalStateStore(Path.Combine(Root, "common-folder-approval")));
            MachineRun32 = new(MachineRun32Registry, Registry, Products, policy,
                new StartupRunBackups(Path.Combine(Root, "machine-run32-backups")), StartupSource.MachineRun32);
            Tasks = new(Products, policy,
                new FunctionalStateStore(Path.Combine(Root, "user-task-backups")),
                new FunctionalStateStore(Path.Combine(Root, "machine-task-backups")),
                static () => true);
            Inventory = new StartupInventory([Folders]);
            Machine32Inventory = new StartupInventory([MachineRun32]);
            Changes = CreateChanges();
        }

        public StartupChanges CreateChanges(IElevatedStartupExecutor? elevated = null) =>
            new(Folders, Backups, new WindowsStartupFileMove(), History,
                run: null, machine: new MachineStartupSources(MachineRun32, MachineRun32), tasks: Tasks, elevated: elevated);

        public string CreateExe(string fileName)
        {
            var path = Path.Combine(Root, fileName);
            File.WriteAllText(path, "synthetic executable");
            return path;
        }

        public string CreatePersonalShortcut(string fileName, string targetExe)
        {
            var path = Path.Combine(Personal, fileName);
            File.WriteAllText(path, targetExe);
            return path;
        }

        public string CreateCommonShortcut(string fileName, string targetExe)
        {
            var path = Path.Combine(Common, fileName);
            File.WriteAllText(path, targetExe);
            return path;
        }

        public byte[]? ReadApproval(RegistryHive hive, string kind, string name)
        {
            var map = Registry.Read(hive, RegistryView.Registry64, FakeStartupRegistry.ApprovalPrefix + kind);
            return map.TryGetValue(name, out var value) ? value as byte[] : null;
        }

        public void Dispose()
        {
            for (var attempt = 0; ; attempt++)
            {
                try { Directory.Delete(Root, recursive: true); return; }
                catch (IOException ex) when (attempt < 5 && (ex.HResult & 0xFFFF) is 32 or 33) { Thread.Sleep(100); }
            }
        }
    }

    private sealed class SimpleShortcutReader : IStartupShortcutReader
    {
        public StartupTarget Read(string path) => StartupPaths.Executable(File.ReadAllText(path), null, expand: false);
    }

    private sealed class MapProductReader : IStartupProductReader
    {
        private readonly Dictionary<string, (StartupProduct Product, string? Signer)> _map = new(StringComparer.OrdinalIgnoreCase);

        public void Set(string path, StartupProduct product, string? signer) => _map[path] = (product, signer);
        public StartupProduct? Read(string? path) => path is not null && _map.TryGetValue(path, out var entry) ? entry.Product : null;
        public string? VerifiedPublisher(string path) => _map.TryGetValue(path, out var entry) ? entry.Signer : null;
    }

    private sealed class FakeApprovalStore(FakeStartupRegistry registry) : IStartupApprovalStore
    {
        public bool CanModify(RegistryHive hive, string kind, out bool requiresElevation)
        {
            requiresElevation = false;
            return true;
        }

        public bool CompareExchange(RegistryHive hive, string kind, string name, byte[]? expected, byte[]? replacement, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var key = FakeStartupRegistry.ApprovalPrefix + kind;
            var currentMap = registry.Read(hive, RegistryView.Registry64, key);
            var current = currentMap.TryGetValue(name, out var val) ? val as byte[] : null;
            if (expected is null ? current is not null : current is null || !current.AsSpan().SequenceEqual(expected))
                return false;
            if (replacement is null)
            {
                if (currentMap is Dictionary<string, object> mutable) mutable.Remove(name);
            }
            else
            {
                registry.Put(hive, RegistryView.Registry64, key, name, replacement.ToArray());
            }
            return true;
        }
    }

    private sealed class FakeMachineRunRegistry(FakeStartupRegistry approvals, StartupSource scope) : IStartupRunRegistry
    {
        public StartupRunValue? Value { get; set; }
        public bool SupportsApprovalChanges => true;
        public bool CanElevate => true;
        public IReadOnlyList<StartupRunValue> Read() => Value is { } value ? [value] : [];
        public string? WriteRestriction() => null;

        public bool CompareApproval(StartupRunValue expected, RegistryHive targetHive, byte[]? before, byte[]? after, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!expected.Matches(Value)) return false;
            var kind = scope == StartupSource.MachineRun32 ? "Run32" : "Run";
            return new FakeApprovalStore(approvals).CompareExchange(targetHive, kind, expected.Name, before, after, token);
        }

        public bool CompareExchange(string name, StartupRunValue? expected, StartupRunValue? replacement, string approval, CancellationToken token) =>
            throw new InvalidOperationException("Native StartupApproved should be used instead of deleting the Run value.");
    }

    private sealed class FakeElevatedExecutor : IElevatedStartupExecutor
    {
        public List<(StartupEntry Entry, bool Enabled)> Calls { get; } = [];
        public StartupChangeResult NextResult { get; set; } = new(StartupChangeStatus.Applied, "ok");

        public Task<StartupChangeResult> SetEnabledAsync(StartupEntry expected, bool enabled, CancellationToken token)
        {
            Calls.Add((expected, enabled));
            return Task.FromResult(NextResult);
        }
    }

    private sealed class StaticInventory(IReadOnlyList<StartupEntry> entries) : IStartupInventory
    {
        public Task<StartupInventoryResult> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new StartupInventoryResult(entries, []));
    }

    private sealed class RecordingChanges : IStartupChanges
    {
        public List<(StartupEntry Entry, bool Enabled)> Calls { get; } = [];

        public Task<StartupChangeResult> SetEnabledAsync(StartupEntry expected, bool enabled, CancellationToken token)
        {
            Calls.Add((expected, enabled));
            return Task.FromResult(new StartupChangeResult(StartupChangeStatus.Applied, "ok"));
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegLoadAppKeyW(string file, out SafeRegistryHandle result, uint samDesired, uint options, uint reserved);
}
