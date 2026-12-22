using System.Globalization;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;

namespace WinCoreManager.ViewModels;

internal sealed partial class UpdateFailureViewModel : ObservableObject
{
    private const string Prefix = "UpdatesDiagnostics.";
    private readonly UpdatePackageResult attempt;
    private readonly string cause;
    private readonly UpdateDiagnosticKind outcome;
    private readonly Action<string> writeClipboard;

    internal UpdateFailureViewModel(UpdatePackageResult attempt, Action<string>? writeClipboard = null)
    {
        this.attempt = attempt;
        this.writeClipboard = writeClipboard ?? Clipboard.SetText;
        cause = Cause(attempt);
        outcome = attempt.IsFailure ? UpdateDiagnosticKind.ConfirmedFailure
            : attempt.DiagnosticKind ?? UpdateDiagnosticKind.ResultUndetermined;
    }

    internal UpdatePackageResult Attempt => attempt;
    public override string ToString() => Name;
    public string Name => Display(attempt.Name);
    public string Installed => Display(attempt.Installed);
    public string Target => Display(attempt.TargetVersion);
    public bool IsFailure => attempt.IsFailure;
    public string Result => Text(IsFailure ? "Message.Failed" : outcome switch
    {
        UpdateDiagnosticKind.CancelledOrInterrupted => Prefix + "Result.CancelledOrInterrupted",
        UpdateDiagnosticKind.CompletedUnconfirmed => Prefix + "Result.CompletedUnconfirmed",
        _ => Prefix + "Result.Undetermined",
    });
    public string Reason => Text(Prefix + "Reason." + (IsFailure ? cause : InterruptedCategory));
    public string Recommendation => Text(Prefix + "Advice." + (IsFailure ? cause : InterruptedCategory));
    public string TechnicalCodes => string.Join(Environment.NewLine,
        new[] { ProcessCode, InstallerCode, StartCode, PhaseCode }.OfType<string>());

    private string InterruptedCategory => outcome switch
    {
        UpdateDiagnosticKind.CancelledOrInterrupted => attempt.CancellationRequested ? "CancellationRequested" : "Interrupted",
        UpdateDiagnosticKind.CompletedUnconfirmed => "CompletedUnconfirmed",
        UpdateDiagnosticKind.OperationActive => "OperationActive",
        UpdateDiagnosticKind.RestartPending => "RestartPending",
        _ => "Undetermined",
    };

    private string? ProcessCode => attempt.ExitCode is { } code
        ? Field((uint)code is >= 0x8A150000 and <= 0x8A15FFFF ? "WinGetCode" : "ProcessCode",
            code < 0 ? $"0x{(uint)code:X8}" : code.ToString(CultureInfo.InvariantCulture)) : null;
    private string? InstallerCode => attempt.InstallerCode is { } code
        ? Field("InstallerCode", code < 0 ? $"0x{(uint)code:X8}" : code.ToString(CultureInfo.InvariantCulture)) : null;
    private string? StartCode => attempt.StartErrorCode is { } code
        ? Field("StartCode", code.ToString(CultureInfo.InvariantCulture)) : null;
    private string? PhaseCode => attempt.Phase is { } phase ? Field("Phase", Text(phase)) : null;

    [ObservableProperty] private string _feedback = "";

    [RelayCommand]
    private void CopyDetails()
    {
        try
        {
            writeClipboard(FormatDetails());
            Feedback = Text(Prefix + "DetailsCopied");
        }
        catch (ExternalException)
        {
            Feedback = Text(Prefix + "ClipboardBusy");
        }
    }

    internal string FormatDetails()
    {
        // Copy structured fields. Installer output, log excerpts, paths and arguments stay out of this payload.
        var id = attempt.Id.Length <= 128 && Regex.IsMatch(attempt.Id, @"\A[A-Za-z0-9][A-Za-z0-9._-]*\z")
            ? Field("Id", attempt.Id) : null;
        return string.Join(Environment.NewLine, new[]
        {
            Field("App", CopyField(Name)), id, Field("Installed", CopyField(Installed)),
            Field("Target", CopyField(Target)), Field("Result", Result), Field("WhatHappened", Reason),
            Field("Recommendation", Recommendation), ProcessCode, InstallerCode, StartCode, PhaseCode,
        }.OfType<string>());
    }

    private static string CopyField(string value) =>
        value.Length <= 160 &&
        Regex.IsMatch(value, @"\A[\p{L}\p{M}\p{N} .,&()+_\-–—]+\z") &&
        !Regex.IsMatch(value, @"\b(Bearer|Basic)\s+\S", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
        ? value : Text("Message.Unavailable");

    private static string Field(string label, string value) => $"{Text(Prefix + label)}: {value}";
    private static string Display(string? value) => string.IsNullOrWhiteSpace(value) || value.Length > 160
        ? Text("Message.Unavailable") : string.Concat(value.Where(ch => !char.IsControl(ch)));
    private static string Text(string key) => LocalizationService.Current[key];

    private static string Cause(UpdatePackageResult attempt)
    {
        if (attempt.StartErrorCode is { } startError)
            return startError is 5 or 740 or 1314 ? "Permissions" : "Start";
        if (!attempt.ExitCode.HasValue) return "Unknown";

        var code = attempt.ExitCode.Value;
        if (WingetExitCodes.FailedBeforeRestart(code)) return "Restart";
        return (uint)code switch
        {
            0x8A150010 => "NoInstaller",
            0x8A15002B => "NoUpdate",
            0x8A150008 or 0x8A15002E => "Download",
            0x8A150107 or 0x80072EE7 or 0x80072EFD => "Network",
            0x8A150019 or 0x80070005 => "Permissions",
            0x8A150101 => "Running",
            0x8A150103 or 0x8A150111 => "InUse",
            0x8A150113 or 0x8A150114 => "Compatibility",
            0x8A150014 => "Unavailable",
            0x8A150011 => "Hash",
            0x8A15002D or 0x800B0100 or 0x800B0109 or 0x80096010 => "Security",
            0x8A150006 or 0x8A15001E or 0x8A150049 or 0x8A150115 => "Installer",
            _ => "Unknown",
        };
    }
}
