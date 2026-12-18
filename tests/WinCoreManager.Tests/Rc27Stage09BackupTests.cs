using System.IO;
using System.Text;
using System.Text.Json;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

/// <summary>
/// Etapa 09 — gerenciamento de backups/quarentena: capacidade, estados reais e descarte explícito.
/// </summary>
public sealed partial class Rc27Stage09BackupTests : IDisposable
{
    private readonly ResidueTestEnvironment _env = new("rc27-stage09-backup");
    private readonly FakeResidueRegistryReader _reader = new();
    private readonly FakeResidueRegistryWriter _writer = new();

    [Fact]
    public void LegacyQuarantineInventoryDiscardsOnlyCompletedEntries()
    {
        var legacyRoot = Path.Combine(_env.Root, "Legacy");
        var quarantine = new ResidueQuarantineService(legacyRoot, _reader, _writer, _env.Rules);
        var source = Directory.CreateDirectory(Path.Combine(_env.Root, "SourceApp")).FullName;
        var file = Path.Combine(source, "canary.bin");
        File.WriteAllText(file, "canary");

        var complete = quarantine.MoveToQuarantine(file, ResidueCategory.File, "Legacy App", default);
        var inventory = CreateInventory(legacyRoot);
        var report = inventory.Enumerate();
        var available = Assert.Single(report.Entries);
        Assert.Equal("legacy:" + complete.Id.ToString("N"), available.Id);
        Assert.Equal(ResidueBackupState.Available, available.State);
        Assert.True(available.CanRecover);
        Assert.True(available.CanDiscard);
        Assert.True(available.SizeBytes > 0);
        Assert.Contains(report.Volumes, volume => volume.Ready && volume.StoreBytes >= available.SizeBytes);

        var discarded = inventory.Discard([available.Id]);
        Assert.Equal(1, discarded.Discarded);
        Assert.Equal(0, discarded.Failed);
        Assert.Empty(new ResidueQuarantineService(legacyRoot, _reader, _writer, _env.Rules).GetEntries());
        Assert.False(File.Exists(complete.QuarantinedPath));

        // Uma entrada Pending de Registro sobrevive e nunca é oferecida para descarte.
        var pendingId = Guid.NewGuid();
        var pendingPath = Path.Combine(legacyRoot, $"{pendingId:N}_snapshot.json");
        var pendingBackup = Path.Combine(legacyRoot, $"{pendingId:N}_backup.reg");
        File.WriteAllText(pendingPath, "{}");
        File.WriteAllText(pendingBackup, "Windows Registry Editor Version 5.00");
        File.WriteAllText(Path.Combine(legacyRoot, "manifest.json"), JsonSerializer.Serialize(new List<QuarantineEntry>
        {
            new()
            {
                Id = pendingId, State = QuarantineEntryState.Pending,
                OriginalPath = @"HKCU\Software\Fixture", QuarantinedPath = pendingPath,
                RegistryBackupFile = pendingBackup,
                Category = ResidueCategory.RegistryKey, ProgramName = "Legacy App",
                Timestamp = DateTimeOffset.Now, SizeBytes = 2,
            },
        }));

        var pending = Assert.Single(CreateInventory(legacyRoot).Enumerate().Entries);
        Assert.Equal(ResidueBackupState.Pending, pending.State);
        Assert.False(pending.CanRecover);
        Assert.False(pending.CanDiscard);

        var refused = CreateInventory(legacyRoot).Discard([pending.Id]);
        Assert.Equal(0, refused.Discarded);
        Assert.True(refused.Failed > 0);
        Assert.True(File.Exists(pendingPath));
        Assert.Single(new ResidueQuarantineService(legacyRoot, _reader, _writer, _env.Rules).GetEntries());
    }

