using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.Views;

namespace WinCoreManager.ViewModels;

public sealed record ThemeOption(AppTheme Theme, string Label)
{
    public override string ToString() => Localization.PresentationText.Translate(Label, Localization.LocalizationService.Current.Culture);
}
public sealed record LanguageOption(string Code, string Label)
{
    public override string ToString() => Label;
}

public partial class SettingsViewModel : ViewModelBase
{
    public bool IsAdministrator => WindowsSessionCapabilities.IsAdministrator;
    public bool CanRestartAsAdministrator => !IsAdministrator;
    internal Func<Task>? RequestAdministratorRestart { get; set; }
    [RelayCommand]
    private Task RestartAsAdministratorAsync() => IsAdministrator
        ? Task.CompletedTask : RequestAdministratorRestart?.Invoke() ?? Task.CompletedTask;

    [RelayCommand]
    private Task RestartAsAdministratorFromDashboardAsync() => RestartAsAdministratorAsync();

    private readonly ISettingsService _settings;
    private readonly string? _administratorStartupAccount = AdministratorStartupPreference.CurrentAccountKey();
    private readonly IHistoryService _history;
    private readonly IWinGetService _winGet;
    private readonly IThemeService? _theme;
    private readonly IWindowsStartupRegistration _windowsStartup;
    private readonly IWindowsTools? _windowsTools;
    private WindowsStartupStatus _windowsStartupStatus;
    private string _windowsStartupTransientNote = string.Empty;

    private bool _suppressSave;

    public SelfUpdateViewModel SelfUpdate { get; }

    internal string? UpdatedFromVersion => _settings.Settings.UpdatedFromVersion;

    internal bool SidebarCollapsed => _settings.Settings.SidebarCollapsed;

    /// <summary>Grava a preferência do menu lateral sem nota na tela: uma falha de disco não pode desfazer o gesto do usuário.</summary>
    internal void SaveSidebarCollapsed(bool value)
    {
        if (_settings.Settings.SidebarCollapsed == value) return;
        _settings.Settings.SidebarCollapsed = value;
        try { _settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("sidebar.save", ex, "sidebar preference was not saved");
        }
    }

    private readonly bool _administratorProtection = AdministratorProtection.IsEnabled();

    /// <summary>Administrator Protection elevates into another account: the option can still be turned off, never on.</summary>
    public bool CanSetAlwaysRunAsAdministrator => _administratorStartupAccount is not null &&
        (!_administratorProtection || AlwaysRunAsAdministrator);

    public bool IsAdministratorProtectionActive => _administratorProtection;

    public bool AlwaysRunAsAdministrator
    {
        get => AdministratorStartupPreference.IsEnabled(_settings.Settings, _administratorStartupAccount);
        set => TrySetAlwaysRunAsAdministrator(value);
    }

    internal bool TrySetAlwaysRunAsAdministrator(bool value)
    {
        if (_administratorStartupAccount is not { } account) return false;
        if (value == AlwaysRunAsAdministrator) return true;
        if (value && _administratorProtection) return false;

        var accounts = _settings.Settings.AdministratorStartupAccounts;
        if (value) accounts.Add(account);
        else accounts.Remove(account);
        var saved = SaveWithNote(string.Empty);
        if (!saved)
        {
            if (value) accounts.Remove(account);
            else accounts.Add(account);
        }
        OnPropertyChanged(nameof(AlwaysRunAsAdministrator));
        OnPropertyChanged(nameof(CanSetAlwaysRunAsAdministrator));
        return saved;
    }

    public bool AskBeforeClosing
    {
        get => _settings.Settings.AskBeforeClosing;
        set
        {
            var previous = AskBeforeClosing;
            if (value == previous) return;
            _settings.Settings.AskBeforeClosing = value;
            if (!SaveWithNote(string.Empty)) _settings.Settings.AskBeforeClosing = previous;
            OnPropertyChanged();
        }
    }

    public bool StartupSound
    {
        get => _settings.Settings.StartupSoundEnabled;
        set
        {
            var previous = StartupSound;
            if (value == previous) return;
            _settings.Settings.StartupSoundEnabled = value;
            if (!SaveWithNote(string.Empty)) _settings.Settings.StartupSoundEnabled = previous;
            OnPropertyChanged();
        }
    }

    public bool TaskCompletionSound
    {
        get => _settings.Settings.TaskCompletionSoundEnabled;
        set
        {
            var previous = TaskCompletionSound;
            if (value == previous) return;
            _settings.Settings.TaskCompletionSoundEnabled = value;
            if (!SaveWithNote(string.Empty)) _settings.Settings.TaskCompletionSoundEnabled = previous;
            OnPropertyChanged();
        }
    }

