using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Models;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

public sealed partial class Rc27SelectiveExecutionTests
{
    [HkcuKtmFact]
    public async Task RegistryCompletion_OwnedTreeRoundTripsEveryNodeAndPreservesMixedSibling()
    {
        await WithRegistryCompletion(async (scanner, target, _, productKey, neighbor) =>
        {
            var nested = productKey + @"\Deep\A\B\C\D\Empty";
            var rootAcl = ReadAcl(productKey);
            var deepAcl = ReadAcl(nested);
            var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            var item = TreeChoice(review, productKey);
            Assert.Equal(7, item.RegistryInvestigation!.TreeProof!.Length);
            var execute = Executor();
            var choice = new ReviewedResidueSelection(target, item, true);
            var removed = await Execute(execute, scanner, choice);
            Assert.True(removed.IsFullSuccess, string.Join(" | ", removed.Results.Select(result => result.Message)));
            Assert.Null(Registry.CurrentUser.OpenSubKey(productKey));
            Assert.Equal("neighbor", ReadValue(neighbor, "Canary"));
            var receipt = Assert.Single(execute.GetReceipts());
            Assert.Equal(RegistryResidueStructure.ConfigurationTree, receipt.RegistryStructure);
            var recovered = execute.Restore(receipt.Id, default);
            Assert.True(recovered.Status == QuarantineRestoreStatus.Restored, recovered.Message);
            Assert.Equal(rootAcl, ReadAcl(productKey));
            Assert.Equal(deepAcl, ReadAcl(nested));
            using (var key = Registry.CurrentUser.OpenSubKey(nested)!) Assert.Empty(key.GetValueNames());
            Assert.Equal(31, ReadValue(productKey, "Number"));
            Assert.Equal(new byte[] { 4, 0, 7 }, Assert.IsType<byte[]>(ReadValue(productKey, "")));
            Assert.Equal(new[] { "Editor", "Stage" }, Assert.IsType<string[]>(ReadValue(productKey + @"\Deep", "Panels")));
        });
    }

    [Fact]
    public async Task RegistryCompletion_MixedTreeOffersOnlyItsIndependentlyProvedDescendants()
    {
        await WithRegistryCompletion(async (scanner, target, _, productKey, _) =>
        {
            var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            Assert.DoesNotContain(review.Items, item => item.RegistryInvestigation?.Path == productKey);
            Assert.Contains(review.Items, item => item.RegistryInvestigation?.Path == productKey + @"\Deep\A\B\C\D\Empty");
            Assert.Equal(@"D:\Another\Product.exe", ReadValue(productKey + @"\Mixed", "AppPath"));
        }, mixed: true);
    }

    [HkcuKtmFact]
    public async Task RegistryCompletion_MandatoryLabelAddedAfterBackupKeepsTheTree()
    {
        await WithRegistryCompletion(async (scanner, target, _, productKey, _) =>
        {
            var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            var item = TreeChoice(review, productKey);
            var executor = Executor();
            var protectedChild = productKey + @"\Deep";
            executor.AfterBackupForTest = () => SetLowIntegrityLabel(protectedChild);
            Assert.False((await Execute(executor, scanner, new(target, item, true))).IsFullSuccess);
            Assert.Equal(31, ReadValue(productKey, "Number"));
            var reader = new WindowsRegistryInvestigationReader();
            Assert.Equal(RegistryInvestigationIssue.AccessDenied, reader.ReadTreeNode(
                new(false, reader.CurrentSid, RegistryInvestigationView.Shared), protectedChild, () => { }).Issue);
            var updated = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            Assert.DoesNotContain(updated.Items, row =>
                row.RegistryInvestigation is { TreeProof: not null } finding && finding.Path == productKey);
        });
    }

    [HkcuKtmFact]
    public async Task RegistryCompletion_ValueCanBeRemovedWithoutOfferingPruneOfLabelledKey()
    {
        await WithRegistryCompletion(async (scanner, target, _, productKey, _) =>
        {
            var path = productKey + @"\Single";
            SetLowIntegrityLabel(path);
            var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            var value = Assert.Single(review.Items, item =>
                item.RegistryInvestigation?.Path == path && item.ValueName == "InstallPath");
            var executor = Executor();
            Assert.True((await Execute(executor, scanner, new(target, value, true))).IsFullSuccess);
            var next = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            Assert.DoesNotContain(next.Items, row => row.RegistryInvestigation?.PruneAfterValue is not null);
            using var kept = Registry.CurrentUser.OpenSubKey(path);
            Assert.NotNull(kept);
            Assert.Empty(kept.GetValueNames());
            Assert.Throws<UnauthorizedAccessException>(() => ResidueRegistryMutation.ReadReconstructibleSecurity(kept.Handle));
        }, single: true);
    }

