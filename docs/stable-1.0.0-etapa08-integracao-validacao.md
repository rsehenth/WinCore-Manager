# WinCore Manager 1.0.0 Stable · Etapa 08

Integração em laboratório no worktree `D:\Testes\Worktrees\WinCoreManager\stable-1.0.0`, branch `feature/stable-1.0.0`. O ciclo instalado em Windows descartável continua obrigatório antes da publicação.

- Base aprovada `65ea99c1d6ac0a66109c44704d497902662c32e2`.
- Binários da Etapa 07 `22345decb05f188c2bd0c3379d835b5bb2692b48`.
- Binários, fontes e manifesto Stable `fec23e2f0ad12a0ba71d48194e832d71f0809f2b`. O empacotamento partiu de um checkout limpo desse commit. O commit do relatório sucede o commit dos binários.
- Integração inicial `bef4e097ad14beeb7a86183f52c5ccc47027208d`, robustez do empacotador `23425186c1b673607e0c481a7519d562cb15da7d`, fixture de progresso `4b655e9a937e7dd6844fd99db45afde25af57a3c` e compatibilidade do pacote `7de7d3c24850e5c24205969b02655185df8a6da6`.
- Ajuste do limite da sondagem do ZIP assinado `af44cb0832c3aa74cf12a180d8084ce13b88522d`. Altera apenas a automação e sucede o commit dos candidatos.
- Evidências em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa08`.

## Alterações

- O versionamento padrão em [Directory.Build.props](../Directory.Build.props) passou a `1.0.0`, sem RC. Aplicativo, atualizador, recuperador, instalador e manifestos foram conferidos no pacote. O instalador usa `1.0.0.65535` no campo numérico de ordenação e exibe `1.0.0`. SensorHost e SensorSetup mantêm a versão de protocolo `0.3.0`.
- O teste WPF de Configurações esperava Prévia mesmo quando a versão compilada passou a Stable. Ele agora usa o canal padrão da versão e troca para o outro canal antes de reabrir o perfil e conferir a persistência.
- O desinstalador remove `WinCoreManager.Installed` somente quando a entrada de um perfil carregado aponta para o comando de inicialização exato da instalação desinstalada. A entrada portátil `WinCoreManager` permanece. O roteiro descartável cobre a remoção e a preservação, com execução pendente.
- Na primeira tentativa de assinatura em laboratório, o verificador aprovou as assinaturas do pacote, mas uma sondagem deixou o ZIP aberto após o limite de execução e o erro da limpeza ocultou a causa original. O empacotador agora encerra a sondagem excedida, preserva o erro original e permite até 300 s para a verificação do ZIP assinado. Um teste de processo confirmou o encerramento e a preservação do erro.
- O teste de progresso com CR fragmentado incluía a abertura do processo no limite de 450 ms. A fixture agora aguarda o reconhecimento da linha de 12% antes de emitir a de 35%. Esse teste detecta a espera pelo próximo evento sem depender do tempo de abertura do processo.
- A RC.27 encontrou e baixou o primeiro pacote Stable, mas seu extrator recusou os diretórios `es/` e `es-ES/`. O empacotador agora inclui os satélites espanhóis na raiz do EXE e do ZIP, com o código de cultura no nome do arquivo. O aplicativo os carrega com sua identidade original e o verificador rejeita o layout incompatível para 1.0.0. Os candidatos iniciais e a tentativa frustrada foram preservados como evidência separada.
- O smoke detectou um journal pendente de recuperação do SQLite após saída com código 0. O encerramento agora aguarda as leituras e gravações de histórico em curso e fecha o pool antes de liberar as travas do aplicativo. A amostra anterior à correção está em `sqlite-encerramento-antes`.

## Verificações

| Verificação | Resultado | Evidência |
| --- | --- | --- |
| Quatro builds Release independentes com `-warnaserror --no-incremental` | Solução, Nebula, verificador e VisualHarness aprovados. Os três builds que dependem do aplicativo foram repetidos após as correções. O projeto independente do verificador não mudou. | `build-exits.txt`, `build-final-exits.txt`, `build-*.log` |
| Nebula | 54 aprovados, zero falhas e zero ignorados no reteste final. | `nebula-final.trx` |
| Reteste no checkout Stable | 86/86. Configurações, dupla distribuição, localização, smoke de recursos e guardas de renomeação. A tentativa anterior com saída externa falhou em quatro testes que resolvem o código-fonte a partir da saída. | `direcionado-checkout.trx`, `final-direcionado.trx` |
| Localização | 5.190 chaves sem valores vazios em cada catálogo. Paridade e placeholders aprovados. Testes cobrem também as 75 descrições da Central de Apps. O reteste da correção de layout passou 83/83. | `versionamento-i18n.txt`, `compat-direcionado.trx`, `satellite-final.txt` |
| Smoke do ZIP Stable em PT-BR, EN-US e ES | 3/3 no candidato final. Navegação, persistência de idioma, saída com código zero, nenhum processo residual, SQLite `integrity_check=ok` e `user_version=1`. | `smoke-encerramento.log` |
| Recuperação portátil | 13 cenários de processo aprovados. Inclui retomada após interrupção, assinatura, permissões, lock exclusivo e idempotência. | `recovery.log` |
| Recuperação após interrupção do atualizador | Recuperador empacotado restaurou os binários da RC.27 no ensaio assinado que excedeu o limite do roteiro durante a atualização. Código 0 e marcador pendente removido. | `recuperacao-atualizacao-real.log` |
| E/S real | Os três testes opt-in ignorados pelo executor padrão passaram em execução direcionada com temporários em `D:`. | `io-real.trx` |
| Integridade, procedência e Registro | Verificador aprovou o conjunto dual e o vínculo ao commit. Nenhuma API proibida nos 286 binários varridos do ZIP. O manifesto interno registra os hashes dos arquivos da distribuição. | `empacotamento-encerramento.log`, `versionamento-i18n.txt` |
| Paridade do instalador | Recompilação a partir do ZIP final com Inno 7.1.1 gerou EXE idêntico. Para igualar a entrada do compilador, restaurou-se a pasta vazia do carregador WebView2 duplicado. | `paridade-instalador-encerramento.log` |
| Automação de release | Fixtures do controle de publicação, identidade de tag e menu passaram. O conjunto Stable exige EXE, ZIP, fontes e manifesto. | `Test-ReleaseGate.log`, `Test-ReleasePublicationTag.log`, `Test-ReleaseMenu.log` |
| Seleção legada | Binário da RC.27 publicada, testado com fonte HTTPS simulada, reconheceu Stable, selecionou somente o ZIP e baixou pacote e assinatura de laboratório. | `atualizador-legado-publicado.log` |
| Atualizador instalado | Seleção do EXE e preparação autenticada com artefatos Stable reais de laboratório. Cancelar removeu a cópia preparada. Quatro recusas confirmadas, para adulterações no EXE, manifesto e nas duas assinaturas. | `atualizador-instalado-encerramento.log` |
| ECDSA P-256 | O verificador aprovou os artefatos Stable de laboratório e suas assinaturas. O aplicativo final verificou o ZIP assinado completo em 188,4 s. O teste de adulteração do layout compatível retornou código 2. A chave do ensaio é efêmera e distinta da de produção. | `assinado-stable-encerramento.log`, `sondagem-zip-assinado-final.log`, `zip-adulterado-final.log` |
| Graphify | 21.653 nós, 70.550 arestas e 615 comunidades. O extrator ainda registra limitações em fontes preexistentes. | `graphify-resultado.log` |
| Encerramento do histórico | 16/16. Inclui persistência das gravações pendentes, inspeção de integridade em modo somente leitura e bloqueio de novas operações depois de fechar. | `historico-final.trx` |

## Suíte integral

O executor com log persistente concluiu as 212 de 212 classes do snapshot da base aprovada com a versão `1.0.0`. A suíte registrou **3.740 casos, 3.727 aprovados, 4 falhas e 9 ignorados**. A primeira execução foi preservada em `suite/20261212-210116` e resumida em `suite-resumo.txt`. As correções e os retestes foram registrados separadamente.

- A navegação em Configurações passou depois do ajuste de expectativa sobre o canal Stable. Evidência `direcionado-checkout.trx`.
- Os dois casos de instância única falharam no executor e no primeiro reteste, mas passaram no controle direcionado. Os mesmos casos também passaram no controle do código RC.27. A falha foi intermitente e não há causa de produto confirmada. Evidências `instancia-unica-reteste.trx`, `stable-pipes-controle.trx` e `baseline-rc27-pipes.trx`.
- A emissão de progresso com CR fragmentado passou com a fixture que aguarda o reconhecimento do evento de 12%. Evidência `progresso-retese.trx`.
- Três dos nove ignorados eram opt-in de disco real e passaram separadamente. Seis permanecem sem execução e envolvem elevação, volumes de teste ou links simbólicos.

O log integral cobre a seleção de resíduos, os avisos de Explorer e MarkText, o modal de Saúde dos Discos, o menu lateral, a preferência de administrador, o atualizador dual e a localização. As 83 verificações direcionadas do commit final, os builds afetados, Nebula e as sondagens do pacote cobrem a mudança de compatibilidade. O ciclo físico já pendente do AudioRouter continua fora da evidência de laboratório.

## Transição portátil RC.27 para Stable

O binário público da RC.27 reconheceu a Stable e selecionou apenas o ZIP usando respostas de repositório controladas. O extrator desse binário recusou o layout inicial e aceitou o layout corrigido. Evidências `extrator-legado-antes.log`, `extrator-legado-compat.log` e `atualizador-legado-publicado-final.log`.

Para aplicar a atualização completa, foram compilados o aplicativo e helper legados do commit publicado `4b11e66b9d18bda65cefa584d4d3dc4993fb6884`, e o aplicativo Stable de `fec23e2`, com confiança ECDSA P-256 exclusiva de laboratório. O verificador aprovou ambos os conjuntos. Durante a primeira verificação integral do ZIP assinado, o processo do aplicativo excedeu 120 s. Os arquivos já aprovados pelo verificador independente foram preservados para o ensaio isolado. Os artefatos e a chave pública estão em `laboratorio-assinado-final`.

O ensaio no volume `D:` excedeu sete minutos do roteiro enquanto trocava arquivos. O ensaio seguinte usou um diretório portátil temporário no volume do sistema. O helper legado aguardou a saída da RC.27, aplicou o ZIP assinado, confirmou a abertura da interface da Stable e gravou `complete`. A DLL instalada na cópia portátil conferiu com a DLL do ZIP assinado. Foram preservados idioma, tema, preferências de atualização e fechamento, sentinelas de backup e quarentena e o registro inserido na base RC.27. O banco passou em leitura somente leitura com `integrity_check=ok` e `user_version=1`.

O primeiro monitor de saída da nova instância não reteve o handle do processo. Um controle reproduziu o código de saída vazio nesse modo, inclusive em processo que saiu com código 0. Ao reabrir a mesma cópia atualizada com o handle retido, a Stable encerrou com código 0, sem processos residuais e com o SQLite íntegro. Evidências `atualizacao-rc27-stable-volume-alternativo.log`, `observacao-codigo-saida.log`, `atualizacao-rc27-stable-confirmacao-final.log` e `amostra-transicao-portatil`.

## Candidatos de laboratório

Diretório `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa08\candidatos`. O manifesto interno do portátil está no ZIP. Consulte `SHA256SUMS.txt` para conferência.

| Arquivo | SHA-256 |
| --- | --- |
| `WinCoreManager-1.0.0-win-x64-setup.exe` | `5f8e6b66c3500f36017b5c34c1b2e0ee2af166a1640778807cbe76123af6e59a` |
| `WinCoreManager-1.0.0-win-x64-portable.zip` | `2a9a5da9993783ffa71edc4055033f11dc1325e8acb65d28b2e36969abc416ce` |
| `WinCoreManager-1.0.0-source.zip` | `71f6e43fb2a6a65c2f721769870ef88212b20575f0c5b75063b61418c41e7b50` |
| `WinCoreManager-1.0.0-win-x64-distribution.txt` | `bf26454dff251a9318d3f433e6be8f8c43fe6990fe9e303dde6fed1f627e37b2` |
| `SHA256SUMS.txt` | `75d8ec377b6ec940c878c3c8b42699be87d9969e45cc7344877178b71d08f06a` |

## Ciclo instalado

O Windows Sandbox está desabilitado. O Hyper-V está habilitado, mas `Get-VM` recusou acesso nesta sessão e não havia VM autorizada disponível. A instalação do proprietário ficou fora dos ensaios. O [roteiro existente do instalador](../tools/Test-WinCoreInstaller.ps1) aceita o EXE RC.27 da Etapa 07 para testar a atualização real em uma segunda rodada em VM limpa. O CI existente executa a rodada de instalação nova. O arquivo `roteiro-windows-descartavel.md` nas evidências reúne comandos e critérios, incluindo os cenários que excedem o roteiro básico.

Continuam pendentes a execução do EXE em Windows descartável, a atualização instalada pelo aplicativo com UAC, o reparo após interrupção real, a desinstalação, a validação da limpeza de inicialização, a coexistência em execução e os cenários de UI, permissões e idiomas da distribuição instalada. A preparação autenticada e a recompilação do EXE não substituem esses ensaios. A limpeza da inicialização abrange perfis carregados e não monta perfis offline.

A amostra da transição e os artefatos assinados de laboratório foram arquivados nas evidências. Os três worktrees descartáveis foram removidos. A revisão automática do executor rejeitou a remoção recursiva das demais pastas descartáveis em `C:` e `D:` pela política de execução. Os diretórios foram conferidos sem processos ativos e estão listados em `limpeza-temporarios.log`.

A revisão técnica direcionada com Opus 5.5 é a próxima atividade. A homologação manual, os screenshots oficiais, a assinatura de produção e a publicação permanecem em etapas posteriores.
