using System.Globalization;
using System.IO;
using System.Text;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network;

internal static class NetworkReportExporter
{
    private static readonly UTF8Encoding Utf8Bom = new(encoderShouldEmitUTF8Identifier: true);
    private const string SeparatorLine = "=====================================";

    internal static string SuggestedCsvName(DateTime at) => $"WinCore-Rede-{at:yyyy-MM-dd-HHmmss}.csv";
    internal static string SuggestedTxtName(DateTime at) => $"WinCore-Rede-{at:yyyy-MM-dd-HHmmss}.txt";

    internal static Task WriteCsvAsync(string path, IReadOnlyList<HostResult> hosts, CultureInfo culture) =>
        File.WriteAllTextAsync(path, BuildCsv(hosts, culture), Utf8Bom);

    internal static Task WriteTxtAsync(string path, NetworkScanRun run, IReadOnlyList<HostResult> hosts,
        CultureInfo culture, DateTimeOffset exportedAt) =>
        File.WriteAllTextAsync(path, BuildTxt(run, hosts, culture, exportedAt), Utf8Bom);

    internal static string BuildCsv(IReadOnlyList<HostResult> hosts, CultureInfo culture)
    {
        string[] headers =
        [
            Text(culture, "Network.Column.State"),
            Text(culture, "Network.Column.Ip"),
            Text(culture, "Network.Column.Hostname"),
            Text(culture, "Network.Column.Mac"),
            Text(culture, "Network.Column.Vendor"),
            Text(culture, "Network.Column.Latency"),
            Text(culture, "Network.Column.Method"),
            Text(culture, "Network.Column.Services"),
            Text(culture, "Network.Column.Tags"),
        ];
        var builder = new StringBuilder().AppendLine(string.Join(',', headers.Select(CsvCell)));
        foreach (var host in hosts)
        {
            var row = new[]
            {
                StateText(host.State, culture),
                host.AddressText,
                host.Hostname is { } hostname ? TextSanitizer.Clean(hostname, 255) : Text(culture, "Network.Hostname.Unavailable"),
                host.MacAddress is { } mac ? TextSanitizer.Clean(mac, 32) : Text(culture, "Network.Mac.Unavailable"),
                VendorText(host, culture),
                host.LatencyMs is { } latency ? latency.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty,
                MethodText(host.Method, culture),
                ServicesText(host.Services, culture),
                TagsText(host, isNew: false, ipChanged: false, culture),
            };
            builder.AppendLine(string.Join(',', row.Select(CsvCell)));
        }
        return builder.ToString();
    }

    internal static string BuildTxt(NetworkScanRun run, IReadOnlyList<HostResult> hosts, CultureInfo culture,
        DateTimeOffset exportedAt)
    {
        var text = new StringBuilder();
        text.AppendLine(Text(culture, "Network.Export.ReportTitle"));
        text.AppendLine(SeparatorLine);
        text.AppendLine();
        text.AppendLine(Format(culture, "Network.Export.Date", exportedAt.ToLocalTime().ToString("g", culture)));
        text.AppendLine(Format(culture, "Network.Export.Adapter", TextSanitizer.Clean(run.AdapterName, 200)));
        if (!string.IsNullOrWhiteSpace(run.AdapterAddress))
            text.AppendLine(Format(culture, "Network.Export.LocalAddress", TextSanitizer.Clean(run.AdapterAddress, 64)));
        text.AppendLine(Format(culture, "Network.Export.Range", TextSanitizer.Clean(run.RangeText, 128)));
        text.AppendLine(Format(culture, "Network.Export.Outcome", OutcomeLabel(run.Outcome, culture)));
        text.AppendLine(Format(culture, "Network.Export.Total", run.TotalEvaluated.ToString(culture)));
        text.AppendLine(Format(culture, "Network.Export.DetectedCount", run.DetectedCount.ToString(culture)));
        text.AppendLine(Format(culture, "Network.Export.InconclusiveCount", run.InconclusiveCount.ToString(culture)));
        text.AppendLine(Format(culture, "Network.Export.NoResponseCount", run.NoResponseCount.ToString(culture)));
        text.AppendLine(Text(culture, "Network.Export.Privacy"));
        text.AppendLine();
        text.AppendLine(SeparatorLine);
        text.AppendLine(Text(culture, "Network.Export.DevicesHeading"));
        text.AppendLine(SeparatorLine);
        text.AppendLine();
        if (hosts.Count == 0)
        {
            text.AppendLine(Text(culture, "Network.Export.NoDevices"));
            return text.ToString();
        }

        for (var index = 0; index < hosts.Count; index++)
        {
            var host = hosts[index];
            text.AppendLine(Format(culture, "Network.Export.DeviceNumber", (index + 1).ToString("0000", culture)));
            text.AppendLine($"{Text(culture, "Network.Column.State")}: {StateText(host.State, culture)}");
            text.AppendLine($"{Text(culture, "Network.Column.Ip")}: {host.AddressText}");
            text.AppendLine($"{Text(culture, "Network.Column.Hostname")}: " +
                (host.Hostname is { } hostname ? TextSanitizer.Clean(hostname, 255) : Text(culture, "Network.Hostname.Unavailable")));
            text.AppendLine($"{Text(culture, "Network.Column.Mac")}: " +
                (host.MacAddress is { } mac ? TextSanitizer.Clean(mac, 32) : Text(culture, "Network.Mac.Unavailable")));
            text.AppendLine($"{Text(culture, "Network.Column.Vendor")}: {TextSanitizer.Clean(VendorText(host, culture), 160)}");
            text.AppendLine($"{Text(culture, "Network.Column.Latency")}: " +
                (host.LatencyMs is { } latency ? latency.ToString("N0", culture) + " ms" : "—"));
            text.AppendLine($"{Text(culture, "Network.Column.Method")}: {MethodText(host.Method, culture)}");
            text.AppendLine($"{Text(culture, "Network.Evidence.Label")}: {EvidenceText(host, culture)}");
            if (host.Services.Count > 0)
                text.AppendLine($"{Text(culture, "Network.Column.Services")}: {ServicesText(host.Services, culture)}");
            var tags = TagsText(host, isNew: false, ipChanged: false, culture);
            if (tags.Length > 0) text.AppendLine($"{Text(culture, "Network.Column.Tags")}: {tags}");
            text.AppendLine();
        }
        return text.ToString();
    }

