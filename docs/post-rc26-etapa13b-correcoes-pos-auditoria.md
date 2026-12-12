# RC.27 — Etapa 13B — Registro, KTM, estados e recuperação

A Etapa 13B corrige E11-A02, E11-M01 e E11-B01 e trata os achados diretamente ligados a eles no plano consolidado (B02, B05 e I01). A rota sem KTM passou a provar a remoção e a recuperação sem depender do nome do handle renomeado. Um único avaliador projeta o estado de cada recibo a partir do diário e da evidência atual, e Histórico, Backups e a própria recuperação usam essa projeção. O candidato segue bloqueado para homologação definitiva até a 13C, a revalidação da Etapa 14 e a qualificação nativa pelo proprietário. [Plano aprovado](post-rc26-etapa12-revisao-independente.md) · [Etapa 13A](post-rc26-etapa13a-correcoes-pos-auditoria.md) · [Auditoria](post-rc26-etapa11-auditoria.md)

## Identificação

| Campo | Valor |
| --- | --- |
| Worktree | D:\Testes\Worktrees\WinCoreManager\post-rc26 |
| Branch | feature/post-rc26-improvements |
| HEAD aprovado de partida | cd7ea9e502383d62b7dbd3872ebf713fd7ead34f |
| Commit dos binários anterior | 0aa7cdda72df39f86fdd2e3314e457cd8c2bf406 |
| Commit local do produto e dos binários | 38b0a498656b4002702cded7fd1b7a3dff50612c |
| Versão declarada | 1.0.0-rc.26 |
| Evidências | D:\Testes\WinCoreManager-Evidence\post-rc26\13b-correcoes-pos-auditoria |
| HEAD de documentação e estado final | entrega.txt nas evidências, para evitar autorreferência |
| Laboratório | Windows 11 build 26300, token filtrado, SDK 10.0.404, TEMP padrão nos testes (D: quebra WinGet, achado da RC.26) |

## E11-A02 · Rota do Registro sem KTM

**Causa confirmada nesta sessão.** A reprodução da Etapa 11 sobre `cd7ea9e` mostrou o defeito em condição nativa, sem injeção: RegRenameKey retornou 0, a origem desapareceu e NtQueryKey no handle retido continuou reportando `...\Parent\Leaf` (A5). A remoção A4 estacionou a chave e informou Inconclusive, e a recuperação devolveu a chave ao nome original e informou Failed. O mesmo A5 continua reportando o nome antigo depois da correção, como comportamento da plataforma neste host. [before/repro-etapa11-repro-output.log] · [after/repro-etapa11-repro-output.log]

**Prova posterior à mutação.** MoveRegistryLeaf não consulta mais o nome do handle depois da renomeação. A prova combina seis condições: a chamada do kernel sobre o handle já verificado, o nome de destino exclusivo do recibo (`WinCoreQuarantine-<id>`) ausente antes da chamada, o nome de origem livre depois dela, a reabertura do destino relativa à raiz na mesma hive e visão sem seguir links, a verificação do caminho pelo handle recém-aberto e a igualdade de valores, tipos nativos, bytes, descritor de segurança e carimbo de escrita entre o handle retido, o destino reaberto e o backup. Qualquer divergência preserva os dois nomes e informa Inconclusivo com a causa. A existência de uma chave no destino não basta: conteúdo, ACL e carimbo precisam coincidir com o handle movido. [Rota](../src/WinCoreManager/Services/Uninstaller/ResidueRegistryMutation.Quarantine.cs)

**Fases no diário.** O retorno do RegRenameKey é persistido (`RegistryMove = Parked` ou `Original`) antes do flush e das verificações. A falha dessa gravação também é Inconclusiva. Os recibos antigos sem o campo são lidos como `None`, e os estados continuam numéricos, com o novo valor `PartiallyRemoved` acrescentado ao final.

