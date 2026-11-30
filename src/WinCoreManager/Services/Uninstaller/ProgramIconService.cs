/*
 * Serviço compartilhado de ícones de programas — port de stellarhub/engine/removal/icons.py e do
 * casamento por nome do stellarhub/engine/updater.py (_norm/_match, GPL-3.0,
 * commit b06b84b5a55f82d1e78fdf18640dd835d957fe30).
 * Cadeia de candidatos, na ordem de icons.py: DisplayIcon → ícone do produto MSI → executável do
 * próprio programa na pasta de instalação → executável do comando de desinstalação → manifesto
 * Appx → ícone genérico de aplicativo. Nunca executa arquivos.
 */
using System.IO;
using System.Windows.Media.Imaging;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal static class ProgramIconService
{
    private static readonly object InventoryGate = new();
    private static IReadOnlyList<InstalledProgram>? _programs;
    private static DateTimeOffset _programsReadAt;

    internal static void InvalidateInventory()
    {
        lock (InventoryGate) { _programs = null; }
    }

    /// <summary>Ícone do programa instalado casado pelo nome normalizado (port de _match, do updater).</summary>
    internal static async Task<BitmapSource?> ForInstalledNameAsync(string? name, IProgramInventoryService? inventory,
        CancellationToken token)
    {
        if (inventory is null || string.IsNullOrWhiteSpace(name)) return null;
        var programs = await InstalledProgramsAsync(inventory, token).ConfigureAwait(false);
        var target = ProgramIconSource.Normalize(name);
        if (target.Length < 4) return null;
        var match = programs.FirstOrDefault(program => ProgramIconSource.Normalize(program.Name) == target)
            ?? programs.FirstOrDefault(program =>
            {
                var candidate = ProgramIconSource.Normalize(program.Name);
                return candidate.Length >= 4 &&
                    (candidate.StartsWith(target, StringComparison.Ordinal) ||
                     target.StartsWith(candidate, StringComparison.Ordinal));
            });
        return match is null ? null : await ForProgramAsync(match, token).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<InstalledProgram>> InstalledProgramsAsync(IProgramInventoryService inventory,
        CancellationToken token)
    {
        lock (InventoryGate)
        {
            if (_programs is not null && DateTimeOffset.UtcNow - _programsReadAt < TimeSpan.FromMinutes(5)) return _programs;
        }
        var read = await inventory.GetInstalledProgramsAsync(token).ConfigureAwait(false);
        lock (InventoryGate)
        {
            _programs = read;
            _programsReadAt = DateTimeOffset.UtcNow;
        }
        return read;
    }

    /// <summary>Cadeia de candidatos de icons.py aplicada a um programa do inventário.</summary>
    internal static async Task<BitmapSource?> ForProgramAsync(InstalledProgram program, CancellationToken token)
    {
        if (program.DisplayIconRegistration is { Length: > 0 } registration &&
            await RegisteredProgramIcon.ReadAsync(registration, token).ConfigureAwait(false) is { } displayIcon) return displayIcon;
        if (program.IsMsi && program.MsiProductCode != Guid.Empty &&
            WindowsMsiInventory.ReadProductProperty(program.MsiProductCode, "ProductIcon") is { Length: > 0 } productIcon &&
            await RegisteredProgramIcon.ReadAsync(productIcon, token).ConfigureAwait(false) is { } msiIcon) return msiIcon;
        var location = program.InstallLocation;
        if (location.Length == 0 && program.IsMsi && program.MsiProductCode != Guid.Empty)
            location = WindowsMsiInventory.ReadProductProperty(program.MsiProductCode, "InstallLocation") ?? "";
        string? own = ProgramIconSource.BestExecutable(location, program.Name);
        if (own is not null &&
            await RegisteredProgramIcon.ReadAsync(own, token).ConfigureAwait(false) is { } ownIcon) return ownIcon;
        string? uninstallerExe = null;
        if (!program.IsMsi && UninstallCommandSplitter.TrySeparate(program.UninstallString, out var command))
        {
            uninstallerExe = command.FileName;
            if (await RegisteredProgramIcon.ReadAsync(command.FileName, token).ConfigureAwait(false) is { } uninstaller)
                return uninstaller;
        }
        if (program.Kind == ProgramKind.StoreApp && location.Length > 0)
            return await PackagedProgramIcon.ReadAsync(location, token).ConfigureAwait(false);
        return own is not null || uninstallerExe is not null || program.Kind == ProgramKind.StoreApp
            ? await Task.Run(ProgramIconFallback.ApplicationIcon, token).ConfigureAwait(false)
            : null;
    }
}
