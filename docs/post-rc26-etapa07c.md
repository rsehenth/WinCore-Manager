# RC.27 — Etapa 07C — Diretórios e operações entre volumes

Implementação local em `feature/post-rc26-improvements`, worktree `D:\Testes\Worktrees\WinCoreManager\post-rc26`. A versão declarada do candidato permanece **1.0.0-rc.26**. A aprovação final da Etapa 07 requer qualificação nativa e homologação pelo proprietário. [Relatório consolidado](post-rc26-etapa07.md)

| Cenário | Antes | 07C |
| --- | --- | --- |
| Diretório exclusivo não vazio | Seleção dos filhos e remoção de diretório vazio | Uma seleção autoriza a árvore investigada. Arquivos são processados separadamente e pastas saem após os filhos. |
| Diretório misto | Filhos elegíveis selecionáveis | A seleção individual continua. A política protege o diretório como unidade se um descendente não for elegível. |
| Arquivo de máquina em outro volume | Bloqueio por diferença de volume | Prioridade para depósito protegido na origem. Transferência NTFS verificada para o depósito central quando a origem não comporta depósito protegido. |
| Interrupção | Recibos de arquivos individuais | Recibo da árvore, checkpoints por membro, restauração em ordem de ascendência e retomada sem sobrescrita. |

## Execução, integridade e recuperação

- O consentimento de árvore vincula a raiz aos carimbos de revisão dos descendentes. Dados, licenças e integrações herdam a exigência de consentimento adicional da política. Antes da mutação, o executor confere os caminhos, as identidades, o conjunto de filhos e o contexto de desinstalação. Arquivos seguem o executor seletivo. A remoção de uma pasta é feita pelo handle e o NTFS exige que ela esteja vazia. Uma falha conserva os demais membros e os backups já registrados. [Executor de árvores](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueExecution.Tree.cs)
- O diário central vincula operação, snapshot, programa, revisão, SID, destino e payload. A seleção de máquina exige a mesma conta, processo com procedência validada e atestado protegido. Em instalações personalizadas, a rota exige registro de máquina, observação do diretório registrado com identidade física e cadeia controlada por administradores. A ausência da instalação e as proteções da Etapa 05 continuam obrigatórias. [Executor](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueExecution.cs) · [Diário](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueJournal.cs)
- Em outro volume, a raiz proposta é `<unidade>:\WinCoreManager.MachineQuarantine`. A cadeia é checada antes de criar a pasta e novamente ao usá-la. A DACL do depósito exige SYSTEM e Administradores. A rota central usa somente o diário protegido de máquina. A renomeação sem substituição mantém a identidade física do arquivo. O NTFS pode recalcular ACEs herdadas na troca do pai. O recibo registra o descritor original e vincula o descritor efetivo do payload verificado. A recuperação verifica e recompõe o descritor original. [Regras](../src/WinCoreManager/Services/Uninstaller/ResidueSafety.cs) · [Movimentação](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueExecution.Transfer.cs)
- Na transferência, a cópia provisória recebe o stream principal e os streams alternativos. O executor sincroniza cada stream, relê a cópia, compara os SHA-256, promove a cópia sem substituição e grava `BackedUp`. Depois revalida a origem e solicita sua remoção pelo handle. Na restauração, verifica destino, inventário e volume, aplica proprietário, grupo, DACL, atributos e datas suportados antes da publicação e preserva o backup central. A transferência cria uma identidade NTFS nova. [Integridade e metadados](../src/WinCoreManager/Services/Uninstaller/ResidueFileTransfer.cs)
- A recuperação completa recompõe os diretórios antes dos arquivos. A recuperação parcial valida o pai pela identidade original ou pela identidade registrada na própria restauração. Um conflito preserva os dados e deixa o recibo aberto para nova tentativa. O Histórico registra a operação, os estados por membro e o resultado das recuperações iniciadas pela interface. [Execução e recuperação](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueExecution.Tree.cs) · [Histórico na interface](../src/WinCoreManager/ViewModels/ResidueScanViewModel.cs)

## Validação técnica

