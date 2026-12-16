# Etapa 05E — Diagnóstico de Rede, teste de velocidade e correções complementares

## 1. Resumo executivo

A Etapa 05E adiciona a terceira aba **Diagnóstico de Rede** ao módulo Rede e Internet do WinCore Manager, preservando o Scanner de Rede, o Benchmark DNS, a exclusão mútua já existente e o restante do aplicativo. A aba reúne informações do adaptador, diagnóstico de conectividade, monitoramento temporário de estabilidade, traceroute, teste de velocidade Cloudflare ou LibreSpeed, resumo interpretativo, histórico local e exportação CSV/TXT. As correções pendentes da auditoria **P-01**, **P-04** e **P-05** foram incorporadas com testes de regressão. **P-02** e **P-03** não receberam correções especulativas e **P-06**/**P-07** permaneceram inalterados.

Todo o trabalho foi feito no worktree `D:\Testes\Worktrees\WinCoreManager\network-internet`, branch `feature/network-internet`, sobre `0533890`. `main`, a tag `v1.0.2` (`eeb2c440`), os demais worktrees, o site oficial e o PR do WinGet não foram alterados. Não houve push, tag, release nem alteração de versão. O commit é exclusivamente local.

## 2. Funcionalidades concluídas

### 2.1 Aba Diagnóstico de Rede

- Terceira aba do `NetworkPage`, com seções na ordem solicitada: **Informações da conexão**, **Diagnóstico de conectividade**, **Monitoramento de estabilidade**, **Traceroute**, **Teste de velocidade**, **Resumo interpretativo** e **Histórico e exportação**.
- MVVM com `NetworkDiagnosticViewModel`, linhas de apresentação próprias, comandos assíncronos, progresso real, cancelamento, ETA/duração restante no monitoramento e atualização dinâmica de idioma.
- Reaproveitamento de `NetworkAdapterCatalogService`, `NetworkOperationGate`, `NetworkSocketGate`, `IHostPingProbe`, `ITcpProbe`, `INetworkChangeWatcher`, `OperationEta`, componentes gráficos existentes (`LineChart`, `MeterBar`/estilos de tema), `LocalizationService`, exportador compartilhado e padrões MVVM do módulo.
- Temas claro, escuro e alto contraste, PT-BR/EN-US/ES-ES, navegação por teclado com controles padrão, textos acessíveis e sem literais fixos na interface.

### 2.2 Informações da conexão

- Exibe nome, descrição, fabricante (leitura somente leitura do Registro por instância de adaptador), tipo, estado operacional, IPv4, IPv6, gateway, DNS configurados, DHCP/estático, velocidade negociada de recepção e transmissão, contadores de erros/descartes e dados Wi-Fi disponíveis.
- APIs nativas: `NetworkInterface`/`IPInterfaceProperties`/`IPStatistics`, `GetIfEntry2` (`iphlpapi`) para velocidades negociadas, `WlanOpenHandle`/`WlanEnumInterfaces`/`WlanQueryInterface` (`wlanapi`) para sinal, canal e padrão Wi-Fi (frequência derivada apenas quando a banda é inequívoca), e leitura do Registro para fabricante.
- Sem elevação administrativa, sem solicitação de localização e sem alterações de configuração. Informações indisponíveis aparecem como “Não disponível”; o adaptador continua exibido mesmo se a coleta complementar falhar.
- A velocidade negociada do link é apresentada separadamente da velocidade medida na internet, com aviso explicativo na própria seção.

### 2.3 Diagnóstico de conectividade

- Verificações independentes: adaptador, configuração IP válida, gateway, conectividade IPv4, conectividade IPv6, resolução DNS pela configuração atual e conexão HTTPS externa.
- Evidência múltipla: IPv4/IPv6 aceitam ICMP ou TCP 443 funcional; gateway sem ICMP é apenas alerta; ICMP bloqueado com HTTPS funcional gera conclusão informativa, não “sem internet”.
- Latência mínima, média, mediana e máxima, perda de pacotes, jitter e interrupções por amostras consecutivas.
- Limitação de atribuição de interface é informada explicitamente quando as sondagens seguem a tabela de rotas do Windows (múltiplas interfaces/VPN).
- Cancelamento devolve resultado parcial.

### 2.4 Monitoramento temporário de estabilidade

- Modos **Rápido (30 s)**, **Completo (60 s)** e **Prolongado (5 min)**; sem monitoramento permanente, serviço residente ou início automático.
- Gráfico de latência em tempo real, latência resumida, perda de pacotes, jitter, quantidade de interrupções, tempo decorrido e restante.
- Até três destinos por execução, intervalo mínimo controlado, timeout limitado, limite de amostras e duração limitada; cancelamento retorna amostras parciais e `IsPartial`.
- Interrupção classificada quando todos os destinos falham em ciclos consecutivos, seguindo o conceito de grupo de peers adaptado do WirePeep.

### 2.5 Traceroute

- Saltos numerados com endereço IP, latência mínima das sondagens, estado da resposta (resposta, TTL expirado, sem resposta, inalcançável, erro), sondagens detalhadas e indicação de resultado conclusivo/inconclusivo.
- Limites de saltos (30), sondagens por salto (5), timeout e duração (120 s); execução voluntária e cancelável.
- Sem geolocalização, mapas ou resolução reversa de nomes. Salto sem resposta não é tratado como perda de conectividade de toda a rota; o aviso correspondente é exibido e exportado.

### 2.6 Teste de velocidade

- Dois provedores selecionáveis: **Cloudflare** e **LibreSpeed**. Apenas um por execução; serviço adquire o `NetworkOperationGate` compartilhado.
- Medições progressivas e canceláveis em streaming, sem armazenar o corpo integralmente em memória; `HttpClient` com validação TLS padrão, sem redirecionamento, sem cookies, sem proxy, com limites de tamanho, status 200, rejeição de HTML e timeouts.
- Exibe conforme suporte efetivo: download e upload em Mbps, latência sem carga, latência durante download e upload, jitter, perda de pacotes, bufferbloat, servidor utilizado, duração e dados transferidos.
- Métricas indisponíveis permanecem `null` e aparecem como “Não disponível”/“—”, nunca como zero inventado. Cloudflare não usa TURN/WebRTC, portanto a perda de pacotes via TURN fica indisponível e está documentada.
- Limite conservador visível: **30 MB de download + 20 MB de upload = 50 MB de payload por teste**. Ao atingir o limite, o resultado é marcado como limitado e a interface/resumo informam que a velocidade máxima pode não ter sido medida.
- Texto de privacidade informa que os provedores externos podem processar dados da conexão conforme suas políticas; o WinCore Manager não envia telemetria própria.
- Diferenças metodológicas em relação aos testes oficiais estão na interface, no TXT e nos avisos de licença.

### 2.7 Outros serviços de medição

- Seção discreta com apenas `Fast.com` (`https://fast.com/`) e `Speedtest` (`https://www.speedtest.net/pt`).
- Validação estrita de esquema HTTPS, host, caminho, ausência de query/fragmento/userinfo e abertura exclusiva pelo navegador padrão em clique voluntário. Sem WebView, automação, scraping ou integração interna.

### 2.8 Resumo interpretativo

- Conclusões objetivas baseadas em evidências: adaptador inativo, configuração IP inválida, gateway sem ICMP, possível problema de conectividade local, verificação IPv4 inconclusiva, possível falha DNS (com ou sem HTTPS funcional), ICMP bloqueado com HTTPS funcional, IPv6 indisponível, latência/jitter elevados, instabilidade com perda/jitter/interrupções, resultado parcial, traceroute inconclusivo, falha de teste de velocidade, limite de dados atingido, bufferbloat, possível limitação do link Ethernet e limitação de atribuição por interface.
- O texto de cautela reconhece resultados inconclusivos e limitações e informa que não há atribuição automática de responsabilidade ao roteador ou ao provedor de internet.

### 2.9 Histórico e exportação

- `NetworkDiagnosticHistoryStore`: local, máximo de 20 execuções, 8 MB, escrita atômica, sanitização de textos e limites, quarentena `.bad` somente para corrupção real; salvo apenas por ação explícita (`Salvar no histórico`).
- Janela `NetworkDiagnosticHistoryWindow` para abrir e limpar histórico com confirmação; falha de E/S ao limpar é tratada sem chegar ao Dispatcher fatal.
- Exportação CSV/TXT localizada com UTF-8 BOM, números invariantes, proteção contra formula injection (`CsvCell`) e seções para conexão, conectividade, monitoramento, traceroute, velocidade e conclusões.

### 2.10 Coordenação e encerramento

- `NetworkOperationGate` compartilhado com Scanner, Benchmark DNS e Benchmark de Rede; operações diagnósticas retornam estado `Busy` sem executar sondagens quando outra operação está ativa.
- Encerramento pelo `MainWindow.Shutdown.cs` inclui operação cancelável de diagnóstico; `StopMonitoringAsync` aguarda `NetworkDiagnosticViewModel.ShutdownAsync`, que cancela a operação ativa e aguarda conclusão com limite de tempo.
- Nenhuma operação inicia automaticamente; nenhuma telemetria externa própria; nenhuma captura de pacotes; nenhuma alteração de DNS, DHCP, adaptadores, rotas ou firewall; nenhuma instalação/atualização de driver; nenhum reparo automático de rede.

## 3. Correções complementares da auditoria

- **P-01 — E/S transitória x corrupção nos históricos:** `NetworkHistoryStore.Read` e `DnsBenchmarkHistoryStore.Read` agora propagam `IOException`/`UnauthorizedAccessException` para `Load`, `Save`, `Clear` e `FindPreviousEquivalent`; apenas `JsonException`, `NotSupportedException` e `ArgumentException` (incluindo tamanho excedido) vão para `.bad`. Arquivo ausente por corrida (`FileNotFound`/`DirectoryNotFound`) retorna vazio sem quarentena. Testes de regressão: `Locked_network_history_propagates_io_errors_without_quarantine_or_overwrite`, `Locked_dns_history_propagates_io_errors_without_quarantine_or_overwrite` e equivalente para `NetworkDiagnosticHistoryStore`.
- **P-05 — isolamento por interface:** `NeighborTableService.Resolve` recusa `InterfaceIndex == 0`, exige interface conhecida para NDP/IPv6 e só usa `SendARP` com endereço de origem IPv4 válido (nunca `0`). `NetworkDiscoveryService` filtra o cache inicial e só resolve L2 com índice conhecido, enviando o endereço IPv4 local escolhido por sub-rede; `IpRangePlanner` não aceita vizinhos IPv6 de índice desconhecido ou de outra interface. Testes: `Neighbor_isolation_requires_known_interface_for_cache_planner_and_resolution`, `Discovery_does_not_use_neighbors_from_unknown_or_other_interfaces` e `Resolve_uses_native_resolution_and_sendarp_fallback_for_ipv4_only`.
- **P-04 — escopo do modo Rápido DNS:** o ViewModel expõe a lista dinâmica dos provedores do preset medidos (`Cloudflare`, `Google`) no plano e no resultado, a interface exibe aviso específico e o TXT do Benchmark DNS inclui a mesma informação, deixando claro que o modo Rápido não avalia todo o catálogo. Teste: `Dns_quick_mode_states_measured_providers_in_plan_result_and_export`.
- **P-02 e P-03:** não implementadas, conforme instrução, por ausência de evidência suficiente (tempo de cancelamento nativo e endereços `fec0::/64` não confirmados neste host).
- **P-06 e P-07:** ferramentas legadas do Nebula e política de histórico automático do Scanner preservadas sem alteração.

## 4. Código efetivamente reutilizado e origens

Não houve incorporação literal de código, interface, binários ou runtimes de terceiros. Foram investigados os repositórios abaixo em clones locais temporários e adaptados **conceitos, regras de decisão e protocolos** para C# próprio:

| Projeto | Origem / commit investigado | Licença | Uso efetivo no WinCore Manager |
| --- | --- | --- | --- |
| NETworkManager | `BornToBeRoot/NETworkManager` `7ce8a82032ee9106399d9c899d0a8113f9b332f0` | GPL-3.0 | Conceitos de decisão de saltos do traceroute (`TracerouteHop.cs`), estatísticas de latência (`LatencyStatistics.cs`/`LatencyAccumulator.cs`) e diagnóstico de conectividade. Reimplementação própria em `TracerouteEngine.cs`, `DiagnosticInfrastructure.cs`, `ConnectivityDiagnosticEngine.cs` e `StabilityMonitorEngine.cs`. |
| WirePeep | `menees/WirePeep` `61ae14391151ca9f209223e62c98fae3df5482b8` | MIT (© 2020 Bill Menees) | Conceitos de peer group/gateway, ciclos de falha e agrupamento de interrupções em `StabilityMonitorEngine.cs`; monitoramento limitado e temporário, sem serviço residente. |
| Cloudflare Speedtest | `cloudflare/speedtest` `564a2c113a0e2c014dc6377c13375524c252c3ee` | MIT (© 2023 Cloudflare) | Metodologia de latência, download/upload progressivos, percentil de banda, jitter por diferença média, latência sob carga e descarte de amostras curtas em `SpeedTestSupport.cs` e `CloudflareSpeedTestEngine.cs`. Sem JavaScript, Node.js, WebView ou envio a `__results`. |
| LibreSpeed CLI / LibreSpeed | `librespeed/speedtest-cli` `8ff85efeb8e290101ac9e6959ad09ba03e15b8fe` e `librespeed/speedtest` `172e15bf45c3fd00b20825c1f084c44701fd7aa0` | LGPL-3.0 (compatível com GPL-3.0) | Protocolo da lista pública de servidores, verificação com corpo vazio, `garbage.php?ckSize=` e `POST` em `empty.php`, além de latência/jitter, em `LibreSpeedEngine.cs` e `SpeedTestSupport.cs`. Telemetria ignorada; sem runtime Go/Node.js ou interface copiada. |

Licenças, origens e alterações foram registradas em:

- `distribution/Licencas/NOTICE-NETworkManager.md`
- `distribution/Licencas/NOTICE-WirePeep.md` + `WirePeep-LICENSE.txt`
- `distribution/Licencas/NOTICE-CloudflareSpeedtest.md` + `CloudflareSpeedtest-LICENSE.txt`
- `distribution/Licencas/NOTICE-LibreSpeed.md` + `LibreSpeed-LICENSE.txt`
- `distribution/Licencas/AVISOS.md`
- `THIRD-PARTY-NOTICES.md`
- `docs/LICENSING.md`
- Cabeçalhos dos arquivos adaptados em `src/WinCoreManager/Services/Network/Diagnostics/`.

Nenhuma dependência de pacote foi adicionada; o projeto continua usando os pacotes já existentes.

## 5. Provedores autorizados, termos e limitações

- **Cloudflare:** endpoints públicos `https://speed.cloudflare.com/meta`, `/__down` e `/__up`, usados pelo módulo open source oficial da Cloudflare. O WinCore Manager não chama `__results`, não usa credenciais, não usa TURN/WebRTC e não contorna limites. A Cloudflare pode processar dados da conexão conforme seus termos e política de privacidade; a interface e o TXT informam isso.
- **LibreSpeed:** consulta a lista pública usada pelo CLI oficial, `https://librespeed.org/backend-servers/servers.php`, seleciona somente servidores HTTPS/loopback de teste, limita o número de servidores sondados e não envia telemetria. A lista e os servidores pertencem a terceiros/patrocinadores e têm termos e políticas próprios.
- Os termos particulares de cada endpoint/servidor público não foram negociados individualmente. A integração usa somente chamadas públicas e documentadas, iniciadas pelo usuário, sem mecanismos de contorno. A homologação e a revisão dos termos vigentes dos provedores permanecem de responsabilidade do proprietário antes da publicação.
- **Fast.com** e **Speedtest** não foram integrados. São somente links HTTPS fixos abertos no navegador padrão por clique explícito, sem WebView, automação, captura de resultados, engenharia reversa ou distribuição de clientes proprietários.

## 6. Arquivos criados ou modificados

### Criados

- `src/WinCoreManager/Models/Network/DiagnosticModels.cs`
- `src/WinCoreManager/Models/Network/SpeedTestModels.cs`
- `src/WinCoreManager/Services/Network/Diagnostics/DiagnosticInfrastructure.cs`
- `src/WinCoreManager/Services/Network/Diagnostics/NetworkAdapterDetailProvider.cs`
- `src/WinCoreManager/Services/Network/Diagnostics/ConnectivityDiagnosticEngine.cs`
- `src/WinCoreManager/Services/Network/Diagnostics/StabilityMonitorEngine.cs`
- `src/WinCoreManager/Services/Network/Diagnostics/TracerouteEngine.cs`
- `src/WinCoreManager/Services/Network/Diagnostics/DiagnosticSummaryBuilder.cs`
- `src/WinCoreManager/Services/Network/Diagnostics/NetworkDiagnosticHistoryStore.cs`
- `src/WinCoreManager/Services/Network/Diagnostics/SpeedTest/SpeedTestSupport.cs`
- `src/WinCoreManager/Services/Network/Diagnostics/SpeedTest/CloudflareSpeedTestEngine.cs`
- `src/WinCoreManager/Services/Network/Diagnostics/SpeedTest/LibreSpeedEngine.cs`
- `src/WinCoreManager/Services/Network/Diagnostics/SpeedTest/NetworkSpeedTestService.cs`
- `src/WinCoreManager/Services/Network/NetworkDiagnosticReportExporter.cs`
- `src/WinCoreManager/ViewModels/NetworkDiagnosticPresentation.cs`
- `src/WinCoreManager/ViewModels/NetworkDiagnosticViewModel.cs`
- `src/WinCoreManager/Views/NetworkDiagnosticHistoryWindow.xaml`
- `src/WinCoreManager/Views/NetworkDiagnosticHistoryWindow.xaml.cs`
- `tests/WinCoreManager.Tests/Network/Diagnostics/DiagnosticsFixtures.cs`
- `tests/WinCoreManager.Tests/Network/Diagnostics/ConnectivityAndAdapterTests.cs`
- `tests/WinCoreManager.Tests/Network/Diagnostics/MonitorTracerouteSummaryTests.cs`
- `tests/WinCoreManager.Tests/Network/Diagnostics/SpeedTestTests.cs`
- `tests/WinCoreManager.Tests/Network/Diagnostics/DiagnosticHistoryAndViewModelTests.cs`
- `tests/WinCoreManager.Tests/Network/Diagnostics/DiagnosticPresentationTests.cs`
- `tests/WinCoreManager.Tests/Network/NetworkAuditCorrectionsTests.cs`
- `tools/VisualHarness/Etapa05EDiagnosticsCapture.cs`
- `distribution/Licencas/NOTICE-NETworkManager.md`
- `distribution/Licencas/NOTICE-WirePeep.md`, `WirePeep-LICENSE.txt`
- `distribution/Licencas/NOTICE-CloudflareSpeedtest.md`, `CloudflareSpeedtest-LICENSE.txt`
- `distribution/Licencas/NOTICE-LibreSpeed.md`, `LibreSpeed-LICENSE.txt`
- `docs/rede-internet-etapa05e/` (13 capturas e `README-EVIDENCIAS.txt`)
- `docs/rede-internet-etapa05e-diagnostico.md` (este relatório)

### Modificados

- `src/WinCoreManager/App.xaml.cs` (DI dos serviços e ViewModel de diagnóstico)
- `src/WinCoreManager/ViewModels/NetworkViewModel.cs` (terceira aba/DI)
- `src/WinCoreManager/MainWindow.Shutdown.cs`, `src/WinCoreManager/MainWindow.xaml.cs` (encerramento)
- `src/WinCoreManager/Views/NetworkPage.xaml`, `NetworkPage.xaml.cs` (aba e integrações)
- `src/WinCoreManager/Localization/Strings.resx`, `Strings.en-US.resx`, `Strings.es.resx` (227 chaves novas por idioma, incluindo aviso P-04 e encerramento)
- `src/WinCoreManager/ViewModels/DnsBenchmarkViewModel.cs` (P-04)
- `src/WinCoreManager/Services/Network/NetworkReportExporter.cs` (parcial + exportação DNS P-04)
- `src/WinCoreManager/Services/Network/NetworkHistoryStore.cs`, `Services/Network/Dns/DnsBenchmarkHistoryStore.cs` (P-01)
- `src/WinCoreManager/Services/Network/Scanner/NeighborTableService.cs`, `NetworkDiscoveryService.cs`, `IpRangePlanner.cs` (P-05)
- `tests/WinCoreManager.Tests/Network/NetworkNativeAndOuiTests.cs`, `NetworkTestFixtures.cs`
- `tools/VisualHarness/Program.cs` (modo `--etapa05e-diagnostics`)
- `THIRD-PARTY-NOTICES.md`, `distribution/Licencas/AVISOS.md`, `docs/LICENSING.md`

## 7. Screenshots

Capturas reais WPF geradas por `VisualHarness --etapa05e-diagnostics` com dados simulados determinísticos; nenhuma sondagem física nem teste real de velocidade foi executado.

### Visão geral e seções

![Diagnóstico de Rede — visão geral simulada](rede-internet-etapa05e/01-diagnostico-visao-geral-simulado.png)

![Diagnóstico de conectividade simulado](rede-internet-etapa05e/02-conectividade-simulado.png)

![Monitoramento com gráfico de latência simulado](rede-internet-etapa05e/03-monitoramento-grafico-simulado.png)

![Traceroute simulado](rede-internet-etapa05e/04-traceroute-simulado.png)

![Serviços externos de teste de velocidade simulados](rede-internet-etapa05e/05-testes-velocidade-externos-simulado.png)

![Resumo interpretativo e histórico simulado](rede-internet-etapa05e/06-resumo-historico-simulado.png)

![Estado parcial do monitoramento simulado](rede-internet-etapa05e/07-parcial-monitoramento-simulado.png)

![Detalhes Wi-Fi simulados](rede-internet-etapa05e/08-wifi-detalhes-simulado.png)

### Temas e idiomas

![PT-BR tema claro](rede-internet-etapa05e/09-pt-br-light-simulado.png)

![EN-US tema escuro](rede-internet-etapa05e/10-en-us-dark-simulado.png)

![ES-ES tema escuro](rede-internet-etapa05e/11-es-es-dark-simulado.png)

![PT-BR alto contraste](rede-internet-etapa05e/12-pt-br-alto-contraste-simulado.png)

### Histórico

![Histórico de Diagnóstico de Rede simulado](rede-internet-etapa05e/13-historico-diagnostico-simulado.png)

## 8. Testes e resultados

### Build

- `dotnet build WinCoreManager.sln --configuration Release -warnaserror`: **0 erros, 0 avisos**.
- `tools/VisualHarness`, `tools/NebulaFeaturesHarness`, `tests/NebulaFeaturesHarness.Tests` e `tools/PortableReleaseVerifier`: **0 erros, 0 avisos**.
- `tools/NebulaFeaturesHarness.Tests`: **54/54 aprovados**.

### Testes direcionados (binários Release finais)

- Filtro de Network, DNS, Localization, StartupPresentation, DualDistribution, `Rc27Stage10IntegrationTests.NativeFixtureFlowsFromInventoryThroughHistoryAndExplicitDiscard` e `Rc27SelectiveExecutionTests`: **642 aprovados, 3 ignorados, 0 falhas** (2 min 05 s; `targeted.trx`).
- Os 3 ignorados do filtro são condicionais já conhecidos: `Stage07C_MachineAcrossVolumes`, `Stage07C_DoesNotTraverseSymbolicLink` e `Stage13A_ElevatedProgramDataDirectoryRoundTripWithoutJournalTrustOverride`. Nenhum foi forçado.
- **KTM:** `KtmProbeReportsNativeProfileAndMachineHiveSeparately` reportou `HKCU SOFTWARE read-only KTM=0; HKLM SOFTWARE read-only KTM=0` nesta sessão. Os dois casos de `NativeFixtureFlowsFromInventoryThroughHistoryAndExplicitDiscard` (Streamlabs/vMix) passaram. A condição ambiental `RegOpenKeyTransactedW 6801` relatada anteriormente não se reproduziu neste host; permanece possível em máquinas sem KTM disponível, sem relação com este ciclo (que não altera o Registro).
- **DualDistribution:** os 4 casos de `Tampering_with_any_installed_update_input_refuses_preparation` passaram; a falha histórica de arquivo residual em `setup.exe.sig` não se reproduziu. Risco residual de limpeza temporária/antivírus permanece arquivado sem declaração de correção.
- Bateria específica de diagnóstico + correções: **38 testes de diagnóstico** e **5 de correções** passaram, incluindo UI WPF em três idiomas/temas, loopback HTTP de download/upload, cancelamento, limites de duração/consumo, respostas HTTP inválidas, falha TLS, exclusão mútua, histórico bloqueado, interface isolation e exportação/traduções.

### Suíte integral (execução única, binários finais)

- `dotnet test tests/WinCoreManager.Tests/WinCoreManager.Tests.csproj -c Release --no-build --no-restore -- xUnit.ParallelizeTestCollections=false`
- Resultado: **4.062 total, 4.053 aprovados, 9 ignorados, 0 falhas** em 12 min 14 s (`full/suite-integral.trx` e `suite-integral.log`).
- Os 9 ignorados são os condicionais habituais e nenhum foi forçado: 3 de `BenchmarkDiskTests` (E/S real de disco), 3 de `ResidueQuarantineTests` (quarentena entre volumes), 2 de `Rc27SelectiveExecutionTests.Stage07C` (volume/link simbólico com condição especial) e 1 de `Stage13A` (laboratório elevado com opt-in). Não houve falhas KTM nem DualDistribution na execução integral.

### Empacotamento, licenças e diff

- `dotnet publish src/WinCoreManager/WinCoreManager.csproj -c Release -r win-x64 --self-contained false -o <temp> -warnaserror`: conclusão sem erros/avisos.
- Verificação da pasta `Licencas` publicada: **45 arquivos**, incluindo `THIRD-PARTY-NOTICES.md`, `AVISOS.md`, os quatro avisos novos e os três textos de licença adicionais (`WirePeep`, `CloudflareSpeedtest`, `LibreSpeed`).
- `git diff --check`: sem problemas de whitespace.

### Evidências

- `D:\Testes\Temp\WinCoreManager\etapa05e-20261216\targeted\targeted.trx`
- `D:\Testes\Temp\WinCoreManager\etapa05e-20261216\ktm-dual\ktm-dual.trx`
- `D:\Testes\Temp\WinCoreManager\etapa05e-20261216\full\suite-integral.trx` e `suite-integral.log`

## 9. Pendências e riscos residuais

- **Homologação prática:** nada foi validado em rede física, Wi-Fi real, VPN ou provedores públicos de velocidade. Toda a cobertura automatizada usa mocks, fixtures e loopback local.
- **Termos e disponibilidade dos endpoints:** Cloudflare e LibreSpeed podem alterar caminhos, limites, políticas ou disponibilidade. Os termos de cada servidor público do LibreSpeed não foram confirmados individualmente; a lista pública é de terceiros e patrocinadores. A interface deixa isso explícito e não há mecanismos de contorno.
- **Métricas de velocidade:** perda de pacotes do Cloudflare permanece indisponível por ausência de TURN/WebRTC; o limite conservador de 50 MB pode limitar medições em links muito rápidos e é marcado como limitado.
- **Atribuição por interface:** sondagens seguem a tabela de rotas do Windows; em VPN/múltiplas interfaces a origem pelo adaptador selecionado não é garantida, limitação exibida na interface, exportações e resumo.
- **Wi-Fi/Windows:** offsets nativos foram conferidos contra os cabeçalhos do Windows SDK 10.0.26100 e `GetIfEntry2` foi validado em adaptadores reais; fabricantes/drivers variados podem retornar informações parciais, tratadas como indisponíveis.
- **P-02 e P-03:** permanecem abertos conforme decisão da etapa (sem evidência suficiente); **P-06** (maquete do Nebula) e **P-07** (política de histórico automático do Scanner) aguardam decisão do proprietário e não foram alterados.
- **Falhas ambientais:** KTM pode voltar a falhar/ser ignorado em host com `RegOpenKeyTransactedW 6801`; DualDistribution segue com risco residual de limpeza temporária não reproduzido.
- **Licenças:** a GPL-3.0 do projeto foi preservada; avisos e textos de MIT/LGPL/GPL dos projetos de referência foram incluídos. Revisão jurídica final dos termos dos provedores públicos continua sob responsabilidade do proprietário antes de publicação.

## 10. Checklist de homologação manual

- [ ] Executar o aplicativo como usuário padrão, sem elevação e sem solicitação de localização.
- [ ] Conferir Ethernet, Wi-Fi, VPN e adaptador virtual: fabricante, DHCP/estático, IPv4/IPv6, gateway, DNS, velocidades negociadas, erros/descartes, sinal/canal/frequência/padrão Wi-Fi e indisponibilidade graciosa.
- [ ] Desconectar cabo/Wi-Fi e confirmar diagnóstico local e seções sem travamentos.
- [ ] Testar ICMP bloqueado com HTTPS funcional; gateway sem ICMP; IPv6 ausente; falha de DNS; perda/jitter reais.
- [ ] Executar monitoramento nos três modos, cancelar no meio e fechar o aplicativo durante execução verificando encerramento seguro e resultado parcial.
- [ ] Executar traceroute para destino alcançável, inalcançável e com saltos sem resposta; confirmar ausência de geolocalização/resolução reversa.
- [ ] Executar teste Cloudflare e depois LibreSpeed (um por vez), verificar servidor, métricas, limite de 50 MB, aviso de resultado limitado, cancelamento e ausência de telemetria própria.
- [ ] Confirmar que Fast.com e Speedtest só abrem no navegador padrão por clique e sem integração interna.
- [ ] Validar resumo interpretativo, aviso de atribuição por interface e ausência de culpa automática a roteador/provedor.
- [ ] Salvar, abrir, limpar histórico; testar arquivo bloqueado/somente leitura; exportar CSV/TXT e conferir fórmulas neutralizadas e UTF-8.
- [ ] Validar PT-BR, EN-US, ES-ES, tema claro, escuro, alto contraste, navegação por teclado e leitor de tela.
- [ ] Verificar exclusão mútua com Scanner, Benchmark DNS e Benchmark de Rede e ausência de alterações em DNS/DHCP/adaptadores/rotas/firewall/drivers.
- [ ] Revisar termos e políticas vigentes da Cloudflare e dos servidores públicos LibreSpeed antes de publicar; conferir avisos de licença no pacote portátil e instalador.
