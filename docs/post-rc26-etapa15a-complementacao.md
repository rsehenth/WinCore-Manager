# RC.27 — Etapa 15A complementar — Correção dos sete achados

Correção dos sete achados da [revalidação independente da Etapa 15A](post-rc26-etapa15a-revalidacao-independente.md). Nenhuma das APIs de renomeação de chave foi reintroduzida e nenhum teste tenta reproduzir as telas azuis. A auditoria técnica final fica com o GPT 6.2 Sol, e a homologação manual, com o proprietário.

| Identificação | Valor |
| --- | --- |
| Branch | `feature/post-rc26-improvements` |
| Worktree | `D:\Testes\Worktrees\WinCoreManager\post-rc26` |
| HEAD de partida | `3b362b00fb5dbdd458442ef2ad25db470d8fb522` |
| Relatório da 15A (commit documental) | `711d471` |
| Commit dos binários | `cfb6e6ec7989d926c59471a70af081c6c67f410a` (correções de shell). A correção de Registro e do guarda é `e4b295d` |
| HEAD final | Commit documental desta entrega, sobre `cfb6e6e`. Hash completo em `entrega.txt` nas evidências |
| Versão declarada | `1.0.0-rc.26` (inalterada) |
| Evidências | `D:\Testes\WinCoreManager-Evidence\post-rc26\15a-complementacao` |

## 1. Situação dos achados

| Achado | Gravidade | Situação | Teste dirigido |
| --- | --- | --- | --- |
| E15A-M01 — Recibos presos após interrupção | Médio | Corrigido | `Stage15A_M01_*` (8 casos) e reprodução da 15A reexecutada |
| E15A-B01 — Escrita concorrente na janela final | Baixo | Corrigido, com garantia delimitada abaixo | `Stage15A_B01_*` (3) |
| E15A-B02 — Metadados da chave | Baixo | Corrigido para classe e volatilidade. SACL capturada só com privilégio já habilitado e sempre declarada | `Stage15A_B02_*` (2) e `Stage15A_M01_BackupsDiscard…` |
| E15A-B03 — Validação física antes da gravação | Baixo | Corrigido | `Stage15A_B03_LinkPlantedOnTheDestinationReceivesNoDataAndIsRefused` (HKCU real) |
| E15A-B04 — Alcance do teste preventivo | Baixo | Corrigido | `RegistryRenameGuardTests` (14 casos), `Stage13B_NoAssemblyImportsRegistryKeyRename` e o portão `Test-ReleaseChecksums.ps1` |
| E15A-B05 — Atalhos elevados por associação | Baixo | Corrigido | `PostRc26Etapa15aToolsTests` (17 casos) |
| E15A-B06 — Ambiente do Explorer relançado | Baixo | Corrigido | Três casos em `PostRc26Etapa14ExplorerTests` |

## 2. E15A-M01 — Reconciliação de operações interrompidas

### Antes e depois

A reprodução da 15A (`repro-src\E15aCopyWindowRepro.after.cs`, hive de aplicativo) foi reexecutada sem alteração de cenário. Resultado completo em `repro-copy-window-after.txt` e `after/repro-copy-window-after.trx`.

| Cenário | 15A, antes | Complementação, depois |
| --- | --- | --- |
| Remoção interrompida, cópia completa | Conflito, sem recuperar nem descartar | `NotChanged`, descartável, detalhe "remoção interrompida, original no lugar". O descarte remove a cópia |
| Remoção interrompida, cópia parcial | Inconclusivo (`ParkedChanged`), sem saída | Igual ao anterior |
| Recuperação interrompida, cópia completa no original | Conflito, `ConflictDestinationExists` | `Available`, recuperável. Recuperar conclui: `Restored`, chave estacionada ausente |
| Recuperação interrompida, cópia parcial no original (1 de 2 valores) | Conflito, original parcial indefinidamente | `Available`. Recuperar remove a cópia parcial e conclui com os dois valores |

### Regras

