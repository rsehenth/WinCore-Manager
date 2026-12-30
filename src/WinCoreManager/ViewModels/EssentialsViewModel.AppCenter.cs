using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Notifications;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.ViewModels;

public enum AppCenterCheckStage { Idle, Availability, Icons, LocalInventory, Catalog, Completed, Cancelled, Failed, Partial }

public partial class EssentialsViewModel : IModuleActivitySource
{
    private AppCenter? _appCenter;
    private AppKitStore? _kits;
    private AppCenterIcons? _icons;
    private readonly Services.Sounds.ISoundService? _sounds;
    private Task? _iconRefresh;
    private readonly Stopwatch _checkClock = new();
    private readonly SemaphoreSlim _checkGate = new(1, 1);
    private long _checkGeneration;
    private DispatcherTimer? _checkTimer;
    private readonly IProgramInventoryService? _inventory;
    private readonly SemaphoreSlim _iconInventoryGate = new(1, 1);
    private IReadOnlyList<InstalledProgram>? _iconInventory;
    private DateTimeOffset _iconInventoryReadAt;
    internal TryReserveOperation? TryReservePackageChange { get; set; }
    internal WindowsServicingGate? ServicingGate { get; set; }
    internal WinGetPreparer? WinGetPreparer { get; set; }
    internal WinGetInterruptionStore? QueueStore { get; set; }
    internal UpdatesViewModel? RecoveryHost { get; private set; }
    internal AppCenter? AppCenterService => _appCenter;
    private AppInstallQueueController? _activeQueueController;
    private bool _queueRestoredLoaded;
    private bool _queueRestoredFromDisk;
    private bool _hadRecoveryBefore;
    private CancellationTokenSource? _winGetCancellation;
    private bool _retryWinGet;
    private WinGetComponentProgress? _winGetStep;
    private WinGetComponentOutcome? _winGetProblem;