    [Fact]
    public void SelectiveJournalInventoryMapsStatesAndPreservesPendingReceipts()
    {
        var settings = new TestSettings(Path.Combine(_env.Root, "Data"));
        var journalRoot = Path.Combine(settings.DataDirectory, "Quarantine", "Selective");
        CreateJournalRoot(journalRoot);
        var journal = new SelectiveResidueJournal(journalRoot, null);

        var removed = Save(journal, SelectiveResidueState.Removed, "Removed App", payload: true);
        var restored = Save(journal, SelectiveResidueState.Restored, "Restored App", payload: false);
        var pending = Save(journal, SelectiveResidueState.BackedUp, "Pending App", payload: true);
        var inconclusive = Save(journal, SelectiveResidueState.Inconclusive, "Inconclusive App", payload: false);

        var inventory = CreateInventory(Path.Combine(_env.Root, "EmptyLegacy"), settings);
        var report = inventory.Enumerate();
        var byId = report.Entries.ToDictionary(entry => entry.Id);

        Assert.Equal(ResidueBackupState.Available, byId[$"selective:user:{removed.Id:N}"].State);
        Assert.True(byId[$"selective:user:{removed.Id:N}"].CanRecover);
        Assert.True(byId[$"selective:user:{removed.Id:N}"].CanDiscard);

        Assert.Equal(ResidueBackupState.Recovered, byId[$"selective:user:{restored.Id:N}"].State);
        Assert.True(byId[$"selective:user:{restored.Id:N}"].CanDiscard);

        Assert.Equal(ResidueBackupState.Pending, byId[$"selective:user:{pending.Id:N}"].State);
        Assert.True(byId[$"selective:user:{pending.Id:N}"].CanRecover);
        Assert.False(byId[$"selective:user:{pending.Id:N}"].CanDiscard);

        Assert.Equal(ResidueBackupState.Inconclusive, byId[$"selective:user:{inconclusive.Id:N}"].State);
        Assert.False(byId[$"selective:user:{inconclusive.Id:N}"].CanDiscard);

        var result = inventory.Discard([
            $"selective:user:{removed.Id:N}", $"selective:user:{pending.Id:N}",
        ]);
        Assert.Equal(1, result.Discarded);
        Assert.Equal(1, result.Skipped);
        Assert.Equal(0, result.Failed);
        Assert.False(File.Exists(journal.Payload(removed.Id)));
        Assert.False(File.Exists(Path.Combine(journalRoot, $"{removed.Id:N}.json")));
        Assert.True(File.Exists(journal.Payload(pending.Id)));
        Assert.True(File.Exists(Path.Combine(journalRoot, $"{pending.Id:N}.json")));
    }

    [Fact]
    public async Task Stage13B_B05_DiscardConfirmationCountsBackupsThatLoseRecovery()
    {
        var settings = new TestSettings(Path.Combine(_env.Root, "DataB05"));
        var journalRoot = Path.Combine(settings.DataDirectory, "Quarantine", "Selective");
        CreateJournalRoot(journalRoot);
        var journal = new SelectiveResidueJournal(journalRoot, null);
        Save(journal, SelectiveResidueState.Removed, "Recoverable A", payload: true);
        Save(journal, SelectiveResidueState.Removed, "Recoverable B", payload: true);
        Save(journal, SelectiveResidueState.Canceled, "Unchanged", payload: false);
        var vm = new WinCoreManager.ViewModels.ResidueBackupViewModel(CreateInventory(Path.Combine(_env.Root, "LegacyB05"), settings));
        await vm.LoadAsync();
        Assert.Contains(vm.Entries, row => row.Entry.State == ResidueBackupState.NotChanged && row.CanDiscard && !row.CanRecover);
        vm.SelectAllDiscardable = true;
        (int Count, int Recoverable)? asked = null;
        vm.ConfirmDiscard = (count, _, recoverable) =>
        {
            asked = (count, recoverable);
            return Task.FromResult(false);
        };
        await vm.DiscardSelectedCommand.ExecuteAsync(null);
        Assert.Equal((3, 2), asked);
        Assert.Equal(3, vm.Entries.Count);
    }

