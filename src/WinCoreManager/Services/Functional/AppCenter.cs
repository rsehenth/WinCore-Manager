using System.IO;
using Microsoft.Data.Sqlite;
using WinCoreManager.Models;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Services.Functional;

public sealed record AppKit(string Name, IReadOnlyList<AppPackageIdentity> Packages)
{
    public IReadOnlyList<string> AppIds => Packages.Select(AppCenterCatalog.SelectionKey).ToArray();
}

public enum AppInstallState { Waiting, Installing, AlreadyInstalled, Installed, Failed, Cancelled, Interrupted, RestartRequired }
public sealed record AppInstallProgress(string AppId, AppInstallState State, string? Stage = null, int? ExitCode = null, double? Percent = null, string? InstalledVersion = null);
public sealed record AppInstallReport(IReadOnlyList<AppInstallProgress> Results, bool QueueBlocked, bool HistoryIncomplete,
    bool RevalidationFailed = false);

internal static class AppCenterCatalog
{
    private static readonly Dictionary<string, string> Packages = new(StringComparer.Ordinal)
    {
        ["desktop8"] = "Microsoft.DotNet.DesktopRuntime.8",
        ["desktop10"] = "Microsoft.DotNet.DesktopRuntime.10",
        ["klite"] = "CodecGuide.K-LiteCodecPack.Mega",
        ["winrar"] = "RARLab.WinRAR",
        ["windirstat"] = "WinDirStat.WinDirStat",
        ["nodejs"] = "OpenJS.NodeJS.LTS",
        ["git"] = "Git.Git",
        ["vscode"] = "Microsoft.VisualStudioCode",
    };

    internal static WinGetPackage? PackageFor(string id) =>
        Packages.TryGetValue(id, out var package)
            ? new() { Id = package, Name = EssentialAppCatalog.Apps.Single(a => a.Id == id).ProductName, Source = "winget" }
            : null;

    internal const int SelectionLimit = 32;

    internal static string? RecommendedKey(string id, string source) => source == "winget"
        ? Packages.FirstOrDefault(pair => pair.Value.Equals(id, StringComparison.OrdinalIgnoreCase)).Key : null;

    internal static string SelectionKey(AppPackageIdentity identity) => RecommendedKey(identity.Id, identity.Source) ?? identity.Key;

    internal static WinGetPackage? PackageByIdentity(string? receiptTarget) => AppPackageIdentity.Parse(receiptTarget)?.AsPackage()
        ?? Packages.Where(pair => pair.Value == receiptTarget).Select(pair => PackageFor(pair.Key)).SingleOrDefault();

    internal static WinGetPackage? PackageForSelection(string key) => PackageFor(key) ?? AppPackageIdentity.Parse(key)?.AsPackage();

    internal static string ReceiptTarget(WinGetPackage package) => RecommendedKey(package.Id, package.Source) is not null
        ? package.Id : AppPackageIdentity.From(package).Key;

