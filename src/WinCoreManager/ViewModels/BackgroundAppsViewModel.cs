using System.ComponentModel;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.ViewModels;

/// <summary>Uma opção do seletor de permissão de segundo plano (os três estados do Windows).</summary>
public sealed record BackgroundAppChoice(BackgroundAppPermission Value, string Label)
{
    public override string ToString() => PresentationText.Translate(Label, LocalizationService.Current.Culture);
}

/// <summary>Linha da lista de aplicativos em segundo plano.</summary>
public partial class BackgroundAppRow : ObservableObject
{
    public BackgroundAppInfo Info { get; }
    public string Name => Info.Name;
    public string StateLabel { get; }
    public string Details { get; }
    public string Explanation { get; }
    public bool CanChoose { get; }
    public IReadOnlyList<BackgroundAppChoice> Choices { get; }
    public Func<CancellationToken, Task<BitmapSource?>>? IconLoader { get; }
    /// <summary>Programas Win32 com entrada na aba Inicializar ganham um atalho; nada de mecanismo emprestado.</summary>
    public bool ShowStartupShortcut => !Info.IsPackaged && Info.HasStartupEntry;
    public bool ShowPackageSettings => Info.IsPackaged && Info.State != BackgroundAppState.Protected &&
        WindowsBackgroundAppsPlatform.ValidFamily(Info.Family);

    [ObservableProperty] private BackgroundAppChoice? _choice;

    public BackgroundAppRow(BackgroundAppInfo info, IReadOnlyList<BackgroundAppChoice> choices,
        Func<CancellationToken, Task<BitmapSource?>>? iconLoader)
    {
        Info = info;
        Choices = choices;
        IconLoader = iconLoader;
        CanChoose = info.CanChoose && choices.Count > 0;
        StateLabel = LabelFor(info.State);
        var parts = new List<string>();
        if (info.Publisher is { Length: > 0 } publisher) parts.Add(publisher);
        if (info.IsPackaged)
        {
            parts.Add(LocalizationService.Source(info.Runtime switch
            {
                BackgroundAppRuntime.Uwp => "Message.BackgroundTypeUwp",
                BackgroundAppRuntime.PackagedDesktop => "Message.BackgroundTypePackagedDesktop",
                _ => "Message.BackgroundTypePackaged",
            }));
        }
        if (info.IsRunning) parts.Add(LocalizationService.Source("Message.BackgroundRunningNow"));
        Details = string.Join(" · ", parts);
        // Restrição de ambiente gerenciado substitui a explicação contextual: o controle está
        // bloqueado porque não é possível comprovar que a alteração local persistiria.
        Explanation = info.Restriction is { Length: > 0 } restriction
            ? LocalizationService.Source(restriction)
            : info.State switch
            {
                BackgroundAppState.Allowed or BackgroundAppState.Blocked => "",
                _ => ExplanationFor(info.State),
            };
        _choice = choices.FirstOrDefault(choice => choice.Value == info.Permission);
    }

    internal static string LabelFor(BackgroundAppState state) => state switch
    {
        BackgroundAppState.ManagedByWindows => LocalizationService.Source("Message.BackgroundStateManaged"),
        BackgroundAppState.Allowed => LocalizationService.Source("Message.BackgroundStateAllowed"),
        BackgroundAppState.Blocked => LocalizationService.Source("Message.BackgroundStateBlocked"),
        BackgroundAppState.AllowedByPolicy => LocalizationService.Source("Message.BackgroundStateAllowedByPolicy"),
        BackgroundAppState.BlockedByPolicy => LocalizationService.Source("Message.BackgroundStateBlockedByPolicy"),
        BackgroundAppState.BlockedGlobally => LocalizationService.Source("Message.BackgroundStateBlockedGlobally"),
        BackgroundAppState.Protected => LocalizationService.Source("Message.BackgroundStateProtected"),
        BackgroundAppState.NotManageable => LocalizationService.Source("Message.BackgroundStateNotManageable"),
        BackgroundAppState.Unavailable => LocalizationService.Source("Message.BackgroundStateUnavailable"),
        _ => LocalizationService.Source("Message.BackgroundStateUnknown"),
    };

