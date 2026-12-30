using WinCoreManager.Localization;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Helpers;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Notifications;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.ViewModels;

/// <summary>Linha da lista de resíduos: empacota ResidueItem com estado de UI.</summary>
public partial class ResidueItemRow : ObservableObject
{
    public override string ToString() => Location;

    public ResidueItemRow(ResidueItem item, string? unavailableReason = null, bool canRemoveSupervised = false,
        string? programName = null, bool postUninstall = false)
    {
        Item = item;
        UnavailableReason = unavailableReason;
        CanRemoveSupervised = canRemoveSupervised;
        ProgramName = programName ?? string.Empty;
        _postUninstall = postUninstall;
    }

    private readonly bool _postUninstall;
    private readonly ResidueConsentSession _consent = new();
    internal Func<ResidueItemRow, bool>? ConfirmAdditionalConsent { get; set; }
    internal Func<string, int, int, bool, bool>? ConfirmFolderEligibleConsent { get; set; }
    internal Func<ResidueItemRow, bool>? ConfirmManualFolderReview { get; set; }
    internal Action<ResidueItemRow, bool>? ToggleFolderEligible { get; set; }
    public ResidueItem Item { get; }
    public string? UnavailableReason { get; }
    internal string? UnavailableReasonKey { get; init; }
    public string ProgramName { get; }
    public string SelectionLabel => string.IsNullOrEmpty(ProgramName) ? Item.ConfirmationLocation : $"{ProgramName} · {Item.ConfirmationLocation}";
    public bool CanDeepenInvestigation => PostUninstallTarget is not null &&
        Item.Investigation is { DirectoryIdentity: not null } evidence &&
        (evidence.Flags.HasFlag(ResidueInspectionFlags.Incomplete) || HasIncompleteContent) &&
        (evidence.Flags & (ResidueInspectionFlags.Changed | ResidueInspectionFlags.Indirect |
            ResidueInspectionFlags.Unreadable | ResidueInspectionFlags.AccessDenied | ResidueInspectionFlags.InUse |
            ResidueInspectionFlags.OtherProduct | ResidueInspectionFlags.RestrictedPath)) == 0;
    internal PostUninstallTarget? PostUninstallTarget { get; init; }
    internal bool AbsenceVerified { get; init; }
    internal bool IsUserAppDataFolder { get; set; }
    internal int ContainedWinCoreBlockedCount { get; private set; }
    internal int ContainedWindowsBlockedCount { get; private set; }
    internal int ContainedCriticalBlockedCount { get; private set; }
    private bool InManualReviewScope => PostUninstallTarget?.ManualAppDataReview is { } manual &&
        ResiduePathRules.IsSameOrUnder(Item.Location, manual.FolderPath);
    public bool IsManualReviewActive => InManualReviewScope &&
        PostUninstallTarget!.ManualAppDataReview!.ExpiresAt > DateTimeOffset.UtcNow;
    // Unlocked only by the manual review: the user chooses each one, never through a bulk action.
    internal bool IsManualOnly => CanSelect && Item.Policy?.Reason == ResiduePolicyReason.ManualAppDataReview;
    internal int ContainedManualCount { get; private set; }
    private bool HasSelfWinCoreConservativeBlock => !CanSelect &&
        Item.Policy?.Reason is ResiduePolicyReason.SnapshotUnavailable or ResiduePolicyReason.InsufficientEvidence;
    public bool CanStartManualFolderReview => PostUninstallTarget is not null && AbsenceVerified &&
        !IsManualReviewActive && IsUserAppDataFolder && Category == ResidueCategory.Folder &&
        Item.Investigation is { DirectoryIdentity: not null } evidence &&
        (evidence.Flags & (ResidueInspectionFlags.Changed | ResidueInspectionFlags.Indirect |
            ResidueInspectionFlags.Unreadable | ResidueInspectionFlags.AccessDenied | ResidueInspectionFlags.InUse |
            ResidueInspectionFlags.OtherProduct | ResidueInspectionFlags.Shared | ResidueInspectionFlags.Referenced |
            ResidueInspectionFlags.RestrictedPath | ResidueInspectionFlags.ContainsOtherProduct)) == 0 &&
        (ContainedWinCoreBlockedCount > 0 || HasSelfWinCoreConservativeBlock || IsManualOnly || ContainedManualCount > 0);

    public string? ProtectionOriginLabel
    {
        get
        {
            var loc = LocalizationService.Current;
            if (CanSelect)
                return !IsManualOnly ? null : loc[IsManualReviewActive
                    ? "Uninstaller.Review.ManualFolderReviewActive" : "Uninstaller.Review.ManualFolderReviewExpired"];
            if (Item.Policy is not { } decision) return null;
            var origin = decision.Reason == ResiduePolicyReason.Mixed
                ? ContainedCriticalBlockedCount > 0 ? ResidueProtectionOrigin.CriticalOrShared
                    : ContainedWindowsBlockedCount > 0 ? ResidueProtectionOrigin.WindowsPermissionOrLock
                    : ResidueProtectionOrigin.WinCorePolicy
                : decision.ProtectionOrigin;
            return origin == ResidueProtectionOrigin.None ? null : loc[$"Uninstaller.Review.ProtectionOrigin.{origin}"];
        }
    }

    public string ItemName
    {
        get
        {
            var trimmed = Location.TrimEnd('\\', '/');
            if (trimmed.Length == 0) return Location;
            var sep = trimmed.LastIndexOfAny(['\\', '/']);
            return sep >= 0 && sep + 1 < trimmed.Length ? trimmed[(sep + 1)..] : trimmed;
        }
    }

    private int _containedCount;
    private int _containedEligibleCount;
    private int _containedHighConfidenceCount;
    private int _containedConfirmCount;
    private int _containedProtectedCount;
    private int _containedUnavailableCount;
    private int _containedBlockedCount;
    private int _containedSelectedCount;
    private bool _hasIncompleteContent;
    private IReadOnlyList<string> _blockingItems = [];
    private int _blockingOverflowCount;

    /// <summary>Investigated items listed under this folder and shown only when its contents are opened.</summary>
    internal int ContainedCount
    {
        get => _containedCount;
        set
        {
            if (SetProperty(ref _containedCount, value)) OnPropertyChanged(nameof(ItemTitle));
        }
    }

    internal int ContainedEligibleCount
    {
        get => _containedEligibleCount;
        set
        {
            if (SetProperty(ref _containedEligibleCount, value))
            {
                OnPropertyChanged(nameof(CanSelectFolderEligible));
                OnPropertyChanged(nameof(CanToggleSelection));
                OnPropertyChanged(nameof(SelectionState));
                OnPropertyChanged(nameof(FolderSelectionHint));
                OnPropertyChanged(nameof(IsPartialMixedFolder));
                OnPropertyChanged(nameof(ProtectionStateLabel));
                OnPropertyChanged(nameof(StateSymbol));
                OnPropertyChanged(nameof(ConfidenceBrush));
                OnPropertyChanged(nameof(SelectFolderEligibleLabel));
                OnPropertyChanged(nameof(FolderSummaryText));
                OnPropertyChanged(nameof(DestinationNotice));
                OnPropertyChanged(nameof(Justification));
            }
        }
    }

    internal int ContainedBlockedCount
    {
        get => _containedBlockedCount;
        set
        {
            if (SetProperty(ref _containedBlockedCount, value))
            {
                OnPropertyChanged(nameof(FolderSummaryText));
                OnPropertyChanged(nameof(Justification));
            }
        }
    }

    internal int ContainedSelectedCount
    {
        get => _containedSelectedCount;
        set
        {
            if (!SetProperty(ref _containedSelectedCount, value)) return;
            OnPropertyChanged(nameof(ItemTitle));
            OnPropertyChanged(nameof(SelectionState));
        }
    }

    internal bool HasIncompleteContent
    {
        get => _hasIncompleteContent;
        set
        {
            if (SetProperty(ref _hasIncompleteContent, value))
            {
                OnPropertyChanged(nameof(CanDeepenInvestigation));
                OnPropertyChanged(nameof(FolderSummaryText));
            }
        }
    }

    internal IReadOnlyList<string> BlockingItems => _blockingItems;

    internal void SetFolderBreakdown(int highConfidence, int confirmRequired, int protectedActual, int unavailableActual,
        int winCoreBlocked, int windowsBlocked, int criticalBlocked, int manual,
        IReadOnlyList<string> blockingItems, int blockingOverflow)
    {
        _containedHighConfidenceCount = highConfidence;
        _containedConfirmCount = confirmRequired;
        _containedProtectedCount = protectedActual;
        _containedUnavailableCount = unavailableActual;
        ContainedWinCoreBlockedCount = winCoreBlocked;
        ContainedWindowsBlockedCount = windowsBlocked;
        ContainedCriticalBlockedCount = criticalBlocked;
        ContainedManualCount = manual;
        _blockingItems = blockingItems;
        _blockingOverflowCount = blockingOverflow;
        OnPropertyChanged(nameof(CanStartManualFolderReview));
        OnPropertyChanged(nameof(ProtectionOriginLabel));
        OnPropertyChanged(nameof(IsPartialMixedFolder));
        OnPropertyChanged(nameof(ProtectionStateLabel));
        OnPropertyChanged(nameof(StateSymbol));
        OnPropertyChanged(nameof(ConfidenceBrush));
        OnPropertyChanged(nameof(DestinationNotice));
        OnPropertyChanged(nameof(FolderSummaryText));
        OnPropertyChanged(nameof(FolderBlockersText));
        OnPropertyChanged(nameof(Justification));
    }

    // Partial folders only hold the blocked items; counting them as protected too would report more protected items than exist.
    internal bool IsMixedContainer => Category == ResidueCategory.Folder && Item.Policy?.Reason == ResiduePolicyReason.Mixed;
    private int ContainedKeptCount => _containedProtectedCount + _containedUnavailableCount;

    internal bool IsMachineTarget { get; init; }
    public bool CanSelectFolderEligible => CanShowChildren && !CanSelect && ContainedEligibleCount > 0;
    public bool IsPartialMixedFolder => CanShowChildren && !CanSelect &&
        ContainedEligibleCount + ContainedManualCount > 0 && Item.Policy?.Reason == ResiduePolicyReason.Mixed;

    public string SelectFolderEligibleLabel =>
        LocalizationService.Current.Format("Uninstaller.Review.SelectFolderEligibleCount", ContainedEligibleCount);

    public string ItemTitle => ContainedCount > 0
        ? ContainedSelectedCount > 0
            ? LocalizationService.Current.Format("Uninstaller.Review.ContainedItemsSelected", ItemName, ContainedCount, ContainedSelectedCount)
            : LocalizationService.Current.Format("Uninstaller.Review.ContainedItems", ItemName, ContainedCount)
        : ItemName;

    public string? FolderSummaryText
    {
        get
        {
            if (!CanShowChildren || CanSelect || ContainedCount == 0) return null;
            var loc = LocalizationService.Current;
            var breakdown = loc.Format("Uninstaller.Review.FolderSummaryBreakdown",
                ContainedEligibleCount, _containedHighConfidenceCount, _containedConfirmCount,
                _containedProtectedCount, _containedUnavailableCount, ContainedBlockedCount - ContainedKeptCount);
            if (ContainedManualCount > 0)
                breakdown += "\n" + loc.Format("Uninstaller.Review.FolderManualItems", ContainedManualCount);
            if (HasIncompleteContent && ContainedEligibleCount > 0)
                return breakdown + "\n" + loc.Format("Uninstaller.Review.FolderSelectionPreviewIncomplete", ContainedEligibleCount);
            if (ContainedEligibleCount > 0)
                return breakdown + "\n" + loc.Format("Uninstaller.Review.FolderSelectionPreview", ContainedEligibleCount, ContainedKeptCount);
            return breakdown;
        }
    }

    public string? FolderBlockersText
    {
        get
        {
            if (!CanShowChildren || CanSelect || _blockingItems.Count == 0) return null;
            var loc = LocalizationService.Current;
            var lines = new List<string>(_blockingItems.Count + 2)
            {
                loc["Uninstaller.Review.FolderBlockersHeader"],
            };
            lines.AddRange(_blockingItems);
            if (_blockingOverflowCount > 0)
                lines.Add(loc.Format("Uninstaller.Review.FolderBlockersMore", _blockingOverflowCount));
            return string.Join("\n", lines);
        }
    }

    public string DestinationNotice
    {
        get
        {
            var loc = LocalizationService.Current;
            if (!CanSelect && !IsPartialMixedFolder) return loc["Uninstaller.Review.DestinationBlocked"];
            if (Item.IsRegistry) return loc["Uninstaller.Review.DestinationRegistry"];
            return Item.RequiresPrivilegedCleanup || IsMachineTarget
                ? loc["Uninstaller.Review.DestinationMachine"]
                : loc["Uninstaller.Review.DestinationUser"];
        }
    }

    public string CategoryGroupLabel => Item.Category switch
    {
        ResidueCategory.File => LocalizationService.Source("Uninstaller.Residue.GroupFiles"),
        ResidueCategory.Folder => LocalizationService.Source("Uninstaller.Residue.GroupFolders"),
        ResidueCategory.RegistryKey => LocalizationService.Source("Uninstaller.Residue.GroupRegistryKeys"),
        _ => LocalizationService.Source("Uninstaller.Residue.GroupRegistryValues"),
    };

    private string SelectionStateLabel => CanSelect
        ? LocalizationService.Source("Uninstaller.Residue.StateEligible")
        : Item.Confidence == ResidueConfidence.Protected
            ? LocalizationService.Source("Uninstaller.Residue.StateProtected")
            : LocalizationService.Source("Uninstaller.Residue.StateNotEligible");

    public string ProtectionStateLabel => IsPartialMixedFolder
        ? LocalizationService.Source("Uninstaller.Ownership.Class.MixedFolder")
        : Item.Policy is { } decision
        ? decision.CanSelect && UnavailableReason is not null
            ? UnavailableStateLabel(UnavailableReasonKey)
            : decision.Label
        : _postUninstall && Item.Confidence != ResidueConfidence.Protected
        ? $"{SelectionStateLabel}\n{Item.ConfidenceLabel}" : SelectionStateLabel;

    private static string UnavailableStateLabel(string? key) => key switch
    {
        "Uninstaller.Selective.MachineElevation" => LocalizationService.Source("Uninstaller.Ownership.Class.RequiresAdmin"),
        "Uninstaller.Selective.MachineEvidence" => LocalizationService.Source("Uninstaller.Ownership.Class.MissingEvidence"),
        "Uninstaller.Selective.ElevatedUserScope" => LocalizationService.Source("Uninstaller.Ownership.Class.UserSessionRequired"),
        _ => LocalizationService.Source("Uninstaller.Ownership.Class.Unavailable"),
    };

    /// <summary>
    /// Verdadeiro quando o item é pasta de ProgramData elegível à rota supervisionada
    /// (botão Remover resíduo, envio à Lixeira). Nunca entra na limpeza em lote.
    /// </summary>
    public bool CanRemoveSupervised { get; }

