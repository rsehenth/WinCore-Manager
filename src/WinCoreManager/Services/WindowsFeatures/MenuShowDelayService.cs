using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using WinCoreManager.Localization;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.WindowsFeatures;

internal enum MenuDelayState { Conventional, Optimized, Custom, Missing, Invalid, Unavailable }

internal enum MenuDelayRegistryKind { None, String, DWord, Other }

internal sealed record MenuDelayObservation(
    MenuDelayState State, bool Exists, MenuDelayRegistryKind Kind, string? RawValue,
    int? EffectiveMilliseconds, string? Restriction = null)
{
    internal static int? Parse(MenuDelayRegistryKind kind, string? raw)
    {
        if (raw is null) return null;
        if (kind == MenuDelayRegistryKind.DWord) return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var dword)
            && dword is >= 0 and <= 60000 ? dword : null;
        if (kind != MenuDelayRegistryKind.String) return null;
        return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var text)
            && text is >= 0 and <= 60000 ? text : null;
    }

    internal static MenuDelayState Classify(int milliseconds) => milliseconds switch
    {
        MenuShowDelayService.Optimized => MenuDelayState.Optimized,
        MenuShowDelayService.Conventional => MenuDelayState.Conventional,
        _ => MenuDelayState.Custom,
    };
}

/// <summary>
/// Exact original condition of HKCU\Control Panel\Desktop\MenuShowDelay, captured before the first change.
/// </summary>
internal sealed record MenuDelayBackup(
    string OwnerSid, bool OriginalExists, MenuDelayRegistryKind OriginalKind, string? OriginalContent,
    int? OriginalEffective, long CapturedAtUtc, int Version = 1);

internal sealed record MenuDelayStatus(
    MenuDelayObservation Observation, MenuDelayBackup? Backup, string BackupProblemKey = "")
{
    internal bool CanRevert => Backup is not null && BackupProblemKey.Length == 0 && Observation.Restriction is null;
}

internal interface IMenuShowDelayPlatform
{
    string CurrentUserSid();
    MenuDelayObservation Read();
    void Apply(int milliseconds);
    void Restore(MenuDelayBackup backup);
}

internal interface IMenuShowDelayStore
{
    IDisposable Lock();
    MenuDelayBackup? Read();
    void Save(MenuDelayBackup backup);
    void Remove();
}

public sealed class MenuShowDelayService
{
    private readonly IMenuShowDelayPlatform _platform;
    private readonly IMenuShowDelayStore _store;
    internal const int Conventional = 400;
    internal const int Optimized = 50;

    private readonly SemaphoreSlim _gate = new(1, 1);

    internal MenuShowDelayService(IMenuShowDelayPlatform platform, IMenuShowDelayStore store)
    {
        _platform = platform;
        _store = store;
    }

    internal Task<MenuDelayStatus> ReadAsync(CancellationToken token) => Task.Run(() =>
    {
        var observation = _platform.Read();
        MenuDelayBackup? backup = null;
        var problem = "";
        try
        {
            backup = _store.Read();
            if (backup is not null && !MatchesOwner(backup)) { problem = "MenuDelay.BackupOtherUser"; backup = null; }
        }
        catch (Exception ex) when (Expected(ex))
        { problem = "MenuDelay.BackupUnreadable"; }

        return new MenuDelayStatus(observation, backup, problem);
    }, token);

