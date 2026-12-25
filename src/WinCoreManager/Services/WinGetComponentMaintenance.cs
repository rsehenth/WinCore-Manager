using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace WinCoreManager.Services;

internal readonly record struct WinGetComponentProgress(bool Updating, double? Fraction = null, bool Installing = false, bool Downloading = false);

internal sealed class WinGetComponentMaintenance(WinGetInterruptionStore store,
    Func<CancellationToken, Task<WinGetAvailability>> detect,
    Func<bool, Action<string>?, WinGetProcessControl, CancellationToken, Task<ProcessRunResult>> change,
    Func<bool, bool> isPolicyBlocked, Func<bool> hasDesktopUser,
    TimeProvider? clock = null, Func<long>? uptime = null, TimeSpan? timeout = null, AppInstallerPackage? package = null)
{
    internal static readonly TimeSpan StartupLimit = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan PreparationLimit = TimeSpan.FromMinutes(10);
    // The official package has about 300 MB. A stalled download ends on its own much earlier.
    private static readonly TimeSpan PackageLimit = TimeSpan.FromMinutes(60);
    private readonly WinGetComponentState _state = new(store.ComponentStatePath);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Func<long> _uptime = uptime ?? (() => Environment.TickCount64);

    internal WinGetComponentOutcome? PreviousOutcome { get; private set; }

    internal static WinGetComponentMaintenance ForWindows(WinGetService service, WinGetInterruptionStore store,
        TimeSpan? timeout = null) =>
        new(store, service.DetectComponentAsync, service.ChangeComponentAsync, WinGetComponentCommands.IsPolicyBlocked,
            () => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763) && WindowsSessionCapabilities.IsInteractiveDesktopUser() &&
                WindowsSessionCapabilities.CanUseDesktopUser(), timeout: timeout, package: WinGetService.PackageFor(store));

    /// <param name="confirmDownload">Preparation requested in Updates: looks for a newer App Installer even when the current one works,
    /// without the daily limit, and downloads App Installer when Windows has none. Every download waits for this answer, which receives
    /// the size in bytes or null when it is unknown. Without it (startup) a download runs only after a preparation the person completed.</param>
    internal async Task<WinGetComponentOutcome> RunAsync(Action<WinGetComponentProgress> report, CancellationToken cancellationToken,
        Func<long?, Task<bool>>? confirmDownload = null)
    {
        var checkForUpdate = confirmDownload is not null;
        using var deadline = new CancellationTokenSource(timeout ?? StartupLimit);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, cancellationToken);
        var token = stop.Token;
        WinGetComponentOutcome Stopped() => cancellationToken.IsCancellationRequested
            ? WinGetComponentOutcome.Cancelled : WinGetComponentOutcome.TimedOut;
        WinGetComponentAttempt? attempt = null;
        WinGetAvailability? final = null;
        int? exitCode = null;
        var outcome = WinGetComponentOutcome.Failed;
        try
        {
            if (!hasDesktopUser()) return WinGetComponentOutcome.SessionUnavailable;
            report(new(false));
            // The read gate excludes other in-app WinGet catalog commands while the batch
            // lease excludes package changes (including older WinCore portable copies).
            using var batch = store.BeginBatch(requireNoReceipt: false);
            using var component = store.AcquireComponentMaintenance();
            var prior = _state.ReadAttempt();
            if (prior is { Outcome: WinGetComponentOutcome.Running })
            {
                prior = prior with { Outcome = WinGetComponentOutcome.Interrupted, ResultUtc = _clock.GetUtcNow() };
                _state.WriteAttempt(prior);
            }
            PreviousOutcome = prior?.Outcome;
            if (store.HasReceipt || _state.PortableUpdaterMayBeActive()) return WinGetComponentOutcome.Busy;
            // An app that ended during a download leaves the package behind.
            package?.Discard();

            var before = await detect(token).ConfigureAwait(false);
            if (!checkForUpdate && WinGetService.SupportsSupervision(before)) return WinGetComponentOutcome.Current;
            var mayUpdate = checkForUpdate || _state.ReadPreparation() is { Completed: true };
            if (!mayUpdate && before.IsInstalled) return WinGetComponentOutcome.Deferred;

            token.ThrowIfCancellationRequested();
            var boot = store.ReadBoot();
            var now = _clock.GetUtcNow();
            var uptimeMs = _uptime();
            if (prior is not null && !checkForUpdate)
            {
                // A rollback starts a fresh cooldown without changing the date of the last actual attempt.
                if (now < prior.RetryWindowStart(now))
                {
                    _state.WriteAttempt(prior with { RetryFromUtc = now });
                    return WinGetComponentOutcome.Deferred;
                }
                if (!prior.CanRetry(now, uptimeMs, boot)) return WinGetComponentOutcome.Deferred;
            }

            token.ThrowIfCancellationRequested();
            var next = new WinGetComponentAttempt(now, uptimeMs, now, WinGetComponentOutcome.Running,
                prior?.LastSuccessfulUpdateUtc, Boot: boot);
            _state.WriteAttempt(next);
            attempt = next;
            try
            {
                // A pre-release client is never used as an update mechanism.
                if (before.IsInstalled && WinGetService.StableVersion(before) is null)
                    return outcome = WinGetComponentOutcome.UpdateUnavailable;
                if (before.UserContextUnavailable) return outcome = WinGetComponentOutcome.SessionUnavailable;

                var register = !before.IsInstalled && before.ExecutablePath is null;
                if (!before.IsInstalled && !register) return outcome = WinGetComponentOutcome.Unverified;
                if (register)
                {
                    var registration = await ApplyAsync(register: true, before).ConfigureAwait(false);
                    if (checkForUpdate && package is not null && !store.HasReceipt &&
                        registration is WinGetComponentOutcome.RegistrationUnavailable or WinGetComponentOutcome.Failed)
                        registration = await InstallPackageAsync(package).ConfigureAwait(false);
                    if (registration != WinGetComponentOutcome.Registered || store.HasReceipt ||
                        !mayUpdate || WinGetService.SupportsSupervision(final!) || WinGetService.StableVersion(final!) is null)
                        return outcome = registration;
                }
                return outcome = await ApplyAsync(register: false, final ?? before).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return outcome = Stopped(); }
            finally
            {
                var finished = _clock.GetUtcNow();
                _state.WriteAttempt(attempt with
                {
                    ResultUtc = finished, Outcome = outcome, ExitCode = exitCode, Version = final?.Version ?? before.Version,
                    LastSuccessfulUpdateUtc = outcome == WinGetComponentOutcome.Updated ? finished : attempt.LastSuccessfulUpdateUtc,
                });
            }

            async Task<bool> ConfirmAsync(long? size, TimeSpan limit)
            {
                // The time to read and answer does not count.
                deadline.CancelAfter(Timeout.InfiniteTimeSpan);
                var accepted = await confirmDownload!(size).WaitAsync(token).ConfigureAwait(false);
                deadline.CancelAfter(limit);
                return accepted;
            }

            async Task<WinGetComponentOutcome> InstallPackageAsync(AppInstallerPackage source)
            {
                try
                {
                    return await source.DownloadAsync(size => ConfirmAsync(size, PackageLimit),
                        done => report(new(true, done, Downloading: true)), token).ConfigureAwait(false) ??
                        await ApplyAsync(register: true, before, source).ConfigureAwait(false);
                }
                finally
                {
                    // Windows may still be reading the files of a deployment that was only observed; the next attempt clears them.
                    if (!store.HasReceipt) source.Discard();
                }
            }

            async Task<WinGetComponentOutcome> ApplyAsync(bool register, WinGetAvailability versionBefore, AppInstallerPackage? source = null)
            {
                if (isPolicyBlocked(!register)) return WinGetComponentOutcome.PolicyBlocked;
                token.ThrowIfCancellationRequested();
                // The Store does not tell the size, or whether there is a newer version, before the download.
                if (!register && confirmDownload is not null && !await ConfirmAsync(null, PreparationLimit).ConfigureAwait(false))
                    return WinGetComponentOutcome.Cancelled;
                using var receipt = store.BeginExternal(PackageChangeKind.AppInstall, WinGetComponentCommands.Target, batch);
                var control = new WinGetProcessControl { DetachOnCancellation = true, DelegateSettleWindow = TimeSpan.FromSeconds(2) };
                receipt.Bind(control);
                report(new(true, Installing: register));

                var transfer = new WinGetDownloadProgress();
                var run = await (source is null ? change(register, Observe, control, token)
                    : source.InstallAsync(Observe, control, token)).ConfigureAwait(false);
                void Observe(string line)
                {
                    if (token.IsCancellationRequested) return;
                    var text = WinGetDownloadProgress.StripControls(line);
                    var stamp = Stopwatch.GetTimestamp();
                    if (transfer.Observe(text, stamp) && transfer.Read(stamp) is { } sample)
                        report(new(true, sample.Downloaded / sample.Total, register));
                    else if (!register && WinGetDownloadProgress.ReadPercent(text) is { } percent)
                        report(new(true, percent / 100));
                    else if (WinGetService.FindProgressPhase(text) is not null)
                        report(new(true, Installing: register));
                }
                exitCode = run.HasExitCode ? run.ExitCode : null;

                var noLaunch = WinGetAttemptDecision.ProvesNoLaunch(run, control);
                if (noLaunch) receipt.MarkNotStarted();
                else receipt.RecordOutcome(run);

                var conclusive = !run.Interrupted && !run.Cancelled && run.HasExitCode && run.Observation.IsConclusive &&
                    control.IdentityPersisted && control.IdentityPersistenceError is null &&
                    !WinGetAttemptDecision.RequiresRestart(run) && !WingetExitCodes.InstallationInProgress(run.ExitCode);
                // A client that already worked keeps working: a finished run must not leave the package queue blocked.
                var supported = WinGetService.SupportsSupervision(versionBefore);
                var cleared = noLaunch || conclusive && (run.ExitCode != 0 || supported);
                if (cleared) receipt.ClearOwned();
                if (token.IsCancellationRequested) return Stopped();

                final = await detect(token).ConfigureAwait(false);
                // App Installer can release WinGet before Windows has published the new registration.
                if (conclusive && run.ExitCode == 0 && !Confirmed(final))
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), token).ConfigureAwait(false);
                    final = await detect(token).ConfigureAwait(false);
                }
                var confirmed = Confirmed(final);
                bool Confirmed(WinGetAvailability after) => register ? WinGetService.StableVersion(after) is not null
                    : WinGetService.SupportsSupervision(after) &&
                        WinGetService.StableVersion(after) > WinGetService.StableVersion(versionBefore);
                // Replacing the App Installer in use can end its own client with an error; the newer version is the proof.
                if (confirmed && conclusive && (run.ExitCode == 0 || supported))
                {
                    if (!cleared) receipt.ClearOwned();
                    return register ? WinGetComponentOutcome.Registered : WinGetComponentOutcome.Updated;
                }
                var outcomeOfRun = Classify(run, register);
                return outcomeOfRun == WinGetComponentOutcome.UpdateUnavailable && WinGetService.SupportsSupervision(final)
                    ? WinGetComponentOutcome.Current : outcomeOfRun;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return Stopped(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException)
        {
            if (attempt is null && error is IOException io && (io.HResult & 0xFFFF) is 32 or 33)
                return WinGetComponentOutcome.Busy;
            DiagnosticTrace.Operation("winget.component-maintenance", error, "maintenance deferred");
            return WinGetComponentOutcome.Failed;
        }
    }

    internal static string? LimitationKey(WinGetComponentOutcome? outcome) => outcome switch
    {
        WinGetComponentOutcome.Offline => "WinGetMaintenanceOffline",
        WinGetComponentOutcome.PolicyBlocked => "WinGetMaintenancePolicy",
        WinGetComponentOutcome.ConsentRequired => "WinGetMaintenanceConsent",
        _ => null,
    };

    internal static WinGetComponentOutcome Classify(ProcessRunResult run, bool registration)
    {
        if (run.Interrupted) return WinGetComponentOutcome.Interrupted;
        if (run.Cancelled) return WinGetComponentOutcome.Cancelled;
        if (run.StartErrorCode == 1460) return WinGetComponentOutcome.TimedOut;
        if (run.StartFailed && !run.HasExitCode)
            return registration ? WinGetComponentOutcome.RegistrationUnavailable : WinGetComponentOutcome.SourceUnavailable;
        return (uint)run.ExitCode switch
        {
            0 when run.HasExitCode => WinGetComponentOutcome.Unverified,
            0x8A15001B or 0x8A15003A or 0x8A15010F or 0x80073D01 or 0x80073CFF or 0x800704EC => WinGetComponentOutcome.PolicyBlocked,
            0x8A150046 or 0x8A150076 => WinGetComponentOutcome.ConsentRequired,
            0x8A150014 or 0x8A15002B or 0x8A150068 or 0x8A150080 => WinGetComponentOutcome.UpdateUnavailable,
            0x80073CF1 or 0x80073CF3 or 0x80073CF9 or 0x80073CFD when registration => WinGetComponentOutcome.RegistrationUnavailable,
            _ when WinGetService.IsCatalogNetworkError(run.ExitCode) => WinGetComponentOutcome.Offline,
            _ => WinGetComponentOutcome.Failed,
        };
    }
}