    public ResidueCategory Category => Item.Category;

    public bool CanOpenFileLocation => !Item.IsRegistry;
    public bool CanShowChildren => Item.Category == ResidueCategory.Folder;

    public string? PhysicalRegistryLocation => Item.RegistryInvestigation is { } finding
        ? LocalizationService.Current.Format("Uninstaller.Review.PhysicalRegistry", finding.DisplayPhysical()) : null;
    public bool HasPhysicalRegistryLocation => Item.RegistryInvestigation is not null;

    public string CategoryLabel => Item.CategoryLabel;

    public string Location => _postUninstall && Item.ValueName is { } valueName
        ? $"{Item.ReviewedLocation} · {ValueDisplayName(valueName)}" : Item.ReviewedLocation;

    public string ConfidenceLabel => LocalizationService.Source($"ResidueAdvanced.Confidence.{Item.Policy?.IdentityConfidence ?? Item.Confidence}");
    private static string ValueDisplayName(string name) => name.Length == 0
        ? LocalizationService.Current["Uninstaller.RegistryDiscovery.DefaultValue"] : name;

    public string? DetailedValue => Item.ValueName is null ? null : $"{ValueDisplayName(Item.ValueName)} · {Item.ValueType ?? "—"}";
    public string ValueDetails => DetailedValue ?? "—";

    public string ConsentExplanation
    {
        get
        {
            var explanation = Item.Policy?.Explanation ?? string.Empty;
            if (IsManualOnly && Category == ResidueCategory.Folder && ContainedCount > 0)
                return explanation + "\n\n" + LocalizationService.Current.Format("Uninstaller.Review.ManualWholeFolder", ContainedCount);
            var content = Item.Investigation?.Content;
            if (Item.Policy?.Reason != ResiduePolicyReason.AppData || content is not
                (ResidueContentKind.Configuration or ResidueContentKind.Backup or ResidueContentKind.License or ResidueContentKind.Log))
                return explanation;
            return explanation + "\n\n" + LocalizationService.Current[$"Uninstaller.Review.Consequence.{content}"];
        }
    }

    /// <summary>WcSymbol kind shown beside <see cref="ProtectionStateLabel"/>.</summary>
    public string StateSymbol => IsPartialMixedFolder ? "attention"
        : UnavailableReason is not null && Item.Policy?.CanSelect == true ? "unavailable"
        : !Item.IsSelectable ? "locked"
        : Item.Policy?.Classification == ResiduePolicyClass.Inconclusive ? "attention" : Item.Confidence switch
    {
        ResidueConfidence.High => "success",
        ResidueConfidence.Medium => "attention",
        _ => "info",
    };

    // The identity can be certain while the ownership is not: an inconclusive item never looks confirmed.
    public Brush ConfidenceBrush => IsPartialMixedFolder ||
        CanSelect && Item is { Policy.Classification: ResiduePolicyClass.Inconclusive, Confidence: ResidueConfidence.High }
        ? BrushExtensions.SolidWarning : Item.Confidence switch
    {
        ResidueConfidence.High => BrushExtensions.SolidSuccess,
        ResidueConfidence.Medium => BrushExtensions.SolidWarning,
        ResidueConfidence.Low => BrushExtensions.SolidSecondary,
        _ => BrushExtensions.SolidDanger,
    };

    public bool CanSelect => Item.IsSelectable && UnavailableReason is null;
    internal bool CanSelectInBulk => CanSelect && (Item.Policy?.CanSelectInBulk ?? true);
    internal bool SelectiveExecutionAvailable { get; init; }
    internal bool CanExecuteCleanup => CanSelect && (Item.IsEligibleForCleanup || SelectiveExecutionAvailable);
    internal bool Authorizes(ResidueItem current) => IsSelected && _consent.Authorizes(Item, current);

    public string Justification
    {
        get
        {
            var reasons = Item.Justifications.Append(UnavailableReason).OfType<string>().Where(reason => reason.Length > 0);
            if (Item.Policy is { } decision)
            {
                var localization = LocalizationService.Current;
                var translated = reasons.Select(reason => PresentationText.Translate(reason, localization.Culture));
                var lead = !CanSelect && Category == ResidueCategory.Folder && ContainedEligibleCount > 0
                    ? new[]
                    {
                        decision.Explanation,
                        localization.Format("Uninstaller.Review.FolderPartialSummary", ContainedEligibleCount, ContainedKeptCount),
                    }
                    : new[] { decision.Explanation };
                reasons = lead.Concat(translated);
                if (decision.CanSelect && !SelectiveExecutionAvailable && UnavailableReason is null)
                    reasons = reasons.Append(localization[ResiduePolicyDecision.PendingExecutor]);
            }
            return string.Join(" · ", reasons.Distinct(StringComparer.Ordinal));
        }
    }

    internal long? KnownSize => Item.IsRegistry ? null : Item.Investigation is { } evidence
        ? evidence.Length : Item.SizeBytes > 0 ? Item.SizeBytes : null;

    public string SizeText => KnownSize is { } size && size >= 0
        ? Services.Hardware.HardwareReading.FormatBytes((ulong)size, LocalizationService.SourceCulture) : "—";

    private bool _isSelected;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (value == _isSelected) return;
            if (value && !TrySelect())
            {
                OnPropertyChanged();
                return;
            }
            if (!value) _consent.Revoke(Item);
            SetProperty(ref _isSelected, value);
            OnPropertyChanged(nameof(SelectionState));
        }
    }

    public bool CanToggleSelection => CanSelect || CanSelectFolderEligible;
    public string? FolderSelectionHint => CanSelectFolderEligible ? SelectFolderEligibleLabel : null;

    /// <summary>
    /// Checkbox of the row. A partial folder is never selected itself: checking it selects its eligible items through the
    /// same confirmation as the folder button, and it shows the indeterminate state while any of its items is selected.
    /// </summary>
    public bool? SelectionState
    {
        get => !CanSelectFolderEligible ? IsSelected : ContainedSelectedCount > 0 ? null : false;
        set
        {
            if (CanSelectFolderEligible) ToggleFolderEligible?.Invoke(this, value == true);
            else IsSelected = value == true;
            OnPropertyChanged();
        }
    }

    private bool TrySelect()
    {
        if (!CanSelect) return false;
        if (Item.Policy is not { } decision) return true;
        var confirmed = decision.RequiresAdditionalConsent && ConfirmAdditionalConsent?.Invoke(this) == true;
        return _consent.Grant(Item, confirmed);
    }

    internal bool SelectWithApprovedConsent()
    {
        if (!CanSelect) return false;
        if (_isSelected) return true;
        if (Item.Policy is { } decision && !_consent.Grant(Item, decision.RequiresAdditionalConsent))
            return false;
        SetProperty(ref _isSelected, true, nameof(IsSelected));
        OnPropertyChanged(nameof(SelectionState));
        return true;
    }
}

/// <summary>Linha da área de quarentena com ação de recuperação.</summary>
public sealed class QuarantineEntryRow
{
    public override string ToString() => OriginalPath;

    public QuarantineEntryRow(QuarantineEntry entry, bool canRestoreRegistry = true)
    {
        Entry = entry;
        CanRestore = entry.Category != ResidueCategory.RegistryKey || canRestoreRegistry;
    }

    public QuarantineEntry Entry { get; }
    internal bool Selective { get; init; }
    public bool CanRestore { get; }
    public string? RestoreUnavailableReason => CanRestore ? null
        : LocalizationService.Source("Message.Safety.RegistryMutationUnavailable");

    public string ProgramName => Entry.ProgramName;

    public string CategoryLabel => Entry.Category switch
    {
        ResidueCategory.File => LocalizationService.Source("Message.File"),
        ResidueCategory.Folder => LocalizationService.Source("Message.Folder"),
        _ => LocalizationService.Source("Message.Registry"),
    };

    public string OriginalPath => Entry.OriginalPath;

    public string TimestampText => Entry.Timestamp.LocalDateTime.ToString("g", LocalizationService.Current.Culture);

    public string RestoreLabel => Selective ? LocalizationService.Source("Uninstaller.Selective.ValidateAndRestore")
        : Entry.Category == ResidueCategory.RegistryKey ? LocalizationService.Source("Message.RestoreSupervised") : LocalizationService.Source("Message.Restore");
}

/// <summary>Pedido de confirmação da limpeza (resumo completo antes de qualquer exclusão).</summary>
public sealed class ResidueCleanupConfirmationRequest
{
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required IReadOnlyList<ResidueItem> Items { get; init; }
    public required IReadOnlyList<string> BlockedReasons { get; init; }
    public long TotalBytes { get; init; }
}

public partial class ResidueScanViewModel : ViewModelBase
{
    private readonly InstalledProgram _program;
    private readonly IReadOnlyList<InstalledProgram> _allPrograms;
    private readonly IResidueAnalysisService _analysis;
    private readonly ResidueCleanupPlanner _planner;
    private readonly ResidueCleanupExecutor _executor;
    private readonly IResidueQuarantineService _quarantine;
    private readonly ResiduePathRules? _rules;
    private readonly IResidueRecycleRemover _remover;
    internal SelectiveResidueExecution? SelectiveExecution { get; init; }
    internal TryReserveOperation? ReserveRecovery { get; set; }
    private readonly SynchronizationContext _ui;
    private CancellationTokenSource? _cts;
    private int _scanVersion;
    private bool _bulkSelecting;
    private ICollectionView? _filteredView;
    private bool? registryTab;
    private ResidueScanResult? _lastScan;
    private int _protectedMachineCount;
    private bool _programStillInstalled;
    private Func<CancellationToken, Task<PostUninstallReview>>? _postUninstallValidation;
    private Func<PostUninstallTarget, CancellationToken, Task<PostUninstallReview>>? _postUninstallBatchValidation;
    private TryReserveOperation? _reservePostUninstallCleanup;
    private IReadOnlyList<PostUninstallReview> _currentPostUninstallReviews = [];
    private Func<PostUninstallTarget, Action<ResidueScanProgress>?, CancellationToken, Task<PostUninstallReview>>? _rescanInvestigation;
    internal Func<PostUninstallTarget, Action<ResidueScanProgress>?, CancellationToken, Task<PostUninstallReview>>? RescanInvestigation
    {
        get => _rescanInvestigation;
        set
        {
            if (ReferenceEquals(_rescanInvestigation, value)) return;
            _rescanInvestigation = value;
            DeepenInvestigationCommand.NotifyCanExecuteChanged();
            StartManualFolderReviewCommand.NotifyCanExecuteChanged();
        }
    }
    private bool _isBatchPostUninstall;
    private int _initialEligibleCount;
    private int _initialNonEligibleCount;
    private int _sessionRemovedCount;
    private int _sessionFailedCount;
    private int _sessionBlockedCount;
    private bool _sessionCanceled;
    private bool _removalAttempted;
    private string? _batchProgramHeader;

    public bool IsPostUninstallReview => _postUninstallValidation is not null || _postUninstallBatchValidation is not null;
    public bool ShowProgramColumn => _isBatchPostUninstall;
    public string CloseButtonText => !IsPostUninstallReview
        ? LocalizationService.Source("UI.Close")
        : _removalAttempted
            ? LocalizationService.Source("Uninstaller.Residue.Finish")
            : LocalizationService.Source("Uninstaller.Residue.FinishWithoutRemoving");

    internal void InitializePostUninstallReview(PostUninstallReview review,
        Func<CancellationToken, Task<PostUninstallReview>> validate, TryReserveOperation? reserve)
    {
        _postUninstallValidation = validate;
        _postUninstallBatchValidation = null;
        _reservePostUninstallCleanup = reserve;
        _isBatchPostUninstall = false;
        _batchProgramHeader = null;
        _sessionRemovedCount = 0;
        _sessionFailedCount = 0;
        _sessionBlockedCount = 0;
        _sessionCanceled = false;
        _removalAttempted = false;
        _currentPostUninstallReviews = [review];
        Rows.Clear();
        Title = LocalizationService.Source("Uninstaller.Residue.Review");
        StatusText = review.Status;
        SetRegistryCoverage([review]);
        var hasMachineEvidence = SelectiveExecution?.HasMachineEvidence(review.Target);
        var rows = new List<ResidueItemRow>(review.Items.Count + review.NonEligibleItems.Count);
        foreach (var item in review.Items)
            rows.Add(ReviewedRow(review.Target, item, hasMachineEvidence, review.AbsenceVerified));
        foreach (var item in review.NonEligibleItems)
        {
            var reason = item.Policy is null ? item.Justifications.FirstOrDefault() ?? LocalizationService.Source("Uninstaller.Residue.ProtectedLocation") : null;
            rows.Add(new ResidueItemRow(item, unavailableReason: reason, programName: review.Target.Program.Name, postUninstall: true)
            {
                PostUninstallTarget = review.Target,
                AbsenceVerified = review.AbsenceVerified,
            });
        }
        Rows.ReplaceAll(rows);
        _initialEligibleCount = review.Items.Count;
        _initialNonEligibleCount = review.NonEligibleItems.Count;
        ScanSucceeded = true;
        HookRowEvents();
        RecountSelected();
        OnPropertyChanged(nameof(IsPostUninstallReview));
        OnPropertyChanged(nameof(ShowProgramColumn));
        OnPropertyChanged(nameof(CloseButtonText));
        OnPropertyChanged(nameof(ProgramDisplayName));
        OnPropertyChanged(nameof(ProgramDetails));
        OnPropertyChanged(nameof(ShowFilesEmpty));
        OnPropertyChanged(nameof(ShowRegistryEmpty));
    }