    [Fact]
    public void Stage13B_LegacyReceiptWithoutNewFieldsReadsWithDefaultsAndKeepsItsState()
    {
        var settings = new TestSettings(Path.Combine(_env.Root, "DataLegacyReceipt"));
        var journalRoot = Path.Combine(settings.DataDirectory, "Quarantine", "Selective");
        CreateJournalRoot(journalRoot);
        var journal = new SelectiveResidueJournal(journalRoot, null);
        var receipt = Save(journal, SelectiveResidueState.Removed, "Legacy", payload: true);
        // Receipts written before Etapa 13B have no RegistryMove property; states are stored as numbers.
        var path = Path.Combine(journalRoot, $"{receipt.Id:N}.json");
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.True(json.Remove(nameof(SelectiveResidueReceipt.RegistryMove)));
        Assert.Equal((int)SelectiveResidueState.Removed, json[nameof(SelectiveResidueReceipt.State)]!.GetValue<int>());
        File.WriteAllText(path, json.ToJsonString());
        var read = journal.Read(receipt.Id);
        Assert.Equal((SelectiveResidueState.Removed, SelectiveRegistryMove.None), (read.State, read.RegistryMove));
        var entry = Assert.Single(CreateInventory(Path.Combine(_env.Root, "LegacyReceiptLegacy"), settings).Enumerate().Entries);
        Assert.Equal((ResidueBackupState.Available, true, true), (entry.State, entry.CanRecover, entry.CanDiscard));
    }

    [Fact]
    public void CorruptReceiptDoesNotHideValidEntries()
    {
        var settings = new TestSettings(Path.Combine(_env.Root, "DataCorrupt"));
        var journalRoot = Path.Combine(settings.DataDirectory, "Quarantine", "Selective");
        CreateJournalRoot(journalRoot);
        var journal = new SelectiveResidueJournal(journalRoot, null);
        var valid = Save(journal, SelectiveResidueState.Removed, "Valid App", payload: true);
        File.WriteAllText(Path.Combine(journalRoot, $"{Guid.NewGuid():N}.json"), "{ not json");

        var report = CreateInventory(Path.Combine(_env.Root, "EmptyLegacy2"), settings).Enumerate();
        Assert.Contains(report.Entries, entry => entry.Id == $"selective:user:{valid.Id:N}");
    }

    [Fact]
    public void MachineStoreRequiresElevationAndIsNeverMixedWithUserStorage()
    {
        if (Environment.IsPrivilegedProcess) return;

        var report = CreateInventory(Path.Combine(_env.Root, "EmptyLegacyMachine")).Enumerate();
        Assert.False(report.MachineStoreAccessible);
        Assert.Equal("Uninstaller.Backup.MachineStoreUnavailable", report.MachineStoreProblem);
        Assert.DoesNotContain(report.Entries, entry => entry.Store == ResidueBackupStore.Machine);
    }

    [Fact]
    public void UnavailableVolumeIsReportedAndNeverDiscarded()
    {
        var settings = new TestSettings(Path.Combine(_env.Root, "DataVolume"));
        var journalRoot = Path.Combine(settings.DataDirectory, "Quarantine", "Selective");
        CreateJournalRoot(journalRoot);
        var journal = new SelectiveResidueJournal(journalRoot, null);
        var receipt = new SelectiveResidueReceipt(
            Guid.NewGuid(), Guid.NewGuid(), null, WindowsSessionCapabilities.CurrentUserSid(),
            "Offline App", "1.0", @"Z:\Missing\app.bin", ResidueCategory.File, "rev", DateTimeOffset.Now,
            null, true, null, SelectiveResidueState.Removed, Integrity: "digest", ParentIdentity: "parent",
            VolumeStore: @"Z:\WinCoreManager.MachineQuarantine");
        journal.Save(receipt, first: true);

        var inventory = CreateInventory(Path.Combine(_env.Root, "EmptyLegacy3"), settings);
        var entry = Assert.Single(inventory.Enumerate().Entries);
        Assert.Equal(ResidueBackupState.VolumeUnavailable, entry.State);
        Assert.False(entry.CanRecover);
        Assert.False(entry.CanDiscard);

        var result = inventory.Discard([entry.Id]);
        Assert.Equal(0, result.Discarded);
        Assert.True(File.Exists(Path.Combine(journalRoot, $"{receipt.Id:N}.json")));
    }