    internal void AttachPackageRecovery(UpdatesViewModel updates)
    {
        if (ReferenceEquals(RecoveryHost, updates)) return;
        RecoveryHost = updates;
        _hadRecoveryBefore = updates.HasInterruptedUpdate;
        updates.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(UpdatesViewModel.HasInterruptedUpdate)
                or nameof(UpdatesViewModel.IsCheckingInterruption)
                or nameof(UpdatesViewModel.InterruptionTarget)
                or nameof(UpdatesViewModel.InterruptionState)
                or nameof(UpdatesViewModel.InterruptionNote)
                or nameof(UpdatesViewModel.InterruptionDetails)
                or nameof(UpdatesViewModel.RecoveryHeading)
                or nameof(UpdatesViewModel.RecoveryFeedback)
                or nameof(UpdatesViewModel.RecoveryActionStatus)
                or nameof(UpdatesViewModel.RecoveryCompletion)
                or nameof(UpdatesViewModel.ShowInterruptionReview)
                or nameof(UpdatesViewModel.IsWarningDismissalAvailable)
                or nameof(UpdatesViewModel.WarningDismissalGuidance)
                or nameof(UpdatesViewModel.BlocksPackageChanges))
            {
                if (e.PropertyName == nameof(UpdatesViewModel.HasInterruptedUpdate))
                {
                    var nowBlocked = updates.HasInterruptedUpdate;
                    if (_hadRecoveryBefore && !nowBlocked && LastInstallReport is { QueueBlocked: true })
                    {
                        LastInstallReport = LastInstallReport with { QueueBlocked = false };
                        PersistCurrentQueue();
                    }
                    _hadRecoveryBefore = nowBlocked;
                }
                AppHub?.UpdateAvailability();
            }
        };
    }

    /// <summary>Step of the automatic preparation of WinGet; null while it is not running.</summary>
    internal WinGetComponentProgress? WinGetStep { get => _winGetStep; private set => SetProperty(ref _winGetStep, value); }
    internal WinGetComponentOutcome? WinGetProblem { get => _winGetProblem; private set => SetProperty(ref _winGetProblem, value); }
    private IReadOnlyDictionary<string, EssentialDetection> _catalogStates = new Dictionary<string, EssentialDetection>();
    internal Func<bool>? AppChangesBlocked { get; set; }
    internal Func<bool>? HasPackageRecovery { get; set; }
    internal Action? OpenAppPackageRecovery { get; set; }
    public AppHubPresentation? AppHub { get; }
    internal AppCatalog? Catalog => _appCenter?.Catalog;
    public bool CanUseAppCenter => _appCenter is not null;
    public Func<IReadOnlyList<WinGetPackage>, bool>? ConfirmInstallation { get; set; }
    internal bool IsInstallationAvailable(WinGetPackage? package) => package is not null &&
        (InstallationAvailabilityReason is null || _appCenter?.CanInstallWithoutWinGet(package) == true);

    [ObservableProperty] private IReadOnlyList<string> _selectedAppIds = [];
    [ObservableProperty] private IReadOnlyList<AppInstallProgress> _installationProgress = [];
    [ObservableProperty] private IReadOnlyList<HistoryRecord> _appInstallationHistory = [];
    [ObservableProperty] private IReadOnlyList<AppKit> _appKits = [];
    [ObservableProperty] private AppInstallReport? _lastInstallReport;
    [ObservableProperty] private string? _appCenterError;
    [ObservableProperty] private string? _installationAvailabilityReason;
    [ObservableProperty] private bool _pendingQueueCancelled;
    [ObservableProperty] private bool _isRecheckingQueueItem;
    [ObservableProperty] private bool _hasRestoredQueue;
    public Func<int, bool>? ConfirmCancelPending { get; set; }
    [ObservableProperty] private bool _appCenterAvailabilityChecked;
    [ObservableProperty] private bool _appCenterChecked;
    [ObservableProperty] private AppCenterCheckStage _appCenterCheckStage;
    [ObservableProperty] private int _appCenterCheckCompleted;
    [ObservableProperty] private int _appCenterCheckTotal;
    [ObservableProperty] private string? _appCenterCheckCurrent;
    [ObservableProperty] private long _appCenterCheckElapsedSeconds;
    [ObservableProperty] private int _appCenterCheckVerified;
    [ObservableProperty] private int _appCenterCheckInstalled;
    [ObservableProperty] private int _appCenterCheckNotInstalled;
    [ObservableProperty] private int _appCenterCheckNotVerified;

    internal EssentialsViewModel(IEssentialNavigation navigation, IEssentialInstallationService installation,
        AppCenter appCenter, AppKitStore kits, AppCenterIcons icons, IProgramInventoryService? inventory = null,
        Services.Sounds.ISoundService? sounds = null) : this(navigation, installation)
    {
        _appCenter = appCenter;
        _kits = kits;
        _icons = icons;
        _inventory = inventory;
        _sounds = sounds;
        AppHub = new(this);
    }

    public bool IsAppSelected(string id) => SelectedAppIds.Contains(id, StringComparer.OrdinalIgnoreCase);

    public void SetAppSelected(string id, bool selected)
    {
        if (AppCenterCatalog.PackageForSelection(id) is null || InstallSelectedAppsCommand.IsRunning || IsAppSelected(id) == selected) return;
        if (selected && DetectionFor(id).State == EssentialState.Installed) return;
        if (selected && SelectedAppIds.Count >= AppCenterCatalog.SelectionLimit)
        {
            AppCenterError = "SelectionLimit";
            return;
        }

        AppCenterError = null;
        SelectedAppIds = Array.AsReadOnly(SelectedAppIds.Where(value => !value.Equals(id, StringComparison.OrdinalIgnoreCase))
            .Concat(selected ? [id] : []).ToArray());
    }

    public void SelectAppKit(AppKit kit)
    {
        if (!InstallSelectedAppsCommand.IsRunning)
        {
            AppCenterError = null;
            SelectedAppIds = Array.AsReadOnly(AppCenterCatalog.ValidateKitPackages(kit.Packages)
                .Select(AppCenterCatalog.SelectionKey)
                .Where(id => DetectionFor(id).State != EssentialState.Installed).ToArray());
        }
    }

    // Cadeia de resolução do catálogo, na ordem: 1. ícone real da instalação identificada
    // (nome exato e único); 2. recurso oficial incorporado e autorizado; 3. cache local
    // validado — os ícones remotos entram pelo Atualizar e depois vivem nesse cache.
    public async Task<BitmapSource?> LoadAppIconAsync(string id, CancellationToken token)
    {
        // As seis imagens foram escolhidas pelo proprietário para estes cartões.
        if (id is "opera-gx" or "rufus" or "ventoy" or "opera" or "uv" or "vc-aio" or "klite" or "framework35" or "soulseek" &&
            EssentialApp.BundledArt(id) is { } chosen) return chosen;
        if (EssentialAppCatalog.Apps.FirstOrDefault(app => app.Id == id) is { } app &&
            await LoadRecommendedInstalledIconAsync(app.ProductName, token).ConfigureAwait(false) is { } installed) return installed;
        if (EssentialApp.BundledArt(id) is { } art) return art;
        return _icons is not null ? await _icons.ReadOfflineAsync(id, token).ConfigureAwait(false) : null;
    }

    private async Task<BitmapSource?> LoadRecommendedInstalledIconAsync(string name, CancellationToken token)
    {
        if (_inventory is null) return null;
        IReadOnlyList<InstalledProgram> programs;
        await _iconInventoryGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_iconInventory is null || DateTimeOffset.UtcNow - _iconInventoryReadAt >= TimeSpan.FromMinutes(5))
            {
                _iconInventory = await _inventory.GetInstalledProgramsAsync(token).ConfigureAwait(false);
                _iconInventoryReadAt = DateTimeOffset.UtcNow;
            }
            programs = _iconInventory;
        }
        finally { _iconInventoryGate.Release(); }
        var match = ExactIconMatch(name, programs);
        return match is null ? null : await ProgramIconService.ForProgramAsync(match, token).ConfigureAwait(false);
    }

    internal static InstalledProgram? ExactIconMatch(string name, IReadOnlyList<InstalledProgram> programs)
    {
        var matches = programs.Where(program => string.Equals(program.Name, name, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal Task<BitmapSource?> LoadInstalledAppIconAsync(string name, CancellationToken token) =>
        ProgramIconService.ForInstalledNameAsync(name, _inventory, token);

    // Abrir a Central carrega disponibilidade, histórico e kits; detectar instalados só a pedido.
    [RelayCommand]
    private async Task OpenAppCenterAsync()
    {
        if (RefreshAppCenterCommand.IsRunning) return;
        var generation = _checkGeneration;
        AppCenterError = null;
        await _checkGate.WaitAsync();
        try
        {
            if (generation == _checkGeneration) await LoadAppCenterContextAsync(generation, CancellationToken.None);
        }
        catch (Exception ex) when (AppCenterFailure(ex))
        {
            DiagnosticTrace.Operation("app-center.context", ex, "previous context retained");
            if (generation == _checkGeneration) AppCenterError = "RefreshFailed";
        }
        finally { _checkGate.Release(); }
    }

    private async Task LoadAppCenterContextAsync(long generation, CancellationToken token)
    {
        if (_appCenter is not { } center || _kits is not { } store) return;
        // Installing WinGet can take minutes; history and kits do not wait for it.
        await Task.WhenAll(ReadAvailabilityAsync(), ReadHistoryAndKitsAsync());

        async Task ReadAvailabilityAsync()
        {
            if (WinGetPreparer is { } preparer) await PrepareWinGetAsync(preparer, token);
            var reason = await center.CheckInstallationAsync(token);
            token.ThrowIfCancellationRequested();
            if (generation != _checkGeneration) return;
            InstallationAvailabilityReason = reason;
            AppCenterAvailabilityChecked = true;
        }

        async Task ReadHistoryAndKitsAsync()
        {
            var history = await center.HistoryAsync();
            var kits = await Task.Run(store.Read, token);
            token.ThrowIfCancellationRequested();
            if (generation != _checkGeneration) return;
            AppInstallationHistory = history;
            AppKits = kits;
            await RestoreSavedQueueIfNeededAsync(center, token);
        }
    }

    private async Task PrepareWinGetAsync(WinGetPreparer preparer, CancellationToken token)
    {
        var retry = _retryWinGet;
        _retryWinGet = false;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        _winGetCancellation = cancellation;
        var attempted = false;
        try
        {
            WinGetProblem = preparer.ProblemFor(await preparer.EnsureAsync(step =>
            {
                attempted = true;
                WinGetStep = step;
            }, cancellation.Token, retry));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            // Only the preparation was canceled; the page goes on with the WinGet that Windows has.
            WinGetProblem = preparer.ProblemFor(null);
        }
        finally
        {
            _winGetCancellation = null;
            WinGetStep = null;
        }
        if (attempted) AppHub?.RefreshSearchInventory();
    }

    internal void CancelWinGetPreparation() => _winGetCancellation?.Cancel();

    /// <summary>The next check tries again at once instead of waiting for the interval.</summary>
    internal void RequestWinGetRetry() => _retryWinGet = InstallationAvailabilityReason is not null;

    internal async Task RetryWinGetAsync()
    {
        if (OpenAppCenterCommand.IsRunning || RefreshAppCenterCommand.IsRunning) return;
        _retryWinGet = true;
        await OpenAppCenterCommand.ExecuteAsync(null);
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task RefreshAppCenterAsync(CancellationToken token)
    {
        if (_appCenter is null || _kits is null) return;
        var generation = ++_checkGeneration;
        AppCenterError = null;
        StartCheck();
        // Deixe o primeiro estado chegar à tela antes de qualquer espera do inventário.
        await Dispatcher.Yield(DispatcherPriority.Background);
        var entered = false;
        try
        {
            await _checkGate.WaitAsync(token);
            entered = true;
            if (generation != _checkGeneration) return;
            try { await LoadAppCenterContextAsync(generation, token); }
            catch (Exception ex) when (AppCenterFailure(ex))
            {
                DiagnosticTrace.Operation("app-center.context", ex, "inventory continuing");
            }
            token.ThrowIfCancellationRequested();
            if (generation != _checkGeneration) return;
            SetCheckStage(AppCenterCheckStage.LocalInventory);
            var local = ReadLocalInventoryAsync(token);
            var catalog = _appCenter.DetectAsync(token, new Progress<AppCenterCheckProgress>(progress =>
            {
                if (generation != _checkGeneration || token.IsCancellationRequested || !local.IsCompleted ||
                    AppCenterCheckStage is not (AppCenterCheckStage.LocalInventory or AppCenterCheckStage.Catalog)) return;
                if (progress.CurrentAppName is not null && AppCenterCheckStage != AppCenterCheckStage.Catalog)
                    SetCheckStage(AppCenterCheckStage.Catalog);
                OnCheckProgress(progress);
            }));
            await Task.WhenAll(local, catalog);
            token.ThrowIfCancellationRequested();
            if (generation != _checkGeneration) return;
            _states = await local;
            _catalogStates = (await catalog).ToDictionary(row => row.Key, row =>
            {
                // The Windows runtime probe identifies the exact framework and major version.
                var native = _states.GetValueOrDefault(row.Key);
                return row.Key is ("desktop8" or "desktop10" or "desktop11") && native?.State == EssentialState.Installed
                    ? native : row.Value;
            });
            Catalog?.InvalidateInventory();
            AppCenterChecked = true;
            CompleteCheck();
            UpdateResults();
            PruneInstalledSelection();
            AppHub?.RefreshSearchInventory();
            Notifications?.Publish(ModuleNotificationFactory.ForAppCenterCheck(
                $"appcenter:check:{generation}:{Guid.NewGuid():N}",
                AppCenterCheckStage, AppCenterCheckInstalled, AppCenterCheckVerified, AppCenterCheckNotVerified));
            if (_icons is { } icons && _iconRefresh is not { IsCompleted: false })
                _iconRefresh = RefreshOfficialIconsAsync(icons);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (generation == _checkGeneration)
            {
                CancelCheck();
                Notifications?.Publish(ModuleNotificationFactory.ForAppCenterCheck(
                    $"appcenter:check:{generation}:{Guid.NewGuid():N}",
                    AppCenterCheckStage.Cancelled, 0, 0, 0));
            }
        }
        catch (Exception ex) when (AppCenterFailure(ex))
        {
            DiagnosticTrace.Operation("app-center.inventory", ex, "refresh failed");
            if (generation == _checkGeneration)
            {
                FailCheck();
                AppCenterError = "RefreshFailed";
                Notifications?.Publish(ModuleNotificationFactory.ForAppCenterCheck(
                    $"appcenter:check:{generation}:{Guid.NewGuid():N}",
                    AppCenterCheckStage.Failed, 0, 0, 0));
            }
        }
        finally { if (entered) _checkGate.Release(); }
    }

    private async Task<IReadOnlyDictionary<string, EssentialDetection>> ReadLocalInventoryAsync(CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            var local = await _installation.DetectAsync(token);
            token.ThrowIfCancellationRequested();
            Trace.TraceInformation("app-center.local ms={0} confirmed={1}", clock.ElapsedMilliseconds,
                string.Join(",", local.Where(row => row.Value.State == EssentialState.Installed).Select(row => row.Key)));
            return local;
        }
        catch (Exception ex) when (AppCenterFailure(ex))
        {
            DiagnosticTrace.Operation("app-center.local", ex, "local inventory unavailable");
            return new Dictionary<string, EssentialDetection>();
        }
    }

    private async Task RefreshOfficialIconsAsync(AppCenterIcons icons)
    {
        try
        {
            await icons.CacheAllAsync(CancellationToken.None, id => EssentialApp.BundledArt(id) is not null);
            if (_presentationDispatcher is { HasShutdownStarted: false }) UpdateResults();
        }
        catch (Exception ex) when (AppCenterFailure(ex))
        {
            DiagnosticTrace.Operation("app-center.icons", ex, "installed states retained");
        }
    }

    private void StartCheck()
    {
        _checkClock.Restart();
        AppCenterCheckElapsedSeconds = 0;
        AppCenterCheckCompleted = AppCenterCheckTotal = 0;
        AppCenterCheckCurrent = null;
        AppCenterCheckVerified = AppCenterCheckInstalled = AppCenterCheckNotInstalled = AppCenterCheckNotVerified = 0;
        AppCenterCheckStage = AppCenterCheckStage.Availability;
        if (_presentationDispatcher is not { } dispatcher || dispatcher.HasShutdownStarted) return;
        _checkTimer ??= new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        _checkTimer.Tick -= OnCheckTick;
        _checkTimer.Tick += OnCheckTick;
        _checkTimer.Start();
    }

    private void OnCheckTick(object? sender, EventArgs e) =>
        AppCenterCheckElapsedSeconds = (long)_checkClock.Elapsed.TotalSeconds;

    private void StopCheck()
    {
        _checkTimer?.Stop();
        _checkClock.Stop();
        AppCenterCheckElapsedSeconds = (long)_checkClock.Elapsed.TotalSeconds;
    }

    private void SetCheckStage(AppCenterCheckStage stage)
    {
        AppCenterCheckStage = stage;
        if (stage != AppCenterCheckStage.Catalog) AppCenterCheckCurrent = null;
    }

    private void OnCheckProgress(AppCenterCheckProgress progress)
    {
        AppCenterCheckElapsedSeconds = (long)_checkClock.Elapsed.TotalSeconds;
        AppCenterCheckCompleted = Math.Clamp(progress.Completed, 0, Math.Max(0, progress.Total));
        AppCenterCheckTotal = Math.Max(0, progress.Total);
        AppCenterCheckCurrent = string.IsNullOrWhiteSpace(progress.CurrentAppName) ? null : progress.CurrentAppName;
    }

    private void CompleteCheck()
    {
        AppCenterCheckCurrent = null;
        UpdateCheckSummary();
        AppCenterCheckCompleted = AppCenterCheckTotal = _catalogStates.Count;
        AppCenterCheckStage = AppCenterCheckNotVerified == 0 ? AppCenterCheckStage.Completed : AppCenterCheckStage.Partial;
        StopCheck();
        Trace.TraceInformation("app-center.check run={0} status={1} installed={2} absent={3} unconfirmed={4} ms={5} identities={6}",
            _checkGeneration, AppCenterCheckStage, AppCenterCheckInstalled, AppCenterCheckNotInstalled,
            AppCenterCheckNotVerified, _checkClock.ElapsedMilliseconds,
            string.Join(",", _catalogStates.Where(row => row.Value.State == EssentialState.Installed).Select(row => row.Key)));
    }

    private void CancelCheck()
    {
        AppCenterCheckCurrent = null;
        AppCenterCheckStage = AppCenterCheckStage.Cancelled;
        StopCheck();
        Trace.TraceInformation("app-center.check run={0} status=Cancelled ms={1}", _checkGeneration, _checkClock.ElapsedMilliseconds);
    }

    private void FailCheck()
    {
        AppCenterCheckCurrent = null;
        AppCenterCheckStage = AppCenterCheckStage.Failed;
        StopCheck();
    }

    private void PruneInstalledSelection()
    {
        var remaining = SelectedAppIds.Where(id => DetectionFor(id).State != EssentialState.Installed).ToArray();
        if (remaining.Length != SelectedAppIds.Count) SelectedAppIds = Array.AsReadOnly(remaining);
    }

    private void UpdateCheckSummary()
    {
        var apps = EssentialAppCatalog.Apps.Where(app => AppCenterCatalog.PackageFor(app.Id) is not null).ToArray();
        var installed = 0;
        var notInstalled = 0;
        var notVerified = 0;
        foreach (var app in apps)
        {
            switch (DetectionFor(app.Id).State)
            {
                case EssentialState.Installed: installed++; break;
                case EssentialState.NotInstalled: notInstalled++; break;
                default: notVerified++; break;
            }
        }
        AppCenterCheckTotal = AppCenterCheckVerified = apps.Length;
        AppCenterCheckInstalled = installed;
        AppCenterCheckNotInstalled = notInstalled;
        AppCenterCheckNotVerified = notVerified;
    }

    internal async Task RestoreSavedQueueIfNeededAsync(AppCenter center, CancellationToken token)
    {
        if (_queueRestoredLoaded || InstallationProgress.Count > 0 || QueueStore is not { } store) return;
        _queueRestoredLoaded = true;
        var saved = await Task.Run(store.LoadAppQueue, token);
        if (saved is null || saved.Items.Length == 0) return;

        var hasReceipt = HasPackageRecovery?.Invoke() == true || store.HasReceipt;
        var revalidated = new List<AppInstallProgress>(saved.Items.Length);
        var states = new Dictionary<string, EssentialDetection>(_catalogStates);
        foreach (var item in saved.Items)
        {
            token.ThrowIfCancellationRequested();
            var package = AppCenterCatalog.PackageForSelection(item.AppId);
            var state = item.State;
            var stage = item.Stage;
            var version = item.InstalledVersion;

            if (package is not null && state is AppInstallState.Waiting or AppInstallState.Installing or AppInstallState.Verifying or AppInstallState.Unconfirmed or AppInstallState.Interrupted)
            {
                var detection = await center.RecheckPackageAsync(package, token);
                // A held receipt means the installer may still be working: the inventory entry alone proves nothing.
                if (detection.State == EssentialState.Installed &&
                    !(hasReceipt && state is AppInstallState.Installing or AppInstallState.Verifying or AppInstallState.Interrupted))
                {
                    version = detection.Version ?? version;
                    state = state == AppInstallState.Waiting ? AppInstallState.AlreadyInstalled : AppInstallState.Installed;
                    stage = null;
                    if (AppCenterCatalog.PackageFor(item.AppId) is not null)
                        states[item.AppId] = new(EssentialState.Installed, version);
                    AppHub?.MarkInstalled(item.AppId, version);
                }
                else if (state is AppInstallState.Installing or AppInstallState.Verifying)
                {
                    state = AppInstallState.Interrupted;
                    stage = "AppHub.QueueRestoredInterrupted";
                }
            }
            revalidated.Add(new AppInstallProgress(item.AppId, state, stage, item.ExitCode, InstalledVersion: version, LogExcerpt: item.LogExcerpt));
        }

        // The checks above can take minutes; an installation started meanwhile owns the queue.
        if (InstallSelectedAppsCommand.IsRunning || InstallationProgress.Count > 0) return;
        _catalogStates = states;
        UpdateResults();
        var hasPending = revalidated.Any(row => row.State is AppInstallState.Waiting or AppInstallState.Interrupted or AppInstallState.Unconfirmed or AppInstallState.RestartRequired);
        if (!hasPending && !hasReceipt)
        {
            await Task.Run(store.ClearAppQueue, token);
            return;
        }
        _queueRestoredFromDisk = true;
        HasRestoredQueue = true;
        InstallationProgress = revalidated;
        LastInstallReport = new AppInstallReport(revalidated, QueueBlocked: hasReceipt, HistoryIncomplete: false);
        PersistCurrentQueue();
    }

    internal bool TryRemovePendingFromQueue(string appId)
    {
        var current = InstallationProgress.FirstOrDefault(row => row.AppId.Equals(appId, StringComparison.OrdinalIgnoreCase));
        if (current is not { State: AppInstallState.Waiting }) return false;
        if (InstallSelectedAppsCommand.IsRunning)
        {
            if (_activeQueueController is null || !_activeQueueController.TryRemovePending(appId)) return false;
        }
        InstallationProgress = InstallationProgress
            .Where(row => !row.AppId.Equals(appId, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (InstallationProgress.Count == 0)
        {
            LastInstallReport = null;
            HasRestoredQueue = false;
        }
        PersistCurrentQueue();
        return true;
    }

    internal bool CancelPendingQueueItems()
    {
        // A started item still reads "Waiting" during its inventory check, but it will be installed.
        bool Pending(AppInstallProgress row) => row.State == AppInstallState.Waiting && _activeQueueController?.HasStarted(row.AppId) != true;
        var waitingCount = InstallationProgress.Count(Pending);
        if (waitingCount == 0) return false;
        if (ConfirmCancelPending is { } confirm && !confirm(waitingCount)) return false;
        _activeQueueController?.CancelPendingOnly();
        PendingQueueCancelled = true;
        InstallationProgress = InstallationProgress
            .Select(row => Pending(row) ? row with { State = AppInstallState.Cancelled } : row)
            .ToArray();
        PersistCurrentQueue();
        return true;
    }

    internal void ClearFinishedQueue()
    {
        if (InstallSelectedAppsCommand.IsRunning) return;
        InstallationProgress = [];
        LastInstallReport = null;
        PendingQueueCancelled = false;
        HasRestoredQueue = false;
        _queueRestoredFromDisk = false;
        try { QueueStore?.ClearAppQueue(); }
        catch (Exception ex) when (AppCenterFailure(ex)) { }
    }

    private void PersistCurrentQueue()
    {
        if (QueueStore is not { } store) return;
        try
        {
            if (InstallationProgress.Count == 0)
            {
                store.ClearAppQueue();
                return;
            }
            var hasActionable = InstallationProgress.Any(row =>
                row.State is AppInstallState.Waiting or AppInstallState.Installing or AppInstallState.Verifying
                    or AppInstallState.Interrupted or AppInstallState.Unconfirmed or AppInstallState.RestartRequired);
            if (!hasActionable && LastInstallReport?.QueueBlocked != true)
            {
                store.ClearAppQueue();
                return;
            }
            var saved = new WinGetInterruptionStore.SavedAppInstallQueue(
                InstallationProgress.Select(row => new WinGetInterruptionStore.SavedAppQueueItem(
                    row.AppId, row.State, row.Stage, row.ExitCode, row.InstalledVersion, row.LogExcerpt)).ToArray(),
                LastInstallReport?.QueueBlocked == true,
                DateTime.UtcNow.Ticks);
            store.SaveAppQueue(saved);
        }
        catch (Exception ex) when (AppCenterFailure(ex))
        {
            DiagnosticTrace.Operation("app-center.queue-save", ex, "queue persistence skipped");
        }
    }

    private Func<CancellationToken, Task>? _queueWork;

    // Resume and retry share the install command: its IsRunning and cancellation guard rows, shutdown and elevation.
    private Task RunThroughInstallCommandAsync(Func<CancellationToken, Task> work)
    {
        _queueWork = work;
        return InstallSelectedAppsCommand.ExecuteAsync(null);
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task InstallSelectedAppsAsync(CancellationToken token)
    {
        if (_queueWork is { } work)
        {
            _queueWork = null;
            await work(token);
            return;
        }
        if (_appCenter is null || TryReservePackageChange is null || ConfirmInstallation is null || SelectedAppIds.Count == 0) return;
        var selection = SelectedAppIds.ToArray();
        _queueRestoredFromDisk = false;
        HasRestoredQueue = false;
        await RunQueueBatchAsync(selection, preservePriorRows: false, requireConfirm: true, token);
    }

    internal async Task ResumeQueueAsync()
    {
        if (_appCenter is null || TryReservePackageChange is null || InstallSelectedAppsCommand.IsRunning) return;
        var waiting = InstallationProgress.Where(row => row.State == AppInstallState.Waiting).Select(row => row.AppId).ToArray();
        if (waiting.Length == 0) return;
        var requireConfirm = _queueRestoredFromDisk && ConfirmInstallation is not null;
        _queueRestoredFromDisk = false;
        HasRestoredQueue = false;
        await RunThroughInstallCommandAsync(token => RunQueueBatchAsync(waiting, preservePriorRows: true, requireConfirm, token));
    }

    internal async Task RetryQueueItemAsync(string appId)
    {
        if (_appCenter is null || TryReservePackageChange is null || InstallSelectedAppsCommand.IsRunning) return;
        var row = InstallationProgress.FirstOrDefault(item => item.AppId.Equals(appId, StringComparison.OrdinalIgnoreCase));
        if (row is null || row.State is AppInstallState.Installed or AppInstallState.AlreadyInstalled or AppInstallState.Installing or AppInstallState.Verifying)
            return;
        InstallationProgress = InstallationProgress
            .Select(item => item.AppId.Equals(appId, StringComparison.OrdinalIgnoreCase)
                ? new AppInstallProgress(item.AppId, AppInstallState.Waiting) : item)
            .ToArray();
        await RunThroughInstallCommandAsync(token => RunQueueBatchAsync([appId], preservePriorRows: true, requireConfirm: false, token));
    }

    internal async Task RecheckQueueItemAsync(string appId, CancellationToken token = default)
    {
        if (_appCenter is null || InstallSelectedAppsCommand.IsRunning || IsRecheckingQueueItem) return;
        var package = AppCenterCatalog.PackageForSelection(appId);
        if (package is null) return;
        IsRecheckingQueueItem = true;
        try
        {
            if (HasPackageRecovery?.Invoke() == true &&
                InstallationProgress.Any(item => item.AppId.Equals(appId, StringComparison.OrdinalIgnoreCase) &&
                    item.State == AppInstallState.Interrupted))
            {
                // The shared recovery decides whether the installer finished; while it holds, the row stays.
                if (RecoveryHost?.ResolveInterruptionCommand is { } resolve && resolve.CanExecute(null))
                    await resolve.ExecuteAsync(null);
                if (HasPackageRecovery?.Invoke() == true) return;
            }
            InstallationProgress = InstallationProgress
                .Select(item => item.AppId.Equals(appId, StringComparison.OrdinalIgnoreCase)
                    ? item with { State = AppInstallState.Verifying, Stage = "UpdateOperation.Confirming" } : item)
                .ToArray();
            var detected = await _appCenter.RecheckPackageAsync(package, token);
            if (detected.State == EssentialState.Installed)
            {
                InstallationProgress = InstallationProgress
                    .Select(item => item.AppId.Equals(appId, StringComparison.OrdinalIgnoreCase)
                        ? new AppInstallProgress(item.AppId, AppInstallState.Installed, InstalledVersion: detected.Version) : item)
                    .ToArray();
                var states = new Dictionary<string, EssentialDetection>(_catalogStates);
                if (AppCenterCatalog.PackageFor(appId) is not null)
                    states[appId] = new(EssentialState.Installed, detected.Version);
                _catalogStates = states;
                AppHub?.MarkInstalled(appId, detected.Version);
                UpdateResults();
            }
            else
            {
                InstallationProgress = InstallationProgress
                    .Select(item => item.AppId.Equals(appId, StringComparison.OrdinalIgnoreCase)
                        ? item with { State = AppInstallState.Unconfirmed, Stage = "Functional.AppError.InventoryNotConfirmed" } : item)
                    .ToArray();
            }
            PersistCurrentQueue();
        }
        catch (Exception ex) when (AppCenterFailure(ex))
        {
            DiagnosticTrace.Operation("app-center.recheck", ex, "queue item recheck failed");
            InstallationProgress = InstallationProgress
                .Select(item => item.AppId.Equals(appId, StringComparison.OrdinalIgnoreCase)
                    ? item with { State = AppInstallState.Unconfirmed, Stage = "Functional.AppError.InventoryNotConfirmed" } : item)
                .ToArray();
        }
        finally { IsRecheckingQueueItem = false; }
    }

    private async Task RunQueueBatchAsync(string[] selection, bool preservePriorRows, bool requireConfirm, CancellationToken token)
    {
        if (_appCenter is null || TryReservePackageChange is null) return;
        AppCenterError = null;
        PendingQueueCancelled = false;
        if (!preservePriorRows) LastInstallReport = null;
        var reserve = TryReservePackageChange;
        // Only the .NET Framework 3.5 feature runs DISM; every other App Center install leaves SFC/DISM alone.
        if (ServicingGate is { } gate && selection.Contains("framework35"))
        {
            if (gate.Owner is not null)
            {
                AppCenterError = "ServicingBusy";
                return;
            }
            reserve = gate.Around(reserve, CuratedAppInstallation.Feature().Name);
        }
        var controller = new AppInstallQueueController();
        _activeQueueController = controller;
        var progress = new Progress<AppInstallProgress>(item =>
        {
            var previous = InstallationProgress.FirstOrDefault(existing => existing.AppId == item.AppId);
            if (previous?.State is not (AppInstallState.Waiting or AppInstallState.Installing or AppInstallState.Verifying)) return;
            InstallationProgress = InstallationProgress.Select(value => value.AppId == item.AppId ? item : value).ToArray();
            // Saved on every state change (not every percentage), so closing mid-install keeps the waiting items.
            if (item.State != previous.State) PersistCurrentQueue();
        });
        var installOperationId = $"appcenter:install:{Guid.NewGuid():N}";
        if (!preservePriorRows)
            InstallationProgress = selection.Select(id => new AppInstallProgress(id, AppInstallState.Waiting)).ToArray();
        IsValidatingApps = true;
        try
        {
            var report = await _appCenter.RunAsync(selection, packages =>
            {
                IsValidatingApps = false;
                if (!requireConfirm)
                {
                    Activity.Begin();
                    return true;
                }
                Activity.Wait();
                var accepted = ConfirmInstallation!(packages);
                if (accepted) Activity.Begin();
                else _activity.MarkIncomplete();
                return accepted;
            }, reserve, ((IProgress<AppInstallProgress>)progress).Report, token, controller);
            LastInstallReport = report;
            if (preservePriorRows)
            {
                var updatedById = report.Results.ToDictionary(item => item.AppId, StringComparer.OrdinalIgnoreCase);
                InstallationProgress = InstallationProgress
                    .Where(item => !controller.IsRemoved(item.AppId))
                    .Select(item => updatedById.TryGetValue(item.AppId, out var updated) ? updated : item)
                    .ToArray();
            }
            else
            {
                InstallationProgress = report.Results;
            }
            PersistCurrentQueue();
            var installed = report.Results.Where(item => item.State is AppInstallState.Installed or AppInstallState.AlreadyInstalled).ToArray();
            if (report.QueueBlocked || report.RevalidationFailed ||
                report.Results.Any(item => item.State is AppInstallState.Failed or AppInstallState.Cancelled or AppInstallState.Unconfirmed))
                _activity.MarkIncomplete();
            // One effect per finished install batch, only when every requested app is now installed.
            var playedSound = false;
            if (!report.QueueBlocked && !report.RevalidationFailed && installed.Any(item => item.State == AppInstallState.Installed) &&
                installed.Length == selection.Length && installed.Length == report.Results.Count)
                playedSound = _sounds?.NotifyTaskCompleted() == true;
            var states = new Dictionary<string, EssentialDetection>(_catalogStates);
            foreach (var item in installed)
            {
                if (AppCenterCatalog.PackageFor(item.AppId) is not null && states.GetValueOrDefault(item.AppId)?.State != EssentialState.Installed)
                    states[item.AppId] = new(EssentialState.Installed, item.InstalledVersion);
                AppHub?.MarkInstalled(item.AppId, item.InstalledVersion);
            }
            _catalogStates = states;
            UpdateResults();
            AppInstallationHistory = await _appCenter.HistoryAsync();
            if (ModuleNotificationFactory.ForAppInstall(installOperationId, report, selection.Length, playedSound) is { } notification)
                Notifications?.Publish(notification);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _activity.RequestCancel();
            if (!preservePriorRows)
                InstallationProgress = selection.Select(id => new AppInstallProgress(id, AppInstallState.Cancelled)).ToArray();
            PersistCurrentQueue();
            var cancelReport = new AppInstallReport(InstallationProgress, QueueBlocked: false, HistoryIncomplete: false);
            if (ModuleNotificationFactory.ForAppInstall(installOperationId, cancelReport, selection.Length, alreadyPlayedSound: false) is { } cancelNotification)
                Notifications?.Publish(cancelNotification);
        }
        catch (Exception ex) when (AppCenterFailure(ex))
        {
            _activity.MarkIncomplete();
            DiagnosticTrace.Operation("app-center.install", ex, "see package recovery");
            AppCenterError = "InstallationFailed";
            if (!preservePriorRows)
                InstallationProgress = selection.Select(id => new AppInstallProgress(id, AppInstallState.Failed)).ToArray();
            PersistCurrentQueue();
            var failReport = new AppInstallReport(InstallationProgress, QueueBlocked: false, HistoryIncomplete: false);
            if (ModuleNotificationFactory.ForAppInstall(installOperationId, failReport, selection.Length, alreadyPlayedSound: false) is { } failNotification)
                Notifications?.Publish(failNotification);
        }
        finally
        {
            _activeQueueController = null;
            IsValidatingApps = false;
        }
    }

    [ObservableProperty] private bool _isValidatingApps;

    // Detecção explícita, validação e instalação formam o sinal da Central de Apps. Abrir a página e as leituras auxiliares não entram.
    private readonly ModuleActivityRun _activity = new(ModuleIcon.AppCenter);

    public ModuleActivityTracker Activity => _activity.Tracker;

    partial void OnIsValidatingAppsChanged(bool value) => SyncActivity();

    private void TrackAppCenterActivity()
    {
        RefreshAppCenterCommand.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IAsyncRelayCommand.IsRunning)) SyncActivity();
        };
        InstallSelectedAppsCommand.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IAsyncRelayCommand.IsRunning)) SyncActivity();
        };
    }

    private void SyncActivity() =>
        _activity.Sync(IsValidatingApps || RefreshAppCenterCommand.IsRunning || InstallSelectedAppsCommand.IsRunning);

    internal async Task SaveAppKitAsync(string name, string? previousName)
    {
        if (_kits is null || string.IsNullOrWhiteSpace(name) || SelectedAppIds.Count == 0) return;
        var identities = SelectedAppIds.Select(id => AppPackageIdentity.From(AppCenterCatalog.PackageForSelection(id)!)).ToArray();
        AppCenterError = null;
        try { AppKits = await Task.Run(() => _kits.SavePackages(name, identities, previousName)); }
        catch (Exception ex) when (AppCenterFailure(ex)) { AppCenterError = "KitSaveFailed"; }
    }

    [RelayCommand]
    private async Task DeleteAppKitAsync(string name)
    {
        if (_kits is null || string.IsNullOrWhiteSpace(name)) return;
        AppCenterError = null;
        try { AppKits = await Task.Run(() => _kits.Delete(name)); }
        catch (Exception ex) when (AppCenterFailure(ex)) { AppCenterError = "KitDeleteFailed"; }
    }

    private static bool AppCenterFailure(Exception ex) => StartupErrors.Expected(ex) ||
        ex is InvalidDataException or InvalidOperationException or SqliteException or JsonException;
}
