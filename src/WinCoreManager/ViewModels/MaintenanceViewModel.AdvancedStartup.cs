using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;

namespace WinCoreManager.ViewModels;

public partial class MaintenanceViewModel
{
    internal AdvancedStartupLauncher AdvancedStartup { get; set; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestartAdvancedStartupCommand))]
    private bool _isAdvancedStartupPending;

    private bool CanRestartAdvancedStartup() => !IsRunning && !IsAdvancedStartupPending;

    [RelayCommand(CanExecute = nameof(CanRestartAdvancedStartup))]
    private async Task RestartAdvancedStartupAsync()
    {
        if (!CanRestartAdvancedStartup()) return;
        var name = LocalizationService.Source("Maintenance.AdvancedStartup.Title");
        if (CriticalAdvancedStartupOperationActive())
        {
            StatusText = LocalizationService.Source("Maintenance.AdvancedStartup.Status.Conflict");
            return;
        }
        var loc = LocalizationService.Current;
        var request = new MaintenanceConfirmationRequest
        {
            Title = loc["Maintenance.AdvancedStartup.Title"],
            Description = loc["Maintenance.AdvancedStartup.ConfirmDescription"],
            CommandText = "shutdown.exe /r /o /t 0",
            Effects = loc["Maintenance.AdvancedStartup.ConfirmEffects"],
            TypicalDuration = loc["Maintenance.AdvancedStartup.ConfirmDuration"],
            RequiresElevation = !IsElevatedSession,
            WindowTitleKey = "Maintenance.AdvancedStartup.Action",
            ConfirmLabelKey = "Maintenance.AdvancedStartup.ConfirmAction",
        };
        if (!await ConfirmAsync(request).ConfigureAwait(true) || !CanRestartAdvancedStartup()) return;
        if (CriticalAdvancedStartupOperationActive())
        {
            StatusText = LocalizationService.Source("Maintenance.AdvancedStartup.Status.Conflict");
            return;
        }

        IsAdvancedStartupPending = true;
        var requested = false;
        try
        {
            if (TryReserveNativeWindow is null || !TryReserveNativeWindow(out var lease))
            {
                StatusText = LocalizationService.Source("Maintenance.AdvancedStartup.Status.Conflict");
                return;
            }

            using var packageLease = lease;
            if (CriticalAdvancedStartupOperationActive())
            {
                StatusText = LocalizationService.Source("Maintenance.AdvancedStartup.Status.Conflict");
                return;
            }

            var result = await Task.Run(() => AdvancedStartup.Request()).ConfigureAwait(true);
            var message = LocalizationService.Source(result switch
            {
                AdvancedStartupRestartStatus.Requested => "Maintenance.AdvancedStartup.Status.Requested",
                AdvancedStartupRestartStatus.Missing => "Maintenance.AdvancedStartup.Status.Missing",
                AdvancedStartupRestartStatus.Denied => "Maintenance.AdvancedStartup.Status.Denied",
                _ => "Maintenance.AdvancedStartup.Status.Failed",
            });
            StatusText = message;
            if (result == AdvancedStartupRestartStatus.Requested)
            {
                requested = true;
                await RecordShellActionAsync(name, "shutdown.exe", HistoryStatus.Success, message);
            }
        }
        finally
        {
            if (!requested) IsAdvancedStartupPending = false;
        }
    }

    private bool CriticalAdvancedStartupOperationActive() => PackageOperationDisabledReason is not null ||
        SelfUpdateBusy?.Invoke() == true || NativeCriticalBusy?.Invoke() == true || ServicingGate?.Owner is not null;
}