    [Fact]
    public void LegacyDiscardPreservesPayloadAndOutsideFileWhenRegistryExportPointsOutside()
    {
        var legacyRoot = Directory.CreateDirectory(Path.Combine(_env.Root, "LegacyOutside")).FullName;
        var outside = Path.Combine(_env.Root, "unrelated.reg");
        var id = Guid.NewGuid();
        var snapshot = Path.Combine(legacyRoot, $"{id:N}_snapshot.json");
        File.WriteAllText(outside, "unrelated");
        File.WriteAllText(snapshot, "{}");
        File.WriteAllText(Path.Combine(legacyRoot, "manifest.json"), JsonSerializer.Serialize(new[] {
            new QuarantineEntry
            {
                Id = id, State = QuarantineEntryState.Complete, OriginalPath = @"HKCU\Software\Fixture",
                QuarantinedPath = snapshot, RegistryBackupFile = outside, Category = ResidueCategory.RegistryKey,
            },
        }));

        Assert.Equal(1, CreateInventory(legacyRoot).Discard([$"legacy:{id:N}"]).Failed);
        Assert.True(File.Exists(snapshot));
        Assert.Equal("unrelated", File.ReadAllText(outside));
    }

    [Fact]
    public async Task DiscardCommandRequiresConfirmationEvenWithoutWindowCallback()
    {
        var legacyRoot = Path.Combine(_env.Root, "LegacyConsent");
        var original = Path.Combine(_env.Root, "consent.bin");
        File.WriteAllText(original, "keep");
        var quarantine = new ResidueQuarantineService(legacyRoot, _reader, _writer, _env.Rules);
        var backup = quarantine.MoveToQuarantine(original, ResidueCategory.File, "Fixture", default);
        var vm = new WinCoreManager.ViewModels.ResidueBackupViewModel(CreateInventory(legacyRoot));
        await vm.LoadAsync();
        vm.SelectAllDiscardable = true;
        await vm.DiscardSelectedCommand.ExecuteAsync(null);
        Assert.True(File.Exists(backup.QuarantinedPath));

        vm.ConfirmDiscard = (_, _, _) => Task.FromResult(false);
        await vm.DiscardSelectedCommand.ExecuteAsync(null);
        Assert.True(File.Exists(backup.QuarantinedPath));

        vm.ConfirmDiscard = (_, _, _) => Task.FromResult(true);
        await vm.DiscardSelectedCommand.ExecuteAsync(null);
        Assert.False(File.Exists(backup.QuarantinedPath));
    }

    [Theory]
    [InlineData("other-operation")]
    [InlineData("other-owner")]
    [InlineData("corrupt-child")]
    [InlineData("registry-parked")]
    public void SelectiveDiscardPreservesGroupWithUnverifiedMembersOrParkedKey(string scenario)
    {
        var settings = new TestSettings(Path.Combine(_env.Root, "DataDiscardGuard"));
        var journalRoot = Path.Combine(settings.DataDirectory, "Quarantine", "Selective");
        CreateJournalRoot(journalRoot);
        var journal = new SelectiveResidueJournal(journalRoot, null);
        var original = Save(journal, SelectiveResidueState.Removed, "Parent", payload: true);
        var parent = original with { Tree = scenario != "registry-parked", RegistryRenamed = scenario == "registry-parked" };
        journal.Save(parent);
        if (scenario != "registry-parked")
        {
            var member = Save(journal, SelectiveResidueState.Removed, "Child", payload: true) with
            {
                TreeId = parent.Id, Path = Path.Combine(parent.Path, "child.bin"),
                OperationId = scenario == "other-operation" ? Guid.NewGuid() : parent.OperationId,
                OwnerSid = scenario == "other-owner" ? "S-1-5-18" : parent.OwnerSid,
            };
            journal.Save(member);
            if (scenario == "corrupt-child")
                File.WriteAllText(Path.Combine(journalRoot, $"{member.Id:N}.json"), "{");
        }

        var inventory = CreateInventory(Path.Combine(_env.Root, "LegacyEmpty"), settings);
        Assert.False(Assert.Single(inventory.Enumerate().Entries).CanDiscard);
        Assert.Equal(0, inventory.Discard([$"selective:user:{parent.Id:N}"]).Discarded);
        Assert.True(File.Exists(journal.Payload(parent.Id)));
    }

