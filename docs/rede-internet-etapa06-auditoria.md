# Etapa 06 — Auditoria técnica independente do ciclo Rede e Internet e Informações de Drivers

## 1. Resumo executivo

A auditoria cobriu os quatro commits entre `eeb2c440` (`v1.0.2 Stable`) e `8f25b72` no worktree `D:\Testes\Worktrees\WinCoreManager\network-internet`, branch `feature/network-internet`. O estado inicial conferiu: HEAD `8f25b72179c14bf32ee256dc5b60d5f806adb97f`, working tree limpo, base estável preservada.

Não foi encontrado problema **crítico** nem **alto**. Foram encontrados e corrigidos seis problemas médios ou baixos:

- a ferramenta `tools/VisualHarness`, que gera as capturas do README, deixou de compilar com a remoção do Atualizador de Drivers;
- a resolução local de nomes NetBIOS e mDNS aceitava respostas de qualquer origem, e o mDNS podia sair por outra interface;
- a limpeza dos históricos de Scanner e DNS deixava uma falha de E/S chegar ao tratador fatal do Dispatcher;
- a primeira leitura do inventário de drivers não podia ser cancelada;
- 146 chaves de tradução estavam órfãs nos três idiomas;
- dois testes comparavam caminhos de TEMP diferenciando maiúsculas.

Ficaram pendentes oito itens baixos ou informativos, nenhum bloqueante. O motor DNS, o codec, o planejador e os gates resistiram às verificações. O Atualizador de Drivers foi removido de fato, e não apenas ocultado da interface. Recomenda-se prosseguir para a homologação manual da Etapa 07 (seção 9).

## 2. Escopo efetivamente auditado

Leitura integral do código:

- **Scanner:** `IpRangePlanner`, `NetworkDiscoveryService`, `NetworkProbes`, `NeighborTableService`, P/Invoke e layout de `MIB_IPNET_ROW2`/`SOCKADDR_INET`, `HostnameResolutionService`, `OuiVendorDatabase`, `MacAddress`, `NetworkWebLauncher`, `NetworkHistoryStore`, `NetworkReportExporter` (CSV/TXT), trecho de execução e finalização de `NetworkScannerViewModel`.
- **DNS:** `DnsWireCodec`, `DnsTransport`, `DnsClassicTransport`, `DnsEncryptedTransport`, `DnsBenchmarkEngine`, `DnsBenchmarkPlanner`, `DnsRanking`, `DnsDiagnostics`, `DnsCatalog`, `dns-catalog.json`, salvamento e limpeza dos históricos.
- **Drivers:** `DriverInformationInventory`, `DriverInformationViewModel`, `DriverInformationReport`, alterações em `HardwareViewModel`/`HardwarePage`, `AdministratorRestart`, `App.xaml.cs`, `MainWindow.xaml.cs` e `MainWindow.Shutdown.cs`.
- **Integração:** `NetworkOperationGate`, `NetworkSocketGate`, gate do benchmark de rede em `BenchmarkViewModel`, registro de DI e encerramento.
- **Licenças:** `THIRD-PARTY-NOTICES.md`, `distribution/Licencas` (DNS Hop, DnsClient.NET/Heijden.Dns, StellarHub, AVISOS), README e cabeçalhos de atribuição.
- **Ferramentas:** compilação de `tools/VisualHarness`, `tools/NebulaFeaturesHarness` e `tests/NebulaFeaturesHarness.Tests`, que estão fora da solução.

Análise automatizada: referências remanescentes ao Atualizador e paridade e orfandade das chaves `.resx`, comparadas com a árvore da base `eeb2c440`. A busca por escrita de configuração de rede do Windows (netsh, `SetDNSServerSearchOrder`, `Win32_NetworkAdapterConfiguration`, rotas, registro `Tcpip`) não encontrou nada no código novo.

Não houve varredura de rede física, consulta DNS pública, busca de drivers nem alteração de configuração do Windows. Os relatórios 03, 04, 05B e 05C foram usados como evidência. Não existem relatórios das Etapas 02 e 05D em `docs/`.

## 3. Achados por severidade

### Corrigidos

