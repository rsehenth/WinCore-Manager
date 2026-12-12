# RC.27 — Etapa 13C — Cobertura e correções pós-auditoria

A Etapa 13C amplia a remoção de folhas exclusivas do Registro, a investigação de diretórios e a proteção de backups pessoais. A cobertura de E11-M02 é parcial. Protocolos e ProgIDs em Classes continuam protegidos, e a remoção integral de subárvores do Registro ainda exige prova e manifesto próprios. O candidato permanece em laboratório, com versão declarada `1.0.0-rc.26`. [Auditoria](post-rc26-etapa11-auditoria.md) · [Plano aprovado](post-rc26-etapa12-revisao-independente.md) · [13A](post-rc26-etapa13a-correcoes-pos-auditoria.md) · [13B](post-rc26-etapa13b-correcoes-pos-auditoria.md)

| Identificação | Valor |
| --- | --- |
| Branch | `feature/post-rc26-improvements` |
| Worktree | `D:\Testes\Worktrees\WinCoreManager\post-rc26` |
| HEAD aprovado de partida | `776e2f38588c7922ea93f3945f94b4135a18e68b` |
| Commit dos binários 13B | `38b0a498656b4002702cded7fd1b7a3dff50612c` |
| Commit dos binários 13C | `d2e9f8932dc16c66f43b4274a8f58de41feef4d1` |
| Evidências | `D:\Testes\WinCoreManager-Evidence\post-rc26\13c-correcoes-pos-auditoria` |
| HEAD final e estado | `entrega.txt` nas evidências |

## Registro e autoridade de máquina

- Folhas em namespace dedicado de fabricante e produto exigem correspondência com o snapshot, hive, visão e caminho físico, leitura completa, carimbo e impressão digital dos valores nativos. Uma folha diretamente sob `SOFTWARE` também precisa declarar produto e fabricante ou o ProductCode exato. Nomes vizinhos, dados de credenciais, referências conflitantes, instalação ativa e snapshots sem a nova prova mantêm as guardas existentes. Os snapshots antigos continuam legíveis.
- No perfil, a decisão exige vínculo independente com o escopo de instalação ou imagem comprovada. Em HKLM, a ampliação exige configuração protegida, binário atual com metadados de produto em cadeia administrativa e atestado para executar. A guarda é reaplicada na revisão de execução e na mutação. A fixture HKCU confirma a ampliação com KTM nativo e sem KTM por injeção. A rota de máquina ampliada precisa de laboratório elevado para qualificação.
- A via sem KTM reutiliza estacionamento no próprio hive, fases persistidas, confirmação por reabertura do destino, verificação de origem ausente e comparação do estado pelo handle retido. A verificação opera sobre bytes e tipos nativos. A prova independe do nome antigo retornado após `RegRenameKey`. O backup verifica proprietário, grupo e DACL conforme o contrato da 13B. A recuperação preserva destinos ocupados.
- A seleção de uma folha com um único valor inclui a chave e exige consentimento de integração. Consentimento exclusivamente para valor avulso continua limitado ao valor. A rota exige KTM tanto para valor avulso quanto para ARP órfã. A poda posterior de chave esvaziada por uma operação limitada ao valor segue pendente de uma nova prova e novo consentimento.
- Protocolos vinculados passam a incluir a chave com marcador `URL Protocol` na revisão, como observação protegida. Permanecem protegidos Classes, ProgIDs e protocolos cuja propriedade ou semântica de referências não possa ser provada nos escopos pertinentes. O ramo de produto com vários membros pode fornecer folhas independentes. A remoção integral da subárvore do Registro permanece pendente.

