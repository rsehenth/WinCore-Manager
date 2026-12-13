# WinCore Manager 1.0.0 Stable · Etapa 09D · Revisão técnica final direcionada

Última revisão técnica antes da homologação manual do proprietário (Etapa 10). A revisão ficou restrita às alterações finais das Etapas 09B e 09C.

- Branch `feature/stable-1.0.0`, worktree `D:\Testes\Worktrees\WinCoreManager\stable-1.0.0`.
- Base revisada `3dcf49ab9ecd510040b4dcbcc13fe73d2bfb1bb8`, com binários de `ec736c918a1f7962e122a9bf4d4b2b29d8151073`.
- Correção em `f9445717d39ebce9e0a4ab3af5abe71593a3a942`, que é o **novo commit dos binários**. Este relatório vem em commit posterior.
- Evidências em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa09d`.

## Parecer

**Apto para a homologação manual da Etapa 10, mas não para publicação.** A revisão encontrou um defeito Baixo no MenuShowDelay (D-01), que foi corrigido com teste. Não há achado Crítico, Alto ou Médio nas alterações revisadas. A suíte integral teve duas falhas, ambas explicadas pela indisponibilidade de KTM neste host. O produto se comportou de forma segura nos dois casos (I-01). A distribuição instalada continua **sem validação real**. Os bloqueadores de publicação estão listados abaixo e nenhum foi executado nesta etapa.

## Achados

### D-01 · Tipo de Registro não restaurável aceito pelo Aplicar · Defeito · Baixo · Corrigido

- **Arquivos.** [MenuShowDelayService.cs](../src/WinCoreManager/Services/WindowsFeatures/MenuShowDelayService.cs) e [WindowsMenuShowDelayPlatform.cs](../src/WinCoreManager/Services/WindowsFeatures/WindowsMenuShowDelayPlatform.cs).
- **Evidência.** Um `MenuShowDelay` original de tipo `REG_EXPAND_SZ`, `REG_MULTI_SZ`, `REG_BINARY` ou `REG_QWORD` era lido como `Other` e o estado aparecia como inválido. O Aplicar estava habilitado e gravava um backup com tipo `Other`. Na reversão, a plataforma real chamava `SPI_SETMENUSHOWDELAY` e depois lançava `InvalidDataException`, porque só sabe gravar `REG_SZ` e `REG_DWORD`. O usuário recebia a mensagem "não há backup válido", e o tipo original não voltava nunca. O conteúdo de `REG_MULTI_SZ` e `REG_BINARY` também não ficava no backup: o texto gravado era o nome do tipo .NET. A plataforma falsa dos testes aceitava `Other`, por isso nenhum teste da 09C detectou o problema.
- **Impacto.** Baixo. A situação exige um tipo não convencional no valor, e o valor efetivo é restaurado. Mesmo assim, isso violava a garantia de reversão exata de existência, tipo e conteúdo.
- **Correção.** O Aplicar recusa tipos que não podem ser restaurados exatamente antes de qualquer backup ou escrita, com a mensagem localizada `MenuDelay.UnsupportedType`. O cartão desabilita Aplicar nesse estado, e o armazenamento rejeita backups do tipo `Other`.
- **Teste.** `StableEtapa09cTests.A_registry_type_that_cannot_be_restored_exactly_is_never_changed` confere a recusa, que a API não foi chamada, que nada foi salvo, que o botão está desabilitado e que o armazenamento recusa o backup. A nova chave entrou na verificação de tradução nos três idiomas.

### I-01 · Teste de integração dependente de KTM sem marcação · Lacuna de teste · Baixo · Registrado

- `Rc27Stage10IntegrationTests.NativeFixtureFlowsFromInventoryThroughHistoryAndExplicitDiscard` falhou nos casos `Streamlabs` e `vMix`, na suíte e numa reexecução isolada. Isso é determinístico enquanto o HKCU deste host devolve 6801.
- A mensagem do produto foi `SkippedInvalid RegistryKey: Backup verificado em Backups. A chave permanece no lugar. Tente remover quando as transações do Registro (KTM) estiverem disponíveis.` Esse é o comportamento seguro esperado sem KTM: a chave não é removida fora de transação, e o backup fica verificado.
- O mesmo teste passou na suíte da Etapa 08, quando havia KTM. O código do desinstalador e o teste não mudaram desde então: o último commit do teste é `38b0a49`. Na suíte, 21 testes que exigem KTM foram ignorados pelo mesmo motivo.
- O teste não usa a marcação de KTM e por isso falha em vez de ser ignorado. Ele não foi alterado nesta etapa. Uma marcação condicional reduziria a cobertura, e essa decisão fica para depois da publicação. O teste entra na pendência de execução com KTM disponível.

### I-02 · Reconstrução do mesmo commit não é idêntica byte a byte · Informativo

- Dois empacotamentos seguidos de `f944571`, no mesmo checkout limpo, geraram ZIPs com as mesmas 329 entradas. Cinco entradas tiveram conteúdo diferente: `WinCoreManager.dll`, `WinCoreManager.Update.exe`, `Recovery\WinCoreManager.Recover.exe`, `WinCore.SensorSetup.exe` e o manifesto `WinCoreManager.package.sha256`, que muda por consequência.
- Os binários têm o mesmo tamanho e diferem em cerca de 4 mil bytes. O GUID aleatório da pasta de build não aparece literalmente neles. A causa não foi isolada. A hipótese é uma entrada sensível ao caminho na compilação WPF, AOT ou ReadyToRun.
- Nenhuma etapa anterior exigiu build byte a byte reproduzível. A garantia de publicação é a **paridade**: o EXE é recompilado a partir do ZIP e sai idêntico, e todos os artefatos saem de um único build com hashes publicados. Essa garantia foi confirmada. A investigação foi encerrada por proporcionalidade. A questão só precisa ser reaberta se a publicação passar a exigir builds verificáveis por terceiros.

## Itens revisados sem achados novos

| Item | Conclusão |
| --- | --- |
| Correções Médias e Baixas da 09B | M-01, M-02, M-03, B-01, B-03 a B-06 conferem com o relatório 09B. Os testes correspondentes passaram na suíte |
| Reversão do B-02 | `InstalledUpdate` voltou a usar `ShellExecute` com `runas` sobre o EXE autenticado e fixado em `Updates`. O único acréscimo é o ponto de teste `StartProcess`. Não há início sem elevação, evento de reabertura nem `ExecAsOriginalUser` |
| `Deployment\Path` ausente | `DestinationError` só aceita o registro do Inno quando existe o marcador `WinCoreManager.installed`, que não pode ser pasta nem ponto de nova análise. A desinstalação sem prova usa `UnverifiedInstallation`. O marcador `installing` é gravado em `usUninstall`, e as recusas ficam no log do Setup |
| Administrator Protection | A detecção usa `TypeOfAdminApprovalMode = 2`, com o código de saída 3 do filho elevado como reserva. O código 3 só aparece quando o processo pai está vivo, na mesma sessão, com a mesma imagem e outro SID. A recusa do handoff continua. A preferência pode ser desligada, nunca ligada |
| Registro inconclusivo | `StableRegistryInconclusiveTests` passou. O caso que exige KTM foi ignorado (6801) |
| Restrição de DLL | `SetDefaultDllDirectories` roda no início de `OnStartup` em toda cópia instalada, antes dos modos de trabalho. Em caso de falha, a saída é código 1 com diagnóstico |
| MenuShowDelay | Ver a próxima seção |
| Injeção de dependência da 09C | `MenuShowDelayService` é registrado por fábrica com plataforma e armazenamento singleton e injetado no `TweaksViewModel`. O teste de composição e a montagem WPF do cartão passaram. O smoke abriu normalmente nos três idiomas |

## MenuShowDelay

| Ponto | Conclusão |
| --- | --- |
| `SystemParametersInfoW` | `SPI_GETMENUSHOWDELAY` (`0x0069`) lê pelo `pvParam` em `out int`. `SPI_SETMENUSHOWDELAY` (`0x006A`) recebe o valor em `uiParam`. As flags são `SPIF_UPDATEINIFILE \| SPIF_SENDCHANGE`. `user32` é carregado só do System32 e a falha vira `Win32Exception` com `GetLastError` |
| Identidade e elevação | A leitura e a escrita exigem que o token do processo tenha o mesmo SID do token da área de trabalho interativa. Com Administrator Protection, ou numa elevação para outra conta, o cartão fica indisponível com a mensagem `Optimization.WrongUser`. Nenhuma elevação é pedida |
| Backup anterior à 1ª alteração | Fica em `%LOCALAPPDATA%\WinCoreManager\Tweaks\menu-show-delay-<SID>.json` e é gravado antes da chamada da API. Se a gravação falhar, nada é alterado |
| Aplicações consecutivas | Um backup existente e válido nunca é substituído, mesmo depois de uma alteração externa |
| Reversão exata | Existência, `REG_SZ` e `REG_DWORD` são restaurados com conteúdo literal, inclusive conteúdo inválido. Tipos não restauráveis agora são recusados antes da alteração (D-01) |
| Valor efetivo | A API é chamada primeiro com o valor efetivo original, e o Registro é gravado depois. A verificação confere o Registro e o valor efetivo |
| Falhas parciais | Falha da API, do backup, da restauração ou da verificação preserva o backup e informa uma mensagem própria. O backup só é apagado depois de uma restauração verificada |
| Alterações externas | A reversão volta ao original capturado. A detecção de "já restaurado" exige que o Registro e o valor efetivo coincidam |
| Persistência | Garantida por `SPIF_UPDATEINIFILE` no Registro e pelo backup em arquivo por SID, com trava exclusiva compartilhada com o journal dos Tweaks |
| Localização | PT-BR, EN-US e ES estão completos, inclusive a nova chave `MenuDelay.UnsupportedType` |
| Injeção de dependência | Correta, ver a tabela anterior |

Risco residual: a API real e a escrita em `HKCU\Control Panel\Desktop` **não foram exercitadas**, para não alterar o Registro pessoal do proprietário. O valor ausente restaurado só tem efeito pleno a partir do próximo logon, porque a memória da sessão já usa o valor efetivo original. Os dois pontos entram no roteiro de homologação.

## Validação

Todas as verificações rodaram sobre `f944571`, exceto a regressão direcionada, que rodou sobre o worktree com a correção antes do commit, no mesmo conteúdo.

| Verificação | Resultado | Evidência |
| --- | --- | --- |
| Regressão direcionada (`StableEtapa09cTests`, `StableEtapa09bTests`, `LocalizationTests`) | 65 aprovados, zero falhas | `direcionado\` |
| Suíte integral pelo executor seguro `Run-VerifiedTests.ps1` | **3.745 aprovados, 2 falhas, 30 ignorados.** As duas falhas são I-01 (KTM 6801). Dos ignorados, 21 exigem KTM, 2 exigem elevação, 4 exigem um segundo volume e 3 exigem `WINCORE_REAL_DISK_IO` | `suite\20261213-095107\verified.log` |
| Reexecução isolada de I-01 | 1 aprovado e as mesmas 2 falhas, com a mesma mensagem de KTM | `ktm-reteste\` |
| Quatro builds Release com `-warnaserror --no-incremental` | Solução, VisualHarness, verificador e Nebula: 4/4 com saída 0, zero avisos e zero erros | `build-exits.txt`, `build-*.log` |
| Nebula | 54 de 54 | `nebula.trx`, `nebula.log` |
| Empacotamento a partir de checkout limpo | `UnsignedCandidate` verificado para 1.0.0 e origem `f944571`, sem `-dirty`. Nenhuma API de renomeação de chave nos 286 binários. A sonda do SensorSetup exige token elevado e não rodou | `empacotamento.log` |
| Paridade EXE ↔ ZIP | O EXE recompilado a partir do ZIP é idêntico ao candidato (`f6713d2e…`). A pasta vazia `runtimes\win-x64\native` foi restaurada, como antes | `paridade-instalador.log` |
| Reprodutibilidade completa | Não é idêntica byte a byte (I-02) | `reprodutibilidade*.log` |
| Recuperação portátil | 13 de 13 cenários sobre o ZIP candidato | `recovery.log` |
| Smoke do ZIP em PT-BR, EN-US e ES | 3 de 3: navegação, troca e persistência de idioma, saída 0, nenhum processo residual, SQLite `ok` e `user_version=1` | `smoke.log`, `smoke\` |
| Graphify | Atualizado depois do commit da correção | `graphify.log` |

## Candidatos válidos

Diretório `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa09d\candidatos`. Os arquivos saíram de um checkout limpo de `f9445717d39ebce9e0a4ab3af5abe71593a3a942` e não têm assinatura de produção. Eles substituem os candidatos da 09C (`ec736c9`) e da 09B, que ficam apenas como evidência.

| Arquivo | Bytes | SHA-256 |
| --- | --- | --- |
| `WinCoreManager-1.0.0-win-x64-setup.exe` | 58.759.842 | `f6713d2ecf5f881b7147d643d01e98adf61728e89ffdaf934d0132266edaff12` |
| `WinCoreManager-1.0.0-win-x64-portable.zip` | 88.213.583 | `03b4c81ce7b4b3c07aa84d5ebe64f4e02b1d751786df848151b80ea090c87c03` |
| `WinCoreManager-1.0.0-source.zip` | 12.406.749 | `6a6671371069934bfc9e7cff4c70f1b6fc64321fc2ffc4a6a1a3877179de5dde` |
| `WinCoreManager-1.0.0-win-x64-distribution.txt` | 396 | `685b2e6c6d249ba4e0684d69a2cf36697d19b9636d3b5ef634c382dc6da9d35c` |

O `SHA256SUMS.txt` tem SHA-256 `332ea1470fa305a2eb551b62a142f769bea3c71e9144962d6ddf753740bedbd4`.

## Bloqueadores de publicação

Nada abaixo foi executado nesta etapa, e nada está aprovado.

1. Ciclo real da distribuição instalada no CI e num Windows descartável: abertura real como usuário padrão, interrupções de instalação e desinstalação, desinstalação com o app aberto, downgrade, segundo perfil carregado e queda de energia. Roteiros: `Test-WinCoreInstaller.ps1 -DisposableWindows` e `Test-WinCoreInstallerInteractive.ps1`.
2. Atualização instalada com UAC real, recusado e aceito (`UpdateViaUac`).
3. Instalação, reparo e desinstalação, inclusive sem `Deployment\Path`.
4. Administrator Protection numa VM com `TypeOfAdminApprovalMode=2`.
5. Testes dependentes de KTM disponível: os 21 ignorados por KTM e os dois casos de I-01.
6. Os dois testes elevados pendentes (`Stage07C_DoesNotTraverseSymbolicLink` e `Stage13A_ElevatedProgramDataDirectoryRoundTripWithoutJournalTrustOverride`).
7. Duração efetiva do CI, com o job de 60 min e o ciclo instalado de 25 min.
8. Ciclo físico do AudioRouter, pendente desde a Etapa 01.
9. Homologação manual pelo proprietário (Etapa 10).

## Roteiro objetivo de homologação manual (Etapa 10)

Use os candidatos de `etapa09d\candidatos`. O EXE deve ser testado numa VM descartável, nunca na máquina principal.

1. **Integridade.** Confira os hashes acima com `Get-FileHash`.
2. **Portátil.** Extraia o ZIP numa pasta nova e abra o app. Percorra todos os módulos do menu lateral. Recolha e expanda o menu. Feche e reabra o app e confirme que a preferência persiste.
3. **Idiomas.** Troque PT-BR → EN-US → ES → PT-BR em Configurações. Confira textos cortados e a persistência depois de reabrir o app.
4. **Acelerar abertura de menus**, em Tweaks:
   1. Anote o valor atual com `reg query "HKCU\Control Panel\Desktop" /v MenuShowDelay`.
   2. Clique em Aplicar e confirme. O cartão deve mostrar 50 ms e Otimizado, e o backup deve citar o valor original. O `reg query` deve mostrar `REG_SZ 50`. Menus em cascata, como o menu de contexto com "Abrir com" ou o menu Iniciar clássico, devem abrir visivelmente mais rápido sem logoff.
   3. Clique em Aplicar de novo, se habilitado, ou feche e reabra o app. O backup deve continuar citando o original.
   4. Clique em Reverter. O `reg query` deve mostrar o tipo e o valor originais, e o atraso dos menus deve voltar ao anterior. Reverter deve ficar desabilitado.
   5. Opcional, numa VM: apague o valor com `reg delete`, faça logoff e logon, aplique e reverta. O valor deve continuar ausente.
5. **Administrador.** Ative "Sempre executar como administrador", reabra pelo atalho, aceite e depois recuse o UAC. Desative a opção.
6. **Desinstalador e Central de Apps.** Confira o aviso de Corrigir Explorer e MarkText e o modal de Saúde dos Discos em Sensores.
7. **Instalada (VM).** Instale o EXE, abra pelo menu Iniciar, use "Reparar" reexecutando o Setup, desinstale com o app aberto (deve recusar) e depois com o app fechado. Na desinstalação, os dados do perfil devem ser preservados.
8. **Encerramento.** Feche o app e confirme no Gerenciador de Tarefas que não ficou processo `WinCoreManager`.

Registre cada item como aprovado, reprovado ou não executado.

## Limpeza

Foram removidos o checkout temporário de empacotamento, o segundo conjunto de candidatos, as extrações do ZIP em `D:\Testes\Temp\WinCoreManager\etapa09d*` e as áreas `%TEMP%\wincore-process-*` criadas pelas duas execuções do roteiro de recuperação. Antes da remoção, os candidatos foram copiados para `candidatos\`. Nenhum processo usava esses caminhos.

Não houve homologação manual, screenshot, push, PR, merge, tag, assinatura de produção nem publicação.

Próxima atividade: Etapa 10, homologação manual, feita exclusivamente pelo proprietário.
