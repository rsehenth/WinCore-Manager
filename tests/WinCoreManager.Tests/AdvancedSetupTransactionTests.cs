using System.Security.AccessControl;
using System.Security.Principal;
using WinCore.SensorClient;
using WinCore.SensorContracts;
using WinCore.SensorSetup;
using Xunit;

namespace WinCoreManager.Tests;

public sealed class AdvancedSetupTransactionTests
{
    private static readonly SecurityIdentifier User = new("S-1-5-21-1-2-3-1001");
    private static readonly SecurityIdentifier OtherUser = new("S-1-5-21-1-2-3-1002");
    private static readonly Version Version = Version.Parse(SensorProtocol.HostVersion);

    [Theory]
    [InlineData("Stage")]
    [InlineData("Quiesce")]
    [InlineData("ReplacePayload")]
    [InlineData("Configure")]
    [InlineData("Verify")]
    [InlineData("Commit")]
    public void Interrupted_installation_does_not_commit_and_repair_recovers(string point)
    {
        var installation = new SimulatedInstallation { InterruptAt = point };
        var transaction = new InstallTransaction(installation, Version);
        Assert.Throws<IOException>(() => transaction.Run(SetupOperation.Install, User));
        Assert.False(installation.Record?.Committed ?? false);

        Assert.Equal(SensorSetupExit.Applied, transaction.Run(SetupOperation.Repair, User));
        Assert.True(installation.Record!.Committed);
        Assert.True(installation.Payload);
        Assert.True(installation.Service);
        var mutations = installation.Mutations;
        Assert.Equal(SensorSetupExit.Applied, transaction.Run(SetupOperation.Install, User));
        Assert.Equal(mutations, installation.Mutations);

        Assert.Equal(SensorSetupExit.Applied, transaction.Run(SetupOperation.Remove, User));
        Assert.Equal(SensorSetupExit.Applied, transaction.Run(SetupOperation.Remove, User));
        Assert.Null(installation.Record);
        Assert.False(installation.Payload);
        Assert.False(installation.Service);
    }

    [Fact]
    public void A_rejected_payload_leaves_the_previous_installation_in_service()
    {
        var installation = new SimulatedInstallation { InterruptAt = "Stage", Record = new(new(0, 2, 0), User, true), Payload = true, Service = true };
        var transaction = new InstallTransaction(installation, Version);
        Assert.Throws<IOException>(() => transaction.Run(SetupOperation.Repair, User));
        Assert.True(installation.Record!.Committed);
        Assert.Equal(new Version(0, 2, 0), installation.Record.Version);
        Assert.True(installation.Payload);
        Assert.True(installation.Service);
    }

    [Fact]
    public void Interrupted_removal_leaves_a_pending_record_and_retry_finishes_it()
    {
        var installation = new SimulatedInstallation { Record = new(Version, User, true), Service = true, Payload = true, InterruptAt = "Remove" };
        var transaction = new InstallTransaction(installation, Version);
        Assert.Throws<IOException>(() => transaction.Run(SetupOperation.Remove, User));
        Assert.False(installation.Record!.Committed);
        Assert.Equal(SensorSetupExit.Applied, transaction.Run(SetupOperation.Remove, User));
        Assert.Null(installation.Record);
        Assert.False(installation.Service);
        Assert.False(installation.Payload);
    }

    [Fact]
    public void Downgrade_other_profiles_and_foreign_service_are_rejected_before_mutation()
    {
        var installation = new SimulatedInstallation { Record = new(new(9, 0, 0), User, true) };
        var transaction = new InstallTransaction(installation, Version);
        Assert.Equal(SensorSetupExit.Incompatible, transaction.Run(SetupOperation.Repair, User));
        Assert.Equal(SensorSetupExit.Untrusted, transaction.Run(SetupOperation.Remove, OtherUser));
        installation.Record = null;
        installation.ForeignService = true;
        Assert.Equal(SensorSetupExit.Untrusted, transaction.Run(SetupOperation.Install, User));
        Assert.Equal(0, installation.Mutations);
    }

    [Fact]
    public void Service_acl_exposes_only_start_and_read_to_the_explicit_user()
    {
        var descriptor = new RawSecurityDescriptor(SensorServiceLayout.ServiceSecurity(User));
        var grants = descriptor.DiscretionaryAcl!.Cast<CommonAce>()
            .Where(ace => ace.AceQualifier == AceQualifier.AccessAllowed).ToArray();
        var caller = Assert.Single(grants, ace => ace.SecurityIdentifier == User);
        Assert.Equal(0x00020015, caller.AccessMask);
        Assert.All(grants, ace => Assert.True(ace.SecurityIdentifier == User ||
            ace.SecurityIdentifier.Value is "S-1-5-18" or "S-1-5-32-544"));
        Assert.Contains(descriptor.DiscretionaryAcl!.Cast<CommonAce>(), ace =>
            ace.AceQualifier == AceQualifier.AccessDenied && ace.SecurityIdentifier.Value == "S-1-5-2");
        Assert.False(AdvancedSetupPolicy.AdministrativeEnabled);
    }

    [Theory]
    [InlineData("ready|0.3.0|S-1-5-21-1-2-3-1001")]
    [InlineData("pending|0.3.0|S-1-12-1-1-2-3-1001")]
    public void Record_round_trips_a_single_user_and_exact_version(string text) =>
        Assert.Equal(text, InstallRecord.Parse(text).ToString());

    [Theory]
    [InlineData("ready|0.3.0|S-1-5-32-544")]
    [InlineData("ready|0.3.0|S-1-5-21-1-2-3-1001)(A;;GA;;;WD")]
    [InlineData("ready|0.3.0.0|S-1-5-21-1-2-3-1001")]
    public void Record_rejects_groups_malformed_sid_and_unsupported_shapes(string text) =>
        Assert.Throws<InvalidDataException>(() => InstallRecord.Parse(text));

    private sealed class SimulatedInstallation : ISensorInstallation
    {
        internal InstallRecord? Record { get; set; }
        internal string? InterruptAt { get; set; }
        internal bool ForeignService { get; set; }
        internal bool Payload { get; set; }
        internal bool Service { get; set; }
        internal int Mutations { get; private set; }

        public InstallRecord? ReadRecord() => Record;
        public bool CanManage(InstallRecord? record) => !ForeignService;
        public bool IsCurrent(InstallRecord record) { FailAt("Verify"); return Payload && Service; }
        public void WriteRecord(InstallRecord? record) { FailAt(record is { Committed: true } ? "Commit" : "Pending"); Record = record; Mutations++; }
        public void Stage() { FailAt("Stage"); Mutations++; }
        public void Quiesce() { FailAt("Quiesce"); Service = false; Mutations++; }
        public void ReplacePayload() { FailAt("ReplacePayload"); Payload = true; Mutations++; }
        public void Configure(SecurityIdentifier user) { FailAt("Configure"); Service = true; Mutations++; }
        public void Remove() { FailAt("Remove"); Service = Payload = false; Mutations++; }

        private void FailAt(string stage)
        {
            if (stage != InterruptAt) return;
            InterruptAt = null;
            throw new IOException("Simulated interruption at " + stage);
        }
    }
}
