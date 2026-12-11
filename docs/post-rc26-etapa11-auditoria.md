# RC.27 — Etapa 11 — Auditoria técnica final automatizada

Auditoria independente do candidato RC.27 na branch feature/post-rc26-improvements, worktree D:\Testes\Worktrees\WinCoreManager\post-rc26. A versão declarada continua **1.0.0-rc.26**. Nenhuma correção de produção foi feita. As reproduções ficaram num worktree descartável fora do candidato. [Roadmap](post-rc26-roadmap.md) · [Backlog](post-rc26-backlog.md) · [Etapa 10](post-rc26-etapa10.md)

- Baseline pública RC.26: f3f692d89d6aaae8b6ccb7db1ee8de22d169dbbd.
- HEAD auditado: 8a25bb446a411042ec75d1dc756351d6488136fe. Binários de produto: 63bfb03dbb33088fab602fd132a6d63e9a7bcb81 (os commits posteriores alteram apenas documentação e diagnóstico de teste).
- Evidências: D:\Testes\WinCoreManager-Evidence\post-rc26\11-auditoria-final.
- Ambiente: Windows 11 26H2, build 26300.10248, token administrativo filtrado, UAC ativo, SDK .NET 10.0.404.

## 1. Resumo executivo

**Parecer: candidato não apto à homologação definitiva como está.** A arquitetura de segurança das Etapas 02–10 se sustentou: nenhuma rota encontrada autoriza remoção sem consentimento, revalidação e backup, e nenhuma operação destrutiva apagou dados fora do escopo. Os problemas estão na **eficácia** em duas rotas que o objetivo do proprietário exige, e em **resultados reportados de forma incorreta**.

| ID | Severidade | Achado | Estado |
| --- | --- | --- | --- |
| E11-A01 | Alto | Toda remoção e recuperação de máquina em ProgramData é recusada no Windows com ACL padrão. Os testes de máquina contornam a guarda. | Confirmado no componente; ponta a ponta pendente de VM |
| E11-A02 | Alto | Sem KTM (6801), o fallback por RegRenameKey move a chave e reporta falha; a recuperação devolve a chave e também reporta falha. Valores avulsos e ARP órfã ficam impossíveis. O KTM do host alternou de 0 para 6801 no mesmo boot. | Confirmado e reproduzido |
| E11-M01 | Médio | Árvore cancelada após mover membros é apresentada como "Não executado/Cancelado" e, em Backups, como "Concluído". | Confirmado e reproduzido |
| E11-M02 | Médio | O Registro só remove folhas cujos valores sejam todos caminhos exatos ou valores avulsos com caminho exato/ProductCode. Chaves de protocolo, ProgID, configurações com DWORD e chaves vazias permanecem. | Confirmado por análise estática |
| E11-M03 | Médio | Profundidade 6, 4.096 sondas e 1,5 s de relógio por fonte tornam incompletas pastas extensas ou profundas (perfil Electron), bloqueando a remoção da pasta inteira. | Parcialmente reproduzido |
| E11-B01…B05 | Baixo | Recibos Failed presos; testes dependentes do ambiente; acessibilidade e virtualização; lista de extensões pessoais; confirmação de descarte. | Ver seção 6 |
| E11-I01…I07 | Informativo | Volatilidade do KTM, hipótese das recusas sob carga, WinGet e TEMP, retenção, influência de dados do perfil, serialização dos testes, layout de artefatos. | Ver seção 6 |

Suíte integral nesta etapa: **3.510 descobertos, 3.509 executados, 3.499 aprovados, 10 reprovados, 1 ignorado**. Nove reprovações decorrem de E11-A02 com o KTM inativo; uma é a fixture `BusyAndDenied`, cuja causa foi determinada (seção 8). Os quatro builds passaram sem avisos e o portátil foi verificado.

## 2. Escopo e metodologia

- **Escopo.** Todo o diff RC.26 → HEAD (seção 3), com leitura integral dos componentes destrutivos e de autorização: `ResidueOwnershipPolicy`, `SelectiveResidueExecution` (arquivo, árvore, diretório vazio, transferência), `SelectiveResidueJournal`, `ResidueRegistryMutation.Selective/Quarantine`, `ResidueBackupInventory`, `MachineResidueEvidence`, `MachineResidueProcessTrust`, âncoras históricas, `OrphanArpVerifier`, leitores de investigação e os view models de Revisar resíduos e Backups.
- **Hipóteses antes dos testes.** Cada achado partiu de uma hipótese verificável e de uma reprodução mínima. Critério de parada: reprodução determinística, ou registro explícito de hipótese não reproduzida.
- **Reproduções isoladas.** Seis testes novos (A1–A6) num worktree descartável no HEAD, em D:\Testes\Temp\WinCoreManager\etapa11-8a25bb4\repro. Nenhuma expectativa de teste do candidato foi alterada. As fontes das reproduções foram copiadas para `repro-src` nas evidências.
- **Suítes.** Quatro builds Release independentes; suíte integral serial com artefatos dentro de um worktree descartável limpo; filtros dirigidos com TEMP em C: e em D:; NebulaFeaturesHarness.Tests.
- **Graphify.** O grafo do worktree (20.528 nós, construído em 68896f06, código idêntico ao HEAD) foi consultado para mapear dependentes das guardas afetadas. Não foi atualizado, porque a auditoria não mudou código.

