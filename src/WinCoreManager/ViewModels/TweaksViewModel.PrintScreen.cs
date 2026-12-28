using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.ViewModels;

public sealed class PrintScreenCard
{
    internal PrintScreenCard(PrintScreenSnippingStatus status) => Status = status;

    internal PrintScreenSnippingStatus Status { get; }
    public bool? EffectiveEnabled => Status.Observation.EffectiveEnabled;
    public string StateText => LocalizationService.Source(Status.Observation.State switch
    {
        PrintScreenSnippingState.Enabled => "PrintScreen.State.Enabled",
        PrintScreenSnippingState.Disabled => "PrintScreen.State.Disabled",
        PrintScreenSnippingState.DefaultEnabled => "PrintScreen.State.DefaultEnabled",
        PrintScreenSnippingState.DefaultDisabled => "PrintScreen.State.DefaultDisabled",
        PrintScreenSnippingState.Invalid => "PrintScreen.State.Invalid",
        _ => "PrintScreen.State.Unavailable",
    });
    public string RegistryText => Status.Observation.State switch
    {
        PrintScreenSnippingState.DefaultEnabled or PrintScreenSnippingState.DefaultDisabled =>
            LocalizationService.Source("PrintScreen.RegistryDefault"),
        PrintScreenSnippingState.Enabled or PrintScreenSnippingState.Disabled when Status.Observation.RawValue is int raw =>
            LocalizationService.Source("PrintScreen.RegistryValue", raw),
        PrintScreenSnippingState.Invalid => LocalizationService.Source("PrintScreen.RegistryInvalid"),
        _ => "",
    };
    public string BackupText => Status.BackupProblemKey.Length > 0
        ? LocalizationService.Source(Status.BackupProblemKey)
        : Status.Backup is { } backup
            ? LocalizationService.Source("PrintScreen.BackupOriginal", Describe(backup))
            : LocalizationService.Source("PrintScreen.NoBackupStored");
    public string RestrictionText => Status.Observation.Restriction ?? "";
    public string ToggleActionLabel => LocalizationService.Source(EffectiveEnabled == true ? "PrintScreen.Disable" : "PrintScreen.Enable");
    public bool CanToggle => Status.Observation.Restriction is null
        && Status.Observation.EffectiveEnabled is not null
        && !(Status.Observation.Exists && Status.Observation.Kind == PrintScreenRegistryKind.Other);
    public bool CanRevert => Status.CanRevert;

    private static string Describe(PrintScreenSnippingBackup backup) => backup.OriginalExists
        ? LocalizationService.Source(backup.OriginalValue == 1 ? "PrintScreen.BackupValueEnabled" : "PrintScreen.BackupValueDisabled")
        : LocalizationService.Source("PrintScreen.BackupValueDefault");
}

public partial class TweaksViewModel
{
    private PrintScreenSnippingService? _printScreenService;
    private Task? _printScreenRead;

    [ObservableProperty] private PrintScreenCard? _printScreen;
    [ObservableProperty] private string _printScreenStatus = "";
    [ObservableProperty] private string _printScreenResult = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTogglePrintScreen))]
    [NotifyPropertyChangedFor(nameof(CanRevertPrintScreen))]
    [NotifyCanExecuteChangedFor(nameof(TogglePrintScreenCommand))]
    [NotifyCanExecuteChangedFor(nameof(RevertPrintScreenCommand))]
    private bool _isPrintScreenLoading;

    public bool HasPrintScreen => _printScreenService is not null;
    public bool CanTogglePrintScreen => _active && !_stopped && !IsChanging && !IsPrintScreenLoading
        && PrintScreen is { CanToggle: true };
    public bool CanRevertPrintScreen => _active && !_stopped && !IsChanging && !IsPrintScreenLoading
        && PrintScreen is { CanRevert: true };

    internal void AttachPrintScreen(PrintScreenSnippingService service)
    {
        _printScreenService = service;
        OnPropertyChanged(nameof(HasPrintScreen));
    }

    private Task LoadPrintScreenAsync() => _printScreenService is not { } service
        ? Task.CompletedTask
        : LoadAsync(service.ReadAsync, PublishPrintScreen, () =>
        {
            PrintScreen = null;
            PrintScreenStatus = LocalizationService.Source("Tweaks.CategoryReadFailed");
            NotifyPrintScreenActions();
        }, loading => IsPrintScreenLoading = loading);

    private void PublishPrintScreen(PrintScreenSnippingStatus status)
    {
        PrintScreenStatus = status.BackupProblemKey.Length > 0 && status.Backup is null
            ? LocalizationService.Source(status.BackupProblemKey) : "";
        PrintScreen = new PrintScreenCard(status);
        NotifyPrintScreenActions();
    }

    partial void OnPrintScreenChanged(PrintScreenCard? value) => NotifyPrintScreenActions();

    partial void OnIsPrintScreenLoadingChanged(bool value) => NotifyPrintScreenActions();

    private void NotifyPrintScreenActions()
    {
        OnPropertyChanged(nameof(CanTogglePrintScreen));
        OnPropertyChanged(nameof(CanRevertPrintScreen));
        TogglePrintScreenCommand.NotifyCanExecuteChanged();
        RevertPrintScreenCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanTogglePrintScreen))]
    private Task TogglePrintScreenAsync()
    {
        var enable = PrintScreen?.EffectiveEnabled != true;
        var shown = PrintScreen?.Status.Observation;
        var prompt = LocalizationService.Source(enable ? "PrintScreen.EnableConfirm" : "PrintScreen.DisableConfirm");
        return ChangePrintScreenAsync(prompt, service => service.SetEnabledAsync(enable, confirmed: true, shown));
    }

    [RelayCommand(CanExecute = nameof(CanRevertPrintScreen))]
    private Task RevertPrintScreenAsync()
    {
        var shown = PrintScreen?.Status.Observation;
        return ChangePrintScreenAsync(
            LocalizationService.Source("PrintScreen.RevertConfirm", PrintScreen?.BackupText ?? ""),
            service => service.RevertAsync(confirmed: true, shown));
    }

    private async Task ChangePrintScreenAsync(string prompt, Func<PrintScreenSnippingService, Task<WindowsActionResult>> change)
    {
        if (_printScreenService is not { } service || !_active || _stopped) return;
        IsChanging = true;
        try
        {
            if (!_confirmation.Confirm(LocalizationService.Source("PrintScreen.Title"), prompt) || _stopped || !_active)
                return;
            var result = await change(service);
            await (_printScreenRead = ReloadPhaseAsync("SettingsPage.Phase.PrintScreen", LoadPrintScreenAsync,
                () => PrintScreen is { RestrictionText.Length: 0 }));
            PrintScreenResult = result.Message;
            if (result.Success) _sounds?.NotifyTaskCompleted();
        }
        finally { IsChanging = false; }
    }

    internal void ResetPrintScreen()
    {
        PrintScreen = null;
        PrintScreenStatus = "";
        PrintScreenResult = "";
    }
}
