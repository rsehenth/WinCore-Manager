# WinCore Manager 1.0.0 Stable — Etapa 12

**Homologação aprovada pelo proprietário.** O proprietário encerrou as rodadas na VM e autorizou o push de `feature/stable-1.0.0` exclusivamente para executar o CI oficial depois da validação local. A autorização de redistribuição cobre `bootstart.mp3` e `success.mp3` no binário e no ZIP de código-fonte. A publicação requer o CI verde do commit integrado em `main`, validação da distribuição dupla e assinatura pelo proprietário.

Worktree `D:\Testes\Worktrees\WinCoreManager\stable-1.0.0`, branch `feature/stable-1.0.0`. HEAD de entrada `ee7cbe8731fb7ebfa0f4660df62bf7f178a40952`. Evidências em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa12`, com o HEAD de entrega em `delivery-head.txt`. A aprovação manual registrada na Etapa 10 antecede a correção da Etapa 11B.

## Paridade do instalador e do ZIP

O Inno Setup 7.1.1 compilava a partir do staging com `createallsubdirs` nos arquivos do instalador. O empacotamento removia a cópia redundante do carregador WebView2 e deixava `runtimes\win-x64\native` vazia. O ZIP gravava arquivos e a pasta portátil deliberada `Data/`, sem a pasta vazia do WebView2. O instalador original tinha uma entrada `[Dirs]` para essa pasta.

- O EXE original de `42edc3e` tem SHA-256 `968cac6c6b5e44e6f35cc21cfeac24c2b6c1ed8838632b889c2970499c70ad93`. A recompilação da extração, nesta sessão, gerou `af8053b21b38cb9ff677d9f1e68ed5f53bc40167304210196a3464e9af1304d5`. A Etapa 11B havia registrado outro hash de recompilação, `d1379590…`, sem preservar esse EXE.
- A extração offline com Innounp 2.71.4 comparou os 323 caminhos e SHA-256 do payload com o ZIP. Todos coincidiram. As únicas exclusões são `settings.json`, `WinCoreManager.package.sha256`, `WinCoreManager.Update.exe`, `RECUPERACAO-RECOVERY.md` e `Recovery/WinCoreManager.Recover.exe`. O inventário foi registrado em `payload-42edc3e.csv`. [Extrator usado](https://github.com/jrathlev/InnoUnpacker-Windows-GUI/releases/tag/ui_2_2_14)
- O script reconstruído do EXE apontou uma única diferença, a entrada `[Dirs]`. Recriar exatamente a pasta vazia na extração, com os mesmos arquivos, ordem e fontes do compilador, reproduziu integralmente o SHA-256 original. Isso confirma a causa sem atribuir a diferença aos timestamps, aos recursos PE ou ao conteúdo do aplicativo. O EXE aplicou o timestamp fixo do Inno aos 323 arquivos, apesar dos timestamps variados do ZIP. Ver `inno-empty-directory.diff` e `rebuild-42edc3e-with-empty-dir.log`. [Código do Inno Setup 7.1.1](https://github.com/jrsoftware/issrc/blob/is-7_1_1/Projects/Src/Compiler.SetupCompiler.pas)
- A correção deixou de materializar diretórios vazios do staging e tornou explícita a ordenação dos arquivos. O empacotamento e o publicador recompilam a partir do ZIP, com o compilador fixado, e exigem igualdade integral do EXE por SHA-256. Os gates existentes de assinatura, manifesto, checksums e procedência continuam ativos.

## Validação local do candidato histórico

O executor seguro `D:\Testes\WinCoreManager-TestRuns\Run-VerifiedTests.ps1` usou o snapshot limpo `22c889e5fafa152bc1932c073545a6270de721d6`, em série. O candidato usa `e013802b32d7917b643f4e40eaae81cfc78d951f`, que acrescenta somente correções nos dois READMEs. Git confirmou igualdade do código, dos testes, do instalador e dos workflows entre os dois commits.

| Verificação | Resultado |
| --- | --- |
| Suíte integral | **3.819 aprovados, zero falhas, 9 ignorados** em 215 classes, sem unidades vazias. O log encerrou normalmente em 20 min 18 s. Ver `suite/20261213-135813/verified.log` e `suite-summary.txt`. |
| KTM e I-01 | A sonda real retornou `0` no HKCU e HKLM. Os casos Streamlabs e vMix da Etapa 09D passaram. Nenhum skip por KTM nesta sessão. A causa da indisponibilidade histórica continua desconhecida. |
| Ignorados da suíte base | Dois exigem elevação, três exigem o opt-in de disco real e quatro métodos exigem dois volumes. As reexecuções abaixo deixam pendentes os dois elevados. |
| Quarentena e restauração entre dois volumes NTFS | 12/12, nos quatro métodos ignorados da suíte base (um deles com nove cenários). Usados somente arquivos de fixture isolados. Ver `cross-volume.trx`. |
| I/O real com opt-in | 3/3. O benchmark usou arquivos de fixture no diretório temporário da tarefa em D:. Ver `disk-io-opt-in.trx`. |
| MenuShowDelay ao vivo | 1/1. Em sessão padrão, 20 leituras reais mantiveram o estado da roda e retornaram um atraso efetivo. A execução ativou o opt-in só para esse processo. A seção de homologação registra a aplicação e a reversão na VM. Ver `menu-delay-live.trx`. |
| Quatro builds Release | 4/4, zero avisos e zero erros em solução, VisualHarness, verificador e Nebula, com `-warnaserror`. Ver `build-*.log`. |
| Nebula | 54/54, zero falhas e zero ignorados. Ver `nebula.trx`. |
| Recuperação portátil | 13/13 a partir da extração do candidato. Inclui interrupção, retry, permissões, exclusividade e separação da chave de laboratório. Ver `recovery.log`. |
| Smoke portátil | PT-BR → EN-US → ES → PT-BR. Em cada ciclo, navegação e persistência passaram, saída `0`, zero processos residuais e SQLite `integrity_check=ok`, `user_version=1`. Uma cópia temporária do roteiro desativou os sons. Ver `smoke.log`. |
| Integridade, paridade e procedência | `UnsignedCandidate -RequireDual` passou. EXE recompilado byte a byte, 323 caminhos e hashes confirmados por extração independente e 286 binários portáteis verificados contra as chamadas de Registro proibidas. Ver `package.log`, `candidate-payload.csv` e `candidate-checksums.log`. |
| Inventário e recursos | 329 entradas no ZIP portátil. Sem símbolos de depuração, caches, fixtures ou material de chave pelos padrões verificados. O ZIP de código-fonte tem 1.223 entradas e preserva os testes versionados do Git. Em 947 entradas de texto, a triagem encontrou zero marcadores dos formatos verificados de chave privada, token GitHub ou identificador de acesso AWS. Os dois sons estão incorporados em `WinCoreManager.dll`, e o EXE retorna `NotSigned` no Authenticode. O gate verifica o satélite ES na raiz para compatibilidade com o atualizador da RC.27. Ver `candidate-inventory.log`, `candidate-credential-markers.log` e `candidate-payload.log`. |
| Automação | Menu, gate de CI, gate de tag e notas passaram. O conjunto duplo de laboratório passou como `SignedCandidate`, inclusive EXE, ZIP, manifesto e identidade do atualizador com P-256. O reteste registrou os 11 resultados esperados da bateria de artefatos. |

## Candidatos históricos usados na VM

Conjunto 1.0.0 não assinado, gerado do commit limpo `e013802b32d7917b643f4e40eaae81cfc78d951f`, em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa12\candidatos-e013802`. É o conjunto da Etapa 12 para homologação, com novo binário de Setup. Os candidatos da Etapa 11B ficam como evidência histórica.

