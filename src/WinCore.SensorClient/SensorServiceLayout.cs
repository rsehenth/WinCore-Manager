using System.Runtime.InteropServices;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using WinCore.SensorContracts;

namespace WinCore.SensorClient;

internal static class SensorServiceLayout
{
    internal static readonly Version MinimumHostRuntime = new(10, 0, 16);
    internal const string ServiceName = "WinCoreSensorHost";
    internal const string ServiceArgument = "--sensor-service";
    internal const string SetupExecutable = "WinCore.SensorSetup.exe";
    internal const string PayloadDirectory = "SensorHost";
    internal const string LocalSystem = "LocalSystem";

    internal static string ProductRoot => Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolderOption.DoNotVerify), "WinCore Manager");
    internal static string Root => Path.Combine(ProductRoot, PayloadDirectory);
    internal static string Active => Path.Combine(Root, "active");
    internal static string Incoming => Path.Combine(Root, "incoming");
    internal static string Record => Path.Combine(Root, "installation.txt");
    internal static string ImagePath => Path.Combine(Active, SensorProtocol.HostExecutable);
    internal static string ServiceCommand => $"\"{ImagePath}\" {ServiceArgument}";

    private static readonly string[] TrustedOwners = ["S-1-5-18", "S-1-5-32-544",
        "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"];

    internal static IReadOnlyList<(string Name, string Key)> Files { get; } = Array.AsReadOnly(new[]
    {
        (SensorProtocol.HostExecutable, "WinCoreSensorHostSha256"),
        (SensorProtocol.WindowsMonoHelper, "WinCoreSensorHostMonoSha256"),
        (SensorProtocol.WindowsLibMonoHelper, "WinCoreSensorHostLibMonoSha256")
    });

    // The service is framework-dependent and searches only the machine-wide .NET installation.
    internal static bool IsHostRuntimeInstalled()
    {
        using var machine = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine,
            Microsoft.Win32.RegistryView.Registry32);
        using var key = machine.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64");
        return HasHostRuntime(key?.GetValue("InstallLocation") as string ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet"));
    }

    internal static bool HasHostRuntime(string dotnetRoot)
    {
        const string framework = "Microsoft.NETCore.App";
        var shared = Path.Combine(dotnetRoot, "shared", framework);
        // The stable apphost resolves only release frameworks and skips directories without the framework manifest.
        return Directory.Exists(shared) && Directory.EnumerateDirectories(shared).Any(directory =>
            Version.TryParse(Path.GetFileName(directory), out var version) &&
            version.Major == MinimumHostRuntime.Major && version.Minor == MinimumHostRuntime.Minor &&
            version >= MinimumHostRuntime && version.Revision < 0 &&
            File.Exists(Path.Combine(directory, framework + ".deps.json")));
    }

    internal static string? ReadPin(Assembly assembly, string key)
    {
        var pin = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().SingleOrDefault(a => a.Key == key)?.Value;
        return pin is { Length: 64 } && pin.All(Uri.IsHexDigit) ? pin : null;
    }

    internal static IReadOnlyDictionary<string, string> ReadPayloadPins(Assembly assembly) =>
        Files.Select(f => (f.Name, Pin: ReadPin(assembly, f.Key))).Where(f => f.Pin is not null)
            .ToDictionary(f => f.Name, f => f.Pin!, StringComparer.Ordinal);

    internal static bool IsPayloadIntact(string directory, IReadOnlyDictionary<string, string> pins)
    {
        if (pins.Count != Files.Count || !IsProtectedDirectory(directory) ||
            Directory.EnumerateFileSystemEntries(directory).Count() != Files.Count)
            return false;

        return Files.All(file =>
        {
            var path = Path.Combine(directory, file.Name);
            if (!pins.TryGetValue(file.Name, out var pin) || !IsProtectedFile(path)) return false;
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return HashMatches(stream, pin);
        });
    }

    internal static bool HashMatches(Stream stream, string pin) =>
        string.Equals(Convert.ToHexString(SHA256.HashData(stream)), pin, StringComparison.OrdinalIgnoreCase);

    internal static bool IsProtectedDirectory(string path)
    {
        for (var dir = new DirectoryInfo(path); dir is not null; dir = dir.Parent)
        {
            if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            // The volume root may permit creating sibling directories, but never deleting an existing child.
            var isVolumeRoot = dir.Parent is null;
            uint writeMask = isVolumeRoot ? 0x000D0150u : 0x000D0156u;
            if (!OnlyAdministratorsWrite(dir.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access), writeMask))
                return false;
        }
        return true;
    }

    internal static bool IsProtectedFile(string path)
    {
        var file = new FileInfo(path);
        return file.Exists && (file.Attributes & FileAttributes.ReparsePoint) == 0 &&
            OnlyAdministratorsWrite(file.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access), 0x000D0116u);
    }

    private static bool OnlyAdministratorsWrite(ObjectSecurity security, uint writeMask)
    {
        var descriptor = new RawSecurityDescriptor(security.GetSecurityDescriptorBinaryForm(), 0);
        if (descriptor.Owner is not { } owner || !TrustedOwners.Contains(owner.Value) ||
            descriptor.DiscretionaryAcl is not { } acl)
            return false;

        foreach (var entry in acl)
        {
            if (entry is not CommonAce ace || ace.IsCallback) return false;
            if (ace.AceQualifier == AceQualifier.AccessAllowed && (ace.AceFlags & AceFlags.InheritOnly) == 0 &&
                ((uint)ace.AccessMask & (writeMask | 0x50000000u)) != 0 && !TrustedOwners.Contains(ace.SecurityIdentifier.Value))
                return false;
        }
        return true;
    }

    internal static InstallRecord? ReadRecord()
    {
        if (!IsProtectedDirectory(Root))
        {
            // An existing untrusted path (including a dangling junction) must never look uninstalled.
            if (TryGetAttributes(Root) is not null || TryGetAttributes(ProductRoot) is not null &&
                !IsProtectedDirectory(ProductRoot))
                throw new UnauthorizedAccessException("SensorHost directory is untrusted.");
            return null;
        }

        if (TryGetAttributes(Record) is null) return null;
        if (!IsProtectedFile(Record)) throw new UnauthorizedAccessException("SensorHost installation record is untrusted.");
        using var stream = new FileStream(Record, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length is < 1 or > 256) throw new InvalidDataException("Invalid SensorHost installation record.");
        using var reader = new StreamReader(stream);
        return InstallRecord.Parse(reader.ReadToEnd());
    }

    internal static FileAttributes? TryGetAttributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    internal static bool IsExpectedAccountSid(string text, out SecurityIdentifier? sid)
    {
        sid = null;
        if (text.Length is < 10 or > 110 || !(text.StartsWith("S-1-5-21-", StringComparison.Ordinal) ||
            text.StartsWith("S-1-12-1-", StringComparison.Ordinal))) return false;
        try
        {
            var parsed = new SecurityIdentifier(text);
            if (parsed.Value != text || text.Count(c => c == '-') != 7) return false;
            sid = parsed;
            return true;
        }
        catch (ArgumentException) { return false; }
    }

    internal static string PipeName(SecurityIdentifier user) => $"WinCore.SensorHost.Service.v{SensorProtocol.Version}.{user.Value}";

    internal static string ServiceSecurity(SecurityIdentifier user) =>
        $"O:SYG:SYD:P(D;;GA;;;NU)(D;;GA;;;AN)(A;;GA;;;SY)(A;;GA;;;BA)(A;;0x00020015;;;{user.Value})";

    internal static bool RestrictNativeLibrarySearch(bool installed) => SetDefaultDllDirectories(installed ? 0xA00u : 0x800u); // System32, plus the protected service directory.

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDefaultDllDirectories(uint flags);

    internal static bool IsExpectedWindowsError(Exception error) =>
        error is IOException or UnauthorizedAccessException or System.Security.SecurityException or
            System.ComponentModel.Win32Exception or InvalidDataException;
}

internal sealed record InstallRecord(Version Version, SecurityIdentifier User, bool Committed)
{
    internal static InstallRecord Parse(string text)
    {
        var fields = text.Split('|');
        if (fields.Length != 3 || fields[0] is not ("ready" or "pending") ||
            !Version.TryParse(fields[1], out var version) || version.Build < 0 || version.Revision >= 0 ||
            !SensorServiceLayout.IsExpectedAccountSid(fields[2], out var user))
            throw new InvalidDataException("Invalid SensorHost installation record.");
        return new(version, user!, fields[0] == "ready");
    }

    public override string ToString() => $"{(Committed ? "ready" : "pending")}|{Version}|{User.Value}";
}