**KTM por operação e por fase (E11-I01).** A rota é escolhida em cada operação. Qualquer 6801 antes do commit (abertura dos ancestrais, abertura transacionada, preparação e exclusão transacionada) descarta a transação e só então segue para a rota sem KTM, que revalida tudo desde o início. Um erro no commit tem resultado desconhecido. O próprio Registro decide: se a chave ou o valor ainda está presente, a operação falhou sem mutação. Se não está, a remoção é confirmada. Se a leitura falha, o recibo fica Inconclusivo. Depois do commit, qualquer verificação incompleta produz Inconclusivo, nunca Falha. Nenhuma configuração do Windows é alterada e não há cache de disponibilidade.

**Recuperação sem KTM de remoções transacionadas.** Uma chave removida com KTM e recuperada depois de o KTM ficar indisponível é reconstruída sob o nome de quarentena do recibo, criado com disposição de chave nova. O diário registra a rota antes da criação. Valores, tipos e segurança são gravados e verificados, e a chave é então renomeada ao nome original sem substituição, com a mesma prova acima. Se algo falhar antes da renomeação, a cópia parcial criada pela própria chamada é removida e o recibo continua apto a nova tentativa. O carimbo do pai registrado na remoção continua obrigatório, e o nome original ocupado é conflito. Dono e grupo só são regravados quando diferem, porque um token comum pode não conseguir atribuir de novo o próprio proprietário.

**Valores avulsos e ARP órfã.** A reavaliação manteve a restrição. A única alternativa sem KTM para um valor exigiria backup seguido de exclusão direta, sem atomicidade em relação a escritores concorrentes, numa chave compartilhada por outros valores. Estacionar a chave inteira alteraria os valores irmãos. Uma entrada de quarentena sob Uninstall apareceria como programa enquanto existisse. A restrição agora é explícita e não bloqueia os demais itens. A revisão sonda o KTM na hive afetada e exibe o motivo antes do consentimento. Se o KTM sumir depois, a execução recusa o item como Bloqueado sem mutação e os resíduos independentes seguem normalmente. O texto em PT-BR e EN-US explica a razão e informa que uma nova tentativa pode funcionar quando o KTM voltar.

## Reconciliação de recibos (E11-B01)

O avaliador lê o diário, verifica o backup pelo digest do recibo e observa os dois nomes da chave. A observação nunca grava nada. A recuperação e o descarte repetem a avaliação sob o mesmo lease que serializa as duas operações.

| Evidência atual | Estado no diário | Resultado | Ação |
| --- | --- | --- | --- |
| Estacionada igual ao backup, original livre | Removed, BackedUp, Inconclusive ou Restoring | Disponível. Quando o diário não confirmou, o detalhe informa a reconciliação | Recuperar. Descarte bloqueado, pois deixaria a chave estacionada órfã |
| Estacionada íntegra e original ocupado | Qualquer | Conflito | Preserva os dois. A recuperação informa destino ocupado e não sobrescreve |
| Original igual ao backup, estacionada ausente | Restoring ou RegistryMove = Original | Recuperado. A recuperação conclui o recibo sem repetir a renomeação | Descarte permitido |
| Original igual ao backup, estacionada ausente | Failed, BackedUp, Checking ou Selected sem movimento confirmado | Sem alteração. A chave original foi preservada | Descarte permitido |
| Original igual ao backup, estacionada ausente | Inconclusive antigo ou movimento Parked confirmado | Inconclusivo. A origem existe, mas não há prova de que a recuperação a devolveu | Nada automático. Backup preservado |
| Estacionada alterada | Qualquer | Inconclusivo, cópia alterada | Nada automático |
| Original com outro conteúdo e estacionada ausente | Qualquer | Inconclusivo, identidade divergente | Nada automático |
| Nenhum dos dois nomes | Qualquer | Inconclusivo, ambos ausentes | Nada automático. Backup preservado |
| Leitura impossível ou backup divergente do recibo | Qualquer | Inconclusivo, estado impossível de comprovar | Nada automático |