A avaliação (`SelectiveResidueExecution.InterruptedCopy`) combina o diário (estado, `RegistryMove`, carimbo de guarda) com a evidência atual das duas chaves. `ObserveLeaves` classifica cada nome como ausente, igual ao backup, **contido** no backup (folha sem subchaves cujos valores são todos valores do backup com mesmo nome, tipo e bytes) ou outro.

| Diário | Evidência | Resultado | Ação |
| --- | --- | --- | --- |
| Remoção sem movimento confirmado (`Selected`, `Checking`, `BackedUp` ou `Failed`, move `None`) | Nome de quarentena igual ou contido, original presente | `NotChanged`, descartável | O descarte remove a cópia antes do backup, pelo handle e só enquanto ela estiver contida |
| Recuperação (`Restoring` ou move `Original`) | Estacionada igual ao backup, original igual ou contido | `Available`, recuperável | Recuperar remove a cópia do original e repete a recuperação |
| Recuperação sem KTM de remoção transacionada (move `None`, carimbo de guarda) | Nome de quarentena contido, original ausente | `Pending`, recuperável | Recuperar **completa** a chave em reconstrução, porque apagá-la mudaria o carimbo do pai e perderia a guarda, e então move |
| Qualquer outro | Dado que o backup não tem, chave recriada por terceiro, leitura impossível | Mapeamento anterior: Conflito ou Inconclusivo | Nada é apagado. Recuperar recusa sobrescrever |

Garantias:

- O nome `WinCoreQuarantine-<id>` é reservado ao recibo. Uma cópia só é removida se não contiver nenhum dado além do backup, verificado sob observação de notificação (B01) imediatamente antes da exclusão. Então nada se perde: tudo o que ela tem está no backup e na outra chave.
- Uma chave com dado de terceiro nunca é removida (`Stage15A_M01_CopyWithForeignDataIsKeptAndNotOffered`, `Stage15A_M01_RecoveryNeverReplacesAThirdPartyKeyAtTheOriginalName`).
- No descarte, a cópia sai antes do backup. Uma falha deixa recibo e cópia como estavam, e o descarte pode ser repetido.
- Recibos criados pelo mecanismo anterior (`f913761`) não têm campo novo. As regras usam apenas o diário existente e a evidência, então valem para eles. Recibos da época do rename nunca chegam a esses estados.
- Execução, Histórico e Backups usam a mesma projeção (`Assess`). `Stage15A_M01_BackupsDiscardResolvesTheInterruptedRemoval` percorre a superfície de Backups no HKCU real: entrada `NotChanged` descartável, descarte efetivo, cópia removida e original intacto.

## 3. E15A-B01 — Escritas concorrentes sem KTM

Com KTM, a remoção e a recuperação continuam transacionadas e não passam por esta rota. Sem KTM, o Registro não oferece bloqueio de chave, então nenhuma verificação adicional elimina a janela entre a última leitura e a exclusão. A solução troca a ignorância pela observação:

1. `DeleteWatched` abre um **segundo objeto de chave** sobre o handle verificado e arma `NtNotifyChangeKey` assíncrono (nome, atributos, valores e segurança) **antes** da última verificação.
2. A verificação lê a origem. Qualquer mudança posterior a essa leitura completa a notificação.
3. Se a notificação já disparou, a origem é preservada com a escrita, a cópia é removida e a operação falha sem mover nada.
4. Senão, `NtDeleteKey` pelo handle verificado.
5. A notificação relata só o **primeiro** evento. `STATUS_NOTIFY_CLEANUP` (0x10B) significa que o primeiro evento foi a própria exclusão. Qualquer outro status, ou ausência de conclusão em 5 s, significa que uma escrita chegou entre o passo 3 e o passo 4.
6. Nesse caso, o movimento é registrado (a origem já não existe), e o recibo fica Inconclusivo com a mensagem "Outro programa alterou a chave no instante da remoção…". A chave estacionada, igual ao backup, continua recuperável.

Base empírica (`scripts\Probe-NotifyDelete.ps1`, `notify-probe.log`, hive de aplicativo):

