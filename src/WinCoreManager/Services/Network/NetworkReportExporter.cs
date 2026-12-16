using System.Globalization;
using System.IO;
using System.Text;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network.Dns;

namespace WinCoreManager.Services.Network;

internal static partial class NetworkReportExporter
{
    private static readonly UTF8Encoding Utf8Bom = new(encoderShouldEmitUTF8Identifier: true);
    private const string SeparatorLine = "=====================================";

    internal static string SuggestedCsvName(DateTime at) => $"WinCore-Rede-{at:yyyy-MM-dd-HHmmss}.csv";
    internal static string SuggestedTxtName(DateTime at) => $"WinCore-Rede-{at:yyyy-MM-dd-HHmmss}.txt";
    internal static string SuggestedDnsCsvName(DateTime at) => $"WinCore-DNS-{at:yyyy-MM-dd-HHmmss}.csv";
    internal static string SuggestedDnsTxtName(DateTime at) => $"WinCore-DNS-{at:yyyy-MM-dd-HHmmss}.txt";

    internal static Task WriteCsvAsync(string path, IReadOnlyList<HostResult> hosts, CultureInfo culture) =>
        File.WriteAllTextAsync(path, BuildCsv(hosts, culture), Utf8Bom);

    internal static Task WriteTxtAsync(string path, NetworkScanRun run, IReadOnlyList<HostResult> hosts,
        CultureInfo culture, DateTimeOffset exportedAt) =>
        File.WriteAllTextAsync(path, BuildTxt(run, hosts, culture, exportedAt), Utf8Bom);

    internal static Task WriteDnsCsvAsync(string path, DnsBenchmarkResult result, string? adapterName, CultureInfo culture) =>
        File.WriteAllTextAsync(path, BuildDnsCsv(result, adapterName, culture), Utf8Bom);

    internal static Task WriteDnsTxtAsync(string path, DnsBenchmarkResult result, string? adapterName,
        CultureInfo culture, DateTimeOffset exportedAt) =>
        File.WriteAllTextAsync(path, BuildDnsTxt(result, adapterName, culture, exportedAt), Utf8Bom);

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

