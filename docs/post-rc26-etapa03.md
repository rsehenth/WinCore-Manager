# RC.27 — 03 — Investigação de arquivos, pastas e atalhos

A implementação está no commit local 90e2840c502349d3be5cc2f5758edc8283c7e0d4 da branch feature/post-rc26-improvements. O commit cdf5ecfde1af163711800279fc9e592185349cf2 ajusta exclusivamente a restauração da ACL na fixture de acesso negado. O ponto de partida foi a Etapa 02 aprovada, 4717e1bd82fd7fcbbc35a49e0adb7e024588c6ea, sobre a RC.26 pública f3f692d89d6aaae8b6ccb7db1ee8de22d169dbbd. A versão declarada continua em 1.0.0-rc.26. [Roadmap](post-rc26-roadmap.md) · [Backlog](post-rc26-backlog.md)

## Arquitetura

- O fluxo pós-nativo conserva a confirmação da desinstalação e a oferta de investigação. A investigação de arquivos, pastas e atalhos e a verificação da elegibilidade anterior executam em até duas linhas de trabalho. A primeira reaproveita o snapshot da Etapa 02 em memória. A segunda mantém as condições e fingerprints para a seleção que já existia. Se o inventário falhar, os arquivos podem aparecer para consulta e a seleção fica indisponível.
- As fontes têm saída própria com escopo, estado, número de sondagens e duração. O motor agrupa os resultados por caminho canônico com comparação sem distinção de maiúsculas. Cada achado guarda origem, identidade do produto e do objeto, relações com pai e filhos, metadados, tamanho lógico do arquivo e fatores de proteção. Pastas não acumulam os bytes de seus descendentes. Hard links aparecem protegidos e ficam fora da soma. Uma evidência derivada mantém o vínculo com a pista original. A quantidade de pistas não altera a elegibilidade.
- A travessia usa os guardas Win32 já empregados para leitura e quarentena. Mantém os ancestrais fixados durante as sondagens, bloqueia reparse points, recusa raízes estruturais e confronta os candidatos com o inventário antes e depois da desinstalação. A investigação registra alterações detectadas durante a leitura e reconfere os caminhos com evidência direta ao final. A leitura de PE e de atalhos usa arquivos locais verificados. A leitura de atalhos usa o destino bruto do ShellLink e não chama Resolve.
- Cada fonte de arquivos tem até 1,5 s de orçamento cooperativo e até 4.096 sondagens. Uma árvore candidata desce até seis níveis e registra o limite ao encontrar uma pasta além da fronteira. Atalhos são procurados até quatro níveis abaixo de cada raiz. O progresso informa a fonte ou fase. Acesso negado, redirecionamento, timeout e cancelamento conservam os achados já coletados. Uma chamada do SO em andamento pode atrasar a devolução do controle.

[Composição do fluxo](../src/WinCoreManager/Services/Uninstaller/PostUninstallResidues.cs) · [Motor](../src/WinCoreManager/Services/Uninstaller/ResidueFileInvestigator.cs) · [Evidência tipada](../src/WinCoreManager/Services/Uninstaller/ResidueInvestigationEvidence.cs) · [Fontes](../src/WinCoreManager/Services/Uninstaller/ResidueInvestigationSources.cs)

## Fontes e reaproveitamento

