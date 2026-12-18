# DNS Hop v2.4.10

WinCore Manager incorporates components adapted from [DNS Hop](https://github.com/center2055/DNS-Hop) by center2055 and contributors under GPL-3.0, revision `edc2ccd6bdf942e2fbddb64b6a1506b219db1e17`. The distribution includes the GPL-3.0 text as `WinCoreManager-LICENSE.txt`.

| Source in `src/DNSHop.App` | WinCore Manager destination | Changes |
| --- | --- | --- |
| `Services/DnsBenchmarkService.cs`, `BuildDnsWireQuestion`, `ParseDnsWireResponse`, `TryReadDnsName` | `DnsWireCodec.cs` | Cryptographic identifier or zero for HTTPS, identity checks, size and record limits, backward pointers and response-path validation. |
| `Services/DnsBenchmarkService.cs`, `QueryDohAsync`, `EstablishDotConnectionAsync`, `QueryDotOnStreamAsync`, `QueryDotOnPooledSessionAsync` | `DnsEncryptedTransport.cs` | Required TLS, explicit addresses, HTTP limits, reuse within a run and reconnection between independent probes. |
| `Services/DnsBenchmarkService.cs`, DNSSEC and NXDOMAIN probes and `IsLikelySinkholeAddress` | `DnsDiagnostics.cs` | Paired controls, inconclusive states and conservative interpretation of filtering. |
| `Services/RecommendationService.cs`, `BuildConclusion` | `DnsRanking.cs` | Grouping by protocol, family and policy, minimum evidence, comparison with current DNS and preference for distinct providers. |
| `Services/ResolverMetadataService.cs`, `Models/ResolverMetadata.cs`, `Models/DnsBenchmarkResult.cs` and `Models/DnsBenchmarkProgress.cs` | `DnsCatalog.cs`, `DnsBenchmarkModels.cs` | Embedded catalog documented against official sources and WinCore Manager progress and result models. |

The adapted files identify their origin in their headers. WinCore Manager compiled the catalog and checked it against provider sources.
