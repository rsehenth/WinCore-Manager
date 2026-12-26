using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.Views;

namespace WinCoreManager.ViewModels;

internal enum StartupUpdatePhase
{
    Checking, Current, CheckFailed, Available, Preparing, Downloading, Verifying, Handoff
}

internal readonly record struct StartupUpdateStatus(StartupUpdatePhase Phase, string? Version = null,
    UpdateTransfer? Transfer = null, bool CanCancel = false);

public sealed partial class SelfUpdateViewModel : ObservableObject
{
    private static readonly Lazy<GitHubReleases> DefaultClient = new(GitHubReleases.Create);
    private readonly GitHubReleases _releases;
    private readonly ISettingsService _settings;
    private readonly UpdateVersion _installed;
    private readonly string _appDirectory;
    private readonly string? _publisherPublicKey;
    private readonly Func<string, bool> _isLegacySetup;
    private readonly PortableUpdateSession _session;
    private readonly DistributionKind _distribution;
    private UpdateState? _sessionBlock;
    private UpdateOffer? _offer;
    private UpdateRelease? _release;
    private Uri? _releasePage;
    private DateTimeOffset _lastCheck;
    private UpdateChannel _channel;
    private bool _checkOnStartup;
    private bool _startupAttempted;
    private Task<UpdateCheck>? _startupCheck;
    private bool _bannerDismissed;
    private bool _hasStartupNotice;
    private string? _updatedFrom;

    internal SelfUpdateViewModel(ISettingsService settings) : this(settings, DefaultClient.Value,
        GitHubReleases.InstalledVersion, AppContext.BaseDirectory, ReleaseTrust.PublisherPublicKey, SetupInstallation.IsRegistered) { }

    internal SelfUpdateViewModel(ISettingsService settings, GitHubReleases releases, UpdateVersion installed, string appDirectory,
        string? publisherPublicKey = null, Func<string, bool>? isLegacySetup = null, PortableUpdateSession? session = null)
    {
        (_settings, _releases, _installed, _appDirectory) = (settings, releases, installed, appDirectory);
        _publisherPublicKey = publisherPublicKey;
        _isLegacySetup = isLegacySetup ?? SetupInstallation.IsRegistered;
        _session = session ?? new();
        _distribution = SetupInstallation.IsInstalled(appDirectory) ? DistributionKind.Installed : DistributionKind.Portable;
        _channel = settings.Settings.UpdateChannel switch
        {
            nameof(UpdateChannel.Stable) => UpdateChannel.Stable,
            nameof(UpdateChannel.Prerelease) => UpdateChannel.Prerelease,
            _ => GitHubReleases.DefaultChannel(installed)
        };
        _checkOnStartup = settings.Settings.CheckUpdatesOnStartup;
        _state = releases.IsConfigured ? UpdateState.Idle : UpdateState.NotConfigured;
    }

    internal Func<bool>? CanCloseApp { get; init; }
    internal Func<UpdateOffer, bool>? ConfirmUpdate { get; init; }
    internal Action<string, UpdateVersion>? LaunchHelper { get; init; }
    internal Func<Task>? CloseForUpdate { get; init; }
    internal Func<string, string?>? PickSavePath { get; init; }
    public bool CheckOnStartup
    {
        get => _checkOnStartup;
        set
        {
            if (value == _checkOnStartup || IsBusy) return;
            var previous = _settings.Settings.CheckUpdatesOnStartup;
            try
            {
                _settings.Settings.CheckUpdatesOnStartup = value;
                _settings.Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                _settings.Settings.CheckUpdatesOnStartup = previous;
                OnPropertyChanged();
                State = UpdateState.PreferenceSaveFailed;
                return;
            }
            _checkOnStartup = value;
            OnPropertyChanged();
        }
    }

