# RC.27 — Complementação da Etapa 13C

E11-M02 agora tem fluxo de investigação, seleção, remoção e recuperação para protocolos privados comprováveis, subárvores exclusivas e chaves vazias após remoção avulsa. O aceite é parcial. A recuperação transacionada preserva proprietário, grupo e DACL. A cobertura de SACL de auditoria e a mutação administrativa real seguem pendentes. [Auditoria 11](post-rc26-etapa11-auditoria.md) · [Revisão 12](post-rc26-etapa12-revisao-independente.md) · [13A](post-rc26-etapa13a-correcoes-pos-auditoria.md) · [13B](post-rc26-etapa13b-correcoes-pos-auditoria.md) · [13C](post-rc26-etapa13c-correcoes-pos-auditoria.md)

| Identificação | Valor |
| --- | --- |
| Branch | `feature/post-rc26-improvements` |
| Worktree | `D:\Testes\Worktrees\WinCoreManager\post-rc26` |
| HEAD aprovado de partida | `159d4512da601a5868afce90e0dfee02a2e12967` |
| Binários da 13C aprovada | `d2e9f8932dc16c66f43b4274a8f58de41feef4d1` |
| Implementação dos três fluxos | `3bdfcfd6c983db59c04c6d1dc1d076a300654062` |
| Binários da complementação | `ed81752a0ba8736fbf4e1266e0d07af91be76d06` |
| Versão declarada | `1.0.0-rc.26` |
| Evidências, HEAD final e estado | `D:\Testes\WinCoreManager-Evidence\post-rc26\13c-complementacao` · `entrega.txt` |

## Protocolos privados

