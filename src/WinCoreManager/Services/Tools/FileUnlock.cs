using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using WinCoreManager.Models;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.Services.Tools;

internal enum FileAccessState { Free, InUse, AccessDenied, Missing, Unknown }

/// <summary>Why an item can be looked at but not changed.</summary>
internal enum FileBlock { None, Invalid, Network, Windows, Programs, PersonalFolder, OtherUser, WinCore, SharedData, Link, HardLink, Cloud, SystemItem, TooLarge }

internal enum FileUnlockAction { Rename, Move, Recycle, Delete }

internal enum FileUnlockOutcome { Done, Changed, InUse, AccessDenied, Missing, Protected, Exists, OtherVolume, SameFolder, BadName, BadFolder, BinUnavailable, BinAvailable, Pending, Failed }

internal enum LockingKind { Application, Service, Explorer, Critical }

/// <summary>A process that the Restart Manager relates to the item. The creation time tells it from another one that gets the same PID later.</summary>
internal sealed record LockingProcess(ProcessIdentity Id, string Name, LockingKind Kind);

internal sealed record FileInspection(string Path, bool IsFolder, FileAccessState State, FileBlock Block)
{
    internal string Fingerprint { get; init; } = "";
    internal long Bytes { get; init; }
    internal int Entries { get; init; }
    /// <summary>Items of the folder that something prevents from being changed.</summary>
    internal int Held { get; init; }
    internal IReadOnlyList<LockingProcess> Processes { get; init; } = [];
    /// <summary>False when Windows could not say which processes use the item, which is not the same as none.</summary>
    internal bool ProcessesRead { get; init; }
    internal int ErrorCode { get; init; }
    internal bool CanChange => State == FileAccessState.Free && Block == FileBlock.None;
}

/// <param name="Detail">Source text of what Windows answered, when there is more to say than the outcome.</param>
internal sealed record FileUnlockResult(FileUnlockOutcome Outcome, string? NewPath = null, string? Detail = null);

/// <summary>
/// Says what keeps a file or folder from being changed and renames, moves or deletes it once it is free. It never closes a handle of another
/// process, changes permissions or schedules a deletion, and what the review showed is checked again on the handle that makes the change.
/// </summary>
internal sealed class FileUnlockService
{
    // shortcut: a larger folder is only described, raise it if real folders need more.
    internal const int MaxEntries = 5000;
    private const int MaxResources = 500;

    private readonly ResiduePathRules _rules;
    private readonly IReadOnlyList<string> _personal;
    private readonly string _temporary;
    private readonly WindowsRecycleRemover _bin;
    private readonly Func<IReadOnlyList<string>, IReadOnlyList<LockingProcess>?> _locks;

    internal FileUnlockService(ResiduePathRules rules, IReadOnlyList<string>? personal = null, string? temporary = null, WindowsRecycleRemover? bin = null,
        Func<IReadOnlyList<string>, IReadOnlyList<LockingProcess>?>? locks = null) =>
        (_rules, _personal, _temporary, _bin, _locks) = (rules, personal ?? CleanupFiles.PersonalFolders,
            temporary ?? Path.Combine(rules.AppDataLocal, "Temp"), bin ?? new(), locks ?? RestartManager.Read);

    /// <summary>Test hook: runs after the review was accepted and before the item is opened to be changed.</summary>
    internal Action? BeforeChange { get; init; }
    internal Func<string, bool>? BinAvailable { get; init; }

    internal bool CanRecycle(string path) => BinAvailable?.Invoke(path) ?? _bin.IsRecycleBinAvailable(path);

    /// <summary>Only reads. The exclusive check opens each file for an instant and changes nothing in it.</summary>
    internal FileInspection Inspect(string? text, CancellationToken token)
    {
        var block = Protection(text, out var path);
        if (path.Length == 0) return new(text ?? "", false, FileAccessState.Unknown, block);

        FileAttributes attributes;
        using (var handle = ResidueFileGuard.OpenCleanupFile(path, deleting: false))
        {
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastPInvokeError();
                return new(path, false, StateOf(error), block) { ErrorCode = error };
            }
            attributes = File.GetAttributes(handle);
        }
        var folder = attributes.HasFlag(FileAttributes.Directory);
        if (block == FileBlock.None)
            block = attributes.HasFlag(FileAttributes.ReparsePoint) || !ResidueFileGuard.PathIsCanonical(path) ? FileBlock.Link
                : (attributes & CleanupFiles.IndirectAttributes) != 0 ? FileBlock.Cloud
                : attributes.HasFlag(FileAttributes.System) ? FileBlock.SystemItem : FileBlock.None;
        // A link leads somewhere else, so nothing behind it is read.
        if (block == FileBlock.Link) return new(path, folder, FileAccessState.Unknown, block);

