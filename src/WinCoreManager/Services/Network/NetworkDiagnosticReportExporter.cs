using System.Globalization;
using System.IO;
using System.Text;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network;

internal static partial class NetworkReportExporter
{
    private static readonly UTF8Encoding DiagnosticUtf8Bom = new(encoderShouldEmitUTF8Identifier: true);

    internal static string SuggestedDiagnosticCsvName(DateTime at) => $"WinCore-Diagnostico-{at:yyyy-MM-dd-HHmmss}.csv";
    internal static string SuggestedDiagnosticTxtName(DateTime at) => $"WinCore-Diagnostico-{at:yyyy-MM-dd-HHmmss}.txt";

    internal static Task WriteDiagnosticCsvAsync(string path, NetworkDiagnosticSnapshot snapshot, CultureInfo culture) =>
        File.WriteAllTextAsync(path, BuildDiagnosticCsv(snapshot, culture), DiagnosticUtf8Bom);

    internal static Task WriteDiagnosticTxtAsync(string path, NetworkDiagnosticSnapshot snapshot, CultureInfo culture,
        DateTimeOffset exportedAt) =>
        File.WriteAllTextAsync(path, BuildDiagnosticTxt(snapshot, culture, exportedAt), DiagnosticUtf8Bom);

    internal static string BuildDiagnosticCsv(NetworkDiagnosticSnapshot snapshot, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        string[] headers =
        [
            Text(culture, "Network.Diagnostics.Export.Column.Section"),
            Text(culture, "Network.Diagnostics.Export.Column.Item"),
            Text(culture, "Network.Diagnostics.Export.Column.State"),
            Text(culture, "Network.Diagnostics.Export.Column.Value"),
            Text(culture, "Network.Diagnostics.Export.Column.Detail"),
        ];
        var builder = new StringBuilder().AppendLine(string.Join(',', headers.Select(CsvCell)));
        void Row(params string?[] cells) => builder.AppendLine(string.Join(',', cells.Select(CsvCell)));

        Row("Adapter", Text(culture, "Network.Diagnostics.Section.Adapter"), Text(culture, "Network.Diagnostics.Export.Data"),
            TextSanitizer.Clean(snapshot.AdapterName, 200), TextSanitizer.Clean(snapshot.AdapterAddress, 64));
        foreach (var check in snapshot.Checks ?? [])
        {
            Row("Check", CheckKindText(check.Kind, culture), CheckStateText(check.State, culture),
                JoinTargetLatency(check.Target, check.LatencyMs, culture), Text(culture, check.MessageKey));
        }
        AppendLatencyRows("Latency", snapshot.Latency, culture, Row);
        Row("Connectivity", Text(culture, "Network.Diagnostics.Column.Interruptions"),
            EnumText(snapshot.ConnectivityState, culture), snapshot.Interruptions.ToString(culture), string.Empty);
        if (snapshot.Monitor is { } monitor)
        {
            Row("Monitor", Text(culture, "Network.Diagnostics.Column.Mode"),
                EnumText(monitor.Status, culture), ModeText(monitor.Mode, culture),
                TextSanitizer.Clean(string.Join(", ", monitor.Targets ?? []), 255));
            Row("Monitor", Text(culture, "Network.Diagnostics.Column.Duration"),
                EnumText(monitor.Status, culture),
                $"{monitor.Elapsed.TotalSeconds.ToString("0.0", culture)} / {monitor.PlannedDuration.TotalSeconds.ToString("0.0", culture)} s",
                string.Empty);
            AppendLatencyRows("Monitor", monitor.Latency, culture, Row);
            Row("Monitor", Text(culture, "Network.Diagnostics.Column.Interruptions"),
                EnumText(monitor.Status, culture), monitor.Interruptions.ToString(culture),
                monitor.PrimaryTarget ?? string.Empty);
        }
        if (snapshot.Traceroute is { } traceroute)
        {
            Row("Traceroute", Text(culture, "Network.Diagnostics.Column.Target"),
                TracerouteStatusText(traceroute.Status, culture), TextSanitizer.Clean(traceroute.TargetText, 253),
                traceroute.ResolvedAddress ?? string.Empty);
            foreach (var hop in traceroute.Hops ?? [])
            {
                Row("TracerouteHop", hop.Hop.ToString(culture), HopStatusText(hop.Status, culture),
                    hop.Address ?? "—", hop.LatencyMs is { } latency ? $"{latency.ToString("0.0", Invariant)} ms" : "—");
            }
        }
        if (snapshot.SpeedTest is { } speed)
        {
            Row("SpeedTest", SpeedProviderText(speed.Provider), SpeedStatusText(speed.Status, culture),
                speed.ServerName ?? "—", speed.ServerEndpoint ?? string.Empty);
            Row("SpeedTest", Text(culture, "Network.Diagnostics.Metric.Download"),
                SpeedStatusText(speed.Status, culture), DiagMbps(speed.DownloadMbps), string.Empty);
            Row("SpeedTest", Text(culture, "Network.Diagnostics.Metric.Upload"),
                SpeedStatusText(speed.Status, culture), DiagMbps(speed.UploadMbps), string.Empty);
            Row("SpeedTest", Text(culture, "Network.Diagnostics.Metric.IdleLatency"),
                SpeedStatusText(speed.Status, culture), DiagMs(speed.IdleLatencyMs), string.Empty);
            Row("SpeedTest", Text(culture, "Network.Diagnostics.Metric.DownloadLoadedLatency"),
                SpeedStatusText(speed.Status, culture), DiagMs(speed.DownloadLoadedLatencyMs), string.Empty);
            Row("SpeedTest", Text(culture, "Network.Diagnostics.Metric.UploadLoadedLatency"),
                SpeedStatusText(speed.Status, culture), DiagMs(speed.UploadLoadedLatencyMs), string.Empty);
            Row("SpeedTest", Text(culture, "Network.Diagnostics.Metric.Jitter"),
                SpeedStatusText(speed.Status, culture), DiagMs(speed.JitterMs), string.Empty);
            Row("SpeedTest", Text(culture, "Network.Diagnostics.Metric.Bufferbloat"),
                SpeedStatusText(speed.Status, culture), DiagMs(speed.BufferbloatMs), string.Empty);
            Row("SpeedTest", Text(culture, "Network.Diagnostics.Metric.DataTransferred"),
                SpeedStatusText(speed.Status, culture),
                $"{speed.TotalBytes.ToString(culture)} bytes",
                speed.LimitedByCap ? Text(culture, "Network.Diagnostics.Speed.LimitedByCap") : string.Empty);
            Row("SpeedTest", Text(culture, "Network.Diagnostics.Metric.Duration"),
                SpeedStatusText(speed.Status, culture), $"{speed.Duration.TotalSeconds.ToString("0.0", culture)} s",
                speed.Reason ?? string.Empty);
        }
        foreach (var finding in snapshot.Findings ?? [])
        {
            Row("Finding", Text(culture, finding.MessageKey), SeverityText(finding.Severity, culture),
                string.Join(" ", finding.Arguments ?? []), finding.Code);
        }
        return builder.ToString();
    }