| ID | Severidade | Complexidade | Local (antes da correção) | Evidência e impacto | Reprodução |
| --- | --- | --- | --- | --- | --- |
| C-01 | Médio | 2 | `tools/VisualHarness/DriverDownloadCapture.cs`, `DriversValidationCapture.cs`, `ReadmeCapture.cs:82-83,151-156,457-484`, `FunctionalNebulaCapture.cs:17-23,29,77-87,95`, `Program.cs:48,388-392` | `dotnet build tools/VisualHarness` falhava com 21 erros CS0246 (`IDriverPlatform`, `InstalledDriver`, `DriverSearch`…). O gerador de capturas do README (`--readme`) ficou inutilizável. O modo `functional-nebula --driver-online 1` ainda previa consulta real ao Windows Update. A ferramenta fica fora da solução, então o build Release não detectava a quebra. | Sim, determinística |
| C-02 | Médio | 3 | `Services/Network/Scanner/HostnameResolutionService.cs:83-129` | O NetBIOS usava socket UDP não conectado e não conferia o ID de transação: qualquer host do enlace podia nomear o alvo. O mDNS era enviado pela interface multicast padrão do Windows. Em máquina com várias interfaces (VPN, Hyper-V, Wi-Fi e Ethernet com sub-redes sobrepostas), a consulta podia sair pela rede errada e o nome de outro host seria atribuído ao alvo. Qualquer respondente era aceito. | Por análise de código. A interface multicast padrão depende da tabela de rotas |
| C-03 | Baixo | 1 | `Views/NetworkHistoryWindow.xaml.cs:60`, `Views/DnsHistoryWindow.xaml.cs:138` | `Clear()` grava com `File.Move`. Arquivo bloqueado ou pasta somente leitura gera `IOException` ou `UnauthorizedAccessException` sem tratamento no handler WPF. O erro chega a `OnDispatcherUnhandledException`, que mostra o erro fatal e pode encerrar o aplicativo. O teste novo comprova a exceção com o arquivo bloqueado. | Sim, com o arquivo bloqueado |
| C-04 | Baixo | 1 | `ViewModels/DriverInformationViewModel.cs:52` | `OpenAsync` chamava `RefreshAsync(CancellationToken.None)` fora do comando. Na primeira abertura da aba, a leitura WMI (timeout de 15 s por consulta) mostrava o botão Cancelar desabilitado, porque `RefreshCancelCommand` só funciona com o comando em execução. | Sim (teste novo) |
| C-05 | Baixo | 2 | `Localization/Strings*.resx` | 137 chaves do Atualizador ficaram sem uso após a Etapa 05B (`Drivers.*` de ofertas, download e backup, `Functional.Driver*`, `Shutdown.OpDriver*`, `About.FeatureDriversDetails`, `Functional.Drivers`…). Nove chaves `Network.*` criadas no ciclo nunca foram usadas. O texto antigo descrevia instalação de drivers e podia ser reutilizado por engano. | Sim (análise contra a base) |
| C-06 | Baixo | 1 | `tests/.../PostRc23Etapa4Tests.cs:215`, `ResidueHardeningTests.cs:909` | As asserções comparavam caminhos com distinção de maiúsculas. O Windows devolve a grafia física (`D:\Testes\temp`) e o TEMP configurado era `D:\Testes\Temp`. O produto já compara esses caminhos com `OrdinalIgnoreCase` (`AdministratorRestart.cs:228`, `ElevatedMaintenanceRunner.cs:55`, `WindowsStartupRegistration.cs:322`). Não havia defeito de produto. | Sim (05C e esta etapa) |

### Pendentes

