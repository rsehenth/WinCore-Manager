using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Services;

internal enum WindowsStartupState
{
    Disabled,
    Enabled,
    DisabledByWindows,
    StaleMissingExecutable,
    AnotherCopyRegistered,
    InvalidOrOtherEntry,
    DifferentDesktopUser,
    AccessDenied,
    Unknown,
}

internal sealed record WindowsStartupStatus(
    WindowsStartupState State,
    string? RegisteredCommand = null,
    string? RegisteredExecutablePath = null,
    string? ErrorDetail = null);

internal sealed record WindowsStartupChangeResult(
    bool Success,
    WindowsStartupStatus Status,
    string? MessageKey = null,
    string? MessageArgument = null);

internal readonly record struct RunEntryValue(RegistryValueKind Kind, object? Value);

internal interface IRunKeyStore
{
    bool TryReadRunValue(string userSid, string valueName, out RunEntryValue? entry, out bool accessDenied);
    bool TryWriteRunValue(string userSid, string valueName, string command, out bool accessDenied);
    bool TryDeleteRunValue(string userSid, string valueName, out bool accessDenied);
    bool TryReadApprovalBytes(string userSid, string valueName, out byte[]? bytes, out bool accessDenied);
    bool TryWriteApprovalBytes(string userSid, string valueName, byte[] bytes, out bool accessDenied);
    bool TryDeleteApprovalValue(string userSid, string valueName, out bool accessDenied);
}

internal interface IWindowsStartupRegistration
{
    WindowsStartupStatus Inspect();
    WindowsStartupChangeResult SetEnabled(bool enabled);
    WindowsStartupChangeResult RemoveStaleEntry();
}

internal sealed record WindowsStartupUserContext(bool Allowed, bool DifferentDesktopUser, string? UserSid);

