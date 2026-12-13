# WinCore Manager 1.0.0 Stable · Etapa 09B · Correção dos achados da revisão técnica

Correção direcionada dos achados da [Etapa 09](stable-1.0.0-etapa09-revisao-tecnica.md), sem nova auditoria geral.

- Branch `feature/stable-1.0.0`, worktree `D:\Testes\Worktrees\WinCoreManager\stable-1.0.0`.
- Base `1930a1e` (relatório da Etapa 09). Correções em `dd7689149b159dd6d2e754f93b0d6b7d89db136b`, que também é o commit dos binários. O relatório vem em commit posterior.
- Evidências em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa09b`.

## Resumo

Os três achados Médios e os seis Baixos foram corrigidos e cobertos por testes. O roteiro descartável passou a cobrir os oito cenários pedidos e registra cada um como PASS, FAIL ou NOT-RUN. **Nenhum cenário do ciclo instalado foi executado nesta etapa**: o roteiro recusa este host, não há VM autorizada e a branch não foi enviada ao CI. A distribuição instalada continua sem validação real, e esse ciclo segue como condição obrigatória de publicação.

O protocolo de instância única não foi alterado. As falhas não reproduzidas da Etapa 08 continuam arquivadas como I-01, sem declaração de correção.

## Achados e correções

| Achado | Correção | Teste | Resultado |
| --- | --- | --- | --- |
| **M-01** Reparo e desinstalação bloqueados sem `Deployment\Path` | `DestinationError` aceita o registro do Inno somente com o marcador `WinCoreManager.installed`, criado pelo instalador Stable numa pasta só gravável por administrador. Vale para reparo, atualização e desinstalação. As validações de Program Files, nome, `SafeTree` e divergência entre os dois registros foram mantidas. A desinstalação grava `WinCoreManager.installing` no início (`usUninstall`), e o app recusa abrir uma pasta parcialmente removida. O Inno 7.1.1 documenta que `[UninstallDelete]` é o último passo, então uma interrupção preserva o marcador que serve de prova. | `StableEtapa09bTests.Repair_and_uninstall_accept_only_independent_proof_when_the_deployment_path_is_missing`; compilação ISCC 7.1.1; cenários `legacy-registration-refused-then-proof-restores`, `interrupted-uninstall-repaired` e `uninstall-without-deployment-path` do roteiro | Teste e compilação aprovados. Cenários reais **não executados** |
| **M-02** Pedido de elevação repetido e inútil com Administrator Protection | Detecção pela política `TypeOfAdminApprovalMode = 2` e, como reserva, pelo código de saída 3 do processo elevado quando o SID da conta difere. Na abertura manual, a preferência é desativada para a conta e um aviso localizado é exibido uma única vez, sem UAC. Em Configurações, a opção pode ser desligada, nunca ligada, e há um texto explicativo. As verificações de SID, PID, sessão, imagem e prova do pipe não mudaram. | `AdministratorRestartTests.Only_the_startup_handoff_reports_an_elevation_into_another_account` (3 casos); `AdministratorStartupPreferenceTests.Administrator_protection_turns_the_preference_off_once_and_never_back_on`; roteiro interativo `AdministratorProtection` | 27/27 aprovados. Cenário real em VM com Administrator Protection **não executado** |
| **M-03** Registro inconclusivo sem teste de ponta a ponta | Testes novos sobre uma entrada HKCU real que vira `Inconclusive/PlausibleRegistry` quando a pasta da instalação desaparece antes da revisão | `StableRegistryInconclusiveTests`: consentimento individual e recusa, mudança entre seleção e execução, KTM indisponível e KTM disponível com backup e restauração | 3 aprovados. O caso com KTM disponível é **ignorado neste host**, porque o HKCU retorna 6801. Ele roda onde houver KTM, como no CI |
| **B-01** Restrição de DLL fora dos trabalhadores elevados | `SetDefaultDllDirectories` é chamado no início de `OnStartup` em toda cópia instalada, antes de qualquer modo | `Installed_copies_restrict_dll_search_before_every_worker_mode` | Aprovado |
| **B-02** Atualização instalada sem reabertura | O app inicia o Setup sem `runas`, com `/SILENT`, e o próprio Inno pede elevação. O app só fecha depois que o Setup elevado cria o evento `Local\WinCoreManager.UpdateSetup.<id>`. Se o UAC for recusado, o Setup termina antes e o app continua aberto. Ao final, `ExecAsOriginalUser` reabre o app com o token original. Se esse token for privilegiado, `--setup-finish` encerra sem interface. | `Installed_update_waits_for_elevated_setup_and_stays_open_when_setup_ends_first`, `Setup_signal_is_detected_only_while_setup_holds_it`, `Installed_update_starts_setup_without_elevation_and_with_a_matching_signal_id`; cenários `update-with-application-arguments` e interativo `UpdateViaUac` | Testes aprovados. UAC real **não executado** |
| **B-03** Mensagem enganosa com instalação Inno antiga | Mensagem própria `LegacyInstallation` nos três idiomas, citando a pasta e pedindo a desinstalação. A desinstalação sem prova usa `UnverifiedInstallation` | Mesmo teste de M-01; cenário `legacy-registration-refused-then-proof-restores` | Teste aprovado; cenário **não executado** |
| **B-04** Proteção do layout espanhol presa à 1.0.0 | Qualquer versão rejeita pastas `es/` e `es-ES/`; toda versão Stable exige o satélite na raiz | Empacotamento dos candidatos | Aprovado: satélite na raiz e nenhuma pasta `es/` |
| **B-05** Teste de progresso sem limite de latência | O teste volta a medir a latência: o trecho de 12% deve chegar em menos de 2 s após a linha de estágio do mesmo processo. A abertura do processo não entra na medida | `Pipe_por_blocos_emite_progresso_com_CR_fragmentado_sem_esperar_proximo_tick` | Aprovado |
| **B-06** Tempo limite do CI | O job passa a ter 60 min, e o ciclo instalado ganha uma etapa própria de 25 min | Revisão do workflow | Só será medido na primeira execução do CI |

### Decisão de segurança em B-02

Antes, o app elevava diretamente o EXE fixado e verificado. Com o Setup já elevado desde o início, o Inno não consegue reabrir o app com credenciais não elevadas: `runasoriginaluser` e `ExecAsOriginalUser` não têm efeito nesse caso, conforme a documentação da versão 7.1.1. Agora o app inicia o Setup verificado sem elevação, e quem eleva é o próprio Inno, a partir da cópia que extrai no TEMP do usuário. É o mesmo modelo da instalação manual pelo EXE.

Isso tem um custo. Durante a elevação, um processo malicioso da mesma conta teria uma janela para trocar o binário temporário. Esse ataque já é possível na instalação manual. A Microsoft não trata o UAC tradicional como fronteira de segurança, mas o Administrator Protection pretende ser uma. A alternativa é manter `runas` sem reabertura automática. **Essa decisão cabe ao proprietário antes da publicação.** A verificação ECDSA, o digest e o manifesto continuam iguais, e o EXE permanece fixado até o Setup sinalizar a elevação.

## Ciclo real do instalador

Todos os cenários seguem com execução pendente. Nada foi declarado aprovado sem execução real.

| Cenário pedido | Onde roda | Como |
| --- | --- | --- |
| Abertura real do aplicativo instalado | CI ou VM com desktop interativo | `installed-app-opens-as-standard-user`: conta padrão efêmera, janela principal, dono do processo, trava retida, encerramento com código 0, sem processos residuais, SQLite `ok` e `user_version=1`. Sem desktop interativo, o cenário fica como NOT-RUN |
| Atualização pelo próprio app, com UAC | VM interativa | `Test-WinCoreInstallerInteractive.ps1 -Scenario UpdateViaUac`, com `-Consent Approve` e com `-Consent Refuse`. No CI, `update-with-application-arguments` cobre a mesma linha de comando e confirma que a reabertura por um Setup elevado não mantém nenhum processo ativo |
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

| Verificação | Resultado | Evidência |
| --- | --- | --- |
| Regressão direcionada | 646 casos: 623 aprovados, nenhuma falha e 23 ignorados. Dos ignorados, 20 exigem KTM no HKCU (6801 neste host), 2 exigem elevação ou Modo de Desenvolvedor e 1 exige o segundo volume. Classes incluídas: seleção de resíduos, revisão Stable, preferência e reinício de administrador, distribuição dupla, atualizador, progresso, Configurações e instância única, localização, idioma inicial e inicialização | `regressao-direcionada.trx` e `regressao-direcionada.log` |
| Testes novos | M-02: 27/27 nas classes de administrador. 09B, distribuição dupla e progresso: 13/13. M-03: 3 aprovados e 1 ignorado por KTM | `regressao-direcionada.trx` |
| Quatro builds Release com `-warnaserror --no-incremental` | Solução, Nebula, verificador e VisualHarness aprovados, com zero avisos e zero erros | `build-exits.txt` e `build-*.log` |
| Nebula | 54 de 54 aprovados | `nebula.trx` |
| Recuperação portátil | 13 de 13 cenários sobre o ZIP candidato | `recovery.log` |
| Smoke do ZIP em PT-BR, EN-US e ES | 3 de 3: navegação, persistência de idioma, saída com código 0, nenhum processo residual, SQLite `ok` e `user_version=1` | `smoke.log` |
| Procedência e integridade | `UnsignedCandidate` verificado para 1.0.0. Manifesto ligado a `dd76891`, sem `-dirty`. Nenhuma API de renomeação de chave nos 286 binários. Satélite espanhol na raiz e nenhuma pasta `es/` | `empacotamento.log` |
| Paridade do instalador | A recompilação a partir do ZIP gerou EXE idêntico. Como na Etapa 08, foi restaurada a pasta vazia `runtimes\win-x64\native` deixada pela remoção do carregador WebView2 duplicado | `paridade-instalador.log` |
| Script do instalador | Compila no ISCC 7.1.1 fixado | Compilação local |
| Roteiros descartáveis | Passaram no parser do PowerShell 5.1 e recusaram este host antes de qualquer ação | Execução local |
| KTM no HKCU | `RegOpenKeyTransactedW` retornou 6801 durante toda a sessão | `regressao-direcionada.log` |
| Graphify | 21.935 nós, 70.787 arestas e 630 comunidades | `graphify.log` |

## Candidatos

Diretório `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa09b\candidatos`. Os candidatos saíram de um checkout limpo de `dd7689149b159dd6d2e754f93b0d6b7d89db136b` e não têm assinatura de produção. Os hashes conferem com `SHA256SUMS.txt`, cujo próprio SHA-256 é `9cc1685b4348aad8f77298320f2ec76ec2bf26224194b4362513c91f548b3293`.

| Arquivo | Bytes | SHA-256 |
| --- | --- | --- |
| `WinCoreManager-1.0.0-win-x64-setup.exe` | 58.758.985 | `c1000ff9b56daa72e0bb268cccddd98c36b113834b25a39eaeb1b6ee1f1d6db4` |
| `WinCoreManager-1.0.0-win-x64-portable.zip` | 88.192.545 | `1891e5dd4dc348164f06e57f698290674bea2e3a291e9a57ace24130fbae6264` |
| `WinCoreManager-1.0.0-source.zip` | 12.381.880 | `29372f8a5f036781afe2a6f71e59594dfcee4b39b636ae279431e8feb974cae3` |
| `WinCoreManager-1.0.0-win-x64-distribution.txt` | 396 | `afd5b4fcb4f8f152b9c24dc5ac40eadb77a317d7d2ccfa194c2571ea89b08092` |

Estes candidatos substituem os da Etapa 08 para a homologação manual. Os anteriores continuam nas evidências da Etapa 08. A verificação de B-04 passou durante o empacotamento.

## Pendências reais

1. Executar o ciclo instalado no CI e numa VM autorizada, incluindo UAC real, Administrator Protection e queda de energia. Esta é a condição de publicação.
2. Decidir o modelo de elevação da atualização instalada (B-02).
3. Executar com KTM disponível no HKCU `StableRegistryInconclusive_WithKtmRemovesBacksUpAndRestoresAfterConsent` e os demais `[HkcuKtmFact]`. Neste host o resultado foi 6801.
4. Medir a duração real do CI e ajustar os limites, se necessário.
5. Ciclo físico do AudioRouter, que vem da Etapa 01.

Próxima atividade, após autorização do proprietário: Etapa 10, a homologação manual pelo proprietário.
