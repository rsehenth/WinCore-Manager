using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Localization;
using WinCoreManager.Models;

namespace WinCoreManager.Services.Uninstaller;

/// <summary>Resultado do envio supervisionado de uma pasta de ProgramData à Lixeira.</summary>
public enum ProgramDataRemovalOutcome
{
    SentToRecycleBin = 0,
    Cancelled = 1,
    Failed = 2,
}

public sealed record ProgramDataRemovalResult(
    ProgramDataRemovalOutcome Outcome, string Detail, string? PreservedPath = null);

/// <summary>
/// Identidade de um objeto do sistema de arquivos (série do volume + FileId de 128 bits). Não muda
/// quando a pasta é renomeada ou movida para a Lixeira no mesmo volume; muda quando outra pasta
/// ocupa o mesmo caminho.
/// </summary>
public sealed record DirectoryIdentity(ulong VolumeSerialNumber, UInt128 FileId);

/// <summary>
/// Remoção supervisionada de pastas de resíduo em ProgramData em duas fases vinculadas por identidade:
/// isolamento por handle em área privada no mesmo volume e envio exclusivo à Lixeira via ITransferSource::RecycleItem.
/// </summary>
public interface IResidueRecycleRemover
{
    /// <summary>Verdadeiro quando a Lixeira do volume da pasta está ativa e aceita itens.</summary>
    bool IsRecycleBinAvailable(string directoryPath);

    /// <summary>Verdadeiro quando a sessão atual já pode excluir a pasta (elevação desnecessária).</summary>
    bool CanDeleteInCurrentSession(string directoryPath);

    /// <summary>Identidade atual do objeto no caminho (sem seguir reparse points); null se inacessível.</summary>
    DirectoryIdentity? CaptureIdentity(string directoryPath);

    /// <summary>
    /// Isola por handle somente o objeto aprovado e solicita reciclagem estrita via ITransferSource::RecycleItem,
    /// confirmando o FileId do item criado na Lixeira e restaurando com segurança em caso de falha.
    /// </summary>
    ProgramDataRemovalResult RemoveToRecycleBin(string directoryPath, DirectoryIdentity approved);
}

/// <summary>
/// Prova de identidade da operação nativa: recusa o item se, no instante do envio, o caminho já não
/// contém o objeto aprovado, e só declara sucesso quando o item que chegou à Lixeira é esse objeto.
/// Contagem global da Lixeira não é usada como prova.
/// </summary>
internal sealed class RecycleIdentityGuard(
    string path, DirectoryIdentity approved, Func<string, DirectoryIdentity?> readIdentity,
    Func<string, bool> sourceNoLongerMatches)
{
    private bool _approvedOnce;
    private bool _permanentRefused;
    private bool _substituted;
    private bool _deleteReported;
    private int _deleteResult;
    private string? _recycledPath;

    internal string Path { get; } = path;

    /// <summary>
    /// Chamado antes do envio do item isolado; false aborta imediatamente. Só a própria pasta
    /// aprovada, uma única vez e como envio à Lixeira é aceita.
    /// </summary>
    internal bool AllowDelete(string? itemPath, bool recycling = true)
    {
        if (_approvedOnce || !recycling)
        {
            _permanentRefused = true;
            return false;
        }

        if (itemPath is null
            || !string.Equals(System.IO.Path.TrimEndingDirectorySeparator(itemPath), Path, StringComparison.OrdinalIgnoreCase)
            || readIdentity(itemPath) != approved)
        {
            _substituted = true;
            return false;
        }

        _approvedOnce = true;
        return true;
    }

    /// <summary>Registra o resultado individual e o caminho criado na Lixeira.</summary>
    internal void Deleted(int result, string? recycledPath)
    {
        if (_deleteReported || !_approvedOnce)
        {
            _substituted = true;
            return;
        }

        _deleteReported = true;
        _deleteResult = result;
        _recycledPath = recycledPath;
    }

    internal ProgramDataRemovalResult Verdict(int performResult, int abortedResult, bool aborted)
    {
        if (_permanentRefused)
        {
            return Failed(LocalizationService.Source("Message.Supervised.PermanentDeleteRefused"));
        }

        if (_substituted)
        {
            return Failed(LocalizationService.Source("Message.Supervised.IdentityChanged"));
        }

        if (WindowsRecycleRemover.IsCancelledHresult(performResult))
        {
            return Cancelled();
        }

        if (performResult < 0 || abortedResult < 0)
        {
            return Failed(WindowsRecycleRemover.DescribeHresult(performResult < 0 ? performResult : abortedResult));
        }

        // HRESULT de sucesso não é só S_OK: para pastas o shell devolve COPYENGINE_S_DONT_PROCESS_CHILDREN.
        if (_deleteReported && _deleteResult < 0)
        {
            return WindowsRecycleRemover.IsCancelledHresult(_deleteResult)
                ? Cancelled()
                : Failed(WindowsRecycleRemover.DescribeHresult(_deleteResult));
        }

        if (aborted)
        {
            return Cancelled();
        }

        if (!_deleteReported || !_approvedOnce)
        {
            return Failed(LocalizationService.Source("Message.Supervised.NotConfirmed"));
        }

        // Sem item na Lixeira, ou item de outra identidade: nunca é sucesso.
        if (_recycledPath is null || readIdentity(_recycledPath) != approved)
        {
            return Failed(LocalizationService.Source(_recycledPath is null
                ? "Message.Supervised.NotConfirmed"
                : "Message.Supervised.RecycledOtherObject"));
        }

        return sourceNoLongerMatches(Path)
            ? new(ProgramDataRemovalOutcome.SentToRecycleBin, string.Empty)
            : Failed(LocalizationService.Source("Message.Supervised.NotConfirmed"));
    }

    private static ProgramDataRemovalResult Cancelled() =>
        new(ProgramDataRemovalOutcome.Cancelled, LocalizationService.Source("Message.Supervised.Cancelled"));

    private static ProgramDataRemovalResult Failed(string detail) => new(ProgramDataRemovalOutcome.Failed, detail);
}