| Arquivo | Bytes | SHA-256 |
| --- | ---: | --- |
| `WinCoreManager-1.0.0-win-x64-setup.exe` | 58.566.728 | `34f7eb331640d3967efc0d4088f00eebcda58c0ea6e646cffefe46edb7cfa402` |
| `WinCoreManager-1.0.0-win-x64-portable.zip` | 88.322.845 | `2617ddc46b4de57a75a9dc37812252d918041003697ac824162f482f38c4677d` |
| `WinCoreManager-1.0.0-source.zip` | 11.246.512 | `29ff0facc376eca9aaa5956b59e3371d0ec5ac69712dcb78bc954afeae60de3d` |
| `WinCoreManager-1.0.0-win-x64-distribution.txt` | 396 | `0ce22be880e4b2ad8de5195787ba1810f4c5d0cd97fe75d9ef8cf81b022e52c8` |
| `SHA256SUMS.txt` | 427 | `548651d6c55fa1c2dad08941f4c75e0fefdfe1d40c166dbcbccd5f4e1f787d18` |

## Resultados técnicos da homologação

O host da validação local é um Windows 11 físico, build 26300, em sessão sem elevação. Depois da rodada local, o proprietário autorizou a VM `WinCore-Homologacao` no Oracle VirtualBox, snapshot `WC-BASE-LIMPA`. A inspeção confirmou o desktop do Windows aberto e áudio de entrada e saída desativado. A continuação da homologação executou cenários na VM; os resultados e limites estão registrados abaixo.

