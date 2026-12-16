using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;

namespace WinCoreManager.ViewModels;

internal static class DiagnosticText
{
    public static string ReasonText(string? reason, CultureInfo culture)
    {
        if (string.IsNullOrWhiteSpace(reason)) return string.Empty;
        var key = reason switch
        {
            "UserCancelled" => "Network.Diagnostics.Reason.UserCancelled",
            "NetworkChanged" => "Network.Diagnostics.Reason.NetworkChanged",
            "TimeLimit" => "Network.Diagnostics.Reason.TimeLimit",
            "NetworkOperationBusy" => "Network.Diagnostics.Reason.Busy",
            "UnexpectedError" => "Network.Diagnostics.Reason.UnexpectedError",
            "Cancelled" => "Network.Diagnostics.Reason.Cancelled",
            "NoTargets" => "Network.Diagnostics.Reason.NoTargets",
            "MaxHopsReached" => "Network.Diagnostics.Reason.MaxHopsReached",
            "DestinationUnreachable" => "Network.Diagnostics.Reason.DestinationUnreachable",
            "TargetResolutionFailed" => "Network.Diagnostics.Reason.TargetResolutionFailed",
            "InvalidTarget" => "Network.Diagnostics.Reason.InvalidTarget",
            _ => null,
        };
        if (key is null) return reason;
        return LocalizationService.Resources.GetString(key, culture) ?? key;
    }

    public static string SpeedReasonText(string? reason, CultureInfo culture)
    {
        if (string.IsNullOrWhiteSpace(reason)) return string.Empty;
        var key = reason switch
        {
            "TlsFailure" => "Network.Diagnostics.Speed.Reason.TlsFailure",
            "InvalidResponse" => "Network.Diagnostics.Speed.Reason.InvalidResponse",
            "HttpStatus" => "Network.Diagnostics.Speed.Reason.HttpStatus",
            "SizeLimit" => "Network.Diagnostics.Speed.Reason.SizeLimit",
            "Timeout" => "Network.Diagnostics.Speed.Reason.Timeout",
            "NoServerAvailable" => "Network.Diagnostics.Speed.Reason.NoServerAvailable",
            "EndpointNotAuthorized" => "Network.Diagnostics.Speed.Reason.EndpointNotAuthorized",
            "NetworkOperationBusy" => "Network.Diagnostics.Speed.Reason.Busy",
            "UserCancelled" => "Network.Diagnostics.Speed.Reason.Cancelled",
            "UnexpectedError" => "Network.Diagnostics.Speed.Reason.UnexpectedError",
            _ => "Network.Diagnostics.Speed.Reason.NetworkError",
        };
        return LocalizationService.Resources.GetString(key, culture) ?? key;
    }

    public static string FormatMs(double? value, CultureInfo culture) =>
        value is { } ms && double.IsFinite(ms) ? $"{ms.ToString("0.0", culture)} ms" : "—";

    public static string FormatMbps(double? value, CultureInfo culture) =>
        value is { } mbps && double.IsFinite(mbps) ? $"{mbps.ToString("0.0", culture)} Mbps" : "—";

    public static string FormatPercent(double? value, CultureInfo culture) =>
        value is { } percent && double.IsFinite(percent) ? $"{percent.ToString("0.0", culture)} %" : "—";

    public static string FormatBytes(long bytes, CultureInfo culture)
    {
        if (bytes >= 1024L * 1024 * 1024) return $"{((double)bytes / (1024 * 1024 * 1024)).ToString("0.00", culture)} GB";
        if (bytes >= 1024L * 1024) return $"{((double)bytes / (1024 * 1024)).ToString("0.0", culture)} MB";
        if (bytes >= 1024) return $"{((double)bytes / 1024).ToString("0.0", culture)} KB";
        return $"{bytes.ToString(culture)} B";
    }

    public static string FormatLinkSpeed(long? bitsPerSecond, CultureInfo culture)
    {
        if (bitsPerSecond is not { } bps || bps <= 0) return "—";
        if (bps >= 1_000_000_000) return $"{((double)bps / 1_000_000_000).ToString("0.##", culture)} Gbps";
        if (bps >= 1_000_000) return $"{((double)bps / 1_000_000).ToString("0.##", culture)} Mbps";
        if (bps >= 1_000) return $"{((double)bps / 1_000).ToString("0.##", culture)} Kbps";
        return $"{bps.ToString(culture)} bps";
    }