| Cenário | Status da notificação |
| --- | --- |
| Exclusão sem escrita | `0x10B` (`STATUS_NOTIFY_CLEANUP`) |
| Escrita e exclusão | `0x10C` (`STATUS_NOTIFY_ENUM_DIR`) |
| Só escrita | `0x10C` |
| Nada, fechando o handle observador | `0x10B` ao fechar. Com handle duplicado não conclui, por isso o observador é um objeto de chave próprio |

Garantia demonstrada: toda escrita concorrente cai em um de três casos, e nenhum é silencioso.

| Momento da escrita | Efeito | Teste |
| --- | --- | --- |
| Antes da última verificação ou entre ela e a checagem final | Origem preservada **com** a escrita; nada é movido | `Stage15A_B01_WriteSeenBeforeTheDeleteKeepsTheSourceWithIt` |
| Entre a checagem final e a exclusão (microssegundos) | A escrita se perde com a origem e o recibo diz isso; o backup verificado continua recuperável | `Stage15A_B01_WriteRacingTheDeleteIsReportedAndTheVerifiedBackupStaysRecoverable` |
| Depois da exclusão, por handle já aberto | O Windows devolve erro de chave excluída ao escritor | `Stage15A_B01_WriterHoldingTheSourceHandleGetsAnErrorAfterTheMove` |

A mesma exclusão observada vale para limpar cópias próprias: em falhas da rota, na reconciliação de M01 e na recuperação sem KTM, que antes apagava a área de preparação por nome.

## 4. E15A-B02 — Metadados

| Metadado | Antes | Depois |
| --- | --- | --- |
| Valores padrão e nomeados, tipos nativos, bytes | Preservados e verificados | Igual |
| Estrutura (folha, sem subchaves, até 64 valores) | Verificada | Igual |
| Dono, grupo e DACL | Preservados e verificados byte a byte | Igual |
| Rótulo de integridade | Comparado | Igual |
| Classe da chave | Perdida | Capturada (`RegQueryInfoKeyW`), recriada e verificada |
| Volatilidade | Perdida | Capturada (`KeyFlagsInformation`, bit `REG_FLAG_VOLATILE`), recriada com `REG_OPTION_VOLATILE` e verificada |
| SACL de auditoria e demais ACEs de sistema | Não lida, sem aviso | Lida quando o processo **já** tem `SeSecurityPrivilege` habilitado, reproduzida e comparada. Sem o privilégio, o WinCore não o habilita e declara a ausência |

A cobertura entrou nas três rotas: folha sem KTM, folha transacionada e subárvore transacionada. Um backup com SACL conhecida que o contexto atual não consegue gravar é recusado, não restaurado sem ela. Nas rotas transacionadas, que não oferecem objeto de chave comum para isso, a recusa é imediata.

Distinção comunicada ao usuário:

| Situação | Comunicação |
| --- | --- |
| SACL lida e reproduzida | Sem ressalva |
| Privilégio ausente (caso normal) | Resultado "…A SACL de auditoria não foi lida, porque exige o privilégio de auditoria do Windows" e o mesmo aviso no detalhe de Backups |
| Backup anterior a esta versão | Detalhe de Backups: "Backup feito por uma versão anterior: … sem classe, volatilidade nem SACL da chave" |
| SACL conhecida e impossível de gravar | Recuperação recusada; a chave estacionada continua intacta |

Base empírica (`scripts\Probe-KeyMetadata.ps1`, `metadata-probe.log`): a classe é lida e recriada; o bit 1 de `KeyFlagsInformation` identifica a chave volátil no hive de aplicativo e no HKCU; abrir a chave com `ACCESS_SYSTEM_SECURITY` sem privilégio devolve erro 5.

Controles positivos: classe e volatilidade sobrevivem ao estacionamento e à recuperação (`Stage15A_B02_ClassAndVolatilitySurviveParkingAndRecovery`). Negativo: SACL conhecida e não gravável recusa a recuperação (`Stage15A_B02_KnownSystemAclThatCannotBeWrittenRefusesTheRecovery`). O controle positivo de SACL real exige o privilégio e fica para a VM.

