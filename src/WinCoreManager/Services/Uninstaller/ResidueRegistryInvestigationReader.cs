using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Security.Cryptography;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Services.Uninstaller;

internal enum RegistryInvestigationView { Shared, Registry32, Registry64 }
internal enum RegistryInvestigationIssue { Missing, NotApplicable, AccessDenied, Unavailable, Limited, Timeout, Canceled, Changed, Redirected }

internal readonly record struct RegistryInvestigationScope(bool Machine, string? Sid, RegistryInvestigationView View)
{
    internal string Hive => Machine ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER";
    internal string PhysicalRoot => Machine ? "HKEY_LOCAL_MACHINE" : $@"HKEY_USERS\{Sid}";
}

internal sealed record RegistryInvestigationValue(string Name, int Type, string[] Text, int? Number = null, string? Fingerprint = null)
{
    internal string TypeName => Type switch
    {
        0 => "REG_NONE", 1 => "REG_SZ", 2 => "REG_EXPAND_SZ", 3 => "REG_BINARY", 4 => "REG_DWORD",
        7 => "REG_MULTI_SZ", 11 => "REG_QWORD", _ => $"REG_{Type}",
    };
}

internal sealed record RegistryInvestigationRead(string? PhysicalPath = null, long Stamp = 0,
    IReadOnlyList<string>? Children = null, IReadOnlyList<RegistryInvestigationValue>? Values = null,
    RegistryInvestigationIssue? Issue = null, int ValuesExamined = 0, uint? TotalValues = null,
    string? SecurityDigest = null, int NativeBytes = 0);

internal interface IRegistryInvestigationReader
{
    bool HasAlternateView { get; }
    string? CurrentSid { get; }
    ServiceRunState ReadServiceState(string name) => ServiceRunState.Unavailable;
    RegistryInvestigationRead Read(RegistryInvestigationScope scope, string path, bool children,
        Func<string, bool>? readValue, Action checkpoint);

    RegistryInvestigationRead ReadConfigurationLeaf(RegistryInvestigationScope scope, string path, Action checkpoint) =>
        Read(scope, path, children: true, _ => true, checkpoint);

    RegistryInvestigationRead ReadTreeNode(RegistryInvestigationScope scope, string path, Action checkpoint) =>
        ReadConfigurationLeaf(scope, path, checkpoint);
}

internal sealed class WindowsRegistryInvestigationReader : IRegistryInvestigationReader
{
    private const string Classes = @"Software\Classes";
    public bool HasAlternateView => Environment.Is64BitOperatingSystem;
    public string? CurrentSid => WindowsSessionCapabilities.CurrentUserSid() is { Length: > 0 } sid ? sid : null;

    public ServiceRunState ReadServiceState(string name) => WindowsServiceInventory.ReadRunState(name);

    public RegistryInvestigationRead Read(RegistryInvestigationScope scope, string path, bool children,
        Func<string, bool>? readValue, Action checkpoint) =>
        ReadCore(scope, path, children, readValue, checkpoint, configurationLeaf: false);

    public RegistryInvestigationRead ReadConfigurationLeaf(RegistryInvestigationScope scope, string path, Action checkpoint) =>
        ReadCore(scope, path, children: true, name => name.Length <= 256 && !name.Any(char.IsControl) &&
            ResidueRegistryInvestigator.SafeConfigurationName(name), checkpoint, configurationLeaf: true);

    public RegistryInvestigationRead ReadTreeNode(RegistryInvestigationScope scope, string path, Action checkpoint) =>
        ReadCore(scope, path, children: true, name => name.Length <= 256 && !name.Any(char.IsControl) &&
            ResidueRegistryInvestigator.SafeConfigurationName(name), checkpoint, configurationLeaf: false, treeNode: true);

