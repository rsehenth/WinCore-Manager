# RC.27 — Etapa 15A — Revalidação técnica independente

Revalidação do candidato completo depois das correções da auditoria (13A, 13B, 13C e complementação) e dos seis refinamentos da Etapa 14, com prioridade para a troca de `RegRenameKey` por cópia, verificação e exclusão (`f913761`). Nenhum código de produção foi alterado. A homologação manual continua com o proprietário.

| Identificação | Valor |
| --- | --- |
| Branch | `feature/post-rc26-improvements` |
| Worktree | `D:\Testes\Worktrees\WinCoreManager\post-rc26` |
| HEAD revalidado | `3b362b00fb5dbdd458442ef2ad25db470d8fb522` (somente documentação sobre `feb3996`) |
| Commit dos binários | `feb3996ac3da0eb2bafba7df0420f7f7072ddac5` |
| Correção das telas azuis | `f913761d0ba43b96f45dff39f1bf66b94a1a6cfa` |
| Baseline anterior à Etapa 14 | `9094f9d2827fe7939f0500c1aaeeb9c6bbe66830` |
| Versão declarada | `1.0.0-rc.26` (inalterada) |
| Evidências | `D:\Testes\WinCoreManager-Evidence\post-rc26\15a-revalidacao-independente` |

## 1. Parecer

**O candidato pode seguir para a revisão cruzada da Etapa 15B.** Não há achado de gravidade alta. A troca de `RegRenameKey` por cópia, verificação e `NtDeleteKey` remove a chamada que derrubou o Windows. A suíte integral no HEAD commitado (3.582 aprovados, 0 falhas e 26 ignorados), os dirigidos no binário do candidato, os quatro builds, o portátil e o smoke passaram. Não houve nenhuma tela azul.

A cópia com exclusão não equivale atomicamente ao rename. Uma interrupção entre a criação da cópia e a exclusão da origem deixa a chave nos dois nomes. A reprodução isolada confirmou que o diário classifica esse estado como Conflito ou Inconclusivo, sem recuperação e sem descarte. Na direção de devolução, a chave original pode ficar parcial (**E15A-M01, médio**). As demais diferenças são de gravidade baixa: escrita concorrente na janela final, metadados não preservados, alcance do teste estático e dois pontos dos atalhos e do Explorer em contexto elevado ou de relançamento.

Recomendação: corrigir E15A-M01 e E15A-B03 antes da homologação manual do proprietário, ou registrar a aceitação explícita deles. E11-M02 continua formalmente parcial.

## 2. Incidente das telas azuis

| Classe | Conteúdo |
| --- | --- |
| Causa confirmada | Os três minidumps de 2026-12-11 (20:10, 20:17 e 20:32) mostram `0x3B`/`c0000005` em `nt!CmpKeySecurityIncrementReferenceCount+0x1c`, chamado por `CmpReferenceSecurityNode` < `CmRenameKey` < `NtRenameKey`, a partir de modo usuário. O processo anexado é `Registry`. Imagem `ntkrnlmp.exe` 10.0.26100.10248, build 26300. Fonte: `D:\Testes\WinCoreManager-Evidence\bsod-2026-12-11\*.analyze.txt` |
| Gatilho confirmado por resíduo | Uma chave `HKCU\SOFTWARE\WinCoreStage13C-*` gravada 17 a 18 s antes de cada boot, todas paradas no mesmo passo de `Stage13C_DedicatedConfigurationRoundTripsEmptyAndNativeLeavesWithoutKtm`. Com KTM em 6801, essa rota chamava `RegRenameKey` |
| Hipótese fundamentada, não verificada | Escrita em célula de segurança de hive em página só de leitura: `CmRenameKey` incrementa a referência da célula sem marcá-la como suja, possivelmente depois de um `RegFlushKey`. Explica a intermitência, mas o gatilho mínimo não foi reproduzido, nem deve ser neste PC |
| Defeito de quem | Kernel do Windows (Configuration Manager), alcançável por qualquer processo comum que chame `NtRenameKey`. O app não corrompeu o Registro. O reporte à Microsoft pelo Feedback Hub continua pendente com o proprietário |
| Ausência de recorrência | O log System registra os eventos 41/1001/6008 apenas às 20:10, 20:18 e 20:32 de 11/12. O boot seguinte, às 06:10 de 12/12, foi normal. A suíte integral da Etapa 14 (22:12, com a correção já no snapshot) e a desta etapa terminaram sem reinício. `system-events.txt` |
| Ausência de reprodução | Nenhum teste desta etapa chamou rename, e nenhuma tentativa de reproduzir a queda foi feita, conforme a regra do AGENTS.md |

Resíduos do incidente preservados sem alteração (`hkcu-fixtures-before.txt`): três chaves `HKCU\SOFTWARE\WinCoreStage13C-*` e quatro `HKCU\SOFTWARE\WinCoreQuarantine-*`, estas anteriores às quedas. Ficam para limpeza pelo proprietário.

### Alcance da proibição

| Caminho | Situação |
| --- | --- |
| `DllImport` de `RegRenameKey`, `NtRenameKey`, `ZwRenameKey` no app e nos testes | Proibido pelo teste estático `Stage13B_NoAssemblyImportsRegistryKeyRename` |
| `LibraryImport` | Coberto indiretamente, porque o gerador emite um `DllImport` local que o teste enxerga. Não há nenhum no repositório |
| Outros assemblies do produto e ferramentas (`WinCoreManager.Update`, `WinCore.Sensor*`, `VisualHarness`, `PortableReleaseVerifier`, `WinGetProbe`, `WinGetFixture`, `NebulaFeaturesHarness.Tests`) | **Fora do teste.** A busca textual no repositório inteiro não achou nenhuma referência. Achado E15A-B04 |
| Resolução dinâmica (`GetProcAddress`, `NativeLibrary.GetExport`, delegates) | Fora do teste. O único uso de `NativeLibrary.TryGetExport` é a NVAPI em `NvidiaSensors.cs`. Achado E15A-B04 |
| Scripts PowerShell (`Rename-Item` no provedor de Registro) | Nenhum script do repositório renomeia chave |
| Binários publicados, incluindo runtime e terceiros | 273 arquivos PE do portátil da Etapa 14 e 273 do candidato desta etapa sem a cadeia `RenameKey` em ASCII ou UTF-16. `binary-scan.log` |

