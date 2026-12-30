using System.IO;
using Microsoft.Data.Sqlite;
using WinCoreManager.Models;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Services.Functional;

public sealed record AppKit(string Name, IReadOnlyList<AppPackageIdentity> Packages)
{
    public IReadOnlyList<string> AppIds => Packages.Select(AppCenterCatalog.SelectionKey).ToArray();
}

public enum AppInstallState { Waiting, Installing, Verifying, AlreadyInstalled, Installed, Unconfirmed, Failed, Cancelled, Interrupted, RestartRequired }
public sealed record AppInstallProgress(string AppId, AppInstallState State, string? Stage = null, int? ExitCode = null, double? Percent = null, string? InstalledVersion = null, string? LogExcerpt = null);
public sealed record AppInstallReport(IReadOnlyList<AppInstallProgress> Results, bool QueueBlocked, bool HistoryIncomplete,
    bool RevalidationFailed = false);
internal sealed record AppCenterCheckProgress(int Completed, int Total, string? CurrentAppName);

/// <summary>Live control over pending items in a running App Center queue without aborting the active installer.</summary>
internal sealed class AppInstallQueueController
{
    private readonly Lock _gate = new();
    private readonly HashSet<string> _removed = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _activeOrDone = new(StringComparer.OrdinalIgnoreCase);
    private bool _cancelPending;

    internal bool TryRemovePending(string appId)
    {
        lock (_gate)
        {
            if (_activeOrDone.Contains(appId) || !_removed.Add(appId)) return false;
            return true;
        }
    }

    internal bool CancelPendingOnly()
    {
        lock (_gate)
        {
            if (_cancelPending) return false;
            _cancelPending = true;
            return true;
        }
    }

    internal bool TryBeginItem(string appId, out bool removed, out bool pendingCancelled)
    {
        lock (_gate)
        {
            removed = _removed.Contains(appId);
            pendingCancelled = !removed && _cancelPending;
            if (removed || pendingCancelled) return false;
            _activeOrDone.Add(appId);
            return true;
        }
    }

