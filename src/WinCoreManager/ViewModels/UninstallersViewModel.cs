using WinCoreManager.Localization;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Notifications;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.ViewModels;

public partial class UninstallersViewModel : ViewModelBase, IModuleActivitySource
{
    private const int MaxLogLines = 600;

    private readonly IProgramInventoryService _inventory;
    private readonly IUninstallPlanner _planner;
    private readonly UninstallBatchRunner _batch;
    private readonly IResidueAnalysisService _residues;
    private readonly IWindowsTools? _windowsTools;
    private readonly Services.Sounds.ISoundService? _sounds;
    internal IOperationNotificationService? Notifications { get; set; }
    private readonly SynchronizationContext _ui;

    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _uninstallCts;
    private CancellationTokenSource? _residueScanCts;
    private int _residueScanVersion;
    private ResidueScanPhase? _lastResiduePhase;
    private long _lastResidueProgressAt;
    private readonly Stopwatch _operationStopwatch = new();
    private DispatcherTimer? _operationTimer;
    private bool _initialized;
    private bool _suspendCatalogRebuild;

    public Func<UninstallConfirmationRequest, Task<bool>>? ConfirmHandler { get; set; }

    /// <summary>Apresenta a confirmação de sucesso e a oferta opcional de busca de resíduos após desinstalação confirmada.</summary>
    public Func<PostUninstallOfferRequest, Task<bool>>? OfferResidueScanHandler { get; set; }

    /// <summary>Abre a janela de limpeza avançada de resíduos (definido pela página, com o dono correto).</summary>
    public Func<InstalledProgram, Task>? ShowResidueScanHandler { get; set; }

    /// <summary>Navega para o Histórico filtrado por desinstalações.</summary>
    internal Action? OpenHistoryRequested { get; set; }

    public UninstallersViewModel(
        IProgramInventoryService inventory,
        IUninstallPlanner planner,
        UninstallBatchRunner batch,
        IResidueAnalysisService residues,
        IWindowsTools? windowsTools = null,
        Services.Sounds.ISoundService? sounds = null)
    {
        Title = LocalizationService.Source("Uninstaller.Title");
        _inventory = inventory;
        _planner = planner;
        _batch = batch;
        _residues = residues;
        _windowsTools = windowsTools;
        _sounds = sounds;
        _ui = new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher);