    [HkcuKtmFact]
    public async Task RegistryCompletion_WhenTreeMutationIsCanceledOrKtmDisappearsNoNodeMoves()
    {
        await WithRegistryCompletion(async (scanner, target, _, productKey, _) =>
        {
            var item = TreeChoice(await scanner.ScanAsync(target, new FakeProgramInventory(), default), productKey);
            using var cancellation = new CancellationTokenSource();
            var registry = new ResidueRegistryMutation(_env.Rules) { AfterRegistryTreeNodeForTest = cancellation.Cancel };
            var choice = new ReviewedResidueSelection(target, item, true);
            var canceled = await Execute(ExecuteWith(registry), scanner, choice, cancellation.Token);
            Assert.True(canceled.WasCancelledByUser);
            Assert.Equal(31, ReadValue(productKey, "Number"));
            using (var key = Registry.CurrentUser.OpenSubKey(productKey + @"\Deep\A\B\C\D\Empty")) Assert.NotNull(key);

            registry.AfterRegistryTreeNodeForTest = null;
            registry.KtmUnavailableForTest = phase => phase == "commit";
            var blocked = await Execute(ExecuteWith(registry), scanner, choice);
            Assert.Equal(1, blocked.SkippedCount);
            Assert.Equal(31, ReadValue(productKey, "Number"));
            using var intact = Registry.CurrentUser.OpenSubKey(productKey + @"\Deep\A\B\C\D\Empty");
            Assert.NotNull(intact);
        });
    }

    [HkcuKtmFact]
    public async Task RegistryCompletion_ChangedChildAndRecreatedRootArePreserved()
    {
        await WithRegistryCompletion(async (scanner, target, _, productKey, _) =>
        {
            var item = TreeChoice(await scanner.ScanAsync(target, new FakeProgramInventory(), default), productKey);
            var executor = Executor();
            var choice = new ReviewedResidueSelection(target, item, true);
            executor.AfterBackupForTest = () =>
            {
                using var changed = Registry.CurrentUser.OpenSubKey(productKey + @"\Deep", writable: true)!;
                changed.SetValue("Canary", "external after backup");
            };
            var changed = await Execute(executor, scanner, choice);
            Assert.False(changed.IsFullSuccess);
            Assert.Equal("external after backup", ReadValue(productKey + @"\Deep", "Canary"));
            Assert.Equal(31, ReadValue(productKey, "Number"));
        });

        await WithRegistryCompletion(async (scanner, target, _, productKey, _) =>
        {
            var item = TreeChoice(await scanner.ScanAsync(target, new FakeProgramInventory(), default), productKey);
            var executor = Executor();
            Assert.True((await Execute(executor, scanner, new(target, item, true))).IsFullSuccess);
            var receipt = Assert.Single(executor.GetReceipts(), row => row.State == SelectiveResidueState.Removed);
            using (var reinstall = Registry.CurrentUser.CreateSubKey(productKey)) reinstall.SetValue("Canary", "reinstalled");
            Assert.Equal(QuarantineRestoreStatus.ConflictDestinationExists, executor.Restore(receipt.Id, default).Status);
            Assert.Equal("reinstalled", ReadValue(productKey, "Canary"));
        });
    }

    [Fact]
    public async Task RegistryCompletion_WithoutKtmKeepsTreeButOffersItsConfirmedLeaves()
    {
        await WithRegistryCompletion(async (scanner, target, _, productKey, _) =>
        {
            var registry = new ResidueRegistryMutation(_env.Rules) { KtmUnavailableForTest = _ => true };
            var executor = ExecuteWith(registry);
            var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            var whole = TreeChoice(review, productKey);
            Assert.Equal("Uninstaller.Selective.RegistryTreeNeedsKtm", executor.UnsupportedReason(whole, target));
            var branch = productKey + @"\Deep\A\B\C\D\Empty";
            var leaf = Assert.Single(review.Items, item => item.RegistryInvestigation?.Path == branch);
            Assert.Equal(1, (await Execute(executor, scanner, new(target, leaf, true))).SkippedCount);
            using var intact = Registry.CurrentUser.OpenSubKey(branch);
            Assert.NotNull(intact);
            Assert.Equal(31, ReadValue(productKey, "Number"));
            var receipt = Assert.Single(executor.GetReceipts());
            Assert.Equal((SelectiveResidueState.Blocked, false), (receipt.State, receipt.RegistryRenamed));
            Assert.NotNull(receipt.Integrity);
            Assert.Equal(QuarantineRestoreStatus.Failed, executor.Restore(receipt.Id, default).Status);
        });
    }