## 3. RC.26 versus candidato

107 arquivos alterados, 16.123 inserções e 245 remoções: **60 adicionados, 47 modificados, 0 removidos**. Lista completa em `diff/name-status.txt` e `diff/stat.txt`.

| Grupo | Conteúdo | Observação |
| --- | --- | --- |
| Serviços novos (Uninstaller) | Investigação de arquivos e Registro, identidade/snapshot, política de propriedade, execução seletiva, diário, inventário de backups, evidência e procedência de máquina, ARP órfã, enriquecimento de instaladores, âncoras históricas | Núcleo da RC.27 |
| Modificados no núcleo | `PostUninstallResidues`, `RegistryProgramInventory`, `ResidueAnalysis`, `ResidueQuarantine`, `ResidueFileGuard`, `ResidueSafety`, `ResidueRegistryMutation`, `ResidueCleanup`, `UninstallExecution` | `UninstallBatchRunner` grava o snapshot no Histórico; quarentena legada ganhou estado `Discarding` e SID |
| Persistência | `HistoryRecord.ResidueSnapshotId`, `QuarantineEntry.OwnerSid`, `QuarantineEntryState.Discarding`, recibos JSON do diário, snapshots DPAPI (7 dias, 256 arquivos, 512 KiB) e evidências de máquina | Sem migração destrutiva; campos novos opcionais |
| Interface | `ResidueScanWindow`, `ResidueBackupWindow` (nova), `HistoryPage`, `UninstallersPage`, `BulkObservableCollection` | Ver E11-B03 |
| Localização | 343 linhas em PT-BR e EN-US, com paridade testada | Sem regressão observada |
| Fora do desinstalador | `ExternalNavigation.OpenFolder`, extração de `ReadRunState` em serviços, parâmetro `checkAvailability` em atalhos de inicialização, `MachineUninstallPolicy.IsLocalWindowsClient` interno | Refatorações sem mudança de comportamento padrão |
| Testes | 17 arquivos novos ou alterados; `xunit.runner.json` desativa paralelismo de coleções | Ver E11-I06 |
| Licenças | `NOTICE-BCUninstaller.md` registra o conceito portado em `InstallerMetadataEnricher` | Atribuição coerente |
| Dependências | Nenhum pacote novo | — |

Nenhuma funcionalidade foi removida. A regressão potencial mais relevante é de comportamento: itens antes elegíveis no fluxo legado agora passam pela política nova (`IsEligibleForCleanup` exige `Policy` nula).

## 4. Matriz de cobertura

| Área (seção da instrução) | Situação | Achados |
| --- | --- | --- |
| 4. Identidade e snapshot | DPAPI por usuário com entropia do ID, SID e versão verificados, retenção de 7 dias, atestado de máquina por hash do snapshot inteiro. O perfil é tratado como pista. | E11-I04, E11-I05 |
| 5. Arquivos, pastas e atalhos | Identidade por handle, hard links e reparse points recusados, ADS preservados, cancelamento e tempo por fonte registrados. Limites reduzem a eficácia em resíduos grandes. | E11-M03, E11-B04 |
| 6. Registro | Caminho físico e visão WOW64 preservados, tipos nativos e ACL restaurados, links simbólicos recusados. Escopo de remoção estreito. | E11-M02 |
| 7. KTM e rota alternativa | Rota transacional correta quando o KTM está ativo. Rota alternativa ineficaz neste host. Ramo de teste da Etapa 10 depende do ambiente. | E11-A02, E11-B02, E11-I01 |
| 8. Propriedade e consentimento | Consentimento por revisão e local à sessão, revogação ao desmarcar, decisão idêntica exigida na execução, seleção em massa só para Exclusivo. | E11-B04 |
| 9. Elevação e máquina | Procedência do EXE, dependências e cadeia de diretórios verificadas; SID do desktop; atestado protegido. A guarda de cadeia é excessiva para ProgramData. | E11-A01, E11-I05 |
| 10. Remoção, quarentena e recuperação | Move por handle com RenameNoReplace, digest e metadados antes e depois, recuperação sem sobrescrita. Resultado de árvore cancelada mal reportado. | E11-M01, E11-A02 |
| 11. Backups | Lease compartilhado, pins, exclusão por handle, estado `Discarding`, SID e grupo validados. Recibos Failed ficam presos. | E11-B01, E11-B05 |
| 12. Instaladores | Enriquecimento MSI/NSIS/Inno/Squirrel/Electron/InstallShield/WiX/MSIX coberto por fixtures. Âncoras históricas exigem assinatura, ACL e chave HKLM protegida. Eficácia real depende de A01, A02 e M02. | E11-A01, E11-A02, E11-M02 |
| 13. Interface | PT-BR/EN-US com paridade, consentimento adicional por item, resumo de descarte. Lacunas de acessibilidade e de virtualização com grupos. | E11-B03, E11-M01 |
| 14. Desempenho e concorrência | Guarda de versão e token, lote único de Reset, revalidação imediata antes de mutar. Ganhos sem redução de cobertura identificada. | E11-B03, E11-I02 |
| 15. Intermitências | Ver seção 8. | E11-I01, E11-I02, E11-I03 |