    [Fact]
    public void DiscardWhileRecoveryOwnsTheJournalPreservesBackupsAndProcessesIndependentEntries()
    {
        var settings = new TestSettings(Path.Combine(_env.Root, "DataLease"));
        var journalRoot = Path.Combine(settings.DataDirectory, "Quarantine", "Selective");
        CreateJournalRoot(journalRoot);
        var journal = new SelectiveResidueJournal(journalRoot, null);
        var retained = Save(journal, SelectiveResidueState.Removed, "Recovering", payload: true);
        var separate = Path.Combine(_env.Root, "independent.bin");
        File.WriteAllText(separate, "independent");
        var legacyRoot = Path.Combine(_env.Root, "LegacyIndependent");
        var quarantine = new ResidueQuarantineService(legacyRoot, _reader, _writer, _env.Rules);
        var independent = quarantine.MoveToQuarantine(separate, ResidueCategory.File, "Independent", default);
        var inventory = CreateInventory(legacyRoot, settings);
        var selected = $"selective:user:{retained.Id:N}";
        using (journal.Acquire())
        {
            var partial = inventory.Discard([selected, $"legacy:{independent.Id:N}"]);
            Assert.Equal(1, partial.Failed);
            Assert.Equal(1, partial.Discarded);
            Assert.Contains(retained.Id.ToString("N"), Assert.Single(partial.Messages));
            Assert.True(File.Exists(journal.Payload(retained.Id)));
            Assert.False(File.Exists(independent.QuarantinedPath));
        }
        journal.Save(retained with { State = SelectiveResidueState.Restoring });
        Assert.Equal(0, inventory.Discard([selected]).Discarded);
        Assert.True(File.Exists(journal.Payload(retained.Id)));
    }

    public void Dispose() => _env.Dispose();

    private static void CreateJournalRoot(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        WindowsRecycleRemover.CreateProtectedDirectory(path);
    }

    private ResidueBackupInventory CreateInventory(string legacyRoot, TestSettings? settings = null) =>
        new(new ResidueQuarantineService(legacyRoot, _reader, _writer, _env.Rules),
            settings ?? new TestSettings(Path.Combine(_env.Root, "Data")), _env.Rules);

    private SelectiveResidueReceipt Save(SelectiveResidueJournal journal, SelectiveResidueState state,
        string program, bool payload)
    {
        var receipt = new SelectiveResidueReceipt(
            Guid.NewGuid(), Guid.NewGuid(), null, WindowsSessionCapabilities.CurrentUserSid(),
            program, "1.0", Path.Combine(_env.Root, "Source", program + ".bin"), ResidueCategory.File,
            "rev", DateTimeOffset.Now, null, true, null, state,
            Integrity: payload ? "digest" : null, ParentIdentity: "parent", BackupIdentity: "backup");
        journal.Save(receipt, first: true);
        if (payload) journal.SavePayload(receipt.Id, Encoding.UTF8.GetBytes("payload-" + program));
        return receipt;
    }

    private sealed class TestSettings(string directory) : ISettingsService
    {
        public AppSettings Settings { get; } = new();
        public string DataDirectory { get; } = directory;
        public string HistoryDatabasePath => Path.Combine(DataDirectory, "history.db");
        public void Save() { }
    }
}