    public int ChannelIndex
    {
        get => (int)_channel;
        set
        {
            if (value is not (0 or 1) || value == (int)_channel || IsBusy) return;
            var previous = _settings.Settings.UpdateChannel;
            try
            {
                _settings.Settings.UpdateChannel = ((UpdateChannel)value).ToString();
                _settings.Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                _settings.Settings.UpdateChannel = previous;
                OnPropertyChanged();
                State = UpdateState.PreferenceSaveFailed;
                return;
            }
            _channel = (UpdateChannel)value;
            OnPropertyChanged();
            _lastCheck = default;
            CheckIfStale();
        }
    }

    public bool IsApplying => IsBusy && State != UpdateState.Checking;
    public bool IsIdle => !IsBusy;

    internal WinGetInterruptionStore? PackageChangeStore { get; init; }

    /// <summary>Asks GitHub early, while the window is still being built. It only reads; <see cref="UpdateOnStartupAsync"/> uses the answer.</summary>
    internal void BeginStartupCheck()
    {
        var channel = _channel;
        if (CheckOnStartup) _startupCheck ??= Task.Run(() => _releases.CheckAsync(_installed, channel, CancellationToken.None, _distribution));
    }

    /// <summary>False when the answer is late: the window opens and the offer appears inside it.</summary>
    internal async Task<bool> WaitForStartupCheckAsync(Action<StartupUpdateStatus> report, TimeSpan limit, CancellationToken token)
    {
        BeginStartupCheck();
        if (_startupCheck is not { IsCompleted: false } check) return true;
        report(new(StartupUpdatePhase.Checking));
        await Task.WhenAny(check, Task.Delay(limit, token));
        return check.IsCompleted || token.IsCancellationRequested;
    }

    /// <param name="offerOnly">The window is already in use: shows what was found and leaves the installation to the person.</param>
    internal async Task UpdateOnStartupAsync(Action<StartupUpdateStatus> report, CancellationToken token,
        Func<string, CancellationToken, Task<bool>>? confirmInstalled = null, bool offerOnly = false)
    {
        if (_startupAttempted || !CheckOnStartup || HasStartupNotice || !CanCheck() || token.IsCancellationRequested) return;
        _startupAttempted = true;
        report(new(StartupUpdatePhase.Checking));
        var result = await CheckCoreAsync(token, startup: true);
        if (token.IsCancellationRequested) return;
        switch (State)
        {
            case UpdateState.Current or UpdateState.LocalBuild:
            case UpdateState.ReleaseUnavailable when result?.NoEligibleRelease == true:
                report(new(StartupUpdatePhase.Current));
                break;
            case UpdateState.RepositoryUnavailable or UpdateState.ReleaseUnavailable or UpdateState.InvalidResponse or UpdateState.NotConfigured
                or UpdateState.Network or UpdateState.Timeout or UpdateState.GitHubUnavailable or UpdateState.RateLimited:
                report(new(StartupUpdatePhase.CheckFailed));
                ShowStartupNotice();
                break;
            default:
                if (HasNewerRelease)
                    report(new(StartupUpdatePhase.Available, AvailableVersion));
                if (State == UpdateState.Available && !offerOnly &&
                    (_distribution == DistributionKind.Portable || confirmInstalled is not null))
                    await ApplyCoreAsync(token, report, confirmInstalled);
                if (State != UpdateState.Ready && !token.IsCancellationRequested) ShowStartupNotice();
                break;
        }
    }

    public void CheckIfStale()
    {
        if (DateTimeOffset.UtcNow - _lastCheck >= TimeSpan.FromMinutes(10) && CheckCommand.CanExecute(null))
            CheckCommand.Execute(null);
    }

    internal void NotifyUpdatedFrom(UpdateVersion previous)
    {
        _updatedFrom = previous.ToString();
        State = UpdateState.Updated;
        OnPropertyChanged(nameof(StatusText));
        ShowStartupNotice();
    }

    private void ShowStartupNotice()
    {
        _bannerDismissed = false;
        _hasStartupNotice = true;
        OnPropertyChanged(nameof(HasStartupNotice));
        OnPropertyChanged(nameof(ShowBanner));
        OnPropertyChanged(nameof(BannerTitleText));
    }

