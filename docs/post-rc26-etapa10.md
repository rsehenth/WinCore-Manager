# RC.27 — Etapa 10 — Integração automatizada e privilégios

A Etapa 10 foi executada na branch feature/post-rc26-improvements, no worktree D:\Testes\Worktrees\WinCoreManager\post-rc26. A versão declarada é **1.0.0-rc.26**. O proprietário fará a homologação manual consolidada após o desenvolvimento. [Roadmap](post-rc26-roadmap.md) · [Backlog](post-rc26-backlog.md)

- HEAD de partida aprovado: 061b8c630115be50fdd1c4da8329033873e65d65.
- Commit dos binários da Etapa 09: 243e62ed085da51507c8aa9512c2f3cf10e8ae6a.
- Descarte e integração: deab0fae72ea0bbf5f60ad35ec2f99475ee173e7. Correção WPF da fixture ConPTY: 398e8d16d9cad8f19b453a596a01687eacbf20df. Diagnóstico das revalidações: 257cd65 e 68896f0. Progresso e origem do portátil final: **63bfb03dbb33088fab602fd132a6d63e9a7bcb81**.
- Evidências: D:\Testes\WinCoreManager-Evidence\post-rc26\10-integracao-privilegios. O HEAD de entrega, os commits e o estado da árvore após o commit de documentação ficam no arquivo externo entrega.txt, evitando autorreferência dentro do commit.

## 1. Matriz de integração

| Cenário | Componentes encadeados e verificação | Natureza |
| --- | --- | --- |
| Streamlabs-like, NSIS e Electron | Scanner ARP de fixture, classificação NSIS, captura persistida, executável controlado, verificação da ausência do marcador, descoberta por metadados Electron, atalho e HKCU, classificação e seleção, pré-confirmação por item, execução seletiva, quarentena, reabertura do Histórico SQLite, recuperação e descarte. Preferências, documento pessoal e atalho não selecionado permanecem. | Processo, DPAPI, NTFS, COM, HKCU e SQLite nativos. ARP vem de marcador e entradas de fixture. |
| vMix-like, Inno | Mesmo encadeamento com outro instalador, registro de instalação Inno, binário e caminho conhecidos, chave folha, canário pessoal, recuperação e descarte. A reanálise histórica recusa a fixture sem metadados PE de produto corroborantes. | Mesmo host e isolamento. A fixture em perfil exercita a mutação de usuário. Program Files (x86) e ProgramData aparecem nos controles dedicados vMix. |
| Análise histórica | Reabre snapshot persistido, reconstrói identidade Electron com manifesto e inventário atual, encontra preferências, recusa SID de outra conta. A regressão da Etapa 08 cobre Squirrel, NSIS, App Paths e âncoras de máquina em fixtures. | Perfil nativo com fixture. Assinatura e ACL protegida de âncora de máquina ainda aguardam VM. |
| ARP órfã | Verificação de produto, ausência de artefatos, consentimento individual, remoção e recuperação. MSI e entradas inconclusivas permanecem. A elegibilidade é revogada quando o aplicativo reaparece. | Teste nativo em HKCU com chave exclusiva, commit transacional e recuperação dos tipos originais. A matriz multivisão usa fixtures. Commit de ARP órfã em HKLM real pendente. |
| Instalação e inventário | NSIS por usuário e Inno no fluxo integrado. Contraprovas dedicadas cobrem MSI 32/64, Squirrel, Electron, bootstrapper, MSIX/WinGet, produto vizinho, instalação compartilhada, fontes parciais e reinício pendente. | MSI real, NSIS de máquina real, vMix e Streamlabs de produção ficam para a qualificação nativa do proprietário. |
| Interrupção e concorrência | Verifica lote, cancelamento, resultado obsoleto, destino ocupado, alteração externa, reinstalação, recibo durável após interrupção, disputa pelo diário e preservação de backups. O teste novo segura o mesmo lease usado pela recuperação e confirma que um item independente ainda pode ser descartado. | NTFS/Registro com fixtures e interrupções injetadas. Reabertura em nova instância lógica comprovada. Reinicialização do Windows permanece no roteiro. |

