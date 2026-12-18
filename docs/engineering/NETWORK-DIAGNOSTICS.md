# Network and Internet — current contracts and decisions

Durable decisions consolidated from the historical reports of the Network and Internet module. The code, the versioned catalog and the
tests remain the source of truth for the current behavior.

## Scope and security

- The module brings together the Network Scanner, DNS Benchmark, Network Diagnostics and Driver Information. The current DNS catalog is in
  `src/WinCoreManager/Assets/Network/dns-catalog.json`.
- The Scanner, DNS Benchmark, Network Diagnostics and the network benchmark share mutual exclusion through `NetworkOperationGate`. Operations do
  not start automatically; there is no own external telemetry, packet capture, automatic repair, or change to DNS, DHCP, adapters, routes, firewall
  or drivers.
- Network Diagnostics is read-only and does not perform any network action without an explicit user command. Closing the application cancels
  running operations cooperatively and waits for a safe finish.

## DNS Benchmark

- The catalog is deliberately curated with generic public providers and links for addresses, secure transport and privacy. NextDNS profiles with a
  personal identifier are kept in the custom flow. Historical services without confirmed operation, open feeds and ECS probes are left out. DNS.SB was
  removed from the default execution catalog as a preventive decision: the official terms limit the free service to personal/non-commercial use, and
  the suitability of automated use remained inconclusive. The decision does not claim a prior violation of the terms.
- The planner computes the plan without opening sockets, querying DNS or starting the engine; the engine rechecks the limits in the plan and in
  execution. Limits: 100 candidates after deduplication, 5,500 declared queries, and concurrency of 1 to 24 simultaneous operations, subject to the
  shared gate. The per-attempt deadline can vary from 500 to 5,000 ms. If the budget requires a reduction, `SamplesAdjusted` reports the samples before
  execution; exceeding 100 candidates rejects the entire plan.
- Candidates are normalized by IP, port, protocol and TLS identity; IPv4 mapped to IPv6 is normalized, and duplicate origins are recorded on the same
  candidate. The current DNS comes from the adapter inventory and may enter as a baseline over UDP or, when the protocol is selected, over TCP. The
  measurement uses the Windows routing table and does not prove the output interface or the system's use of DoH.
- The engine does not use the Windows DNS for candidate bootstrap. The URI or hostname provides the TLS identity, and the chosen IPs are the connection
  targets.
- **Transports:** UDP uses a connected socket with the source limited to the chosen IP and port, and flags truncation; TCP uses 16-bit framing, exact reads,
  a persistent session per candidate and reconnection on a later probe; DoT uses `SslStream`, SNI from the supplied identity, hostname validation, chain
  and revocation checks, and TLS 1.2/1.3. DoH uses HTTP with identity validation and media and size limits. There is no internal cache, no automatic retry,
  and no UDP-to-TCP fallback.
- `DnsWireCodec` validates size, ID, QR, OPCODE, the exact question, QNAME, QTYPE, QCLASS, truncation, counters, RCODE and EDNS; it limits the response to 256
  records, 255 octets per name and 16 hops of compression for earlier labels; it validates interpreted formats and treats unknown RDATA as limited opaque data.
  The measured A/AAAA and NS records belong to the queried name or to the target of a valid CNAME chain.
- The wire components and classic handlers were adapted from DnsClient.NET 1.8.0 (the package selects the .NET 8 asset in the .NET 10 build, with no new
  transitive dependencies); attributions and source commits are listed in the third-party notices.
- **Performance and ranking:** Fast mode measures a curated set of providers (including Cloudflare, Google Public DNS and Quad9 Secure, expanded in a later
  refinement); the interface and the export declare which providers were actually measured, because Fast mode does not evaluate the whole catalog. The
  verified catalog and advanced mode prioritize groups with a tested pair. Performance queries use warmed positive questions, varied positive names and `.com`
  NS records, with the same question per round for all candidates; remote caching remains unknown. An expected NXDOMAIN is a diagnostic success; negative
  responses to positive queries are excluded from the successful resolution latency.
- The recommendation requires a complete measured series, evidence in all categories, at least eight valid samples, 70% of the planned samples when that is
  greater, reliability of at least 90%, and no failed anomaly. Reliability uses the same denominator as the displayed rate, including suspected filtering; a real
  rate of 70% is ineligible. The ranking groups by protocol, IP family and policy category; it compares reliability, median, jitter, P95, diagnostics and identity
  as a tie-breaker. The numeric classification is restricted to the selected group with a known policy and at least two eligible candidates. The comparison with
  the current DNS uses the same protocol and family, and shows a delta only with sufficient evidence on both; the secondary is a distinct address with a known
  policy, preferring another provider, and equivalent policies may use different lists.
