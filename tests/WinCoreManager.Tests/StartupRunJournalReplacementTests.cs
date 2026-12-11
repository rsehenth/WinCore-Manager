using System.ComponentModel;
using System.IO;
using System.Text;
using Microsoft.Win32;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Tests;

public sealed class StartupRunJournalReplacementTests
{
    [Theory]
    [InlineData(true, "conflict")]
    [InlineData(false, "conflict")]
    [InlineData(true, "cancel")]
    [InlineData(false, "cancel")]
    [InlineData(true, "registry-failure")]
    [InlineData(false, "registry-failure")]
    [InlineData(true, "prepare-failure")]
    [InlineData(false, "prepare-failure")]
    [InlineData(true, "unconfirmed")]
    [InlineData(false, "unconfirmed")]
    [InlineData(true, "interrupted-after-write")]
    [InlineData(false, "interrupted-after-write")]
    [InlineData(true, "promotion-failure")]
    [InlineData(false, "promotion-failure")]
    [InlineData(true, "applied")]
    [InlineData(false, "applied")]
    public void Replacing_an_approval_journal_keeps_the_original_until_confirmation(bool enable, string scenario)
    {
        var directory = Directory.CreateTempSubdirectory("wcm-run-journal-");
        try
        {
            var executable = Path.Combine(directory.FullName, "FixtureRunApp.exe");
            File.WriteAllText(executable, "fixture");
            var value = new StartupRunValue("FixtureRunApp", 1, Encoding.Unicode.GetBytes($"\"{executable}\"\0"));
            var registry = new FixtureRegistry(value)
            {
                Approval = enable ? [6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0] : StartupApproval.CreateDisabledBytes(),
            };
            var backupPath = Path.Combine(directory.FullName, "backups");
            var backups = new StartupRunBackups(backupPath);
            var products = new FixtureProducts();
            var source = new StartupRunSource(registry, registry, products, new StartupPolicy(products), backups);
            Assert.Equal(StartupChangeStatus.Applied, source.SetEnabled(Read(source), !enable, default).Status);
            var old = backups.Read([])[value.Name]!;
            var oldFingerprint = old.Fingerprint();
            var journalPath = Assert.Single(Directory.GetFiles(backupPath, "*.json"));

            var external = registry.Approval.ToArray();
            external[0] = enable ? (byte)7 : (byte)6;
            registry.Approval = external.ToArray();
            using var cancel = new CancellationTokenSource();
            using var preparationLock = scenario == "prepare-failure"
                ? File.Open(journalPath, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
            FileStream? promotionLock = null;
            var calls = 0;
            registry.Compare = after =>
            {
                calls++;
                Assert.Equal(oldFingerprint, backups.Read([])[value.Name]!.Fingerprint());
                switch (scenario)
                {
                    case "conflict":
                        registry.Approval[^1] ^= 1;
                        return false;
                    case "cancel":
                        cancel.Cancel();
                        cancel.Token.ThrowIfCancellationRequested();
                        return false;
                    case "registry-failure":
                        throw new UnauthorizedAccessException("fixture");
                    case "promotion-failure":
                        promotionLock = File.Open(journalPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                        break;
                }
                registry.Approval = after.ToArray();
                if (scenario == "unconfirmed") registry.Approval[^1] ^= 1;
                if (scenario == "interrupted-after-write") throw new StartupRunCommitException(new IOException("fixture"));
                return true;
            };

            try
            {
                var entry = Read(source);
                switch (scenario)
                {
                    case "cancel":
                        Assert.Throws<OperationCanceledException>(() => source.SetEnabled(entry, enable, cancel.Token));
                        break;
                    case "registry-failure":
                        Assert.Throws<UnauthorizedAccessException>(() => source.SetEnabled(entry, enable, cancel.Token));
                        break;
                    case "prepare-failure":
                        Assert.Throws<Win32Exception>(() => source.SetEnabled(entry, enable, cancel.Token));
                        break;
                    default:
                        var expected = scenario switch
                        {
                            "conflict" => StartupChangeStatus.Conflict,
                            "applied" => StartupChangeStatus.Applied,
                            _ => StartupChangeStatus.Unconfirmed,
                        };
                        Assert.Equal(expected, source.SetEnabled(entry, enable, cancel.Token).Status);
                        break;
                }

                Assert.Equal(scenario == "prepare-failure" ? 0 : 1, calls);
                var saved = backups.Read([])[value.Name]!;
                if (scenario != "applied")
                    Assert.Equal(oldFingerprint, saved.Fingerprint());
                else
                    Assert.NotEqual(oldFingerprint, saved.Fingerprint());
                if (scenario is "cancel" or "registry-failure" or "prepare-failure")
                    Assert.Equal(external, registry.Approval);
            }
            finally { promotionLock?.Dispose(); }

            if (scenario is "interrupted-after-write" or "promotion-failure" or "applied")
            {
                // A fresh store and reader must select the pending candidate only when the new
                // approval was observed. Reversing then restores the external 06/07 bytes.
                registry.Compare = null;
                var reopened = new StartupRunSource(registry, registry, products, new StartupPolicy(products),
                    new StartupRunBackups(backupPath));
                Assert.Equal(StartupChangeStatus.Applied, reopened.SetEnabled(Read(reopened), !enable, default).Status);
                Assert.Equal(external, registry.Approval);
                Assert.Empty(backups.Read([]));
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    private static StartupEntry Read(StartupRunSource source)
    {
        var rows = new List<StartupEntry>();
        source.Read(rows, [], default);
        return Assert.Single(rows);
    }

    private sealed class FixtureProducts : IStartupProductReader
    {
        public StartupProduct? Read(string? path) => null;
        public string? VerifiedPublisher(string path) => null;
    }

    private sealed class FixtureRegistry(StartupRunValue value) : IStartupRunRegistry, IStartupRegistry
    {
        internal byte[] Approval { get; set; } = [];
        internal Func<byte[], bool>? Compare { get; set; }
        public bool HasSeparateMachineViews => false;
        public bool SupportsApprovalChanges => true;
        public string? WriteRestriction() => null;
        public IReadOnlyList<StartupRunValue> Read() => [value];
        public IReadOnlyDictionary<string, object> Read(RegistryHive hive, RegistryView view, string path) =>
            new Dictionary<string, object> { [value.Name] = Approval };
        public bool CompareApproval(StartupRunValue expected, RegistryHive hive, byte[]? before, byte[]? after, CancellationToken token)
        {
            if (Compare is not null) return Compare(after!);
            Approval = after!.ToArray();
            return true;
        }
        public bool CompareExchange(string name, StartupRunValue? expected, StartupRunValue? replacement,
            string approval, CancellationToken token) => throw new InvalidOperationException();
    }
}