    [HkcuKtmFact]
    public async Task RegistryCompletion_CommitInterruptionKeepsTheOnlyBackup()
    {
        await WithRegistryCompletion(async (scanner, target, _, productKey, _) =>
        {
            var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            var choice = new ReviewedResidueSelection(target, TreeChoice(review, productKey), true);
            var executor = Executor();
            executor.AfterRegistryCommitForTest = () => throw new SimulatedInterruption();
            await Assert.ThrowsAsync<SimulatedInterruption>(() => Execute(executor, scanner, choice));
            Assert.Null(Registry.CurrentUser.OpenSubKey(productKey));
            var pending = Assert.Single(executor.GetReceipts());
            Assert.Equal(SelectiveResidueState.BackedUp, pending.State);
            Assert.NotNull(SelectiveResidueExecution.ReadRegistryBackup(Journal, pending));
            Assert.Equal(ResidueBackupState.Inconclusive, executor.Assess(pending).State);
            Assert.False(executor.Assess(pending).CanDiscard);
        });
    }

    [HkcuKtmFact]
    public async Task RegistryCompletion_CombinedKeyConsentCanRestoreKeyAndValueTogether()
    {
        await WithRegistryCompletion(async (scanner, target, install, productKey, _) =>
        {
            var path = productKey + @"\Single";
            var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            var whole = Assert.Single(review.Items, item => item.RegistryInvestigation?.Path == path && item.ValueName is null);
            var value = Assert.Single(review.Items, item => item.RegistryInvestigation?.Path == path && item.ValueName == "InstallPath");
            Assert.True(ResidueOwnershipPolicy.Overlaps(whole, value));
            Assert.True(whole.Policy?.RequiresAdditionalConsent);
            var executor = Executor();
            Assert.True((await Execute(executor, scanner, new(target, whole, true))).IsFullSuccess);
            Assert.Null(Registry.CurrentUser.OpenSubKey(path));
            var receipt = Assert.Single(executor.GetReceipts());
            var restored = executor.Restore(receipt.Id, default);
            Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
            Assert.Equal(install, ReadValue(path, "InstallPath"));
        }, single: true);
    }

    [HkcuKtmFact]
    public async Task RegistryCompletion_ValueConsentLeavesKeyAndSeparatePruneCanRestoreBoth()
    {
        await WithRegistryCompletion(async (scanner, target, install, productKey, _) =>
        {
            var leaf = productKey + @"\Single";
            var prior = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            var value = Assert.Single(prior.Items, item => item.RegistryInvestigation?.Path == leaf && item.ValueName == "InstallPath");
            var executor = Executor();
            Assert.True((await Execute(executor, scanner, new(target, value, true))).IsFullSuccess);
            using (var key = Registry.CurrentUser.OpenSubKey(leaf)!) Assert.Empty(key.GetValueNames());
            var valueReceipt = Assert.Single(executor.GetReceipts());
            var next = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            var prune = Assert.Single(next.Items, item => item.RegistryInvestigation?.PruneAfterValue == valueReceipt.Id);
            Assert.True(prune.Policy?.RequiresAdditionalConsent);
            Assert.Equal(1, (await Execute(executor, scanner, new(target, prune, false))).SkippedCount);
            using (var kept = Registry.CurrentUser.OpenSubKey(leaf)) Assert.NotNull(kept);
            var removed = await Execute(executor, scanner, new(target, prune, true));
            Assert.True(removed.IsFullSuccess, string.Join(" | ", removed.Results.Select(result => result.Message)));
            Assert.Null(Registry.CurrentUser.OpenSubKey(leaf));
            var pruneReceipt = Assert.Single(executor.GetReceipts(), item => item.PrunedFromValue == valueReceipt.Id && item.State == SelectiveResidueState.Removed);
            var recovered = executor.Restore(pruneReceipt.Id, default);
            Assert.True(recovered.Status == QuarantineRestoreStatus.Restored, recovered.Message);
            using (var key = Registry.CurrentUser.OpenSubKey(leaf)!) Assert.Empty(key.GetValueNames());
            var restoredValue = executor.Restore(valueReceipt.Id, default);
            Assert.True(restoredValue.Status == QuarantineRestoreStatus.Restored, restoredValue.Message);
            Assert.Equal(install, ReadValue(leaf, "InstallPath"));
        }, single: true);
    }