## 3. Revisão do commit f913761

`MoveRegistryLeaf` é chamado por três rotas, confirmadas no Graphify: `QuarantineRegistryLeaf` (estacionar), `RestoreRegistryLeaf` (devolver) e `RestoreLeafWithoutKtm` (recuperar uma remoção transacionada quando o KTM sumiu). Sequência:

1. Confere que o destino está livre e abre o pai pelo caminho físico verificado (`OpenLink` + `MatchesPath`).
2. `RegCreateKeyExW` sem opção de link. Se a chave já existia (`disposition != 1`), aborta sem tocar nela.
3. Grava os valores do backup, confere cada valor relido e aplica dono, grupo e DACL só quando o descritor herdado difere.
4. Compara a projeção de rótulo de integridade da cópia com a da origem.
5. Verifica a cópia (nome físico, valores, tipos, bytes e descritor) e reverifica a origem.
6. `NtDeleteKey` pelo handle verificado da origem. Qualquer falha antes daqui apaga a cópia e deixa a origem intacta.
7. Grava a fase no diário, `RegFlushKey` e reverifica: origem ausente e destino reaberto igual ao backup.

O que a mudança acerta:

- Elimina a única chamada a `NtRenameKey` do produto e dos testes. `NtDeleteKey` é a mesma primitiva que `RegDeleteKeyEx` usa.
- Exclui pelo handle verificado, nunca pelo nome, o que impede apagar uma chave recriada no lugar.
- Não escreve em chave que não criou. Um link simbólico plantado no destino entre a verificação e a criação faz `RegCreateKeyExW` abrir o alvo (`disposition == 2`, conflito) ou criá-lo em outro caminho, o que `MatchesPath` rejeita antes da exclusão (ver E15A-B02 sobre a ordem).
- Preserva as restrições anteriores: valor avulso, origem fora de `Software` e entrada `Uninstall` sem KTM continuam recusados.
- O nome do estacionamento (`WinCoreQuarantine-<id>`) e os campos do recibo não mudaram. Recibos e chaves estacionadas pela versão com rename são lidos e devolvidos pela nova rota.
- A injeção `StaleRenamedHandleNameForTest` foi removida com razão: não há mais handle renomeado.

O que a mudança perde em relação ao rename (detalhado na seção 4): atomicidade do nome, continuidade de handles abertos por terceiros, SACL não visível, classe, volatilidade e carimbo de escrita da chave.

Testes alterados no mesmo commit:

- `Stage13B_A02_RenameRouteProvesRemovalAndRecoveryEvenWithStaleHandleName(bool)` virou `Stage13B_A02_MoveRouteProvesRemovalAndRecoveryWithoutRegRenameKey`. A variante de nome antigo deixou de existir porque a condição deixou de existir. Justificado.
- `Stage13B_B02_EditAfterRenameIsReportedAsChangedContentAndPreserved` e o caso equivalente em `Rc27SelectiveExecutionTests.Quarantine.cs` escreviam no handle retido da origem. Agora escrevem na cópia estacionada. A detecção pós-movimento continua testada. O cenário de escritor com handle aberto na origem deixou de ser coberto e mudou de comportamento: a escrita dele passa a falhar com chave excluída. Não é mascaramento, mas a lacuna está em E15A-M01.
- `[RealDiskIoFact]` tornou três testes de benchmark de disco opt-in. A justificativa original (storport) foi descartada pelos dumps. Ver seção 8.

## 4. Avaliação da nova estratégia de Registro

A rota avaliada só é usada sem KTM. Neste host o KTM respondeu 6801 nas sondas das 06:23 e das 06:42 (`ktm-probe.log`), então ela é a rota ativa. Com KTM, a remoção e a recuperação continuam transacionadas e não passam por `MoveRegistryLeaf`.

