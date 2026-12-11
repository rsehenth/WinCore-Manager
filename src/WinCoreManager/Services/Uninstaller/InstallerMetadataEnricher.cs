/*
 * Conceitos de enriquecimento progressivo adaptados de Bulk Crap Uninstaller
 * (source/UninstallTools/Factory/InfoAdders/InstallLocationGenerator.cs e AppExecutablesSearcher.cs)
 * Copyright (c) 2017 Marcin Szeniak (https://github.com/Klocman/) — Apache License Version 2.0
 * http://www.apache.org/licenses/LICENSE-2.0
 * Alterações: detecção multi-sinal de tecnologias de instalação (MSI, NSIS, Inno Setup, Squirrel,
 * Electron, InstallShield, WiX, MSIX), isolamento de caches compartilhados de bootstrappers,
 * leitura somente leitura e limitada de package.json em arquivos ASAR e enumeração segura de app-<versão>.
 */

using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

[Flags]
internal enum InstallerTechnology
{
    None = 0,
    Msi = 1 << 0,
    Nsis = 1 << 1,
    InnoSetup = 1 << 2,
    Squirrel = 1 << 3,
    Electron = 1 << 4,
    InstallShield = 1 << 5,
    Wix = 1 << 6,
    Msix = 1 << 7,
    PerUser = 1 << 8,
    PerMachine = 1 << 9,
}

internal static class InstallerMetadataEnricher
{
    private const int MaxAsarHeaderBytes = 65536;
    private const int MaxManifestBytes = 65536;
    private const int MaxSquirrelAppDirectories = 8;
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    internal static InstallerTechnology DetectTechnologies(InstalledProgram program, IUninstallRegistryKey? key = null)
    {
        var tech = InstallerTechnology.None;
        tech |= MachineUninstallPolicy.IsMachine(program) ? InstallerTechnology.PerMachine : InstallerTechnology.PerUser;

        if (program.Kind == ProgramKind.Msi || program.MsiProductCode != Guid.Empty)
            tech |= InstallerTechnology.Msi;
        if (program.Kind == ProgramKind.StoreApp || !string.IsNullOrWhiteSpace(program.OptionalPackageFamily) ||
            !string.IsNullOrWhiteSpace(program.OptionalPackageFullName))
            tech |= InstallerTechnology.Msix;

        var valueNames = key?.GetValueNames() ?? [];
        var uninstall = program.UninstallString;
        var quiet = program.QuietUninstallString;
        var keyName = program.RegistryKeyName;

        if (program.Kind == ProgramKind.InnoSetup ||
            !string.IsNullOrWhiteSpace(program.InnoAppPath) ||
            valueNames.Any(name => name.Contains("Inno Setup:", StringComparison.OrdinalIgnoreCase)) ||
            keyName.EndsWith("_is1", StringComparison.OrdinalIgnoreCase) &&
            (IsInnoCommand(uninstall) || IsInnoCommand(quiet)))
            tech |= InstallerTechnology.InnoSetup;

        if (program.Kind == ProgramKind.Nsis ||
            valueNames.Any(name => name.StartsWith("NSIS:", StringComparison.OrdinalIgnoreCase)) ||
            IsNsisCommand(program.Name, uninstall, quiet))
            tech |= InstallerTechnology.Nsis;

        if (program.Kind == ProgramKind.InstallShield ||
            uninstall.Contains(@"InstallShield Installation Information\{", StringComparison.OrdinalIgnoreCase) ||
            quiet.Contains(@"InstallShield Installation Information\{", StringComparison.OrdinalIgnoreCase))
            tech |= InstallerTechnology.InstallShield;

        if (program.BundleProviderKey != Guid.Empty ||
            !string.IsNullOrWhiteSpace(program.BundleCachePath) ||
            IsPackageCacheBundle(uninstall) || IsPackageCacheBundle(quiet))
            tech |= InstallerTechnology.Wix;

        if (IsSquirrelCommand(uninstall) || IsSquirrelCommand(quiet))
            tech |= InstallerTechnology.Squirrel;

        return tech;
    }

    internal static bool IsInnoUninstallerFileName(string? fileNameWithoutExtension) =>
        fileNameWithoutExtension is { Length: >= 8 } leaf &&
        leaf.StartsWith("unins", StringComparison.OrdinalIgnoreCase) &&
        leaf[5..].All(char.IsAsciiDigit);

