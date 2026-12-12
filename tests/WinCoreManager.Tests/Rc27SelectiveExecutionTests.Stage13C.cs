using System.IO;
using System.Security.AccessControl;
using Microsoft.Win32;
using WinCoreManager.Models;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

public sealed partial class Rc27SelectiveExecutionTests
{
    [Fact]
    public Task Stage13C_DedicatedConfigurationBacksUpEmptyAndNativeLeavesWithoutKtm() =>
        CheckDedicatedConfiguration(availableKtm: false);

    [HkcuKtmFact]
    public Task Stage13C_DedicatedConfigurationRoundTripsEmptyAndNativeLeavesWithKtm() =>
        CheckDedicatedConfiguration(availableKtm: true);

    private async Task CheckDedicatedConfiguration(bool availableKtm)
    {
        const string product = "Fixture Studio";
        var publisher = "WinCoreStage13C-" + Guid.NewGuid().ToString("N");
        var vendor = $@"SOFTWARE\{publisher}";
        var configuration = $@"{vendor}\{product}";
        var empty = configuration + @"\Empty";
        var typed = configuration + @"\Preferences";
        var foreign = configuration + @"\Foreign";
        var sensitive = configuration + @"\Private";
        var changed = configuration + @"\Changed";
        var single = configuration + @"\LastValue";
        var neighbor = vendor + @"\Neighbor Studio";
        var runtime = Directory.CreateDirectory(Path.Combine(_env.Local, product));
        var program = new InstalledProgram
        {
            Name = product, Publisher = publisher, InstallLocation = runtime.FullName,
            RegistryPath = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + publisher,
        };
        var registry = new ResidueRegistryMutation(_env.Rules)
        {
            KtmUnavailableForTest = _ => !availableKtm,
        };
        var reader = new WindowsResidueRegistry();
        var scanner = new PostUninstallResidues(_env.Rules, reader, null, _ => false,
            registryInvestigationReader: new ConfigurationFixtureReader(vendor));
        var inventory = new FakeProgramInventory(new InstalledProgram { Name = "Neighbor Studio", Publisher = publisher });
        var native = new (string Name, object Value, RegistryValueKind Kind)[]
        {
            ("Mode", "minimal", RegistryValueKind.String),
            ("Enabled", 1, RegistryValueKind.DWord), ("Counter", 123L, RegistryValueKind.QWord),
            ("Theme", new byte[] { 0, 8, 255 }, RegistryValueKind.Binary),
            ("Panels", new[] { "Main", "Preview" }, RegistryValueKind.MultiString),
            ("Flags", new byte[] { 3, 0, 7 }, RegistryValueKind.None),
        };
        try
        {
            using (Registry.CurrentUser.CreateSubKey(empty)) { }
            using (Registry.CurrentUser.CreateSubKey(neighbor)) { }
            using (var leaf = Registry.CurrentUser.CreateSubKey(single)) leaf.SetValue("Mode", "single");
            using (var leaf = Registry.CurrentUser.CreateSubKey(foreign)) leaf.SetValue("AppPath", @"D:\Neighbor\other.exe");
            using (var leaf = Registry.CurrentUser.CreateSubKey(sensitive)) leaf.SetValue("Password", "fixture-canary");
            using (var leaf = Registry.CurrentUser.CreateSubKey(changed)) leaf.SetValue("Mode", "old");
            using (var leaf = Registry.CurrentUser.CreateSubKey(typed))
            {
                foreach (var value in native) leaf.SetValue(value.Name, value.Value, value.Kind);
            }
            var security = new Dictionary<string, byte[]>();
            foreach (var path in new[] { empty, typed, single })
            {
                using var leaf = Registry.CurrentUser.OpenSubKey(path)!;
                security.Add(path, leaf.GetAccessControl().GetSecurityDescriptorBinaryForm());
            }

            var target = Assert.Single(await scanner.CaptureAsync([program], default));
            using (var leaf = Registry.CurrentUser.OpenSubKey(changed, writable: true)!) leaf.SetValue("Mode", "new");
            var review = await scanner.ScanAsync(target, inventory, default);
            var configurations = review.Items.Where(item => item.RegistryInvestigation?.ValueName is null && item.IsRegistry).ToArray();
            Assert.Equal(new[] { empty, single, typed }, configurations.Select(item => item.RegistryInvestigation!.Path).Order());
            Assert.All(configurations, item => Assert.True(item.Policy?.RequiresAdditionalConsent));
            Assert.DoesNotContain(review.Items, item => item.RegistryInvestigation?.Path is { } path &&
                new[] { vendor, configuration, changed, neighbor, sensitive, foreign }.Contains(path, StringComparer.OrdinalIgnoreCase));

            SelectiveResidueExecution Executor() => new(Journal, _env.Rules, registry, _history, (_, _) => true);
            Task<PostUninstallReview> Revalidate(PostUninstallTarget sameTarget, CancellationToken token) =>
                scanner.ScanAsync(sameTarget, inventory, token);

            var denied = new ReviewedResidueSelection(target, configurations[0], false);
            Assert.Equal(1, (await Executor().ExecuteAsync([denied], Revalidate, NoLegacy, _ => { }, default)).SkippedCount);
            using (var preserved = Registry.CurrentUser.OpenSubKey(configurations[0].RegistryInvestigation!.Path))
                Assert.NotNull(preserved);

            foreach (var item in configurations)
            {
                var choice = new ReviewedResidueSelection(target, item, true);
                var result = await Executor().ExecuteAsync([choice], Revalidate, NoLegacy, _ => { }, default);
                var path = item.RegistryInvestigation!.Path;
                if (!availableKtm)
                {
                    Assert.Equal(1, result.SkippedCount);
                    var receiptId = Assert.IsType<Guid>(Assert.Single(result.Results).QuarantineEntryId);
                    var blocked = Assert.Single(Executor().GetReceipts(), receipt => receipt.Id == receiptId);
                    Assert.Equal(SelectiveResidueState.Blocked, blocked.State);
                    var backup = Assert.IsType<SelectiveRegistryBackup>(SelectiveResidueExecution.ReadRegistryBackup(Journal, blocked));
                    using var key = Registry.CurrentUser.OpenSubKey(path)!;
                    Assert.Equal(key.GetValueNames().Order(), backup.Values.Select(value => value.Name).Order());
                    continue;
                }
                Assert.True(result.IsFullSuccess, string.Join(" | ", result.Results.Select(item => item.Message)));
                Assert.Null(Registry.CurrentUser.OpenSubKey(path));
                var receipt = Assert.Single(Executor().GetReceipts(), receipt => receipt.State == SelectiveResidueState.Removed);
                Assert.False(receipt.RegistryRenamed);
                var restored = Executor().Restore(receipt.Id, default);
                Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
            }

            foreach (var (path, acl) in security)
            {
                using var leaf = Registry.CurrentUser.OpenSubKey(path)!;
                Assert.Equal(acl, leaf.GetAccessControl().GetSecurityDescriptorBinaryForm());
            }
            using (var leaf = Registry.CurrentUser.OpenSubKey(empty)!) Assert.Empty(leaf.GetValueNames());
            using (var leaf = Registry.CurrentUser.OpenSubKey(single)!) Assert.Equal("single", leaf.GetValue("Mode"));
            using (var leaf = Registry.CurrentUser.OpenSubKey(typed)!)
                foreach (var value in native)
                {
                    Assert.Equal(value.Kind, leaf.GetValueKind(value.Name));
                    Assert.Equal(value.Value, leaf.GetValue(value.Name));
                }
            using (var leaf = Registry.CurrentUser.OpenSubKey(changed)!) Assert.Equal("new", leaf.GetValue("Mode"));
            using (var leaf = Registry.CurrentUser.OpenSubKey(sensitive)!) Assert.Equal("fixture-canary", leaf.GetValue("Password"));
            using (var leaf = Registry.CurrentUser.OpenSubKey(neighbor)!) Assert.Empty(leaf.GetValueNames());
            using (var leaf = Registry.CurrentUser.OpenSubKey(foreign)!) Assert.Equal(@"D:\Neighbor\other.exe", leaf.GetValue("AppPath"));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(vendor, throwOnMissingSubKey: false); }
    }