[Prova de configuração](../src/WinCoreManager/Services/Uninstaller/ResidueRegistryInvestigationSources.cs#L72) · [Política](../src/WinCoreManager/Services/Uninstaller/ResidueOwnershipPolicy.cs#L324) · [Prova de renomeação](../src/WinCoreManager/Services/Uninstaller/ResidueRegistryMutation.Quarantine.cs#L185) · [Fixtures](../tests/WinCoreManager.Tests/Rc27SelectiveExecutionTests.Stage13C.cs)

## Diretórios, interface e backups

- A revisão inicial mantém profundidade 6, 4.096 sondagens e 1,5 s por fonte. A ação **Aprofundar investigação** parte do ramo escolhido na revisão. A sessão reabre o caminho, confere identidade pelo handle e reinicia a enumeração delimitada do ramo. O foco atual usa profundidade 24, até 20.000 sondagens e 15 s por fase de descoberta e revalidação, com teto global de 24.000 candidatos. Ramos além do alcance do foco podem ser escolhidos separadamente. A revisão apresenta limites e resultados parciais, e descendentes com prova mantêm seleção própria.
- A ação usa cancelamento cooperativo, progresso por contagem, versão da sessão e deduplicação. A nova revisão revoga a seleção anterior. Alteração de identidade impede reaproveitamento. A execução confronta o manifesto consentido com a observação atual antes de mutar. Revalidação agrupa itens pelo pai para compartilhar a pinagem da cadeia. Cobertura distingue orçamento de trabalho, tempo, profundidade, volume, item em uso, ACL e mudança de identidade.
- As caixas de seleção de Revisar e Backups recebem nome de automação localizado com programa e item. As grades de Revisar virtualizam e reciclam linhas agrupadas. A medição dirigida realizou 1.000 de 1.000 contêineres com a virtualização de grupos desligada e 23 de 4.500 com ela ligada. O teste também verificou nome da linha, seleção e foco.
- Documentos, mídias e credenciais comuns, inclusive com sufixos de backup encadeados, são protegidos. A presença de uma pasta `backups` ou de um arquivo `.bak` em escopo de produto deixou de conferir elegibilidade. Uma cópia de binário com metadados PE de fabricante e produto e nome original correspondente pode ser revisada como dados, com consentimento adicional e quarentena. Configurações em pastas de backup sem prova equivalente ficam preservadas.
- A cobertura de arquivos informa data da captura, expiração e limites da retenção de identidade de sete dias, 256 capturas e 512 KiB por captura. A expiração ou falha de persistência não descarta recibos. A guarda de reinstalação continua na recuperação.

[Aprofundamento](../src/WinCoreManager/Services/Uninstaller/ResidueFileInvestigator.cs#L160) · [Revisão WPF](../src/WinCoreManager/Views/ResidueScanWindow.xaml) · [Dados pessoais](../src/WinCoreManager/Services/Uninstaller/ResidueOwnershipPolicy.cs#L248) · [Retenção](../src/WinCoreManager/Services/Uninstaller/ResidueIdentitySnapshot.cs#L51)

## Comparação e medições

| Cenário | Antes | Depois |
| --- | --- | --- |
| Configuração estilo vMix | Zero das três folhas selecionáveis no HEAD aprovado | Três folhas selecionáveis. Vazia, último valor e configuração com SZ, DWORD, QWORD, BINARY, MULTI_SZ e NONE. Bytes, tipos e ACL voltam com a recuperação. Pai, vizinho, credencial, referência alheia e conteúdo alterado permanecem |
| Backup pessoal na fixture vMix | `settingbackups\settings.bak` aparecia como dados elegíveis com consentimento | Classificação Personal e seleção indisponível. Arquivos legítimos de produto ainda seguem o fluxo de consentimento quando há prova |
| Streamlabs com metadados esparsos | Comando de protocolo observado como compartilhado | Marcador da classe física também aparece e a associação permanece protegida |
| Electron largo e profundo | Revisão inicial com 4.102 candidatos e raiz inelegível no controle medido | 4.112 no foco, incluindo folha profunda, com cobertura local completa. Descoberta 1.849 ms, revalidação 884 ms, fim a fim 5.110 ms e delta de heap retido de 10.383.264 bytes em uma execução dirigida |
| Electron com cancelamento e mudanças | Recusa genérica ao atingir orçamento ou prova incompleta | Tempo e cancelamento diagnosticados com relógio controlado. Canário criado entre análises impediu reaproveitamento do ramo |
| KTM observado em 0 | A sonda anterior da 13B encontrou 6801. Com KTM em 0, o teste nativo do HEAD aprovado falhou após recuperar a folha que compartilhava a guarda com o valor | Fixture usa guardas independentes para demonstrar recuperação das duas rotas. O bloqueio quando o carimbo muda permanece ativo |

Os números são medições de fixtures sintéticas, com arquivos e chaves descartáveis. A análise larga verificou cobertura e elegibilidade. O ciclo completo usa a árvore profunda de 14 membros. A causa das recusas históricas sob carga segue indeterminada. [Fixtures de arquivos](../tests/WinCoreManager.Tests/Rc27FileInvestigationTests.cs) · [Controle nativo 13B](../tests/WinCoreManager.Tests/Rc27SelectiveExecutionTests.Stage13B.cs#L367)

## Validação do candidato

Laboratório Windows 11 build 26300, token filtrado, SDK 10.0.404. A suíte integral usou TEMP padrão para manter o ambiente de referência de WinGet. A rodada dirigida entre volumes usou C: e uma pasta de fixtures própria em D:. O portátil e o checkout de geração foram vinculados ao mesmo commit de produto.

| Verificação | Resultado e evidência |
| --- | --- |
| WinCoreManager.Tests serial | 3.544 casos. 3.538 aprovados, 0 falhas, 6 ignorados. `after/full-candidate.trx` e `after/full-candidate.log` |
| Rodada dirigida no mesmo binário | 48 aprovados, zero falhas, um ignorado (ciclo elevado em ProgramData). Inclui 10/10 controles 13C. Inclui as duas rotas do Registro, árvore profunda, limite de tempo, cancelamento, proteção de backups e automação WPF. Controles nominais em `after/13c-directed-candidate.trx` |
| Regressões e segurança | Etapas 02–13B pela suíte integral. Registro, privilégios, histórico, recuperação, descarte, concorrência, WPF e localização consultáveis por grupo em `validation-summary.json`. Entre volumes, 14/14 em `after/cross-volume.trx` |
| Builds Release | Solução, VisualHarness, PortableReleaseVerifier e NebulaFeaturesHarness.Tests com `-warnaserror --no-incremental`, quatro diretórios independentes, zero aviso e zero erro. `build-timeline.log` e `build-final-*.log` |
| NebulaFeaturesHarness.Tests | 54/54 aprovados. `nebula-final.trx` |
| Procedência | `Test-ReleaseChecksums` em UnsignedCandidate, com commit esperado conferido. ZIP com 316 entradas e manifesto com 311. Verificação interna exit 0. `provenance.log` e `smoke-final.log` |
| Smoke | PT-BR e EN-US. Janela e navegação localizadas, SQLite `quick_check` ok antes e depois de WM_CLOSE, exit 0 e zero processos residuais. `smoke-final.log` |
| Graphify | Atualização incremental com 20.766 nós, 67.353 arestas e 586 comunidades. Consulta de ProveConfigurationLeaf, InvestigateFocus, DeepenInvestigationAsync e VerifiedProductBinaryBackup. Aviso preexistente do extrator em MemoryBenchmark.cs. `graphify-update.log` e `graphify-query-final.log` |
| KTM | Sonda de leitura retornou 0 em HKCU e HKLM. Remoção e recuperação nativas verificadas em HKCU. A perda de KTM foi exercitada por injeção. `ktm-native.log` |

### Portátil e SHA-256

Portátil de laboratório em `D:\Testes\WinCoreManager-Evidence\post-rc26\13c-correcoes-pos-auditoria\package\WinCoreManager-1.0.0-rc.26-win-x64-portable.zip`.

| Arquivo | SHA-256 |
| --- | --- |
| WinCoreManager.exe | `52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E` |
| WinCoreManager.dll | `B3F744D7CFFEEBE76B83692EDD383122251B55D600D1DE7EAE168681F03F0224` |
| WinCoreManager-1.0.0-rc.26-win-x64-portable.zip | `EAC54E3F1A0BADED00E5F14FCC860EEF927BD8460DA1E9642245F3B67FD3C5DB` |

### Reavaliação nominal dos 11 testes ignorados na 13B

Os cinco controles de HKCU que dependem de KTM executaram na suíte integral. Os quatro controles que precisam de dois volumes foram ignorados na suíte padrão e executaram na rodada dirigida. O ciclo elevado e o link simbólico nativo permanecem ignorados. A fixture de perda de KTM com guarda compartilhada foi reproduzida no HEAD aprovado. A separação de guardas permite verificar recuperação sem interferir no controle de concorrência. [Fixture](../tests/WinCoreManager.Tests/Rc27SelectiveExecutionTests.Stage13B.cs#L367)

| Teste | Resultado nesta etapa |
| --- | --- |
| `Rc27SelectiveExecutionTests.Stage13A_ElevatedProgramDataDirectoryRoundTripWithoutJournalTrustOverride` | Ignorado. Depende de token elevado e opt-in para fixtures reais em ProgramData e Program Files |
| `Rc27SelectiveExecutionTests.Stage13B_I01_NativeKtmRemovalHandlesCommitOutcomeAndRecoversAfterKtmLoss` | Aprovado com KTM nativo em HKCU |
| `Rc27SelectiveExecutionTests.Stage07C_MachineAcrossVolumes` | Ignorado na suíte padrão, 9 aprovado(s) na rodada C: e D: |
| `Rc27SelectiveExecutionTests.RegistryValueConflictDoesNotTouchReplacementOrSiblings` | Aprovado com KTM nativo em HKCU |
| `Rc27SelectiveExecutionTests.Stage07C_DoesNotTraverseSymbolicLink` | Ignorado. Criação do link exige privilégio nativo disponível com elevação ou modo de desenvolvedor |
| `ResidueQuarantineTests.ArquivoEmOutroVolumeUsaQuarentenaNaOrigemERestauraBytesAposReabrir` | Ignorado na suíte padrão, 1 aprovado(s) na rodada C: e D: |
| `Rc27SelectiveExecutionTests.RegistryInterruptionAfterCommitPreservesBackupWithoutAuthorizingRestore` | Aprovado com KTM nativo em HKCU |
| `Rc27SelectiveExecutionTests.RegistryValueAndLeafPreserveNativeTypeAndSiblings` | Aprovado com KTM nativo em HKCU |
| `ResidueQuarantineTests.PastaEmOutroVolumePermaneceNaOrigem` | Ignorado na suíte padrão, 1 aprovado(s) na rodada C: e D: |
| `ResidueQuarantineTests.PastaComProvaPodeUsarVolumeDeOrigemERestaurarFluxosEPermissoes` | Ignorado na suíte padrão, 1 aprovado(s) na rodada C: e D: |
| `Rc27Stage08FallbacksTests.OrphanArpRealHkcuEntryRequiresIndividualConsentDeletesTransactionallyAndRestoresAllNativeTypes` | Aprovado com KTM nativo em HKCU |

## Situação individual dos 17 achados

| Achado | Situação no candidato |
| --- | --- |
| E11-A01 | Implementado na 13A. Guardas e ACL revalidadas por fixtures. Ciclo elevado real em ProgramData continua pendente |
| E11-A02 | Implementado na 13B. Prova pós-rename preservada. KTM nativo em HKCU e perda de KTM injetada foram exercitados. Qualificação de HKLM real e de 6801 nativo permanece pendente |
| E11-M01 | Implementado na 13B. Projeção de estados por membro mantém contagens e recuperação parcial |
| E11-M02 | Parcial. Folhas exclusivas vazias, tipadas e subchaves qualificadas em fixture. Prova e remoção de protocolos, subárvores integrais e poda após consentimento somente para valor permanecem abertas |
| E11-M03 | Implementado para investigação focalizada delimitada. Árvore profunda removida e recuperada em fixture. Investigação larga medida. Limite de execução de 20.000 membros preservado |
| E11-B01 | Implementado na 13B. Reconciliação mantém recibos e preserva a única cópia |
| E11-B02 | Implementado na 13B. Ramos determinísticos preservados. Fixture nativa usa guardas independentes quando exercita recuperação sem concorrência |
| E11-B03 | Implementado e medido em WPF. Automação identifica a linha, foco e seleção preservados no controle |
| E11-B04 | Implementado. Dados pessoais e credenciais protegidos dentro de pastas do aplicativo. Cópia de binário comprovada passa por consentimento e recuperação |
| E11-B05 | Implementado na 13B. Contagem de perda de recuperação e nova verificação sob lease preservadas |
| E11-I01 | Tratado por fase. KTM 0 observado neste host. 6801 exercitado por injeção. Causa ambiental da alternância continua indeterminada |
| E11-I02 | Controles e motivos distintos para cobertura, tempo, uso, ACL e identidade. Hipótese das recusas históricas continua aberta |
| E11-I03 | Limitação histórica de WinGet e ConPTY. Sem atribuição de causa nova. Ver resultados da suíte |
| E11-I04 | Limites de identidade preservados, visíveis na cobertura da revisão. Recuperação e reinstalação seguem guardas próprias |
| E11-I05 | Invariante aplicado à ampliação. O snapshot do perfil só corrobora a prova de máquina, que também exige cadeia administrativa protegida, imagem atual e atestado |
| E11-I06 | Configuração serial preservada. Controles de lease, cancelamento e concorrência dentro dos testes existentes |
| E11-I07 | Builds vinculados ao commit. A suíte de produto usou o layout de artefatos interno ao checkout de laboratório |

## Limpeza do laboratório

Os dois worktrees descartáveis foram removidos. O bloqueio automático rejeitou a remoção recursiva da pasta temporária residual da tarefa, que fica preservada em `D:\Testes\Temp\WinCoreManager\13c-776e2f3`. Evidências e portátil permanecem na pasta de entrega. A conferência encontrou zero chaves de fixture 13C em HKCU. `cleanup.log`.

## Parecer para a Etapa 14

Manter o candidato em laboratório. A revalidação independente deve conferir o delta e a cobertura obrigatória ainda aberta de E11-M02 antes de recomendar homologação definitiva. A qualificação nativa inclui ProgramData com token elevado, HKLM nas duas visões, os cenários nativos pendentes de KTM e o roteiro do proprietário para vMix e Streamlabs. Os ensaios usaram somente arquivos, backups e chaves descartáveis.