    public string InstalledVersion => _installed.ToString();
    public string AvailableVersion => _release?.Version.ToString() ?? "";
    public string ReleaseNotes => _release?.Notes ?? "";
    public decimal PackageMb => StorageSize.Megabytes(_offer?.Size ?? 0);
    public DateTime? ReleaseDate => _release?.PublishedAt.LocalDateTime;
    public bool HasRelease => _release is not null;
    public bool HasOffer => _offer is not null;
    public bool HasNewerRelease => _release?.Version.CompareTo(_installed) > 0;
    private bool HasManualAccess => HasNewerRelease && HasReleasePage && !SupportsAutomaticInstall && _sessionBlock is null;
    public bool ShowOfficialDownload => HasManualAccess && !_session.IsElevated;
    public bool HasReleaseNotes => !string.IsNullOrWhiteSpace(ReleaseNotes);
    public bool HasReleasePage => _releasePage is not null;
    public bool IsDownloading => State == UpdateState.Downloading;
    public bool HasStartupNotice => _hasStartupNotice;
    public bool ShowBanner => !_bannerDismissed && (HasOffer || HasStartupNotice);
    public string BannerTitleText => HasOffer
        ? LocalizationService.Source("Updater.BannerAvailable", AvailableVersion)
        : LocalizationService.Source("Updater.Title");
    public LocalizedMessages BannerDismissText => new(HasOffer ? "Updater.Later" : "UI.Close");

    public bool SupportsAutomaticInstall => _offer is { HasSignature: true } offer && offer.Version.CompareTo(_installed) > 0 &&
        RuntimeInformation.ProcessArchitecture == Architecture.X64 &&
        _sessionBlock is null && _publisherPublicKey is not null && offer.Distribution == _distribution &&
        (_distribution == DistributionKind.Installed ||
            (!_isLegacySetup(_appDirectory) && File.Exists(Path.Combine(_appDirectory, PortablePackage.ManifestSignature))));

    public bool HasManualOffer => _distribution == DistributionKind.Portable && HasOffer && HasManualAccess;