| Propriedade | Resultado | Fundamento |
| --- | --- | --- |
| Tipos nativos | Preservados ou recusados | `WriteBackupValues` aceita 0, 1, 2, 3, 4, 7 e 11 até 8 KiB e relê cada valor. Outro tipo (`REG_DWORD_BIG_ENDIAN`, listas de recurso) faz a cópia ser apagada e a origem ficar intacta |
| Valores padrão e nomeados | Preservados | O nome vazio entra como valor padrão. A comparação é por nome exato, tipo e bytes, na ordem do backup |
| Estrutura | Só folha | `CaptureLeaf` exige zero subchaves, até 64 valores e ausência de `SymbolicLinkValue`. Uma subchave criada antes de `NtDeleteKey` faz a exclusão falhar com a origem intacta |
| Dono, grupo e DACL | Preservados com verificação byte a byte | Aplicados só quando o herdado difere. Qualquer divergência apaga a cópia |
| Rótulo de integridade | Comparado | A projeção `LABEL_SECURITY_INFORMATION` da cópia precisa ser igual à da origem |
| SACL de auditoria, atributos de recurso, política de escopo e rótulo de confiança | **Não capturados nem comparados** | `RegRenameKey` os preservava implicitamente. Sem `SeSecurityPrivilege`, a rota não consegue sequer saber se existem. E15A-B02 |
| Classe, volatilidade e carimbo de escrita | Não preservados | A cópia é criada sem classe, não volátil e com carimbo novo. E15A-B02 |
| Identidade física | Preservada | Pai aberto com `OpenLink` e `MatchesPath`. A cópia é conferida por `MatchesPath` antes da exclusão. A exclusão usa o handle verificado, não o nome. Os valores são gravados antes de conferir o nome físico da cópia (E15A-B03) |
| Hive e visão | Preservados | Mesmo `session.View` em `Open`, `RegCreateKeyExW` e na verificação. Hive de aplicativo usa visão 0 |
| Integridade da cópia | Comprovada antes da exclusão | `VerifyLeaf(copy)` mais `VerifyLeaf(source)` imediatamente antes de `NtDeleteKey` |
| Backup persistido antes da exclusão | Sim | `saveBackup` grava com `Flush(true)`, publica por `File.Move`, relê o payload pelo digest e grava `BackedUp` antes de `MoveRegistryLeaf` |
| Revalidação imediatamente anterior | Sim, por conteúdo | A origem é reverificada sem o carimbo de escrita. O carimbo foi conferido antes, em `QuarantineRegistryLeaf` |
| Alteração concorrente antes da última verificação | Detectada | A cópia é apagada e a origem fica |
| Alteração concorrente depois da última verificação | **Perdida sem aviso** | Uma escrita que chegue entre `VerifyLeaf(source)` e `NtDeleteKey` some com a origem. O rename a levaria junto. E15A-B01 |
| Escritor com handle aberto na origem | Comportamento mudou | Depois da exclusão, as escritas dele falham com chave excluída. Antes seguiam a chave estacionada. Sem cobertura de teste. E15A-B01 |
| Recriação da chave original | Preservada | Restauração recusa destino existente (`ConflictDestinationExists`). A reprodução e o cenário B01 `recreated-original` confirmam |
| Interrupção antes da cópia | Coberta | B01 `interrupted-before-rename`: `NotChanged`, descartável |
| Interrupção entre cópia e exclusão | **Recibo preso** | Ver a reprodução abaixo. E15A-M01 |
| Interrupção depois da exclusão | Coberta | B01 `interrupted-after-rename`: estacionado, recuperável |
| Falha parcial | Coberta até a exclusão | Qualquer falha esperada apaga a cópia com `NtDeleteKey(copy)`. Uma falha nessa limpeza deixa a cópia parcial no destino, que na devolução é o nome original |
| Reconciliação de recibos | Mantida para os estados da 13B | Os oito cenários de `Stage13B_B01` passaram. O estado novo de dois nomes não tem tratamento |
| Recuperação sem sobrescrita | Preservada | `disposition != 1` nunca escreve em chave existente |
| Compatibilidade com recibos e chaves da versão com rename | Preservada | Nome `WinCoreQuarantine-<id>`, `RegistryRenamed` e `RegistryMove` inalterados. A devolução de uma chave estacionada pelo rename usa a nova rota normalmente |
| Valores avulsos e ARP órfã sem KTM | Restrições preservadas | `RegistryValueNeedsKtm`, `RegistryLeafNeedsKtm` e `RegistryUninstallNeedsKtm` continuam no início das três rotas |

### Reprodução isolada da janela de cópia

Arquivo `repro-src\E15aCopyWindowRepro.cs`, executado só num checkout descartável de `feb3996` e removido em seguida. Usa hive de aplicativo (`RegLoadAppKey` em TEMP), sem HKCU real e sem rename. Emula o que `RegCreateKeyExW` e `WriteBackupValues` deixam antes de `NtDeleteKey`. Resultado em `repro-copy-window.txt` e `after/repro-copy-window.trx` (4 de 4 executados):

| Cenário | Diário | Avaliação | Restaurar | Estado deixado |
| --- | --- | --- | --- | --- |
| Estacionar, cópia completa | `BackedUp`, move `None` | Conflito, sem recuperar nem descartar | `ConflictDestinationExists` | Original intacto e chave `WinCoreQuarantine-*` órfã |
| Estacionar, cópia parcial | `BackedUp`, move `None` | Inconclusivo (`ParkedChanged`) | `Failed` | Original intacto e cópia parcial órfã |
| Devolver, cópia completa | `Restoring`, move `Parked` | Conflito | `ConflictDestinationExists` | Backup estacionado e original completo, ambos presentes |
| Devolver, cópia parcial | `Restoring`, move `Parked` | Conflito | `ConflictDestinationExists` | **Original com 1 de 2 valores**, lido pelo programa reinstalado |

Nenhum byte do backup é perdido. Mas o recibo não sai desse estado por nenhum caminho da interface, e a chave a mais fica no Registro do usuário.

## 5. Matriz dos 17 achados

Entre `9094f9d` e o HEAD, o Desinstalador Avançado mudou só em `ResidueRegistryMutation.Quarantine.cs` (`git diff --stat`). As garantias que não dependem de `MoveRegistryLeaf` não foram tocadas.

| Achado | Situação na 15A | Efeito da Etapa 14 |
| --- | --- | --- |
| E11-A01 — ProgramData | Implementado (13A). Ciclo elevado real em ProgramData pendente (`Stage13A_Elevated…` ignorado) | Nenhum |
| E11-A02 — Registro e KTM | Implementado, com mecanismo substituído. A prova pós-rename deixou de existir porque o rename deixou de existir. Remoção e devolução sem KTM passam por cópia verificada e `NtDeleteKey`. Exigência de KTM para valor avulso e ARP mantida | Garantias reduzidas na janela de cópia: E15A-M01 e E15A-B01. Qualificação de HKLM real e de 6801 nativo pendente |
| E11-M01 — Estados parciais | Implementado (13B). Contagens por membro preservadas | Nenhum |
| E11-M02 — Cobertura do Registro | **Parcial**, mantido formalmente. Protocolos, subárvores e poda só com KTM. SACL de auditoria sem cobertura | A rota de folha sem KTM agora reconstrói o descritor e não preserva SACL, classe nem volatilidade (E15A-B02). Limitação acrescida |
| E11-M03 — Diretórios extensos | Implementado (13C) | Nenhum |
| E11-B01 — Recibos presos | Implementado para os estados da 13B. Os oito cenários passaram | **Reaberto parcialmente:** a interrupção entre cópia e exclusão cria um estado sem saída (E15A-M01) |
| E11-B02 — Fases e alteração após mover | Preservado. O teste de edição agora escreve na cópia estacionada | O cenário de escritor com handle na origem perdeu cobertura (E15A-B01) |
| E11-B03 — Acessibilidade e virtualização | Preservado | Nenhum |
| E11-B04 — Backups pessoais | Preservado | Nenhum |
| E11-B05 — Descarte explícito | Preservado | O estado novo de dois nomes não é descartável (E15A-M01) |
| E11-I01 — KTM por fase | Preservado. 6801 observado o dia todo neste host | Nenhum |
| E11-I02 — Recusas históricas | Preservado. Causa histórica indeterminada | Nenhum |
| E11-I03 — WinGet/ConPTY | Suíte integral verde com TEMP padrão | Nenhum |
| E11-I04 — Identidade e reinstalação | Preservado | Nenhum |
| E11-I05 — Pista de perfil | Preservado | Nenhum |
| E11-I06 — Série serial e concorrência | Preservado. Executor serial por classe | Nenhum |
| E11-I07 — Binários vinculados ao commit | Checkout limpo de `feb3996`, procedência conferida | O DLL desta etapa (`DCE3AD87…`) difere do da Etapa 14 (`07026FB1…`) porque o caminho do checkout entra no binário. O executável, que é o lançador, é idêntico |

