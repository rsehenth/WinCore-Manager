# RC.27 — Etapa 04 — Investigação multi-hive e multi-view do Registro

A descoberta pós-desinstalação mostra chaves, subchaves, valores nomeados e valores padrão na aba **Registro** de **Revisar resíduos**. A nova investigação é somente leitura. A seleção já existente conserva suas verificações, e os novos achados trazem evidências para a política de propriedade e consentimento da Etapa 05. [Roadmap](post-rc26-roadmap.md) · [Backlog](post-rc26-backlog.md)

## Origem e arquitetura

- Branch `feature/post-rc26-improvements`. Baseline pública `f3f692d89d6aaae8b6ccb7db1ee8de22d169dbbd`, partida aprovada `0d1cf3361641f86dd811a7a55cbae78e41001026`, versão declarada `1.0.0-rc.26`. Implementação `bdd9cae66e14a08e46d92b7e12ddca23768c3f11` e ajuste do resumo de cobertura `5de1f8f47ac729aa92d6dcbf51a4ca73b438c6b2`. O ajuste UTF-8 do resumo e a origem do portátil estão em `dcb6f11fbbe00d5379bb6c42a8bc377fc64cf8ce`. O arquivo `worktree-final.txt` nas evidências registra o hash completo do commit deste documento e o estado final.
- O snapshot é validado por versão, validade e SID da conta. O motor combina identidade ARP, ProductCode/contexto MSI, identidades MSIX e WinGet, comandos, caminhos, metadados PE, arquivos e diretórios atribuídos e referências de atalhos. O snapshot funciona como pista para uma leitura atual. Ausência de ARP, InstallLocation, Publisher, DisplayIcon ou ProductCode permite prosseguir com as fontes aplicáveis. [Etapa 02](post-rc26-etapa02.md) · [Etapa 03](post-rc26-etapa03.md) · [Identidade](../src/WinCoreManager/Services/Uninstaller/ResidueRegistryIdentity.cs)
- A leitura usa handles somente leitura, confere o caminho nativo resolvido antes de consultar valores e compara carimbo e contagens antes e depois da leitura. A identidade de um resultado é o caminho físico e o nome do valor, com comparação sem distinção de caixa. O nome vazio identifica o valor padrão. Os achados conservam raiz lógica, caminho físico, visão, SID pertinente, tipo nativo, relação pai/valor e razões tipadas. O Registro pode mudar após a observação. [Leitor](../src/WinCoreManager/Services/Uninstaller/ResidueRegistryInvestigationReader.cs) · [Motor](../src/WinCoreManager/Services/Uninstaller/ResidueRegistryInvestigator.cs)
- Razões incluem caminho exato de executável ou DLL identificada, diretório atribuído, instalador, ID de produto ou pacote, fabricante com produto, alias, histórico corroborado, vínculo a outra entrada e compartilhamento. Nome exato isolado permanece inconclusivo. Caminho de competidor e contêiner compartilhado são fatores explícitos. As razões são unificadas, sem pontuação cumulativa por repetição. Valores binários têm tipo identificado e o payload permanece fora da interpretação de caminhos. A evidência retém motivos e localização, sem dados brutos, argumentos de comandos, credenciais ou conteúdo pessoal.
- Fontes são executadas serialmente por alvo em uma tarefa assíncrona, com até duas linhas de trabalho no fluxo que também preserva a verificação existente. O resultado dos arquivos pode alimentar a investigação do Registro. Orçamentos cooperativos independentes de 1 s ou 2,5 s, 18.000 sondagens por fonte e 1.024 achados por alvo. Software desce dois níveis abaixo de um ramo de produto. O leitor limita a enumeração e o tamanho dos valores examinados. Uma chamada do SO em andamento pode atrasar o cancelamento. A cobertura expõe escopo, chaves abertas, valores consultados, candidatos, duração, acesso negado, indisponibilidade, limite, timeout, cancelamento e mudanças detectadas. Os totais por fonte contam operações observadas, inclusive uma chave lida por dois cruzamentos. [Fontes](../src/WinCoreManager/Services/Uninstaller/ResidueRegistryInvestigationSources.cs) · [Fluxo](../src/WinCoreManager/Services/Uninstaller/PostUninstallResidues.cs)

## Fontes e visões

