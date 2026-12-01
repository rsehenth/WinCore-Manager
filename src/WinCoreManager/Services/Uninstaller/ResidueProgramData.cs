using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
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

public sealed record ProgramDataRemovalResult(ProgramDataRemovalOutcome Outcome, string Detail);

/// <summary>
/// Identidade de um objeto do sistema de arquivos (série do volume + FileId de 128 bits). Não muda
/// quando a pasta é renomeada ou movida para a Lixeira no mesmo volume; muda quando outra pasta
/// ocupa o mesmo caminho.
/// </summary>
public sealed record DirectoryIdentity(ulong VolumeSerialNumber, UInt128 FileId);

/// <summary>
/// Remoção supervisionada de pastas de resíduo em ProgramData: a única operação destrutiva
/// desta rota é o envio à Lixeira por IFileOperation. Nunca há exclusão permanente nem
/// substituição por outro mecanismo em caso de falha.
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
    /// Envia à Lixeira somente o objeto aprovado: a identidade é conferida antes, imediatamente antes
    /// do shell mover o item (PreDeleteItem) e no item criado na Lixeira (PostDeleteItem).
    /// </summary>
    ProgramDataRemovalResult RemoveToRecycleBin(string directoryPath, DirectoryIdentity approved);
}

/// <summary>
/// Prova de identidade da operação nativa: recusa o item se, no instante do envio, o caminho já não
/// contém o objeto aprovado, e só declara sucesso quando o item que chegou à Lixeira é esse objeto.
/// Contagem global da Lixeira não é usada como prova.
/// </summary>
internal sealed class RecycleIdentityGuard(string path, DirectoryIdentity approved, Func<string, DirectoryIdentity?> readIdentity)
{
    private bool _approvedOnce;
    private bool _permanentRefused;
    private bool _substituted;
    private bool _deleteReported;
    private int _deleteResult;
    private string? _recycledPath;

    internal string Path { get; } = path;

    /// <summary>
    /// Chamado pelo shell antes de cada item (PreDeleteItem); false aborta o item. Só a própria pasta
    /// aprovada, uma única vez e como envio à Lixeira é aceita: se o shell não puder reciclar e passar a
    /// excluir item a item (caminho permanente), cada item é recusado — mesmo após confirmação nativa.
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

    /// <summary>Chamado pelo shell após o envio (PostDeleteItem) com o item criado na Lixeira.</summary>
    internal void Deleted(int result, string? recycledPath)
    {
        _deleteReported = true;
        _deleteResult = result;
        _recycledPath = recycledPath;
    }

