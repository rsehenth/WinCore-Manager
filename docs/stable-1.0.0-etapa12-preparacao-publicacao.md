# WinCore Manager 1.0.0 Stable — Etapa 12

**NO-GO para publicação.** Ainda faltam o ciclo instalado em Windows descartável, cenários reais com elevação, o ciclo físico do AudioRouter, a homologação direcionada do proprietário e o CI oficial da Stable. O proprietário confirmou a autorização de redistribuição dos dois MP3.

Worktree `D:\Testes\Worktrees\WinCoreManager\stable-1.0.0`, branch `feature/stable-1.0.0`. HEAD de entrada `ee7cbe8731fb7ebfa0f4660df62bf7f178a40952`. Evidências em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa12`, com o HEAD de entrega em `delivery-head.txt`. A aprovação manual registrada na Etapa 10 antecede a correção da Etapa 11B.

## Paridade do instalador e do ZIP

O Inno Setup 7.1.1 compilava a partir do staging com `createallsubdirs` nos arquivos do instalador. O empacotamento removia a cópia redundante do carregador WebView2 e deixava `runtimes\win-x64\native` vazia. O ZIP gravava arquivos e a pasta portátil deliberada `Data/`, sem a pasta vazia do WebView2. O instalador original tinha uma entrada `[Dirs]` para essa pasta.

- O EXE original de `42edc3e` tem SHA-256 `968cac6c6b5e44e6f35cc21cfeac24c2b6c1ed8838632b889c2970499c70ad93`. A recompilação da extração, nesta sessão, gerou `af8053b21b38cb9ff677d9f1e68ed5f53bc40167304210196a3464e9af1304d5`. A Etapa 11B havia registrado outro hash de recompilação, `d1379590…`, sem preservar esse EXE.
- A extração offline com Innounp 2.71.4 comparou os 323 caminhos e SHA-256 do payload com o ZIP. Todos coincidiram. As únicas exclusões são `settings.json`, `WinCoreManager.package.sha256`, `WinCoreManager.Update.exe`, `RECUPERACAO-RECOVERY.md` e `Recovery/WinCoreManager.Recover.exe`. O inventário foi registrado em `payload-42edc3e.csv`. [Extrator usado](https://github.com/jrathlev/InnoUnpacker-Windows-GUI/releases/tag/ui_2_2_14)
- O script reconstruído do EXE apontou uma única diferença, a entrada `[Dirs]`. Recriar exatamente a pasta vazia na extração, com os mesmos arquivos, ordem e fontes do compilador, reproduziu integralmente o SHA-256 original. Isso confirma a causa sem atribuir a diferença aos timestamps, aos recursos PE ou ao conteúdo do aplicativo. O EXE aplicou o timestamp fixo do Inno aos 323 arquivos, apesar dos timestamps variados do ZIP. Ver `inno-empty-directory.diff` e `rebuild-42edc3e-with-empty-dir.log`. [Código do Inno Setup 7.1.1](https://github.com/jrsoftware/issrc/blob/is-7_1_1/Projects/Src/Compiler.SetupCompiler.pas)
- A correção deixou de materializar diretórios vazios do staging e tornou explícita a ordenação dos arquivos. O empacotamento e o publicador recompilam a partir do ZIP, com o compilador fixado, e exigem igualdade integral do EXE por SHA-256. Os gates existentes de assinatura, manifesto, checksums e procedência continuam ativos.

## Progresso da validação

O executor seguro `D:\Testes\WinCoreManager-TestRuns\Run-VerifiedTests.ps1` usou o snapshot limpo `22c889e5fafa152bc1932c073545a6270de721d6`, em série. O candidato usa `e013802b32d7917b643f4e40eaae81cfc78d951f`, que acrescenta somente correções nos dois READMEs. Git confirmou igualdade do código, dos testes, do instalador e dos workflows entre os dois commits.

| Verificação | Resultado |
| --- | --- |
| Suíte integral | **3.819 aprovados, zero falhas, 9 ignorados** em 215 classes, sem unidades vazias. O log encerrou normalmente em 20 min 18 s. Ver `suite/20261213-135813/verified.log` e `suite-summary.txt`. |
| KTM e I-01 | A sonda real retornou `0` no HKCU e HKLM. Os casos Streamlabs e vMix da Etapa 09D passaram. Nenhum skip por KTM nesta sessão. A causa da indisponibilidade histórica continua desconhecida. |
| Ignorados da suíte base | Dois exigem elevação, três exigem o opt-in de disco real e quatro métodos exigem dois volumes. As reexecuções abaixo deixam pendentes os dois elevados. |
| Quarentena e restauração entre dois volumes NTFS | 12/12, nos quatro métodos ignorados da suíte base (um deles com nove cenários). Usados somente arquivos de fixture isolados. Ver `cross-volume.trx`. |
| I/O real com opt-in | 3/3. O benchmark usou arquivos de fixture no diretório temporário da tarefa em D:. Ver `disk-io-opt-in.trx`. |
| MenuShowDelay ao vivo | 1/1. Em sessão padrão, 20 leituras reais mantiveram o estado da roda e retornaram um atraso efetivo. A execução ativou o opt-in só para esse processo. Aplicar e reverter continuam pendentes em VM. Ver `menu-delay-live.trx`. |
| Quatro builds Release | 4/4, zero avisos e zero erros em solução, VisualHarness, verificador e Nebula, com `-warnaserror`. Ver `build-*.log`. |
| Nebula | 54/54, zero falhas e zero ignorados. Ver `nebula.trx`. |
| Recuperação portátil | 13/13 a partir da extração do candidato. Inclui interrupção, retry, permissões, exclusividade e separação da chave de laboratório. Ver `recovery.log`. |
| Smoke portátil | PT-BR → EN-US → ES → PT-BR. Em cada ciclo, navegação e persistência passaram, saída `0`, zero processos residuais e SQLite `integrity_check=ok`, `user_version=1`. Uma cópia temporária do roteiro desativou os sons. Ver `smoke.log`. |
| Integridade, paridade e procedência | `UnsignedCandidate -RequireDual` passou. EXE recompilado byte a byte, 323 caminhos e hashes confirmados por extração independente e 286 binários portáteis verificados contra as chamadas de Registro proibidas. Ver `package.log`, `candidate-payload.csv` e `candidate-checksums.log`. |
| Inventário e recursos | 329 entradas no ZIP portátil. Sem símbolos de depuração, caches, fixtures ou material de chave pelos padrões verificados. O ZIP de código-fonte tem 1.223 entradas e preserva os testes versionados do Git. Em 947 entradas de texto, a triagem encontrou zero marcadores dos formatos verificados de chave privada, token GitHub ou identificador de acesso AWS. Os dois sons estão incorporados em `WinCoreManager.dll`, e o EXE retorna `NotSigned` no Authenticode. O gate verifica o satélite ES na raiz para compatibilidade com o atualizador da RC.27. Ver `candidate-inventory.log`, `candidate-credential-markers.log` e `candidate-payload.log`. |
| Automação | Menu, gate de CI, gate de tag e notas passaram. O conjunto duplo de laboratório passou como `SignedCandidate`, inclusive EXE, ZIP, manifesto e identidade do atualizador com P-256. O reteste registrou os 11 resultados esperados da bateria de artefatos. |

## Candidatos locais

Conjunto 1.0.0 não assinado, gerado do commit limpo `e013802b32d7917b643f4e40eaae81cfc78d951f`, em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa12\candidatos-e013802`. É o conjunto da Etapa 12 para homologação, com novo binário de Setup. Os candidatos da Etapa 11B ficam como evidência histórica.