Limitações remanescentes e classificação:

| Limitação | Classificação |
| --- | --- |
| E11-M02 parcial (SACL, HKLM elevado, protocolos e subárvores sem KTM) | Restrição aceitável e documentável. Não bloqueia: a falta de cobertura recusa a operação, não a executa mal |
| ProgramData elevado e HKLM real sem homologação nativa | Pendência de VM. Não bloqueia a 15B. Bloqueia a afirmação de qualificação nativa |
| E15A-M01 | Corrigir antes da homologação final ou aceitar explicitamente. Sem perda de dados, mas reabre E11-B01 |

## 6. Melhorias da Etapa 14

### Manutenção: Gerenciador de Dispositivos e Gerenciamento de Disco

- `WindowsTools` resolve `devmgmt.msc` e `diskmgmt.msc` em `System32` com `StartupPaths.IsSafeFile` e abre por `ShellExecute`. Nenhum argumento é passado, e o WinCore não age dentro das ferramentas. `OpenShellToolCommand` aceita só `devices` e `disks`. Qualquer outro valor (`format` no teste) é ignorado sem histórico.
- Os testes usam `IWindowsTools` falso. `Real_tools_resolve_the_expected_native_targets` só resolve os caminhos, sem abrir nada.
- Em contexto elevado, `ShellExecute` de `.msc` e de `ms-settings:` segue as associações de `HKCU\Software\Classes`. É o vetor clássico `mscfile`/`ms-settings`. O padrão já existia (Agendador de Tarefas, `ms-settings:startupapps`) e a etapa o estende. Achado E15A-B05.

### Reinicialização do Explorer

| Item | Verificação |
| --- | --- |
| Sessão interativa | `Probe` exige `SessionId` do shell igual ao do WinCore. Outra sessão resulta em `NotAvailable`, sem encerrar nada |
| Identidade da conta | O SID do token do shell (`OpenProcessToken` com `TOKEN_QUERY \| TOKEN_DUPLICATE`) precisa ser igual ao do WinCore |
| Processo correto | O dono de `GetShellWindow`, com imagem exatamente `%WINDIR%\explorer.exe`. O encerramento confere PID e `StartTime` e usa `Kill()` sem a árvore. Nada é varrido por nome |
| Token padrão do desktop | Elevado: `OpenStandardDesktopToken` é capturado **antes** do encerramento, e o relançamento usa `CreateProcessWithTokenW` com ambiente do perfil. Sem token comprovado, nada é encerrado |
| Elevado e Administrator Protection | O token elevado pertence a outra identidade. A sonda recusa pelo SID ou pelo acesso, o resultado é `NotAvailable` e nada é encerrado. Coberto por fixture, pendente de verificação nativa |
| Explorer ausente | Sem shell: nada é encerrado e, sem elevação, o relançamento segue direto. Elevado e sem shell: `NotAvailable`, limitação documentada pela Etapa 14 |
| Recusa da confirmação | Não toca no host nem grava histórico (`Declining_the_confirmation_does_not_touch_the_shell`) |
| Falha de encerramento | `TerminateFailed`, sem lançamento. PID reaproveitado também vira `TerminateFailed` (mensagem imprecisa, nit) |
| Falha de relançamento | `StartFailed`, com instrução Ctrl+Shift+Esc |
| Reinício automático pelo Windows | Espera de até 8 s por um shell novo antes de lançar. Nova sonda imediatamente antes do lançamento manual |
| Duplicação | Semáforo estático e comando desabilitado. Resta uma janela: um `explorer.exe` já iniciado pelo Winlogon que ainda não criou a janela de shell não é visto pela sonda (E15A-B06) |
| Barra de tarefas | `Restored` só com `Shell_TrayWnd` do mesmo PID. Sem ela, `Unverified` e histórico Interrompido |
| Comunicação | Textos PT-BR e EN-US para os sete estados, `LiveSetting=Polite` no resultado, histórico por estado |

Relançamento manual sem elevação: `Process.Start` com `UseShellExecute=false` copia o bloco de ambiente do WinCore para o novo shell, e o runtime .NET cria o processo com herança de handles. O shell resultante passa esse ambiente a todos os programas abertos depois. Achado E15A-B06.

Nenhum teste automatizado encerrou o Explorer real. `MaintenanceViewModel` usa o host real por padrão, mas todos os testes que executam o comando injetam `ScriptedShell` e `ConfirmExplorerRestart`.

### Tweaks: Notificações do Windows

O cartão fica logo depois de `FolderRows` (Opções de Pasta), sem `Visibility` condicionada. A página de Tweaks não tem modos Básico e Avançado: `ShowOptimization` depende só da disponibilidade do serviço de otimização, não de preferência do usuário. O cartão aparece em qualquer configuração. `TweakService.OpenTool` passou a aceitar `Notifications` e continua recusando o resto (`DeviceManager` recusado no teste).

### Inicializar: progresso

