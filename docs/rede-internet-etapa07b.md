# Etapa 07B — Refinamento funcional e experiência do usuário

Worktree: `D:\Testes\Worktrees\WinCoreManager\network-internet`, branch `feature/network-internet`, base `a173349`. Versão estável preservada: `v1.0.2`. Data: 2026-12-16.

## 1. Resultado

- Scanner de Rede, Benchmark DNS, Diagnóstico de Rede e Informações de Drivers receberam o refinamento funcional e visual desta etapa.
- As tabelas passaram a permitir redimensionamento manual, ajuste automático por duplo clique no divisor (com limite de 640 px), rolagem horizontal e dicas com o conteúdo integral das células truncadas, mantendo virtualização, ordenação e pesquisa.
- O Benchmark DNS passou a reconhecer sete provedores no modo Rápido e apresenta uma seção principal **Servidores DNS recomendados**, com até cinco pares oficiais elegíveis por família IP, separados por política de filtragem, contagens explícitas e seleção IPv4/IPv6.
- A seção **Resumo interpretativo** foi removida da interface do Diagnóstico de Rede, sem substituto equivalente. As informações objetivas permaneceram e o aviso de atribuição por interface deixou de ser repetido no monitoramento.
- O teste de velocidade da Internet do Diagnóstico de Rede passou a reutilizar o motor `NetworkBenchmark`, o histórico `BenchmarkHistory` e o gate `INetworkOperationGate` do Benchmark. O acionamento permanece condicionado à autorização do proprietário para uso da infraestrutura pública da Cloudflare.
- O botão **Gerenciador de Dispositivos** passou a reutilizar `IWindowsTools`/`WindowsTools`, com o caminho seguro já existente para modo padrão e elevado.
- Build Release, testes direcionados, suíte integral sobre a DLL candidata e capturas WPF simuladas foram concluídos sem falhas.

Executável candidato: `D:\Testes\Builds\WinCoreManager\1.1.0-etapa07b\WinCoreManager.exe` (pasta autocontida com `Licencas`).

- SHA-256 do executável: `D576FE4ADB19E0EFF7DF92888F5E68343261724D12C6738B643B05F193100E90`
- SHA-256 da DLL do aplicativo: `FC6B1108A1368C17A31D237039D8707B48F12BB8290D348F9743D1A54D6B4E5B`

## 2. Alterações realizadas

### 2.1 Scanner de Rede e tabelas

- Novo comportamento anexado `TableColumnUsability` em `Views/TableColumnUsability.cs`:
  - força `CanUserResizeColumns=True` e `CanUserResizeRows=False`;
  - detecta duplo clique no divisor/Thumb do cabeçalho e ajusta a coluna ao conteúdo visível, preservando `MinWidth` e limitando a 640 px;
  - mantém a rolagem horizontal e a virtualização existentes.
- Aplicado em `DeviceGrid`, `DnsResultsGrid`, grades de traceroute (principal e avançada), `DriverInfoGrid`, `CandidatesGrid` e grades de histórico/comparação de DNS.
- Colunas com `TextTrimming` receberam dicas com o texto integral; o estado do Scanner agora usa `StateTooltip` (estado + evidência) e o fabricante localmente administrado inclui o texto completo e a dica.
- Larguras de Drivers passaram a usar proporções com mínimos, preservando a ordem das colunas e a legibilidade em janela compacta.

### 2.2 Benchmark DNS — recomendações ampliadas

- Catálogo verificado atualizado para a versão 3 (16/12/2026):
  - AdGuard DNS Default: `94.140.14.14`, `94.140.15.15`, `2a10:50c0::ad1:ff`, `2a10:50c0::ad2:ff`.
  - CleanBrowsing Security: `185.228.168.9`, `185.228.169.9`, `2a0d:2a00:1::2`, `2a0d:2a00:2::2`.
  - Control D Unfiltered: `76.76.2.0`, `76.76.10.0`, `2606:1a40::`, `2606:1a40:1::0`.
  - Cisco OpenDNS: `208.67.222.222`, `208.67.220.220`, `2620:119:35::35`, `2620:119:53::53`.
  - Os quatro perfis foram marcados para o modo Rápido, ao lado de Cloudflare, Google Public DNS e Quad9 Secure.