| ID | Severidade | Complexidade | Local | Evidência e impacto | Reprodução |
| --- | --- | --- | --- | --- | --- |
| P-01 | Baixo | 3 | `NetworkHistoryStore.cs:88-97`, `DnsBenchmarkHistoryStore.cs:220-226` | `Read()` trata `IOException` e `UnauthorizedAccessException` transitórias, como um bloqueio de antivírus ou backup, como corrupção. O histórico vai para `.bad` e sobrescreve o `.bad` anterior. Em seguida, `Save()` grava uma lista contendo apenas a execução nova. O histórico anterior some da interface, sem exclusão física imediata. | Por análise. Depende de bloqueio concorrente |
| P-02 | Baixo | 4 | `NeighborTableService.cs:258-290`, `NetworkDiscoveryService.cs:258-262` | `ResolveIpNetEntry2` e o fallback `SendARP` são síncronos e não canceláveis. Para hosts sem resposta, podem bloquear segundos por alvo, nos 32 workers e em threads do pool. Cancelar ou fechar o aplicativo pode levar alguns segundos, e o pool sofre pressão. | Por análise. Medir na Etapa 07 |
| P-03 | Informativo | 2 | `NetworkAdapterCatalogService.cs:183`, `DnsBenchmarkPlanner.cs:56-63` | O Windows pode listar `fec0:0:0:ffff::1..3` como DNS IPv6 de adaptadores sem DNS IPv6 configurado. Esses endereços entram como "DNS atual", falham (fail-fast) e ocupam vagas do limite de 100. O resultado é honesto, mas ruidoso. | Não verificada neste host |
| P-04 | Informativo | 1 | `Assets/Network/dns-catalog.json` (`quick: true`) | O modo Rápido mede apenas Cloudflare e Google, ambos sem filtro. A recomendação nesse modo só pode escolher entre os dois. O ranking em si depende só das medições: confiabilidade, mediana, jitter, P95, diagnósticos e chave estável, sem peso por provedor. Convém informar a composição do preset na interface ou ampliá-lo. | Determinística |
| P-05 | Informativo | 2 | `NeighborTableService.cs:277`, `IpRangePlanner.cs:182`, `NetworkDiscoveryService.cs:78` | `SendARP(destination, 0)` escolhe a interface pela rota. Com `InterfaceIndex == 0`, o planejador IPv6 e o cache inicial aceitam vizinhos de todas as interfaces. Só afeta adaptadores sem índice ou sub-redes sobrepostas. | Rara |
| P-06 | Informativo | 2 | `tools/NebulaFeaturesHarness` (`Views/DriversView.xaml`, `Contracts.cs`, `SampleData.cs`, `.resx`) | O protótipo de design ainda contém uma maquete do Atualizador, em memória e sem acesso ao Windows. Compila (0 erros) e não faz parte do produto. Mantido porque a remoção de ferramentas legadas exige decisão do proprietário. | — |
| P-07 | Informativo | — | `NetworkScannerViewModel.cs:520-561` | O histórico do Scanner grava IPs, MACs e nomes ao fim de cada varredura, ao contrário do DNS, que só grava por ação explícita. É local, sanitizado, limitado a 20 execuções e 8 MB, e pode ser limpo. Confirmar se essa política é a desejada. | — |
| P-08 | Informativo | — | Testes | A diferença histórica entre os filtros de 93 e 95 testes fica **arquivada sem reprodução**, conforme o AGENTS.md: o TRX da rodada de 93 não existe, nenhum teste do Scanner mudou entre 03 e 04 e não surgiu evidência nova. Não foi reinvestigada. | Não |

Itens verificados sem achado:

- O planejador IPv4 restringe à sub-rede do adaptador, com até 4.096 alvos (`span > max+2` e contagem final).
- O IPv6 não enumera prefixos: usa endereços próprios, gateways e vizinhos da interface, e uma faixa personalizada IPv6 é recusada.
- MAC localmente administrado suprime o fabricante, e não há base OUI real incorporada.
- O layout P/Invoke confere com `MIB_IPNET_ROW2` (88 bytes, tabela no offset 8), com `FreeMibTable` sempre chamado.
- Os parsers NetBIOS e mDNS têm limites e ponteiros com no máximo 16 saltos.
- O CSV protege contra fórmulas.
- O lançador web aceita somente http e https para o IP detectado e a porta 80 ou 443.
- O DNS limita a 100 candidatos após deduplicação, 5.500 consultas e 24 operações simultâneas, verificados no planejador e de novo no motor.
- UDP usa socket conectado com ID aleatório; DoH usa ID 0; a pergunta é conferida.
- Ponteiros de compressão só apontam para trás e para inícios já lidos; truncamento e respostas malformadas viram falha classificada.
- DoH não segue redirecionamento, não usa proxy nem cookie, exige status 200 e o tipo de mídia, e limita o corpo a 65.535 bytes.
- DoT e DoH validam cadeia, revogação e hostname, com TLS 1.2 ou 1.3, e conectam ao IP escolhido sem DNS do Windows para bootstrap.
- Cancelamento e descarte de sessões estão no `finally` do motor.
- A estatística usa P50 e P95 interpolados e desvio amostral, e exclui amostras com estabelecimento de sessão.
- Os grupos de ranking separam protocolo, família e política de filtragem.
- O módulo não aplica, restaura nem altera DNS, DHCP, rotas ou adaptadores; a recomendação é só de cópia.
- A exclusão mútua entre Scanner, DNS e benchmark de rede funciona pelo `NetworkOperationGate`, e o fechamento cancela o Scanner e o DNS e aguarda `DnsBenchmarkEngine.ShutdownAsync`.