- Fases reais: cada `IStartupSource` e, se houver leitor, a leitura de impacto. O total é conhecido antes de começar. O relatório sai ao terminar cada fase, inclusive quando a fonte falha e vira aviso.
- Percentual `concluídas × 100 / total`, limitado a 99 e monotônico por `Math.Max`. A barra some ao concluir, sem mostrar 100 %.
- Cancelamento e resultados obsoletos: cada leitura recebe um número de sessão. Relatórios de outra sessão, ou que chegam depois de `IsReading=false`, são descartados. `Progress<T>` é criado no thread de interface.
- Leitura parcial: os avisos existentes continuam. Filtros, seleção e pendências não passam pelo código novo.
- Limite: progresso por fase, não por entrada. Uma fase longa, como as tarefas agendadas, mantém a barra parada. Documentado.

### Meu Computador: Resumo

- `ShowOverview = true` na construção. A preferência salva só escolhe entre os dois modos detalhados.
- Ordem: Sistema operacional, Placa-mãe, Processador, Memória RAM, Placa de vídeo e Armazenamento.
- `HardwareOverview.Build` projeta as seções já lidas por `RefreshAsync`, sem WMI, SMBIOS ou cache próprio. Uma linha por GPU. Só dispositivos `disk/` do tipo `Disk`, sem partições. Tipo de mídia só quando o provedor o informou.
- Dado ausente vira "Informação indisponível", com o estado do provedor. A RAM usa múltiplos binários.
- Integrada versus dedicada não é distinguida. A memória de vídeo dedicada aparece quando existe. Limitação documentada.
- A correspondência com o hardware real do proprietário só pode ser conferida na homologação manual.

## 7. Recursos, localização e interface

- Os quatro PNGs estão em `src/WinCoreManager/Assets/Icons/` e entram como `Resource` pelo glob `Assets\Icons\*.png` do projeto. O XAML usa URIs de pacote. A busca por `OneDrive`, `C:\Users` e `file:///` em XAML, C# e csproj não achou caminho absoluto. O teste `Owner_images_are_embedded_in_the_assembly_as_512px_transparent_pngs` lê os recursos de dentro do assembly.
- Os três cartões de Manutenção decodificam a imagem de 512 px inteira para exibir 36 px, cerca de 1 MiB de memória cada. O cartão de Tweaks usa `DecodePixelWidth=128`. Nit, sem efeito funcional.
- Localização: as chaves novas existem em `Strings.resx` e `Strings.en-US.resx`, e o teste de paridade passou. As chaves `Hardware.Overview.*` entraram no catálogo de tradução de texto composto.
- Acessibilidade: cada botão novo tem `AutomationProperties.Name` com o título do cartão. O resultado do Explorer e os textos de leitura têm `LiveSetting=Polite`, no mesmo padrão já usado no app.
- Temas, DPI e quebra de texto: cobertos pelos testes WPF existentes (`FunctionalRc4OperationsTests` em quatro combinações de idioma, tema, escala e largura, e `NebulaPresentationTests` nas duas skins), todos verdes na suíte integral. Não foram feitas capturas. A avaliação visual fica com o proprietário.

## 8. Testes

### Segurança da suíte integral

A suíte só foi executada depois de estas condições serem comprovadas:

1. Nenhum código do repositório importa ou resolve dinamicamente `RegRenameKey`, `NtRenameKey` ou `ZwRenameKey`: busca textual em todos os `.cs` e `.ps1`, teste estático e varredura binária.
2. Nenhum teste encerra o Explorer real ou abre os atalhos reais: os comandos usam `ScriptedShell` e `IWindowsTools` falsos.
3. A E/S real de disco está atrás de `WINCORE_REAL_DISK_IO=1`, que não foi definido.
4. O executor é `D:\Testes\WinCoreManager-TestRuns\Run-VerifiedTests.ps1`, com log de gravação direta por teste.
5. Não há tela azul desde a correção, inclusive na suíte da Etapa 14, que já incluía o teste Stage13C no HKCU real.

Os testes no HKCU real usam nomes aleatórios. A comparação antes e depois (`hkcu-fixtures-before.txt`, `hkcu-fixtures-after-suite.txt`) não mostrou nenhuma chave nova.

### Execuções

| Execução | Resultado | Evidência |
| --- | --- | --- |
| Suíte integral WinCoreManager.Tests, HEAD `3b362b0`, sem alterações locais, serial por classe (203 classes) | **3.582 aprovados, 0 falhas e 26 ignorados**, 06:23 a 06:41 | `full-suite-verified.log`, `full-suite-skipped.txt` |
| Dirigidos no binário de teste do checkout limpo `feb3996`: Rc27, PostRc26Etapa14, quarentena, Registro, Inicializar, Hardware, Funcional Nebula, apresentação, localização, Manutenção, Tweaks e privilégios | 1.102 aprovados, 0 falhas e 23 ignorados | `after/candidate-directed.trx` |
| NebulaFeaturesHarness.Tests | 54 aprovados, 0 falhas | `nebula.trx` |
| Reprodução isolada da janela de cópia | 4 de 4 executados. Estados registrados na seção 4 | `after/repro-copy-window.trx` |

A suíte integral da Etapa 14 rodou às 22:12 sobre um snapshot com 35 arquivos não commitados, antes dos commits das 22:30. As seis falhas daquela execução (4 × `Functional_Nebula_routes_and_bindings_render` e 2 × `Icones_e_arte_usados_pelas_telas_existem_nas_duas_skins`) foram corrigidas e reverificadas só por classe. Nesta etapa os 12 casos passaram dentro da suíte integral do HEAD commitado.

### Os 26 ignorados

O conjunto é idêntico, nome a nome, ao da Etapa 14 (`diff` vazio). O relatório da Etapa 14 diz "20 controles com KTM ativo". A contagem correta é 17.

