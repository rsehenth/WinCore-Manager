# Benchmark DNS do WinCore Manager

## Etapa 03

O motor roda no módulo Rede e Internet com .NET 10. O worktree `D:\Testes\Worktrees\WinCoreManager\network-internet` começou limpo em `af57417ad78b505d2d51cf615b8c297406d59fb3`, na branch `feature/network-internet`. A base `v1.0.2` e a branch `main` apontavam para `eeb2c440b378e5947fbf837e784885cbe1bdfc2f`. A etapa implementa o serviço, o planejamento, o catálogo e os contratos para WPF. A apresentação fica para a Etapa 04 e a coordenação com o benchmark geral para a Etapa 05.

## Catálogo e disponibilidade

O [catálogo v1](../src/WinCoreManager/Assets/Network/dns-catalog.json) está incorporado ao assembly. A revisão de 15 de dezembro de 2026 conferiu as famílias, as variantes, os protocolos e as identidades TLS nas fontes oficiais. Cada perfil registra suas fontes de endpoint, privacidade e DNSSEC. `DeclaredDnssec = null` indica declaração específica sem confirmação documental. O aplicativo não infere práticas de retenção.

| Provedor | Perfis incluídos | Fontes oficiais |
| --- | --- | --- |
| Cloudflare | Sem filtro, segurança e família | [Endpoints, endereços e filtros](https://developers.cloudflare.com/1.1.1.1/infrastructure/network-operators/), [privacidade](https://developers.cloudflare.com/1.1.1.1/privacy/public-dns-resolver/) |
| Google | Google Public DNS · sem filtro | [IPv4 e IPv6](https://developers.google.com/speed/public-dns/docs/using), [transporte seguro](https://developers.google.com/speed/public-dns/docs/secure-transports), [privacidade](https://developers.google.com/speed/public-dns/privacy) |
| Quad9 | Segurança sem ECS e variante sem bloqueio de malware | [Endereços e variantes](https://quad9.net/service/service-addresses-and-features/), [adoção de DNSSEC em todas as variantes](https://quad9.net/news/blog/quad9-enables-dnssec-on-all-service-endpoints/), [privacidade](https://quad9.net/privacy/policy/) |
| Cisco | OpenDNS padrão em UDP/TCP | [Endereços](https://www.cisco.com/c/en/us/td/docs/security/firepower/70/fdm/fptd-fdm-config-guide-700/fptd-fdm-get-started.html), [privacidade](https://www.cisco.com/site/us/en/about/legal/privacy.html) |
| AdGuard | Default · anúncios e rastreadores | [Endereços e identidades](https://adguard-dns.io/en/public-dns.html), [privacidade](https://adguard-dns.io/en/privacy.html) |
| CleanBrowsing | Security · UDP/TCP nas duas famílias e DoT IPv4 | [Filtros e endpoints](https://cleanbrowsing.org/filters), [DNSSEC](https://cleanbrowsing.org/how-it-works), [privacidade](https://cleanbrowsing.org/privacy) |
| Control D | p0 · sem filtro | [Resolvedores públicos e política](https://docs.controld.com/docs/free-dns), [DNSSEC](https://controld.com/blog/post-quantum-dnssec/) |
| DNS4EU | Protective · par de endereços secundários publicado | [Endpoints e público na Europa](https://joindns4.eu/for-public), [status](https://status.joindns4.eu/), [política do resolvedor](https://legal-documents-dns4eu.s3.fr-par.scw.cloud/DNS4EU-Public-DNS-Resolver-policy-2025.pdf) |
| DNS.SB | DoT público · sem filtro de categoria declarado | [Endereços, identidade e DNSSEC](https://dns.sb/dot/), [privacidade](https://dns.sb/privacy/), [termos de uso pessoal e não comercial](https://dns.sb/tos/) |

| Protocolo | IPv4 | IPv6 | Total |
| --- | ---: | ---: | ---: |
| UDP | 13 | 11 | 24 |
| TCP | 13 | 11 | 24 |
| DoH | 10 | 9 | 19 |
| DoT | 13 | 10 | 23 |
| Total | 49 | 41 | 90 |

Os IPs específicos dos hostnames criptografados de Cloudflare padrão, AdGuard e Control D vieram dos registros A/AAAA dos nomes oficiais na data da revisão. Esses registros podem mudar. Os domínios TLS permanecem independentes do IP usado na conexão. A variante Protective do DNS4EU usa os endereços secundários oficiais. A combinação primária IPv4 apresentou timeouts HTTPS e TLS no host de validação. O IPv4 secundário respondeu em UDP, TCP, DoH e DoT. O serviço é voltado para pessoas na Europa e o resultado observado não determina disponibilidade em outras redes.

O catálogo mantém os serviços com variantes públicas genéricas. Perfis NextDNS com identificador pessoal ficam no fluxo personalizado. DNS0.EU e serviços históricos sem operação confirmada ficam fora. Entradas de feeds de resolvedores abertos e sondas ECS ficam fora. O conjunto é deliberadamente curado. A disponibilidade em execução vem do precheck e das sondas locais.

## Planejamento e execução

`DnsBenchmarkPlanner.CreatePlan(DnsBenchmarkRequest)` calcula o plano sem abrir sockets, fazer consultas DNS ou iniciar o motor. A leitura dos resolvedores atuais usa `NetworkAdapterCatalogService` e `AdapterInfo.DnsServerAddresses`. Com seleção de adaptador e `IncludeCurrent`, inclui a linha de base por IP no modo UDP, e TCP pode ser incluído pela seleção explícita de protocolos. Quando só TCP é selecionado o DNS atual é medido em TCP. Os endereços são os informados pelo Windows para o adaptador. A medição usa a tabela de rotas do Windows e não comprova por qual interface o tráfego saiu nem se aplicativos usam DoH no sistema.

Cada candidato é a combinação normalizada de IP, porta, protocolo e identidade TLS quando aplicável. IPv4 mapeado em IPv6 é normalizado. Se catálogo, DNS atual, seleção personalizada ou controle auxiliar coincidirem, executa-se uma sequência única com todas as origens registradas em `DnsCandidate.Source`. O catálogo tem seleção por IDs de perfis com filtro de protocolos. Cada seleção personalizada ou controle leva uma lista explícita de IPs. Para um hostname com vários endereços, a interface deve exibir os endereços pretendidos e passar somente os escolhidos, incluindo as duas famílias se forem selecionadas. O catálogo já traz essa expansão. O motor não consulta o DNS do Windows para bootstrap. A URI ou o hostname fornece a identidade TLS, e os IPs escolhidos são os destinos de conexão. Nenhuma consulta auxiliar de bootstrap foi planejada.

| Perfil | Amostras medidas | Auxiliares por candidato medido | Concorrência padrão | Timeout padrão | Prazo global |
| --- | ---: | ---: | ---: | ---: | ---: |
| Rápido | 10 | 6 | 12 | 1.500 ms | 60 s |
| Completo | 30 | 7 | 16 | 2.000 ms | 150 s |
| Personalizado | 10 a 50 | 7 | 12 | 2.000 ms | 180 s |

O rápido padrão oferece 16 entradas de catálogo mais os DNS atuais distintos. O completo oferece o catálogo, o DNS atual e as entradas escolhidas que couberem no limite. Controles exclusivos executam as três ou quatro sondas diagnósticas e entram nos dois orçamentos. O prazo por tentativa pode variar de 500 a 5.000 ms e a concorrência de 1 a 24, subordinada ao `NetworkSocketGate` compartilhado. O motor verifica novamente os tetos de 100 candidatos e 5.500 consultas declaradas no plano. Exceder 100 rejeita o plano inteiro. Se o orçamento de 5.500 exigir redução de amostras, `SamplesAdjusted` informa os valores antes de executar. Por exemplo, 100 candidatos personalizados com 50 amostras pedidas recebem 48 amostras e sete auxiliares por candidato, totalizando exatamente 5.500.

`NetworkOperationGate` exclui o Scanner. O motor cede o gate após cancelar e drenar operações ativas e liberar as sessões. O limite compartilhado conta operações de E/S simultâneas. Conexões ociosas podem permanecer abertas por candidato para reaproveitamento durante o benchmark. A mudança de rede, o fechamento do aplicativo ou o prazo global interrompem a execução. O cancelamento do usuário retorna `Cancelled`. Fail-fast omite o restante de um candidato após seis falhas de transporte, timeout ou validação consecutivas. Slot omitido ou interrompido fica fora das estatísticas de falha observada. Uma conexão recusada finaliza uma tentativa com falha, mas não incrementa `Dispatched`.

## Transportes e validação

- UDP usa um socket conectado por consulta com origem limitada ao IP e à porta escolhidos. A resposta truncada fica explícita. O transporte TCP faz framing de 16 bits, leitura exata, sessão persistente por candidato e reconexão numa sonda posterior quando necessário. Ambos empregam os componentes de wire do DnsClient.NET 1.8.0 e handlers adaptados da revisão correspondente.
- DoH usa POST com `application/dns-message`, HTTP/2 com preferência sobre HTTP/1.1, conexões geridas por `SocketsHttpHandler`, TLS 1.2/1.3 e validação de cadeia, revogação e hostname. Aceita HTTP 200 e o tipo de conteúdo esperado. Redirecionamento, cookie e proxy estão desativados. O corpo é limitado a 65.535 bytes e cada sonda serializa o POST uma vez. Um proxy obrigatório pode impedir a medição do endpoint.
- DoT usa `SslStream`, SNI da identidade fornecida, validação de hostname da plataforma, cadeia, revogação e TLS 1.2/1.3. O framing e o reuso seguem o caminho persistente de DNS sobre TCP. Quedas de sessão ficam registradas e uma sonda encerrada com falha permanece com essa falha.
- `DnsWireCodec` verifica tamanho, ID, QR, OPCODE, pergunta exata, QNAME, QTYPE, QCLASS, truncamento, contadores e RCODE, incluindo a extensão EDNS. Limita a 256 registros, 255 octetos por nome e 16 saltos de compressão que apontam para rótulos anteriores. Valida os formatos de dados interpretados e trata RDATA de tipos desconhecidos como dados opacos de comprimento limitado. A/AAAA e NS medidos pertencem ao nome consultado ou ao alvo de uma cadeia CNAME válida.
- A revogação online do Schannel pode consultar serviços da autoridade certificadora por conta da plataforma. Essas operações de validação ficam no custo de estabelecimento, fora das sondas de benchmark. Autoridades privadas usadas nos testes são confiáveis somente na política TLS dos clientes da fixture. O sistema mantém seu repositório de autoridades de confiança.

Referências de transporte e formatos. [RFC 1035](https://www.rfc-editor.org/info/rfc1035/), [RFC 7858](https://www.rfc-editor.org/info/rfc7858/), [RFC 8484](https://www.rfc-editor.org/info/rfc8484/).

## Sondas, estatísticas e recomendações

O precheck consulta `example.org`. O aquecimento consulta `microsoft.com` e `wikipedia.org`. As rodadas medidas intercalam candidatos em ordem embaralhada e usam a mesma categoria por rodada. `Cached` alterna os nomes aquecidos. `UncachedApproximation` usa A em um subdomínio aleatório e independente de `example.com` com NXDOMAIN esperado. Esse método reduz a chance de cache do nome específico. Cache negativo agressivo, cache autoritativo e anycast continuam possíveis. `DotCom` usa NS para `com`. O rápido distribui 5/3/2 medições nas três categorias. O completo distribui 15/10/5. O modo personalizado usa as mesmas categorias e ajusta suas contagens pelo número escolhido.

O diagnóstico DNSSEC compara `iana.org` com `dnssec-failed.org`. `Passed` exige controle positivo, SERVFAIL sem resposta positiva no domínio intencionalmente inválido e AD no controle ou EDE DNSSEC Bogus. Um controle positivo com resposta real no domínio inválido reprova o diagnóstico. Ambiguidade ou falha dos controles gera `Inconclusive`. `.invalid` e `.test` têm NXDOMAIN esperado. Duas divergências, ou uma corroborada por um controle explícito de endereço distinto para a mesma sonda, confirmam anomalia. Respostas com EDE de bloqueio e sinkholes compatíveis com filtragem declarada têm contador próprio. Falta de rota IPv6 sinalizada pelo Windows gera `LocalIpv6Unavailable`. Um timeout isolado deixa a conectividade inconclusiva. O motor não usa histórico de navegação, nomes locais coletados, ECS ou ICMP. [Domínios reservados pela IANA](https://www.iana.org/domains/reserved), [domínio de teste DNSSEC descrito pela ICANN](https://www.vip.icann.org/dns-resolvers-checking-current-trust-anchors).

Estatísticas agregadas e por categoria usam amostras bem-sucedidas sem estabelecimento de sessão naquela sonda. Mínimo e máximo são os extremos. A média é aritmética. Para P50 e P95, ordenam-se os tempos e interpola-se em `p × (n − 1)`. O desvio padrão é amostral com denominador `n − 1`. O jitter é a média da diferença absoluta entre observações válidas sucessivas em ordem de execução. Desvio e jitter exigem duas amostras. O resultado retém o tempo de tentativa e separa conexão inicial, handshake e número e tempo de reconexões. A taxa de sucesso usa as tentativas finalizadas, incluindo as falhas de estabelecimento. Respostas suspeitas de filtragem aparecem em contador próprio. Conjuntos vazios produzem `null` nas métricas ausentes. P95 com menos de 30 amostras válidas tem estimativa de cauda limitada. Exiba latências com uma casa decimal e priorize contagens ou faixas para interpretar percentis e confiabilidade.

O ranking agrupa protocolo, família IP e categoria de política. A recomendação requer a série medida completa, evidência em todas as categorias, pelo menos oito amostras válidas e 70% do planejado quando maior, confiabilidade de pelo menos 90% e ausência de anomalia reprovada. Dentro do grupo, compara confiabilidade observada, mediana, jitter, P95, diagnósticos e identidade como desempate estável. A confiabilidade para ranking separa filtragem identificada de falha. A comparação informa a latência do DNS atual no mesmo protocolo e família e marca se a política é comparável. O delta só aparece com evidência suficiente nos dois. O secundário usa endereço distinto e política conhecida da mesma categoria, com preferência por outro provedor. Políticas da mesma categoria ainda podem usar listas diferentes. A recomendação descreve as condições locais medidas e separa endereços tradicionais de identidades DoH/DoT.

## Contratos da Etapa 04

| Arquivo | Contrato para o ViewModel WPF |
| --- | --- |
| [DnsBenchmarkModels.cs](../src/WinCoreManager/Models/Network/DnsBenchmarkModels.cs) | `DnsBenchmarkRequest`, `DnsEndpointSelection`, `DnsPlanResult`, `DnsBenchmarkProgress`, `DnsBenchmarkResult`, `DnsRankGroup`, `DnsRecommendation` |
| [DnsCatalog.cs](../src/WinCoreManager/Services/Network/Dns/DnsCatalog.cs) | `DnsCatalog.GetSnapshot()` para os perfis, fontes, endereços, protocolos e data de verificação |
| [DnsBenchmarkPlanner.cs](../src/WinCoreManager/Services/Network/Dns/DnsBenchmarkPlanner.cs) | `CreatePlan` para validação e prévia. Mostrar `Plan.Candidates.Count`, `PlannedQueries`, `SamplesPerCandidate` e `Issues` antes de iniciar |
| [DnsBenchmarkEngine.cs](../src/WinCoreManager/Services/Network/Dns/DnsBenchmarkEngine.cs) | `RunAsync(plan, progress, token)`, `Cancel()`, `IsRunning` e `ShutdownAsync()` |
| [DnsBenchmarkReportStore.cs](../src/WinCoreManager/Services/Network/Dns/DnsBenchmarkReportStore.cs) | `SaveAsync(result, token)` grava JSON v1 de forma atômica em `ISettingsService.DataDirectory/dns-benchmark-exports` somente quando chamado. Pode incluir endereços privados selecionados, portanto a exportação é uma ação explícita |

Obtenha os quatro serviços por DI. Refaça o plano após mudanças de seleção. Construa `Progress<DnsBenchmarkProgress>` no dispatcher e atualize as linhas por `Candidate.Key`. A notificação continua agregada até quatro vezes por segundo durante a execução. `FractionFinalized` conta tentativas finalizadas. `OmittedQueries` e `InterruptedQueries` ficam disponíveis à parte, inclusive quando a execução termina antes de 100%. `Eta` ausente significa que não há previsão estável. Os snapshots de progresso trazem estatísticas e diagnósticos. `DnsBenchmarkResult` traz também as tentativas por fase, os resultados parciais e a classificação final. Traduzir `DnsPlanIssue.Code`, `DnsBenchmarkResult.Reason` e `DnsRecommendation.ReasonCode` no ViewModel. Usar os estados diagnósticos explícitos e agrupar a recomendação pelo protocolo, família e política do resultado.

## Reaproveitamento e distribuição

As cópias locais foram verificadas com Git. DNS Hop v2.4.10 está em `edc2ccd6bdf942e2fbddb64b6a1506b219db1e17`. A cópia do DnsClient.NET está em `bde9359f5e3325994d41278f9ab7f79b67ecd23c`. A adaptação seguiu a tag `1.8.0`, commit `f1e7ca33d713dc3bc70e7b3664aa3a2b6c090d5d`, em vez da revisão local 1.8.1. dnsbench e VeloDNS correspondem a `d0e98eba32411cd6084a32a0ad361b86257ea933` e `19d7b3cb3c223aafa6aec68a8fcdb2d797ef6087`. As provas de conceito locais orientaram o tratamento de sockets e as fixtures TLS.

`LookupClient` 1.8.0 não disponibiliza o pacote bruto antes do parsing. O caminho UDP interno recebe a origem, mas não a compara com o resolvedor solicitado. Para manter a Estratégia B e validar o pacote por inteiro, os handlers clássicos de rede foram adaptados e usam `DnsQuestion`, `DnsDatagramReader`, `DnsResponseHeader` e os tipos de protocolo do pacote NuGet 1.8.0. A adaptação tem controle explícito de origem, ciclo de vida e timeouts, sem cache interno, retries ou fallback de UDP para TCP. O NuGet selecionou o asset .NET 8 no build .NET 10, sem dependências transitivas novas. A assinatura de repositório NuGet.org foi verificada e o audit NuGet não reportou advisories para a versão incorporada. [Pacote DnsClient 1.8.0](https://www.nuget.org/packages/DnsClient/1.8.0).

O [aviso DNS Hop](../distribution/Licencas/NOTICE-DNSHop.md) identifica os métodos de DoH, DoT, codec, diagnóstico e recomendação adaptados. `ResolverMetadataService` e os modelos orientaram o contrato. Os dados foram compilados a partir da documentação oficial dos provedores. Os blocos originais de `QueryDohAsync`, reuso, estabelecimento e framing DoT somam cerca de 140 linhas. `BuildDnsWireQuestion`, `ParseDnsWireResponse` e `TryReadDnsName` somam cerca de 130 linhas. Diagnósticos e diversidade de provedores reaproveitam outras dezenas de linhas de lógica. A estimativa conservadora é de 250 a 300 linhas de lógica equivalente que puderam partir de rotinas avaliadas. Mede o tamanho aproximado dos trechos de origem, sem contar o endurecimento novo nem atribuir cópia literal. dnsbench e VeloDNS forneceram referências metodológicas e de testes, sem incorporação de Go ou Rust.

[THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) e [distribution/Licencas](../distribution/Licencas/) contêm os avisos, o texto Apache-2.0 e a atribuição MIT a Heijden.Dns. O projeto já inclui esses arquivos em `Licencas/` na publicação. O WinCore Manager continua sob GPL-3.0.

## Arquivos entregues

- Modelos e recurso novo em `Models/Network/DnsBenchmarkModels.cs` e `Assets/Network/dns-catalog.json`.
- Serviços novos em `Services/Network/Dns/` com `DnsCatalog.cs`, `DnsBenchmarkPlanner.cs`, `DnsBenchmarkEngine.cs`, `DnsTransport.cs`, `DnsClassicTransport.cs`, `DnsEncryptedTransport.cs`, `DnsWireCodec.cs`, `DnsDiagnostics.cs`, `DnsRanking.cs` e `DnsBenchmarkReportStore.cs`.
- Integrações existentes em `App.xaml.cs`, `MainWindow.xaml.cs`, `MainWindow.Shutdown.cs`, `Models/Network/AdapterInfo.cs`, `Services/Network/NetworkAdapterCatalogService.cs` e `WinCoreManager.csproj`, sob `src/WinCoreManager`.
- Testes novos em `tests/WinCoreManager.Tests/Network/Dns/` com `DnsBenchmarkEngineTests.cs`, `DnsBenchmarkReportTests.cs`, `DnsPlanningAndRankingTests.cs`, `DnsTransportTests.cs`, `DnsWireCodecTests.cs` e `LoopbackDnsServer.cs`.
- Documentação e distribuição em `THIRD-PARTY-NOTICES.md`, neste relatório e nos arquivos novos `distribution/Licencas/NOTICE-DNSHop.md`, `DnsClient.NET-LICENSE.txt` e `DnsClient.NET-THIRD-PARTY-NOTICES.txt`.

## Verificação

| Verificação | Resultado | Evidência |
| --- | --- | --- |
| Build Release da solução (.NET SDK 10.0.405) | 0 erros e 0 avisos | `build.log` |
| Testes DNS offline | 67/67 aprovados | `results/dns.trx` |
| Scanner de Rede e filtro de rede da Etapa 02 | 95/95 aprovados | `results/scanner-completo.trx` |
| Regressão ampla de benchmark, fechamento, localização, inicialização e recuperação | 520 aprovados, 0 falhas e 3 ignorados de E/S real | `results/regressao-com-raiz.trx` |
| Baterias dirigidas durante a verificação ampla | 193/193 na bateria de regressão e 53/53 em fechamento e reservas. Esses resultados são suplementares e sobrepõem a regressão ampla | `results/regressao-dirigida.trx` e `results/fechamento.trx` |
| Confirmação pontual de serviço público | 30 respostas válidas em 32 consultas isoladas. Google e DNS4EU responderam também em DoH IPv6. Os dois timeouts foram no IPv4 primário do DNS4EU | `catalog-smoke.log`, `catalog-dns4eu.log`, `catalog-final-smoke.log` |
| Assinatura, auditoria e inclusão de avisos na publicação | Assinatura NuGet.org válida, audit sem advisories e itens direcionados a `Licencas/` | `nuget-signature.log`, `nuget-audit.json` e `publish-license-items.json` |
| Configuração de rede do Windows | Impressões digitais idênticas para DNS, adaptadores, DHCP, métricas e rotas persistentes antes e depois da bateria final | `network-before.sha256` e `network-after.sha256` |

O build foi feito em `D:\Testes\Temp\WinCoreManager\etapa03-rede-internet-01a27c7c`, onde ficam as evidências. Alguns testes antigos procuram `WinCoreManager.sln` a partir da pasta da DLL. A execução ampla inicial fora do worktree encontrou falhas de localização da raiz. A execução válida usou uma cópia dos mesmos binários Release, com hash conferido, em um diretório temporário ignorado dentro do worktree. Os três testes de E/S real obedeceram à proteção existente `WINCORE_REAL_DISK_IO`.

Os testes DNS usam loopback e mocks. Incluem separação UDP/TCP, origem UDP, framing com leitura parcial, DNS negativo, DoH e DoT, reuso e queda de TLS, identidade e cadeia de certificado, 307, mídia e tamanho HTTP, pacote truncado, compressão cíclica, validação de pergunta, timeout, cancelamento, interrupção, fail-fast, limites, deduplicação, estatísticas, ranking, recomendações, exportação atômica e exclusão mútua com o Scanner. As consultas públicas avulsas verificaram disponibilidade e identidade em combinações selecionadas. Elas não produziram ranking público.

A etapa preservou a configuração do Windows, o Scanner, a GPL-3.0 e o commit da versão estável. A branch de trabalho recebe um único commit local. A Etapa 04 aguarda aprovação do proprietário.
