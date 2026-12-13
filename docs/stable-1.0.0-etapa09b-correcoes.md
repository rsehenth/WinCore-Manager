# WinCore Manager 1.0.0 Stable · Etapa 09B · Correção dos achados da revisão técnica

Correção direcionada dos achados da [Etapa 09](stable-1.0.0-etapa09-revisao-tecnica.md), sem nova auditoria geral.

- Branch `feature/stable-1.0.0`, worktree `D:\Testes\Worktrees\WinCoreManager\stable-1.0.0`.
- Base `1930a1e` (relatório da Etapa 09).
- Correções em `dd76891`. Depois, a decisão do proprietário reverteu B-02 em `53a73c114b4af7666c01685d5fd2903f40975cbd`, que é o commit dos binários definitivos. O relatório vem em commit posterior.
- Evidências finais em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa09b-final`. A pasta `etapa09b` guarda a rodada intermediária de `dd76891` e seus candidatos, agora substituídos.

## Resumo

Os três achados Médios e os achados Baixos B-01 e B-03 a B-06 foram corrigidos e cobertos por testes. B-02 foi implementado e depois revertido por decisão do proprietário, que priorizou a segurança do atualizador instalado. O app voltou a elevar diretamente o EXE autenticado e fixado, sem reabertura automática. O roteiro descartável passou a cobrir os oito cenários pedidos e registra cada um como PASS, FAIL ou NOT-RUN. **Nenhum cenário do ciclo instalado foi executado nesta etapa**: o roteiro recusa este host, não há VM autorizada e a branch não foi enviada ao CI. A distribuição instalada continua sem validação real, e esse ciclo segue como condição obrigatória de publicação.

O protocolo de instância única não foi alterado. As falhas não reproduzidas da Etapa 08 continuam arquivadas como I-01, sem declaração de correção.

## Achados e correções

| Achado | Correção | Teste | Resultado |
| --- | --- | --- | --- |
| **M-01** Reparo e desinstalação bloqueados sem `Deployment\Path` | `DestinationError` aceita o registro do Inno somente com o marcador `WinCoreManager.installed`, criado pelo instalador Stable numa pasta só gravável por administrador. Vale para reparo, atualização e desinstalação. As validações de Program Files, nome, `SafeTree` e divergência entre os dois registros foram mantidas. A desinstalação grava `WinCoreManager.installing` no início (`usUninstall`), e o app recusa abrir uma pasta parcialmente removida. O Inno 7.1.1 documenta que `[UninstallDelete]` é o último passo, então uma interrupção preserva o marcador que serve de prova. | `StableEtapa09bTests.Repair_and_uninstall_accept_only_independent_proof_when_the_deployment_path_is_missing`; compilação ISCC 7.1.1; cenários `legacy-registration-refused-then-proof-restores`, `interrupted-uninstall-repaired` e `uninstall-without-deployment-path` do roteiro | Teste e compilação aprovados. Cenários reais **não executados** |
| **M-02** Pedido de elevação repetido e inútil com Administrator Protection | Detecção pela política `TypeOfAdminApprovalMode = 2` e, como reserva, pelo código de saída 3 do processo elevado quando o SID da conta difere. Na abertura manual, a preferência é desativada para a conta e um aviso localizado é exibido uma única vez, sem UAC. Em Configurações, a opção pode ser desligada, nunca ligada, e há um texto explicativo. As verificações de SID, PID, sessão, imagem e prova do pipe não mudaram. | `AdministratorRestartTests.Only_the_startup_handoff_reports_an_elevation_into_another_account` (3 casos); `AdministratorStartupPreferenceTests.Administrator_protection_turns_the_preference_off_once_and_never_back_on`; roteiro interativo `AdministratorProtection` | 27/27 aprovados. Cenário real em VM com Administrator Protection **não executado** |
| **M-03** Registro inconclusivo sem teste de ponta a ponta | Testes novos sobre uma entrada HKCU real que vira `Inconclusive/PlausibleRegistry` quando a pasta da instalação desaparece antes da revisão | `StableRegistryInconclusiveTests`: consentimento individual e recusa, mudança entre seleção e execução, KTM indisponível e KTM disponível com backup e restauração | 3 aprovados. O caso com KTM disponível é **ignorado neste host**, porque o HKCU retorna 6801. Ele roda onde houver KTM, como no CI |
| **B-01** Restrição de DLL fora dos trabalhadores elevados | `SetDefaultDllDirectories` é chamado no início de `OnStartup` em toda cópia instalada, antes de qualquer modo | `Installed_copies_restrict_dll_search_before_every_worker_mode` | Aprovado |
| **B-02** Atualização instalada sem reabertura | **Revertida por decisão do proprietário.** Foi restaurado o mecanismo anterior: o EXE autenticado por ECDSA P-256, digest e manifesto, e mantido fixado contra alteração, é elevado diretamente com `runas` e os argumentos `/WINCOREUPDATE /NORESTART /LANG=…`. O app fecha depois de entregar o Setup elevado e não é reaberto automaticamente. Foram removidos o início sem elevação, o evento `Local\WinCoreManager.UpdateSetup.<id>`, a espera por esse evento, `ExecAsOriginalUser` e o texto sobre reabertura. O único acréscimo é um ponto de injeção de teste para observar o pedido de elevação. | `DualDistributionTests.Installed_update_elevates_the_pinned_verified_installer_and_a_refused_uac_keeps_the_app_and_data` (aceite e recusa); `StableEtapa09bTests.Installed_update_keeps_the_direct_elevation_of_the_pinned_installer_and_no_automatic_reopening`; os quatro testes de adulteração existentes; cenários `update-with-application-arguments` e interativo `UpdateViaUac` | Testes aprovados. UAC real **não executado** |
| **B-03** Mensagem enganosa com instalação Inno antiga | Mensagem própria `LegacyInstallation` nos três idiomas, citando a pasta e pedindo a desinstalação. A desinstalação sem prova usa `UnverifiedInstallation` | Mesmo teste de M-01; cenário `legacy-registration-refused-then-proof-restores` | Teste aprovado; cenário **não executado** |
| **B-04** Proteção do layout espanhol presa à 1.0.0 | Qualquer versão rejeita pastas `es/` e `es-ES/`; toda versão Stable exige o satélite na raiz | Empacotamento dos candidatos | Aprovado: satélite na raiz e nenhuma pasta `es/` |
| **B-05** Teste de progresso sem limite de latência | O teste volta a medir a latência: o trecho de 12% deve chegar em menos de 2 s após a linha de estágio do mesmo processo. A abertura do processo não entra na medida | `Pipe_por_blocos_emite_progresso_com_CR_fragmentado_sem_esperar_proximo_tick` | Aprovado |
| **B-06** Tempo limite do CI | O job passa a ter 60 min, e o ciclo instalado ganha uma etapa própria de 25 min | Revisão do workflow | Só será medido na primeira execução do CI |

### Decisão do proprietário sobre B-02

Uma primeira versão deixava o próprio Inno elevar o Setup, para reabrir o app com o token original. Isso trocava a elevação do EXE verificado e fixado por uma cópia extraída no TEMP do usuário antes do UAC. O proprietário preferiu a segurança e pediu para reverter só essa parte.

Os testes do mecanismo restaurado conferem quatro pontos:

- O pedido usa `runas` sobre o arquivo em `Updates`.
- Enquanto o UAC está aberto, o arquivo não pode ser regravado, apagado nem renomeado, e o conteúdo é o do EXE assinado.
- Com o UAC recusado, o app continua aberto (`Canceled`, sem fechar), a cópia preparada é apagada e as configurações, o histórico e o marcador da instalação ficam intactos.
- Com o UAC aceito, o app fecha uma vez e a cópia fica para o Setup.

Os quatro testes de adulteração do EXE, do manifesto e das duas assinaturas continuam aprovados. Depois da atualização, o usuário reabre o WinCore Manager pelo menu Iniciar.

## Ciclo real do instalador

Todos os cenários seguem com execução pendente. Nada foi declarado aprovado sem execução real.

| Cenário pedido | Onde roda | Como |
| --- | --- | --- |
| Abertura real do aplicativo instalado | CI ou VM com desktop interativo | `installed-app-opens-as-standard-user`: conta padrão efêmera, janela principal, dono do processo, trava retida, encerramento com código 0, sem processos residuais, SQLite `ok` e `user_version=1`. Sem desktop interativo, o cenário fica como NOT-RUN |
| Atualização pelo próprio app, com UAC | VM interativa | `Test-WinCoreInstallerInteractive.ps1 -Scenario UpdateViaUac`, com `-Consent Refuse` e com `-Consent Approve`. O roteiro eleva o EXE com `runas` e os argumentos do app. Com a recusa, o app deve continuar aberto. Com o aceite, o operador conclui o assistente e o roteiro confere que o Setup terminou com código 0, que o app não foi reaberto e que as configurações do perfil não mudaram; em seguida, o app é reaberto manualmente. No CI, `update-with-application-arguments` executa a mesma linha de comando em modo silencioso e confere que o app não é reaberto |
| Interrupção real da instalação e da desinstalação | CI ou VM | `interrupted-install-repaired` e `interrupted-uninstall-repaired` encerram os processos do Setup e do desinstalador durante a cópia ou a remoção, conferem que o app recusa abrir e reparam a instalação. Queda de energia é manual na VM: reiniciar durante a cópia e reexecutar o Setup |
| Desinstalação com o aplicativo aberto | CI ou VM com desktop | `open-app-blocks-setup-and-uninstall` usa o aplicativo real aberto por conta padrão |
| Tentativa de downgrade | CI ou VM | O CI compila um instalador `0.9.0` com o mesmo payload. `downgrade-refused` confere a recusa, a mensagem no log e a instalação intacta |
| Administrator Protection | VM com `TypeOfAdminApprovalMode=2` | `Test-WinCoreInstallerInteractive.ps1 -Scenario AdministratorProtection`: aviso único sem UAC, preferência removida, segunda abertura sem aviso e opção desabilitada com explicação |
| Segundo perfil carregado | CI ou VM | `second-loaded-profile-startup-cleanup`: hive de uma segunda conta carregado e limpeza do valor instalado nos dois perfis, preservando a entrada portátil |
| Os dois testes elevados pendentes | CI ou VM elevada | Etapa "Run the two elevated laboratory tests", que falha se o TRX não registrar os dois testes como executados e aprovados |

O roteiro passou no parser do PowerShell 5.1 e recusou este host antes de qualquer ação, tanto na versão automática quanto na interativa. O resultado fica em `scenarios.json`. O CI publica esse arquivo com os logs do Inno.

Ordem recomendada na VM:

1. Restaurar o snapshot limpo e executar `Test-WinCoreInstaller.ps1 -DisposableWindows` com `-DowngradeInstaller`.
2. Restaurar o snapshot, instalar o candidato e executar `UpdateViaUac` com `-Consent Refuse` e depois com `-Consent Approve`.
3. Restaurar o snapshot, ativar o Administrator Protection, reiniciar, instalar e executar `AdministratorProtection`.
4. Reiniciar a VM durante uma cópia do Setup e reexecutar o mesmo instalador.
5. Em sessão elevada, executar os dois testes com `WINCORE_STAGE13A_ELEVATED_FIXTURES=1`.

## Validação

Rodada final sobre `53a73c1`. Evidências em `etapa09b-final`.

| Verificação | Resultado | Evidência |
| --- | --- | --- |
| Regressão direcionada | 646 casos: 623 aprovados, nenhuma falha e 23 ignorados. Dos ignorados, 20 exigem KTM no HKCU (6801 neste host), 2 exigem elevação ou Modo de Desenvolvedor e 1 exige o segundo volume. Classes incluídas: seleção de resíduos, revisão Stable, preferência e reinício de administrador, distribuição dupla, atualizador, progresso, Configurações e instância única, localização, idioma inicial e inicialização | `regressao-direcionada.trx` e `regressao-direcionada.log` |
| Atualizador instalado | 12 de 12 em `DualDistributionTests` e `StableEtapa09bTests`. Cobrem elevação direta do arquivo fixado, conteúdo assinado, recusa do UAC com o app aberto e a cópia apagada, aceite com um único fechamento, preservação de configurações, histórico e marcador, os quatro casos de adulteração e o cancelamento antes da confirmação | `regressao-direcionada.trx` |
| Demais testes do 09B | M-02: 27 de 27 nas classes de administrador. M-03: 3 aprovados e 1 ignorado por falta de KTM. Progresso e DLL aprovados | `regressao-direcionada.trx` |
| Quatro builds Release com `-warnaserror --no-incremental` | Solução, Nebula, verificador e VisualHarness aprovados, com zero avisos e zero erros | `build-exits.txt` e `build-*.log` |
| Nebula | 54 de 54 aprovados | `nebula.trx` |
| Recuperação portátil | 13 de 13 cenários sobre o ZIP candidato | `recovery.log` |
| Smoke do ZIP em PT-BR, EN-US e ES | 3 de 3: navegação, persistência de idioma, saída com código 0, nenhum processo residual, SQLite `ok` e `user_version=1` | `smoke.log` |
| Procedência e integridade | `UnsignedCandidate` verificado para 1.0.0. Manifesto ligado a `53a73c1`, sem `-dirty`. Nenhuma API de renomeação de chave nos 286 binários. Satélite espanhol na raiz e nenhuma pasta `es/` | `empacotamento.log` |
| Paridade do instalador | A recompilação a partir do ZIP gerou EXE idêntico. Como antes, foi restaurada a pasta vazia `runtimes\win-x64\native` | `paridade-instalador.log` |
| Script do instalador | Compila no ISCC 7.1.1. Uma cópia com Pascal propositalmente inválido foi rejeitada com código 2, o que confirma que a compilação valida o código | Compilação local |
| Roteiros descartáveis | Passaram no parser do PowerShell 5.1, sem caracteres não ASCII, e recusaram este host antes de qualquer ação | Execução local |
| KTM no HKCU | `RegOpenKeyTransactedW` retornou 6801 durante toda a sessão | Testes ignorados |
| Graphify | 21.937 nós, 70.784 arestas e 596 comunidades | `graphify.log` |

## Candidatos

Diretório `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa09b-final\candidatos`. Os candidatos saíram de um checkout limpo de `53a73c114b4af7666c01685d5fd2903f40975cbd` e não têm assinatura de produção. Os hashes conferem com `SHA256SUMS.txt`, cujo próprio SHA-256 é `e090810ed1a865247aae2aa1002782644abec4278f3dab65734bced2d1fb46f5`.

| Arquivo | Bytes | SHA-256 |
| --- | --- | --- |
| `WinCoreManager-1.0.0-win-x64-setup.exe` | 58.756.641 | `348760b26445a1f890e507a87b3799c3f85906c728be0f701717e76815248fe7` |
| `WinCoreManager-1.0.0-win-x64-portable.zip` | 88.192.157 | `bff906f22186f9667065cbdd11b9a40bb8b795bbe8b5ee4d1458c684db042551` |
| `WinCoreManager-1.0.0-source.zip` | 12.386.812 | `fb515d6e5c9acf793cc08fa221801dfabf7db4f79abe1fc3e6ac27a1483a3a03` |
| `WinCoreManager-1.0.0-win-x64-distribution.txt` | 396 | `cebad382022885c4425cd84ce96c95f59dfdd29041b10c0a87dbea1cb1bf43b9` |

Estes são os candidatos para a Etapa 10. Os de `dd76891`, guardados em `etapa09b\candidatos`, e os da Etapa 08 foram substituídos e ficam apenas como evidência.

## Pendências reais

1. Executar o ciclo instalado no CI e numa VM autorizada, incluindo UAC real, Administrator Protection e queda de energia. Esta é a condição de publicação.
2. Executar com KTM disponível no HKCU `StableRegistryInconclusive_WithKtmRemovesBacksUpAndRestoresAfterConsent` e os demais `[HkcuKtmFact]`. Neste host o resultado foi 6801.
3. Medir a duração real do CI e ajustar os limites, se necessário.
4. Ciclo físico do AudioRouter, que vem da Etapa 01.

Próxima atividade, após autorização do proprietário: Etapa 10, a homologação manual pelo proprietário.