| Grupo | Quantidade | Testes | Condição | Justificativa |
| --- | --- | --- | --- | --- |
| Baseline da 13C | 6 | `ResidueQuarantineTests.ArquivoEmOutroVolumeUsaQuarentenaNaOrigemERestauraBytesAposReabrir`, `…PastaComProvaPodeUsarVolumeDeOrigemERestaurarFluxosEPermissoes`, `…PastaEmOutroVolumePermaneceNaOrigem`, `Rc27SelectiveExecutionTests.Stage07C_MachineAcrossVolumes`, `…Stage07C_DoesNotTraverseSymbolicLink`, `…Stage13A_ElevatedProgramDataDirectoryRoundTripWithoutJournalTrustOverride` | Segundo volume, elevação ou Developer Mode | Inalterada desde a 13C |
| KTM ativo (`[HkcuKtmFact]`) | 17 | `Rc27SelectiveExecutionTests`: `RegistryCompletion_ChangedChildAndRecreatedRootArePreserved`, `…_CombinedKeyConsentCanRestoreKeyAndValueTogether`, `…_CommitInterruptionKeepsTheOnlyBackup`, `…_MandatoryLabelAddedAfterBackupKeepsTheTree`, `…_OwnedTreeRoundTripsEveryNodeAndPreservesMixedSibling`, `…_PrivateProtocolUsesPhysicalClassesAndRoundTrips`, `…_ProtocolReferenceAddedAfterBackupBlocksPublication`, `…_RecreatedEmptyKeyLosesPruneProof`, `…_ValueCanBeRemovedWithoutOfferingPruneOfLabelledKey`, `…_ValueConsentLeavesKeyAndSeparatePruneCanRestoreBoth`, `…_WhenTreeMutationIsCanceledOrKtmDisappearsNoNodeMoves`, `RegistryInterruptionAfterCommitPreservesBackupWithoutAuthorizingRestore`, `RegistryValueAndLeafPreserveNativeTypeAndSiblings`, `RegistryValueConflictDoesNotTouchReplacementOrSiblings`, `Stage13B_I01_NativeKtmRemovalHandlesCommitOutcomeAndRecoversAfterKtmLoss`, `Stage13C_DedicatedConfigurationRoundTripsEmptyAndNativeLeavesWithKtm`; e `Rc27Stage08FallbacksTests.OrphanArpRealHkcuEntryRequiresIndividualConsentDeletesTransactionallyAndRestoresAllNativeTypes` | Sonda `RegOpenKeyTransactedW` em HKCU diferente de 0 | Justificada: o teste exige transação nativa que o host recusa (6801). Não mascara a rota sem KTM, que tem controles próprios executados (Stage13C sem KTM no HKCU real, A02, B01 e B02). Na 13C o KTM respondia 0 e esses testes passaram. Precisam rodar onde o KTM responda |
| E/S real de disco (`[RealDiskIoFact]`) | 3 | `BenchmarkDiskTests.Tiny_run_measures_all_four_tests_and_leaves_nothing_behind`, `…Cancellation_removes_the_temporary_file_and_folder`, `…Existing_user_files_in_the_folder_are_never_touched` | `WINCORE_REAL_DISK_IO=1` | Precaução, sem base causal: os dumps descartaram o storport. Na prática o benchmark de disco ficou sem execução padrão. Rodar na VM ou reativar depois da 15B. Não foram executados aqui, por serem E/S intensa no disco real do proprietário |

## 9. Builds, portátil e smoke

Checkout limpo e descartável de `feb3996`, criado e removido por `scripts\Build-Candidate.ps1`.

| Verificação | Resultado | Evidência |
| --- | --- | --- |
| Build Release `WinCoreManager.sln` com `-warnaserror --no-incremental` | 0 avisos e 0 erros | `build-solution.log` |
| Build Release VisualHarness | 0 avisos e 0 erros | `build-visual.log` |
| Build Release PortableReleaseVerifier | 0 avisos e 0 erros | `build-verifier.log` |
| Build Release NebulaFeaturesHarness.Tests | 0 avisos e 0 erros | `build-nebula.log` |
| Portátil de laboratório | ZIP com 316 entradas, manifesto com 311 e `--verify-wincore-package` exit 0 | `portable-build.log`, `smoke.log` |
| Procedência | UnsignedCandidate 1.0.0-rc.26 conferida no commit `feb3996` | `provenance.log` |
| Smoke PT-BR | Navegação `Desinstalador`, SQLite pronto, fechamento com exit 0, zero processos residuais e `quick_check` ok | `smoke.log` |
| Smoke EN-US | Navegação `Uninstaller`, mesmos resultados | `smoke.log` |
| Varredura binária | 273 arquivos PE sem `RenameKey`. `NtDeleteKey` presente no DLL | `binary-scan.log` |
| Graphify | Consultado (`MoveRegistryLeaf`, `ExplorerRestartService`, `HardwareOverview`). O grafo já reflete `NtDeleteKey` e os três chamadores. Não foi atualizado porque o código não mudou | `graphify-query.log` |

| Arquivo | SHA-256 |
| --- | --- |
| WinCoreManager.exe | `52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E` |
| WinCoreManager.dll | `DCE3AD872AF7703A1716CF40DA8A51848E46D8EC1D5FB5FEA5925E82F512EF95` |
| WinCoreManager-1.0.0-rc.26-win-x64-portable.zip | `4C1C8E252B9DB7B1727C27262C8D9F26552D87ACAB6B3933B4C2AE65A5793CA9` |
| WinCoreManager-1.0.0-rc.26-source.zip | `0DD63EF77F70915C935013FCB71138BEBBB667F0FE6899573CC6981A30C73E0A` |

## 10. Novos achados

### E15A-M01 — Médio — Interrupção entre cópia e exclusão deixa recibo sem saída

- **Evidência:** reprodução isolada, quatro cenários (seção 4). Confirmado.
- **Causa:** `MoveRegistryLeaf` cria o destino antes de apagar a origem. Uma interrupção (encerramento do processo, queda de energia ou tela azul de outra origem) nesse intervalo deixa os dois nomes. `Observe` devolve `Conflict` (`(true, _)`) ou `ParkedChanged`. `AssessRenamed` mapeia isso para Conflito ou Inconclusivo com `CanRecover=false` e `CanDiscard=false`. `IsDiscardable` exige `!RegistryRenamed`. Com rename, esse estado não existia.
- **Impacto:** nenhum dado perdido. Fica uma chave `WinCoreQuarantine-*` órfã e um recibo que nem recupera nem descarta, o que reabre parte de E11-B01. Na devolução interrompida, o nome original fica com uma cópia possivelmente parcial, lida pelo programa reinstalado, enquanto o backup íntegro continua estacionado. `RestoreLeafWithoutKtm` tem a mesma janela entre o nome temporário e o original.
- **Recomendação:** antes de criar a cópia, registrar no diário a fase "cópia iniciada" com a direção. Na reconciliação, quando essa fase constar, a origem for igual ao backup e o destino for o nome reservado do recibo, tratar como `NotChanged` (estacionar) ou `Available` (devolver). Apagar a cópia pelo handle, só se for igual ou prefixo do backup e o carimbo não tiver mudado desde a última escrita do WinCore. Se o carimbo divergir, manter as duas chaves e oferecer descarte explícito. Cobrir com os quatro cenários da reprodução.