O prompt de transferência, o registro da VM e a fixture local de downgrade 0.9.0 estão em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa12\vm-wc-base-limpa`. A fixture usa o payload Stable com a versão de instalador reduzida a 0.9.0 para provar a recusa de downgrade. Ela fica fora do conjunto de publicação.

| Cenário | Estado |
| --- | --- |
| Ciclo instalado | **FAIL parcial:** instalação e downgrade passaram; o teste de abertura por usuário padrão abriu o app, mas não conseguiu encerrá-lo no prazo. Reparo, desinstalação e os demais casos posteriores ficaram **NOT-RUN**. |
| Atualização instalada com UAC | **PASS** para recusa e aprovação reais, usando a mesma versão 1.0.0 instalada. A autenticação do pacote pelo fluxo completo do atualizador não foi exercitada. |
| Administrator Protection | **PASS** após reinicialização com `TypeOfAdminApprovalMode=2`; aviso, preferência, segunda abertura e opção desabilitada verificados pelo roteiro. |
| Testes elevados | **FAIL na VM:** 2 executados, Stage07C aprovado e Stage13A reprovado. A revalidação elevada é obrigatória no CI oficial. |
| MenuShowDelay | **PASS** no perfil da VM: 400 → 50 → 400 ms, tipo original `REG_SZ` e roda em 3 preservados. |
| Interrupção e áudio | **NOT-RUN:** interrupções de processo não foram alcançadas após a falha do ciclo; queda de energia não foi testada. AudioRouter físico e reprodução audível pendentes; áudio da VM desligado. |
| SensorSetup elevado e recomposição manual | **NOT-RUN** nesta rodada da VM. |

Roteiros [ciclo do instalador](../tools/Test-WinCoreInstaller.ps1), [UAC e Administrator Protection](../tools/Test-WinCoreInstallerInteractive.ps1) e [homologação, resíduos e reversão](stable-1.0.0-etapa09d-revisao-final.md#roteiro-objetivo-de-homologação-manual-etapa-10).


## Continuação da homologação na VM — 13/12/2026

VM `WinCore-Homologacao`, Windows 11 Pro 26H2, build `26300.9457`; snapshot `WC-BASE-LIMPA` preservado. Candidato não assinado do commit `e013802`, Setup SHA-256 `34f7eb331640d3967efc0d4088f00eebcda58c0ea6e646cffefe46edb7cfa402`; fixture 0.9.0 `8d6a0393f3b0f49cbb2d14848c862aec092e0446df3a8265cc9efe5a533d3984`. Evidências em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa12\vm-wc-base-limpa`; arquivos ZIP abaixo têm hashes conferidos entre convidado e host, com capturas em `vm-capturas`.

