/*
 * Adaptado de Bulk Crap Uninstaller (source/UninstallTools/Factory/RegistryFactory.cs)
 * Copyright (c) 2017 Marcin Szeniak (https://github.com/Klocman/) — Apache License Version 2.0
 * http://www.apache.org/licenses/LICENSE-2.0
 * Alterações: abstração de Registro para testes (IUninstallRegistryView), leitura por
 * RegistryView (64/32) em vez de chaves Wow6432Node, nomes e mensagens em pt-BR,
 * deduplicação de entradas repetidas entre visões.
 */

using WinCoreManager.Localization;

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security;
using Microsoft.Win32;
using WinCoreManager.Models;

namespace WinCoreManager.Services.Uninstaller;

/// <summary>Leitura somente leitura de uma chave de desinstalação (nunca permite escrita).</summary>
public interface IUninstallRegistryKey : IDisposable
{
    /// <summary>Nome da subchave (último segmento do caminho).</summary>
    string KeyName { get; }

    /// <summary>Caminho completo da chave (ex.: HKEY_LOCAL_MACHINE\SOFTWARE\...).</summary>
    string FullName { get; }

    /// <summary>True quando a chave veio da visão de 64 bits do Registro.</summary>
    bool Is64BitView { get; }

    /// <summary>Descrição da origem para exibição (ex.: "Registro (64 bits)").</summary>
    string Origin { get; }

    string? GetString(string valueName);

    int GetInt(string valueName, int fallback = 0);

    IReadOnlyList<string> GetValueNames();
}

/// <summary>Fonte das chaves de desinstalação. Abstrai o Registro para permitir fakes em teste.</summary>
public interface IUninstallRegistryView : IDisposable
{
    IReadOnlyList<IUninstallRegistryKey> GetUninstallKeys();

    /// <summary>Verificação somente leitura da existência de uma chave de desinstalação.</summary>
    bool KeyExists(string hiveName, string subKeyPath, bool is64BitView);
}

/// <summary>Visualização real do Registro: HKLM e HKCU nas visões 64 e 32 bits. Sem estado entre chamadas.</summary>
public sealed class WindowsUninstallRegistryView : IUninstallRegistryView
{
    internal const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public IReadOnlyList<IUninstallRegistryKey> GetUninstallKeys() => GetUninstallKeys(strict: false, default);

    internal IReadOnlyList<IUninstallRegistryKey> GetUninstallKeys(bool strict, CancellationToken token)
    {
        var keys = new List<IUninstallRegistryKey>();
        try
        {
            Collect(keys, RegistryHive.LocalMachine, RegistryView.Registry64, true, strict, token);
            Collect(keys, RegistryHive.CurrentUser, RegistryView.Registry64, true, strict, token);
            Collect(keys, RegistryHive.LocalMachine, RegistryView.Registry32, false, strict, token);
            Collect(keys, RegistryHive.CurrentUser, RegistryView.Registry32, false, strict, token);
            return keys;
        }
        catch
        {
            foreach (var key in keys) key.Dispose();
            throw;
        }
    }

    private static void Collect(List<IUninstallRegistryKey> keys, RegistryHive hive, RegistryView view, bool is64Bit,
        bool strict, CancellationToken token)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var uninstallKey = baseKey.OpenSubKey(UninstallPath);
            if (uninstallKey is null)
            {
                return;
            }