### E15A-B01 — Baixo — Escrita concorrente na janela final é perdida sem aviso

- **Evidência:** leitura de código. Não reproduzível de forma determinística sem um gancho nessa janela, e o código de produção não foi alterado.
- **Causa:** entre `VerifyLeaf(session, key, source, backup)` e `NtDeleteKey(key)` não há bloqueio possível sem KTM. Uma escrita na origem nesse intervalo some com ela. Na devolução, uma falha de verificação da cópia já publicada no nome original dispara `NtDeleteKey(copy)`, que apaga também o que outro processo tenha escrito ali. Escritores com handle aberto na origem passam a receber erro de chave excluída.
- **Impacto:** a janela é de microssegundos, sobre resíduo de programa desinstalado, com `EnsureInstallerIdle`. É baixo, mas é uma regressão de garantia em relação ao rename, que levava a escrita junto e a detectava em `VerifyMoved`.
- **Recomendação:** armar `NtNotifyChangeKey` assíncrono (`REG_NOTIFY_CHANGE_LAST_SET | REG_NOTIFY_CHANGE_NAME`) no handle da origem antes da última verificação. Depois da exclusão, um status diferente de `STATUS_KEY_DELETED` indica escrita na janela, e o resultado vira Inconclusivo. Na limpeza da devolução, guardar o carimbo depois da última escrita do WinCore e não apagar a cópia se ele mudou. Documentar o caso do handle aberto.

### E15A-B02 — Baixo — Metadados da chave não preservados pela cópia

- **Evidência:** leitura de código (`ReadSecurity` usa só dono, grupo e DACL. `RegCreateKeyExW` sem classe e com `REG_OPTION_NON_VOLATILE`).
- **Causa:** a cópia reconstrói só valores, dono, grupo e DACL e compara o rótulo. SACL de auditoria, atributos de recurso, política de acesso central e rótulo de confiança não são lidos sem `SeSecurityPrivilege`, e só a projeção do rótulo é comparada. Classe, volatilidade e carimbo de escrita também se perdem.
- **Impacto:** uma chave com auditoria configurada perde a auditoria ao ser estacionada e devolvida, sem aviso. É raro em resíduo de aplicativo, mais provável em HKLM gerenciado por política. Agrava a parcialidade de E11-M02.
- **Recomendação:** aplicar à folha o mesmo critério conservador das árvores (`ReadReconstructibleSecurity`), recusando quando a projeção do rótulo expuser ACL de sistema. Na instância elevada, ler a SACL completa com o privilégio habilitado e comparar. Documentar classe e volatilidade. Pendência nativa: SACL.

### E15A-B03 — Baixo — Valores gravados antes de confirmar o nome físico da cópia

- **Evidência:** leitura de código (`MoveRegistryLeaf`, linhas 165 a 180).
- **Causa:** `WriteBackupValues` roda antes de `VerifyLeaf(copy, destination)`, que é onde `MatchesPath` confere o nome físico. Se um link simbólico for plantado no nome de destino entre `IsKeyAbsent` e `RegCreateKeyExW`, e o alvo não existir, a chave é criada no alvo do link e recebe os valores antes da recusa. A limpeza a apaga em seguida.
- **Impacto:** baixo. No perfil, quem planta o link é um processo do próprio usuário. Em HKLM, a cadeia administrativa é exigida. Não há elevação de privilégio, mas há escrita temporária fora do lugar.
- **Recomendação:** chamar `MatchesPath(copy, …)` logo depois de `RegCreateKeyExW`, antes de qualquer escrita. É uma linha.

### E15A-B04 — Baixo — O teste estático cobre só dois assemblies e só `DllImport`

- **Evidência:** `Stage13B_NoAssemblyImportsRegistryKeyRename` enumera `typeof(ResidueRegistryMutation).Assembly` e o assembly de testes. A busca no repositório inteiro e a varredura binária estão limpas hoje.
- **Impacto:** uma reintrodução em `WinCoreManager.Update`, `WinCore.Sensor*`, VisualHarness, NebulaFeaturesHarness ou ferramentas, ou por `NativeLibrary.GetExport`/`GetProcAddress`, passaria pelo teste. O AGENTS.md proíbe o uso, mas não diz que o teste é parcial.
- **Recomendação:** ampliar o teste para uma busca textual por `RegRenameKey|NtRenameKey|ZwRenameKey` em todo `src`, `tests` e `tools`, excluindo `docs` e o próprio AGENTS.md, e acrescentar a varredura binária do pacote ao portão de release.

### E15A-B05 — Baixo — Atalhos abertos de contexto elevado seguem associações de HKCU

- **Evidência:** leitura de código (`WindowsTools.Open` com `UseShellExecute=true` para `.msc` e `ms-settings:`). Comportamento documentado do Shell, não reproduzido para não alterar associações do proprietário.
- **Causa:** em processo elevado, `ShellExecute` resolve `mscfile` e `ms-settings` pela visão mesclada de Classes, onde `HKCU\Software\Classes` tem precedência. São os vetores conhecidos de contorno do UAC.
- **Impacto:** com UAC clássico, um processo de integridade média pode executar código elevado quando o usuário abre Gerenciador de Dispositivos, Gerenciamento de Disco, Notificações ou os atalhos que já existiam. Com Administrator Protection, o perfil elevado é outro e o vetor não se aplica. O padrão é anterior à etapa, que o estende a três atalhos.
- **Recomendação:** quando elevado, abrir por `WindowsSessionCapabilities.LaunchStandardProcess`, como `EssentialNavigation` já faz, ou chamar `%SystemRoot%\System32\mmc.exe` com o caminho absoluto do `.msc`.