    internal static string LabelFor(BackgroundAppPermission permission) => permission switch
    {
        BackgroundAppPermission.Allowed => LocalizationService.Source("Message.BackgroundStateAllowed"),
        BackgroundAppPermission.Blocked => LocalizationService.Source("Message.BackgroundStateBlocked"),
        _ => LocalizationService.Source("Message.BackgroundStateManaged"),
    };

    private static string ExplanationFor(BackgroundAppState state) => state switch
    {
        BackgroundAppState.ManagedByWindows => LocalizationService.Source("Message.BackgroundExplainManaged"),
        BackgroundAppState.AllowedByPolicy => LocalizationService.Source("Message.BackgroundExplainAllowedByPolicy"),
        BackgroundAppState.BlockedByPolicy => LocalizationService.Source("Message.BackgroundExplainBlockedByPolicy"),
        BackgroundAppState.BlockedGlobally => LocalizationService.Source("Message.BackgroundExplainBlockedGlobally"),
        BackgroundAppState.Protected => LocalizationService.Source("Message.BackgroundExplainProtected"),
        BackgroundAppState.NotManageable => LocalizationService.Source("Message.BackgroundExplainNotManageable"),
        _ => LocalizationService.Source("Message.BackgroundExplainUnknown"),
    };
}

/// <summary>Seção "Aplicativos em segundo plano" da página Tweaks: inventário dinâmico, permissões
/// por aplicativo com confirmação, restauração do lote anterior e atualização após cada operação.</summary>
public partial class BackgroundAppsViewModel : ViewModelBase
{
    /// <summary>Filtros de estado; a ordem precisa casar com os itens do ComboBox no TweaksPage.xaml.</summary>
    internal const int FilterAll = 0, FilterAllowed = 1, FilterBlocked = 2, FilterManaged = 3, FilterRestricted = 4, FilterUnmanageable = 5;

    private const int ConfirmationPreviewLines = 12;
    private static readonly TimeSpan RecentInventory = TimeSpan.FromSeconds(30);
    private static readonly BackgroundAppChoice[] Permissions =
    [
        new(BackgroundAppPermission.ManagedByWindows, LocalizationService.Source("Message.BackgroundStateManaged")),
        new(BackgroundAppPermission.Allowed, LocalizationService.Source("Message.BackgroundStateAllowed")),
        new(BackgroundAppPermission.Blocked, LocalizationService.Source("Message.BackgroundStateBlocked")),
    ];

    private readonly BackgroundAppsService _service;
    private readonly IWindowsFeatureConfirmation _confirmation;
    private readonly TimeProvider _time;
    private BackgroundAppsSnapshot? _snapshot;
    private IReadOnlyList<BackgroundAppRow> _rows = [];
    private long _lastRead;
    private bool _closed;
    private bool _active = true;
    private Task? _readTask;
    private CancellationTokenSource? _readCancellation;

    public BackgroundAppsViewModel(BackgroundAppsService service, IWindowsFeatureConfirmation confirmation, TimeProvider? time = null,
        Services.Sounds.ISoundService? sounds = null)
    {
        Title = LocalizationService.Source("Message.BackgroundApps");
        _service = service;
        _confirmation = confirmation;
        _time = time ?? TimeProvider.System;
        _sounds = sounds;
    }

    private readonly Services.Sounds.ISoundService? _sounds;

