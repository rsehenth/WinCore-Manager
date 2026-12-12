using System.IO;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;
using Xunit.Abstractions;

namespace WinCoreManager.Tests;

public sealed class StableResidueReviewTests(ITestOutputHelper output) : IDisposable
{
    private readonly ResidueTestEnvironment _paths = new("stable-residue-review");

    [Fact]
    public Task Exact_app_data_remains_selectable_after_installation_disappears_with_partial_snapshot() =>
        WpfTestThread.Run(async () =>
    {
        var install = Directory.CreateDirectory(Path.Combine(_paths.Local, "AudioRouterApp")).FullName;
        var image = Path.Combine(install, "AudioRouter.exe");
        var referenceImage = Environment.GetEnvironmentVariable("WINCORE_STABLE_AUDIOROUTER_IMAGE");
        if (referenceImage is null)
            File.WriteAllText(image, "installation fixture");
        else
        {
            var metadata = System.Diagnostics.FileVersionInfo.GetVersionInfo(referenceImage);
            Assert.Equal("AudioRouter", metadata.ProductName);
            Assert.Equal("0.0.38", metadata.ProductVersion);
            File.Copy(referenceImage, image);
            output.WriteLine("Using the AudioRouter 0.0.38 executable extracted from the official MSI.");
        }

        var root = Directory.CreateDirectory(Path.Combine(_paths.Local, "AudioRouter")).FullName;
        var logs = Directory.CreateDirectory(Path.Combine(root, "logs")).FullName;
        var backups = Directory.CreateDirectory(Path.Combine(root, "state.backups")).FullName;
        var paths = new[] { root, logs, backups, Path.Combine(logs, "backend.jsonl"),
            Path.Combine(logs, "shell.jsonl"), Path.Combine(root, "shell-settings.json"),
            Path.Combine(root, "state.running") }.Concat(Enumerable.Range(0, 5)
                .Select(index => Path.Combine(backups, $"state-{index}.json"))).ToArray();
        foreach (var path in paths.Skip(3)) File.WriteAllText(path, "{}");

        var program = new InstalledProgram
        {
            Name = "AudioRouter 0.0.38", DisplayVersion = "0.0.38", InstallLocation = install,
            DisplayIconRegistration = image,
            RegistryPath = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AudioRouterFixture",
        };
        using var registry = new FakeResidueRegistryReader();
        var writer = new FakeResidueRegistryWriter();
        var settings = new TestSettings();
        var history = new HistoryService(settings);
        var quarantine = new ResidueQuarantineService(Path.Combine(_paths.Root, "Quarantine"),
            registry, writer, _paths.Rules);
        var journal = new SelectiveResidueJournal(Path.Combine(_paths.Root, "Selective"), null);
        var executor = new SelectiveResidueExecution(journal, _paths.Rules,
            new ResidueRegistryMutation(_paths.Rules), history, (_, _) => true);
        var scanner = new PostUninstallResidues(_paths.Rules, registry, quarantine, _ => false, shortcutRoots: []);
        var target = Assert.Single(await scanner.CaptureAsync([program], default));
        var snapshot = Assert.IsType<ResidueIdentitySnapshot>(target.IdentitySnapshot);
        target = target with
        {
            IdentitySnapshot = snapshot with
            {
                Limitations = [new(ResidueIdentitySource.ExecutableMetadata, ResidueIdentityIssue.Limit)],
            },
        };
        File.Delete(image);
        Directory.Delete(install);

        var inventory = new FakeProgramInventory();
        var review = await scanner.ScanAsync(target, inventory, default);
        Assert.True(review.AbsenceVerified, review.Limitation);
        Assert.Equal(ResidueInvestigationState.Partial, review.Investigation!.State);
        var found = review.Items.Concat(review.NonEligibleItems).Where(item => paths.Contains(item.Location)).ToArray();
        var selectable = found.Count(item => item.IsSelectable);
        output.WriteLine($"AudioRouter reported layout: found={found.Length}, selectable={selectable}, " +
            $"inconclusive={found.Count(item => item.Policy?.Classification == ResiduePolicyClass.Inconclusive)}; " +
            $"coverage={review.Investigation.State}");
        Assert.Equal(12, found.Length);
        Assert.Equal(12, selectable);
        Assert.All(found, item =>
        {
            Assert.Equal(ResiduePolicyClass.Inconclusive, item.Policy!.Classification);
            Assert.Equal(ResidueOwnership.Unknown, item.Policy.Ownership);
            Assert.False(item.Policy.CanSelectInBulk);
            Assert.True(item.Policy.RequiresAdditionalConsent);
        });

        var analysis = new FakeResidueAnalysisService();
        var model = new ResidueScanViewModel(program, [], analysis, new(analysis),
            new(quarantine, registry, writer, history), quarantine) { SelectiveExecution = executor };
        var store = new WinGetInterruptionStore(Path.Combine(_paths.Root, "Reservations"));
        model.InitializePostUninstallReview(review, token => scanner.ScanAsync(target, inventory, token), Reserve);
        bool Reserve(PackageChangeKind kind, string name, out PackageChangeReservation? reservation)
        {
            reservation = new PackageChangeReservation(store.BeginExternal(kind, name), () => { });
            return true;
        }

        Assert.All(model.Rows, row => Assert.True(row.CanSelect, row.Justification));
        model.SelectEligible(true);
        Assert.DoesNotContain(model.Rows, row => row.IsSelected);
        var folder = Assert.Single(model.Rows, row => row.Location == root);
        model.ConfirmAdditionalConsent = _ => false;
        folder.IsSelected = true;
        Assert.False(folder.IsSelected);
        model.ConfirmAdditionalConsent = row => ReferenceEquals(folder, row);
        folder.IsSelected = true;
        Assert.True(folder.IsSelected);
        Assert.True(model.CleanupSelectedCommand.CanExecute(null));

        var confirmed = false;
        model.ConfirmHandler = request =>
        {
            Assert.Same(folder.Item, Assert.Single(request.Items));
            Assert.Contains(LocalizationService.Current["Uninstaller.Ownership.InconclusiveWarning"], request.Description);
            return Task.FromResult(confirmed);
        };
        await model.CleanupSelectedCommand.ExecuteAsync(null);
        Assert.True(Directory.Exists(root));
        Assert.Empty(executor.GetReceipts());

        confirmed = true;
        await model.CleanupSelectedCommand.ExecuteAsync(null);
        Assert.False(Directory.Exists(root), model.StatusText);
        Assert.Equal(1, model.GetSessionOutcome().RemovedCount);
        var receipt = Assert.Single(executor.GetReceipts());
        Assert.True(receipt.AdditionalConsent);
        Assert.Equal(SelectiveResidueState.Removed, receipt.State);
        var records = await history.RecentAsync(10);
        Assert.Contains(records, entry => entry.Type == HistoryType.ResidueCleanup && entry.Status == HistoryStatus.Success);

        var restored = await executor.RestoreWithHistoryAsync(receipt.Id, program.Name, default);
        Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
        Assert.All(paths.Take(3), path => Assert.True(Directory.Exists(path)));
        Assert.All(paths.Skip(3), path => Assert.Equal("{}", File.ReadAllText(path)));

        var personal = Path.Combine(root, "recording.wav");
        File.WriteAllText(personal, "personal recording");
        // The restored tree has new physical directory identities. Capture again before reviewing the mixed tree.
        var mixedTarget = Assert.Single(await scanner.CaptureAsync([program], default));
        var mixed = await scanner.ScanAsync(mixedTarget, inventory, default);
        Assert.Contains(mixed.NonEligibleItems, item => item.Location == personal && item.Policy?.Reason == ResiduePolicyReason.Personal);
        Assert.Contains(mixed.NonEligibleItems, item => item.Location == root && item.Policy?.Reason == ResiduePolicyReason.Mixed);
        Assert.Contains(mixed.Items, item => item.Location == paths[3] && item.IsSelectable);
        Assert.Equal("personal recording", File.ReadAllText(personal));
        output.WriteLine("Bulk selection excluded inconclusive entries; both refusal paths preserved the source. " +
            "Explicit confirmation quarantined the tree, recorded History and restored all 12 objects.");
    });

