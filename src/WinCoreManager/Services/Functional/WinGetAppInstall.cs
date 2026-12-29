using WinCoreManager.Services.Uninstaller;
using System.Diagnostics;
using Microsoft.Win32;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Services;

public sealed partial class WinGetService
{
    async Task<string?> IAppWinGet.CheckAppInstallationAsync(CancellationToken token)
    {
        var availability = await DetectAsync(token).ConfigureAwait(false);
        if (SupportsSupervision(availability)) return null;
        if (availability.UserContextUnavailable) return "WinGetUserContextUnavailable";
        return ComponentLimitationKey ?? (availability.IsInstalled ? "WinGetVersionUnsupported" : "WinGetUnavailable");
    }

    Task<EssentialDetection> IAppWinGet.DetectAppAsync(string id, CancellationToken token) =>
        AppCenterCatalog.PackageFor(id) is { } package ? DetectCatalogAppAsync(package, token)
            : Task.FromResult(new EssentialDetection(EssentialState.NotVerified));

    Task<EssentialDetection> IAppWinGet.DetectAppAsync(WinGetPackage package, CancellationToken token) =>
        DetectCatalogAppAsync(package, token);

    Task<EssentialDetection> IAppWinGet.DetectCorroboratedLocalAsync(WinGetPackage package, CancellationToken token) =>
        _readLocalApp(package, token);

    internal static async Task<EssentialDetection> ReadCorroboratedLocalAppAsync(WinGetPackage package, CancellationToken token)
    {
        if (!WinGetTrust.IsAllowedSource(package.Source) || !AppPackageIdentity.IsValid(package.Id, package.Source))
            return new(EssentialState.NotVerified);
        if (package.Source == "winget" && EdgeRegistrationVersion(package.Id) is { } registered)
            return new(EssentialState.Installed, registered);
        var identity = AppPackageIdentity.From(package);
        var registry = await Task.Run(() => ReadRecommendedRegistry([package], token), token).ConfigureAwait(false);
        if (registry.Matches.TryGetValue(identity, out var regMatch) && regMatch.State == EssentialState.Installed)
            return regMatch;
        if (RecommendedStoreFamily(identity) is not null)
        {
            var store = await ReadRecommendedStoreAsync([package], token).ConfigureAwait(false);
            if (store.Matches.TryGetValue(identity, out var storeMatch) && storeMatch.State == EssentialState.Installed)
                return storeMatch;
        }
        return new(EssentialState.NotVerified);
    }

