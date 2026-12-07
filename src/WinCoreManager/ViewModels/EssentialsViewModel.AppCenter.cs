using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.ViewModels;

public partial class EssentialsViewModel
{
    private AppCenter? _appCenter;
    private AppKitStore? _kits;
    private AppCenterIcons? _icons;
    private readonly IProgramInventoryService? _inventory;
    private readonly SemaphoreSlim _iconInventoryGate = new(1, 1);
    private IReadOnlyList<InstalledProgram>? _iconInventory;
    private DateTimeOffset _iconInventoryReadAt;
    internal TryReserveOperation? TryReservePackageChange { get; set; }
    internal WindowsServicingGate? ServicingGate { get; set; }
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
    [ObservableProperty] private bool _appCenterAvailabilityChecked;
    [ObservableProperty] private bool _appCenterChecked;

    internal EssentialsViewModel(IEssentialNavigation navigation, IEssentialInstallationService installation,
        AppCenter appCenter, AppKitStore kits, AppCenterIcons icons, IProgramInventoryService? inventory = null) : this(navigation, installation)
    {
        _appCenter = appCenter;
        _kits = kits;
        _icons = icons;
        _inventory = inventory;
        AppHub = new(this);
    }

    public bool IsAppSelected(string id) => SelectedAppIds.Contains(id, StringComparer.OrdinalIgnoreCase);

    public void SetAppSelected(string id, bool selected)
    {
        if (AppCenterCatalog.PackageForSelection(id) is null || InstallSelectedAppsCommand.IsRunning || IsAppSelected(id) == selected) return;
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
            SelectedAppIds = Array.AsReadOnly(AppCenterCatalog.ValidateKitPackages(kit.Packages).Select(AppCenterCatalog.SelectionKey).ToArray());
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
    private Task OpenAppCenterAsync() => LoadAppCenterAsync(detectInstalled: false, CancellationToken.None);

    [RelayCommand(IncludeCancelCommand = true)]
    private Task RefreshAppCenterAsync(CancellationToken token) => LoadAppCenterAsync(detectInstalled: true, token);

    private async Task LoadAppCenterAsync(bool detectInstalled, CancellationToken token)
    {
        if (_appCenter is null || _kits is null) return;
        AppCenterError = null;
        AppCenterAvailabilityChecked = false;
        try
        {
            InstallationAvailabilityReason = await _appCenter.CheckInstallationAsync(token);
            AppCenterAvailabilityChecked = true;
            AppInstallationHistory = await _appCenter.HistoryAsync();
            AppKits = await Task.Run(_kits.Read, token);
            if (!detectInstalled) return;
            // Fonte remota permitida, somente no Atualizar iniciado pelo usuário: busca os ícones
            // oficiais que faltam no cache (domínios dos próprios editores) antes de detectar os
            // instalados; abrir e navegar na Central permanecem offline.
            if (_icons is not null) await _icons.CacheAllAsync(token, id => EssentialApp.BundledArt(id) is not null);
            _states = await _installation.DetectAsync(token);
            _catalogStates = InstallationAvailabilityReason is "WinGetUnavailable" or "WinGetUserContextUnavailable"
                ? new Dictionary<string, EssentialDetection>() : await _appCenter.DetectAsync(token);
            AppCenterChecked = true;
            UpdateResults();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (AppCenterFailure(ex))
        {
            DiagnosticTrace.Operation("app-center.inventory", ex, "previous results retained");
            AppCenterError = "RefreshFailed";
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task InstallSelectedAppsAsync(CancellationToken token)
    {
        if (_appCenter is null || TryReservePackageChange is null || ConfirmInstallation is null || SelectedAppIds.Count == 0) return;
        AppCenterError = null;
        LastInstallReport = null;
        var selection = SelectedAppIds.ToArray();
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
        var progress = new Progress<AppInstallProgress>(item =>
        {
            var previous = InstallationProgress.FirstOrDefault(existing => existing.AppId == item.AppId);
            if (previous?.State != AppInstallState.Waiting && previous?.State != AppInstallState.Installing) return;
            InstallationProgress = InstallationProgress.Select(value => value.AppId == item.AppId ? item : value).ToArray();
        });
        InstallationProgress = selection.Select(id => new AppInstallProgress(id, AppInstallState.Waiting)).ToArray();
        IsValidatingApps = true;
        try
        {
            var report = await _appCenter.RunAsync(selection, packages =>
            {
                IsValidatingApps = false;
                return ConfirmInstallation(packages);
            }, reserve, ((IProgress<AppInstallProgress>)progress).Report, token);
            LastInstallReport = report;
            InstallationProgress = report.Results;
            var installed = report.Results.Where(item => item.State is AppInstallState.Installed or AppInstallState.AlreadyInstalled);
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
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            InstallationProgress = selection.Select(id => new AppInstallProgress(id, AppInstallState.Cancelled)).ToArray();
        }
        catch (Exception ex) when (AppCenterFailure(ex))
        {
            DiagnosticTrace.Operation("app-center.install", ex, "see package recovery");
            AppCenterError = "InstallationFailed";
        }
        finally { IsValidatingApps = false; }
    }

    [ObservableProperty] private bool _isValidatingApps;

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