    internal bool IsRemoved(string appId) { lock (_gate) return _removed.Contains(appId); }
    internal bool HasStarted(string appId) { lock (_gate) return _activeOrDone.Contains(appId); }
    internal bool IsPendingCancelled { get { lock (_gate) return _cancelPending; } }
}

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
        ["artcraft"] = "ArtCraft.CraftLauncher",
        ["lightshot"] = "Skillbrains.Lightshot",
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
    Task<EssentialDetection> DetectCorroboratedLocalAsync(WinGetPackage package, CancellationToken token) =>
        Task.FromResult(new EssentialDetection(EssentialState.NotVerified));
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
    internal IReadOnlyList<TimeSpan> VerificationDelays { get; set; } = [TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4.5)];
    internal TimeSpan PostInstallCheckDelay { get; set; } = TimeSpan.FromMilliseconds(1500);
    internal Func<WinGetPackage, IReadOnlyList<WinGetProcessIdentity>, bool> PostInstallSurvivorCheck { get; set; } =
        (package, active) => WinGetPostInstallApp.AreRegisteredApplication(active,
            WinGetService.ReadRegisteredExecutables(package));

    internal Task<string?> CheckInstallationAsync(CancellationToken token) => winGet.CheckAppInstallationAsync(token);

    internal Task<EssentialDetection> RecheckPackageAsync(WinGetPackage package, CancellationToken token) =>
        DetectWithCorroborationAsync(package, token, afterInstall: true);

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

    internal Task<AppInstallReport> RunAsync(IEnumerable<string> selection, Func<IReadOnlyList<WinGetPackage>, bool> confirm,
        TryReserveOperation reserve, Action<AppInstallProgress> progress, CancellationToken token) =>
        RunAsync(selection, confirm, reserve, progress, token, controller: null);

    internal async Task<AppInstallReport> RunAsync(IEnumerable<string> selection, Func<IReadOnlyList<WinGetPackage>, bool> confirm,
        TryReserveOperation reserve, Action<AppInstallProgress> progress, CancellationToken token,
        AppInstallQueueController? controller)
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
            var processedCount = 0;
            var hold = false;
            var historyIncomplete = false;
            foreach (var (id, package) in ids.Zip(packages))
            {
                if (token.IsCancellationRequested || hold) break;
                if (controller is not null && !controller.TryBeginItem(id, out var removed, out var pendingCancelled))
                {
                    processedCount++;
                    if (removed) continue;
                    var cancelledItem = new AppInstallProgress(id, AppInstallState.Cancelled);
                    results.Add(cancelledItem);
                    progress(cancelledItem);
                    continue;
                }
                processedCount++;
                var control = lease.CreateAppInstallControl(AppCenterCatalog.ReceiptTarget(package));
                control.PostInstallCheckDelay = PostInstallCheckDelay;
                control.CheckPostInstallSurvivorsAsync = (active, ct) =>
                    ConfirmPostInstallSurvivorsAsync(package, active, ct);
                ProcessRunResult? run = null;
                var outcomeRecorded = false;
                AppInstallState state;
                string? installedVersion = null;
                string? failureDetail = null;
                try
                {
                    var installed = await DetectWithCorroborationAsync(package, token);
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

                        var noLaunch = !control.LaunchIntentPersisted && run is { StartFailed: true, Interrupted: false };
                        var restartRequired = WinGetAttemptDecision.RequiresRestart(run);
                        var busy = !run.StartFailed && run.HasExitCode && WingetExitCodes.InstallationInProgress(run.ExitCode);
                        var windowsCancelled = WingetExitCodes.ReportsWindowsCancellation(run);
                        var userCancelled = run.Cancelled || windowsCancelled ||
                            (!run.StartFailed && run.HasExitCode && WingetExitCodes.IsCancelled(run.ExitCode));
                        var alreadyInstalledCode = !run.StartFailed && run.HasExitCode && WingetExitCodes.IsAlreadyInstalled(run.ExitCode);

                        // If root exited 0 cleanly with only surviving non-installer app processes, check inventory
                        // before deciding to hold the queue: an opened installed app (e.g. OpenCode, Firefox) must
                        // not falsely report "Interrupted (code 0)".
                        if (!noLaunch && !restartRequired && !busy && !userCancelled &&
                            run is { StartFailed: false, HasExitCode: true, ExitCode: 0, Interrupted: false } &&
                            !lease.CanAdvance(run, control) &&
                            control is { IdentityPersisted: true, IdentityPersistenceError: null })
                        {
                            var activeDelegates = await Task.Run(control.ReadActiveDelegates);
                            if (activeDelegates.Count > 0 && !WinGetNative.WindowsInstallerBusy() &&
                                await ConfirmPostInstallSurvivorsAsync(package, activeDelegates, CancellationToken.None))
                            {
                                control.MarkConfirmedPostInstallApps(activeDelegates);
                                run = new ProcessRunResult
                                {
                                    ExitCode = run.ExitCode,
                                    HasExitCode = run.HasExitCode,
                                    StartFailed = run.StartFailed,
                                    StartError = run.StartError,
                                    StartErrorCode = run.StartErrorCode,
                                    Cancelled = run.Cancelled,
                                    Interrupted = run.Interrupted,
                                    OutputIncomplete = run.OutputIncomplete,
                                    Output = run.Output,
                                    Errors = run.Errors,
                                    DurationMs = run.DurationMs,
                                    MsiResult = run.MsiResult,
                                    RestartRequestedByInstaller = run.RestartRequestedByInstaller,
                                    InstallerFailureDetail = run.InstallerFailureDetail,
                                    Observation = new(ControlledProcessState.Exited, DelegatedProcessState.Possible, run.Observation.Contract),
                                };
                            }
                        }

                        var safe = noLaunch || lease.CanAdvance(run, control);
                        var pendingReason = restartRequired ? WinGetPendingReason.RestartRequired
                            : busy || run.Observation.ControlledProcesses == ControlledProcessState.Active ||
                              run.Observation.Delegation == DelegatedProcessState.KnownActive ? WinGetPendingReason.Active
                            : run.Interrupted ? WinGetPendingReason.Interrupted
                            : !noLaunch && !run.HasExitCode ? WinGetPendingReason.TerminationUnverified
                            : !noLaunch && (!control.IdentityPersisted || control.IdentityPersistenceError is not null)
                                ? WinGetPendingReason.ReceiptIncomplete
                            : WinGetPendingReason.Unspecified;

                        if (control.LaunchIntentPersisted) safe &= lease.RecordOutcome(run, pendingReason);
                        hold = !safe || restartRequired || busy;
                        outcomeRecorded = !hold;

                        if (run.Interrupted)
                        {
                            state = AppInstallState.Interrupted;
                        }
                        else if (restartRequired)
                        {
                            state = AppInstallState.RestartRequired;
                            failureDetail = run.HasExitCode && WingetExitCodes.RequiresReboot(run.ExitCode)
                                ? WingetExitCodes.Describe(run.ExitCode)
                                : "UpdateOperation.RecoveryInstallerRestart";
                        }
                        else if (hold)
                        {
                            state = AppInstallState.Interrupted;
                            failureDetail = WinGetAttemptDecision.RecoveryNote(pendingReason);
                        }
                        else if (userCancelled || token.IsCancellationRequested && run.StartFailed)
                        {
                            state = AppInstallState.Cancelled;
                            if (windowsCancelled) failureDetail = "UpdateOperation.WindowsCancelled";
                            else if (run.HasExitCode && WingetExitCodes.IsCancelled(run.ExitCode))
                                failureDetail = WingetExitCodes.Describe(run.ExitCode);
                        }
                        else if (alreadyInstalledCode)
                        {
                            progress(new(id, AppInstallState.Verifying, "UpdateOperation.Confirming"));
                            installed = await ConfirmInstalledAfterExitAsync(package, CancellationToken.None);
                            if (installed.State == EssentialState.Installed)
                            {
                                installedVersion = installed.Version;
                                state = AppInstallState.AlreadyInstalled;
                            }
                            else
                            {
                                state = AppInstallState.Unconfirmed;
                                failureDetail = "Functional.AppError.InventoryNotConfirmed";
                            }
                        }
                        else if (run is { StartFailed: false, HasExitCode: true, ExitCode: 0 })
                        {
                            progress(new(id, AppInstallState.Verifying, "UpdateOperation.Confirming"));
                            installed = await ConfirmInstalledAfterExitAsync(package, CancellationToken.None);
                            if (await Task.Run(control.HasActivityAtRelease))
                            {
                                var activeAfter = await Task.Run(control.ReadActiveDelegates);
                                if (installed.State == EssentialState.Installed && activeAfter.Count > 0 &&
                                    !WinGetNative.WindowsInstallerBusy() &&
                                    PostInstallSurvivorCheck(package, activeAfter))
                                {
                                    control.MarkConfirmedPostInstallApps(activeAfter);
                                    installedVersion = installed.Version;
                                    state = AppInstallState.Installed;
                                }
                                else
                                {
                                    hold = true;
                                    state = AppInstallState.Interrupted;
                                    failureDetail = WinGetAttemptDecision.RecoveryNote(WinGetPendingReason.Active);
                                    if (control.LaunchIntentPersisted) lease.RecordOutcome(run, WinGetPendingReason.Active);
                                }
                            }
                            else if (installed.State == EssentialState.Installed)
                            {
                                installedVersion = installed.Version;
                                state = AppInstallState.Installed;
                            }
                            else
                            {
                                // Process returned 0 and all observed activity ended cleanly, but inventory
                                // could not confirm installation yet. Report inconclusive without inventing
                                // failure or verified success, and do not hold the queue lock.
                                state = AppInstallState.Unconfirmed;
                                failureDetail = "Functional.AppError.InventoryNotConfirmed";
                            }
                        }
                        else
                        {
                            state = AppInstallState.Failed;
                            if (run is { StartFailed: false, HasExitCode: true })
                                failureDetail = !string.IsNullOrWhiteSpace(run.InstallerFailureDetail)
                                    ? run.InstallerFailureDetail
                                    : WingetExitCodes.Describe(run.ExitCode);
                        }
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
                    {
                        state = AppInstallState.Unconfirmed;
                        failureDetail = "Functional.AppError.InventoryNotConfirmed";
                    }
                }

                var excerpt = run is not null ? BuildSanitizedExcerpt(run) : null;
                var entry = new AppInstallProgress(id, state,
                    run?.StartError ?? failureDetail, run?.HasExitCode == true ? run.ExitCode : null,
                    InstalledVersion: installedVersion, LogExcerpt: excerpt);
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
                            AppInstallState.Interrupted or AppInstallState.RestartRequired or AppInstallState.Unconfirmed => HistoryStatus.Interrupted,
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

            foreach (var id in ids.Skip(processedCount))
            {
                if (controller?.IsRemoved(id) == true) continue;
                var remainingState = controller?.IsPendingCancelled == true || (!hold && token.IsCancellationRequested)
                    ? AppInstallState.Cancelled
                    : hold ? AppInstallState.Waiting : AppInstallState.Cancelled;
                var entry = new AppInstallProgress(id, remainingState);
                results.Add(entry);
                progress(entry);
            }
            if (results.Any(item => item.State != AppInstallState.Waiting)) Catalog?.InvalidateInventory();
            return new(results, hold, historyIncomplete);
        }
    }

    private async Task<bool> ConfirmPostInstallSurvivorsAsync(WinGetPackage package,
        IReadOnlyList<WinGetProcessIdentity> active, CancellationToken token)
    {
        if (active.Count == 0 || WinGetNative.WindowsInstallerBusy()) return false;
        if (!PostInstallSurvivorCheck(package, active)) return false;
        var detection = await DetectWithCorroborationAsync(package, token, afterInstall: true).ConfigureAwait(false);
        return detection.State == EssentialState.Installed;
    }

    private async Task<EssentialDetection> ConfirmInstalledAfterExitAsync(WinGetPackage package, CancellationToken token)
    {
        var detected = await DetectWithCorroborationAsync(package, token, afterInstall: true).ConfigureAwait(false);
        if (detected.State == EssentialState.Installed) return detected;
        foreach (var delay in VerificationDelays)
        {
            if (delay > TimeSpan.Zero)
            {
                try { await Task.Delay(delay, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
            detected = await DetectWithCorroborationAsync(package, token, afterInstall: true).ConfigureAwait(false);
            if (detected.State == EssentialState.Installed) return detected;
        }
        return detected;
    }

    private async Task<EssentialDetection> DetectWithCorroborationAsync(WinGetPackage package, CancellationToken token,
        bool afterInstall = false)
    {
        var primary = await DetectPackageAsync(package, token, afterInstall).ConfigureAwait(false);
        if (primary.State == EssentialState.Installed || CuratedAppInstallation.IsIdentity(package.Id, package.Source))
            return primary;
        var local = await winGet.DetectCorroboratedLocalAsync(package, token).ConfigureAwait(false);
        return local.State == EssentialState.Installed ? local : primary;
    }

    private static string? BuildSanitizedExcerpt(ProcessRunResult run)
    {
        var lines = run.Output.Concat(run.Errors).Append(run.StartError ?? string.Empty)
            .Select(WinGetDownloadProgress.StripControls)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !WinGetDownloadProgress.IsTransientFrame(line))
            .TakeLast(12)
            .Select(line => SanitizeLogLine(line))
            .ToArray();
        return lines.Length == 0 ? null : string.Join(Environment.NewLine, lines);
    }

    private static string SanitizeLogLine(string line)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile))
            line = line.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        return line.Length > 280 ? line[..280] : line;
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