    [HkcuKtmFact]
    public async Task RegistryCompletion_RecreatedEmptyKeyLosesPruneProof()
    {
        await WithRegistryCompletion(async (scanner, target, _, productKey, _) =>
        {
            var leaf = productKey + @"\Single";
            var prior = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            var value = Assert.Single(prior.Items, item => item.RegistryInvestigation?.Path == leaf && item.ValueName == "InstallPath");
            Assert.True((await Execute(Executor(), scanner, new(target, value, true))).IsFullSuccess);
            Registry.CurrentUser.DeleteSubKey(leaf);
            using (Registry.CurrentUser.CreateSubKey(leaf)) { }
            var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            Assert.DoesNotContain(review.Items, item => item.RegistryInvestigation?.Path == leaf);
            using var original = Registry.CurrentUser.OpenSubKey(leaf);
            Assert.NotNull(original);
        }, single: true);
    }

    [HkcuKtmFact]
    public async Task RegistryCompletion_PrivateProtocolUsesPhysicalClassesAndRoundTrips()
    {
        var nativeReferences = Environment.GetEnvironmentVariable("WINCORE_COMPLETION_NATIVE_REFERENCES") == "1";
        await WithProtocol(async (scanner, target, reader, logical, scheme) =>
        {
            var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            var item = TreeChoice(review, logical);
            Assert.True(item.RegistryInvestigation!.ExclusiveProtocol);
            Assert.Equal(5, item.RegistryInvestigation.TreeProof!.Length);
            Assert.EndsWith($@"_Classes\{scheme}", item.RegistryInvestigation.PhysicalPath, StringComparison.OrdinalIgnoreCase);
            Assert.True(item.Policy?.RequiresAdditionalConsent);
            var acl = ReadAcl(logical);
            var command = ReadValue(logical + @"\shell\open\command", "");
            var registry = new ResidueRegistryMutation(_env.Rules)
            {
                ProtocolReaderForTest = nativeReferences ? null : reader,
            };
            var executor = ExecuteWith(registry);
            var outcome = await Execute(executor, scanner, new(target, item, true));
            Assert.True(outcome.IsFullSuccess, string.Join(" | ", outcome.Results.Select(result => result.Message)));
            Assert.Null(Registry.CurrentUser.OpenSubKey(logical));
            var receipt = Assert.Single(executor.GetReceipts());
            Assert.Equal(RegistryResidueStructure.Protocol, receipt.RegistryStructure);
            var restored = executor.Restore(receipt.Id, default);
            Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
            Assert.Equal(command, ReadValue(logical + @"\shell\open\command", ""));
            Assert.Equal(acl, ReadAcl(logical));
        }, nativeReferences);
    }

    [Theory]
    [InlineData("alternate-view")]
    [InlineData("file-extension")]
    [InlineData("default")]
    [InlineData("installed")]
    [InlineData("incomplete")]
    [InlineData("machine-only")]
    public async Task RegistryCompletion_ProtectsProtocolWithAConflictOrPartialReferenceCoverage(string scenario)
    {
        await WithProtocol(async (scanner, target, reader, logical, _) =>
        {
            reader.Scenario = scenario;
            var installed = scenario == "installed" ? new FakeProgramInventory(target.Program) : new FakeProgramInventory();
            var review = await scanner.ScanAsync(target, installed, default);
            Assert.DoesNotContain(review.Items, item => item.RegistryInvestigation?.Path == logical);
            if (scenario == "machine-only")
                Assert.Contains(review.NonEligibleItems, item => item.RegistryInvestigation is
                    { ExclusiveProtocol: true, Scope.Machine: true } && item.Policy?.Reason == ResiduePolicyReason.Structural);
            Assert.NotNull(ReadValue(logical, "URL Protocol"));
        });
    }

    [HkcuKtmFact]
    public async Task RegistryCompletion_ProtocolReferenceAddedAfterBackupBlocksPublication()
    {
        await WithProtocol(async (scanner, target, reader, logical, _) =>
        {
            var item = TreeChoice(await scanner.ScanAsync(target, new FakeProgramInventory(), default), logical);
            var registry = new ResidueRegistryMutation(_env.Rules) { ProtocolReaderForTest = reader };
            var executor = ExecuteWith(registry);
            executor.AfterBackupForTest = () => reader.Scenario = "alternate-view";
            var report = await Execute(executor, scanner, new(target, item, true));
            Assert.False(report.IsFullSuccess);
            Assert.NotNull(ReadValue(logical, "URL Protocol"));
        });
    }