    internal ProgramDataRemovalResult Verdict(int performResult, bool aborted)
    {
        if (_permanentRefused)
        {
            return Failed(LocalizationService.Source("Message.Supervised.PermanentDeleteRefused"));
        }

        if (_substituted)
        {
            return Failed(LocalizationService.Source("Message.Supervised.IdentityChanged"));
        }

        // Sem a conferência do PreDeleteItem não há prova de identidade no instante do envio.
        if (!_deleteReported || !_approvedOnce)
        {
            if (performResult == WindowsRecycleRemover.HresultCancelled || aborted)
            {
                return new(ProgramDataRemovalOutcome.Cancelled, LocalizationService.Source("Message.Supervised.Cancelled"));
            }

            return Failed(performResult < 0
                ? WindowsRecycleRemover.DescribeHresult(performResult)
                : LocalizationService.Source("Message.Supervised.NotConfirmed"));
        }

        // HRESULT de sucesso não é só S_OK: para pastas o shell devolve COPYENGINE_S_DONT_PROCESS_CHILDREN.
        if (_deleteResult < 0)
        {
            return _deleteResult == WindowsRecycleRemover.HresultCancelled
                ? new(ProgramDataRemovalOutcome.Cancelled, LocalizationService.Source("Message.Supervised.Cancelled"))
                : Failed(WindowsRecycleRemover.DescribeHresult(_deleteResult));
        }

        // Sem item na Lixeira, ou item de outra identidade: nunca é sucesso.
        if (_recycledPath is null || readIdentity(_recycledPath) != approved)
        {
            return Failed(LocalizationService.Source(_recycledPath is null
                ? "Message.Supervised.NotConfirmed"
                : "Message.Supervised.RecycledOtherObject"));
        }

        return readIdentity(Path) == approved
            ? Failed(LocalizationService.Source("Message.Supervised.NotConfirmed"))
            : new(ProgramDataRemovalOutcome.SentToRecycleBin, string.Empty);
    }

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

internal sealed class WindowsRecycleRemover : IResidueRecycleRemover
{
    private const uint FofSilent = 0x4;
    private const uint FofNoConfirmation = 0x10;
    private const uint FofAllowUndo = 0x40;
    private const uint FofNoErrorUi = 0x400;
    private const uint FofNoConnectedElements = 0x2000;
    private const uint TsfDeleteRecycleIfPossible = 0x80;
    private const uint FofxRecycleOnDelete = 0x00080000;
    internal const int HresultCancelled = unchecked((int)0x800704C7);
    private const int HresultAccessDenied = unchecked((int)0x80070005);
    private const uint FileReadAttributes = 0x80;
    private const uint DeleteAccess = 0x00010000;
    private const uint FileShareAll = 1 | 2 | 4;
    private const uint OpenExisting = 3;
    private const uint FlagBackupSemantics = 0x02000000;
    private const uint FlagOpenReparsePoint = 0x00200000;
    private const int FileIdInfoClass = 18;
    private const uint SigdnFileSysPath = 0x80058000;
    private static readonly Guid FileOperationClsid = new("3AD05575-8857-4850-9277-11B85BDB8E09");

    // Uma operação por vez: duas remoções concorrentes do mesmo objeto nunca correm em paralelo.
    private static readonly Lock OperationGate = new();

    private readonly Func<RecycleIdentityGuard, ProgramDataRemovalResult> _shell;

    public WindowsRecycleRemover() : this(null)
    {
    }

    /// <summary>Testes substituem a operação do shell; o padrão é IFileOperation real.</summary>
    internal WindowsRecycleRemover(Func<RecycleIdentityGuard, ProgramDataRemovalResult>? shell) =>
        _shell = shell ?? PerformRecycleDelete;

    public DirectoryIdentity? CaptureIdentity(string directoryPath)
    {
        try
        {
            return ReadIdentity(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directoryPath)));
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

            // Política do volume: NukeOnDelete ou MaxCapacity=0 desativam a Lixeira — a operação é cancelada
            // em vez de arriscar exclusão permanente.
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
            using var handle = OpenDirectory(full, DeleteAccess);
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