        ResidueFileInspection? content;
        try { content = ResidueFileGuard.Inspect(path, MaxEntries, token); }
        catch (InvalidOperationException) { content = null; }
        if (content is null) return new(path, folder, FileAccessState.Unknown, block);
        if (block == FileBlock.None)
            block = content.HasReparsePoint ? FileBlock.Link : !folder && content.HasHardLinks ? FileBlock.HardLink : !content.Complete ? FileBlock.TooLarge : FileBlock.None;

        var (state, code) = Probe(path);
        var held = new List<string>();
        var programs = new List<string>();
        if (!folder) held.Add(path);
        else if (!content.HasReparsePoint)
            foreach (var file in Files(path, token))
            {
                var (inside, error) = Probe(file);
                if (inside == FileAccessState.InUse) held.Add(file);
                else if (Path.GetExtension(file).ToLowerInvariant() is ".exe" or ".dll") programs.Add(file);
                // Something in use says more than a refusal, and a refusal more than something that could not be read.
                if (inside != FileAccessState.Free && inside != FileAccessState.Missing && (state == FileAccessState.Free || inside == FileAccessState.InUse && state != FileAccessState.InUse))
                    (state, code) = (inside, error);
            }

        token.ThrowIfCancellationRequested();
        var resources = held.Concat(programs).Take(MaxResources).ToArray();
        var processes = resources.Length == 0 ? [] : _locks(resources);
        // A program that is running can often still be renamed, but it is in use.
        if (processes is { Count: > 0 } && state == FileAccessState.Free) state = FileAccessState.InUse;
        return new(path, folder, state, block)
        {
            Fingerprint = content.Fingerprint, Bytes = content.TotalBytes, Entries = folder ? content.EntryCount : 0, Held = folder ? held.Count : 0,
            Processes = processes ?? [], ProcessesRead = processes is not null, ErrorCode = code,
        };
    }

    /// <summary>Changes the item that was reviewed, and only if it still is what the review showed.</summary>
    /// <param name="destination">New name for a rename, folder for a move.</param>
    internal FileUnlockResult Change(FileInspection reviewed, FileUnlockAction action, string? destination = null)
    {
        if (reviewed.Block != FileBlock.None || Protection(reviewed.Path, out var path) != FileBlock.None || !string.Equals(path, reviewed.Path, StringComparison.Ordinal))
            return new(FileUnlockOutcome.Protected);
        string? target = null;
        if (action is FileUnlockAction.Rename or FileUnlockAction.Move)
        {
            if (Target(reviewed, action, destination, out target) is { } problem) return new(problem);
        }
        else if (CanRecycle(path) != (action == FileUnlockAction.Recycle))
            return new(action == FileUnlockAction.Recycle ? FileUnlockOutcome.BinUnavailable : FileUnlockOutcome.BinAvailable);
        if (action == FileUnlockAction.Delete && reviewed.IsFolder) return new(FileUnlockOutcome.Protected);

        BeforeChange?.Invoke();
        var (state, code) = Probe(path);
        if (state != FileAccessState.Free) return new(OutcomeOf(state), Detail: state == FileAccessState.Unknown ? new Win32Exception(code).Message : null);
        try
        {
            DirectoryIdentity? identity;
            // While this handle is open nobody can put another item in its place, and nobody can start writing to a file.
            using (var item = ResidueFileGuard.OpenForMove(path, reviewed.IsFolder ? ResidueCategory.Folder : ResidueCategory.File, denyWrites: !reviewed.IsFolder))
            {
                if (ResidueFileGuard.Inspect(path, MaxEntries, CancellationToken.None) is not { Complete: true, HasReparsePoint: false } now || now.Fingerprint != reviewed.Fingerprint)
                    return new(FileUnlockOutcome.Changed);
                if (target is not null)
                {
                    using var parent = ResidueFileGuard.OpenForSecurity(Path.GetDirectoryName(target)!, pin: true);
                    if (parent.IsInvalid || !ResidueFileGuard.IsPlainDirectory(Path.GetDirectoryName(target)!)) return new(FileUnlockOutcome.BadFolder);
                    ResidueFileGuard.RenameNoReplace(item.Handle, target);
                    return ResidueFileGuard.Inspect(target, MaxEntries, CancellationToken.None)?.Fingerprint == reviewed.Fingerprint
                        ? new(FileUnlockOutcome.Done, target) : new(FileUnlockOutcome.Failed, target);
                }
                if (action == FileUnlockAction.Delete)
                {
                    if (!ResidueFileGuard.DeleteCleanupFile(item.Handle))
                    {
                        var error = Marshal.GetLastPInvokeError();
                        return new(OutcomeOf(StateOf(error)) is FileUnlockOutcome.Failed ? FileUnlockOutcome.Failed : FileUnlockOutcome.AccessDenied, Detail: new Win32Exception(error).Message);
                    }
                }
                identity = WindowsRecycleRemover.CaptureItemIdentity(path);
            }
            if (action == FileUnlockAction.Delete)
                return new(Probe(path).State == FileAccessState.Missing ? FileUnlockOutcome.Done : FileUnlockOutcome.Pending);
            if (identity is null) return new(FileUnlockOutcome.Changed);
            // The Shell opens the item by itself. The bin checks this identity right before and right after.
            var result = _bin.RecycleInPlace(path, identity);
            return result.Outcome == ProgramDataRemovalOutcome.SentToRecycleBin ? new(FileUnlockOutcome.Done) : new(FileUnlockOutcome.Failed, Detail: result.Detail);
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new(FileUnlockOutcome.Failed, Detail: error.Message);
        }
    }

    /// <summary>Checks a new name or a new folder without touching anything. Null when it can be used.</summary>
    internal FileUnlockOutcome? Target(FileInspection item, FileUnlockAction action, string? text, out string target)
    {
        target = "";
        var name = Path.GetFileName(item.Path);
        var folder = Path.GetDirectoryName(item.Path)!;
        if (action == FileUnlockAction.Rename)
        {
            name = text?.Trim() ?? "";
            if (name.Length == 0 || name == Path.GetFileName(item.Path) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return FileUnlockOutcome.BadName;
        }
        else if (!ResiduePathRules.TryNormalize(text, out folder!) || !ResidueFileGuard.IsPlainDirectory(folder)) return FileUnlockOutcome.BadFolder;
        else if (string.Equals(folder, Path.GetDirectoryName(item.Path), StringComparison.OrdinalIgnoreCase)) return FileUnlockOutcome.SameFolder;

        var wanted = Path.Combine(folder, name);
        // A name such as "NUL" or one that ends in a dot would become something else.
        if (!ResiduePathRules.TryNormalize(wanted, out var normalized) || normalized != wanted) return FileUnlockOutcome.BadName;
        if (item.IsFolder && ResiduePathRules.IsSameOrUnder(folder, item.Path)) return FileUnlockOutcome.BadFolder;
        if (Protection(wanted, out _) != FileBlock.None) return FileUnlockOutcome.Protected;
        try
        {
            if (ResidueFileGuard.GetVolumeSerial(folder) != ResidueFileGuard.GetVolumeSerial(item.Path)) return FileUnlockOutcome.OtherVolume;
        }
        catch (InvalidOperationException) { return FileUnlockOutcome.BadFolder; }
        // Only the case of the letters can change without meeting the item itself.
        if (!string.Equals(wanted, item.Path, StringComparison.OrdinalIgnoreCase) && Path.Exists(wanted)) return FileUnlockOutcome.Exists;
        target = wanted;
        return null;
    }

    /// <summary>What can never be changed from here, whatever its state.</summary>
    internal FileBlock Protection(string? text, out string path)
    {
        path = "";
        var typed = text?.Trim().Trim('"') ?? "";
        if (typed.StartsWith(@"\\", StringComparison.Ordinal)) return FileBlock.Network;
        if (!ResiduePathRules.TryNormalize(typed, out var full)) return FileBlock.Invalid;
        try { if (new DriveInfo(full[..3]).DriveType == DriveType.Network) return FileBlock.Network; }
        catch (ArgumentException) { return FileBlock.Invalid; }
        path = full;
        bool Under(string root) => root.Length > 0 && ResiduePathRules.IsSameOrUnder(full, root);
        bool Holds(string root) => root.Length > 0 && ResiduePathRules.IsSameOrUnder(root, full);

        if (Under(_rules.AppBaseDirectory) || _rules.AdditionalProtectedDirectories.Any(Under)) return FileBlock.WinCore;
        if (full.Length <= 3 || Under(_rules.WindowsDirectory) || Holds(_rules.WindowsDirectory)) return FileBlock.Windows;
        if (new[] { _rules.ProgramFiles, _rules.ProgramFilesX86, _rules.ProgramData }.Any(root => Under(root) || Holds(root))) return FileBlock.Programs;
        if (_personal.Any(Holds) || Holds(_rules.UserProfile) || Holds(_rules.AppDataLocal) || Holds(_rules.AppDataRoaming) || Holds(_rules.AppDataLocalLow)) return FileBlock.PersonalFolder;
        if (Holds(_rules.AppBaseDirectory) || _rules.AdditionalProtectedDirectories.Any(Holds)) return FileBlock.WinCore;
        if (Under(_rules.UserProfile))
        {
            // The files of the registry of the profile.
            if (string.Equals(Path.GetDirectoryName(full), _rules.UserProfile, StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(full).StartsWith("NTUSER", StringComparison.OrdinalIgnoreCase)) return FileBlock.Windows;
            if (!Under(Path.Combine(_rules.UserProfile, "AppData"))) return FileBlock.None;
            if (Holds(_temporary)) return FileBlock.PersonalFolder;
            return Under(_temporary) || _rules.DescribeFileSystemProtection(full, isReparsePoint: false) is null ? FileBlock.None : FileBlock.SharedData;
        }
        if (Path.GetDirectoryName(_rules.UserProfile) is { Length: > 0 } users && Under(users)) return FileBlock.OtherUser;
        return _rules.DescribeFileSystemProtection(full, isReparsePoint: false) is null ? FileBlock.None : FileBlock.Windows;
    }

    /// <summary>Asks for the right to delete without sharing the file with anybody. The handle is closed right away and nothing is deleted.</summary>
    private static (FileAccessState State, int Error) Probe(string path)
    {
        using var handle = ResidueFileGuard.OpenCleanupFile(path, deleting: true);
        if (!handle.IsInvalid) return (FileAccessState.Free, 0);
        var error = Marshal.GetLastPInvokeError();
        return (StateOf(error), error);
    }

    internal static FileAccessState StateOf(int error) => error switch
    {
        0 => FileAccessState.Free,
        2 or 3 => FileAccessState.Missing,
        5 => FileAccessState.AccessDenied,
        32 or 33 => FileAccessState.InUse,
        _ => FileAccessState.Unknown,
    };

    private static FileUnlockOutcome OutcomeOf(FileAccessState state) => state switch
    {
        FileAccessState.InUse => FileUnlockOutcome.InUse,
        FileAccessState.AccessDenied => FileUnlockOutcome.AccessDenied,
        FileAccessState.Missing => FileUnlockOutcome.Missing,
        _ => FileUnlockOutcome.Failed,
    };

    private static IEnumerable<string> Files(string folder, CancellationToken token)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint, ReturnSpecialDirectories = false };
        foreach (var file in Directory.EnumerateFiles(folder, "*", options).Take(MaxEntries))
        {
            token.ThrowIfCancellationRequested();
            yield return file;
        }
    }
}