### Remoção do Atualizador de Drivers

Não restam serviço, executor, callback do WUA, registro de DI, item de navegação, operação de encerramento ou handoff do Atualizador no produto.

`AdministratorPage` reserva o valor 2. `AdministratorHandoff.Parse` recusa `Drivers`, `2` e qualquer quinto argumento fora de `ResidueCleanup`, por `Enum.IsDefined` e por igualdade textual. A prova de identidade voltou a ser sempre o hash do SID do usuário, e o atalho por token do fluxo de drivers foi removido. Os demais destinos e o payload de resíduos foram preservados.

Não há rotina que apague backups, INF, históricos ou journals antigos.

`DriverSetupApi`, Windows Update, `AppCategory.Drivers`, SensorHost e SensorSetup continuam presentes. A aba nova é somente leitura (SetupAPI e WMI). Ela não classifica drivers por idade e trata assinatura como "informada pelo Windows". Falhas de WMI marcam resultado parcial, e registros conflitantes são descartados. Os atalhos para o Gerenciador de Dispositivos e o Windows Update exigem clique do usuário.

### Proveniência e licenças

- **DNS Hop (GPL-3.0):** os cabeçalhos dos arquivos adaptados e `NOTICE-DNSHop.md` citam origem e commit.
- **DnsClient.NET 1.8.0 (Apache-2.0):** `DnsClassicTransport.cs` declara origem, copyright e modificações. Licença e atribuição MIT a Heijden.Dns estão em `Licencas/`. Apache-2.0 é compatível com a GPLv3.
- **StellarHub:** o aviso foi reduzido ao inventário somente leitura, com cabeçalho em `DriverInformationInventory.cs`.
- **Angry IP Scanner:** nenhuma ocorrência de código, nomes de tipos ou ativos. O NetBIOS Node Status segue o formato da RFC 1002.
- A GPL-3.0 e os avisos de terceiros foram preservados.

## 4. Correções simples implementadas

- **C-01:** removidos os modos `drivers-readonly`, `driver-download` e o bloco de drivers do `functional-nebula`, a página `drivers` da captura do README, o fixture `DemoDrivers` e os arquivos `DriverDownloadCapture.cs` e `DriversValidationCapture.cs`, que só exercitavam o recurso removido. O restante da ferramenta foi mantido e o histórico continua no Git.
- **C-02:** o NetBIOS usa socket conectado (o Windows descarta datagramas de outra origem) e confere o ID `0x4E42`. O mDNS define `IP_MULTICAST_IF` como o endereço local que roteia até o alvo; se a rota não for encontrada, não consulta. Respostas de origem diferente do alvo são ignoradas até o timeout.
- **C-03:** `try/catch` de `IOException`/`UnauthorizedAccessException` em `OnClearClick` das duas janelas, com registro em `DiagnosticTrace` e mensagem `Network.History.ClearFailed` nos três idiomas.
- **C-04:** `OpenAsync` passa a executar `RefreshCommand`.
- **C-05:** 146 chaves removidas de `Strings.resx`, `Strings.en-US.resx` e `Strings.es.resx`. A paridade foi conferida: 5.577 chaves por idioma, com o XML válido.
- **C-06:** `Assert.Equal(..., ignoreCase: true)`, coerente com a semântica do NTFS e do produto.

Possíveis regressões:

- **C-02:** um proxy mDNS (Bonjour Sleep Proxy) ou um dispositivo que responda de outro IP deixa de nomear o host. O comportamento conservador é intencional, pois é melhor não exibir um nome do que atribuir um nome errado.
- **C-05:** código futuro que referencie as chaves removidas exibiria a própria chave. Nenhuma referência existe em `src`, `tests`, `tools` ou `scripts`.
- **C-01:** as capturas do Atualizador deixam de existir.

## 5. Problemas pendentes, por prioridade

