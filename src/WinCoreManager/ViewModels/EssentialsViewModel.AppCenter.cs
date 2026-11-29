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

namespace WinCoreManager.ViewModels;

public partial class EssentialsViewModel
{
    private AppCenter? _appCenter;
    private AppKitStore? _kits;
    private AppCenterIcons? _icons;
    internal TryReserveOperation? TryReservePackageChange { get; set; }
    private IReadOnlyDictionary<string, EssentialDetection> _catalogStates = new Dictionary<string, EssentialDetection>();
    internal Func<bool>? AppChangesBlocked { get; set; }
    internal Func<bool>? HasPackageRecovery { get; set; }
    internal Action? OpenAppPackageRecovery { get; set; }
    public AppHubPresentation? AppHub { get; }
    internal AppCatalog? Catalog => _appCenter?.Catalog;
    public bool CanUseAppCenter => _appCenter is not null;
    public Func<IReadOnlyList<WinGetPackage>, bool>? ConfirmInstallation { get; set; }

    [ObservableProperty] private IReadOnlyList<string> _selectedAppIds = [];
    [ObservableProperty] private IReadOnlyList<AppInstallProgress> _installationProgress = [];
    [ObservableProperty] private IReadOnlyList<HistoryRecord> _appInstallationHistory = [];
    [ObservableProperty] private IReadOnlyList<AppKit> _appKits = [];
    [ObservableProperty] private AppInstallReport? _lastInstallReport;
    [ObservableProperty] private string? _appCenterError;
    [ObservableProperty] private string? _installationAvailabilityReason;
    [ObservableProperty] private bool _appCenterChecked;

    internal EssentialsViewModel(IEssentialNavigation navigation, IEssentialInstallationService installation,
        AppCenter appCenter, AppKitStore kits, AppCenterIcons icons) : this(navigation, installation)
    {
        _appCenter = appCenter;
        _kits = kits;
        _icons = icons;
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

    public Task<BitmapSource?> LoadAppIconAsync(string id, CancellationToken token) =>
        _icons?.ReadAsync(id, token) ?? Task.FromResult<BitmapSource?>(null);

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task RefreshAppCenterAsync(CancellationToken token)
    {
        if (_appCenter is null || _kits is null) return;
        AppCenterError = null;
        try
        {
            InstallationAvailabilityReason = await _appCenter.CheckInstallationAsync(token);
            AppCenterChecked = true;
            AppInstallationHistory = await _appCenter.HistoryAsync();
            AppKits = await Task.Run(_kits.Read, token);
            _catalogStates = InstallationAvailabilityReason is "WinGetUnavailable" or "WinGetRequiresStandardUser"
                ? new Dictionary<string, EssentialDetection>() : await _appCenter.DetectAsync(token);
            UpdateResults();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (AppCenterFailure(ex)) { AppCenterError = "RefreshFailed"; }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task InstallSelectedAppsAsync(CancellationToken token)
    {
        if (_appCenter is null || TryReservePackageChange is null || ConfirmInstallation is null || SelectedAppIds.Count == 0) return;
        AppCenterError = null;
        LastInstallReport = null;
        var selection = SelectedAppIds.ToArray();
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
            }, TryReservePackageChange, ((IProgress<AppInstallProgress>)progress).Report, token);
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
        catch (Exception ex) when (AppCenterFailure(ex)) { AppCenterError = "InstallationFailed"; }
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