    public bool WindowsNotifications
    {
        get => _settings.Settings.WindowsNotificationsEnabled;
        set
        {
            var previous = WindowsNotifications;
            if (value == previous) return;
            _settings.Settings.WindowsNotificationsEnabled = value;
            if (!SaveWithNote(string.Empty)) _settings.Settings.WindowsNotificationsEnabled = previous;
            OnPropertyChanged();
        }
    }

    public bool ShowUpdateFailureReview
    {
        get => _settings.Settings.ShowUpdateFailureReview;
        set
        {
            var previous = ShowUpdateFailureReview;
            if (value == previous) return;
            _settings.Settings.ShowUpdateFailureReview = value;
            if (!SaveWithNote(string.Empty)) _settings.Settings.ShowUpdateFailureReview = previous;
            OnPropertyChanged();
        }
    }

    public bool CanOpenWindowsNotificationSettings => _windowsTools?.IsAvailable(WindowsTool.Notifications) == true;

    [RelayCommand(CanExecute = nameof(CanOpenWindowsNotificationSettings))]
    private void OpenWindowsNotificationSettings()
    {
        if (_windowsTools is null) return;
        var result = _windowsTools.Open(WindowsTool.Notifications);
        if (!result.Success) StatusNote = result.Message;
    }

    public bool StartWithWindows
    {
        get => _windowsStartupStatus.State == WindowsStartupState.Enabled;
        set
        {
            if (value == StartWithWindows) return;
            _windowsStartupTransientNote = string.Empty;
            var result = _windowsStartup.SetEnabled(value);
            _windowsStartupStatus = result.Status;
            if (!result.Success)
            {
                var message = FormatStartupMessage(result.MessageKey, result.MessageArgument);
                _windowsStartupTransientNote = message;
                StatusNote = message;
                NotifyWindowsStartupChanged();
                return;
            }

            var previousSetting = _settings.Settings.StartWithWindows;
            _settings.Settings.StartWithWindows = value;
            if (!SaveWithNote(FormatStartupMessage(result.MessageKey, result.MessageArgument)))
            {
                _ = _windowsStartup.SetEnabled(!value);
                _windowsStartupStatus = _windowsStartup.Inspect();
                _settings.Settings.StartWithWindows = previousSetting;
                _windowsStartupTransientNote = StatusNote;
                NotifyWindowsStartupChanged();
                return;
            }

            NotifyWindowsStartupChanged();
        }
    }

    public bool CanToggleStartWithWindows => _windowsStartupStatus.State is not (
        WindowsStartupState.AnotherCopyRegistered or
        WindowsStartupState.InvalidOrOtherEntry or
        WindowsStartupState.DifferentDesktopUser);

    public bool CanRemoveStaleWindowsStartup =>
        _windowsStartupStatus.State == WindowsStartupState.StaleMissingExecutable;

    public string WindowsStartupNote => _windowsStartupStatus.State switch
    {
        WindowsStartupState.DisabledByWindows => LocalizationService.Source("Settings.StartWithWindows.DisabledByWindows"),
        WindowsStartupState.StaleMissingExecutable => LocalizationService.Source(
            "Settings.StartWithWindows.StaleEntry", _windowsStartupStatus.RegisteredExecutablePath ?? string.Empty),
        WindowsStartupState.AnotherCopyRegistered => LocalizationService.Source(
            "Settings.StartWithWindows.AnotherCopy", _windowsStartupStatus.RegisteredExecutablePath ?? string.Empty),
        WindowsStartupState.InvalidOrOtherEntry => LocalizationService.Source("Settings.StartWithWindows.InvalidEntry"),
        WindowsStartupState.DifferentDesktopUser => LocalizationService.Source("Settings.StartWithWindows.DifferentDesktopUser"),
        WindowsStartupState.AccessDenied when string.IsNullOrEmpty(_windowsStartupTransientNote)
            => LocalizationService.Source("Settings.StartWithWindows.AccessDenied"),
        WindowsStartupState.Unknown when string.IsNullOrEmpty(_windowsStartupTransientNote)
            => LocalizationService.Source("Settings.StartWithWindows.Unknown"),
        WindowsStartupState.Disabled when string.IsNullOrEmpty(_windowsStartupTransientNote) && _settings.Settings.StartWithWindows
            => LocalizationService.Source("Settings.StartWithWindows.RemovedExternally"),
        _ => _windowsStartupTransientNote,
    };

    public bool HasWindowsStartupNote => !string.IsNullOrEmpty(WindowsStartupNote);

    public AdvancedSensorsViewModel? Advanced { get; }