    // expected: what the person was shown. A different live value is left alone.
    internal async Task<WindowsActionResult> ApplyAsync(bool confirmed, MenuDelayObservation? expected = null)
    {
        if (!confirmed) return new(false, LocalizationService.Source("Message.ChangeCanceled"));
        await _gate.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(() => Apply(expected)).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    internal async Task<WindowsActionResult> RevertAsync(bool confirmed, MenuDelayObservation? expected = null)
    {
        if (!confirmed) return new(false, LocalizationService.Source("Message.ChangeCanceled"));
        await _gate.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(() => Revert(expected)).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    private static WindowsActionResult Stale() => new(false, LocalizationService.Source("Message.TheSettingOrOptionChangedSinceTheLast"));

    private WindowsActionResult Apply(MenuDelayObservation? expected)
    {
        try
        {
            using var operation = _store.Lock();
            var live = _platform.Read();
            if (expected is not null && live != expected) return Stale();
            if (live.Restriction is not null) return new(false, live.Restriction);
            if (live.EffectiveMilliseconds is null) return new(false, LocalizationService.Source("MenuDelay.ApiUnavailable"));
            // Only REG_SZ and REG_DWORD can be written back exactly; any other type would be lost on revert.
            if (live.Exists && live.Kind == MenuDelayRegistryKind.Other)
                return new(false, LocalizationService.Source("MenuDelay.UnsupportedType"));
            if (live.Exists && live.EffectiveMilliseconds == Optimized && live.Kind == MenuDelayRegistryKind.String)
                return new(true, LocalizationService.Source("MenuDelay.AlreadyApplied"));

            var backup = _store.Read();
            if (backup is not null && !MatchesOwner(backup))
                return new(false, LocalizationService.Source("MenuDelay.BackupOtherUser"));
            if (backup is null && !SaveOriginal(live)) return new(false, LocalizationService.Source("MenuDelay.BackupFailed"));

            _platform.Apply(Optimized);
            var verified = _platform.Read();
            if (verified.Restriction is not null) return new(false, verified.Restriction);
            if (verified.EffectiveMilliseconds != Optimized || !verified.Exists
                || verified.Kind != MenuDelayRegistryKind.String || verified.RawValue != Optimized.ToString(CultureInfo.InvariantCulture))
                return new(false, LocalizationService.Source("MenuDelay.VerifyFailed"));
            return new(true, LocalizationService.Source("MenuDelay.Applied"));
        }
        catch (Exception ex) when (Expected(ex))
        { return new(false, Failure(ex)); }
    }

    private WindowsActionResult Revert(MenuDelayObservation? expected)
    {
        try
        {
            using var operation = _store.Lock();
            var backup = _store.Read() ?? throw new InvalidDataException();
            if (!MatchesOwner(backup)) return new(false, LocalizationService.Source("MenuDelay.BackupOtherUser"));
            var live = _platform.Read();
            if (expected is not null && live != expected) return Stale();
            if (live.Restriction is not null) return new(false, live.Restriction);
            if (MatchesOriginal(live, backup) && backup.OriginalEffective == live.EffectiveMilliseconds)
            {
                RemoveBackup();
                return new(true, LocalizationService.Source("MenuDelay.AlreadyRestored"));
            }

            _platform.Restore(backup);
            var verified = _platform.Read();
            if (verified.Restriction is not null) return new(false, verified.Restriction);
            if (!MatchesOriginal(verified, backup) || verified.EffectiveMilliseconds != backup.OriginalEffective)
                return new(false, LocalizationService.Source("MenuDelay.VerifyFailed"));

            if (!TryRemoveBackup()) return new(true,
                LocalizationService.Source("MenuDelay.Reverted") + LocalizationService.Source("MenuDelay.BackupRemoveFailed"));
            return new(true, LocalizationService.Source("MenuDelay.Reverted"));
        }
        catch (InvalidDataException)
        { return new(false, LocalizationService.Source("MenuDelay.NoBackup")); }
        catch (Exception ex) when (Expected(ex))
        { return new(false, Failure(ex)); }
    }

    private bool SaveOriginal(MenuDelayObservation live)
    {
        if (live.EffectiveMilliseconds is not int effective) return false;
        var backup = new MenuDelayBackup(_platform.CurrentUserSid(), live.Exists, live.Kind, live.RawValue,
            effective, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        _store.Save(backup);
        return true;
    }

    private bool MatchesOwner(MenuDelayBackup backup) =>
        string.Equals(backup.OwnerSid, _platform.CurrentUserSid(), StringComparison.OrdinalIgnoreCase);

    internal static bool MatchesOriginal(MenuDelayObservation observation, MenuDelayBackup backup)
    {
        if (observation.Exists != backup.OriginalExists) return false;
        return !backup.OriginalExists
            || observation.Kind == backup.OriginalKind
            && string.Equals(observation.RawValue, backup.OriginalContent, StringComparison.Ordinal);
    }

    private void RemoveBackup()
    {
        try { _store.Remove(); }
        catch (Exception ex) when (Expected(ex)) { }
    }

    private bool TryRemoveBackup()
    {
        try { _store.Remove(); return true; }
        catch (Exception ex) when (Expected(ex)) { return false; }
    }

    private static string Failure(Exception ex) => ex switch
    {
        UnauthorizedAccessException or Win32Exception { NativeErrorCode: 5 } => LocalizationService.Source("Message.YouDoNotHavePermissionToChangeThis"),
        Win32Exception { NativeErrorCode: 1260 } => LocalizationService.Source("Message.WindowsPolicyManagesThisSetting"),
        InvalidDataException or JsonException => LocalizationService.Source("MenuDelay.NoBackup"),
        _ => LocalizationService.Source("MenuDelay.OperationFailed"),
    };

    private static bool Expected(Exception ex) => StartupErrors.Expected(ex)
        || ex is InvalidDataException or JsonException or EntryPointNotFoundException or NotSupportedException;
}

/// <summary>
/// Per-user backup file under the existing Tweaks journal root. The file name carries the owner SID, so another
/// account's session never sees or restores it, and an interrupted write cannot replace a valid backup.
/// </summary>
internal sealed class WindowsMenuShowDelayStore(string root, string? ownerSid = null) : IMenuShowDelayStore
{
    private readonly string _owner = ownerSid ?? WindowsSessionCapabilities.CurrentUserSid();
    private string Journal => Path.Combine(root, $"menu-show-delay-{_owner}.json");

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

    public MenuDelayBackup? Read()
    {
        try { _ = File.GetAttributes(Journal); }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException) { return null; }
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(root);
        if (!StartupPaths.IsSafeFile(Journal)) throw new InvalidDataException();
        using var stream = WindowsStartupFileMove.OpenVerifiedFileForRead(Journal, allowReplacement: true);
        if (stream.Length is < 2 or > 8192) throw new InvalidDataException();
        var backup = JsonSerializer.Deserialize<MenuDelayBackup>(stream);
        if (backup is null || !Valid(backup)) throw new InvalidDataException();
        return backup;
    }

    public void Save(MenuDelayBackup backup)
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

    private bool Valid(MenuDelayBackup backup) =>
        backup.Version == 1 && string.Equals(backup.OwnerSid, _owner, StringComparison.OrdinalIgnoreCase)
        && backup.CapturedAtUtc > 0 && backup.OriginalEffective is >= 0 and <= 60000
        && (backup.OriginalExists
            ? backup.OriginalKind is MenuDelayRegistryKind.String or MenuDelayRegistryKind.DWord
              && backup.OriginalContent is not null
            : backup.OriginalKind == MenuDelayRegistryKind.None && backup.OriginalContent is null);

    private sealed class StoreLock(IDisposable pins, IDisposable file) : IDisposable
    {
        public void Dispose()
        {
            file.Dispose();
            pins.Dispose();
        }
    }
}