/// <summary>
/// Política da rota supervisionada de ProgramData: só pastas com propriedade exclusiva comprovada
/// pela detecção (local registrado em HKLM — RequiresPrivilegedCleanup) são elegíveis. Semelhança
/// de nome não é prova; pastas compartilhadas, do sistema, fora de ProgramData ou com evidência
/// insuficiente permanecem bloqueadas, com motivo específico.
/// </summary>
internal static class ProgramDataResiduePolicy
{
    /// <summary>Motivo pelo qual o item revalidado NÃO pode usar a rota supervisionada; null = elegível.</summary>
    internal static string? DescribeSupervisedBlock(ResidueItem item, ResiduePathRules rules)
    {
        if (item.Category != ResidueCategory.Folder)
        {
            return LocalizationService.Source("ResidueAdvanced.Supervised.OnlyFolders");
        }

        // Prova de propriedade exclusiva: a detecção marca RequiresPrivilegedCleanup somente quando
        // o local exato está registrado em HKLM para o produto removido, com árvore íntegra verificada.
        if (item.Confidence != ResidueConfidence.High
            || !item.RequiresPrivilegedCleanup || item.Fingerprint is null)
        {
            return LocalizationService.Source("ResidueAdvanced.Supervised.NoOwnership");
        }

        if (!ResiduePathRules.TryNormalize(item.Location, out var normalized)
            || rules.ProgramData.Length == 0
            || !ResiduePathRules.IsSameOrUnder(normalized, rules.ProgramData)
            || normalized.Equals(rules.ProgramData, StringComparison.OrdinalIgnoreCase))
        {
            return LocalizationService.Source("ResidueAdvanced.Supervised.OnlyProgramData");
        }

        // Pastas compartilhadas, do Windows, do próprio WinCore, raízes proibidas e UNC
        // continuam bloqueadas pelas mesmas regras gerais de proteção.
        return rules.WithMachineCleanupAllowed().DescribeFileSystemProtection(normalized, isReparsePoint: false);
    }
}

internal sealed record SupervisedStagingJournal(
    string OperationId,
    string OriginalPath,
    string StagedPath,
    ulong VolumeSerialNumber,
    ulong FileIdHigh,
    ulong FileIdLow,
    DateTimeOffset AuthorizedAtUtc);

internal sealed class WindowsRecycleRemover : IResidueRecycleRemover
{
    private const uint TsfDeleteRecycleIfPossible = 0x80;
    internal const int HresultCancelled = unchecked((int)0x800704C7);
    internal const int CopyEngineUserCancelled = unchecked((int)0x80270000);
    internal const int CopyEngineRequiresElevation = unchecked((int)0x80270002);
    internal const int CopyEngineSharingViolationSrc = unchecked((int)0x80270028);
    internal const int CopyEngineRecycleForceNuke = unchecked((int)0x80270036);
    internal const int CopyEngineRecycleSizeTooBig = unchecked((int)0x80270037);
    internal const int CopyEngineRecyclePathTooLong = unchecked((int)0x80270038);
    internal const int CopyEngineRecycleBinNotFound = unchecked((int)0x8027003A);
    internal const int CopyEngineAccessDeniedReadOnly = unchecked((int)0x8027003F);
    private const int HresultAccessDenied = unchecked((int)0x80070005);

    private const uint FileTraverse = 0x0020;
    private const uint FileReadAttributes = 0x0080;
    private const uint DeleteAccess = 0x00010000;
    private const uint Synchronize = 0x00100000;
    private const uint GenericReadWrite = 0xC0000000;
    private const uint ChangeSecurityOrDelete = 0xD0000;
    private const uint FileShareReadWrite = 1 | 2;
    private const uint FileShareAll = 1 | 2 | 4;
    private const uint OpenExisting = 3;
    private const uint OpenAlways = 4;
    private const uint FlagBackupSemantics = 0x02000000;
    private const uint FlagOpenReparsePoint = 0x00200000;
    private const uint FileTypeDisk = 1;
    private const int FileRenameInfoClass = 3;
    private const int FileAttributeTagInfoClass = 9;
    private const int FileIdInfoClass = 18;
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;
    private const int ErrorAccessDenied = 5;
    private const int ErrorNotSameDevice = 17;
    private const int ErrorSharingViolation = 32;
    private const int ErrorFileExists = 80;
    private const int ErrorAlreadyExists = 183;
    private const uint SigdnFileSysPath = 0x80058000;

    private static readonly Guid IidIShellItem = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");
    private static readonly Guid IidITransferSource = new("00ADB003-BDE9-45C6-8E29-D09F9353E108");
    private static readonly Guid BhidTransfer = new("D5E346A1-F753-4932-B403-4574800E2498");
    private static readonly Guid FolderIdRecycleBin = new("B7534046-3ECB-4C18-BE4E-64CD4CB7D6AC");
    private static readonly HashSet<string> TrustedMachineOwners =
    [
        "S-1-5-18", // Local System
        "S-1-5-32-544", // Builtin Administrators
        "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", // TrustedInstaller
    ];

    // Uma operação por vez no processo; instâncias paralelas sincronizam também por staging.lock.
    private static readonly Lock OperationGate = new();

    private readonly Func<RecycleIdentityGuard, ProgramDataRemovalResult> _shell;
    private readonly string? _customStagingRoot;

    public WindowsRecycleRemover() : this(null, null)
    {
    }

    /// <summary>Testes podem substituir a etapa do Shell e/ou fixar a raiz privada de staging.</summary>
    internal WindowsRecycleRemover(
        Func<RecycleIdentityGuard, ProgramDataRemovalResult>? shell,
        string? stagingRoot = null)
    {
        _shell = shell ?? PerformRecycleDelete;
        _customStagingRoot = stagingRoot;
    }

    /// <summary>Gancho de teste invocado enquanto origem e ancestrais estão fixados sem FILE_SHARE_DELETE.</summary>
    internal Action<string>? AfterOriginPinnedForTest { get; init; }

    /// <summary>Gancho de teste para simular interrupção abrupta imediatamente após o isolamento em staging.</summary>
    internal Func<string, bool>? AfterStageInterruptForTest { get; init; }

