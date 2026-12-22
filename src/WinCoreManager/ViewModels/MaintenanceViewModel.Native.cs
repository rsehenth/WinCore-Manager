using System.Windows;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Views;

namespace WinCoreManager.ViewModels;

internal delegate bool TryReserveNativeWindow(out IDisposable? lease);

public partial class MaintenanceViewModel
{
    internal EssentialNavigation RecoveryNavigation { get; set; } = new();

    internal Func<bool>? ConfirmRecoveryNavigation { get; set; }

    [RelayCommand]
    private void OpenAdvancedRecoveryPage()
    {
        if (!(ConfirmRecoveryNavigation?.Invoke() ?? ConfirmExternalRecoveryPage())) return;
        if (!RecoveryNavigation.OpenAdvancedRecoveryPage())
            StatusText = LocalizationService.Source("Essentials.OpenFailed");
    }

    private static bool ConfirmExternalRecoveryPage()
    {
        var loc = LocalizationService.Current;
        return LocalizedDialog.Confirm(Application.Current?.MainWindow, loc["Maintenance.AdvancedRecovery.ExternalTitle"],
            loc["Maintenance.AdvancedRecovery.ExternalMessage"], "Message.Yes", "Message.No", symbol: "external");
    }

    internal TryReserveNativeWindow? TryReserveNativeWindow { get; set; }
    internal Func<bool>? SelfUpdateBusy { get; set; }
    internal Func<bool>? NativeCriticalBusy { get; set; }
    internal NativeMaintenanceLauncher NativeLauncher { get; set; } = new();
    private CancellationTokenSource? _nativeObservation;
    internal void StopNativeObservation() => _nativeObservation?.Cancel();
    internal bool ObservingNativeTool => OpenNativeToolCommand.IsRunning;

    private bool CanOpenNativeTool(string? tool) => !IsRunning && tool is "mrt" or "memory" or "perfmon";

    [RelayCommand(CanExecute = nameof(CanOpenNativeTool))]
    private async Task OpenNativeToolAsync(string? tool)
    {
        if (!CanOpenNativeTool(tool)) return;
        var memory = tool == "memory";
        var (titleKey, executable) = tool switch
        {
            "memory" => ("Maintenance.Native.Memory.Title", "mdsched.exe"),
            "perfmon" => ("Maintenance.Native.Reliability.Title", "perfmon.exe"),
            _ => ("Maintenance.Native.Mrt.Title", "mrt.exe"),
        };
        var name = LocalizationService.Source(titleKey);
        if (PackageOperationDisabledReason is not null || SelfUpdateBusy?.Invoke() == true ||
            memory && NativeCriticalBusy?.Invoke() == true || TryReserveNativeWindow is null)
        {
            StatusText = LocalizationService.Source("Maintenance.Native.Conflict");
            return;
        }
        if (!TryEnterServicing(memory, name, out var servicing)) return;
        using var servicingLease = servicing;
        if (!TryReserveNativeWindow(out var package))
        {
            StatusText = LocalizationService.Source("Maintenance.Native.Conflict");
            return;
        }
        using var packageLease = package;
        if (SelfUpdateBusy?.Invoke() == true || memory && NativeCriticalBusy?.Invoke() == true)
        {
            StatusText = LocalizationService.Source("Maintenance.Native.Conflict");
            return;
        }
        _terminationTitle = name;
        IsRunning = true;
        PackageConflictRunning = true;
        BeginOperation(name, terminatesOnCancel: false, confirmsTermination: false,
            compound: false, awaitingAuthorization: false,
            phaseText: LocalizationService.Source("Maintenance.Phase.ObservingNative"));
        OperationStateText = LocalizationService.Source("Maintenance.State.Observing");
        LastActivityText = string.Empty;
        using var observation = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        _nativeObservation = observation;
        StartSummary(tool!, name);
        try
        {
            var (status, process) = NativeLauncher.Launch(executable);
            var message = LocalizationService.Source(status switch
            {
                NativeLaunchStatus.Opened => "Maintenance.Native.Status.Opened",
                NativeLaunchStatus.Missing => "Maintenance.Native.Status.Missing",
                NativeLaunchStatus.Denied => "Maintenance.Native.Status.Denied",
                NativeLaunchStatus.Cancelled => "Maintenance.Native.Status.Cancelled",
                _ => "Maintenance.Native.Status.Failed",
            });
            StatusText = message;
            AppendLogLine(new($"{name}: {message}", false));
            FinishSummary(new(status switch
            {
                NativeLaunchStatus.Opened => MaintenanceFinding.Inconclusive,
                NativeLaunchStatus.Cancelled => MaintenanceFinding.Cancelled,
                NativeLaunchStatus.Denied => MaintenanceFinding.AccessDenied,
                _ => MaintenanceFinding.StartFailed,
            }));
            try { await _maintenance.RecordNativeLaunchAsync(name, executable, status, message); }
            catch { AddNotice(LocalizationService.Source("Message.CouldNotSaveTheResultToHistory")); }
            if (process is not null)
            {
                using (process)
                {
                    try { await process.WaitForExitAsync(observation.Token); }
                    catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
                }
            }
        }
        finally
        {
            _nativeObservation = null;
            EndOperation();
        }
    }
}