- Planejador prioriza UDP/53 (pares manuais do Windows), depois TCP/53, DoH e DoT quando o preset automático excede o orçamento de 100 candidatos. Os limites de 100 candidatos, 5.500 consultas e 24 operações simultâneas foram preservados.
- `DnsOfficialPairs.SelectRecommendations` monta pares oficiais apenas quando **os dois** endereços da mesma família passam por `DnsRanking.Eligible` (critérios existentes: confiabilidade ≥ 90%, amostras mínimas, cobertura das categorias e diagnósticos sem falha). A seleção intercala políticas para não descartar categorias e destaca a melhor opção de cada política de filtragem.
- Nova seção principal **Servidores DNS recomendados**:
  - servidores atualmente configurados no Windows;
  - contagens separadas de provedores testados, candidatos avaliados e provedores elegíveis para recomendação;
  - seleção IPv4/IPv6;
  - até cinco cartões por família com provedor, latência medida, confiabilidade, política de filtragem, DNS preferencial/alternativo e botões individuais de cópia;
  - selo **Melhor nesta categoria** dentro da mesma política;
  - explicação quando há menos de cinco opções ou nenhuma (execução interrompida, família não testada, IPv6 indisponível, respostas insuficientes ou nenhum par aprovado);
  - instruções manuais do Windows mantidas; detalhes avançados (DoH/DoT, P95, jitter, estatísticas, gráficos e tabela) preservados no expansor.
- Nenhum botão de aplicar, reverter ou alterar DNS foi criado. A cópia dos endereços continua apenas para a área de transferência.

### 2.3 Diagnóstico de Rede — simplificação

- Removida integralmente a seção `DiagnosticsSummarySection` (“Resumo interpretativo”), sem seção substituta.
- Removidos da interface os estados associados (`Findings`, `HasFindings`, `SummaryCaveatText`, `SummaryEmptyText`, `DiagnosticFindingRow`).
- Mantidos `DiagnosticSummaryBuilder` e os `Findings` do snapshot apenas para compatibilidade de histórico/exportação existentes; a interface não os exibe mais.
- O aviso técnico de atribuição por interface aparece uma única vez (na seção de conectividade), sem repetição no monitoramento.

### 2.4 Teste de velocidade — integração compartilhada

- `NetworkDiagnosticViewModel` passou a receber o `BenchmarkHistory` compartilhado, o `INetworkOperationGate` e a fábrica do `NetworkBenchmark`; não foi criado segundo motor, cliente HTTP ou implementação duplicada.
- Nova seção integrada em **Diagnóstico de Rede → Teste de velocidade da Internet**:
  - três indicadores principais: Download, Upload e Latência;
  - variação entre medições, servidor utilizado, dados transferidos e data da última medição;
  - confirmação explícita antes de iniciar;
  - progresso, fase e cancelamento;
  - exclusão mútua com Scanner, Benchmark DNS, Benchmark de Rede e demais operações pelo gate compartilhado;
  - última medição e histórico compartilhados com `Benchmark → Rede → Testar internet`.
- O histórico compartilhado passou a considerar compatível apenas registro concluído, da metodologia atual, com bytes dentro do teto efetivo por direção.
- As quatro alternativas externas foram preservadas: Cloudflare Speed Test, LibreSpeed, Fast.com e Speedtest by Ookla, abertas apenas no navegador padrão por ação explícita.
- **Autorização:** `InternetTestAuthorization.ProviderUseAuthorized` está `false`. O botão do teste integrado fica desabilitado e um aviso explica que o acionamento aguarda a decisão do proprietário; nenhuma conexão é criada. O botão já existente do Benchmark não foi alterado nesta etapa.

