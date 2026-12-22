using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

// New values go at the end: receipts store the numeric value.
internal enum SelectiveResidueState
{
    Selected, Checking, BackedUp, Removed, Blocked, Canceled, Failed, Restoring, Restored, Inconclusive, Discarding,
    /// <summary>Tree: some members were removed with a backup and the others were preserved or remain unresolved.</summary>
    PartiallyRemoved,
}

/// <summary>Registry rename that the kernel confirmed on the verified handle, persisted before any later check.</summary>
internal enum SelectiveRegistryMove
{
    None,
    /// <summary>The key was moved to its quarantine name.</summary>
    Parked,
    /// <summary>The key was moved back to its original name.</summary>
    Original,
}

internal sealed record SelectiveResidueReceipt(
    Guid Id, Guid OperationId, Guid? SnapshotId, string OwnerSid, string Program, string? Version,
    string Path, ResidueCategory Category, string? Revision, DateTimeOffset Timestamp,
    string? ValueName, bool Is64BitView, string? PhysicalRegistryPath,
    SelectiveResidueState State = SelectiveResidueState.Selected, string? Message = null,
    string? Integrity = null, string? ParentIdentity = null, bool AlternateVolume = false,
    long? RegistryGuardStamp = null, bool AdditionalConsent = false, Guid? LegacyBackupId = null,
    SelectiveProgramRegistration? Registration = null, bool RegistryRenamed = false,
    Guid? TreeId = null, bool Tree = false, string? OriginalIdentity = null, string? RestoredIdentity = null,
    string? VolumeStore = null, string? BackupIdentity = null, ResidueFileTransfer.Metadata? Transfer = null,
    EmptyResidueDirectory? DirectoryMetadata = null, string? MachineScope = null,
    ResidueFileTransfer.Metadata? MovedMetadata = null, string? BackupDescriptorDigest = null,
    SelectiveRegistryMove RegistryMove = SelectiveRegistryMove.None,
    RegistryResidueStructure RegistryStructure = RegistryResidueStructure.Leaf,
    Guid? PrunedFromValue = null, long? BeforePruneStamp = null)
{
    internal string ReviewedPath => ValueName is null ? Path : $"{Path} · " + (ValueName.Length == 0
        ? Localization.LocalizationService.Current["Uninstaller.RegistryDiscovery.DefaultValue"] : ValueName);
}

internal sealed record SelectiveProgramRegistration(string Path, string Name, bool View64, ProgramKind Kind, Guid ProductCode, uint MsiContext)
{
    internal InstalledProgram ToProgram(string name) => new()
    {
        Name = name, RegistryPath = Path, RegistryKeyName = Name, Is64Bit = View64,
        Kind = Kind, MsiProductCode = ProductCode, MsiContext = MsiContext,
    };
}

/// <param name="machine">Machine store: only SYSTEM and Administrators may own or access the root, and every
/// ancestor must be administrator-controlled. A standard token of the same user cannot alter receipts or payloads.</param>
internal sealed class SelectiveResidueJournal(string root, string? alternateRoot, bool machine = false)
{
    private const int MaxReceiptSize = 64 * 1024;

    internal bool HasAlternate => alternateRoot is not null;
    internal bool Machine => machine;
    // Test seam: a standard-token fixture cannot create an Administrators-owned chain.
    internal bool TrustCurrentUserForTest { get; init; }
    internal Func<string, string?>? SourceVolumeStoreForTest { get; init; }
    private bool AdminOnly => machine && !TrustCurrentUserForTest;
    internal string Root(bool alternate) => alternate ? alternateRoot ?? throw new IOException() : root;

    internal IDisposable Acquire(bool create = true) => new JournalLease(root, create, AdminOnly);

    internal void PinPayloadRoot(WindowsStartupFileMove.DirectoryPins pins, bool alternate, bool create = false) =>
        PinPrivateDirectory(pins, Root(alternate), create, AdminOnly);