## 5. E15A-B03 — Identidade física antes da gravação

`MoveRegistryLeaf` e `RestoreLeafWithoutKtm` conferem `MatchesPath` (hive, visão e caminho físico) logo depois de `RegCreateKeyExW` e antes de qualquer valor ou descritor. A validação posterior foi mantida.

Antes: a sonda `scripts\Probe-LinkCreate.ps1` (`link-probe.log`) mostrou que, no HKCU, `RegCreateKeyExW` segue um link plantado no nome e cria a chave em outro caminho com disposição 1; no hive de aplicativo, o Windows recusa seguir o link (erro 5). Pela ordem antiga, os valores seriam gravados nessa chave. Depois: `Stage15A_B03_LinkPlantedOnTheDestinationReceivesNoDataAndIsRefused`, no HKCU real com nomes aleatórios, planta o link no instante exato, verifica que a chave redirecionada tem **zero** valores quando é removida e que a origem fica intacta. A chave de sonda que sobrou no HKCU foi removida pelo link (`link-probe.log`).

## 6. E15A-B04 — Guarda preventivo

| Camada | Cobertura |
| --- | --- |
| Fontes e scripts | Todos os `.cs`, `.ps1`, `.psm1`, `.cmd`, `.bat`, `.py`, `.xaml`, `.csproj`, `.props`, `.targets` e `.json` de `src`, `tests`, `tools` e da raiz. Comentários são removidos e literais preservados, então documentação e comentários não geram falso positivo, e `DllImport`, `LibraryImport`, wrappers, `GetProcAddress`, `NativeLibrary` e `Add-Type` geram |
| Metadados | Todo `WinCore*.dll` da saída de testes: importações de método, inclusive os stubs gerados por `LibraryImport`, e o heap de cadeias de usuário, onde um nome passado a `GetProcAddress` aparece |
| Binários | Todos os `.dll` e `.exe` da saída de testes, em ASCII e UTF-16, exceto o próprio assembly de testes, que guarda os literais do guarda e não é publicado |
| Pacote portátil | `Test-ReleaseChecksums.ps1`, executado na procedência de todo candidato, varre os binários do ZIP |
| Autoteste | Dez casos confirmam que comentários e documentação não disparam e que as formas de chamada disparam, inclusive dentro de cadeias verbatim e brutas |

O teste `Stage13B_NoAssemblyImportsRegistryKeyRename` foi mantido e passou a usar a mesma lista de nomes. O AGENTS.md registra o guarda ampliado.

## 7. E15A-B05 — Atalhos em contexto elevado

| Alvo | Sem elevação | Elevado |
| --- | --- | --- |
| `.msc` (Dispositivos, Disco, Agendador, Eventos) | `ShellExecute`, com o UAC do Windows | `CreateProcess` de `%SystemRoot%\System32\mmc.exe` com o caminho absoluto do console |
| `.exe` de System32 (Limpeza, Desempenho, Proteção, `mdsched`, `mrt`) | `ShellExecute` | `CreateProcess` do caminho absoluto |
| `ms-settings:` e `shell:` (Notificações, Inicialização, Aplicativos, Lixeira) | `ShellExecute` | `explorer.exe` com o token padrão do desktop, como `EssentialNavigation` |
| Endereços web e da Loja | `ShellExecute` | `explorer.exe` com o token padrão do desktop |

Com UAC clássico, `ShellExecute` elevado resolveria `mscfile`, `exefile`, `ms-settings` e `http` pela visão de Classes em que `HKCU\Software\Classes` prevalece. Com Administrator Protection, ou sem desktop padrão comprovável, as páginas e endereços são recusados com "Abra o WinCore sem privilégios de administrador…", e nada é aberto elevado. Os consoles e executáveis de System32 abrem elevados por caminho absoluto, porque Dispositivos e Disco precisam de administrador para alterar algo. O mecanismo compartilhado é `WindowsTools.Plan`/`NativeStart` e `WindowsExternalNavigation.Start`, reaproveitado por Manutenção, Tweaks, Inicializar, Eventos, Sobre e Aplicativos Opcionais.