    internal static bool IsInnoCommand(string? command) =>
        ExtractCommandExecutable(command) is { } path &&
        IsInnoUninstallerFileName(Path.GetFileNameWithoutExtension(path));

    internal static bool IsNsisCommand(string productName, string? uninstallString, string? quietUninstallString)
    {
        foreach (var command in new[] { uninstallString, quietUninstallString })
        {
            if (ExtractCommandExecutable(command) is not { } path) continue;
            var leaf = Path.GetFileNameWithoutExtension(path);
            if (leaf.StartsWith("Uninstall ", StringComparison.OrdinalIgnoreCase) &&
                ResidueNameMatcher.IsExactProductName(productName, leaf[10..]))
                return true;
            if ((Paths.Equals(leaf, "uninstall") || Paths.Equals(leaf, "uninst")) &&
                (HasNsisFlags(command) || HasNsisFlags(quietUninstallString)))
                return true;
        }
        return false;
    }

    internal static bool HasNsisFlags(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return false;
        return command.Contains(" /S", StringComparison.Ordinal) ||
            command.EndsWith("/S", StringComparison.Ordinal) ||
            command.Contains(" _?=", StringComparison.OrdinalIgnoreCase) ||
            command.Contains("/currentuser", StringComparison.OrdinalIgnoreCase) ||
            command.Contains("/allusers", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsSquirrelCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command) || ExtractCommandExecutable(command) is not { } path) return false;
        return Paths.Equals(Path.GetFileName(path), "Update.exe") &&
            command.Contains("--uninstall", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsPackageCacheBundle(string? command) =>
        !string.IsNullOrWhiteSpace(command) &&
        command.Contains(@"\Package Cache\{", StringComparison.OrdinalIgnoreCase);

    internal static string? ExtractCommandExecutable(string? command) =>
        command is { Length: > 0 and <= 4096 } &&
        UninstallCommandSplitter.TrySeparate(command, out var split) &&
        ResidueDetectionEngine.NormalizeProgramPath(split.FileName) is { } normalized &&
        Paths.Equals(Path.GetExtension(normalized), ".exe")
            ? normalized : null;

    /// <summary>
    /// Caches de instaladores/bootstrappers compartilhados nunca representam a pasta de instalação do produto.
    /// </summary>
    internal static bool IsSharedBootstrapperCache(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var segments = trimmed.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (var segment in segments)
        {
            if (segment.Equals("Package Cache", StringComparison.OrdinalIgnoreCase) ||
                segment.Equals("InstallShield Installation Information", StringComparison.OrdinalIgnoreCase) ||
                segment.Equals("SquirrelTemp", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        // Apenas pasta imediata Temp (ex.: ...\Temp ou ...\Temp\setup.exe), sem bloquear sandboxes sob TEMP.
        var leaf = segments.Length > 0 ? segments[^1] : string.Empty;
        var parentLeaf = segments.Length > 1 ? segments[^2] : string.Empty;
        if (leaf.Equals("Temp", StringComparison.OrdinalIgnoreCase) ||
            (Path.HasExtension(leaf) && parentLeaf.Equals("Temp", StringComparison.OrdinalIgnoreCase)))
            return true;
        return trimmed.Contains(@"\Windows\Installer", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsRecognizedProductUninstaller(InstalledProgram program, string installerPath, string? rootPath)
    {
        if (string.IsNullOrWhiteSpace(installerPath) || IsSharedBootstrapperCache(installerPath)) return false;
        var leaf = Path.GetFileNameWithoutExtension(installerPath);
        const string prefix = "Uninstall ";
        if (leaf.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            ResidueNameMatcher.IsExactProductName(program.Name, leaf[prefix.Length..]))
            return true;

        var tech = program.Technologies != InstallerTechnology.None ? program.Technologies : DetectTechnologies(program);
        var dedicatedParent = rootPath is not null &&
            Paths.Equals(Path.GetDirectoryName(installerPath), rootPath);
        if (!dedicatedParent) return false;

        var rootName = Path.GetFileName(rootPath);
        if (IsInnoUninstallerFileName(leaf) &&
            (tech.HasFlag(InstallerTechnology.InnoSetup) || program.Kind == ProgramKind.InnoSetup ||
             rootName is { Length: > 0 } && ResidueNameMatcher.IsExactProductName(program.Name, rootName)))
            return true;

        if ((Paths.Equals(leaf, "uninstall") || Paths.Equals(leaf, "uninst")) &&
            (tech.HasFlag(InstallerTechnology.Nsis) || program.Kind == ProgramKind.Nsis) &&
            rootName is { Length: > 0 } && ResidueNameMatcher.IsExactProductName(program.Name, rootName))
            return true;

        if (Paths.Equals(leaf, "Update") && tech.HasFlag(InstallerTechnology.Squirrel))
            return true;

        return false;
    }

    internal static IReadOnlyList<string> EnumerateSquirrelAppDirectories(string root)
    {
        var results = new List<string>();
        try
        {
            foreach (var entry in Directory.EnumerateDirectories(root, "app-*", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileName(entry);
                if (name.Length < 5 || !char.IsAsciiDigit(name[4])) continue;
                var attrs = File.GetAttributes(entry);
                if ((attrs & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0) continue;
                results.Add(entry);
                if (results.Count >= MaxSquirrelAppDirectories) break;
            }
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is System.Security.SecurityException) { }
        return results;
    }

    /// <summary>
    /// Lê somente o arquivo package.json embutido no cabeçalho de um arquivo Electron app.asar,
    /// sob limites estritos de tamanho, sem extração para disco e com a identidade do arquivo já fixada.
    /// </summary>
    internal static bool TryReadElectronAsarManifest(FileStream stream, out string? productName, out string? packageName, out bool limited)
    {
        productName = null;
        packageName = null;
        limited = false;

        if (stream.Length < 20) return false;
        Span<byte> prelude = stackalloc byte[16];
        stream.Position = 0;
        if (stream.Read(prelude) != 16) return false;

        var sizeField = BinaryPrimitives.ReadUInt32LittleEndian(prelude[0..4]);
        var headerPickleSize = BinaryPrimitives.ReadUInt32LittleEndian(prelude[4..8]);
        var headerPayloadSize = BinaryPrimitives.ReadUInt32LittleEndian(prelude[8..12]);
        var headerStringLength = BinaryPrimitives.ReadUInt32LittleEndian(prelude[12..16]);

        if (sizeField != 4 || headerPickleSize < 8 || headerStringLength < 2 ||
            headerPayloadSize < headerStringLength || headerPickleSize < headerPayloadSize)
            return false;
        if (headerPickleSize > MaxAsarHeaderBytes || headerStringLength > MaxAsarHeaderBytes)
        {
            limited = true;
            return false;
        }
        var dataStart = 8L + headerPickleSize;
        if (16L + headerStringLength > dataStart || dataStart > stream.Length) return false;

        var headerBytes = new byte[headerStringLength];
        stream.ReadExactly(headerBytes);
        using var headerDoc = JsonDocument.Parse(headerBytes, new JsonDocumentOptions { MaxDepth = 16 });
        if (headerDoc.RootElement.ValueKind != JsonValueKind.Object ||
            !headerDoc.RootElement.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Object ||
            !files.TryGetProperty("package.json", out var entry) || entry.ValueKind != JsonValueKind.Object)
            return false;
        if (entry.TryGetProperty("unpacked", out var unpacked) && unpacked.ValueKind == JsonValueKind.True)
            return false;
        if (!entry.TryGetProperty("size", out var sizeProp) || sizeProp.ValueKind != JsonValueKind.Number ||
            !sizeProp.TryGetInt64(out var size) || size < 2)
            return false;
        if (size > MaxManifestBytes)
        {
            limited = true;
            return false;
        }
        if (!entry.TryGetProperty("offset", out var offsetProp) || offsetProp.ValueKind != JsonValueKind.String ||
            !long.TryParse(offsetProp.GetString(), out var relativeOffset) || relativeOffset < 0)
            return false;
        if (dataStart + relativeOffset > stream.Length - size) return false;

        stream.Position = dataStart + relativeOffset;
        var manifestBytes = new byte[size];
        stream.ReadExactly(manifestBytes);
        using var manifestDoc = JsonDocument.Parse(manifestBytes, new JsonDocumentOptions { MaxDepth = 16 });
        if (manifestDoc.RootElement.ValueKind != JsonValueKind.Object) return false;
        if (manifestDoc.RootElement.TryGetProperty("productName", out var productProp) && productProp.ValueKind == JsonValueKind.String)
            productName = productProp.GetString();
        if (manifestDoc.RootElement.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
            packageName = nameProp.GetString();
        return productName is { Length: > 0 } && packageName is { Length: > 0 };
    }
}