    private RegistryInvestigationRead ReadCore(RegistryInvestigationScope scope, string path, bool children,
        Func<string, bool>? readValue, Action checkpoint, bool configurationLeaf, bool treeNode = false)
    {
        if (!scope.Machine && scope.Sid is null) return new(Issue: RegistryInvestigationIssue.Unavailable);
        var view = scope.View == RegistryInvestigationView.Registry32 ? RegistryView.Registry32 :
            HasAlternateView ? RegistryView.Registry64 : RegistryView.Default;
        try
        {
            using var root = RegistryKey.OpenBaseKey(scope.Machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, view);
            using var key = root.OpenSubKey(path, writable: false);
            if (key is null) return new(Issue: RegistryInvestigationIssue.Missing);

            var physical = WindowsStartupRunRegistry.KeyPath(key.Handle);
            if (physical is null || !ExpectedPhysical(scope, path, physical))
                return new(Issue: RegistryInvestigationIssue.Redirected);

            var stamp = WindowsResidueRegistry.QueryLeafInfo(key.Handle, out var childCount, out var valueCount);
            if (configurationLeaf && (childCount != 0 || valueCount > 64))
                return new(physical, stamp, Issue: RegistryInvestigationIssue.Limited, TotalValues: valueCount);

            if (treeNode && (childCount > RegistryResidueTree.MaxChildren || valueCount > RegistryResidueTree.MaxValues))
                return new(physical, stamp, Issue: RegistryInvestigationIssue.Limited, TotalValues: valueCount);
            if (treeNode && !ResidueRegistryMutation.RegistryKeyIsPlain(key.Handle))
                return new(Issue: RegistryInvestigationIssue.Redirected);

            var limited = (children && childCount > 24_000) || readValue is not null && valueCount > 4096;
            var names = children && childCount <= 24_000 ? key.GetSubKeyNames() : [];
            var values = new List<RegistryInvestigationValue>();
            var visited = 0;
            byte[]? security = treeNode ? ResidueRegistryMutation.ReadReconstructibleSecurity(key.Handle) : null;
            var nativeBytes = security?.Length ?? 0;
            if (readValue is not null && valueCount is > 0 and <= 4096)
            {
                var readAllNative = configurationLeaf || ResiduePathRules.IsUninstallEntryPath($@"{scope.Hive}\{path}");
                foreach (var name in key.GetValueNames())
                {
                    checkpoint();
                    if (!readValue(name)) continue;
                    visited++;
                    var readNumber = readAllNative ||
                        path.Equals(@"SYSTEM\Select", StringComparison.OrdinalIgnoreCase) ||
                        path.StartsWith(@"SYSTEM\ControlSet", StringComparison.OrdinalIgnoreCase) &&
                        path.EndsWith(@"\Enum", StringComparison.OrdinalIgnoreCase) && name.Equals("Count", StringComparison.OrdinalIgnoreCase);
                    if (treeNode)
                    {
                        var raw = WindowsResidueRegistry.ReadNativeValue(key.Handle, name, 8192);
                        var bytes = ((NativeRegistryValue)raw.Data).Bytes;
                        nativeBytes += bytes.Length;
                        if (DescribeValue(name, NativeRegistryValue.GetTypeCode(raw.Kind), bytes,
                                readAllNative: true, ref limited) is { } described) values.Add(described);
                    }
                    else if (ReadValue(key.Handle, name, readNumber, ref limited, readAllNative) is { } value) values.Add(value);
                }
            }

            if (WindowsResidueRegistry.QueryLeafInfo(key.Handle, out var currentChildren, out var currentValues) != stamp ||
                currentChildren != childCount || currentValues != valueCount)
                return new(Issue: RegistryInvestigationIssue.Changed, ValuesExamined: visited);
            if (security is not null &&
                !security.AsSpan().SequenceEqual(ResidueRegistryMutation.ReadReconstructibleSecurity(key.Handle)))
                return new(Issue: RegistryInvestigationIssue.Changed, ValuesExamined: visited);
            return new(physical, stamp, names, values, limited ? RegistryInvestigationIssue.Limited : null, visited, valueCount,
                security is null ? null : Convert.ToHexString(SHA256.HashData(security)), nativeBytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or Win32Exception or InvalidOperationException)
        {
            return new(Issue: ex switch
            {
                UnauthorizedAccessException or System.Security.SecurityException or Win32Exception { NativeErrorCode: 5 }
                    => RegistryInvestigationIssue.AccessDenied,
                Win32Exception { NativeErrorCode: 1018 } => RegistryInvestigationIssue.Changed,
                _ => RegistryInvestigationIssue.Unavailable,
            });
        }
    }

    private static bool ExpectedPhysical(RegistryInvestigationScope scope, string path, string physical)
    {
        var classes = path.Equals(Classes, StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(Classes + "\\", StringComparison.OrdinalIgnoreCase);
        var userClasses = !scope.Machine && classes;
        var root = scope.Machine ? @"\REGISTRY\MACHINE" :
            $@"\REGISTRY\USER\{scope.Sid}{(userClasses ? "_Classes" : "")}";
        var relative = !userClasses ? path : path.Length == Classes.Length ? "" : path[(Classes.Length + 1)..];

        bool IsPath(string suffix) => physical.Equals(suffix.Length == 0 ? root : $@"{root}\{suffix}",
            StringComparison.OrdinalIgnoreCase);

        if (scope.View != RegistryInvestigationView.Registry32 || !Environment.Is64BitOperatingSystem)
            return IsPath(relative);

        // Windows maps x86 and ARM32 to different nodes. Accept the supported mappings only.
        foreach (var redirect in new[] { "Wow6432Node", "WowAA32Node" })
        {
            if (scope.Machine && classes && relative.Length > Classes.Length &&
                IsPath($@"{Classes}\{redirect}\{relative[(Classes.Length + 1)..]}")) return true;
            if (userClasses && IsPath($@"{redirect}\{relative}")) return true;
            if (scope.Machine && !classes && relative.StartsWith(@"Software\", StringComparison.OrdinalIgnoreCase) &&
                IsPath($@"Software\{redirect}\{relative[9..]}")) return true;
        }
        return IsPath(relative);
    }

    internal static RegistryInvestigationValue? ReadValue(SafeRegistryHandle key, string name, bool readNumber,
        ref bool limited, bool readAllNative = false)
    {
        var size = 0;
        var error = RegQueryValueExW(key, name, 0, out var type, null, ref size);
        if (error == 2) return null;
        if (error != 0) throw new Win32Exception(error);
        var supportedNative = readAllNative && type is 0 or 1 or 2 or 3 or 4 or 7 or 11;
        if (!supportedNative && type is not (1 or 2 or 7) && !(readNumber && type == 4 && size == 4))
            return new(name, type, []);
        var isText = type is 1 or 2 or 7;
        if (size < 0 || size > 8192 || isText && size % 2 != 0 || type == 4 && size != 4 || type == 11 && size != 8)
        {
            limited = true;
            return null;
        }
        var bytes = new byte[size];
        if (size > 0)
        {
            error = RegQueryValueExW(key, name, 0, out var readType, bytes, ref size);
            if (error is 2 or 234 || (error == 0 && (readType != type || size != bytes.Length)))
            {
                limited = true;
                return null;
            }
            if (error != 0) throw new Win32Exception(error);
        }
        return DescribeValue(name, type, bytes, readAllNative, ref limited);
    }

    internal static string? ConfigurationFingerprint(IReadOnlyList<RegistryRawValue> rawValues)
    {
        var values = new List<RegistryInvestigationValue>(rawValues.Count);
        foreach (var value in rawValues)
        {
            var limited = false;
            if (value.Data is not NativeRegistryValue data ||
                DescribeValue(value.Name, NativeRegistryValue.GetTypeCode(value.Kind), data.Bytes,
                    readAllNative: true, ref limited) is not { } described)
                return null;
            values.Add(described);
        }
        return ResidueOwnershipPolicy.Stamp(values.OrderBy(value => value.Name, StringComparer.OrdinalIgnoreCase));
    }

    // Use the same representation for discovery and both mutation routes.
    internal static RegistryInvestigationValue? DescribeValue(string name, int type, byte[] bytes,
        bool readAllNative, ref bool limited)
    {
        if (bytes.Length > 8192 || type is not (0 or 1 or 2 or 3 or 4 or 7 or 11) ||
            (type is 1 or 2 or 7 && bytes.Length % 2 != 0) ||
            (type == 4 && bytes.Length != 4) || (type == 11 && bytes.Length != 8))
        {
            limited = true;
            return null;
        }

        var digest = Convert.ToHexString(SHA256.HashData(bytes));
        if (type == 4) return new(name, type, [], BitConverter.ToInt32(bytes), readAllNative ? digest : null);
        if (type is not (1 or 2 or 7)) return new(name, type, [], Fingerprint: digest);
        var raw = Encoding.Unicode.GetString(bytes).TrimEnd('\0');
        if (type != 7 && raw.Contains('\0'))
        {
            limited = true;
            return null;
        }
        return new(name, type, type == 7 ? raw.Split('\0', StringSplitOptions.RemoveEmptyEntries) : [raw],
            Fingerprint: digest);
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegQueryValueExW(SafeRegistryHandle key, string valueName, nint reserved,
        out int type, [Out] byte[]? data, ref int size);
}