Os testes não abrem nenhum processo: todos os lançadores são falsos que registram a chamada.

## 8. E15A-B06 — Explorer relançado

- `CreateEnvironmentBlock` com o token do usuário, sem herdar o ambiente do processo. Elevado: token padrão do desktop capturado antes do encerramento e `CreateProcessWithTokenW`. Sem elevação: token do próprio processo, já padrão, e `CreateProcessW`.
- `bInheritHandles = FALSE`. Os handles de processo e thread são fechados e o bloco de ambiente é liberado em `finally`.
- Antes do lançamento manual, `IsShellStarting` procura um `explorer.exe` da mesma sessão, imagem e usuário iniciado depois do pedido de encerramento. Se existir, o WinCore espera a barra dele em vez de abrir um segundo Explorer.
- Confirmação, identificação da sessão, verificação de `Shell_TrayWnd` e comunicação dos estados foram mantidas.
- Teste: uma variável definida só no processo de teste não chega ao bloco que o shell recebe, e `USERPROFILE` e `SystemRoot` chegam. Nenhum teste encerra ou inicia o Explorer real.

## 9. Testes

Condições de segurança da suíte integral, conferidas antes da execução: nenhuma API de renomeação em fontes, metadados ou binários (o próprio guarda roda na suíte); Explorer e atalhos só por fixtures e lançadores falsos; E/S real de disco opt-in, não habilitada; executor `Run-VerifiedTests.ps1` com log de gravação direta. Os testes novos no HKCU real usam nomes aleatórios e removem o link plantado pelo próprio link. A comparação antes e depois não mostrou chave nova no HKCU (`hkcu-fixtures-after-suite.txt`). KTM respondeu 6801 durante toda a etapa (`ktm-probe.log`).

| Execução | Resultado | Evidência |
| --- | --- | --- |
| Testes novos e afetados (Stage15A, guarda, atalhos, Explorer) | 69 aprovados, 0 falhas. A primeira rodada achou um handle de teste não liberado (hive em uso), corrigido no próprio teste | `after/new-tests.trx`, `after/new-tests-run1.log` |
| Testes de Registro da 15A, depois de acrescentar o descarte pelo inventário | 14 aprovados | `after/stage15a-run.log` |
| Reprodução da 15A reexecutada | 4 de 4 | `after/repro-copy-window-after.trx`, `repro-copy-window-after.txt` |
| Suíte integral WinCoreManager.Tests, serial por classe (205 classes), código das correções | **3.630 aprovados, 0 falhas e 26 ignorados**, 07:20 a 07:37 | `full-suite-verified.log`, `full-suite-skipped.txt` |
| Dirigidos no binário de teste do checkout limpo `cfb6e6e` (Rc27, 15A, guarda, Etapa 14, quarentena, Registro, Inicializar, Hardware, Nebula funcional, localização, Manutenção, Tweaks, privilégios, Eventos, navegação externa, atualização, opcionais) | 1.268 aprovados, 0 falhas e 23 ignorados | `after/candidate-directed.trx` |
| NebulaFeaturesHarness.Tests | 54 aprovados | `nebula.trx` |

A suíte integral rodou sobre o HEAD `711d471` com as 24 alterações das correções no snapshot, conteúdo idêntico ao dos commits `e4b295d` e `cfb6e6e`, feitos logo depois sem outra mudança de código. Os dirigidos rodaram no checkout limpo do commit dos binários.

Ignorados: os mesmos 26, nome a nome, da 15A (`diff` vazio). Nenhum controle opt-in foi alterado.

