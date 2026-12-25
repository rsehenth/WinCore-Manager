using System.IO;
using System.Text.Json;

namespace WinCoreManager.Services;

internal enum WinGetComponentOutcome
{
    Current, Deferred, Busy, SessionUnavailable, Running, Interrupted, Registered, Updated, Offline,
    PolicyBlocked, ConsentRequired, SourceUnavailable, UpdateUnavailable, RegistrationUnavailable,
    Failed, Unverified, Cancelled, TimedOut, VerificationFailed,
}

internal sealed record WinGetComponentAttempt(DateTimeOffset AttemptUtc, long UptimeMs, DateTimeOffset ResultUtc,
    WinGetComponentOutcome Outcome, DateTimeOffset? LastSuccessfulUpdateUtc, int? ExitCode = null, string? Version = null,
    string? Boot = null, DateTimeOffset? RetryFromUtc = null)
{
    internal DateTimeOffset RetryWindowStart(DateTimeOffset utcNow) =>
        utcNow < AttemptUtc ? RetryFromUtc ?? AttemptUtc : AttemptUtc;

    internal bool CanRetry(DateTimeOffset utcNow, long uptimeMs, string? boot)
    {
        var interval = TimeSpan.FromDays(1);
        // Uptime is comparable only when both observations belong to the same boot.
        return utcNow - RetryWindowStart(utcNow) >= interval &&
            (Boot is null || Boot != boot || uptimeMs - UptimeMs >= interval.TotalMilliseconds);
    }
}

/// <summary>Last preparation of WinGet, kept per Windows profile and shared by the pages that depend on it.</summary>
internal sealed record WinGetPreparation(WinGetComponentOutcome Outcome, bool Dismissed = false, DateTimeOffset? AtUtc = null)
{
    internal bool Completed => Outcome is WinGetComponentOutcome.Current or WinGetComponentOutcome.Updated or WinGetComponentOutcome.Registered;

    /// <summary>A WinGet that works is checked once a day. Without one, a visit may try again after five minutes.
    /// Offline changed nothing in Windows, so the next visit may always try again.</summary>
    internal bool IsDue(DateTimeOffset utcNow, bool operational) => Outcome == WinGetComponentOutcome.Offline ||
        AtUtc is not { } at || utcNow < at || utcNow - at >= (operational ? TimeSpan.FromDays(1) : TimeSpan.FromMinutes(5));
}

internal sealed class WinGetComponentState(string path)
{
    private string PreparationPath => path + ".prepared";

    internal WinGetPreparation? ReadPreparation() => Read<WinGetPreparation>(PreparationPath);

    internal void WritePreparation(WinGetPreparation? state)
    {
        // On a new profile this can be the first file written to the folder.
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (state is null) File.Delete(PreparationPath);
        else Write(PreparationPath, state);
    }

    internal WinGetComponentAttempt? ReadAttempt() => Read<WinGetComponentAttempt>(path);

    internal void WriteAttempt(WinGetComponentAttempt state) => Write(path, state);

    private string PortableUpdaterPath => path + ".portable-updater";

    // Access under the package BatchLease. Record before authorizing handoff so there is
    // no gap between normal parent exit and the helper taking over the portable transaction.
    internal void MarkPortableUpdater(WinGetProcessIdentity helper) => Write(PortableUpdaterPath, helper);

    internal bool PortableUpdaterMayBeActive()
    {
        if (Read<WinGetProcessIdentity>(PortableUpdaterPath) is not { } helper) return false;
        if (helper is not { Pid: > 0, Created: > 0 }) throw new InvalidDataException("Invalid portable updater identity.");
        if (WinGetNative.OriginalProcessMayStillBeActive(helper, out _)) return true;
        File.Delete(PortableUpdaterPath);
        return false;
    }

    private static T? Read<T>(string path) where T : class
    {
        try
        {
            WinGetInterruptionStore.CheckRegularFile(path);
            using var file = File.OpenRead(path);
            if (file.Length > 4096) throw new InvalidDataException("WinGet maintenance state exceeds its size limit.");
            return JsonSerializer.Deserialize<T>(file) ?? throw new InvalidDataException("WinGet maintenance state is empty.");
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static void Write<T>(string path, T state)
    {
        WinGetInterruptionStore.CheckRegularFile(path, allowMissing: true);
        WinGetInterruptionStore.PersistFile(path, JsonSerializer.SerializeToUtf8Bytes(state), overwrite: true);
    }
}
