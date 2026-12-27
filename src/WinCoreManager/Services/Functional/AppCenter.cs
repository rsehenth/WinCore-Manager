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
internal sealed record AppCenterCheckProgress(int Completed, int Total, string? CurrentAppName);

internal static class AppCenterCatalog
{
    private static readonly Dictionary<string, string> Packages = new(StringComparer.Ordinal)
    {
        // Cada ID foi confirmado com `winget search --id <ID> --exact --source winget`.
        ["chrome"] = "Google.Chrome",
        ["firefox"] = "Mozilla.Firefox",
        ["brave"] = "Brave.Brave",
        ["edge"] = "Microsoft.Edge",
        ["vivaldi"] = "Vivaldi.Vivaldi",
        ["opera"] = "Opera.Opera",
        ["opera-gx"] = "Opera.OperaGX",
        ["librewolf"] = "LibreWolf.LibreWolf",
        ["zen"] = "Zen-Team.Zen-Browser",
        ["tor-browser"] = "TorProject.TorBrowser",
        ["discord"] = "Discord.Discord",
        ["telegram"] = "Telegram.TelegramDesktop",
        ["signal"] = "OpenWhisperSystems.Signal",
        ["slack"] = "SlackTechnologies.Slack",
        ["teams"] = "Microsoft.Teams",
        ["zoom"] = "Zoom.Zoom",
        ["thunderbird"] = "Mozilla.Thunderbird",
        ["viber"] = "Rakuten.Viber",
        ["teamspeak"] = "TeamSpeakSystems.TeamSpeakClient",
        ["obs"] = "OBSProject.OBSStudio",
        ["mediahuman"] = "MediaHuman.YouTubeToMP3Converter",
        ["inkscape"] = "Inkscape.Inkscape",
        ["steam"] = "Valve.Steam",
        ["battlenet"] = "Blizzard.BattleNet",
        ["epic"] = "EpicGames.EpicGamesLauncher",
        ["gog"] = "GOG.Galaxy",
        ["ubisoft"] = "Ubisoft.Connect",
        ["ea"] = "ElectronicArts.EADesktop",
        ["uv"] = "astral-sh.uv",
        ["github-cli"] = "GitHub.cli",
        // The app. Google.AntigravityIDE and Google.AntigravityCLI are other products.
        ["antigravity"] = "Google.Antigravity",
        ["skills-manager"] = "xingkongliang.SkillsManager",
        ["notepad-plus-plus"] = "Notepad++.Notepad++",
        ["vscodium"] = "VSCodium.VSCodium",
        ["postman"] = "Postman.Postman",
        ["virtualbox"] = "Oracle.VirtualBox",
        ["rufus"] = "Rufus.Rufus",
        ["ventoy"] = "Ventoy.Ventoy",
        ["7zip"] = "7zip.7zip",
        ["peazip"] = "Giorgiotani.Peazip",
        ["adwcleaner"] = "Malwarebytes.AdwCleaner",
        ["xna"] = "Microsoft.XNARedist",
        ["webview2"] = "Microsoft.EdgeWebView2Runtime",
        ["aspnet10"] = "Microsoft.DotNet.AspNetCore.10",
        ["desktop8"] = "Microsoft.DotNet.DesktopRuntime.8",
        ["desktop10"] = "Microsoft.DotNet.DesktopRuntime.10",
        ["desktop11"] = "Microsoft.DotNet.DesktopRuntime.11",
        ["directx"] = "Microsoft.DirectX",
        ["klite"] = "CodecGuide.K-LiteCodecPack.Mega",
        ["winrar"] = "RARLab.WinRAR",
        ["docker"] = "Docker.DockerDesktop",
        ["openbot"] = "SynthetifyLabs.OpenBot",
        ["windirstat"] = "WinDirStat.WinDirStat",
        ["argus"] = "Ray-lea.Argus",
        ["nodejs"] = "OpenJS.NodeJS.LTS",
        ["git"] = "Git.Git",
        ["vscode"] = "Microsoft.VisualStudioCode",
        ["python"] = "Python.Python.3.13",
        ["java"] = "Oracle.JavaRuntimeEnvironment",
        ["kiro"] = "Amazon.Kiro",
        ["opencode"] = "Anomaly.OpenCode.Desktop",
        ["qoder"] = "Alibaba.Qoder",
        ["commandcode"] = "CommandCode.CommandCodeDesktop",
        ["artcraft"] = "ArtCraft.ArtCraft",
        ["recordly"] = "Webadderall.Recordly",
        ["arroxy"] = "AntonioOrionus.Arroxy",
        ["misterdownload"] = "AhmedNefzaoui.MisterDownloadManager",
        ["stirling"] = CuratedAppInstallation.StirlingId,
        ["youtube-dl"] = "youtube-dl.youtube-dl",
        ["kodi"] = "XBMCFoundation.Kodi",
        ["libreoffice"] = "TheDocumentFoundation.LibreOffice",
        ["cpuz"] = "CPUID.CPU-Z",
        ["appflowy"] = "AppFlowy.AppFlowy",
        ["affine"] = "ToEverything.AFFiNE",
    };