    internal static string CsvCell(string? value)
    {
        var text = value ?? string.Empty;
        var trimmed = text.TrimStart();
        if (text.Length > 0 && ("=+-@\t\r".Contains(text[0]) || (trimmed.Length > 0 && "=+-@".Contains(trimmed[0]))) &&
            !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            text = "'" + text;
        }
        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0
            ? "\"" + text.Replace("\"", "\"\"") + "\""
            : text;
    }

    internal static string StateText(DiscoveryState state, CultureInfo culture) => state switch
    {
        DiscoveryState.Detected => Text(culture, "Network.State.Detected"),
        DiscoveryState.Inconclusive => Text(culture, "Network.State.Inconclusive"),
        _ => Text(culture, "Network.State.NoResponse"),
    };

    internal static string MethodText(DiscoveryMethod method, CultureInfo culture) => method switch
    {
        DiscoveryMethod.Icmp => Text(culture, "Network.Method.Icmp"),
        DiscoveryMethod.Arp => Text(culture, "Network.Method.Arp"),
        DiscoveryMethod.Ndp => Text(culture, "Network.Method.Ndp"),
        DiscoveryMethod.NeighborTable => Text(culture, "Network.Method.NeighborTable"),
        DiscoveryMethod.Tcp => Text(culture, "Network.Method.Tcp"),
        DiscoveryMethod.Local => Text(culture, "Network.Method.Local"),
        _ => "—",
    };

    internal static string VendorText(HostResult host, CultureInfo culture) =>
        host.IsLocallyAdministered
            ? Text(culture, "Network.Mac.LocallyAdministered")
            : host.Vendor is { } vendor ? TextSanitizer.Clean(vendor, 160) : Text(culture, "Network.Vendor.Unknown");

    internal static string EvidenceText(HostResult host, CultureInfo culture)
    {
        var freshness = host.EvidenceFreshness switch
        {
            DiscoveryEvidenceFreshness.CurrentOperation => Text(culture, "Network.Evidence.Current"),
            DiscoveryEvidenceFreshness.Cached => Text(culture, "Network.Evidence.Cached"),
            _ => Text(culture, "Network.Evidence.None"),
        };
        return $"{MethodText(host.Method, culture)} · {freshness}";
    }

    internal static string ServicesText(IReadOnlyList<ServiceProbeResult> services, CultureInfo culture) =>
        services.Count == 0
            ? string.Empty
            : string.Join(", ", services.Select(service => $"{service.Port}: {PortStateText(service.State, culture)}"));

    private static string PortStateText(ServicePortState state, CultureInfo culture) => state switch
    {
        ServicePortState.Open => Text(culture, "Network.Port.Open"),
        ServicePortState.Refused => Text(culture, "Network.Port.Refused"),
        _ => Text(culture, "Network.Port.NoResponse"),
    };

    internal static string TagsText(HostResult host, bool isNew, bool ipChanged, CultureInfo culture)
    {
        var tags = new List<string>();
        if (host.IsSelf) tags.Add(Text(culture, "Network.Tag.Self"));
        if (host.IsGateway) tags.Add(Text(culture, "Network.Tag.Gateway"));
        if (isNew) tags.Add(Text(culture, "Network.Tag.New"));
        if (ipChanged) tags.Add(Text(culture, "Network.Tag.IpChanged"));
        return string.Join(" · ", tags);
    }

    internal static string OutcomeLabel(ScanOutcome outcome, CultureInfo culture) => Text(culture, outcome switch
    {
        ScanOutcome.Completed => "Network.OutcomeLabel.Completed",
        ScanOutcome.Cancelled => "Network.OutcomeLabel.Cancelled",
        ScanOutcome.NetworkChanged => "Network.OutcomeLabel.NetworkChanged",
        ScanOutcome.PartialFailure => "Network.OutcomeLabel.PartialFailure",
        _ => "Network.OutcomeLabel.Failed",
    });

    internal static string Text(CultureInfo culture, string key) =>
        LocalizationService.Resources.GetString(key, culture) ?? key;

    internal static string Format(CultureInfo culture, string key, params object?[] arguments) =>
        string.Format(culture, Text(culture, key), arguments);
}
