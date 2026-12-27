using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using WinCoreManager.Models;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal enum ResidueIdentitySource
{
    Arp, InstallLocation, DisplayIcon, UninstallCommand, QuietUninstallCommand,
    KnownDirectory, ExecutableMetadata, WindowsInstaller, WinGetRegistration, Msix, AppPaths,
    Configuration, Classes, Startup, Shortcuts, Tasks, Services, Persistence,
}

internal enum ResidueIdentityKind { Directory, Executable, Installer, RegistryKey, RegistryValue, Shortcut, Task, Service, Package }

internal enum ResidueIdentityIssue { Unavailable, Limit, Indirect, AccessDenied }

internal sealed record ResidueIdentityLimitation(ResidueIdentitySource Source, ResidueIdentityIssue Issue);

internal sealed record ResidueExecutableMetadata(string? Product, string? Company, string? OriginalFileName, string? InternalName, string? Version);

internal sealed record ResidueIdentityObservation(ResidueIdentitySource Source, ResidueIdentityKind Kind, string Location)
{
    public string? Target { get; init; }
    public string? ValueName { get; init; }
    public bool Is64BitView { get; init; }
    public bool? IsDirectory => Kind == ResidueIdentityKind.Directory ? true
        : Kind is ResidueIdentityKind.Executable or ResidueIdentityKind.Installer or ResidueIdentityKind.Shortcut ? false : null;
    public CleanupFileIdentity? FileIdentity { get; init; }
    public CleanupDirectoryIdentity? DirectoryIdentity { get; init; }
    public long? RegistryLastWrite { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? RegistryConfigurationFingerprint { get; init; }
    public ResidueExecutableMetadata? Executable { get; init; }
}

internal sealed record ResidueIdentitySnapshot(int Version, Guid Id, DateTimeOffset CapturedAt, string OwnerSid, string Name,
    string? Publisher, string? DisplayVersion, bool Machine, Guid ProductCode, uint MsiContext,
    IReadOnlyList<ResidueIdentityObservation> Observations, IReadOnlyList<ResidueIdentityLimitation> Limitations)
{
    internal const int CurrentVersion = 1;
    internal const int MaxObservations = 128;
}

// A saved snapshot describes pre-uninstall evidence. It never authorizes a removal.
internal sealed class ResidueIdentitySnapshotStore(string directory, TimeProvider? clock = null, Func<string>? owner = null,
    MachineResidueEvidence? machineEvidence = null)
{
    internal static readonly TimeSpan Retention = TimeSpan.FromDays(7);
    internal const int MaxBytes = 512 * 1024;
    internal const int MaxRetained = 256;

    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();
    private string Owner => owner?.Invoke() ?? WindowsSessionCapabilities.CurrentUserSid();

    internal bool Save(ResidueIdentitySnapshot snapshot)
    {
        if (!Valid(snapshot, snapshot.Id)) return false;
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(directory, create: true, forCleanup: true);
        if (!RetainWithinBudget()) return false;
        var data = JsonSerializer.SerializeToUtf8Bytes(snapshot);
        try
        {
            if (data.Length > MaxBytes) return false;
            var encrypted = ProtectedData.Protect(data, snapshot.Id.ToByteArray(), DataProtectionScope.CurrentUser);
            if (encrypted.Length > MaxBytes) return false;
            var temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.snapshot");
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                try
                {
                    file.Write(encrypted);
                    file.Flush(flushToDisk: true);
                }
                catch
                {
                    PortableFileSystem.DiscardScratch(file);
                    throw;
                }
            }
            File.Move(temporary, PathFor(snapshot.Id));
            try { machineEvidence?.Attest(snapshot, Now); }
            catch (Exception ex) when (StartupErrors.Expected(ex))
            {
                // The profile copy stays usable for investigation; machine residues remain blocked without the record.
                Debug.WriteLine($"Machine residue evidence not recorded: {ex.GetType().Name}");
            }
            return true;
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    internal ResidueIdentitySnapshot? Load(Guid id)
    {
        if (id == Guid.Empty) return null;
        try
        {
            using var pins = new WindowsStartupFileMove.DirectoryPins();
            pins.Pin(directory, forCleanup: true);
            using var file = PortableFileSystem.OpenRead(PathFor(id));
            if (file.Length is <= 0 or > MaxBytes) return null;
            var encrypted = new byte[file.Length];
            file.ReadExactly(encrypted);
            var data = ProtectedData.Unprotect(encrypted, id.ToByteArray(), DataProtectionScope.CurrentUser);
            try
            {
                if (data.Length > MaxBytes) return null;
                var snapshot = JsonSerializer.Deserialize<ResidueIdentitySnapshot>(data);
                return snapshot is not null && Valid(snapshot, id) ? snapshot : null;
            }
            finally { CryptographicOperations.ZeroMemory(data); }
        }
        catch (Exception ex) when (StartupErrors.Expected(ex))
        {
            Debug.WriteLine($"Pre-uninstall snapshot unavailable: {ex.GetType().Name}");
            return null;
        }
    }

    private bool RetainWithinBudget()
    {
        var retained = 0;
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.snapshot").Take(MaxRetained + 1))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "N", out _) ||
                file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            if (file.LastWriteTimeUtc < (Now - Retention).UtcDateTime)
                File.Delete(file.FullName);
            else
                retained++;
        }
        return retained < MaxRetained;
    }

    private bool Valid(ResidueIdentitySnapshot snapshot, Guid id)
    {
        var now = Now;
        return snapshot.Version == ResidueIdentitySnapshot.CurrentVersion && snapshot.Id == id && id != Guid.Empty
            && string.Equals(snapshot.OwnerSid, Owner, StringComparison.Ordinal)
            && snapshot.CapturedAt >= now - Retention && snapshot.CapturedAt <= now
            && snapshot.Observations is { Count: <= ResidueIdentitySnapshot.MaxObservations }
            && snapshot.Limitations is { Count: <= 64 };
    }

    private string PathFor(Guid id) => Path.Combine(directory, $"{id:N}.snapshot");
}