### 2.5 Meu Computador — Gerenciador de Dispositivos

- `HardwareViewModel` recebeu `IWindowsTools`, ligado no DI ao `WindowsTools` registrado.
- `HardwarePage.OnDriverDeviceManager` deixou de montar `ProcessStartInfo("mmc.exe")` manualmente e passou a chamar `WindowsTools.Open(WindowsTool.DeviceManager)`:
  - modo padrão: `ShellExecute` do `devmgmt.msc` absoluto em `C:\Windows\System32`;
  - modo elevado: `mmc.exe` absoluto com `ArgumentList`, sem associação de extensão;
  - falhas de disponibilidade, permissão ou cancelamento retornam mensagem localizada;
  - o WinCore não solicita elevação, não contorna políticas e não restaura o antigo Atualizador de Drivers.

## 3. Causas dos defeitos identificados

| Item | Causa identificada | Correção |
| --- | --- | --- |
| Tabelas sem consulta a colunas truncadas | Células usavam `TextTrimming` sem dica consistente; estado e fabricante local tinham dicas incompletas | Dicas vinculadas ao texto integral; estilos e textos de estado/fabricante completos |
| Tabelas sem ajuste de colunas | Não havia comportamento para duplo clique/ajuste ao conteúdo | `TableColumnUsability` reutilizável + atributos explícitos |
| DNS só com um par por família | A interface usava `WindowsChoices`/`SelectWindowsPair`; o modo Rápido só tinha três perfis e os novos provedores não tinham os segundos endereços oficiais no catálogo | Catálogo v3 com pares oficiais completos; modo Rápido com sete provedores; recomendador por política e cartões por família |
| Excesso de candidatos no preset automático | Preset expandiria 104 candidatos no modo Completo com o catálogo ampliado | Priorização UDP/TCP antes de DoH/DoT e corte determinístico no orçamento de 100 |
| Resumo interpretativo redundante | Seção própria repetia conclusões/limitações já apresentadas nas verificações | Remoção integral da seção e dos estados visuais associados |
| Aviso técnico repetido | O mesmo texto de atribuição por interface aparecia em conectividade e monitoramento | Mantido apenas na conectividade |
| Teste de velocidade ausente no Diagnóstico | Motor/histórico viviam só no Benchmark; não havia integração com o gate do módulo de Rede | Integração compartilhada com `NetworkBenchmark`, `BenchmarkHistory` e `INetworkOperationGate` |
| Divergência 400 MB × 428 MB | O motor atual limita cada direção a `200.000.000` bytes (400.000.000 bytes decimais no total) e usa contabilização por bytes efetivamente transferidos, com reserva atômica entre quatro trabalhadores; não há conversão MiB/MB no motor. A divergência é compatível com registro histórico anterior ao teto atual (por exemplo, 214 MB + 214 MB), que era exibido como última medição por falta de filtro de compatibilidade | Testes confirmam o teto estrito por direção e total; a última medição compartilhada agora ignora registros fora do limite/metodologia atuais |
| Gerenciador de Dispositivos falhando | O código abria `mmc.exe` manualmente com `UseShellExecute=false` mesmo em modo padrão, fora da infraestrutura segura de ferramentas nativas | Reuso de `IWindowsTools.Open(WindowsTool.DeviceManager)` |
| Teste intermitente do atualizador (07A) | Não reproduzido em 15 execuções isoladas nem na suíte integral desta etapa; permanece compatível com bloqueio transitório de arquivo no diretório sintético | Sem alteração de código; registrado como não reproduzido, conforme AGENTS.md |

## 4. Arquivos modificados

