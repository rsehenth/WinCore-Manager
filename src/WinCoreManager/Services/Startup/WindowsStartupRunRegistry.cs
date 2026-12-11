using WinCoreManager.Localization;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace WinCoreManager.Services.Startup;

internal sealed class WindowsStartupRunRegistry : IStartupRunRegistry
{
    private const string UserApprovalKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const int NotFound = 2;
    private const int MoreData = 234;
    private const int ResourceManagerNotActive = 6801;
    private readonly SafeRegistryHandle? _applicationHive;
    private readonly Func<bool> _canElevate;

    private readonly StartupSource _scope = StartupSource.UserRun;
    private bool IsMachine => _scope != StartupSource.UserRun;
    private bool IsWow => _scope == StartupSource.MachineRun32;
    private RegistryView NativeView => Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default;
    private int RunViewFlag => !Environment.Is64BitOperatingSystem ? 0 : IsWow ? 0x0200 : 0x0100;
    private int NativeViewFlag => !Environment.Is64BitOperatingSystem ? 0 : 0x0100;
    private string ActualRunKey => IsWow ? StartupRegistrySource.RunKey.Replace(@"Software\", @"Software\WOW6432Node\", StringComparison.Ordinal) : StartupRegistrySource.RunKey;
    private string ApprovalKey => IsWow ? UserApprovalKey + "32" : UserApprovalKey;

    public WindowsStartupRunRegistry() => _canElevate = ElevatedMaintenanceRunner.CanUseWinCoreWorker;
    internal WindowsStartupRunRegistry(StartupSource scope, Func<bool>? canElevate = null)
    {
        _scope = scope;
        _canElevate = canElevate ?? ElevatedMaintenanceRunner.CanUseWinCoreWorker;
    }

    private WindowsStartupRunRegistry(SafeRegistryHandle applicationHive)
    {
        _applicationHive = applicationHive;
        _canElevate = static () => false;
    }

    internal static WindowsStartupRunRegistry ForApplicationHive(SafeRegistryHandle hive) =>
        KeyPath(hive)?.StartsWith(@"\REGISTRY\A\", StringComparison.OrdinalIgnoreCase) == true
            ? new(hive) : throw new ArgumentException(LocalizationService.Source("Message.AnIsolatedApplicationRegistryHiveIsRequired"), nameof(hive));

    public IReadOnlyList<StartupRunValue> Read()
    {
        using var root = OpenRoot();
        using var key = root.OpenSubKey(StartupRegistrySource.RunKey);
        if (key is null) return [];
        if (!MatchesPath(key.Handle, RootPath(), ActualRunKey)) throw new UnauthorizedAccessException();
        var found = new List<StartupRunValue>();
        foreach (var name in key.GetValueNames())
        {
            var value = ReadValue(key.Handle, name);
            if (value is not null) found.Add(value);
        }
        return found;
    }

    public string? WriteRestriction()
    {
        if (IsMachine && !Environment.IsPrivilegedProcess)
            return _canElevate() ? null : LocalizationService.Source("Startup.MachineWriteRequired");
        try
        {
            using var root = OpenRoot();
            using var transaction = Begin();
            var result = OpenRun(root, transaction, 3, out var key, out _);
            using (key)
            {
                Check(result);
                if (MatchesPath(key, RootPath(), ActualRunKey)) return null;
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 5)
        { return LocalizationService.Source(IsMachine ? "Startup.MachineWriteRequired" : "Message.YouDoNotHavePermissionToChangeHKCU"); }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is EntryPointNotFoundException) { }
        return LocalizationService.Source("Message.TransactionalWritesToHKCURunAreUnavailableThis");
    }

    public bool CompareExchange(string name, StartupRunValue? expected, StartupRunValue? replacement,
        string approval, CancellationToken token)
    {
        if (IsMachine && !Environment.IsPrivilegedProcess || !StartupRunSource.ValidName(name) || (expected is null) == (replacement is null)
            || (expected ?? replacement)!.Name != name || (expected ?? replacement)!.Command is null) return false;

        using var root = OpenRoot();
        var rootPath = RootPath();
        using var transaction = Begin();

        var opened = OpenRun(root, transaction, 0x0003, out var handle, out var transacted);
        using (handle)
        {
            if (opened == NotFound) return false;
            Check(opened);
            if (!MatchesPath(handle, rootPath, ActualRunKey)) return false;
            // Bind the name casing, type and bytes as well as the effective approval to this operation.
            using var key = RegistryKey.FromHandle(handle);
            var currentName = key.GetValueNames().FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
            var current = currentName is null ? null : ReadValue(handle, currentName);
            if (expected is null ? currentName is not null : !expected.Matches(current)) return false;
            if (!ApprovalMatches(transacted ? transaction : null, name, approval)) return false;
            token.ThrowIfCancellationRequested();

            var result = replacement is null ? RegDeleteValueW(handle, name)
                : RegSetValueExW(handle, name, 0, replacement.Type, replacement.Bytes, (uint)replacement.Bytes.Length);
            Check(result);
            if (transacted && !CommitTransaction(transaction)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        // Keep the backup if durability cannot be confirmed after committing.
        try
        {
            using var committed = root.OpenSubKey(StartupRegistrySource.RunKey);
            if (committed is null || !MatchesPath(committed.Handle, rootPath, ActualRunKey))
                throw new Win32Exception(NotFound);
            Check(RegFlushKey(committed.Handle));
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { throw new StartupRunCommitException(ex); }
        return true;
    }

    public bool SupportsApprovalChanges => true;
    public bool CanElevate => IsMachine && _canElevate();
    public bool RequiresElevation => IsMachine && _applicationHive is null && !Environment.IsPrivilegedProcess;

    internal static bool CompareStoreTaskState(string relative, int before, int after, CancellationToken token) =>
        CompareStoreTaskState(applicationHive: null, relative, before, after, token);

    internal static int? ReadStoreTaskState(SafeRegistryHandle? applicationHive, string relative)
    {
        if (applicationHive is not null)
        {
            var appRoot = KeyPath(applicationHive);
            if (appRoot?.StartsWith(@"\REGISTRY\A\", StringComparison.OrdinalIgnoreCase) != true)
                throw new ArgumentException(LocalizationService.Source("Message.AnIsolatedApplicationRegistryHiveIsRequired"), nameof(applicationHive));
            using var root = RegistryKey.FromHandle(new SafeRegistryHandle(applicationHive.DangerousGetHandle(), ownsHandle: false));
            using var key = root.OpenSubKey(relative);
            if (key is null) return null;
            if (!MatchesPath(key.Handle, appRoot, relative)) return -1;
            return key.GetValue("State") switch { int value => value, null => null, _ => -1 };
        }

        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
        if (identity.User is not { } sid) return -1;
        var classes = sid.Value + "_Classes";
        using var userKey = Registry.Users.OpenSubKey($@"{classes}\{relative}");
        if (userKey is null) return null;
        if (!MatchesPath(userKey.Handle, $@"\REGISTRY\USER\{classes}", relative)) return -1;
        return userKey.GetValue("State") switch { int value => value, null => null, _ => -1 };
    }

    internal sealed record StoreTaskWrites(
        Func<SafeRegistryHandle, string, uint, byte[], int> Set,
        Func<SafeRegistryHandle, string, int> Delete,
        Func<SafeRegistryHandle, int> Flush);

    private static readonly StoreTaskWrites NativeStoreTaskWrites = new(SetRawValue, DeleteRawValue, FlushKey);

    internal static bool CompareStoreTaskState(SafeRegistryHandle? applicationHive, string relative, int before, int after,
        CancellationToken token, StoreTaskWrites? isolatedFallback = null)
    {
        if (isolatedFallback is not null && applicationHive is null)
            throw new ArgumentException("Fallback overrides require an isolated application hive.", nameof(isolatedFallback));
        var writes = isolatedFallback ?? NativeStoreTaskWrites;
        if (before is not (0 or 1 or 2) || after is not (1 or 2)) return false;

        string subKey;
        string expectedRootPath;
        RegistryKey root;
        if (applicationHive is not null)
        {
            var appRoot = KeyPath(applicationHive);
            if (appRoot?.StartsWith(@"\REGISTRY\A\", StringComparison.OrdinalIgnoreCase) != true)
                throw new ArgumentException(LocalizationService.Source("Message.AnIsolatedApplicationRegistryHiveIsRequired"), nameof(applicationHive));
            root = RegistryKey.FromHandle(new SafeRegistryHandle(applicationHive.DangerousGetHandle(), ownsHandle: false));
            subKey = relative;
            expectedRootPath = appRoot;
        }
        else
        {
            if (!StartupStoreTaskSource.CanModifyCurrentUserStoreTasks()) return false;
            using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
            if (identity.User is not { } sid) return false;
            var classes = sid.Value + "_Classes";
            root = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Default);
            subKey = $@"{classes}\{relative}";
            expectedRootPath = $@"\REGISTRY\USER\{classes}";
        }

        using (root)
        {
            using var transaction = isolatedFallback is null ? Begin() : null;
            SafeRegistryHandle key;
            int result;
            var transacted = false;
            if (transaction is null)
                result = RegOpenKeyExW(root.Handle, subKey, 0, 3, out key);
            else
            {
                result = RegOpenKeyTransactedW(root.Handle, subKey, 0, 3, out key, transaction, 0);
                transacted = result != ResourceManagerNotActive;
                if (!transacted)
                {
                    key.Dispose();
                    result = RegOpenKeyExW(root.Handle, subKey, 0, 3, out key);
                }
            }
            using (key)
            {
                if (result == NotFound) return false;
                Check(result);
                if (!MatchesPath(key, expectedRootPath, relative) ||
                    ReadValue(key, "State") is not { Type: 4, Bytes.Length: 4 } state || BitConverter.ToInt32(state.Bytes) != before)
                    return false;
                token.ThrowIfCancellationRequested();

                // Write UserEnabledStartupOnce before State when enabling so an early failure leaves State untouched.
                StartupRunValue? priorEnabledOnce = null;
                var wroteEnabledOnce = false;
                if (after == 2)
                {
                    priorEnabledOnce = ReadValue(key, "UserEnabledStartupOnce");
                    if (priorEnabledOnce is not { Type: 4, Bytes.Length: 4 } || BitConverter.ToInt32(priorEnabledOnce.Bytes) != 1)
                    {
                        Check(writes.Set(key, "UserEnabledStartupOnce", 4, BitConverter.GetBytes(1)));
                        wroteEnabledOnce = true;
                    }
                }

                var stateWriteError = writes.Set(key, "State", 4, BitConverter.GetBytes(after));
                if (stateWriteError != 0)
                {
                    if (!transacted && wroteEnabledOnce)
                    {
                        // The fallback cannot lock an external writer. Do not roll back a value
                        // that already differs from the one written by this attempt.
                        if (ReadValue(key, "UserEnabledStartupOnce") is not { Type: 4, Bytes.Length: 4 } written ||
                            BitConverter.ToInt32(written.Bytes) != 1)
                            throw new StartupRunCommitException(new Win32Exception(stateWriteError));
                        var rollbackError = priorEnabledOnce is null
                            ? writes.Delete(key, "UserEnabledStartupOnce")
                            : writes.Set(key, "UserEnabledStartupOnce", priorEnabledOnce.Type, priorEnabledOnce.Bytes);
                        if (rollbackError != 0)
                        {
                            var failure = new StartupRunCommitException(new Win32Exception(stateWriteError));
                            failure.Data["RollbackError"] = rollbackError;
                            throw failure;
                        }
                    }
                    Check(stateWriteError);
                }

                if (transacted && !CommitTransaction(transaction!)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            try
            {
                using var committed = root.OpenSubKey(subKey);
                if (committed is null || !MatchesPath(committed.Handle, expectedRootPath, relative))
                    throw new Win32Exception(NotFound);
                Check(writes.Flush(committed.Handle));
                if (ReadValue(committed.Handle, "State") is not { Type: 4, Bytes.Length: 4 } finalState
                    || BitConverter.ToInt32(finalState.Bytes) != after)
                    throw new System.IO.IOException("Store startup task state did not match expected value after flush.");
                if (after == 2 && (ReadValue(committed.Handle, "UserEnabledStartupOnce") is not { Type: 4, Bytes.Length: 4 } finalOnce
                    || BitConverter.ToInt32(finalOnce.Bytes) != 1))
                    throw new System.IO.IOException("Store startup task UserEnabledStartupOnce did not match expected value after flush.");
            }
            catch (Exception ex) when (StartupErrors.Expected(ex)) { throw new StartupRunCommitException(ex); }
            return true;
        }
    }

    public bool CompareApproval(StartupRunValue expected, byte[] before, byte[] after, CancellationToken token) =>
        CompareApproval(expected, IsMachine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, before, after, token);

    public bool CompareApproval(StartupRunValue expected, RegistryHive targetHive, byte[]? before, byte[]? after, CancellationToken token)
    {
        if (!StartupRunSource.ValidName(expected.Name) || expected.Command is null) return false;
        if (targetHive == RegistryHive.LocalMachine && !Environment.IsPrivilegedProcess) return false;
        if (!ValidApprovalTransition(before, after)) return false;

        using var runRoot = OpenRoot();
        var runRootPath = RootPath();
        using var approvalRoot = OpenApprovalRoot(targetHive);
        var approvalRootPath = targetHive == RegistryHive.LocalMachine && _applicationHive is null
            ? @"\REGISTRY\MACHINE" : UserRootPath();
        var viewFlag = _applicationHive is null ? NativeViewFlag : 0;

        using var transaction = Begin();
        var opened = OpenRun(runRoot, transaction, 1, out var run, out var transacted);
        using (run)
        {
            if (opened == NotFound) return false;
            Check(opened);
            if (!MatchesPath(run, runRootPath, ActualRunKey) || !expected.Matches(ReadValue(run, expected.Name)))
                return false;

            // HKLM and HKCU may use different KTM resource managers; use a dedicated write path for approval.
            var useTransaction = transacted && (_applicationHive is not null || (IsMachine == (targetHive == RegistryHive.LocalMachine)));
            var approvalResult = OpenOrCreateApproval(approvalRoot, ApprovalKey, viewFlag, useTransaction ? transaction : null,
                createIfMissing: after is not null, out var approval, out var approvalTransacted);
            using (approval)
            {
                if (approvalResult == NotFound) return before is null && after is null;
                Check(approvalResult);
                if (!MatchesPath(approval, approvalRootPath, ApprovalKey)) return false;
                var current = ReadValue(approval, expected.Name);
                if (!MatchesApprovalBytes(current, before)) return false;
                token.ThrowIfCancellationRequested();
                var writeResult = after is null
                    ? RegDeleteValueW(approval, expected.Name)
                    : RegSetValueExW(approval, expected.Name, 0, 3, after, (uint)after.Length);
                if (after is null && writeResult == NotFound) return false;
                Check(writeResult);
                if (approvalTransacted && !CommitTransaction(transaction)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }

        try
        {
            using var committed = approvalRoot.OpenSubKey(ApprovalKey);
            if (committed is null || !MatchesPath(committed.Handle, approvalRootPath, ApprovalKey)) throw new Win32Exception(NotFound);
            Check(RegFlushKey(committed.Handle));
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { throw new StartupRunCommitException(ex); }
        return true;
    }

    internal static bool ValidApprovalTransition(byte[]? before, byte[]? after)
    {
        if (before is not null && before.Length != 12) return false;
        if (after is not null && after.Length != 12) return false;
        if (before is null && after is null) return false;
        var beforeEnabled = StartupApproval.IsEnabledPart(before);
        var beforeDisabled = StartupApproval.IsDisabledPart(before);
        var afterEnabled = StartupApproval.IsEnabledPart(after);
        var afterDisabled = StartupApproval.IsDisabledPart(after);
        return (beforeDisabled && afterEnabled) || (beforeEnabled && afterDisabled);
    }

    internal static bool MatchesApprovalBytes(StartupRunValue? current, byte[]? expected) =>
        expected is null ? current is null : current is { Type: 3 } && current.Bytes.AsSpan().SequenceEqual(expected);

    internal static int OpenOrCreateApproval(RegistryKey root, string subKey, int viewFlag, SafeFileHandle? transaction,
        bool createIfMissing, out SafeRegistryHandle handle, out bool transacted)
    {
        var access = 3 | viewFlag;
        if (transaction is not null)
        {
            var result = createIfMissing
                ? RegCreateKeyTransactedW(root.Handle, subKey, 0, null, 0, access, 0, out handle, out _, transaction, 0)
                : RegOpenKeyTransactedW(root.Handle, subKey, 0, access, out handle, transaction, 0);
            transacted = result != ResourceManagerNotActive;
            if (transacted) return result;
            handle.Dispose();
        }

        transacted = false;
        return createIfMissing
            ? RegCreateKeyExW(root.Handle, subKey, 0, null, 0, access, 0, out handle, out _)
            : RegOpenKeyExW(root.Handle, subKey, 0, access, out handle);
    }

    private RegistryKey OpenApprovalRoot(RegistryHive targetHive) => _applicationHive is null
        ? RegistryKey.OpenBaseKey(targetHive, NativeView)
        : RegistryKey.FromHandle(new SafeRegistryHandle(_applicationHive.DangerousGetHandle(), ownsHandle: false));

    // Some Windows builds keep the user hive without an active KTM resource manager (6801), which left every
    // HKCU Run entry read-only. The compare, approval check and write then run without a transaction; the
    // prepared backup and the reread after the write still decide between Applied and Unconfirmed.
    private int OpenRun(RegistryKey root, SafeFileHandle transaction, int access, out SafeRegistryHandle key,
        out bool transacted)
    {
        var result = RegOpenKeyTransactedW(root.Handle, StartupRegistrySource.RunKey, 0, access | (_applicationHive is null ? RunViewFlag : 0), out key, transaction, 0);
        transacted = result != ResourceManagerNotActive;
        if (transacted) return result;
        key.Dispose();
        return RegOpenKeyExW(root.Handle, StartupRegistrySource.RunKey, 0, access | (_applicationHive is null ? RunViewFlag : 0), out key);
    }

    private bool ApprovalMatches(SafeFileHandle? transaction, string name, string token)
    {
        using var user = IsMachine ? RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, NativeView) : OpenRoot();
        using var machine = IsMachine ? RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, NativeView) : null;
        var userApproval = ReadApproval(user, UserRootPath());
        var machineApproval = machine is null ? "-" : ReadApproval(machine, RootPath());
        return userApproval is not null && machineApproval is not null && token == $"{userApproval}/{machineApproval}";

        string? ReadApproval(RegistryKey root, string path)
        {
            var result = transaction is null ? RegOpenKeyExW(root.Handle, ApprovalKey, 0, 1, out var key)
                : RegOpenKeyTransactedW(root.Handle, ApprovalKey, 0, 1, out key, transaction, 0);
            using (key)
            {
                if (result == NotFound) return "-";
                // Machine and user hives may use different transaction resource managers.
                if (result == ResourceManagerNotActive)
                {
                    return null;
                }
                Check(result);
                if (!MatchesPath(key, path, ApprovalKey)) return null;
                var value = ReadValue(key, name);
                return value is null ? "-" : value.Type == 3 && value.Bytes.Length == 12
                    ? Convert.ToHexString(value.Bytes) : null;
            }
        }
    }

    private RegistryKey OpenRoot() => _applicationHive is null
        ? RegistryKey.OpenBaseKey(IsMachine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, IsWow ? RegistryView.Registry32 : NativeView)
        : RegistryKey.FromHandle(new SafeRegistryHandle(_applicationHive.DangerousGetHandle(), ownsHandle: false));

    private string RootPath() => IsMachine ? @"\REGISTRY\MACHINE" : UserRootPath();

    private string UserRootPath()
    {
        if (_applicationHive is not null) return KeyPath(_applicationHive) ?? throw new UnauthorizedAccessException();
        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
        return identity.User is { } sid ? $@"\REGISTRY\USER\{sid.Value}" : throw new UnauthorizedAccessException();
    }

    internal static bool MatchesPath(SafeRegistryHandle key, string root, string relative) =>
        string.Equals(KeyPath(key), $@"{root}\{relative}", StringComparison.OrdinalIgnoreCase);

    internal static string? KeyPath(SafeRegistryHandle key)
    {
        var name = new byte[2048];
        if (NtQueryKey(key, 3, name, (uint)name.Length, out var used) != 0 || used < 4 || used > name.Length) return null;
        var length = BitConverter.ToInt32(name);
        return length > 0 && length % 2 == 0 && (uint)length <= used - 4
            ? Encoding.Unicode.GetString(name, 4, length) : null;
    }

    private static StartupRunValue? ReadValue(SafeRegistryHandle key, string name)
    {
        uint size = 0;
        var result = RegQueryValueExW(key, name, 0, out var type, null, ref size);
        if (result == NotFound) return null;
        Check(result);
        if (size > 32768) return new(name, type, []);

        var data = new byte[size];
        result = RegQueryValueExW(key, name, 0, out type, data, ref size);
        if (result == NotFound) return null;
        if (result == MoreData || size > data.Length) throw new Win32Exception(6800);
        Check(result);
        return new(name, type, data.AsSpan(0, (int)size).ToArray());
    }

    private static void Check(int error)
    {
        if (error != 0) throw new Win32Exception(error);
    }

    internal static SafeFileHandle Begin()
    {
        var transaction = CreateTransaction(0, 0, 0, 0, 0, 0, null);
        if (!transaction.IsInvalid) return transaction;
        var error = Marshal.GetLastWin32Error();
        transaction.Dispose();
        throw new Win32Exception(error);
    }

    [DllImport("ktmw32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateTransaction(nint security, nint unitOfWork, uint options,
        uint isolationLevel, uint isolationFlags, uint timeout, string? description);

    [DllImport("ktmw32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CommitTransaction(SafeFileHandle transaction);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern int RegOpenKeyTransactedW(SafeRegistryHandle key, string subKey, uint options, int access,
        out SafeRegistryHandle result, SafeFileHandle transaction, nint reserved);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegCreateKeyTransactedW(SafeRegistryHandle key, string subKey, uint reserved, string? lpClass,
        uint options, int access, nint security, out SafeRegistryHandle result, out uint disposition,
        SafeFileHandle transaction, nint extendedParameter);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegOpenKeyExW(SafeRegistryHandle key, string subKey, uint options, int access,
        out SafeRegistryHandle result);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegCreateKeyExW(SafeRegistryHandle key, string subKey, uint reserved, string? lpClass,
        uint options, int access, nint security, out SafeRegistryHandle result, out uint disposition);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegQueryValueExW(SafeRegistryHandle key, string name, nint reserved, out uint type,
        [Out] byte[]? data, ref uint size);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegDeleteValueW(SafeRegistryHandle key, string name);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegSetValueExW(SafeRegistryHandle key, string name, uint reserved, uint type,
        byte[] data, uint size);

    [DllImport("advapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegFlushKey(SafeRegistryHandle key);

    [DllImport("ntdll.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtQueryKey(SafeRegistryHandle key, int informationClass, [Out] byte[] information,
        uint size, out uint used);

    internal static StartupRunValue? ReadRawValue(SafeRegistryHandle key, string name) => ReadValue(key, name);
    internal static int DeleteRawValue(SafeRegistryHandle key, string name) => RegDeleteValueW(key, name);
    internal static int SetRawValue(SafeRegistryHandle key, string name, uint type, byte[] data) =>
        RegSetValueExW(key, name, 0, type, data, (uint)data.Length);
    internal static int FlushKey(SafeRegistryHandle key) => RegFlushKey(key);
    internal static void CheckError(int error) => Check(error);
}

internal sealed class WindowsStartupApprovalStore : IStartupApprovalStore
{
    private const string Prefix = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
    private const int NotFound = 2;
    private readonly SafeRegistryHandle? _applicationHive;
    private readonly Func<bool> _canElevate;

    public WindowsStartupApprovalStore(Func<bool>? canElevate = null) =>
        _canElevate = canElevate ?? ElevatedMaintenanceRunner.CanUseWinCoreWorker;

    private WindowsStartupApprovalStore(SafeRegistryHandle applicationHive)
    {
        _applicationHive = applicationHive;
        _canElevate = static () => false;
    }

    internal static WindowsStartupApprovalStore ForApplicationHive(SafeRegistryHandle hive) =>
        WindowsStartupRunRegistry.KeyPath(hive)?.StartsWith(@"\REGISTRY\A\", StringComparison.OrdinalIgnoreCase) == true
            ? new(hive)
            : throw new ArgumentException(LocalizationService.Source("Message.AnIsolatedApplicationRegistryHiveIsRequired"), nameof(hive));

    public bool CanModify(RegistryHive hive, string kind, out bool requiresElevation)
    {
        requiresElevation = hive == RegistryHive.LocalMachine && _applicationHive is null && !Environment.IsPrivilegedProcess;
        if (!ValidKind(kind)) return false;
        if (requiresElevation) return _canElevate();
        return true;
    }

    public bool CompareExchange(RegistryHive hive, string kind, string name, byte[]? expected, byte[]? replacement, CancellationToken token)
    {
        if (!ValidKind(kind) || !StartupRunSource.ValidName(name)) return false;
        if (hive == RegistryHive.LocalMachine && _applicationHive is null && !Environment.IsPrivilegedProcess) return false;
        if (!WindowsStartupRunRegistry.ValidApprovalTransition(expected, replacement)) return false;

        var subKey = Prefix + kind;
        var nativeView = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default;
        var viewFlag = _applicationHive is null && Environment.Is64BitOperatingSystem ? 0x0100 : 0;
        using var root = _applicationHive is null
            ? RegistryKey.OpenBaseKey(hive, nativeView)
            : RegistryKey.FromHandle(new SafeRegistryHandle(_applicationHive.DangerousGetHandle(), ownsHandle: false));
        var rootPath = ResolveRootPath(hive);
        using var transaction = WindowsStartupRunRegistry.Begin();
        var opened = WindowsStartupRunRegistry.OpenOrCreateApproval(root, subKey, viewFlag, transaction,
            createIfMissing: replacement is not null, out var key, out var transacted);
        using (key)
        {
            if (opened == NotFound) return expected is null && replacement is null;
            WindowsStartupRunRegistry.CheckError(opened);
            if (!WindowsStartupRunRegistry.MatchesPath(key, rootPath, subKey)) return false;
            var current = WindowsStartupRunRegistry.ReadRawValue(key, name);
            if (!WindowsStartupRunRegistry.MatchesApprovalBytes(current, expected)) return false;
            token.ThrowIfCancellationRequested();
            var writeResult = replacement is null
                ? WindowsStartupRunRegistry.DeleteRawValue(key, name)
                : WindowsStartupRunRegistry.SetRawValue(key, name, 3, replacement);
            if (replacement is null && writeResult == NotFound) return false;
            WindowsStartupRunRegistry.CheckError(writeResult);
            if (transacted && !WindowsStartupRunRegistry.CommitTransaction(transaction))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        try
        {
            using var committed = root.OpenSubKey(subKey);
            if (committed is null || !WindowsStartupRunRegistry.MatchesPath(committed.Handle, rootPath, subKey))
                throw new Win32Exception(NotFound);
            WindowsStartupRunRegistry.CheckError(WindowsStartupRunRegistry.FlushKey(committed.Handle));
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { throw new StartupRunCommitException(ex); }
        return true;
    }

    private string ResolveRootPath(RegistryHive hive)
    {
        if (_applicationHive is not null)
            return WindowsStartupRunRegistry.KeyPath(_applicationHive) ?? throw new UnauthorizedAccessException();
        if (hive == RegistryHive.LocalMachine) return @"\REGISTRY\MACHINE";
        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
        return identity.User is { } sid ? $@"\REGISTRY\USER\{sid.Value}" : throw new UnauthorizedAccessException();
    }

    private static bool ValidKind(string kind) => kind is "Run" or "Run32" or "StartupFolder";
}

