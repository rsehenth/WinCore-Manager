using System.Security.Principal;
using WinCore.SensorClient;
using WinCore.SensorContracts;

namespace WinCore.SensorSetup;

internal enum SetupOperation { Install, Repair, Remove }

internal interface ISensorInstallation
{
    InstallRecord? ReadRecord();
    void WriteRecord(InstallRecord? record);
    bool CanManage(InstallRecord? record);
    bool IsCurrent(InstallRecord record);
    void Stage();
    void Quiesce();
    void ReplacePayload();
    void Configure(SecurityIdentifier user);
    void Remove();
}

internal sealed class InstallTransaction(ISensorInstallation installation, Version version)
{
    internal SensorSetupExit Run(SetupOperation operation, SecurityIdentifier user)
    {
        var existing = installation.ReadRecord();
        if (existing is not null && existing.User != user || !installation.CanManage(existing))
            return SensorSetupExit.Untrusted;
        if (existing is not null && existing.Version > version)
            return SensorSetupExit.Incompatible;

        if (operation == SetupOperation.Remove)
        {
            if (existing is not null) installation.WriteRecord(existing with { Committed = false });
            installation.Quiesce();
            installation.Remove();
            installation.WriteRecord(null);
            return SensorSetupExit.Applied;
        }

        if (operation == SetupOperation.Install && existing is { Committed: true } &&
            existing.Version == version && installation.IsCurrent(existing))
            return SensorSetupExit.Applied;

        // Authenticate the entire incoming package before interrupting an existing installation.
        installation.Stage();
        var pending = new InstallRecord(version, user, false);
        installation.WriteRecord(pending);
        installation.Quiesce();
        installation.ReplacePayload();
        installation.Configure(user);
        if (!installation.IsCurrent(pending)) return SensorSetupExit.Failed;
        installation.WriteRecord(pending with { Committed = true });
        return SensorSetupExit.Applied;
    }
}