- `src/WinCoreManager/Assets/Network/dns-catalog.json`
- `src/WinCoreManager/Services/Network/Dns/DnsBenchmarkPlanner.cs`
- `src/WinCoreManager/Services/Network/Dns/DnsOfficialPairs.cs`
- `src/WinCoreManager/Services/Benchmark/InternetTestAuthorization.cs` (novo)
- `src/WinCoreManager/Services/Benchmark/InternetTestResults.cs` (novo)
- `src/WinCoreManager/ViewModels/BenchmarkViewModel.cs`
- `src/WinCoreManager/ViewModels/DnsBenchmarkViewModel.cs`
- `src/WinCoreManager/ViewModels/DnsPresentation.cs`
- `src/WinCoreManager/ViewModels/HardwareViewModel.cs`
- `src/WinCoreManager/ViewModels/NetworkDiagnosticPresentation.cs`
- `src/WinCoreManager/ViewModels/NetworkDiagnosticViewModel.cs`
- `src/WinCoreManager/ViewModels/NetworkPresentation.cs`
- `src/WinCoreManager/Views/TableColumnUsability.cs` (novo)
- `src/WinCoreManager/Views/NetworkPage.xaml` e `.xaml.cs`
- `src/WinCoreManager/Views/HardwarePage.xaml` e `.xaml.cs`
- `src/WinCoreManager/Views/DnsCandidateSelectionWindow.xaml`
- `src/WinCoreManager/Views/DnsHistoryWindow.xaml`
- `src/WinCoreManager/App.xaml.cs`
- `src/WinCoreManager/Localization/Strings.resx`, `Strings.en-US.resx`, `Strings.es.resx`
- (`HardwareViewModel.cs` e `HardwarePage.xaml.cs` conforme acima)
- Testes: `Etapa07BRegressionTests.cs` (novo), `BenchmarkTests.cs`, `DnsPlanningAndRankingTests.cs`, `DnsPresentationTests.cs`, `DnsViewModelAndHistoryTests.cs`, `DiagnosticHistoryAndViewModelTests.cs`, `DiagnosticPresentationTests.cs`, `Etapa06EDesignTests.cs`
- Harness: `Etapa04DnsCapture.cs`, `Etapa07ACapture.cs`, `Etapa07BCapture.cs` (novo), `Program.cs`
- Documentação: `docs/rede-internet-etapa07b.md`, `docs/rede-internet-etapa07b/` (capturas e README)

## 5. Componentes reaproveitados

- `Services/Benchmark/NetworkBenchmark.cs` — mesmo motor de download/upload/latência/jitter/cap; sem novo cliente HTTP.
- `Services/Benchmark/BenchmarkHistory.cs` e modelos `BenchmarkRun`/`NetworkResult`.
- `Services/Network/NetworkOperationGate.cs` — exclusão mútua entre Scanner, Benchmark DNS, Diagnóstico e Benchmark.
- `Services/WindowsFeatures/WindowsTools.cs` (`IWindowsTools`, `WindowsTool.DeviceManager`, `NativeStart`/`Plan`).
- `Services/Network/Dns/DnsCatalog.cs`, `DnsBenchmarkPlanner.cs`, `DnsRanking.Eligible`, `DnsOfficialPairs.cs`, transportes e motor DNS existentes.
- Estilos, tokens, componentes WPF e infraestrutura de localização já existentes do WinCore Manager.

## 6. Capturas antes e depois (dados simulados)

As capturas foram geradas pelo `VisualHarness --etapa07b` a partir do XAML WPF real, com dados deterministicamente simulados e identificados como tais em `docs/rede-internet-etapa07b/README-EVIDENCIAS.txt`. Resolução maximizada: 2560×1369. Resolução compacta: janela solicitada em 900×640 (conteúdo 884×601). Nenhuma varredura, consulta DNS pública, teste de velocidade real ou leitura real de drivers foi executada para as capturas.