    internal void InitializePostUninstallBatchReview(IReadOnlyList<PostUninstallReview> reviews,
        Func<PostUninstallTarget, CancellationToken, Task<PostUninstallReview>> validate, TryReserveOperation? reserve)
    {
        if (reviews.Count == 1)
        {
            var single = reviews[0];
            InitializePostUninstallReview(single, token => validate(single.Target, token), reserve);
            return;
        }

        _postUninstallValidation = null;
        _postUninstallBatchValidation = validate;
        _reservePostUninstallCleanup = reserve;
        _isBatchPostUninstall = true;
        _batchProgramHeader = string.Join(", ", reviews.Select(r => r.Target.Program.Name).Distinct(StringComparer.OrdinalIgnoreCase));
        _sessionRemovedCount = 0;
        _sessionFailedCount = 0;
        _sessionBlockedCount = 0;
        _sessionCanceled = false;
        _removalAttempted = false;
        _currentPostUninstallReviews = reviews;
        Rows.Clear();
        Title = LocalizationService.Source("Uninstaller.Residue.BatchTitle", reviews.Count);
        SetRegistryCoverage(reviews);
        var totalEligible = reviews.Sum(r => r.Items.Count);
        var totalNonEligible = reviews.Sum(r => r.NonEligibleItems.Count);
        StatusText = string.Join("\n\n", reviews.Select(review => review.Status));

        var rows = new List<ResidueItemRow>(totalEligible + totalNonEligible);
        foreach (var review in reviews)
        {
            var hasMachineEvidence = SelectiveExecution?.HasMachineEvidence(review.Target);
            foreach (var item in review.Items)
                rows.Add(ReviewedRow(review.Target, item, hasMachineEvidence, review.AbsenceVerified));
            foreach (var item in review.NonEligibleItems)
            {
                var reason = item.Policy is null ? item.Justifications.FirstOrDefault() ?? LocalizationService.Source("Uninstaller.Residue.ProtectedLocation") : null;
                rows.Add(new ResidueItemRow(item, unavailableReason: reason, programName: review.Target.Program.Name, postUninstall: true)
                {
                    PostUninstallTarget = review.Target,
                    AbsenceVerified = review.AbsenceVerified,
                });
            }
        }
        Rows.ReplaceAll(rows);
        _initialEligibleCount = totalEligible;
        _initialNonEligibleCount = totalNonEligible;
        ScanSucceeded = true;
        HookRowEvents();
        RecountSelected();
        OnPropertyChanged(nameof(IsPostUninstallReview));
        OnPropertyChanged(nameof(ShowProgramColumn));
        OnPropertyChanged(nameof(CloseButtonText));
        OnPropertyChanged(nameof(ProgramDisplayName));
        OnPropertyChanged(nameof(ProgramDetails));
        OnPropertyChanged(nameof(ShowFilesEmpty));
        OnPropertyChanged(nameof(ShowRegistryEmpty));
    }

    private bool CanDeepenInvestigation(ResidueItemRow? row) =>
        RescanInvestigation is not null && !IsBusy && row?.CanDeepenInvestigation == true && Rows.Contains(row);