1. **FAIL parcial — ciclo:** `Test-WinCoreInstaller.ps1 -ReleaseDirectory C:\WinCoreEtapa12\candidatos -Version 1.0.0 -EvidenceDirectory C:\WinCoreEtapa12\evidencias\ciclo -DowngradeInstaller C:\WinCoreEtapa12\fixtures\WinCoreManager-0.9.0-win-x64-setup.exe -DisposableWindows`. `unsafe-directory-refused`, `fresh-install` e `downgrade-refused` passaram; instalação comparou 323 arquivos com o ZIP e downgrade retornou 7. O app abriu visualmente por usuário padrão, mas surgiu a confirmação de fechamento e o roteiro registrou `installed-app-opens-as-standard-user=FAIL` por timeout de 40 s; encerrou antes de reparo, bloqueio de desinstalação com app aberto, interrupções, desinstalação e dois perfis. **Causa não determinada:** a tela é evidência do diálogo, não prova se houve defeito de produto, fixture ou condição transitória. SQLite real não foi verificado porque a execução parou antes; Python não estava disponível no PATH. `terra-ciclo-evidencias.zip` contém `scenarios.json`, os três logs Inno e transcript; capturas `terra-ciclo-progresso.png` e `terra-ciclo-resultado.png`.
2. **PASS — UAC direto:** `Test-WinCoreInstallerInteractive.ps1 -Scenario UpdateViaUac -Consent Refuse` e `-Consent Approve`, com `-Setup` apontando para o candidato, `-EvidenceDirectory` no perfil da VM e `-DisposableWindows`, em sessão sem elevação. O proprietário respondeu aos prompts e concluiu o assistente. Ambas as rodadas usaram a instalação **1.0.0 para 1.0.0**, previamente comprovada; não é migração de versão anterior. A recusa não iniciou Setup; a aprovação confirmou saída 0, preservação de configurações, ausência de reabertura automática e abertura manual. `terra-uac-evidencias.zip`. O roteiro eleva diretamente o EXE fornecido; não exercita a autenticação do pacote no fluxo completo do atualizador.
3. **PASS — Administrator Protection:** `Test-WinCoreInstallerInteractive.ps1 -Scenario AdministratorProtection -EvidenceDirectory <perfil> -DisposableWindows`, sem elevação, depois de configurar `TypeOfAdminApprovalMode=2` e reiniciar. Aviso uma vez sem UAC, remoção da preferência, segunda abertura silenciosa e toggle desabilitado com explicação passaram. A política anterior `1` foi restaurada e a VM reiniciada novamente. `terra-admin-protection.zip`, capturas `terra-admin-politica-efetiva.png`, `terra-admin-teste.png` e `terra-fim-verificacao.png`.
4. **FAIL — testes elevados:** `WINCORE_STAGE13A_ELEVATED_FIXTURES=1` apenas no processo; `dotnet test C:\WinCoreEtapa12\elevados\WinCoreManager.Tests.dll --filter "FullyQualifiedName~Stage07C_DoesNotTraverseSymbolicLink|FullyQualifiedName~Stage13A_ElevatedProgramDataDirectoryRoundTripWithoutJournalTrustOverride" --logger "trx;LogFileName=elevated.trx"`. O TRX em `terra-elevados.zip` registra `executed=2, passed=1, failed=1`: Stage07C passou, Stage13A falhou na remoção inicial, com mensagem de operação/gravação não confirmada em `Rc27SelectiveExecutionTests.Stage13A.cs:118`. O relatório não identifica a exceção original: causa e classificação entre produto, fixture e ambiente permanecem abertas. SDK 10.0.405 copiado temporariamente ao convidado e hash verificado; os testes publicados são self-contained. Não houve reexecução sem nova evidência.
5. **PASS — MenuShowDelay:** aplicar 50 ms e reverter pelos botões do aplicativo, com confirmações reais. Leituras independentes de `SystemParametersInfo` e Registro: antes 400 ms, `REG_SZ` `400`, roda 3; aplicado 50 ms, `REG_SZ` `50`, roda 3; revertido 400 ms, `REG_SZ` `400`, roda 3. Backup original preservado na coleta intermediária. `terra-menu-evidencias.zip` e capturas `terra-menu-aplicado.png`, `terra-menu-revertido.png`, `terra-menu-medicoes.png`.
6. **NOT-RUN — interrupção e áudio:** comando planejado para interrupções de processo era o mesmo ciclo do item 1, que terminou antes de atingi-las. O desligamento e religamento da VM pelo proprietário durante o reinício não foi um ensaio controlado de queda de energia e não comprova recuperação. Queda de energia somente em rodada descartável com estado conhecido; áudio físico e reprodução audível pendentes porque a VM está sem áudio e não há dispositivo físico autorizado.