    public SettingsViewModel(ISettingsService settings, IHistoryService history, IWinGetService winGet, IThemeService? theme = null,
        AdvancedSensorsViewModel? advanced = null)
        : this(settings, history, winGet, theme, advanced, new SelfUpdateViewModel(settings), null)
    {
    }

    internal SettingsViewModel(ISettingsService settings, IHistoryService history, IWinGetService winGet,
        IThemeService? theme, AdvancedSensorsViewModel? advanced, SelfUpdateViewModel selfUpdate,
        IWindowsStartupRegistration? windowsStartup = null, IWindowsTools? windowsTools = null)
    {
        Title = LocalizationService.Source("Message.Settings");
        _settings = settings;
        _history = history;
        _winGet = winGet;
        _theme = theme;
        _windowsStartup = windowsStartup ?? new UnconfiguredWindowsStartupRegistration();
        _windowsTools = windowsTools;
        _windowsStartupStatus = _windowsStartup.Inspect();
        Advanced = advanced;
        SelfUpdate = selfUpdate;

        _suppressSave = true;
        _selectedThemeOption = ThemeOptions.First(o => o.Theme == (theme?.Current ?? AppTheme.Light));
        _selectedLanguageOption = Languages.First(o => o.Code == LocalizationService.Current.CultureName);
        _portableMode = settings.Settings.PortableMode;
        _retentionDaysText = settings.Settings.HistoryRetentionDays.ToString();
        _suppressSave = false;

        AppVersionText = SelfUpdate.InstalledVersion;
        DataDirectoryText = settings.DataDirectory;
        HistoryDatabaseText = settings.HistoryDatabasePath;

        if (theme is not null)
        {
            theme.ThemeChanged += OnThemeChanged;
        }

        _ = DetectWingetAsync();
    }

    private void OnThemeChanged(AppTheme applied)
    {
        _suppressSave = true;
        SelectedThemeOption = ThemeOptions.First(o => o.Theme == applied);
        _suppressSave = false;
    }

    public IReadOnlyList<ThemeOption> ThemeOptions { get; } =
    [
        new(AppTheme.Dark, LocalizationService.Source("Message.Dark")),
        new(AppTheme.Light, LocalizationService.Source("Message.Light")),
        new(AppTheme.FullBlack, LocalizationService.Source("Message.FullBlack")),
        new(AppTheme.FullWhite, LocalizationService.Source("Message.FullWhite")),
    ];

    public IReadOnlyList<LanguageOption> Languages { get; } =
    [
        new(LocalizationService.Portuguese, "Português (Brasil)"),
        new(LocalizationService.English, "English (United States)"),
        new(LocalizationService.Spanish, "Español (internacional)"),
    ];

    [ObservableProperty]
    private LanguageOption _selectedLanguageOption;

    partial void OnSelectedLanguageOptionChanged(LanguageOption value)
    {
        if (_suppressSave || value is null)
        {
            return;
        }

        var saved = LocalizationService.Current.Select(_settings, value.Code);
        StatusNote = saved
            ? LocalizationService.Source("Message.LanguageApplied")
            : LocalizationService.Source("Message.LanguageSaveFailed");
    }

    [ObservableProperty]
    private ThemeOption _selectedThemeOption;

    [ObservableProperty]
    private bool _portableMode;

    [ObservableProperty]
    private string _retentionDaysText = "365";

    [ObservableProperty]
    private string _statusNote = string.Empty;

    [ObservableProperty]
    private string _wingetVersionText = LocalizationService.Source("Message.Checking");

    [ObservableProperty]
    private string _wingetPathText = "—";

    public string AppVersionText { get; }

    public string DataDirectoryText { get; }

    public string HistoryDatabaseText { get; }

    partial void OnSelectedThemeOptionChanged(ThemeOption value)
    {
        if (_suppressSave || _theme is null || value is null)
        {
            return;
        }

        StatusNote = _theme.Select(value.Theme)
            ? LocalizationService.Source("Message.ThemeChangedTo0", value.Label)
            : LocalizationService.Source("Message.TheThemeWasAppliedButThePreferenceCould");
    }

    public bool CanChangeStorageMode => _settings is not SettingsService { IsInstalled: true };

    partial void OnPortableModeChanged(bool value)
    {
        if (_suppressSave)
        {
            return;
        }

        if (!CanChangeStorageMode)
        {
            if (value) PortableMode = false;
            return;
        }

        _settings.Settings.PortableMode = value;
        if (!SaveWithNote(LocalizationService.Source("Message.StorageModeChangedItTakesEffectTheNext")))
        {
            _settings.Settings.PortableMode = !value;
            _suppressSave = true;
            PortableMode = !value;
            _suppressSave = false;
        }
    }