    [Fact]
    public async Task Stage13C_DeepOwnedTreeRevalidatesRemovesAndRecovers()
    {
        const string product = "Electron residue fixture";
        var root = Directory.CreateDirectory(Path.Combine(_env.Local, "Programs", product)).FullName;
        var cache = root;
        for (var index = 0; index < 12; index++)
            cache = Directory.CreateDirectory(Path.Combine(cache, $"layer{index}")).FullName;
        var log = Path.Combine(cache, "session.log");
        File.WriteAllText(log, "private fixture");
        var program = new InstalledProgram
        {
            Name = product, InstallLocation = root,
            RegistryPath = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\WinCoreStage13CFictionalElectron",
        };
        using var registry = new FakeResidueRegistryReader();
        var scanner = new PostUninstallResidues(_env.Rules, registry, null, _ => false);
        var inventory = new FakeProgramInventory();
        var target = Assert.Single(await scanner.CaptureAsync([program], default));
        var shallow = await scanner.ScanAsync(target, inventory, default);
        var partial = Assert.Single(shallow.NonEligibleItems, item => item.Location == root);
        var focusedTarget = target with
        {
            InvestigationFocus = new(root, partial.Investigation!.DirectoryIdentity!.Value),
        };
        var focused = await scanner.ScanAsync(focusedTarget, inventory, default);
        var folder = Assert.Single(focused.Items, item => item.Location == root);
        Assert.True(folder.Policy?.RequiresAdditionalConsent);

        var runner = Executor();
        var choice = new ReviewedResidueSelection(focusedTarget, folder, true);
        var result = await runner.ExecuteAsync([choice],
            (current, token) => scanner.ScanAsync(current, inventory, token), NoLegacy, _ => { }, default);
        Assert.True(result.IsFullSuccess, string.Join(" | ", result.Results.Select(item => item.Message)));
        Assert.False(Directory.Exists(root));
        var record = Assert.Single(runner.GetReceipts(), receipt => receipt.Tree);
        Assert.Equal(14, runner.GetReceipts(includeTreeMembers: true).Count(receipt => receipt.TreeId == record.Id));
        var restored = runner.Restore(record.Id, default);
        Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
        Assert.Equal("private fixture", File.ReadAllText(log));
    }