Recibos transacionados seguem a mesma regra pelo alvo: presente e igual ao backup significa transação sem efeito, ausente sem confirmação no recibo significa remoção não confirmada e preservada. Arquivos e pastas usam a identidade do original, a presença do payload e o estado registrado. Uma movimentação interrompida aparece como Pendente e recuperável. A recuperação verifica o payload antes de devolvê-lo. Nenhum recibo é descartado automaticamente e nenhum estado inconclusivo vira concluído sem verificação.

## Estados parciais (E11-M01) e descarte (E11-B05)

**Execução.** Uma árvore que para depois de remover ao menos um membro produz o resultado `PartiallyRemoved`, com o estado de recibo homônimo. Antes de informar o resultado, o executor fixa cada membro: removido com backup, preservado (Canceled, com motivo de cancelamento ou de interrupção da pasta) ou incerto (mantém o checkpoint para a recuperação). Sem nenhum membro alterado, o resultado continua cancelado ou com falha. O Histórico registra Interrompido quando há remoção parcial ou inconclusiva e Cancelado apenas quando nada mudou. O resumo da execução informa removidos, parciais, inconclusivos, falhas, bloqueados e não executados.

**Projeção.** Backups ganhou os estados Parcial e Sem alteração. Concluído deixou de ser usado para cancelamentos sem mutação. Árvores mostram removidos, preservados, sem confirmação e recuperados. A recuperação parcial aparece como Parcial e recuperável até o último membro voltar. Um grupo só é descartável quando todos os membros estão em estado final do executor.

| Representação | Execução | Histórico | Backups |
| --- | --- | --- | --- |
| Não iniciada ou em andamento | Recibo Selected/Checking/BackedUp | Interrompido até o término | Pendente ou Sem alteração, conforme a evidência |
| Conclusão integral | Success | Sucesso | Disponível |
| Conclusão parcial / cancelamento após mutação parcial | PartiallyRemoved | Interrompido | Parcial, recuperável |
| Cancelamento sem mutação | SkippedCancelled | Cancelado | Sem alteração, descartável |
| Falha individual | Failed | Falha | Sem alteração, Pendente ou Inconclusivo, pela evidência |
| Bloqueio sem mutação (KTM) | SkippedInvalid | Falha (bloqueio contado no resumo) | Sem alteração |
| Interrupção | Recibo intermediário | Interrompido | Pendente, Disponível ou Inconclusivo, pela evidência |
| Inconclusivo | Inconclusive | Interrompido | Inconclusivo |
| Recuperação parcial / integral | Restoring / Restored | Falha / Sucesso da recuperação | Parcial / Recuperado |
| Conflito | Destino ocupado na recuperação | Falha da recuperação | Conflito |

**Descarte.** A confirmação informa quantos dos backups selecionados ainda permitem recuperar itens removidos e perderão essa recuperação. Pendentes, parciais não confirmados, conflitos e inconclusivos continuam fora da seleção.

## Reproduções antes e depois

| Reprodução | Antes (cd7ea9e) | Depois |
| --- | --- | --- |
| A1 · árvore cancelada após mover um membro | SkippedCancelled, Histórico Cancelado, topo Canceled, membros Selected/BackedUp/Removed, Backups Concluído sem recuperação, Histórico recuperável | PartiallyRemoved, Histórico Interrompido, topo PartiallyRemoved, membros Removed/Canceled, Backups Parcial e recuperável nas duas superfícies |
| A2 · recibos Failed sintéticos | Arquivo: Backups Inconclusivo e não recuperável, Histórico recuperável | Arquivo: Pendente e recuperável nas duas superfícies. Registro: Inconclusivo nas duas, backup sintético inválido |
| A4 · chave folha com KTM 6801 nativo | Inconclusive após estacionar e Failed após devolver | Removed e Restored, com o nome antigo ainda reportado pelo handle |
| A5 · nome após RegRenameKey | Handle retido com o nome antigo | Inalterado. Comportamento da plataforma, ignorado pela nova prova |
| Testes existentes de Registro com KTM 6801 neste host | 7 reprovações em cd7ea9e, entre elas os cenários restore e interruption da quarentena sem KTM | Cenários sem KTM aprovados. Controles que exigem KTM ativo ficam ignorados com o motivo |