            const int MaxResidueInventoryEntries = 8192;
            if (strict && uninstallKey.SubKeyCount > MaxResidueInventoryEntries - keys.Count)
                throw new InvalidOperationException(LocalizationService.Source("Uninstaller.Residue.Limit"));
            foreach (var subKeyName in uninstallKey.GetSubKeyNames())
            {
                token.ThrowIfCancellationRequested();
                if (strict && keys.Count >= MaxResidueInventoryEntries)
                    throw new InvalidOperationException(LocalizationService.Source("Uninstaller.Residue.Limit"));
                var subKey = strict ? uninstallKey.OpenSubKey(subKeyName) : OpenSubKeySafe(uninstallKey, subKeyName);
                if (subKey is not null)
                {
                    keys.Add(new RegistryUninstallKey(subKey, subKeyName, is64Bit, strict));
                }
            }
        }
        catch (Exception ex) when (!strict && ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            Trace.WriteLine(LocalizationService.Source("Message.CouldNotEnumerateUninstallKeys012", hive, view, ex.Message));
        }
    }

    private static RegistryKey? OpenSubKeySafe(RegistryKey baseKey, string name)
    {
        try
        {
            return baseKey.OpenSubKey(name);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            Trace.WriteLine(LocalizationService.Source("Message.CouldNotOpenKey01", name, ex.Message));
            return null;
        }
    }

    public bool KeyExists(string hiveName, string subKeyPath, bool is64BitView)
    {
        RegistryHive hive;
        if (hiveName.Equals("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase))
        {
            hive = RegistryHive.LocalMachine;
        }
        else if (hiveName.Equals("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase))
        {
            hive = RegistryHive.CurrentUser;
        }
        else
        {
            return false;
        }

        try
        {
            var view = is64BitView ? RegistryView.Registry64 : RegistryView.Registry32;
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(subKeyPath);
            return key is not null;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            // Sem acesso de leitura: não afirma presença nem ausência.
            return false;
        }
    }

    public void Dispose()
    {
    }

    internal sealed class RegistryUninstallKey : IUninstallRegistryKey
    {
        private readonly RegistryKey _key;
        private readonly bool _strict;

        public RegistryUninstallKey(RegistryKey key, string keyName, bool is64Bit, bool strict = false)
        {
            _key = key;
            KeyName = keyName;
            Is64BitView = is64Bit;
            _strict = strict;
        }

        public string KeyName { get; }

        public string FullName => _key.Name;

        public bool Is64BitView { get; }

        public string Origin => Is64BitView ? LocalizationService.Source("Message.Registry64Bit") : LocalizationService.Source("Message.Registry32Bit");

        public string? GetString(string valueName)
        {
            try
            {
                return _key.GetValue(valueName) is string value ? value : null;
            }
            catch (Exception ex) when (!_strict && ex is IOException or SecurityException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        public int GetInt(string valueName, int fallback = 0)
        {
            try
            {
                return Convert.ToInt32(_key.GetValue(valueName, fallback));
            }
            catch (Exception ex) when (ex is FormatException or InvalidCastException || !_strict && ex is IOException or SecurityException)
            {
                return fallback;
            }
        }

        public IReadOnlyList<string> GetValueNames()
        {
            try
            {
                return _key.GetValueNames();
            }
            catch (Exception ex) when (!_strict && ex is IOException or SecurityException or UnauthorizedAccessException)
            {
                return Array.Empty<string>();
            }
        }

        public void Dispose() => _key.Dispose();
    }
}

/// <summary>Descobre programas instalados lendo as chaves de desinstalação (port de RegistryFactory).</summary>
public sealed class RegistryProgramScanner(IUninstallRegistryView registryView) : IProgramInventoryService
{
    private readonly bool _includeWindowsInstaller;

    internal RegistryProgramScanner(IUninstallRegistryView registryView, bool includeWindowsInstaller) : this(registryView)
        => _includeWindowsInstaller = includeWindowsInstaller;
    private const string RegistryNameDisplayName = "DisplayName";
    private const string RegistryNameDisplayVersion = "DisplayVersion";
    private const string RegistryNamePublisher = "Publisher";
    private const string RegistryNameUninstallString = "UninstallString";
    private const string RegistryNameQuietUninstallString = "QuietUninstallString";
    private const string RegistryNameInstallLocation = "InstallLocation";
    private const string RegistryNameInstallSource = "InstallSource";
    private const string RegistryNameInstallDate = "InstallDate";
    private const string RegistryNameEstimatedSize = "EstimatedSize";
    private const string RegistryNameSystemComponent = "SystemComponent";
    private const string RegistryNameWindowsInstaller = "WindowsInstaller";
    private const string RegistryNameBundleProviderKey = "BundleProviderKey";
    private const string RegistryNameBundleCachePath = "BundleCachePath";
    private const string RegistryNameModifyPath = "ModifyPath";
    private const string RegistryNameInnoAppPath = "Inno Setup: App Path";
    private const string RegistryNameInnoIconGroup = "Inno Setup: Icon Group";
    private const string RegistryNameParentKeyName = "ParentKeyName";

    public Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default) =>
        ReadProgramsAsync(strict: false, cancellationToken);

    internal Task<IReadOnlyList<InstalledProgram>> ReadForResidueVerificationAsync(CancellationToken cancellationToken) =>
        ReadProgramsAsync(strict: true, cancellationToken);

    private Task<IReadOnlyList<InstalledProgram>> ReadProgramsAsync(bool strict, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run<IReadOnlyList<InstalledProgram>>(() =>
        {
            var keys = registryView is WindowsUninstallRegistryView windows
                ? windows.GetUninstallKeys(strict, cancellationToken) : registryView.GetUninstallKeys();
            try
            {
                var programs = new List<InstalledProgram>();
                foreach (var key in keys)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var program = TryCreateFromRegistry(key);
                        if (program is not null)
                        {
                            programs.Add(program);
                        }
                    }
                    catch (Exception ex) when (!strict)
                    {
                        // Entrada inválida ou corrompida: ignora para não interromper a varredura.
                        DiagnosticTrace.Operation("uninstall.inventory.registry-entry", ex, "entry skipped");
                    }
                }

                var unique = Deduplicate(programs);
                return _includeWindowsInstaller ? WindowsMsiInventory.IncludeMissing(unique, cancellationToken, strict) : unique;
            }
            finally
            {
                foreach (var key in keys)
                {
                    key.Dispose();
                }
            }
        }, cancellationToken);
    }

    private static IReadOnlyList<InstalledProgram> Deduplicate(List<InstalledProgram> programs)
    {
        return programs.GroupBy(program => (
            Hive: program.RegistryPath.Split('\\', 2)[0].ToUpperInvariant(),
            Key: program.RegistryKeyName.ToUpperInvariant(),
            program.Name, program.DisplayVersion, program.Publisher, program.InstallLocation,
            program.UninstallString, program.QuietUninstallString, program.Kind, program.MsiProductCode,
            program.BundleProviderKey, program.IsProtected, program.IsSystemComponent, program.IsUpdate))
            .Select(group =>
            {
                var first = group.First();
                var dates = group.Where(item => item.InstallDate.HasValue).Select(item => item.InstallDate!.Value).Distinct().Take(2).ToArray();
                if (dates.Length == 1) first.SupplementInstallDate(dates[0]);
                return first;
            }).ToArray();
    }

    internal static InstalledProgram? TryCreateFromRegistry(IUninstallRegistryKey key)
    {
        var displayName = key.GetString(RegistryNameDisplayName);
        var publisher = key.GetString(RegistryNamePublisher) ?? string.Empty;
        var uninstallString = GetKeyFuzzy(key, RegistryNameUninstallString) ?? string.Empty;
        var quietUninstallString = GetKeyFuzzy(key, RegistryNameQuietUninstallString) ?? string.Empty;
        var modifyPath = GetKeyFuzzy(key, RegistryNameModifyPath) ?? string.Empty;
        var bundleCachePath = key.GetString(RegistryNameBundleCachePath) ?? string.Empty;
        var innoAppPath = key.GetString(RegistryNameInnoAppPath) ?? string.Empty;
        var innoIconGroup = key.GetString(RegistryNameInnoIconGroup) ?? string.Empty;

        // Chave sem nenhuma informação útil (ex.: chave órfã sem nome e sem desinstalador).
        if (displayName is null && publisher.Length == 0 && uninstallString.Length == 0 && quietUninstallString.Length == 0)
        {
            return null;
        }

        var kind = GetUninstallerKind(key, displayName ?? string.Empty, uninstallString, quietUninstallString);
        var program = new InstalledProgram
        {
            Name = displayName ?? string.Empty,
            DisplayVersion = CleanupDisplayVersion(key.GetString(RegistryNameDisplayVersion)),
            WinGetPackageIdentifier = key.GetString("WinGetPackageIdentifier"),
            DisplayIconRegistration = key.GetString("DisplayIcon") ?? string.Empty,
            Publisher = publisher,
            Origin = key.Origin,
            InstallDate = GetInstallDate(key),
            EstimatedSizeKb = GetEstimatedSize(key),
            InstallLocation = key.GetString(RegistryNameInstallLocation) ?? string.Empty,
            InstallSource = key.GetString(RegistryNameInstallSource) ?? string.Empty,
            Is64Bit = key.Is64BitView,
            IsSystemComponent = key.GetInt(RegistryNameSystemComponent) != 0,
            IsProtected = key.GetInt("NoRemove") != 0,
            IsUpdate = GetIsUpdate(key),
            RegistryPath = key.FullName,
            RegistryKeyName = key.KeyName,
            UninstallString = uninstallString,
            QuietUninstallString = quietUninstallString,
            ModifyPath = modifyPath,
            BundleCachePath = bundleCachePath,
            InnoAppPath = innoAppPath,
            InnoIconGroup = innoIconGroup,
            HasNoRepair = key.GetInt("NoRepair") != 0,
            HasNoModify = key.GetInt("NoModify") != 0,
            BundleProviderKey = Guid.TryParse(key.GetString(RegistryNameBundleProviderKey), out var bundleKey) ? bundleKey : Guid.Empty,
            MsiProductCode = kind == ProgramKind.Msi ? GetMsiProductCode(key, uninstallString, quietUninstallString, modifyPath) : Guid.Empty,
            Kind = kind,
        };
        return new InstalledProgram
        {
            Name = program.Name,
            DisplayVersion = program.DisplayVersion,
            WinGetPackageIdentifier = program.WinGetPackageIdentifier,
            DisplayIconRegistration = program.DisplayIconRegistration,
            Publisher = program.Publisher,
            Origin = program.Origin,
            InstallDate = program.InstallDate,
            EstimatedSizeKb = program.EstimatedSizeKb,
            InstallLocation = program.InstallLocation,
            InstallSource = program.InstallSource,
            Is64Bit = program.Is64Bit,
            IsSystemComponent = program.IsSystemComponent,
            IsProtected = program.IsProtected,
            IsUpdate = program.IsUpdate,
            RegistryPath = program.RegistryPath,
            RegistryKeyName = program.RegistryKeyName,
            UninstallString = program.UninstallString,
            QuietUninstallString = program.QuietUninstallString,
            ModifyPath = program.ModifyPath,
            BundleCachePath = program.BundleCachePath,
            InnoAppPath = program.InnoAppPath,
            InnoIconGroup = program.InnoIconGroup,
            HasNoRepair = program.HasNoRepair,
            HasNoModify = program.HasNoModify,
            BundleProviderKey = program.BundleProviderKey,
            MsiProductCode = program.MsiProductCode,
            Kind = program.Kind,
            Technologies = InstallerMetadataEnricher.DetectTechnologies(program, key),
        };
    }

    private static string CleanupDisplayVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return string.Empty;
        }

        var trimmed = version.Trim().TrimStart(',');
        return trimmed.Length == 0 ? string.Empty : trimmed;
    }

    private static string? GetKeyFuzzy(IUninstallRegistryKey key, string valueName)
    {
        var value = key.GetString(valueName);
        if (value is not null)
        {
            return value;
        }

        // Alguns instaladores ocultam valores com sufixo, ex.: "UninstallString_hidden".
        return key.GetValueNames()
            .Where(name => name.StartsWith(valueName, StringComparison.OrdinalIgnoreCase))
            .Select(key.GetString)
            .FirstOrDefault(candidate => !string.IsNullOrEmpty(candidate));
    }

    private static DateTime? GetInstallDate(IUninstallRegistryKey key)
    {
        // O MSI pode registrar aqui a última manutenção do produto.
        return DateTime.TryParseExact(key.GetString(RegistryNameInstallDate), "yyyyMMdd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }

    private static long? GetEstimatedSize(IUninstallRegistryKey key)
    {
        try
        {
            // EstimatedSize é gravado em KB (REG_DWORD na maioria das entradas).
            var size = Convert.ToInt64(key.GetInt(RegistryNameEstimatedSize));
            return size > 0 ? size : null;
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return null;
        }
    }

    private static bool GetIsUpdate(IUninstallRegistryKey key)
    {
        var parentKeyName = key.GetString(RegistryNameParentKeyName);
        if (!string.IsNullOrEmpty(parentKeyName))
        {
            return true;
        }

        var releaseType = key.GetString("ReleaseType");
        if (!string.IsNullOrEmpty(releaseType) &&
            (releaseType.Contains("Update", StringComparison.OrdinalIgnoreCase) ||
             releaseType.Contains("Hotfix", StringComparison.OrdinalIgnoreCase) ||
             releaseType.Contains("ServicePack", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var defaultValue = key.GetString(string.Empty);
        if (string.IsNullOrEmpty(defaultValue))
        {
            return false;
        }

        return defaultValue.Length > 6 && defaultValue.StartsWith("KB", StringComparison.Ordinal)
            && char.IsNumber(defaultValue[2]) && char.IsNumber(defaultValue[^1]);
    }

    private static ProgramKind GetUninstallerKind(IUninstallRegistryKey key, string displayName, string uninstallString, string quietUninstallString)
    {
        // MSI pela flag oficial do Registro ("the proper way", como no BCU).
        if (key.GetInt(RegistryNameWindowsInstaller) != 0)
        {
            return ProgramKind.Msi;
        }

        if (key.KeyName.StartsWith("Steam App ", StringComparison.Ordinal))
        {
            return ProgramKind.Steam;
        }

        var valueNames = key.GetValueNames();
        if (valueNames.Any(name => name.Contains("Inno Setup:", StringComparison.OrdinalIgnoreCase)) ||
            key.KeyName.EndsWith("_is1", StringComparison.OrdinalIgnoreCase) &&
            (InstallerMetadataEnricher.IsInnoCommand(uninstallString) || InstallerMetadataEnricher.IsInnoCommand(quietUninstallString)))
        {
            return ProgramKind.InnoSetup;
        }

        if (valueNames.Any(name => name.StartsWith("NSIS:", StringComparison.OrdinalIgnoreCase)))
        {
            return ProgramKind.Nsis;
        }

        if (uninstallString.Length == 0 && quietUninstallString.Length == 0)
        {
            return ProgramKind.Unknown;
        }

        if (TryGetMsiArguments(uninstallString, out _) || TryGetMsiArguments(quietUninstallString, out _))
        {
            return ProgramKind.Msi;
        }

        var primary = uninstallString.Length > 0 ? uninstallString : quietUninstallString;
        if (primary.Contains("sdbinst", StringComparison.OrdinalIgnoreCase)
            && primary.Contains(".sdb", StringComparison.OrdinalIgnoreCase))
        {
            return ProgramKind.SdbInst;
        }

        if (uninstallString.Contains(@"InstallShield Installation Information\{", StringComparison.OrdinalIgnoreCase) ||
            quietUninstallString.Contains(@"InstallShield Installation Information\{", StringComparison.OrdinalIgnoreCase))
        {
            return ProgramKind.InstallShield;
        }

        if (primary.Contains("powershell.exe", StringComparison.OrdinalIgnoreCase)
            || primary.Contains(".ps1", StringComparison.OrdinalIgnoreCase))
        {
            return ProgramKind.PowerShell;
        }

        if (InstallerMetadataEnricher.IsNsisCommand(displayName, uninstallString, quietUninstallString))
        {
            return ProgramKind.Nsis;
        }

        return ProgramKind.Executable;
    }

    private static Guid GetMsiProductCode(IUninstallRegistryKey key, string uninstallString, string quietUninstallString, string modifyPath)
    {
        var declared = key.GetInt(RegistryNameWindowsInstaller) != 0 &&
            Guid.TryParseExact(key.KeyName, "B", out var declaredCode) ? declaredCode : Guid.Empty;
        foreach (var candidate in new[] { uninstallString, quietUninstallString, modifyPath })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            if (!TryGetMsiArguments(candidate, out var arguments))
            {
                if (NamesMsiExecutable(candidate)) return Guid.Empty;
                continue;
            }
            if (TryExtractMsiGuid(arguments, out var productCode))
                return declared == Guid.Empty || declared == productCode ? productCode : Guid.Empty;
        }
        return declared;
    }

    private static bool TryExtractMsiGuid(string arguments, out Guid productCode)
    {
        productCode = Guid.Empty;
        if (arguments.Length < 2 || arguments[0] is not ('/' or '-')) return false;
        var option = arguments.AsSpan(1);
        var optionLength = option.StartsWith("uninstall", StringComparison.OrdinalIgnoreCase)
            && option.Length > 9 && char.IsWhiteSpace(option[9]) ? 9
            : option[0] is 'x' or 'X' or 'i' or 'I' ? 1 : 0;
        if (optionLength == 0) return false;
        var product = option[optionLength..].TrimStart();
        var quoted = !product.IsEmpty && product[0] == '"';
        if (quoted) product = product[1..];
        var end = quoted ? 39 : 38;
        return product.Length >= end && (!quoted || product[38] == '"') &&
            (product.Length == end || char.IsWhiteSpace(product[end])) &&
            Guid.TryParseExact(product[..38], "B", out productCode);
    }

    private static bool TryGetMsiArguments(string command, out string arguments)
    {
        arguments = string.Empty;
        if (!UninstallCommandSplitter.TrySeparate(command, out var split)
            || !Path.GetFileNameWithoutExtension(split.FileName).Equals("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var executable = split.FileName;
        if (!executable.Equals("msiexec", StringComparison.OrdinalIgnoreCase) &&
            !executable.Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase) &&
            !executable.Equals(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), StringComparison.OrdinalIgnoreCase) &&
            !executable.Equals(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86), "msiexec.exe"),
                StringComparison.OrdinalIgnoreCase))
            return false;
        arguments = split.Arguments;
        return true;
    }

    private static bool NamesMsiExecutable(string command) =>
        UninstallCommandSplitter.TrySeparate(command, out var split) &&
        Path.GetFileNameWithoutExtension(split.FileName).Equals("msiexec", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Serviço de inventário de programas instalados.</summary>
public interface IProgramInventoryService
{
    Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default);
}