| Fonte | Escopo e evidência |
| --- | --- |
| Software e VirtualStore | HKCU compartilhado, HKLM de 32 e 64 bits. Ramos do produto, alias e fabricante autorizado pela identidade. Chave de fabricante compartilhada rende valores atribuíveis. VirtualStore é consultado por produto/fabricante na origem de classes do usuário. |
| ARP, App Paths e aplicações registradas | ARP nas visões correspondentes. App Paths e RegisteredApplications nas visões compartilhadas. Caminhos exatos, ProductCode, registro ARP conhecido e vínculos a Capabilities. ARP remanescente aparece protegido. |
| Inicialização | Run, RunOnce e StartupApproved nas visões pertinentes. Aprovações por referência a nome de inicialização corroborado ou atalho histórico associado. Binário de aprovação aparece por nome e tipo. |
| COM, classes e shell | Origens físicas de HKCR em HKCU e HKLM. CLSID nas visões de 32 e 64 bits. ProgID, AppID, TypeLib, classes de aplicativo e comandos de protocolos, extensões, OpenWithProgids, extensões de shell e menus de contexto. A enumeração segue ramos e campos específicos. |
| HKU | Consulta pela projeção HKCU do SID atual, com identificação física HKU do usuário e `<SID>_Classes`. As outras contas ficam fora do escopo. Nenhum perfil é carregado nem há mudança de ACL. |
| MSI, MSIX, serviços e tarefas | Itens protegidos para consulta. ProductCode exato/empacotado e contexto MSI, entradas AppModel por identidade de pacote, ImagePath/ServiceDll no control set ativo e TaskCache por referência anterior correlacionada. Componentes MSI compartilhados, ações binárias de tarefas e bancos internos do instalador ficam fora da coleta de conteúdo. |