        Rows.CollectionChanged += (_, _) => NotifySummaryChanged();
        Catalog.CollectionChanged += (_, _) => NotifySummaryChanged();
        LogEntries.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasLog));
    }

    public bool HasLog => LogEntries.Count > 0;

    /// <summary>Inventário técnico completo (todas as entradas do Registro). Nunca é exibido
    /// diretamente: serve às proteções de desinstalação e à contagem técnica.</summary>
    public ObservableCollection<UninstallerItemRow> Rows { get; } = new();

    /// <summary>Catálogo de aplicativos exibido na lista: subconjunto de <see cref="Rows"/>
    /// filtrado pela categoria escolhida e pela busca. É a única fonte da grade.</summary>
    public ObservableCollection<UninstallerItemRow> Catalog { get; } = new();

    internal IReadOnlyList<SortDescription> CatalogSort { get; set; } =
        [new(nameof(UninstallerItemRow.InstallDate), ListSortDirection.Descending)];

    public ObservableCollection<UninstallLogEntry> LogEntries { get; } = new();
    internal IEnumerable<string> LogLines => LogEntries.Select(line => line.Text);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(UninstallSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelUninstallCommand))]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(CanOpenManualResidue))]
    [NotifyCanExecuteChangedFor(nameof(OpenResidueScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeResiduesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ReviewPostUninstallResiduesCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenWindowsInstalledAppsCommand))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    [NotifyPropertyChangedFor(nameof(CancelButtonText))]
    [NotifyPropertyChangedFor(nameof(UninstallSelectedDisabledReason))]
    private bool _isScanning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(UninstallSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelUninstallCommand))]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(ShowOperationProgress))]
    [NotifyPropertyChangedFor(nameof(CanOpenManualResidue))]
    [NotifyCanExecuteChangedFor(nameof(OpenResidueScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeResiduesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ReviewPostUninstallResiduesCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenWindowsInstalledAppsCommand))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    [NotifyPropertyChangedFor(nameof(CancelButtonText))]
    [NotifyPropertyChangedFor(nameof(UninstallSelectedDisabledReason))]
    private bool _isUninstalling;

    [ObservableProperty]
    private int _selectedCount;

    [ObservableProperty]
    private string _searchText = string.Empty;

    /// <summary>Índice do filtro de categoria: 0 Aplicativos, 1 Segundo plano, 2 Ferramentas de
    /// desenvolvimento, 3 Todos os aplicativos, 4 Componentes técnicos (avançado).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    private int _selectedFilterIndex;

    partial void OnSelectedFilterIndexChanged(int value)
    {
        RebuildCatalog();
    }

    [ObservableProperty]
    private string _statusText = LocalizationService.Source("Message.Loading");

    [ObservableProperty]
    private string _currentOperation = string.Empty;

    [ObservableProperty]
    private double _uninstallProgress;

    [ObservableProperty]
    private string _operationPhaseTitle = string.Empty;

    [ObservableProperty]
    private string _operationItemText = string.Empty;

    [ObservableProperty]
    private string _operationLocationText = string.Empty;

    /// <summary>Contadores da fonte atual (processados/encontrados) sem estimativas fictícias.</summary>
    [ObservableProperty]
    private string _operationDetailText = string.Empty;

    [ObservableProperty]
    private string _operationElapsedText = string.Empty;

    [ObservableProperty]
    private string _operationProgressCountText = string.Empty;

    [ObservableProperty]
    private double _operationProgressValue;

    [ObservableProperty]
    private bool _isOperationProgressIndeterminate = true;

    [ObservableProperty]
    private bool _isStoppingAfterCurrent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyStateTitle))]
    [NotifyPropertyChangedFor(nameof(UninstallSelectedDisabledReason))]
    [NotifyCanExecuteChangedFor(nameof(UninstallSelectedCommand))]
    private bool _scanFailed;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UninstallSelectedCommand))]
    [NotifyPropertyChangedFor(nameof(CanOpenManualResidue))]
    [NotifyPropertyChangedFor(nameof(UninstallSelectedDisabledReason))]
    [NotifyCanExecuteChangedFor(nameof(OpenResidueScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeResiduesCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenWindowsInstalledAppsCommand))]
    private bool _applicationBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UninstallSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenWindowsInstalledAppsCommand))]
    [NotifyPropertyChangedFor(nameof(UninstallSelectedDisabledReason))]
    [NotifyPropertyChangedFor(nameof(CanOpenManualResidue))]
    [NotifyCanExecuteChangedFor(nameof(OpenResidueScanCommand))]
    private bool _maintenanceRunning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeResiduesCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenResidueScanCommand))]
    [NotifyPropertyChangedFor(nameof(HasSelectedRow))]
    [NotifyPropertyChangedFor(nameof(UninstallSelectedDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ShowWindowsUninstall))]
    [NotifyCanExecuteChangedFor(nameof(OpenWindowsInstalledAppsCommand))]
    private UninstallerItemRow? _selectedRow;

    public bool HasSelectedRow => SelectedRow is not null;
    public bool ShowWindowsUninstall => SelectedRow?.NeedsWindowsUninstall == true;

    private bool CanOpenWindowsInstalledApps() => ShowWindowsUninstall && !IsBusy && !ApplicationBusy && !MaintenanceRunning
        && PackageChangesBlocked?.Invoke() != true && PendingRecoveryNotice is null && PackageActivityReason?.Invoke() is null
        && _windowsTools?.IsAvailable(WindowsTool.InstalledApps) == true;

    [RelayCommand(CanExecute = nameof(CanOpenWindowsInstalledApps))]
    private void OpenWindowsInstalledApps()
    {
        if (CanOpenWindowsInstalledApps())
            StatusText = _windowsTools!.Open(WindowsTool.InstalledApps).Message;
    }

    [ObservableProperty]
    private string _residueReport = string.Empty;

    public bool IsRunning => IsScanning || IsUninstalling || IsAnalyzingPostUninstall;

    /// <summary>Inventário, desinstalação e análise de resíduos. Fila agendada e revisão manual não contam.</summary>
    private readonly ModuleActivityRun _activity = new(ModuleIcon.Uninstaller);

    public ModuleActivityTracker Activity => _activity.Tracker;

    public bool IsBusy => IsRunning;
    public bool ShowOperationProgress => IsUninstalling || IsAnalyzingPostUninstall;
    public bool CanOpenManualResidue => !IsBusy && !ApplicationBusy && !MaintenanceRunning;

    public bool HasRows => Catalog.Count > 0;

    public bool ShowEmptyState => !IsScanning && Catalog.Count == 0;

    public string EmptyStateTitle => ScanFailed ? LocalizationService.Source("Message.ScanUnavailable") : LocalizationService.Source("Message.InstalledPrograms");

    public string CancelButtonText => IsAnalyzingPostUninstall
        ? LocalizationService.Source("Uninstaller.Progress.CancelAnalysis")
        : IsUninstalling
            ? LocalizationService.Source("Message.StopAfterCurrent")
            : LocalizationService.Source("Message.CancelScan");

    partial void OnSearchTextChanged(string value)
    {
        RebuildCatalog();
    }

    /// <summary>Reconstrói o catálogo exibido a partir do inventário. Chamado após cada
    /// varredura e a cada mudança de filtro ou busca — a grade nunca lê o inventário bruto.</summary>
    private void RebuildCatalog()
    {
        if (_suspendCatalogRebuild)
        {
            return;
        }

        var visible = Rows.Where(FilterRow).ToList();
        var selectedRow = SelectedRow;
        foreach (var row in Rows.Where(row => row.IsSelected).Except(visible))
        {
            row.IsSelected = false;
        }

        Catalog.Clear();
        foreach (var row in visible)
        {
            Catalog.Add(row);
        }

        // A seleção de detalhes acompanha o catálogo: nada de painel apontando para item oculto.
        SelectedRow = selectedRow is not null && Catalog.Contains(selectedRow) ? selectedRow : null;

        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(AllSelected));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(InventoryText));
        RecountSelected();

        if (!IsScanning && !ScanFailed)
        {
            StatusText = DescribeCatalog();
        }
    }

    /// <summary>Resumo do que está na tela, sempre medido no catálogo — nunca no inventário.</summary>
    private string DescribeCatalog()
    {
        return SelectedFilterIndex == 4
            ? LocalizationService.Source("Message.TechnicalComponentsInAdvancedView01", Catalog.Count, Rows.Count)
            : LocalizationService.Source("Message.AppsListed01", Catalog.Count, Rows.Count);
    }

    private bool FilterRow(UninstallerItemRow row)
    {
        if (!MatchesFilter(row.Classification.Category, row.Classification.Policy, SelectedFilterIndex))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(SearchText))
        {
            return true;
        }

        var term = SearchText.Trim();
        return row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
               || row.Publisher.Contains(term, StringComparison.OrdinalIgnoreCase)
               || row.DisplayVersion.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Filtro de categoria (puro, testável): busca sempre respeita o filtro escolhido.
    /// Entradas protegidas (Blocked) saem de todas as listas de aplicativos e ficam apenas na
    /// visão técnica; visibilidade nunca altera a política de remoção.</summary>
    internal static bool MatchesFilter(ProgramCategory category, RemovalPolicy policy, int filterIndex)
    {
        var protegido = policy is RemovalPolicy.Blocked;
        return filterIndex switch
        {
            1 => !protegido && category is ProgramCategory.BackgroundApplication,
            2 => !protegido && category is ProgramCategory.DeveloperTool,
            // "Todos os aplicativos": tudo com cara de aplicativo, inclusive não classificados.
            3 => !protegido && category is not (ProgramCategory.SystemComponent or ProgramCategory.SharedDependency),
            4 => protegido || category is ProgramCategory.SystemComponent or ProgramCategory.SharedDependency,
            // Padrão "Aplicativos": lista principal sem itens técnicos nem protegidos.
            _ => !protegido && category is ProgramCategory.UserApplication
                    or ProgramCategory.BackgroundApplication
                    or ProgramCategory.DeveloperTool,
        };
    }

    /// <summary>Linhas exibidas no catálogo atual (o inventário completo permanece em Rows).</summary>
    internal IReadOnlyList<UninstallerItemRow> VisibleRows => Catalog;

    /// <summary>Contador de exibição: aplicativos na lista e componentes técnicos que ficaram
    /// fora dela. Mede o catálogo (o que a grade mostra), nunca o inventário bruto.</summary>
    public string SummaryText
    {
        get
        {
            var visibleApps = Catalog.Count(r => !r.IsTechnical);
            var visibleTechnical = Catalog.Count(r => r.IsTechnical);
            var totalTechnical = Rows.Count(r => r.IsTechnical);

            if (SelectedFilterIndex == 4)
            {
                var totalApps = Rows.Count(r => !r.IsTechnical);
                return LocalizationService.Source("Message.0TechnicalComponentsShown1AppsHidden", visibleTechnical, totalApps - visibleApps);
            }

            return LocalizationService.Source("Message.0Apps1TechnicalComponentsHidden", visibleApps, totalTechnical - visibleTechnical);
        }
    }

    /// <summary>Contagem técnica do inventário completo (não é a lista de aplicativos).</summary>
    public string InventoryText
    {
        get
        {
            var technical = Rows.Count(r => r.IsTechnical);
            return LocalizationService.Source("Message.0TechnicalInventoryEntries1ComponentsOrDependencies", Rows.Count, technical);
        }
    }

    public int AppCount => Rows.Count(row => !row.IsTechnical);
    public int TechnicalCount => Rows.Count(row => row.IsTechnical);

    private void NotifySummaryChanged()
    {
        OnPropertyChanged(nameof(AppCount));
        OnPropertyChanged(nameof(TechnicalCount));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(AllSelected));
        OnPropertyChanged(nameof(CanSelectAll));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(InventoryText));
    }

    private void RecountSelected()
    {
        SelectedCount = Catalog.Count(IsMarked);
        CheckScheduledSelection();
        OnPropertyChanged(nameof(AllSelected));
        OnPropertyChanged(nameof(CanSelectAll));
        OnPropertyChanged(nameof(UninstallSelectedDisabledReason));
        UninstallSelectedCommand.NotifyCanExecuteChanged();
    }

    private static bool IsMarked(UninstallerItemRow row) => row.IsSelected && row.CanSelect;

    partial void OnSelectedRowChanged(UninstallerItemRow? value)
    {
        ResidueReport = string.Empty;
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (_initialized || IsBusy)
        {
            return;
        }

        await ScanAsync().ConfigureAwait(true);
    }

    // The residue classification compares the target with the other installed programs, so the inventory is
    // read first when this session never opened the Uninstaller (B1). Already loaded rows are reused as they are.
    internal async Task<IReadOnlyList<InstalledProgram>> ProgramsForResidueAnalysisAsync()
    {
        await LoadAsync().ConfigureAwait(true);
        return Rows.Select(row => row.Program).ToList();
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task RefreshAsync()
    {
        if (CanRefresh()) await ScanAsync().ConfigureAwait(true);
    }

    private bool CanRefresh() => !IsBusy;

    public bool AllSelected
    {
        get => CanSelectAll && Catalog.Where(row => row.IsBatchSelectable).All(IsMarked);
        set
        {
            // "Selecionar todos" atinge apenas as linhas visíveis e efetivamente elegíveis;
            // itens bloqueados e itens de revisão nunca entram na seleção em lote.
            foreach (var row in Catalog)
            {
                row.IsSelected = value && row.IsBatchSelectable;
            }

            RecountSelected();
        }
    }

    public bool CanSelectAll => Catalog.Any(row => row.IsBatchSelectable);

    private string? GetUnavailableReason(UninstallPlan plan) => plan.IsExecutable
        ? _batch.GetLaunchRestriction(plan)
        : plan.NotExecutableReason ?? LocalizationService.Source("Message.Unsupported");

    [RelayCommand(CanExecute = nameof(CanUninstallSelected))]
    private async Task UninstallSelectedAsync()
    {
        if (!CanUninstallSelected()) return;

        var selected = Catalog.Where(IsMarked).ToList();
        if (selected.Count == 0) return;

        var plans = selected.Select(row => _planner.CreatePlan(row.Program, silentPreferred: false)).ToList();
        var unavailable = await _batch.CheckConsentPlansAsync(plans).ConfigureAwait(true);
        if (unavailable.Count > 0)
        {
            // O estado mudou entre a seleção e o consentimento: somente as entradas afetadas são
            // interrompidas e explicadas; as independentes e válidas seguem para a confirmação.
            var refusedPlans = new HashSet<UninstallPlan>(unavailable.Select(entry => entry.Plan));
            var refusedPrograms = new HashSet<InstalledProgram>(unavailable.Select(entry => entry.Plan.Program));
            foreach (var entry in unavailable)
            {
                AppendLog($"{entry.Plan.Program.Name}: {entry.Reason}");
                if (selected.FirstOrDefault(row => ReferenceEquals(row.Program, entry.Plan.Program)) is { } row)
                    row.MarkUnavailable(entry.Reason);
            }

            selected = selected.Where(row => !refusedPrograms.Contains(row.Program)).ToList();
            plans = plans.Where(plan => !refusedPlans.Contains(plan)).ToList();
            if (plans.Count == 0)
            {
                await ScanAsync();
                return;
            }

            RecountSelected();
        }

        var warnings = plans.SelectMany(plan => plan.Warnings).Distinct(StringComparer.Ordinal).ToList();
        if (plans.Any(plan => MachineUninstallPolicy.IsMachine(plan.Program)))
            warnings.Add(LocalizationService.Source("Message.Uninstaller.UacWarning"));

        var request = new UninstallConfirmationRequest
        {
            Title = UninstallConfirmationRequest.DescribeTitle(plans),
            Description = plans.Count == 1 ? "" : LocalizationService.Source("Message.OfficialUninstallersWillRunOneAtATime"),
            Effects = plans.Count == 1
                ? LocalizationService.Source("Uninstaller.Confirm.OfficialEffects")
                : LocalizationService.Source("Message.OfficialUninstallersRunOneAtATimeApps"),
            Warnings = warnings,
            ItemCount = plans.Count,
            Programs = plans.Select(plan => plan.Program).ToList(),
            Plans = plans,
        };

        if (ConfirmHandler is null || !await ConfirmHandler(request).ConfigureAwait(true))
        {
            AppendLog(LocalizationService.Source("Message.TheUserCanceledUninstallBeforeConfirming"));
            return;
        }

        if (UninstallSelectedDisabledReason is { } disabledReason)
        {
            AppendLog(disabledReason);
            return;
        }
        if (!selected.SequenceEqual(Catalog.Where(IsMarked)))
        {
            AppendLog(LocalizationService.Source("Message.Uninstaller.SelectionChanged"));
            return;
        }
        foreach (var plan in plans) plan.ConsentGranted = true;
        PackageChangeReservation? reservation = null;
        var reserve = ReserveFor(plans, request.Title, TryReservePackageChange);
        if (reserve is not null && !reserve(PackageChangeKind.Uninstall,
            plans.Count == 1 ? plans[0].Program.Name : request.Title, out reservation))
        {
            NotifyPackageChangeState();
            AppendLog(UninstallSelectedDisabledReason ?? ServicingBusyReason ?? ReservationUnavailableReason());
            return;
        }
        await ExecuteReservedAsync(selected, plans, request, reservation, notifyCompletion: unavailable.Count == 0);
    }

    /// <summary>Runs confirmed plans under a reservation already held; manual and scheduled uninstalls share it.</summary>
    private async Task ExecuteReservedAsync(List<UninstallerItemRow> selected, List<UninstallPlan> plans,
        UninstallConfirmationRequest request, PackageChangeReservation? reservation, bool notifyCompletion)
    {
        using var packageLease = reservation;
        ScheduleNotice = string.Empty;
        FinalSummary = null;
        PostUninstallResults.Clear();

        foreach (var row in selected)
            row.Status = UninstallRowStatus.Queued;

        var cancellation = new CancellationTokenSource();
        _uninstallCts = cancellation;
        var ct = cancellation.Token;

        IsUninstalling = true;
        IsStoppingAfterCurrent = false;
        UninstallProgress = 0;
        OperationProgressValue = 0;
        IsOperationProgressIndeterminate = true;
        OperationPhaseTitle = LocalizationService.Source("Uninstaller.Progress.Running");
        OperationItemText = FormatBatchItem(1, selected.Count, selected[0].Name);
        OperationLocationText = string.Empty;
        OperationProgressCountText = selected.Count > 1
            ? LocalizationService.Source("UpdateOperation.Progress.Queue", 0, selected.Count)
            : string.Empty;
        CurrentOperation = LocalizationService.Source("Message.Uninstalling0", selected[0].Name);
        StartOperationTimer();
        AppendLog(LocalizationService.Source("Message.UninstallStartedApps0", selected.Count));

        var batchStarted = false;
        UninstallBatchReport? report = null;
        IReadOnlyList<PostUninstallTarget> residueTargets = [];
        var hasInterrupted = false;
        var cancelledBeforeFinish = false;
        var completedNormally = false;
        try
        {
            residueTargets = await CaptureResidueTargetsAsync(request.Programs, ct);
            var completed = 0;
            batchStarted = true;
            report = await _batch.RunAsync(
                request.Programs,
                onLog: line => Post(() => AppendLog(line)),
                onItemCompleted: result => Post(() =>
                {
                    completed++;
                    var row = selected.FirstOrDefault(r => r.Program == result.Program);
                    if (row is not null)
                    {
                        row.Status = result.Outcome switch
                        {
                            UninstallOutcome.Success => UninstallRowStatus.Success,
                            UninstallOutcome.SuccessRebootRequired => UninstallRowStatus.SuccessRebootRequired,
                            UninstallOutcome.Failure => UninstallRowStatus.Failed,
                            UninstallOutcome.Cancelled => UninstallRowStatus.Cancelled,
                            UninstallOutcome.Interrupted => UninstallRowStatus.Interrupted,
                            _ => UninstallRowStatus.NotExecutable,
                        };
                    }

                    UninstallProgress = completed * 100.0 / selected.Count;
                    OperationProgressValue = UninstallProgress;
                    if (selected.Count > 1)
                    {
                        OperationProgressCountText = LocalizationService.Source("UpdateOperation.Progress.Queue", completed, selected.Count);
                    }
                    CurrentOperation = $"{result.Program.Name}: {LocalizationService.Current[result.OutcomeLabelKey]}";
                    RecountSelected();
                }),
                cancellationToken: ct,
                reviewConfirmed: selected.Count == 1, reservation: reservation, confirmedPlans: plans,
                onTechnicalOutput: line => Post(() => AppendLog(line, isTechnical: true)),
                onProgress: update => Post(() => UpdateUninstallStage(update)),
                residueSnapshots: SavedResidueSnapshots(residueTargets)).ConfigureAwait(true);

            hasInterrupted = report.Results.Any(result => result.Outcome == UninstallOutcome.Interrupted);
            if (hasInterrupted)
            {
                foreach (var row in selected.Where(row => row.Status == UninstallRowStatus.Queued))
                    row.Status = UninstallRowStatus.Idle;
                AppendLog(LocalizationService.Source("Message.ExternalProcessObservationEnded"));
            }
            else
            {
                if (reservation is not null) await reservation.CompleteAsync();
                AppendLog(LocalizationService.Source("Message.Complete0Succeeded1Failed2Canceled3",
                    report.SuccessCount, report.FailureCount, report.CancelledCount, report.NotExecutableCount));
                reservation?.Dispose(); // Release the package lock before refreshing UI or showing post-uninstall offer.
                completedNormally = true;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            cancelledBeforeFinish = true;
            if (!batchStarted && reservation is not null) await reservation.CompleteAsync();
            foreach (var row in selected.Where(row => row.Status == UninstallRowStatus.Queued))
                row.Status = UninstallRowStatus.Cancelled;
            AppendLog(LocalizationService.Source("Message.TheUserCanceledBeforeCompletion"));
        }
        catch (Exception ex)
        {
            DiagnosticTrace.Operation("uninstall.batch", ex, "inventory will refresh");
            AppendLog(LocalizationService.Source("Message.UnexpectedUninstallError0", DiagnosticTrace.SafeReason(ex)));
            foreach (var row in selected.Where(r => r.Status is UninstallRowStatus.Queued or UninstallRowStatus.Running))
            {
                row.Status = UninstallRowStatus.Failed;
            }
        }
        finally
        {
            var shuttingDown = ShutdownPending?.Invoke() == true;
            try
            {
                if (!shuttingDown)
                {
                    OperationPhaseTitle = LocalizationService.Source("Uninstaller.Progress.Confirming");
                    await ScanAsync(selected);
                }
            }
            finally
            {
                StopOperationTimer();
                if (!completedNormally || cancellation.IsCancellationRequested || hasInterrupted)
                    _activity.MarkIncomplete();
                IsUninstalling = false;
                IsStoppingAfterCurrent = false;
                if (ReferenceEquals(_uninstallCts, cancellation))
                {
                    _uninstallCts = null;
                    cancellation.Dispose();
                }
                UninstallProgress = 100;
                OperationProgressValue = 0;
                OperationPhaseTitle = string.Empty;
                OperationItemText = string.Empty;
                OperationLocationText = string.Empty;
                OperationProgressCountText = string.Empty;
                CurrentOperation = string.Empty;
                RecountSelected();
            }
        }

        var operationId = $"uninstall:{Guid.NewGuid():N}";
        if (report is not null)
        {
            // One effect for the whole batch, only when every requested item succeeded.
            var playedSound = false;
            if (notifyCompletion && completedNormally && report.Results.Count == request.Programs.Count &&
                Services.Sounds.SoundCompletionPolicy.AllSucceeded(report.SuccessCount, report.FailureCount,
                    report.CancelledCount, report.NotExecutableCount) && !hasInterrupted && !cancellation.IsCancellationRequested)
                playedSound = _sounds?.NotifyTaskCompleted() == true;
            Notifications?.Publish(ModuleNotificationFactory.ForUninstall(
                operationId, report, cancelledBeforeFinish: false, alreadyPlayedSound: playedSound));
            if (ShutdownPending?.Invoke() != true)
                await HandlePostUninstallFlowAsync(report, residueTargets, hasInterrupted).ConfigureAwait(true);
        }
        else if (cancelledBeforeFinish)
        {
            Notifications?.Publish(ModuleNotificationFactory.ForUninstall(
                operationId, report: null, cancelledBeforeFinish: true, alreadyPlayedSound: false));
            BuildCancelledBeforeStartSummary(request.Programs);
        }
        else
        {
            Notifications?.Publish(ModuleNotificationFactory.ForUninstall(
                operationId, report: null, cancelledBeforeFinish: false, alreadyPlayedSound: false));
        }
    }

    private void UpdateUninstallStage(UninstallProgressUpdate update)
    {
        OperationItemText = FormatBatchItem(update.Index, update.Total, update.Program.Name);
        if (IsStoppingAfterCurrent)
        {
            OperationPhaseTitle = LocalizationService.Source("Uninstaller.Progress.StoppingAfterCurrent");
            return;
        }

        OperationPhaseTitle = update.Stage switch
        {
            UninstallProgressStage.AwaitingUac => LocalizationService.Source("Uninstaller.Progress.AwaitingUac"),
            UninstallProgressStage.WaitingDelegated => LocalizationService.Source("Uninstaller.Progress.WaitingDelegated"),
            UninstallProgressStage.ConfirmingResult => LocalizationService.Source("Uninstaller.Progress.Confirming"),
            _ => LocalizationService.Source("Uninstaller.Progress.Running"),
        };
        CurrentOperation = $"{OperationPhaseTitle} — {update.Program.Name}";
    }

    private static string FormatBatchItem(int index, int total, string appName) => total > 1
        ? LocalizationService.Source("Uninstaller.Progress.BatchItem", index, total, appName)
        : appName;

    private void StartOperationTimer()
    {
        _operationStopwatch.Restart();
        UpdateOperationElapsed();
        _operationTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background,
            (_, _) => UpdateOperationElapsed(), Dispatcher.CurrentDispatcher);
        _operationTimer.Start();
    }

    private void StopOperationTimer()
    {
        _operationTimer?.Stop();
        _operationStopwatch.Stop();
        OperationElapsedText = string.Empty;
    }

    private void UpdateOperationElapsed()
    {
        var elapsed = _operationStopwatch.Elapsed;
        var formatted = elapsed.TotalHours >= 1
            ? $"{(int)elapsed.TotalHours:D2}:{elapsed.Minutes:D2}:{elapsed.Seconds:D2}"
            : $"{elapsed.Minutes:D2}:{elapsed.Seconds:D2}";
        OperationElapsedText = LocalizationService.Source("Uninstaller.Progress.Elapsed", formatted);
    }

    internal Func<bool>? PackageChangesBlocked { get; set; }
    internal Func<string?>? PendingPackageChangeHint { get; set; }
    internal Func<string?>? PackageActivityReason { get; set; }
    internal Action? NavigateToPackageRecovery { get; set; }
    internal TryReserveOperation? TryReservePackageChange { get; set; }
    internal WindowsServicingGate? ServicingGate { get; set; }

    private string? ServicingBusyReason => ServicingGate?.Owner is { } owner
        ? LocalizationService.Source("Message.Servicing.Busy", owner) : null;

    // Official Windows app removal may query or remove provisioned packages through DISM; other uninstallers never do.
    internal TryReserveOperation? ReserveFor(IEnumerable<UninstallPlan> plans, string owner, TryReserveOperation? reserve) =>
        reserve is not null && ServicingGate is { } gate && plans.Any(plan => plan.Method == UninstallMethod.CurrentUserAppx)
            ? gate.Around(reserve, owner) : reserve;

    public string? PendingRecoveryNotice => PendingPackageChangeHint?.Invoke();

    [RelayCommand]
    private void OpenPackageRecovery() => NavigateToPackageRecovery?.Invoke();

    internal void NotifyPackageChangeState()
    {
        RetryScheduled();
        OnPropertyChanged(nameof(PendingRecoveryNotice));
        OnPropertyChanged(nameof(UninstallSelectedDisabledReason));
        UninstallSelectedCommand.NotifyCanExecuteChanged();
        OpenWindowsInstalledAppsCommand.NotifyCanExecuteChanged();
    }

    private static string ReservationUnavailableReason() => LocalizationService.Source(WinGetNative.WindowsInstallerBusy()
        ? "Message.PackageAction.WindowsInstallerBusy" : "Message.Uninstaller.ReservationUnavailable");

    private bool CanUninstallSelected() => UninstallSelectedDisabledReason is null;

    public string? UninstallSelectedDisabledReason => DisabledReason(ignoreUpdateQueue: false);

    /// <param name="ignoreUpdateQueue">True only when the update queue is the sole package holder (S1 scheduling).</param>
    private string? DisabledReason(bool ignoreUpdateQueue)
    {
        {
            if (PendingRecoveryNotice is { } pending)
                return pending + "\n" + LocalizationService.Source("Message.PackageAction.OpenUpdates");
            if (MaintenanceRunning) return LocalizationService.Source("Message.PackageAction.Maintenance");
            if (IsScanning) return LocalizationService.Source("Message.ScanningInstalledApps");
            if (IsUninstalling) return LocalizationService.Source("Message.Uninstaller.OperationRunning");
            if (!ignoreUpdateQueue && PackageActivityReason?.Invoke() is { } activity) return activity;
            if (!ignoreUpdateQueue && (ApplicationBusy || PackageChangesBlocked?.Invoke() == true))
                return LocalizationService.Source("Message.PackageAction.Busy");
            if (ScanFailed) return LocalizationService.Source("Message.PackageAction.InventoryUnavailable");
            if (SelectedCount > 1 && Catalog.Any(row => IsMarked(row) && !row.IsBatchSelectable))
                return LocalizationService.Source("Message.Uninstaller.ReviewIndividually");
            if (SelectedCount > 0) return null;
            if (SelectedRow?.UnavailableReason is { } reason) return reason;
            return LocalizationService.Source(SelectedRow?.Classification.Policy == RemovalPolicy.Blocked
                ? "Message.PackageAction.Protected" : "Message.Uninstaller.NoSelection");
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void CancelUninstall()
    {
        _activity.RequestCancel();
        if (IsUninstalling && !IsAnalyzingPostUninstall)
        {
            IsStoppingAfterCurrent = true;
            OperationPhaseTitle = LocalizationService.Source("Uninstaller.Progress.StoppingAfterCurrent");
        }

        try
        {
            _scanCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // A varredura já terminou; nada a cancelar.
        }

        try
        {
            _uninstallCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // A desinstalação já terminou; nada a cancelar.
        }

        try
        {
            _residueScanCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // A análise de resíduos já terminou; nada a cancelar.
        }
    }

    private bool CanCancel() => IsBusy;

    [RelayCommand(CanExecute = nameof(CanAnalyzeResidues))]
    private async Task AnalyzeResiduesAsync()
    {
        if (SelectedRow is null)
        {
            return;
        }

        var program = SelectedRow.Program;
        ResidueReport = LocalizationService.Source("Message.ScanningForLeftoversReadOnly");
        try
        {
            var report = await _residues.AnalyzeAsync(program).ConfigureAwait(true);
            if (report.ScanFailed)
            {
                ResidueReport = LocalizationService.Source("Message.ScanFailed0", report.Error);
                return;
            }

            var lines = new List<string>
            {
                LocalizationService.Source("Message.PreviewOnlyThisStepRemovesNothing"),
            };

            if (report.LocationExists)
            {
                lines.Add(LocalizationService.Source("Message.InstallationFolderFound0FilesIn1Subfolders", report.FileCount, report.DirectoryCount, report.TotalBytesLabel));
            }
            else if (report.InstallLocation.Length > 0)
            {
                lines.Add(LocalizationService.Source("Message.TheSpecifiedInstallationFolderNoLongerExists"));
            }
            else
            {
                lines.Add(LocalizationService.Source("Message.ThisEntryHasNoInstallationFolder"));
            }

            lines.Add(report.RegistryKeyStillPresent
                ? LocalizationService.Source("Message.TheUninstallKeyIsStillInTheRegistry")
                : LocalizationService.Source("Message.TheUninstallKeyIsMissingFromTheRegistry"));

            ResidueReport = string.Join(Environment.NewLine, lines);
        }
        catch (Exception ex)
        {
            ResidueReport = LocalizationService.Source("Message.ScanFailed0", ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenSelectedResidueScan))]
    private async Task OpenResidueScanAsync()
    {
        if (SelectedRow is null || !CanOpenManualResidue || ShowResidueScanHandler is null)
        {
            return;
        }

        // Janela modal: impede limpeza e desinstalação simultâneas.
        await ShowResidueScanHandler(SelectedRow.Program).ConfigureAwait(true);
    }

    private bool CanAnalyzeResidues() => SelectedRow is not null && !IsBusy;
    private bool CanOpenSelectedResidueScan() => SelectedRow is not null && CanOpenManualResidue;

    private void Post(Action action)
    {
        _ui.Post(_ => action(), null);
    }

    private void AppendLog(string line, bool isTechnical = false)
    {
        LogEntries.Add(new UninstallLogEntry(line, isTechnical));
        while (LogEntries.Count > MaxLogLines)
        {
            LogEntries.RemoveAt(0);
        }
    }

    private async Task ScanAsync(IReadOnlyList<UninstallerItemRow>? completedRows = null)
    {
        _scanCts?.Cancel();
        _scanCts?.Dispose();
        var cancellation = new CancellationTokenSource();
        _scanCts = cancellation;
        var ct = cancellation.Token;

        IsScanning = true;
        ScanFailed = false;
        StatusText = LocalizationService.Source("Message.ScanningInstalledApps");
        CurrentOperation = string.Empty;
        var concluida = false;

        try
        {
            var programs = await _inventory.GetInstalledProgramsAsync(ct).ConfigureAwait(true);
            var rows = await Task.Run(() => programs
                .OrderByDescending(program => program.Name, StringComparer.OrdinalIgnoreCase)
                .Select(CreateInventoryRow).ToList(), ct).ConfigureAwait(true);
            ct.ThrowIfCancellationRequested();

            _suspendCatalogRebuild = true;
            try
            {
                Rows.Clear();
                foreach (var row in rows)
                {
                    var completed = completedRows?.FirstOrDefault(item => SameInventoryEntry(item.Program, row.Program));
                    if (completed is not null)
                    {
                        row.Status = completed.Status;
                        if (row.Status is UninstallRowStatus.Success or UninstallRowStatus.SuccessRebootRequired)
                            AppendLog(LocalizationService.Source("Message.Uninstaller.StillListed", row.Name));
                    }
                    row.PropertyChanged += (_, args) =>
                    {
                        if (args.PropertyName is nameof(UninstallerItemRow.IsSelected) or nameof(UninstallerItemRow.CanSelect))
                        {
                            RecountSelected();
                        }
                    };
                    Rows.Add(row);
                }
            }
            finally
            {
                _suspendCatalogRebuild = false;
            }

            RebuildCatalog();
            _initialized = true;
            concluida = true;
        }
        catch (OperationCanceledException)
        {
            StatusText = LocalizationService.Source("Message.ScanCanceled");
        }
        catch (Exception ex)
        {
            ScanFailed = true;
            DiagnosticTrace.Operation("uninstall.inventory", ex, "previous inventory retained");
            StatusText = LocalizationService.Source("Uninstaller.InventoryUnavailable", DiagnosticTrace.SafeReason(ex));
        }
        finally
        {
            if (ReferenceEquals(_scanCts, cancellation))
            {
                _scanCts = null;
                cancellation.Dispose();
            }

            IsScanning = false;
            RecountSelected();

            // O cabeçalho só pode ser medido depois que a varredura conclui; cancelamento e
            // falha mantêm a mensagem própria.
            if (concluida)
            {
                StatusText = DescribeCatalog();
            }
        }
    }

    private UninstallerItemRow CreateInventoryRow(InstalledProgram program)
    {
        var row = new UninstallerItemRow(program);
        row.WarmIconSources();
        if (row.Classification.Policy != RemovalPolicy.Blocked)
        {
            var plan = _planner.CreatePlan(program, silentPreferred: false);
            row.UnavailableReason = GetUnavailableReason(plan);
            row.NeedsWindowsUninstall = row.UnavailableReason is not null && plan.IsExecutable
                && ProcessUninstallExecutor.IsMachineExecutable(plan);
        }
        return row;
    }

    private static bool SameInventoryEntry(InstalledProgram first, InstalledProgram second) =>
        ReferenceEquals(first, second) ||
        (first.RegistryPath.Length > 0 && first.Is64Bit == second.Is64Bit &&
         string.Equals(first.RegistryPath, second.RegistryPath, StringComparison.OrdinalIgnoreCase) &&
         string.Equals(first.DisplayVersion, second.DisplayVersion, StringComparison.OrdinalIgnoreCase));
}