| Arquivo | Bytes | SHA-256 |
| --- | ---: | --- |
| `WinCoreManager-1.0.0-win-x64-setup.exe` | 58.566.728 | `34f7eb331640d3967efc0d4088f00eebcda58c0ea6e646cffefe46edb7cfa402` |
| `WinCoreManager-1.0.0-win-x64-portable.zip` | 88.322.845 | `2617ddc46b4de57a75a9dc37812252d918041003697ac824162f482f38c4677d` |
| `WinCoreManager-1.0.0-source.zip` | 11.246.512 | `29ff0facc376eca9aaa5956b59e3371d0ec5ac69712dcb78bc954afeae60de3d` |
| `WinCoreManager-1.0.0-win-x64-distribution.txt` | 396 | `0ce22be880e4b2ad8de5195787ba1810f4c5d0cd97fe75d9ef8cf81b022e52c8` |
| `SHA256SUMS.txt` | 427 | `548651d6c55fa1c2dad08941f4c75e0fefdfe1d40c166dbcbccd5f4e1f787d18` |

## Validações reais pendentes

O host da validação local é um Windows 11 físico, build 26300, em sessão sem elevação. Depois da rodada local, o proprietário autorizou a VM `WinCore-Homologacao` no Oracle VirtualBox, snapshot `WC-BASE-LIMPA`. A inspeção confirmou o desktop do Windows aberto e áudio de entrada e saída desativado. Nenhum cenário de instalação rodou na VM nesta sessão. O proprietário reservou essa parte ao GLM 5.3.

