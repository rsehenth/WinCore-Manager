// Contrato de apresentação: os nomes públicos abaixo são exatamente o que os XAML ligam.
// A lógica aqui só simula a interação em memória (filtro, seleção, fila). Nada toca o Windows.
// Na integração, estes tipos são substituídos pelos ViewModels reais. Ver docs/integration/NEBULA-FEATURE-UI-SPEC.md.
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace NebulaFeatures;

public enum Tone { Neutral, Success, Warning, Danger, Info, Locked }

/// <summary>Estado exibido pelo template StatusBadge.</summary>
public sealed record Status(string Text, Tone Tone = Tone.Neutral);

public sealed record Option<T>(string Label, T Value)
{
    public override string ToString() => Label;
}

// ───────────────────────────── Central de Apps ─────────────────────────────

public enum HubFilter { All, NotInstalled, Installed, Selected }

public sealed partial class HubApp : ObservableObject
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Publisher { get; init; }
    public required string Description { get; init; }
    public required string Category { get; init; }
    public ImageSource? Icon { get; init; }
    public string? IconPath { get; init; }
    public bool Installed { get; init; }
    public string? Version { get; init; }
    /// <summary>Sem pacote WinGet: o cartão oferece a página oficial em vez da caixa de seleção.</summary>
    public bool ManualOnly { get; init; }
    public bool CanSelect => !Installed && !ManualOnly;
    public Status State => Installed
        ? new(Version is null ? Text.Get("AppHub.Installed") : Text.Format("AppHub.InstalledVersion", Version), Tone.Success)
        : ManualOnly ? new(Text.Get("AppHub.Manual"), Tone.Info) : new(Text.Get("AppHub.NotInstalled"));

    [ObservableProperty] private bool _isSelected;
}

public sealed record HubCategory(string? Key, string Name, int Count);

public sealed record HubGroup(string Name, IReadOnlyList<HubApp> Apps);

public sealed record QueueItem(string Name, Status Stage, string Detail)
{
    public ImageSource? Icon { get; init; }
    public string? IconPath { get; init; }
    public bool IsActive { get; init; }
    /// <summary>Nulo = o serviço não informou percentual: barra indeterminada, nunca número inventado.</summary>
    public double? Percent { get; init; }
    public bool IsIndeterminate => IsActive && Percent is null;
    public double PercentValue => Percent ?? 0;
    public string PercentText => Percent is { } value ? value.ToString("0", Text.Culture) + "%" : "";
    public bool CanCancel { get; init; }
    public bool CanRetry { get; init; }
}

public sealed record HubHistoryRow(DateTime When, string Name, string Version, Status Result, string Detail)
{
    public string WhenText => When.ToString("g", Text.Culture);
}

public sealed record HubKit(string Name, string Description, IReadOnlyList<HubApp> Apps)
{
    /// <summary>Kit salvo pelo usuário: pode ser excluído.</summary>
    public bool IsCustom { get; init; }
    public string CountText => Text.Format("AppHub.KitCount", Apps.Count(app => app.Installed), Apps.Count);
    public bool HasMissing => Apps.Any(app => app.CanSelect);
}

public sealed partial class AppHubViewModel : ObservableObject
{
    private readonly IReadOnlyList<HubApp> _catalog;

    public AppHubViewModel(IReadOnlyList<HubApp> catalog, IReadOnlyList<HubKit> kits,
        IEnumerable<QueueItem> queue, IReadOnlyList<HubHistoryRow> history)
    {
        _catalog = catalog;
        Kits = new(kits);
        Queue = new(queue);
        History = history;
        FilterOptions =
        [
            new(Text.Get("AppHub.FilterAll"), HubFilter.All), new(Text.Get("AppHub.FilterNotInstalled"), HubFilter.NotInstalled),
            new(Text.Get("AppHub.FilterInstalled"), HubFilter.Installed), new(Text.Get("AppHub.FilterSelected"), HubFilter.Selected),
        ];
        Categories = new[] { new HubCategory(null, Text.Get("AppHub.AllApps"), catalog.Count) }
            .Concat(catalog.GroupBy(app => app.Category).Select(group => new HubCategory(group.Key, group.Key, group.Count()))).ToArray();
        _selectedFilter = FilterOptions[0];
        _selectedCategory = Categories[0];
        foreach (var app in catalog) app.PropertyChanged += OnAppChanged;
        Apply();
    }