## Testes criados

| Teste (Rc27SelectiveExecutionTests salvo indicação) | Cobertura | Tipo |
| --- | --- | --- |
| Stage13B_A02_RenameRouteProvesRemovalAndRecoveryEvenWithStaleHandleName (2) | Remoção e recuperação efetivas com e sem nome antigo injetado, fases Parked/Original, ACL e tipos preservados, outra visão intacta | 6801 injetado, rename nativo em hive de aplicativo |
| Stage13B_A02_ForcedKtmUnavailabilityBlocksValueBeforeConsentAndWithoutMutation | Restrição antes do consentimento, valor Bloqueado sem mutação, folha independente concluída | 6801 injetado |
| Stage13B_A02_TransactedRemovalRecoversWhenKtmBecomesUnavailable (3) | Recuperação sem KTM de remoção transacionada, origem recriada como conflito sem sobrescrita, interrupção após a renomeação final concluída sem repetir a mutação | 6801 injetado, chave descartável em HKCU |
| Stage13B_B01_RenameReceiptsReconcileFromCurrentEvidence (8) | Inconclusive antigo com estacionada íntegra, origem presente sem prova, Restoring concluído, origem recriada, estacionada alterada, ambos ausentes, interrupção antes e depois da renomeação | 6801 injetado, estados de recibo regravados |
| Stage13B_B02_EditAfterRenameIsReportedAsChangedContentAndPreserved | Edição concorrente após rename: Inconclusivo com causa de conteúdo alterado e cópia preservada | Escrita concorrente nativa |
| Stage13B_M01_CancelledTreeIsPartialOrUnchangedInResultHistoryAndBackups (2) | Cancelamento antes e depois de mutação, membros fixados, resultado, Histórico, Backups e recuperação | Nativo em NTFS |
| Stage13B_M01_PartialAndFullTreeRecoveryAgreeAcrossSurfaces | Recuperação parcial com backup em uso e conclusão posterior | Nativo em NTFS |
| Stage13B_I01_NativeKtmRemovalHandlesCommitOutcomeAndRecoversAfterKtmLoss | Commit nativo com erro reportado depois de aplicado, perda de KTM antes da recuperação | KTM nativo em HKCU. Ignorado nesta sessão (6801) |
| Rc27Stage09BackupTests.Stage13B_B05_DiscardConfirmationCountsBackupsThatLoseRecovery | Contagem de recuperações perdidas na confirmação, estado Sem alteração | Nativo |
| Rc27Stage09BackupTests.Stage13B_LegacyReceiptWithoutNewFieldsReadsWithDefaultsAndKeepsItsState | Recibo sem RegistryMove e estado numérico | Nativo |

Recuperação concorrente com descarte segue coberta por DiscardWhileRecoveryOwnsTheJournalPreservesBackupsAndProcessesIndependentEntries, que passou.

Os testes com falha injetada declaram a fase: `KtmUnavailableForTest` força 6801 por fase e `StaleRenamedHandleNameForTest` reproduz o nome antigo no handle renomeado. As operações sobre hives de aplicativo e chaves descartáveis em HKCU executam RegRenameKey, RegFlushKey, criação, gravação e exclusão nativas. Hives de aplicativo recusam RegSetKeySecurity porque todas as chaves compartilham um descritor, por isso a reconstrução sob o nome de quarentena usa chave descartável em HKCU.

## Expectativas alteradas em testes existentes