    [RelayCommand(CanExecute = nameof(CanDeepenInvestigation))]
    private async Task DeepenInvestigationAsync(ResidueItemRow? row)
    {
        if (!CanDeepenInvestigation(row) || row?.PostUninstallTarget is not { } previous ||
            row.Item.Investigation?.DirectoryIdentity is not { } identity || RescanInvestigation is not { } rescan)
            return;

        var focus = new ResidueInvestigationFocus(row.Location, identity);
        var version = ++_scanVersion;
        var cancellation = new CancellationTokenSource();
        _cts = cancellation;
        IsScanning = IsBusy = true;
        DeepenInvestigationCommand.NotifyCanExecuteChanged();
        CurrentOperation = LocalizationService.Source("Uninstaller.Investigation.DeepScan");
        try
        {
            var review = await rescan(previous with { InvestigationFocus = focus }, progress => Post(() =>
            {
                if (version == _scanVersion && ReferenceEquals(_cts, cancellation) && !cancellation.IsCancellationRequested)
                    CurrentOperation = LocalizationService.Source("Uninstaller.Investigation.DeepProgress",
                        progress.Location ?? focus.Path, progress.Processed, progress.Found);
            }), cancellation.Token);
            if (version != _scanVersion) return;
            if (review.Investigation is null && cancellation.IsCancellationRequested)
            {
                StatusText = LocalizationService.Source("Message.ScanCanceled2");
                return;
            }

            ClearSelection();
            _currentPostUninstallReviews = _currentPostUninstallReviews
                .Select(current => ReferenceEquals(current.Target, previous) ? review : current).ToArray();
            if (!_isBatchPostUninstall)
                _postUninstallValidation = token => rescan(review.Target, null, token);

            var machine = SelectiveExecution?.HasMachineEvidence(review.Target);
            var next = Rows.Where(item => !ReferenceEquals(item.PostUninstallTarget, previous))
                .Concat(review.Items.Select(item => ReviewedRow(review.Target, item, machine, review.AbsenceVerified)))
                .Concat(review.NonEligibleItems.Select(item =>
                {
                    var reason = item.Policy is null ? item.Justifications.FirstOrDefault() ?? LocalizationService.Source("Uninstaller.Residue.ProtectedLocation") : null;
                    return new ResidueItemRow(item, unavailableReason: reason, programName: review.Target.Program.Name, postUninstall: true)
                    {
                        PostUninstallTarget = review.Target,
                        AbsenceVerified = review.AbsenceVerified,
                    };
                }))
                .ToArray();
            Rows.ReplaceAll(next);
            HookRowEvents();
            SetRegistryCoverage(_currentPostUninstallReviews);
            StatusText = _isBatchPostUninstall
                ? string.Join("\n\n", _currentPostUninstallReviews.Select(current => current.Status))
                : review.Status;
            _initialEligibleCount = _currentPostUninstallReviews.Sum(current => current.Items.Count);
            _initialNonEligibleCount = _currentPostUninstallReviews.Sum(current => current.NonEligibleItems.Count);
            RecountSelected();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (version == _scanVersion) StatusText = LocalizationService.Source("Message.ScanCanceled2");
        }
        catch (Exception ex) when (version == _scanVersion)
        {
            StatusText = LocalizationService.Source("Message.ScanFailed0", ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_cts, cancellation))
            {
                _cts = null;
                IsScanning = IsBusy = false;
                DeepenInvestigationCommand.NotifyCanExecuteChanged();
            }
            cancellation.Dispose();
        }
    }

    private bool CanStartManualFolderReview(ResidueItemRow? row) =>
        RescanInvestigation is not null && !IsBusy && row?.CanStartManualFolderReview == true && Rows.Contains(row);

    [RelayCommand(CanExecute = nameof(CanStartManualFolderReview))]
    private async Task StartManualFolderReviewAsync(ResidueItemRow? row)
    {
        if (!CanStartManualFolderReview(row) || row?.PostUninstallTarget is not { } previous ||
            row.Item.Investigation?.DirectoryIdentity is not { } identity || RescanInvestigation is not { } rescan)
            return;
        if (ConfirmManualFolderReview?.Invoke(row) != true)
            return;

        var now = DateTimeOffset.UtcNow;
        var scope = new ManualAppDataReviewScope(Guid.NewGuid(), row.Item.Location, identity,
            now, now + ManualAppDataReviewScope.Retention);
        var version = ++_scanVersion;
        var cancellation = new CancellationTokenSource();
        _cts = cancellation;
        IsScanning = IsBusy = true;
        DeepenInvestigationCommand.NotifyCanExecuteChanged();
        StartManualFolderReviewCommand.NotifyCanExecuteChanged();
        CurrentOperation = LocalizationService.Source("Uninstaller.Review.ManualFolderReviewRunning", scope.FolderPath);
        try
        {
            var review = await rescan(previous with { ManualAppDataReview = scope }, progress => Post(() =>
            {
                if (version == _scanVersion && ReferenceEquals(_cts, cancellation) && !cancellation.IsCancellationRequested)
                    CurrentOperation = LocalizationService.Source("Uninstaller.Investigation.DeepProgress",
                        progress.Location ?? scope.FolderPath, progress.Processed, progress.Found);
            }), cancellation.Token);
            if (version != _scanVersion) return;
            if (review.Investigation is null && cancellation.IsCancellationRequested)
            {
                StatusText = LocalizationService.Source("Message.ScanCanceled2");
                return;
            }

            ClearSelection();
            _currentPostUninstallReviews = _currentPostUninstallReviews
                .Select(current => ReferenceEquals(current.Target, previous) ? review : current).ToArray();
            if (!_isBatchPostUninstall)
                _postUninstallValidation = token => rescan(review.Target, null, token);

            var machine = SelectiveExecution?.HasMachineEvidence(review.Target);
            var next = Rows.Where(item => !ReferenceEquals(item.PostUninstallTarget, previous))
                .Concat(review.Items.Select(item => ReviewedRow(review.Target, item, machine, review.AbsenceVerified)))
                .Concat(review.NonEligibleItems.Select(item =>
                {
                    var reason = item.Policy is null ? item.Justifications.FirstOrDefault() ?? LocalizationService.Source("Uninstaller.Residue.ProtectedLocation") : null;
                    return new ResidueItemRow(item, unavailableReason: reason, programName: review.Target.Program.Name, postUninstall: true)
                    {
                        PostUninstallTarget = review.Target,
                        AbsenceVerified = review.AbsenceVerified,
                    };
                }))
                .ToArray();
            Rows.ReplaceAll(next);
            HookRowEvents();
            SetRegistryCoverage(_currentPostUninstallReviews);
            StatusText = _isBatchPostUninstall
                ? string.Join("\n\n", _currentPostUninstallReviews.Select(current => current.Status))
                : review.Status;
            _initialEligibleCount = _currentPostUninstallReviews.Sum(current => current.Items.Count);
            _initialNonEligibleCount = _currentPostUninstallReviews.Sum(current => current.NonEligibleItems.Count);
            if (ResiduePathRules.TryNormalize(scope.FolderPath, out var normalizedFolder))
            {
                _directoryFilter = normalizedFolder;
                NotifyDirectoryFilterChanged();
                RefreshFilter();
            }
            else
            {
                RecountSelected();
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (version == _scanVersion) StatusText = LocalizationService.Source("Message.ScanCanceled2");
        }
        catch (Exception ex) when (version == _scanVersion)
        {
            StatusText = LocalizationService.Source("Message.ScanFailed0", ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_cts, cancellation))
            {
                _cts = null;
                IsScanning = IsBusy = false;
                DeepenInvestigationCommand.NotifyCanExecuteChanged();
                StartManualFolderReviewCommand.NotifyCanExecuteChanged();
            }
            cancellation.Dispose();
        }
    }

    private ResidueItemRow ReviewedRow(PostUninstallTarget target, ResidueItem item, bool? hasMachineEvidence, bool absenceVerified = false)
    {
        var runtimeReason = item.Policy is { CanSelect: true }
            ? SelectiveExecution?.UnsupportedReason(item, target, hasMachineEvidence) : null;
        return new ResidueItemRow(item, runtimeReason is null ? null : LocalizationService.Source(runtimeReason),
            programName: target.Program.Name, postUninstall: true)
        {
            PostUninstallTarget = target,
            AbsenceVerified = absenceVerified,
            UnavailableReasonKey = runtimeReason,
            IsMachineTarget = IsMachineScope(item),
            SelectiveExecutionAvailable = SelectiveExecution is not null && item.Policy is not null && runtimeReason is null,
        };
    }

    internal PostUninstallCleanupOutcome GetSessionOutcome() => new()
    {
        FoundEligibleCount = _initialEligibleCount,
        NonEligibleCount = _initialNonEligibleCount,
        RemovedCount = _sessionRemovedCount,
        FailedCount = _sessionFailedCount,
        BlockedCount = _sessionBlockedCount,
        PreservedCount = Math.Max(0, (_initialEligibleCount - _sessionRemovedCount) + _initialNonEligibleCount),
        WasCanceled = _sessionCanceled,
        RemovalAttempted = _removalAttempted,
    };

    public ResidueScanViewModel(
        InstalledProgram program,
        IReadOnlyList<InstalledProgram> allPrograms,
        IResidueAnalysisService analysis,
        ResidueCleanupPlanner planner,
        ResidueCleanupExecutor executor,
        IResidueQuarantineService quarantine,
        SynchronizationContext? uiContext = null,
        ResiduePathRules? pathRules = null,
        IResidueRecycleRemover? recycleRemover = null)
    {
        Title = LocalizationService.Source("Message.AdvancedLeftoverCleanup");
        _program = program;
        _allPrograms = allPrograms;
        _analysis = analysis;
        _planner = planner;
        _executor = executor;
        _quarantine = quarantine;
        _rules = pathRules;
        _remover = recycleRemover ?? new WindowsRecycleRemover();
        // No app: contexto do dispatcher da UI. Em testes: contexto imediato injetado.
        _ui = uiContext ?? new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher);

        Rows.CollectionChanged += (_, e) => OnRowsChanged(e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Remove || !_deferGrouping);
    }

    private Dictionary<string, ResidueItemRow> _listedFolderRows = new(StringComparer.OrdinalIgnoreCase);
    private bool _deferGrouping;
    private bool _groupingDirty;

    private void OnRowsChanged(bool regroup)
    {
        if (regroup) Regroup();
        else _groupingDirty = true;
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(FileCount));
        OnPropertyChanged(nameof(RegistryCount));
        OnPropertyChanged(nameof(ShowFilesEmpty));
        OnPropertyChanged(nameof(ShowRegistryEmpty));
        OnPropertyChanged(nameof(FilesEmptyMessage));
        OnPropertyChanged(nameof(RegistryEmptyMessage));
    }

    // Batch removals defer regrouping until the loop ends; single removals refresh immediately.
    private void Regroup()
    {
        _groupingDirty = false;
        // Investigated contents are grouped under their folder row instead of thousands of top-level rows.
        _listedFolderRows = new(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Rows)
            if (!row.Item.IsRegistry && row.Category == ResidueCategory.Folder)
                _listedFolderRows.TryAdd(row.Item.Location, row);
        var contained = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var eligible = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var manualOnly = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var highConf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var confirmReq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var protectedActual = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var unavailableActual = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var winCoreBlocked = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var windowsBlocked = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var criticalBlocked = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var blocked = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var incomplete = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var blockerSamples = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var blockerCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        const int maxBlockerSamples = 5;

        foreach (var row in Rows)
        {
            var isIncomplete = row.Item.Investigation?.Flags.HasFlag(ResidueInspectionFlags.Incomplete) == true ||
                row.Item.Policy?.Reason == ResiduePolicyReason.Incomplete;
            var isMixedContainer = row.IsMixedContainer;
            var isUnavailable = !row.CanSelect && !isMixedContainer &&
                (row.UnavailableReason is not null || row.Item.Policy?.Classification == ResiduePolicyClass.Unavailable ||
                 row.Item.Policy is { Classification: ResiduePolicyClass.Inconclusive, CanSelect: false });
            var isProtectedLeaf = !row.CanSelect && !isMixedContainer && !isUnavailable;
            var isBlockerLeaf = isUnavailable || isProtectedLeaf;
            var blockerOrigin = !isBlockerLeaf ? ResidueProtectionOrigin.None
                : row.Item.Policy is { } policyDecision ? policyDecision.ProtectionOrigin
                : ResidueProtectionOrigin.CriticalOrShared;
            var blockerReason = isBlockerLeaf
                ? row.UnavailableReason ?? row.Item.Policy?.Explanation ?? row.Item.Justifications.FirstOrDefault() ?? row.ProtectionStateLabel
                : null;

            for (var parent = row.Item.Investigation?.Parent; parent is not null && _listedFolderRows.ContainsKey(parent);
                 parent = Path.GetDirectoryName(parent))
            {
                contained[parent] = contained.GetValueOrDefault(parent) + 1;
                if (row.IsManualOnly)
                    manualOnly[parent] = manualOnly.GetValueOrDefault(parent) + 1;
                else if (row.CanSelect)
                {
                    eligible[parent] = eligible.GetValueOrDefault(parent) + 1;
                    if (row.Item.Policy?.RequiresAdditionalConsent == true)
                        confirmReq[parent] = confirmReq.GetValueOrDefault(parent) + 1;
                    else
                        highConf[parent] = highConf.GetValueOrDefault(parent) + 1;
                }
                else
                {
                    blocked[parent] = blocked.GetValueOrDefault(parent) + 1;
                    if (isProtectedLeaf) protectedActual[parent] = protectedActual.GetValueOrDefault(parent) + 1;
                    else if (isUnavailable) unavailableActual[parent] = unavailableActual.GetValueOrDefault(parent) + 1;
                    if (blockerOrigin == ResidueProtectionOrigin.WinCorePolicy)
                        winCoreBlocked[parent] = winCoreBlocked.GetValueOrDefault(parent) + 1;
                    else if (blockerOrigin == ResidueProtectionOrigin.WindowsPermissionOrLock)
                        windowsBlocked[parent] = windowsBlocked.GetValueOrDefault(parent) + 1;
                    else if (blockerOrigin == ResidueProtectionOrigin.CriticalOrShared)
                        criticalBlocked[parent] = criticalBlocked.GetValueOrDefault(parent) + 1;
                    if (isBlockerLeaf)
                    {
                        var total = blockerCounts.GetValueOrDefault(parent) + 1;
                        blockerCounts[parent] = total;
                        if (total <= maxBlockerSamples)
                        {
                            if (!blockerSamples.TryGetValue(parent, out var list))
                                blockerSamples[parent] = list = [];
                            var relative = row.Item.Location.Length > parent.Length + 1
                                ? row.Item.Location[(parent.Length + 1)..] : row.ItemName;
                            list.Add($"• {relative} — {blockerReason}");
                        }
                    }
                }
                if (isIncomplete) incomplete.Add(parent);
            }
        }
        foreach (var row in Rows)
        {
            var isFolder = !row.Item.IsRegistry && row.Category == ResidueCategory.Folder;
            row.IsUserAppDataFolder = isFolder && _rules is not null &&
                ResidueOwnershipPolicy.IsUserAppDataFolder(_rules, row.Item.Location);
            row.ContainedCount = isFolder ? contained.GetValueOrDefault(row.Item.Location) : 0;
            row.ContainedEligibleCount = isFolder ? eligible.GetValueOrDefault(row.Item.Location) : 0;
            row.ContainedBlockedCount = isFolder ? blocked.GetValueOrDefault(row.Item.Location) : 0;
            row.HasIncompleteContent = isFolder && incomplete.Contains(row.Item.Location);
            if (isFolder)
            {
                var samples = blockerSamples.TryGetValue(row.Item.Location, out var list) ? (IReadOnlyList<string>)list : [];
                var overflow = Math.Max(0, blockerCounts.GetValueOrDefault(row.Item.Location) - samples.Count);
                row.SetFolderBreakdown(
                    highConf.GetValueOrDefault(row.Item.Location),
                    confirmReq.GetValueOrDefault(row.Item.Location),
                    protectedActual.GetValueOrDefault(row.Item.Location),
                    unavailableActual.GetValueOrDefault(row.Item.Location),
                    winCoreBlocked.GetValueOrDefault(row.Item.Location),
                    windowsBlocked.GetValueOrDefault(row.Item.Location),
                    criticalBlocked.GetValueOrDefault(row.Item.Location),
                    manualOnly.GetValueOrDefault(row.Item.Location),
                    samples,
                    overflow);
            }
            else
            {
                row.SetFolderBreakdown(0, 0, 0, 0, 0, 0, 0, 0, [], 0);
            }
        }
        UpdateContainedSelectionCounts();
        OnPropertyChanged(nameof(CanSelectFilteredFolderEligible));
        OnPropertyChanged(nameof(FilteredFolderSelectLabel));
        OnPropertyChanged(nameof(CanNavigateParentFolder));
        OnPropertyChanged(nameof(ReviewOverviewText));
        SelectFolderEligibleCommand.NotifyCanExecuteChanged();
        SelectFilteredFolderEligibleCommand.NotifyCanExecuteChanged();
        NavigateParentFolderCommand.NotifyCanExecuteChanged();
        DeepenInvestigationCommand.NotifyCanExecuteChanged();
        StartManualFolderReviewCommand.NotifyCanExecuteChanged();
    }

    private void UpdateContainedSelectionCounts()
    {
        if (_listedFolderRows.Count == 0) return;
        var selectedCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Rows)
        {
            if (!row.IsSelected || row.Item.IsRegistry) continue;
            var weight = row.Category == ResidueCategory.Folder ? 1 + row.ContainedCount : 1;
            for (var parent = row.Item.Investigation?.Parent; parent is not null && _listedFolderRows.ContainsKey(parent);
                 parent = Path.GetDirectoryName(parent))
                selectedCounts[parent] = selectedCounts.GetValueOrDefault(parent) + weight;
        }
        foreach (var (path, folder) in _listedFolderRows)
            folder.ContainedSelectedCount = selectedCounts.GetValueOrDefault(path);
    }

    private void FlushDeferredGrouping()
    {
        _deferGrouping = false;
        if (!_groupingDirty) return;
        Regroup();
        _filteredView?.Refresh();
    }

    /// <summary>Confirmação explícita antes de qualquer exclusão; null ou false cancela.</summary>
    public Func<ResidueCleanupConfirmationRequest, Task<bool>>? ConfirmHandler { get; set; }

    public Func<QuarantineEntry, Task<bool>>? AskOverwriteHandler { get; set; }

    internal Services.Sounds.ISoundService? Sounds { get; set; }
    internal IOperationNotificationService? Notifications { get; set; }

    /// <summary>
    /// Elevação por UAC para a rota supervisionada: reabre o WinCore como administrador e transfere
    /// a sessão; a instância elevada revalida tudo e pede confirmação novamente. Injetável para testes.
    /// </summary>
    internal Func<ResidueRemovalPayload, Task<AdministratorRestartResult>> RequestElevation { get; set; } =
        payload => AdministratorRestart.RequestAsync(AdministratorPage.ResidueCleanup, () => true, residue: payload);

    /// <summary>Oferta de remoção manual (abre o local no Explorador); null desativa a oferta.</summary>
    internal Func<string, Task<bool>>? OpenLocationHandler { get; set; }

    public string ProgramDisplayName => _batchProgramHeader is { Length: > 0 }
        ? _batchProgramHeader
        : _program.Name.Length > 0 ? _program.Name : LocalizationService.Source("Message.AppEnteredManually");

    public string ProgramDetails => _isBatchPostUninstall
        ? string.Empty
        : string.Join("  ·  ", new[]
        {
            _program.DisplayVersion,
            _program.Publisher,
            _program.InstallLocation,
        }.Where(part => part.Length > 0));

    public BulkObservableCollection<ResidueItemRow> Rows { get; } = [];

    public ObservableCollection<string> LogLines { get; } = [];

    public ObservableCollection<QuarantineEntryRow> QuarantineEntries { get; } = [];

    internal Func<ResidueItemRow, bool>? ConfirmAdditionalConsent { get; set; }
    internal Func<string, int, int, bool, bool>? ConfirmFolderEligibleConsent { get; set; }
    internal Func<ResidueItemRow, bool>? ConfirmManualFolderReview { get; set; }

    public bool HasRows => Rows.Count > 0;

    public bool HasLog => LogLines.Count > 0;

    public IReadOnlyList<string> CategoryOptions { get; } = [LocalizationService.Source("Message.AllCategories"), LocalizationService.Source("Message.Files"), LocalizationService.Source("Message.Folders"), LocalizationService.Source("Message.Registry")];

    public IReadOnlyList<string> ConfidenceOptions { get; } =
        [LocalizationService.Source("Message.AllConfidenceLevels"), LocalizationService.Source("Message.High"),
            LocalizationService.Source("Message.Medium"), LocalizationService.Source("Message.Low"), LocalizationService.Source("Message.Protected")];

    [ObservableProperty]
    private string _selectedCategory = LocalizationService.Source("Message.AllCategories");

    [ObservableProperty]
    private string _selectedConfidence = LocalizationService.Source("Message.AllConfidenceLevels");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    [NotifyPropertyChangedFor(nameof(HasItems))]
    [NotifyPropertyChangedFor(nameof(ShowProtectedResiduesPanel))]
    [NotifyPropertyChangedFor(nameof(ShowFilesEmpty))]
    [NotifyPropertyChangedFor(nameof(ShowRegistryEmpty))]
    private bool _isScanning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CleanupSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    private bool _isCleaning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CleanupSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    private int _selectedCount;

    [ObservableProperty]
    private string _statusText = LocalizationService.Source("Message.PreparingScan");

    [ObservableProperty]
    private string _currentOperation = string.Empty;

    [ObservableProperty]
    private double _progress;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQuarantineEntries))]
    [NotifyCanExecuteChangedFor(nameof(DeepenInvestigationCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartManualFolderReviewCommand))]
    [NotifyCanExecuteChangedFor(nameof(SelectFolderEligibleCommand))]
    [NotifyCanExecuteChangedFor(nameof(SelectFilteredFolderEligibleCommand))]
    [NotifyPropertyChangedFor(nameof(CanSelectFilteredFolderEligible))]
    private bool _isBusy;

    /// <summary>Somente itens elegíveis são marcados (nunca ambíguos, protegidos ou de baixa confiança).</summary>
    public bool SelectAllEligible
    {
        get
        {
            var selected = Rows.Where(row => row.IsSelected).ToList();
            if (selected.Count == 0) return false;
            var visible = VisibleBulkRows.ToList();
            return visible.Count > 0 && visible.All(row => row.IsSelected || HasSelectedOverlap(row, selected));
        }
        set => SelectEligible(value);
    }

    public bool HasItems => Rows.Count > 0;

    public bool HasQuarantineEntries => QuarantineEntries.Count > 0;

    /// <summary>Contagem por categoria, para os cabeçalhos das abas.</summary>
    public int FileCount => Rows.Count(row => !row.Item.IsRegistry);

    public int RegistryCount => Rows.Count(row => row.Item.IsRegistry);

    private int EligibleFileCount => Rows.Count(row => !row.Item.IsRegistry && row.CanSelect);

    private int EligibleRegistryCount => Rows.Count(row => row.Item.IsRegistry && row.CanSelect);

    /// <summary>Falso somente após uma varredura concluída sem falha; evita estado vazio enganoso.</summary>
    private bool ScanSucceeded { get; set; }

    /// <summary>Verdadeiro quando a aba de arquivos não oferece nenhum item elegível para limpeza.</summary>
    public bool ShowFilesEmpty => !IsScanning && ScanSucceeded && EligibleFileCount == 0;

    /// <summary>Verdadeiro quando a aba de Registro não oferece nenhuma chave elegível para limpeza.</summary>
    public bool ShowRegistryEmpty => !IsScanning && ScanSucceeded && EligibleRegistryCount == 0;

    /// <summary>Verdadeiro quando a varredura concluiu com o aplicativo ainda instalado: não há resíduo a informar.</summary>
    public bool ProgramStillInstalled => _programStillInstalled;

    private ResidueItemRow? _selectedResidueRow;

    /// <summary>Linha atualmente selecionada nas grades; alvo do botão Remover resíduo da barra.</summary>
    public ResidueItemRow? SelectedResidueRow
    {
        get => _selectedResidueRow;
        set
        {
            if (ReferenceEquals(_selectedResidueRow, value)) return;
            _selectedResidueRow = value;
            OnPropertyChanged();
            RemoveResidueCommand.NotifyCanExecuteChanged();
            DeepenInvestigationCommand.NotifyCanExecuteChanged();
            StartManualFolderReviewCommand.NotifyCanExecuteChanged();
            SelectFolderEligibleCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>
    /// Estado vazio da aba de arquivos: distingue nada encontrado de itens encontrados, mas
    /// todos protegidos, indisponíveis ou ambíguos.
    /// </summary>
    public string FilesEmptyMessage
    {
        get
        {
            if (ProgramStillInstalled)
                return LocalizationService.Source("Message.AppStillInstalledNoResidues");
            if (FileCount == 0)
                return LocalizationService.Source(_partialFileCoverage ? "Uninstaller.Review.FilesEmptyPartial" : "ResidueAdvanced.FilesEmpty");
            var unavailableCount = Rows.Count(row => !row.Item.IsRegistry && !row.CanSelect &&
                (row.UnavailableReason is not null || row.Item.Policy?.Classification == ResiduePolicyClass.Unavailable));
            var protectedCount = Rows.Count(row => !row.Item.IsRegistry && !row.CanSelect &&
                (row.Item.Policy?.Classification == ResiduePolicyClass.Protected ||
                 row.Item.Policy is null && row.Item.Confidence == ResidueConfidence.Protected));
            if (unavailableCount > 0 && protectedCount == 0)
                return LocalizationService.Source("Uninstaller.Review.FilesUnavailableOnly", unavailableCount);
            return LocalizationService.Source("ResidueAdvanced.FilesProtectedOnly0", FileCount);
        }
    }

    /// <summary>
    /// Estado vazio da aba de Registro, distinguindo: nenhum resíduo encontrado; chaves
    /// encontradas, mas compartilhadas ou protegidas; elegíveis aparecem nas linhas.
    /// </summary>
    public string RegistryCoverage { get; private set; } = string.Empty;
    public bool HasRegistryCoverage => RegistryCoverage.Length != 0;
    public string FileCoverage { get; private set; } = string.Empty;
    public bool HasFileCoverage => FileCoverage.Length != 0;
    private bool _partialRegistryCoverage;
    private bool _partialFileCoverage;

    private void SetRegistryCoverage(IReadOnlyList<PostUninstallReview> reviews)
    {
        _partialFileCoverage = reviews.Any(review => review.Investigation is { State: not ResidueInvestigationState.Completed } ||
            review.Limitation is not null);
        _partialRegistryCoverage = reviews.Any(review => review.RegistryInvestigation?.Partial == true || review.Limitation is not null);
        var loc = LocalizationService.Current;
        FileCoverage = string.Join("\n\n", reviews.Where(review => review.Investigation is not null)
            .Select(review => $"{review.Target.Program.Name}\n" + string.Join("\n", review.Investigation!.Coverage.Select(source =>
                loc.Format("Uninstaller.Review.CoverageRow", loc[source.Source], source.Scope ?? "—",
                    loc[$"Uninstaller.Review.SourceState.{source.State}"] +
                        (source.Limit is { } limit ? " · " + loc[$"Uninstaller.Investigation.Limit.{limit}"] : ""),
                    source.Probes)))));
        var identityDetails = reviews.Where(review => review.Target.IdentitySnapshot is not null).Select(review =>
        {
            var snapshot = review.Target.IdentitySnapshot!;
            var expiration = snapshot.CapturedAt + ResidueIdentitySnapshotStore.Retention;
            var detail = loc.Format("Uninstaller.Investigation.SnapshotWindow", snapshot.CapturedAt.LocalDateTime,
                expiration.LocalDateTime, ResidueIdentitySnapshotStore.MaxRetained, ResidueIdentitySnapshotStore.MaxBytes / 1024);
            if (expiration <= DateTimeOffset.UtcNow) detail += " " + loc["Uninstaller.Investigation.SnapshotExpired"];
            if (snapshot.Limitations.Any(limit => limit.Source == ResidueIdentitySource.Persistence))
                detail += " " + loc["Uninstaller.Investigation.SnapshotNotStored"];
            if (snapshot.Limitations.Count > 0)
            {
                var summary = string.Join(", ", snapshot.Limitations.Select(limit =>
                    $"{limit.Source} ({loc[SnapshotIssueKey(limit.Issue)]})"));
                detail += "\n" + loc.Format("Uninstaller.Investigation.SnapshotLimitations", summary);
            }
            return $"{review.Target.Program.Name}\n{detail}";
        });
        FileCoverage = string.Join("\n\n", new[] { FileCoverage }.Concat(identityDetails).Where(text => text.Length > 0));
        RegistryCoverage = string.Join("\n\n", reviews.Where(review => review.RegistryInvestigation is not null)
            .Select(review => $"{review.Target.Program.Name}\n" +
                string.Join("\n", review.RegistryInvestigation!.Coverage.Select(source => source.Describe()))));
        OnPropertyChanged(nameof(RegistryCoverage));
        OnPropertyChanged(nameof(HasRegistryCoverage));
        OnPropertyChanged(nameof(FileCoverage));
        OnPropertyChanged(nameof(HasFileCoverage));
        OnPropertyChanged(nameof(RegistryEmptyMessage));
        OnPropertyChanged(nameof(FilesEmptyMessage));
        OnPropertyChanged(nameof(ReviewOverviewText));
    }

    private static string SnapshotIssueKey(ResidueIdentityIssue issue) => issue switch
    {
        ResidueIdentityIssue.Limit => "Uninstaller.Review.SourceState.Limited",
        ResidueIdentityIssue.AccessDenied => "Uninstaller.Review.SourceState.AccessDenied",
        ResidueIdentityIssue.Indirect => "Uninstaller.Investigation.Flag.Indirect",
        _ => "Uninstaller.Review.SourceState.Unavailable",
    };

    public string RegistryEmptyMessage => ProgramStillInstalled
        ? LocalizationService.Source("Message.AppStillInstalledNoResidues")
        : RegistryCount == 0
        ? HasRegistryCoverage || _partialRegistryCoverage
            ? LocalizationService.Source(_partialRegistryCoverage ? "Uninstaller.RegistryDiscovery.EmptyPartial" : "Uninstaller.RegistryDiscovery.Empty")
            : LocalizationService.Source("ResidueAdvanced.RegistryEmpty")
        : LocalizationService.Source("ResidueAdvanced.RegistryProtectedOnly0", RegistryCount);

    public int ProtectedMachineCount => _protectedMachineCount;
    public bool ShowProtectedResiduesPanel => !IsScanning && ProtectedMachineCount > 0;

    private bool IsMachineScope(ResidueItem item)
    {
        if (item.IsRegistry)
            return item.Category == ResidueCategory.RegistryKey
                && ResiduePathRules.TryParseRegistryPath(item.Location, out var hive, out _)
                && hive == ResidueRegistryHive.LocalMachine;

        if (_rules is null || !ResiduePathRules.TryNormalize(item.Location, out var path))
            return false;

        return new[] { _rules.ProgramFiles, _rules.ProgramFilesX86, _rules.ProgramData }.Any(root =>
            ResiduePathRules.IsSameOrUnder(path, root) && !path.Equals(root, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Candidato da rota supervisionada: pasta estritamente dentro de ProgramData.</summary>
    private bool IsProgramDataFolderCandidate(ResidueItem item) => !item.IsRegistry
        && _rules is { } rules && rules.ProgramData.Length > 0
        && ResiduePathRules.TryNormalize(item.Location, out var path)
        && ResiduePathRules.IsSameOrUnder(path, rules.ProgramData)
        && !path.Equals(rules.ProgramData, StringComparison.OrdinalIgnoreCase);

    public string SummaryText
    {
        get
        {
            if (IsScanning && Rows.Count == 0)
            {
                return LocalizationService.Source("Message.Scanning");
            }

            var high = Rows.Count(r => r.Item.Confidence == ResidueConfidence.High);
            var medium = Rows.Count(r => r.Item.Confidence == ResidueConfidence.Medium);
            var low = Rows.Count(r => r.Item.Confidence == ResidueConfidence.Low);
            var protectedCount = Rows.Count(r => r.Item.Confidence == ResidueConfidence.Protected);
            var bytes = Rows.Where(r => r.Item.Confidence != ResidueConfidence.Protected).Sum(r => r.Item.SizeBytes);
            var sizeLabel = StorageSize.Format(bytes, LocalizationService.SourceCulture);
            return LocalizationService.Source("Message.High0Medium1Low2Protected3", high, medium, low, protectedCount, sizeLabel);
        }
    }

    partial void OnSelectedCategoryChanged(string value) => RefreshFilter();

    partial void OnSelectedConfidenceChanged(string value) => RefreshFilter();

    public void AttachFilter(ICollectionView view)
    {
        _filteredView = view;
        _filteredView.Filter = FilterRow;
        if (_filteredView.GroupDescriptions.Count == 0)
        {
            _filteredView.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(ResidueItemRow.CategoryGroupLabel)));
        }
        RefreshFilter();
    }

    private void RefreshFilter()
    {
        _filteredView?.Refresh();
        Deselect(row => !MatchesFilters(row));
    }

    // Selection works on every row in scope, including contents collapsed under their folder.
    private IEnumerable<ResidueItemRow> VisibleEligibleRows => Rows.Where(row => row.CanSelect && InScope(row));
    private IEnumerable<ResidueItemRow> VisibleBulkRows => VisibleEligibleRows.Where(row => row.CanSelectInBulk);
    private IEnumerable<ResidueItemRow> SelectedEligibleRows => registryTab is null
        ? VisibleEligibleRows.Where(row => row.IsSelected)
        : Rows.Where(row => row.IsSelected && row.CanSelect && MatchesFilters(row));

    internal void ShowRegistryTab(bool registry)
    {
        registryTab = registry;
        RefreshFilter();
    }

    private string? _directoryFilter;
    public bool HasDirectoryFilter => _directoryFilter is not null;
    public string DirectoryFilterText => _directoryFilter is null ? string.Empty :
        LocalizationService.Current.Format("Uninstaller.Review.FilteredFolder", _directoryFilter);
    public bool CanSelectFilteredFolderEligible => !IsBusy && _directoryFilter is { } path &&
        _listedFolderRows.TryGetValue(path, out var folder) && folder.CanSelectFolderEligible;
    public string FilteredFolderSelectLabel => _directoryFilter is { } path &&
        _listedFolderRows.TryGetValue(path, out var folder)
        ? folder.SelectFolderEligibleLabel
        : LocalizationService.Current["Uninstaller.Review.SelectFolderEligible"];
    public bool CanNavigateParentFolder => _directoryFilter is { } path &&
        Path.GetDirectoryName(path) is { } parent && _listedFolderRows.ContainsKey(parent);

    public IReadOnlyList<string> ReviewStatusFilterOptions { get; } =
    [
        LocalizationService.Source("Uninstaller.Review.FilterAll"),
        LocalizationService.Source("Uninstaller.Review.FilterEligible"),
        LocalizationService.Source("Uninstaller.Review.FilterBlocked"),
    ];

    private int _reviewStatusFilterIndex;
    public int ReviewStatusFilterIndex
    {
        get => _reviewStatusFilterIndex;
        set
        {
            if (value < 0 || value >= ReviewStatusFilterOptions.Count) value = 0;
            if (!SetProperty(ref _reviewStatusFilterIndex, value)) return;
            _filteredView?.Refresh();
            RecountSelected();
        }
    }

    internal ResidueItemRow? FindFolderRow(string path) =>
        _listedFolderRows.TryGetValue(path, out var row) ? row : null;

    [RelayCommand]
    private void ShowFolderContents(ResidueItemRow? row)
    {
        if (row?.CanShowChildren != true || !ResiduePathRules.TryNormalize(row.Item.Location, out var path)) return;
        _directoryFilter = path;
        NotifyDirectoryFilterChanged();
        RefreshFilter();
    }

    [RelayCommand(CanExecute = nameof(CanNavigateParentFolder))]
    private void NavigateParentFolder()
    {
        if (_directoryFilter is not { } path || Path.GetDirectoryName(path) is not { } parent ||
            !_listedFolderRows.ContainsKey(parent))
            return;
        _directoryFilter = parent;
        NotifyDirectoryFilterChanged();
        RefreshFilter();
    }

    [RelayCommand]
    private void ClearFolderFilter()
    {
        _directoryFilter = null;
        NotifyDirectoryFilterChanged();
        RefreshFilter();
    }

    private void NotifyDirectoryFilterChanged()
    {
        OnPropertyChanged(nameof(HasDirectoryFilter));
        OnPropertyChanged(nameof(DirectoryFilterText));
        OnPropertyChanged(nameof(CanSelectFilteredFolderEligible));
        OnPropertyChanged(nameof(FilteredFolderSelectLabel));
        OnPropertyChanged(nameof(CanNavigateParentFolder));
        SelectFilteredFolderEligibleCommand.NotifyCanExecuteChanged();
        NavigateParentFolderCommand.NotifyCanExecuteChanged();
    }

    private bool CanSelectFolderEligible(ResidueItemRow? row) =>
        !IsBusy && row is { CanSelectFolderEligible: true } && Rows.Contains(row);

    [RelayCommand(CanExecute = nameof(CanSelectFolderEligible))]
    private void SelectFolderEligible(ResidueItemRow? folder)
    {
        if (!CanSelectFolderEligible(folder) || folder is null) return;
        SelectEligibleUnderFolder(folder.Item.Location);
    }

    private void ToggleFolderEligible(ResidueItemRow folder, bool select)
    {
        if (select) SelectFolderEligible(folder);
        else Deselect(row => !row.Item.IsRegistry && ResiduePathRules.IsSameOrUnder(row.Item.Location, folder.Item.Location));
    }

    [RelayCommand(CanExecute = nameof(CanSelectFilteredFolderEligible))]
    private void SelectFilteredFolderEligible()
    {
        if (!CanSelectFilteredFolderEligible || _directoryFilter is null) return;
        SelectEligibleUnderFolder(_directoryFilter);
    }

    private void SelectEligibleUnderFolder(string folderPath)
    {
        if (!ResiduePathRules.TryNormalize(folderPath, out var normalizedFolder)) return;
        var descendants = Rows.Where(row => !row.Item.IsRegistry &&
                !string.Equals(row.Item.Location, normalizedFolder, StringComparison.OrdinalIgnoreCase) &&
                ResiduePathRules.IsSameOrUnder(row.Item.Location, normalizedFolder))
            .OrderBy(row => row.Item.Location.Length)
            .ToArray();

        // Top-down minimal non-overlapping cover: pick whole eligible subfolders, otherwise descend into eligible children.
        var toSelect = new List<ResidueItemRow>();
        foreach (var candidate in descendants)
        {
            if (!candidate.CanSelect || candidate.IsManualOnly) continue;
            if (HasSelectedOverlap(candidate, toSelect)) continue;
            toSelect.Add(candidate);
        }
        if (toSelect.Count == 0) return;

        var needsConsent = toSelect.Any(row => row.Item.Policy?.RequiresAdditionalConsent == true);
        if (needsConsent)
        {
            var eligibleTotal = descendants.Count(row => row.CanSelect && !row.IsManualOnly);
            var blockedTotal = descendants.Count(row => !row.CanSelect && !row.IsMixedContainer);
            var hasInconclusive = toSelect.Any(row => row.Item.Policy?.Classification == ResiduePolicyClass.Inconclusive);
            var approved = ConfirmFolderEligibleConsent is { } confirmFolder
                ? confirmFolder(normalizedFolder, eligibleTotal, blockedTotal, hasInconclusive)
                : ConfirmAdditionalConsent?.Invoke(toSelect[0]) == true;
            if (!approved) return;
        }

        _bulkSelecting = true;
        try
        {
            var existingSelected = Rows.Where(row => row.IsSelected).ToArray();
            foreach (var chosen in toSelect)
            {
                foreach (var other in existingSelected)
                {
                    if (other != chosen && other.IsSelected &&
                        (chosen.Item.Policy is not null || other.Item.Policy is not null) &&
                        ResidueOwnershipPolicy.Overlaps(chosen.Item, other.Item))
                        other.IsSelected = false;
                }
                chosen.SelectWithApprovedConsent();
            }
        }
        finally
        {
            _bulkSelecting = false;
        }
        RecountSelected();
    }

    internal bool FilterRow(object item) => item is not ResidueItemRow row || InScope(row) && IsListedLevel(row);

    private bool InScope(ResidueItemRow row) =>
        (registryTab is null || row.Item.IsRegistry == registryTab) && MatchesFilters(row) &&
        MatchesReviewStatusFilter(row) &&
        (_directoryFilter is null || row.Item.IsRegistry || ResiduePathRules.IsSameOrUnder(row.Item.Location, _directoryFilter));

    private bool MatchesReviewStatusFilter(ResidueItemRow row) => _reviewStatusFilterIndex switch
    {
        1 => row.CanSelect,
        2 => !row.CanSelect && !(row.IsMixedContainer && row.ContainedBlockedCount > 0),
        _ => true,
    };

    // A row whose folder is also listed and currently in scope appears only when that folder's contents are open.
    // Filtering out the parent folder reveals matching nested items instead of hiding the whole branch.
    private bool IsListedLevel(ResidueItemRow row)
    {
        if (_directoryFilter is { } open && (string.Equals(row.Item.Location, open, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(row.Item.Investigation?.Parent, open, StringComparison.OrdinalIgnoreCase)))
            return true;
        for (var parent = row.Item.Investigation?.Parent; parent is not null; parent = Path.GetDirectoryName(parent))
            if (_listedFolderRows.TryGetValue(parent, out var folder) && InScope(folder))
                return false;
        return true;
    }

    private bool MatchesFilters(ResidueItemRow row)
    {
        var categoryMatch = SelectedCategory switch
        {
            var label when label == CategoryOptions[1] => row.Category == ResidueCategory.File,
            var label when label == CategoryOptions[2] => row.Category == ResidueCategory.Folder,
            var label when label == CategoryOptions[3] => row.Item.IsRegistry,
            _ => true,
        };

        var confidenceMatch = SelectedConfidence switch
        {
            var label when label == LocalizationService.Source("Message.High") => row.Item.Confidence == ResidueConfidence.High,
            var label when label == LocalizationService.Source("Message.Medium") => row.Item.Confidence == ResidueConfidence.Medium,
            var label when label == LocalizationService.Source("Message.Low") => row.Item.Confidence == ResidueConfidence.Low,
            var label when label == LocalizationService.Source("Message.Protected") => row.Item.Confidence == ResidueConfidence.Protected,
            _ => true,
        };

        return categoryMatch && confidenceMatch;
    }

    /// <summary>Somente itens elegíveis entram na seleção (nunca ambíguos/protegidos).</summary>
    public void SelectEligible(bool select)
    {
        // Em lote, a verificação de sobreposição considera apenas o conjunto já selecionado (O(n·k)),
        // em vez de varrer todas as linhas para cada item (O(n²)).
        _bulkSelecting = true;
        try
        {
            if (select)
            {
                var selected = Rows.Where(row => row.IsSelected).ToList();
                foreach (var row in VisibleBulkRows.OrderBy(row => row.Item.Location.Length))
                {
                    if (HasSelectedOverlap(row, selected)) continue;
                    row.IsSelected = true;
                    selected.Add(row);
                }
            }
            else
            {
                foreach (var row in SelectedEligibleRows.ToArray()) row.IsSelected = false;
            }
        }
        finally
        {
            _bulkSelecting = false;
        }

        RecountSelected();
    }

    private bool HasSelectedOverlap(ResidueItemRow row) =>
        HasSelectedOverlap(row, Rows.Where(other => other.IsSelected).ToArray());

    private static bool HasSelectedOverlap(ResidueItemRow row, IReadOnlyList<ResidueItemRow> selected) =>
        selected.Any(other => other != row &&
            (row.Item.Policy is not null || other.Item.Policy is not null) && ResidueOwnershipPolicy.Overlaps(row.Item, other.Item));

    private void RecountSelected()
    {
        UpdateContainedSelectionCounts();
        SelectedCount = SelectedEligibleRows.Count();
        OnPropertyChanged(nameof(SelectAllEligible));
        OnPropertyChanged(nameof(PolicySelectionText));
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(ReviewOverviewText));
        OnPropertyChanged(nameof(ExecutableSelectionCount));
        CleanupSelectedCommand.NotifyCanExecuteChanged();
    }

    public void HookRowEvents()
    {
        // Chamado após popular as linhas: reconstrói os handlers de seleção.
        foreach (var row in Rows)
        {
            row.ConfirmAdditionalConsent = item => ConfirmAdditionalConsent?.Invoke(item) == true;
            row.ToggleFolderEligible = ToggleFolderEligible;
            row.PropertyChanged -= OnRowPropertyChanged;
            row.PropertyChanged += OnRowPropertyChanged;
        }
    }

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ResidueItemRow.IsSelected) || _bulkSelecting) return;
        if (sender is ResidueItemRow { IsSelected: true } row)
            foreach (var other in Rows.Where(other => other != row && other.IsSelected &&
                (row.Item.Policy is not null || other.Item.Policy is not null) && ResidueOwnershipPolicy.Overlaps(row.Item, other.Item)))
                other.IsSelected = false;
        RecountSelected();
    }

    [RelayCommand]
    private async Task ScanAsync()
    {
        if (IsPostUninstallReview) return;
        if (IsScanning || IsCleaning)
        {
            return;
        }

        // A sessão anterior é cancelada, mas continua responsável por liberar o próprio token.
        _cts?.Cancel();
        var cancellation = new CancellationTokenSource();
        _cts = cancellation;
        var version = ++_scanVersion;
        var ct = cancellation.Token;

        IsScanning = true;
        IsBusy = true;
        ScanSucceeded = false;
        OnPropertyChanged(nameof(ShowFilesEmpty));
        OnPropertyChanged(nameof(ShowRegistryEmpty));
        _protectedMachineCount = 0;
        _programStillInstalled = false;
        StatusText = LocalizationService.Source("Message.ScanningForLeftoversReadOnly");
        CurrentOperation = string.Empty;
        Rows.Clear();
        LogLines.Clear();
        SelectAllEligible = false;
        RecountSelected();

        try
        {
            var result = await _analysis.DetectAsync(_program, _allPrograms, ct).ConfigureAwait(true);
            // Uma varredura mais recente já assumiu a janela; este resultado não pode sobrescrevê-la.
            if (version != _scanVersion || !ReferenceEquals(_cts, cancellation)) return;

            if (result.ScanFailed)
            {
                StatusText = LocalizationService.Source("Message.ScanFailed0", result.Error);
                return;
            }

            _lastScan = result;
            _programStillInstalled = result.ProgramStillInstalled;
            OnPropertyChanged(nameof(ProgramStillInstalled));
            OnPropertyChanged(nameof(FilesEmptyMessage));
            OnPropertyChanged(nameof(RegistryEmptyMessage));
            var rows = new List<ResidueItemRow>(result.Items.Count);
            foreach (var item in result.Items)
            {
                string? unsupported;
                var removable = false;
                if (!IsMachineScope(item))
                {
                    unsupported = _quarantine.DescribeUnsupportedItem(item);
                }
                else if (IsProgramDataFolderCandidate(item))
                {
                    // Rota supervisionada de ProgramData: elegibilidade específica com motivo por item.
                    var block = ProgramDataResiduePolicy.DescribeSupervisedBlock(item, _rules!);
                    removable = block is null;
                    unsupported = block ?? LocalizationService.Source("ResidueAdvanced.Supervised.BatchExcluded");
                }
                else
                {
                    unsupported = LocalizationService.Source("ResidueAdvanced.MachineReadOnly");
                }

                rows.Add(new ResidueItemRow(item, unsupported, removable));
            }

            Rows.ReplaceAll(rows);
            HookRowEvents();
            RecountSelected();
            _protectedMachineCount = Rows.Count(row => !row.CanSelect && IsMachineScope(row.Item));
            ScanSucceeded = true;
            OnPropertyChanged(nameof(ShowFilesEmpty));
            OnPropertyChanged(nameof(ShowRegistryEmpty));
            StatusText = result.ProgramStillInstalled
                ? LocalizationService.Source("Message.AppStillInstalledNoResidues")
                : result.Items.Count == 0
                    ? LocalizationService.Source("Message.NoLikelyLeftoversWereFoundForThisApp")
                    : LocalizationService.Source("Message.PossibleLeftoversFound0ReviewTheClassificationBefore", result.Items.Count);
        }
        catch (OperationCanceledException) when (version == _scanVersion)
        {
            StatusText = LocalizationService.Source("Message.ScanCanceled2");
        }
        catch (Exception ex) when (version == _scanVersion)
        {
            StatusText = LocalizationService.Source("Message.ScanFailed0", ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_cts, cancellation))
                _cts = null;
            cancellation.Dispose();

            if (version == _scanVersion)
            {
                OnPropertyChanged(nameof(ProtectedMachineCount));
                IsScanning = false;
                IsBusy = false;
                OnPropertyChanged(nameof(SummaryText));
            }
        }
    }

    public string SelectionSummary
    {
        get
        {
            var selected = new List<ResidueItemRow>();
            foreach (var row in Rows.Where(row => row.IsSelected && row.CanSelect).OrderBy(row => row.Item.Location.Length))
                if (!selected.Any(other => ResidueOwnershipPolicy.Overlaps(row.Item, other.Item))) selected.Add(row);
            var files = selected.Where(row => !row.Item.IsRegistry).ToArray();
            var bytes = files.Sum(row => Math.Max(0, row.KnownSize ?? 0));
            var size = StorageSize.Format(bytes, LocalizationService.Current.Culture);
            // Legacy results use zero as an unknown-size sentinel; investigation evidence has a nullable length.
            if (files.Any(row => row.KnownSize is null))
                size = LocalizationService.Current.Format("Uninstaller.Review.SizePartial", size);
            var protectedCount = Rows.Count(row => !row.IsMixedContainer &&
                (row.Item.Policy?.Classification == ResiduePolicyClass.Protected ||
                 row.Item.Policy is null && row.Item.Confidence == ResidueConfidence.Protected));
            var inconclusive = Rows.Count(row => row.Item.Policy?.Classification == ResiduePolicyClass.Inconclusive ||
                row.Item.Policy is null && !row.CanSelect && row.Item.Confidence != ResidueConfidence.Protected);
            var consent = Rows.Count(row => row.CanSelect && row.Item.Policy?.RequiresAdditionalConsent == true);
            return LocalizationService.Current.Format("Uninstaller.Review.SelectionSummary",
                files.Count(row => row.Category == ResidueCategory.File), files.Count(row => row.Category == ResidueCategory.Folder),
                selected.Count(row => row.Item.IsRegistry), size, protectedCount, inconclusive, consent);
        }
    }

    public string ReviewOverviewText
    {
        get
        {
            if (!IsPostUninstallReview || Rows.Count == 0) return string.Empty;
            var loc = LocalizationService.Current;
            var eligible = Rows.Count(row => row.CanSelect);
            var confirmed = Rows.Count(row => row.CanSelect && row.Item.Policy?.RequiresAdditionalConsent != true);
            var confirmReq = Rows.Count(row => row.CanSelect && row.Item.Policy?.RequiresAdditionalConsent == true);
            var protectedActual = Rows.Count(row => !row.CanSelect && !row.IsMixedContainer &&
                (row.Item.Policy?.Classification == ResiduePolicyClass.Protected ||
                 row.Item.Policy is null && row.Item.Confidence == ResidueConfidence.Protected));
            var unavailableActual = Rows.Count(row => !row.CanSelect && !row.IsMixedContainer &&
                (row.UnavailableReason is not null || row.Item.Policy?.Classification == ResiduePolicyClass.Unavailable ||
                 row.Item.Policy is { Classification: ResiduePolicyClass.Inconclusive, CanSelect: false }));
            var overview = loc.Format("Uninstaller.Review.Overview",
                eligible, confirmed, confirmReq, protectedActual, unavailableActual, Rows.Count(row => row.IsMixedContainer));
            return _partialFileCoverage || _partialRegistryCoverage
                ? overview + " " + loc["Uninstaller.Review.OverviewPartialSuffix"]
                : overview;
        }
    }

    [RelayCommand]
    private void ClearSelection() => Deselect(_ => true);

    // One recount for the whole batch: recounting after each row made large selections freeze the window.
    private void Deselect(Func<ResidueItemRow, bool> match)
    {
        _bulkSelecting = true;
        try
        {
            foreach (var row in Rows.Where(row => row.IsSelected && match(row)).ToArray()) row.IsSelected = false;
        }
        finally { _bulkSelecting = false; }
        RecountSelected();
    }

    public int ExecutableSelectionCount => SelectedEligibleRows.Count(row => row.CanExecuteCleanup);

    public string PolicySelectionText
    {
        get
        {
            var count = SelectedEligibleRows.Count(row => row.Item.Policy is not null);
            return count > 0 && SelectiveExecution is null
                ? LocalizationService.Source("Uninstaller.Ownership.Selected", count) : string.Empty;
        }
    }

    private bool CanCleanupSelected() => !IsScanning && !IsCleaning && SelectedEligibleRows.Any(row => row.CanExecuteCleanup);

    [RelayCommand(CanExecute = nameof(CanCleanupSelected))]
    private async Task CleanupSelectedAsync()
    {
        var selectedRows = SelectedEligibleRows.Where(row => row.CanExecuteCleanup).ToList();
        var selected = selectedRows.Select(row => row.Item).ToList();
        if (selected.Count == 0 || IsScanning || IsCleaning)
        {
            return;
        }

        // Resumo completo antes de qualquer exclusão + confirmação explícita.
        var description = DescribeQuarantineDestination(selected);
        if (selected.Any(item => item.IsRegistry && item.Policy is not null))
            description += "\n\n" + LocalizationService.Current["Uninstaller.Selective.RegistryKtmNotice"];
        if (selected.Any(item => item.Policy?.Classification == ResiduePolicyClass.Inconclusive))
            description = LocalizationService.Current["Uninstaller.Ownership.InconclusiveWarning"] + "\n\n" + description;
        var request = new ResidueCleanupConfirmationRequest
        {
            Title = LocalizationService.Source("Message.CleanUp0LeftoverItemsFrom1", selected.Count, ProgramDisplayName),
            Description = description,
            Items = selected,
            BlockedReasons = [],
            TotalBytes = selected.Sum(i => i.SizeBytes),
        };

        if (ConfirmHandler is null || !await ConfirmHandler(request).ConfigureAwait(true))
        {
            AppendLog(LocalizationService.Source("Message.TheUserCanceledCleanupBeforeConfirming"));
            return;
        }

        PackageChangeReservation? reservation = null;
        if (IsPostUninstallReview &&
            (_reservePostUninstallCleanup?.Invoke(PackageChangeKind.Uninstall, ProgramDisplayName, out reservation) != true ||
             reservation is null))
        {
            StatusText = LocalizationService.Source("Uninstaller.Residue.ReservationUnavailable");
            AppendLog(StatusText);
            return;
        }
        using var packageLease = reservation;

        var cancellation = new CancellationTokenSource();
        _cts = cancellation;
        var ct = cancellation.Token;

        IsCleaning = true;
        IsBusy = true;
        _removalAttempted = true;
        OnPropertyChanged(nameof(CloseButtonText));
        Progress = 0;
        CurrentOperation = LocalizationService.Source("Message.ValidatingItemsAgain");
        AppendLog(LocalizationService.Source("Message.CleanupStartedItems0", selected.Count));

        var cleanupCompleted = false;
        var reservationCompleted = true;
        var cleanupOperationId = $"uninstall:residue-cleanup:{Guid.NewGuid():N}";
        var removedBefore = _sessionRemovedCount;
        var failedBefore = _sessionFailedCount;
        var blockedBefore = _sessionBlockedCount;
        var cleanupFailedUnexpected = false;
        try
        {
            if (IsPostUninstallReview && SelectiveExecution is { } selective)
            {
                cleanupCompleted = await RunSelectiveAsync(selective, selectedRows, ct).ConfigureAwait(true);
                return;
            }

            var totalSuccess = 0;
            var totalFailed = 0;
            var totalSkipped = 0;

            if (_postUninstallBatchValidation is not null)
            {
                var groups = selectedRows
                    .Where(row => row.PostUninstallTarget is not null)
                    .GroupBy(row => row.PostUninstallTarget!)
                    .ToList();
                var totalApproved = 0;
                var plans = new List<ResidueCleanupPlan>();

                foreach (var group in groups)
                {
                    var target = group.Key;
                    var groupItems = group.Select(r => r.Item).ToList();
                    var plan = await _planner.BuildPlanAsync(target.Program, _allPrograms, groupItems, ct,
                        token => _postUninstallBatchValidation(target, token)).ConfigureAwait(true);
                    foreach (var blocked in plan.Blocked)
                    {
                        totalSkipped++;
                        _sessionBlockedCount++;
                        Post(() =>
                        {
                            AppendLog(LocalizationService.Source("Message.Blocked01", blocked.Item.Location, blocked.Message));
                            if (FindRow(blocked.Item) is { } row) Rows.Remove(row);
                        });
                    }
                    if (!plan.IsEmpty)
                    {
                        plans.Add(plan);
                        totalApproved += plan.Approved.Count;
                    }
                }

                if (totalApproved == 0)
                {
                    AppendLog(LocalizationService.Source("Message.NoItemsWereEligibleAfterValidationCleanupRemoved"));
                    StatusText = LocalizationService.Source("Message.NothingToRemoveValidationBlockedAllSelectedItems");
                    return;
                }

                var completed = 0;
                foreach (var plan in plans)
                {
                    plan.RegistryConsentGranted = true;
                    var report = await Task.Run(() => _executor.ExecuteAsync(
                        plan,
                        onItemCompleted: result => Post(() =>
                        {
                            completed++;
                            Progress = completed * 100.0 / totalApproved;
                            CurrentOperation = $"{result.Item.CategoryLabel}: {result.Outcome switch
                            {
                                ResidueCleanupItemOutcome.Success => LocalizationService.Source("Message.RemovedAfterBackup"),
                                ResidueCleanupItemOutcome.BackupFailed => LocalizationService.Source("Message.KeptBackupFailed"),
                                ResidueCleanupItemOutcome.Failed => LocalizationService.Source("Message.Failed2"),
                                ResidueCleanupItemOutcome.SkippedInvalid => LocalizationService.Source("Message.Blocked"),
                                _ => LocalizationService.Source("Message.Canceled2"),
                            }}";
                            if (FindRow(result.Item) is { } row && result.Outcome == ResidueCleanupItemOutcome.Success)
                                Rows.Remove(row);
                            RecountSelected();
                        }),
                        cancellationToken: ct), CancellationToken.None).ConfigureAwait(true);

                    foreach (var failed in report.Results.Where(r => r.Outcome is ResidueCleanupItemOutcome.BackupFailed or ResidueCleanupItemOutcome.Failed))
                        AppendLog(LocalizationService.Source("Message.Failed01", failed.Item.Location, failed.Message));

                    totalSuccess += report.SuccessCount;
                    totalFailed += report.FailureCount;
                    totalSkipped += report.SkippedCount - plan.Blocked.Count;
                    _sessionRemovedCount += report.SuccessCount;
                    _sessionFailedCount += report.FailureCount;
                    _sessionBlockedCount += Math.Max(0, report.SkippedCount - plan.Blocked.Count);
                    if (report.WasCancelledByUser) _sessionCanceled = true;
                }

                AppendLog(LocalizationService.Source("Message.Complete0Removed1Failed2BlockedOr",
                    totalSuccess, totalFailed, totalSkipped));
                StatusText = totalFailed == 0 && totalSkipped == 0 && !_sessionCanceled
                    ? LocalizationService.Source("Message.CleanupFinishedBackedUpAndRemoved0", totalSuccess)
                    : LocalizationService.Source("Message.CleanupPartiallyCompleted0Removed1Failed2", totalSuccess, totalFailed, totalSkipped);
                cleanupCompleted = totalSuccess == selected.Count && totalFailed == 0 && totalSkipped == 0 && !_sessionCanceled;
            }
            else
            {
                var plan = await _planner.BuildPlanAsync(_program, _allPrograms, selected, ct, _postUninstallValidation).ConfigureAwait(true);
                foreach (var blocked in plan.Blocked)
                {
                    _sessionBlockedCount++;
                    Post(() =>
                    {
                        AppendLog(LocalizationService.Source("Message.Blocked01", blocked.Item.Location, blocked.Message));
                        if (FindRow(blocked.Item) is { } row)
                        {
                            if (_postUninstallValidation is not null) Rows.Remove(row);
                            else row.IsSelected = false;
                        }
                    });
                }

                if (plan.IsEmpty)
                {
                    AppendLog(LocalizationService.Source("Message.NoItemsWereEligibleAfterValidationCleanupRemoved"));
                    StatusText = LocalizationService.Source("Message.NothingToRemoveValidationBlockedAllSelectedItems");
                    return;
                }

                var completed = 0;
                // Fora da thread de UI: a janela continua responsiva e o botão Cancelar funciona.
                plan.RegistryConsentGranted = true;
                var report = await Task.Run(() => _executor.ExecuteAsync(
                    plan,
                    onItemCompleted: result => Post(() =>
                    {
                        completed++;
                        Progress = completed * 100.0 / plan.Approved.Count;
                        CurrentOperation = $"{result.Item.CategoryLabel}: {result.Outcome switch
                        {
                            ResidueCleanupItemOutcome.Success => LocalizationService.Source("Message.RemovedAfterBackup"),
                            ResidueCleanupItemOutcome.BackupFailed => LocalizationService.Source("Message.KeptBackupFailed"),
                            ResidueCleanupItemOutcome.Failed => LocalizationService.Source("Message.Failed2"),
                            ResidueCleanupItemOutcome.SkippedInvalid => LocalizationService.Source("Message.Blocked"),
                            _ => LocalizationService.Source("Message.Canceled2"),
                        }}";
                    }),
                    cancellationToken: ct), CancellationToken.None).ConfigureAwait(true);

                _deferGrouping = true;
                try
                {
                    foreach (var result in report.Results.Where(result => result.Outcome == ResidueCleanupItemOutcome.Success))
                    {
                        if (FindRow(result.Item) is { } row) Rows.Remove(row);
                    }
                }
                finally { FlushDeferredGrouping(); }
                RecountSelected();

                _sessionRemovedCount += report.SuccessCount;
                _sessionFailedCount += report.FailureCount;
                _sessionBlockedCount += Math.Max(0, report.SkippedCount - plan.Blocked.Count);
                if (report.WasCancelledByUser) _sessionCanceled = true;

                foreach (var failed in report.Results.Where(r => r.Outcome is ResidueCleanupItemOutcome.BackupFailed or ResidueCleanupItemOutcome.Failed))
                {
                    AppendLog(LocalizationService.Source("Message.Failed01", failed.Item.Location, failed.Message));
                }

                AppendLog(LocalizationService.Source("Message.Complete0Removed1Failed2BlockedOr",
                    report.SuccessCount, report.FailureCount, report.SkippedCount));
                StatusText = report.IsFullSuccess
                    ? LocalizationService.Source("Message.CleanupFinishedBackedUpAndRemoved0", report.SuccessCount)
                    : LocalizationService.Source("Message.CleanupPartiallyCompleted0Removed1Failed2", report.SuccessCount, report.FailureCount, report.SkippedCount);
                cleanupCompleted = report.IsFullSuccess && report.SuccessCount == selected.Count;
            }
        }
        catch (OperationCanceledException)
        {
            _sessionCanceled = true;
            AppendLog(LocalizationService.Source("Message.CleanupCanceledByTheUserCompletedItemsWere"));
            StatusText = LocalizationService.Source("Message.CleanupCanceledCompletedItemsWerePreserved");
        }
        catch (Exception ex)
        {
            cleanupFailedUnexpected = true;
            AppendLog(LocalizationService.Source("Message.UnexpectedCleanupError0", ex.Message));
            StatusText = LocalizationService.Source("Message.CleanupFailed0", ex.Message);
        }
        finally
        {
            if (reservation is not null)
            {
                try { await reservation.CompleteAsync().ConfigureAwait(true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    reservationCompleted = false;
                    AppendLog(LocalizationService.Source("Uninstaller.Residue.ReservationPending"));
                }
                finally { reservation.Dispose(); }
            }

            if (ReferenceEquals(_cts, cancellation))
            {
                _cts = null;
                cancellation.Dispose();
            }

            IsCleaning = false;
            IsBusy = false;
            CurrentOperation = string.Empty;

            // A autorização vale para uma única execução: nova limpeza exige nova seleção.
            SelectAllEligible = false;
            if (IsPostUninstallReview && SelectiveExecution is not null) ClearSelection();
            await RefreshQuarantineAsync().ConfigureAwait(true);
            OnPropertyChanged(nameof(SummaryText));
            var playedSound = cleanupCompleted && reservationCompleted && !ct.IsCancellationRequested &&
                Sounds?.NotifyTaskCompleted() == true;
            var removedDelta = Math.Max(0, _sessionRemovedCount - removedBefore);
            var failedDelta = Math.Max(0, _sessionFailedCount - failedBefore) + (cleanupFailedUnexpected ? 1 : 0);
            var skippedDelta = Math.Max(0, _sessionBlockedCount - blockedBefore);
            Notifications?.Publish(ModuleNotificationFactory.ForResidueCleanup(
                cleanupOperationId,
                removedDelta,
                failedDelta,
                skippedDelta,
                cancelled: ct.IsCancellationRequested,
                reservationPending: !reservationCompleted,
                alreadyPlayedSound: playedSound));
        }
    }

    private async Task<bool> RunSelectiveAsync(SelectiveResidueExecution selective, IReadOnlyList<ResidueItemRow> rows, CancellationToken token)
    {
        var selected = rows.Select(row => new ReviewedResidueSelection(
            row.PostUninstallTarget ?? throw new InvalidOperationException(), row.Item,
            row.Item.Policy is null || row.Authorizes(row.Item))).ToArray();
        var completed = new List<ResidueCleanupItemResult>();
        ResidueCleanupReport report;
        try
        {
            report = await Task.Run(() => selective.ExecuteAsync(selected,
                (target, ct) => _postUninstallBatchValidation is { } validateBatch ? validateBatch(target, ct) : _postUninstallValidation!(ct),
                ExecuteLegacyReviewedItemAsync,
                result =>
                {
                    completed.Add(result);
                    var done = completed.Count;
                    // Every item is investigated again before it moves, so a large selection needs a visible count.
                    Post(() =>
                    {
                        if (!IsCleaning) return;
                        Progress = done * 100.0 / selected.Length;
                        CurrentOperation = $"{LocalizationService.Source("Message.ValidatingItemsAgain")} {done}/{selected.Length}";
                    });
                }, token), CancellationToken.None).ConfigureAwait(true);
        }
        finally
        {
            _deferGrouping = true;
            try
            {
                foreach (var result in completed)
                {
                    var row = rows.First(r => ReferenceEquals(r.Item, result.Item));
                    AppendLog($"{row.Location} · {result.Message}");
                    if (result.Outcome == ResidueCleanupItemOutcome.Success)
                    {
                        ++_sessionRemovedCount;
                        Rows.Remove(row);
                        if (row.Item.RegistryInvestigation?.TreeProof is not null)
                        {
                            foreach (var child in Rows.Where(child => ReferenceEquals(child.PostUninstallTarget, row.PostUninstallTarget) &&
                                ResidueOwnershipPolicy.Overlaps(child.Item, row.Item)).ToArray())
                                Rows.Remove(child);
                        }
                        if (row.Item.Policy is not null && row.Item.Investigation is { Category: ResidueCategory.Folder, Children.Count: > 0 })
                        {
                            foreach (var child in Rows.Where(child => !child.Item.IsRegistry &&
                                ReferenceEquals(child.PostUninstallTarget, row.PostUninstallTarget) &&
                                ResiduePathRules.IsSameOrUnder(child.Location, row.Location)).ToArray())
                                Rows.Remove(child);
                        }
                    }
                    else if (result.Outcome == ResidueCleanupItemOutcome.SkippedInvalid) ++_sessionBlockedCount;
                    else if (result.Outcome == ResidueCleanupItemOutcome.SkippedCancelled) _sessionCanceled = true;
                    // A partial tree stays listed: prune members that already left disk so counts stay accurate.
                    else if (result.Outcome == ResidueCleanupItemOutcome.PartiallyRemoved)
                    {
                        _sessionCanceled |= token.IsCancellationRequested;
                        if (row.Item.Category == ResidueCategory.Folder)
                        {
                            foreach (var child in Rows.Where(child => !child.Item.IsRegistry &&
                                ReferenceEquals(child.PostUninstallTarget, row.PostUninstallTarget) &&
                                !string.Equals(child.Location, row.Location, StringComparison.OrdinalIgnoreCase) &&
                                ResiduePathRules.IsSameOrUnder(child.Location, row.Location) &&
                                !File.Exists(child.Location) && !Directory.Exists(child.Location)).ToArray())
                                Rows.Remove(child);
                        }
                    }
                    else ++_sessionFailedCount;
                }
            }
            finally { FlushDeferredGrouping(); }
            RecountSelected();
        }
        StatusText = SelectiveResidueExecution.Summary(report);
        AppendLog(StatusText);
        if (!token.IsCancellationRequested)
        {
            var prunes = completed.Where(result => result.Outcome == ResidueCleanupItemOutcome.Success &&
                result.Item.RegistryInvestigation?.CanProveEmptyAfterRemoval == true).ToArray();
            if (prunes.Length > 0)
            {
                try { await ShowPruneChoicesAsync(rows, prunes, token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            }
        }
        return report.IsFullSuccess && report.SuccessCount == rows.Count && !token.IsCancellationRequested;
    }

    private async Task ShowPruneChoicesAsync(IReadOnlyList<ResidueItemRow> selected,
        IReadOnlyList<ResidueCleanupItemResult> removals, CancellationToken token)
    {
        var proved = removals.Where(result => result.QuarantineEntryId is not null)
            .Select(result => result.QuarantineEntryId!.Value).ToHashSet();
        var targets = selected.Where(row => removals.Any(result => ReferenceEquals(result.Item, row.Item)))
            .Select(row => row.PostUninstallTarget!).Distinct();
        foreach (var target in targets)
        {
            var review = _postUninstallBatchValidation is { } batch
                ? await batch(target, token) : await _postUninstallValidation!(token);
            if (token.IsCancellationRequested) return;
            foreach (var item in review.Items.Where(candidate =>
                candidate.RegistryInvestigation?.PruneAfterValue is { } previous && proved.Contains(previous)))
            {
                foreach (var obsolete in Rows.Where(row => ReferenceEquals(row.PostUninstallTarget, target) &&
                    row.Item.Category == ResidueCategory.RegistryKey && ResidueOwnershipPolicy.Overlaps(row.Item, item)).ToArray())
                    Rows.Remove(obsolete);
                Rows.Add(ReviewedRow(target, item, SelectiveExecution?.HasMachineEvidence(target)));
            }
        }
        HookRowEvents();
        RecountSelected();
    }

    private async Task<ResidueCleanupItemResult> ExecuteLegacyReviewedItemAsync(ReviewedResidueSelection choice,
        PostUninstallReview review, CancellationToken token)
    {
        var plan = await _planner.BuildPlanAsync(choice.Target.Program, _allPrograms, [choice.Item], token,
            _ => Task.FromResult(review)).ConfigureAwait(false);
        plan.RegistryConsentGranted = true;
        var report = await _executor.ExecuteAsync(plan, cancellationToken: token).ConfigureAwait(false);
        var result = report.Results.Single();
        return new ResidueCleanupItemResult
        {
            Item = choice.Item, Outcome = result.Outcome, Message = result.Message,
            QuarantineEntryId = result.QuarantineEntryId, RegistryBackupFile = result.RegistryBackupFile,
        };
    }

    private string DescribeQuarantineDestination(IReadOnlyList<ResidueItem> selected)
    {
        if (IsPostUninstallReview && SelectiveExecution is not null && selected.Any(item => item.Policy is not null))
            return LocalizationService.Source("Uninstaller.Selective.Confirmation");
        var description = LocalizationService.Source("Message.FilesAndFoldersWillBeMovedToQuarantine");
        var alternate = selected.Select(_quarantine.AlternateStorage).FirstOrDefault(path => path is not null);
        if (alternate is not null)
        {
            description += Environment.NewLine
                + LocalizationService.Source("Message.Safety.SourceVolumeQuarantine0", alternate);
        }


        return description;
    }

    // ------------------------------------------------------- Remoção supervisionada (ProgramData)

    private bool CanRemoveResidue(ResidueItemRow? row) =>
        !IsScanning && !IsCleaning && row is { CanRemoveSupervised: true, Item.Policy: null };

    /// <summary>
    /// Remoção supervisionada de uma pasta de resíduo em ProgramData: revalidação completa
    /// (re-detecção, confiança alta, mesma impressão digital), política específica de ProgramData,
    /// confirmação explícita com o caminho completo e envio à Lixeira por IFileOperation. Quando a
    /// pasta é protegida, solicita elevação por UAC; falha ou cancelamento NUNCA degrada para
    /// exclusão permanente.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRemoveResidue))]
    private async Task RemoveResidueAsync(ResidueItemRow? row)
    {
        if (row is not { CanRemoveSupervised: true, Item.Policy: null } || _rules is null || IsScanning || IsCleaning)
        {
            return;
        }

        var cancellation = new CancellationTokenSource();
        _cts = cancellation;
        try
        {
            // 0. Identidade do objeto (volume + FileId) capturada ANTES da revalidação: o envio à Lixeira
            // só prossegue se for exatamente este objeto, mesmo que o caminho seja reaproveitado.
            var approved = _remover.CaptureIdentity(row.Item.Location);

            // 1. Revalidação completa pelo plano: re-detecção + confiança alta + mesma impressão digital.
            CurrentOperation = LocalizationService.Source("Message.ValidatingItemsAgain");
            var plan = await _planner.BuildPlanAsync(_program, _allPrograms, [row.Item], cancellation.Token)
                .ConfigureAwait(true);
            if (plan.IsEmpty)
            {
                var reason = plan.Blocked.FirstOrDefault()?.Message
                    ?? LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview");
                AppendLog(LocalizationService.Source("Message.Supervised.ValidateFailed0", reason));
                StatusText = LocalizationService.Source("Message.Supervised.ValidateFailed0", reason);
                return;
            }

            var item = plan.Approved[0];

            // 2. Política de ProgramData sobre o item revalidado (propriedade, escopo, proteção).
            var block = ProgramDataResiduePolicy.DescribeSupervisedBlock(item, _rules);
            if (block is not null)
            {
                AppendLog(LocalizationService.Source("Message.Blocked01", item.Location, block));
                StatusText = block;
                return;
            }

            var path = item.Location;
            IsCleaning = true;
            IsBusy = true;

            // 3. Sessão já pode excluir → envio direto à Lixeira. Senão → elevação por UAC.
            // Ser administrador não garante permissão efetiva sobre a pasta: decide só o acesso real.
            if (_remover.CanDeleteInCurrentSession(path))
            {
                if (approved is null)
                {
                    var changed = LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview");
                    AppendLog(LocalizationService.Source("Message.Supervised.ValidateFailed0", changed));
                    StatusText = LocalizationService.Source("Message.Supervised.ValidateFailed0", changed);
                    return;
                }

                await RemoveDirectlyAsync(item, path, approved, cancellation.Token).ConfigureAwait(true);
            }
            else
            {
                await RemoveWithElevationAsync(item, path).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            AppendLog(LocalizationService.Source("Message.Supervised.Cancelled"));
            StatusText = LocalizationService.Source("Message.Supervised.Cancelled");
        }
        catch (Exception ex)
        {
            AppendLog(LocalizationService.Source("Message.Supervised.Failed0", ex.Message));
            StatusText = LocalizationService.Source("Message.Supervised.Failed0", ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_cts, cancellation))
            {
                _cts = null;
                cancellation.Dispose();
            }

            IsCleaning = false;
            IsBusy = false;
            CurrentOperation = string.Empty;
            RecountSelected();
            OnPropertyChanged(nameof(SummaryText));
        }
    }

    private async Task RemoveDirectlyAsync(ResidueItem item, string path, DirectoryIdentity approved, CancellationToken ct)
    {
        if (!await ConfirmRemovalAsync(item, LocalizationService.Source("Message.Supervised.ConfirmRecycle")).ConfigureAwait(true))
        {
            return;
        }

        ct.ThrowIfCancellationRequested();
        if (!_remover.IsRecycleBinAvailable(path))
        {
            AppendLog(LocalizationService.Source("Message.Supervised.BinUnavailable"));
            StatusText = LocalizationService.Source("Message.Supervised.BinUnavailable");
            await OfferManualRemovalAsync(path).ConfigureAwait(true);
            return;
        }

        CurrentOperation = LocalizationService.Source("Message.Supervised.SendingToRecycleBin");
        var result = await Task.Run(() => _remover.RemoveToRecycleBin(path, approved), CancellationToken.None).ConfigureAwait(true);
        switch (result.Outcome)
        {
            case ProgramDataRemovalOutcome.SentToRecycleBin:
                AppendLog(LocalizationService.Source("Message.Supervised.SentToRecycleBin0", path));
                StatusText = LocalizationService.Source("Message.Supervised.SentToRecycleBin0", path);
                if (FindRow(item) is { } removed)
                {
                    Rows.Remove(removed);
                }
                break;

            case ProgramDataRemovalOutcome.Cancelled:
                AppendLog(LocalizationService.Source("Message.Supervised.Cancelled"));
                StatusText = LocalizationService.Source("Message.Supervised.Cancelled");
                break;

            default:
                AppendLog(LocalizationService.Source("Message.Supervised.Failed0", result.Detail));
                StatusText = LocalizationService.Source("Message.Supervised.Failed0", result.Detail);
                await OfferManualRemovalAsync(result.PreservedPath ?? path).ConfigureAwait(true);
                break;
        }
    }

    private async Task RemoveWithElevationAsync(ResidueItem item, string path)
    {
        if (!await ConfirmRemovalAsync(item, LocalizationService.Source("Message.Supervised.ConfirmElevation")).ConfigureAwait(true))
        {
            return;
        }

        var payload = ResidueRemovalPayload.FromProgram(_program, path);
        if (payload is null)
        {
            AppendLog(LocalizationService.Source("Message.Supervised.ElevationFailed"));
            StatusText = LocalizationService.Source("Message.Supervised.ElevationFailed");
            return;
        }

        var result = await RequestElevation(payload).ConfigureAwait(true);
        switch (result)
        {
            case AdministratorRestartResult.Transferred:
                AppendLog(LocalizationService.Source("Message.Supervised.ElevationTransferred"));
                Post(() =>
                {
                    if (Application.Current is App app) app.ShutdownApplication();
                    else Application.Current?.Shutdown();
                });
                break;

            case AdministratorRestartResult.Cancelled:
                AppendLog(LocalizationService.Source("Message.Supervised.UacCancelled"));
                StatusText = LocalizationService.Source("Message.Supervised.UacCancelled");
                break;

            default:
                AppendLog(LocalizationService.Source("Message.Supervised.ElevationFailed"));
                StatusText = LocalizationService.Source("Message.Supervised.ElevationFailed");
                await OfferManualRemovalAsync(path).ConfigureAwait(true);
                break;
        }
    }

    private async Task<bool> ConfirmRemovalAsync(ResidueItem item, string description)
    {
        var request = new ResidueCleanupConfirmationRequest
        {
            Title = LocalizationService.Source("Message.Supervised.ConfirmTitle0", ProgramDisplayName),
            Description = description,
            Items = [item],
            BlockedReasons = [],
            TotalBytes = item.SizeBytes,
        };

        if (ConfirmHandler is null || !await ConfirmHandler(request).ConfigureAwait(true))
        {
            AppendLog(LocalizationService.Source("Message.TheUserCanceledCleanupBeforeConfirming"));
            return false;
        }

        return true;
    }

    private async Task OfferManualRemovalAsync(string path)
    {
        if (OpenLocationHandler is null || !await OpenLocationHandler(path).ConfigureAwait(true))
        {
            return;
        }

        AppendLog(LocalizationService.Source("Message.Supervised.OpenedLocation0", path));
    }

    // A revalidação recria os itens (novos Ids): casa por identidade de categoria + localização.
    private ResidueItemRow? FindRow(ResidueItem item) =>
        Rows.FirstOrDefault(r => r.Item.Category == item.Category
                                 && r.Item.Is64BitView == item.Is64BitView
                                 && string.Equals(r.Item.Location, item.Location, StringComparison.OrdinalIgnoreCase));

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        try
        {
            _cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Operação já terminou; nada a cancelar.
        }
    }

    private bool CanCancel() => IsScanning || IsCleaning;

    internal async Task LoadRecoveryAsync()
    {
        IsBusy = true;
        try
        {
            if (_remover is WindowsRecycleRemover recycle)
            {
                var restored = await Task.Run(() => recycle.RecoverPendingStaging());
                if (restored > 0) AppendLog(LocalizationService.Source("Message.ItemRestoredToItsOriginalLocation"));
            }
            await RefreshQuarantineAsync(showReceipts: true);
        }
        finally { IsBusy = false; }
    }

    public async Task RefreshQuarantineAsync(bool showReceipts = false)
    {
        var entries = await Task.Run(() => _quarantine.GetEntries()).ConfigureAwait(true);
        QuarantineEntries.Clear();
        foreach (var entry in entries.OrderByDescending(e => e.Timestamp))
        {
            QuarantineEntries.Add(new QuarantineEntryRow(entry, _quarantine.CanRestoreRegistryEntry(entry)));
        }

        if (SelectiveExecution is { } selective)
        {
            try
            {
                // Tree members feed the same assessment that Backups shows; only top-level receipts are listed.
                var all = await Task.Run(() => selective.GetReceipts(includeTreeMembers: true)).ConfigureAwait(true);
                var recoverable = await Task.Run(() => all.Where(r => selective.IsRecoverable(r, all)).ToArray()).ConfigureAwait(true);
                var receipts = showReceipts ? all : all.Where(r => r.TreeId is null).ToArray();
                foreach (var receipt in recoverable.OrderByDescending(r => r.Timestamp))
                {
                    QuarantineEntries.Add(new QuarantineEntryRow(new QuarantineEntry
                    {
                        Id = receipt.Id, Category = receipt.Category,
                        ProgramName = receipt.Program, OriginalPath = receipt.ReviewedPath, Timestamp = receipt.Timestamp,
                    }) { Selective = true });
                }
                if (showReceipts)
                    foreach (var receipt in receipts.OrderBy(r => r.Timestamp).TakeLast(350))
                        AppendLog($"{receipt.OperationId:N} · {receipt.ReviewedPath} · " +
                            LocalizationService.Source($"Uninstaller.Selective.State.{receipt.State}") +
                            (receipt.Message is null ? "" : $" · {receipt.Message}"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or
                System.Text.Json.JsonException or Win32Exception or System.Security.SecurityException)
            {
                AppendLog(LocalizationService.Source("Uninstaller.Selective.JournalUnavailable", ex.Message));
            }
        }

        OnPropertyChanged(nameof(HasQuarantineEntries));
        if (_quarantine.ManifestProblem is { } problem && !LogLines.Contains(problem))
        {
            AppendLog(problem);
        }
    }

    [RelayCommand]
    private async Task RestoreAsync(QuarantineEntryRow? row)
    {
        if (row is null || !row.CanRestore || IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await RestoreEntryAsync(row).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RestoreEntryAsync(QuarantineEntryRow row)
    {
        PackageChangeReservation? reservation = null;
        if (row.Selective && ((ReserveRecovery ?? _reservePostUninstallCleanup)?.Invoke(
                PackageChangeKind.Uninstall, row.ProgramName, out reservation) != true || reservation is null))
        {
            StatusText = LocalizationService.Source("Uninstaller.Residue.ReservationUnavailable");
            return;
        }

        QuarantineRestoreResult firstAttempt;
        var reservationCompleted = true;
        using (reservation)
        {
            try
            {
                firstAttempt = row.Selective
                    ? await Task.Run(() => SelectiveExecution!.RestoreWithHistoryAsync(row.Entry.Id, row.ProgramName,
                        CancellationToken.None)).ConfigureAwait(true)
                    : await Task.Run(() => _quarantine.Restore(row.Entry.Id, overwriteConfirmed: false,
                        CancellationToken.None)).ConfigureAwait(true);
            }
            finally
            {
                if (reservation is not null)
                    try { await reservation.CompleteAsync().ConfigureAwait(true); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                    {
                        reservationCompleted = false;
                        AppendLog(LocalizationService.Source("Uninstaller.Residue.ReservationPending"));
                    }
            }
        }

        // Chave existente nunca é mesclada: a comparação com o backup é manual.
        if (firstAttempt.Status == QuarantineRestoreStatus.ConflictDestinationExists
            && !row.Selective && row.Entry.Category != ResidueCategory.RegistryKey)
        {
            if (AskOverwriteHandler is null || !await AskOverwriteHandler(row.Entry).ConfigureAwait(true))
            {
                AppendLog(LocalizationService.Source("Message.RestoreWasNotConfirmed0", row.Entry.OriginalPath));
                return;
            }

            firstAttempt = await Task.Run(() => _quarantine.Restore(row.Entry.Id, overwriteConfirmed: true, CancellationToken.None))
                .ConfigureAwait(true);
        }

        AppendLog($"{row.Entry.OriginalPath}: {firstAttempt.Message}");
        StatusText = firstAttempt.Status == QuarantineRestoreStatus.Restored
            ? firstAttempt.Message
            : LocalizationService.Source("Message.RestoreDidNotComplete0", firstAttempt.Message);
        var playedSound = firstAttempt.Status == QuarantineRestoreStatus.Restored && reservationCompleted &&
            Sounds?.NotifyTaskCompleted() == true;
        Notifications?.Publish(ModuleNotificationFactory.ForResidueQuarantineRestore(
            $"uninstall:quarantine-restore:{Guid.NewGuid():N}",
            firstAttempt.Status,
            reservationPending: !reservationCompleted,
            alreadyPlayedSound: playedSound));
        await RefreshQuarantineAsync().ConfigureAwait(true);
    }

    private void Post(Action action) => _ui.Post(_ => action(), null);

    private void AppendLog(string line)
    {
        LogLines.Add(line);
        while (LogLines.Count > 400)
        {
            LogLines.RemoveAt(0);
        }
    }
}