| Grupo | Quantidade | Condição |
| --- | --- | --- |
| `ResidueQuarantineTests` entre volumes (3), `Stage07C_MachineAcrossVolumes`, `Stage07C_DoesNotTraverseSymbolicLink`, `Stage13A_ElevatedProgramDataDirectoryRoundTripWithoutJournalTrustOverride` | 6 | Segundo volume, elevação ou Developer Mode |
| `[HkcuKtmFact]`: 16 em `Rc27SelectiveExecutionTests` (`RegistryCompletion_*` (11), `RegistryInterruptionAfterCommitPreservesBackupWithoutAuthorizingRestore`, `RegistryValueAndLeafPreserveNativeTypeAndSiblings`, `RegistryValueConflictDoesNotTouchReplacementOrSiblings`, `Stage13B_I01_NativeKtmRemovalHandlesCommitOutcomeAndRecoversAfterKtmLoss`, `Stage13C_DedicatedConfigurationRoundTripsEmptyAndNativeLeavesWithKtm`) e `Rc27Stage08FallbacksTests.OrphanArpRealHkcuEntryRequiresIndividualConsentDeletesTransactionallyAndRestoresAllNativeTypes` | 17 | KTM 6801 no host. A rota sem KTM, alvo das correções, rodou |
| `BenchmarkDiskTests` com E/S real | 3 | `WINCORE_REAL_DISK_IO=1`, não definida |

## 10. Builds, portátil e smoke

Checkout limpo e descartável de `cfb6e6e` (`scripts\Build-Candidate.ps1`), removido no fim (`cleanup.log`).

| Verificação | Resultado |
| --- | --- |
| `WinCoreManager.sln`, VisualHarness, PortableReleaseVerifier e NebulaFeaturesHarness.Tests, Release com `-warnaserror --no-incremental` | 0 avisos e 0 erros em cada um (`build-*.log`) |
| Portátil de laboratório | `D:\Testes\WinCoreManager-Evidence\post-rc26\15a-complementacao\package\WinCoreManager-1.0.0-rc.26-win-x64-portable.zip`, extraído em `portable-win-x64\WinCoreManager`. ZIP com 316 entradas, manifesto com 311, `--verify-wincore-package` exit 0 |
| Procedência | UnsignedCandidate 1.0.0-rc.26 conferida em `cfb6e6e`. O portão novo varreu 273 binários sem nome de renomeação (`provenance.log`) |
| Smoke PT-BR | Navegação `Desinstalador`, SQLite pronto, fechamento com exit 0, zero processos residuais, `quick_check` ok |
| Smoke EN-US | Navegação `Uninstaller`, mesmos resultados (`smoke.log`) |

| Arquivo | SHA-256 |
| --- | --- |
| WinCoreManager.exe | `52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E` |
| WinCoreManager.dll | `D2E4A023F00874274267657D5617DD22F78C752FA64485531402FBD5CBA135B8` |
| WinCoreManager-1.0.0-rc.26-win-x64-portable.zip | `83F8AE31955998D623F20BE48F7D61EF26DDBD85D036B3441B617CF85E005A01` |
| WinCoreManager-1.0.0-rc.26-source.zip | `6C0F271E9C00D5106A0DAA86E512C7869AE070C4602B79E1E59AA4E4BF0986F5` |

O executável é o lançador e mantém o hash das etapas anteriores. A mudança está na DLL.

## 11. Graphify

Atualização incremental (`graphify update .`): 21.486 nós, 69.512 arestas e 565 comunidades (`graphify-update.log`). Consultas em `graphify-query.log`: `MoveRegistryLeaf` mantém os três chamadores (`QuarantineRegistryLeaf`, `RestoreRegistryLeaf`, `RestoreLeafWithoutKtm`); `DeleteWatched` é chamado pela rota e por `RemoveOwnCopy`; `InterruptedCopy` por `AssessRenamed`; `WindowsTools.Plan` por `Open` e pelos testes.

## 12. Garantias preservadas

