using System.Diagnostics;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Services;

public sealed partial class WinGetService : IAppCatalogSource
{
    private const int AppSearchLimit = 100;

    async Task<AppCatalogResult> IAppCatalogSource.QueryAsync(AppCatalogQuery query, CancellationToken token)
    {
        if (!query.IsValid) return new(AppCatalogState.InvalidQuery, []);
        if (query.Exact)
        {
            var (package, publisher, state) = await FindExactAppAsync(new(query.Text, query.Source), token).ConfigureAwait(false);
            if (package is null) return new(state, []);
            var detection = await DetectCatalogAppAsync(package, token).ConfigureAwait(false);
            return new(state, [new(package, detection, publisher)]);
        }

        var (run, searchState) = await ReadAppCatalogAsync(query.Source, token, "search",
            "--name", query.Text, "--count", (AppSearchLimit + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))
            .ConfigureAwait(false);
        if (searchState != AppCatalogState.Ready) return new(searchState, []);
        var packages = WingetTableParser.ParseAppSearch(string.Join('\n', run!.Output), query.Source, out var partial);
        if (packages.Count == 0) return new(partial ? AppCatalogState.Failed : AppCatalogState.NoResults, []);

        var (inventoryRun, inventoryState) = await ReadAppCatalogAsync(query.Source, token, "list").ConfigureAwait(false);
        var complete = inventoryState == AppCatalogState.NoResults;
        var inventory = inventoryState == AppCatalogState.Ready
            ? WingetTableParser.ParseAppInventory(string.Join('\n', inventoryRun!.Output), query.Source, out complete) : null;
        complete &= inventoryRun is { OutputIncomplete: false };
        var entries = packages.Take(AppSearchLimit).Select(package => new AppCatalogEntry(package,
            inventory?.GetValueOrDefault(package.Id) ?? new EssentialDetection(complete ? EssentialState.NotInstalled : EssentialState.NotVerified)))
            .ToArray();
        return new(AppCatalogState.Ready, entries, packages.Count > AppSearchLimit, partial);
    }

    async Task<AppCatalogDetail> IAppCatalogSource.ReadDetailAsync(AppPackageIdentity identity, CancellationToken token)
    {
        var (package, publisher, state) = await FindExactAppAsync(identity, token).ConfigureAwait(false);
        return new(publisher, state, package?.AvailableVersion);
    }

    async Task<(WinGetPackage? Package, AppCatalogState State)> IAppWinGet.VerifyAppAsync(WinGetPackage package, CancellationToken token)
    {
        var (verified, _, state) = await FindExactAppAsync(AppPackageIdentity.From(package), token).ConfigureAwait(false);
        return (verified, state);
    }

    private async Task<(WinGetPackage? Package, string? Publisher, AppCatalogState State)> FindExactAppAsync(
        AppPackageIdentity identity, CancellationToken token)
    {
        if (!AppPackageIdentity.IsValid(identity.Id, identity.Source)) return (null, null, AppCatalogState.InvalidQuery);
        var (run, state) = await ReadAppCatalogAsync(identity.Source, token, "show", "--id", identity.Id, "--exact")
            .ConfigureAwait(false);
        if (state != AppCatalogState.Ready) return (null, null, state);
        return WingetTableParser.ReadExactApp(string.Join('\n', run!.Output), identity) is { } app
            ? (app.Package, app.Publisher, AppCatalogState.Ready) : (null, null, AppCatalogState.Failed);
    }

    private async Task<(ProcessRunResult? Run, AppCatalogState State)> ReadAppCatalogAsync(string source, CancellationToken token,
        params string[] args)
    {
        if (!WinGetTrust.IsAllowedSource(source)) return (null, AppCatalogState.UntrustedSource);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            var path = await GetExecutableForCurrentSessionAsync(deadline.Token).ConfigureAwait(false);
            if (path is null) return (null, AppCatalogState.WinGetUnavailable);
            var start = WinGetTrust.StartInfo(path, [..args, "--source", source, "--disable-interactivity", "--accept-source-agreements"]);
            var run = await RunScopedAsync(start, source, null, deadline.Token, null, false).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested) return (run, AppCatalogState.TimedOut);
            if (run.StartFailed && run.StartError == LocalizationService.Source("UpdateOperation.UntrustedSource"))
                return (null, AppCatalogState.UntrustedSource);
            if (run.StartFailed && run.StartError == LocalizationService.Source("UpdateOperation.StandardUserContextUnavailable"))
                return (null, AppCatalogState.WinGetUserContextUnavailable);
            if (run.StartFailed && run.StartError == LocalizationService.Source("UpdateOperation.UntrustedAppInstaller"))
                return (null, AppCatalogState.WinGetUnavailable);
            if (run.StartFailed || run.Cancelled || run.Interrupted || !run.HasExitCode)
                return (run, AppCatalogState.Failed);
            if (FindSourceWarning(run) is not null || IsCatalogNetworkError(run.ExitCode))
                return (run, AppCatalogState.Offline);
            return (run, run.ExitCode == 0 ? AppCatalogState.Ready
                : (uint)run.ExitCode == 0x8A150014 ? AppCatalogState.NoResults : AppCatalogState.Failed);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return (null, AppCatalogState.TimedOut); }
    }

    internal static bool IsCatalogNetworkError(int code) => (uint)code is
        0x80072EE2 or // timeout
        0x80072EE7 or // name resolution
        0x80072EFD or 0x80072EFE or 0x80072EFF or // connection
        0x800704CF or 0x800704C6 or 0x800704D0; // network availability
}
