using System.ComponentModel;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal enum SelectiveResidueState
{
    Selected, Checking, BackedUp, Removed, Blocked, Canceled, Failed, Restoring, Restored, Inconclusive,
}

internal sealed record SelectiveResidueReceipt(
    Guid Id, Guid OperationId, Guid? SnapshotId, string OwnerSid, string Program, string? Version,
    string Path, ResidueCategory Category, string? Revision, DateTimeOffset Timestamp,
    string? ValueName, bool Is64BitView, string? PhysicalRegistryPath,
    SelectiveResidueState State = SelectiveResidueState.Selected, string? Message = null,
    string? Integrity = null, string? ParentIdentity = null, bool AlternateVolume = false,
    long? RegistryGuardStamp = null, bool AdditionalConsent = false, Guid? LegacyBackupId = null,
    SelectiveProgramRegistration? Registration = null, bool RegistryRenamed = false)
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
            WindowsRecycleRemover.CreateProtectedDirectory(parent);
        pins.Pin(parent, create);
        if (create && !Directory.Exists(directory))
            WindowsRecycleRemover.CreateProtectedDirectory(directory);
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

    internal void Save(SelectiveResidueReceipt receipt, bool first = false) =>
        Write(ReceiptPath(receipt.Id), JsonSerializer.SerializeToUtf8Bytes(receipt), replace: !first);

    internal void SavePayload(Guid id, byte[] bytes) => Write(Payload(id), bytes, replace: false);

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
        if (!Directory.Exists(root)) return [];
        using var lease = Acquire(create: false);
        return Directory.EnumerateFiles(root, "*.json", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => Guid.TryParseExact(name, "N", out _))
            .Select(name => Read(Guid.ParseExact(name!, "N"))).ToArray();
    }

    internal static FileStream OpenPlain(string path)
    {
        var stream = WindowsStartupFileMove.OpenVerifiedFileForRead(path);
        if (ResidueFileGuard.IsPlainReadFile(stream.SafeFileHandle, path)) return stream;
        stream.Dispose();
        throw new IOException();
    }

    private string ReceiptPath(Guid id) => Path.Combine(root, $"{id:N}.json");

    internal static void Write(string destination, byte[] bytes, bool replace)
    {
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        // Publish only a complete checkpoint. An interrupted temporary file has no authority.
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
