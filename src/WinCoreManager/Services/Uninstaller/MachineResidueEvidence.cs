using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

/// <summary>
/// Administrator-only record that an elevated instance captured a pre-uninstall snapshot while the machine
/// registration still existed. The profile copy of the snapshot is writable by the user's standard token; this
/// record is not. Machine residues are executed only when the reviewed snapshot matches a record made here.
/// </summary>
internal sealed class MachineResidueEvidence(string directory)
{
    private const int MaxRetained = 256;

    // Test seam: a standard-token fixture cannot create an Administrators-owned chain.
    internal bool TrustCurrentUserForTest { get; init; }
    private bool Available => Environment.IsPrivilegedProcess || TrustCurrentUserForTest;

    internal bool Attest(ResidueIdentitySnapshot snapshot, DateTimeOffset now)
    {
        if (!Available) return false;
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        SelectiveResidueJournal.PinPrivateDirectory(pins, directory, create: true, adminOnly: !TrustCurrentUserForTest);
        var retained = 0;
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.evidence").Take(MaxRetained + 1))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "N", out _) ||
                file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            if (file.LastWriteTimeUtc < (now - ResidueIdentitySnapshotStore.Retention).UtcDateTime)
                File.Delete(file.FullName);
            else
                retained++;
        }
        if (retained >= MaxRetained) return false;
        SelectiveResidueJournal.Write(PathFor(snapshot.Id), Encoding.ASCII.GetBytes(ResidueOwnershipPolicy.Stamp(snapshot)), replace: false);
        return true;
    }

    internal bool IsAttested(ResidueIdentitySnapshot? snapshot)
    {
        if (snapshot is null || !Available) return false;
        try
        {
            using var pins = new WindowsStartupFileMove.DirectoryPins();
            SelectiveResidueJournal.PinPrivateDirectory(pins, directory, create: false, adminOnly: !TrustCurrentUserForTest);
            using var file = SelectiveResidueJournal.OpenPlain(PathFor(snapshot.Id));
            if (file.Length != 64) return false;
            var recorded = new byte[64];
            file.ReadExactly(recorded);
            return CryptographicOperations.FixedTimeEquals(recorded,
                Encoding.ASCII.GetBytes(ResidueOwnershipPolicy.Stamp(snapshot)));
        }
        catch (Exception ex) when (StartupErrors.Expected(ex))
        {
            Debug.WriteLine($"Machine residue evidence unavailable: {ex.GetType().Name}");
            return false;
        }
    }

    private string PathFor(Guid id) => Path.Combine(directory, $"{id:N}.evidence");
}