O executável auxiliar modifica somente seu marcador de fixture. O Registro nativo usa subchaves exclusivas de HKCU removidas no bloco de limpeza de cada teste. Os testes de máquina usam hive de aplicação, ACL e tokens simulados quando indicado. [Testes integrados](../tests/WinCoreManager.Tests/Rc27Stage10IntegrationTests.cs) · [Fallbacks e órfãos](post-rc26-etapa08.md)

## 2. Matriz de privilégios

| Contexto | Resultado e fronteira | Evidência |
| --- | --- | --- |
| Administrador com token filtrado | Inventário e mutação de perfil, recuperação e descarte passaram. Inventário e descarte administrativo recusados no token atual. | Nativo, Windows 11 26H2 build 26300.10248, token médio e UAC ativo. |
| Usuário padrão sem associação administrativa | A política de perfil autoriza apenas itens da própria conta. Máquina depende de processo, evidência e diário administrativo. | Ramos simulados e controles com token filtrado. Conta independente ainda pendente. |
| Administrador elevado da sessão original | Autoriza apenas máquina, com SID do desktop, procedência protegida, consentimento, atestado e diário protegidos. Perfil não transfere autoridade à sessão elevada. | Política e fixtures. Elevação real, HKLM e armazenamento protegido em VM pendentes. |
| Elevação em outra conta e recusa de UAC | O handoff sensível conserva prova de SID e PIDs das duas pontas. Credencial divergente ou recusa mantém a sessão padrão. Testes de UAC usam retorno controlado e supervisão de processo. | Simulado. Repetir com credenciais e prompt reais em VM. |
| Portátil protegido e portátil gravável | A operação avançada de máquina exige o EXE, diretórios e dependências protegidos. O teste de cadeia e ACL nega origem gravável. A exceção para dados portáteis não os trata como dependências nem dá autoridade aos snapshots do usuário. O inventário e descarte de máquina agora aplicam a mesma verificação de procedência da execução e da recuperação. | Testes de ACL/política e execução de laboratório em perfil. Cópia realmente protegida e token elevado juntos ainda pendentes. |
| Quarentena e evidência por conta | Diário de máquina restrito a SYSTEM e Administradores na implementação. SID do recibo limita inventário, recuperação e descarte também em máquina. Snapshot cifrado do perfil é observacional e não substitui o atestado protegido. | Rejeição de SID divergente e de material sem atestado em fixtures. DACL/owner de Program Files, HKLM elevado e descarte administrativo reais pendentes. |
| Administrator Protection | Perfil original pode inventariar, analisar, remover e recuperar resíduos de sua conta. O fluxo administrativo de resíduos nessa modalidade permanece bloqueado nas guardas abaixo. | Análise de arquitetura e controles com identidade divergente. Sem elevação nativa com SMAA. |

Nenhuma VM isolada elevada foi disponibilizada nesta sessão. Os acessos ao Hyper-V bloqueados na Etapa 07 não foram repetidos.

## 3. Administrator Protection