    private async Task WithProtocol(Func<PostUninstallResidues, PostUninstallTarget, ProtocolFixtureReader, string, string, Task> exercise,
        bool nativeReferences = false)
    {
        var assembly = typeof(InstalledProgram).Assembly.Location;
        var metadata = FileVersionInfo.GetVersionInfo(assembly);
        var product = Assert.IsType<string>(metadata.ProductName);
        var publisher = Assert.IsType<string>(metadata.CompanyName);
        var shortName = new string(product.Where(char.IsAsciiLetterOrDigit).ToArray()).ToLowerInvariant();
        var scheme = shortName + "-test-" + Guid.NewGuid().ToString("N");
        var logical = $@"SOFTWARE\Classes\{scheme}";
        var root = Directory.CreateDirectory(Path.Combine(_env.Local, "Programs", product)).FullName;
        var image = Path.Combine(root, product + ".exe");
        File.Copy(assembly, image);
        var program = new InstalledProgram
        {
            Name = product, Publisher = publisher, InstallLocation = root, DisplayIconRegistration = image,
            RegistryPath = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + scheme,
        };

        try
        {
            using (var marker = Registry.CurrentUser.CreateSubKey(logical))
            {
                marker.SetValue("", "URL:" + product);
                marker.SetValue("URL Protocol", "");
            }
            using (var command = Registry.CurrentUser.CreateSubKey(logical + @"\shell\open\command"))
                command.SetValue("", $"\"{image}\" \"%1\"");
            using (var icon = Registry.CurrentUser.CreateSubKey(logical + @"\DefaultIcon"))
                icon.SetValue("", $"\"{image}\",0");
            var reader = new ProtocolFixtureReader(logical, scheme);
            var scanner = new PostUninstallResidues(_env.Rules, new WindowsResidueRegistry(), null, _ => false,
                registryInvestigationReader: nativeReferences ? null : reader);
            var target = Assert.Single(await scanner.CaptureAsync([program], default));
            await exercise(scanner, target, reader, logical, scheme);
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(logical, throwOnMissingSubKey: false); }
    }