    internal static AppPackageIdentity[] ValidateKitPackages(IEnumerable<AppPackageIdentity> packages)
    {
        var input = packages.Take(SelectionLimit + 1).ToArray();
        if (input.Length is 0 or > SelectionLimit ||
            input.Any(package => package is null || !AppPackageIdentity.IsValid(package.Id, package.Source)))
            throw new ArgumentException("Invalid app selection.", nameof(packages));
        return input.DistinctBy(package => package.Key, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static string[] ValidateKit(IEnumerable<string> ids) => ConvertLegacyKit(ids).Select(SelectionKey).ToArray();

    internal static AppPackageIdentity[] ConvertLegacyKit(IEnumerable<string> ids) => ValidateKitPackages(ids
        .Select(id => id is not null && PackageFor(id) is { } package ? AppPackageIdentity.From(package)
            : throw new ArgumentException("Invalid legacy app selection.", nameof(ids))));
}

internal interface IAppWinGet
{
    Task<EssentialDetection> DetectAppAsync(string id, CancellationToken token);
    Task<string?> CheckAppInstallationAsync(CancellationToken token) => Task.FromResult<string?>(null);
    Task<ProcessRunResult> InstallAppAsync(string id, Action<string, double?> stage, WinGetProcessControl control, CancellationToken token);
    Task<EssentialDetection> DetectAppAsync(WinGetPackage package, CancellationToken token) =>
        AppCenterCatalog.RecommendedKey(package.Id, package.Source) is { } key
            ? DetectAppAsync(key, token) : Task.FromResult(new EssentialDetection(EssentialState.NotVerified));
    Task<ProcessRunResult> InstallAppAsync(WinGetPackage package, Action<string, double?> stage, WinGetProcessControl control,
        CancellationToken token) => AppCenterCatalog.RecommendedKey(package.Id, package.Source) is { } key
            ? InstallAppAsync(key, stage, control, token) : Task.FromResult(new ProcessRunResult
                { StartFailed = true, HasExitCode = false, StartError = "AppUnavailable" });
    Task<(WinGetPackage? Package, AppCatalogState State)> VerifyAppAsync(WinGetPackage package, CancellationToken token) =>
        Task.FromResult<(WinGetPackage?, AppCatalogState)>(AppCenterCatalog.RecommendedKey(package.Id, package.Source) is not null
            ? (package, AppCatalogState.Ready) : (null, AppCatalogState.NoResults));
}

internal sealed class AppCenter(IAppWinGet winGet, IHistoryService history)
{
    internal AppCatalog? Catalog { get; } = winGet is IAppCatalogSource source ? new(source) : null;

    internal Task<string?> CheckInstallationAsync(CancellationToken token) => winGet.CheckAppInstallationAsync(token);

    internal Task<IReadOnlyList<HistoryRecord>> HistoryAsync() => history.QueryAsync(new() { Type = HistoryType.AppInstall });

    internal async Task<IReadOnlyDictionary<string, EssentialDetection>> DetectAsync(CancellationToken token)
    {
        // WinGet owns the catalog and its caches. Use sequential probes to avoid competing client locks.
        var result = new Dictionary<string, EssentialDetection>();
        foreach (var app in EssentialAppCatalog.Apps.Where(app => AppCenterCatalog.PackageFor(app.Id) is not null))
        {
            token.ThrowIfCancellationRequested();
            result[app.Id] = await winGet.DetectAppAsync(app.Id, token);
        }
        return result;
    }

    internal async Task<AppInstallReport> RunAsync(IEnumerable<string> selection, Func<IReadOnlyList<WinGetPackage>, bool> confirm,
        TryReserveOperation reserve, Action<AppInstallProgress> progress, CancellationToken token)
    {
        var requested = selection.Take(AppCenterCatalog.SelectionLimit + 1).Select(id => AppCenterCatalog.PackageForSelection(id)
            ?? throw new ArgumentException("Invalid package identity.", nameof(selection))).ToArray();
        var identities = AppCenterCatalog.ValidateKitPackages(requested.Select(AppPackageIdentity.From));
        var ids = identities.Select(AppCenterCatalog.SelectionKey).ToArray();
        var packages = new List<WinGetPackage>(ids.Length);
        var validation = new List<AppInstallProgress>(ids.Length);
        var unavailableSources = new Dictionary<string, AppCatalogState>(StringComparer.Ordinal);
        foreach (var (identity, id) in identities.Zip(ids))
        {
            token.ThrowIfCancellationRequested();
            var target = AppCenterCatalog.PackageFor(id) ?? identity.AsPackage();
            var (package, state) = unavailableSources.TryGetValue(target.Source, out var failure)
                ? (null, failure) : await winGet.VerifyAppAsync(target, token);
            if (state is AppCatalogState.Offline or AppCatalogState.TimedOut or AppCatalogState.UntrustedSource or AppCatalogState.WinGetUnavailable)
                unavailableSources[target.Source] = state;
            if (state == AppCatalogState.Ready && package is not null && package.Id == target.Id && package.Source == target.Source)
            {
                packages.Add(package);
                validation.Add(new(id, AppInstallState.Waiting));
            }
            else validation.Add(new(id, AppInstallState.Failed,
                $"Catalog.{(state == AppCatalogState.Ready ? AppCatalogState.Failed : state)}"));
        }

        if (packages.Count != ids.Length) return new(validation, false, false, RevalidationFailed: true);
        if (token.IsCancellationRequested || !confirm(packages.AsReadOnly()) || token.IsCancellationRequested) return new([], false, false);
        if (!reserve(PackageChangeKind.AppInstall, AppCenterCatalog.ReceiptTarget(packages[0]), out var lease) || lease is null)
            return new([], true, false);

        using (lease)
        {
            var results = new List<AppInstallProgress>();
            var hold = false;
            var historyIncomplete = false;
            foreach (var (id, package) in ids.Zip(packages))
            {
                if (token.IsCancellationRequested || hold) break;
                var control = lease.CreateAppInstallControl(AppCenterCatalog.ReceiptTarget(package));
                ProcessRunResult? run = null;
                AppInstallState state;
                string? installedVersion = null;
                try
                {
                    var installed = await winGet.DetectAppAsync(package, token);
                    if (installed.State == EssentialState.Installed)
                    {
                        installedVersion = installed.Version;
                        state = AppInstallState.AlreadyInstalled;
                    }
                    else
                    {
                        progress(new(id, AppInstallState.Installing, "UpdateOperation.Preparing"));
                        using var cancel = token.Register(control.RequestBatchStop);
                        run = await winGet.InstallAppAsync(package,
                            (stage, percent) => progress(new(id, AppInstallState.Installing, stage, Percent: percent)), control, token);
                        var safe = !control.LaunchIntentPersisted && run is { StartFailed: true, Interrupted: false }
                            || lease.CanAdvance(run, control);
                        if (control.LaunchIntentPersisted) safe &= lease.RecordOutcome(run);
                        hold = !safe || WinGetAttemptDecision.RequiresRestart(run);
                        state = run.Interrupted ? AppInstallState.Interrupted
                            : run.HasExitCode && WinGetAttemptDecision.RequiresRestart(run) ? AppInstallState.RestartRequired
                            : hold ? AppInstallState.Interrupted
                            : run.Cancelled || token.IsCancellationRequested && run.StartFailed ? AppInstallState.Cancelled
                            : AppInstallState.Failed;
                        if (state == AppInstallState.Failed && run is { StartFailed: false, HasExitCode: true, ExitCode: 0 })
                        {
                            installed = await winGet.DetectAppAsync(package, CancellationToken.None);
                            if (installed.State == EssentialState.Installed)
                            {
                                installedVersion = installed.Version;
                                state = AppInstallState.Installed;
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    hold = control.LaunchIntentPersisted;
                    state = hold ? AppInstallState.Interrupted : AppInstallState.Cancelled;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
                {
                    hold = control.LaunchIntentPersisted;
                    state = hold ? AppInstallState.Interrupted : AppInstallState.Failed;
                }

                var entry = new AppInstallProgress(id, state,
                    run?.StartError, run?.HasExitCode == true ? run.ExitCode : null, InstalledVersion: installedVersion);
                results.Add(entry);
                progress(entry);
                try
                {
                    await history.AddAsync(new()
                    {
                        Type = HistoryType.AppInstall, Target = AppPackageIdentity.From(package).Key, Details = package.Name,
                        Status = state switch
                        {
                            AppInstallState.Installed or AppInstallState.AlreadyInstalled => HistoryStatus.Success,
                            AppInstallState.Cancelled => HistoryStatus.Cancelled,
                            AppInstallState.Interrupted or AppInstallState.RestartRequired => HistoryStatus.Interrupted,
                            _ => HistoryStatus.Failure,
                        },
                        Message = state.ToString(), ExitCode = entry.ExitCode, DurationMs = run?.DurationMs, VersionTo = installedVersion ?? "",
                    });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
                { historyIncomplete = true; }
            }

            if (!hold)
            {
                try { await lease.CompleteAsync(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { hold = true; }
            }

            foreach (var id in ids.Skip(results.Count))
            {
                var entry = new AppInstallProgress(id, hold ? AppInstallState.Waiting : AppInstallState.Cancelled);
                results.Add(entry);
                progress(entry);
            }
            if (results.Any(item => item.State != AppInstallState.Waiting)) Catalog?.InvalidateInventory();
            return new(results, hold, historyIncomplete);
        }
    }
}
