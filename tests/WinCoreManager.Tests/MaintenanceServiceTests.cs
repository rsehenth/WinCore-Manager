using System.Buffers.Binary;
using System.Text;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public class MaintenanceServiceTests : IDisposable
{
    private readonly List<string> _tempDirs = [];

    public void Dispose()
    {
        foreach (var dir in _tempDirs)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    private string NewTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), $"wincore-maint-svc-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        _tempDirs.Add(path);
        return ResidueFileGuard.ResolveLocalDirectory(path)!; // TEMP may be a short 8.3 path; sources are reported by their real one.
    }

    /// <summary>One image whose metadata matches the Windows that runs the tests.</summary>
    internal static string MatchingWimXml()
    {
        var target = WindowsInstallationTarget.ReadCurrent();
        var arch = target.Architecture switch { "x64" => "9", "ARM64" => "12", _ => "0" };
        return WimXml(arch, target.EditionId, target.Build, target.Major);
    }

    internal static string WimXml(string arch, string edition, int build, int major = 10) =>
        $"<WIM><IMAGE INDEX=\"1\"><WINDOWS><ARCH>{arch}</ARCH><EDITIONID>{edition}</EDITIONID><VERSION><MAJOR>{major}</MAJOR><MINOR>0</MINOR><BUILD>{build}</BUILD><SPBUILD>1</SPBUILD></VERSION></WINDOWS></IMAGE></WIM>";

    internal static string WriteSyntheticWim(string path, string? xmlContent)
    {
        var header = new byte[208];
        "MSWIM\0\0\0"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8, 4), 208);
        byte[] xmlBytes = xmlContent is null ? [] : Encoding.Unicode.GetBytes("\uFEFF" + xmlContent);
        if (xmlBytes.Length > 0)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(72, 8), (ulong)xmlBytes.Length);
            BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(80, 8), 208L);
            BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(88, 8), xmlBytes.Length);
        }
        using var fs = File.Create(path);
        fs.Write(header);
        if (xmlBytes.Length > 0) fs.Write(xmlBytes);
        return path;
    }
    private static MaintenanceService CreateService(out HistoryService history, TestSettings? settings = null)
    {
        settings ??= new TestSettings();
        history = new HistoryService(settings);
        return new MaintenanceService(history);
    }

    [Fact]
    public async Task Segunda_execução_concorrente_é_bloqueada()
    {
        var service = CreateService(out _);
        var tool = MaintenanceService.Tools.First(t => t.Key == "dism_checkhealth");

        var firstEntered = new TaskCompletionSource();
        var calls = 0;

        service.ExecutorOverride = (_, _, _) =>
        {
            Interlocked.Increment(ref calls);
            firstEntered.TrySetResult();
            return Task.Delay(300).ContinueWith(_ => new ProcessRunResult { ExitCode = 0 });
        };

        var first = service.RunAsync(tool, null, null, CancellationToken.None);
        await firstEntered.Task;

        var second = await service.RunAsync(tool, null, null, CancellationToken.None);

        Assert.Equal(MaintenanceStatus.Failed, second.Status);
        Assert.Contains("em execução", second.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, calls); // a segunda chamada não chegou a executar

        var firstResult = await first;
        Assert.Equal(MaintenanceStatus.Success, firstResult.Status);
    }

    [Fact]
    public async Task Reparo_completo_executa_dism_antes_de_sfc_e_registra_historico()
    {
        var service = CreateService(out var history);
        var order = new List<string>();

        service.ExecutorOverride = (exe, _, _) =>
        {
            lock (order)
            {
                order.Add(Path.GetFileName(exe));
            }

            return Task.FromResult(new ProcessRunResult { ExitCode = 0 });
        };

        var outcomes = await service.RunFullRepairAsync(null, CancellationToken.None);

        Assert.Equal(2, outcomes.Count);
        Assert.All(outcomes, o => Assert.Equal(MaintenanceStatus.Success, o.Status));

        lock (order)
        {
            Assert.Equal("Dism.exe", order[0]);
            Assert.Equal("sfc.exe", order[1]);
        }

        var records = await history.QueryAsync(new HistoryFilter { Type = HistoryType.Maintenance });
        Assert.Equal(2, records.Count);
        Assert.Contains(records, r => r.Target == "DISM RestoreHealth");
        Assert.Contains(records, r => r.Target == "SFC Scannow");
    }

    [Fact]
    public async Task Chkdsk_com_unidade_invalida_não_executa_e_registra_falha()
    {
        var service = CreateService(out var history);
        var executed = false;

        service.ExecutorOverride = (_, _, _) =>
        {
            executed = true;
            return Task.FromResult(new ProcessRunResult { ExitCode = 0 });
        };

        var tool = MaintenanceService.Tools.First(t => t.Key == "chkdsk_scan");
        var outcome = await service.RunAsync(tool, "ZZ", null, CancellationToken.None);

        Assert.Equal(MaintenanceStatus.Failed, outcome.Status);
        Assert.Contains("Unidade inválida", outcome.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(executed);
        var record = Assert.Single(await history.RecentAsync(1));
        Assert.Equal(HistoryStatus.Failure, record.Status);
    }

    [Fact]
    public async Task Definição_fora_do_catálogo_não_chega_ao_executor()
    {
        var service = CreateService(out _);
        var definition = new MaintenanceToolDef("sfc_verifyonly", "Teste", "teste.exe", "teste", false, "", "", "");
        service.ExecutorOverride = (_, _, _) => Task.FromResult(new ProcessRunResult { ExitCode = 0 });

        var outcome = await service.RunAsync(definition, null, null, CancellationToken.None);

        Assert.Equal(MaintenanceStatus.Failed, outcome.Status);
    }

    [Fact]
    public async Task Reparo_completo_mantém_bloqueio_entre_etapas()
    {
        var service = CreateService(out _);
        var tool = MaintenanceService.Tools.First(t => t.Key == "sfc_verifyonly");
        Task<MaintenanceOutcome>? competing = null;
        var calls = 0;
        service.ExecutorOverride = (_, _, _) =>
        {
            calls++;
            return Task.FromResult(new ProcessRunResult { ExitCode = 0 });
        };
        service.StatusChanged += (status, name) =>
        {
            if (status == MaintenanceStatus.Success && name == "DISM RestoreHealth")
            {
                competing = service.RunAsync(tool, null, null, CancellationToken.None);
            }
        };

        await service.RunFullRepairAsync(null, CancellationToken.None);

        Assert.NotNull(competing);
        Assert.Equal(MaintenanceStatus.Failed, (await competing).Status);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Cancelamento_entre_etapas_preserva_resultado_dism_e_não_inicia_sfc()
    {
        var service = CreateService(out var history);
        using var cancellation = new CancellationTokenSource();
        var calls = 0;
        service.ExecutorOverride = (_, _, _) =>
        {
            calls++;
            return Task.FromResult(new ProcessRunResult { ExitCode = 0 });
        };
        service.StatusChanged += (status, name) =>
        {
            if (status == MaintenanceStatus.Success && name == "DISM RestoreHealth")
            {
                cancellation.Cancel();
            }
        };

        var outcomes = await service.RunFullRepairAsync(null, cancellation.Token);

        Assert.Equal(2, outcomes.Count);
        Assert.Equal(MaintenanceStatus.Success, outcomes[0].Status);
        Assert.Equal(MaintenanceStatus.Cancelled, outcomes[1].Status);
        Assert.Equal(1, calls);
        Assert.Contains(await history.RecentAsync(5), record => record.Status == HistoryStatus.Cancelled);
    }

    [Fact]
    public async Task Chkdsk_com_unidade_valida_monta_argumento_correto()
    {
        var service = CreateService(out _);
        var fixedDrives = MaintenanceService.GetFixedDriveLetters();
        var drive = fixedDrives[0];

        string? receivedArgs = null;
        service.ExecutorOverride = (_, args, _) =>
        {
            receivedArgs = args;
            return Task.FromResult(new ProcessRunResult { ExitCode = 0 });
        };

        var tool = MaintenanceService.Tools.First(t => t.Key == "chkdsk_scan");
        var outcome = await service.RunAsync(tool, drive, null, CancellationToken.None);

        Assert.Equal(MaintenanceStatus.Success, outcome.Status);
        Assert.Equal($"{drive.ToUpperInvariant()}: /scan", receivedArgs);
    }

    [Fact]
    public async Task Cancelamento_é_mapeado_como_status_cancelado()
    {
        var service = CreateService(out _);
        var tool = MaintenanceService.Tools.First(t => t.Key == "dism_scanhealth");

        service.ExecutorOverride = (_, _, _) => Task.FromResult(
            new ProcessRunResult { ExitCode = -1, Cancelled = true });

        var outcome = await service.RunAsync(tool, null, null, CancellationToken.None);

        Assert.Equal(MaintenanceStatus.Cancelled, outcome.Status);
    }

    [Fact]
    public async Task Recusa_do_UAC_registra_cancelamento_e_impede_segunda_etapa()
    {
        var service = CreateService(out var history);
        var calls = 0;
        service.ExecutorOverride = (_, _, _) =>
        {
            calls++;
            return Task.FromResult(new ProcessRunResult
            {
                StartFailed = true,
                Cancelled = true,
                StartError = "Elevação cancelada pelo usuário.",
            });
        };

        var outcome = Assert.Single(await service.RunFullRepairAsync(null, CancellationToken.None));
        Assert.Equal(MaintenanceStatus.Cancelled, outcome.Status);
        Assert.Equal(1, calls);
        Assert.False(service.IsBusy);
        var record = Assert.Single(await history.RecentAsync(5));
        Assert.Equal(HistoryStatus.Cancelled, record.Status);
        Assert.Null(record.ExitCode);
    }

    [Fact]
    public async Task Código_de_saída_diferente_de_zero_é_falha_com_detalhe()
    {
        var service = CreateService(out _);
        var tool = MaintenanceService.Tools.First(t => t.Key == "sfc_verifyonly");

        service.ExecutorOverride = (_, _, _) => Task.FromResult(
            new ProcessRunResult { ExitCode = 3 });

        var outcome = await service.RunAsync(tool, null, null, CancellationToken.None);

        Assert.Equal(MaintenanceStatus.Failed, outcome.Status);
        Assert.Equal(3, outcome.ExitCode);
        Assert.Contains("3", outcome.Message);
    }

    [Fact]
    public async Task Falha_do_dism_impede_etapa_sfc()
    {
        var service = CreateService(out var history);
        var calls = 0;
        service.ExecutorOverride = (_, _, _) =>
        {
            calls++;
            return Task.FromResult(new ProcessRunResult { ExitCode = 87 });
        };

        var outcome = Assert.Single(await service.RunFullRepairAsync(null, CancellationToken.None));
        Assert.Equal(MaintenanceStatus.Failed, outcome.Status);
        Assert.Equal(1, calls);
        Assert.Equal(87, Assert.Single(await history.RecentAsync(5)).ExitCode);
    }

    [Fact]
    public async Task Chkdsk_codigo_um_registra_erros_corrigidos_como_sucesso()
    {
        var service = CreateService(out var history);
        var drive = MaintenanceService.GetFixedDriveLetters()[0];
        var tool = MaintenanceService.Tools.First(t => t.Key == "chkdsk_scan");
        service.ExecutorOverride = (_, _, _) => Task.FromResult(new ProcessRunResult { ExitCode = 1 });

        var outcome = await service.RunAsync(tool, drive, null, CancellationToken.None);
        Assert.Equal(MaintenanceStatus.Success, outcome.Status);
        Assert.Contains("corrigiu erros", outcome.Message);
        Assert.Equal(1, Assert.Single(await history.RecentAsync(5)).ExitCode);
    }

    [Fact]
    public void Validador_de_fonte_local_diferencia_confirmada_nao_comprovada_e_incompativel()
    {
        var root = NewTempDir();
        var target = new WindowsInstallationTarget("x64", 10, 0, 26100, 2605, "Professional", "Windows 11 Pro");

        var multiXml = """
            <WIM>
              <IMAGE INDEX="1">
                <DISPLAYNAME>Windows 11 Home</DISPLAYNAME>
                <WINDOWS><ARCH>9</ARCH><EDITIONID>Core</EDITIONID><VERSION><MAJOR>10</MAJOR><MINOR>0</MINOR><BUILD>26100</BUILD><SPBUILD>1742</SPBUILD></VERSION><LANGUAGES><DEFAULT>pt-BR</DEFAULT></LANGUAGES></WINDOWS>
              </IMAGE>
              <IMAGE INDEX="2">
                <DISPLAYNAME>Windows 11 Pro</DISPLAYNAME>
                <WINDOWS><ARCH>9</ARCH><EDITIONID>Professional</EDITIONID><VERSION><MAJOR>10</MAJOR><MINOR>0</MINOR><BUILD>26100</BUILD><SPBUILD>1742</SPBUILD></VERSION><LANGUAGES><DEFAULT>pt-BR</DEFAULT></LANGUAGES></WINDOWS>
              </IMAGE>
            </WIM>
            """;
        var isoRoot = Path.Combine(root, "iso");
        var sourcesDir = Path.Combine(isoRoot, "sources");
        Directory.CreateDirectory(sourcesDir);
        var wimPath = WriteSyntheticWim(Path.Combine(sourcesDir, "install.wim"), multiXml);

        // Selecting ISO root resolves sources\install.wim and auto-picks matching edition index 2.
        var confirmed = DismLocalSourceValidator.Inspect(isoRoot, null, target, "pt-BR");
        Assert.True(confirmed.IsValid);
        Assert.Equal(DismLocalSourceKind.Wim, confirmed.Kind);
        Assert.Equal(DismSourceCompatibility.Confirmed, confirmed.Compatibility);
        Assert.Equal(2, confirmed.SelectedIndex);
        Assert.True(confirmed.NewerOsUpdatesCaveat);
        Assert.False(confirmed.LanguageDiffersCaveat);

        // Selecting mismatched edition index 1 is explicitly rejected.
        var editionMismatch = DismLocalSourceValidator.Inspect(wimPath, 1, target, "pt-BR");
        Assert.False(editionMismatch.IsValid);
        Assert.Equal(DismSourceCompatibility.Incompatible, editionMismatch.Compatibility);
        Assert.Equal("EditionMismatch", editionMismatch.StatusCode);

        // Wrong build / wrong arch are rejected.
        var wrongBuild = WriteSyntheticWim(Path.Combine(root, "old.esd"),
            "<WIM><IMAGE INDEX=\"1\"><WINDOWS><ARCH>9</ARCH><EDITIONID>Professional</EDITIONID><VERSION><MAJOR>10</MAJOR><MINOR>0</MINOR><BUILD>19045</BUILD><SPBUILD>1000</SPBUILD></VERSION></WINDOWS></IMAGE></WIM>");
        var buildMismatch = DismLocalSourceValidator.Inspect(wrongBuild, null, target, "pt-BR");
        Assert.False(buildMismatch.IsValid);
        Assert.Equal("BuildMismatch", buildMismatch.StatusCode);

        var wrongArch = WriteSyntheticWim(Path.Combine(root, "x86.wim"),
            "<WIM><IMAGE INDEX=\"1\"><WINDOWS><ARCH>0</ARCH><EDITIONID>Professional</EDITIONID><VERSION><MAJOR>10</MAJOR><MINOR>0</MINOR><BUILD>26100</BUILD><SPBUILD>2605</SPBUILD></VERSION></WINDOWS></IMAGE></WIM>");
        Assert.Equal("ArchMismatch", DismLocalSourceValidator.Inspect(wrongArch, null, target, "pt-BR").StatusCode);

        // Without a readable image list nobody can choose an index: the source is unproven and cannot run.
        foreach (var xml in new[] { null, "<WIM><IMAGE", "<WIM/>" })
        {
            var noXml = DismLocalSourceValidator.Inspect(WriteSyntheticWim(Path.Combine(root, "noxml.wim"), xml), 1, target, "pt-BR");
            Assert.False(noXml.IsValid);
            Assert.Null(noXml.ToSelection(false));
            Assert.Equal(DismSourceCompatibility.Unproven, noXml.Compatibility);
            Assert.Equal("MetadataUnavailable", noXml.StatusCode);
        }
        var encrypted = WriteSyntheticWim(Path.Combine(root, "encrypted.esd"),
            WimXml("9", "Professional", 26100).Replace("<WIM>", "<WIM><ESD><ENCRYPTED/></ESD>"));
        Assert.Equal("EncryptedImage", DismLocalSourceValidator.Inspect(encrypted, null, target, "pt-BR").StatusCode);

        // Official media of enablement-package versions reports the shared base build: usable, but never confirmed.
        foreach (var (image, installed, status) in new[] { (19041, 19045, "SharedBaseBuild"), (22621, 22631, "SharedBaseBuild"),
            (26100, 26300, "SharedBaseBuild"), (22621, 26100, "BuildMismatch"), (22000, 22621, "BuildMismatch") })
        {
            var media = WriteSyntheticWim(Path.Combine(root, "family.wim"), WimXml("9", "Professional", image));
            var family = DismLocalSourceValidator.Inspect(media, null, target with { Build = installed }, "pt-BR");
            Assert.Equal(status, family.StatusCode);
            Assert.NotEqual(DismSourceCompatibility.Confirmed, family.Compatibility);
        }

        // External WinSxS directory is valid with Unproven compatibility; running system's own WinSxS is rejected.
        var fakeWinDir = Path.Combine(root, "RunningWin");
        var runningWinSxS = Path.Combine(fakeWinDir, "WinSxS");
        Directory.CreateDirectory(Path.Combine(runningWinSxS, "Manifests"));
        var sysRejected = DismLocalSourceValidator.Inspect(runningWinSxS, null, target, "pt-BR", fakeWinDir);
        Assert.False(sysRejected.IsValid);
        Assert.Equal("SystemWinSxSNotAllowed", sysRejected.StatusCode);

        var extWinSxS = Path.Combine(root, "MountedMedia", "Windows", "WinSxS");
        Directory.CreateDirectory(Path.Combine(extWinSxS, "Manifests"));
        var extResult = DismLocalSourceValidator.Inspect(Path.Combine(root, "MountedMedia"), null, target, "pt-BR", fakeWinDir);
        Assert.True(extResult.IsValid);
        Assert.Equal(DismLocalSourceKind.WinSxS, extResult.Kind);
        Assert.Equal(DismSourceCompatibility.Unproven, extResult.Compatibility);

        // UNC paths, shell metacharacters, invalid headers and unsupported extensions are rejected.
        Assert.False(DismLocalSourceValidator.Inspect(@"\\server\share\install.wim", null, target).IsValid);
        Assert.False(DismLocalSourceValidator.Inspect(wimPath + " & calc.exe", null, target).IsValid);
        var badHeader = Path.Combine(root, "fake.wim");
        File.WriteAllBytes(badHeader, new byte[256]);
        Assert.Equal("InvalidWimHeader", DismLocalSourceValidator.Inspect(badHeader, null, target).StatusCode);

        // Argument builder and elevated parser round-trip safely, including spaces in paths.
        var spacedDir = Path.Combine(root, "Win 11 Media");
        Directory.CreateDirectory(spacedDir);
        var spacedWim = WriteSyntheticWim(Path.Combine(spacedDir, "install.wim"), multiXml);
        var sel = new DismLocalSourceSelection(DismLocalSourceKind.Wim, spacedWim, 2, LimitAccess: true);
        Assert.True(DismLocalSourceValidator.TryBuildRestoreHealthArguments(sel, out var builtArgs, fakeWinDir));
        Assert.Equal($"/Online /Cleanup-Image /RestoreHealth \"/Source:WIM:{spacedWim}:2\" /LimitAccess", builtArgs);
        Assert.True(DismLocalSourceValidator.TryParseAndValidateArguments(builtArgs, out var parsed, fakeWinDir));
        Assert.Equal(sel, parsed);
        Assert.False(DismLocalSourceValidator.TryParseAndValidateArguments(builtArgs + " /ResetBase", out _, fakeWinDir));
    }

    [Fact]
    public async Task Novas_ferramentas_executam_somente_comandos_permitidos_e_registram_historico()
    {
        var root = NewTempDir();
        var wimPath = WriteSyntheticWim(Path.Combine(root, "install.wim"), MatchingWimXml());
        var service = CreateService(out var history);
        var calls = new List<(string Exe, string Args)>();

        service.ExecutorOverride = (exe, args, _) =>
        {
            calls.Add((Path.GetFileName(exe), args));
            // The reviewed image cannot be replaced or changed while DISM uses it.
            if (args.Contains("/Source:")) Assert.Throws<IOException>(() => File.Delete(wimPath));
            return Task.FromResult(new ProcessRunResult { ExitCode = 0 });
        };

        var analyze = MaintenanceService.Tools.Single(t => t.Key == MaintenanceService.DismAnalyzeComponentStoreKey);
        var cleanup = MaintenanceService.Tools.Single(t => t.Key == MaintenanceService.DismStartComponentCleanupKey);
        var local = MaintenanceService.Tools.Single(t => t.Key == MaintenanceService.DismRestoreHealthLocalKey);
        var winsock = MaintenanceService.Tools.Single(t => t.Key == MaintenanceService.WinsockResetKey);

        Assert.Equal(MaintenanceStatus.Success, (await service.RunAsync(analyze, null, null, CancellationToken.None)).Status);
        Assert.Equal(MaintenanceStatus.Success, (await service.RunAsync(cleanup, null, null, CancellationToken.None)).Status);
        Assert.Equal(MaintenanceStatus.Success, (await service.RunAsync(winsock, null, null, CancellationToken.None)).Status);

        // Local DISM rejects missing/invalid source before touching executor.
        var rejected = await service.RunAsync(local, null, null, CancellationToken.None, null, localSource: null);
        Assert.Equal(MaintenanceStatus.Failed, rejected.Status);

        // Local DISM with validated source runs exact /Source argument.
        var selection = new DismLocalSourceSelection(DismLocalSourceKind.Wim, wimPath, 1, LimitAccess: false);
        var localOutcome = await service.RunAsync(local, null, null, CancellationToken.None, null, localSource: selection);
        Assert.Equal(MaintenanceStatus.Success, localOutcome.Status);

        Assert.Collection(calls,
            c => { Assert.Equal("Dism.exe", c.Exe); Assert.Equal("/Online /Cleanup-Image /AnalyzeComponentStore", c.Args); },
            c => { Assert.Equal("Dism.exe", c.Exe); Assert.Equal("/Online /Cleanup-Image /StartComponentCleanup", c.Args); Assert.DoesNotContain("/ResetBase", c.Args, StringComparison.OrdinalIgnoreCase); },
            c => { Assert.Equal("netsh.exe", c.Exe); Assert.Equal("winsock reset", c.Args); },
            c => { Assert.Equal("Dism.exe", c.Exe); Assert.Equal($"/Online /Cleanup-Image /RestoreHealth /Source:WIM:{wimPath}:1", c.Args); });

        // An image replaced after the review by one for another architecture never reaches the executor.
        WriteSyntheticWim(wimPath, WimXml("5", "Professional", 26100));
        Assert.Equal(MaintenanceStatus.Failed, (await service.RunAsync(local, null, null, CancellationToken.None, null, localSource: selection)).Status);
        Assert.Equal(4, calls.Count);

        Assert.Equal(6, (await history.QueryAsync(new HistoryFilter { Type = HistoryType.Maintenance })).Count);
    }

    [Fact]
    public Task Confirmacoes_exibem_alvo_fonte_e_avisos_e_respeitam_cancelamento() => WpfTestThread.Run(async () =>
    {
        var root = NewTempDir();
        var wimPath = WriteSyntheticWim(Path.Combine(root, "install.wim"),
            "<WIM><IMAGE INDEX=\"1\"><DISPLAYNAME>Windows 11 Pro</DISPLAYNAME><WINDOWS><ARCH>9</ARCH><EDITIONID>Professional</EDITIONID><VERSION><MAJOR>10</MAJOR><MINOR>0</MINOR><BUILD>26100</BUILD><SPBUILD>1000</SPBUILD></VERSION></WINDOWS></IMAGE></WIM>");
        var executed = 0;
        var service = CreateService(out _);
        service.ExecutorOverride = (_, _, _) => { executed++; return Task.FromResult(new ProcessRunResult { ExitCode = 0 }); };

        var vm = new MaintenanceViewModel(service)
        {
            TargetOverride = new WindowsInstallationTarget("x64", 10, 0, 26100, 2605, "Professional", "Windows 11 Pro"),
            DriveHealthLookup = drive => drive == "C" ? DiskHealthState.Critical : DiskHealthState.Unknown,
        };

        MaintenanceConfirmationRequest? captured = null;
        vm.ConfirmHandler = req => { captured = req; return Task.FromResult(false); };

        // 1. Local DISM shows target, source, and newer-updates warning; declining runs nothing.
        vm.InspectLocalSource(wimPath);
        Assert.True(vm.RunDismLocalCommand.CanExecute(null));
        await vm.RunDismLocalCommand.ExecuteAsync(null);
        Assert.NotNull(captured);
        Assert.Contains("Windows 11 Pro", captured!.TargetLabel);
        Assert.Contains(wimPath, captured.SourceLabel);
        Assert.NotNull(captured.WarningNotice);
        Assert.Contains("/Source:WIM:", captured.CommandText);
        Assert.Equal(0, executed);

        // Editing the path drops the result of the previous file.
        vm.LocalSourcePath = wimPath + "x";
        Assert.Null(vm.LocalSourceInspection);
        Assert.False(vm.RunDismLocalCommand.CanExecute(null));

        // An image replaced after it was chosen is read again before anything is confirmed.
        vm.InspectLocalSource(wimPath);
        WriteSyntheticWim(wimPath, WimXml("9", "Core", 26100));
        captured = null;
        await vm.RunDismLocalCommand.ExecuteAsync(null);
        Assert.Null(captured);
        Assert.Equal("EditionMismatch", vm.LocalSourceInspection?.StatusCode);
        Assert.Equal(0, executed);

        // 2. CHKDSK surfaces disk-at-risk warning for drive C without blocking.
        captured = null;
        await vm.RunToolCommand.ExecuteAsync(MaintenanceService.Tools.Single(t => t.Key == "chkdsk_scan"));
        Assert.NotNull(captured);
        Assert.NotNull(captured!.TargetLabel);
        Assert.NotNull(captured.WarningNotice);
        Assert.Equal(0, executed);

        // 3. Component cleanup and Winsock reset surface explicit warnings and never run when declined.
        foreach (var key in new[] { MaintenanceService.DismStartComponentCleanupKey, MaintenanceService.WinsockResetKey })
        {
            captured = null;
            await vm.RunToolCommand.ExecuteAsync(MaintenanceService.Tools.Single(t => t.Key == key));
            Assert.NotNull(captured);
            Assert.NotNull(captured!.WarningNotice);
            Assert.Equal(0, executed);
        }
    });
}