COM2 retornou acesso negado. COM1 abriu, mas o cliente de teste não reconectou depois do probe. A coleta usou um canal local temporário e confirmou os hashes. Os elevados foram copiados da mídia e o SDK temporário foi removido do convidado. Na primeira execução, o .NET informou que instalou no perfil um certificado de desenvolvimento ASP.NET Core, sem solicitar confiança. Os auxiliares estão em `terra-ferramentas` e os hashes em `terra-sha256.txt`. O servidor temporário foi encerrado. Os auxiliares e a cópia do SDK no host, em `D:\Testes\Temp\WinCoreManager\etapa12-vm\host`, foram preservados.

## Correções e validação final

- **Saída do aplicativo instalado.** A captura mostra o botão `Exit completely`. O roteiro enviava `WM_CLOSE` e esperava até 40 segundos, sem responder ao diálogo. No desktop local, a mesma sequência deixou a confirmação aberta. A fixture passou a ativar a confirmação explicitamente. O roteiro usa UI Automation para acionar apenas o botão habilitado do processo testado, verifica saída zero, ausência de processos residuais e SQLite. No teste local com a cópia portátil do candidato histórico, os dois fluxos encerraram com código zero e preservaram `AskBeforeClosing`. A VM não registrou a leitura da preferência daquele perfil. O teste do roteiro cobre o diálogo quando ele aparece, independentemente do motivo pelo qual a preferência daquela rodada não o suprimiu.
- **Stage13A elevado.** O TRX da VM falhou na linha 118 durante a remoção inicial. A regressão local na rota da quarentena de máquina reproduziu a mesma mensagem. O handle de inspeção da pasta permaneceu aberto durante a verificação final. A exclusão ficou pendente até seu fechamento e o produto ainda via o nome da pasta. O código fecha esse handle após validar sua identidade e antes da etapa que refaz as verificações, grava e confere o backup e remove pelo handle de mutação. Os controles de propriedade, ACLs, ProgramData, links e integridade continuam aplicados. O teste elevado conserva as verificações de reinstalação, conflito de destino e restauração. Em caso de falha, sua asserção inclui o detalhe técnico do recibo.
- **Evidências finais.** `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa12\finalizacao` reúne o TRX anterior à correção, regressões, builds, smoke, recuperação, CSV com hashes, candidatos não assinados, inventário e identificação do CI. Os candidatos locais foram compilados do commit limpo `ea094f80ec8aab980dbc4bbd4f41d9cff3bae67e`, identificado no manifesto. As revisões posteriores da documentação e do roteiro mantêm o código do produto e o instalador. O CI empacota o SHA exato, reexecuta o ciclo e exige os dois elevados aprovados. [CI oficial da branch Stable](https://github.com/rsehenth/WinCore-Manager/actions/workflows/ci.yml?query=branch%3Afeature%2Fstable-1.0.0)
- **Primeira rodada de CI.** A instalação inicial e a recusa de downgrade passaram. Depois do fechamento do app, o objeto retornado pelo PowerShell para o processo de outra credencial não forneceu `ExitCode`. Um teste local reproduziu o código ausente na consulta por PID e recuperou o código esperado com o handle original. O roteiro passou a usar o mesmo método de lançamento da suíte por usuário padrão, com o handle original e exigência de saída zero. Os elevados e a suíte integral ficaram NOT-RUN nessa execução. [Primeira execução](https://github.com/rsehenth/WinCore-Manager/actions/runs/49162712173)
- **Segunda rodada de CI.** A abertura e a saída do app instalado passaram sob usuário padrão, com confirmação, código zero, ausência de processos residuais e SQLite íntegro. Instalação e desinstalação com o app aberto foram bloqueadas corretamente. O ensaio de interrupção da desinstalação chegou depois que o Inno removeu as provas de propriedade, e o Setup recusou a pasta restante. O roteiro passou a observar o marcador e encerrar o processo da segunda fase. Ele exige prova da interrupção. Se as provas de propriedade já foram removidas, o roteiro exige que o Setup recuse a pasta, preserva o conteúdo e valida a reinstalação limpa. O teste local de seleção encerrou o processo de fixture correto e manteve o processo homônimo alheio. Os elevados foram movidos para antes do ciclo instalado. [Segunda execução](https://github.com/rsehenth/WinCore-Manager/actions/runs/49163467096)
- **Terceira rodada de CI.** O TRX registrou 2 executados e 2 aprovados no laboratório elevado. A interrupção real e a reinstalação limpa passaram. O log mostrou que a interrupção ocorreu antes da remoção do atalho público, e a instalação limpa não recriou o atalho opcional. O roteiro passa `/TASKS=desktopicon` nos dois fluxos de recuperação para verificar que a desinstalação seguinte remove o atalho da fixture. A asserção final passou a indicar os caminhos que sobreviverem. [Terceira execução](https://github.com/rsehenth/WinCore-Manager/actions/runs/49164531368)
- **Riscos residuais.** A aprovação do proprietário encerra a homologação. Queda de energia controlada, AudioRouter físico, reprodução audível, autenticação ponta a ponta com um pacote de produção pelo atualizador e migração interativa de uma versão anterior permanecem NOT-RUN. Os testes de UAC com o mesmo candidato comprovam consentimento e preservação de dados naquele fluxo direto. As etapas posteriores do ciclo automatizado permanecem NOT-RUN na VM e têm seus próprios resultados no CI.

## CI e automação de custódia

O workflow usa `windows-latest`, quatro builds Release, Nebula, preparação de ambos os pacotes com paridade, validação do ciclo instalado com downgrade, provas elevadas e suíte por usuário padrão. Preserva os logs do instalador e exige que os dois testes elevados realmente executem. A abertura real do app e a desinstalação com ele aberto dependem de desktop interativo. O roteiro registra esses casos como `NOT-RUN` quando ele não está disponível. Limites configurados de 60 minutos para o job e 25 minutos para o ciclo instalado. A duração real da Stable só poderá ser medida no CI dessa versão. A execução de referência da RC.27 levou 15 min 20 s pelo intervalo entre início e última atualização. [CI oficial RC.27](https://github.com/rsehenth/WinCore-Manager/actions/runs/48987407692)

O checkout de custódia `D:\Testes\Projects\WinCore-Manager-release-automation` abriu o menu pelo CMD e saiu com a opção 3. Está limpo em `main`, commit RC.27 `4b11e66b9d18bda65cefa584d4d3dc4993fb6884`. Os scripts Stable foram preparados na branch de trabalho. A estação de custódia os receberá pelo fast-forward previsto no menu depois das autorizações e da integração oficial.

O menu valida o checkout oficial e o CI do SHA exato, lê as notas daquele commit e verifica os oito artefatos. A assinatura local do proprietário usa a chave já provisionada. A preparação e a verificação cobrem o ZIP, o EXE e o manifesto de distribuição com ECDSA P-256. A chave pública oficial foi conferida contra a RC.27, com SHA-256 do DER `a6e9e27f7baa59311e5cb1a322d378de99b2ca5e171bded262451ddbe70cfd9a`, e os hashes dos arquivos em cache foram comparados com o `SHA256SUMS.txt` baixado da release oficial. [RC.27](https://github.com/rsehenth/WinCore-Manager/releases/tag/v1.0.0-rc.27)

Em fixtures locais o menu bloqueou aprovação recusada, tag alterada, arquivos alterados após a verificação, duplicação de rascunho e divergência de digest remoto. As consultas de estado podem tentar até três vezes em falhas transitórias elegíveis. Criação, upload e promoção são tentados uma vez. Antes de promover pelo ID, o publicador exige exatamente um rascunho da tag, os oito nomes, tamanhos e SHA-256 esperados, além de CI e tag válidos. Um rascunho incompleto permanece privado. [API de assets do GitHub](https://docs.github.com/en/rest/releases/assets)

Os dois conjuntos de laboratório e seus hashes estão nas pastas `laboratorio-assinado-e013802*` e nos CSVs `lab-first-sha256.csv` e `lab-signed-sha256.csv`. A primeira bateria parou porque o assinador temporário em PowerShell herdou o código de saída de uma recusa esperada do verificador. O reteste corrigiu o código do assinador e registrou 11 PASS e o marcador de conclusão. Seu processo externo ainda devolveu `1` da última recusa esperada. A verificação independente confirmou os 11 resultados e revalidou o conjunto assinado. Ver `lab-signed.log`, `lab-signed-reteste.log` e `lab-signed-final-verification.log`.

O inventário final do Graphify e a limpeza das áreas temporárias são registrados na pasta `finalizacao`. As evidências e os conjuntos assinados de laboratório ficam preservados.

## Comandos para o proprietário

Após autorizar a integração do SHA aprovado da branch Stable, abra o PR oficial e confira os checks antes do merge. No comando final, substitua `<SHA aprovado da branch Stable>` pelo SHA completo apresentado junto ao resultado do CI.

```powershell
Set-Location -LiteralPath 'D:\Testes\Worktrees\WinCoreManager\stable-1.0.0'
$approved = '<SHA aprovado da branch Stable>'
gh pr create --repo rsehenth/WinCore-Manager --base main --head feature/stable-1.0.0 --title 'WinCore Manager 1.0.0 Stable' --body 'Finalização da Etapa 12 e distribuição dupla.'
gh pr checks feature/stable-1.0.0 --repo rsehenth/WinCore-Manager --watch
if ($LASTEXITCODE -ne 0) { throw 'Os checks do PR precisam passar.' }
gh pr merge feature/stable-1.0.0 --repo rsehenth/WinCore-Manager --merge --match-head-commit $approved
```

O SHA da publicação será o commit integrado em `main`. Aguarde seu CI oficial e gere os oito artefatos assinados desse SHA. Os candidatos locais são para verificação e ficam fora da publicação.

```powershell
Set-Location -LiteralPath 'D:\Testes\Projects\WinCore-Manager-release-automation'
$env:WINCORE_INNO_COMPILER = 'D:\Testes\WinCoreManager-Tools\inno-7.1.1\compiler\ISCC.exe'
.\Release-WinCore.cmd
```

Escolha `1` para preparar. Se o menu mostrar `main` oficial mais recente, confira o SHA e digite `ATUALIZAR`. Reabra o CMD se o menu detectar que a automação foi atualizada. Em sessão sem elevação, use uma pasta nova, o SPKI aprovado e o assinador provisionado. Informe o caminho da chave criptografada na entrada oculta e a frase diretamente ao assinador.

Com autorização explícita para a tag e depois de conferir o CI e os oito hashes, use outra janela PowerShell na mesma estação de custódia. Substitua o valor de `$sha` pelo SHA completo aprovado. Os comandos criam e enviam a tag efetiva da versão.

```powershell
Set-Location -LiteralPath 'D:\Testes\Projects\WinCore-Manager-release-automation'
$sha = '<SHA completo aprovado de main>'
if ((git rev-parse HEAD).Trim() -cne $sha) { throw 'HEAD difere do commit aprovado.' }
git tag -a v1.0.0 $sha -m 'WinCore Manager 1.0.0 Stable'
if ($LASTEXITCODE -ne 0) { throw 'Falha ao criar a tag.' }
git push origin refs/tags/v1.0.0
```

Na janela do menu, escolha `2` e, se as validações passarem, digite `v1.0.0 <SHA completo aprovado de main>`. Se tiver fechado o menu, reabra, escolha `1`, informe a pasta assinada existente e digite `VALIDAR` antes da opção `2`.

[Manual de release](RELEASE-MENU.md) · [Custódia e assinatura](UPDATER-P256.md) · [Notas da Stable](releases/v1.0.0.md)