O prompt de transferência, o registro da VM e a fixture local de downgrade 0.9.0 estão em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa12\vm-wc-base-limpa`. A fixture usa o payload Stable com a versão de instalador reduzida a 0.9.0 para provar a recusa de downgrade. Ela fica fora do conjunto de publicação.

| Cenário | Estado |
| --- | --- |
| Instalação real, abertura por usuário padrão, reparação, desinstalação e preservação de dados do perfil | Pendente em Windows descartável. O CI está preparado para executar o roteiro automatizado real. |
| Interrupções de instalação e de desinstalação, app aberto, proteção contra downgrade e segundo perfil já carregado | Pendente em Windows descartável. Queda de energia exige cenário independente na VM. |
| Atualização instalada com UAC aceito e recusado | Pendente em VM interativa com duas versões e consentimento real. |
| Administrator Protection | Pendente em VM compatível com `TypeOfAdminApprovalMode=2`. |
| Guardas de remoção, quarentena e restauração de resíduos | A suíte e a bateria entre volumes passaram, incluindo os casos de integração com KTM disponível. A validação física do AudioRouter continua pendente. |
| MenuShowDelay | Constantes, localização e lógica cobertas pelos testes, e leitura real revalidada sem alterar a roda. Aplicar, medir e reverter na sessão do usuário continua pendente em VM. |
| Testes elevados e sensor setup elevado | Pendente em ambiente autorizado com token administrativo. |
| Recomposição manual da instalação e uso dos sons | Pendente na homologação direcionada. O smoke automatizado silencia os sons. |

Roteiros [ciclo do instalador](../tools/Test-WinCoreInstaller.ps1), [UAC e Administrator Protection](../tools/Test-WinCoreInstallerInteractive.ps1) e [homologação, resíduos e reversão](stable-1.0.0-etapa09d-revisao-final.md#roteiro-objetivo-de-homologação-manual-etapa-10).

## CI e automação de custódia

O workflow usa `windows-latest`, quatro builds Release, Nebula, preparação de ambos os pacotes com paridade, validação do ciclo instalado com downgrade, provas elevadas e suíte por usuário padrão. Preserva os logs do instalador e exige que os dois testes elevados realmente executem. A abertura real do app e a desinstalação com ele aberto dependem de desktop interativo. O roteiro registra esses casos como `NOT-RUN` quando ele não está disponível. Limites configurados de 60 minutos para o job e 25 minutos para o ciclo instalado. A duração real da Stable só poderá ser medida no CI dessa versão. A execução de referência da RC.27 levou 15 min 20 s pelo intervalo entre início e última atualização. [CI oficial RC.27](https://github.com/rsehenth/WinCore-Manager/actions/runs/48987407692)

O checkout de custódia `D:\Testes\Projects\WinCore-Manager-release-automation` abriu o menu pelo CMD e saiu com a opção 3. Está limpo em `main`, commit RC.27 `4b11e66b9d18bda65cefa584d4d3dc4993fb6884`. Os scripts Stable foram preparados na branch de trabalho. A estação de custódia os receberá pelo fast-forward previsto no menu depois das autorizações e da integração oficial.

O menu valida o checkout oficial e o CI do SHA exato, lê as notas daquele commit e verifica os oito artefatos. A assinatura local do proprietário usa a chave já provisionada. A preparação e a verificação cobrem o ZIP, o EXE e o manifesto de distribuição com ECDSA P-256. A chave pública oficial foi conferida contra a RC.27, com SHA-256 do DER `a6e9e27f7baa59311e5cb1a322d378de99b2ca5e171bded262451ddbe70cfd9a`, e os hashes dos arquivos em cache foram comparados com o `SHA256SUMS.txt` baixado da release oficial. [RC.27](https://github.com/rsehenth/WinCore-Manager/releases/tag/v1.0.0-rc.27)

Em fixtures locais o menu bloqueou aprovação recusada, tag alterada, arquivos alterados após a verificação, duplicação de rascunho e divergência de digest remoto. As consultas de estado podem tentar até três vezes em falhas transitórias elegíveis. Criação, upload e promoção são tentados uma vez. Antes de promover pelo ID, o publicador exige exatamente um rascunho da tag, os oito nomes, tamanhos e SHA-256 esperados, além de CI e tag válidos. Um rascunho incompleto permanece privado. [API de assets do GitHub](https://docs.github.com/en/rest/releases/assets)

Os dois conjuntos de laboratório e seus hashes estão nas pastas `laboratorio-assinado-e013802*` e nos CSVs `lab-first-sha256.csv` e `lab-signed-sha256.csv`. A primeira bateria parou porque o assinador temporário em PowerShell herdou o código de saída de uma recusa esperada do verificador. O reteste corrigiu o código do assinador e registrou 11 PASS e o marcador de conclusão. Seu processo externo ainda devolveu `1` da última recusa esperada. A verificação independente confirmou os 11 resultados e revalidou o conjunto assinado. Ver `lab-signed.log`, `lab-signed-reteste.log` e `lab-signed-final-verification.log`.

O proprietário confirmou a redistribuição pública de `bootstart.mp3` e `success.mp3`, inclusive nos binários e no ZIP de código-fonte. Também autorizou o push da branch `feature/stable-1.0.0` para `rsehenth/WinCore-Manager` após a validação na VM, exclusivamente para executar o CI oficial. Essa condição ainda está pendente. Nenhum push, CI Stable, PR, merge, tag, assinatura de produção, GitHub Release ou publicação do site foi executado.

O inventário de Graphify atualizado e a limpeza das áreas temporárias foram registrados em `graphify-update.log` e `cleanup.log`. As evidências e os conjuntos assinados de laboratório foram preservados.

## Comandos para o proprietário

Os direitos dos MP3 foram confirmados. Para executar os comandos abaixo, conclua as validações e aprove as operações remotas correspondentes. O SHA da publicação será o de `main` com CI aprovado. Se a integração gerar um SHA novo, o conjunto assinado deve ser produzido desse SHA. Os candidatos não assinados da etapa servem à homologação.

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
