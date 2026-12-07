using System.IO;
using System.Text.Json;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Services.Functional;

internal sealed class FunctionalStateStore(string root, bool machineScoped = false)
{
    public IDisposable Lock()
    {
        var pins = new WindowsStartupFileMove.DirectoryPins();
        try
        {
            if (machineScoped && !Environment.IsPrivilegedProcess) throw new UnauthorizedAccessException();
            pins.Pin(root, create: true);
            if (machineScoped && !MachineUninstallPolicy.IsProtectedProgramFilesDirectory(root))
                throw new UnauthorizedAccessException();
            var file = Path.Combine(root, "changes.lock");
            return new HeldLock(pins, WindowsStartupFileMove.OpenExclusiveLock(file));
        }
        catch
        {
            pins.Dispose();
            throw;
        }
    }

    public T? Read<T>(string key, int maximumBytes = 32768) where T : class
    {
        var file = FileFor(key);
        try { _ = File.GetAttributes(file); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
        if (!StartupPaths.IsSafeFile(file) || machineScoped && !MachineUninstallPolicy.IsProtectedImagePath(file))
            throw new InvalidDataException("State file is not trusted.");
        using var stream = WindowsStartupFileMove.OpenVerifiedFileForRead(file, allowReplacement: true);
        if (stream.Length < 2 || stream.Length > maximumBytes) throw new InvalidDataException("Invalid state file size.");
        return JsonSerializer.Deserialize<T>(stream) ?? throw new InvalidDataException("Invalid state file.");
    }

    public void Save<T>(string key, T value, bool replace = false) =>
        StartupJournalFile.Save(FileFor(key), value, replace);

    public void Delete(string key) => File.Delete(FileFor(key));

    private string FileFor(string key)
    {
        if (key.Length is < 1 or > 96 || !key.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-'))
            throw new ArgumentException("Invalid state identity.", nameof(key));
        return Path.Combine(root, key + ".json");
    }

    private sealed class HeldLock(IDisposable pins, IDisposable file) : IDisposable
    {
        public void Dispose()
        {
            file.Dispose();
            pins.Dispose();
        }
    }
}

internal sealed class AppKitStore(FunctionalStateStore store)
{
    private const int MaximumKits = 32;
    // Opening the catalog and refreshing it can reach the same kit store concurrently.
    private readonly Lock _gate = new();
    private sealed record StoredKit(string Name, AppPackageIdentity[]? Packages = null, string[]? AppIds = null);

    public IReadOnlyList<AppKit> Read()
    {
        lock (_gate)
        {
            using var held = store.Lock();
            return ReadCore();
        }
    }

    public IReadOnlyList<AppKit> Save(string name, IEnumerable<string> selected) =>
        SavePackages(name, AppCenterCatalog.ConvertLegacyKit(selected));

    public IReadOnlyList<AppKit> SavePackages(string name, IEnumerable<AppPackageIdentity> selected, string? previousName = null)
    {
        name = name.Trim();
        if (!ValidName(name)) throw new ArgumentException("Invalid kit name.", nameof(name));
        var kit = new AppKit(name, AppCenterCatalog.ValidateKitPackages(selected));
        lock (_gate)
        {
            using var held = store.Lock();
            var current = ReadCore();
            if (previousName is not null && !current.Any(item => SameName(item.Name, previousName)))
                throw new InvalidOperationException("The kit no longer exists.");
            var remaining = current.Where(item => !SameName(item.Name, previousName)).ToArray();
            if (remaining.Any(item => SameName(item.Name, name)))
                throw new InvalidOperationException("Kit name already in use.");
            if (remaining.Length >= MaximumKits) throw new InvalidOperationException("Kit limit reached.");
            var kits = remaining.Append(kit).OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            Persist(kits);
            return kits;
        }
    }

    public IReadOnlyList<AppKit> Delete(string name)
    {
        lock (_gate)
        {
            using var held = store.Lock();
            var kits = ReadCore().Where(item => !SameName(item.Name, name)).ToArray();
            Persist(kits);
            return kits;
        }
    }

    private void Persist(AppKit[] kits) => store.Save("kits",
        kits.Select(kit => new { kit.Name, kit.Packages }).ToArray(), replace: true);

    private AppKit[] ReadCore()
    {
        var stored = store.Read<StoredKit[]>("kits", maximumBytes: 512 * 1024) ?? [];
        if (stored.Length > MaximumKits) throw new InvalidDataException("Kit limit exceeded.");
        var result = stored.Select(kit => kit is { Name: { } name } && ValidName(name) ? new AppKit(name,
            kit.Packages is { } packages && kit.AppIds is null ? AppCenterCatalog.ValidateKitPackages(packages) :
            kit.Packages is null && kit.AppIds is { } ids ? AppCenterCatalog.ConvertLegacyKit(ids) :
            throw new InvalidDataException("Invalid app kit identity.")) :
            throw new InvalidDataException("Invalid app kit name.")).ToArray();
        return result.Select(item => item.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == result.Length ? result
            : throw new InvalidDataException("Duplicate kit name.");
    }

    private static bool SameName(string name, string? other) => name.Equals(other, StringComparison.OrdinalIgnoreCase);
    private static bool ValidName(string name) => name.Length is > 0 and <= 64 && !string.IsNullOrWhiteSpace(name) &&
        !name.Any(ch => char.IsControl(ch) || char.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.Format);
}