1. **P-01 (Baixo, 3).** Distinguir corrupção (`JsonException`, `NotSupportedException`, tamanho) de falha transitória de E/S. Só a primeira deve ir para quarentena. A segunda deve ser propagada a `Save`, `Clear` e `Load`, cujos chamadores já tratam `IOException`. Testes: arquivo bloqueado em `Load`, `Save` e `FindPreviousEquivalent` nos dois stores. Modelo recomendado: Sonnet 5.5.
2. **P-02 (Baixo, 4).** Medir na Etapa 07 o tempo de cancelamento numa /24 com poucos hosts. Se passar de cerca de 3 s, isolar a resolução nativa com timeout por alvo ou limitar a concorrência dessa fase. Testes: fake nativo bloqueante e cancelamento. Modelo recomendado: Opus 5.5.
3. **P-03 (Informativo, 2).** Excluir `fec0:0:0:ffff::/64` dos DNS atuais, depois de confirmar o caso no equipamento do proprietário. Modelo recomendado: Sonnet 5.5.
4. **P-04 (Informativo, 1).** Decisão de produto: explicar ou ampliar o preset Rápido.
5. **P-05 (Informativo, 2).** Passar o índice ou o endereço de origem ao fallback ARP e exigir interface conhecida para vizinhos IPv6.
6. **P-06 e P-07.** Decisões do proprietário: aposentar a maquete do NebulaFeaturesHarness e definir a política de gravação automática do histórico do Scanner.

## 6. Testes e evidências

Evidências em `D:\Testes\Temp\WinCoreManager\etapa06-auditoria-0627` (TEMP físico `D:\Testes\temp`).

| Verificação | Resultado |
| --- | --- |
| `dotnet build tools/VisualHarness` antes da correção | 21 erros CS0246 |
| `dotnet build tools/VisualHarness -warnaserror` depois da correção | 0 erros, 0 avisos |
| `NebulaFeaturesHarness` e `NebulaFeaturesHarness.Tests` | 0 erros, 0 avisos (sem alteração) |
| Build Release da solução com `-warnaserror` | 0 erros, 0 avisos (refeito após a última correção) |
| Bateria dirigida (Network, Dns, DriverInformation, Localization, AdministratorRestart, NebulaPresentation, AppHubAbout, Shutdown, BenchmarkTests e os dois testes de TEMP) | 262/262 aprovados (`dirigidos.trx`) |
| Os dois testes de TEMP com `TEMP=TMP=D:\Testes\Temp\…` | 2/2 aprovados (`temp-maiusculo.trx`). Na 05C, falhavam nessa condição |
| Suíte integral, serial, TEMP padrão | 3.984 aprovados, 4 falhas, 30 ignorados, total 4.018, em 11 min (`suite-integral.trx`). As falhas e os ignorados excedentes estão explicados abaixo da tabela |
| Testes dirigidos após C-03 | Após recompilar: 240/243 em Network, Dns, DriverInformation, Localization, DualDistribution e Rc27Stage10 (`pos-c03.trx`). A falha do teste novo de histórico foi corrigida: a asserção passou a aceitar `UnauthorizedAccessException`. Em seguida, 57/57 em NetworkHistoryExport, Localization e DualDistribution (`pos-c03b.trx`). As outras 2 falhas são de Rc27Stage10 (KTM) |

Leitura da suíte integral:

- **`LocalizationTests.Resources_have_unique_keys_matching_placeholders_and_valid_references`:** artefato de sequência desta auditoria. A chave `Network.History.ClearFailed` entrou no `.resx` depois do build usado pela suíte. O teste passou após a recompilação (`pos-c03.trx`, `pos-c03b.trx`).
- **`DualDistributionTests.Tampering_with_any_installed_update_input_refuses_preparation(setup.exe.sig)`:** um arquivo ficou na pasta temporária do teste. Não se reproduziu em duas reexecuções, e o código de atualização não mudou desde a base. Fica arquivado como não reproduzido, sem declarar correção. Risco residual: possível instabilidade de limpeza de arquivo temporário (antivírus ou indexação).
- **`Rc27Stage10IntegrationTests.NativeFixtureFlowsFromInventoryThroughHistoryAndExplicitDiscard` (Streamlabs e vMix):** a mensagem do produto é "Tente remover quando as transações do Registro (KTM) estiverem disponíveis". O host devolveu `RegOpenKeyTransactedW 6801` nesta sessão. A condição ambiental já era conhecida e não tem relação com o ciclo, que não toca o Registro.
- **21 ignorados a mais que os nove habituais:** todos são `Rc27SelectiveExecutionTests`/`Stage08` com o motivo `KTM unavailable on HKCU now (RegOpenKeyTransactedW 6801)`. É a mesma condição ambiental. Os nove habituais aparecem com os motivos de sempre.
- O total passou de 4.016 para 4.018 com dois testes novos. O terceiro teste novo, de histórico, foi criado depois e roda nas baterias dirigidas.