- A investigação procura estruturas de URL com marcador `URL Protocol`, comando de abertura direto e imagem de produto comprovada em snapshot válido. A relação de namespace serve de corroboração. O manifesto cobre a chave, `shell`, `open`, `command` e `DefaultIcon` opcional apontando para a mesma imagem.
- A verificação de referências percorre as origens físicas de Classes em HKCU e HKLM nas visões pertinentes. Verifica duplicatas de protocolo, handlers e filtros COM, referências a ProgID, `CurVer`, extensões, `OpenWithProgids`, capacidades de aplicativos e escolhas do usuário. Uma leitura incompleta ou referência concorrente bloqueia a seleção. A mutação reaplica a verificação após salvar o backup e usa apenas a origem física confirmada. Os nomes de sistema e as estruturas de forma diferente permanecem protegidos. Em máquina, a prova exige imagem atual e cadeia protegida, atestado e cobertura dos perfis relevantes. A identidade da mutação vem das duas origens físicas de Classes. [Origens físicas de HKCR](https://learn.microsoft.com/en-us/windows/win32/sysinfo/merged-view-of-hkey-classes-root) · [Verificação de referências](../src/WinCoreManager/Services/Uninstaller/RegistryProtocolReferences.cs)
- A validação deste host precisou aceitar nomes literais de leitura do Registro. `FileExts` inclui uma chave `.` e Classes contém nomes com `/`. O primeiro teto de 36.000 leituras também foi atingido. A solução mantém a validação física, o teto de 65.536 leituras por prova e seis segundos de relógio. As guardas de escrita continuam usando segmentos estritos. [Sondas e testes](../tests/WinCoreManager.Tests/Rc27SelectiveExecutionTests.RegistryCompletion.cs)

## Subárvores exclusivas

- O snapshot registra o conteúdo de nós de configuração dedicados. A investigação exige correspondência de hive, visão, caminho, carimbo e digest de todos os membros. Limites por subárvore de 12 níveis, 96 nós, 16 filhos por chave, 32 valores por nó e 768 KiB de dados e descritores. O manifesto consentido inclui caminhos relativos, carimbos, digests dos valores e da segurança.
- A execução compara o manifesto novamente, persiste e lê o backup de volta. Com KTM, exclui os nós conferidos das folhas à raiz, dentro da mesma transação. A recuperação cria os nós em ordem e recusa reutilizar uma chave que já existe. Verifica bytes, tipos, valores padrão e nomeados, topologia, proprietário, grupo e DACL. Preserva dados e escopo dos recibos antigos. [Remoção e recuperação](../src/WinCoreManager/Services/Uninstaller/ResidueRegistryMutation.Tree.cs) · [Operação transacionada por chave](https://learn.microsoft.com/en-us/windows/win32/api/winreg/nf-winreg-regdeletekeytransactedw)
- Sem KTM, nenhuma parte de uma subárvore integral ou protocolo é removida. O ensaio com erro 6801 injetado antes do commit e o cancelamento após preparar o primeiro membro conservaram toda a árvore. Folhas de software elegíveis continuam disponíveis individualmente pela rota `RegRenameKey`. Uma interrupção após publicação, antes da confirmação persistida, conserva o único backup e o estado inconclusivo para reconciliação. [Testes de transação](../tests/WinCoreManager.Tests/Rc27SelectiveExecutionTests.RegistryCompletion.cs)
- A investigação e a revalidação consultam a projeção do rótulo de integridade com `READ_CONTROL`. A remoção e a restauração transacionadas recusam descritores com ACL de sistema detectável por essa projeção. A proteção cobre rótulos de integridade, inclusive quando aplicados depois do backup. [Informações de segurança do Windows](https://learn.microsoft.com/en-us/windows/win32/secauthz/security-information)

## Valor avulso e poda

- A seleção da chave inteira antes de remover o último valor cobre ambos com um único consentimento. Quando a seleção abrange apenas o valor, a transação ainda remove somente esse valor. Se a chave exclusiva ficar vazia, a revisão oferece a poda em outra linha e pede novo consentimento.
- A oferta usa o handle original retido da mutação, associado ao recibo, SID, escopo físico e carimbo confirmados. Reabertura, recriação, novo filho, novo valor ou expiração invalidam a prova. A sessão de revisão retém até oito handles por até 15 minutos. O encerramento libera os handles. A operação preserva os ancestrais.
- A recuperação da poda devolve a chave vazia. Depois da restauração verificada, o diário atualiza a guarda do recibo anterior sob a mesma exclusão mútua. A recuperação do valor continua separada, exige KTM e recusa sobrescrita. Uma interrupção entre a publicação e a atualização do diário conserva a guarda anterior. Valores avulsos e ARP órfã continuam exigindo KTM. [Prova em sessão](../src/WinCoreManager/Services/Uninstaller/RegistryPruneCheckpoints.cs) · [Execução e diário](../src/WinCoreManager/Services/Uninstaller/SelectiveResidueExecution.cs)

## Antes e depois

| Cenário | HEAD aprovado | Complementação |
| --- | --- | --- |
| Protocolo privado e comando exclusivo | Classe observada como protegida | Classe elegível com prova completa. Remoção e recuperação em HKCU com leitura real de referências e visões |
| Protocolo compartilhado, escolha do usuário, versão ativa ou leitura parcial | Protegido | Controle negativo preserva o protocolo. Referência criada após o backup também impede publicação |
| Árvore dedicada com sete chaves, folha vazia e valores tipados | Raiz fora da seleção | Remoção e recuperação integral. Topologia, valor padrão binário, DWORD, MULTI_SZ e descritores conferidos |
| Árvore com conteúdo alheio | Apenas componentes já comprovados | Descendentes exclusivos continuam selecionáveis. Alteração após o backup e recriação no destino preservadas |
| Remoção avulsa do último valor | Chave vazia fica sem etapa de poda | A chave sobrevive ao primeiro consentimento. O novo consentimento remove a chave e permite recuperar, em ordem, a chave e o valor |
| Rótulo de integridade no Registro | A leitura de proprietário, grupo e DACL omite o rótulo | Uma ACL de sistema detectável impede remover a árvore ou oferecer a poda. A seleção e recuperação avulsas do valor continuam disponíveis |
| I05, pistas do perfil | Evidência de usuário sem autoridade administrativa | Fixture apresenta protocolo físico de máquina e metadados de usuário compatíveis. A política veta a mutação sem prova administrativa |

Referências antes e depois em `before/approved-baseline.trx`, `candidato-final/after/completion-directed.trx` e no ensaio de protocolo com `WINCORE_COMPLETION_NATIVE_REFERENCES=1`. O controle usa somente nomes aleatórios e dados descartáveis.

## Validação do candidato

Os resultados finais ficam no subdiretório `candidato-final` das evidências. A reprodução de partida fica em `before`. O ciclo nativo de protocolo com investigação, remoção e recuperação levou 9,45 s no host de laboratório.

| Verificação | Resultado |
| --- | --- |
| Antes, três reproduções no HEAD aprovado | 3 aprovados, 0 falhas e 0 ignorados. O arquivo `before/RegistryCompletionBaseline.cs` registra as expectativas anteriores |
| Dirigidos, incluindo 13A, 13B, 13C, propriedade e Registro | 196 aprovados, 0 falhas e 3 ignorados. `after/completion-directed.trx` |
| Protocolo HKCU com leitor real e binário candidato | 1 aprovado, 0 falhas e 0 ignorados. `after/protocol-native-candidate.trx` |
| Regressão WinCoreManager.Tests serial | 3.557 aprovados, 0 falhas e 6 ignorados. `after/full-candidate.trx` |
| C: e D: NTFS | 14 aprovados, 0 falhas e 0 ignorados. `after/cross-volume.trx` |
| NebulaFeaturesHarness.Tests | 54 aprovados, 0 falhas e 0 ignorados. `nebula-final.trx` |
| Builds Release independentes | Solução, VisualHarness, PortableReleaseVerifier e Nebula. Cada build com `-warnaserror --no-incremental`, zero avisos e zero erros. `build-timeline.log` e `build-final-*.log` |
| Portátil de laboratório | Procedência UnsignedCandidate conferida no commit dos binários. ZIP com 316 entradas, manifesto com 311 e verificação interna exit 0. `provenance.log` e `smoke-final.log` |
| Smoke PT-BR e EN-US | Navegação localizada, SQLite `quick_check` íntegro antes e depois do fechamento, exit 0 e zero processos residuais. `smoke-final.log` |
| Graphify | Atualização incremental com 20.872 nós, 67.914 arestas e 566 comunidades. Aviso preexistente em MemoryBenchmark.cs. `graphify-update.log` e `graphify-query-final.log` |

O candidato revisado aprovou os 19 casos da complementação. O primeiro candidato local teve uma falha transitória ao excluir um arquivo temporário da fixture do diário de inicialização. A mesma classe aprovou os 16 casos na reexecução isolada. O caso também passou na suíte integral do candidato final. O resultado original e a reexecução ficam em `after/full-candidate.trx` e `after/startup-journal-retry.trx` na raiz das evidências.

A sonda de KTM de leitura observou 0 em HKCU e em HKLM. A mutação nativa de protocolo, árvore e poda foi exercitada somente em HKCU. Os cenários 6801 e perda de KTM foram exercitados por injeção. A suíte serial usou TEMP padrão para preservar a referência de WinGet. Os testes de volume apontaram para fixtures em C: e D:. Os grupos nominais de Registro, privilégios, recuperação, descarte, concorrência e WPF/localização estão em `candidato-final/validation-summary.json`.

### Testes ignorados

| Teste | Condição e controle complementar |
| --- | --- |
| `ResidueQuarantineTests.PastaComProvaPodeUsarVolumeDeOrigemERestaurarFluxosEPermissoes` | Cross-volume integration requires TEMP and WINCORE_QUARANTINE_SECOND_VOLUME on distinct local NTFS volumes. Rodada C: e D: aprovou 1. |
| `Rc27SelectiveExecutionTests.Stage07C_DoesNotTraverseSymbolicLink` | Windows requires an elevated token or Developer Mode to create this fixture. |
| `ResidueQuarantineTests.ArquivoEmOutroVolumeUsaQuarentenaNaOrigemERestauraBytesAposReabrir` | Cross-volume integration requires TEMP and WINCORE_QUARANTINE_SECOND_VOLUME on distinct local NTFS volumes. Rodada C: e D: aprovou 1. |
| `Rc27SelectiveExecutionTests.Stage07C_MachineAcrossVolumes` | Requires separate local NTFS volumes for the source and the journal. Rodada C: e D: aprovou 9. |
| `ResidueQuarantineTests.PastaEmOutroVolumePermaneceNaOrigem` | Cross-volume integration requires TEMP and WINCORE_QUARANTINE_SECOND_VOLUME on distinct local NTFS volumes. Rodada C: e D: aprovou 1. |
| `Rc27SelectiveExecutionTests.Stage13A_ElevatedProgramDataDirectoryRoundTripWithoutJournalTrustOverride` | Requires an elevated opt-in laboratory session with disposable ProgramData and Program Files fixtures. |

A rodada dirigida registrou três dos mesmos itens. ProgramData elevado, link simbólico nativo e a matriz entre volumes aparecem também em `after/completion-directed.trx`.

### SHA-256

Portátil em `D:\Testes\WinCoreManager-Evidence\post-rc26\13c-complementacao\candidato-final\package\WinCoreManager-1.0.0-rc.26-win-x64-portable.zip`.

| Arquivo | SHA-256 |
| --- | --- |
| WinCoreManager.exe | `52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E` |
| WinCoreManager.dll | `98F60CD7F1C7AFA36DC5AA1CFC4E5A2D48D727BA92252D3226EB72E25B98A2FA` |
| WinCoreManager-1.0.0-rc.26-win-x64-portable.zip | `BFCFAAD9A5E22B550BCF7AA1C13B255DD4795A56ADE39AC805E795E08F546654` |

O checkout descartável do candidato foi removido. A conferência encontrou zero chaves com os prefixos das fixtures e zero processos residuais do laboratório. A política automática bloqueou a exclusão recursiva do diretório temporário `D:\Testes\Temp\WinCoreManager\13c-complementacao-159d451`, que permaneceu no disco. A conferência está em `candidato-final/cleanup-final.log`.

## Matriz dos 17 achados

| Achado | Situação |
| --- | --- |
| E11-A01 | Implementado na 13A. Qualificação elevada real em ProgramData pendente |
| E11-A02 | Implementado na 13B. Prova depois de RegRenameKey, fases, recuperação e exigência de KTM mantidas |
| E11-M01 | Implementado na 13B. Estados e contagens por membro preservados |
| E11-M02 | Três fluxos implementados e validados no escopo descrito. Aceite parcial para SACL de auditoria. HKLM elevado e demais limites abaixo |
| E11-M03 | Implementado na 13C. Investigação focalizada, cancelamento e revalidação preservados |
| E11-B01 | Reconciliação e retenção da única cópia implementadas na 13B |
| E11-B02 | Controles de fases, nome antigo, alteração após rename e retomada preservados |
| E11-B03 | Acessibilidade por item e virtualização de grupos preservadas |
| E11-B04 | Proteção a backups pessoais e consentimento para cópia exclusiva preservados |
| E11-B05 | Descarte explícito com contagem de recuperação preservado |
| E11-I01 | KTM tratado por fase. Estado ambiental observado na sonda. Causa do 6801 ambiental permanece indeterminada |
| E11-I02 | Motivos de recusa e controles de orçamento preservados. Causa histórica continua indeterminada |
| E11-I03 | Regressão WinGet/ConPTY pela suíte. Histórico mantido |
| E11-I04 | Retenção de identidade e guardas de reinstalação preservadas |
| E11-I05 | Pista de perfil não autoriza máquina. Prova administrativa de membros e controle negativo de protocolo |
| E11-I06 | Série serial e controles de concorrência preservados |
| E11-I07 | Testes de produto no checkout dos binários e builds independentes |

## Limites e aceite

As estruturas de protocolo que exigem handlers COM, formas adicionais de associação ou visões físicas divergentes ficam preservadas. O escopo de referências cobre mecanismos registrados no Windows. Vínculos privados embutidos em binários de terceiros ficam fora dessa prova. A alteração simultânea de um registro externo entre a última verificação e o commit permanece uma janela do Windows entre hives. A transação isola a mutação da própria estrutura alvo.

A restauração transacionada cobre proprietário, grupo e DACL. O Windows recusou a leitura de SACL com token padrão (0x80070005) e recusou criar um canário de SACL de auditoria (1314). O rótulo de integridade em uma fixture acrescentou uma ACL de sistema que a projeção permitiu detectar. `RegQueryInfoKeyW` ainda retornou o tamanho antigo. A detecção e a restauração de SACL composta somente por entradas de auditoria permanecem sem qualificação. O estacionamento de folhas preserva o objeto original e continua disponível na rota da 13B quando KTM falha. Em uma fixture HKCU, `RegRenameKey` retornou 1 sobre o handle transacionado com acesso integral e preservou a origem. A chamada direta retornou 0 e moveu a árvore, sem o isolamento necessário para reaplicar o manifesto sob concorrência. A rota integral requer KTM funcional. [Acesso à SACL](https://learn.microsoft.com/en-us/windows/win32/secauthz/sacl-access-right) · `security-descriptor-readonly.log` · `descriptor-length.log` · `transacted-rename.log`.

A poda depende da prova da folha e do valor remanescente antes da remoção. Alterações anteriores que invalidem a prova do snapshot preservam a chave. A continuidade pelo handle termina com a sessão. O consentimento combinado continua disponível enquanto a chave inteira puder ser comprovada.

O candidato pode seguir para revalidação independente do escopo comprovado após aprovação do proprietário. A homologação nativa segue o roteiro próprio de ProgramData, HKLM e privilégios, além da confirmação em instalações descartáveis de vMix e Streamlabs.