| Teste | Antes | Agora | Motivo |
| --- | --- | --- | --- |
| Stage07C_InterruptedOrBusyTreeRestoresOnlyRemovedMembers(busy) e Stage07C_LateChildRemainsAndHistoryRecordsPartialRecovery | FailureCount 1, Histórico Falha | PartialCount 1, Histórico Interrompido | E11-M01: árvore parcial deixou de ser falha simples |
| EmptyDirectoryInterruptionKeepsUnconfirmedBackup | Recibo interrompido não recuperável | Recuperável e devolvido, com backup verificado pelo digest | E11-B01: reconciliação após mutação comprovada |
| InactiveKtm...(single-value), MachineRegistryValueAndLeaf... (ramo 6801), MachineRegistryInterruptionAfterCommit... (ramo 6801) | Valor como Failed e sem motivo prévio | Valor Bloqueado sem mutação e motivo antes do consentimento | E11-A02: restrição explícita de valores avulsos |
| RegistryInterruptionAfterCommit..., RegistryValueConflict..., RegistryValueAndLeafPreserve..., Rc27Stage08 OrphanArpRealHkcuEntry... | [Fact] | [HkcuKtmFact], ignorado com o código 6801 registrado | Controles nativos da rota transacional. Também reprovavam em cd7ea9e neste host com KTM 6801 (before/base-failset.log) |

## Validação

| Validação | Resultado e evidência |
| --- | --- |
| Suíte integral serial WinCoreManager.Tests, mesma fonte do commit de produto | 3.534 testes, 3.523 aprovados, 0 falhas, 11 ignorados. Cinco ignorados são controles nativos de KTM (6801). Os outros seis são preexistentes de ambiente: elevação, link simbólico e segundo volume. after/full-candidate.trx |
| Grupos dentro da suíte integral | Stage13B 20 + 1 ignorado. Rc27SelectiveExecutionTests 79 + 7 ignorados. Rc27Stage09Backup 15. Rc27Stage08 24 + 1. Rc27Stage10 3. Registro 60 + 3. Residue* 309 + 3. Localização 36. Janelas/WPF 232. Histórico 37. Descarte 14. Lease e concorrência 35 + 1. Stage13A 10 + 1 |
| Controles dirigidos | 68 testes, 64 aprovados, 4 ignorados (KTM e elevação 13A). after/controles-13b.trx |
| Reproduções Etapa 11/12 | before/etapa11-repro.trx (defeitos reproduzidos, 6/6 asserções de defeito verdadeiras) e after/etapa11-repro.trx (as asserções A1 e A2 de defeito deixam de valer) |
| Builds Release independentes | Solução, VisualHarness, PortableReleaseVerifier e NebulaFeaturesHarness.Tests, com -warnaserror --no-incremental em checkout limpo de 38b0a498656b4002702cded7fd1b7a3dff50612c. Zero avisos e zero erros. build-final-*.log e build-timeline.log |
| NebulaFeaturesHarness.Tests | 54/54. nebula-final.trx |
| Portátil de laboratório | package\WinCoreManager-1.0.0-rc.26-win-x64-portable.zip, 316 entradas no ZIP e 311 no manifesto. Test-ReleaseChecksums em UnsignedCandidate associou o pacote a 38b0a498656b4002702cded7fd1b7a3dff50612c. portable-build.log e provenance.log |
| Smoke PT-BR e EN-US | Verificador de pacote exit 0, janela WinCore Manager, navegação Desinstalador/Uninstaller, SQLite pronto e quick_check ok antes e depois do fechamento, WM_CLOSE exit 0 e zero processos residuais nas duas cópias descartáveis. smoke-final.log |
| Graphify | Atualização incremental. 20.702 nós, 67.032 arestas e 570 comunidades. A consulta encontrou SelectiveAssessment, Assess, SelectiveRegistryMove e VerifyMoved. graphify-update.log e graphify-query-final.log |
| KTM nativo | HKCU\Software e HKLM\SOFTWARE com 6801 às 17:38 e às 17:58. ktm-nativo-readonly.log |

| SHA-256 | Valor |
| --- | --- |
| WinCoreManager.exe | 52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E (host inalterado desde a 13A) |
| WinCoreManager.dll | 1CC069489F236FAACD7BE0B40611B875CA526021DBB3034ED5F54364E6D87B8F |
| ZIP portátil | 74B6849A2E216E4BA2822067EF477BAFB2A4521C392936F8750C6A483973099C |

Caminho do portátil: D:\Testes\WinCoreManager-Evidence\post-rc26\13b-correcoes-pos-auditoria\package\WinCoreManager-1.0.0-rc.26-win-x64-portable.zip

