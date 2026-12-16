using System.Net;
using System.Net.Sockets;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Dns;

public sealed class DnsBenchmarkPlanner(DnsCatalog catalog, NetworkAdapterCatalogService adapters)
{
    public const int MaxCandidates = 100;
    public const int MaxQueries = 5_500;
    public const int MaxConcurrency = 24;

    public DnsPlanResult CreatePlan(DnsBenchmarkRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Mode))
            return new(null, [new("InvalidMode")]);

        var (defaultSamples, defaultConcurrency, defaultTimeout, seconds) = request.Mode switch
        {
            DnsBenchmarkMode.Quick => (10, 12, 1500, 60),
            DnsBenchmarkMode.Complete => (30, 16, 2000, 150),
            _ => (30, 12, 2000, 180),
        };
        var requested = request.Samples ?? defaultSamples;
        var concurrency = request.Concurrency ?? defaultConcurrency;
        var timeout = request.TimeoutMs ?? defaultTimeout;
        if (requested is < 10 or > 50 ||
            request.Mode != DnsBenchmarkMode.Custom && requested != defaultSamples ||
            concurrency is < 1 or > MaxConcurrency || timeout is < 500 or > 5000)
        {
            return new(null, [new("InvalidOptions")]);
        }

        var protocols = request.Protocols?.ToHashSet() ?? Enum.GetValues<DnsProtocol>().ToHashSet();
        if (protocols.Count == 0 || protocols.Any(protocol => !Enum.IsDefined(protocol)))
            return new(null, [new("InvalidProtocols")]);

        var snapshot = catalog.GetSnapshot();
        var issues = new List<DnsPlanIssue>();
        var available = ExpandCatalog(snapshot);
        var candidates = new Dictionary<string, DnsCandidate>(StringComparer.Ordinal);

        if (request.IncludeCurrent)
        {
            var interfaces = adapters.GetAdapters();
            var adapter = request.AdapterId is null
                ? NetworkAdapterCatalogService.SelectDefault(interfaces)
                : NetworkAdapterCatalogService.FindById(interfaces, request.AdapterId);
            if (request.AdapterId is not null && adapter is not { IsUp: true })
                issues.Add(new("AdapterUnavailable", request.AdapterId));
            request = request with { AdapterId = adapter?.Id ?? request.AdapterId };
            var baseline = request.Protocols is not null && protocols.Contains(DnsProtocol.Tcp)
                ? protocols.Where(protocol => protocol is DnsProtocol.Udp or DnsProtocol.Tcp).ToArray()
                : [DnsProtocol.Udp];
            foreach (var address in (adapter?.DnsServerAddresses ?? []).Where(address => !IsLegacyIpv6Placeholder(address)))
            {
                foreach (var protocol in baseline)
                {
                    var selection = new DnsEndpointSelection(address.ToString(), protocol, [address.ToString()]);
                    AddSelection(selection, DnsCandidateSource.Current);
                }
            }
        }

        foreach (var selection in request.Custom ?? [])
            AddSelection(selection, DnsCandidateSource.Custom);
        foreach (var selection in request.Controls ?? [])
            AddSelection(selection, DnsCandidateSource.Control);

        var selectedIds = request.CatalogProfileIds?.ToHashSet(StringComparer.Ordinal);
        if (selectedIds is not null)
        {
            foreach (var id in selectedIds.Except(snapshot.Profiles.Select(profile => profile.Id), StringComparer.Ordinal))
                issues.Add(new("UnknownCatalogProfile", id));
        }

        IEnumerable<(DnsCatalogProfile Profile, DnsCandidate Candidate)> selected = available
            .Where(entry => protocols.Contains(entry.Candidate.Protocol));
        if (selectedIds is not null)
        {
            selected = selected.Where(entry => selectedIds.Contains(entry.Profile.Id));
        }
        else if (request.Mode == DnsBenchmarkMode.Quick)
        {
            // Default presets only. Explicit profile choices are never trimmed.
            selected = selected.Where(entry => entry.Profile.AutoSelect && entry.Profile.Quick);
        }
        else if (request.Mode == DnsBenchmarkMode.Complete)
        {
            // Automatic Complete mode excludes regional or opt-in profiles unless explicitly requested.
            selected = selected.Where(entry => entry.Profile.AutoSelect);
        }
        else if (request.Mode == DnsBenchmarkMode.Custom)
        {
            selected = [];
        }

        var automaticPreset = selectedIds is null && request.Mode is DnsBenchmarkMode.Quick or DnsBenchmarkMode.Complete;
        if (automaticPreset)
        {
            // Automatic presets prioritize plain DNS pairs usable in Windows, then encrypted transports.
            foreach (var (_, candidate) in selected.OrderBy(entry => ProtocolPriority(entry.Candidate.Protocol)))
            {
                if (!candidates.ContainsKey(candidate.Key) && candidates.Count >= MaxCandidates) continue;
                Add(candidate);
            }
        }
        else
        {
            foreach (var (_, candidate) in selected)
                Add(candidate);
        }

        var benchmarked = candidates.Values.Count(ShouldMeasure);
        if (benchmarked == 0)
            issues.Add(new("NoBenchmarkCandidates"));
        if (candidates.Count > MaxCandidates)
            issues.Add(new("CandidateLimitExceeded", Limit: MaxCandidates, Actual: candidates.Count));
        if (issues.Count != 0)
            return new(null, issues.AsReadOnly());

        var auxiliary = candidates.Values.Sum(candidate => AuxiliaryQueries(candidate, request.Mode));
        var samples = Math.Min(requested, (MaxQueries - auxiliary) / benchmarked);
        if (samples < 10)
            return new(null, [new("QueryLimitExceeded", Limit: MaxQueries, Actual: auxiliary + benchmarked * requested)]);

        var plan = new DnsBenchmarkPlan(request.Mode, snapshot.Version, request.AdapterId, candidates.Values.ToArray(),
            requested, samples, concurrency, TimeSpan.FromMilliseconds(timeout), TimeSpan.FromSeconds(seconds),
            auxiliary + benchmarked * samples);
        return new(plan, samples == requested ? [] : [new("SamplesAdjusted", Limit: samples, Actual: requested)]);

        void AddSelection(DnsEndpointSelection? selection, DnsCandidateSource source)
        {
            if (selection?.Addresses is not { Count: > 0 } || selection.Addresses.Count > MaxCandidates ||
                string.IsNullOrWhiteSpace(selection.Name) || selection.Name.Length > 160 ||
                selection.Name.Any(char.IsControl))
            {
                issues.Add(new("ExplicitAddressesRequired"));
                return;
            }

            foreach (var address in selection.Addresses)
            {
                if (!TryCreate(selection, address, source, out var candidate))
                {
                    issues.Add(new("InvalidEndpoint", selection.Name));
                    continue;
                }

                var matches = available.Where(entry => entry.Candidate.Key == candidate.Key).Take(2).ToArray();
                if (matches.Length == 1)
                {
                    var profile = matches[0].Profile;
                    candidate = candidate with
                    {
                        Provider = profile.Provider, Filtering = profile.Filtering, DeclaredDnssec = profile.DeclaredDnssec,
                    };
                }
                Add(candidate);
            }
        }

        void Add(DnsCandidate candidate)
        {
            if (candidates.TryGetValue(candidate.Key, out var existing))
            {
                var preferred = candidate.Source == DnsCandidateSource.Catalog ? candidate : existing;
                candidate = preferred with { Source = existing.Source | candidate.Source };
            }
            candidates[candidate.Key] = candidate;
        }
    }

    private static int ProtocolPriority(DnsProtocol protocol) => protocol switch
    {
        DnsProtocol.Udp => 0,
        DnsProtocol.Tcp => 1,
        DnsProtocol.Doh => 2,
        _ => 3,
    };

    internal static bool IsLegacyIpv6Placeholder(IPAddress address) =>
        address.AddressFamily == AddressFamily.InterNetworkV6 &&
        address.GetAddressBytes() is [0xfe, 0xc0, 0, 0, 0, 0, 0xff, 0xff, 0, 0, 0, 0, 0, 0, 0, 1 or 2 or 3];

    internal static bool ShouldMeasure(DnsCandidate candidate) => candidate.Source != DnsCandidateSource.Control;

    internal static int AuxiliaryQueries(DnsCandidate candidate, DnsBenchmarkMode mode) =>
        (ShouldMeasure(candidate) ? 3 : 0) + (mode == DnsBenchmarkMode.Quick ? 3 : 4);

    internal static IReadOnlyList<(DnsCatalogProfile Profile, DnsCandidate Candidate)> ExpandCatalog(DnsCatalogSnapshot catalog)
    {
        var result = new List<(DnsCatalogProfile, DnsCandidate)>();
        foreach (var profile in catalog.Profiles)
        foreach (var protocol in profile.Protocols)
        {
            var addresses = protocol switch
            {
                DnsProtocol.Doh => profile.DohAddresses ?? profile.Addresses,
                DnsProtocol.Dot => profile.DotAddresses ?? profile.Addresses,
                _ => profile.Addresses,
            };
            var selection = new DnsEndpointSelection(profile.Name, protocol, addresses,
                DohUri: protocol == DnsProtocol.Doh ? profile.DohUri : null,
                DotHost: protocol == DnsProtocol.Dot ? profile.DotHost : null);
            foreach (var address in addresses)
            {
                if (!TryCreate(selection, address, DnsCandidateSource.Catalog, out var candidate))
                    throw new System.IO.InvalidDataException($"Invalid catalog profile: {profile.Id}");
                result.Add((profile, candidate with
                {
                    Provider = profile.Provider, Filtering = profile.Filtering, DeclaredDnssec = profile.DeclaredDnssec,
                }));
            }
        }
        return result;
    }

    private static bool TryCreate(DnsEndpointSelection selection, string addressText, DnsCandidateSource source,
        out DnsCandidate candidate)
    {
        candidate = null!;
        if (!Enum.IsDefined(selection.Protocol) || addressText is not { Length: > 0 and <= 64 } ||
            !IPAddress.TryParse(addressText, out var ip))
            return false;
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();

        var octets = ip.GetAddressBytes();
        if (ip.Equals(IPAddress.IPv6Any) || ip.IsIPv6Multicast ||
            ip.AddressFamily == AddressFamily.InterNetwork && (octets[0] == 0 || octets[0] >= 224) ||
            ip.IsIPv6LinkLocal && ip.ScopeId == 0)
            return false;

        var port = selection.Port ?? (selection.Protocol == DnsProtocol.Dot ? 853 : 53);
        string? doh = null;
        string? dot = null;
        switch (selection.Protocol)
        {
            case DnsProtocol.Doh:
                if (selection.DotHost is not null || selection.DohUri is not { Length: > 0 and <= 1024 } raw ||
                    raw.Any(character => char.IsWhiteSpace(character) || char.IsControl(character) ||
                        character is '\\' or '?' or '#' or '@') ||
                    !Uri.TryCreate(raw, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                    uri.UserInfo.Length != 0 || !IsTlsIdentity(uri.IdnHost) ||
                    selection.Port is int explicitPort && explicitPort != uri.Port)
                    return false;
                port = uri.Port;
                doh = uri.GetComponents(UriComponents.HttpRequestUrl, UriFormat.UriEscaped);
                break;
            case DnsProtocol.Dot:
                if (selection.DohUri is not null || !IsTlsIdentity(selection.DotHost))
                    return false;
                dot = selection.DotHost!.ToLowerInvariant();
                break;
            default:
                if (selection.DohUri is not null || selection.DotHost is not null)
                    return false;
                break;
        }
        if (port is < 1 or > 65535)
            return false;

        var address = ip.ToString();
        var key = $"{selection.Protocol}|{address}|{port}|{doh ?? dot}";
        candidate = new(key, selection.Name, null, DnsFiltering.Unknown, null,
            selection.Protocol, ip.AddressFamily, address, port, doh, dot, source);
        return true;
    }

    private static bool IsTlsIdentity(string? host) =>
        host is { Length: > 0 and <= 253 } && host.Contains('.') && !host.EndsWith('.') &&
        Uri.CheckHostName(host) == UriHostNameType.Dns && host.All(character => char.IsAsciiLetterOrDigit(character) ||
            character is '.' or '-') &&
        host.Split('.').All(label => label is { Length: > 0 and <= 63 } && label[0] != '-' && label[^1] != '-');
}
