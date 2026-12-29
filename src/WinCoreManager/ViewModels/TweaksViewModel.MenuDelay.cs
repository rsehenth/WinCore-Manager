using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.ViewModels;

/// <summary>
/// Direct, reversible user-scope tweak. It stays out of the advanced native-settings list because WinCore
/// owns both the change and the exact restoration, like the power and folder cards.
/// </summary>
public sealed class MenuDelayCard
{
    internal MenuDelayCard(MenuDelayStatus status) => Status = status;

    internal MenuDelayStatus Status { get; }
    public string StateText => LocalizationService.Source(Status.Observation.State switch
    {
        MenuDelayState.Conventional => "MenuDelay.State.Conventional",
        MenuDelayState.Optimized => "MenuDelay.State.Optimized",
        MenuDelayState.Custom => "MenuDelay.State.Custom",
        MenuDelayState.Missing => "MenuDelay.State.Missing",
        MenuDelayState.Invalid => "MenuDelay.State.Invalid",
        _ => "MenuDelay.State.Unavailable",
    });
    public string ValueText => Status.Observation.State switch
    {
        MenuDelayState.Missing => LocalizationService.Source("MenuDelay.ValueMissing"),
        MenuDelayState.Invalid => LocalizationService.Source("MenuDelay.ValueInvalid"),
        MenuDelayState.Unavailable => LocalizationService.Source("Message.Unavailable"),
        _ when Status.Observation.EffectiveMilliseconds is int milliseconds =>
            LocalizationService.Source("MenuDelay.ValueMilliseconds", milliseconds),
        _ => LocalizationService.Source("Message.Unavailable"),
    };
    public string RegistryText => Status.Observation.State == MenuDelayState.Missing
        ? LocalizationService.Source("MenuDelay.RegistryMissing")
        : Status.Observation.RawValue is { } raw ? LocalizationService.Source("MenuDelay.RegistryValue", raw) : "";
    public string BackupText => Status.BackupProblemKey.Length > 0
        ? LocalizationService.Source(Status.BackupProblemKey)
        : Status.Backup is { } backup
            ? LocalizationService.Source("MenuDelay.BackupOriginal", Describe(backup))
            : LocalizationService.Source("MenuDelay.NoBackupStored");
    public string RestrictionText => Status.Observation.Restriction ?? "";
    public bool CanApply => Status.Observation.Restriction is null
        && Status.Observation.State != MenuDelayState.Optimized
        && !(Status.Observation.Exists && Status.Observation.Kind == MenuDelayRegistryKind.Other);
    public bool CanRevert => Status.CanRevert;

    private static string Describe(MenuDelayBackup backup) => backup.OriginalExists
        ? $"{backup.OriginalContent} ({backup.OriginalKind switch
        {
            MenuDelayRegistryKind.String => "REG_SZ",
            MenuDelayRegistryKind.DWord => "REG_DWORD",
            _ => LocalizationService.Source("MenuDelay.OtherType"),
        }})"
        : LocalizationService.Source("MenuDelay.RegistryMissing");
}

public partial class TweaksViewModel
{
    private MenuShowDelayService? _menuDelayService;
    private Task? _menuDelayRead;

    [ObservableProperty] private MenuDelayCard? _menuDelay;
    [ObservableProperty] private string _menuDelayStatus = "";
    [ObservableProperty] private string _menuDelayResult = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApplyMenuDelay))]
    [NotifyPropertyChangedFor(nameof(CanRevertMenuDelay))]
    [NotifyCanExecuteChangedFor(nameof(ApplyMenuDelayCommand))]
    [NotifyCanExecuteChangedFor(nameof(RevertMenuDelayCommand))]
    private bool _isMenuDelayLoading;

    public bool HasMenuDelay => _menuDelayService is not null;
    public bool CanApplyMenuDelay => _active && !_stopped && !IsChanging && !IsMenuDelayLoading
        && MenuDelay is { CanApply: true };
    public bool CanRevertMenuDelay => _active && !_stopped && !IsChanging && !IsMenuDelayLoading
        && MenuDelay is { CanRevert: true };

    internal void AttachMenuShowDelay(MenuShowDelayService service)
    {
        _menuDelayService = service;
        OnPropertyChanged(nameof(HasMenuDelay));
    }

    private Task LoadMenuDelayAsync() => _menuDelayService is not { } service
        ? Task.CompletedTask
        : LoadAsync(service.ReadAsync, PublishMenuDelay, () =>
        {
            MenuDelay = null;
            MenuDelayStatus = LocalizationService.Source("Tweaks.CategoryReadFailed");
            NotifyMenuDelayActions();
        }, loading => IsMenuDelayLoading = loading);

    private void PublishMenuDelay(MenuDelayStatus status)
    {
        MenuDelayStatus = status.BackupProblemKey.Length > 0 && status.Backup is null
            ? LocalizationService.Source(status.BackupProblemKey) : "";
        MenuDelay = new MenuDelayCard(status);
        NotifyMenuDelayActions();
    }

    partial void OnMenuDelayChanged(MenuDelayCard? value) => NotifyMenuDelayActions();

    partial void OnIsMenuDelayLoadingChanged(bool value) => NotifyMenuDelayActions();

    private void NotifyMenuDelayActions()
    {
        OnPropertyChanged(nameof(CanApplyMenuDelay));
        OnPropertyChanged(nameof(CanRevertMenuDelay));
        ApplyMenuDelayCommand.NotifyCanExecuteChanged();
        RevertMenuDelayCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanApplyMenuDelay))]
    private Task ApplyMenuDelayAsync()
    {
        var shown = MenuDelay?.Status.Observation;
        return ChangeMenuDelayAsync(
            LocalizationService.Source("MenuDelay.ApplyConfirm", MenuDelay?.ValueText ?? "", MenuShowDelayService.Optimized),
            service => service.ApplyAsync(confirmed: true, shown));
    }

    [RelayCommand(CanExecute = nameof(CanRevertMenuDelay))]
    private Task RevertMenuDelayAsync()
    {
        var shown = MenuDelay?.Status.Observation;
        return ChangeMenuDelayAsync(
            LocalizationService.Source("MenuDelay.RevertConfirm", MenuDelay?.BackupText ?? ""),
            service => service.RevertAsync(confirmed: true, shown));
    }

    private async Task ChangeMenuDelayAsync(string prompt, Func<MenuShowDelayService, Task<WindowsActionResult>> change)
    {
        if (_menuDelayService is not { } service || !_active || _stopped) return;
        IsChanging = true;
        try
        {
            if (!_confirmation.Confirm(LocalizationService.Source("MenuDelay.Title"), prompt) || _stopped || !_active)
                return;
            var result = await change(service);
            await (_menuDelayRead = ReloadPhaseAsync("SettingsPage.Phase.MenuDelay", LoadMenuDelayAsync,
                () => MenuDelay is { RestrictionText.Length: 0 }));
            MenuDelayResult = result.Message;
            if (result.Success) _sounds?.NotifyTaskCompleted();
        }
        finally { IsChanging = false; }
    }

    internal void ResetMenuDelay()
    {
        MenuDelay = null;
        MenuDelayStatus = "";
        MenuDelayResult = "";
    }
}