    public static string WifiStandardText(WifiStandard standard, CultureInfo culture) => standard switch
    {
        WifiStandard.Dot11A => "802.11a",
        WifiStandard.Dot11B => "802.11b",
        WifiStandard.Dot11G => "802.11g",
        WifiStandard.Dot11N => "802.11n",
        WifiStandard.Dot11Ac => "802.11ac",
        WifiStandard.Dot11Ad => "802.11ad",
        WifiStandard.Dot11Ax => "802.11ax",
        WifiStandard.Dot11Be => "802.11be",
        WifiStandard.Legacy80211 => LocalizationService.Resources.GetString("Network.Diagnostics.Wifi.Legacy", culture) ?? "802.11",
        _ => LocalizationService.Resources.GetString("Network.Diagnostics.Unavailable", culture) ?? "—",
    };

    public static string CheckStateTone(DiagnosticCheckState state) => state switch
    {
        DiagnosticCheckState.Passed => "Success",
        DiagnosticCheckState.Warning => "Warning",
        DiagnosticCheckState.Failed => "Danger",
        _ => "Neutral",
    };

    public static string CheckIcon(DiagnosticCheckState state) => state switch
    {
        DiagnosticCheckState.Passed => "\uE73E",
        DiagnosticCheckState.Warning => "\uE7BA",
        DiagnosticCheckState.Failed => "\uE711",
        _ => "\uE946",
    };

    public static string SeverityTone(DiagnosticFindingSeverity severity) => severity switch
    {
        DiagnosticFindingSeverity.Success => "Success",
        DiagnosticFindingSeverity.Warning => "Warning",
        DiagnosticFindingSeverity.Danger => "Danger",
        _ => "Info",
    };

    public static string SeverityIcon(DiagnosticFindingSeverity severity) => severity switch
    {
        DiagnosticFindingSeverity.Success => "\uE73E",
        DiagnosticFindingSeverity.Warning => "\uE7BA",
        DiagnosticFindingSeverity.Danger => "\uEA39",
        _ => "\uE946",
    };

    public static string HopTone(TracerouteHopStatus status) => status switch
    {
        TracerouteHopStatus.Reply => "Success",
        TracerouteHopStatus.Unreachable or TracerouteHopStatus.Error => "Danger",
        TracerouteHopStatus.TtlExpired => "Info",
        _ => "Neutral",
    };

    public static string HopIcon(TracerouteHopStatus status) => status switch
    {
        TracerouteHopStatus.Reply => "\uE73E",
        TracerouteHopStatus.Unreachable or TracerouteHopStatus.Error => "\uE711",
        TracerouteHopStatus.TtlExpired => "\uE895",
        _ => "\uE946",
    };

    public static string FormatLatencySummary(LatencySummary? summary, CultureInfo culture)
    {
        if (summary is null || summary.Sent == 0) return "—";
        return $"min {FormatMs(summary.MinMs, culture)} · med {FormatMs(summary.MedianMs, culture)} · max {FormatMs(summary.MaxMs, culture)}";
    }

    public static string FormatBytesSummary(long downloaded, long uploaded, CultureInfo culture) =>
        $"{FormatBytes(downloaded, culture)} ↓ · {FormatBytes(uploaded, culture)} ↑";
}

public sealed class DiagnosticCheckRow : ObservableObject
{
    private readonly LocalizationService _localization = LocalizationService.Current;

    public DiagnosticCheckRow(DiagnosticCheck check) => Check = check;

    public DiagnosticCheck Check { get; }
    public DiagnosticCheckState State => Check.State;
    public string StateTone => DiagnosticText.CheckStateTone(Check.State);
    public string IconGlyph => DiagnosticText.CheckIcon(Check.State);
    public string KindText => NetworkReportExporter.CheckKindText(Check.Kind, _localization.Culture);
    public string StateText => NetworkReportExporter.CheckStateText(Check.State, _localization.Culture);
    public string MessageText => Localized(Check.MessageKey);

    public string DetailText
    {
        get
        {
            var latency = Check.LatencyMs is { } ms ? DiagnosticText.FormatMs(ms, _localization.Culture) : string.Empty;
            if (string.IsNullOrWhiteSpace(Check.Target)) return latency;
            return latency.Length == 0 ? Check.Target! : $"{Check.Target} · {latency}";
        }
    }

    public string AccessibleName => $"{KindText}, {StateText}, {MessageText}, {DetailText}";

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(KindText));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(MessageText));
        OnPropertyChanged(nameof(DetailText));
        OnPropertyChanged(nameof(AccessibleName));
    }

    private string Localized(string key) => LocalizationService.Resources.GetString(key, _localization.Culture) ?? key;
}