    internal static string BuildDnsCsv(DnsBenchmarkResult result, string? adapterName, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(result);
        var ranks = BuildRankLookup(result);
        var roles = BuildRoleLookup(result, culture);
        string[] headers =
        [
            Text(culture, "Network.Dns.Column.Rank"),
            Text(culture, "Network.Dns.Export.ColRecommendation"),
            Text(culture, "Network.Dns.Column.Provider"),
            Text(culture, "Network.Dns.Export.ColName"),
            Text(culture, "Network.Dns.Column.Address"),
            Text(culture, "Network.Dns.Export.ColPort"),
            Text(culture, "Network.Dns.Column.Protocol"),
            Text(culture, "Network.Dns.Column.Family"),
            Text(culture, "Network.Dns.Column.Filtering"),
            Text(culture, "Network.Dns.Column.Endpoint"),
            Text(culture, "Network.Dns.Column.Source"),
            Text(culture, "Network.Dns.Column.State"),
            Text(culture, "Network.Dns.Column.ValidSamples"),
            Text(culture, "Network.Dns.Export.ColPlannedSamples"),
            Text(culture, "Network.Dns.Column.SuccessRate"),
            Text(culture, "Network.Dns.Column.MinMs"),
            Text(culture, "Network.Dns.Column.MedianMs"),
            Text(culture, "Network.Dns.Column.MeanMs"),
            Text(culture, "Network.Dns.Column.P95Ms"),
            Text(culture, "Network.Dns.Column.MaxMs"),
            Text(culture, "Network.Dns.Column.JitterMs"),
            Text(culture, "Network.Dns.Column.StdDevMs"),
            Text(culture, "Network.Dns.Category.Cached"),
            Text(culture, "Network.Dns.Category.Uncached"),
            Text(culture, "Network.Dns.Category.DotCom"),
            Text(culture, "Network.Dns.Column.Timeouts"),
            Text(culture, "Network.Dns.Column.Failures"),
            Text(culture, "Network.Dns.Column.Filtered"),
            Text(culture, "Network.Dns.Column.Omitted"),
            Text(culture, "Network.Dns.Export.ColInterrupted"),
            Text(culture, "Network.Dns.Column.Dnssec"),
            Text(culture, "Network.Dns.Column.NxDomain"),
            Text(culture, "Network.Dns.Column.Connectivity"),
            Text(culture, "Network.Dns.Column.HandshakeMs"),
            Text(culture, "Network.Dns.Column.Reconnects"),
            Text(culture, "Network.Dns.Export.ColMode"),
            Text(culture, "Network.Dns.Export.ColAdapter"),
        ];

        var builder = new StringBuilder().AppendLine(string.Join(',', headers.Select(CsvCell)));
        foreach (var item in result.Candidates)
        {
            var c = item.Candidate;
            var s = item.Overall;
            item.ByCategory.TryGetValue(DnsCategory.Cached, out var cached);
            item.ByCategory.TryGetValue(DnsCategory.UncachedApproximation, out var uncached);
            item.ByCategory.TryGetValue(DnsCategory.DotCom, out var dotCom);
            var rankText = ranks.TryGetValue(c.Key, out var rank) ? rank.ToString(CultureInfo.InvariantCulture) : string.Empty;
            var roleText = roles.TryGetValue(c.Key, out var role) ? role : string.Empty;
            var row = new[]
            {
                rankText,
                roleText,
                TextSanitizer.Clean(c.Provider ?? c.Name, 100),
                TextSanitizer.Clean(c.Name, 160),
                c.Address,
                c.Port.ToString(CultureInfo.InvariantCulture),
                DnsTextFormatter.ProtocolText(c.Protocol),
                DnsTextFormatter.FamilyText(c.Family, culture),
                DnsTextFormatter.FilteringText(c.Filtering, culture),
                c.DohUri ?? c.DotHost ?? string.Empty,
                DnsTextFormatter.SourceText(c.Source, culture),
                DnsTextFormatter.CandidateStateText(item.State, culture),
                s.ValidSamples.ToString(CultureInfo.InvariantCulture),
                result.Plan.SamplesPerCandidate.ToString(CultureInfo.InvariantCulture),
                s.SuccessRate is { } rate ? (rate * 100.0).ToString("0.0", CultureInfo.InvariantCulture) : string.Empty,
                CsvMs(s.MinMs),
                CsvMs(s.MedianMs),
                CsvMs(s.MeanMs),
                CsvMs(s.P95Ms),
                CsvMs(s.MaxMs),
                CsvMs(s.JitterMs),
                CsvMs(s.StandardDeviationMs),
                CsvMs(cached?.MedianMs),
                CsvMs(uncached?.MedianMs),
                CsvMs(dotCom?.MedianMs),
                s.Timeouts.ToString(CultureInfo.InvariantCulture),
                s.Failures.ToString(CultureInfo.InvariantCulture),
                s.SuspectedFiltered.ToString(CultureInfo.InvariantCulture),
                item.Queries.Omitted.ToString(CultureInfo.InvariantCulture),
                item.Queries.Interrupted.ToString(CultureInfo.InvariantCulture),
                DnsTextFormatter.DiagnosisText(item.Dnssec, culture),
                DnsTextFormatter.DiagnosisText(item.NxDomain, culture),
                DnsTextFormatter.DiagnosisText(item.Connectivity, culture),
                CsvMs(item.Connections.InitialHandshakeMs),
                item.Connections.Reconnects.ToString(CultureInfo.InvariantCulture),
                DnsTextFormatter.ModeText(result.Plan.Mode, culture),
                TextSanitizer.Clean(adapterName ?? result.Plan.AdapterId ?? string.Empty, 200),
            };
            builder.AppendLine(string.Join(',', row.Select(CsvCell)));
        }
        return builder.ToString();
    }