    /// <summary>Executables that this exact product's uninstall entries name as their icon.</summary>
    internal static IReadOnlyList<string> ReadRegisteredExecutables(WinGetPackage package)
    {
        var identity = AppPackageIdentity.From(package);
        List<string> executables = [];
        var views = Environment.Is64BitOperatingSystem
            ? new[] { RegistryView.Registry64, RegistryView.Registry32 } : [RegistryView.Default];
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in views)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                foreach (var key in uninstall?.GetSubKeyNames() ?? [])
                {
                    using var entry = uninstall!.OpenSubKey(key);
                    if (entry?.GetValue("DisplayName") is not string display ||
                        entry.GetValue("DisplayIcon") is not string icon ||
                        !MatchesRegistration(identity, new(key, display.Trim(), (entry.GetValue("Publisher") as string)?.Trim(),
                            (entry.GetValue("DisplayVersion") as string)?.Trim(), true)) ||
                        !RegisteredProgramIcon.TryParse(icon, out var path, out _) ||
                        !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    executables.Add(path);
                }
            }
            catch (Exception ex) when (RegistryInventoryFailure(ex))
            {
                Trace.TraceWarning("app-center.post-install registry {0}/{1} error=0x{2:X8}", hive, view, ex.HResult);
            }
        }
        return executables;
    }

    internal static async Task<bool> ConfirmInstalledForWorkerAsync(WinGetPackage package, CancellationToken token) =>
        (await ReadCorroboratedLocalAppAsync(package, token).ConfigureAwait(false)).State == EssentialState.Installed;

    private async Task<EssentialDetection> DetectCatalogAppAsync(WinGetPackage package, CancellationToken token)
    {
        if (!WinGetTrust.IsAllowedSource(package.Source) || !AppPackageIdentity.IsValid(package.Id, package.Source))
            return new(EssentialState.NotVerified);
        if (package.Source == "winget" && EdgeRegistrationVersion(package.Id) is { } registered)
            return new(EssentialState.Installed, registered);
        var result = await ReadInstalledVersionAsync(package, includeUnknown: true, requireUniqueRow: true,
            token, reportAbsent: true).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return result switch
        {
            null => new(EssentialState.NotVerified),
            "" => new(EssentialState.NotInstalled),
            _ => new(EssentialState.Installed, WingetTableParser.IsUnknownVersion(result) ? null : result),
        };
    }

    private static string? EdgeRegistrationVersion(string id)
    {
        var client = id switch
        {
            "Microsoft.EdgeWebView2Runtime" => "{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}",
            "Microsoft.Edge" => "{56EB18F8-B008-4CBD-B6D2-8C97FE7E9062}",
            _ => null,
        };
        if (client is null) return null;
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(@"Software\Microsoft\EdgeUpdate\Clients\" + client);
                if (key?.GetValue("pv") is string version && IsRegisteredEdgeVersion(version)) return version;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { }
        }
        return null;
    }

    internal static bool IsRegisteredEdgeVersion(string version) =>
        Version.TryParse(version, out var parsed) && parsed > new Version(0, 0, 0, 0);

    Task<ProcessRunResult> IAppWinGet.InstallAppAsync(string id, Action<string, double?> stage,
        WinGetProcessControl control, CancellationToken token) => AppCenterCatalog.PackageFor(id) is { } package
        ? InstallCatalogAppAsync(package, stage, control, token)
        : Task.FromResult(new ProcessRunResult { StartFailed = true, HasExitCode = false, StartError = "AppUnavailable" });

    Task<ProcessRunResult> IAppWinGet.InstallAppAsync(WinGetPackage package, Action<string, double?> stage,
        WinGetProcessControl control, CancellationToken token) => InstallCatalogAppAsync(package, stage, control, token);

    private async Task<ProcessRunResult> InstallCatalogAppAsync(WinGetPackage package, Action<string, double?> stage,
        WinGetProcessControl control, CancellationToken token)
    {
        if (!WinGetTrust.IsAllowedSource(package.Source) || !AppPackageIdentity.IsValid(package.Id, package.Source))
            return new() { StartFailed = true, HasExitCode = false, StartError = "AppUnavailable" };
        var path = await GetExecutableForCurrentSessionAsync(token).ConfigureAwait(false);
        if (path is null) return new() { StartFailed = true, HasExitCode = false, StartError = "WinGetUnavailable" };
        if (!await SupportsBoundedUpgradeAsync(path, token).ConfigureAwait(false))
            return new() { StartFailed = true, HasExitCode = false, StartError = "WinGetVersionUnsupported" };

        var start = WinGetTrust.StartInfo(path, "install", "--id", package.Id, "--exact", "--source", package.Source,
            "--interactive", "--disable-interactivity", "--no-upgrade", "--accept-source-agreements",
            "--accept-package-agreements");
        control.IsPostInstallApp = WinGetPostInstallApp.For(package.Id, package.Source);
        var download = new WinGetDownloadProgress();
        return await RunScopedAsync(start, package.Source, line =>
        {
            line = WinGetDownloadProgress.StripControls(line);
            var now = Stopwatch.GetTimestamp();
            if (download.Observe(line, now))
            {
                stage("UpdateOperation.Downloading", download.Read(now)?.Percent);
                return;
            }
            var key = FindProgressPhase(line);
            if (key is not null) stage(key, null);
        }, token, control, true).ConfigureAwait(false);
    }
}