| Fonte | Cobertura nesta etapa |
| --- | --- |
| Instalação e inventário | InstallLocation, DisplayIcon, UninstallString, QuietUninstallString e consulta MSI por ProductCode e contexto. Caminhos registrados podem apontar para outro volume fixo. O comando de desinstalação fornece uma pista de local nos layouts reconhecidos de NSIS, Inno e Squirrel. O caminho do instalador conserva sua categoria própria. |
| Snapshot | Locais, identidades de arquivo e diretório, metadados PE, IDs declarativos WinGet e oficiais MSIX, alvos de App Paths, serviços, tarefas, Registro e atalhos. Referências históricas continuam identificadas como tais. Ausência, expiração e captura parcial aparecem na cobertura. |
| Pastas conhecidas | Program Files nas duas arquiteturas, ProgramData, AppData Local, LocalLow e Roaming, Local\Programs, combinações exatas de fabricante e produto e a projeção VirtualStore de uma instalação registrada. A busca usa nome exato ou alias ligado à evidência. |
| Distribuição e nomes alternativos | Dados do usuário do MSIX por PackageFamilyName, pacotes portáteis WinGet pelo ID declarado, nomes internos e originais do recurso de versão do PE, e manifesto Electron solto em resources\app\package.json, com productName associado ao produto. |
| Atalhos | Menu Iniciar, desktop e pastas de inicialização do usuário e da máquina. Um atalho quebrado pode aparecer se o destino ainda corresponder a uma referência verificável. Um nome parecido ou o fato de estar sob o mesmo fabricante não basta para associar o alvo. |

