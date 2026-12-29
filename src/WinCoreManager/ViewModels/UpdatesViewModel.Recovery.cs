using System.Globalization;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Views;

namespace WinCoreManager.ViewModels;

public partial class UpdatesViewModel
{
    private PackageChangeReview? _presentedReview;
    private string? _detailsCulture;
    internal Func<string, string, bool>? ConfirmInterruptionReview { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PackageChangeBlockReason))]
    [NotifyPropertyChangedFor(nameof(PendingPackageChangeHint))]
    [NotifyPropertyChangedFor(nameof(UpdateSelectedDisabledReason))]
    private string _interruptionTarget = string.Empty;
    [ObservableProperty] private string _interruptionState = string.Empty;
    [ObservableProperty] private string _interruptionDetails = string.Empty;
    [ObservableProperty] private LocalizedMessages _recoveryHeading = new("UpdateOperation.RecoveryHeadingInconclusive");
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWarningDismissalAvailable))]
    [NotifyPropertyChangedFor(nameof(WarningDismissalGuidance))]
    private string? _warningDismissalBlockReason;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecoveryActionStatus))]
    [NotifyPropertyChangedFor(nameof(RecoveryCompletion))]
    [NotifyPropertyChangedFor(nameof(RecoveryActionDisabledReason))]
    private string _recoveryFeedback = string.Empty;

    public string RecoveryActionStatus => RecoveryFeedback.Length > 0 ? RecoveryFeedback : InterruptionNote;
    public string RecoveryCompletion => HasInterruptedUpdate || IsCheckingInterruption ? string.Empty : RecoveryFeedback;
    public bool IsWarningDismissalAvailable => WarningDismissalBlockReason is null;
    public string WarningDismissalGuidance => IsWarningDismissalAvailable && ShowInterruptionReview
        ? L("UpdateOperation.RecoveryDismissGuidance")
        : string.Empty;
    public string? PackageChangeBlockReason => PendingPackageChangeHint is { } pending ? Localize(pending) : null;

    internal string? PendingPackageChangeHint => _warningSuppressed ? null : HasInterruptedUpdate ||
        (!IsUpdating && !HasExternalReservation && !UninstallRunning && !MaintenanceRunning && _interruptionStore?.HasReceipt == true)
        ? string.Join("\n", new[] { L("Message.PackageAction.Pending"), InterruptionTarget, InterruptionNote }
            .Where(value => value.Length > 0))
        : null;

    private bool CanResolveInterruption() => HasInterruptedUpdate && !IsBusy && !IsCheckingInterruption && _interruptionStore is not null;
    public string? RecoveryActionDisabledReason => CanResolveInterruption() ? null
        : IsCheckingInterruption ? RecoveryActionStatus : L("Message.PackageAction.Busy");

    [RelayCommand(CanExecute = nameof(CanResolveInterruption))]
    private Task ResolveInterruptionAsync() => RecheckInterruptionAsync(userRequested: true);

    [RelayCommand(CanExecute = nameof(CanResolveInterruption))]
    private Task DismissWarningAsync() => RecheckInterruptionAsync(dismissWarning: true, userRequested: true);

    [RelayCommand]
    private async Task ViewInterruptionDetailsAsync()
    {
        if (string.IsNullOrEmpty(InterruptionDetails) || _detailsCulture != LocalizationService.Current.CultureName)
            await RecheckInterruptionAsync();
        if (!HasInterruptedUpdate) return;
        var message = string.Join(Environment.NewLine + Environment.NewLine,
            new[] { Localize(InterruptionTarget), Localize(RecoveryActionStatus), T("UpdateOperation.RecoverySteps"), InterruptionDetails }
                .Where(value => value.Length > 0));
        LocalizedDialog.Inform(Application.Current?.MainWindow, T("UpdateOperation.RecoveryStepsDetails"), message);
    }

    private void SetInterruptionNote(string key, params object?[] arguments) =>
        InterruptionNote = LocalizationService.Source(key, arguments);

    private bool CanReviewInterruption() => CanResolveInterruption() && ObservedVersionForReview is not null;

    [RelayCommand(CanExecute = nameof(CanReviewInterruption))]
    private async Task ReviewInterruptionAsync()
    {
        if (!CanReviewInterruption() || ObservedVersionForReview is not { } version || _presentedReview is not { } presented) return;
        var title = T("UpdateOperation.ReviewVersion");
        var inventory = T(presented.InventoryState, version);
        var confirmation = presented.Verified ? "UpdateOperation.VerifiedRecoveryConfirm" : "UpdateOperation.ReviewVersionConfirm";
        var confirmLabel = presented.Verified ? "UpdateOperation.VerifiedRecoveryConfirmClosure" : "UpdateOperation.AcceptResidualRisk";
        var message = $"{Localize(InterruptionTarget)}{Environment.NewLine}{Environment.NewLine}{T(confirmation, inventory)}";
        var confirmed = ConfirmInterruptionReview?.Invoke(title, message) ??
            LocalizedDialog.Confirm(Application.Current?.MainWindow, title, message, confirmLabel, symbol: "update+restore");
        if (!confirmed)
            RecoveryFeedback = $"{L("UpdateOperation.RecoveryReviewDeclined")}\n{InterruptionNote}";
        else if (ReferenceEquals(presented, _presentedReview))
            await RecheckInterruptionAsync(version, userRequested: true);
        else
            RecoveryFeedback = L("UpdateOperation.RecoveryReceiptChanged");
    }

    private const int MaxAutomaticInventoryReads = 3;
    private int _automaticInventoryReads;
    private string? _automaticInventoryReceipt;

    internal async Task RecheckInterruptionAsync(string? reviewedVersion = null, bool dismissWarning = false,
        bool userRequested = false)
    {
        RefreshInterruptionState();
        if (!CanResolveInterruption() || _winGet is not IControlledWinGetService service)
        {
            if (userRequested && !IsCheckingInterruption)
                RecoveryFeedback = L(HasInterruptedUpdate ? "UpdateOperation.RecoveryIdentity" : "UpdateOperation.RecoveryAlreadyResolved");
            return;
        }
        var automatic = !userRequested && !dismissWarning && reviewedVersion is null;
        IsCheckingInterruption = true;
        RecoveryFeedback = L(dismissWarning ? "UpdateOperation.RecoveryCheckingDismissal" : "UpdateOperation.RecoveryChecking");
        var presented = _presentedReview;
        _presentedReview = null;
        ObservedVersionForReview = null;
        var declined = false;
        try
        {
            if (!_interruptionStore!.HasReceipt)
            {
                SetInterruptionNote("UpdateOperation.RecoveryIdentity");
                WarningDismissalBlockReason = InterruptionNote;
                return;
            }

            using var receipt = await Task.Run(_interruptionStore.OpenForReview);
            WarningDismissalBlockReason = receipt.IsUnreadable ? L("UpdateOperation.DismissUnreadableReceipt") : null;
            InterruptionTarget = RecoveryTarget(receipt.Package?.Name, receipt.Target);
            InterruptionState = L($"UpdateOperation.RecoveryStage{(receipt.IsUnreadable ? "Unreadable" : receipt.Stage)}");
            if (reviewedVersion is not null && presented is not null && presented.Fingerprint != receipt.Fingerprint)
            {
                SetInterruptionNote("UpdateOperation.RecoveryReceiptChanged");
                return;
            }
            if (receipt.ProvesNoLaunch)
            {
                if (dismissWarning)
                {
                    declined = !ConfirmWarningDismissal(T("UpdateOperation.DismissNoLaunch"));
                    if (declined || !await RecordRecoveryDecisionAsync(receipt, null, default, dismissed: true))
                        return;
                }
                await RefreshInventoryForRecoveryAsync();
                await ClearReviewedReceiptAsync(receipt, "UpdateOperation.RecoveryNotStarted");
                AppendLog(InterruptionNote);
                return;
            }

            var boot = await Task.Run(_interruptionStore.ReadBoot);
            var activity = await Task.Run(() => PackageChangeReview.ObserveActivity(receipt, boot));
            var restarted = PackageChangeReview.HasRestartEvidence(receipt, boot);
            var inventory = new RecoveryInventory(null, "UpdateOperation.RecoveryNotChecked", false);
            // Processes left running after WinGet returned 0 (an app the installer opened) must not hold the lock forever.
            var survivors = PackageChangeReview.CompletedWithSurvivors(receipt, activity);
            if (survivors && !dismissWarning)
            {
                RecoveryFeedback = L("UpdateOperation.RecoveryCheckingInventory");
                inventory = await ReadInventoryAsync();
            }
            var releaseSurvivors = survivors && (dismissWarning || MatchesInstallation(receipt.Kind, inventory));
            var sameSessionReview = PackageChangeReview.CanReviewWithoutRestart(receipt, boot, activity, releaseSurvivors);
            UpdateRecoveryDetails(receipt, boot, restarted, activity, inventory);

            // Manutenção não tem inventário a verificar: assim que o processo registrado encerra de
            // forma comprovada, o bloqueio cai sozinho, com registro no
            // histórico — o resultado real da ferramenta já foi registrado por quem a executou.
            // WinGet/instalações/desinstalações mantêm seus contratos próprios de revisão.
            var maintenanceReleased = receipt.Kind == PackageChangeKind.Maintenance && !receipt.IsUnreadable &&
                activity.Root == PackageProcessState.Exited && !activity.InstallerActivityOrUnverified &&
                activity.Delegates is not (PackageProcessState.Active or PackageProcessState.Unverified) &&
                !(receipt.Outcome?.Delegation == DelegatedProcessState.KnownActive && activity.Delegates == PackageProcessState.Unknown);
            if (maintenanceReleased)
            {
                if (dismissWarning || await RecordRecoveryDecisionAsync(receipt, boot,
                        new RecoveryInventory(null, "UpdateOperation.RecoveryInventoryNotApplicable", true),
                        dismissed: false, automatic: true))
                {
                    await ClearReviewedReceiptAsync(receipt, "UpdateOperation.RecoveryMaintenanceReleased");
                    AppendLog(InterruptionNote);
                }
                return;
            }

            if (SetActivityBlockNote(receipt, activity, releaseSurvivors))
            {
                // O processo registrado ainda está ativo: em manutenção, "Ignorar aviso" oculta o
                // banner, mas as salvaguardas permanecem — as ações conflitantes seguem bloqueadas
                // enquanto a operação do Windows estiver em execução, e o bloqueio cai sozinho.
                if (dismissWarning && receipt.Kind == PackageChangeKind.Maintenance && !_warningSuppressed)
                {
                    _warningSuppressed = true;
                    OnPropertyChanged(nameof(ShowInterruptionPanel));
                    OnPropertyChanged(nameof(PendingPackageChangeHint));
                    SetInterruptionNote("UpdateOperation.DismissSuppressedWhileActive");
                }
                return;
            }
            var failed = !receipt.IsUnreadable && receipt.Kind is PackageChangeKind.WinGet or PackageChangeKind.AppInstall &&
                receipt.Outcome is { RootExited: true, Interrupted: false, CancellationConfirmed: false, ExitCode: int exitCode } &&
                exitCode != 0 && !WingetExitCodes.IsCancelled(exitCode) && !WingetExitCodes.InstallationInProgress(exitCode) &&
                (!WingetExitCodes.RequiresReboot(exitCode) || WingetExitCodes.FailedBeforeRestart(exitCode));
            RecoveryHeading = new(failed ? "UpdateOperation.RecoveryHeadingFailed" : "UpdateOperation.RecoveryHeadingInconclusive");
            if (dismissWarning && receipt.IsUnreadable)
            {
                SetInterruptionNote("UpdateOperation.DismissUnreadableReceipt");
                return;
            }
            if (!PackageChangeReview.IsUsableBoot(boot))
            {
                SetInterruptionNote("UpdateOperation.RecoveryBootUnavailable");
                WarningDismissalBlockReason = InterruptionNote;
                return;
            }
            if (!restarted && !sameSessionReview)
            {
                // Only two cases still need a restart: the installer asked for one, or this session
                // cannot verify the recorded processes (identity missing or unreadable receipt).
                SetInterruptionNote(receipt.Outcome is { RestartRequired: true } ||
                    receipt.Outcome?.ExitCode is int exit && WingetExitCodes.RequiresReboot(exit)
                        ? "UpdateOperation.RecoveryInstallerRestart" : "UpdateOperation.RecoveryRestart");
                WarningDismissalBlockReason = InterruptionNote;
                return;
            }
            RecoveryFeedback = L("UpdateOperation.RecoveryCheckingInventory");
            if (!inventory.Ready) inventory = await ReadInventoryAsync();
            if (await RecheckActivityAsync()) return;
            if (!inventory.Ready)
            {
                SetInterruptionNote("UpdateOperation.RecoveryInventory", SafeReceiptLabel(receipt.Target));
                WarningDismissalBlockReason = InterruptionNote;
                return;
            }
            if (!await CheckReceiptAsync(receipt)) return;

            // WinGet itself, not an app: its client ended, nothing is still installing and it answers with a supported version.
            // There is no result left for the person to judge, so the other package changes must not stay blocked.
            if (!dismissWarning && receipt is { Kind: PackageChangeKind.AppInstall, Target: WinGetComponentCommands.Target, IsUnreadable: false } &&
                WinGetService.SupportsSupervision(new() { IsInstalled = inventory.Version is not null, Version = inventory.Version }))
            {
                if (!await RecordRecoveryDecisionAsync(receipt, boot, inventory, dismissed: false, automatic: true)) return;
                await ClearReviewedReceiptAsync(receipt, "UpdateOperation.RecoveryComponentReleased");
                AppendLog(InterruptionNote);
                return;
            }

            // App Center installation whose installer exited cleanly (code 0), no installer/MSI work remains,
            // and fresh inventory confirms the exact package is now installed: safe to release automatically
            // without forcing a manual review visit to Updates.
            if (!dismissWarning && receipt is { Kind: PackageChangeKind.AppInstall, IsUnreadable: false,
                    Outcome: { RootExited: true, ExitCode: 0, Interrupted: false, CancellationConfirmed: false, RestartRequired: false } } &&
                MatchesInstallation(PackageChangeKind.AppInstall, inventory) &&
                activity.Root == PackageProcessState.Exited && !activity.InstallerActivityOrUnverified &&
                // Survivors go through the review below; inventory alone does not show that they finished.
                activity.Delegates is not (PackageProcessState.Active or PackageProcessState.Unverified) &&
                !WinGetNative.WindowsInstallerBusy())
            {
                if (!await RecordRecoveryDecisionAsync(receipt, boot, inventory, dismissed: false, verified: true, automatic: true)) return;
                await ClearReviewedReceiptAsync(receipt, "UpdateOperation.VerifiedRecoveryReleased");
                AppendLog(InterruptionNote);
                return;
            }

            var verified = (!dismissWarning || !survivors) && MatchesInstallation(receipt.Kind, inventory) &&
                receipt.Outcome is { RootExited: true, ExitCode: 0, Interrupted: false, CancellationConfirmed: false, RestartRequired: false } outcome &&
                (receipt.Kind != PackageChangeKind.WinGet || outcome.InventoryChangeVerified) &&
                (outcome.ControlledProcesses == ControlledProcessState.Exited ||
                    outcome is { ControlledProcesses: ControlledProcessState.Active, Delegation: DelegatedProcessState.KnownActive } &&
                    receipt.Delegates.Count > 0);
            var review = new PackageChangeReview(receipt.Fingerprint, boot!, inventory.Label, inventory.Version, verified);
            var displayedVersion = SafeReceiptLabel(inventory.Version);
            if (dismissWarning)
            {
                declined = !ConfirmWarningDismissal(T("UpdateOperation.DismissWarningConfirm", T(inventory.Label, displayedVersion)));
                if (declined)
                {
                    PresentReview(review, displayedVersion, receipt.Kind);
                    return;
                }
                if (await RecheckActivityAsync())
                    return;
            }
            else if (presented != review || !string.Equals(displayedVersion, reviewedVersion, StringComparison.Ordinal))
            {
                PresentReview(review, displayedVersion, receipt.Kind);
                return;
            }

            if (await RecheckActivityAsync())
                return;
            if (!await RecordRecoveryDecisionAsync(receipt, boot, inventory, dismissWarning, review.Verified))
                return;

            await RefreshInventoryForRecoveryAsync();
            if (await RecheckActivityAsync())
                return;
            // Dismissing a warning already states its effect in the confirmation and in History; the panel only
            // reports outcomes that the person still needs to read. The session log keeps the internal record.
            var released = review.Verified ? "UpdateOperation.VerifiedRecoveryReleased" : dismissWarning
                ? "UpdateOperation.DismissWarningReleased" : "UpdateOperation.RiskReviewReleased";
            await ClearReviewedReceiptAsync(receipt, released, present: review.Verified || !dismissWarning);
            AppendLog(L(released));

            // Timer ticks read the inventory a limited number of times per receipt; only the person can ask for more.
            Task<RecoveryInventory> ReadInventoryAsync()
            {
                if (!automatic) { _automaticInventoryReads = 0; return ReadRecoveryInventoryAsync(receipt, service); }
                if (_automaticInventoryReceipt != receipt.Fingerprint) { _automaticInventoryReceipt = receipt.Fingerprint; _automaticInventoryReads = 0; }
                return ++_automaticInventoryReads > MaxAutomaticInventoryReads
                    ? Task.FromResult(new RecoveryInventory(null, "UpdateOperation.RecoveryInventoryNotChecked", false))
                    : ReadRecoveryInventoryAsync(receipt, service);
            }

            async Task<bool> RecheckActivityAsync()
            {
                activity = await Task.Run(() => PackageChangeReview.ObserveActivity(receipt, boot));
                UpdateRecoveryDetails(receipt, boot, restarted, activity, inventory);
                var release = releaseSurvivors && (dismissWarning || MatchesInstallation(receipt.Kind, inventory)) &&
                    PackageChangeReview.CompletedWithSurvivors(receipt, activity);
                if (SetActivityBlockNote(receipt, activity, release)) return true;
                if (restarted || PackageChangeReview.CanReviewWithoutRestart(receipt, boot, activity, release)) return false;
                SetInterruptionNote("UpdateOperation.RecoveryEvidenceIncomplete");
                WarningDismissalBlockReason = InterruptionNote;
                return true;
            }
        }
        catch (FileNotFoundException) when (_interruptionStore?.HasReceipt == false && !_unpersistedInterruption)
        {
            HasInterruptedUpdate = false;
            SetInterruptionNote("UpdateOperation.RecoveryAlreadyResolved");
        }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) is 32 or 33)
        {
            InterruptionDetails = T("UpdateOperation.RecoveryLeaseBusy");
            _detailsCulture = LocalizationService.Current.CultureName;
            InterruptionTarget = InterruptionState = string.Empty;
            SetInterruptionNote("UpdateOperation.RecoveryLeaseBusy");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            InterruptionDetails = T("UpdateOperation.RecoveryReceiptUnavailable");
            _detailsCulture = LocalizationService.Current.CultureName;
            SetInterruptionNote("UpdateOperation.RecoveryReceiptUnavailable");
        }
        finally
        {
            RecoveryFeedback = !HasInterruptedUpdate ? InterruptionNote
                : declined ? $"{L("UpdateOperation.RecoveryReviewDeclined")}\n{InterruptionNote}"
                : _warningSuppressed ? InterruptionNote
                : dismissWarning && _presentedReview is not { Verified: true } ? $"{L("UpdateOperation.RecoveryDismissBlocked")}\n{InterruptionNote}"
                : string.Empty;
            IsCheckingInterruption = false;
        }
    }

    private Task<bool> RefreshInventoryForRecoveryAsync()
    {
        RecoveryFeedback = L("UpdateOperation.RecoveryRefreshingInventory");
        return DetectAndScanAsync(preserveSelection: true);
    }

    private void ResetRecoveryPresentation()
    {
        RecoveryHeading = new("UpdateOperation.RecoveryHeadingInconclusive");
        WarningDismissalBlockReason = null;
    }

    private void PresentReview(PackageChangeReview review, string displayedVersion, PackageChangeKind kind)
    {
        _presentedReview = review;
        ObservedVersionForReview = displayedVersion;
        if (review.Verified)
            RecoveryHeading = new("UpdateOperation.RecoveryHeadingVerified");
        var next = review.Verified ? "UpdateOperation.VerifiedRecoveryReviewNext"
            : !IsWarningDismissalAvailable || kind is not (PackageChangeKind.WinGet or PackageChangeKind.AppInstall)
                ? "UpdateOperation.RecoveryReviewNext"
                : "UpdateOperation.RecoveryAppReviewNext";
        InterruptionNote = $"{L(next)}\n{L(review.InventoryState, displayedVersion)}";
    }

    private bool ConfirmWarningDismissal(string message)
    {
        var title = T("UpdateOperation.DismissWarning");
        message = $"{Localize(InterruptionTarget)}{Environment.NewLine}{Environment.NewLine}{message}";
        return ConfirmInterruptionReview?.Invoke(title, message) ??
            LocalizedDialog.Confirm(Application.Current?.MainWindow, title, message, "UpdateOperation.AcceptResidualRisk", symbol: "attention");
    }

    private const string ExpectedVersionLabel = "UpdateOperation.RecoveryInventoryExpectedVersion";

    private static bool MatchesInstallation(PackageChangeKind kind, RecoveryInventory inventory) => kind switch
    {
        PackageChangeKind.WinGet => inventory.Label == ExpectedVersionLabel,
        PackageChangeKind.AppInstall => inventory.Label == "UpdateOperation.RecoveryInventoryVersion" &&
            !string.IsNullOrWhiteSpace(inventory.Version),
        _ => false,
    };

    private bool SetActivityBlockNote(WinGetInterruptionStore.Receipt receipt, PackageActivity activity, bool releaseSurvivors = false)
    {
        if (releaseSurvivors || PackageChangeReview.LingersAfterCompletedUninstall(receipt, activity)) return false;
        if (!activity.ActivityMayRemain &&
            !(receipt.Outcome?.Delegation == DelegatedProcessState.KnownActive && activity.Delegates == PackageProcessState.Unknown))
            return false;
        var reason = activity.Root switch
        {
            PackageProcessState.Active => "UpdateOperation.OriginalProcessPending",
            PackageProcessState.Unverified => "UpdateOperation.RecoveryRootUnverified",
            _ when activity.Delegates == PackageProcessState.Active => "UpdateOperation.RecoveryDelegateActive",
            _ => "UpdateOperation.RecoveryDelegateUnverified",
        };
        SetInterruptionNote(reason);
        RecoveryHeading = new(activity.Root == PackageProcessState.Active || activity.Delegates == PackageProcessState.Active
            ? "UpdateOperation.RecoveryHeadingRunning"
            : "UpdateOperation.RecoveryHeadingInconclusive");
        if (receipt.Kind != PackageChangeKind.Maintenance)
            WarningDismissalBlockReason = InterruptionNote;
        return true;
    }

    private async Task<bool> RecordRecoveryDecisionAsync(WinGetInterruptionStore.Receipt receipt, string? boot,
        RecoveryInventory inventory, bool dismissed, bool verified = false, bool automatic = false)
    {
        if (!await CheckReceiptAsync(receipt)) return false;
        var displayedVersion = SafeReceiptLabel(inventory.Version);
        var message = verified
            ? L("UpdateOperation.VerifiedRecoveryRecord", boot, displayedVersion)
            : receipt.ProvesNoLaunch ? L("UpdateOperation.DismissNoLaunchRecord") :
            automatic ? L("UpdateOperation.AutoReleaseRecord") :
            L(dismissed ? "UpdateOperation.DismissWarningRecord" : "UpdateOperation.RiskReviewRecord",
                boot, L(inventory.Label, displayedVersion));
        try
        {
            await _history.AddAsync(new HistoryRecord
            {
                Type = PackageChangeReview.HistoryTypeFor(receipt.Kind),
                Target = SafeReceiptLabel(receipt.Package?.Name ?? receipt.Target),
                Details = $"{receipt.Kind} {SafeReceiptLabel(receipt.Target)} [{receipt.OperationId ?? Guid.Empty}] " +
                    $"SHA-256 {receipt.Fingerprint}",
                Status = verified ? HistoryStatus.Success : HistoryStatus.Interrupted,
                VersionFrom = SafeReceiptLabel(receipt.Package?.InstalledVersion),
                VersionTo = inventory.Version is null ? string.Empty : displayedVersion,
                Message = message,
            });
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SetInterruptionNote("UpdateOperation.RecoveryHistoryUnavailable");
            return false;
        }
    }

    private async Task<bool> CheckReceiptAsync(WinGetInterruptionStore.Receipt receipt, bool clear = false)
    {
        var queueWriteFailed = false;
        try
        {
            if (await Task.Run(() =>
            {
                if (!receipt.StillMatches()) return false;
                if (clear)
                {
                    try { _interruptionStore!.MarkSuspendedQueueReviewed(receipt); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        queueWriteFailed = true;
                        return false;
                    }
                    if (!receipt.StillMatches()) return false;
                    receipt.Clear();
                }
                return true;
            }))
            {
                return true;
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // The lease excludes another app instance. Unexpected removal leaves no evidence for this session.
            _unpersistedInterruption = true;
        }
        SetInterruptionNote(queueWriteFailed ? "UpdateOperation.SuspendedQueueUnavailable" : "UpdateOperation.RecoveryReceiptChanged");
        return false;
    }

    private async Task ClearReviewedReceiptAsync(WinGetInterruptionStore.Receipt receipt, string message, bool present = true)
    {
        if (!await CheckReceiptAsync(receipt, clear: true)) return;
        _unpersistedInterruption = false;
        HasInterruptedUpdate = false;
        InterruptionTarget = InterruptionState = InterruptionDetails = string.Empty;
        if (present) SetInterruptionNote(message);
        else InterruptionNote = string.Empty;
    }

    private async Task<RecoveryInventory> ReadRecoveryInventoryAsync(WinGetInterruptionStore.Receipt receipt,
        IControlledWinGetService service)
    {
        if (receipt is { Kind: PackageChangeKind.AppInstall, Target: WinGetComponentCommands.Target, IsUnreadable: false })
            return await ReadInterruptedWinGetComponentAsync(service);
        var candidate = receipt.Kind == PackageChangeKind.AppInstall && !receipt.IsUnreadable
            ? Services.Functional.AppCenterCatalog.PackageByIdentity(receipt.Target) : receipt.Package;
        if (candidate is { Id: { Length: > 0 } } package &&
            (!receipt.IsUnreadable || WinGetTrust.IsAllowedSource(package.Source) && WingetTableParser.IsActionableId(package.Id)))
        {
            var version = await ReadVersionAsync(service, package, forReview: true);
            // A completed listing without one row for the ID cannot confirm a version, but it is not a failed read.
            // Keeping it "unavailable" would hold the receipt forever; it allows only the supervised risk review.
            if (string.IsNullOrWhiteSpace(version) && receipt.Kind == PackageChangeKind.AppInstall &&
                service is Services.Functional.IAppWinGet appWinGetMissing)
            {
                var local = await appWinGetMissing.DetectCorroboratedLocalAsync(package, CancellationToken.None);
                if (local.State == EssentialState.Installed)
                    return new(local.Version ?? PackageChangeReview.NoInventory, "UpdateOperation.RecoveryInventoryVersion", true);
            }
            if (version is { Length: 0 })
            {
                if (receipt.Kind == PackageChangeKind.AppInstall &&
                    service is Services.Functional.IAppWinGet appWinGetEmpty)
                {
                    var local = await appWinGetEmpty.DetectCorroboratedLocalAsync(package, CancellationToken.None);
                    if (local.State == EssentialState.Installed)
                        return new(local.Version ?? PackageChangeReview.NoInventory, "UpdateOperation.RecoveryInventoryVersion", true);
                }
                return new(null, "UpdateOperation.RecoveryInventoryUncorrelated", true);
            }
            if (string.IsNullOrWhiteSpace(version))
                return new(null, "UpdateOperation.RecoveryInventoryUnavailable", false);
            var label = "UpdateOperation.RecoveryInventoryVersion";
            if (WingetTableParser.IsUnknownVersion(version))
                label = "UpdateOperation.RecoveryInventoryUnknownVersion";
            else if (!receipt.IsUnreadable && receipt.Kind == PackageChangeKind.WinGet &&
                !string.IsNullOrWhiteSpace(package.AvailableVersion) && !WingetTableParser.IsUnknownVersion(package.AvailableVersion))
                label = string.Equals(version, package.AvailableVersion, StringComparison.OrdinalIgnoreCase)
                    ? "UpdateOperation.RecoveryInventoryExpectedVersion" : "UpdateOperation.RecoveryInventoryDifferentVersion";
            return new(version, label, true);
        }
        if (receipt.Kind == PackageChangeKind.AppInstall && !receipt.IsUnreadable)
            return new(null, "UpdateOperation.RecoveryInventoryUnavailable", false);
        if (receipt.IsExternal && !receipt.IsUnreadable)
            return new(null, "UpdateOperation.RecoveryInventoryNotApplicable", true);

        // A damaged or anonymous WinGet receipt cannot be matched to a package. Require a
        // healthy inventory read and disclose the missing package correlation in the audit.
        try
        {
            var inventory = await service.ListUpdatesAsync();
            if (!inventory.Failed)
                return new(null, inventory.Error is null ? "UpdateOperation.RecoveryInventoryUncorrelated"
                    : "UpdateOperation.RecoveryInventoryPartial", true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        return new(null, "UpdateOperation.RecoveryInventoryUnavailable", false);
    }

    private static async Task<RecoveryInventory> ReadInterruptedWinGetComponentAsync(IControlledWinGetService service)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            var detect = service is WinGetService winGet ? winGet.DetectComponentAsync(timeout.Token) : service.DetectAsync(timeout.Token);
            var current = await detect.WaitAsync(timeout.Token);
            if (current.IsInstalled)
                return new(current.Version, "UpdateOperation.RecoveryComponentVersion", true);
            if (current.ExecutablePath is null && !current.UserContextUnavailable)
                return new(null, "UpdateOperation.RecoveryInventoryUncorrelated", true);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("winget.component-review", error, "version unavailable");
        }
        return new(null, "UpdateOperation.RecoveryInventoryUnavailable", false);
    }

    private void UpdateRecoveryDetails(WinGetInterruptionStore.Receipt receipt, string? boot, bool restarted,
        PackageActivity activity, RecoveryInventory inventory)
    {
        var stamp = receipt.RequestedUtcTicks ?? receipt.FileTimestamp;
        var time = stamp > 0 && stamp <= DateTime.MaxValue.Ticks
            ? new DateTime(stamp, DateTimeKind.Utc).ToLocalTime().ToString("g", LocalizationService.Current.Culture)
            : PackageChangeReview.NoInventory;
        if (receipt.RequestedUtcTicks is null && stamp > 0)
            time = T("UpdateOperation.RecoveryReceiptTimestamp", time);
        var stage = receipt.IsUnreadable ? "Unreadable" : receipt.Stage.ToString();
        var root = T($"UpdateOperation.RecoveryProcess{activity.Root}");
        var sameSessionReview = PackageChangeReview.CanReviewWithoutRestart(receipt, boot, activity);
        var delegates = T(activity.Delegates == PackageProcessState.Unknown
            ? "UpdateOperation.RecoveryDelegatesUnknown" : $"UpdateOperation.RecoveryProcess{activity.Delegates}");
        if (activity.Root == PackageProcessState.Active && receipt.Identity is { } identity)
            root = T("UpdateOperation.RecoveryProcessWithPid", root, identity.Pid);
        if (activity.ActiveDelegatePid is { } delegatedPid)
            delegates = T("UpdateOperation.RecoveryProcessWithPid", delegates, delegatedPid);
        var restart = T(sameSessionReview ? "UpdateOperation.RecoverySameSession" : restarted ? "UpdateOperation.RecoveryBootConfirmed" : !PackageChangeReview.IsUsableBoot(boot)
            ? "UpdateOperation.RecoveryProcessUnknown" : "UpdateOperation.RecoveryBootMissing");
        InterruptionDetails = T("UpdateOperation.RecoveryDiagnostic", time, T($"UpdateOperation.RecoveryStage{stage}"),
            root, delegates, T(inventory.Label, SafeReceiptLabel(inventory.Version)), restart,
            receipt.Outcome?.ExitCode is int exitCode ? Localize(WingetExitCodes.Describe(exitCode)) : PackageChangeReview.NoInventory);
        _detailsCulture = LocalizationService.Current.CultureName;
    }

    private static string RecoveryTarget(string? name, string? id) =>
        name is null && id is null ? L("UpdateOperation.RecoveryUnknownTarget")
            : L("UpdateOperation.RecoveryTarget", SafeReceiptLabel(name ?? id), SafeReceiptLabel(id));

    private static string SafeReceiptLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label) || label.IndexOfAny(['\\', '/', ':']) >= 0)
            return PackageChangeReview.NoInventory;
        return new string(label.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != UnicodeCategory.Format)
            .Take(140).ToArray());
    }

    private static string L(string key, params object?[] args) => LocalizationService.Source(key, args);
    private static string T(string key, params object?[] args) => LocalizationService.Current.Format(key, args);
    private static string Localize(string value) => PresentationText.Translate(value, LocalizationService.Current.Culture);
    private readonly record struct RecoveryInventory(string? Version, string Label, bool Ready);
}