    public IReadOnlyList<Option<HubFilter>> FilterOptions { get; }
    public IReadOnlyList<HubCategory> Categories { get; }
    public ObservableCollection<HubKit> Kits { get; }
    public ObservableCollection<QueueItem> Queue { get; }
    public IReadOnlyList<HubHistoryRow> History { get; }
    public IReadOnlyList<HubGroup> Groups { get; private set; } = [];
    public IReadOnlyList<HubApp> Selected => _catalog.Where(app => app.IsSelected).ToArray();
    public int SelectedCount => Selected.Count;
    public bool HasSelection => SelectedCount > 0;
    public bool IsEmpty => !IsLoading && Error.Length == 0 && Groups.Count == 0;
    public bool IsQueueEmpty => Queue.Count == 0;
    public bool HasQueue => Queue.Count > 0;
    public bool IsHistoryEmpty => History.Count == 0;
    public string SelectedText => Text.Format("AppHub.SelectedCount", SelectedCount);
    public string InstallText => HasSelection ? Text.Format("AppHub.InstallCount", SelectedCount) : Text.Get("AppHub.Install");
    public string InstalledText => IsLoading || Error.Length > 0 || _catalog.Count == 0
        ? "" : Text.Format("AppHub.InstalledSummary", _catalog.Count(app => app.Installed), _catalog.Count);
    public int QueueDone => Queue.Count(item => item.Stage.Tone == Tone.Success);
    public int QueueTotal => Math.Max(1, Queue.Count);
    public string QueueText => Text.Format("AppHub.QueueSummary", QueueDone, Queue.Count);
    public bool RestartRequired { get; init; }

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private string _kitName = "";
    [ObservableProperty] private Option<HubFilter> _selectedFilter;
    [ObservableProperty] private HubCategory _selectedCategory;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _error = "";

    partial void OnSearchTextChanged(string value) => Apply();
    partial void OnKitNameChanged(string value) => SaveKitCommand.NotifyCanExecuteChanged();
    partial void OnSelectedFilterChanged(Option<HubFilter> value) => Apply();
    partial void OnSelectedCategoryChanged(HubCategory value) => Apply();
    partial void OnIsLoadingChanged(bool value) => Apply();
    partial void OnErrorChanged(string value)
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(InstalledText));
    }

    private void OnAppChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectedText));
        OnPropertyChanged(nameof(InstallText));
        InstallCommand.NotifyCanExecuteChanged();
        ClearSelectionCommand.NotifyCanExecuteChanged();
        SaveKitCommand.NotifyCanExecuteChanged();
        if (SelectedFilter.Value == HubFilter.Selected) Apply();
    }

    private void Apply()
    {
        var compare = Text.Culture.CompareInfo;
        var words = SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        const System.Globalization.CompareOptions loose =
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
        Groups = IsLoading ? [] : _catalog
            .Where(app => SelectedCategory?.Key is null || app.Category == SelectedCategory.Key)
            .Where(app => SelectedFilter?.Value switch
            {
                HubFilter.NotInstalled => !app.Installed,
                HubFilter.Installed => app.Installed,
                HubFilter.Selected => app.IsSelected,
                _ => true,
            })
            .Where(app => words.All(word => compare.IndexOf($"{app.Name} {app.Publisher} {app.Description}", word, loose) >= 0))
            .GroupBy(app => app.Category).Select(group => new HubGroup(group.Key, group.ToArray())).ToArray();
        OnPropertyChanged(nameof(Groups));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void QueueChanged()
    {
        foreach (var name in new[] { nameof(IsQueueEmpty), nameof(HasQueue), nameof(QueueDone), nameof(QueueTotal), nameof(QueueText) })
            OnPropertyChanged(name);
    }

    [RelayCommand] private void Refresh() => Apply();

    /// <summary>Real: confirmar (diálogo), enfileirar e instalar um a um. Aqui: só mostra a fila aguardando.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Install()
    {
        foreach (var app in Selected)
        {
            Queue.Add(new(app.Name, new(Text.Get("AppHub.Waiting")), Text.Get("AppHub.SampleOnly"))
                { Icon = app.Icon, IconPath = app.IconPath, CanCancel = true });
            app.IsSelected = false;
        }
        QueueChanged();
        SelectedTab = 2;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ClearSelection()
    {
        foreach (var app in Selected) app.IsSelected = false;
    }

    [RelayCommand] private void Remove(HubApp app) => app.IsSelected = false;

    [RelayCommand]
    private void SelectKit(HubKit kit)
    {
        foreach (var app in kit.Apps.Where(app => app.CanSelect)) app.IsSelected = true;
        SelectedTab = 0;
    }

    [RelayCommand] private void CancelItem(QueueItem item) { Queue.Remove(item); QueueChanged(); }

    [RelayCommand]
    private void CancelAll()
    {
        foreach (var item in Queue.Where(item => item.CanCancel).ToArray()) Queue.Remove(item);
        QueueChanged();
    }

    [RelayCommand]
    private void Retry(QueueItem item) =>
        Queue[Queue.IndexOf(item)] = item with { Stage = new(Text.Get("AppHub.Waiting")), CanRetry = false, CanCancel = true };

    [RelayCommand] private void OpenPage(HubApp app) { }
    private bool CanSaveKit() => HasSelection && KitName.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanSaveKit))]
    private void SaveKit()
    {
        Kits.Add(new(KitName.Trim(), Text.Get("AppHub.CustomKit"), Selected) { IsCustom = true });
        KitName = "";
        SelectedTab = 1;
    }

    [RelayCommand] private void DeleteKit(HubKit kit) => Kits.Remove(kit);
}