    [Fact]
    public void Inconclusive_registry_requires_narrow_proof_and_keeps_shared_and_machine_boundaries()
    {
        var program = new InstalledProgram { Name = "Registry fixture" };
        var sid = WindowsSessionCapabilities.CurrentUserSid();
        var captured = DateTimeOffset.UtcNow;
        var snapshot = new ResidueIdentitySnapshot(ResidueIdentitySnapshot.CurrentVersion, Guid.NewGuid(), captured,
            sid, program.Name, program.Publisher, program.DisplayVersion, false, program.MsiProductCode, 0, [], []);
        var target = new PostUninstallTarget(program) { IdentitySnapshot = snapshot };
        var policy = new ResidueOwnershipPolicy(target, _paths.Rules, new([], [], TimeSpan.Zero), sid,
            absenceVerified: true, installedOrOtherVersion: false, now: captured);
        const string path = @"SOFTWARE\Fixture";
        var finding = new RegistryInvestigationFinding(new(false, sid, RegistryInvestigationView.Shared),
            RegistryInvestigationSource.Software, path, $@"\REGISTRY\USER\{sid}\{path}", 1, "InstallPath", "REG_SZ",
            null, [RegistryAssociationBasis.Directory], snapshot.Id, NarrowReference: true,
            ReferencePath: Path.Combine(_paths.Local, "Fixture"), ContentFingerprint: "recorded-fingerprint");

        var decision = policy.ClassifyRegistry(finding);
        Assert.True(decision.CanSelect);
        Assert.True(decision.RequiresAdditionalConsent);
        Assert.Equal(ResiduePolicyClass.Inconclusive, decision.Classification);
        Assert.False(policy.ClassifyRegistry(finding with { NarrowReference = false }).CanSelect);
        Assert.False(policy.ClassifyRegistry(finding with { SnapshotId = Guid.NewGuid() }).CanSelect);
        Assert.False(policy.ClassifyRegistry(finding with { Scope = new(true, null, RegistryInvestigationView.Registry64) }).CanSelect);
        Assert.False(policy.ClassifyRegistry(finding with { Scope = new(false, "S-1-5-18", RegistryInvestigationView.Shared) }).CanSelect);
        Assert.False(policy.ClassifyRegistry(finding with { Reasons = [RegistryAssociationBasis.Shared] }).CanSelect);
        Assert.Equal(ResiduePolicyClass.Protected,
            policy.ClassifyRegistry(finding with { Reasons = [RegistryAssociationBasis.OtherProduct] }).Classification);
    }

    public void Dispose() => _paths.Dispose();
}