    private const string LegacyVcId = "Microsoft.VCRedist.2015+.x64";
    private static WinGetPackage LegacyVc() => new() { Id = LegacyVcId, Name = "Microsoft Visual C++ Redistributable", Source = "winget" };

    internal const string TraceDrawStoreId = "9P50L12VHF33";
    internal static WinGetPackage? PackageFor(string id) => id switch
    {
        "framework35" when CuratedAppInstallation.FeatureSupported => CuratedAppInstallation.Feature(),
        "whatsapp" => new() { Id = "9NKSQGP7F2NH", Name = "WhatsApp", Source = "msstore" },
        "xbox" => new() { Id = "9MV0B5HZVK9Z", Name = "Xbox", Source = "msstore" },
        "tracedraw" => new() { Id = TraceDrawStoreId, Name = "TraceDraw", Source = "msstore" },
        _ => Packages.TryGetValue(id, out var package)
            ? new() { Id = package, Name = EssentialAppCatalog.Apps.Single(a => a.Id == id).ProductName, Source = "winget" }
            : null,
    };

    internal const int SelectionLimit = 32;

    internal static string? RecommendedKey(string id, string source) =>
        (id, source) is (CuratedAppInstallation.FeatureId, CuratedAppInstallation.FeatureSource) ? "framework35"
        : (id, source) is (CuratedAppInstallation.StirlingId, CuratedAppInstallation.OfficialSource) ? "stirling"
        : source == "msstore" && id.Equals("9NKSQGP7F2NH", StringComparison.OrdinalIgnoreCase) ? "whatsapp"
        : source == "msstore" && id.Equals("9MV0B5HZVK9Z", StringComparison.OrdinalIgnoreCase) ? "xbox"
        : source == "msstore" && id.Equals(TraceDrawStoreId, StringComparison.OrdinalIgnoreCase) ? "tracedraw"
        : source == "winget" ? Packages.FirstOrDefault(pair => pair.Value.Equals(id, StringComparison.OrdinalIgnoreCase)).Key : null;

    /// <summary>The project of this app publishes an installer without a digital signature, whatever route asked for it.</summary>
    internal static bool HasUnsignedInstaller(string id, string source) => RecommendedKey(id, source) is { } key &&
        EssentialAppCatalog.Apps.Any(app => app.Id == key && app.UnsignedInstaller);

    internal static string SelectionKey(AppPackageIdentity identity) => RecommendedKey(identity.Id, identity.Source) ?? identity.Key;

    internal static WinGetPackage? PackageByIdentity(string? receiptTarget) => receiptTarget == LegacyVcId ? LegacyVc() : AppPackageIdentity.Parse(receiptTarget)?.AsPackage()
        ?? Packages.Where(pair => pair.Value == receiptTarget).Select(pair => PackageFor(pair.Key)).SingleOrDefault();

    internal static WinGetPackage? PackageForSelection(string key) => PackageFor(key) ??
        (key == "framework35" ? CuratedAppInstallation.Feature() : key == "vc-redist" ? LegacyVc() : AppPackageIdentity.Parse(key)?.AsPackage());

    internal static string ReceiptTarget(WinGetPackage package) => package.Source == "winget" && RecommendedKey(package.Id, package.Source) is not null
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
        .Select(id => id is not null && PackageForSelection(id) is { } package ? AppPackageIdentity.From(package)
            : throw new ArgumentException("Invalid legacy app selection.", nameof(ids))));
}