Testes novos:

- `Netbios_reply_with_another_transaction_id_is_rejected_and_mdns_uses_the_route_to_the_target`
- `First_read_on_opening_the_tab_can_be_cancelled`
- `Clearing_a_locked_history_reports_an_io_error_that_the_window_must_handle`

Os nove ignorados continuam condicionados e as proteções seguem ativas. São eles: três de disco real (`WINCORE_REAL_DISK_IO`), três de quarentena entre volumes NTFS distintos, `Stage07C` entre volumes, `Stage07C` de link simbólico (requer elevação ou modo de desenvolvedor) e `Stage13A` (laboratório elevado com opt-in). Nenhum foi forçado.

Limitações:

- C-02 não tem teste de socket ponta a ponta; a filtragem por socket conectado é comportamento da plataforma.
- C-03 não tem teste de interface porque a confirmação é um diálogo modal sem ponto de injeção; o teste cobre o contrato do store.
- Nada foi exercitado em rede física.

## 7. Arquivos alterados

- `src/WinCoreManager/Services/Network/Scanner/HostnameResolutionService.cs`
- `src/WinCoreManager/ViewModels/DriverInformationViewModel.cs`
- `src/WinCoreManager/Views/NetworkHistoryWindow.xaml.cs`, `src/WinCoreManager/Views/DnsHistoryWindow.xaml.cs`
- `src/WinCoreManager/Localization/Strings.resx`, `Strings.en-US.resx`, `Strings.es.resx`
- `tests/WinCoreManager.Tests/Network/NetworkHostnameWebEtaTests.cs`, `Network/NetworkHistoryExportTests.cs`, `DriverInformationInventoryTests.cs`, `PostRc23Etapa4Tests.cs`, `ResidueHardeningTests.cs`
- `tools/VisualHarness/Program.cs`, `ReadmeCapture.cs`, `FunctionalNebulaCapture.cs`; removidos `DriverDownloadCapture.cs` e `DriversValidationCapture.cs`
- `docs/rede-internet-etapa06-auditoria.md` (este relatório)

## 8. Riscos residuais

- O comportamento em rede real (ICMP, ARP/NDP, NetBIOS, mDNS, portas) e em servidores DNS públicos só foi validado por testes com loopback e mocks. A homologação prática é do proprietário.
- C-02 pode reduzir a quantidade de nomes resolvidos por mDNS em redes com proxies.
- A revogação TLS online consulta autoridades certificadoras por conta do Schannel, como já documentado.
- P-01 e P-02 ficam abertos, com impacto limitado a histórico e tempo de cancelamento.
- As capturas do README produzidas a partir desta branch não terão a página do Atualizador. A página de Informações de Drivers ainda não foi incluída no `--readme`.

## 9. Recomendação

**Prosseguir para a homologação manual (Etapa 07).** Não há achado crítico ou alto aberto. Na homologação, conferir em especial:

1. nomes de host NetBIOS e mDNS em rede doméstica real, com e sem VPN ou Hyper-V ativos (C-02);
2. tempo de cancelamento de uma varredura /24 (P-02);
3. a presença de `fec0:…` entre os DNS atuais (P-03);
4. o botão Cancelar na primeira abertura de Informações de Drivers (C-04).

Nenhuma publicação deve ocorrer antes da conclusão da Etapa 07.

## 10. Estado final do Git

- Branch `feature/network-internet`, com um commit local criado sobre `8f25b72179c14bf32ee256dc5b60d5f806adb97f` contendo as correções e este relatório. O hash é dado por `git log -1`. Não houve push, tag, release, alteração de versão, do site oficial ou do PR do WinGet.
- `main`, a tag `v1.0.2` (`eeb2c440`) e os outros worktrees não foram alterados.
- Os artefatos descartáveis desta etapa foram removidos: a cópia da base para comparação e os builds das ferramentas. As evidências (`*.trx`, `suite-integral.log`) ficam em `D:\Testes\Temp\WinCoreManager\etapa06-auditoria-0627`.
- A Etapa 07 não foi iniciada.