    [Fact]
    public async Task Stage13C_ProductBinaryBackupNeedsConsentAndRecoversWithoutTouchingPersonalBackup()
    {
        var image = typeof(InstalledProgram).Assembly.Location;
        var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(image);
        var product = Assert.IsType<string>(info.ProductName);
        var publisher = Assert.IsType<string>(info.CompanyName);
        var original = Assert.IsType<string>(info.OriginalFilename);
        var root = Directory.CreateDirectory(Path.Combine(_env.Local, "Programs", product)).FullName;
        var backupFolder = Directory.CreateDirectory(Path.Combine(root, "backups")).FullName;
        var owned = Path.Combine(backupFolder, original + ".bak");
        var userData = Path.Combine(backupFolder, "settings.json.bak");
        File.Copy(image, owned);
        File.WriteAllText(userData, "personal fixture");
        var program = new InstalledProgram
        {
            Name = product, Publisher = publisher, InstallLocation = root,
            RegistryPath = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\WinCoreStage13CFictionalBackup",
        };
        using var registry = new FakeResidueRegistryReader();
        var scanner = new PostUninstallResidues(_env.Rules, registry, null, _ => false);
        var inventory = new FakeProgramInventory();
        var target = Assert.Single(await scanner.CaptureAsync([program], default));
        var review = await scanner.ScanAsync(target, inventory, default);
        var item = Assert.Single(review.Items, item => item.Location == owned);
        Assert.True(item.Policy?.RequiresAdditionalConsent);
        Assert.Contains(review.NonEligibleItems, item => item.Location == userData && item.Policy?.Reason == ResiduePolicyReason.Personal);
        Assert.Contains(review.NonEligibleItems, item => item.Location == backupFolder && item.Policy?.Reason == ResiduePolicyReason.Mixed);

        var runner = Executor();
        Task<PostUninstallReview> Revalidate(PostUninstallTarget current, CancellationToken token) =>
            scanner.ScanAsync(current, inventory, token);
        var choice = new ReviewedResidueSelection(target, item, false);
        var refused = await runner.ExecuteAsync([choice], Revalidate, NoLegacy, _ => { }, default);
        Assert.Equal(1, refused.SkippedCount);
        Assert.True(File.Exists(owned));
        var removed = await runner.ExecuteAsync([choice with { ConsentGranted = true }], Revalidate, NoLegacy, _ => { }, default);
        Assert.True(removed.IsFullSuccess, string.Join(" | ", removed.Results.Select(item => item.Message)));
        Assert.False(File.Exists(owned));
        var receipt = Assert.Single(runner.GetReceipts(), receipt => receipt.State == SelectiveResidueState.Removed);
        var restored = runner.Restore(receipt.Id, default);
        Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
        Assert.True(File.ReadAllBytes(image).AsSpan().SequenceEqual(File.ReadAllBytes(owned)));
        Assert.Equal("personal fixture", File.ReadAllText(userData));
    }

    private sealed class ConfigurationFixtureReader(string vendor) : IRegistryInvestigationReader
    {
        private readonly WindowsRegistryInvestigationReader _native = new();
        public bool HasAlternateView => _native.HasAlternateView;
        public string? CurrentSid => _native.CurrentSid;
        public RegistryInvestigationRead Read(RegistryInvestigationScope scope, string path, bool children,
            Func<string, bool>? readValue, Action checkpoint) =>
            !scope.Machine && (path == vendor || path.StartsWith(vendor + @"\", StringComparison.OrdinalIgnoreCase))
                ? _native.Read(scope, path, children, readValue, checkpoint)
                : new(Issue: RegistryInvestigationIssue.Missing);
        public RegistryInvestigationRead ReadConfigurationLeaf(RegistryInvestigationScope scope, string path, Action checkpoint) =>
            _native.ReadConfigurationLeaf(scope, path, checkpoint);
        public RegistryInvestigationRead ReadTreeNode(RegistryInvestigationScope scope, string path, Action checkpoint) =>
            _native.ReadTreeNode(scope, path, checkpoint);
    }
}
