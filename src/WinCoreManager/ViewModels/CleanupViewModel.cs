using WinCoreManager.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Services.Notifications;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.Services;

namespace WinCoreManager.ViewModels;

public partial class CleanupRow(CleanupCategory category) : ObservableObject
{
    public override string ToString() => Localization.PresentationText.Translate(Name, Localization.LocalizationService.Current.Culture);

    public CleanupCategory Category { get; } = category;
    public string Name => Category.Name;
    public string Group => LocalizationService.Source(Category.Id switch
    {
        "WinCore.Chrome" or "WinCore.Edge" or "WinCore.Brave" or "WinCore.Firefox" => "Cleanup.GroupBrowsers",
        "WinCore.Discord" or "WinCore.Nvidia" or "WinCore.Amd" => "Cleanup.GroupApplications",
        "WinCore.Npm" or "WinCore.Pip" or "WinCore.NuGet" => "Cleanup.GroupDevelopment",
        _ => "Cleanup.GroupWindows",
    });
    /// <summary>Ícone do grupo (chave em Themes/Icons.xaml).</summary>
    public string GroupIcon => Category.Id switch
    {
        "WinCore.Chrome" or "WinCore.Edge" or "WinCore.Brave" or "WinCore.Firefox" => "Icon.External",
        "WinCore.Discord" or "WinCore.Nvidia" or "WinCore.Amd" => "Icon.Box",
        "WinCore.Npm" or "WinCore.Pip" or "WinCore.NuGet" => "Icon.Cpu",
        _ => "Icon.Windows",
    };
    public bool CanAnalyze => Category.Id == CleanupFiles.UserTemp;
    internal bool IsDirect => Category.FileScan is not null || Category.AnalysisPending;
    public bool NeedsAttention => !Category.AnalysisPending && (Category.Bytes is null || Category.Items > 0 && !Selectable || IsPartial);
    /// <summary>Something was read and something was left out: count and size are a floor, not a total.</summary>
    internal bool IsPartial => Category.Bytes.HasValue && Category.FileScan?.IsPartial == true;
    internal bool IsComplete => Category.Bytes.HasValue && !IsPartial;
    public string BadgeText => LocalizationService.Source(IsPartial ? "Cleanup.PartialBadge" : "Cleanup.Attention");
    public string PartialReason => !IsPartial ? "" : string.Join("\n", new[]
    {
        "Cleanup.PartialNote",
        Category.FileScan!.ItemLimit ? "Cleanup.PartialReason.Limit" : "",
        Category.FileScan.Unread ? "Cleanup.PartialReason.Unread" : "",
    }.Where(key => key.Length > 0).Select(LocalizationService.Source));
    public string Description => Category.Description;
    public string Size => Category.AnalysisPending ? LocalizationService.Source("Cleanup.TempPending")
        : IsPartial ? LocalizationService.Source("Cleanup.AtLeast", CleanupService.FormatBytes(Category.Bytes))
        : CleanupService.FormatBytes(Category.Bytes);
    public string ItemCount => (Category.Items, Category.Folders) switch
    {
        ({ } files, { } folders) => LocalizationService.Source(IsPartial ? "Cleanup.AtLeastFileAndFolderCount" : "Cleanup.FileAndFolderCount", files, folders),
        (1, _) => LocalizationService.Source(IsPartial ? "Cleanup.AtLeastSingleItem" : "Cleanup.SingleItem"),
        ({ } count, _) => LocalizationService.Source(IsPartial ? "Cleanup.AtLeastItemCount" : "Message.CleanupItemCount", count),
        _ => "",
    };
    public IReadOnlyList<string> PreviewPaths => Category.FileScan?.Preview ?? [];
    public bool HasFilePreview => PreviewPaths.Count > 0;
    internal string PreviewKey => (Category.Folders is null ? "Cleanup.PreviewCount" : "Cleanup.PreviewItemCount") + (IsPartial ? "Partial" : "");
    internal int PreviewTotal => Category.FileScan?.Count ?? 0;
    public string PreviewCaption => LocalizationService.Source(PreviewKey, PreviewPaths.Count, PreviewTotal);
    public bool Selectable => Category.Selectable;