    [ObservableProperty] private IReadOnlyList<BackgroundAppRow> _visible = [];
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private int _selectedFilterIndex;
    [ObservableProperty] private int _allowedCount;
    [ObservableProperty] private int _blockedCount;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDefaultApps))]
    private int _defaultCount;
    [ObservableProperty] private int _manageableCount;
    [ObservableProperty] private LocalizedMessages _status = new();
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _undoText = LocalizationService.Source("Message.NoChangeToUndo");

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelLoadCommand))]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyInventory))]
    [NotifyPropertyChangedFor(nameof(ShowNoMatches))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    private bool _isChanging;

    public bool IsBusy => IsLoading || IsChanging;
    public bool CanInteract => !_closed && !IsBusy && _snapshot?.IsComplete == true;
    public bool HasApps => _rows.Count > 0;
    public bool HasDefaultApps => DefaultCount > 0;
    public bool HasVisibleApps => Visible.Count > 0;
    public bool ShowEmptyInventory => !IsLoading && _snapshot is { IsComplete: true, Apps.Count: 0 };
    public bool ShowNoMatches => !IsLoading && _rows.Count > 0 && !HasVisibleApps;
    public bool ShowDirectActions => _service.SupportsDirectPreference;

    /// <summary>Navegação para a aba Inicializar, conectada pelo MainViewModel.</summary>
    internal Action? OpenStartupRequested;
    internal Action? NativeSettingsOpened;

    partial void OnVisibleChanged(IReadOnlyList<BackgroundAppRow> value)
    {
        OnPropertyChanged(nameof(HasVisibleApps));
        OnPropertyChanged(nameof(ShowNoMatches));
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedFilterIndexChanged(int value) => ApplyFilter();

    private bool CanRefresh() => !_closed && !IsBusy;
    private bool CanApply() => CanInteract && _rows.Any(row => row.Choice is { } choice && choice.Value != row.Info.Permission);
    private bool CanRestore() => CanInteract && _snapshot?.Undo is { Count: > 0 };

    internal Task RefreshIfStaleAsync()
    {
        _active = true;
        if (_readCancellation?.IsCancellationRequested == true && _readTask is { } abandoned)
            return ResumeAfterAsync(abandoned);
        if (_readTask is { IsCompleted: false }) return _readTask;
        return _snapshot?.IsComplete == true && _time.GetElapsedTime(_lastRead) < RecentInventory
            ? Task.CompletedTask : RefreshAsync();
    }

    internal bool SessionInventoryComplete => _snapshot?.IsComplete == true;
    internal bool SessionInventoryCancelled { get; private set; }
    internal bool SessionInventoryCancelling => _readCancellation?.IsCancellationRequested == true;
    private CancellationTokenSource? _navigationGrace;

    internal void ResumeSessionQueries()
    {
        _active = true;
        _navigationGrace?.Cancel();
    }

    internal void SuspendSessionQueries(bool immediate)
    {
        _active = false;
        if (_readCancellation is not { IsCancellationRequested: false } source) return;
        if (immediate) source.Cancel();
        else _ = SuspendAfterNavigationAsync(source);
    }

    private async Task SuspendAfterNavigationAsync(CancellationTokenSource source)
    {
        // A single grace interval for a quick back-navigation. No new inventory is started off-page.
        using var grace = new CancellationTokenSource();
        _navigationGrace?.Cancel();
        _navigationGrace = grace;
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(350), grace.Token);
            if (!_active && ReferenceEquals(source, _readCancellation)) source.Cancel();
        }
        catch (OperationCanceledException) when (grace.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_navigationGrace, grace)) _navigationGrace = null;
        }
    }

    internal async Task ResumeSessionInventoryAsync(bool force)
    {
        ResumeSessionQueries();
        if (_readCancellation?.IsCancellationRequested == true && _readTask is { } previous) await previous;
        if (_closed || !_active || (!force && SessionInventoryComplete)) return;
        await RefreshAsync();
    }

    internal void InvalidateSessionInventory()
    {
        _readCancellation?.Cancel();
        Publish(new([], null, [], IsComplete: false));
    }

    private async Task ResumeAfterAsync(Task abandoned)
    {
        await abandoned;
        if (_active && !_closed) await RefreshIfStaleAsync();
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    public Task RefreshAsync()
    {
        if (_readTask is { IsCompleted: false }) return _readTask;
        if (!CanRefresh()) return Task.CompletedTask;
        Message = "";
        return _readTask = LoadAsync();
    }

    private bool CanCancelLoad() => !_closed && _readCancellation is { IsCancellationRequested: false };

    [RelayCommand(CanExecute = nameof(CanCancelLoad))]
    private void CancelLoad()
    {
        _readCancellation?.Cancel();
        CancelLoadCommand.NotifyCanExecuteChanged();
    }

    internal void StopQueries()
    {
        _closed = true;
        _navigationGrace?.Cancel();
        _readCancellation?.Cancel();
    }

    internal void SuspendQueries()
    {
        _active = false;
        _readCancellation?.Cancel();
    }

    private async Task LoadAsync()
    {
        using var cancellation = new CancellationTokenSource();
        _readCancellation = cancellation;
        var token = cancellation.Token;
        SessionInventoryCancelled = false;
        IsLoading = true;
        Status = new();
        try
        {
            var snapshot = await _service.ReadAsync(token);
            token.ThrowIfCancellationRequested();
            _lastRead = _time.GetTimestamp();
            Publish(snapshot);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            SessionInventoryCancelled = true;
            if (!_closed && _active) Publish(new([], null, ["Message.BackgroundScanCanceled"], IsComplete: false));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("tweaks.background-apps", error, "background app query failed");
            if (!_closed && _active) Publish(new([], null, ["Message.BackgroundScanFailed"], IsComplete: false));
        }
        finally
        {
            _navigationGrace?.Cancel();
            _readCancellation = null;
            IsLoading = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (!CanApply()) return;
        var changes = PendingChanges();
        IsChanging = true;
        try
        {
            if (!_confirmation.Confirm(LocalizationService.Source("Message.BackgroundApplyTitle"), ConfirmBody(changes)) || _closed) return;
            var result = await _service.ApplyAsync(changes, confirmed: true);
            if (_active) await (_readTask = LoadAsync());
            Message = result.Message;
            if (result.Success) _sounds?.NotifyTaskCompleted();
        }
        finally { IsChanging = false; }
    }

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task RestoreAsync()
    {
        if (!CanRestore() || _snapshot?.Undo is not { Count: > 0 } undo) return;
        var inverted = undo.Select(change => change with { Before = change.After, After = change.Before }).ToArray();
        var lines = inverted.Take(ConfirmationPreviewLines)
            .Select(change => LocalizationService.Source("Message.BackgroundRestoreLine01",
                change.Name, BackgroundAppRow.LabelFor(change.After)))
            .AppendIf(inverted.Length > ConfirmationPreviewLines,
                () => LocalizationService.Source("Message.BackgroundMore0", inverted.Length - ConfirmationPreviewLines));
        IsChanging = true;
        try
        {
            if (!_confirmation.Confirm(LocalizationService.Source("Message.BackgroundRestoreTitle"), string.Join("\n", lines)) || _closed) return;
            var result = await _service.UndoAsync(inverted, confirmed: true);
            if (_active) await (_readTask = LoadAsync());
            Message = result.Message;
            if (result.Success) _sounds?.NotifyTaskCompleted();
        }
        finally { IsChanging = false; }
    }

    [RelayCommand]
    private void OpenStartup(BackgroundAppRow row) => OpenStartupRequested?.Invoke();

    [RelayCommand]
    private void OpenBackgroundSettings()
    {
        var route = Environment.OSVersion.Version.Build >= 22000
            ? "ms-settings:appsfeatures" : "ms-settings:privacy-backgroundapps";
        ShowNavigationResult(route);
    }

    [RelayCommand]
    private void OpenPackageSettings(BackgroundAppRow row)
    {
        if (!_rows.Contains(row) || !row.ShowPackageSettings) return;
        var route = Environment.OSVersion.Version.Build >= 22000
            ? $"ms-settings:appsfeatures-app?{Uri.EscapeDataString(row.Info.Family)}" : "ms-settings:privacy-backgroundapps";
        ShowNavigationResult(route);
    }

    private void ShowNavigationResult(string route)
    {
        var opened = WindowsOptimizationPlatform.OpenForDesktop(route);
        Message = opened ? "" : LocalizationService.Source("Optimization.OpenFailed");
        if (opened) NativeSettingsOpened?.Invoke();
    }

    private void Publish(BackgroundAppsSnapshot snapshot)
    {
        _snapshot = snapshot;
        ReplaceRows(snapshot.Apps.Select(info => new BackgroundAppRow(info, info.CanChoose ? Permissions : [], LoaderFor(info))).ToArray());
        AllowedCount = _rows.Count(row => row.Info.State is BackgroundAppState.Allowed or BackgroundAppState.AllowedByPolicy);
        BlockedCount = _rows.Count(row => row.Info.State is BackgroundAppState.Blocked
            or BackgroundAppState.BlockedByPolicy or BackgroundAppState.BlockedGlobally);
        DefaultCount = _rows.Count(row => row.Info.State == BackgroundAppState.ManagedByWindows);
        ManageableCount = _rows.Count(row => row.CanChoose);
        Status = new(snapshot.StatusKeys.ToArray());
        UndoText = snapshot.Undo is { Count: > 0 }
            ? LocalizationService.Source("Message.BackgroundUndoAvailable0", snapshot.Undo.Count)
            : LocalizationService.Source("Message.NoChangeToUndo");
    }

    private BackgroundAppsChange[] PendingChanges() => _rows
        .Where(row => row.Choice is { } choice && choice.Value != row.Info.Permission)
        .Select(row => new BackgroundAppsChange(row.Info.Family, row.Info.Name, row.Info.Permission!.Value, row.Choice!.Value))
        .ToArray();

    private string ConfirmBody(BackgroundAppsChange[] changes)
    {
        var lines = changes.Take(ConfirmationPreviewLines)
            .Select(change => LocalizationService.Source("Message.BackgroundChangeLine012",
                change.Name, BackgroundAppRow.LabelFor(change.Before), BackgroundAppRow.LabelFor(change.After)));
        var body = string.Join("\n", lines.AppendIf(changes.Length > ConfirmationPreviewLines,
            () => LocalizationService.Source("Message.BackgroundMore0", changes.Length - ConfirmationPreviewLines)));
        return $"{body}\n\n{LocalizationService.Source("Message.BackgroundImpactNote")}";
    }

    private void ReplaceRows(IReadOnlyList<BackgroundAppRow> rows)
    {
        foreach (var row in _rows) row.PropertyChanged -= OnRowChanged;
        _rows = rows;
        foreach (var row in _rows) row.PropertyChanged += OnRowChanged;
        ApplyFilter();
        OnPropertyChanged(nameof(HasApps));
    }

    /// <summary>Carregamento de ícone pela cadeia compartilhada do PR de ícones: manifest do
    /// pacote para aplicativos empacotados, cadeia completa do programa instalado para Win32.</summary>
    private static Func<CancellationToken, Task<BitmapSource?>>? LoaderFor(BackgroundAppInfo info)
    {
        if (info.Program is null) return null;
        var program = info.Program;
        return token => ProgramIconService.ForProgramAsync(program, token);
    }

    private void ApplyFilter()
    {
        var search = SearchText.Trim();
        if (search.Length == 0 && SelectedFilterIndex == FilterAll)
        {
            Visible = _rows;
            return;
        }
        IEnumerable<BackgroundAppRow> rows = _rows;
        if (search.Length > 0)
        {
            rows = rows.Where(row => row.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
                (row.Info.Publisher.Length > 0 && row.Info.Publisher.Contains(search, StringComparison.CurrentCultureIgnoreCase)));
        }
        rows = SelectedFilterIndex switch
        {
            FilterAllowed => rows.Where(row => row.Info.State is BackgroundAppState.Allowed or BackgroundAppState.AllowedByPolicy),
            FilterBlocked => rows.Where(row => row.Info.State is BackgroundAppState.Blocked
                or BackgroundAppState.BlockedByPolicy or BackgroundAppState.BlockedGlobally),
            FilterManaged => rows.Where(row => row.Info.State is BackgroundAppState.ManagedByWindows),
            FilterRestricted => rows.Where(row => row.Info.State is BackgroundAppState.Protected
                or BackgroundAppState.Unknown or BackgroundAppState.Unavailable),
            FilterUnmanageable => rows.Where(row => row.Info.State is BackgroundAppState.NotManageable),
            _ => rows,
        };
        Visible = rows.ToArray();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(BackgroundAppRow.Choice)) ApplyCommand.NotifyCanExecuteChanged();
    }
}

internal static class BackgroundAppsViewModelExtensions
{
    /// <summary>Anexa um item final quando a condição acontece (resumo "+N" das confirmações).</summary>
    public static IEnumerable<string> AppendIf(this IEnumerable<string> source, bool condition, Func<string> item)
    {
        foreach (var value in source) yield return value;
        if (condition) yield return item();
    }
}