    internal static string BuildDnsTxt(DnsBenchmarkResult result, string? adapterName, CultureInfo culture, DateTimeOffset exportedAt)
    {
        ArgumentNullException.ThrowIfNull(result);
        var text = new StringBuilder();
        var plan = result.Plan;
        var ranks = BuildRankLookup(result);

        text.AppendLine(Text(culture, "Network.Dns.Export.ReportTitle"));
        text.AppendLine(SeparatorLine);
        text.AppendLine();
        text.AppendLine(Format(culture, "Network.Export.Date", exportedAt.ToLocalTime().ToString("g", culture)));
        text.AppendLine($"{Text(culture, "Network.Dns.Config.Mode")}: {DnsTextFormatter.ModeText(plan.Mode, culture)}");
        if (plan.Mode == DnsBenchmarkMode.Quick)
        {
            var quickProviders = result.Candidates
                .Where(candidate => candidate.Overall.Executed > 0)
                .Select(candidate => candidate.Candidate)
                .Where(candidate => candidate.Source.HasFlag(DnsCandidateSource.Catalog))
                .Select(candidate => candidate.Provider ?? candidate.Name)
                .Where(provider => !string.IsNullOrWhiteSpace(provider))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(provider => provider, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
            if (quickProviders.Length > 0)
                text.AppendLine(Format(culture, "Network.Dns.Scope.QuickResult", string.Join(", ", quickProviders)));
        }
        text.AppendLine($"{Text(culture, "Network.Dns.Export.State")}: {DnsTextFormatter.BenchmarkStateText(result.State, culture)}");
        if (!string.IsNullOrWhiteSpace(result.Reason))
            text.AppendLine($"{Text(culture, "Network.Dns.Export.Reason")}: {DnsTextFormatter.ResultReasonText(result.Reason, culture)}");
        if (!string.IsNullOrWhiteSpace(adapterName))
            text.AppendLine($"{Text(culture, "Network.Dns.Config.AdapterRef")}: {TextSanitizer.Clean(adapterName, 200)}");
        var protocols = string.Join(", ", plan.Candidates.Select(c => DnsTextFormatter.ProtocolText(c.Protocol)).Distinct());
        var families = string.Join(", ", plan.Candidates.Select(c => DnsTextFormatter.FamilyText(c.Family, culture)).Distinct());
        text.AppendLine($"{Text(culture, "Network.Dns.Config.Protocols")}: {protocols}");
        text.AppendLine($"{Text(culture, "Network.Dns.Export.Families")}: {families}");
        text.AppendLine($"{Text(culture, "Network.Dns.Export.Samples")}: {plan.SamplesPerCandidate} ({Text(culture, "Network.Dns.Export.Requested")}: {plan.RequestedSamples})");
        text.AppendLine($"{Text(culture, "Network.Dns.Export.Queries")}: {result.Queries.Finalized}/{result.Queries.Planned} ({Text(culture, "Network.Dns.Column.Omitted")}: {result.Queries.Omitted}, {Text(culture, "Network.Dns.Export.ColInterrupted")}: {result.Queries.Interrupted})");
        text.AppendLine($"{Text(culture, "Network.Dns.Export.Duration")}: {result.Elapsed.TotalSeconds.ToString("0.0", culture)} s");
        text.AppendLine();

        text.AppendLine(SeparatorLine);
        text.AppendLine(Text(culture, "Network.Dns.Export.MethodologyHeading"));
        text.AppendLine(SeparatorLine);
        text.AppendLine(Text(culture, "Network.Dns.Export.MethodologyBody"));
        text.AppendLine(Text(culture, "Network.Dns.Adapter.RouteNote"));
        text.AppendLine(Text(culture, "Network.Dns.Recommend.ManualOnlyNote"));
        text.AppendLine();

        text.AppendLine(SeparatorLine);
        text.AppendLine(Text(culture, "Network.Dns.Export.RecommendationsHeading"));
        text.AppendLine(SeparatorLine);
        if (result.Ranking.Count == 0)
        {
            text.AppendLine(Text(culture, "Network.Dns.Recommend.NoneAvailable"));
        }
        else
        {
            foreach (var group in result.Ranking)
            {
                text.AppendLine($"[{DnsTextFormatter.FormatGroupTitle(group.Protocol, group.Family, group.Filtering, culture)}]");
                if (group.Recommendation is not { } rec)
                {
                    text.AppendLine($"  {Text(culture, "Network.Dns.Recommend.NoneAvailable")}");
                    continue;
                }
                text.AppendLine($"  {Text(culture, "Network.Dns.Recommend.Primary")}: {rec.Primary.Name} — {DnsTextFormatter.FormatEndpoint(rec.Primary)}");
                if (rec.Secondary is { } sec)
                    text.AppendLine($"  {Text(culture, "Network.Dns.Recommend.Secondary")}: {sec.Name} — {DnsTextFormatter.FormatEndpoint(sec)}");
                text.AppendLine($"  {Text(culture, "Network.Dns.Recommend.ReasonLabel")}: {DnsTextFormatter.RecommendationReasonText(rec.ReasonCode, culture)}");
                foreach (var comp in rec.CurrentComparisons)
                {
                    var delta = comp.DifferenceMs is { } d
                        ? (d >= 0 ? $"+{d.ToString("0.0", culture)} ms" : $"{d.ToString("0.0", culture)} ms")
                        : Text(culture, "Network.Dns.Unavailable");
                    text.AppendLine($"  {Text(culture, "Network.Dns.Recommend.VsCurrent")} ({comp.Current.Address}): {DnsTextFormatter.FormatLatency(comp.CurrentMedianMs, culture)} | Delta: {delta}");
                }
                foreach (var limit in rec.Limitations)
                    text.AppendLine($"  - {DnsTextFormatter.LimitationText(limit, culture)}");
            }
        }
        text.AppendLine();

        text.AppendLine(SeparatorLine);
        text.AppendLine(Text(culture, "Network.Dns.Export.CandidatesHeading"));
        text.AppendLine(SeparatorLine);
        foreach (var item in result.Candidates)
        {
            var c = item.Candidate;
            var s = item.Overall;
            var rankDisplay = ranks.TryGetValue(c.Key, out var r) ? $"#{r}" : "—";
            text.AppendLine($"{rankDisplay} | {TextSanitizer.Clean(c.Name, 160)} ({DnsTextFormatter.ProtocolText(c.Protocol)} / {DnsTextFormatter.FamilyText(c.Family, culture)} / {DnsTextFormatter.FilteringText(c.Filtering, culture)})");
            text.AppendLine($"  {Text(culture, "Network.Dns.Column.Address")}: {DnsTextFormatter.FormatEndpoint(c)} | {Text(culture, "Network.Dns.Column.Source")}: {DnsTextFormatter.SourceText(c.Source, culture)} | {Text(culture, "Network.Dns.Column.State")}: {DnsTextFormatter.CandidateStateText(item.State, culture)}");
            text.AppendLine($"  {Text(culture, "Network.Dns.Column.MedianMs")}: {DnsTextFormatter.FormatLatency(s.MedianMs, culture)} | {Text(culture, "Network.Dns.Column.MinMs")}: {DnsTextFormatter.FormatLatency(s.MinMs, culture)} | {Text(culture, "Network.Dns.Column.MaxMs")}: {DnsTextFormatter.FormatLatency(s.MaxMs, culture)} | {Text(culture, "Network.Dns.Column.P95Ms")}: {DnsTextFormatter.FormatLatency(s.P95Ms, culture)}");
            text.AppendLine($"  {Text(culture, "Network.Dns.Column.MeanMs")}: {DnsTextFormatter.FormatLatency(s.MeanMs, culture)} | {Text(culture, "Network.Dns.Column.JitterMs")}: {DnsTextFormatter.FormatLatency(s.JitterMs, culture)} | {Text(culture, "Network.Dns.Column.StdDevMs")}: {DnsTextFormatter.FormatLatency(s.StandardDeviationMs, culture)}");
            text.AppendLine($"  {Text(culture, "Network.Dns.Column.SuccessRate")}: {DnsTextFormatter.FormatRate(s.SuccessRate, culture)} ({s.ValidSamples}/{plan.SamplesPerCandidate}) | {Text(culture, "Network.Dns.Column.Timeouts")}: {s.Timeouts} | {Text(culture, "Network.Dns.Column.Failures")}: {s.Failures} | {Text(culture, "Network.Dns.Column.Filtered")}: {s.SuspectedFiltered}");
            text.AppendLine($"  {Text(culture, "Network.Dns.Column.Dnssec")}: {DnsTextFormatter.DiagnosisText(item.Dnssec, culture)} | {Text(culture, "Network.Dns.Column.NxDomain")}: {DnsTextFormatter.DiagnosisText(item.NxDomain, culture)} | {Text(culture, "Network.Dns.Column.Connectivity")}: {DnsTextFormatter.DiagnosisText(item.Connectivity, culture)}");
            if (item.Connections.InitialHandshakeMs.HasValue || item.Connections.Reconnects > 0)
                text.AppendLine($"  {Text(culture, "Network.Dns.Column.HandshakeMs")}: {DnsTextFormatter.FormatLatency(item.Connections.InitialHandshakeMs, culture)} | {Text(culture, "Network.Dns.Column.Reconnects")}: {item.Connections.Reconnects}");
            text.AppendLine();
        }
        return text.ToString();
    }

    private static string CsvMs(double? value) =>
        value is { } ms && double.IsFinite(ms) ? ms.ToString("0.0", CultureInfo.InvariantCulture) : string.Empty;

    private static Dictionary<string, int> BuildRankLookup(DnsBenchmarkResult result)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var group in result.Ranking)
        {
            var comparable = DnsRanking.NumberedCandidates(group, result.Plan.SamplesPerCandidate);
            for (var i = 0; i < comparable.Count; i++)
                map[comparable[i].Candidate.Key] = i + 1;
        }
        return map;
    }

    private static Dictionary<string, string> BuildRoleLookup(DnsBenchmarkResult result, CultureInfo culture)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in result.Ranking)
        {
            if (group.Recommendation is not { } rec) continue;
            map[rec.Primary.Key] = Text(culture, "Network.Dns.Recommend.Primary");
            if (rec.Secondary is { } sec && !map.ContainsKey(sec.Key))
                map[sec.Key] = Text(culture, "Network.Dns.Recommend.Secondary");
        }
        return map;
    }
}