| Tela | Antes | Depois |
| --- | --- | --- |
| Scanner compacto, tabela com rolagem horizontal | ![antes](rede-internet-etapa07b/antes/scanner-compacta.png) | ![depois](rede-internet-etapa07b/compacta-scanner-tabela.png) |
| Scanner maximizado | ![antes](rede-internet-etapa07a/maximizada-scanner.png) | ![depois](rede-internet-etapa07b/maximizada-scanner.png) |
| DNS maximizado, recomendações | ![antes](rede-internet-etapa07b/antes/dns-maximizada.png) | ![depois](rede-internet-etapa07b/maximizada-dns-recomendacoes.png) |
| DNS compacto, recomendações | ![antes](rede-internet-etapa07b/antes/dns-compacta.png) | ![depois](rede-internet-etapa07b/compacta-dns-recomendacoes.png) |
| DNS, seleção IPv6 | — | ![depois](rede-internet-etapa07b/maximizada-dns-recomendacoes-ipv6.png) · [compacto](rede-internet-etapa07b/compacta-dns-recomendacoes-ipv6.png) |
| DNS, tabela avançada | ![antes](rede-internet-etapa07a/maximizada-dns-tabela.png) | ![depois](rede-internet-etapa07b/maximizada-dns-tabela.png) · [compacto](rede-internet-etapa07b/compacta-dns-tabela.png) |
| Diagnóstico, resumo interpretativo removido | ![antes](rede-internet-etapa07b/antes/diagnostico-resumo.png) | ![depois](rede-internet-etapa07b/maximizada-diagnostico-topo.png) · [compacto](rede-internet-etapa07b/compacta-diagnostico-topo.png) |
| Diagnóstico, teste de velocidade compartilhado | ![antes](rede-internet-etapa07b/antes/velocidade-externos.png) | ![depois](rede-internet-etapa07b/maximizada-diagnostico-velocidade.png) · [compacto](rede-internet-etapa07b/compacta-diagnostico-velocidade.png) |
| Diagnóstico, traceroute | ![antes](rede-internet-etapa07a/maximizada-traceroute.png) | ![depois](rede-internet-etapa07b/maximizada-diagnostico-traceroute.png) · [compacto](rede-internet-etapa07b/compacta-diagnostico-traceroute.png) |
| Drivers | ![antes](rede-internet-etapa07b/antes/drivers.png) | ![depois](rede-internet-etapa07b/maximizada-drivers.png) · [compacto](rede-internet-etapa07b/compacta-drivers.png) |

Temas Claro, Escuro e Alto Contraste permanecem usando os mesmos tokens dinâmicos; os textos novos foram adicionados em PT-BR, EN-US e ES-ES. Os três idiomas e os três temas foram exercitados pelos testes direcionados de localização e tema.

## 7. Evidências dos testes

SDK `10.0.405` (`global.json`).

| Verificação | Resultado |
| --- | --- |
| `dotnet build WinCoreManager.sln -c Release --no-incremental -warnaserror` | 0 erros, 0 avisos |
| `dotnet build tools/VisualHarness -c Release --no-incremental -warnaserror` | 0 erros, 0 avisos |
| `dotnet build tools/PortableReleaseVerifier -c Release --no-incremental -warnaserror` | 0 erros, 0 avisos |
| `dotnet publish` Release win-x64 (`--self-contained false`) | 0 erros/avisos; pasta `Licencas` presente |
| Testes direcionados ampliados (rede, DNS, diagnóstico, drivers, hardware, temas, localização, benchmark de rede) | **387 aprovados, 0 falhas** |
| Testes direcionados sobre a DLL candidata (inclui rede/DNS/presentação) | **233 aprovados, 0 falhas** |
| Suíte integral serial sobre a DLL candidata | **4.094 resultados: 4.085 aprovados, 9 ignorados, 0 falhas** |
| `git diff --check` | Sem problemas de whitespace |

Detalhes da suíte integral:

