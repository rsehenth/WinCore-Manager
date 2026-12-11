using System.IO;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

/// <summary>
/// Verifica de forma independente se uma chave ARP (HKCU ou HKLM nas visões de 32 e 64 bits) está
/// efetivamente órfã. A própria entrada ARP nunca basta como prova: exige-se ausência confirmada dos
/// artefatos locais referenciados em volume NTFS fixo disponível, ausência de mecanismos de reparo
/// (MSI, WiX, InstallShield, ModifyPath), ausência de instalação ativa ou parcial em locais padrão,
/// ausência de referências ativas (serviços, App Paths, inicialização, processos) e, em HKLM, cadeia
/// de chaves controlada por administradores.
/// </summary>
internal sealed class OrphanArpVerifier(
    ResiduePathRules rules,
    Func<Guid, uint, bool?>? isMsiProductInstalled = null,
    Func<Guid, string, string?>? readMsiProperty = null,
    Func<string, string, bool>? isProtectedMachineKey = null,
    Func<string, bool>? isVolumeAvailable = null)
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static readonly HashSet<string> IndirectUninstallers = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd", "cmd.exe", "cscript", "cscript.exe", "wscript", "wscript.exe",
        "mshta", "mshta.exe", "powershell", "powershell.exe", "pwsh", "pwsh.exe",
        "rundll32", "rundll32.exe", "regsvr32", "regsvr32.exe", "sdbinst", "sdbinst.exe",
    };

    private readonly Func<Guid, uint, bool?> _isMsiInstalled = isMsiProductInstalled ?? WindowsMsiInventory.IsProductInstalled;
    private readonly Func<Guid, string, string?> _readMsiProperty = readMsiProperty ?? WindowsMsiInventory.ReadProductProperty;
    private readonly Func<string, string, bool> _isProtectedMachineKey = isProtectedMachineKey ??
        ((logical, physical) => new ResidueRegistryMutation(rules).IsProtectedHistoricalRegistryKey(logical, physical));
    private readonly Func<string, bool> _isVolumeAvailable = isVolumeAvailable ?? IsFixedNtfsVolumeReady;

    internal bool Verify(
        RegistryInvestigationScope scope,
        string logicalPath,
        RegistryInvestigationRead read,
        PostUninstallTarget target,
        IReadOnlyList<InstalledProgram> liveInventory,
        IReadOnlySet<string> runningImages,
        IReadOnlyList<RegistryInvestigationFinding> otherFindings)
    {
        var fullLogical = $@"{scope.Hive}\{logicalPath}";
        if (!ResiduePathRules.IsUninstallEntryPath(fullLogical) ||
            read.Issue is not null || read.PhysicalPath is null ||
            read.Children is not { Count: 0 } ||
            read.Values is not { Count: > 0 and <= 64 } values ||
            read.TotalValues != values.Count ||
            values.Any(v => v.Fingerprint is null))
            return false;

        if (target.Program.Kind is ProgramKind.StoreApp or ProgramKind.WindowsFeature or
            ProgramKind.WindowsUpdate or ProgramKind.Steam or ProgramKind.SdbInst or ProgramKind.PowerShell)
            return false;

        var leafName = logicalPath[(logicalPath.LastIndexOf('\\') + 1)..];
        if (leafName.StartsWith("Steam App ", StringComparison.OrdinalIgnoreCase)) return false;

        // Proteções estruturais da própria entrada ARP.
        if (Dword(values, "SystemComponent") is > 0 || Dword(values, "NoRemove") is > 0) return false;
        if (!string.IsNullOrWhiteSpace(Text(values, "ParentKeyName"))) return false;
        var releaseType = Text(values, "ReleaseType");
        if (!string.IsNullOrWhiteSpace(releaseType) &&
            (releaseType.Contains("Update", StringComparison.OrdinalIgnoreCase) ||
             releaseType.Contains("Hotfix", StringComparison.OrdinalIgnoreCase) ||
             releaseType.Contains("ServicePack", StringComparison.OrdinalIgnoreCase)))
            return false;

        var displayName = Text(values, "DisplayName");
        if (string.IsNullOrWhiteSpace(displayName) ||
            !ResidueNameMatcher.IsExactProductName(target.Program.Name, displayName))
            return false;

        if (scope.Machine && !_isProtectedMachineKey(logicalPath, read.PhysicalPath))
            return false;

        if (WinGetNative.WindowsInstallerBusy()) return false;

        // Qualquer outra instalação ativa do mesmo produto no inventário preserva a entrada.
        var trimmedProduct = ResidueNameMatcher.TrimProductName(target.Program.Name);
        foreach (var other in liveInventory)
        {
            if (IsSameArpEntry(scope, fullLogical, other)) continue;
            if (ResidueNameMatcher.IsExactProductName(trimmedProduct, other.Name))
                return false;
        }

        // Verificar MSI, WiX e mecanismos de reparo.
        var msiFlag = Dword(values, "WindowsInstaller") is > 0;
        var uninstallString = Text(values, "UninstallString") ?? string.Empty;
        var quietString = Text(values, "QuietUninstallString") ?? string.Empty;
        var modifyPath = Text(values, "ModifyPath") ?? string.Empty;
        var msiCode = ResolveMsiCode(leafName, msiFlag, uninstallString, quietString, modifyPath, target.Program.MsiProductCode);
        var absentMsiProof = false;
        if (msiFlag || msiCode != Guid.Empty)
        {
            if (msiCode == Guid.Empty) return false;
            foreach (var ctx in new[] { WindowsMsiInventory.Machine, WindowsMsiInventory.UnmanagedUser, WindowsMsiInventory.ManagedUser })
            {
                if (_isMsiInstalled(msiCode, ctx) != false) return false;
            }
            if (_readMsiProperty(msiCode, "LocalPackage") is { Length: > 0 } localPkg)
            {
                if (!ConfirmFileAbsent(localPkg)) return false;
            }
            var packed = MsiGuidPacker.ToPackedString(msiCode);
            if (otherFindings.Any(f => f.Source == RegistryInvestigationSource.Msi &&
                f.Path.Contains(packed, StringComparison.OrdinalIgnoreCase)))
                return false;
            absentMsiProof = true;
        }

        var bundleCache = Text(values, "BundleCachePath");
        if (!string.IsNullOrWhiteSpace(bundleCache) && !ConfirmFileAbsent(bundleCache))
            return false;
        if (Guid.TryParse(Text(values, "BundleProviderKey"), out var bundleGuid) && bundleGuid != Guid.Empty &&
            string.IsNullOrWhiteSpace(bundleCache) && string.IsNullOrWhiteSpace(uninstallString))
            return false;

        // ModifyPath funcional indica capacidade de reparo disponível.
        if (!string.IsNullOrWhiteSpace(modifyPath))
        {
            if (IsMsiCommand(modifyPath))
            {
                if (!absentMsiProof) return false;
            }
            else if (TryExtractConcreteLocalExe(modifyPath, out var modifyExe))
            {
                if (!ConfirmFileAbsent(modifyExe)) return false;
            }
            else
            {
                return false;
            }
        }

        // Verificar comandos de desinstalação: todos os concretos precisam estar ausentes.
        var absentUninstallers = 0;
        var uninstallerParents = new List<string>();
        foreach (var command in new[] { uninstallString, quietString })
        {
            if (string.IsNullOrWhiteSpace(command)) continue;
            if (IsMsiCommand(command))
            {
                if (!absentMsiProof) return false;
                continue;
            }
            if (!TryExtractConcreteLocalExe(command, out var exePath))
                return false;
            if (!ConfirmFileAbsent(exePath))
                return false;
            absentUninstallers++;
            if (Path.GetDirectoryName(exePath) is { } parent &&
                !InstallerMetadataEnricher.IsSharedBootstrapperCache(parent) &&
                rules.DescribeFileSystemProtection(parent, false, allowMachineCleanup: true) is null)
                uninstallerParents.Add(parent);
        }

        // Verificar InstallLocation, Inno App Path e DisplayIcon.
        var absentDirectories = 0;
        foreach (var dirRaw in new[] { Text(values, "InstallLocation"), Text(values, "Inno Setup: App Path") })
        {
            if (string.IsNullOrWhiteSpace(dirRaw)) continue;
            if (!ResiduePathRules.TryNormalize(dirRaw, out var dir) ||
                InstallerMetadataEnricher.IsSharedBootstrapperCache(dir))
                return false;
            if (!ConfirmDirectoryAbsentOrEmpty(dir)) return false;
            absentDirectories++;
        }

        var absentIcons = 0;
        if (Text(values, "DisplayIcon") is { Length: > 0 and <= 4096 } iconRaw &&
            RegisteredProgramIcon.TryParse(iconRaw, out var iconPath, out _) &&
            ResiduePathRules.TryNormalize(iconPath, out var normalizedIcon) &&
            !ResiduePathRules.IsSameOrUnder(normalizedIcon, rules.WindowsDirectory))
        {
            if (!ConfirmFileAbsent(normalizedIcon)) return false;
            absentIcons++;
        }

        foreach (var parent in uninstallerParents.Distinct(Paths))
        {
            if (!ConfirmDirectoryAbsentOrEmpty(parent)) return false;
            absentDirectories++;
        }

        // Exigir evidência independente além da própria chave ARP.
        var hasSnapshotAbsence = HasConfirmedSnapshotAbsence(target);
        var sufficientIndependentProof =
            (absentUninstallers > 0 && (absentDirectories > 0 || absentIcons > 0 || hasSnapshotAbsence)) ||
            (absentMsiProof && (absentDirectories > 0 || absentIcons > 0 || absentUninstallers > 0 || hasSnapshotAbsence));
        if (!sufficientIndependentProof) return false;

        // Verificar ausência de instalação ativa ou parcial em diretórios padrão do produto.
        if (HasLiveProductInstallationInStandardRoots(trimmedProduct, Text(values, "Publisher")))
            return false;

        // Verificar referências ativas independentes (serviços, tarefas, startup, App Paths com arquivo vivo, processos).
        if (runningImages.Count > 0) return false;
        foreach (var finding in otherFindings)
        {
            if (finding.Source is RegistryInvestigationSource.Services or RegistryInvestigationSource.Tasks)
            {
                if (finding.ServiceState is Functional.ServiceRunState.Running or Functional.ServiceRunState.Pending ||
                    finding.DeviceAssociation ||
                    finding.ReferencePath is { } srvPath && !ConfirmFileAbsent(srvPath))
                    return false;
            }
            if (finding.Source is RegistryInvestigationSource.AppPaths or RegistryInvestigationSource.Startup &&
                finding.ReferencePath is { } refPath && !ConfirmFileAbsent(refPath))
                return false;
        }

        return true;
    }

    private bool HasConfirmedSnapshotAbsence(PostUninstallTarget target)
    {
        if (target.IdentitySnapshot is not { } snapshot) return false;
        var verified = 0;
        foreach (var obs in snapshot.Observations)
        {
            if (obs.Kind is ResidueIdentityKind.Executable or ResidueIdentityKind.Installer)
            {
                if (!ConfirmFileAbsent(obs.Location)) return false;
                verified++;
            }
            else if (obs.Kind == ResidueIdentityKind.Directory &&
                     obs.Source is ResidueIdentitySource.InstallLocation or ResidueIdentitySource.WindowsInstaller)
            {
                if (!ConfirmDirectoryAbsentOrEmpty(obs.Location)) return false;
                verified++;
            }
        }
        return verified > 0;
    }

    private bool HasLiveProductInstallationInStandardRoots(string product, string? publisher)
    {
        if (string.IsNullOrWhiteSpace(product) || product.Length < 3) return false;
        var localPrograms = ResiduePathRules.TryNormalize(rules.AppDataLocal, out var local)
            ? Path.Combine(local, "Programs") : string.Empty;
        var roots = new[] { rules.ProgramFiles, rules.ProgramFilesX86, localPrograms, rules.AppDataLocal };
        foreach (var root in roots)
        {
            if (!ResiduePathRules.TryNormalize(root, out var normalizedRoot)) continue;
            var candidates = new List<string> { Path.Combine(normalizedRoot, product) };
            if (!string.IsNullOrWhiteSpace(publisher) && !Paths.Equals(publisher.Trim(), product))
                candidates.Add(Path.Combine(normalizedRoot, publisher.Trim(), product));
            foreach (var dir in candidates)
            {
                if (!Directory.Exists(dir)) continue;
                try
                {
                    if (Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly).Any())
                        return true;
                    foreach (var appDir in InstallerMetadataEnricher.EnumerateSquirrelAppDirectories(dir))
                        if (Directory.EnumerateFiles(appDir, "*.exe", SearchOption.TopDirectoryOnly).Any())
                            return true;
                }
                catch (Exception ex) when (StartupErrors.Expected(ex) || ex is System.Security.SecurityException)
                {
                    return true; // Falha ao inspecionar -> fail-closed (preserva).
                }
            }
        }
        return false;
    }

    private bool ConfirmFileAbsent(string path)
    {
        if (!ResiduePathRules.TryNormalize(path, out var normalized)) return false;
        if (!_isVolumeAvailable(normalized)) return false;
        try
        {
            _ = File.GetAttributes(normalized);
            return false; // Existe (arquivo, pasta ou reparse point).
        }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is System.Security.SecurityException)
        {
            return false;
        }
    }

    private bool ConfirmDirectoryAbsentOrEmpty(string path)
    {
        if (!ResiduePathRules.TryNormalize(path, out var normalized)) return false;
        if (!_isVolumeAvailable(normalized)) return false;
        try
        {
            var attrs = File.GetAttributes(normalized);
            if ((attrs & FileAttributes.ReparsePoint) != 0 || !attrs.HasFlag(FileAttributes.Directory))
                return false;
            return !Directory.EnumerateFileSystemEntries(normalized).Any();
        }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is System.Security.SecurityException)
        {
            return false;
        }
    }

    private static bool IsFixedNtfsVolumeReady(string path)
    {
        try
        {
            if (Path.GetPathRoot(path) is not { Length: 3 } root) return false;
            var drive = new DriveInfo(root);
            return drive.IsReady && drive.DriveType == DriveType.Fixed &&
                ResidueRecoveryIntegrity.Supports(path);
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is System.Security.SecurityException)
        {
            return false;
        }
    }

    private static bool TryExtractConcreteLocalExe(string command, out string exePath)
    {
        exePath = string.Empty;
        if (command.Length > 4096 || !UninstallCommandSplitter.TrySeparate(command, out var split))
            return false;
        var fileName = Path.GetFileName(split.FileName);
        if (IndirectUninstallers.Contains(fileName) ||
            IndirectUninstallers.Contains(Path.GetFileNameWithoutExtension(fileName)))
            return false;
        if (!ResiduePathRules.TryNormalize(split.FileName, out var normalized) ||
            !Paths.Equals(Path.GetExtension(normalized), ".exe"))
            return false;
        exePath = normalized;
        return true;
    }

    private static bool IsMsiCommand(string command) =>
        UninstallCommandSplitter.TrySeparate(command, out var split) &&
        Paths.Equals(Path.GetFileNameWithoutExtension(split.FileName), "msiexec");

    private static Guid ResolveMsiCode(string leafName, bool msiFlag, string uninstall, string quiet, string modify, Guid known)
    {
        if (msiFlag && Guid.TryParseExact(leafName, "B", out var leafGuid)) return leafGuid;
        foreach (var cmd in new[] { uninstall, quiet, modify })
        {
            if (!IsMsiCommand(cmd)) continue;
            var brace = cmd.IndexOf('{');
            if (brace >= 0 && brace + 38 <= cmd.Length && Guid.TryParseExact(cmd.AsSpan(brace, 38), "B", out var parsed))
                return parsed;
        }
        return known;
    }

    private static bool IsSameArpEntry(RegistryInvestigationScope scope, string fullLogical, InstalledProgram other)
    {
        if (string.IsNullOrWhiteSpace(other.RegistryPath)) return false;
        var normalizedOther = ResidueRegistryIdentity.RegistryPath(other.RegistryPath);
        if (normalizedOther is null) return false;
        var otherLogical = normalizedOther.Replace(@"\SOFTWARE\Wow6432Node\", @"\SOFTWARE\", StringComparison.OrdinalIgnoreCase);
        if (!Paths.Equals(otherLogical, fullLogical)) return false;
        if (!scope.Machine) return true;
        var other64 = other.Is64Bit && !normalizedOther.Contains(@"\Wow6432Node\", StringComparison.OrdinalIgnoreCase);
        return scope.View == (other64 ? RegistryInvestigationView.Registry64 : RegistryInvestigationView.Registry32);
    }

    private static string? Text(IReadOnlyList<RegistryInvestigationValue> values, string name) =>
        values.FirstOrDefault(v => Paths.Equals(v.Name, name))?.Text is [var text] ? text : null;

    private static int? Dword(IReadOnlyList<RegistryInvestigationValue> values, string name) =>
        values.FirstOrDefault(v => Paths.Equals(v.Name, name))?.Number;
}