    internal static void PinPrivateDirectory(WindowsStartupFileMove.DirectoryPins pins, string directory, bool create,
        bool adminOnly = false)
    {
        var parent = Path.GetDirectoryName(directory)!;
        if (adminOnly && create && !Directory.Exists(parent))
        {
            var ancestor = Path.GetDirectoryName(parent) ?? throw new IOException();
            pins.Pin(ancestor);
            if (!WindowsRecycleRemover.IsAdministratorControlledChain(ancestor))
                throw new UnauthorizedAccessException(Localization.LocalizationService.Source("Uninstaller.Selective.MachineStore"));
            WindowsRecycleRemover.CreateProtectedDirectory(parent, adminOnly: true);
        }
        pins.Pin(parent, create && !adminOnly);
        if (adminOnly && create && !WindowsRecycleRemover.IsAdministratorControlledChain(parent))
            throw new UnauthorizedAccessException(Localization.LocalizationService.Source("Uninstaller.Selective.MachineStore"));
        if (create && !Directory.Exists(directory))
            WindowsRecycleRemover.CreateProtectedDirectory(directory, adminOnly);
        pins.Pin(directory);
        if (!ResidueFileGuard.IsPlainDirectory(directory)) throw new IOException();
        using var identity = WindowsIdentity.GetCurrent();
        var security = new DirectoryInfo(directory).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        var owner = security.GetOwner(typeof(SecurityIdentifier));
        bool Trusted(SecurityIdentifier sid) => !adminOnly && identity.User is { } current && sid.Equals(current) ||
            sid.IsWellKnown(WellKnownSidType.LocalSystemSid) ||
            sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid);
        if (!security.AreAccessRulesProtected || owner is not SecurityIdentifier ownerSid || !Trusted(ownerSid) ||
            security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Any(rule => rule.AccessControlType == AccessControlType.Allow && !Trusted((SecurityIdentifier)rule.IdentityReference)) ||
            adminOnly && !WindowsRecycleRemover.IsAdministratorControlledChain(directory))
            throw new UnauthorizedAccessException(Localization.LocalizationService.Source("Uninstaller.Selective.MachineStore"));
    }

    internal string Payload(Guid id, bool alternate = false) => Path.Combine(Root(alternate), $"{id:N}.backup");

    internal string? SourceVolumeStore(string path) => SourceVolumeStoreForTest is { } fixture
        ? fixture(path)
        : machine ? ResiduePathRules.VolumeQuarantineDirectory(path) : null;

    internal string Payload(SelectiveResidueReceipt receipt) => Path.Combine(
        PayloadRoot(receipt), $"{receipt.Id:N}.backup");

    internal string PayloadRoot(SelectiveResidueReceipt receipt)
    {
        if (receipt.VolumeStore is null) return Root(receipt.AlternateVolume);
        var expected = SourceVolumeStore(receipt.Path);
        if (expected is null || !expected.Equals(receipt.VolumeStore, StringComparison.OrdinalIgnoreCase))
            throw new IOException();
        return expected;
    }

    internal void PinPayloadRoot(WindowsStartupFileMove.DirectoryPins pins, SelectiveResidueReceipt receipt) =>
        PinPrivateDirectory(pins, PayloadRoot(receipt), create: false, AdminOnly);

    internal void PinSourceVolumeStore(WindowsStartupFileMove.DirectoryPins pins, string directory)
    {
        var parent = Path.GetDirectoryName(directory)!;
        pins.Pin(parent);
        // Check the ancestor before creating anything through an elevated token.
        if (AdminOnly && !WindowsRecycleRemover.IsAdministratorControlledChain(parent))
            throw new UnauthorizedAccessException(Localization.LocalizationService.Source("Uninstaller.Selective.MachineStore"));
        PinPrivateDirectory(pins, directory, create: true, AdminOnly);
    }

    internal void Save(SelectiveResidueReceipt receipt, bool first = false)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(receipt);
        if (bytes.Length > MaxReceiptSize) throw new IOException();
        Write(ReceiptPath(receipt.Id), bytes, replace: !first,
            durable: receipt.Category is ResidueCategory.RegistryKey or ResidueCategory.RegistryValue);
    }

    internal void SavePayload(Guid id, byte[] bytes) => Write(Payload(id), bytes, replace: false, durable: true);

    internal SelectiveResidueReceipt Read(Guid id)
    {
        using var file = OpenPlain(ReceiptPath(id));
        if (file.Length > MaxReceiptSize ||
            JsonSerializer.Deserialize<SelectiveResidueReceipt>(file) is not { } receipt || receipt.Id != id ||
            receipt.OperationId == Guid.Empty || !Enum.IsDefined(receipt.Category) || !Enum.IsDefined(receipt.State))
            throw new IOException();
        return receipt;
    }

    internal IReadOnlyList<SelectiveResidueReceipt> GetReceipts()
    {
        if (!Directory.Exists(root))
        {
            if (AdminOnly && Path.GetDirectoryName(root) is { } parent && Directory.Exists(parent) &&
                !WindowsRecycleRemover.IsAdministratorControlledChain(parent))
                throw new UnauthorizedAccessException(Localization.LocalizationService.Source("Uninstaller.Selective.MachineStore"));
            return [];
        }
        using var lease = Acquire(create: false);
        return ReadReceipts();
    }

    internal IReadOnlyList<SelectiveResidueReceipt> ReadReceipts() =>
        Directory.EnumerateFiles(root, "*.json", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => Guid.TryParseExact(name, "N", out _))
            .Select(name => Read(Guid.ParseExact(name!, "N"))).ToArray();

    /// <summary>Leitura tolerante: um recibo corrompido não oculta os demais.</summary>
    internal IReadOnlyList<SelectiveResidueReceipt> TryGetReceipts(out int unreadable)
    {
        if (!Directory.Exists(root))
        {
            unreadable = 0;
            return [];
        }

        using var lease = Acquire(create: false);
        return TryReadReceipts(out unreadable);
    }

    /// <summary>Leitura tolerante sem adquirir o lease; o chamador já o mantém.</summary>
    internal IReadOnlyList<SelectiveResidueReceipt> TryReadReceipts(out int unreadable)
    {
        unreadable = 0;
        var receipts = new List<SelectiveResidueReceipt>();
        foreach (var file in Directory.EnumerateFiles(root, "*.json", SearchOption.TopDirectoryOnly))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var id)) continue;
            try
            {
                receipts.Add(Read(id));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                unreadable++;
            }
        }

        return receipts;
    }

    internal string? TryPayload(SelectiveResidueReceipt receipt)
    {
        try
        {
            return Payload(receipt);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    internal static GuardedFile? OpenDiscardFile(string path)
    {
        try { _ = File.GetAttributes(path); }
        catch (FileNotFoundException) { return null; }
        return ResidueFileGuard.OpenForMove(path, ResidueCategory.File, denyWrites: true);
    }

    internal void DeleteDiscardReceipt(SelectiveResidueReceipt receipt)
    {
        using var file = OpenDiscardFile(ReceiptPath(receipt.Id)) ?? throw new IOException();
        if (!ResidueFileGuard.DeleteCleanupFile(file.Handle)) throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    internal static FileStream OpenPlain(string path)
    {
        var stream = WindowsStartupFileMove.OpenVerifiedFileForRead(path);
        if (ResidueFileGuard.IsPlainReadFile(stream.SafeFileHandle, path)) return stream;
        stream.Dispose();
        throw new IOException();
    }

    private string ReceiptPath(Guid id) => Path.Combine(root, $"{id:N}.json");

    internal static void Write(string destination, byte[] bytes, bool replace, bool durable = false)
    {
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        // Publish only a complete checkpoint. An interrupted temporary file has no authority.
        if (durable)
            StartupJournalFile.Publish(temporary, destination, replace);
        else
            File.Move(temporary, destination, overwrite: replace);
    }

    private sealed class JournalLease : IDisposable
    {
        private readonly WindowsStartupFileMove.DirectoryPins _pins = new();
        private readonly SafeFileHandle _gate;

        internal JournalLease(string directory, bool create, bool adminOnly)
        {
            try
            {
                PinPrivateDirectory(_pins, directory, create, adminOnly);
                try { _gate = WindowsStartupFileMove.OpenExclusiveLock(Path.Combine(directory, "operation.lock")); }
                catch (Win32Exception ex) when (ex.NativeErrorCode is 32 or 33)
                {
                    throw new IOException(Localization.LocalizationService.Source("Uninstaller.Residue.ReservationUnavailable"), ex);
                }
                if (!ResidueFileGuard.IsPlainReadFile(_gate, Path.Combine(directory, "operation.lock")))
                {
                    _gate.Dispose();
                    throw new IOException();
                }
            }
            catch
            {
                _pins.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            _gate.Dispose();
            _pins.Dispose();
        }
    }
}