| Verificação | Resultado | Evidência |
| --- | --- | --- |
| Direcionados da 07C | 20 aprovados, 1 ignorado pelo Windows para criação de symlink | `07c-qualified.trx` |
| Contrato de quarentena da sessão padrão | 1 aprovado, cobrindo portátil em volume distinto | `07c-qualified.trx` |
| Regressão das Etapas 02 a 07C, segurança, elevação, Registro, Histórico e quarentena | 729 aprovados, 2 falhas já registradas de KTM, 1 ignorado para symlink. Total de 732 | `regression-qualified.trx` |
| Instalações e quarentena em D: e E: | 9 cenários por direção. A regressão manteve também o teste da 07A com o portátil em C: | `07c-qualified.trx` e `reverse-qualified.trx` |
| NebulaFeaturesHarness.Tests | 54 aprovados | `nebula-qualified.trx` |
| Localização | 33 aprovados | `LocalizationTests.trx` |
| Seleção WPF e revisão de resíduos | 15 e 11 aprovados | `UninstallerSelectionTests.trx`, `wpf.trx` |
| Graphify incremental | 20.179 nós, 65.090 arestas e 550 comunidades | `graphify-update.log` e `graphify-query.log` |
| Builds Release independentes | Solução, VisualHarness, PortableReleaseVerifier e NebulaFeaturesHarness.Tests. Todas com `-warnaserror --no-incremental`, zero avisos e erros | `qualified-build-*.log` e `qualified-build-exits.txt` |

As fixtures removeram e recuperaram árvores completas e membros isolados com canários compartilhados ou protegidos. A simulação de interrupção recuperou apenas os membros já retirados. O teste de criação tardia confirmou que o NTFS preserva o filho novo e bloqueia a exclusão da pasta. A matriz entre volumes exercitou streams alternativos, DACL herdada, identidade, integridade, colisão, falta de espaço, acesso negado, indisponibilidade, interrupções e reinstalação. As operações de máquina usaram arquivos e diretórios descartáveis, incluindo instalações personalizadas com evidência injetada. [Fixtures de execução](../tests/WinCoreManager.Tests/Rc27SelectiveExecutionTests.Stage07C.cs) · [Investigação e política](../tests/WinCoreManager.Tests/Rc27ResidueOwnershipTests.cs)

As duas falhas foram `MachineRegistryValueAndLeafUseThePhysicalRedirectedKeyAndRestoreWithoutOverwriting` e `MachineRegistryInterruptionAfterCommitKeepsBackupWithoutAuthorizingRestore`. Ambas dependem de KTM na hive de aplicação, que retornou 6801. A fixture de HKCU passou no fluxo transacional da regressão. O host padrão retornou acesso negado ao consultar VMs Hyper-V. Os logs intermediários preservam os timeouts do dispatcher em paralelo, a divergência de caixa de `TEMP` e a quebra inicial do contrato da quarentena padrão. A regressão final em série usou a grafia física do caminho de teste e comprovou a correção da rota padrão. O extrator do Graphify manteve o aviso preexistente sobre `MemoryBenchmark.cs`. [Complementação 07B](post-rc26-etapa07b-complementacao.md)

## Portátil de laboratório

- Evidências em `D:\Testes\WinCoreManager-Evidence\post-rc26\07c`. ZIP em `package-qualified/WinCoreManager-1.0.0-rc.26-win-x64-portable.zip`. Cópia extraída em `portable-win-x64-final`.
- Commits locais de código e testes `ba919f85c62c476d52e0b0538840aea3243d0fa6` e `ec838e27d730879daa1a31431d9022b0024660aa`. O segundo é o commit dos binários. O portátil anterior da 07B foi gerado de `e4c13ddc51349206ee5e7996b5cceb9bbc660f4d`.
- Procedência `UnsignedCandidate` verificada separadamente para o commit dos binários. Manifesto interno com 311 entradas validadas. O EXE é o apphost e a DLL contém a aplicação. Evidências `provenance.log`, `layout-qualified.log` e `sha256-qualified.txt`.
- SHA-256 do EXE `52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E`.
- SHA-256 da DLL `6802E73E3CDE7D9861D3E0EA2EDC9624A8F1630724201237F60C9504A11DA107`.
- SHA-256 do ZIP `6494BCB10FC7D9864B56D00327FA4C4E1B865FC68E9F404CA299F18909D73E33`.
- Smoke PT-BR e EN-US com janela de 1280 × 820, rótulo de navegação localizado, fechamento por WM_CLOSE com código 0, SQLite `quick_check = ok` e zero processos residuais. Evidência `smoke-qualified.log`.

## Limites e pendências