O estudo da Etapa 01 orientou as fontes explícitas e a mesclagem de evidências no estilo de JunkManager/IJunkCreator, as raízes dirigidas de CommonDriveJunkScanner e o uso de pistas do instalador, PE e atalhos. O código reaproveita o separador de comandos derivado do BCU, a normalização do ResidueDetectionEngine, o ResidueNameMatcher, a leitura MSI, os guardas de arquivos e o leitor ShellLink do WinCore. A atribuição BCU existente segue no código e no pacote. Revo foi referência funcional. [Estudo da Etapa 01](post-rc26-roadmap.md#bulk-crap-uninstaller) · [Atribuição BCU](../distribution/Licencas/NOTICE-BCUninstaller.md)

## Antes e depois

As duas versões abaixo recebem as mesmas fixtures e o mesmo snapshot capturado na execução do teste. A coluna anterior executa a sondagem pós-nativa estreita preservada pelos testes de regressão. A coluna atual mede a investigação nova isolada das verificações legadas em paralelo. Os tempos são amostras de uma execução Windows Release e incluem o custo de percorrer e classificar o conteúdo. As métricas por fonte e a lista de achados estão em fixture-metrics.json.

| Cenário sintético | Sondagem anterior | Investigação atual | Cobertura medida |
| --- | ---: | ---: | --- |
| vMix em Program Files (x86) e ProgramData | 2 itens, 3,01 ms | 12 itens, 29,32 ms | 54 sondagens e 72 bytes únicos. Oito arquivos e quatro pastas, incluindo executável, DLL, configuração, log, backup, licença, driver potencial e arquivo desconhecido. Pastas mistas mantêm evidência individual. |
| Streamlabs sem InstallLocation | 0 itens, 2,63 ms | 10 itens, 37,72 ms | 73 sondagens e 94 bytes únicos. A pista NSIS alcança Local\Programs\streamlabs-obs. O manifesto explica o alias slobs-client em Roaming. A investigação também encontra o candidato de LocalLow. O bootstrapper sem vínculo e o vizinho de nome parecido ficam fora dos resultados. |

Os quatro locais exatos consultados em modo de leitura no host estavam ausentes na hora da sondagem. Os números da tabela são de laboratório. A inspeção de instalações reais pelo proprietário permanece pendente. [Fixtures](../tests/WinCoreManager.Tests/Rc27FileInvestigationTests.cs)

## Validação

Evidências em D:\Testes\WinCoreManager-Evidence\post-rc26\03-investigacao-arquivos.

- Testes direcionados da Etapa 03 com 19 aprovados, zero reprovados e zero ignorados, inclusive após corrigir a restauração da ACL da fixture. Incluem recursos PE reais, MSI simulado com raiz no volume fixo E:, MSIX/WinGet, Menu Iniciar aninhado com destino removido, dados mistos, concorrência, reparse points, hard links, acesso negado e preservação de resultados parciais. A criação de symlink nativo via Win32 retornou 1314. A prova executou uma junction Win32 e um symlink real DrvFs criado no NTFS pelo Ubuntu WSL. Logs etapa03.trx e etapa03-final.trx.
- As regressões incluem a Etapa 02, inventário, desinstalação, resíduos, quarentena, Histórico, localização e navegação WPF. O primeiro arranjo registrou seis falhas em testes que leem arquivos-fonte porque os binários estavam fora da árvore da solução. A repetição com uma cópia arquivada do commit passou nesses testes e registrou uma divergência de idioma no teste paralelo que usa o singleton de localização. O controle isolado passou nos quatro casos da classe. Com as coleções serializadas, a rodada de aceite passou nos 876 casos, com zero falhas e zero ignorados. Logs regressions.log, regressions-final.log, localization-control.trx e regressions-serial.trx.
- Quatro builds Release distintos com SDK 10.0.404, -warnaserror, saídas independentes e zero avisos ou erros. Projetos WinCoreManager.sln, VisualHarness, PortableReleaseVerifier e NebulaFeaturesHarness.Tests. O harness Nebula também executou 54 casos. Os logs build-*.log registram os projetos e comandos.
- O pacote de laboratório autocontido win-x64 usa runtime 10.0.15 e está em portable-win-x64. O pacote é local e sem assinatura. O verificador de layout executado pelo EXE retornou 0 após aplicar a normalização WebView2 do procedimento de release. Os 307 hashes do manifesto foram conferidos. O smoke separado abriu a janela principal de 1280 × 820, verificou a árvore de controles via UI Automation e encerrou com WM_CLOSE e código 0 nos dois idiomas. As cópias de smoke usaram dados portáteis próprios e a opção --updated-from com a versão atual para pular a manutenção de inicialização. Logs portable-layout.log, portable-smoke-ui.log e portable-sha256.txt.
- Graphify incremental executado com uv tool run --from graphifyy graphify update . e consulta às rotas novas. 19.480 nós, 62.121 arestas e 535 comunidades após o ajuste de teste. O parser registrou extração parcial no benchmark preexistente e listou arquivos que não produzem símbolos. Logs graphify-update.log, graphify-update-final.log, graphify-query.log, GRAPH_REPORT.md e graphify-sha256.txt.

| Binário do portátil | SHA-256 |
| --- | --- |
| WinCoreManager.exe | F50EFCF0589C929EA1DBE01D7577C7FC96740B93329596B8F33B9B110C6C9DD4 |
| WinCoreManager.dll | 5C2E31CFFA6D8F5554E289E9F8E30EB24CB7E20FC436EB2A0157FC8CC4DD7922 |

## Limites e próxima etapa

O motor investiga raízes dirigidas e volumes apontados por evidência. A cobertura atual alcança o perfil ativo, pacotes conhecidos e as fontes de máquina acessíveis. Manifestos dentro de ASAR, pacotes Squirrel opacos, outros perfis, atalhos com launchers indiretos e escopos personalizados sem uma pista verificável podem exigir novas fontes. A classificação de driver indica um possível componente a preservar. A atividade do driver e a propriedade exclusiva ficam para a política da Etapa 05. A identidade atual é observacional e precisa ser revalidada antes de qualquer mutação futura.

A política do executor bloqueou a exclusão de três diretórios descartáveis após a verificação de propriedade, processos e reparse points. Permanecem em D:\Testes\Temp\WinCoreManager\rc27-etapa03-01a26464, E:\WinCoreManager-Etapa03-01a26464 e C:\Users\sehen\AppData\Local\Temp\WinCoreManager-Etapa03-01a26464. As permissões temporárias das fixtures foram revertidas e o link DrvFs da sondagem foi removido. O registro está em temporary-cleanup.log.

A próxima entrega é **04 — Registro multi-hive/multi-view**, em sessão nova, com GPT 6.2 Sol, raciocínio Extra High e complexidade muito alta. A etapa atual tem complexidade alta. Sessão de trabalho 01a26464-a312-7602-87b9-3e02cf1736fd.