- The recommendation section guides manual configuration of IPv4/IPv6 pairs, with both eligible addresses on UDP/53, considering the worst reliability and the
  median of the preferred one; the policy without filtering has priority for general use; an official partner without measurement appears as documented and has
  no copy button. There are no buttons to apply or revert DNS.
- The DNS history is local, is written only by explicit action, is sanitized and limited; the CSV/TXT export uses UTF-8 with BOM, invariant numbers and
  protection against formula injection.

## Network Scanner

- The initial view shows confirmed devices and neighbors with cache evidence; the number of addresses tested appears separately, and the filters give access
  to the full list and to the ones without a response.
- Discovery uses native ARP/NDP confirmation; the legacy API is used only when the modern one is unavailable and with an explicit IPv4 source. ICMP confirmation
  may use a MAC address already present in the initial table; the local address uses the adapter; old, permanent or pending entries are inconclusive without
  current confirmation.
- The IPv4 comparison uses network byte order, and the interface index is handled per family; discovery, cache and link-local scope use the family's index. TCP
  uses the adapter's source; managed ICMP is accepted when the queried route uses the selected source and remains subject to Windows route selection.
- Name resolution adds PTR to the Windows cache with `DNS_QUERY_NO_WIRE_QUERY`, and IPv6 mDNS on the adapter; IPv4 mDNS and NetBIOS share a nominal 250 ms window.
  NetBIOS validates the source and a random transaction; mDNS validates the port, IP and PTR; parsers limit pointers to 16 hops. The assigned name is a local
  observation subject to stale records and names announced by the devices.
- Cancellation prevents new probes; native ARP/NDP calls already started may exceed the window because they are synchronous. Wi-Fi client isolation, firewalls,
  unavailable cache and devices that do not advertise a name limit identification. IPv6 uses known neighbors, adapter addresses, gateways and individual local
  targets approved by the planner.
- The local IEEE OUI base has 52,480 prefixes in 549,883 bytes and applies the longest prefix (MA-S, MA-M, MA-L); a locally administered or multicast MAC has no
  manufacturer; the result is the organization that holds the prefix and may differ from the device's brand. The provenance and attribution are in
  `distribution/Licencas/NOTICE-IEEE-OUI.md`; no external executables are embedded.

## Network Diagnostics and speed test

- Connection information: name, description, manufacturer from a read-only Registry query, type, state, IPv4/IPv6, gateway, DNS per family, DHCP/static,
  negotiated receive/transmit speed, errors/discards and the available Wi-Fi data. The negotiated link speed is distinct from the speed measured on the internet.
- Connectivity: independent checks of the adapter, IP configuration, gateway, IPv4, IPv6, DNS resolution through the current configuration, and external HTTPS
  (`https://www.google.com/generate_204`). Temporary monitoring in 30 s, 60 s and 5 min windows; traceroute with approximate TTL on a monotonic clock for
  identified routers, old values without a trusted origin are unavailable, and there may be a hop without a response before the destination. The interpretive
  summary section was removed in refinement 07B; the objective information remains.
- Local history and export in localized CSV/TXT, UTF-8 with BOM, invariant numbers, protection against formula injection, and sections for connection,
  connectivity, monitoring, traceroute, speed and applicable conclusions.
- **Speed test:** the native Cloudflare and LibreSpeed engines were removed from the distributed product in Step 06D, and the historical notices and licenses remain
  recorded in `LICENSING.md` and `THIRD-PARTY-NOTICES.md`. The public Network Diagnostics interface exposes only four fixed external links (Cloudflare, LibreSpeed,
  Fast.com and Speedtest by Ookla, with the `/pt` path in the Portuguese locale), opened exclusively by explicit action in the default browser. Validation accepts
  only HTTPS, the default port, no credentials, query or fragment, with exact hosts and paths.
- The integrated Diagnostics route that would reuse `NetworkBenchmark`, the history and the gate remains conditional on the owner's authorization to use Cloudflare's
  public infrastructure, and is not exposed by default. The Benchmark module keeps its own network test separately for `https://speed.cloudflare.com/`, with a
  generic User-Agent, zero-filled upload, an initial ramp and a 200 MB limit per direction; its availability and authorization are handled within the Benchmark itself.