internal sealed class WindowsStartupRegistration : IWindowsStartupRegistration
{
    internal const string ValueName = "WinCoreManager";
    internal const string ExecutableName = "WinCoreManager.exe";
    private static readonly byte[] EnabledApprovalBytes = [2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    private readonly IRunKeyStore _store;
    private readonly string _valueName;
    private readonly Func<string?> _resolveExecutablePath;
    private readonly Func<string, bool> _fileExists;
    private readonly Func<WindowsStartupUserContext> _verifyUser;

    public WindowsStartupRegistration()
        : this(
            new WindowsRunKeyStore(),
            () => ResolveProductionExecutablePath(AppContext.BaseDirectory, Environment.ProcessPath),
            File.Exists,
            VerifyProductionInteractiveUser,
            SelfUpdate.SetupInstallation.IsInstalled(AppContext.BaseDirectory) ? ValueName + ".Installed" : ValueName)
    {
    }

    internal WindowsStartupRegistration(
        IRunKeyStore store,
        Func<string?> resolveExecutablePath,
        Func<string, bool> fileExists,
        Func<WindowsStartupUserContext> verifyUser, string valueName = ValueName)
    {
        _store = store;
        _valueName = valueName;
        _resolveExecutablePath = resolveExecutablePath;
        _fileExists = fileExists;
        _verifyUser = verifyUser;
    }

    public WindowsStartupStatus Inspect()
    {
        var user = _verifyUser();
        if (user.DifferentDesktopUser)
            return new(WindowsStartupState.DifferentDesktopUser);
        if (!user.Allowed || string.IsNullOrWhiteSpace(user.UserSid))
            return new(WindowsStartupState.Unknown);

        return InspectForUser(user.UserSid);
    }

    public WindowsStartupChangeResult SetEnabled(bool enabled)
    {
        var user = _verifyUser();
        if (user.DifferentDesktopUser)
            return new(false, new(WindowsStartupState.DifferentDesktopUser), "Settings.StartWithWindows.DifferentDesktopUser");
        if (!user.Allowed || string.IsNullOrWhiteSpace(user.UserSid))
            return new(false, new(WindowsStartupState.Unknown), "Settings.StartWithWindows.Unknown");

        var current = InspectForUser(user.UserSid);
        return enabled ? EnableForUser(user.UserSid, current) : DisableForUser(user.UserSid, current);
    }

    public WindowsStartupChangeResult RemoveStaleEntry()
    {
        var user = _verifyUser();
        if (user.DifferentDesktopUser)
            return new(false, new(WindowsStartupState.DifferentDesktopUser), "Settings.StartWithWindows.DifferentDesktopUser");
        if (!user.Allowed || string.IsNullOrWhiteSpace(user.UserSid))
            return new(false, new(WindowsStartupState.Unknown), "Settings.StartWithWindows.Unknown");

        var current = InspectForUser(user.UserSid);
        if (current.State != WindowsStartupState.StaleMissingExecutable)
            return new(false, current, MessageForState(current.State), current.RegisteredExecutablePath);

        if (!_store.TryDeleteRunValue(user.UserSid, _valueName, out var denied))
        {
            var status = new WindowsStartupStatus(denied ? WindowsStartupState.AccessDenied : WindowsStartupState.Unknown);
            return new(false, status, denied ? "Settings.StartWithWindows.AccessDenied" : "Settings.StartWithWindows.Unknown");
        }
        _ = _store.TryDeleteApprovalValue(user.UserSid, _valueName, out _);
        var updated = InspectForUser(user.UserSid);
        return updated.State == WindowsStartupState.Disabled
            ? new(true, updated, "Settings.StartWithWindows.StaleRemoved")
            : new(false, updated, "Settings.StartWithWindows.Unknown");
    }

    private WindowsStartupChangeResult EnableForUser(string userSid, WindowsStartupStatus current)
    {
        if (current.State == WindowsStartupState.AccessDenied)
            return new(false, current, "Settings.StartWithWindows.AccessDenied");
        if (current.State == WindowsStartupState.Unknown)
            return new(false, current, "Settings.StartWithWindows.Unknown");
        if (current.State == WindowsStartupState.AnotherCopyRegistered)
            return new(false, current, "Settings.StartWithWindows.AnotherCopy", current.RegisteredExecutablePath);
        if (current.State == WindowsStartupState.InvalidOrOtherEntry)
            return new(false, current, "Settings.StartWithWindows.InvalidEntry");

        var executable = _resolveExecutablePath();
        if (string.IsNullOrWhiteSpace(executable) || !_fileExists(executable))
            return new(false, current, "Settings.StartWithWindows.UnavailablePath");

        var command = FormatCommand(executable);
        if (current.State == WindowsStartupState.Enabled &&
            string.Equals(current.RegisteredCommand, command, StringComparison.Ordinal))
        {
            return new(true, current, "Settings.StartWithWindows.Enabled");
        }

        if (current.State == WindowsStartupState.DisabledByWindows)
        {
            if (!_store.TryWriteApprovalBytes(userSid, _valueName, EnabledApprovalBytes, out var approvalDenied))
            {
                var failed = new WindowsStartupStatus(approvalDenied ? WindowsStartupState.AccessDenied : WindowsStartupState.Unknown);
                return new(false, failed, approvalDenied ? "Settings.StartWithWindows.AccessDenied" : "Settings.StartWithWindows.Unknown");
            }
        }

        if (!string.Equals(current.RegisteredCommand, command, StringComparison.Ordinal))
        {
            if (!_store.TryWriteRunValue(userSid, _valueName, command, out var denied))
            {
                var failed = new WindowsStartupStatus(denied ? WindowsStartupState.AccessDenied : WindowsStartupState.Unknown);
                return new(false, failed, denied ? "Settings.StartWithWindows.AccessDenied" : "Settings.StartWithWindows.Unknown");
            }
        }

        var verified = InspectForUser(userSid);
        return verified.State == WindowsStartupState.Enabled
            ? new(true, verified, "Settings.StartWithWindows.Enabled")
            : new(false, verified, MessageForState(verified.State) ?? "Settings.StartWithWindows.Unknown", verified.RegisteredExecutablePath);
    }

    private WindowsStartupChangeResult DisableForUser(string userSid, WindowsStartupStatus current)
    {
        if (current.State == WindowsStartupState.Disabled)
            return new(true, current, "Settings.StartWithWindows.Disabled");
        if (current.State == WindowsStartupState.AccessDenied)
            return new(false, current, "Settings.StartWithWindows.AccessDenied");
        if (current.State == WindowsStartupState.Unknown)
            return new(false, current, "Settings.StartWithWindows.Unknown");
        if (current.State == WindowsStartupState.AnotherCopyRegistered)
            return new(false, current, "Settings.StartWithWindows.AnotherCopy", current.RegisteredExecutablePath);
        if (current.State == WindowsStartupState.InvalidOrOtherEntry)
            return new(false, current, "Settings.StartWithWindows.InvalidEntry");

        if (!_store.TryDeleteRunValue(userSid, _valueName, out var denied))
        {
            var failed = new WindowsStartupStatus(denied ? WindowsStartupState.AccessDenied : WindowsStartupState.Unknown);
            return new(false, failed, denied ? "Settings.StartWithWindows.AccessDenied" : "Settings.StartWithWindows.Unknown");
        }
        _ = _store.TryDeleteApprovalValue(userSid, _valueName, out _);

        var verified = InspectForUser(userSid);
        return verified.State == WindowsStartupState.Disabled
            ? new(true, verified, "Settings.StartWithWindows.Disabled")
            : new(false, verified, MessageForState(verified.State) ?? "Settings.StartWithWindows.Unknown", verified.RegisteredExecutablePath);
    }

    private WindowsStartupStatus InspectForUser(string userSid)
    {
        if (!_store.TryReadRunValue(userSid, _valueName, out var entry, out var runDenied))
            return new(runDenied ? WindowsStartupState.AccessDenied : WindowsStartupState.Unknown);

        if (entry is null)
            return new(WindowsStartupState.Disabled);

        if (entry.Value.Kind is not (RegistryValueKind.String or RegistryValueKind.ExpandString) ||
            entry.Value.Value is not string rawCommand ||
            string.IsNullOrWhiteSpace(rawCommand))
        {
            return new(WindowsStartupState.InvalidOrOtherEntry);
        }

        if (!TryExtractWinCoreExecutable(rawCommand, entry.Value.Kind == RegistryValueKind.ExpandString, out var registeredExe))
            return new(WindowsStartupState.InvalidOrOtherEntry, rawCommand);

        var currentExe = _resolveExecutablePath();
        var matchesCurrent = currentExe is not null &&
            string.Equals(NormalizePath(registeredExe), NormalizePath(currentExe), StringComparison.OrdinalIgnoreCase);

        if (!matchesCurrent)
        {
            return _fileExists(registeredExe)
                ? new(WindowsStartupState.AnotherCopyRegistered, rawCommand, registeredExe)
                : new(WindowsStartupState.StaleMissingExecutable, rawCommand, registeredExe);
        }

        if (!_store.TryReadApprovalBytes(userSid, _valueName, out var approvalBytes, out var approvalDenied))
            return new(approvalDenied ? WindowsStartupState.AccessDenied : WindowsStartupState.Unknown, rawCommand, registeredExe);

        return EvaluateApproval(approvalBytes) switch
        {
            StartupStatus.Enabled => new(WindowsStartupState.Enabled, rawCommand, registeredExe),
            StartupStatus.Disabled => new(WindowsStartupState.DisabledByWindows, rawCommand, registeredExe),
            _ => new(WindowsStartupState.Unknown, rawCommand, registeredExe),
        };
    }

    internal static StartupStatus EvaluateApproval(byte[]? bytes)
    {
        if (bytes is null) return StartupStatus.Enabled;
        if (bytes.Length != 12) return StartupStatus.Unknown;
        var state = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        return state switch
        {
            2 or 6 => StartupStatus.Enabled,
            3 or 7 => StartupStatus.Disabled,
            _ => StartupStatus.Unknown,
        };
    }

    internal static string FormatCommand(string executablePath) =>
        $"\"{NormalizePath(executablePath)}\" {SingleInstanceChannel.WindowsStartupArgument}";

    internal static bool TryExtractWinCoreExecutable(string rawCommand, bool expand, out string executablePath)
    {
        executablePath = string.Empty;
        var trimmed = rawCommand.Trim();
        if (trimmed.Length == 0) return false;

        string candidate;
        if (trimmed[0] == '"')
        {
            var end = trimmed.IndexOf('"', 1);
            if (end <= 1 || (end + 1 < trimmed.Length && !char.IsWhiteSpace(trimmed[end + 1])))
                return false;
            candidate = trimmed[1..end];
        }
        else if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            candidate = trimmed;
        }
        else
        {
            var space = trimmed.IndexOfAny([' ', '\t']);
            candidate = space < 0 ? trimmed : trimmed[..space];
        }

        candidate = candidate.Trim().Trim('"');
        if (expand) candidate = Environment.ExpandEnvironmentVariables(candidate);
        if (candidate.Length == 0 || candidate.Any(char.IsControl) || !Path.IsPathRooted(candidate))
            return false;

        try
        {
            var normalized = NormalizePath(candidate);
            if (!Path.GetFileName(normalized).Equals(ExecutableName, StringComparison.OrdinalIgnoreCase))
                return false;
            executablePath = normalized;
            return true;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex))
        {
            return false;
        }
    }

    internal static string? ResolveProductionExecutablePath(string baseDirectory, string? processPath)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory) || string.IsNullOrWhiteSpace(processPath))
            return null;

        try
        {
            var canonicalDir = ResidueFileGuard.ResolveLocalDirectory(baseDirectory);
            if (canonicalDir is null) return null;
            var expected = NormalizePath(Path.Combine(canonicalDir, ExecutableName));
            var actual = NormalizePath(processPath);
            if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                return null;
            if (IsTemporaryOrUpdaterPath(expected))
                return null;
            return expected;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex))
        {
            return null;
        }
    }

    internal static bool IsTemporaryOrUpdaterPath(string path)
    {
        var normalized = NormalizePath(path);
        var fileName = Path.GetFileName(normalized);
        if (string.Equals(fileName, PortablePackage.Helper, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fileName, PortablePackage.RecoveryHelper, StringComparison.OrdinalIgnoreCase))
            return true;

        var segments = normalized.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (segments.Any(segment => string.Equals(segment, PortablePackage.WorkDirectory, StringComparison.OrdinalIgnoreCase)))
            return true;

        var tempRoot = NormalizePath(Path.GetTempPath());
        return !string.IsNullOrEmpty(tempRoot) &&
               (string.Equals(normalized, tempRoot, StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith(tempRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizePath(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static WindowsStartupUserContext VerifyProductionInteractiveUser()
    {
        try
        {
            var currentSid = WindowsSessionCapabilities.CurrentUserSid();
            if (!Environment.IsPrivilegedProcess)
                return new(true, false, currentSid);

            using var shellToken = WindowsSessionCapabilities.OpenDesktopToken(0x000A);
            using var shellIdentity = new WindowsIdentity(shellToken.DangerousGetHandle());
            if (shellIdentity.User is not { } shellSid)
                return new(false, false, null);
            return string.Equals(shellSid.Value, currentSid, StringComparison.OrdinalIgnoreCase)
                ? new(true, false, currentSid)
                : new(false, true, null);
        }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return new(false, false, null);
        }
    }

    private static string? MessageForState(WindowsStartupState state) => state switch
    {
        WindowsStartupState.Enabled => "Settings.StartWithWindows.Enabled",
        WindowsStartupState.Disabled => "Settings.StartWithWindows.Disabled",
        WindowsStartupState.DisabledByWindows => "Settings.StartWithWindows.DisabledByWindows",
        WindowsStartupState.StaleMissingExecutable => "Settings.StartWithWindows.StaleEntry",
        WindowsStartupState.AnotherCopyRegistered => "Settings.StartWithWindows.AnotherCopy",
        WindowsStartupState.InvalidOrOtherEntry => "Settings.StartWithWindows.InvalidEntry",
        WindowsStartupState.DifferentDesktopUser => "Settings.StartWithWindows.DifferentDesktopUser",
        WindowsStartupState.AccessDenied => "Settings.StartWithWindows.AccessDenied",
        WindowsStartupState.Unknown => "Settings.StartWithWindows.Unknown",
        _ => null,
    };
}

internal sealed class WindowsRunKeyStore : IRunKeyStore
{
    private const string RunSubKey = StartupRegistrySource.RunKey;
    private const string ApprovalSubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private readonly Microsoft.Win32.SafeHandles.SafeRegistryHandle? _applicationHive;

    public WindowsRunKeyStore() { }

    internal WindowsRunKeyStore(Microsoft.Win32.SafeHandles.SafeRegistryHandle applicationHive)
    {
        var path = WindowsStartupRunRegistry.KeyPath(applicationHive);
        if (path?.StartsWith(@"\REGISTRY\A\", StringComparison.OrdinalIgnoreCase) != true)
            throw new ArgumentException("Isolated application hive required.", nameof(applicationHive));
        _applicationHive = applicationHive;
    }

    private RegistryKey OpenRoot() => _applicationHive is null
        ? RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default)
        : RegistryKey.FromHandle(new Microsoft.Win32.SafeHandles.SafeRegistryHandle(
            _applicationHive.DangerousGetHandle(), ownsHandle: false));

    private string ExpectedRootPath(string userSid) => _applicationHive is null
        ? $@"\REGISTRY\USER\{userSid}"
        : WindowsStartupRunRegistry.KeyPath(_applicationHive)!;

    public bool TryReadRunValue(string userSid, string valueName, out RunEntryValue? entry, out bool accessDenied)
    {
        entry = null;
        accessDenied = false;
        try
        {
            using var root = OpenRoot();
            using var key = root.OpenSubKey(RunSubKey, writable: false);
            if (key is null) return true;
            if (!MatchesUserKey(key, ExpectedRootPath(userSid), RunSubKey))
            {
                accessDenied = true;
                return false;
            }
            var raw = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (raw is null) return true;
            entry = new(key.GetValueKind(valueName), raw);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
        {
            accessDenied = true;
            return false;
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or ObjectDisposedException)
        {
            return false;
        }
    }

    public bool TryWriteRunValue(string userSid, string valueName, string command, out bool accessDenied)
    {
        accessDenied = false;
        try
        {
            using var root = OpenRoot();
            using var key = root.CreateSubKey(RunSubKey, writable: true);
            if (key is null || !MatchesUserKey(key, ExpectedRootPath(userSid), RunSubKey))
            {
                accessDenied = true;
                return false;
            }
            key.SetValue(valueName, command, RegistryValueKind.String);
            key.Flush();
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
        {
            accessDenied = true;
            return false;
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or ObjectDisposedException)
        {
            return false;
        }
    }

    public bool TryDeleteRunValue(string userSid, string valueName, out bool accessDenied)
    {
        accessDenied = false;
        try
        {
            using var root = OpenRoot();
            using var key = root.OpenSubKey(RunSubKey, writable: true);
            if (key is null) return true;
            if (!MatchesUserKey(key, ExpectedRootPath(userSid), RunSubKey))
            {
                accessDenied = true;
                return false;
            }
            key.DeleteValue(valueName, throwOnMissingValue: false);
            key.Flush();
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
        {
            accessDenied = true;
            return false;
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or ObjectDisposedException)
        {
            return false;
        }
    }

    public bool TryReadApprovalBytes(string userSid, string valueName, out byte[]? bytes, out bool accessDenied)
    {
        bytes = null;
        accessDenied = false;
        try
        {
            using var root = OpenRoot();
            using var key = root.OpenSubKey(ApprovalSubKey, writable: false);
            if (key is null) return true;
            if (!MatchesUserKey(key, ExpectedRootPath(userSid), ApprovalSubKey))
            {
                accessDenied = true;
                return false;
            }
            var raw = key.GetValue(valueName);
            if (raw is null) return true;
            if (key.GetValueKind(valueName) != RegistryValueKind.Binary || raw is not byte[] data)
            {
                bytes = [];
                return true;
            }
            bytes = data;
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
        {
            accessDenied = true;
            return false;
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or ObjectDisposedException)
        {
            return false;
        }
    }

    public bool TryWriteApprovalBytes(string userSid, string valueName, byte[] bytes, out bool accessDenied)
    {
        accessDenied = false;
        try
        {
            using var root = OpenRoot();
            using var key = root.OpenSubKey(ApprovalSubKey, writable: true);
            if (key is null) return false;
            if (!MatchesUserKey(key, ExpectedRootPath(userSid), ApprovalSubKey))
            {
                accessDenied = true;
                return false;
            }
            key.SetValue(valueName, bytes, RegistryValueKind.Binary);
            key.Flush();
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
        {
            accessDenied = true;
            return false;
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or ObjectDisposedException)
        {
            return false;
        }
    }

    public bool TryDeleteApprovalValue(string userSid, string valueName, out bool accessDenied)
    {
        accessDenied = false;
        try
        {
            using var root = OpenRoot();
            using var key = root.OpenSubKey(ApprovalSubKey, writable: true);
            if (key is null) return true;
            if (!MatchesUserKey(key, ExpectedRootPath(userSid), ApprovalSubKey))
            {
                accessDenied = true;
                return false;
            }
            key.DeleteValue(valueName, throwOnMissingValue: false);
            key.Flush();
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
        {
            accessDenied = true;
            return false;
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or ObjectDisposedException)
        {
            return false;
        }
    }

    private static bool MatchesUserKey(RegistryKey key, string rootPath, string relative) =>
        WindowsStartupRunRegistry.MatchesPath(key.Handle, rootPath, relative);
}