    private sealed class ProtocolFixtureReader(string logical, string scheme) : IRegistryInvestigationReader
    {
        private const string Classes = @"SOFTWARE\Classes";
        private readonly WindowsRegistryInvestigationReader _native = new();
        internal string? Scenario { get; set; }
        public bool HasAlternateView => true;
        public string? CurrentSid => _native.CurrentSid;
        public RegistryInvestigationRead ReadTreeNode(RegistryInvestigationScope scope, string path, Action checkpoint)
        {
            if (Scenario != "machine-only" || !scope.Machine) return _native.ReadTreeNode(scope, path, checkpoint);
            var read = _native.ReadTreeNode(scope with { Machine = false, Sid = CurrentSid }, path, checkpoint);
            return read.PhysicalPath is null ? read : read with { PhysicalPath = @"\REGISTRY\MACHINE\" + path };
        }
        public RegistryInvestigationRead Read(RegistryInvestigationScope scope, string path, bool children,
            Func<string, bool>? readValue, Action checkpoint)
        {
            checkpoint();
            if (Scenario == "incomplete" && scope.Machine && path == Classes)
                return new(Issue: RegistryInvestigationIssue.AccessDenied);
            if (Scenario == "alternate-view" && scope is { Machine: true, View: RegistryInvestigationView.Registry32 } && path == logical)
                return new(@"\REGISTRY\MACHINE\" + logical, 1, [], [], TotalValues: 0);
            if (Scenario == "machine-only" && scope.Machine &&
                path == @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList")
                return new("fixture profiles", 1, [CurrentSid!], [], TotalValues: 0);
            if (path == Classes)
            {
                var members = Scenario == "machine-only" ? scope.Machine ? new[] { scheme } : []
                    : scope.Machine ? Scenario == "file-extension" ? new[] { ".fixture" } : [] : [scheme];
                return new("fixture Classes", 1, members, [], TotalValues: 0);
            }
            if (Scenario == "file-extension" && scope.Machine && path == Classes + @"\.fixture")
                return new("fixture extension", 1, [], [new("", 1, [scheme])], TotalValues: 1);
            if (Scenario == "default" && !scope.Machine &&
                path == $@"SOFTWARE\Microsoft\Windows\Shell\Associations\UrlAssociations\{scheme}")
                return new("fixture default", 1, [], [], TotalValues: 0);
            if (!(path == logical || path.StartsWith(logical + @"\", StringComparison.OrdinalIgnoreCase)) ||
                scope.Machine != (Scenario == "machine-only")) return new(Issue: RegistryInvestigationIssue.Missing);
            if (!scope.Machine) return _native.Read(scope, path, children, readValue, checkpoint);
            var read = _native.Read(scope with { Machine = false, Sid = CurrentSid }, path, children, readValue, checkpoint);
            return read.PhysicalPath is null ? read : read with { PhysicalPath = @"\REGISTRY\MACHINE\" + path };
        }
    }

    private async Task WithRegistryCompletion(Func<PostUninstallResidues, PostUninstallTarget, string, string, string, Task> exercise,
        bool mixed = false, bool single = false)
    {
        const string product = "Registry Tree Fixture";
        var publisher = "WinCoreCompletion-" + Guid.NewGuid().ToString("N");
        var vendor = $@"SOFTWARE\{publisher}";
        var productKey = $@"{vendor}\{product}";
        var neighbor = vendor + @"\Other Product";
        var install = Directory.CreateDirectory(Path.Combine(_env.Local, "Programs", product)).FullName;
        var program = new InstalledProgram
        {
            Name = product, Publisher = publisher, InstallLocation = install,
            RegistryPath = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + publisher,
        };
        try
        {
            using (Registry.CurrentUser.CreateSubKey(productKey + @"\Deep\A\B\C\D\Empty")) { }
            using (var key = Registry.CurrentUser.CreateSubKey(productKey))
            {
                key.SetValue("Number", 31);
                key.SetValue("", new byte[] { 4, 0, 7 });
            }
            using (var key = Registry.CurrentUser.CreateSubKey(productKey + @"\Deep"))
                key.SetValue("Panels", new[] { "Editor", "Stage" }, RegistryValueKind.MultiString);
            using (var key = Registry.CurrentUser.CreateSubKey(neighbor)) key.SetValue("Canary", "neighbor");
            if (mixed)
                using (var key = Registry.CurrentUser.CreateSubKey(productKey + @"\Mixed"))
                    key.SetValue("AppPath", @"D:\Another\Product.exe");
            if (single)
                using (var key = Registry.CurrentUser.CreateSubKey(productKey + @"\Single"))
                    key.SetValue("InstallPath", install);
            var scanner = new PostUninstallResidues(_env.Rules, new WindowsResidueRegistry(), null, _ => false,
                registryInvestigationReader: new ConfigurationFixtureReader(vendor));
            var target = Assert.Single(await scanner.CaptureAsync([program], default));
            await exercise(scanner, target, install, productKey, neighbor);
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(vendor, throwOnMissingSubKey: false); }
    }

    private static ResidueItem TreeChoice(PostUninstallReview review, string path) =>
        Assert.Single(review.Items, item => item.RegistryInvestigation is { TreeProof: not null } finding && finding.Path == path);

    private Task<ResidueCleanupReport> Execute(SelectiveResidueExecution executor, PostUninstallResidues scanner,
        ReviewedResidueSelection choice, CancellationToken token = default) =>
        executor.ExecuteAsync([choice], (target, ct) => scanner.ScanAsync(target, new FakeProgramInventory(), ct),
            NoLegacy, _ => { }, token);

    private SelectiveResidueExecution ExecuteWith(ResidueRegistryMutation mutation) =>
        new(Journal, _env.Rules, mutation, _history, (_, _) => true);

    private static byte[] ReadAcl(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path)!;
        return key.GetAccessControl().GetSecurityDescriptorBinaryForm();
    }

    private static void SetLowIntegrityLabel(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path, RegistryKeyPermissionCheck.ReadWriteSubTree,
            RegistryRights.ReadKey | RegistryRights.TakeOwnership)!;
        var security = new RawSecurityDescriptor("S:(ML;;NW;;;LW)");
        var bytes = new byte[security.BinaryLength];
        security.GetBinaryForm(bytes, 0);
        const int labelSecurityInformation = 0x10;
        Assert.Equal(0, RegSetKeySecurity(key.Handle, labelSecurityInformation, bytes));
    }

    [DllImport("advapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegSetKeySecurity(SafeRegistryHandle key, int securityInformation, byte[] security);

    private static object? ReadValue(string path, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(name);
    }
}