// ───────────────────────────── Inicializar ─────────────────────────────
// Mesmos nomes de StartupViewModel/StartupRow já existentes; Impact é o único campo novo (opcional).

public sealed record StartupEntryContract(bool CanChange);

public sealed record StartupRowContract(string Name, string Publisher, string Source, string Status, bool Enabled, bool Disabled)
{
    public bool? PendingEnabled { get; init; }
    public bool SwitchEnabled => PendingEnabled ?? Enabled;
    public required StartupEntryContract Entry { get; init; }
    public required string FilePath { get; init; }
    public string Location { get; init; } = "";
    public string Arguments { get; init; } = "—";
    public string OriginalCommand { get; init; } = "";
    public string Details { get; init; } = "";
    public string? Impact { get; init; }
    public bool CanManageInWindows { get; init; }
    public string Action { get; init; } = "";
}

public sealed partial class StartupViewModelContract : ObservableObject
{
    private readonly List<StartupRowContract> _all;
    private readonly HashSet<string> _pending = new(StringComparer.Ordinal);
    public string PendingText => _pending.Count == 0 ? "" : Text.Format("Startup.PendingCount", _pending.Count);

    public StartupViewModelContract(IEnumerable<StartupRowContract> rows)
    {
        _all = rows.ToList();
        StatusOptions =
        [
            new(Text.Of("Todos", "All"), 0), new(Text.Of("Ativados", "Enabled"), 1),
            new(Text.Of("Desativados", "Disabled"), 2), new(Text.Of("Protegidos", "Protected"), 3),
        ];
        SourceOptions = new[] { Text.Of("Todas as origens", "All sources") }.Concat(_all.Select(row => row.Source).Distinct())
            .Select((label, index) => new Option<int>(label, index)).ToArray();
        _selectedStatus = StatusOptions[0];
        _selectedSource = SourceOptions[0];
        Filter();
    }

    public IReadOnlyList<Option<int>> StatusOptions { get; }
    public IReadOnlyList<Option<int>> SourceOptions { get; }
    public IReadOnlyList<StartupRowContract> Rows { get; private set; } = [];
    public int TotalCount => _all.Count;
    public int EnabledCount => _all.Count(row => row.Enabled);
    public int DisabledCount => _all.Count(row => row.Disabled);
    public string CountText => Text.Format("Startup.Shown", Rows.Count, _all.Count);
    public bool HasSelection => SelectedRow is not null;

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private Option<int> _selectedStatus;
    [ObservableProperty] private Option<int> _selectedSource;
    [ObservableProperty] private StartupRowContract? _selectedRow;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _warning = "";

    partial void OnSearchTextChanged(string value) => Filter();
    partial void OnSelectedStatusChanged(Option<int> value) => Filter();
    partial void OnSelectedSourceChanged(Option<int> value) => Filter();
    partial void OnSelectedRowChanged(StartupRowContract? value) => OnPropertyChanged(nameof(HasSelection));

