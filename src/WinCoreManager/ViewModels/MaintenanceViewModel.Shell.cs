using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Notifications;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.Views;

namespace WinCoreManager.ViewModels;

/// <summary>Native Windows shortcuts that never alter devices or disks, and the shell restart.</summary>
public partial class MaintenanceViewModel
{
    internal IWindowsTools ShellTools { get; set; } = new WindowsTools();
    internal ExplorerRestartService ExplorerRestart { get; set; } = new(new WindowsExplorerShellHost());
    internal Func<bool>? ConfirmExplorerRestart { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestartExplorerCommand))]
    private bool _isRestartingExplorer;

    [ObservableProperty]
    private string _explorerResultText = string.Empty;

    [RelayCommand]
    private async Task OpenShellToolAsync(string? tool)
    {
        var (kind, key, executable) = tool switch
        {
            "devices" => (WindowsTool.DeviceManager, "Maintenance.Native.Devices.Title", "devmgmt.msc"),
            "disks" => (WindowsTool.DiskManagement, "Maintenance.Native.Disks.Title", "diskmgmt.msc"),
            _ => default((WindowsTool, string?, string?)),
        };
        if (key is null || executable is null) return;
        var result = await Task.Run(() => ShellTools.Open(kind));
        StatusText = result.Message;
        await RecordShellActionAsync(LocalizationService.Source(key), executable,
            result.Success ? HistoryStatus.Success : HistoryStatus.Failure, result.Message);
    }

    private bool CanRestartExplorer() => !IsRestartingExplorer;

    [RelayCommand(CanExecute = nameof(CanRestartExplorer))]
    private async Task RestartExplorerAsync()
    {
        if (!(ConfirmExplorerRestart?.Invoke() ?? ConfirmExplorerRestartDialog())) return;
        IsRestartingExplorer = true;
        var name = LocalizationService.Source("Maintenance.Native.Explorer.Title");
        ExplorerResultText = StatusText = LocalizationService.Source("Maintenance.Explorer.Status.Restarting");
        try
        {
            var result = await Task.Run(() => ExplorerRestart.RestartAsync(CancellationToken.None));
            var message = LocalizationService.Source(result.Status switch
            {
                ExplorerRestartStatus.Restored => "Maintenance.Explorer.Status.Restored",
                ExplorerRestartStatus.Unverified => "Maintenance.Explorer.Status.Unverified",
                ExplorerRestartStatus.NotAvailable => "Maintenance.Explorer.Status.NotAvailable",
                ExplorerRestartStatus.TerminateFailed => "Maintenance.Explorer.Status.TerminateFailed",
                ExplorerRestartStatus.StartFailed => "Maintenance.Explorer.Status.StartFailed",
                ExplorerRestartStatus.Busy => "Maintenance.Explorer.Status.Busy",
                _ => "Maintenance.Explorer.Status.Cancelled",
            });
            ExplorerResultText = StatusText = message;
            if (result.Status != ExplorerRestartStatus.Restored)
                _activity.MarkIncomplete();
            if (result.Status != ExplorerRestartStatus.Busy)
            {
                await RecordShellActionAsync(name, "explorer.exe", result.Status switch
                {
                    ExplorerRestartStatus.Restored => HistoryStatus.Success,
                    ExplorerRestartStatus.Unverified => HistoryStatus.Interrupted,
                    ExplorerRestartStatus.Cancelled => HistoryStatus.Cancelled,
                    _ => HistoryStatus.Failure,
                }, message);
                Notifications?.Publish(ModuleNotificationFactory.ForExplorerRestart(
                    $"maintenance:explorer:{Guid.NewGuid():N}", result.Status));
            }
        }
        finally { IsRestartingExplorer = false; }
    }

    private static bool ConfirmExplorerRestartDialog()
    {
        var loc = LocalizationService.Current;
        return LocalizedDialog.Confirm(Application.Current?.MainWindow, loc["Maintenance.Explorer.ConfirmTitle"],
            loc["Maintenance.Explorer.ConfirmMessage"], "Message.Yes", "Message.No", symbol: "power");
    }

    private async Task RecordShellActionAsync(string name, string executable, HistoryStatus status, string message)
    {
        try { await _maintenance.RecordShellActionAsync(name, executable, status, message); }
        catch { AddNotice(LocalizationService.Source("Message.CouldNotSaveTheResultToHistory")); }
    }
}
