using System.ComponentModel;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;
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

    private readonly BackgroundAppsService _service;
    private readonly IWindowsFeatureConfirmation _confirmation;
    private BackgroundAppsSnapshot? _snapshot;
    private IReadOnlyList<BackgroundAppRow> _rows = [];

    public BackgroundAppsViewModel(BackgroundAppsService service, IWindowsFeatureConfirmation confirmation)
    {
        Title = LocalizationService.Source("Message.BackgroundApps");
        _service = service;
        _confirmation = confirmation;
    }

    [ObservableProperty] private IReadOnlyList<BackgroundAppRow> _visible = [];
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private int _selectedFilterIndex;
    [ObservableProperty] private int _allowedCount;
    [ObservableProperty] private int _blockedCount;
    [ObservableProperty] private int _manageableCount;
    [ObservableProperty] private LocalizedMessages _status = new();
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _undoText = LocalizationService.Source("Message.NoChangeToUndo");

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    private bool _isBusy;

    public bool CanInteract => !IsBusy;

    public bool HasVisibleApps => Visible.Count > 0;

    /// <summary>Navegação para a aba Inicializar, conectada pelo MainViewModel.</summary>
    internal Action? OpenStartupRequested;

    partial void OnVisibleChanged(IReadOnlyList<BackgroundAppRow> value) => OnPropertyChanged(nameof(HasVisibleApps));

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedFilterIndexChanged(int value) => ApplyFilter();

    private bool CanRefresh() => !IsBusy;
    private bool CanApply() => !IsBusy && _rows.Any(row => row.Choice is { } choice && choice.Value != row.Info.Permission);
    private bool CanRestore() => !IsBusy && _snapshot?.Undo is { Count: > 0 };

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    public async Task RefreshAsync()
    {
        IsBusy = true;
        Status = new("Message.ReadingBackgroundApps");
        Message = "";
        try
        {
            _snapshot = await _service.ReadAsync();
            RebuildRows();
            Status = new(_snapshot.StatusKeys.ToArray());
            UndoText = _snapshot.Undo is { Count: > 0 }
                ? LocalizationService.Source("Message.BackgroundUndoAvailable0", _snapshot.Undo.Count)
                : LocalizationService.Source("Message.NoChangeToUndo");
        }
        catch (Exception ex) when (StartupErrors.Expected(ex))
        {
            ReplaceRows([]);
            Status = new("Message.BackgroundScanFailed");
            UndoText = LocalizationService.Source("Message.NoChangeToUndo");
        }
        finally { IsBusy = false; }
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        var changes = PendingChanges();
        if (changes.Length == 0) return;
        if (!_confirmation.Confirm(LocalizationService.Source("Message.BackgroundApplyTitle"),
                ConfirmBody(changes))) return;

        IsBusy = true;
        try
        {
            var result = await _service.ApplyAsync(changes, confirmed: true);
            await ReloadAsync();
            Message = result.Message;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task RestoreAsync()
    {
        if (_snapshot?.Undo is not { Count: > 0 } undo) return;
        var inverted = undo.Select(change => change with { Before = change.After, After = change.Before }).ToArray();
        var lines = inverted.Take(ConfirmationPreviewLines)
            .Select(change => LocalizationService.Source("Message.BackgroundRestoreLine01",
                change.Name, BackgroundAppRow.LabelFor(change.After)))
            .AppendIf(inverted.Length > ConfirmationPreviewLines,
                () => LocalizationService.Source("Message.BackgroundMore0", inverted.Length - ConfirmationPreviewLines));
        if (!_confirmation.Confirm(LocalizationService.Source("Message.BackgroundRestoreTitle"),
                string.Join("\n", lines)))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _service.UndoAsync(inverted, confirmed: true);
            await ReloadAsync();
            Message = result.Message;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void OpenStartup(BackgroundAppRow row) => OpenStartupRequested?.Invoke();

    private async Task ReloadAsync()
    {
        _snapshot = await _service.ReadAsync();
        RebuildRows();
        Status = new(_snapshot.StatusKeys.ToArray());
        UndoText = _snapshot.Undo is { Count: > 0 }
            ? LocalizationService.Source("Message.BackgroundUndoAvailable0", _snapshot.Undo.Count)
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

    private void RebuildRows()
    {
        ReplaceRows((_snapshot?.Apps ?? []).Select(BuildRow).ToArray());
        AllowedCount = _rows.Count(row => row.Info.State is BackgroundAppState.Allowed or BackgroundAppState.AllowedByPolicy);
        BlockedCount = _rows.Count(row => row.Info.State is BackgroundAppState.Blocked
            or BackgroundAppState.BlockedByPolicy or BackgroundAppState.BlockedGlobally);
        ManageableCount = _rows.Count(row => row.Info.CanChoose);
    }

    private void ReplaceRows(IReadOnlyList<BackgroundAppRow> rows)
    {
        foreach (var row in _rows) row.PropertyChanged -= OnRowChanged;
        _rows = rows;
        foreach (var row in _rows) row.PropertyChanged += OnRowChanged;
        ApplyFilter();
        ApplyCommand.NotifyCanExecuteChanged();
        RestoreCommand.NotifyCanExecuteChanged();
    }

    private BackgroundAppRow BuildRow(BackgroundAppInfo info)
    {
        var choices = info.CanChoose
            ? new BackgroundAppChoice[]
            {
                new(BackgroundAppPermission.ManagedByWindows, LocalizationService.Source("Message.BackgroundStateManaged")),
                new(BackgroundAppPermission.Allowed, LocalizationService.Source("Message.BackgroundStateAllowed")),
                new(BackgroundAppPermission.Blocked, LocalizationService.Source("Message.BackgroundStateBlocked")),
            }
            : [];
        return new(info, choices, LoaderFor(info));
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
            FilterRestricted => rows.Where(row => row.Info.State is BackgroundAppState.Protected or BackgroundAppState.Unknown),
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