    [ObservableProperty] private bool _isSelected;
}

public partial class CleanupViewModel : ViewModelBase, IModuleActivitySource
{
    private readonly CleanupService _service;
    private readonly IWindowsFeatureConfirmation _confirmation;
    private CleanupSnapshot _snapshot = new(null, [], false, "");
    private bool _analysisCompleted;
    private readonly CleanupAnalysisTimings _analysisTimings = new();
    private CleanupAnalysis? _activeAnalysis;
    private CancellationToken _analysisToken;
    internal TimeProvider AnalysisClock { get; init; } = TimeProvider.System;
    internal Action<string, TimeSpan>? CategoryMeasured { get; init; }

    public IReadOnlyList<CleanupRow> Categories { get; private set; } = [];
    [ObservableProperty] private IReadOnlyList<CleanupRow> _directCategories = [];
    [ObservableProperty] private IReadOnlyList<CleanupRow> _nativeCategories = [];
    [ObservableProperty] private CleanupRow? _recycle;
    [ObservableProperty] private bool _hasRecycle;
    [ObservableProperty] private string _volumeText = LocalizationService.Source("Message.WindowsVolume");
    [ObservableProperty] private string _capacityText = LocalizationService.Source("Message.CapacityUsedSpaceAndFreeSpaceWillAppear");
    [ObservableProperty] private string _estimateText = "";
    [ObservableProperty] private bool _hasEstimate;
    [ObservableProperty] private double _usedPercent;
    [ObservableProperty] private bool _hasUsage;
    [ObservableProperty] private string _selectionText = LocalizationService.Source("Message.CleanupAnalyzeFirst");
    [ObservableProperty] private LocalizedMessages _status = new();
    [ObservableProperty] private string _selectedSizeText = "—";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _resultDetails = "";
    [ObservableProperty] private bool _hasResultDetails;
    [ObservableProperty] private int _progressValue;
    [ObservableProperty] private int _progressMaximum = 1;
    [ObservableProperty] private bool _progressIndeterminate = true;
    [ObservableProperty] private CleanupAnalysisProgress? _analysisProgress;
    [ObservableProperty] private LocalizedMessages _analysisResult = new();
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowOperationProgress))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    private bool _isAnalyzing;
    private CancellationTokenSource? _analysisAfterRecycle;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeUserTempCommand))]
    [NotifyCanExecuteChangedFor(nameof(EmptyCommand))]
    [NotifyCanExecuteChangedFor(nameof(EmptyNativeCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenNativeCommand))]
    [NotifyCanExecuteChangedFor(nameof(PreviewRecycleBinCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    [NotifyPropertyChangedFor(nameof(ShowOperationProgress))]
    private bool _isBusy;

    public bool CanInteract => !IsBusy;
    public bool ShowOperationProgress => IsBusy && !IsAnalyzing;

    /// <summary>Atividade real da Limpeza: análise, varredura e limpeza. Confirmações pendentes não contam.</summary>
    private readonly ModuleActivityRun _activity = new(ModuleIcon.Cleanup);

    public ModuleActivityTracker Activity => _activity.Tracker;

    partial void OnIsBusyChanged(bool value) => _activity.Sync(IsBusy || IsAnalyzing);

    partial void OnIsAnalyzingChanged(bool value) => _activity.Sync(IsBusy || IsAnalyzing);

    public CleanupViewModel(CleanupService service, IWindowsFeatureConfirmation confirmation,
        Services.Sounds.ISoundService? sounds = null)
    {
        Title = LocalizationService.Source("Message.Cleanup");
        _service = service;
        _confirmation = confirmation;
        _sounds = sounds;
    }

    private readonly Services.Sounds.ISoundService? _sounds;
    internal IOperationNotificationService? Notifications { get; set; }
    private bool _suppressNextRefreshNotification;

    internal void OpenFromNavigation()
    {
        if (!RefreshCommand.CanExecute(null)) return;
        _suppressNextRefreshNotification = true;
        RefreshCommand.Execute(null);
    }

    private bool CanRefresh() => !IsBusy;
    private bool CanOpenNative() => !IsBusy && _snapshot.NativeAvailable && WindowsVolume.IsDriveRoot(_snapshot.Volume?.Root);
    [RelayCommand]
    private void SetSelection(string action)
    {
        if (IsBusy) return;
        foreach (var row in DirectCategories.Where(row => row.Selectable))
            row.IsSelected = action == "all";
    }

    private bool CanEmpty() => !IsBusy && DirectCategories.Any(row => row.Selectable && row.IsSelected);
    private bool CanEmptyNative() => !IsBusy && Recycle is { Selectable: true, IsSelected: true };
    private bool CanPreviewRecycleBin() => !IsBusy && Recycle?.Category.Items > 0;

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task RefreshAsync(CancellationToken token)
    {
        var notify = !_suppressNextRefreshNotification;
        _suppressNextRefreshNotification = false;
        IsBusy = true;
        Message = "";
        HasResultDetails = false;
        try { await LoadAsync(token, onlyUserTemp: false, notify: notify); }
        finally { IsBusy = false; }
    }

    private bool CanAnalyzeUserTemp() => !IsBusy && DirectCategories.Any(row => row.CanAnalyze);

    [RelayCommand(CanExecute = nameof(CanAnalyzeUserTemp))]
    private async Task AnalyzeUserTempAsync(CancellationToken token)
    {
        if (!CanAnalyzeUserTemp()) return;
        IsBusy = true;
        Message = "";
        HasResultDetails = false;
        try { await LoadAsync(token, onlyUserTemp: true, notify: true); }
        finally { IsBusy = false; }
    }

    [RelayCommand(CanExecute = nameof(CanOpenNative))]
    private void OpenNative() => Message = _service.OpenNative(_snapshot.Volume).Message;

    [RelayCommand(CanExecute = nameof(CanPreviewRecycleBin))]
    private void PreviewRecycleBin() => Message = _service.OpenRecycleBin().Message;

    [RelayCommand(CanExecute = nameof(CanEmpty))]
    private async Task EmptyAsync(CancellationToken token)
    {
        if (!CanEmpty()) return;
        var selected = DirectCategories.Where(row => row.Selectable && row.IsSelected).ToArray();
        var loc = LocalizationService.Current;
        var blocks = selected.Select(row =>
            $"{PresentationText.Translate(row.Name, loc.Culture)} · {PresentationText.Translate(row.Size, loc.Culture)} · " +
            $"{PresentationText.Translate(row.ItemCount, loc.Culture)}{Environment.NewLine}" +
            $"{PresentationText.Translate(row.Description, loc.Culture)}{Environment.NewLine}" +
            (row.IsPartial ? PresentationText.Translate(row.PartialReason, loc.Culture) + Environment.NewLine : "") +
            $"{loc.Format(row.PreviewKey, Math.Min(row.PreviewPaths.Count, 4), row.PreviewTotal)}{Environment.NewLine}" +
            string.Join(Environment.NewLine, row.PreviewPaths.Take(4)));
        var confirmed = _confirmation.Confirm(loc["Message.CleanupConfirmTitle"],
            loc.Format("Message.CleanupConfirmItems", string.Join(Environment.NewLine + Environment.NewLine, blocks)));
        if (!confirmed) { Message = LocalizationService.Source("Message.CleanupCanceled"); return; }

        IsBusy = true;
        Status = new("Cleanup.Deleting");
        Message = "";
        HasResultDetails = false;
        var categories = selected.Select(row => row.Category).ToArray();
        var operationId = $"cleanup:files:{Guid.NewGuid():N}";
        try
        {
            var result = await _service.CleanFilesAsync(_snapshot, categories, confirmed, token,
                TrackProgress(categories.Sum(item => item.FileScan!.Count)));
            Message = result.Message;
            ResultDetails = result.Details;
            HasResultDetails = result.Details.Length != 0;
            var playedSound = result.Success && _sounds?.NotifyTaskCompleted() == true;
            if (result.FileResult is { } fileResult)
                Notifications?.Publish(ModuleNotificationFactory.ForCleanupFiles(operationId, fileResult, playedSound));
            SetSnapshot(_snapshot with { Categories = _snapshot.Categories.Where(item => item.FileScan is null).ToArray() });
            await LoadAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { Status = new(); }
        finally { IsBusy = false; }
    }

    [RelayCommand(CanExecute = nameof(CanEmptyNative))]
    private async Task EmptyNativeAsync()
    {
        if (!CanEmptyNative()) return;
        var selection = Recycle!.Category;
        var loc = LocalizationService.Current;
        var confirmed = _confirmation.Confirm(loc["Message.CleanupConfirmTitle"],
            loc.Format("Message.CleanupConfirmItems", $"{PresentationText.Translate(selection.Name, loc.Culture)} · {PresentationText.Translate(CleanupService.FormatBytes(selection.Bytes), loc.Culture)}"));
        if (!confirmed) { Message = LocalizationService.Source("Message.CleanupCanceled"); return; }

        IsBusy = true;
        HasResultDetails = false;
        ProgressIndeterminate = true;
        var operationId = $"cleanup:recycle:{Guid.NewGuid():N}";
        try
        {
            var emptied = await _service.EmptyAsync(_snapshot, selection, confirmed, _confirmation.Owner);
            Message = emptied.Message;
            if (!emptied.Success) _activity.MarkIncomplete();
            var playedSound = emptied.Success && _sounds?.NotifyTaskCompleted() == true;
            Notifications?.Publish(ModuleNotificationFactory.ForCleanupRecycleBin(
                operationId, emptied.Success, emptied.IsInconclusive, emptied.RecoveredBytes, playedSound, emptied.IsCancelled));
            using var cancellation = _analysisAfterRecycle = new();
            await LoadAsync(cancellation.Token);
        }
        finally
        {
            _analysisAfterRecycle = null;
            IsBusy = false;
            CancelCommand.NotifyCanExecuteChanged();
        }
    }

    // Emptying the bin cannot be stopped; the analysis that follows it can.
    private bool CanCancel() => IsBusy && (IsAnalyzing || !EmptyNativeCommand.IsRunning) && !_analysisToken.IsCancellationRequested;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        _activity.RequestCancel(); // cancelamento pedido não é conclusão: o ícone segue a atividade até o fim real
        RefreshCommand.Cancel();
        AnalyzeUserTempCommand.Cancel();
        EmptyCommand.Cancel();
        _analysisAfterRecycle?.Cancel();
        SampleAnalysis();
        CancelCommand.NotifyCanExecuteChanged();
    }

    internal void SampleAnalysis()
    {
        if (_activeAnalysis is { } analysis)
            AnalysisProgress = analysis.Read(_analysisToken.IsCancellationRequested);
    }

    private async Task LoadAsync(CancellationToken token = default, bool onlyUserTemp = false, bool notify = false)
    {
        var operationId = notify ? $"cleanup:analysis:{Guid.NewGuid():N}" : null;
        ++_progressGeneration;
        var analysis = _activeAnalysis = new(AnalysisClock, onlyUserTemp ? new CleanupAnalysisTimings() : _analysisTimings, CategoryMeasured);
        _analysisToken = token;
        AnalysisResult = new();
        SampleAnalysis();
        IsAnalyzing = true;
        if (!onlyUserTemp)
        {
            _analysisCompleted = false;
            foreach (var previous in Categories) previous.PropertyChanged -= OnSelectionChanged;
            _snapshot = new(null, [], false, "");
            Categories = [];
            DirectCategories = [];
            NativeCategories = [];
            Recycle = null;
            HasRecycle = false;
            VolumeText = LocalizationService.Source("Message.WindowsVolume");
            CapacityText = LocalizationService.Source("Message.CapacityUsedSpaceAndFreeSpaceWillAppear");
            HasUsage = false;
            EstimateText = "";
            HasEstimate = false;
            UpdateSelection();
            Status = new();
        }
        var generation = ++_volumeGeneration;
        try
        {
            var volumeProgress = new Progress<(WindowsVolume? Volume, string Status)>(result =>
            {
                if (generation == _volumeGeneration && IsAnalyzing && !token.IsCancellationRequested) SetVolume(result.Volume);
            });
            var previouslySelected = onlyUserTemp ? DirectCategories.Where(row => row.IsSelected)
                .Select(row => row.Category.Id).ToHashSet(StringComparer.Ordinal) : null;
            CleanupSnapshot snapshot;
            if (onlyUserTemp)
            {
                var temp = await _service.AnalyzeUserTempAsync(token, analysis);
                snapshot = _snapshot with
                {
                    Categories = _snapshot.Categories.Select(category => category.Id == temp.Id ? temp : category).ToArray(),
                };
            }
            else snapshot = await _service.ReadAsync(token, analysis, volumeProgress, deferUserTemp: true);
            token.ThrowIfCancellationRequested();
            _analysisCompleted = true;
            SetSnapshot(snapshot);
            if (previouslySelected is not null)
                foreach (var row in DirectCategories.Where(row => row.Selectable && previouslySelected.Contains(row.Category.Id)))
                    row.IsSelected = true;
            var partial = snapshot.StatusKey is "Message.TheWindowsVolumeCouldNotBeIdentified"
                or "Message.TheDiskCleanupCatalogIsUnavailable";
            partial = analysis.Finish(partial);
            // Analyzing only the temporary files does not complete what the earlier analysis left out.
            if (onlyUserTemp) partial |= DirectCategories.Any(row => !row.IsComplete && !row.Category.AnalysisPending);
            AnalysisResult = new(partial ? "Cleanup.AnalysisPartial"
                : DirectCategories.All(row => !row.Selectable) ? "Cleanup.AnalysisNoCategories"
                : "Cleanup.AnalysisComplete");
            if (operationId is not null)
            {
                var measured = DirectCategories.Count(row => row.Category.Bytes.HasValue);
                var potentialBytes = DirectCategories.Sum(row => row.Category.Bytes.GetValueOrDefault());
                Notifications?.Publish(ModuleNotificationFactory.ForCleanupAnalysis(
                    operationId, failed: false, cancelled: false, partial: partial, potentialBytes, measured));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (!onlyUserTemp) _analysisTimings.Record(null);
            ReportAnalysisFailure(onlyUserTemp ? "Cleanup.TempAnalysisCancelled" : "Cleanup.AnalysisCancelled");
            if (operationId is not null)
                Notifications?.Publish(ModuleNotificationFactory.ForCleanupAnalysis(
                    operationId, failed: false, cancelled: true, partial: false, 0, 0));
        }
        catch (Exception ex)
        {
            if (!onlyUserTemp) _analysisTimings.Record(null);
            DiagnosticTrace.Operation("cleanup.analysis", ex, "analysis failed");
            ReportAnalysisFailure("Cleanup.AnalysisFailed");
            if (operationId is not null)
                Notifications?.Publish(ModuleNotificationFactory.ForCleanupAnalysis(
                    operationId, failed: true, cancelled: false, partial: false, 0, 0));
        }
        finally
        {
            ++_volumeGeneration;
            _activeAnalysis = null;
            _analysisToken = default;
            AnalysisProgress = null;
            IsAnalyzing = false;
        }
    }

    private void ReportAnalysisFailure(string key)
    {
        if (Message.Length == 0) Message = LocalizationService.Source(key);
        else AnalysisResult = new(key);
    }

    private int _volumeGeneration;

    private IProgress<CleanupProgress> TrackProgress(int total = 0)
    {
        ProgressValue = 0;
        ProgressMaximum = Math.Max(1, total);
        ProgressIndeterminate = total == 0;
        var generation = ++_progressGeneration;
        return new Progress<CleanupProgress>(progress =>
        {
            if (generation != _progressGeneration || !IsBusy) return;
            ProgressIndeterminate = false;
            ProgressMaximum = progress.Total;
            ProgressValue = Math.Max(progress.Completed, ProgressValue);
        });
    }

    private int _progressGeneration;

    private void SetSnapshot(CleanupSnapshot snapshot)
    {
        _snapshot = snapshot;
        foreach (var previous in Categories) previous.PropertyChanged -= OnSelectionChanged;
        Categories = snapshot.Categories.Select(category => new CleanupRow(category)).ToArray();
        DirectCategories = Categories.Where(row => row.IsDirect).ToArray();
        Recycle = Categories.SingleOrDefault(row => row.Category.Id.Equals(CleanupService.RecycleBin, StringComparison.OrdinalIgnoreCase));
        HasRecycle = Recycle is not null;
        NativeCategories = Categories.Where(row => !row.IsDirect && row != Recycle).ToArray();
        foreach (var row in Categories) row.PropertyChanged += OnSelectionChanged;

        var volume = snapshot.Volume;
        SetVolume(volume);
        var measured = DirectCategories.Count(row => row.Category.Bytes.HasValue);
        var bytes = DirectCategories.Sum(row => row.Category.Bytes.GetValueOrDefault());
        EstimateText = measured == 0 ? LocalizationService.Source("Message.SpaceEstimateUnavailable")
            : LocalizationService.Source(DirectCategories.All(row => row.IsComplete) ? "Message.PotentialSavings0SizesAvailableFor1Of" : "Cleanup.PartialTotal",
                CleanupService.FormatBytes(bytes), measured, DirectCategories.Count);
        HasEstimate = true;
        List<string> warnings = [snapshot.StatusKey];
        if (volume is not null && !snapshot.NativeAvailable) warnings.Add("Message.WindowsDiskCleanupIsUnavailable");
        if (volume is not null && !WindowsVolume.IsDriveRoot(volume.Root))
            warnings.Add("Message.CleanupRequiresAWindowsVolumeWithADrive");
        Status = new(warnings.ToArray());
        UpdateSelection();
        OpenNativeCommand.NotifyCanExecuteChanged();
        PreviewRecycleBinCommand.NotifyCanExecuteChanged();
        AnalyzeUserTempCommand.NotifyCanExecuteChanged();
    }

    private void SetVolume(WindowsVolume? volume)
    {
        VolumeText = volume is null ? LocalizationService.Source("Message.WindowsVolumeUnavailable") : LocalizationService.Source("Message.WindowsVolume0", volume.Root);
        CapacityText = volume is null ? "" : LocalizationService.Source("Message.Capacity0Used1Free2", CleanupService.FormatBytes(volume.Capacity), CleanupService.FormatBytes(volume.Used), CleanupService.FormatBytes(volume.Free));
        HasUsage = volume is { Capacity: > 0 };
        UsedPercent = HasUsage ? Math.Clamp(100.0 * volume!.Used / volume.Capacity, 0, 100) : 0;
    }

    private void OnSelectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CleanupRow.IsSelected)) UpdateSelection();
    }

    private void UpdateSelection()
    {
        var selected = DirectCategories.Where(row => row.Selectable && row.IsSelected).ToArray();
        var floor = selected.Any(row => row.IsPartial);
        var size = CleanupService.FormatBytes(selected.Sum(row => row.Category.Bytes.GetValueOrDefault()));
        SelectionText = selected.Length > 0
            ? LocalizationService.Source(selected.Length == 1
                ? floor ? "Cleanup.SelectionAtLeastOne" : "Message.0CategorySelectedEstimatedSize1"
                : floor ? "Cleanup.SelectionAtLeastMany" : "Message.0CategoriesSelectedEstimatedSize1", selected.Length, size)
            : LocalizationService.Source(DirectCategories.Count == 0 ? _analysisCompleted ? "Cleanup.NothingToSelect" : "Message.CleanupAnalyzeFirst"
                : DirectCategories.Any(row => row.Selectable) ? "Cleanup.SelectToClean" : "Cleanup.NothingToSelect");
        SelectedSizeText = selected.Length == 0 ? "—" : floor ? LocalizationService.Source("Cleanup.AtLeast", size) : size;
        EmptyCommand.NotifyCanExecuteChanged();
        EmptyNativeCommand.NotifyCanExecuteChanged();
    }
}
