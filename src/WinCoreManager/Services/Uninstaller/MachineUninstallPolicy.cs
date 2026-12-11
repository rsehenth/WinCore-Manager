using System.ComponentModel;
using System.IO;
using System.Reflection.PortableExecutable;
using System.Security;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32;
using WinCoreManager.Models;

namespace WinCoreManager.Services.Uninstaller;

internal sealed record UninstallImage(CleanupFileIdentity Identity, string Digest);

internal static class MachineUninstallPolicy
{
    private const uint ChangeSecurityOrDelete = 0xD0000; // WRITE_OWNER, WRITE_DAC, DELETE.

    internal static bool IsMachine(InstalledProgram program) =>
        program.IsMsi && program.MsiContext != 0 ? program.MsiContext == WindowsMsiInventory.Machine :
        ResiduePathRules.TryParseRegistryPath(program.RegistryPath, out var hive, out _) &&
        hive == ResidueRegistryHive.LocalMachine;

    internal static bool MatchesRegistration(UninstallPlan plan)
    {
        var program = plan.Program;
        if (plan.Method == UninstallMethod.Msi)
        {
            if (program.MsiContext == 0 || WindowsMsiInventory.ReadUniqueContext(program.MsiProductCode) != program.MsiContext)
                return false;
            if (program.RegistryPath.Length == 0) return true;
        }

        if (!TryGetRegistration(program, out var hive, out var view, out var leaf)) return false;
        var scope = hive == RegistryHive.LocalMachine ? ResidueRegistryHive.LocalMachine : ResidueRegistryHive.CurrentUser;
        if (plan.Method == UninstallMethod.Msi && hive == RegistryHive.CurrentUser && IsMachine(program))
            return false;

        const string path = WindowsUninstallRegistryView.UninstallPath;
        var registration = $@"{path}\{leaf}";
        using var baseKey = RegistryKey.OpenBaseKey(hive, view);
        using var root = baseKey.OpenSubKey(path, writable: false);
        using var key = root?.OpenSubKey(leaf, writable: false);
        if (root is null || key is null) return false;
        if (WindowsResidueRegistry.IsSymbolicLink(scope, path, program.Is64Bit) ||
            WindowsResidueRegistry.IsSymbolicLink(scope, registration, program.Is64Bit)) return false;

        if (hive == RegistryHive.LocalMachine)
        {
            // Machine registrations must be administered by a trusted principal, independently of the file hash.
            // KEY_CREATE_LINK alone cannot create or redirect a child. Windows also requires
            // KEY_CREATE_SUB_KEY, and the explicit link probe above catches preexisting links.
            const uint registryWrite = ChangeSecurityOrDelete | 0x6; // SET_VALUE, CREATE_SUB_KEY
            // Windows client templates keep the legacy Terminal Server ACE. The exception only applies to
            // that exact default grant, inherited on the child, and never to file or directory ACLs.
            var allowLegacy = IsLocalWindowsClient();
            if (!IsAdministratorControlled(MachineUninstallAcl.ReadRegistryKey(root.Handle), registryWrite,
                    registry: true, allowLegacyTerminalAce: allowLegacy) ||
                !IsAdministratorControlled(MachineUninstallAcl.ReadRegistryKey(key.Handle), registryWrite,
                    registry: true, allowLegacyTerminalAce: allowLegacy, inheritedOnly: true))
                return false;
        }

        var current = RegistryProgramScanner.TryCreateFromRegistry(
            new WindowsUninstallRegistryView.RegistryUninstallKey(key, leaf, program.Is64Bit));
        if (current is null || current.Name != program.Name || current.Publisher != program.Publisher ||
            current.DisplayVersion != program.DisplayVersion || current.InstallLocation != program.InstallLocation ||
            current.Kind != program.Kind || current.MsiProductCode != program.MsiProductCode ||
            current.IsProtected != program.IsProtected || current.IsSystemComponent != program.IsSystemComponent ||
            current.IsUpdate != program.IsUpdate || current.UninstallString != program.UninstallString ||
            current.QuietUninstallString != program.QuietUninstallString)
            return false;

        if (plan.Method == UninstallMethod.Msi || hive == RegistryHive.CurrentUser) return true;
        return IsExplicitCommand(current.UninstallString, plan.ExecutablePath, plan.Arguments) ||
            current.HasQuietUninstall && IsExplicitCommand(current.QuietUninstallString, plan.ExecutablePath, plan.Arguments);
    }

