using System.Globalization;
using System.IO;
using System.Text;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Services;

internal static class WinGetFailureDiagnostics
{
    private const int ShellExecuteFailed = unchecked((int)0x8A150006);
    private const int MaximumLogBytes = 2 * 1024 * 1024;
    private const string ProductMessage = "Product: DeckCraft -- This app is already installed for everyone.";
    private const string ProductCode = "Property(S): ProductCode = {033807C7-AC25-4481-AAA0-FF64F4E0AA22}";
    private static readonly string[] LogPrefixes =
        ["Installer log is available at: ", "O registro do instalador está disponível em: ",
            "El registro del instalador está disponible en: "];

    internal static string? Read(WinGetPackage package, ProcessRunResult run, DateTime startedUtc, string directory)
    {
        if (package is not { Id: "ArtCraft.DeckCraft", Source: "winget", InstalledVersion: "0.18.1", AvailableVersion: "0.19.1" }
            || run.StartFailed || run.Cancelled || run.Interrupted || !run.HasExitCode || run.ExitCode != ShellExecuteFailed)
            return null;

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in run.Output.Concat(run.Errors))
        {
            var line = WinGetDownloadProgress.StripControls(raw).Trim();
            foreach (var prefix in LogPrefixes)
                if (line.StartsWith(prefix, StringComparison.Ordinal))
                    paths.Add(line[prefix.Length..].Trim().Trim('"'));
        }
        if (paths.Count != 1) return null;
        var path = paths.Single();

        try
        {
            if (!StartupPaths.TryLocalPath(path, out var normalized) || normalized != path
                || !string.Equals(Path.GetDirectoryName(path), directory, StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(path).StartsWith("ArtCraft.DeckCraft.0.19.1-", StringComparison.Ordinal)
                || !Path.GetExtension(path).Equals(".log", StringComparison.OrdinalIgnoreCase))
                return null;
            using var pins = new WindowsStartupFileMove.DirectoryPins();
            pins.Pin(directory);
            using var stream = WindowsStartupFileMove.OpenVerifiedFileForRead(path);
            if (!ResidueFileGuard.IsPlainReadFile(stream.SafeFileHandle, path) || stream.Length is <= 0 or > MaximumLogBytes
                || File.GetLastWriteTimeUtc(path) < startedUtc) return null;

            using var reader = new StreamReader(stream);
            var matchedProduct = false;
            var scopeConflict = false;
            var userScope = false;
            var launchConditionsFailed = false;
            var installerFailed = false;
            while (reader.ReadLine() is { } line)
            {
                matchedProduct |= line == ProductCode;
                scopeConflict |= line.StartsWith("MSI (s) (", StringComparison.Ordinal)
                    && line.Contains(ProductMessage, StringComparison.Ordinal);
                userScope |= line == "Property(S): MSIINSTALLPERUSER = 1";
                launchConditionsFailed |= line.StartsWith("Action ended ", StringComparison.Ordinal)
                    && line.EndsWith(": LaunchConditions. Return value 3.", StringComparison.Ordinal);
                installerFailed |= line.StartsWith("MSI (s) (", StringComparison.Ordinal)
                    && (line.EndsWith("Installation success or error status: 1603.", StringComparison.Ordinal)
                        || line.EndsWith("Status de erro ou êxito da instalação: 1603.", StringComparison.Ordinal)
                        || line.EndsWith("Estado del éxito o error de la instalación: 1603.", StringComparison.Ordinal)
                        || line.EndsWith("Estado de éxito o error de la instalación: 1603.", StringComparison.Ordinal));
            }
            return matchedProduct && scopeConflict && userScope && launchConditionsFailed && installerFailed
                ? LocalizationService.Source("Message.DeckCraftScopeConflict") : null;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return null; }
    }

    /// <summary>
    /// Resumo genérico do log do instalador para qualquer falha de atualização: lê o log que o
    /// próprio WinGet aponta ("Installer log is available at: …") e extrai as linhas finais de
    /// erro. A leitura é validada (arquivo simples, tamanho limitado, dentro da pasta de
    /// diagnóstico do WinGet e escrito durante esta tentativa) e nada é executado.
    /// </summary>
    internal static string? ReadInstallerLogSummary(ProcessRunResult run, DateTime startedUtc, string directory)
    {
        if (run.StartFailed || run.Interrupted || !run.HasExitCode || run.ExitCode == 0) return null;
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in run.Output.Concat(run.Errors))
        {
            var line = WinGetDownloadProgress.StripControls(raw).Trim();
            foreach (var prefix in LogPrefixes)
                if (line.StartsWith(prefix, StringComparison.Ordinal))
                    paths.Add(line[prefix.Length..].Trim().Trim('"'));
        }

        foreach (var path in paths)
        {
            var tail = TryReadLogTail(path, directory, startedUtc);
            if (tail is null) continue;
            var excerpt = string.Join(Environment.NewLine, tail
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(line => line[..Math.Min(line.Length, 300)]));
            if (excerpt.Length == 0) continue;
            return $"{LocalizationService.Source("UpdateOperation.InstallerLogExcerpt")}{Environment.NewLine}{excerpt}";
        }
        return null;
    }

    internal static int? InstallerCode(ProcessRunResult run)
    {
        // These WinGet results describe an installer execution failure. Only an explicit
        // installer exit-code line can supply a second code. Never decode it as a WinGet HRESULT.
        if (run.StartFailed || !run.HasExitCode || (uint)run.ExitCode is not (0x8A150006 or 0x8A150049 or 0x8A150115))
            return null;
        string[] prefixes = ["Installer failed with exit code: ", "O instalador falhou com o código de saída: ",
            "El instalador falló con el código de salida: ", "Error del instalador con el código de salida: "];
        int? found = null;
        foreach (var raw in run.Output.Concat(run.Errors))
        {
            var line = WinGetDownloadProgress.StripControls(raw).Trim();
            var prefix = prefixes.FirstOrDefault(value => line.StartsWith(value, StringComparison.Ordinal));
            if (prefix is null) continue;
            var text = line.AsSpan(prefix.Length);
            int code;
            var parsed = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? int.TryParse(text[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code)
                : int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out code);
            if (!parsed || found is { } previous && previous != code) return null;
            found = code;
        }
        return found;
    }

    private static string[]? TryReadLogTail(string path, string directory, DateTime startedUtc)
    {
        try
        {
            const int tailBytes = 64 * 1024;
            if (!StartupPaths.TryLocalPath(path, out var normalized) || normalized != path
                || !string.Equals(Path.GetDirectoryName(path), directory, StringComparison.OrdinalIgnoreCase)
                || !Path.GetExtension(path).Equals(".log", StringComparison.OrdinalIgnoreCase))
                return null;
            using var pins = new WindowsStartupFileMove.DirectoryPins();
            pins.Pin(directory);
            using var stream = WindowsStartupFileMove.OpenVerifiedFileForRead(path);
            if (!ResidueFileGuard.IsPlainReadFile(stream.SafeFileHandle, path) || stream.Length is <= 0 or > MaximumLogBytes
                || File.GetLastWriteTimeUtc(path) < startedUtc) return null;

            stream.Seek(Math.Max(0, stream.Length - tailBytes), SeekOrigin.Begin);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true,
                bufferSize: 4096, leaveOpen: true);
            if (stream.Length > tailBytes) reader.ReadLine(); // descarta a linha parcial do meio
            var lines = new List<string>();
            while (reader.ReadLine() is { } line) lines.Add(line);
            return [.. lines];
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return null; }
    }
}