public sealed class TracerouteHopRow : ObservableObject
{
    private readonly LocalizationService _localization = LocalizationService.Current;

    public TracerouteHopRow(TracerouteHopResult hop) => Hop = hop;

    public TracerouteHopResult Hop { get; }
    public string HopNumberText => Hop.Hop.ToString("00", _localization.Culture);
    public string AddressText => string.IsNullOrWhiteSpace(Hop.Address) ? "—" : Hop.Address!;
    public string LatencyText => DiagnosticText.FormatMs(Hop.LatencyMs, _localization.Culture);
    public string StateText => NetworkReportExporter.HopStatusText(Hop.Status, _localization.Culture);
    public string StateTone => DiagnosticText.HopTone(Hop.Status);
    public string IconGlyph => DiagnosticText.HopIcon(Hop.Status);
    public string ProbesText => string.Join(" · ", (Hop.Probes ?? []).Select(probe =>
        $"{NetworkReportExporter.HopStatusText(probe.Status, _localization.Culture)} {DiagnosticText.FormatMs(probe.LatencyMs, _localization.Culture)}"));
    public string AccessibleName => $"{HopNumberText}, {AddressText}, {StateText}, {LatencyText}";

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(HopNumberText));
        OnPropertyChanged(nameof(AddressText));
        OnPropertyChanged(nameof(LatencyText));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(ProbesText));
        OnPropertyChanged(nameof(AccessibleName));
    }
}

public sealed class DiagnosticFindingRow : ObservableObject
{
    private readonly LocalizationService _localization = LocalizationService.Current;

    public DiagnosticFindingRow(DiagnosticFinding finding) => Finding = finding;

    public DiagnosticFinding Finding { get; }
    public DiagnosticFindingSeverity Severity => Finding.Severity;
    public string SeverityTone => DiagnosticText.SeverityTone(Finding.Severity);
    public string IconGlyph => DiagnosticText.SeverityIcon(Finding.Severity);
    public string SeverityText => NetworkReportExporter.SeverityText(Finding.Severity, _localization.Culture);

    public string MessageText
    {
        get
        {
            var template = LocalizationService.Resources.GetString(Finding.MessageKey, _localization.Culture) ?? Finding.MessageKey;
            try
            {
                return string.Format(_localization.Culture, template,
                    Finding.Arguments?.Cast<object?>().ToArray() ?? []);
            }
            catch (FormatException)
            {
                return template;
            }
        }
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(SeverityText));
        OnPropertyChanged(nameof(MessageText));
    }
}

public sealed class NetworkDiagnosticHistoryRow : ObservableObject
{
    private readonly LocalizationService _localization = LocalizationService.Current;

    public NetworkDiagnosticHistoryRow(NetworkDiagnosticSnapshot snapshot) => Snapshot = snapshot;

    public NetworkDiagnosticSnapshot Snapshot { get; }
    public string DateText => Snapshot.At.ToLocalTime().ToString("g", _localization.Culture);
    public string AdapterText => string.IsNullOrWhiteSpace(Snapshot.AdapterAddress)
        ? Snapshot.AdapterName
        : $"{Snapshot.AdapterName} ({Snapshot.AdapterAddress})";

    public string SummaryText
    {
        get
        {
            var parts = new List<string>();
            if (Snapshot.Checks.Count > 0) parts.Add(NetworkReportExporter.EnumText(Snapshot.ConnectivityState, _localization.Culture));
            if (Snapshot.Monitor is not null) parts.Add(NetworkReportExporter.EnumText(Snapshot.Monitor.Status, _localization.Culture));
            if (Snapshot.Traceroute is not null) parts.Add(NetworkReportExporter.TracerouteStatusText(Snapshot.Traceroute.Status, _localization.Culture));
            if (Snapshot.SpeedTest is not null)
                parts.Add($"{NetworkReportExporter.SpeedProviderText(Snapshot.SpeedTest.Provider)}: {NetworkReportExporter.SpeedStatusText(Snapshot.SpeedTest.Status, _localization.Culture)}");
            return parts.Count == 0
                ? LocalizationService.Resources.GetString("Network.Diagnostics.History.NoResults", _localization.Culture) ?? string.Empty
                : string.Join(" · ", parts);
        }
    }

    public string FindingsText => Snapshot.Findings.Count == 0
        ? string.Empty
        : string.Join(" · ", Snapshot.Findings.Select(finding =>
            NetworkReportExporter.SeverityText(finding.Severity, _localization.Culture)));

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(DateText));
        OnPropertyChanged(nameof(AdapterText));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(FindingsText));
    }
}
