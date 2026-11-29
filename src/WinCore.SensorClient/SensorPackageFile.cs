using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WinCore.SensorClient;

/// <summary>Holds the package path stable across verification and ShellExecute.</summary>
internal sealed class SensorPackageFile : IDisposable
{
    private readonly List<SafeFileHandle> _directories;
    internal FileStream Stream { get; }

    private SensorPackageFile(List<SafeFileHandle> directories, FileStream stream) =>
        (_directories, Stream) = (directories, stream);

    internal static SensorPackageFile Open(string path)
    {
        path = Path.GetFullPath(path);
        var volume = Path.GetPathRoot(path);
        if (volume is not { Length: 3 } || new DriveInfo(volume).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new UnauthorizedAccessException("SensorHost setup requires a local package.");

        var parents = new Stack<string>();
        for (var parent = Path.GetDirectoryName(path); parent is not null; parent = Path.GetDirectoryName(parent))
            parents.Push(parent);

        var handles = new List<SafeFileHandle>();
        try
        {
            foreach (var parent in parents) handles.Add(OpenPath(parent, directory: true));
            var file = OpenPath(path, directory: false);
            try { return new(handles, new FileStream(file, FileAccess.Read)); }
            catch { file.Dispose(); throw; }
        }
        catch
        {
            foreach (var handle in handles) handle.Dispose();
            throw;
        }
    }

    private static SafeFileHandle OpenPath(string path, bool directory)
    {
        const uint openReparsePoint = 0x00200000, backupSemantics = 0x02000000;
        var handle = CreateFileW(path, directory ? 0x80u : 0x80000000u, directory ? 3u : 1u,
            0, 3, openReparsePoint | (directory ? backupSemantics : 0u), 0);
        if (handle.IsInvalid)
        {
            var error = new Win32Exception();
            handle.Dispose();
            throw error;
        }
        if (!GetFileInformationByHandleEx(handle, 9, out var tag, 8) ||
            ((tag.Attributes & (uint)FileAttributes.Directory) != 0) != directory ||
            (tag.Attributes & (uint)(FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 ||
            GetFileType(handle) != 1)
        {
            handle.Dispose();
            throw new UnauthorizedAccessException("SensorHost setup refuses redirected package files.");
        }
        return handle;
    }

    public void Dispose()
    {
        Stream.Dispose();
        foreach (var directory in _directories) directory.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AttributeTag { public uint Attributes, Tag; }

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security,
        uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, out AttributeTag info, uint size);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFileType(SafeFileHandle file);
}