    private UpdateState _state;
    internal UpdateState State
    {
        get => _state;
        private set
        {
            if (SetProperty(ref _state, value))
            {
                OnPropertyChanged(nameof(AutomationState));
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(SimpleStatusText));
                OnPropertyChanged(nameof(BannerDismissText));
                OnPropertyChanged(nameof(IsDownloading));
                OnPropertyChanged(nameof(IsApplying));
            }
        }
    }

    public string AutomationState => State.ToString();

    public string StatusText => State == UpdateState.Updated && _updatedFrom is not null
        ? LocalizationService.Source("Message.Updater.UpdatedFrom", _updatedFrom, InstalledVersion)
        : LocalizationService.Source($"Message.Updater.{State}");

    public string SimpleStatusText => LocalizationService.Source(State switch
    {
        UpdateState.Idle => "Updater.Simple.Idle",
        UpdateState.Current or UpdateState.LocalBuild => "Updater.Simple.Current",
        UpdateState.Available => "Updater.Simple.Available",
        UpdateState.Checking => "Updater.Simple.Checking",
        UpdateState.Downloading => "Updater.Simple.Downloading",
        UpdateState.Verifying or UpdateState.Ready => "Updater.Simple.Preparing",
        UpdateState.Updated => "Updater.Simple.Updated",
        UpdateState.DifferentDesktopUser or UpdateState.DesktopSessionUnavailable or UpdateState.DesktopCannotWrite
            or UpdateState.HelperStartFailed or UpdateState.FilesInUse => $"Message.Updater.{State}",
        UpdateState.IncompatiblePackage when HasNewerRelease => "Updater.Simple.Incompatible",
        UpdateState.MissingProductionKey or UpdateState.UnsignedInstalledManifest or UpdateState.UnsignedReleasePackage
            or UpdateState.LegacySetupMigrationRequired => "Updater.Simple.Manual",
        UpdateState.Canceled => "Message.Canceled",
        UpdateState.OperationActive => "Message.WaitForTheOperationBeforeClosing",
        UpdateState.Downloaded => "Message.Updater.Downloaded",
        UpdateState.RepositoryUnavailable or UpdateState.ReleaseUnavailable => "Updater.Simple.NoRelease",
        UpdateState.InsufficientSpace or UpdateState.CannotWrite or UpdateState.VerificationFailed
            or UpdateState.PreviouslyRolledBack => $"Message.Updater.{State}",
        UpdateState.RateLimited or UpdateState.Network or UpdateState.Timeout or UpdateState.GitHubUnavailable
            when HasOffer => "Updater.Simple.DownloadFailed",
        UpdateState.InvalidResponse or UpdateState.NotConfigured or UpdateState.RateLimited or UpdateState.Network
            or UpdateState.Timeout or UpdateState.GitHubUnavailable => "Updater.Simple.CheckFailed",
        _ => "Updater.Simple.Failed",
    });

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsApplying))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyUpdateCommand))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private double _progress;

    private bool CanCheck() => !IsBusy;
    private bool CanApplyUpdate() => SupportsAutomaticInstall && !IsBusy;
    private bool CanDownload() => HasManualOffer && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanCheck), IncludeCancelCommand = true)]
    private Task CheckAsync(CancellationToken token) => CheckCoreAsync(token, startup: false);

    private async Task<UpdateCheck?> CheckCoreAsync(CancellationToken token, bool startup)
    {
        IsBusy = true;
        _hasStartupNotice = false;
        _updatedFrom = null;
        SetRelease(null, UpdateState.Checking);
        OnPropertyChanged(nameof(HasStartupNotice));
        try
        {
            var channel = _channel;
            if (startup) BeginStartupCheck();
            var result = startup ? await _startupCheck!.WaitAsync(token)
                : await _releases.CheckAsync(_installed, channel, token, _distribution);
            _lastCheck = DateTimeOffset.UtcNow;
            if (result.Offer is not null) _bannerDismissed = false;
            _sessionBlock = result.Release?.Version.CompareTo(_installed) > 0 ? _session.GetBlock() : null;
            var state = result.State == UpdateState.Available && result.Offer is { } offer
                ? _sessionBlock ?? EvaluateOfferState(offer) : result.State;
            SetRelease(result, state);
            return result;
        }
        catch (OperationCanceledException)
        {
            State = UpdateState.Canceled;
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private UpdateState EvaluateOfferState(UpdateOffer offer)
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return UpdateState.IncompatiblePackage;
        if (_distribution == DistributionKind.Portable && _isLegacySetup(_appDirectory))
            return UpdateState.LegacySetupMigrationRequired;
        if (_publisherPublicKey is null) return UpdateState.MissingProductionKey;
        if (_distribution == DistributionKind.Portable && !File.Exists(Path.Combine(_appDirectory, PortablePackage.ManifestSignature)))
            return UpdateState.UnsignedInstalledManifest;
        if (!offer.HasSignature) return UpdateState.UnsignedReleasePackage;
        return UpdateState.Available;
    }

    [RelayCommand(CanExecute = nameof(CanApplyUpdate), IncludeCancelCommand = true)]
    private Task ApplyUpdateAsync(CancellationToken token) => ApplyCoreAsync(token, null);

    private async Task ApplyCoreAsync(CancellationToken token, Action<StartupUpdateStatus>? startup,
        Func<string, CancellationToken, Task<bool>>? confirmInstalled = null)
    {
        if (!CanApplyUpdate() || _offer is not { } offer) return;
        if (!CanCloseForUpdateNow())
        {
            State = UpdateState.OperationActive;
            return;
        }
        var installedStartup = startup is not null && _distribution == DistributionKind.Installed;
        IsBusy = true;
        if (!installedStartup) State = UpdateState.Downloading;
        Progress = 0;
        string? runner = null;
        var launched = false;
        WinGetInterruptionStore.BatchLease? packageLease = null;
        var coordinator = new PortableUpdateCoordinator(_releases, _publisherPublicKey, _appDirectory, _isLegacySetup, _session);
        try
        {
            if (PackageChangeStore is { } store)
            {
                try
                {
                    packageLease = store.BeginBatch();
                    if (new WinGetComponentState(store.ComponentStatePath).PortableUpdaterMayBeActive())
                        throw new UpdateException(UpdateState.OperationActive);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                { throw new UpdateException(UpdateState.OperationActive, error); }
            }
            if (installedStartup)
            {
                // Require explicit consent before requesting any installer or proof bytes.
                token.ThrowIfCancellationRequested();
                if (confirmInstalled is null || !await confirmInstalled(AvailableVersion, token)) return;
                token.ThrowIfCancellationRequested();
                if (!CanCloseForUpdateNow())
                {
                    State = UpdateState.OperationActive;
                    return;
                }
                State = UpdateState.Downloading;
            }
            startup?.Invoke(new(StartupUpdatePhase.Preparing, AvailableVersion, CanCancel: installedStartup));
            var reportingTransfer = true;
            var progress = startup is null ? new Progress<double>(value => Progress = value) : null;
            var transfer = startup is null ? null : new Progress<UpdateTransfer>(sample =>
            {
                if (!reportingTransfer || State != UpdateState.Downloading) return;
                Progress = sample.Fraction;
                startup(new(StartupUpdatePhase.Downloading, AvailableVersion, sample, installedStartup));
            });
            var phase = new Progress<UpdateState>(state =>
            {
                if (!reportingTransfer || State != UpdateState.Downloading) return;
                State = state;
                startup?.Invoke(new(state == UpdateState.Downloading ? StartupUpdatePhase.Downloading
                    : StartupUpdatePhase.Verifying, AvailableVersion, CanCancel: installedStartup));
            });
            try
            {
                if (_distribution == DistributionKind.Installed)
                {
                    await ApplyInstalledAsync(offer, progress, phase, transfer, startup, token);
                    return;
                }
                runner = await Task.Run(() => coordinator.PrepareAsync(offer, progress, token, phase, transfer,
                    startup: startup is not null), token);
            }
            finally { reportingTransfer = false; }
            token.ThrowIfCancellationRequested();
            if (!CanCloseForUpdateNow())
            {
                State = UpdateState.OperationActive;
                return;
            }
            State = UpdateState.Ready;
            if (startup is null && !(ConfirmUpdate?.Invoke(offer) ?? ConfirmWithDialog(offer)))
            {
                State = UpdateState.Canceled;
                return;
            }
            token.ThrowIfCancellationRequested();
            if (!CanCloseForUpdateNow())
            {
                State = UpdateState.OperationActive;
                return;
            }

            startup?.Invoke(new(StartupUpdatePhase.Handoff, AvailableVersion));
            if (LaunchHelper is { } launch) launch(runner, offer.Version);
            else
            {
                using var handoff = await coordinator.LaunchAsync(runner, offer.Version, token);
                token.ThrowIfCancellationRequested();
                if (!CanCloseForUpdateNow())
                {
                    State = UpdateState.OperationActive;
                    return;
                }
                if (PackageChangeStore is { } packageStore)
                    new WinGetComponentState(packageStore.ComponentStatePath)
                        .MarkPortableUpdater(new(handoff.HelperPid, handoff.HelperCreated));
                handoff.Authorize();
            }
            launched = true;
            State = UpdateState.Ready;
            IsBusy = false;
            await (CloseForUpdate ?? CloseMainWindowAsync)();
        }
        catch (Exception ex) when (IsUpdateFailure(ex))
        {
            if (ex is not OperationCanceledException)
                DiagnosticTrace.Operation("self-update.prepare", ex, "update not applied");
            ReportFailure(FailureState(ex));
        }
        finally
        {
            packageLease?.Dispose();
            if (runner is not null && !launched)
            {
                try { coordinator.Discard(runner); }
                catch (Exception ex) when (IsUpdateFailure(ex)) { }
            }
            IsBusy = false;
        }
    }

    private async Task ApplyInstalledAsync(UpdateOffer offer, IProgress<double>? progress,
        IProgress<UpdateState> phase, IProgress<UpdateTransfer>? transfer, Action<StartupUpdateStatus>? startup,
        CancellationToken token)
    {
        using var prepared = await _session.RunAsync(() => InstalledUpdate.PrepareAsync(_releases, offer,
            Path.Combine(_settings.DataDirectory, "Updates"), _publisherPublicKey!, progress, phase, token, transfer));
        State = UpdateState.Ready;
        token.ThrowIfCancellationRequested();
        if (startup is null && !(ConfirmUpdate?.Invoke(offer) ?? ConfirmWithDialog(offer)))
        {
            State = UpdateState.Canceled;
            return;
        }
        token.ThrowIfCancellationRequested();
        if (!CanCloseForUpdateNow())
        {
            State = UpdateState.OperationActive;
            return;
        }

        startup?.Invoke(new(StartupUpdatePhase.Handoff, AvailableVersion));
        prepared.Launch();
        IsBusy = false;
        await (CloseForUpdate ?? CloseMainWindowAsync)();
    }

    [RelayCommand(CanExecute = nameof(CanDownload), IncludeCancelCommand = true)]
    private async Task DownloadAsync(CancellationToken token)
    {
        if (!CanDownload() || _offer is not { } offer) return;
        var suggested = Path.GetFileName(offer.Download.LocalPath);
        try
        {
            using var desktop = _session.Open();
            var destination = PortableUpdateSession.Run(desktop, () => (PickSavePath ?? ChooseSavePath)(suggested));
            if (string.IsNullOrWhiteSpace(destination)) return;
            IsBusy = true;
            State = UpdateState.Downloading;
            Progress = 0;
            var progress = new Progress<double>(value => Progress = value);
            var phase = new Progress<UpdateState>(state => { if (State == UpdateState.Downloading) State = state; });
            await PortableUpdateSession.Run(desktop, () => DownloadManualAsync(offer, destination, progress, phase, token));
            State = UpdateState.Downloaded;
        }
        catch (Exception ex) when (IsUpdateFailure(ex))
        {
            ReportFailure(ex is UnauthorizedAccessException && _session.IsElevated ? UpdateState.DesktopCannotWrite : FailureState(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanCloseForUpdateNow() => CanCloseApp?.Invoke() ??
        (Application.Current?.MainWindow is MainWindow window && window.CanCloseForUpdate);

    private bool ConfirmWithDialog(UpdateOffer offer)
    {
        if (Application.Current?.MainWindow is not MainWindow window) return false;
        var loc = LocalizationService.Current;
        var message = offer.Distribution == DistributionKind.Installed ? "Updater.Installed.Confirm" : "Updater.Simple.Confirm";
        return LocalizedDialog.Confirm(window, loc["Updater.Simple.Title"], loc.Format(message, offer.Version),
            "Updater.Simple.Install", "Updater.Later", symbol: "download");
    }

    private static Task CloseMainWindowAsync() => Application.Current?.MainWindow is MainWindow window
        ? window.CloseForUpdateAsync() : Task.CompletedTask;

    private static string? ChooseSavePath(string fileName)
    {
        var dialog = new SaveFileDialog
        {
            Title = LocalizationService.Current["Updater.Download"],
            FileName = fileName,
            AddExtension = true,
            DefaultExt = ".zip",
            Filter = "ZIP (*.zip)|*.zip",
            OverwritePrompt = false,
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private async Task DownloadManualAsync(UpdateOffer offer, string destination, IProgress<double> progress,
        IProgress<UpdateState> phase, CancellationToken token)
    {
        // Use a sibling scratch file. The selected destination appears only after digest and byte count match.
        var scratch = destination + "." + Guid.NewGuid().ToString("N") + ".part";
        if (File.Exists(destination)) throw new UpdateException(UpdateState.CannotWrite);
        var downloaded = false;
        try
        {
            await _releases.DownloadAsync(offer, scratch, progress, token, phase);
            downloaded = true;
            // Keep Windows' Internet-origin checks on NTFS destinations; FAT32/exFAT omit ADS without invalidating the verified ZIP.
            try
            {
                await File.WriteAllTextAsync(scratch + ":Zone.Identifier",
                    "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=" + offer.Download.AbsoluteUri + "\r\n", token);
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException) { }
            token.ThrowIfCancellationRequested();
            File.Move(scratch, destination, overwrite: false);
        }
        finally
        {
            if (downloaded)
            {
                try { File.Delete(scratch); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static bool IsUpdateFailure(Exception ex) => ex is OperationCanceledException or UpdateException or IOException or
        UnauthorizedAccessException or BadImageFormatException or InvalidDataException or Win32Exception or
        System.Security.SecurityException or NotSupportedException;

    private void ReportFailure(UpdateState state)
    {
        if (state is not (UpdateState.DifferentDesktopUser or UpdateState.DesktopSessionUnavailable))
        {
            State = state;
            return;
        }
        _sessionBlock = state;
        SetRelease(new UpdateCheck(state, _offer, _releasePage, _release), state);
    }

    private static UpdateState FailureState(Exception ex) => ex switch
    {
        OperationCanceledException => UpdateState.Canceled,
        UpdateException error => error.State,
        IOException io when (io.HResult & 0xffff) is 39 or 112 => UpdateState.InsufficientSpace,
        IOException io when (io.HResult & 0xffff) is 32 or 33 => UpdateState.FilesInUse,
        DirectoryNotFoundException or FileNotFoundException or BadImageFormatException or InvalidDataException => UpdateState.IncompatiblePackage,
        Win32Exception { NativeErrorCode: 1223 } => UpdateState.Canceled,
        Win32Exception => UpdateState.Failed,
        _ => UpdateState.CannotWrite
    };

    [RelayCommand]
    private void Cancel()
    {
        if (ApplyUpdateCommand.IsRunning) ApplyUpdateCancelCommand.Execute(null);
        else if (DownloadCommand.IsRunning) DownloadCancelCommand.Execute(null);
        else if (CheckCommand.IsRunning) CheckCancelCommand.Execute(null);
        else State = UpdateState.Canceled;
    }

    [RelayCommand]
    private void DismissBanner()
    {
        _bannerDismissed = true;
        _hasStartupNotice = false;
        OnPropertyChanged(nameof(HasStartupNotice));
        OnPropertyChanged(nameof(ShowBanner));
    }

    [RelayCommand]
    private void OpenRelease()
    {
        // Only links constructed by the client after the repository identity check reach this command.
        if (_releasePage is null || IsBusy || !ShowOfficialDownload) return;
        try { if (!WindowsExternalNavigation.Start(new ProcessStartInfo(_releasePage.AbsoluteUri) { UseShellExecute = true })) throw new Win32Exception(); }
        catch (Win32Exception) { State = UpdateState.Failed; }
    }

    private void SetRelease(UpdateCheck? result, UpdateState state)
    {
        _offer = result?.Offer;
        _release = result?.Release;
        _releasePage = result?.ReleasePage;
        // WPF reads the banner properties synchronously when notified.
        State = state;
        OnPropertyChanged(nameof(HasOffer));
        OnPropertyChanged(nameof(HasNewerRelease));
        OnPropertyChanged(nameof(ShowOfficialDownload));
        OnPropertyChanged(nameof(SimpleStatusText));
        OnPropertyChanged(nameof(HasRelease));
        OnPropertyChanged(nameof(SupportsAutomaticInstall));
        OnPropertyChanged(nameof(HasManualOffer));
        OnPropertyChanged(nameof(ShowBanner));
        OnPropertyChanged(nameof(BannerTitleText));
        OnPropertyChanged(nameof(BannerDismissText));
        OnPropertyChanged(nameof(ReleaseDate));
        OnPropertyChanged(nameof(HasReleaseNotes));
        OnPropertyChanged(nameof(HasReleasePage));
        OnPropertyChanged(nameof(AvailableVersion));
        OnPropertyChanged(nameof(ReleaseNotes));
        OnPropertyChanged(nameof(PackageMb));
        ApplyUpdateCommand.NotifyCanExecuteChanged();
        DownloadCommand.NotifyCanExecuteChanged();
    }
}