## Garantias preservadas

Política de propriedade, consentimento individual, separação usuário/máquina, SID do recibo, atestado protegido de máquina, revalidação imediatamente anterior à mutação, guarda de ACL do Registro de máquina, recusa de links simbólicos do Registro, recusa de prefixo de quarentena em caminhos revisados, integridade por digest dos backups, recuperação sem sobrescrita, exclusão mútua entre recuperação e descarte pelo lease do diário, guarda de ProgramData da 13A e compatibilidade com recibos e estados numéricos existentes. A rota transacional continua sendo a primeira escolha quando o KTM responde.

## Situação dos 17 achados

A severidade e os critérios continuam na matriz aprovada da Etapa 12. [Matriz aprovada](post-rc26-etapa12-revisao-independente.md#matriz-dos-17-achados)

| Achado | Grupo | Situação |
| --- | --- | --- |
| E11-A01 | 13A | Implementado. Qualificação elevada e caso vMix pendentes |
| E11-A02 | 13B | Implementado. Prova sem nome do handle, fases persistidas, KTM por fase, commit com resultado desconhecido, recuperação sem KTM. Qualificação nativa com KTM ativo pendente (KTM 6801 neste host durante toda a validação) |
| E11-M01 | 13B | Implementado. Resultado, recibo, Histórico e Backups parciais coerentes |
| E11-M02 | 13C | Aberto. Depende do contrato da 13B, agora disponível. A rota sem KTM aceita só folhas de texto, conforme a prova atual |
| E11-M03 | 13C | Aberto |
| E11-B01 | 13B | Implementado. Reconciliação pela evidência atual, sem descarte automático |
| E11-B02 | 13B | Implementado. Ramos determinísticos por fase, nome antigo injetado, edição após rename com causa e preservação |
| E11-B03 | 13C | Aberto |
| E11-B04 | 13C | Aberto |
| E11-B05 | 13B | Implementado. Confirmação conta os backups que perderão a recuperação |
| E11-I01 | 13B | Tratado por operação e fase. Causa ambiental do 6801 segue indeterminada |
| E11-I02 | 13C | Hipótese histórica mantida |
| E11-I03 | 14 | Intermitências de WinGet e dispatcher WPF mantidas, sem nova causa atribuída |
| E11-I04 | 13C/14 | Preservado |
| E11-I05 | 13A/13B/13C | Invariante mantido. A 13B não ampliou autoridade de pistas |
| E11-I06 | 14 | Série serial preservada |
| E11-I07 | 14 | Build da solução com artefatos dentro do checkout |

## Limitações remanescentes

- O KTM retornou 6801 em HKCU e HKLM durante toda a sessão (ktm-nativo-readonly.log). Os controles nativos da rota transacional ficaram ignorados com o motivo registrado. A rota com KTM ativo, o commit com resultado desconhecido nativo e a perda de KTM entre remoção e recuperação em hive real precisam de qualificação quando o KTM responder.
- A rota sem KTM aceita apenas folhas de configuração de software com valores REG_SZ/REG_EXPAND_SZ, como antes. Tipos adicionais e subárvores pertencem a E11-M02.
- Recibos Inconclusivos antigos com a origem idêntica ao backup e sem prova persistida permanecem Inconclusivos, por decisão da revisão. Não há ação manual de encerramento nesta etapa.
- Uma interrupção entre a criação da chave de quarentena e a gravação de todos os valores, na recuperação sem KTM, deixa a cópia parcial sob o nome de quarentena, apresentada como cópia alterada e preservada.
- A qualificação elevada de HKLM e ProgramData, a matriz UAC/Administrator Protection e os cenários vMix e Streamlabs reais continuam com o proprietário.

## Próxima etapa

13C: E11-M02 e I05 sobre o contrato de estados e de prova desta etapa, depois E11-M03, B03, B04, I02 e I04. Modelo recomendado GPT 6.2 Sol Extra High, complexidade alta, com revisão cruzada Opus 5.5 Extra High. A Etapa 14 revalida o candidato completo em sessão independente.
