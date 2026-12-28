using System.ComponentModel;
using System.IO;
using System.Text.Json;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.WindowsFeatures;

internal enum PrintScreenSnippingState { Enabled, Disabled, DefaultEnabled, DefaultDisabled, Invalid, Unavailable }

internal enum PrintScreenRegistryKind { None, DWord, Other }

internal sealed record PrintScreenSnippingObservation(
    PrintScreenSnippingState State,
    bool Exists,
    PrintScreenRegistryKind Kind,
    int? RawValue,
    bool? EffectiveEnabled,
    string? Restriction = null);

/// <summary>Exact original state of HKCU\Control Panel\Keyboard\PrintScreenKeyForSnippingEnabled captured before the first change.</summary>
internal sealed record PrintScreenSnippingBackup(
    string OwnerSid,
    bool OriginalExists,
    PrintScreenRegistryKind OriginalKind,
    int? OriginalValue,
    bool OriginalEffectiveEnabled,
    long CapturedAtUtc,
    int Version = 1);

internal sealed record PrintScreenSnippingStatus(
    PrintScreenSnippingObservation Observation,
    PrintScreenSnippingBackup? Backup,
    string BackupProblemKey = "")
{
    internal bool CanRevert => Backup is not null && BackupProblemKey.Length == 0 && Observation.Restriction is null;
}

internal interface IPrintScreenSnippingPlatform
{
    string CurrentUserSid();
    PrintScreenSnippingObservation Read();
    void Apply(bool enabled);
    void Restore(PrintScreenSnippingBackup backup);
}

internal interface IPrintScreenSnippingStore
{
    IDisposable Lock();
    PrintScreenSnippingBackup? Read();
    void Save(PrintScreenSnippingBackup backup);
    void Remove();
}

public sealed class PrintScreenSnippingService
{
    private readonly IPrintScreenSnippingPlatform _platform;
    private readonly IPrintScreenSnippingStore _store;
    private readonly IHistoryService? _history;
    private readonly SemaphoreSlim _gate = new(1, 1);

    internal PrintScreenSnippingService(IPrintScreenSnippingPlatform platform, IPrintScreenSnippingStore store, IHistoryService? history = null)
    {
        _platform = platform;
        _store = store;
        _history = history;
    }

    internal Task<PrintScreenSnippingStatus> ReadAsync(CancellationToken token) => Task.Run(() =>
    {
        var observation = _platform.Read();
        PrintScreenSnippingBackup? backup = null;
        var problem = "";
        try
        {
            backup = _store.Read();
            if (backup is not null && !MatchesOwner(backup)) { problem = "PrintScreen.BackupOtherUser"; backup = null; }
        }
        catch (Exception ex) when (Expected(ex))
        { problem = "PrintScreen.BackupUnreadable"; }

        return new PrintScreenSnippingStatus(observation, backup, problem);
    }, token);

