# DNS Hop v2.4.10

WinCore Manager incorpora componentes adaptados de [DNS Hop](https://github.com/center2055/DNS-Hop), de center2055 e colaboradores, sob GPL-3.0. Origem `edc2ccd6bdf942e2fbddb64b6a1506b219db1e17`. O texto da GPL-3.0 acompanha o WinCore Manager como `WinCoreManager-LICENSE.txt` na distribuição.

| Origem em `src/DNSHop.App` | Destino no WinCore Manager | Modificações |
| --- | --- | --- |
| `Services/DnsBenchmarkService.cs`, `BuildDnsWireQuestion`, `ParseDnsWireResponse`, `TryReadDnsName` | `DnsWireCodec.cs` | Identificador criptográfico ou zero para HTTPS, validação de identidade, limites de tamanho e registros, ponteiros para trás e validação do caminho de respostas. |
| `Services/DnsBenchmarkService.cs`, `QueryDohAsync`, `EstablishDotConnectionAsync`, `QueryDotOnStreamAsync`, `QueryDotOnPooledSessionAsync` | `DnsEncryptedTransport.cs` | TLS obrigatório, endereços explícitos, limites HTTP, reuso dentro da execução e reconexão entre sondas independentes. |
| `Services/DnsBenchmarkService.cs`, sondas DNSSEC, NXDOMAIN e `IsLikelySinkholeAddress` | `DnsDiagnostics.cs` | Controles pareados, estados inconclusivos e interpretação conservadora da filtragem. |
| `Services/RecommendationService.cs`, `BuildConclusion` | `DnsRanking.cs` | Agrupamento por protocolo, família e política, evidência mínima, comparação com DNS atual e preferência por provedores distintos. |
| `Services/ResolverMetadataService.cs`, `Models/ResolverMetadata.cs`, `Models/DnsBenchmarkResult.cs` e `Models/DnsBenchmarkProgress.cs` | `DnsCatalog.cs`, `DnsBenchmarkModels.cs` | Catálogo incorporado documentado com fontes oficiais e modelos próprios de progresso e resultado. |

Os arquivos adaptados identificam a origem nos cabeçalhos. O catálogo foi conferido nas fontes dos provedores e usa composição própria.