internal interface IAppWinGet
{
    Task<EssentialDetection> DetectAppAsync(string id, CancellationToken token);
    Task<IReadOnlyDictionary<AppPackageIdentity, EssentialDetection>?> ReadRecommendedInventoryAsync(
        IReadOnlyList<WinGetPackage> packages, bool catalogAvailable, CancellationToken token) =>
        Task.FromResult<IReadOnlyDictionary<AppPackageIdentity, EssentialDetection>?>(null);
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

internal sealed class AppCenter(IAppWinGet winGet, IHistoryService history, ICuratedAppInstallation? curated = null)
{
    internal AppCatalog? Catalog { get; } = winGet is IAppCatalogSource source ? new(source) : null;

    internal Task<string?> CheckInstallationAsync(CancellationToken token) => winGet.CheckAppInstallationAsync(token);

    internal bool CanInstallWithoutWinGet(WinGetPackage package) => curated?.CanUse(package) == true ||
        package.Id == CuratedAppInstallation.StirlingId && package.Source == "winget" &&
        curated?.CanUse(CuratedAppInstallation.OfficialStirling()) == true;

    internal Task<IReadOnlyList<HistoryRecord>> HistoryAsync() => history.QueryAsync(new() { Type = HistoryType.AppInstall });

    internal async Task<IReadOnlyDictionary<string, EssentialDetection>> DetectAsync(CancellationToken token,
        IProgress<AppCenterCheckProgress>? progress = null, bool catalogAvailable = true)
    {
        var apps = EssentialAppCatalog.Apps.Where(app => AppCenterCatalog.PackageFor(app.Id) is not null).ToArray();
        var result = new Dictionary<string, EssentialDetection>();
        var completed = 0;
        progress?.Report(new(completed, apps.Length, null));
        var inventory = await winGet.ReadRecommendedInventoryAsync(
            apps.Select(app => AppCenterCatalog.PackageFor(app.Id)!).ToArray(), catalogAvailable, token);
        foreach (var app in apps)
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new(completed, apps.Length, app.Name));
            var package = AppCenterCatalog.PackageFor(app.Id)!;
            result[app.Id] = inventory?.GetValueOrDefault(AppPackageIdentity.From(package))
                ?? (catalogAvailable || CuratedAppInstallation.IsIdentity(package.Id, package.Source)
                    ? await DetectPackageAsync(package, token) : new(EssentialState.NotVerified));
            completed++;
            progress?.Report(new(completed, apps.Length, null));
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
            var target = AppCenterCatalog.PackageForSelection(id) ?? identity.AsPackage();
            var (package, state) = !CanInstallWithoutWinGet(target) && unavailableSources.TryGetValue(target.Source, out var failure)
                ? (null, failure) : await VerifyPackageAsync(target, token);
            if (state is AppCatalogState.Offline or AppCatalogState.TimedOut or AppCatalogState.UntrustedSource or AppCatalogState.WinGetUnavailable)
                unavailableSources[target.Source] = state;
            if (state == AppCatalogState.Ready && package is not null && package.Id == target.Id &&
                (package.Source == target.Source || (package.Id, package.Source) is
                    (CuratedAppInstallation.StirlingId, CuratedAppInstallation.OfficialSource)))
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
                var outcomeRecorded = false;
                AppInstallState state;
                string? installedVersion = null;
                string? failureDetail = null;
                try
                {
                    var installed = await DetectPackageAsync(package, token);
                    if (installed.State == EssentialState.Installed)
                    {
                        installedVersion = installed.Version;
                        state = AppInstallState.AlreadyInstalled;
                    }
                    else
                    {
                        progress(new(id, AppInstallState.Installing, "UpdateOperation.Preparing"));
                        using var cancel = token.Register(control.RequestBatchStop);
                        run = await InstallPackageAsync(package,
                            (stage, percent) => progress(new(id, AppInstallState.Installing, stage, Percent: percent)), control, token);
                        var safe = !control.LaunchIntentPersisted && run is { StartFailed: true, Interrupted: false }
                            || lease.CanAdvance(run, control);
                        if (control.LaunchIntentPersisted) safe &= lease.RecordOutcome(run);
                        hold = !safe || WinGetAttemptDecision.RequiresRestart(run);
                        outcomeRecorded = !hold;
                        state = run.Interrupted ? AppInstallState.Interrupted
                            : run.HasExitCode && WinGetAttemptDecision.RequiresRestart(run) ? AppInstallState.RestartRequired
                            : hold ? AppInstallState.Interrupted
                            : run.Cancelled || token.IsCancellationRequested && run.StartFailed ? AppInstallState.Cancelled
                            : AppInstallState.Failed;
                        if (state == AppInstallState.Failed && run is { StartFailed: false, HasExitCode: true, ExitCode: 0 })
                        {
                            installed = await DetectPackageAsync(package, CancellationToken.None, afterInstall: true);
                            if (await Task.Run(control.HasActivityAtRelease))
                            {
                                hold = true;
                                state = AppInstallState.Interrupted;
                                if (control.LaunchIntentPersisted) lease.RecordOutcome(run, WinGetPendingReason.Active);
                            }
                            else if (installed.State == EssentialState.Installed)
                            {
                                installedVersion = installed.Version;
                                state = AppInstallState.Installed;
                            }
                            else failureDetail = "Functional.AppError.InventoryNotConfirmed";
                        }
                        else if (state == AppInstallState.Failed && run is { StartFailed: false, HasExitCode: true })
                            failureDetail = WingetExitCodes.Describe(run.ExitCode);
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    hold = control.LaunchIntentPersisted && !outcomeRecorded;
                    state = hold ? AppInstallState.Interrupted : AppInstallState.Cancelled;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
                {
                    hold = control.LaunchIntentPersisted && !outcomeRecorded;
                    state = hold ? AppInstallState.Interrupted : AppInstallState.Failed;
                    if (outcomeRecorded && run is { StartFailed: false, HasExitCode: true, ExitCode: 0 })
                        failureDetail = "Functional.AppError.InventoryNotConfirmed";
                }

                var entry = new AppInstallProgress(id, state,
                    run?.StartError ?? failureDetail, run?.HasExitCode == true ? run.ExitCode : null, InstalledVersion: installedVersion);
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

                if (!hold && control.LaunchIntentPersisted && run is not null && await Task.Run(control.HasActivityAtRelease))
                {
                    hold = true;
                    lease.RecordOutcome(run, WinGetPendingReason.Active);
                }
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

    // App Hangar's serial queue stays shared for every source. The WinGet path retains source verification
    // and installer supervision. Direct providers can only handle their own curated identities.
    private async Task<(WinGetPackage?, AppCatalogState)> VerifyPackageAsync(WinGetPackage target, CancellationToken token)
    {
        if (CuratedAppInstallation.IsIdentity(target.Id, target.Source))
        {
            var known = target.Source == CuratedAppInstallation.FeatureSource
                ? CuratedAppInstallation.Feature() : CuratedAppInstallation.OfficialStirling();
            return curated?.CanUse(known) == true ? (known, AppCatalogState.Ready) : (null, AppCatalogState.NoResults);
        }
        if (target.Source == "winget" && target.Id == CuratedAppInstallation.StirlingId &&
            curated?.CanUse(CuratedAppInstallation.OfficialStirling()) == true &&
            await winGet.CheckAppInstallationAsync(token) is not null)
            return (CuratedAppInstallation.OfficialStirling(), AppCatalogState.Ready);
        var verified = await winGet.VerifyAppAsync(target, token);
        if (verified.State != AppCatalogState.Ready && target.Source == "winget" && target.Id == CuratedAppInstallation.StirlingId &&
            curated?.CanUse(CuratedAppInstallation.OfficialStirling()) == true)
            return (CuratedAppInstallation.OfficialStirling(), AppCatalogState.Ready);
        return verified;
    }

    private Task<EssentialDetection> DetectPackageAsync(WinGetPackage package, CancellationToken token, bool afterInstall = false) =>
        CuratedAppInstallation.IsIdentity(package.Id, package.Source)
            ? (afterInstall ? curated?.VerifyInstalledAsync(package, token) : curated?.DetectAsync(package, token))
                ?? Task.FromResult(new EssentialDetection(EssentialState.NotVerified))
            : winGet.DetectAppAsync(package, token);

    private Task<ProcessRunResult> InstallPackageAsync(WinGetPackage package, Action<string, double?> stage,
        WinGetProcessControl control, CancellationToken token) =>
        CuratedAppInstallation.IsIdentity(package.Id, package.Source)
            ? curated?.InstallAsync(package, stage, control, token) ?? Task.FromResult(new ProcessRunResult
                { StartFailed = true, HasExitCode = false, StartError = "AppUnavailable" })
            : winGet.InstallAppAsync(package, stage, control, token);
}