- A topologia aceita volumes locais fixos NTFS com caminhos canônicos. Pontos de montagem, junctions, symlinks, hard links e cadeias de máquina graváveis por contas comuns são bloqueados. O fallback copia arquivos comuns com atributos suportados, até 1 GiB total por objeto e até 128 streams. Pastas com streams ou atributos fora do conjunto preservável ficam fora da remoção integral. A recuperação de pastas preserva proprietário, grupo, DACL, atributos, criação e última modificação. A identidade dos diretórios recriados muda. SACL e auditoria nativa não fazem parte do contrato dos descritores.
- A árvore usa checkpoints individuais. Uma falha intermediária pode deixar parte da árvore no local e parte em quarentena. Uma interrupção antes da publicação pode deixar staging associado ao identificador do recibo. A situação permanece aberta para recuperação ou análise. A gestão e o descarte de material inconclusivo ficam na Etapa 09.
- Nas fixtures de máquina a confiança no proprietário é explicitamente substituída para operar em diretórios descartáveis com token padrão. A criação elevada da raiz e a aplicação de descritores com proprietários de máquina exigem VM. Falta de espaço e falha de escrita foram injetadas durante a transferência. A indisponibilidade foi simulada pela retirada do caminho de teste e sua devolução com a mesma identidade. A matriz nativa deve repetir com espaço real limitado, volume destacado e ACL de máquina.
- Preservar as pendências da 07B para UAC, escrita e commit em HKLM, Program Files real, criação elevada do armazenamento, Administrator Protection e dois testes de KTM na hive de aplicação. A análise histórica da 07B ainda exige executável assinado remanescente e App Paths protegido. [Complementação 07B](post-rc26-etapa07b-complementacao.md)

## Protocolo consolidado de homologação da Etapa 07

1. Em VM descartável com Windows 11 x64, use checkpoint e pelo menos três volumes NTFS fixos. Registre build, UAC, Administrator Protection, identidade do desktop e token, sistema de arquivos e identificadores dos volumes. Valide a procedência e os SHA-256 do candidato. Abra a rota de máquina de um diretório de código protegido e rode o controle de origem gravável. [Protocolo nativo 07B](post-rc26-etapa07b-homologacao.md)
2. Qualifique a 07A com arquivos de perfil e HKCU. Inclua seleção e recusa de consentimento, reversão, valor padrão e valor expansível, destino ocupado e falha após checkpoint. Confira recibos e Histórico.
3. Qualifique a 07B com aceite e recusa de UAC, cadeia protegida em Program Files, criação elevada de Evidence e Selective, HKLM nas duas visões e recuperação. Rode a matriz com e sem KTM e os casos de chave folha, valor e commit de HKLM. Exercite a rota histórica com executável assinado e App Paths, depois sem âncora válida. Repita com Administrator Protection e confira a recusa quando o SID divergir.
4. Em D: e E:, instale um aplicativo descartável com registro exclusivo de máquina e diretório dedicado. Inclua árvore não vazia, arquivo bloqueado por uso, ACL herdada e explícita, múltiplos streams, dados pessoais, componente compartilhado e caminho indireto. Compare canários e os conjuntos de caminhos antes e depois. Repita com a árvore inteira, seleção de filhos e um filho criado imediatamente antes da exclusão.
5. Verifique depósito seguro na origem e transferência para o central em topologia que impeça a criação segura do depósito secundário. Confira a recusa de depósito controlado por conta comum. Compare ID de arquivo quando houver renomeação, bytes, SHA-256 por stream, atributos, proprietário, grupo, DACL, datas e estrutura restaurada.
6. Interrompa a VM durante a cópia, depois do checkpoint e entre membros da árvore. Reabra o Histórico, restaure e confira canários, recuperação parcial, colisão e backup preservado. Repita com NTFS sem espaço, volume removido e recolocado, destino ocupado e aplicativo reinstalado. Confirme os estados com os registros de evidência.
7. Rode o smoke PT-BR e EN-US e confira SQLite e fechamento. Registre aceite, recusa e pendências por cenário. A homologação e o aceite final cabem ao proprietário.

A limpeza removeu o checkout temporário, as fixtures e o candidato intermediário. O cache `D:\Testes\temp\WinCoreManager\07c-1d9c266\VBCSCompiler` permaneceu em uso pelo servidor de compilação compartilhado. A evidência `cleanup.log` registra os caminhos e os checksums preservados.

## Próxima etapa

Concluir a qualificação nativa e o aceite da Etapa 07 pelo proprietário. A Etapa 08 cobre fallbacks para instaladores e metadados incompletos. Modelo recomendado para a qualificação e a revisão de segurança da Etapa 08, GPT 6.2 Sol com Extra High. [Backlog](post-rc26-backlog.md)