    public DirectoryIdentity? CaptureIdentity(string directoryPath)
    {
        try
        {
            return ReadIdentity(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directoryPath)), out _);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public bool IsRecycleBinAvailable(string directoryPath)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(directoryPath));
            if (root is null || root.Length == 0)
            {
                return false;
            }

            var info = new ShQueryRbInfo { CbSize = (uint)Marshal.SizeOf<ShQueryRbInfo>() };
            if (SHQueryRecycleBin(root, ref info) != 0)
            {
                return false;
            }

            // Política do volume ou política Explorer: NukeOnDelete, MaxCapacity=0 ou NoRecycleFiles desativam a Lixeira.
            return !IsNukeOnDelete(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    public bool CanDeleteInCurrentSession(string directoryPath)
    {
        try
        {
            var full = Path.GetFullPath(directoryPath);
            using var handle = CreateFileW(@"\\?\" + Path.TrimEndingDirectorySeparator(full), DeleteAccess,
                FileShareAll, IntPtr.Zero, OpenExisting, FlagBackupSemantics | FlagOpenReparsePoint, IntPtr.Zero);
            return !handle.IsInvalid;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    public ProgramDataRemovalResult RemoveToRecycleBin(string directoryPath, DirectoryIdentity approved)
    {
        lock (OperationGate)
        {
            return RemoveApproved(directoryPath, approved);
        }
    }

    /// <summary>
    /// Reconcilia diários pendentes na área intermediária (ex.: após interrupção abrupta), restaurando por handle
    /// à origem apenas quando os ancestrais são diretórios reais e a origem permanece desocupada.
    /// </summary>
    internal int RecoverPendingStaging(string? hintOriginPath = null)
    {
        lock (OperationGate)
        {
            var referencePath = hintOriginPath ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var rootCandidate = _customStagingRoot ?? ResolveStagingRootPath(referencePath);
            if (rootCandidate is null || !ResiduePathRules.TryNormalize(rootCandidate, out var stagingRoot)
                || !Directory.Exists(stagingRoot))
            {
                return 0;
            }

            if (!TryPinDirectoryAndAncestors(stagingRoot, out var stagingPins, out _))
            {
                return 0;
            }

            using (stagingPins)
            {
                if (!VerifyTrustedStagingSecurity(stagingRoot))
                {
                    return 0;
                }

                using var gateLock = TryAcquireStagingLock(stagingRoot);
                return gateLock is null ? 0 : ReconcilePendingLocked(stagingRoot);
            }
        }
    }

    private ProgramDataRemovalResult RemoveApproved(string directoryPath, DirectoryIdentity approved)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !ResiduePathRules.TryNormalize(directoryPath, out var fullOrigin))
        {
            return Failed(LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview"));
        }

        // Fase A.1: fixa todos os ancestrais da origem sem FILE_SHARE_DELETE (FILE_TRAVERSE participa em IoCheckShareAccess).
        if (!TryPinAncestors(fullOrigin, out var originPins, out var ancestorProblem))
        {
            return Failed(ancestorProblem!);
        }

        SafeFileHandle? stagingLock = null;
        DirectoryChainPin? stagingPins = null;
        SafeFileHandle? opPin = null;
        string? opDir = null;
        string? journalPath = null;
        string? stagedPath = null;

        try
        {
            using (originPins)
            {
                // Fase A.2: abre a pasta aprovada sem FILE_SHARE_DELETE e sem seguir reparse points.
                using var targetHandle = OpenNoFollow(fullOrigin, DeleteAccess | FileReadAttributes | Synchronize, FileShareReadWrite);
                if (targetHandle.IsInvalid)
                {
                    return Failed(DescribeOpenError(Marshal.GetLastWin32Error()));
                }

                var targetProblem = ValidateOpenedDirectory(targetHandle, fullOrigin, out var currentIdentity);
                if (targetProblem is not null)
                {
                    return Failed(targetProblem);
                }

                if (currentIdentity != approved)
                {
                    return Failed(LocalizationService.Source("Message.Supervised.IdentityChanged"));
                }

                AfterOriginPinnedForTest?.Invoke(fullOrigin);

                if (!IsRecycleBinAvailable(fullOrigin))
                {
                    return Failed(LocalizationService.Source("Message.Supervised.BinUnavailable"));
                }

                // Fase A.3: prepara a área intermediária privada no mesmo volume e adquire trava entre processos.
                var stagingProblem = PrepareStagingEnvironment(
                    fullOrigin, approved.VolumeSerialNumber, out var stagingRoot, out stagingPins, out stagingLock);
                if (stagingProblem is not null)
                {
                    return Failed(stagingProblem);
                }

                _ = ReconcilePendingLocked(stagingRoot);

                var operationId = Guid.NewGuid().ToString("N");
                opDir = Path.Combine(stagingRoot, operationId);
                journalPath = Path.Combine(stagingRoot, operationId + ".json");
                stagedPath = Path.Combine(opDir, Path.GetFileName(fullOrigin));

                try
                {
                    CreateProtectedDirectory(opDir);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    return Failed(ex.Message);
                }

                opPin = OpenNoFollow(opDir, FileTraverse | FileReadAttributes, FileShareReadWrite);
                if (opPin.IsInvalid || ValidateOpenedDirectory(opPin, opDir, out var opIdentity) is not null
                    || opIdentity!.VolumeSerialNumber != approved.VolumeSerialNumber)
                {
                    TryDeleteEmptyDirectory(opDir);
                    return Failed(LocalizationService.Source("Message.QuarantineIsOnAnotherVolumeTheMoveWas"));
                }

                // Fase A.4: registra o diário durável antes da mutação vinculada ao handle.
                var (high, low) = SplitFileId(approved.FileId);
                var journal = new SupervisedStagingJournal(
                    operationId, fullOrigin, stagedPath, approved.VolumeSerialNumber, high, low, DateTimeOffset.UtcNow);
                try
                {
                    WriteJournalDurable(journalPath, journal);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    opPin.Dispose();
                    opPin = null;
                    TryDeleteEmptyDirectory(opDir);
                    return Failed(ex.Message);
                }

                // Fase A.5: move atomicamente somente o objeto referenciado pelo handle validado (sem sobrescrever).
                var moveError = TryRenameByHandleNoReplace(targetHandle, stagedPath);
                if (moveError is not null)
                {
                    opPin.Dispose();
                    opPin = null;
                    TryDeleteFile(journalPath);
                    TryDeleteEmptyDirectory(opDir);
                    return Failed(moveError);
                }

                if (ValidateOpenedDirectory(targetHandle, stagedPath, out var movedIdentity) is not null
                    || movedIdentity != approved)
                {
                    // Se o estado pós-renomeação divergir, tenta reverter imediatamente pelo mesmo handle.
                    _ = TryRenameByHandleNoReplace(targetHandle, fullOrigin);
                    opPin.Dispose();
                    opPin = null;
                    TryDeleteFile(journalPath);
                    TryDeleteEmptyDirectory(opDir);
                    return Failed(LocalizationService.Source("Message.Supervised.IdentityChanged"));
                }
            }

            if (AfterStageInterruptForTest?.Invoke(stagedPath!) == true)
            {
                return new(ProgramDataRemovalOutcome.Failed,
                    LocalizationService.Source("Message.Supervised.NotConfirmed"),
                    PreservedPath: stagedPath);
            }

            // Fase B: envia à Lixeira somente o objeto isolado em staging, com opDir e stagingRoot fixados.
            var guard = new RecycleIdentityGuard(
                stagedPath!, approved, CaptureIdentity,
                path =>
                {
                    var current = ReadIdentity(path, out var error);
                    return current is not null ? current != approved : error is ErrorFileNotFound or ErrorPathNotFound;
                });

            var finalResult = RunShell(guard);

            opPin?.Dispose();
            opPin = null;

            if (finalResult.Outcome == ProgramDataRemovalOutcome.SentToRecycleBin)
            {
                TryDeleteEmptyDirectory(opDir!);
                if (!Directory.Exists(opDir!))
                {
                    TryDeleteFile(journalPath!);
                }

                return finalResult;
            }

            // Recuperação segura: se o objeto aprovado permaneceu no staging, restaura à origem sem sobrescrever.
            var stagedCurrent = ReadIdentity(stagedPath!, out var stagedError);
            if (stagedCurrent == approved)
            {
                if (TryRestoreStagedToOrigin(stagedPath!, fullOrigin, approved))
                {
                    TryDeleteEmptyDirectory(opDir!);
                    if (!Directory.Exists(opDir!))
                    {
                        TryDeleteFile(journalPath!);
                    }

                    return finalResult;
                }

                return new(
                    ProgramDataRemovalOutcome.Failed,
                    $"{finalResult.Detail} · {LocalizationService.Source("Message.Supervised.PreservedInStaging0", stagedPath)}",
                    PreservedPath: stagedPath);
            }

            if (stagedCurrent is null && stagedError is ErrorFileNotFound or ErrorPathNotFound)
            {
                TryDeleteEmptyDirectory(opDir!);
                if (!Directory.Exists(opDir!))
                {
                    TryDeleteFile(journalPath!);
                }
            }

            return finalResult;
        }
        finally
        {
            opPin?.Dispose();
            stagingLock?.Dispose();
            stagingPins?.Dispose();
        }
    }

    private ProgramDataRemovalResult RunShell(RecycleIdentityGuard guard)
    {
        ProgramDataRemovalResult? result = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = _shell(guard);
            }
            catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException
                                          or ArgumentException or InvalidOperationException)
            {
                result = Failed(ex.Message);
            }
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return result ?? Failed(LocalizationService.Source("Message.Supervised.NotConfirmed"));
    }

    /// <summary>
    /// Sends one file or folder to the Recycle Bin from where it is, so that Windows can put it back there. The folders above it stay pinned,
    /// and it only counts as done when the item that reached the bin is the approved one.
    /// </summary>
    internal ProgramDataRemovalResult RecycleInPlace(string path, DirectoryIdentity approved)
    {
        lock (OperationGate)
        {
            if (!ResiduePathRules.TryNormalize(path, out var full))
                return Failed(LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview"));
            if (!TryPinAncestors(full, out var pins, out var problem)) return Failed(problem!);
            using (pins)
            {
                if (!IsRecycleBinAvailable(full)) return Failed(LocalizationService.Source("Message.Supervised.BinUnavailable"));
                return RunShell(new(full, approved, CaptureItemIdentity, gone =>
                {
                    var current = ReadIdentity(gone, out var error, files: true);
                    return current is not null ? current != approved : error is ErrorFileNotFound or ErrorPathNotFound;
                }));
            }
        }
    }

    /// <summary>Identity of a file or folder, without following links.</summary>
    internal static DirectoryIdentity? CaptureItemIdentity(string path) => ReadIdentity(path, out _, files: true);

    // ------------------------------------------------------------- Fase B: reciclagem estrita via ITransferSource

    // Índices de vtable:
    // IShellItem: IUnknown (0..2), BindToHandler (3), GetParent (4), GetDisplayName (5).
    // ITransferSource: IUnknown (0..2), Advise (3), Unadvise (4), SetProperties (5),
    //                  OpenItem (6), MoveItem (7), RecycleItem (8). RemoveItem (9) nunca é invocado.
    private const int SlotBindToHandler = 3;
    private const int SlotGetDisplayName = 5;
    private const int SlotTransferAdvise = 3;
    private const int SlotTransferUnadvise = 4;
    private const int SlotTransferRecycleItem = 8;

    private static ProgramDataRemovalResult PerformRecycleDelete(RecycleIdentityGuard guard)
    {
        var path = guard.Path;
        if (!guard.AllowDelete(path, recycling: true))
        {
            return guard.Verdict(HresultCancelled, 0, aborted: true);
        }

        var parentPath = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(parentPath))
        {
            return Failed(LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview"));
        }

        var folderIdBin = FolderIdRecycleBin;
        var iidShellItem = IidIShellItem;
        var binHr = SHGetKnownFolderItem(ref folderIdBin, 0, IntPtr.Zero, ref iidShellItem, out var recycleBinItem);
        if (binHr < 0 || recycleBinItem == IntPtr.Zero)
        {
            return Failed(LocalizationService.Source("Message.Supervised.BinUnavailable"));
        }

        var parentItem = IntPtr.Zero;
        var sourceItem = IntPtr.Zero;
        var transferSource = IntPtr.Zero;
        var recycledItem = IntPtr.Zero;
        var sinkPointer = IntPtr.Zero;
        var adviseCookie = 0u;
        var advised = false;
        var sink = new TransferAdviseSink();

        try
        {
            var parentHr = SHCreateItemFromParsingName(parentPath, IntPtr.Zero, ref iidShellItem, out parentItem);
            if (parentHr < 0 || parentItem == IntPtr.Zero)
            {
                return Failed(DescribeHresult(parentHr));
            }

            var sourceHr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iidShellItem, out sourceItem);
            if (sourceHr < 0 || sourceItem == IntPtr.Zero)
            {
                return Failed(LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview"));
            }

            var bhidTransfer = BhidTransfer;
            var iidTransferSource = IidITransferSource;
            var bindToHandler = GetVtableDelegate<BindToHandlerSignature>(Marshal.ReadIntPtr(parentItem), SlotBindToHandler);
            var bindHr = bindToHandler(parentItem, IntPtr.Zero, ref bhidTransfer, ref iidTransferSource, out transferSource);
            if (bindHr < 0 || transferSource == IntPtr.Zero)
            {
                return Failed(DescribeHresult(bindHr));
            }

            var transferVtable = Marshal.ReadIntPtr(transferSource);
            var advise = GetVtableDelegate<TransferAdviseSignature>(transferVtable, SlotTransferAdvise);
            var unadvise = GetVtableDelegate<TransferUnadviseSignature>(transferVtable, SlotTransferUnadvise);
            var recycleItem = GetVtableDelegate<TransferRecycleItemSignature>(transferVtable, SlotTransferRecycleItem);

            sinkPointer = Marshal.GetComInterfaceForObject<TransferAdviseSink, ITransferAdviseSink>(sink);
            var adviseHr = advise(transferSource, sinkPointer, out adviseCookie);
            if (adviseHr < 0)
            {
                return Failed(DescribeHresult(adviseHr));
            }
            advised = true;

            // ITransferSource::RecycleItem move exclusivamente para a Lixeira ou retorna COPYENGINE_E_RECYCLE_*,
            // sem caminho interno para ITransferSource::RemoveItem (exclusão permanente).
            var recycleHr = recycleItem(transferSource, sourceItem, recycleBinItem, TsfDeleteRecycleIfPossible, out recycledItem);
            var unadviseHr = unadvise(transferSource, adviseCookie);
            advised = false;

            var effectiveHr = sink.FailureHresult < 0 ? sink.FailureHresult : recycleHr;
            guard.Deleted(effectiveHr, ShellItemPath(recycledItem));
            return guard.Verdict(effectiveHr, unadviseHr, sink.Aborted && sink.FailureHresult >= 0);
        }
        finally
        {
            if (advised && transferSource != IntPtr.Zero)
            {
                var unadvise = GetVtableDelegate<TransferUnadviseSignature>(Marshal.ReadIntPtr(transferSource), SlotTransferUnadvise);
                _ = unadvise(transferSource, adviseCookie);
            }

            if (recycledItem != IntPtr.Zero)
            {
                Marshal.Release(recycledItem);
            }

            if (sinkPointer != IntPtr.Zero)
            {
                Marshal.Release(sinkPointer);
            }

            GC.KeepAlive(sink);

            if (transferSource != IntPtr.Zero)
            {
                Marshal.Release(transferSource);
            }

            if (sourceItem != IntPtr.Zero)
            {
                Marshal.Release(sourceItem);
            }

            if (parentItem != IntPtr.Zero)
            {
                Marshal.Release(parentItem);
            }

            Marshal.Release(recycleBinItem);
        }
    }

    // ------------------------------------------------------------- Staging, fixação de ancestrais e recuperação

    private string? PrepareStagingEnvironment(
        string fullOrigin,
        ulong expectedVolumeSerial,
        out string stagingRoot,
        out DirectoryChainPin? stagingPins,
        out SafeFileHandle? stagingLock)
    {
        stagingRoot = string.Empty;
        stagingPins = null;
        stagingLock = null;

        var candidate = _customStagingRoot ?? ResolveStagingRootPath(fullOrigin);
        if (candidate is null || !ResiduePathRules.TryNormalize(candidate, out stagingRoot))
        {
            return LocalizationService.Source("Message.QuarantineIsOnAnotherVolumeTheMoveWas");
        }

        if (ResiduePathRules.IsSameOrUnder(fullOrigin, stagingRoot) || ResiduePathRules.IsSameOrUnder(stagingRoot, fullOrigin))
        {
            return LocalizationService.Source("Message.TheQuarantineFolderCannotBeMovedIntoQuarantine");
        }

        var nearest = ResidueFileGuard.NearestExisting(stagingRoot);
        if (nearest is null || !ResidueFileGuard.IsPlainDirectory(nearest))
        {
            return LocalizationService.Source("Message.ReparsePointSymlinkOrJunctionTheOperationCould");
        }

        if (Environment.IsPrivilegedProcess && _customStagingRoot is null && !IsAdministratorControlledChain(nearest))
        {
            return LocalizationService.Source("Message.Supervised.AccessDenied");
        }

        try
        {
            var parent = Path.GetDirectoryName(stagingRoot);
            if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
            {
                CreateProtectedDirectory(parent);
            }

            if (!Directory.Exists(stagingRoot))
            {
                CreateProtectedDirectory(stagingRoot);
            }
            else
            {
                if (!VerifyTrustedStagingSecurity(stagingRoot))
                {
                    return LocalizationService.Source("Message.Supervised.AccessDenied");
                }

                HardenExistingStagingDirectory(stagingRoot);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or Win32Exception)
        {
            return ex.Message;
        }

        if (!TryPinDirectoryAndAncestors(stagingRoot, out var pins, out var pinProblem))
        {
            return pinProblem;
        }

        if (ValidateOpenedDirectory(pins!.LeafHandle, stagingRoot, out var rootIdentity) is not null
            || rootIdentity!.VolumeSerialNumber != expectedVolumeSerial)
        {
            pins.Dispose();
            return LocalizationService.Source("Message.QuarantineIsOnAnotherVolumeTheMoveWas");
        }

        if (!VerifyTrustedStagingSecurity(stagingRoot))
        {
            pins.Dispose();
            return LocalizationService.Source("Message.Supervised.AccessDenied");
        }

        var gateHandle = TryAcquireStagingLock(stagingRoot);
        if (gateHandle is null)
        {
            pins.Dispose();
            return new Win32Exception(ErrorSharingViolation).Message;
        }

        stagingPins = pins;
        stagingLock = gateHandle;
        return null;
    }

    private static string? ResolveStagingRootPath(string fullOrigin)
    {
        var originRoot = Path.GetPathRoot(fullOrigin);
        if (string.IsNullOrEmpty(originRoot))
        {
            return null;
        }

        if (Environment.IsPrivilegedProcess)
        {
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            return programFiles.Length > 0 && string.Equals(Path.GetPathRoot(programFiles), originRoot, StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(programFiles, "WinCoreManager.RecycleStaging")
                : Path.Combine(originRoot, "WinCoreManager.RecycleStaging");
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (localAppData.Length > 0 && string.Equals(Path.GetPathRoot(localAppData), originRoot, StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(localAppData, "WinCoreManager", "RecycleStaging");
        }

        var tempPath = Path.GetTempPath();
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return tempPath.Length > 0 && userProfile.Length > 0
            && string.Equals(Path.GetPathRoot(tempPath), originRoot, StringComparison.OrdinalIgnoreCase)
            && ResiduePathRules.IsSameOrUnder(tempPath, userProfile)
            ? Path.Combine(tempPath, "WinCoreManager.RecycleStaging")
            : null;
    }

    private bool VerifyTrustedStagingSecurity(string stagingRoot)
    {
        try
        {
            var descriptor = MachineUninstallAcl.ReadFile(stagingRoot);
            if (descriptor.Owner is not { } owner)
            {
                return false;
            }

            if (Environment.IsPrivilegedProcess && _customStagingRoot is null)
            {
                return TrustedMachineOwners.Contains(owner.Value) && IsAdministratorControlledChain(stagingRoot);
            }

            if (TrustedMachineOwners.Contains(owner.Value))
            {
                return true;
            }

            using var identity = WindowsIdentity.GetCurrent();
            return identity.User is { } currentUser && string.Equals(owner.Value, currentUser.Value, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    internal static bool IsAdministratorControlledChain(string folder)
    {
        const uint writeOrReplace = ChangeSecurityOrDelete | 0x156;
        for (var current = new DirectoryInfo(folder); current is not null; current = current.Parent)
        {
            var mask = current.Parent is null ? ChangeSecurityOrDelete | 0x40 : writeOrReplace;
            var acl = MachineUninstallAcl.ReadFile(current.FullName);
            if (!MachineUninstallAcl.IsAdministratorControlled(acl, mask, registry: false, allowLegacyTerminalAce: false, inheritedOnly: false))
            {
                return false;
            }
        }

        return true;
    }

    internal static void CreateProtectedDirectory(string path) =>
        CreateProtectedDirectory(path, Environment.IsPrivilegedProcess);

    internal static void CreateProtectedDirectory(string path, bool adminOnly)
    {
        var security = BuildProtectedStagingSecurity(adminOnly);
        FileSystemAclExtensions.CreateDirectory(security, path);
    }

    private static void HardenExistingStagingDirectory(string path)
    {
        var info = new DirectoryInfo(path);
        var existing = info.GetAccessControl(AccessControlSections.Access);
        if (!existing.AreAccessRulesProtected)
        {
            info.SetAccessControl(BuildProtectedStagingSecurity(Environment.IsPrivilegedProcess));
        }
    }

    private static DirectorySecurity BuildProtectedStagingSecurity(bool adminOnly)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags Inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            FileSystemRights.FullControl, Inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            FileSystemRights.FullControl, Inherit, PropagationFlags.None, AccessControlType.Allow));

        if (adminOnly)
        {
            if (Environment.IsPrivilegedProcess)
            {
                // An elevated token may default the owner to the user SID, whose standard token could rewrite the DACL.
                security.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
            }
        }
        else
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (identity.User is { } userSid)
            {
                security.AddAccessRule(new FileSystemAccessRule(
                    userSid, FileSystemRights.FullControl, Inherit, PropagationFlags.None, AccessControlType.Allow));
            }
        }

        return security;
    }

    private static SafeFileHandle? TryAcquireStagingLock(string stagingRoot)
    {
        var lockPath = Path.Combine(stagingRoot, "staging.lock");
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var handle = CreateFileW(@"\\?\" + lockPath, GenericReadWrite, 0, IntPtr.Zero, OpenAlways,
                FlagOpenReparsePoint, IntPtr.Zero);
            if (!handle.IsInvalid)
            {
                if (GetFileType(handle) == FileTypeDisk
                    && GetFileAttributeTagInfo(handle, FileAttributeTagInfoClass, out var tag, sizeof(uint) * 2)
                    && (tag.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0)
                {
                    return handle;
                }

                handle.Dispose();
                return null;
            }

            if (Marshal.GetLastWin32Error() != ErrorSharingViolation)
            {
                handle.Dispose();
                return null;
            }

            handle.Dispose();
            Thread.Sleep(50);
        }

        return null;
    }

    private static int ReconcilePendingLocked(string stagingRoot)
    {
        var restored = 0;
        IEnumerable<string> journals;
        try
        {
            journals = Directory.EnumerateFiles(stagingRoot, "*.json", SearchOption.TopDirectoryOnly).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }

        foreach (var journalFile in journals)
        {
            try
            {
                using var stream = new FileStream(journalFile, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length is < 2 or > 16_384)
                {
                    continue;
                }

                var journal = JsonSerializer.Deserialize<SupervisedStagingJournal>(stream);
                if (journal is null
                    || !Guid.TryParseExact(journal.OperationId, "N", out _)
                    || !ResiduePathRules.TryNormalize(journal.OriginalPath, out var originalPath)
                    || !ResiduePathRules.TryNormalize(journal.StagedPath, out var stagedPath))
                {
                    continue;
                }

                var expectedOpDir = Path.Combine(stagingRoot, journal.OperationId);
                if (!string.Equals(Path.GetDirectoryName(stagedPath), expectedOpDir, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var expectedIdentity = new DirectoryIdentity(
                    journal.VolumeSerialNumber, new UInt128(journal.FileIdHigh, journal.FileIdLow));
                var currentStaged = ReadIdentity(stagedPath, out var openError);
                if (currentStaged is null && openError is ErrorFileNotFound or ErrorPathNotFound)
                {
                    stream.Dispose();
                    TryDeleteEmptyDirectory(expectedOpDir);
                    if (!Directory.Exists(expectedOpDir))
                    {
                        TryDeleteFile(journalFile);
                    }
                    continue;
                }

                if (currentStaged == expectedIdentity && TryRestoreStagedToOrigin(stagedPath, originalPath, expectedIdentity))
                {
                    stream.Dispose();
                    TryDeleteEmptyDirectory(expectedOpDir);
                    if (!Directory.Exists(expectedOpDir))
                    {
                        TryDeleteFile(journalFile);
                    }
                    restored++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
            }
        }

        return restored;
    }

    private static bool TryRestoreStagedToOrigin(string stagedPath, string fullOrigin, DirectoryIdentity approved)
    {
        if (!TryPinAncestors(fullOrigin, out var originPins, out _))
        {
            return false;
        }

        using (originPins)
        {
            // Se qualquer item já ocupar a origem, nunca sobrescreve nem desloca o novo conteúdo.
            using var existingProbe = OpenNoFollow(fullOrigin, FileReadAttributes, FileShareAll);
            if (!existingProbe.IsInvalid || Marshal.GetLastWin32Error() != ErrorFileNotFound)
            {
                return false;
            }

            using var stagedHandle = OpenNoFollow(stagedPath, DeleteAccess | FileReadAttributes | Synchronize, FileShareReadWrite);
            if (stagedHandle.IsInvalid
                || ValidateOpenedDirectory(stagedHandle, stagedPath, out var stagedIdentity) is not null
                || stagedIdentity != approved)
            {
                return false;
            }

            if (TryRenameByHandleNoReplace(stagedHandle, fullOrigin) is not null)
            {
                return false;
            }

            return ValidateOpenedDirectory(stagedHandle, fullOrigin, out var restoredIdentity) is null
                && restoredIdentity == approved;
        }
    }

    private static bool TryPinAncestors(string targetFullPath, out DirectoryChainPin? pins, out string? problem)
    {
        var parent = Path.GetDirectoryName(targetFullPath);
        if (string.IsNullOrEmpty(parent))
        {
            pins = null;
            problem = LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview");
            return false;
        }

        return TryPinDirectoryAndAncestors(parent, out pins, out problem);
    }

    private static bool TryPinDirectoryAndAncestors(string directoryFullPath, out DirectoryChainPin? pins, out string? problem)
    {
        pins = null;
        problem = null;
        var root = Path.GetPathRoot(directoryFullPath);
        if (string.IsNullOrEmpty(root))
        {
            problem = LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview");
            return false;
        }

        var segments = new Stack<string>();
        for (var current = Path.TrimEndingDirectorySeparator(directoryFullPath);
             !string.IsNullOrEmpty(current) && !string.Equals(current + Path.DirectorySeparatorChar, root, StringComparison.OrdinalIgnoreCase)
             && !string.Equals(current, root, StringComparison.OrdinalIgnoreCase);
             current = Path.GetDirectoryName(current))
        {
            segments.Push(current);
        }

        var handles = new List<SafeFileHandle>(segments.Count + 1);
        try
        {
            var rootHandle = CreateFileW(@"\\?\" + root, FileReadAttributes, FileShareAll, IntPtr.Zero, OpenExisting,
                FlagBackupSemantics | FlagOpenReparsePoint, IntPtr.Zero);
            if (rootHandle.IsInvalid)
            {
                var err = Marshal.GetLastWin32Error();
                rootHandle.Dispose();
                problem = DescribeOpenError(err);
                return false;
            }
            handles.Add(rootHandle);

            var normalizedRoot = Path.TrimEndingDirectorySeparator(root);
            FileAttributeTagInfo rootAttr = default;
            if (GetFileType(rootHandle) != FileTypeDisk
                || !GetFileAttributeTagInfo(rootHandle, FileAttributeTagInfoClass, out rootAttr, sizeof(uint) * 2)
                || rootAttr.Attributes.HasFlag(FileAttributes.ReparsePoint)
                || !rootAttr.Attributes.HasFlag(FileAttributes.Directory)
                || ReadFinalPath(rootHandle) is not { } rootFinal
                || !string.Equals(Path.TrimEndingDirectorySeparator(rootFinal), normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                problem = rootAttr.Attributes.HasFlag(FileAttributes.ReparsePoint)
                    ? LocalizationService.Source("Message.ReparsePointSymlinkOrJunctionTheOperationCould")
                    : LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview");
                DisposeHandlesReverse(handles);
                return false;
            }

            while (segments.TryPop(out var segment))
            {
                // FILE_TRAVERSE sem FILE_SHARE_DELETE impede renomeação ou exclusão de qualquer ancestral fixado.
                var handle = OpenNoFollow(segment, FileTraverse | FileReadAttributes, FileShareReadWrite);
                if (handle.IsInvalid)
                {
                    var err = Marshal.GetLastWin32Error();
                    handle.Dispose();
                    problem = DescribeOpenError(err);
                    DisposeHandlesReverse(handles);
                    return false;
                }
                handles.Add(handle);

                var validation = ValidateOpenedDirectory(handle, segment, out _);
                if (validation is not null)
                {
                    problem = validation;
                    DisposeHandlesReverse(handles);
                    return false;
                }
            }

            pins = new DirectoryChainPin(handles);
            return true;
        }
        catch
        {
            DisposeHandlesReverse(handles);
            throw;
        }
    }

    private sealed class DirectoryChainPin(List<SafeFileHandle> handles) : IDisposable
    {
        public SafeFileHandle LeafHandle => handles[^1];

        public void Dispose() => DisposeHandlesReverse(handles);
    }

    private static void DisposeHandlesReverse(List<SafeFileHandle> handles)
    {
        for (var i = handles.Count - 1; i >= 0; i--)
        {
            handles[i].Dispose();
        }
        handles.Clear();
    }

    private static string? ValidateOpenedDirectory(SafeFileHandle handle, string expectedFullPath, out DirectoryIdentity? identity)
    {
        identity = null;
        if (GetFileType(handle) != FileTypeDisk)
        {
            return LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview");
        }

        if (!GetFileAttributeTagInfo(handle, FileAttributeTagInfoClass, out var attributes, sizeof(uint) * 2))
        {
            return DescribeOpenError(Marshal.GetLastWin32Error());
        }

        if (attributes.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return LocalizationService.Source("Message.ReparsePointSymlinkOrJunctionTheOperationCould");
        }

        if (!attributes.Attributes.HasFlag(FileAttributes.Directory))
        {
            return LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview");
        }

        var finalPath = ReadFinalPath(handle);
        if (finalPath is null || !string.Equals(Path.TrimEndingDirectorySeparator(finalPath), expectedFullPath, StringComparison.OrdinalIgnoreCase))
        {
            return LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview");
        }

        identity = ReadIdentityFromHandle(handle);
        return identity is null
            ? LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview")
            : null;
    }

    private static string? TryRenameByHandleNoReplace(SafeFileHandle handle, string destinationFullPath)
    {
        var name = Encoding.Unicode.GetBytes(@"\\?\" + destinationFullPath);
        var lengthOffset = IntPtr.Size * 2;
        var nameOffset = lengthOffset + sizeof(uint);
        var buffer = new byte[nameOffset + name.Length + sizeof(char)];
        // Flags / ReplaceIfExists permanece 0: nunca substitui entrada existente no destino.
        BitConverter.TryWriteBytes(buffer.AsSpan(lengthOffset), name.Length);
        name.CopyTo(buffer, nameOffset);

        if (SetFileInformationByHandle(handle, FileRenameInfoClass, buffer, (uint)buffer.Length))
        {
            return null;
        }

        var error = Marshal.GetLastWin32Error();
        return error switch
        {
            ErrorNotSameDevice => LocalizationService.Source("Message.QuarantineIsOnAnotherVolumeTheMoveWas"),
            ErrorFileExists or ErrorAlreadyExists => LocalizationService.Source("Message.TheTargetAlreadyExistsNothingWasOverwritten"),
            ErrorAccessDenied => LocalizationService.Source("Message.Supervised.AccessDenied"),
            _ => new Win32Exception(error).Message,
        };
    }

    private static void WriteJournalDurable(string path, SupervisedStagingJournal journal)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(journal);
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    private static (ulong High, ulong Low) SplitFileId(UInt128 fileId) =>
        ((ulong)(fileId >> 64), (ulong)fileId);

    private static void TryDeleteEmptyDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
            {
                Directory.Delete(path, recursive: false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static SafeFileHandle OpenNoFollow(string fullPath, uint access, uint share) =>
        CreateFileW(@"\\?\" + fullPath, access, share, IntPtr.Zero, OpenExisting,
            FlagBackupSemantics | FlagOpenReparsePoint, IntPtr.Zero);

    /// <summary>Identidade do objeto no caminho, sem seguir junction/symlink.</summary>
    private static DirectoryIdentity? ReadIdentity(string path, out int openError, bool files = false)
    {
        var prefixed = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path : @"\\?\" + path;
        using var handle = CreateFileW(prefixed, FileReadAttributes, FileShareAll, IntPtr.Zero, OpenExisting,
            FlagBackupSemantics | FlagOpenReparsePoint, IntPtr.Zero);
        openError = handle.IsInvalid ? Marshal.GetLastWin32Error() : 0;
        if (handle.IsInvalid
            || GetFileType(handle) != FileTypeDisk
            || !GetFileAttributeTagInfo(handle, FileAttributeTagInfoClass, out var attributes, sizeof(uint) * 2)
            || attributes.Attributes.HasFlag(FileAttributes.ReparsePoint) || !files && !attributes.Attributes.HasFlag(FileAttributes.Directory))
        {
            return null;
        }

        return ReadIdentityFromHandle(handle);
    }

    private static DirectoryIdentity? ReadIdentityFromHandle(SafeFileHandle handle) =>
        GetFileInformationByHandleEx(handle, FileIdInfoClass, out var info, (uint)Marshal.SizeOf<FileIdInfo>())
            ? new(info.VolumeSerialNumber, new UInt128(info.FileIdHigh, info.FileIdLow))
            : null;

    private static string? ShellItemPath(IntPtr shellItem)
    {
        if (shellItem == IntPtr.Zero)
        {
            return null;
        }

        var getDisplayName = GetVtableDelegate<GetDisplayNameSignature>(Marshal.ReadIntPtr(shellItem), SlotGetDisplayName);
        if (getDisplayName(shellItem, SigdnFileSysPath, out var name) < 0 || name == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(name);
        }
        finally
        {
            Marshal.FreeCoTaskMem(name);
        }
    }

    private static string DescribeOpenError(int win32Error) => win32Error switch
    {
        ErrorFileNotFound or ErrorPathNotFound => LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview"),
        ErrorAccessDenied => LocalizationService.Source("Message.Supervised.AccessDenied"),
        _ => new Win32Exception(win32Error).Message,
    };

    internal static bool IsCancelledHresult(int hresult) =>
        hresult is HresultCancelled or CopyEngineUserCancelled;

    internal static string DescribeHresult(int hresult) => hresult switch
    {
        HresultAccessDenied or CopyEngineRequiresElevation or CopyEngineAccessDeniedReadOnly =>
            LocalizationService.Source("Message.Supervised.AccessDenied"),
        HresultCancelled or CopyEngineUserCancelled =>
            LocalizationService.Source("Message.Supervised.Cancelled"),
        CopyEngineRecycleForceNuke or CopyEngineRecycleBinNotFound =>
            LocalizationService.Source("Message.Supervised.BinUnavailable"),
        CopyEngineRecycleSizeTooBig or CopyEngineRecyclePathTooLong =>
            LocalizationService.Source("Message.Supervised.PermanentDeleteRefused"),
        CopyEngineSharingViolationSrc =>
            new Win32Exception(ErrorSharingViolation).Message,
        _ => new Win32Exception(hresult).Message,
    };

    private static ProgramDataRemovalResult Failed(string detail) => new(ProgramDataRemovalOutcome.Failed, detail);

    private static bool IsNukeOnDelete(string volumeRoot)
    {
        if (HasPolicyFlag(Microsoft.Win32.Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoRecycleFiles")
            || HasPolicyFlag(Microsoft.Win32.Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoRecycleFiles")
            || HasPolicyFlag(Microsoft.Win32.Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket", "NukeOnDelete"))
        {
            return true;
        }

        var builder = new StringBuilder(70);
        if (!GetVolumeNameForVolumeMountPointW(volumeRoot, builder, (uint)builder.Capacity))
        {
            return false;
        }

        var volume = builder.ToString();
        var start = volume.IndexOf('{');
        var end = volume.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            return false;
        }

        var volumeGuid = volume[start..(end + 1)];
        return IsVolumeBitBucketDisabled(Microsoft.Win32.Registry.CurrentUser, volumeGuid)
            || IsVolumeBitBucketDisabled(Microsoft.Win32.Registry.LocalMachine, volumeGuid);
    }

    private static bool HasPolicyFlag(Microsoft.Win32.RegistryKey hive, string subKey, string valueName)
    {
        using var key = hive.OpenSubKey(subKey);
        return key?.GetValue(valueName) is int flag && flag != 0;
    }

    private static bool IsVolumeBitBucketDisabled(Microsoft.Win32.RegistryKey hive, string volumeGuid)
    {
        using var key = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + volumeGuid);
        if (key is null)
        {
            return false;
        }

        return (key.GetValue("NukeOnDelete") is int nuke && nuke != 0)
            || (key.GetValue("MaxCapacity") is int capacity && capacity == 0);
    }

    private static string? ReadFinalPath(SafeFileHandle handle)
    {
        var builder = new StringBuilder(1024);
        var size = GetFinalPathNameByHandleW(handle, builder, (uint)builder.Capacity, 0);
        if (size > builder.Capacity)
        {
            builder = new StringBuilder((int)size);
            size = GetFinalPathNameByHandleW(handle, builder, (uint)builder.Capacity, 0);
        }

        if (size == 0)
        {
            return null;
        }

        var final = builder.ToString();
        if (final.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return final.StartsWith(@"\\?\", StringComparison.Ordinal) ? final[4..] : final;
    }

    // ------------------------------------------------------------- Interop COM e Win32

    [ComImport]
    [Guid("d594d0d8-8da7-457b-b3b4-ce5dbaac0b88")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ITransferAdviseSink
    {
        [PreserveSig] int UpdateProgress(ulong sizeCurrent, ulong sizeTotal, int filesCurrent, int filesTotal, int foldersCurrent, int foldersTotal);
        [PreserveSig] int UpdateTransferState(uint state);
        [PreserveSig] int ConfirmOverwrite(IntPtr source, IntPtr destParent, IntPtr name);
        [PreserveSig] int ConfirmEncryptionLoss(IntPtr source);
        [PreserveSig] int FileFailure(IntPtr item, IntPtr itemName, int error, IntPtr rename, uint renameLength);
        [PreserveSig] int SubStreamFailure(IntPtr item, IntPtr streamName, int error);
        [PreserveSig] int PropertyFailure(IntPtr item, IntPtr propertyKey, int error);
    }

    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    internal sealed class TransferAdviseSink : ITransferAdviseSink
    {
        internal bool Aborted { get; private set; }
        internal int FailureHresult { get; private set; }

        public int UpdateProgress(ulong sizeCurrent, ulong sizeTotal, int filesCurrent, int filesTotal, int foldersCurrent, int foldersTotal) => 0;
        public int UpdateTransferState(uint state) => 0;

        public int ConfirmOverwrite(IntPtr source, IntPtr destParent, IntPtr name)
        {
            Aborted = true;
            return CopyEngineUserCancelled;
        }

        public int ConfirmEncryptionLoss(IntPtr source)
        {
            Aborted = true;
            return CopyEngineUserCancelled;
        }

        public int FileFailure(IntPtr item, IntPtr itemName, int error, IntPtr rename, uint renameLength) =>
            RecordFailure(error);

        public int SubStreamFailure(IntPtr item, IntPtr streamName, int error) =>
            RecordFailure(error);

        public int PropertyFailure(IntPtr item, IntPtr propertyKey, int error) =>
            RecordFailure(error);

        private int RecordFailure(int error)
        {
            Aborted = true;
            if (FailureHresult >= 0)
            {
                FailureHresult = error < 0 ? error : unchecked((int)0x80004005);
            }

            return CopyEngineUserCancelled;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDisplayNameSignature(IntPtr self, uint sigdn, out IntPtr name);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int BindToHandlerSignature(IntPtr self, IntPtr bindContext, ref Guid bhid, ref Guid riid, out IntPtr handler);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int TransferAdviseSignature(IntPtr self, IntPtr sink, out uint cookie);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int TransferUnadviseSignature(IntPtr self, uint cookie);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int TransferRecycleItemSignature(IntPtr self, IntPtr source, IntPtr parentDest, uint flags, out IntPtr newDest);

    private static TDelegate GetVtableDelegate<TDelegate>(IntPtr vtable, int slot) where TDelegate : class =>
        Marshal.GetDelegateForFunctionPointer<TDelegate>(Marshal.ReadIntPtr(vtable, slot * IntPtr.Size));

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdInfo
    {
        public ulong VolumeSerialNumber;
        public ulong FileIdLow;
        public ulong FileIdHigh;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAttributeTagInfo
    {
        public FileAttributes Attributes;
        public uint ReparseTag;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShQueryRbInfo
    {
        public uint CbSize;
        public long SizeBytes;
        public long NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHCreateItemFromParsingName(
        string path, IntPtr bindContext, ref Guid interfaceId, out IntPtr item);

    [DllImport("shell32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHGetKnownFolderItem(
        ref Guid folderId, uint flags, IntPtr token, ref Guid interfaceId, out IntPtr item);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHQueryRecycleBin(string rootPath, ref ShQueryRbInfo info);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(
        string name, uint access, uint share, IntPtr securityAttributes, uint disposition,
        uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFileType(SafeFileHandle handle);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileAttributeTagInfo(
        SafeFileHandle handle, int informationClass, out FileAttributeTagInfo information, uint bufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle handle, int informationClass, out FileIdInfo information, uint bufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(
        SafeFileHandle handle, int informationClass, byte[] information, uint bufferSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPointW(
        string mountPoint, StringBuilder volumeName, uint bufferLength);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFinalPathNameByHandleW(
        SafeFileHandle handle, StringBuilder buffer, uint bufferLength, uint flags);
}