    private ProgramDataRemovalResult RemoveApproved(string directoryPath, DirectoryIdentity approved)
    {
        var identityProblem = VerifyDirectoryIdentity(directoryPath);
        if (identityProblem is not null)
        {
            return new(ProgramDataRemovalOutcome.Failed, identityProblem);
        }

        // Mesmo caminho, outro objeto (pasta recriada/substituída após a aprovação): recusa.
        if (CaptureIdentity(directoryPath) != approved)
        {
            return new(ProgramDataRemovalOutcome.Failed,
                LocalizationService.Source("Message.Supervised.IdentityChanged"));
        }

        if (!IsRecycleBinAvailable(directoryPath))
        {
            return new(ProgramDataRemovalOutcome.Failed,
                LocalizationService.Source("Message.Supervised.BinUnavailable"));
        }

        var guard = new RecycleIdentityGuard(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(directoryPath)), approved, CaptureIdentity);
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
                result = new(ProgramDataRemovalOutcome.Failed, ex.Message);
            }
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return result ?? new(ProgramDataRemovalOutcome.Failed,
            LocalizationService.Source("Message.Supervised.NotConfirmed"));
    }

    // ------------------------------------------------------------- Operação shell

    // Índices de vtable de IFileOperation (3 slots de IUnknown + ordem do IDL: NewItem existe
    // entre DeleteItems e PerformOperations — omiti-lo desloca a tabela e trava o processo).
    private const int SlotSetOperationFlags = 5;
    private const int SlotDeleteItem = 18;
    private const int SlotPerformOperations = 21;
    private const int SlotGetAnyOperationsAborted = 22;

    private static ProgramDataRemovalResult PerformRecycleDelete(RecycleIdentityGuard guard) =>
        PerformShellDelete(guard, FofAllowUndo | FofxRecycleOnDelete);

    /// <summary>
    /// Operação do shell com o sink da guarda. Produção usa somente as flags de reciclagem; os testes
    /// passam 0 para forçar o caminho permanente do shell e provar que a guarda recusa cada item.
    /// </summary>
    internal static ProgramDataRemovalResult PerformShellDelete(RecycleIdentityGuard guard, uint recycleFlags)
    {
        var path = guard.Path;
        // Sem FOF_WANTNUKEWARNING: o WinCore nunca oferece exclusão permanente; se o shell não puder
        // reciclar, a guarda recusa no PreDeleteItem.
        var operationFlags = FofSilent | FofNoConfirmation | FofNoErrorUi | FofNoConnectedElements | recycleFlags;
        var classId = FileOperationClsid;
        var iidIFileOperation = IidIFileOperation;
        var creation = CoCreateInstance(ref classId, IntPtr.Zero, ClsctxInprocServer,
            ref iidIFileOperation, out var operation);
        if (creation != 0 || operation == IntPtr.Zero)
        {
            return new(ProgramDataRemovalOutcome.Failed, DescribeHresult(creation));
        }

        try
        {
            // Chamadas diretas pela vtable: sem RCW do CLR, cujo ciclo de vida com este objeto
            // encerra o processo com erro interno no release.
            var vtable = Marshal.ReadIntPtr(operation);
            var setOperationFlags = GetVtableDelegate<SetOperationFlagsSignature>(vtable, SlotSetOperationFlags);
            var deleteItem = GetVtableDelegate<DeleteItemSignature>(vtable, SlotDeleteItem);
            var performOperations = GetVtableDelegate<PerformOperationsSignature>(vtable, SlotPerformOperations);
            var getAnyOperationsAborted = GetVtableDelegate<GetAnyOperationsAbortedSignature>(vtable, SlotGetAnyOperationsAborted);

            var flags = setOperationFlags(operation, operationFlags);
            if (flags != 0)
            {
                return new(ProgramDataRemovalOutcome.Failed, DescribeHresult(flags));
            }

            var iidIShellItem = IidIShellItem;
            SHCreateItemFromParsingName(path, IntPtr.Zero, ref iidIShellItem, out var item);
            if (item == IntPtr.Zero)
            {
                return new(ProgramDataRemovalOutcome.Failed,
                    LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview"));
            }

            var sink = new ProgressSink(guard);
            var sinkPointer = Marshal.GetComInterfaceForObject<ProgressSink, IFileOperationProgressSink>(sink);
            try
            {
                // O sink acompanha o item: PreDeleteItem confere a identidade no instante do envio e
                // PostDeleteItem entrega o item criado na Lixeira para a prova final.
                var delete = deleteItem(operation, item, sinkPointer);
                if (delete != 0)
                {
                    return new(ProgramDataRemovalOutcome.Failed, DescribeHresult(delete));
                }

                var performed = performOperations(operation);
                var abortedHr = getAnyOperationsAborted(operation, out var aborted);
                return guard.Verdict(performed, abortedHr == 0 && aborted);
            }
            finally
            {
                Marshal.Release(sinkPointer);
                GC.KeepAlive(sink);
                Marshal.Release(item);
            }
        }
        finally
        {
            Marshal.Release(operation);
        }
    }

    /// <summary>Identidade do objeto no caminho, sem seguir junction/symlink.</summary>
    private static DirectoryIdentity? ReadIdentity(string path)
    {
        using var handle = CreateFileW(path, FileReadAttributes, FileShareAll, IntPtr.Zero, OpenExisting,
            FlagBackupSemantics | FlagOpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid
            || !GetFileInformationByHandleEx(handle, FileIdInfoClass, out var info, (uint)Marshal.SizeOf<FileIdInfo>()))
        {
            return null;
        }

        return new(info.VolumeSerialNumber, new UInt128(info.FileIdHigh, info.FileIdLow));
    }

    private static string? ShellItemPath(IntPtr shellItem)
    {
        if (shellItem == IntPtr.Zero)
        {
            return null;
        }

        var getDisplayName = GetVtableDelegate<GetDisplayNameSignature>(Marshal.ReadIntPtr(shellItem), SlotGetDisplayName);
        if (getDisplayName(shellItem, SigdnFileSysPath, out var name) != 0 || name == IntPtr.Zero)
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

    // IShellItem: IUnknown (3) + BindToHandler + GetParent → GetDisplayName no slot 5.
    private const int SlotGetDisplayName = 5;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDisplayNameSignature(IntPtr self, uint sigdn, out IntPtr name);

    [ComImport]
    [Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint flags, IntPtr item, IntPtr newName);
        [PreserveSig] int PostRenameItem(uint flags, IntPtr item, IntPtr newName, int result, IntPtr created);
        [PreserveSig] int PreMoveItem(uint flags, IntPtr item, IntPtr destination, IntPtr newName);
        [PreserveSig] int PostMoveItem(uint flags, IntPtr item, IntPtr destination, IntPtr newName, int result, IntPtr created);
        [PreserveSig] int PreCopyItem(uint flags, IntPtr item, IntPtr destination, IntPtr newName);
        [PreserveSig] int PostCopyItem(uint flags, IntPtr item, IntPtr destination, IntPtr newName, int result, IntPtr created);
        [PreserveSig] int PreDeleteItem(uint flags, IntPtr item);
        [PreserveSig] int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr created);
        [PreserveSig] int PreNewItem(uint flags, IntPtr destination, IntPtr newName);
        [PreserveSig] int PostNewItem(uint flags, IntPtr destination, IntPtr newName, IntPtr templateName, uint attributes, int result, IntPtr created);
        [PreserveSig] int UpdateProgress(uint workTotal, uint workSoFar);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }

    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    internal sealed class ProgressSink(RecycleIdentityGuard guard) : IFileOperationProgressSink
    {
        // Envio à Lixeira chega com TSF_DELETE_RECYCLE_IF_POSSIBLE; o caminho permanente chega sem ela e,
        // além disso, avisa cada item interno antes de excluí-lo (comprovado com o shell real nos testes).
        public int PreDeleteItem(uint flags, IntPtr item) =>
            guard.AllowDelete(ShellItemPath(item), (flags & TsfDeleteRecycleIfPossible) != 0) ? 0 : HresultCancelled;

        public int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr created)
        {
            guard.Deleted(result, ShellItemPath(created));
            return 0;
        }

        public int StartOperations() => 0;
        public int FinishOperations(int result) => 0;
        public int PreRenameItem(uint flags, IntPtr item, IntPtr newName) => 0;
        public int PostRenameItem(uint flags, IntPtr item, IntPtr newName, int result, IntPtr created) => 0;
        public int PreMoveItem(uint flags, IntPtr item, IntPtr destination, IntPtr newName) => 0;
        public int PostMoveItem(uint flags, IntPtr item, IntPtr destination, IntPtr newName, int result, IntPtr created) => 0;
        public int PreCopyItem(uint flags, IntPtr item, IntPtr destination, IntPtr newName) => 0;
        public int PostCopyItem(uint flags, IntPtr item, IntPtr destination, IntPtr newName, int result, IntPtr created) => 0;
        public int PreNewItem(uint flags, IntPtr destination, IntPtr newName) => 0;
        public int PostNewItem(uint flags, IntPtr destination, IntPtr newName, IntPtr templateName, uint attributes, int result, IntPtr created) => 0;
        public int UpdateProgress(uint workTotal, uint workSoFar) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdInfo
    {
        public ulong VolumeSerialNumber;
        public ulong FileIdLow;
        public ulong FileIdHigh;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle handle, int informationClass, out FileIdInfo information, uint bufferSize);

    private static bool IsNukeOnDelete(string volumeRoot)
    {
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

        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + volume[start..(end + 1)]);
        if (key is null)
        {
            return false;
        }

        if (key.GetValue("NukeOnDelete") is int nuke && nuke != 0)
        {
            return true;
        }

        return key.GetValue("MaxCapacity") is int capacity && capacity == 0;
    }

    /// <summary>
    /// Pré-verificação de identidade: pasta existente, sem reparse point (nem nos ancestrais) e
    /// caminho final por handle idêntico ao caminho validado — minimiza troca de alvo entre a
    /// revalidação e a operação.
    /// </summary>
    private static string? VerifyDirectoryIdentity(string directoryPath)
    {
        try
        {
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directoryPath));
            if (!Directory.Exists(full))
            {
                return LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview");
            }

            if (File.GetAttributes(full).HasFlag(FileAttributes.ReparsePoint))
            {
                return LocalizationService.Source("Message.ReparsePointSymlinkOrJunctionTheOperationCould");
            }

            var ancestor = Path.GetDirectoryName(full);
            while (ancestor is not null && ancestor.Length > Path.GetPathRoot(full)!.Length)
            {
                if (File.GetAttributes(ancestor).HasFlag(FileAttributes.ReparsePoint))
                {
                    return LocalizationService.Source("Message.ReparsePointSymlinkOrJunctionTheOperationCould");
                }

                ancestor = Path.GetDirectoryName(ancestor);
            }

            using var handle = OpenDirectory(full, FileReadAttributes);
            if (handle.IsInvalid)
            {
                return new Win32Exception(Marshal.GetLastWin32Error()).Message;
            }

            var finalPath = ReadFinalPath(handle);
            if (finalPath is null || !string.Equals(finalPath, full, StringComparison.OrdinalIgnoreCase))
            {
                return LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview");
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return ex.Message;
        }
    }

    internal static string DescribeHresult(int hresult)
    {
        if (hresult == HresultAccessDenied)
        {
            return LocalizationService.Source("Message.Supervised.AccessDenied");
        }

        return hresult == HresultCancelled
            ? LocalizationService.Source("Message.Supervised.Cancelled")
            : new Win32Exception(hresult).Message;
    }

    private static SafeFileHandle OpenDirectory(string path, uint access) => CreateFileW(
        path, access, FileShareAll, IntPtr.Zero, OpenExisting, FlagBackupSemantics, IntPtr.Zero);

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

        // O marshaler já trunca no terminador null: o valor retornado pela API inclui o null.
        var final = builder.ToString();
        return final.StartsWith(@"\\?\", StringComparison.Ordinal) ? final[4..] : final;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShQueryRbInfo
    {
        public uint CbSize;
        public long SizeBytes;
        public long NumItems;
    }

    private static readonly Guid IidIFileOperation = new("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8");
    private static readonly Guid IidIShellItem = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");
    private const uint ClsctxInprocServer = 1;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetOperationFlagsSignature(IntPtr self, uint operationFlags);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int DeleteItemSignature(IntPtr self, IntPtr item, IntPtr progressSink);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PerformOperationsSignature(IntPtr self);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetAnyOperationsAbortedSignature(IntPtr self, [MarshalAs(UnmanagedType.Bool)] out bool aborted);

    private static TDelegate GetVtableDelegate<TDelegate>(IntPtr vtable, int slot) where TDelegate : class =>
        Marshal.GetDelegateForFunctionPointer<TDelegate>(Marshal.ReadIntPtr(vtable, slot * IntPtr.Size));

    [DllImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CoCreateInstance(
        ref Guid classId, IntPtr outer, uint classContext, ref Guid interfaceId, out IntPtr instance);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHCreateItemFromParsingName(
        string path, IntPtr bindContext, ref Guid interfaceId, out IntPtr item);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHQueryRecycleBin(string rootPath, ref ShQueryRbInfo info);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(
        string name, uint access, uint share, IntPtr securityAttributes, uint disposition,
        uint flagsAndAttributes, IntPtr templateFile);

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