- Execução: `D:\Testes\WinCoreManager-TestRuns\runs-etapa07b\20261216-120037\verified.log`.
- A DLL candidata `FC6B1108A1368C17A31D237039D8707B48F12BB8290D348F9743D1A54D6B4E5B` foi usada no processo principal dos testes e no auxiliar `WinGetFixture` (mesmo SHA-256), além de ser a DLL publicada.
- Os 9 ignorados são condicionais já conhecidos: 3 de E/S real de disco (`WINCORE_REAL_DISK_IO`), 3 de quarentena entre volumes, 2 de cenários condicionais `Stage07C` e 1 de elevação `Stage13A`. Nenhum foi forçado.
- `SelfUpdateGapRegressionTests.PruneFinalized_removes_abandoned_pre_pending_jobs_without_touching_pending_or_backup_evidence` passou na suíte integral e em 15 execuções isoladas consecutivas, sem recorrência.
- Novos testes de regressão incluem: redimensionamento/ajuste automático de coluna WPF, atributos das tabelas, dicas completas do Scanner, recomendações DNS com sete provedores/cinco cartões/três políticas, menos de cinco opções, resultados insuficientes, pares oficiais dos novos provedores, botão do Gerenciador de Dispositivos com fake de `IWindowsTools`, caminhos com espaços, negação de permissão, teto estrito de bytes e integração compartilhada do teste de velocidade (gate, histórico compartilhado, Benchmark, cancelamento e autorização pendente).
- Não foram executados testes públicos de velocidade nem sondagens em redes físicas.

## 8. Limitações e pendências

- **Autorização dos provedores de velocidade (A-05):** a autorização de uso da infraestrutura pública da Cloudflare por aplicações de terceiros continua pendente e não foi presumida. `InternetTestAuthorization.ProviderUseAuthorized` permanece `false`; o botão integrado do Diagnóstico está desabilitado com aviso e o acionamento só deve ser habilitado após decisão registrada pelo proprietário. O motor do Benchmark existente não foi alterado nem ampliado nesta etapa. As quatro alternativas externas continuam disponíveis apenas como links no navegador padrão.
- **Divergência 400 MB × 428 MB:** o motor atual não ultrapassa 200.000.000 bytes por direção (400.000.000 bytes decimais no total), conforme reserva atômica e testes de concorrência; não foi encontrado uso de MiB no motor. Um registro de 428 MB só é compatível com histórico anterior ao teto atual e agora é excluído da “última medição” compartilhada por incompatibilidade de limite/metodologia. O arquivo de histórico original da homologação não estava disponível para confirmação definitiva.
- **Gerenciador de Dispositivos:** a abertura real de janela em Windows padrão e elevado, incluindo restrições administrativas do ambiente do proprietário, permanece para homologação manual; os caminhos, modos de plano, `ArgumentList`, espaços e falhas de permissão foram cobertos por testes.
- **Homologação prática:** rede física, Wi-Fi, VPN, navegador padrão e testes públicos de velocidade continuam sob responsabilidade exclusiva do proprietário.
- **Acessibilidade:** validação manual com Narrador/NVDA e percurso completo de teclado não foi executada nesta etapa; inspeção de XAML, nomes acessíveis, estados textuais, temas e tamanhos de alvo foram preservados.
- **Teste intermitente do atualizador (07A):** não reproduzido; causa raiz permanece indeterminada/arquivada conforme orientação de não declarar correção sem evidência.

## 9. Estado do Git e preservação

- Commit local de implementação e testes: `9eb56439c2177f2b11a45dc895c39f7a21ca056e` na branch `feature/network-internet`. Este relatório foi atualizado com o hash no commit imediatamente seguinte.
- Sem push, sem merge na `main`, sem tag, sem release, sem alteração da versão oficial e sem início da versão 1.2.0.
- `main`, a tag `v1.0.2`, o site oficial e o PR do WinGet não foram alterados.