## 5. Reproduções

Todas no worktree descartável, com saída em `repro-output.log` e TRX em `trx/`.

| ID | Cenário | Resultado observado |
| --- | --- | --- |
| A1 | Árvore com dois arquivos e uma subpasta; cancelamento disparado após o primeiro arquivo ser movido | Item `SkippedCancelled` com "Não executado — operações seguintes canceladas pelo usuário"; Histórico `Cancelled`; membro `nested.dll` em `Removed` e ausente do disco; inventário de backups `Completed`, sem recuperação nem descarte; recuperação pelo Histórico funciona |
| A2 | Recibos `Failed` com payload (arquivo, chave e chave renomeada) | Sempre `Inconclusive`, nunca descartáveis; o arquivo é recuperável pelo Histórico mas não aparece como recuperável em Backups; as chaves não são recuperáveis nem descartáveis |
| A3 | Guarda `IsAdministratorControlledChain` real | `C:\ProgramData` = falso; subpasta de ProgramData já restrita a SYSTEM/Administradores = falso; `C:\Program Files` = verdadeiro; descritor herdado típico de pasta de fornecedor em ProgramData = não controlado |
| A4 | Folha em hive de aplicação com KTM 6801, remoção e recuperação | Remoção `Failed/Inconclusive` (HRESULT 0x80131620) com a chave já estacionada como `WinCoreQuarantine-<id>`; recuperação `Failed` com a chave já devolvida a `Leaf` |
| A5 | `RegRenameKey` bruto e `NtQueryKey` no mesmo handle | Após renomear com sucesso, o handle continua reportando o nome antigo; reabrir pelo novo nome reporta o nome novo |
| A6 | Pastas de perfil com profundidade 8, 5 e com 5.000 arquivos | 5.000 arquivos: fonte Roaming `Limited` em 4.096 sondas, raiz `Incomplete`, 2,6 s. Profundidade 8: fonte `Limited` e ramo profundo incompleto, que pela política torna a raiz `Mixed`. Profundidade 5: fonte completa. (Sem snapshot, nenhum dos casos seria elegível; o teste mede só a investigação.) |

## 6. Achados

### E11-A01 — ProgramData sempre recusado na execução e recuperação de máquina

