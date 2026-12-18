using System.Diagnostics;
using System.IO;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using Xunit;

namespace WinCoreManager.Tests;

public partial class WinGetOperationTests : IDisposable
{
    private readonly List<string> _receiptTempDirs = [];

    public void Dispose()
    {
        foreach (var dir in _receiptTempDirs)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
    [Fact]
    public Task Recibo_de_manutencao_com_processo_morto_e_liberado_automaticamente() => WpfTestThread.Run(async () =>
    {
        var settings = new TestSettings();
        var store = new WinGetInterruptionStore(NewDirectory());
        var history = new FakeHistoryService();
        var service = new WinGetOperationFixture(1);
        using (var receipt = store.BeginExternal(PackageChangeKind.Maintenance, "sfc_scannow"))
        {
            // PID inexistente: o processo registrado não está mais ativo (verificação por PID + creation time).
            receipt.RememberRoot(new WinGetProcessIdentity(4_000_003, 1));
        }

        Assert.True(store.HasReceipt);
        var vm = new UpdatesViewModel(service, history, settings, store);
        Assert.True(vm.HasInterruptedUpdate);
        Assert.True(vm.BlocksPackageChanges);

        await vm.RecheckInterruptionAsync();

        // Reconciliação automática: manutenção não exige inventário nem revisão de risco.
        Assert.False(store.HasReceipt);
        Assert.False(vm.HasInterruptedUpdate);
        Assert.False(vm.BlocksPackageChanges);
        var record = Assert.Single(history.Records);
        Assert.Equal(HistoryStatus.Interrupted, record.Status);
    });

    [Fact]
    public Task Ignorar_aviso_com_processo_vivo_oculta_o_banner_e_mantem_as_salvaguardas() => WpfTestThread.Run(async () =>
    {
        var settings = new TestSettings();
        var store = new WinGetInterruptionStore(NewDirectory());
        var history = new FakeHistoryService();
        var service = new WinGetOperationFixture(1);
        using var current = Process.GetCurrentProcess();
        using (var receipt = store.BeginExternal(PackageChangeKind.Maintenance, "sfc_scannow"))
        {
            // O processo registrado é este próprio processo de teste: comprovadamente vivo.
            receipt.RememberRoot(new WinGetProcessIdentity((uint)current.Id,
                current.StartTime.ToUniversalTime().ToFileTimeUtc()));
        }

        var vm = new UpdatesViewModel(service, history, settings, store);
        Assert.True(vm.HasInterruptedUpdate);
        Assert.True(vm.ShowInterruptionPanel);

        await vm.RecheckInterruptionAsync(dismissWarning: true, userRequested: true);

        // O aviso visual é ocultado; o bloqueio real permanece enquanto a operação do Windows
        // estiver em execução e cai sozinho quando o processo encerrar.
        Assert.True(store.HasReceipt);
        Assert.True(vm.HasInterruptedUpdate);
        Assert.True(vm.BlocksPackageChanges);
        Assert.False(vm.ShowInterruptionPanel);
        Assert.Null(vm.PendingPackageChangeHint);
    });

    [Fact]
    public Task Recibo_de_winget_nao_e_liberado_automaticamente() => WpfTestThread.Run(async () =>
    {
        var settings = new TestSettings();
        var store = new WinGetInterruptionStore(NewDirectory());
        var history = new FakeHistoryService();
        var service = new WinGetOperationFixture(1);
        using (var receipt = store.Begin(new WinGetPackage { Id = "Fixture.1", Name = "Fixture 1" }))
        {
            receipt.RememberRoot(new WinGetProcessIdentity(4_000_004, 1));
        }

        var vm = new UpdatesViewModel(service, history, settings, store);
        await vm.RecheckInterruptionAsync();

        // Atualizações WinGet continuam exigindo revisão (inventário/boot): nenhuma liberação automática.
        Assert.True(store.HasReceipt);
        Assert.True(vm.HasInterruptedUpdate);
        Assert.Empty(history.Records);
    });

    private string NewDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), $"wincore-receipt-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        _receiptTempDirs.Add(root);
        return root;
    }
}