- Correções das Etapas 13A, 13B e 13C: os oito cenários `Stage13B_B01`, A02, B02, ProgramData (13A) e as rotas de 13C passaram na suíte integral.
- As seis melhorias da Etapa 14, investigação aprofundada, remoção seletiva, recuperação, quarentena, gerenciamento de backups, consentimento individual, proteção de dados pessoais, localização e acessibilidade: suíte integral e dirigidos verdes.
- Valores avulsos e ARP órfã continuam exigindo KTM.
- E11-M02 continua formalmente parcial.

## 13. Limitações remanescentes

| Limitação | Natureza |
| --- | --- |
| Sem KTM, uma escrita que chegue entre a checagem final e `NtDeleteKey` se perde com a origem | Impossibilidade técnica sem transação. Agora sempre relatada e com backup recuperável |
| SACL de auditoria só é preservada quando o processo já tem `SeSecurityPrivilege` habilitado | Falta de privilégio, por escolha de não elevar silenciosamente. Sempre declarada. Positivo nativo pendente na VM |
| Carimbo de última escrita não é preservado na cópia | Mantido de propósito: o carimbo serve de guarda de identidade |
| Uma cópia com dado de terceiro após interrupção continua em Conflito ou Inconclusivo | Estado não comprovável. Nada é apagado |
| Classe acima de 1023 caracteres é recusada, não truncada | Limite da implementação, registrado como `shortcut:` no código |
| Pendências nativas da 15A (ProgramData elevado, HKLM real, KTM ativo e indisponível, Administrator Protection, link simbólico nativo, armazenamento administrativo, volumes, espaço, âncoras, descarte administrativo, Explorer real, abertura real dos atalhos) | Inalteradas. Exigem a VM ou o proprietário |

## 14. Procedimento de homologação atualizado

Acrescenta ao roteiro da [Etapa 14](post-rc26-etapa14-refinamentos-finais.md), seção 8:

1. **Atalhos sem elevação.** Abra Gerenciador de Dispositivos, Gerenciamento de Disco, Notificações, Agendador de Tarefas e Visualizador de Eventos. O Windows pede o UAC quando a ferramenta precisa.
2. **Atalhos elevados.** Reinicie o WinCore como administrador e abra os mesmos atalhos. Dispositivos, Disco, Agendador e Eventos abrem como administrador, sem novo UAC. Notificações, Aplicativos e os links do Sobre abrem no contexto normal. Com Administrator Protection, as páginas mostram a mensagem para abrir o WinCore sem privilégios.
3. **Explorer.** Repita o roteiro da Etapa 14. Depois de uma reinicialização manual, abra um Prompt de Comando pelo menu Iniciar e confira que o ambiente é o da conta: nenhuma variável de uma sessão de desenvolvimento ou do WinCore aparece.
4. **Desinstalador sem KTM.** Se `RegOpenKeyTransactedW` responder 6801, remova uma folha de configuração exclusiva de teste e recupere-a. Em Backups, o detalhe cita a SACL não lida.
5. **Interrupção (opcional, VM).** Encerre o WinCore pelo Gerenciador de Tarefas durante uma remoção de Registro. Ao reabrir, a entrada aparece como "remoção interrompida, original no lugar" e o descarte a resolve.

## 15. Estado final

- Commits locais: `711d471` (relatório da 15A), `e4b295d` (Registro e guarda), `cfb6e6e` (atalhos e Explorer, commit dos binários) e o commit documental desta entrega. HEAD completo e `git status` em `entrega.txt`.
- Working tree limpa depois do commit documental.
- Sem push, PR, merge, assinatura, tag ou publicação. Versão `1.0.0-rc.26` inalterada. RC.26 publicada intocada. Etapa 15B não iniciada.
- Sem capturas de tela e sem homologação manual.
- Laboratórios `D:\Testes\Temp\WinCoreManager\15a-complementacao-212904886740` e `…\15a-complementacao` removidos depois de conferir identidade, processos e pontos de reparse. O worktree descartável saiu do registro do Git.
- Resíduos reais do proprietário preservados: três `HKCU\SOFTWARE\WinCoreStage13C-*` e quatro `HKCU\SOFTWARE\WinCoreQuarantine-*`. A chave da sonda de link desta etapa foi removida.