- **Severidade:** Alto. **Estado:** confirmado na guarda com ACLs reais; efeito ponta a ponta pendente de sessão elevada.
- **Onde:** `SelectiveResidueExecution.EnsureMachinePath` ([SelectiveResidueExecution.cs:507-515](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueExecution.cs#L507)), chamada antes de cada movimento, remoção e recuperação de máquina (mesmo arquivo, linhas 356, 382 e 407; `.Tree.cs` 51, 94, 111 e 138; `.Transfer.cs` 51, 67, 87, 119 e 158). `WindowsRecycleRemover.IsAdministratorControlledChain` ([ResidueProgramData.cs:878-892](../src/WinCoreManager/Services/Uninstaller/ResidueProgramData.cs#L878)). Também `PostUninstallResidues.Historical.cs` linhas 107 e 398 para âncoras fora de Program Files.
- **Causa:** a guarda percorre toda a cadeia até a raiz e exige, em cada ancestral, que o token padrão não tenha `0x156` (criar arquivo, criar pasta, gravar EA/atributos, excluir filho) além de WRITE_DAC/WRITE_OWNER/DELETE. O próprio `C:\ProgramData` concede a BUILTIN\Users `(CI)(WD,AD,WEA,WA)`, aplicável à pasta. Portanto qualquer caminho sob ProgramData falha, mesmo quando a pasta do fornecedor é restrita a SYSTEM e Administradores.
- **Impacto:** resíduos de máquina em ProgramData, como os dados do caso vMix, são apresentados, recebem consentimento e falham na execução com "VolumeTrust". O objetivo de remover resíduos legítimos de máquina não é atingido nessa raiz. A documentação da 07B afirma execução e recuperação em ProgramData.
- **Por que os testes passaram:** `EnsureMachinePath` retorna cedo quando `journal.TrustCurrentUserForTest` está ativo, e todos os testes de máquina usam esse atalho.
- **Evidência:** reprodução A3. ProgramData = falso, subpasta já restrita = falso, Program Files = verdadeiro, descritor herdado de pasta de fornecedor = não controlado.
- **Relação:** introduzido nas Etapas 07B/07C; não detectado nas Etapas 08–10.
- **Recomendação:** separar a exigência dos ancestrais (impedir troca, renomeação ou redirecionamento de componentes: DELETE, DELETE_CHILD, WRITE_DAC, WRITE_OWNER e proprietário confiável) da exigência sobre a pasta imediata e o objeto. Criar ao lado do atalho de teste um caso que avalie descritores reais de ProgramData. Não relaxar a guarda para Program Files.
- **Complexidade:** média. **Modelo:** Opus 5.5 Extra High.

### E11-A02 — Rota sem KTM move a chave e reporta falha; valores e ARP órfã ficam impossíveis

- **Severidade:** Alto. **Estado:** confirmado e reproduzido de forma determinística nas condições atuais do host.
- **Onde:** `ResidueRegistryMutation.MoveRegistryLeaf` e `VerifyLeaf` ([ResidueRegistryMutation.Quarantine.cs:66-112](../src/WinCoreManager/Services/Uninstaller/ResidueRegistryMutation.Quarantine.cs#L66)), `WindowsStartupRunRegistry.MatchesPath` ([WindowsStartupRunRegistry.cs:425](../src/WinCoreManager/Services/Startup/WindowsStartupRunRegistry.cs#L425)), desvio em `RemoveSelective` ([ResidueRegistryMutation.Selective.cs:70-75](../src/WinCoreManager/Services/Uninstaller/ResidueRegistryMutation.Selective.cs#L70)), restrições em `QuarantineRegistryLeaf` (linhas 26-29), recuperação em `SelectiveResidueExecution.Restore` (linhas 318-341).
- **Causa:** depois de `RegRenameKey` bem-sucedido, a verificação compara o nome retornado por `NtQueryKey` no mesmo handle com o destino. Neste host o handle renomeado continua reportando o nome antigo (reprodução A5); reabrir pelo nome novo reporta o nome correto. A verificação lança `Changed`, convertido em `SelectiveRegistryInconclusiveException`.
- **Impacto:**
  - A chave é estacionada como `WinCoreQuarantine-<id>` e o item aparece como falha inconclusiva.
  - A recuperação devolve a chave ao nome original, porém retorna `Failed` e deixa o recibo `Inconclusive`. Uma nova tentativa encontra a chave estacionada ausente.
  - Com 6801, valores avulsos são recusados por desenho ("Este valor só pode ser removido com uma transação"), e a ARP órfã também, porque o fallback só aceita folhas da fonte Software.
  - Resultado: com o KTM inativo, a parte de Registro do Desinstalador Avançado não remove nada com sucesso comprovado. Sem perda de dados: valores, tipos e ACL foram preservados.
- **Condições:** KTM inativo. Neste host a sonda somente leitura retornou 0 às 14:55 (Etapa 10) e 6801 às 15:42 e 15:45 (Etapa 11), no mesmo boot (04:17) e na mesma build. A memória da RC.26 também registrou 6801 em HKCU.
- **Evidência:** `ktm-probe.log`; `ktm-registry-tempC.trx` e `ktm-registry-tempD.trx` (mesmo resultado nos dois volumes de TEMP); reproduções A4 e A5; suíte integral (seção 7).
- **Relação:** rota criada na 07B e adaptada na Etapa 10. A Etapa 10 qualificou o ramo 6801 com o KTM nativo ativo, e o ramo agora falha: `MachineRegistryValueAndLeafUseThePhysicalRedirectedKeyAndRestoreWithoutOverwriting` espera uma falha e obtém duas.
- **Recomendação:** verificar a renomeação abrindo o destino a partir do handle do pai e comparando identidade estável (valores, tipos, ACL, LastWrite) e a ausência da origem, sem confiar no nome reportado pelo handle renomeado. Reportar sucesso somente com essa prova. Requalificar as rotas com KTM ativo e inativo. Avaliar rota não transacional com backup e comparação para valores avulsos e ARP órfã, ou declarar a limitação na interface antes do consentimento.
- **Complexidade:** média. **Modelo:** Opus 5.5 Extra High.

### E11-M01 — Árvore cancelada com membro já movido é apresentada como não executada

- **Severidade:** Médio. **Estado:** confirmado e reproduzido (A1).
- **Onde:** `RemoveTree` ([SelectiveResidueExecution.Tree.cs:25-35](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueExecution.Tree.cs#L25)); captura do cancelamento e estado final em `ExecuteAsync` ([SelectiveResidueExecution.cs:158-186](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueExecution.cs#L158)); `DescribeSelectiveState` ([ResidueBackupInventory.cs:390-403](../src/WinCoreManager/Services/Uninstaller/ResidueBackupInventory.cs#L390)).
- **Causa:** o cancelamento interrompe a árvore entre membros. O item recebe `SkippedCancelled`, o recibo superior `Canceled`, e o inventário mapeia `Canceled` para `Completed` sem examinar os membros em `Removed`.
- **Impacto:** a interface informa "Não executado — operações seguintes canceladas pelo usuário", o Histórico registra Cancelado e Backups mostra "Concluído", embora um arquivo tenha saído do local original. A recuperação existe pelo Histórico, mas nada indica que ela é necessária.
- **Recomendação:** estado e mensagem de execução parcial quando houver membro movido, propagados ao Histórico e a Backups.
- **Complexidade:** baixa. **Modelo:** Opus 5.5 High.

### E11-M02 — Escopo de Registro deixa esqueletos de chaves

- **Severidade:** Médio. **Estado:** confirmado por análise estática; não reproduzido dinamicamente.
- **Onde:** `NarrowProof` e `ProveLeaf` ([ResidueRegistryInvestigator.cs:280-327](../src/WinCoreManager/Services/Uninstaller/ResidueRegistryInvestigator.cs#L280)); leitura de números somente para ARP órfã ([ResidueRegistryInvestigationReader.cs:140-142](../src/WinCoreManager/Services/Uninstaller/ResidueRegistryInvestigationReader.cs#L140)); `ClassifyRegistry` ([ResidueOwnershipPolicy.cs:321-338](../src/WinCoreManager/Services/Uninstaller/ResidueOwnershipPolicy.cs#L321)).
- **Causa:** uma folha só é elegível se todos os valores forem REG_SZ/EXPAND_SZ com um único caminho exato para o mesmo alvo ou ProductCode. Chaves com subchaves, valores DWORD/binários, textos que não são caminhos e chaves vazias ficam Inconclusive ou Protected.
- **Impacto:** no padrão Streamlabs da fixture, `slobs-protocol\shell\open\command` pode sair, mas `slobs-protocol` (com `URL Protocol`), `shell` e `open` permanecem; o valor binário de StartupApproved permanece; `SOFTWARE\slobs` permanece vazio depois de `InstallDir`. Nenhuma passagem posterior remove chaves esvaziadas, pois uma folha sem valores nunca é elegível.
- **Recomendação:** remoção de subárvore comprovadamente exclusiva com backup da árvore, ou segunda passagem para chaves esvaziadas pela própria operação.
- **Complexidade:** alta. **Modelo:** Opus 5.5 Extra High.

### E11-M03 — Limites da investigação bloqueiam resíduos extensos

- **Severidade:** Médio. **Estado:** limite de sondas reproduzido (A6); efeito da profundidade inferido pela política.
- **Onde:** profundidade 6, 4.096 sondas e 1,5 s de relógio por fonte ([ResidueFileInvestigator.cs:13-17, 339-347 e 579-580](../src/WinCoreManager/Services/Uninstaller/ResidueFileInvestigator.cs#L339)); `Incomplete` bloqueia a classificação ([ResidueOwnershipPolicy.cs:203-214](../src/WinCoreManager/Services/Uninstaller/ResidueOwnershipPolicy.cs#L203)).
- **Impacto:** pastas Electron (node_modules, Cache, IndexedDB) costumam exceder esses limites, e a pasta raiz não pode ser removida inteira. A seleção arquivo a arquivo é impraticável. Sob carga, o orçamento de relógio pode mudar a decisão entre a revisão e a revalidação (ver E11-I02).
- **Recomendação:** medir com Streamlabs real; orçamento proporcional ao volume e uma revalidação que não troque a decisão por limite de tempo.
- **Complexidade:** média. **Modelo:** Opus 5.5 High.

### Baixos

| ID | Achado | Evidência e local | Recomendação |
| --- | --- | --- | --- |
| E11-B01 | Recibos `Failed` nunca são descartáveis. A janela de Backups não os mostra como recuperáveis, embora arquivos o sejam pelo Histórico; chaves nunca são. Uma falha após o backup e antes da renomeação (por exemplo, instalador ocupado) deixa `RegistryRenamed` com a chave intacta e um recibo preso. | A2; [ResidueBackupInventory.cs:280-285 e 383-403](../src/WinCoreManager/Services/Uninstaller/ResidueBackupInventory.cs#L280); [ResidueRegistryMutation.Quarantine.cs:40-45](../src/WinCoreManager/Services/Uninstaller/ResidueRegistryMutation.Quarantine.cs#L40) | Reconciliar recibos com mutação comprovadamente ausente e permitir descarte após verificação |
| E11-B02 | Testes dependentes do ambiente. O ramo 6801 da Etapa 10 executa só um lado por host, e a rota positiva de Registro de máquina nunca roda aqui. O cenário `edit-after-rename` espera Inconclusive e passa também pelo defeito A02. | [Rc27SelectiveExecutionTests.Machine.cs:174-199 e 256-269](../tests/WinCoreManager.Tests/Rc27SelectiveExecutionTests.Machine.cs#L174); [Rc27SelectiveExecutionTests.Quarantine.cs:43-80](../tests/WinCoreManager.Tests/Rc27SelectiveExecutionTests.Quarantine.cs#L43) | Simular 6801 de forma determinística nas duas rotas e distinguir a causa do Inconclusive |
| E11-B03 | Acessibilidade e listas. Em Backups a caixa de seleção por linha não tem nome acessível; em Revisar o nome é genérico e não identifica o item. A grade agrupada de Revisar não define `VirtualizingPanel.IsVirtualizingWhenGrouping`, o que desativa a virtualização com grupos. | [ResidueBackupWindow.xaml:89-92](../src/WinCoreManager/Views/ResidueBackupWindow.xaml#L89); [ResidueScanWindow.xaml:210-228](../src/WinCoreManager/Views/ResidueScanWindow.xaml#L210) | Nome acessível com programa e caminho; virtualização com grupos |
| E11-B04 | A lista de extensões pessoais é estreita (não inclui .kdbx, .psd, .odt, .rtf, .md, .mkv, .flac, .pfx, .sav). A classificação Unknown compensa na maior parte, mas arquivos .bak em pastas "backup(s)" do escopo viram AppData com consentimento adicional. | [ResidueOwnershipPolicy.cs:248-278](../src/WinCoreManager/Services/Uninstaller/ResidueOwnershipPolicy.cs#L248) | Ampliar a lista e tratar backups do usuário como pessoais por padrão |
| E11-B05 | A confirmação de descarte não diz quantos backups ainda permitiriam recuperar a remoção, nem que o descarte torna a remoção definitiva. | [ResidueBackupWindow.xaml.cs:27-30](../src/WinCoreManager/Views/ResidueBackupWindow.xaml.cs#L27) | Separar "ainda recuperáveis" de "já recuperados ou concluídos" no texto |

### Informativos

| ID | Observação |
| --- | --- |
| E11-I01 | O KTM do host alternou de 0 (14:55) para 6801 (15:42) no mesmo boot. O log System não registra eventos TxR nesse intervalo, só eventos de shadow copy às 08:17. Causa ambiental indeterminada. |
| E11-I02 | Recusas sob carga da Etapa 10: o mecanismo plausível é o orçamento de 1,5 s por fonte na revalidação, que marca fontes como Limited e altera a decisão. O teste `TimeoutIsIndependentAndPreservesEarlierAndLaterRoots` comprova o mecanismo, mas não que ele tenha causado aquelas recusas. Hipótese não reproduzida. |
| E11-I03 | WinGet: as três falhas da suíte integral da Etapa 10 ocorreram com TEMP em D:. A auditoria da RC.26 Etapa 5 (A5-M1) registrou falha determinística de conclusão WinGet com TEMP em D:. Nesta etapa, os 44 casos de WinGet/ConPTY passaram com TEMP em C: na suíte integral e com TEMP em D: isoladamente. O vínculo com TEMP não se confirmou. |
| E11-I04 | Snapshot retido por 7 dias e no máximo 256 arquivos. Após esse prazo os resíduos ficam `SnapshotUnavailable`, exceto pela reconstrução histórica. A recuperação é recusada enquanto o produto estiver reinstalado, o que é conservador e intencional. |
| E11-I05 | O atestado de máquina prova que a captura ocorreu na instância elevada, não que as fontes sejam administrativas: atalhos e configurações do perfil podem compor associações. A elegibilidade ainda exige imagens com metadados PE exatos do produto, e a mutação exige cadeia administrativa (A01). Nenhum caminho encontrado autoriza a remoção de dados de outro produto. |
| E11-I06 | `xunit.runner.json` desativa o paralelismo de coleções. A concorrência passa a ser exercitada só dentro dos testes; a suíte não detecta interferências entre coleções. |
| E11-I07 | Os testes que localizam a raiz do repositório falham quando os binários ficam fora do worktree. A primeira rodada desta auditoria reproduziu isso (preservada em `full-aborted-outside-repo.log`) e foi substituída. |

## 7. Testes

Contagens por execução; os filtros se sobrepõem. Ignorados correspondem a `NotExecuted` no TRX.

| Execução | Descobertos | Executados | Aprovados | Reprovados | Ignorados | TEMP |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| Primeira rodada integral, binários fora do worktree (`full-aborted-outside-repo.log`, interrompida e preservada) | 3.510 | parcial | — | 25 até a interrupção | — | C: |
| Suíte integral WinCoreManager.Tests (`full-final.trx`) | 3.510 | 3.509 | 3.499 | 10 | 1 | C:, segundo volume D: |
| Registro e KTM (`ktm-registry-tempC.trx`) | 8 | 8 | 4 | 4 | 0 | C: |
| Registro e KTM (`ktm-registry-tempD.trx`) | 8 | 8 | 4 | 4 | 0 | D: |
| WinGet e ConPTY (`winget-tempD.trx`) | 44 | 44 | 44 | 0 | 0 | D: |
| Reproduções A1–A5 (`repro-etapa11.trx`, `repro-etapa11-a5.trx`) | 7 | 7 | 7 | 0 | 0 | C: |
| Reprodução A6 (`repro-etapa11-a6.trx`) | 3 | 3 | 2 | 1 | 0 | C: |
| NebulaFeaturesHarness.Tests (`nebula.trx`) | 54 | 54 | 54 | 0 | 0 | C: |

- **Reprovações da suíte integral:** `RegistryInterruptionAfterCommitPreservesBackupWithoutAuthorizingRestore`, `InactiveKtmQuarantinesOnlyTheVerifiedLeafAndPreservesConcurrentData` ("restore" e "interruption"), `RegistryValueAndLeafPreserveNativeTypeAndSiblings`, `RegistryValueConflictDoesNotTouchReplacementOrSiblings`, `MachineRegistryValueAndLeafUseThePhysicalRedirectedKeyAndRestoreWithoutOverwriting`, `OrphanArpRealHkcuEntryRequiresIndividualConsentDeletesTransactionallyAndRestoresAllNativeTypes`, os dois `NativeFixtureFlowsFromInventoryThroughHistoryAndExplicitDiscard` (A02) e `BusyAndDeniedFilesStayInPlaceAndIndependentItemCompletes` (fixture).
- **Ignorado:** `Stage07C_DoesNotTraverseSymbolicLink`, por falta de privilégio de symlink. Os 14 casos entre volumes rodaram desta vez com TEMP em C: e segundo volume em D:, topologia inversa à da Etapa 10, e passaram.
- **Primeira rodada:** a falha de descoberta das fontes, já registrada na Etapa 10, reapareceu quando os binários ficaram fora do worktree. A rodada foi interrompida, preservada e refeita com artefatos dentro do worktree descartável.
- **A6:** a única reprovação é da própria asserção da reprodução, que esperava `Incomplete` na raiz no caso profundo. O registro mostrou a marca no ramo profundo e `Mixed` na raiz; o achado foi descrito conforme o observado.
- Nenhuma expectativa de teste do candidato foi alterada.

## 8. Intermitências conhecidas

| Intermitência | Classificação | Fundamento |
| --- | --- | --- |
| `BusyAndDeniedFilesStayInPlaceAndIndependentItemCompletes` | **Fixture, causa determinada** | Reproduziu na suíte integral (esperado 2 falhas, obtido 1). A fixture nega DELETE no arquivo, mas, quando o pai concede FILE_DELETE_CHILD, o Windows permite renomear mesmo assim. A sonda `deny-delete-probe.log` renomeou com TEMP em C: (pai em FullControl do usuário) e foi recusada com TEMP em D: (pai em Modify). O produto age corretamente; o teste depende do volume de TEMP. A Etapa 10 rodou com TEMP em D:. |
| Recusas de arquivo e árvore sob carga (Etapa 10) | Indeterminada, hipótese I02 | Mecanismo plausível no orçamento de relógio por fonte. Não reproduzido nesta etapa: os fluxos integrados falharam aqui por A02, não por recusa de arquivo. |
| Fluxos integrados Streamlabs-like e vMix-like | **Defeito de produto (A02) nas condições atuais** | Falham na chave folha com "O Registro mudou e o resultado não pôde ser comprovado" e passam na parte de arquivos. Com KTM ativo (Etapa 10) passaram. |
| Testes de Registro e ARP órfã | **Defeito de produto (A02) somado a condição ambiental (I01)** | Sete casos reprovam de forma determinística com KTM 6801, com TEMP em C: e em D:. |
| WinGet (três timeouts da Etapa 10) | Indeterminada, não reproduzida | Os 32 casos de `WinGetOperationTests` passaram na suíte integral (TEMP em C:), e os 44 de WinGet/ConPTY passaram isoladamente com TEMP em D:. O A5-M1 da RC.26 não se repetiu. A carga concorrente da Etapa 10 permanece como explicação possível, sem prova. |
| Dispatcher WPF e localização | Sem recorrência | Nenhum timeout WPF na suíte integral serial de 9,5 minutos. A correção da espera abandonada em `LocalizationTests` (Etapa 10) é coerente com a cascata observada antes. Os 33 casos de localização passaram. |
| `Real_winget_conpty_capture_drives_horizontal_bar_rate_eta_and_clean_phases` | Sem recorrência; fixture corrigida | Passou na suíte integral e no controle com TEMP em D:. A correção (`ApplyTemplate` antes de `FindName`) trata a causa registrada na Etapa 09 sem relaxar asserções. |
| Histórico de divergências de localização | Ambiental conhecida | A Etapa 10 registrou diferença de caixa entre a grafia de TEMP e o caminho canônico. Esta auditoria usou o TEMP padrão. |

## 9. Builds, portátil e smoke

| Build Release, `-warnaserror --no-incremental` | Resultado | Evidência |
| --- | --- | --- |
| WinCoreManager.sln | 0 avisos, 0 erros (também refeito com artefatos no worktree) | `build-solution.log`, `build-solution-inrepo.log` |
| VisualHarness | 0 avisos, 0 erros | `build-visual.log` |
| PortableReleaseVerifier | 0 avisos, 0 erros | `build-verifier.log` |
| NebulaFeaturesHarness.Tests | 0 avisos, 0 erros | `build-nebula.log` |

- Portátil de laboratório gerado de worktree limpo no HEAD: `package\WinCoreManager-1.0.0-rc.26-win-x64-portable.zip`, 316 entradas.
- SHA-256 do ZIP: D5A723D9C7E71159D85700550A21895745BC6D170BBB2E3F4BAC033408129FED. EXE: 52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E, idêntico ao da Etapa 10. DLL: B8E9FBBB1E34413A0E5F27D1F0D6793DE3C1ADC39C3EF92EA6E229020A5E9797; difere da Etapa 10 porque o commit de origem embutido mudou (63bfb03 → 8a25bb4), sem mudança de código de produto.
- Procedência UnsignedCandidate verificada para 1.0.0-rc.26 e 8a25bb4 (`provenance.log`). Manifesto interno com 311 entradas; `--verify-wincore-package` retornou 0.
- Smoke (`smoke.log`): janela "WinCore Manager" com navegação "Desinstalador" em PT-BR e "Uninstaller" em EN-US; encerramento por WM_CLOSE com código 0; `quick_check` do SQLite = ok; zero processos residuais nas duas cópias.
- Graphify consultado (`graphify-query.log`) para os dependentes de `IsAdministratorControlledChain` e `MatchesPath`. `MatchesPath` também é usado por Inicializar e Privacidade, mas só a rota de renomeação depende de nome após `RegRenameKey`. O grafo não foi atualizado porque o código não mudou.

## 10. Limitações da auditoria

- Sem sessão elevada nem VM isolada. Nenhum acesso ao Hyper-V foi tentado. A01 foi confirmado na função de guarda com as ACLs reais do host; o efeito ponta a ponta depende de elevação.
- O KTM do host estava inativo durante toda a auditoria. A rota transacional positiva (HKCU/HKLM) não pôde ser exercida nativamente nesta etapa; o resultado da Etapa 10 com KTM ativo permanece como a evidência dessa rota.
- Nenhum aplicativo real (vMix, Streamlabs, MSI de terceiros) foi instalado. As fixtures não comprovam o comportamento dos instaladores reais.
- M02 e parte de I05 resultam de leitura de código, sem reprodução dinâmica.
- A causa da alternância do KTM (I01) e das recusas sob carga da Etapa 10 (I02) não foi determinada.

## 11. Pendências de qualificação nativa (preservadas)

Nenhuma foi resolvida por teste simulado: UAC real; escrita e commit real em HKLM; Program Files; criação elevada do armazenamento; ACL de máquina; symlink com privilégio nativo; volume fisicamente indisponível; falta real de espaço; Administrator Protection; âncoras históricas com Authenticode e ACL reais; descarte administrativo real. A01 acrescenta um item: **remoção e recuperação reais em ProgramData com ACL padrão**. A02 acrescenta: **remoção e recuperação reais com KTM inativo**.

## 12. Parecer técnico

O candidato é seguro no sentido de não destruir dados sem prova e consentimento, e não foi encontrado caminho que eleve dados do perfil a autoridade administrativa. Ele ainda não cumpre o objetivo do proprietário em duas frentes: resíduos de máquina em ProgramData não podem ser removidos, e, com o KTM inativo — condição observada repetidamente neste host —, a limpeza de Registro fica bloqueada ou reporta falha após mutar. Somam-se resultados enganosos em cancelamento de árvore e um escopo de Registro que deixa esqueletos de chaves.

## 13. Recomendação de correções (para avaliação na Etapa 12)

| Ordem | Achado | Direção técnica | Complexidade | Modelo sugerido |
| --- | --- | --- | --- | --- |
| 1 | E11-A02 | Verificar a renomeação reabrindo o destino pelo handle do pai e comparando identidade estável (valores, tipos, ACL, LastWrite, ausência da origem), sem depender do nome reportado pelo handle renomeado. Reportar sucesso quando a mutação estiver comprovada por essa via. Requalificar com KTM ativo e inativo. Reavaliar se valores avulsos e ARP órfã podem usar rota não transacional com backup e comparação. | Média | Opus 5.5 Extra High |
| 2 | E11-A01 | Separar a máscara de ancestrais (renomear/substituir componente: DELETE, DELETE_CHILD, WRITE_DAC, WRITE_OWNER) da máscara da pasta imediata. Criar teste sem o atalho `TrustCurrentUserForTest` usando descritores reais de ProgramData. Manter a exigência de proprietário confiável. | Média | Opus 5.5 Extra High |
| 3 | E11-M01 | Marcar a árvore com membro movido como parcial (estado e mensagem próprios), refletir isso no Histórico e em Backups e oferecer a recuperação. | Baixa | Opus 5.5 High |
| 4 | E11-M02 | Permitir remoção de subárvore comprovadamente exclusiva, ou segunda passagem que remova chaves esvaziadas pela mesma operação, com backup da árvore. | Alta | Opus 5.5 Extra High |
| 5 | E11-M03 | Medir com instaladores Electron reais; avaliar orçamento por fonte proporcional ao volume e revalidação que não troque a decisão por limite de tempo. | Média | Opus 5.5 High |
| 6 | Baixos | B01 a B05. | Baixa | Qualquer modelo com revisão |

## 14. Critérios de bloqueio da publicação

1. E11-A02 corrigido e qualificado com KTM ativo e inativo, sem itens `Inconclusive` após mutação comprovada.
2. E11-A01 corrigido, ou a interface passa a declarar ProgramData como somente leitura, com a documentação 07B ajustada. Qualificação real em VM.
3. E11-M01 corrigido: nenhum item com mutação real pode ser apresentado como não executado ou concluído sem pendência.
4. Suíte integral sem reprovação atribuível ao produto nas condições do host, incluindo KTM inativo.
5. Pendências nativas da seção 11 executadas pelo proprietário.

## 15. Estado final

- HEAD do candidato: 8a25bb446a411042ec75d1dc756351d6488136fe, inalterado. Versão declarada: 1.0.0-rc.26.
- Este relatório e as atualizações de roadmap e backlog entram num commit somente de documentação sobre 8a25bb4. O HEAD resultante e o estado da árvore ficam em `entrega.txt` nas evidências, evitando autorreferência.
- Nenhum push, PR, merge, assinatura, tag ou publicação. Nenhum resíduo ou backup real do proprietário foi removido.
- Worktrees descartáveis, cópias de smoke e diretórios temporários da etapa foram removidos ao final (`cleanup.log`). Evidências, scripts, reproduções e portátil foram preservados.

**Próxima etapa recomendada:** Etapa 12, revisão independente destes achados pelo GPT 6.2 Sol — Extra High. Esta auditoria não autoriza publicação nem substitui a homologação manual do proprietário.