### E15A-B06 — Baixo — Relançamento manual do Explorer sem elevação herda o ambiente do WinCore

- **Evidência:** leitura de código (`WindowsExplorerShellHost.Start`).
- **Causa:** `Process.Start` com `UseShellExecute=false` copia o bloco de ambiente do WinCore, e o runtime cria o processo com herança de handles. Separadamente, a sonda contra duplicação usa só `GetShellWindow`. Um `explorer.exe` já iniciado pelo Winlogon que ainda não criou a janela de shell não é visto.
- **Impacto:** só no relançamento manual (o Windows não reiniciou o shell em 8 s). O novo shell propaga para todos os programas um ambiente que pode estar defasado ou ter sido alterado por quem abriu o WinCore. Um segundo `explorer.exe` abre apenas uma janela extra do Explorador.
- **Recomendação:** criar o processo com `CreateEnvironmentBlock` do token atual e sem herança de handles. Antes do lançamento manual, procurar `explorer.exe` da mesma sessão e do mesmo usuário iniciado depois do encerramento.

### E15A-I01 — Informativo

- O relatório da Etapa 14 conta 20 testes de KTM entre os ignorados. São 17, mais 3 de disco e os 6 da 13C.
- A suíte integral da Etapa 14 testou um snapshot não commitado, anterior aos commits. Esta etapa cobriu o HEAD commitado.
- `TerminateFailed` também é devolvido quando o PID foi reaproveitado, com uma mensagem de tempo esgotado.
- Os três ícones de Manutenção são decodificados a 512 px para exibir 36 px.
- `[RealDiskIoFact]` deixou o benchmark de disco sem execução padrão, sem base causal.

## 11. Pendências nativas preservadas

Nenhuma foi executada ou declarada resolvida nesta etapa. Continuam exigindo VM autorizada ou o proprietário:

| Pendência | Situação |
| --- | --- |
| ProgramData elevado | `Stage13A_Elevated…` ignorado. Sem ciclo real |
| HKLM real | Só hive de aplicativo e fixtures |
| SACL | Não lida sem privilégio. Ver E15A-B02 |
| KTM ativo e indisponível | 6801 o dia todo neste host. Os 17 controles com KTM não rodaram. A rota sem KTM rodou no HKCU real (Stage13C) |
| Administrator Protection | Só por fixture (`Elevated_context_without_a_standard_desktop_token_terminates_nothing`) |
| Link simbólico nativo | `Stage07C_DoesNotTraverseSymbolicLink` ignorado (sem elevação nem Developer Mode) |
| Armazenamento administrativo | Evidência de máquina só em fixture |
| Volumes indisponíveis e falta real de espaço | Só em fixture |
| Âncoras históricas | Preservadas, sem revalidação nativa |
| Descarte administrativo | Só em fixture |
| Reinicialização real do Explorer | Não executada. Roteiro da Etapa 14, seção 8 |
| Abertura real dos atalhos novos | Não executada. Apenas resolução de caminho |
| Benchmark de disco com E/S real | Opt-in, não executado |
| Gatilho mínimo da tela azul na VM e reporte à Microsoft | Com o proprietário. Não reproduzir no PC principal |

## 12. Critérios de bloqueio e recomendação para a Etapa 15B

### Critérios de bloqueio

| Critério | Situação |
| --- | --- |
| Qualquer caminho de produto ou teste capaz de chamar `NtRenameKey` | Ausente (fonte, teste estático e binário) |
| Perda de dados do backup ou exclusão sem backup persistido | Não encontrada |
| Escrita em chave que o WinCore não criou | Não encontrada |
| Falha na suíte integral, nos dirigidos, no Nebula ou nos builds | Nenhuma |
| Smoke, procedência ou processos residuais | Aprovados |
| Achado alto aberto | Nenhum |
| E15A-M01 | Não bloqueia a 15B. Bloqueia a homologação final se não for corrigido ou aceito por escrito |

### Para a Etapa 15B

1. Confirmar ou refutar E15A-M01 e E15A-B01 a partir do código e da reprodução (`repro-src\E15aCopyWindowRepro.cs`), e avaliar a correção proposta.
2. Revisar se a perda de SACL e de metadados (E15A-B02) é aceitável para folhas em HKLM.
3. Confirmar o alcance da proibição (E15A-B04) e propor a forma do teste ampliado.
4. Avaliar E15A-B05 com Administrator Protection e UAC clássico.
5. Não repetir a suíte integral sem nova evidência. Ela está verde no HEAD.
6. Não executar testes de KTM ativo, HKLM real ou E/S de disco no PC principal.

## 13. Estado final

- HEAD: `3b362b00fb5dbdd458442ef2ad25db470d8fb522`, branch `feature/post-rc26-improvements`.
- Working tree: só este relatório como arquivo novo, não commitado. Nenhum código de produção ou teste foi alterado.
- Sem push, PR, merge, assinatura, tag ou publicação. A versão declarada continua `1.0.0-rc.26`, e a RC.26 publicada não foi tocada.
- Sem capturas de tela e sem homologação manual.
- Laboratório `D:\Testes\Temp\WinCoreManager\15a-revalidacao-212904886740` removido depois da conferência de identidade, processos e pontos de reparse. O worktree descartável foi removido do registro do Git (`cleanup.log`).
- O snapshot do executor (`D:\Testes\Temp\WinCoreManager\verified-runs\snapshot`) e o histórico `D:\Testes\WinCoreManager-TestRuns\runs\20261212-062355` foram mantidos. São infraestrutura compartilhada de etapas anteriores.
- Resíduos reais do proprietário preservados: três `HKCU\SOFTWARE\WinCoreStage13C-*` das telas azuis e quatro `HKCU\SOFTWARE\WinCoreQuarantine-*`.
- `entrega.txt` nas evidências registra HEAD e `git status` no fechamento.
