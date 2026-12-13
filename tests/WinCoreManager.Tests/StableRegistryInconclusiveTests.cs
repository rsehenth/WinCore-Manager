using System.IO;
using Microsoft.Win32;
using WinCoreManager.Models;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

// Stable Etapa 09B (M-03): an inconclusive HKCU value end to end through consent, revalidation, KTM, backup and recovery.
public sealed partial class Rc27SelectiveExecutionTests
{
    [Fact]
    public async Task StableRegistryInconclusive_RequiresIndividualConsentAndRefusalPreservesTheValue()
    {
        await WithInconclusiveRegistryValue(async (scanner, target, install, path, value) =>
        {
            var decision = value.Policy!;
            Assert.Equal((ResiduePolicyClass.Inconclusive, ResiduePolicyReason.PlausibleRegistry, ResidueOwnership.Unknown),
                (decision.Classification, decision.Reason, decision.Ownership));
            Assert.True(decision.RequiresAdditionalConsent);
            Assert.False(decision.CanSelectInBulk);

            var consent = new ResidueConsentSession();
            Assert.False(consent.Grant(value));
            Assert.False(consent.Authorizes(value, value));
            var refused = await Execute(Executor(), scanner, new(target, value, consent.Authorizes(value, value)));
            Assert.Equal(1, refused.SkippedCount);
            Assert.Equal(install, ReadValue(path, "InstallPath"));
            var refusal = Assert.Single(Executor().GetReceipts());
            Assert.Equal((SelectiveResidueState.Blocked, false, null), (refusal.State, refusal.AdditionalConsent, refusal.Integrity));
            Assert.Equal(ResidueCleanupItemOutcome.SkippedInvalid, Assert.Single(refused.Results).Outcome);

            Assert.True(consent.Grant(value, additionalConsent: true));
            Assert.True(consent.Authorizes(value, value));
            consent.Revoke(value);
            Assert.False(consent.Authorizes(value, value));
        });
    }

    [Fact]
    public async Task StableRegistryInconclusive_WithoutKtmKeepsTheOriginAndAVerifiedBackupReceipt()
    {
        await WithInconclusiveRegistryValue(async (scanner, target, install, path, value) =>
        {
            var registry = new ResidueRegistryMutation(_env.Rules) { KtmUnavailableForTest = _ => true };
            var executor = ExecuteWith(registry);
            var report = await Execute(executor, scanner, new(target, value, true));
            Assert.Equal(1, report.SkippedCount);
            Assert.False(report.IsFullSuccess);
            Assert.Equal(install, ReadValue(path, "InstallPath"));
            var receipt = Assert.Single(executor.GetReceipts());
            Assert.True(receipt.AdditionalConsent);
            // Nothing moved, so there is nothing to back up: the origin itself is the preserved copy (RC.27 15B contract).
            Assert.Equal((SelectiveResidueState.Blocked, false, null), (receipt.State, receipt.RegistryRenamed, receipt.Integrity));
            Assert.Contains("6801", receipt.Message);
            Assert.Equal(QuarantineRestoreStatus.Failed, executor.Restore(receipt.Id, default).Status);
            Assert.Equal(install, ReadValue(path, "InstallPath"));
        });
    }

    [Fact]
    public async Task StableRegistryInconclusive_ChangeBetweenSelectionAndExecutionIsPreserved()
    {
        await WithInconclusiveRegistryValue(async (scanner, target, _, path, value) =>
        {
            using (var key = Registry.CurrentUser.OpenSubKey(path, writable: true)!)
                key.SetValue("InstallPath", @"C:\Changed\After\Review");
            var executor = Executor();
            var report = await Execute(executor, scanner, new(target, value, true));
            Assert.Equal(1, report.SkippedCount);
            Assert.Equal(@"C:\Changed\After\Review", ReadValue(path, "InstallPath"));
            Assert.DoesNotContain(executor.GetReceipts(), receipt => receipt.State == SelectiveResidueState.Removed);
        });
    }

    [HkcuKtmFact]
    public async Task StableRegistryInconclusive_WithKtmRemovesBacksUpAndRestoresAfterConsent()
    {
        await WithInconclusiveRegistryValue(async (scanner, target, install, path, value) =>
        {
            var executor = Executor();
            var removed = await Execute(executor, scanner, new(target, value, true));
            Assert.True(removed.IsFullSuccess, string.Join(" | ", removed.Results.Select(result => result.Message)));
            using (var key = Registry.CurrentUser.OpenSubKey(path)!) Assert.DoesNotContain("InstallPath", key.GetValueNames());
            var receipt = Assert.Single(executor.GetReceipts());
            Assert.Equal(SelectiveResidueState.Removed, receipt.State);
            Assert.True(receipt.AdditionalConsent);
            Assert.NotNull(SelectiveResidueExecution.ReadRegistryBackup(Journal, receipt));
            Assert.Equal(QuarantineRestoreStatus.Restored, executor.Restore(receipt.Id, default).Status);
            Assert.Equal(install, ReadValue(path, "InstallPath"));
        });
    }

    /// <summary>The installation folder disappears before review, so the value keeps only a plausible association.</summary>
    private Task WithInconclusiveRegistryValue(
        Func<PostUninstallResidues, PostUninstallTarget, string, string, ResidueItem, Task> exercise) =>
        WithRegistryCompletion(async (scanner, target, install, productKey, _) =>
        {
            Directory.Delete(install, recursive: true);
            var path = productKey + @"\Single";
            var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            var value = Assert.Single(review.Items, item => item.RegistryInvestigation?.Path == path && item.ValueName == "InstallPath");
            Assert.DoesNotContain(review.Items, item => item.IsRegistry && item.Policy?.CanSelect == true && item != value);
            await exercise(scanner, target, install, path, value);
        }, single: true);
}
