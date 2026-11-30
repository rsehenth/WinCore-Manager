/*
 * Fonte de ícone a partir da pasta do programa — port de stellarhub/engine/removal/icons.py
 * (_exes_in, GPL-3.0, commit b06b84b5a55f82d1e78fdf18640dd835d957fe30): os executáveis do próprio
 * programa na pasta de instalação (não desinstaladores/atualizadores), do mais provável para o
 * menos provável. Só lê o sistema de arquivos; nunca executa nada.
 */
using System.IO;
using System.Text.RegularExpressions;

namespace WinCoreManager.Services.Uninstaller;

internal static partial class ProgramIconSource
{
    [GeneratedRegex("^(unins|uninst|setup|update|crash|helper)", RegexOptions.IgnoreCase)]
    private static partial Regex UninstallerLike();

    internal static string? BestExecutable(string? location, string? name)
    {
        if (location is not { Length: > 0 and <= 1024 } || !Directory.Exists(location)) return null;
        try
        {
            var preference = Normalize(name)[..Math.Min(6, Normalize(name).Length)];
            return Directory.EnumerateFiles(location, "*.exe")
                .Where(file => !UninstallerLike().IsMatch(Path.GetFileName(file)))
                .OrderBy(file => !Normalize(Path.GetFileNameWithoutExtension(file)).StartsWith(preference, StringComparison.Ordinal))
                .ThenByDescending(FileSize)
                .FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }

        static long FileSize(string file)
        {
            try { return new FileInfo(file).Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
        }
    }

    internal static string Normalize(string? value) =>
        Regex.Replace(value ?? "", "[^a-z0-9]", "", RegexOptions.IgnoreCase).ToLowerInvariant();
}
