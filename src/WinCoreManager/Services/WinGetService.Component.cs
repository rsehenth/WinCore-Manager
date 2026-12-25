using System.Diagnostics;

namespace WinCoreManager.Services;

public sealed partial class WinGetService
{
    internal string? ComponentLimitationKey { get; set; }

    internal static Version? StableVersion(WinGetAvailability availability) =>
        availability.IsInstalled && availability.Version is { Length: > 1 } version &&
        Version.TryParse(version.AsSpan(1), out var parsed) ? parsed : null;

    internal static bool SupportsSupervision(WinGetAvailability availability) =>
        StableVersion(availability) >= MinimumBoundedUpgradeClient;

    internal Task<WinGetAvailability> DetectComponentAsync(CancellationToken token) =>
        DetectCoreAsync(ResolveExecutablePath, RunComponentCommandAsync, token);

    internal async Task<ProcessRunResult> ChangeComponentAsync(bool register, Action<string>? output,
        WinGetProcessControl control, CancellationToken token)
    {
        if (register) return await RunComponentCommandAsync(WinGetComponentCommands.Registration(), output, token, control, true)
            .ConfigureAwait(false);
        if (ResolveExecutablePath() is not { } alias) return PreflightFailure("UpdateOperation.UntrustedAppInstaller");

        using var sourceDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        sourceDeadline.CancelAfter(TimeSpan.FromSeconds(5));
        var source = WinGetComponentCommands.Source;
        var check = await RunComponentCommandAsync(WinGetTrust.StartInfo(alias, "source", "export", "--name", source,
            "--disable-interactivity"), null, sourceDeadline.Token, null, false).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (sourceDeadline.IsCancellationRequested)
            return new ProcessRunResult { StartFailed = true, HasExitCode = false, StartErrorCode = 1460 };
        if (!check.HasExitCode || check.StartFailed || check.Interrupted || check.ExitCode != 0)
            return new ProcessRunResult
            {
                StartFailed = true, HasExitCode = check.HasExitCode, ExitCode = check.ExitCode,
                StartError = check.StartError, StartErrorCode = check.StartErrorCode,
            };
        if (!WinGetTrust.IsTrustedExport(source, string.Join('\n', check.Output)))
            return PreflightFailure("UpdateOperation.UntrustedSource");

        return await RunComponentCommandAsync(WinGetComponentCommands.Upgrade(alias), output, token, control, true)
            .ConfigureAwait(false);
    }

    internal static AppInstallerPackage PackageFor(WinGetInterruptionStore store) =>
        new(store.ComponentStatePath + ".package", static (folder, output, control, token) =>
            RunComponentCommandAsync(WinGetComponentCommands.PackageInstall(folder), output, token, control, true));

    private static Task<ProcessRunResult> RunComponentCommandAsync(ProcessStartInfo start, Action<string>? output,
        CancellationToken token, WinGetProcessControl? control, bool externalInstaller)
    {
        var arguments = start.ArgumentList.ToArray();
        if (WindowsSessionCapabilities.IsAdministrator)
            return StandardWinGetWorker.RunAsync(WinGetTrust.StartInfo(StandardWinGetWorker.AliasMarker, arguments),
                output, token, control, externalInstaller);
        return WinGetComponentCommands.IsRegistration(arguments)
            ? WinGetComponentCommands.RunRegistrationAsync(output, token, control)
            : WinGetComponentCommands.IsPackageInstall(arguments)
            ? WinGetComponentCommands.RunPackageInstallAsync(arguments[1], output, token, control)
            : RunVerifiedAsync(start, output, token, control, externalInstaller);
    }
}