O Windows eleva com um token da conta administrativa gerenciada pelo sistema (SMAA), com SID e perfil próprios. HKCU passa a apontar para o perfil isolado. Os eventos ETW 15031 e 15032 registram o resultado da elevação e são evidência de homologação. A documentação consultada não os define como contrato autenticado de autorização do aplicativo. [Microsoft Learn](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/administrator-protection/) · [Orientação aos desenvolvedores](https://blogs.windows.com/windowsdeveloper/2025/05/19/enhance-your-application-security-with-administrator-protection/)

| Rota avaliada | Decisão |
| --- | --- |
| Continuar o handoff atual quando muda o SID | A prova ReadyProof, o SID do shell verificado por IsInteractiveDesktopUser e o SID nos recibos são três controles distintos. O pipe autentica os PIDs e a continuidade do processo, porém não demonstra que o SID isolado age pela conta original. Credenciais de outra conta também produzem essa divergência. As três guardas foram preservadas. |
| Ler snapshot, DPAPI ou dados portáteis da sessão inicial | Dados de origem comum podem informar a investigação. Para máquina, a prova deve ser produzida e protegida no contexto administrativo. O perfil isolado também muda a identidade DPAPI e o HKCU de referência. |
| Capturar do zero em sessão administrativa isolada | Uma nova investigação pode produzir evidência de máquina a partir de fontes administrativas, com consentimento explícito. Ainda é necessário um vínculo autenticado do Windows entre a sessão original autorizada e o SMAA, inclusive nas elevações posteriores de recuperação. A documentação disponível e o host atual não sustentam liberar essa rota. |
| Broker administrativo com IPC e armazenamento protegido | Alternativa arquitetural que exige provisionamento e qualificação do ciclo de vida, dos binários/dependências, dos tokens e da recuperação. O portátil atual não provisiona componentes residentes. |

Com Administrator Protection, o Desinstalador Avançado mantém no perfil original o inventário, a detecção, a seleção, a remoção, a quarentena, a recuperação e o descarte de perfil, sujeitos às políticas de cada objeto. Permanecem bloqueadas a transição administrativa com seleção sensível, a criação de atestado de máquina por essa rota e a remoção, recuperação e descarte em máquina a partir da identidade isolada. A execução nativa de um instalador/desinstalador pelo próprio Windows precisa ser ensaiada à parte. [Handoff](../src/WinCoreManager/Services/AdministratorRestart.cs) · [Token do desktop](../src/WinCoreManager/Services/WindowsSessionCapabilities.cs) · [Procedência de máquina](../src/WinCoreManager/Services/Uninstaller/MachineResidueProcessTrust.cs)

## 4. Revisão da Etapa 09 e correções

- A revisão da BulkObservableCollection confirmou um Reset por atualização em lote. Eventos de seleção do inventário de backups passam a recalcular o resumo uma vez. Seleção individual continua exigindo consentimento das categorias correspondentes.
- **Sessão de revisão.** A versão e o token já protegiam as linhas publicadas. O dispatcher ainda podia entregar progresso após o fim da investigação, e o comando coletivo podia iniciar pelo método de execução apesar de estar indisponível na interface. Agora o progresso exige o mesmo token de sessão vigente e uma investigação ainda ativa. O finalizador só limpa o estado da sessão que possui o token. O comando coletivo verifica ocupação também na entrada. Dois testes reproduziram as falhas antes da correção.
- O cache de normalização é local à leitura. O executor verifica novamente inventário, política, identidade e estado imediatamente antes de mover, remover ou recuperar.
- **Consentimento.** A ausência do callback agora bloqueia o comando. Durante o diálogo, a operação fica ocupada. O resumo de descarte e suas falhas individuais permanecem visíveis após o recarregamento.
- **Conta e escopo.** O descarte seletivo filtra SID em ambos os escopos. Sessão elevada usa armazenamento de máquina e suas guardas de procedência, sessão de perfil usa apenas os armazenamentos de usuário. Recibos legados novos registram SID. Em legados sem SID, o descarte exige proprietário da raiz igual à conta atual.
- **Caminho e grupo.** A rota legada exige nomes vinculados ao ID e filhos diretos da raiz, incluindo a exportação .reg. A seletiva valida conta, operação, snapshot, aplicativo e relação de caminhos em membros de árvore. Uma árvore com membro ilegível ou divergente fica preservada. As duas rotas prendem as raízes e excluem por handles validados, rejeitando redirecionamentos e hard links.
- **Interrupção.** O descarte seletivo usa o mesmo lease que remoção e recuperação. O legado protege a mutação no manifesto e exclui usando handles abertos sem compartilhamento de exclusão. O Registro legado marca restauração antes de escrever. Depois de validar os objetos, o descarte grava Discarding antes da primeira exclusão. Se for interrompido, o recibo e o conteúdo restante ficam disponíveis para inspeção, com estado inconclusivo. Outros itens de um lote podem concluir, com contagem separada por item.
- **Chave estacionada.** Se o fallback do Registro deixou uma chave sob WinCoreQuarantine com recuperação por renomeação, o descarte enquanto estacionada é recusado. Após recuperar, o usuário pode descartar o backup de arquivo e seu recibo. Isso preserva a referência necessária à chave durante a indisponibilidade de KTM.

Seis reproduções ficaram vermelhas sobre a implementação da Etapa 09 e passaram após as correções. As fixtures de descarte incluem exportação fora da raiz, decisão ausente/negada, membro de outra conta ou operação, membro ilegível e chave estacionada. [Inventário e descarte seletivo](../src/WinCoreManager/Services/Uninstaller/ResidueBackupInventory.cs) · [Quarentena legada](../src/WinCoreManager/Services/Uninstaller/ResidueQuarantine.cs)

## 5. KTM, concorrência e intermitência

A abertura transacionada somente leitura de SOFTWARE retornou **0** em HKCU e HKLM no host (ktm-native.trx). A hive privada de aplicação retornou **6801 (ERROR_RM_NOT_ACTIVE)** nas reproduções originais. A indisponibilidade do resource manager da hive de aplicação explica a diferença observada. O ensaio nativo somente leitura de HKLM não qualifica escrita ou commit. Os testes de HKCU com valor avulso, tipo nativo, irmãos e interrupção após commit exercitam a rota positiva. [RegLoadAppKey](https://learn.microsoft.com/en-us/windows/win32/api/winreg/nf-winreg-regloadappkeya) · [Código 6801](https://learn.microsoft.com/en-us/windows/win32/debug/system-error-codes--6000-8199-)

Os dois testes de máquina preservam as asserções de remoção/recuperação e interrupção após commit quando a sonda da própria fixture permite transação. Para 6801, verificam que o valor, tipo e canários permanecem, que não se publica backup autorizado de uma mutação que não ocorreu e que a chave folha ainda pode ser estacionada e recuperada. Códigos inesperados falham. Não houve mudança no fallback de produção nem configuração global.

A linha de base paralela reproduziu interferência de idioma e esperas no mesmo dispatcher. O teste Audit12H06 podia abandonar a espera de entrada e deixar um bloqueio pendente, impedindo a execução das próximas ações WPF. A limpeza agora sinaliza a liberação também quando a espera falha. O projeto executa coleções de forma serial por padrão porque o processo compartilha localização e dispatcher. Os cenários concorrentes continuam lançando operações sobrepostas dentro dos testes. A linha de base também registrou duas diferenças de caixa entre a grafia de TEMP e o caminho canônico do Windows. As verificações seguintes adotaram a grafia do diretório existente, D:\Testes\temp, sem mudar a expectativa dos testes.

| Intermitência | Resultado observado |
| --- | --- |
| Localização e dispatcher | A linha de base registrou uma cascata de timeouts após o teste de cultura abandonar a espera. Aguardas abandonadas agora liberam o semáforo. A rodada dedicada final WPF/localização passou com 70 casos. O projeto mantém as coleções serializadas por padrão e a verificação concorrente dentro dos testes. |
| Real_winget_conpty_capture_drives_horizontal_bar_rate_eta_and_clean_phases | Os TRX da Etapa 09 mostram FindName retornando null enquanto a barra estava recolhida. A fixture agora realiza os templates antes das asserções. Este teste reproduz quadros previamente capturados. O grupo também exercita ConPTY com um processo sintético. Passou no grupo WPF e em três rodadas combinadas com paralelismo explícito limitado a duas coleções. |
| WinGet, timeouts e atualizações | 96 casos passaram no grupo conjunto, incluindo cancelamento, recuperação, pré-validação e atualizações. Os limites temporais foram preservados. A suíte integral também encontrou timeouts na classe WinGetOperationTests enquanto outras verificações estavam em execução. |
| BusyAndDeniedFilesStayInPlaceAndIndependentItemCompletes | A Etapa 08 registrou uma contagem de falha menor que a esperada. Passou no grupo de regressão e em três rodadas concorrentes. A causa histórica permanece desconhecida. |
| Revalidação de arquivo e árvore sob carga simultânea | As primeiras rodadas combinadas, em paralelo com builds e suítes, registraram recusa de arquivo nos dois fluxos integrados e de uma árvore em Stage07C_FreshInvestigationFeedsSelectiveTreeExecution. As guardas preservaram os itens bloqueados e o resultado já concluído. A primeira rodada combinada sem reprovação aprovou os 289 executados. No fechamento, a matriz instrumentada aprovou os 291 executados, incluindo as duas fixtures e a árvore. A árvore passou também na suíte integral. Os testes agora registram por candidato a cobertura, a revisão e a identidade diante de falha. A causa das recusas iniciais não foi isolada e não houve relaxamento da revalidação. |

### Ignorados na regressão da Etapa 09

| Teste | Condição registrada na Etapa 09 | Etapa 10 |
| --- | --- | --- |
| ResidueQuarantineTests.ArquivoEmOutroVolumeUsaQuarentenaNaOrigemERestauraBytesAposReabrir | Exige TEMP e WINCORE_QUARANTINE_SECOND_VOLUME em volumes NTFS locais distintos. | Fixture em D: e C:. |
| ResidueQuarantineTests.PastaComProvaPodeUsarVolumeDeOrigemERestaurarFluxosEPermissoes | Mesma condição de volumes. | Fixture em D: e C:. |
| ResidueQuarantineTests.PastaEmOutroVolumePermaneceNaOrigem | Mesma condição de volumes. | Fixture em D: e C:. |
| Rc27SelectiveExecutionTests.Stage07C_MachineAcrossVolumes | Exige volume de origem NTFS local distinto do diário. | Dados D:/C: reais, com autorização administrativa simulada. |
| Rc27SelectiveExecutionTests.Stage07C_DoesNotTraverseSymbolicLink | A criação do link exige token com o privilégio ou Modo de Desenvolvedor. | Ignorado na descoberta pela condição de privilégio. Junctions e hard links têm controles independentes. |

## 6. Resultados e artefatos

Os números abaixo são por execução e filtros se sobrepõem. Os casos ignorados correspondem ao resultado NotExecuted do TRX. As rodadas interrompidas têm contagem parcial e foram preservadas separadamente em test-counts.csv.

| Execução | Descobertos | Executados | Aprovados | Reprovados | Ignorados |
| --- | ---: | ---: | ---: | ---: | ---: |
| Matriz final instrumentada, Etapas 02–10, matrix-diagnostics.trx | 292 | 291 | 291 | 0 | 1 |
| Controle final pré-instrumentação, matrix-final.trx | 292 | 291 | 290 | 1 | 1 |
| Segurança e privilégios, security-privileges.trx | 197 | 197 | 197 | 0 | 0 |
| WPF, localização e guarda de progresso, wpf-final.trx | 70 | 70 | 70 | 0 | 0 |
| WinGet e atualizações, winget-updates.trx | 96 | 96 | 96 | 0 | 0 |
| ConPTY, ACL, descarte concorrente e localização com até duas coleções, stress-1 a stress-3.trx, total | 12 | 12 | 12 | 0 | 0 |
| Medições integradas, metrics-1 a metrics-10.trx, total | 20 | 20 | 20 | 0 | 0 |
| Sonda de KTM em hives nativas, ktm-native.trx | 1 | 1 | 1 | 0 | 0 |
| NebulaFeaturesHarness.Tests, nebula-final.trx | 54 | 54 | 54 | 0 | 0 |
| Suíte integral WinCoreManager.Tests, full-final.trx | 3.510 | 3.509 | 3.506 | 3 | 1 |
| Controle combinado depois da suíte integral, full-controls.trx | 77 | 77 | 77 | 0 | 0 |

A suíte integral inclui o binário de produto de 63bfb03. A descoberta independente em full-discovery.log confirmou 3.510 casos. A única omissão de execução foi Stage07C_DoesNotTraverseSymbolicLink. As três reprovações foram:

- WinGetOperationTests.Silent_process_shows_warning_and_does_not_stop_without_user_action, prazo de observação do aviso de inatividade.
- WinGetOperationTests.Audit12H02_failed_identity_write_retains_initial_receipt_and_blocks_concurrent_copy, prazo total do caso WPF.
- WinGetOperationTests.Audit12H01_reboot_without_inventory_holds_the_queue_and_receipt, variante exitCode 1618 e versão 2.0, prazo total do caso WPF.

O controle de 77 casos reexecutou a classe WinGetOperationTests inteira com PostRc22Etapa6bTests e LocalizationTests, após o fim das outras verificações. Os três casos passaram nesse conjunto. A diferença sob carga permanece como intermitência registrada. Os limites temporais e as asserções de aceitação foram preservados.

A execução em D:/C: aprovou os três testes legados de outro volume e as nove variações de Stage07C_MachineAcrossVolumes, com topologia NTFS real e política administrativa simulada. O teste de symlink foi ignorado na descoberta por falta de token elevado ou Modo de Desenvolvedor. O controle focado de descarte registrou seis falhas antes da correção e 27 aprovados depois, com três ignorados de topologia naquela rodada. As duas reproduções da guarda de progresso ficaram vermelhas antes da correção e passaram na regressão WPF final.

O teste anterior com binários fora do repositório foi interrompido após reproduzir a falha de descoberta das fontes exigidas por testes de recursos. A execução integral definitiva usa artefatos isolados sob o worktree e TEMP/TMP descartáveis no disco D:. Os comandos finais estão em comandos.txt.

### Desempenho complementar

Dez execuções por fixture, em tempo de parede. O p95 usa o posto mais próximo. Cada execução recria as entradas e verifica o fluxo completo com os mesmos canários. A classificação isolada reaplica a política às observações já coletadas, sem I/O de investigação. Remoção e quarentena são medidas juntas porque o backup e sua verificação antecedem a mutação. A recuperação inclui leitura e gravação de Histórico. Os testes têm entre 12 e 17 candidatos de arquivo/Registro por fixture. Esses tempos qualificam a carga observada e não estimam CPU ou desempenho em aplicativos reais. Dados brutos em metrics-samples.csv e metrics-summary.json.

| Operação | Streamlabs-like, mediana / p95 | vMix-like, mediana / p95 |
| --- | ---: | ---: |
| Captura de identidade e snapshot | 189,922 / 1.341,661 ms | 94,101 / 1.249,871 ms |
| Revisão integrada | 403,220 / 1.176,275 ms | 223,699 / 707,250 ms |
| Investigação do Registro | 39,383 / 49,716 ms | 0,399 / 1,224 ms |
| Classificação de propriedade | 13,141 / 15,980 ms | 0,651 / 1,303 ms |
| Remoção e quarentena | 1.031,042 / 2.362,245 ms | 789,244 / 1.716,601 ms |
| Recuperação | 331,341 / 495,529 ms | 290,199 / 1.131,697 ms |
| Inventário de backups | 16,887 / 63,907 ms | 1,099 / 2,733 ms |

### Builds, portátil e grafo

Os quatro builds independentes Release com -warnaserror --no-incremental passaram sem avisos e sem erros. Cada um usou uma raiz de artefatos própria no disco D:.

| Build | Evidência |
| --- | --- |
| WinCoreManager.sln | qualified-solution.log |
| VisualHarness | qualified-visual.log |
| PortableReleaseVerifier | qualified-verifier.log |
| NebulaFeaturesHarness.Tests | qualified-nebula.log |

- ZIP de laboratório: D:\Testes\WinCoreManager-Evidence\post-rc26\10-integracao-privilegios\package-final\WinCoreManager-1.0.0-rc.26-win-x64-portable.zip.
- Executável extraído: D:\Testes\WinCoreManager-Evidence\post-rc26\10-integracao-privilegios\portable-win-x64-final\WinCoreManager\WinCoreManager.exe.
- SHA-256 do ZIP: 37EC33E9555BFC9A6604D092834BCF45080F84CA01F0F24E92B61D8D4B3FBE8F.
- SHA-256 do EXE: 52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E.
- SHA-256 da DLL: 6018BFC87F195C6BE1B7328E6D614A667A86B1DB6776D79FAD958C0DE14A949F.
- Procedência UnsignedCandidate verificada para 1.0.0-rc.26 e 63bfb03dbb33088fab602fd132a6d63e9a7bcb81. O ZIP contém 316 entradas. O manifesto interno tem 311 entradas verificadas e o EXE retornou 0 para --verify-wincore-package.
- A automação abriu o processo real em duas cópias isoladas. A janela WinCore Manager exibiu Desinstalador em PT-BR e Uninstaller em EN-US. Cada processo encerrou por WM_CLOSE com código 0, conferência SQLite quick_check igual a ok e zero processos residuais. Evidências em qualified-provenance.log e smoke-final.log.
- Graphify incremental consultado antes da revisão e atualizado com o comando `uv tool run --from graphifyy graphify update .`. O grafo de código tem 20.528 nós, 66.341 arestas e 560 comunidades. O relatório, o grafo e a consulta final ficam em graphify-out e nos logs externos. O extrator mantém o aviso conhecido referente a MemoryBenchmark.cs e fez a atualização incremental do código, com índice semântico de Markdown sujeito ao fluxo próprio do Graphify.

O worktree descartável de compilação, os diretórios de build e as fixtures temporárias foram removidos. A limpeza recuperou a ACL de exclusão aplicada pelos testes interrompidos somente nos arquivos sintéticos correspondentes. As evidências e o portátil foram preservados. Evidência em cleanup-lab-complete.log.

## 7. Roteiro consolidado para o proprietário

Executar em VM Windows 11 x64 interativa, NTFS, com checkpoint recuperável. Usar aplicativos e arquivos descartáveis e só executar a homologação manual ao final do desenvolvimento. Preservar logs e hashes com nomes sintéticos. [Protocolo de origem 07B](post-rc26-etapa07b-homologacao.md)

1. Verificar ZIP, SHA-256, manifesto e commit. Preparar duas cópias descartáveis, uma em diretório com código e dependências administrativamente protegidos, outra em diretório gravável pela conta padrão. Verificar que dados e binários têm as permissões esperadas.
2. Criar perfis padrão e administrador, com medições separadas para padrão, admin filtrado, mesmo SID elevado e administrador alternativo. Registrar tipo de aprovação, SIDs do desktop e do token, volumes e estado do UAC. Validar recusa e aceite do prompt e consentimento posterior de mutação. Verificar que nenhuma seleção de perfil ou material de outra conta adquire autoridade de máquina.
3. Preparar MSI 32/64, Inno, NSIS por usuário e por máquina, Streamlabs/Electron e vMix descartáveis. Provisionar canários de nome semelhante, AppData, ProgramData, atalhos, driver, configuração, licença, backup, documentos, HKCU e HKLM 32/64. Verificar instalação, inventário, confirmação da desinstalação, classificação, seleção, consentimento e preservação de canários.
4. Em sessão elevada confiável, verificar criação e ACL de armazenamento protegido em Program Files, atestado, commit de chave e valor HKLM, ARP órfã, histórico e recuperação. Conferir o conteúdo e a identidade de cada backup. Testar descarte em armazenamento administrativo real, volume indisponível, destino ocupado, caminho redirecionado, conta divergente e recuperação concorrente.
5. Ensaiar Administrator Protection em checkpoint próprio, com configuração preservada. Registrar PID, SIDs e eventos 15031/15032, sem registrar credenciais. Verificar operações de perfil disponíveis e a recusa de operações avançadas de máquina quando a identidade isolada não satisfaz a guarda. Comparar com UAC clássico de mesmo SID.
6. Testar fonte em volume NTFS distinto, volume realmente desconectado, espaço insuficiente em volume descartável, symlink com privilégio nativo e encerramento no ponto de checkpoint. Reiniciar a VM. Fazer recuperação pelo Histórico sem sobrescrever uma reinstalação. Confirmar que recibos pendentes e inconclusivos ficam preservados.
7. Reproduzir as âncoras históricas da Etapa 08 com imagem assinada, App Paths protegido, metadados correspondentes e teste de alteração externa. Verificar leitura e mutação autorizada em PT-BR e EN-US. Encerrar a aplicação, verificar SQLite e processos residuais e restaurar o checkpoint.

**Próxima etapa:** Etapa 11, auditoria técnica final. Modelo do backlog: **Opus 5.5, Extra High**. A auditoria e a homologação do proprietário permanecem pendentes.