    internal static string BuildDiagnosticTxt(NetworkDiagnosticSnapshot snapshot, CultureInfo culture,
        DateTimeOffset exportedAt)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var text = new StringBuilder();
        text.AppendLine(Text(culture, "Network.Diagnostics.Export.ReportTitle"));
        text.AppendLine(SeparatorLine);
        text.AppendLine();
        text.AppendLine(Format(culture, "Network.Export.Date", exportedAt.ToLocalTime().ToString("g", culture)));
        text.AppendLine(Format(culture, "Network.Diagnostics.Export.Adapter", TextSanitizer.Clean(snapshot.AdapterName, 200)));
        if (!string.IsNullOrWhiteSpace(snapshot.AdapterAddress))
            text.AppendLine(Format(culture, "Network.Export.LocalAddress", TextSanitizer.Clean(snapshot.AdapterAddress, 64)));
        text.AppendLine();

        text.AppendLine(SeparatorLine);
        text.AppendLine(Text(culture, "Network.Diagnostics.Section.Connectivity"));
        text.AppendLine(SeparatorLine);
        foreach (var check in snapshot.Checks ?? [])
        {
            text.AppendLine($"{CheckKindText(check.Kind, culture)}: {Text(culture, check.MessageKey)}");
            if (!string.IsNullOrWhiteSpace(check.Target))
                text.AppendLine($"  {Text(culture, "Network.Diagnostics.Column.Target")}: {check.Target}");
            if (check.LatencyMs is { } latency)
                text.AppendLine($"  {Text(culture, "Network.Diagnostics.Column.Latency")}: {DiagMs(latency)} ms");
        }
        AppendLatencyTxt(text, snapshot.Latency, culture);
        text.AppendLine($"{Text(culture, "Network.Diagnostics.Column.Interruptions")}: {snapshot.Interruptions}");
        text.AppendLine(Text(culture, "Network.Diagnostics.Limitation.InterfaceAttribution"));
        text.AppendLine();