    // expected: what the person was shown. A different live value is left alone.
    internal async Task<WindowsActionResult> SetEnabledAsync(bool enabled, bool confirmed, PrintScreenSnippingObservation? expected = null)
    {
        if (!confirmed) return new(false, LocalizationService.Source("Message.ChangeCanceled"));
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var result = await Task.Run(() => Apply(enabled, expected)).ConfigureAwait(false);
            return await RecordHistoryAsync(result, undo: false).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    internal async Task<WindowsActionResult> RevertAsync(bool confirmed, PrintScreenSnippingObservation? expected = null)
    {
        if (!confirmed) return new(false, LocalizationService.Source("Message.ChangeCanceled"));
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var result = await Task.Run(() => Revert(expected)).ConfigureAwait(false);
            return await RecordHistoryAsync(result, undo: true).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private static WindowsActionResult Stale() => new(false, LocalizationService.Source("Message.TheSettingOrOptionChangedSinceTheLast"));

    private WindowsActionResult Apply(bool enabled, PrintScreenSnippingObservation? expected)
    {
        try
        {
            using var operation = _store.Lock();
            var live = _platform.Read();
            if (expected is not null && live != expected) return Stale();
            if (live.Restriction is not null) return new(false, live.Restriction);
            if (live.EffectiveEnabled is null) return new(false, LocalizationService.Source("PrintScreen.Unavailable"));
            if (live.Exists && live.Kind == PrintScreenRegistryKind.Other)
                return new(false, LocalizationService.Source("PrintScreen.UnsupportedType"));
            if (live.Exists && live.Kind == PrintScreenRegistryKind.DWord && live.RawValue == (enabled ? 1 : 0))
                return new(true, LocalizationService.Source("PrintScreen.AlreadyApplied"));

            var backup = _store.Read();
            if (backup is not null && !MatchesOwner(backup))
                return new(false, LocalizationService.Source("PrintScreen.BackupOtherUser"));
            if (backup is null)
            {
                var snapshot = new PrintScreenSnippingBackup(
                    _platform.CurrentUserSid(),
                    live.Exists,
                    live.Kind,
                    live.RawValue,
                    live.EffectiveEnabled.Value,
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                _store.Save(snapshot);
            }

            _platform.Apply(enabled);
            var verified = _platform.Read();
            if (verified.Restriction is not null) return new(false, verified.Restriction);
            if (!verified.Exists || verified.Kind != PrintScreenRegistryKind.DWord || verified.RawValue != (enabled ? 1 : 0))
                return new(false, LocalizationService.Source("PrintScreen.VerifyFailed"));
            return new(true, LocalizationService.Source(enabled ? "PrintScreen.EnabledResult" : "PrintScreen.DisabledResult"));
        }
        catch (Exception ex) when (Expected(ex))
        { return new(false, Failure(ex)); }
    }

    private WindowsActionResult Revert(PrintScreenSnippingObservation? expected)
    {
        try
        {
            using var operation = _store.Lock();
            var backup = _store.Read() ?? throw new InvalidDataException();
            if (!MatchesOwner(backup)) return new(false, LocalizationService.Source("PrintScreen.BackupOtherUser"));
            var live = _platform.Read();
            if (expected is not null && live != expected) return Stale();
            if (live.Restriction is not null) return new(false, live.Restriction);
            if (MatchesOriginal(live, backup))
            {
                TryRemoveBackup();
                return new(true, LocalizationService.Source("PrintScreen.AlreadyRestored"));
            }

            _platform.Restore(backup);
            var verified = _platform.Read();
            if (verified.Restriction is not null) return new(false, verified.Restriction);
            if (!MatchesOriginal(verified, backup))
                return new(false, LocalizationService.Source("PrintScreen.VerifyFailed"));

            if (!TryRemoveBackup())
                return new(true, LocalizationService.Source("PrintScreen.Reverted") + LocalizationService.Source("MenuDelay.BackupRemoveFailed"));
            return new(true, LocalizationService.Source("PrintScreen.Reverted"));
        }
        catch (InvalidDataException)
        { return new(false, LocalizationService.Source("PrintScreen.NoBackup")); }
        catch (Exception ex) when (Expected(ex))
        { return new(false, Failure(ex)); }
    }

    private async Task<WindowsActionResult> RecordHistoryAsync(WindowsActionResult result, bool undo)
    {
        if (_history is null) return result;
        try
        {
            await _history.AddAsync(new HistoryRecord
            {
                Type = HistoryType.Tweak,
                Target = LocalizationService.Source("PrintScreen.Title"),
                Details = undo ? LocalizationService.Source("Message.UndoChange") : LocalizationService.Source("Message.ApplyChange"),
                Status = result.Success ? HistoryStatus.Success : HistoryStatus.Failure,
                Message = result.Message,
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (Expected(ex) || ex is Microsoft.Data.Sqlite.SqliteException)
        { return result with { Message = result.Message + LocalizationService.Source("Message.HistoryUnavailable") }; }
        return result;
    }

    internal static bool MatchesOriginal(PrintScreenSnippingObservation observation, PrintScreenSnippingBackup backup)
    {
        if (observation.Exists != backup.OriginalExists) return false;
        return !backup.OriginalExists || observation.Kind == backup.OriginalKind && observation.RawValue == backup.OriginalValue;
    }

    private bool MatchesOwner(PrintScreenSnippingBackup backup) =>
        string.Equals(backup.OwnerSid, _platform.CurrentUserSid(), StringComparison.OrdinalIgnoreCase);

    private bool TryRemoveBackup()
    {
        try { _store.Remove(); return true; }
        catch (Exception ex) when (Expected(ex)) { return false; }
    }

    private static string Failure(Exception ex) => ex switch
    {
        UnauthorizedAccessException or Win32Exception { NativeErrorCode: 5 } => LocalizationService.Source("Message.YouDoNotHavePermissionToChangeThis"),
        Win32Exception { NativeErrorCode: 1260 } => LocalizationService.Source("Message.WindowsPolicyManagesThisSetting"),
        InvalidDataException or JsonException => LocalizationService.Source("PrintScreen.NoBackup"),
        _ => LocalizationService.Source("PrintScreen.OperationFailed"),
    };

    private static bool Expected(Exception ex) => StartupErrors.Expected(ex)
        || ex is InvalidDataException or JsonException or EntryPointNotFoundException or NotSupportedException;
}

internal sealed class WindowsPrintScreenSnippingStore(string root, string? ownerSid = null) : IPrintScreenSnippingStore
{
    private readonly string _owner = ownerSid ?? WindowsSessionCapabilities.CurrentUserSid();
    private string Journal => Path.Combine(root, $"print-screen-snipping-{_owner}.json");

    public IDisposable Lock()
    {
        var pins = new WindowsStartupFileMove.DirectoryPins();
        try
        {
            pins.Pin(root, create: true);
            return new StoreLock(pins, WindowsStartupFileMove.OpenExclusiveLock(Path.Combine(root, "changes.lock")));
        }
        catch
        {
            pins.Dispose();
            throw;
        }
    }

    public PrintScreenSnippingBackup? Read()
    {
        try { _ = File.GetAttributes(Journal); }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException) { return null; }
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(root);
        if (!StartupPaths.IsSafeFile(Journal)) throw new InvalidDataException();
        using var stream = WindowsStartupFileMove.OpenVerifiedFileForRead(Journal, allowReplacement: true);
        if (stream.Length is < 2 or > 8192) throw new InvalidDataException();
        var backup = JsonSerializer.Deserialize<PrintScreenSnippingBackup>(stream);
        if (backup is null || !Valid(backup)) throw new InvalidDataException();
        return backup;
    }

    public void Save(PrintScreenSnippingBackup backup)
    {
        if (!Valid(backup)) throw new InvalidDataException();
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(root, create: true);
        StartupJournalFile.Save(Journal, backup, replace: true);
    }

    public void Remove()
    {
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(root, create: true);
        if (!File.Exists(Journal)) return;
        if (!StartupPaths.IsSafeFile(Journal)) throw new InvalidDataException();
        File.Delete(Journal);
    }

    private bool Valid(PrintScreenSnippingBackup backup) =>
        backup.Version == 1 && string.Equals(backup.OwnerSid, _owner, StringComparison.OrdinalIgnoreCase)
        && backup.CapturedAtUtc > 0
        && (backup.OriginalExists
            ? backup.OriginalKind == PrintScreenRegistryKind.DWord && backup.OriginalValue is 0 or 1
            : backup.OriginalKind == PrintScreenRegistryKind.None && backup.OriginalValue is null);

    private sealed class StoreLock(IDisposable pins, IDisposable file) : IDisposable
    {
        public void Dispose()
        {
            file.Dispose();
            pins.Dispose();
        }
    }
}