    private void Filter()
    {
        Rows = _all.Where(row => SelectedStatus.Value switch
            {
                1 => row.Enabled, 2 => row.Disabled, 3 => !row.Entry.CanChange, _ => true,
            })
            .Where(row => SelectedSource.Value == 0 || row.Source == SelectedSource.Label)
            .Where(row => $"{row.Name} {row.Publisher} {row.FilePath}".Contains(SearchText.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .Select(row => _pending.Contains(row.Name) ? row with
                {
                    PendingEnabled = !row.Enabled,
                    Status = Text.Get(row.Enabled ? "Startup.PendingDisable" : "Startup.PendingEnable"),
                } : row)
            .ToArray();
        foreach (var name in new[] { nameof(Rows), nameof(CountText), nameof(EnabledCount), nameof(DisabledCount), nameof(PendingText) })
            OnPropertyChanged(name);
        ApplyCommand.NotifyCanExecuteChanged();
        DiscardCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void StageChange(StartupRowContract row)
    {
        if (!row.Entry.CanChange) return;
        if (!_pending.Remove(row.Name)) _pending.Add(row.Name);
        Filter();
    }

    private bool HasPending() => _pending.Count > 0;

    [RelayCommand(CanExecute = nameof(HasPending))]
    private void Apply()
    {
        for (var index = 0; index < _all.Count; index++)
        {
            var row = _all[index];
            if (!_pending.Contains(row.Name)) continue;
            var enable = !row.Enabled;
            _all[index] = row with
            {
                Enabled = enable, Disabled = !enable,
                Status = enable ? Text.Of("Ativado", "Enabled") : Text.Of("Desativado", "Disabled"),
            };
            Message = Text.Format("Startup.SampleChanged", row.Name);
        }
        Discard();
    }

    [RelayCommand(CanExecute = nameof(HasPending))]
    private void Discard()
    {
        _pending.Clear();
        Filter();
    }

    [RelayCommand] private void Refresh() => Filter();
    [RelayCommand] private void Cancel() => IsBusy = false;
    [RelayCommand] private void OpenLocation() { }
    [RelayCommand] private void OpenNative(StartupRowContract row) { }
}

// ───────────────────────────── Privacidade e Segurança ─────────────────────────────

public sealed record PrivacySetting(string Id, string Name, string Description, string Consequence, Status State)
{
    public bool RequiresAdmin { get; init; }
    public bool CanChange { get; init; } = true;
    public string ChangeLabel { get; init; } = "";
    public bool CanUndo { get; init; }
    /// <summary>Por que não há ação (política da organização, versão do Windows…).</summary>
    public string UnavailableReason { get; init; } = "";
}

public sealed record PrivacyGroup(string Name, IReadOnlyList<PrivacySetting> Settings);

/// <summary>Proteção crítica: somente leitura + página oficial. Não há alternância.</summary>
public sealed record SecurityItem(string Name, string Description, Status State, string Guidance, string LinkLabel, Uri Link);

public sealed record PrivacyFinding(string Title, string Description, Status Severity, int TargetTab, string ActionLabel);

public sealed record PrivacyChange(DateTime When, string Setting, string From, string To, Status Result, bool CanUndo)
{
    public string WhenText => When.ToString("g", Text.Culture);
}

public sealed partial class PrivacyViewModel : ObservableObject
{
    public PrivacyViewModel(IReadOnlyList<PrivacyFinding> findings, IReadOnlyList<PrivacyGroup> tracking,
        IReadOnlyList<PrivacyGroup> permissions, IReadOnlyList<SecurityItem> security, IEnumerable<PrivacyChange> history)
    {
        Findings = findings;
        _tracking = tracking;
        _permissions = permissions;
        Security = security;
        History = new(history);
    }

    public IReadOnlyList<PrivacyFinding> Findings { get; }
    public IReadOnlyList<SecurityItem> Security { get; }
    public ObservableCollection<PrivacyChange> History { get; }
    private bool Unread => IsLoading || Error.Length > 0;
    public string ToReviewText => Unread ? "—" : Findings.Count.ToString(Text.Culture);
    public string ProtectionsText => Unread || Security.Count == 0
        ? "—" : Text.Format("Privacy.ProtectionsOn", Security.Count(item => item.State.Tone == Tone.Success), Security.Count);
    public string ChangesText => History.Count.ToString(Text.Culture);
    public bool IsHistoryEmpty => History.Count == 0;

    private IReadOnlyList<PrivacyGroup> _tracking;
    private IReadOnlyList<PrivacyGroup> _permissions;
    public IReadOnlyList<PrivacyGroup> Tracking => _tracking;
    public IReadOnlyList<PrivacyGroup> Permissions => _permissions;
    public bool IsTrackingEmpty => !Unread && _tracking.Count == 0;
    public bool IsPermissionsEmpty => !Unread && _permissions.Count == 0;

    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private string _message = "";

    [RelayCommand] private void Refresh() { }
    [RelayCommand] private void OpenFinding(PrivacyFinding finding) => SelectedTab = finding.TargetTab;
    [RelayCommand] private void OpenOfficial(SecurityItem item) { }

    [RelayCommand]
    private void Change(PrivacySetting setting) => Replace(setting, setting with
    {
        State = new(Text.Get("Privacy.ChangedByYou"), Tone.Success), CanUndo = true, CanChange = false,
    });

    [RelayCommand]
    private void Undo(PrivacySetting setting) => Replace(setting, setting with
    {
        State = new(Text.Get("Privacy.Restored")), CanUndo = false, CanChange = true,
    });

    [RelayCommand] private void UndoChange(PrivacyChange change) { History.Remove(change); OnPropertyChanged(nameof(ChangesText)); }

    private void Replace(PrivacySetting before, PrivacySetting after)
    {
        PrivacyGroup[] Swap(IReadOnlyList<PrivacyGroup> groups) =>
            groups.Select(group => group with { Settings = group.Settings.Select(item => item == before ? after : item).ToArray() }).ToArray();
        _tracking = Swap(_tracking);
        _permissions = Swap(_permissions);
        History.Insert(0, new(DateTime.Now, before.Name, before.State.Text, after.State.Text,
            new(Text.Get("Privacy.Sample"), Tone.Info), after.CanUndo));
        Message = Text.Format("Privacy.SampleChanged", before.Name);
        OnPropertyChanged(nameof(Tracking));
        OnPropertyChanged(nameof(Permissions));
        OnPropertyChanged(nameof(ChangesText));
        OnPropertyChanged(nameof(IsHistoryEmpty));
    }
}

// ───────────────────────────── Aplicativos do Windows ─────────────────────────────
// Nomes compatíveis com OptionalAppRow (Name, Eligible, IsSelected, Summary, Impact, Identity, Method, StoreLinkVisibility).

public sealed partial class WindowsAppRow : ObservableObject
{
    public required string Name { get; init; }
    public required string Summary { get; init; }
    public required string Impact { get; init; }
    public required string Identity { get; init; }
    public required string Method { get; init; }
    public ImageSource? Icon { get; init; }
    public string? IconPath { get; init; }
    public bool Eligible { get; init; }
    public bool Suggested { get; init; }
    public bool Installed { get; init; } = true;
    public required Status Protection { get; init; }
    public required Status Classification { get; init; }
    /// <summary>Visível sem expandir quando o app não pode ser removido. Vazio quando elegível.</summary>
    public string ProtectionReason { get; init; } = "";
    public string Dependencies { get; init; } = "";
    public System.Windows.Visibility StoreLinkVisibility { get; init; } = System.Windows.Visibility.Collapsed;

    [ObservableProperty] private bool _isSelected;
}

// ───────────────────────────── Atualizador de Drivers ─────────────────────────────

public sealed partial class DriverUpdate : ObservableObject
{
    public required string Device { get; init; }
    public required string Manufacturer { get; init; }
    public required string Class { get; init; }
    public required string InstalledVersion { get; init; }
    public required string AvailableVersion { get; init; }
    public required Status Signature { get; init; }
    public long? SizeBytes { get; init; }
    /// <summary>Nulo = o Windows Update não informa (pode pedir).</summary>
    public bool? RequiresRestart { get; init; }
    public Status Stage { get; init; } = new("");
    public double? Percent { get; init; }
    public bool IsActive { get; init; }
    public string Error { get; init; } = "";
    public bool CanSelect { get; init; } = true;
    public string Source => "Windows Update";
    public string SizeText => SizeBytes is { } bytes ? (bytes / 1048576d).ToString("0.0", Text.Culture) + " MiB" : "—";
    public bool IsIndeterminate => IsActive && Percent is null;
    public double PercentValue => Percent ?? 0;
    public bool HasStage => Stage.Text.Length > 0;
    public string RestartText => Text.Get(RequiresRestart switch { true => "Drivers.NeedsRestart", false => "Drivers.NoRestart", _ => "Drivers.MayRestart" });

    [ObservableProperty] private bool _isSelected;
}

public sealed record DriverDevice(string Device, string Manufacturer, string Class, string Version, string Date, Status Signature, Status State);

public sealed record DriverBackup(DateTime When, string Contents, string Size, string Path)
{
    public string WhenText => When.ToString("g", Text.Culture);
}

public sealed record DriverHistoryRow(DateTime When, string Device, string Change, Status Result, string Detail)
{
    public string WhenText => When.ToString("g", Text.Culture);
}

public sealed partial class DriversViewModel : ObservableObject
{
    private readonly IReadOnlyList<DriverDevice> _devices;

    public DriversViewModel(IReadOnlyList<DriverDevice> devices, IReadOnlyList<DriverUpdate> updates,
        IReadOnlyList<DriverBackup> backups, IReadOnlyList<DriverHistoryRow> history)
    {
        _devices = devices;
        Updates = updates;
        Backups = backups;
        History = history;
        foreach (var update in updates)
            update.PropertyChanged += (_, _) =>
            {
                foreach (var name in new[] { nameof(SelectedCount), nameof(SelectionText), nameof(AllSelected) }) OnPropertyChanged(name);
                InstallCommand.NotifyCanExecuteChanged();
            };
        Apply();
    }

    public IReadOnlyList<DriverUpdate> Updates { get; }
    public IReadOnlyList<DriverBackup> Backups { get; }
    public IReadOnlyList<DriverHistoryRow> History { get; }
    public IReadOnlyList<DriverDevice> Devices { get; private set; } = [];
    private string Read(int value) => IsSearching || Error.Length > 0 ? "—" : value.ToString(Text.Culture);
    public string InstalledCount => Read(_devices.Count);
    public string UpdateCount => Read(Updates.Count);
    public string ProblemCount => Read(_devices.Count(device => device.State.Tone is Tone.Warning or Tone.Danger));
    public string LastSearchText { get; init; } = "—";
    public bool RestartRequired { get; init; }
    public bool HasUpdates => Updates.Count > 0;
    public bool IsUpToDate => !IsSearching && Error.Length == 0 && Updates.Count == 0;
    public bool IsBackupsEmpty => Backups.Count == 0;
    public bool IsHistoryEmpty => History.Count == 0;
    public int SelectedCount => Updates.Count(update => update.IsSelected);
    /// <summary>Falso = o motor só pesquisa e faz backup; a tela explica e não oferece a ação.</summary>
    public bool InstallationEnabled { get; init; } = true;
    public bool IsInstallationLocked => !InstallationEnabled;
    public bool CanInstall => InstallationEnabled && SelectedCount > 0 && !IsSearching && !Updates.Any(update => update.IsActive);

    public string SelectionText
    {
        get
        {
            var selected = Updates.Where(update => update.IsSelected).ToArray();
            if (selected.Length == 0) return Text.Get("Drivers.NothingSelected");
            // Só soma quando todos informam tamanho; total parcial pareceria o total.
            return selected.All(update => update.SizeBytes is not null)
                ? Text.Format("Drivers.SelectionSize", selected.Length, (selected.Sum(u => u.SizeBytes!.Value) / 1048576d).ToString("0.0", Text.Culture))
                : Text.Format("Drivers.SelectionUnknownSize", selected.Length);
        }
    }

    public bool? AllSelected
    {
        get => SelectedCount == 0 ? false : SelectedCount == Updates.Count(update => update.CanSelect) ? true : null;
        set
        {
            foreach (var update in Updates.Where(update => update.CanSelect)) update.IsSelected = value == true;
        }
    }

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private bool _isSearching;
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private bool _backupBeforeInstall = true;
    [ObservableProperty] private string _message = "";

    partial void OnSearchTextChanged(string value) => Apply();
    partial void OnIsSearchingChanged(bool value) { OnPropertyChanged(nameof(IsUpToDate)); InstallCommand.NotifyCanExecuteChanged(); }
    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(IsUpToDate));

    private void Apply()
    {
        Devices = _devices.Where(device => $"{device.Device} {device.Manufacturer} {device.Class}"
            .Contains(SearchText.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToArray();
        OnPropertyChanged(nameof(Devices));
    }

    [RelayCommand] private void Search() => Error = "";
    [RelayCommand] private void Cancel() => IsSearching = false;
    [RelayCommand(CanExecute = nameof(CanInstall))] private void Install() => Message = Text.Get("Drivers.SampleInstall");
    [RelayCommand] private void Backup() => Message = Text.Get("Drivers.SampleOnly");
    [RelayCommand] private void Restore(DriverBackup backup) => Message = Text.Get("Drivers.SampleOnly");
    [RelayCommand] private void OpenFolder(DriverBackup backup) => Message = Text.Get("Drivers.SampleOnly");
}