    internal static bool? EntryExists(InstalledProgram program)
    {
        if (TryGetRegistration(program, out var hive, out var view, out var leaf))
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var entry = baseKey.OpenSubKey($@"{WindowsUninstallRegistryView.UninstallPath}\{leaf}", writable: false);
            if (entry is not null) return true;
            if (!program.IsMsi) return false;
        }
        return program.IsMsi ? WindowsMsiInventory.IsProductInstalled(program.MsiProductCode, program.MsiContext) : null;
    }

    private static bool TryGetRegistration(InstalledProgram program, out RegistryHive hive, out RegistryView view,
        out string leaf)
    {
        view = program.Is64Bit ? RegistryView.Registry64 : RegistryView.Registry32;
        leaf = string.Empty;
        hive = RegistryHive.LocalMachine;
        if (!ResiduePathRules.TryParseRegistryPath(program.RegistryPath, out var scope, out var subkey))
            return false;
        if (scope == ResidueRegistryHive.CurrentUser) hive = RegistryHive.CurrentUser;
        var prefix = WindowsUninstallRegistryView.UninstallPath + "\\";
        if (!subkey.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        leaf = subkey[prefix.Length..];
        return leaf.Length > 0 && !leaf.Contains('\\') &&
            string.Equals(leaf, program.RegistryKeyName, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsExplicitCommand(string? command, string executable, string arguments)
    {
        if (string.IsNullOrWhiteSpace(command) || command.Any(c => char.IsControl(c) && c != '\t'))
            return false;
        var text = command.Trim().AsSpan();
        var target = text[0] == '"' ? $"\"{executable}\"" : executable;
        if (!text.StartsWith(target, StringComparison.OrdinalIgnoreCase)) return false;
        var tail = text[target.Length..];
        if (!tail.IsEmpty && !char.IsWhiteSpace(tail[0])) return false;
        if (!tail.Trim().SequenceEqual(arguments)) return false;

        var quoted = false;
        var backslashes = 0;
        foreach (var character in tail)
        {
            if (character == '"' && backslashes % 2 == 0) quoted = !quoted;
            if (!quoted && character is '&' or '|' or '<' or '>') return false;
            backslashes = character == '\\' ? backslashes + 1 : 0;
        }
        return !quoted;
    }

    internal static UninstallImage? ReadImage(FileStream stream, string path)
    {
        if (ResidueFileGuard.ReadUninstallIdentity(stream.SafeFileHandle, path) is not { } identity) return null;
        using (var pe = new PEReader(stream, PEStreamOptions.LeaveOpen))
        {
            var headers = pe.PEHeaders;
            var characteristics = headers.CoffHeader.Characteristics;
            if (headers.PEHeader is null || !characteristics.HasFlag(Characteristics.ExecutableImage) ||
                characteristics.HasFlag(Characteristics.Dll))
                return null;
        }
        stream.Position = 0;
        return new(identity, Convert.ToHexString(SHA256.HashData(stream)));
    }

    internal static bool IsProtectedImagePath(string path)
    {
        const uint writeFile = ChangeSecurityOrDelete | 0x116;
        var acl = MachineUninstallAcl.ReadFile(path);
        return IsAdministratorControlled(acl, writeFile) && IsProtectedProgramFilesDirectory(Path.GetDirectoryName(path)!);
    }

    internal static bool IsProtectedUninstallImage(string path)
    {
        const uint writeFile = ChangeSecurityOrDelete | 0x116;
        var fileAcl = MachineUninstallAcl.ReadFile(path);
        if (!IsAdministratorControlled(fileAcl, writeFile)) return false;

        var folder = new DirectoryInfo(Path.GetDirectoryName(path)!);
        var chain = new List<ImageChainComponent>();
        for (DirectoryInfo? current = folder; current is not null; current = current.Parent)
        {
            chain.Add(new(MachineUninstallAcl.ReadFile(current.FullName),
                IsImmediate: current.FullName == folder.FullName,
                IsReparsePoint: (current.Attributes & FileAttributes.ReparsePoint) != 0));
        }
        return IsProtectedImageChain(chain);
    }

    /// <summary>
    /// Componente da cadeia de diretórios entre a pasta do executável e a raiz do volume.
    /// Atributos e atributos estendidos isolados não substituem, renomeiam ou
    /// redirecionam componentes da cadeia.
    /// </summary>
    internal readonly record struct ImageChainComponent(RawSecurityDescriptor Folder, bool IsImmediate, bool IsReparsePoint);

    internal static bool IsProtectedImageChain(IReadOnlyList<ImageChainComponent> chain)
    {
        // Substituir um componente exige DELETE/DELETE_CHILD (apagar ou renomear a pasta ou os
        // filhos dela), reescrever ACL ou proprietário. Criar arquivos e
        // pastas importa apenas na pasta imediata (plantio de biblioteca ao lado do executável
        // que será elevado); em ancestrais é criação de irmãos, sem efeito sobre o caminho.
        const uint replaceChain = ChangeSecurityOrDelete | 0x40; // DELETE_CHILD
        const uint plantBesideImage = replaceChain | 0x6; // criar arquivo/pasta na pasta do executável
        foreach (var component in chain)
        {
            if (component.IsReparsePoint) return false;
            if (!IsAdministratorControlled(component.Folder, component.IsImmediate ? plantBesideImage : replaceChain))
                return false;
        }
        return true;
    }

    internal static bool IsProtectedProgramFilesDirectory(string folder)
    {
        var roots = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 };
        if (!roots.Select(root => Environment.GetFolderPath(root)).Any(root => root.Length > 0 &&
            folder.StartsWith(Path.TrimEndingDirectorySeparator(root) + "\\", StringComparison.OrdinalIgnoreCase)))
            return false;

        const uint writeFile = ChangeSecurityOrDelete | 0x116; // write/append data, EA, attributes
        for (var current = new DirectoryInfo(folder); current is not null; current = current.Parent)
        {
            // The Windows volume root can allow creating sibling folders. Deleting or
            // replacing an existing child, including through a junction, stays prohibited.
            var changes = current.Parent is null ? writeFile & ~4u : writeFile;
            var acl = MachineUninstallAcl.ReadFile(current.FullName);
            if (!IsAdministratorControlled(acl, changes | 0x40)) return false; // DELETE_CHILD
        }
        return true;
    }

    internal static bool IsAdministratorControlled(RawSecurityDescriptor descriptor, uint writeMask,
        bool registry = false, bool allowLegacyTerminalAce = false, bool inheritedOnly = false) =>
        MachineUninstallAcl.IsAdministratorControlled(descriptor, writeMask, registry, allowLegacyTerminalAce, inheritedOnly);

    internal static bool IsLocalWindowsClient()
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (identity.Groups is not { } groups || groups.Any(sid => sid.Value is "S-1-5-13" or "S-1-5-14"))
            return false;
        using var options = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\ProductOptions");
        using var terminal = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Terminal Server");
        return options?.GetValue("ProductType") is "WinNT" && terminal?.GetValue("TSAppCompat") is null or 0;
    }

    internal static bool IsValidationError(Exception error) =>
        error is IOException or UnauthorizedAccessException or Win32Exception or SecurityException or
            ArgumentException or BadImageFormatException or InvalidOperationException;
}
