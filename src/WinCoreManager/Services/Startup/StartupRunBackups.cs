using WinCoreManager.Localization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Services.Startup;

internal sealed class StartupRunBackups(string root, bool machineScoped = false)
{
    private const int MaxJournalBytes = 64512;
    private sealed record PendingReplacement(StartupRunSnapshot Snapshot, string Digest);
    private sealed record Journal(int Version, StartupRunSnapshot Snapshot, string Digest,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PendingReplacement? Pending = null);

    public bool IsAvailable()
    {
        if (!StartupPaths.TryLocalPath(root, out var normalized)) return false;
        for (string? path = normalized; path is not null; path = Path.GetDirectoryName(path))
        {
            try { _ = File.GetAttributes(path); return StartupPaths.IsSafeDirectory(path); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
            catch (Exception ex) when (StartupErrors.Expected(ex)) { return false; }
        }
        return false;
    }

    public Dictionary<string, StartupRunSnapshot?> Read(List<string> warnings, Func<StartupRunSnapshot, bool>? matchesPending = null)
    {
        var snapshots = new Dictionary<string, StartupRunSnapshot?>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(root)) return snapshots;
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(root);
        foreach (var file in Directory.EnumerateFiles(root, "*.json"))
        {
            var key = Path.GetFileNameWithoutExtension(file);
            try
            {
                if (!StartupPaths.IsSafeFile(file) || machineScoped && !MachineUninstallPolicy.IsProtectedImagePath(file))
                    throw new InvalidDataException();
                using var stream = WindowsStartupFileMove.OpenVerifiedFileForRead(file);
                if (stream.Length > 2 * MaxJournalBytes + 256) throw new InvalidDataException();
                var journal = JsonSerializer.Deserialize<Journal>(stream);
                if (journal is not { Version: 1 } || !ValidSnapshot(journal.Snapshot, journal.Digest, key))
                    throw new InvalidDataException();
                var snapshot = journal.Snapshot;
                if (journal.Pending is { } pending)
                {
                    if (!ValidSnapshot(pending.Snapshot, pending.Digest, key) ||
                        !pending.Snapshot.Value.Matches(snapshot.Value) ||
                        pending.Snapshot.EnabledApproval is null && pending.Snapshot.DisabledApproval is null)
                        throw new InvalidDataException();
                    if (matchesPending?.Invoke(pending.Snapshot) == true) snapshot = pending.Snapshot;
                }
                else if (stream.Length > MaxJournalBytes)
                    throw new InvalidDataException();
                snapshots.Add(snapshot.Value.Name, snapshot);
            }
            catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidDataException)
            {
                snapshots["#" + key] = null;
                warnings.Add(LocalizationService.Source("Message.AnHKCURunBackupIsUnreadableOrCorrupt"));
            }
        }

        return snapshots;
    }

    public IDisposable Lock()
    {
        var pins = new WindowsStartupFileMove.DirectoryPins();
        try
        {
            if (machineScoped && !Environment.IsPrivilegedProcess) throw new UnauthorizedAccessException();
            pins.Pin(root, create: true);
            if (machineScoped && !MachineUninstallPolicy.IsProtectedProgramFilesDirectory(root))
                throw new UnauthorizedAccessException();
            return new JournalLock(pins, WindowsStartupFileMove.OpenExclusiveLock(Path.Combine(root, "changes.lock")));
        }
        catch
        {
            pins.Dispose();
            throw;
        }
    }

    public StartupRunSnapshot Prepare(StartupRunSnapshot snapshot)
    {
        var file = JournalPath(snapshot);
        StartupJournalFile.Save(file, new Journal(1, snapshot, snapshot.Fingerprint()), replace: false);
        return snapshot;
    }

    // One atomic write holds both generations. A crash before confirmation leaves the original
    // and enough evidence to select the pending snapshot when the live approval matches.
    public void StageReplacement(StartupRunSnapshot previous, StartupRunSnapshot next) =>
        StartupJournalFile.Save(JournalPath(previous), new Journal(1, previous, previous.Fingerprint(),
            new PendingReplacement(next, next.Fingerprint())), replace: true);

    public void KeepOnly(StartupRunSnapshot snapshot) =>
        StartupJournalFile.Save(JournalPath(snapshot), new Journal(1, snapshot, snapshot.Fingerprint()), replace: true);

    private static bool ValidSnapshot(StartupRunSnapshot? snapshot, string digest, string key) =>
        snapshot?.Value?.Bytes is not null && StartupRunSource.ValidName(snapshot.Value.Name) &&
        snapshot.Value.Command is not null && !string.IsNullOrWhiteSpace(snapshot.Approval) &&
        (snapshot.EnabledApproval is null || snapshot.DisabledApproval is null) &&
        (snapshot.EnabledApproval is not { } enabled || StartupApproval.IsKnownToken(enabled)) &&
        (snapshot.DisabledApproval is not { } disabled || StartupApproval.IsKnownToken(disabled)) &&
        key == Key(snapshot.Value.Name) && digest == snapshot.Fingerprint();

    private string JournalPath(StartupRunSnapshot snapshot) => Path.Combine(root, Key(snapshot.Value.Name) + ".json");

    public bool HasCorruption(string name, Dictionary<string, StartupRunSnapshot?> snapshots) =>
        snapshots.ContainsKey("#" + Key(name));

    public void Complete(StartupRunSnapshot snapshot) =>
        File.Delete(JournalPath(snapshot));

    private static string Key(string name) =>
        Convert.ToHexString(SHA256.HashData(Encoding.Unicode.GetBytes(name.ToUpperInvariant())));

    private sealed class JournalLock(IDisposable pins, IDisposable file) : IDisposable
    {
        public void Dispose()
        {
            file.Dispose();
            pins.Dispose();
        }
    }

}