        if (snapshot.Monitor is { } monitor)
        {
            text.AppendLine(SeparatorLine);
            text.AppendLine(Text(culture, "Network.Diagnostics.Section.Monitor"));
            text.AppendLine(SeparatorLine);
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Column.Mode")}: {ModeText(monitor.Mode, culture)}");
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Column.Status")}: {EnumText(monitor.Status, culture)}");
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Column.Duration")}: {monitor.Elapsed.TotalSeconds.ToString("0.0", culture)} / {monitor.PlannedDuration.TotalSeconds.ToString("0.0", culture)} s");
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Column.Target")}: {string.Join(", ", monitor.Targets ?? [])}");
            AppendLatencyTxt(text, monitor.Latency, culture);
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Column.Interruptions")}: {monitor.Interruptions}");
            text.AppendLine();
        }

        if (snapshot.Traceroute is { } traceroute)
        {
            text.AppendLine(SeparatorLine);
            text.AppendLine(Text(culture, "Network.Diagnostics.Section.Traceroute"));
            text.AppendLine(SeparatorLine);
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Column.Target")}: {TextSanitizer.Clean(traceroute.TargetText, 253)}");
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Column.Status")}: {TracerouteStatusText(traceroute.Status, culture)}");
            foreach (var hop in traceroute.Hops ?? [])
            {
                var address = string.IsNullOrWhiteSpace(hop.Address) ? "—" : hop.Address;
                var latency = hop.LatencyMs is { } value ? $"{value.ToString("0.0", culture)} ms" : "—";
                text.AppendLine($"  {hop.Hop.ToString("00", culture)} | {address} | {HopStatusText(hop.Status, culture)} | {latency}");
            }
            text.AppendLine(Text(culture, "Network.Diagnostics.Traceroute.Note"));
            text.AppendLine();
        }

        if (snapshot.SpeedTest is { } speed)
        {
            text.AppendLine(SeparatorLine);
            text.AppendLine(Text(culture, "Network.Diagnostics.Section.SpeedTest"));
            text.AppendLine(SeparatorLine);
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Column.Provider")}: {SpeedProviderText(speed.Provider)}");
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Column.Server")}: {speed.ServerName ?? "—"} ({speed.ServerEndpoint ?? "—"})");
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Column.Status")}: {SpeedStatusText(speed.Status, culture)}");
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Metric.Download")}: {DiagMbps(speed.DownloadMbps)} Mbps");
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Metric.Upload")}: {DiagMbps(speed.UploadMbps)} Mbps");
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Metric.IdleLatency")}: {DiagMs(speed.IdleLatencyMs)} ms");
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Metric.DownloadLoadedLatency")}: {DiagMs(speed.DownloadLoadedLatencyMs)} ms");
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Metric.UploadLoadedLatency")}: {DiagMs(speed.UploadLoadedLatencyMs)} ms");
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Metric.Jitter")}: {DiagMs(speed.JitterMs)} ms");
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Metric.PacketLoss")}: {Text(culture, "Network.Diagnostics.Metric.Unavailable")}");
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Metric.Bufferbloat")}: {DiagMs(speed.BufferbloatMs)} ms");
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Metric.DataTransferred")}: {speed.DownloadedBytes} + {speed.UploadedBytes} bytes / {speed.DataCapBytes} bytes");
            text.AppendLine($"{Text(culture, "Network.Diagnostics.Metric.Duration")}: {speed.Duration.TotalSeconds.ToString("0.0", culture)} s");
            if (speed.LimitedByCap)
                text.AppendLine(Format(culture, "Network.Diagnostics.Finding.SpeedTestDataLimit",
                    (speed.DataCapBytes / (1024.0 * 1024.0)).ToString("0", culture)));
            text.AppendLine(Text(culture, "Network.Diagnostics.Export.SpeedMethodology"));
            text.AppendLine(Text(culture, "Network.Diagnostics.Export.SpeedPrivacy"));
            text.AppendLine();
        }

        text.AppendLine(SeparatorLine);
        text.AppendLine(Text(culture, "Network.Diagnostics.Section.Summary"));
        text.AppendLine(SeparatorLine);
        if ((snapshot.Findings ?? []).Count == 0)
            text.AppendLine(Text(culture, "Network.Diagnostics.Summary.Empty"));
        foreach (var finding in snapshot.Findings ?? [])
        {
            var message = string.Format(culture, Text(culture, finding.MessageKey), finding.Arguments?.Cast<object?>().ToArray() ?? []);
            text.AppendLine($"- {message}");
        }
        text.AppendLine(Text(culture, "Network.Diagnostics.Summary.Caveat"));
        return text.ToString();
    }

    private static void AppendLatencyRows(string section, LatencySummary? summary, CultureInfo culture,
        Action<string?[]> row)
    {
        var value = summary ?? LatencySummary.Empty;
        row([section, Text(culture, "Network.Diagnostics.Metric.LatencySummary"), string.Empty,
            $"min={DiagMs(value.MinMs)} mean={DiagMs(value.MeanMs)} median={DiagMs(value.MedianMs)} max={DiagMs(value.MaxMs)} ms",
            $"sent={value.Sent} received={value.Received} loss={DiagMs(value.LossPercent)}% jitter={DiagMs(value.JitterMs)} ms"]);
    }

    private static void AppendLatencyTxt(StringBuilder text, LatencySummary? summary, CultureInfo culture)
    {
        var value = summary ?? LatencySummary.Empty;
        text.AppendLine($"{Text(culture, "Network.Diagnostics.Metric.Min")}: {DiagMs(value.MinMs)} ms | {Text(culture, "Network.Diagnostics.Metric.Mean")}: {DiagMs(value.MeanMs)} ms | {Text(culture, "Network.Diagnostics.Metric.Median")}: {DiagMs(value.MedianMs)} ms | {Text(culture, "Network.Diagnostics.Metric.Max")}: {DiagMs(value.MaxMs)} ms");
        text.AppendLine($"{Text(culture, "Network.Diagnostics.Metric.PacketLoss")}: {DiagMs(value.LossPercent)}% | {Text(culture, "Network.Diagnostics.Metric.Jitter")}: {DiagMs(value.JitterMs)} ms");
    }

    internal static string CheckKindText(DiagnosticCheckKind kind, CultureInfo culture) => Text(culture, kind switch
    {
        DiagnosticCheckKind.Adapter => "Network.Diagnostics.Check.Kind.Adapter",
        DiagnosticCheckKind.IpConfiguration => "Network.Diagnostics.Check.Kind.IpConfiguration",
        DiagnosticCheckKind.Gateway => "Network.Diagnostics.Check.Kind.Gateway",
        DiagnosticCheckKind.Ipv4Connectivity => "Network.Diagnostics.Check.Kind.Ipv4",
        DiagnosticCheckKind.Ipv6Connectivity => "Network.Diagnostics.Check.Kind.Ipv6",
        DiagnosticCheckKind.DnsResolution => "Network.Diagnostics.Check.Kind.Dns",
        _ => "Network.Diagnostics.Check.Kind.Https",
    });

    internal static string CheckStateText(DiagnosticCheckState state, CultureInfo culture) => Text(culture, state switch
    {
        DiagnosticCheckState.Passed => "Network.Diagnostics.State.Passed",
        DiagnosticCheckState.Warning => "Network.Diagnostics.State.Warning",
        DiagnosticCheckState.Failed => "Network.Diagnostics.State.Failed",
        DiagnosticCheckState.Unavailable => "Network.Diagnostics.State.Unavailable",
        _ => "Network.Diagnostics.State.Skipped",
    });

    internal static string SeverityText(DiagnosticFindingSeverity severity, CultureInfo culture) => Text(culture, severity switch
    {
        DiagnosticFindingSeverity.Success => "Network.Diagnostics.Severity.Success",
        DiagnosticFindingSeverity.Warning => "Network.Diagnostics.Severity.Warning",
        DiagnosticFindingSeverity.Danger => "Network.Diagnostics.Severity.Danger",
        _ => "Network.Diagnostics.Severity.Info",
    });

    internal static string EnumText(DiagnosticRunState state, CultureInfo culture) => Text(culture, state switch
    {
        DiagnosticRunState.Completed => "Network.Diagnostics.RunState.Completed",
        DiagnosticRunState.Cancelled => "Network.Diagnostics.RunState.Cancelled",
        DiagnosticRunState.Busy => "Network.Diagnostics.RunState.Busy",
        _ => "Network.Diagnostics.RunState.Failed",
    });

    internal static string EnumText(StabilityMonitorStatus status, CultureInfo culture) => Text(culture, status switch
    {
        StabilityMonitorStatus.Completed => "Network.Diagnostics.RunState.Completed",
        StabilityMonitorStatus.Cancelled => "Network.Diagnostics.RunState.Cancelled",
        StabilityMonitorStatus.Interrupted => "Network.Diagnostics.RunState.Interrupted",
        StabilityMonitorStatus.Busy => "Network.Diagnostics.RunState.Busy",
        _ => "Network.Diagnostics.RunState.Failed",
    });

    internal static string ModeText(MonitoringMode mode, CultureInfo culture) => Text(culture, mode switch
    {
        MonitoringMode.Complete => "Network.Diagnostics.Mode.Complete",
        MonitoringMode.Extended => "Network.Diagnostics.Mode.Extended",
        _ => "Network.Diagnostics.Mode.Quick",
    });

    internal static string TracerouteStatusText(TracerouteResultStatus status, CultureInfo culture) => Text(culture, status switch
    {
        TracerouteResultStatus.DestinationReached => "Network.Diagnostics.Traceroute.DestinationReached",
        TracerouteResultStatus.Unreachable => "Network.Diagnostics.Traceroute.Unreachable",
        TracerouteResultStatus.MaxHopsReached => "Network.Diagnostics.Traceroute.MaxHopsReached",
        TracerouteResultStatus.TimeLimit => "Network.Diagnostics.Traceroute.TimeLimit",
        TracerouteResultStatus.Cancelled => "Network.Diagnostics.RunState.Cancelled",
        TracerouteResultStatus.ResolutionFailed => "Network.Diagnostics.Traceroute.ResolutionFailed",
        TracerouteResultStatus.Busy => "Network.Diagnostics.RunState.Busy",
        _ => "Network.Diagnostics.RunState.Failed",
    });

    internal static string HopStatusText(TracerouteHopStatus status, CultureInfo culture) => Text(culture, status switch
    {
        TracerouteHopStatus.Reply => "Network.Diagnostics.Traceroute.Hop.Reply",
        TracerouteHopStatus.TtlExpired => "Network.Diagnostics.Traceroute.Hop.TtlExpired",
        TracerouteHopStatus.Unreachable => "Network.Diagnostics.Traceroute.Hop.Unreachable",
        TracerouteHopStatus.Error => "Network.Diagnostics.Traceroute.Hop.Error",
        _ => "Network.Diagnostics.Traceroute.Hop.Timeout",
    });

    internal static string SpeedProviderText(SpeedTestProvider provider) =>
        provider == SpeedTestProvider.Cloudflare ? "Cloudflare" : "LibreSpeed";

    internal static string SpeedStatusText(SpeedTestStatus status, CultureInfo culture) => Text(culture, status switch
    {
        SpeedTestStatus.Completed => "Network.Diagnostics.RunState.Completed",
        SpeedTestStatus.Cancelled => "Network.Diagnostics.RunState.Cancelled",
        SpeedTestStatus.Busy => "Network.Diagnostics.RunState.Busy",
        _ => "Network.Diagnostics.RunState.Failed",
    });

    internal static string JoinTargetLatency(string? target, double? latencyMs, CultureInfo culture)
    {
        var latency = latencyMs is { } value ? $"{value.ToString("0.0", culture)} ms" : string.Empty;
        if (string.IsNullOrWhiteSpace(target)) return latency;
        return latency.Length == 0 ? target : $"{target} Â· {latency}";
    }

    private static string DiagMs(double? value) =>
        value is { } ms && double.IsFinite(ms) ? ms.ToString("0.0", Invariant) : "—";

    private static string DiagMbps(double? value) =>
        value is { } mbps && double.IsFinite(mbps) ? mbps.ToString("0.0", Invariant) : "—";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
}