    partial void OnRetentionDaysTextChanged(string value)
    {
        if (_suppressSave)
        {
            return;
        }

        if (!int.TryParse(value?.Trim(), out var days))
        {
            StatusNote = LocalizationService.Source("Message.EnterANumberOfDays0TurnsOff");
            return;
        }

        var clamped = Math.Clamp(days, 0, 3650);
        var previous = _settings.Settings.HistoryRetentionDays;
        _settings.Settings.HistoryRetentionDays = clamped;
        if (!SaveWithNote(clamped == 0
            ? LocalizationService.Source("Message.AutomaticRemovalOfOldRecordsIsOff")
            : LocalizationService.Source("Message.OnStartupTheAppWillRemoveRecordsOlder", clamped)))
        {
            _settings.Settings.HistoryRetentionDays = previous;
        }
    }

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        if (!LocalizedDialog.Confirm(Application.Current?.MainWindow,
            LocalizationService.Source("Message.ClearHistory"),
            LocalizationService.Source("Message.PermanentlyRemoveAllHistoryRecords"), symbol: "history+remove"))
        {
            return;
        }

        try
        {
            var removed = await _history.ClearAsync().ConfigureAwait(true);
            StatusNote = LocalizationService.Source("Message.HistoryClearedRecordsRemoved0", removed);
        }
        catch (Exception ex)
        {
            StatusNote = LocalizationService.Source("Message.CouldNotClearHistory0", ex.Message);
        }
    }

    [RelayCommand]
    private async Task DetectWingetAsync()
    {
        try
        {
            var detection = await _winGet.DetectAsync().ConfigureAwait(true);
            WingetVersionText = detection.IsInstalled ? detection.Version ?? "—" : LocalizationService.Source("Message.NotDetected");
            WingetPathText = detection.ExecutablePath ?? "—";

            if (!detection.IsInstalled && detection.Error is not null)
            {
                StatusNote = detection.Error;
            }
        }
        catch
        {
            WingetVersionText = LocalizationService.Source("Message.CouldNotCheck");
        }
    }

    [RelayCommand]
    private void RemoveStaleWindowsStartup()
    {
        _windowsStartupTransientNote = string.Empty;
        var result = _windowsStartup.RemoveStaleEntry();
        _windowsStartupStatus = result.Status;
        if (!result.Success)
        {
            var message = FormatStartupMessage(result.MessageKey, result.MessageArgument);
            _windowsStartupTransientNote = message;
            StatusNote = message;
            NotifyWindowsStartupChanged();
            return;
        }

        if (_settings.Settings.StartWithWindows)
        {
            _settings.Settings.StartWithWindows = false;
            _ = SaveWithNote(FormatStartupMessage(result.MessageKey, result.MessageArgument));
        }
        else
        {
            StatusNote = FormatStartupMessage(result.MessageKey, result.MessageArgument);
        }
        NotifyWindowsStartupChanged();
    }

    internal void RefreshWindowsStartup()
    {
        var updated = _windowsStartup.Inspect();
        if (Equals(_windowsStartupStatus, updated)) return;
        _windowsStartupStatus = updated;
        _windowsStartupTransientNote = string.Empty;
        NotifyWindowsStartupChanged();
    }

    private void NotifyWindowsStartupChanged()
    {
        OnPropertyChanged(nameof(StartWithWindows));
        OnPropertyChanged(nameof(CanToggleStartWithWindows));
        OnPropertyChanged(nameof(CanRemoveStaleWindowsStartup));
        OnPropertyChanged(nameof(WindowsStartupNote));
        OnPropertyChanged(nameof(HasWindowsStartupNote));
    }

    private static string FormatStartupMessage(string? key, string? argument) => key is null
        ? string.Empty
        : argument is null
            ? LocalizationService.Source(key)
            : LocalizationService.Source(key, argument);

    private bool SaveWithNote(string note)
    {
        try
        {
            _settings.Save();
            StatusNote = note;
            return true;
        }
        catch (Exception ex)
        {
            StatusNote = LocalizationService.Source("Message.CouldNotSaveSettings0", ex.Message);
            return false;
        }
    }

    private sealed class UnconfiguredWindowsStartupRegistration : IWindowsStartupRegistration
    {
        public WindowsStartupStatus Inspect() => new(WindowsStartupState.Disabled);
        public WindowsStartupChangeResult SetEnabled(bool enabled) =>
            new(false, new(WindowsStartupState.Unknown), "Settings.StartWithWindows.Unknown");
        public WindowsStartupChangeResult RemoveStaleEntry() =>
            new(false, new(WindowsStartupState.Disabled), "Settings.StartWithWindows.Disabled");
    }
}
