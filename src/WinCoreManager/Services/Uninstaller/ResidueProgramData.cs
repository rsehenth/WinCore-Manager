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

    /// <summary>Envia a pasta à Lixeira após reverificar a identidade do caminho.</summary>
    ProgramDataRemovalResult RemoveToRecycleBin(string directoryPath);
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
    private const uint FofxRecycleOnDelete = 0x00080000;
    private const int HresultCancelled = unchecked((int)0x800704C7);
    private const int HresultAccessDenied = unchecked((int)0x80070005);
    private const uint FileReadAttributes = 0x80;
    private const uint DeleteAccess = 0x00010000;
    private const uint FileShareAll = 1 | 2 | 4;
    private const uint OpenExisting = 3;
    private const uint FlagBackupSemantics = 0x02000000;
    private static readonly Guid FileOperationClsid = new("3AD05575-8857-4850-9277-11B85BDB8E09");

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

    public ProgramDataRemovalResult RemoveToRecycleBin(string directoryPath)
    {
        var identityProblem = VerifyDirectoryIdentity(directoryPath);
        if (identityProblem is not null)
        {
            return new(ProgramDataRemovalOutcome.Failed, identityProblem);
        }

        if (!IsRecycleBinAvailable(directoryPath))
        {
            return new(ProgramDataRemovalOutcome.Failed,
                LocalizationService.Source("Message.Supervised.BinUnavailable"));
        }

        ProgramDataRemovalResult? result = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = PerformRecycleDelete(directoryPath);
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

    private ProgramDataRemovalResult PerformRecycleDelete(string path)
    {
        var binBefore = QueryRecycleBinCount(path);
        var operationFlags = FofSilent | FofNoConfirmation | FofAllowUndo
            | FofNoErrorUi | FofNoConnectedElements | FofxRecycleOnDelete;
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

            try
            {
                var delete = deleteItem(operation, item, IntPtr.Zero);
                if (delete != 0)
                {
                    return new(ProgramDataRemovalOutcome.Failed, DescribeHresult(delete));
                }

                var performed = performOperations(operation);
                var abortedHr = getAnyOperationsAborted(operation, out var aborted);
                if (performed == HresultCancelled || (abortedHr == 0 && aborted))
                {
                    return new(ProgramDataRemovalOutcome.Cancelled,
                        LocalizationService.Source("Message.Supervised.Cancelled"));
                }

                if (performed != 0)
                {
                    return new(ProgramDataRemovalOutcome.Failed, DescribeHresult(performed));
                }
            }
            finally
            {
                Marshal.Release(item);
            }
        }
        finally
        {
            Marshal.Release(operation);
        }

        // Confirmação real: a pasta precisa ter saído do local E a contagem da Lixeira precisa
        // aumentar. Sem as duas provas, o resultado é falha — nunca sucesso presumido.
        if (Directory.Exists(path))
        {
            return new(ProgramDataRemovalOutcome.Failed,
                LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview"));
        }

        var binAfter = QueryRecycleBinCount(path);
        if (binAfter < 0 || binAfter <= binBefore)
        {
            return new(ProgramDataRemovalOutcome.Failed,
                LocalizationService.Source("Message.Supervised.NotConfirmed"));
        }

        return new(ProgramDataRemovalOutcome.SentToRecycleBin, string.Empty);
    }

    private long QueryRecycleBinCount(string directoryPath)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(directoryPath));
        if (root is null || root.Length == 0)
        {
            return -1;
        }

        var info = new ShQueryRbInfo { CbSize = (uint)Marshal.SizeOf<ShQueryRbInfo>() };
        return SHQueryRecycleBin(root, ref info) == 0 ? info.NumItems : -1;
    }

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

    private static string DescribeHresult(int hresult)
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