/// <summary>Asks Windows which processes use some files. Only the reading half of the Restart Manager is declared: it can also close programs, and that is not used.</summary>
internal static class RestartManager
{
    private const int MoreData = 234;

    /// <summary>Null when Windows could not answer. An empty list is not proof that nobody uses the files.</summary>
    internal static IReadOnlyList<LockingProcess>? Read(IReadOnlyList<string> files)
    {
        var key = new char[33];
        if (RmStartSession(out var session, 0, key) != 0) return null;
        try
        {
            if (RmRegisterResources(session, (uint)files.Count, [.. files], 0, 0, 0, null) != 0) return null;
            var found = Array.Empty<ProcessInfo>();
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var count = (uint)found.Length;
                var answer = RmGetList(session, out var needed, ref count, found.Length == 0 ? null : found, out _);
                if (answer == 0) return [.. found.Take((int)count).Select(Describe)];
                if (answer != MoreData) return null;
                // The list can grow between the two questions.
                found = new ProcessInfo[needed + 4];
            }
            return null;
        }
        finally { _ = RmEndSession(session); }
    }

    private static LockingProcess Describe(ProcessInfo info) => new(new((int)info.Pid, ((long)(uint)info.Started.dwHighDateTime << 32) | (uint)info.Started.dwLowDateTime),
        string.IsNullOrWhiteSpace(info.Name) ? info.Service : info.Name,
        info.Type switch { 3 => LockingKind.Service, 4 => LockingKind.Explorer, 1000 => LockingKind.Critical, _ => LockingKind.Application });

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessInfo
    {
        internal uint Pid;
        internal System.Runtime.InteropServices.ComTypes.FILETIME Started;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string Service;
        internal int Type;
        internal uint Status;
        internal uint Session;
        internal int Restartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RmStartSession(out uint session, int flags, [Out] char[] key);

    [DllImport("rstrtmgr.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RmEndSession(uint session);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RmRegisterResources(uint session, uint files, string[] names, uint applications, nint applicationList, uint services, string[]? serviceNames);

    [DllImport("rstrtmgr.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] ProcessInfo[]? processes, out uint rebootReasons);
}