A identificação das visões segue as origens de HKCR e o redirecionador WOW64. A deduplicação mantém separadas as chaves de máquina efetivamente distintas em 32 e 64 bits. O laboratório validou x64 Windows. Mapeamentos ARM32, classes com dependência fora das tabelas consultadas e perfis de outras contas ficaram fora da validação. [Visões WOW64](https://learn.microsoft.com/en-us/windows/win32/winprog64/shared-registry-keys) · [Origens de HKCR](https://learn.microsoft.com/en-us/windows/win32/sysinfo/merged-view-of-hkey-classes-root)

O estudo do BCU no commit `30da609384c98ba6e35c6530129541ea4ff3970a` orientou a delimitação por fonte do JunkManager, os ramos Software/VirtualStore, o cruzamento COM e Capabilities e a separação entre chaves e valores. Foram reutilizados o empacotador MSI já atribuído, a normalização de caminhos, os guardas e as APIs existentes no WinCore. O código novo implementa o desenho no contrato atual. As licenças e atribuições existentes seguem no pacote. O Revo serviu de referência funcional para a apresentação de chaves, valores e itens individualizados. [Scanners BCU](https://github.com/Klocman/Bulk-Crap-Uninstaller/tree/30da609384c98ba6e35c6530129541ea4ff3970a/source/UninstallTools/Junk/Finders/Registry) · [Atribuições](../distribution/Licencas/NOTICE-BCUninstaller.md) · [Manual Revo](https://www.revouninstaller.com/online-manual/uninstaller/)

## Resultados de laboratório

| Fixture | Chaves consultadas | Valores consultados | Chaves candidatas | Valores candidatos |
| --- | ---: | ---: | ---: | ---: |
| vMix/StudioCoast, ARP ausente | 7 | 7 | 3 | 5 |
| Streamlabs Desktop, Electron/NSIS, sem InstallLocation | 10 | 6 | 1 | 5 |
| COM, classes, HKCR e visões | 32 | 16 | 4 | 5 |
| MSI, MSIX, serviço e tarefa | 15 | 4 | 4 | 1 |
| Acesso negado, mudança, redirecionamento e timeout | 3 | 2 | 1 | 2 |

O comparativo vMix passou de **0 para 8** achados na mesma fixture. O padrão registra separadamente o valor associado na chave StudioCoast e mantém ausente a chave inteira do fabricante. Outra instalação do mesmo fabricante, nome parecido, caminho de executável de outro produto, indireção e canários de dados pessoais/credenciais ficaram fora dos resultados. A fixture COM exercita o valor padrão, REG_NONE em associações e duplicidade entre visões. O cancelamento conserva resultados coletados e o snapshot de outro SID é sinalizado como indisponível. A fixture vMix levou cerca de 1,3 ms no motor em memória. As medições de laboratório incluem o custo do harness e variam por execução. [Fixtures](../tests/WinCoreManager.Tests/Rc27RegistryInvestigationTests.cs)

## Observação real somente leitura

O probe usou nome, fabricante quando disponível e caminhos esperados como hipóteses de consulta. O scanner releu as fontes do Windows no ambiente atual, sem reinstalação ou uso de um snapshot real do evento original. A evidência exporta tipos, localização associada e totais, sem conteúdo dos valores.

- **vMix** — um valor padrão REG_SZ em `HKLM\SOFTWARE\Classes\Applications\vMix64.exe\shell\Open\command`, visão compartilhada, com referência exata ao executável esperado. **27.366** chaves e **22.837** valores consultados em **1.224 ms**. A associação comprova a referência atual dentro da fonte consultada. A condição da instalação no momento do relato permanece indeterminada.
- **Streamlabs Desktop** — zero candidatos em **27.363** chaves e **22.836** valores consultados, em **938 ms**. Ambos os alvos tiveram acesso negado em parte da fonte de serviços. As fontes condicionadas a IDs ausentes aparecem como sem pista aplicável.
- Profundidade e campos de configuração são deliberadamente limitados. AppModel e MSI cobrem referências selecionadas. O vínculo de TaskCache a um registro atual depende do snapshot e do identificador da estrutura. A validação não foi uma homologação manual do desinstalador. Evidências em `real-surfaces-readonly.jsonl` e `probe.trx`.

## Validação e evidências

- **Regressão qualificada:** 471/471 aprovados, 0 falhas, com binários do commit do portátil e código-fonte no caminho esperado pela suíte. Inclui seis testes da Etapa 04, 19 da Etapa 03, oito da Etapa 02, inventário, resíduos, Registro, Histórico, quarentena e 35 verificações de localização e navegação. Os três testes de quarentena entre volumes usaram TEMP em D: e destino NTFS em E:. A fixture da Lixeira passou separadamente em TEMP no perfil. Logs `qualified-regressions.trx` e `recycle-qualified.trx`.
- **Regressão ampliada:** 1535/1540 aprovados, 5 falhas no ensaio iniciado com a primeira compilação. Os logs registram timeouts WPF de WinGet e atualização sob carga e uma divergência de recursos por descompasso entre código-fonte novo e binários anteriores. O controle dos dois casos WinGet retornou 2/2. Em Atualizações, o cenário `restart` passou no controle e `claimed` ainda atingiu o prazo de 25 s, depois passou em 10 s quando executado isoladamente. O binário preservado da Etapa 03 passou nos dois cenários. Um controle A/B manteve o mesmo harness e a mesma pasta e alternou apenas a aplicação e os recursos. `claimed` passou com os dois binários. A localização passou na rodada qualificada. A divergência paralela histórica da Etapa 03 permanece aberta. Consulte `regressions-final.trx`, `winget-timeout-control.trx` e `updates-*.trx`.
- **NebulaFeaturesHarness.Tests:** 54/54 aprovados.
- **Quatro builds Release:** solução, VisualHarness, PortableReleaseVerifier e NebulaFeaturesHarness.Tests com `-warnaserror --no-incremental`, zero erros e avisos. Logs `build-qualified-*.log`.
- **Portátil e smoke:** o verificador do EXE retornou 0, com 311 hashes do manifesto conferidos. PT-BR e EN-US exercitaram abertura real da janela, identificação do texto de navegação, encerramento via WM_CLOSE, SQLite de laboratório e processos residuais. Logs `portable-qualified-layout.log` e `portable-qualified-smoke-ui.log`.

Portátil autocontido win-x64, runtime .NET 10.0.15, sem assinatura, em `D:\Testes\WinCoreManager-Evidence\post-rc26\04-investigacao-registro\portable-qualified-win-x64\WinCoreManager.exe`. SHA-256 das imagens:

- EXE `52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E`
- DLL `2B2D6BDDC15BB777FBCF2330BA3D54D092729D78B41A6FC7FB0BE643B684DD53`

Graphify incremental atualizado. 19.670 nós, 62.665 arestas e 547 comunidades. O extrator reportou uma região parcialmente extraída no arquivo preexistente `MemoryBenchmark.cs` e arquivos sem símbolos. Consulte logs, grafo, lista de commits, estado final do worktree e limpeza em `D:\Testes\WinCoreManager-Evidence\post-rc26\04-investigacao-registro`.

A política do executor bloqueou a limpeza recursiva. Os diretórios temporários preservados estão listados em `temporary-cleanup.log`.

O smoke usou cópias isoladas com PortableMode, idioma explícito e confirmação de encerramento desativada nessas cópias. O primeiro ensaio confirmou a abertura e aguardou a confirmação padrão. O controle seguinte confirmou encerramento e ajustou a consulta SQLite somente leitura para o banco já fechado. A rodada executada durante as regressões excedeu o prazo de abertura em EN-US. No smoke serial do portátil qualificado, PT-BR abriu em 2.355 ms e encerrou em 461 ms. EN-US abriu em 2.519 ms e encerrou em 340 ms. As duas execuções terminaram com código 0, SQLite `quick_check` retornou `ok` e a contagem de processos residuais foi zero.

## Próxima etapa

**05 — Política de propriedade, proteção e consentimento.** GPT 6.2 Sol, raciocínio Extra High, complexidade muito alta. Recomendada nova sessão após aprovação do proprietário, devido à mudança de responsabilidade para elegibilidade e consentimento. A divergência paralela de idioma permanece registrada. O ajuste definitivo da fixture da Lixeira permanece na Etapa 07.
