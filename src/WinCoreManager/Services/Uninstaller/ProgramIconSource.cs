/*
 * Fonte de ícone a partir da pasta do programa — port de stellarhub/engine/removal/icons.py
 * (_exes_in, GPL-3.0, commit b06b84b5a55f82d1e78fdf18640dd835d957fe30): os executáveis do próprio
 * programa na pasta de instalação (não desinstaladores/atualizadores), do mais provável para o
 * menos provável. Só lê o sistema de arquivos; nunca executa nada.
 */
using System.IO;
using System.Text.RegularExpressions;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal static partial class ProgramIconSource
{
    [GeneratedRegex("^(unins|uninst|setup|update|crash|helper)", RegexOptions.IgnoreCase)]
    internal static partial Regex UninstallerLike();

    internal static string? BestExecutable(string? location, string? name) =>
        BestExecutables(location, name, maxCandidates: 1).FirstOrDefault();

    internal static IReadOnlyList<string> BestExecutables(string? location, string? name, int maxCandidates = 6)
    {
        if (location is not { Length: > 0 and <= 1024 } ||
            !StartupPaths.TryLocalPath(location, out var safeLocation) ||
            !StartupPaths.IsSafeDirectory(safeLocation)) return [];
        try
        {
            var target = Normalize(name);
            var preference = target[..Math.Min(6, target.Length)];
            var initials = Initials(name);
            return [.. Directory.EnumerateFiles(safeLocation, "*.exe")
                .Where(file => !UninstallerLike().IsMatch(Path.GetFileName(file)))
                .OrderBy(file => MatchRank(Normalize(Path.GetFileNameWithoutExtension(file)), target, preference, initials))
                .ThenByDescending(FileSize)
                .Take(maxCandidates)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }

        static int MatchRank(string stem, string target, string preference, string initials)
        {
            if (target.Length >= 2 && stem == target) return 0;
            if (preference.Length >= 2 && stem.StartsWith(preference, StringComparison.Ordinal)) return 1;
            if (initials.Length >= 2 && (stem == initials || stem.StartsWith(initials, StringComparison.Ordinal))) return 2;
            return 3;
        }

        static string Initials(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            var chars = value.Split([' ', '-', '_', '.', '(', ')', '/'], StringSplitOptions.RemoveEmptyEntries)
                .Where(word => word.Length > 0 && char.IsAsciiLetterOrDigit(word[0]))
                .Select(word => char.ToLowerInvariant(word[0]))
                .ToArray();
            return chars.Length >= 2 ? new string(chars) : string.Empty;
        }

        static long FileSize(string file)
        {
            try { return new FileInfo(file).Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
        }
    }

    /// <summary>Executável principal quando não está no nível superior da pasta de instalação
    /// (Squirrel/Electron: Update.exe na raiz, aplicativo em app-versão\; WinGet: pacote\versão\bin\).
    /// Busca limitada a dois níveis de subpastas, por nome conhecido; nunca devolve
    /// launchers/desinstaladores.</summary>
    internal static string? FindExecutableNear(string? location, string? name, CancellationToken token)
    {
        if (location is not { Length: > 0 and <= 1024 } || !StartupPaths.IsSafeDirectory(location)) return null;
        var target = Normalize(name);
        if (target.Length < 3) return null;
        try
        {
            foreach (var directory in Subdirectories(location, maxCount: 24))
            {
                token.ThrowIfCancellationRequested();
                string? best = null;
                long bestSize = -1;
                foreach (var file in Executables(directory))
                {
                    var stem = Normalize(Path.GetFileNameWithoutExtension(file));
                    if (stem.Length < 3 || !target.StartsWith(stem, StringComparison.Ordinal) && !stem.StartsWith(target, StringComparison.Ordinal) ||
                        UninstallerLike().IsMatch(Path.GetFileName(file))) continue;
                    var size = Math.Max(0, FileSizeOf(file));
                    if (stem == target) return file;
                    if (size > bestSize) { best = file; bestSize = size; }
                }
                if (best is not null) return best;
                foreach (var nested in Subdirectories(directory, maxCount: 8))
                {
                    token.ThrowIfCancellationRequested();
                    foreach (var file in Executables(nested))
                    {
                        var stem = Normalize(Path.GetFileNameWithoutExtension(file));
                        if (stem.Length < 3 || !target.StartsWith(stem, StringComparison.Ordinal) && !stem.StartsWith(target, StringComparison.Ordinal) ||
                            UninstallerLike().IsMatch(Path.GetFileName(file))) continue;
                        if (stem == target) return file;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { return null; }
        return null;
    }

    private static IEnumerable<string> Subdirectories(string location, int maxCount)
    {
        try
        {
            return Directory.EnumerateDirectories(location).OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase).Take(maxCount);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static IEnumerable<string> Executables(string directory)
    {
        try { return Directory.EnumerateFiles(directory, "*.exe"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static long FileSizeOf(string file)
    {
        try { return new FileInfo(file).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>Primeiro caminho local de um comando (entre aspas ou até o primeiro espaço), sem
    /// validar se é executável — usado só para localizar a pasta do launcher e o aplicativo real;
    /// o launcher em si nunca fornece ícone. Em comandos sem aspas, o limite no primeiro espaço
    /// ambíguo é refinado com o caminho mais longo que existe no disco (ex.: "C:\Program Files\...").
    /// Somente leitura: nada é executado.</summary>
    internal static string? LauncherPath(string? command, bool expand)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        command = command.Trim();
        string path;
        bool quoted;
        if (command[0] == '"')
        {
            var end = command.IndexOf('"', 1);
            if (end <= 1) return null;
            path = command[1..end];
            quoted = true;
        }
        else
        {
            var separator = command.IndexOfAny([' ', '\t']);
            path = separator < 0 ? command : command[..separator];
            quoted = false;
        }
        if (expand) path = Environment.ExpandEnvironmentVariables(path);
        path = path.Trim();
        if (!StartupPaths.TryLocalPath(path, out var fullPath)) return null;
        if (quoted) return fullPath;
        // Comando sem aspas: aceita o prefixo mais longo que existe como arquivo local seguro
        // (ex.: "C:\Program Files\App\IDMan.exe /onboot" em vez de "C:\Program").
        var expandedCommand = expand ? Environment.ExpandEnvironmentVariables(command) : command;
        foreach (var candidate in SpacePrefixes(expandedCommand))
        {
            if (!candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
            if (StartupPaths.TryLocalPath(candidate, out var candidatePath) && StartupPaths.IsSafeFile(candidatePath))
                return candidatePath;
        }
        return StartupPaths.IsSafeFile(fullPath) ? fullPath : null;
    }

    private static IEnumerable<string> SpacePrefixes(string command)
    {
        var separator = command.IndexOfAny([' ', '\t']);
        while (separator > 0)
        {
            yield return command[..separator];
            separator = command.IndexOfAny([' ', '\t'], separator + 1);
        }
        yield return command;
    }

    /// <summary>Nome de executável citado nos argumentos do launcher (ex.: "--processStart
    /// Discord.exe"), preferindo o que casa com o nome do aplicativo. Caminhos entre aspas podem
    /// conter espaços; tokens soltos são lidos até o limite do nome.</summary>
    internal static string? ArgumentExecutable(string? arguments, string? name)
    {
        if (string.IsNullOrWhiteSpace(arguments)) return null;
        var target = Normalize(name);
        string? first = null;
        foreach (Match match in ArgumentExecutableToken().Matches(arguments))
        {
            var file = match.Groups["exe"].Value;
            var stem = Normalize(Path.GetFileNameWithoutExtension(file));
            if (stem.Length < 3) continue;
            if (target.Length >= 3 && (stem == target || target.StartsWith(stem, StringComparison.Ordinal) ||
                stem.StartsWith(target, StringComparison.Ordinal))) return Path.GetFileName(file);
            first ??= Path.GetFileName(file);
        }
        return first;
    }

    [GeneratedRegex("""("(?<exe>[^"\r\n]*\.exe)")|(?<exe>[\w.\-\\:]+\.exe)""", RegexOptions.IgnoreCase)]
    private static partial Regex ArgumentExecutableToken();

    /// <summary>Caminhos locais completos citados nos argumentos de hosts do Windows
    /// (cmd/powershell/wscript/rundll32/mshta), preservando a pasta original do alvo.</summary>
    internal static IReadOnlyList<string> ArgumentPaths(string? arguments, string? name)
    {
        if (string.IsNullOrWhiteSpace(arguments)) return [];
        var expanded = Environment.ExpandEnvironmentVariables(arguments);
        var target = Normalize(name);
        List<(string Path, int Priority)> candidates = [];

        foreach (Match match in ArgumentTargetToken().Matches(expanded))
        {
            var raw = match.Groups["path"].Value.Trim();
            if (raw.Length == 0) continue;
            var comma = raw.LastIndexOf(',');
            if (comma > 3 && !raw.AsSpan(comma + 1).ContainsAny('\\', '/'))
                raw = raw[..comma].TrimEnd();
            if (!StartupPaths.TryLocalPath(raw, out var fullPath)) continue;
            var stem = Normalize(Path.GetFileNameWithoutExtension(fullPath));
            var matchesTitle = target.Length >= 3 && stem.Length >= 3 &&
                (stem == target || target.StartsWith(stem, StringComparison.Ordinal) || stem.StartsWith(target, StringComparison.Ordinal));
            candidates.Add((fullPath, matchesTitle ? 0 : 1));
        }

        return [.. candidates
            .OrderBy(item => item.Priority)
            .Select(item => item.Path)
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    [GeneratedRegex("""("(?<path>[^"\r\n]+\.(?:exe|dll|cpl|ico|ps1|vbs|vbe|js|jse|bat|cmd|wsf|hta|lnk)(?:,[^"\r\n]*)?)")|(?<path>[A-Za-z]:\\[^\s"\r\n]+\.(?:exe|dll|cpl|ico|ps1|vbs|vbe|js|jse|bat|cmd|wsf|hta|lnk)(?:,[^\s"\r\n]*)?)""", RegexOptions.IgnoreCase)]
    private static partial Regex ArgumentTargetToken();

    internal static string Normalize(string? value) =>
        Regex.Replace(value ?? "", "[^a-z0-9]", "", RegexOptions.IgnoreCase).ToLowerInvariant();
}
